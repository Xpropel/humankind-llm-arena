using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAnnexConflict272(Action<string,Action> Run)
    {
        const string code="ActionAlreadyPerformedByAnOtherArmy";
        const string ability="expansionist_annex";
        const string rejection="ERROR [AffinityAbilityUnavailable]: armyId=1960 / "+code+" / at (27,19)";
        const string oldHint="Ready own army at current tile; active army toggles OFF (or army_upkeep cancel_annexation).";
        static EmpireCompleteHumanView Snapshot(bool started=true)
        {
            var v=TacticalView(2);
            var m=v.Meta;
            m.Turn=48;m.SandboxFrame=started?73:70;m.SeatObservationSequence=started?78:77;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.IsAlive=true;m.WorldWidth=76;m.WorldHeight=43;m.BridgeVersion="0.6.20";m.WorldSeed=null;
            v.Military.ActiveBattles.Clear();
            v.EraAndCulture.AffinityOrientation="Expansionist";
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=2,Turn=48,SandboxFrame=m.SandboxFrame,
                Ability=AffinityChoices.Expansionist,Targets=[
                    new(){TargetId=3176,Annexing=started,FailureFlags="None",TerritoryActionTurns=started?null:5},
                    new(){TargetId=1960,Annexing=false,FailureFlags=started?code:"None",TerritoryActionTurns=started?null:5}]};
            v.Map.TotalWorldTiles=76*43;v.Map.ExploredTileCount=2;v.Map.VisibleTileCount=2;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=1930,Column=30,Row=25,TerritoryIndex=38,VisibilityState="LiveVisible",VisibleArmyGuid=3176,
                    DistrictName="Extension_Base_AdministrativeCenter"},
                new(){TileIndex=1471,Column=27,Row=19,TerritoryIndex=36,VisibilityState="LiveVisible",VisibleArmyGuid=1960,
                    DistrictName="Extension_Base_AdministrativeCenter"}];
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=38,OwnerEmpireIndex=3,AdminCenterTileIndex=1930,SettlementStatus="City",SettlementCenterTileIndex=1918},
                new(){TerritoryIndex=36,OwnerEmpireIndex=3,AdminCenterTileIndex=1471,SettlementStatus="City",SettlementCenterTileIndex=1459}];
            v.Military.OwnArmies=[
                new(){ArmyGuid=3176,OwnerEmpireIndex=2,TileIndex=1930,Column=30,Row=25,TerritoryIndex=38,
                    State=started?"StealingTerritory":"Idle",OwnCondition=new(){OwnRosterVerified=true}},
                new(){ArmyGuid=1960,OwnerEmpireIndex=2,TileIndex=1471,Column=27,Row=19,TerritoryIndex=36,
                    State="Idle",OwnCondition=new(){OwnRosterVerified=true}}];
            if(started)v.Military.OwnArmies[0].OwnCondition!.Annexation=new(){TurnAtStart=48,TotalTurns=5,ObservedTurn=48};
            return v;
        }
        static (string Hint,string Ids) Menu(EmpireCompleteHumanView v)
        {
            var raw=TurnToolCatalog.AffinityDefinition(TurnToolCatalog.AllSpecs["use_affinity"],v);
            var fn=JsonSerializer.SerializeToNode(raw)!["function"]!;
            var values=fn["parameters"]!["properties"]!["armyId"]!["enum"]!.AsArray();
            return (fn["description"]!.GetValue<string>(),string.Join(",",values.Select(a=>a!.GetValue<string>())));
        }
        static Dictionary<string,string> Args(string id)=>new(){{"ability",ability},{"armyId",id}};
        static LlmToolCall Call()=>new(){Name="use_affinity",Id="b",ArgumentsJson=JsonSerializer.Serialize(Args("1960"))};
        static GameActionCommandDto Make(EmpireCompleteHumanView v,string id="1960")=>
            Sim.TranslateToBridgeCommand(id=="1960"?"b":"a","use_affinity",Args(id),v).Cmd!;
        Run("SR37 Annexation 272 preserves both starts, current cancellation, single-start and the schema budget",()=>
        {
            var before=Snapshot(false);var after=Snapshot();
            Assert(AffinityChoices.Scoped(before) && AffinityChoices.Scoped(after),"broken selector fixture");
            var (start,ids)=Menu(before);var (stop,id)=Menu(after);
            Assert(ids=="1960,3176" && id=="3176" && start.Length<=oldHint.Length && stop.Length<=oldHint.Length &&
                start.Contains("Recheck cultures after one start") && stop.Contains("Only cancellation") && stop.Contains("Do not repeat"),
                "schema changed permissions or omitted the toggle warning");
            before.EraAndCulture.AffinityTargets.Targets.RemoveAt(1);
            Assert(Menu(before)==(oldHint,"3176"),"a single start was mislabelled");
        });
        Run("SR37 Annexation 272 one true start carries its own pin, second refusal never dispatches an order",()=>
        {
            var a=Snapshot(false);var b=Snapshot();
            var cmd=Make(a,"3176");
            Assert(Sim.ValidateAgainstLiveState(cmd,a)==null && Sim.ValidateAgainstLiveState(Make(a),a)==null &&
                Sim.ValidateAgainstLiveState(Make(b,"3176"),b)==null,"an enabled start or cancellation was disabled");
            var (outcome,feedback)=Sim.VerifySimulationStateDiffOutcome(2,cmd,new GameActionResultDto{
                ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,OrderType="OrderToggleArmyStealTerritoryAction",
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1},a,b);
            Assert(outcome==OrderOutcomeKind.Applied && ("SUCCESS: "+feedback).Length==184 && feedback.Contains("5/5 turns left") &&
                !feedback.Contains("CooldownRemaining"),"the first order or its timer changed");
            Assert(rejection.Length==98 && Sim.ValidateAgainstLiveState(Make(b),b)==rejection,"wrong second refusal");
            // Null transport is deliberate. Any attempted dispatch must fail this control.
            var result=new Sim().ExecuteAsync(new ToolSessionContext(48,2,new(),null!,null!,null!),Call(),
                TurnToolCatalog.AllSpecs["use_affinity"],Args("1960"),b,default).GetAwaiter().GetResult();
            var row=result.AuditedActions.Single().Res;
            Assert(!result.Succeeded && result.ErrorCode=="AffinityAbilityUnavailable" && result.UpdatedView==b &&
                !row.Succeeded && row.OrderType=="PreFlightValidation" && row.Message==rejection &&
                result.Feedback.StartsWith(rejection+"\nNo order sent for this request. F73 shows your armyId=3176 already annexing.",
                    StringComparison.Ordinal) && result.Feedback.Contains("requests cancellation") &&
                result.Feedback.EndsWith("view_panel(tab=\"cultures\").",StringComparison.Ordinal) &&
                !result.Feedback.Contains("cooldown",StringComparison.OrdinalIgnoreCase),"receipt or refusal boundary changed");
        });
        Run("SR37 Annexation 272 conflicting identity, hidden actor, stale selection and altered refusal never add advice",()=>
        {
            var cmd=Make(Snapshot());
            string Read(EmpireCompleteHumanView v)=>Sim.AnnexConflictReadback(2,48,Call(),cmd,v,rejection);
            foreach(var mutate in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.Turn++,v=>v.Meta.SandboxFrame++,v=>v.Meta.SeatObservationSequence=null,
                v=>v.Meta.CapturedAtUtc=default,v=>v.Meta.GameId="",v=>v.Meta.LoadId="",
                v=>v.EraAndCulture.AffinityTargets.ViewerEmpireIndex=0,
                v=>v.EraAndCulture.AffinityTargets.Targets[1].FailureFlags="ActionNotReady",
                v=>v.EraAndCulture.AffinityTargets.Targets[1].FailureFlags=code+"|ActionNotReady",
                v=>v.EraAndCulture.AffinityTargets.Targets.Add(v.EraAndCulture.AffinityTargets.Targets[1]),
                v=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged",v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=3176,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[1]),v=>v.Military.OwnArmies[1].TerritoryIndex++,
                v=>v.Military.OwnArmies[1].OwnCondition!.OwnRosterVerified=false,v=>v.Military.OwnArmies[1].State="Moving"})
            {
                var v=Snapshot();mutate(v);Assert(Read(v)=="","unsupported advice");
            }
            var c=Call();c.Id="other";
            Assert(Sim.AnnexConflictReadback(2,48,c,cmd,Snapshot(),rejection)=="" &&
                Sim.AnnexConflictReadback(2,48,Call(),cmd,Snapshot(),rejection+"!")=="" &&
                Sim.AnnexConflictReadback(2,48,Call(),cmd,Snapshot(false),rejection)=="","wrong envelope");
            c=Call();c.ArgumentsJson=JsonSerializer.Serialize(Args("3176"));
            Assert(Sim.AnnexConflictReadback(2,48,c,cmd,Snapshot(),rejection)=="","wrong army");
            cmd.Parameters["expectedOrigin"]="1930";
            Assert(Read(Snapshot())=="","wrong site");
        });
        Run("SR37 Annexation 272 the blocker is reportable without guessing the acting formation or a countdown",()=>
        {
            foreach(var mutate in new Action<EmpireCompleteHumanView>[] {
                v=>v.Military.OwnArmies[0].OwnCondition!.Annexation=null,
                v=>v.Military.OwnArmies[0].OwnCondition!.Annexation!.ObservedTurn=47,
                v=>v.Military.OwnArmies[0].OwnCondition!.OwnRosterVerified=false,
                v=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=1960})
            {
                var v=Snapshot();mutate(v);
                var text=Sim.AnnexConflictReadback(2,48,Call(),Make(v),v,rejection);
                Assert(text.Contains("Another army is already performing this action.") && !text.Contains("3176") &&
                    !text.Contains("turns left"),"unverified other formation disclosed");
            }
        });
    }
}
