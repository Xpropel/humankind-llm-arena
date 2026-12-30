using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleOrderObservationTests(Action<string,Action> Run)
    {
        Retreat11Tests(Run);
        BattleEntry11Tests(Run);
        RunReserveAndSiegeTests(Run);
        static EmpireCompleteHumanView Frame(int frame=332,string phase="ContenderRound",int seat=1)
        {
            var v=TacticalView(seat);var b=v.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            v.Meta.IsAlive=true;v.Meta.SandboxFrame=frame;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsReady=false;
            b.BattleState=t.BattleState=b.Report.SimulationBattleState=phase;
            b.CurrentRound=b.Report.RoundCount=phase=="Deployment"?-1:0;
            t.OwnContenderVerified=true;t.RequireManualBattles=true;t.OwnGroupRole="Attacker";
            t.OwnConfirmationReady=false;t.DeploymentReady=false;
            b.Report.OwnEndRoundCount=0;
            b.Report.Units[0].ViewerTurn.AttackCount=0;
            var contact=b.Report.Units[1];
            contact.DefinitionName="secret_contact";contact.HealthRatio=0.75f;
            contact.UnitGuid=987654321;contact.BattleUnitGuid=999999;contact.ArmyGuid=98765;
            b.Report.Warnings.Add("secret_warning");
            return v;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView v,string op)
        {
            var p=new Dictionary<string,string>{{"battleGuid","99"}};
            string key=op;
            if (TacticalRules.IsTactical(op))
            {
                var q=TacticalRules.Select(v,99,TacticalRules.IsUnitAction(op)?88UL:0UL,TacticalRules.IsCellAction(op)?2:-1,op);
                p=TacticalRules.Bind(q,op);
                key="battle_tactical";
            }
            return new(){ActionId="call",ActionType=key,Parameters=p};
        }
        static PlayerOrderObservation? Read(EmpireCompleteHumanView a,EmpireCompleteHumanView z,GameActionCommandDto cmd)
        {
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Message="secret_receipt"};
            return PlayerOrderObservation.Capture(a.Meta.EmpireIndex,a.Meta.Turn,a,new(false,"secret_response",[(cmd,ticket)],z));
        }
        static JsonElement Row(JsonElement d)=>d.GetProperty("Selections")[0];
        static JsonElement Facts(JsonElement d)=>Row(d).GetProperty("OwnBattle");

        Run("Battle evidence retains a selected own actor and visible health without opponent identifiers or text",()=>
        {
            var a=Frame();var z=Frame(333);
            var cmd=Command(a,"attack_unit");
            var actor=z.Military.ActiveBattles[0].Report.Units[0];
            actor.ViewerTurn.AttackCount=1;
            z.Military.ActiveBattles[0].Report.Units[1].HealthRatio=0.25f;
            var r=Read(a,z,cmd)!;
            var before=Facts(r.Input);var after=Facts(r.Returned!.Value);
            Assert(before.GetProperty("OwnActor").GetProperty("AttackCount").GetInt32()==0 &&
                before.GetProperty("CurrentRound").GetInt32()==0 && before.GetProperty("OwnActing").GetBoolean() &&
                after.GetProperty("OwnActor").GetProperty("AttackCount").GetInt32()==1 &&
                before.GetProperty("SelectedCell").GetProperty("HealthRatio").GetSingle()==0.75f &&
                after.GetProperty("SelectedCell").GetProperty("HealthRatio").GetSingle()==0.25f,"Lost exact observations.");
            string text=JsonSerializer.Serialize(r);
            Assert(!new[]{"secret_","98765","999999","visible:","EmpirePlayingIndex","DefenderEmpireIndex","AttackerEmpireIndex"}
                .Any(text.Contains),"Foreign player or arbitrary text in journal.");
            actor.ViewerTurn.AttackCount=7;
            Assert(JsonSerializer.Serialize(r)==text,"Observation retained mutable state.");
        });

        Run("Battle evidence withholds lost contact, stale actor, altered targets and guessed player selections",()=>
        {
            var a=Frame();var z=Frame(333);var cmd=Command(a,"attack_unit");
            var b=z.Military.ActiveBattles.Single();
            JsonElement Returned()=>Facts(Read(a,z,cmd)!.Returned!.Value);
            bool Hidden()=>Returned().GetProperty("SelectedCell").ValueKind==JsonValueKind.Null;
            z.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(Hidden(),"Fog is not present sight.");
            z.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            b.Report.Units[1].DefinitionName="replacement";
            Assert(Hidden(),"A different contact was recorded.");
            b.Report.Units[1].DefinitionName="secret_contact";b.Report.Units[1].HealthRatio=float.NaN;
            Assert(Returned().GetProperty("SelectedCell").GetProperty("HealthRatio").ValueKind==JsonValueKind.Null,
                "Invalid health.");
            b.Report.Units[0].UnitGuid++;
            Assert(Returned().GetProperty("OwnActor").ValueKind==JsonValueKind.Null,"Rebound actor.");
            b.Report.Units[0].UnitGuid--;b.CurrentRound=b.Report.RoundCount=1;
            Assert(Hidden(),"Carried a target across tactical rounds.");
            cmd.Parameters["target"]="visible:2:guessed";
            var stale=Read(a,z,cmd)!;
            Assert(Row(stale.Input).ValueKind==JsonValueKind.Null && Row(stale.Returned!.Value).ValueKind==JsonValueKind.Null,
                "A stale selection was rebound.");
        });

        Run("Battle evidence distinguishes deployment, a rotated actor, a missing return and confirmation",()=>
        {
            var a=Frame();var z=Frame(333);
            var cmd=Command(a,"end_round");var next=z.Military.ActiveBattles[0];
            next.Report.OwnEndRoundCount=1;next.EmpirePlayingIndex=2;
            var r=Read(a,z,cmd)!;
            Assert(Facts(r.Input).GetProperty("OwnEndRoundCount").GetInt32()==0 &&
                Facts(r.Returned!.Value).GetProperty("OwnEndRoundCount").GetInt32()==1 &&
                !Facts(r.Returned.Value).GetProperty("OwnActing").GetBoolean(),"Own end or actor change lost.");
            Assert(Read(a,a,cmd)!.Returned==null && Row(Read(a,Frame(),cmd)!.Returned!.Value).ValueKind==JsonValueKind.Null,
                "Reused a frame to assert a new phase.");
            z.Military.ActiveBattles[0]=a.Military.ActiveBattles[0];
            Assert(Row(Read(a,z,cmd)!.Returned!.Value).ValueKind==JsonValueKind.Null,"Shared object treated as a new observation.");
            z.Military.ActiveBattles.Clear();
            Assert(Row(Read(a,z,cmd)!.Returned!.Value).ValueKind==JsonValueKind.Null,"Disappearance became a result.");
            a=Frame(332,"Deployment");z=Frame(333,"DeploymentAcknowledge");
            z.Military.ActiveBattles[0].ViewerTurn.DeploymentReady=true;
            var dep=Read(a,z,Command(a,"end_deployment"))!;
            Assert(Facts(dep.Input).GetProperty("CurrentRound").GetInt32()==-1 &&
                Facts(dep.Returned!.Value).GetProperty("DeploymentReady").GetBoolean(),"Deployment completion missing.");
            a=Frame(332,"Confirmation");z=Frame(333,"Unstack");
            a.Military.ActiveBattles[0].ViewerTurn.CanConfirmNow=true;
            z.Military.ActiveBattles[0].ViewerTurn.OwnConfirmationReady=true;
            var confirm=Read(a,z,Command(a,"confirm_battle"))!;
            Assert(Facts(confirm.Input).GetProperty("CanConfirmNow").GetBoolean() &&
                Facts(confirm.Returned!.Value).GetProperty("OwnConfirmationReady").GetBoolean(),"Confirmation missing.");
        });

        Run("Battle evidence never combines private roles, invalid seats, automatic playback or unavailable data",()=>
        {
            var a=Frame(332,"ResultAcknowledge");var z=Frame(333,"ResultAcknowledge");
            var b=a.Military.ActiveBattles.Single();var t=b.ViewerTurn;
            t.CanAcknowledgeResultNow=true;t.HasAcknowledgedPhase=false;t.NativeResultPresentationActive=true;
            var cmd=Command(a,"acknowledge_battle_result");var note=Read(a,z,cmd)!;
            Assert(Facts(note.Input).GetProperty("NativeResultPresentationActive").GetBoolean() &&
                Facts(note.Input).GetProperty("CanAcknowledgeResultNow").GetBoolean() &&
                !Facts(note.Input).GetProperty("HasAcknowledgedPhase").GetBoolean() &&
                Facts(note.Returned!.Value).GetProperty("NativeResultPresentationActive").ValueKind==JsonValueKind.Null,
                "Playback was conflated with native eligibility.");
            t.EmpireIndex=2;
            Assert(Row(Read(a,z,cmd)!.Input).ValueKind==JsonValueKind.Null,"Cross-seat input.");
            t.EmpireIndex=1;t.ViewerRole="secret_text";
            Assert(Row(Read(a,z,cmd)!.Input).ValueKind==JsonValueKind.Null,"Unvalidated role.");
            t.ViewerRole="Attacker";a.Military.ActiveBattles.Add(b);
            Assert(Row(Read(a,z,cmd)!.Input).ValueKind==JsonValueKind.Null,"Ambiguous battle identity.");
            a.Military.ActiveBattles.RemoveAt(1);
            a.UnavailableSections.Add("Domain9.Military");
            Assert(Row(Read(a,z,cmd)!.Returned!.Value).ValueKind==JsonValueKind.Null,"Incomplete prior rebound.");
            a.UnavailableSections.Clear();
            z.Meta.LoadId="reload";
            Assert(Read(a,z,cmd)==null,"Different load.");
            z.Meta.LoadId=a.Meta.LoadId;z.Meta.Turn++;
            Assert(Read(a,z,cmd)==null,"Turn boundary read next player's data.");
        });

        Run("Battle evidence binds reinforcement roles and does not attribute tool-wide state to individual orders",()=>
        {
            var a=Frame();var z=Frame(333);
            foreach(var b in new[]{a.Military.ActiveBattles[0],z.Military.ActiveBattles[0]})
            {
                b.AttackerEmpireIndex=3;b.ViewerTurn.ViewerRole="Reinforcement";
            }
            var cmd=Command(a,"end_round");var note=Read(a,z,cmd)!;
            Assert(Facts(note.Input).GetProperty("ViewerRole").GetString()=="Reinforcement","Verified reinforcement missing.");
            z.Military.ActiveBattles[0].ViewerTurn.OwnGroupRole="Defender";
            Assert(Row(Read(a,z,cmd)!.Returned!.Value).ValueKind==JsonValueKind.Null,"Changed side.");
            var other=Command(a,"confirm_battle");other.ActionId="second";
            GameActionResultDto Ticket(GameActionCommandDto sent)=>new(){ActionId=sent.ActionId,ActionType=sent.ActionType};
            note=PlayerOrderObservation.Capture(1,127,a,new(false,"",[(cmd,Ticket(cmd)),(other,Ticket(other))],z))!;
            Assert(note.Input.GetProperty("Selections").EnumerateArray().All(e=>e.ValueKind==JsonValueKind.Null),
                "Multiple orders attributed to a single before/after pair.");
        });
    }
}
