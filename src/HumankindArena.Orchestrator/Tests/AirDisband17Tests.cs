using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAirDisband17Tests(Action<string,Action> Run)
    {
        const ulong large=9007199254740993UL;
        const string destroying="SimulationEvent_SquadronDestroying", resized="SimulationEvent_SquadronSizeChanged";
        static EmpireCompleteHumanView Frame(params ulong[] source)
        {
            var v=FieldView(3);
            v.Meta.IsAlive=true;
            v.Military.OwnArmies.Clear();
            v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            foreach (var s in v.Military.OwnSquadrons)s.SquadronState="Idle";
            var first=v.Military.OwnSquadrons[0];
            if (source.Length==0)v.Military.OwnSquadrons.RemoveAt(0);
            else
            {
                first.UnitCount=source.Length;
                first.Units=source.Select(id=>new UnitCompleteState{UnitGuid=id,DefinitionName="Member",HealthRatio=1}).ToList();
            }
            return v;
        }
        static Dictionary<string,string> Args(string? units)
        {
            var args=new Dictionary<string,string>{{"op","disband"},{"squadronId","700"}};
            if (units!=null)args.Add("units",units);
            return args;
        }
        static GameActionCommandDto? Select(EmpireCompleteHumanView v,string? units,Action<Dictionary<string,string>>? edit=null)
        {
            var args=Args(units);edit?.Invoke(args);
            return SimulationOrderToolHandler.TranslateToBridgeCommand("air-removal","air_command",args,v).Cmd;
        }
        static GameActionResultDto Receipt(EmpireCompleteHumanView v,GameActionCommandDto cmd,params ulong[] ids)
        {
            int n=v.Military.OwnSquadrons[0].UnitCount;
            return new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderDisbandUnits",Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",ObservedDisband=new(){OrderType="OrderDisbandUnits",
                GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,ViewerEmpireIndex=3,Turn=v.Meta.Turn,ActionId=cmd.ActionId,
                SquadronGuid=700,TileIndex=0,RemovedUnitGuids=ids,UnitsBefore=n,UnitsRemaining=n==ids.Length?null:n-ids.Length,
                SquadronEvent=n==ids.Length?destroying:resized}};
        }
        static bool Applied(EmpireCompleteHumanView v,EmpireCompleteHumanView w,GameActionCommandDto cmd,GameActionResultDto proof)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,proof,v,w).Outcome==OrderOutcomeKind.Applied;

        Run("Air disband requires one displayed own squadron and an explicit selection",()=>
        {
            var v=Frame(71,large);
            var panel=EnginePanelInspector.InspectPanel(v,"military","squadron:700");
            Assert(panel.Contains("op=disband squadronId=700") && panel.Contains($"[71, {large}]") &&
                !panel.Contains("unitId=73"),"Missing or mixed air roster.");
            foreach (string? bad in new string?[]{null,"","0","71,71","71,,72","73","71,73","-1","7.1","1","all"})
                Assert(Select(v,bad)==null,"Accepted an implicit, malformed or unrelated selection.");
            foreach (string field in new[]{"x","y","tileIndex","targetSquadronId","unitId","enabled","armyId","targetId"})
                Assert(Select(v,"71",a=>a[field]="1")==null,"Unexpected selection field "+field);
            Assert(Select(v,"71",a=>a["op"]="disband_all")==null && Select(v,"71",a=>a["squadronId"]="701")==null,
                "Changed to a different command or parent.");
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                a=>a.Meta.EmpireIndex=1,a=>a.Meta.IsAlive=false,a=>a.Meta.LoadId="",a=>a.Military.OwnSquadrons[0].TileIndex=-1,
                a=>a.Military.OwnSquadrons[0].OwnerEmpireIndex=2,a=>a.Military.OwnSquadrons[0].IsLockedByBattle=true,
                a=>a.Military.OwnSquadrons[0].SquadronState="OnMission",a=>a.Military.OwnSquadrons[0].OwnRosterVerified=false,
                a=>a.Military.OwnSquadrons[0].UnitCount++,a=>a.Military.OwnSquadrons[1].Units[0].UnitGuid=71,
                a=>a.Military.OwnSquadrons[1].SquadronGuid=700,a=>a.Military.OwnArmies.Add(new(){ArmyGuid=33,
                    OwnerEmpireIndex=3,UnitsTotalCount=1,Units={new(){UnitGuid=71}}})})
            {
                var w=Frame(71,large);change(w);
                Assert(Select(w,"71")==null,"Unverified source allowed.");
            }
            v.Military.OwnSquadrons[0].SquadronState="Patrolling";
            var cmd=Select(v,$"{large},71");
            Assert(cmd?.ActionType=="disband_air_units" && cmd.Parameters.Count==2 &&
                cmd.Parameters["squadronGuid"]=="700" && cmd.Parameters["unitGuids"]==$"{large},71",
                "Explicit air selection changed.");
        });

        Run("Air disband distinguishes removal of some, every or the last member using real event types",()=>
        {
            foreach ((ulong[] members,ulong[] removed,ulong[] left) in new (ulong[],ulong[],ulong[])[]{
                ([71,72,large],[large,71],[72]),([71,large],[large,71],[]),([large],[large],[])})
            {
                var v=Frame(members);var w=Frame(left);w.Meta.SandboxFrame++;
                var cmd=Select(v,string.Join(",",removed))!;
                var proof=JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(Receipt(v,cmd,removed)))!;
                Assert(PlayerViewBoundary.MatchesDisband(3,v.Meta.Turn,cmd,proof) && Applied(v,w,cmd,proof),
                    "Unambiguous selected-unit removal unconfirmed.");
                proof.ObservedDisband.SquadronEvent=left.Length==0?resized:destroying;
                Assert(!Applied(v,w,cmd,proof),"Wrong formation event passed.");
                proof.ObservedDisband=null;
                Assert(!Applied(v,w,cmd,proof),"A ticket or missing squadron alone confirmed removal.");
            }
        });

        Run("Air disband rejects another seat, lifecycle, parent, ticket or transferred unit",()=>
        {
            var v=Frame(71,72);var cmd=Select(v,"71")!;
            var w=Frame(72);w.Meta.SandboxFrame++;
            foreach (Action<OwnDisbandReceiptDto> mutation in new Action<OwnDisbandReceiptDto>[]{
                r=>r.ViewerEmpireIndex=1,r=>r.Turn++,r=>r.OrderType="OrderDisbandSquadron",r=>r.ActionId="other",
                r=>r.SquadronGuid=701,r=>r.ArmyGuid=700,r=>r.ReleaseType="Disbanded",r=>r.SquadronEvent=null,
                r=>r.RemovedUnitGuids=[72],r=>r.UnitsRemaining=null,r=>r.UnitsBefore=3})
            {
                var t=Receipt(v,cmd,71);mutation(t.ObservedDisband);
                Assert(!PlayerViewBoundary.MatchesDisband(3,v.Meta.Turn,cmd,t) && !Applied(v,w,cmd,t),
                    "Accepted a mismatched air receipt.");
            }
            foreach (Action<GameActionResultDto> mutation in new Action<GameActionResultDto>[]{
                t=>t.ObservedDisband.GameId="other",t=>t.ObservedDisband.LoadId="other",t=>t.ObservedDisband.TileIndex=1,
                t=>t.Succeeded=false,t=>t.IsTimeout=true,t=>t.PostOrderResponse="Invalid",t=>t.OrderType="OrderDisbandSquadron"})
            {
                var t=Receipt(v,cmd,71);mutation(t);
                Assert(!Applied(v,w,cmd,t),"Unbound ticket confirmed an air removal.");
            }
            foreach (Action<EmpireCompleteHumanView> mutation in new Action<EmpireCompleteHumanView>[]{
                a=>a.Meta.SandboxFrame--,a=>a.Meta.Turn++,a=>a.Meta.LoadId="other",a=>a.Meta.GameId="other",
                a=>a.Meta.EmpireIndex=2,a=>a.Military.OwnSquadrons.Clear(),a=>a.UnavailableSections.Add("Domain9.Military"),
                a=>a.Military.OwnSquadrons[0].TileIndex=1,a=>a.Military.OwnSquadrons[0].OwnRosterVerified=false,
                a=>a.Military.OwnSquadrons[0].Units[0].UnitGuid=79,a=>a.Military.OwnSquadrons[1].Units[0].UnitGuid=71,
                a=>a.Military.OwnSquadrons[1].Units[0].UnitGuid=72,a=>a.Military.OwnArmies.Add(
                    new(){ArmyGuid=33,OwnerEmpireIndex=3,UnitsTotalCount=1,Units={new(){UnitGuid=71}}})})
            {
                var z=Frame(72);z.Meta.SandboxFrame++;mutation(z);
                Assert(!Applied(v,z,cmd,Receipt(v,cmd,71)),"Inconsistent roster accepted.");
            }
            var full=Select(v,"72,71")!;
            var gone=Frame();gone.Meta.SandboxFrame++;
            Assert(!Applied(v,w,full,Receipt(v,full,72,71)) && !Applied(v,gone,full,Receipt(v,full,71,72)),
                "Source still present or order changed.");
        });

        Run("Air disband posts once and observes a newer roster without posting a fallback",()=>
        {
            var v=Frame(71,72);var w=Frame(72);w.Meta.SandboxFrame++;
            foreach (var frame in new[]{v,w})PlayerViewBoundary.Check(frame,3,v.Meta.GameId,v.Meta.Turn);
            var cmd=Select(v,"71")!;
            var script=new ScriptedObservations();
            script.Add(new GameActionBatchResponse{EmpireIndex=3,Turn=v.Meta.Turn,TotalCommands=1,SucceededCount=1,
                Results=[Receipt(v,cmd,71)]});
            script.Add(v);script.Add(w);
            using var bridge=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId});
            bridge.BindPlayerTurn(v.Meta.Turn);
            var ctx=new ToolSessionContext(v.Meta.Turn,3,new ArenaMatchConfig(),bridge,null!,null!);
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id=cmd.ActionId,Name="air_command"},
                TurnToolCatalog.AllSpecs["air_command"],Args("71"),v,default).GetAwaiter().GetResult();
            Assert(result.Succeeded && result.AuditedActions.Single().Res.OutcomeKind==OrderOutcomeKind.Applied &&
                result.AuditedActions.Single().Cmd.ActionType=="disband_air_units" &&
                script.Requests.Count(r=>r.StartsWith("POST "))==1 && script.Requests.Count(r=>r.StartsWith("GET "))==2,
                result.Feedback);
            var journal=PlayerOrderObservation.Capture(3,v.Meta.Turn,v,result)!;
            Assert(journal.Input.GetRawText().Contains("700") && !journal.Input.GetRawText().Contains("701"),
                "Unrelated squadron appeared in journal.");
        });
    }
}
