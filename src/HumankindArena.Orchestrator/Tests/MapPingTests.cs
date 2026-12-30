using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapPingTests(Action<string,Action> Run)
    {
        static PlayerPingDto Pin(int source,int viewer=1,int tile=0,string label="Defense",string incarnation="original")=>
            new(){SourceEmpireIndex=source,TileIndex=tile,Content=label,
                Reference=PlayerPingScope.Reference("g","l",12,viewer,7,source,tile,label,incarnation)};
        static EmpireCompleteHumanView World(int seat=1,int f=25)
        {
            var v=FieldView(seat);
            int peer=(seat+1)%4;
            var m=v.Meta;
            m.EmpireIndex=seat;m.NumberOfMajorEmpires=4;m.IsAlive=true;m.BridgeVersion=ArenaRelease.Current;
            m.GameId="g";m.LoadId="l";m.Turn=12;m.SandboxFrame=f;m.WorldWidth=9;m.WorldHeight=5;
            m.SeatObservationSequence=f;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(f);
            m.KnownFameStandings=[new(){EmpireIndex=seat,IsSelf=true},new(){EmpireIndex=peer}];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=peer,OtherIsAlive=true,DiplomaticState="Peace"}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=3,VisibilityState="LiveVisible"},
                new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=3,VisibilityState="ExploredFogged"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=peer}];
            v.Map.MapPings=new(){ViewerEmpireIndex=seat,GameId="g",LoadId="l",Turn=m.Turn,Frame=m.SandboxFrame,
                Contents=["Defense","Offense","Desire"],TargetFilters=["TileOwner","Allies","AllMajorEmpires"],
                Items=[Pin(peer,seat),Pin(seat,seat,1)]};
            return v;
        }

        static GameActionCommandDto? Make(EmpireCompleteHumanView v,Dictionary<string,string> args) =>
            Orders.TranslateToBridgeCommand("pin1","map_ping",args,v).Cmd;
        static GameActionCommandDto? Dismiss(EmpireCompleteHumanView v,string op,string token) =>
            Make(v,new(){{"op",op},{"reference",token}});
        static GameActionResultDto Ticket(GameActionCommandDto c,string name)=>new(){
            ActionId=c.ActionId,ActionType=c.ActionType,Succeeded=true,OrderType=name,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
        static bool Applied(EmpireCompleteHumanView a,EmpireCompleteHumanView b,GameActionCommandDto c,GameActionResultDto r)=>
            Orders.PingReceipt(a.Meta.EmpireIndex,c,r,a,b).Outcome==OrderOutcomeKind.Applied;

        Run("Map messages. All viewer and source pairs, signed high bit and independent acknowledgement",()=>
        {
            foreach(int count in new[]{4,32})
                for(int viewer=0;viewer<count;viewer++)for(int source=0;source<count;source++)
                {
                    int bit=1<<viewer,other=1<<((viewer+1)%count);
                    bool Read(bool known,int target,int ack)=>PlayerPingScope.Inbox(viewer,source,count,known,target,ack);
                    Assert(Read(true,bit,other) && Read(true,-1,0) && Read(true,bit,bit)==(source==viewer) &&
                        Read(false,bit,0)==(source==viewer) && Read(true,other,0)==(source==viewer),
                        "A message crossed a receipt or known-source boundary.");
                }
            Assert(!PlayerPingScope.Inbox(32,1,33,true,-1,0) && !PlayerPingScope.Inbox(-1,0,4,true,-1,0) &&
                !PlayerPingScope.Inbox(1,4,4,true,-1,0),"A malformed bit position aliased another seat.");
        });
        Run("Map messages. No indices, recipient sets or foreign activity in the reference or panel",()=>
        {
            var references=new HashSet<string>();
            for(int seat=0;seat<4;seat++)
            {
                var v=World(seat);var board=v.Map.MapPings;
                var item=board.Items.First();string panel=MapPingPanel.Read(v);
                Assert(PlayerPingScope.Scoped(v) && MapPingPanel.Available(v) && panel.Contains(item.Reference) &&
                    panel.Contains("op=withdraw") && panel.Contains("op=acknowledge") &&
                    !panel.Contains("PingIndex") && references.Add(item.Reference),"A reference or menu was reused across seats.");
                string json=JsonSerializer.Serialize(board);
                foreach(string key in new[]{"PoolAllocationIndex","AcknowlegdeEmpireBits","TargetEmpireBits","PingIndex","incarnation"})
                    Assert(!json.Contains(key),"Native private pin data escaped.");
                Assert(PlayerPingScope.Opaque(item.Reference) && item.Reference!=Pin((seat+1)%4,seat,incarnation:"other").Reference &&
                    !PlayerPingScope.Opaque("7") && !PlayerPingScope.Opaque(item.Reference.ToUpperInvariant()),
                    "Reference failed to bind the lifetime, or a raw index passed.");
                var stale=World(seat);stale.Map.MapPings.ViewerEmpireIndex=(seat+1)%4;
                Assert(!PlayerPingScope.Scoped(stale) && !MapPingPanel.Read(stale).Contains(item.Reference),"A foreign board rendered.");
            }
        });
        Run("Map messages. Reject partial views, forged fields and duplicate or unobserved locations",()=>
        {
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Map.HexTilesIncluded=false,v=>v.Map.ExploredHexTiles.Clear(),
                v=>v.Map.ExploredHexTiles[0].VisibilityState="Unexplored",
                v=>v.Map.ExploredHexTiles[0].VisibilityState="Visible",
                v=>v.Map.ExploredHexTiles[0].Row=1,v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]),
                v=>v.Map.MapPings.Items[0].TileIndex=99,v=>v.Map.MapPings.Items[0].TileIndex=null,
                v=>v.Map.MapPings.Items[0].Reference="raw_index",v=>v.Map.MapPings.Items[0].SourceEmpireIndex=3,
                v=>v.Map.MapPings.Items[0].Content="Count",v=>v.Map.MapPings.Items.Add(Pin(2,incarnation:"next")),
                v=>v.Map.MapPings.Items[0].Reference=v.Map.MapPings.Items[1].Reference,
                v=>v.Map.MapPings.LoadId="old",v=>v.Map.MapPings.GameId="new",v=>v.Map.MapPings.Frame++,
                v=>v.Map.MapPings.Turn--,v=>v.Map.MapPings.ViewerEmpireIndex=2,
                v=>v.Diplomacy.MajorRelations.Clear(),v=>v.Meta.KnownFameStandings.RemoveAt(1)})
            {
                var v=World();change(v);
                Assert(!PlayerPingScope.Scoped(v) && !MapPingPanel.Available(v),"Unverified menu accepted.");
            }
            var old=World();old.Map.MapPings=null;
            Assert(PlayerPingScope.Scoped(old) && !MapPingPanel.Available(old),"An absent board opened a tool.");
        });
        Run("Map messages. Explicit owner, audience, unchanged placement, no implicit replacement or defaults",()=>
        {
            var a=World();
            var args=new Dictionary<string,string>{{"op","create"},{"x","0"},{"y","0"},{"content","Offense"},{"targetFilter","TileOwner"}};
            Assert(Make(a,args)==null,"The owner was inferred.");
            args["expectedOwner"]="3";Assert(Make(a,args)==null,"A different owner was targeted.");
            args["expectedOwner"]="2";
            var c=Make(a,args)!;
            Assert(c.ActionType=="create_map_ping" && c.Parameters.Count==4 && c.Parameters["tileIndex"]=="0" &&
                c.Parameters["expectedOwner"]=="2" && Orders.ValidateAgainstLiveState(c,a)==null,
                "Explicit zero or observed recipient lost.");
            a.Map.ExploredTerritories[0].OwnerEmpireIndex=3;
            Assert(Orders.ValidateAgainstLiveState(c,a)!=null,"Changed ownership ignored.");
            a.Map.ExploredTerritories[0].OwnerEmpireIndex=2;args["x"]="1";
            Assert(Make(a,args)==null,"Fogged owner became a probe.");
            args["targetFilter"]="AllMajorEmpires";Assert(Make(a,args)==null,"Unrelated hidden owner field accepted.");
            args.Remove("expectedOwner");Assert(Make(a,args)!=null,"Known coordinates lost without an owner query.");
            a.Map.ExploredHexTiles[1].VisibilityState="Detected";
            Assert(Make(a,args)!=null && PlayerPingScope.Scoped(a),"An explored detected contact was dropped.");
            args["targetFilter"]="TileOwner";args["expectedOwner"]="2";
            Assert(Make(a,args)==null,"Detection was treated as live ownership.");
            args["targetFilter"]="AllMajorEmpires";args.Remove("expectedOwner");
            args["x"]="2";Assert(Make(a,args)==null,"Unexplored land targeted.");
            args["x"]="1";args["content"]="Defense";
            Assert(Make(a,args)==null,"Existing own marker silently replaced.");
            args["replaceReference"]=Pin(2).Reference;
            Assert(Make(a,args)==null,"Another empire supplied the replacement.");
            args["replaceReference"]=a.Map.MapPings.Items[1].Reference;
            Assert(Make(a,args)==null,"A non-UI replacement was allowed with the own reference.");
            args.Remove("replaceReference");
            a.Map.MapPings.Items.RemoveAt(1);
            var create=Make(a,args)!;
            var b=World(f:26);b.Map.MapPings.Items.RemoveAt(1);
            var r=Ticket(create,"OrderCreatePingAt");
            Assert(!Applied(a,b,create,r),"No new pin was treated as confirmation.");
            b.Map.MapPings.Items.Add(Pin(1,1,1,incarnation:"new"));
            Assert(Applied(a,b,create,r),"A separate placement with a new identity failed.");
            b.Map.MapPings.Items[1]=Pin(1,1,0,incarnation:"new");
            Assert(!Applied(a,b,create,r),"Wrong tile confirmed.");
            args.Remove("targetFilter");Assert(Make(a,args)==null,"Missing audience was defaulted.");
        });
        Run("Map messages. Acknowledgement needs a native read, withdrawal is own-only and bound to its order",()=>
        {
            var a=World();var b=World(f:26);
            string own=a.Map.MapPings.Items[1].Reference,incoming=a.Map.MapPings.Items[0].Reference;
            Assert(Dismiss(a,"withdraw",incoming)==null && Dismiss(a,"acknowledge",own)==null &&
                Dismiss(a,"withdraw","7")==null && Dismiss(a,"withdraw",Pin(1,2,1).Reference)==null,
                "A different seat, source or raw pool index selected a message.");
            var ack=Dismiss(a,"acknowledge",incoming)!;var destroy=Dismiss(a,"withdraw",own)!;
            var r=Ticket(ack,"OrderAcknowledgePing");
            b.Map.MapPings.Items.RemoveAt(0);
            Assert(!Applied(a,b,ack,r),"Sender removal alone confirmed our acknowledgement.");
            r.ObservedPingAcknowledgement=incoming;
            Assert(Applied(a,b,ack,r),"Verified acknowledgement was lost.");
            var batch=new GameActionBatchRequest{ExpectedTurn=12,Commands=[ack]};
            var response=new GameActionBatchResponse{EmpireIndex=1,Turn=12,TotalCommands=1,Results=[r],SucceededCount=1};
            Assert(PlayerViewBoundary.Matches(1,batch,response),"Bound receipt did not match.");
            r.ObservedPingAcknowledgement=own;
            Assert(!PlayerViewBoundary.Matches(1,batch,response) && !Applied(a,b,ack,r),"Wrong proof accepted.");
            var d=Ticket(destroy,"OrderDestroyPing");
            Assert(!Applied(a,b,destroy,d),"Another message disappeared.");
            b.Map.MapPings.Items.Clear();Assert(Applied(a,b,destroy,d),"Native removal unverified.");
            var arrived=b.Map.ExploredHexTiles[1];
            b.Map.ExploredHexTiles.RemoveAt(1);
            Assert(!Applied(a,b,destroy,d),"Loss of an explored tile counted as removal.");
            b.Map.ExploredHexTiles.Add(arrived);
            d.ActionId="other";Assert(!Applied(a,b,destroy,d),"Wrong action accepted.");d.ActionId=destroy.ActionId;
            d.PostOrderResponse=null;Assert(!Applied(a,b,destroy,d),"No native response.");d.PostOrderResponse="Valid";
            b.Meta.LoadId=b.Map.MapPings.LoadId="other";Assert(!Applied(a,b,destroy,d),"Load changed.");
        });
        Run("Map messages. Current receipts bind the native result and own capture order",()=>{
            var a=World();var b=World(f:26);
            string incoming=a.Map.MapPings.Items[0].Reference;
            var ack=Dismiss(a,"acknowledge",incoming)!;
            var r=Ticket(ack,"OrderAcknowledgePing");r.ObservedPingAcknowledgement=incoming;
            b.Map.MapPings.Items.RemoveAt(0);
            bool Verified()=>Applied(a,b,ack,r);
            Assert(Verified(),"Missing receipt");
            r.PostOrderResponseValue=null;Assert(!Verified(),"Missing native status");
            r.PostOrderResponseValue=0;Assert(!Verified(),"Contradictory native status");r.PostOrderResponseValue=1;
            r.FailureCode="SelectionUnconfirmed";Assert(!Verified(),"Conflicting failure");r.FailureCode=null!;
            r.EngineFailureFlags=["Rejected"];Assert(!Verified(),"Failure bits");r.EngineFailureFlags=[];
            b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;Assert(!Verified(),"Duplicate capture");
            b.Meta.SeatObservationSequence=null;Assert(!Verified(),"Missing ordinal");b.Meta.SeatObservationSequence=28;
            b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;Assert(!Verified(),"Duplicate time");
            b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(-1);Assert(!Verified(),"Reversed time");
            b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(1);Assert(Verified(),"Ordinal gaps are valid");
            var saved=b.Map.ExploredHexTiles[0];b.Map.ExploredHexTiles.RemoveAt(0);
            Assert(!Verified(),"Missing position");b.Map.ExploredHexTiles.Add(saved);
            var contacts=b.Meta.KnownFameStandings;b.Meta.KnownFameStandings=[];
            Assert(!Verified(),"Lost contact");b.Meta.KnownFameStandings=contacts;
            var copy=b.Meta.BridgeVersion;b.Meta.BridgeVersion="0.6.19";Assert(!Verified(),"Changed protocol");
            b.Meta.BridgeVersion=copy;Assert(Verified(),"Receipt restored");
        });
        Run("Map messages. Exact input types and independent experiment identity",()=>
        {
            foreach(var body in new[]{"""{"x":true}""","""{"x":"2"}""","""{"op":1}""","""{"y":-0}""",
                """{"expectedOwner":2.0}""","""{"replaceReference":"secret"}""","""{"reference":7}""","""{"op":"withdraw","OP":"create"}""","""{"Index":3}"""})
                Assert(!TurnToolCatalog.TryParseArguments("map_ping",body,out _),"Converted invalid marker arguments.");
            var allied=World();allied.Diplomacy.MajorRelations[0].DiplomaticState="Alliance";
            Assert(TurnToolCatalog.TryParseArguments("map_ping","""{"op":"create","x":1,"y":0,"content":"Desire","targetFilter":"Allies"}""",out var args) &&
                Make(allied,args)!=null,"An explicit valid marker failed.");
            var v=World();
            string Hash()=>ScenarioPlan.Fingerprint(new Dictionary<int,EmpireCompleteHumanView>{{1,v}});
            string first=Hash();
            v.Map.MapPings.Items.Reverse();v.Map.MapPings.Items[0].Reference=Pin(1,1,1,incarnation:"changed").Reference;
            Assert(first==Hash(),"Per-load reference changed the experimental opening.");
            v.Map.MapPings.Items.RemoveAt(0);Assert(first!=Hash(),"A different visible message was not signed.");
        });
    }
}
