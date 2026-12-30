using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class SR36RouteLifetimeTests
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException(message);
    }

    private sealed class Case : IDisposable
    {
        private readonly string root=Directory.CreateTempSubdirectory("sr36routes-").FullName;
        private readonly ArenaMatchConfig config;
        public MatchTelemetryRecorder Recorder { get; private set; }
        public string Log=>Path.Combine(Recorder.RunDirectory,"settlement_route_observations.jsonl");
        public string Audit=>Path.Combine(Recorder.RunDirectory,"action_audit.jsonl");
        public Case()
        {
            config=new ArenaMatchConfig { RunName="routes",RunsOutputDirectory=root,MaxTurns=12 };
            Recorder=new MatchTelemetryRecorder(config);
            Recorder.UpdateGameMetadata(new GameOverviewDto { GameId="game",LoadId="load",Turn=7,
                WorldWidth=10,WorldHeight=10,NumberOfMajorEmpires=4,PluginVersion=ArenaRelease.Current });
            Opening(7);
        }
        public void Dispose()=>Directory.Delete(root,true);

        public static EmpireCompleteHumanView View(int turn,int? destination=null) => new()
        {
            Meta=new() { GameId="game",LoadId="load",EmpireIndex=1,Turn=turn,SandboxFrame=turn*10,
                WorldWidth=10,WorldHeight=10,NumberOfMajorEmpires=4,IsAlive=true,BridgeVersion=ArenaRelease.Current },
            Military=new() { OwnArmies=[new() { ArmyGuid=7001,OwnerEmpireIndex=1,TileIndex=0,
                GoToDestinationTileIndex=destination,OwnCondition=new(){HasGoToAction=destination.HasValue} }] }
        };

        public EmpireCompleteHumanView Opening(int turn,int? destination=null,string? status=null)
        {
            var view=View(turn,destination);
            if(status!=null)view.Settlements.Add(new(){SettlementGuid=31,TileIndex=2,Status=status});
            var dir=Directory.CreateDirectory(Path.Combine(Recorder.RunDirectory,"operator_control")).FullName;
            var hash=PlayerControlAudit.HashViews(new Dictionary<int,EmpireCompleteHumanView>{{1,view}});
            File.WriteAllText(Path.Combine(dir,$"turn_{turn:D4}.json"),JsonSerializer.Serialize(new {
                Recorder.RunId,view.Meta.GameId,view.Meta.LoadId,Turn=turn,view.Meta.SandboxFrame,ArchiveSeatSha256=hash
            }));
            Recorder.RecordEmpireHumanView(turn,1,view);
            return view;
        }

        public void Order(string id,int turn=7,int tile=2,string kind="goto_and_settle",bool applied=false,int? frame=null)
        {
            string name=kind switch { "goto_and_settle"=>"OrderGoToAndSettle","move_army"=>"OrderGoTo",
                "cancel_army_movement"=>"OrderCancelArmyMovement","found_outpost"=>"OrderArmySettle",_=>throw new ArgumentException(kind) };
            var command=new GameActionCommandDto { ActionId=id,ActionType=kind,Parameters=new() { ["armyGuid"]="7001" } };
            if(kind!="cancel_army_movement")command.Parameters["tileIndex"]=tile.ToString();
            if(kind is "goto_and_settle" or "found_outpost")command.Parameters["convertIntoCity"]="false";
            var ticket=new GameActionResultDto { ActionId=id,ActionType=kind,OrderType=name,Succeeded=true,
                OrderResponse="Valid", PostOrderResponse="Valid",PostOrderResponseValue=1,ValidationFrame=frame??turn*10+1,
                OutcomeKind=applied?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified };
            Recorder.RecordActionExecution(turn,1,1,new GameActionBatchRequest{Commands=[command]},
                new GameActionBatchResponse{Results=[ticket]},round:1,subPhaseIndex:1,phaseKind:"Interactive",
                toolCallId:"call-"+id,receiptId:"receipt-"+id);
        }

        public SettlementRoutes.Reading[] Read()=>File.ReadLines(Log)
            .Select(x=>JsonSerializer.Deserialize<SettlementRoutes.Reading>(x)!).ToArray();

        public void Resume()
        {
            var previous=File.ReadAllBytes(Audit);
            byte[]? history=File.Exists(Log)?File.ReadAllBytes(Log):null;
            Recorder=new MatchTelemetryRecorder(config,resumeRunDirectory:Recorder.RunDirectory);
            Check(File.ReadAllBytes(Audit).SequenceEqual(previous),"Recovery rewrote action history.");
            Check(history==null?!File.Exists(Log):File.ReadAllBytes(Log).SequenceEqual(history),"Recovery duplicated route observations.");
        }
    }

    public static void Register(Action<string,Action> run)
    {
        run("SR36 T96 direct outpost at a different tile retires the earlier march through resume",()=>
        {
            using var c=new Case();
            c.Order("travel");
            c.Opening(8,2);
            c.Order("built-elsewhere",turn:8,tile:3,kind:"found_outpost",applied:true);
            var e=c.Read();
            var audit=File.ReadLines(c.Audit).Select(x=>JsonSerializer.Deserialize<ActionAuditLine>(x)!).ToArray();
            Check(e is [{State:"InTransit"},{State:"Superseded",CauseAction:"built-elsewhere",CurrentTile:3}] &&
                e[1].Order.Target==2 && e[1].Order.Hash==audit[0].Hash && e[1].CauseHash==audit[1].Hash &&
                audit[0].Outcome==OrderAudit.Pending,"An alternate site left a stale route or credited the original target.");
            c.Resume();
            var v=c.Opening(9,2);
            var msg=c.Recorder.SettlementProgress(v,1,9);
            Check(msg.Contains("Superseded") && msg.Contains("outpost at (3,0)") && !msg.Contains("InTransit") &&
                c.Read().Length==2 && c.Recorder.SettlementProgress(v,0,9)=="","Recovered route or viewer was wrong.");
        });
        run("SR36 only an applied, bound, different outpost closes a previous march without frame data",()=>
        {
            foreach(var variant in new[]{"applied","same-target","same-turn","invalid-tile","other-seat","other-load",
                                         "other-army","rejected","incomplete","timeout","city","wrong-type","flagged"})
            {
                var routes=new SettlementRoutes();
                var a=new ActionAuditLine{Turn=94,EmpireIndex=1,ActionId="original",ActionType="goto_and_settle",OrderType="OrderGoToAndSettle",
                    Outcome=OrderAudit.Pending,Succeeded=true,PostOrderResponse="Valid",PostOrderResponseValue=1,Hash=new string('a',64),
                    Parameters=new(){{"armyGuid","1861"},{"tileIndex","1895"},{"convertIntoCity","false"}}};
                routes.Accept(a,"game","load");
                var b=new ActionAuditLine{Turn=variant=="same-turn"?94:96,EmpireIndex=variant=="other-seat"?2:1,ActionId="direct",
                    ActionType=variant=="wrong-type"?"move_army":"found_outpost",OrderType="OrderArmySettle",
                    Outcome=variant=="rejected"?OrderAudit.Pending:OrderAudit.Applied,Succeeded=true,OrderResponse="Valid",
                    PostOrderResponse="Valid",PostOrderResponseValue=variant=="incomplete"?null:1,Hash=new string('b',64),
                    IsTimeout=variant=="timeout",FailureCode=variant=="flagged"?"Refused":null,
                    Parameters=new(){{"armyGuid",variant=="other-army"?"3625":"1861"},
                        {"tileIndex",variant=="same-target"?"1895":variant=="invalid-tile"?"-1":"1818"},
                        {"convertIntoCity",variant=="city"?"true":"false"}}};
                var rows=routes.Accept(b,"game",variant=="other-load"?"other":"load");
                Check(variant=="applied" ? rows is [{State:"Superseded",CurrentTile:1818}] && routes.ObservedSeats(97).Length==0 :
                    rows.Count==0 && routes.ObservedSeats(97).Length==1,"Order evidence scope failed for "+variant);
            }
        });
        run("SR36 route cancellation persists immediately and reaches only the next matching opening",()=>
        {
            using var c=new Case();
            c.Order("pending");
            c.Order("cancel",kind:"cancel_army_movement",applied:true,frame:72);
            var events=c.Read();
            var hashes=File.ReadLines(c.Audit).Select(x=>JsonSerializer.Deserialize<ActionAuditLine>(x)!).ToArray();
            Check(events is [{State:"Cancelled",CauseAction:"cancel"}] && events[0].Order.Hash==hashes[0].Hash &&
                events[0].CauseHash==hashes[1].Hash && hashes[0].Outcome==OrderAudit.Pending,
                "Cancellation must bind both the original and deciding tickets.");
            c.Resume();
            var next=c.Opening(8,2);
            string Progress()=>c.Recorder.SettlementProgress(next,1,8);
            Check(Progress().Contains("Cancelled") && !Progress().Contains("InTransit") &&
                c.Recorder.SettlementProgress(next,0,8)=="","Cancellation disappeared or crossed seats.");
            next.Meta.LoadId="reload";
            Check(Progress()=="","Cancellation crossed a load.");
            Check(c.Recorder.SettlementProgress(c.Opening(9,2),1,9)=="" && c.Read().Length==1,"Repeated a terminal event.");
        });
        run("SR36 route pending requests retain separate identities and applied movement supersedes only open routes",()=>
        {
            using var c=new Case();
            c.Order("route-a");
            c.Order("route-b",tile:3,frame:72);
            c.Order("uncertain-cancel",kind:"cancel_army_movement",frame:73);
            Check(!File.Exists(c.Log),"Pending tickets cannot certify another route's cancellation.");
            c.Opening(8,3);
            var events=c.Read();
            Check(events.Length==2 && events.Single(x=>x.Order.Action=="route-a").State=="RouteChanged" &&
                events.Single(x=>x.Order.Action=="route-b").State=="InTransit","Pending route overwritten.");
            c.Order("new-route",8,4,"move_army",true);
            Check(c.Read().Last() is {State:"Superseded",CauseAction:"new-route",Order.Action:"route-b"},
                "Applied move failed to close its predecessor.");
            c.Resume();
            var v=c.Opening(9,2);
            Check(c.Recorder.SettlementProgress(v,1,9).Contains("Superseded") && c.Read().Length==3,
                "Changed route revived on restart.");
        });
        run("SR36 route recovery replays verified openings and preserves unknown and unfinished sites",()=>
        {
            using var c=new Case();
            c.Order("route");
            c.Opening(8);
            c.Resume();
            c.Opening(9,status:"BeingSettled");
            c.Resume();
            c.Opening(10,status:"Camp");
            c.Resume();
            c.Resume();
            c.Opening(11,2);
            Check(c.Read().Select(x=>x.State).SequenceEqual(["Unknown","SettlementStarted","SiteObserved"]),
                "An uncertain observation closed a route or an observed site reopened.");
        });
        run("SR36 route recovery rejects archived player data inconsistent with operator evidence",()=>
        {
            using var c=new Case();
            c.Order("route");
            c.Opening(8,2);
            var path=Path.Combine(c.Recorder.RunDirectory,"turns","turn_0008","empire_1","human_view.json.gz");
            MatchTelemetryRecorder.WriteGzipJson(path,Case.View(8,3));
            bool rejected=false;
            try { c.Resume(); }
            catch (InvalidDataException ex) { rejected=ex.Message.Contains("archived player opening"); }
            Check(rejected,"Stale or replaced player archive passed the opening hash check.");
        });
        run("SR36 untrusted route labels cannot certify settlement and stale actions cannot cancel a newer request",()=>
        {
            using var c=new Case();
            c.Order("route",frame:74);
            c.Order("stale",kind:"cancel_army_movement",applied:true,frame:72);
            Check(!File.Exists(c.Log),"Earlier validation frame closed a later route.");
            c.Opening(8,2);
            var fake=c.Read().Single() with { State="SiteObserved" };
            File.WriteAllText(c.Log,JsonSerializer.Serialize(fake)+Environment.NewLine);
            c.Resume();
            c.Opening(9,2);
            Check(c.Read().Last() is {Turn:9,State:"InTransit"},"Trusted an unverified settlement claim.");
        });
    }
}
