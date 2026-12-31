using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunReserveArguments297Tests(Action<string,Action> run, Func<EmpireCompleteHumanView> fixture)
    {
        EmpireCompleteHumanView Page()
        {
            var v=fixture();
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;
            v.Meta.EmpireGuid=33;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.RequireManualBattles=true;
            return v;
        }

        static JsonElement Parameters(EmpireCompleteHumanView view)
        {
            var palette=EmpireTurnToolSession.PlayerPalette(view,new HashSet<string>(),manual:true,replies:false);
            int at=palette.ActiveToolNames.IndexOf("battle_command");
            Assert(at>=0,"Missing participant battle.");
            return JsonSerializer.SerializeToElement(palette.OpenAiTools[at]).GetProperty("function").GetProperty("parameters");
        }

        static string UnitNote(JsonElement p)=>p.GetProperty("properties").GetProperty("battleUnitId").GetProperty("description").GetString()!;
        static bool OffersDeploy(JsonElement p)=>p.GetProperty("properties").GetProperty("action").GetProperty("enum")
            .EnumerateArray().Any(e=>e.GetString()==TacticalRules.Deploy);

        run("R297 deployment names the reserve argument only while offered",()=>
        {
            var original=JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition);
            var page=Page();
            var p=Parameters(page);
            string note=UnitNote(p);
            Assert(OffersDeploy(p)&&note.Contains("deploy_reserve")&&note.Contains("Required")&&note.Contains("without x/y")&&
                !note.Contains("103")&&note.Length<80,"Reserve ID guidance missing, overlong or actor-specific.");
            var required=p.GetProperty("required").EnumerateArray().Select(e=>e.GetString()).ToArray();
            Assert(required.Length==2&&required.Contains("battleId")&&required.Contains("action")&&
                !p.GetProperty("properties").GetProperty("battleUnitId").TryGetProperty("enum",out _),
                "Unit selection became compulsory for phase orders or constrained to one queue.");
            foreach(var q in page.Military.ActiveBattles.Single().ViewerTurn.OwnReserves)q.EntryAvailable=false;
            var locked=Parameters(page);
            Assert(!OffersDeploy(locked)&&!UnitNote(locked).Contains("deploy_reserve")&&
                JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition)==original,
                "Live text contaminated a later menu or the shared definition.");
        });

        run("R297 reserve selection distinguishes an omitted ID from an invalid target",()=>
        {
            var page=Page();
            var args=new Dictionary<string,string>{{"battleId","99"},{"action",TacticalRules.Deploy}};
            (string? Error, GameActionCommandDto? Cmd) Choose()=>
                SimulationOrderToolHandler.TranslateToBridgeCommand("reserve","battle_command",args,page);
            foreach(string? key in new string?[]{null,"0"," ", "-7", "abc"})
            {
                if(key!=null)args["battleUnitId"]=key;
                var missing=Choose();
                if(key==" ")
                {
                    Assert(missing.Cmd==null && missing.Error?.Contains("[EmptyMilitaryArgument]")==true,
                        "The shared military validation lost the explicit blank argument.");
                    continue;
                }
                Assert(missing.Cmd==null&&missing.Error is {} error&&error.StartsWith("ERROR [MissingBattleUnitId]")&&
                    error.Contains("deploy_reserve")&&error.Contains("battleUnitId")&&error.Contains("Omit x/y")&&
                    !error.Contains("103")&&error.Length<=150,"Missing reserve identity was not handled locally.");
            }
            args["battleUnitId"]="103";
            var ok=Choose();
            Assert(ok.Error==null && ok.Cmd is {ActionType:"battle_tactical"} cmd&&
                cmd.Parameters["operation"]==TacticalRules.Deploy&&cmd.Parameters["battleUnitGuid"]=="103"&&
                TacticalGuard.Resolve(page,cmd.Parameters)?.Unit==103,"A valid reserve did not bind.");
            args["x"]="1";
            Assert(Choose() is {Cmd:null,Error:{} e}&&e.Contains("UnexpectedBattleCell"),"An irrelevant cell reached reserve entry.");
            args.Remove("x");
            args["battleUnitId"]="88";
            Assert(Choose().Cmd==null,"An on-map actor joined a reserve queue.");
            args.Remove("battleUnitId");
            args["action"]=TacticalRules.Move;
            Assert(Choose() is {Cmd:null,Error:{} noActor}&&noActor.Contains("MissingBattleUnitId")&&
                !noActor.Contains("deploy_reserve"),"A different order received reserve advice.");
        });

        run("R297 reserve inspection keeps the selected actor and the live entry permission",()=>
        {
            var v=Page();
            string? Read()=>BattleObservation.Describe(v,99,103,-1);
            Assert(Read() is {} s&&s.Contains("battleUnitId=103")&&s.Contains("3/3")&&s.Contains("deploy_reserve")&&
                s.Contains("omit x/y")&&!s.Contains("battleUnitId=111"),"The reserve tip lost its selected unit.");
            foreach(bool? state in new bool?[]{false,null})
            {
                v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].EntryAvailable=state;
                Assert(Read()?.Contains("deploy_reserve")!=true,"An unknown or closed entry was recommended.");
            }
        });

        // Use an ordered queue where sorting the IDs would misidentify its first unit.
        EmpireCompleteHumanView Ordered()
        {
            var v=Page();
            v.Meta.SeatObservationSequence=7;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(5);
            var b=v.Military.ActiveBattles.Single();
            b.ViewerBattleSlot=0;
            b.ArenaSize=3;
            b.Report.SimulationBattleState=b.BattleState;
            b.ViewerTurn.OwnGroupRole="Attacker";
            b.ViewerTurn.OwnReserveQueuesComplete=true;
            b.ViewerTurn.AutoDeploy=false;
            var q=b.ViewerTurn.OwnReserves[0];
            q.Units=[103,101,102];
            q.Reorderable=[103,101,102];
            foreach(var row in b.Report.Units.Where(x=>q.Units.Contains(x.BattleUnitGuid)))
            {
                row.ArmyGuid=45;
                row.DefinitionName="Synthetic";
                row.HealthRatio=1;
                row.TileIndex=row.Column=1;
                row.Row=0;
                row.BattleUnitState=row.BattleUnitGuid==103?"Deploying":"Reserve";
            }
            return v;
        }

        static string Roster(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"military","battle:99:roster");
        static BattleReportUnitDto Member(EmpireCompleteHumanView v,ulong id)=>
            v.Military.ActiveBattles.Single().Report.Units.Single(x=>x.BattleUnitGuid==id);
        static string Inspect(EmpireCompleteHumanView v,ulong id)
        {
            var result=LiveBattleCellPanel.ReadAsync(v,1,v.Meta.Turn,$"battle:99:unit:{id}",null,
                (_,_)=>throw new InvalidOperationException("Reserve inspection requested a cursor."),default).GetAwaiter().GetResult();
            Assert(result.Succeeded && result.AuditedActions.Count==0,"An own reserve was not a read-only observation.");
            return result.Feedback;
        }

        const string front="Position 1 shows Deploying.";
        const string queueOnly="Entry is checked for the queue.";
        run("Reserve choice separates the front from ID-sorted candidates and a second queue",()=>
        {
            var v=Ordered();
            var panel=Roster(v);
            string group=panel.Split('\n').Single(line=>line.Contains("1=103  2=101  3=102"));
            string single=panel.Split('\n').Single(line=>line.Contains("1=111"));
            Assert(group.Contains("Entry available=True (queue check only).") && group.Contains(front) &&
                !single.Contains(front) && !single.Contains("queue check only") &&
                panel.Contains("Reserve candidates sorted by ID (game checks each unit) 101 102 103 111") &&
                panel.Contains("a different position 1..3"),"Queue state was inferred from ID order or a second party.");
            v.Military.ActiveBattles[0].ViewerTurn.OwnReserves.Reverse();
            Assert(Roster(v).Split('\n').Contains(group),"A different queue took the front marker.");
        });

        run("Reserve choice local unit reading keeps the exact actor and no position as a substitute ID",()=>
        {
            var v=Ordered();
            string s=Inspect(v,102);
            Assert(s.Contains("battleUnitId=102 Reserve") && s.Contains("position 3/3") && s.Contains(queueOnly) &&
                s.Contains("deploy_reserve") && s.Contains("omit x/y") && s.Contains("a different position in 1..3") &&
                !s.Contains("103") && !s.Contains("111") && s.Length<=320,"A non-front selection was changed or overstated.");
            Assert(Inspect(v,103).Contains("position 1/3") && !Inspect(v,111).Contains(queueOnly),
                "The other queue inherited this queue's entry reading.");
            var args=new Dictionary<string,string>{{"battleId","99"},{"battleUnitId","102"},{"action",TacticalRules.Deploy}};
            GameActionCommandDto? Choose()=>SimulationOrderToolHandler.TranslateToBridgeCommand("reserve","battle_command",args,v).Cmd;
            var command=Choose();
            Assert(command!=null && command.Parameters["target"]=="reserve:103,101,102" &&
                TacticalGuard.Resolve(v,command.Parameters) is {Unit:102,ReservePosition:0,To:-1},"The explicit choice lost its ordered queue.");
            args["battleUnitId"]="3";
            Assert(Choose()==null,"A position was substituted for a battle unit ID.");
            args["battleUnitId"]="102";
            args["position"]="1";
            Assert(Choose()==null,"A reserve entry accepted a queue position.");
            args["action"]=TacticalRules.Reorder;
            Assert(Choose()?.Parameters["reservePosition"]=="1","A distinct position was blocked.");
            args["position"]="3";
            Assert(Choose()==null,"Reordering to the current slot was accepted.");
            v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].Units=[102,103,101];
            Assert(TacticalGuard.Resolve(v,command!.Parameters)==null && !Roster(v).Contains(front),
                "An old order or a stale front marker survived reordering.");
        });

        run("Reserve choice does not infer a front state from incomplete or conflicting observations",()=>
        {
            Action<EmpireCompleteHumanView>[] missing=[
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.WorldSeed=3,
                v=>v.Meta.EmpireGuid=0,v=>v.Meta.LoadId="",v=>v.UnavailableSections.Add("Military"),
                v=>v.Military.ActiveBattles[0].ViewerBattleSlot=1,v=>v.Military.ActiveBattles[0].NativeBattleIndex=0,
                v=>v.Military.ActiveBattles.Add(new(){BattleGuid=90,ViewerBattleSlot=0}),
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=null,
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnReserveQueuesComplete=false,
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].EntryAvailable=null,
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].Units.Add(111),
                v=>v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0].Units.Add(102),
                v=>v.Military.ActiveBattles[0].EmpirePlayingIndex=2,
                v=>v.Military.ActiveBattles[0].Report.Warnings.Add("Synthetic"),
                v=>Member(v,103).IsVisibleToViewer=false,v=>Member(v,103).IsDead=true,
                v=>Member(v,103).EmpireIndex=2,v=>Member(v,103).IsUndeployed=false,
                v=>Member(v,101).UnitGuid=Member(v,103).UnitGuid,
                v=>Member(v,103).BattleUnitState="Reserve",v=>Member(v,102).BattleUnitState="Deploying"];
            foreach(var change in missing)
            {
                var v=Ordered();
                change(v);
                Assert(!Roster(v).Contains(front),"An unverified front was presented as Deploying.");
            }
        });

        run("Reserve choice keeps permission, reorderability and historical wording separate",()=>
        {
            var v=Ordered();
            var q=v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0];
            q.Reorderable.Remove(102);
            Assert(!Inspect(v,102).Contains("reorder_reserve") && Inspect(v,102).Contains(queueOnly),
                "Reorder permission was inferred from entry permission.");
            q.Reorderable.Add(102);
            foreach(bool? permission in new bool?[]{false,null})
            {
                q.EntryAvailable=permission;
                string s=Inspect(v,102);
                Assert(!s.Contains(queueOnly) && !s.Contains("deploy_reserve") && s.Contains("reorder_reserve") &&
                    Inspect(v,111).Contains("deploy_reserve") && !Roster(v).Contains(front),
                    "An unknown or revoked permission crossed queues.");
            }
            q.EntryAvailable=true;
            v.Meta.BridgeVersion="0.6.19";
            Assert(!Inspect(v,102).Contains(queueOnly) && !Roster(v).Contains("queue check only") &&
                Roster(v).Contains("Reserve candidates (entry subject to the game)"),"Legacy rendering changed.");
        });

        run("Reserve choice requires the chosen unit's own deployment for player confirmation",()=>
        {
            var a=Ordered();
            var request=TacticalRules.Select(a,99,102,-1,TacticalRules.Deploy);
            Assert(request!=null,"Explicit non-front unit was filtered out.");
            var cmd=new GameActionCommandDto{ActionId="sample-deploy",ActionType="battle_tactical",
                Parameters=TacticalRules.Bind(request!,TacticalRules.Deploy)};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderBattleUnitConfirmDeployment",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            EmpireCompleteHumanView Returned(ulong id)
            {
                var z=Ordered();
                z.Meta.SandboxFrame++;
                z.Meta.SeatObservationSequence++;
                z.Meta.CapturedAtUtc=z.Meta.CapturedAtUtc.AddSeconds(1);
                var row=Member(z,id);
                row.BattleUnitState="Deployed";
                row.IsUndeployed=false;
                var q=z.Military.ActiveBattles[0].ViewerTurn.OwnReserves[0];
                q.Units.Remove(id);
                q.Reorderable.Remove(id);
                q.EntryAvailable=false;
                return z;
            }
            OrderOutcomeKind Read(EmpireCompleteHumanView z)=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,z).Outcome;
            Assert(Read(Returned(103))==OrderOutcomeKind.PendingOrUnverified &&
                Read(Returned(102))==OrderOutcomeKind.Applied,"An entry was credited to the wrong member.");
            var other=Returned(102);
            Member(other,102).UnitGuid++;
            Assert(Read(other)==OrderOutcomeKind.PendingOrUnverified,"A replacement unit confirmed the order.");
            ticket.PostOrderResponseValue=null;
            Assert(Read(Returned(102))==OrderOutcomeKind.PendingOrUnverified,"An incomplete ticket confirmed the order.");
        });
    }
}
