using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Inspect=HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;
using static HumankindArena.Orchestrator.R275WonderCardTests;

namespace HumankindArena.Orchestrator;

internal static class R275UnclaimedXYTests
{
    private const string Note="Coordinates (1,1) untested. No site preview requested. Site count unknown.";

    private sealed class RefuseRequests : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("Unclaimed lookup reached the transport.");
        }
    }

    private static EmpireCompleteHumanView Current()
    {
        var v=Fixture();
        v.Settlements[0].ObservedConstructionQueueLength=0;
        return v;
    }

    private static Inspect.PlacementRead Probe(EmpireCompleteHumanView v) =>
        Inspect.TryHydrateLivePlacementPreviewAsync(v,1,26,"201",Item,1,1,
            (_,_,_)=>throw new InvalidOperationException("District query"),
            _=>throw new InvalidOperationException("Refresh"),default).GetAwaiter().GetResult();

    internal static void Run()
    {
        var trap=new RefuseRequests();
        using var bridge=new BridgeApiClient(new HttpClient(trap){BaseAddress=new Uri("http://offline.invalid/")});
        var v=Current();
        bridge.BindLiveMatch(new(){PluginVersion=v.Meta.BridgeVersion,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,IsInGame=true});
        bridge.BindPlayerTurn(26);
        ToolSessionContext Session(int turn=26,int seat=1)=>new(turn,seat,new(),bridge,null!,null!);
        var ctx=Session();
        ToolProcessOutcome Online(EmpireCompleteHumanView s,bool compact=false,ToolSessionContext? scope=null)
        {
            string json=JsonSerializer.Serialize(new{cityId="201",previewItem=Item,x=1,y=1,compact});
            var call=new LlmToolCall{Name="map_city",Id="card",ArgumentsJson=json};
            if(!TurnToolCatalog.TryParseArguments(call.Name,json,out var args))throw new InvalidOperationException("Arguments");
            var result=new Inspect().ExecuteAsync(scope??Session(),call,TurnToolCatalog.AllSpecs[call.Name],args,s,default)
                .GetAwaiter().GetResult();
            Check(result.AuditedActions.Count==0 && ReferenceEquals(s,result.UpdatedView),"changed the view or submitted an order");
            return result;
        }

        foreach(bool compact in new[]{false,true})
        {
            var old=Read(v,"201",compact:compact,xy:true);
            var now=Online(v,compact);
            int split=old.Feedback.IndexOf('\n');
            Check(old.Succeeded && now.Succeeded && now.TargetKey==old.TargetKey && split>0 &&
                old.Feedback[..split].Contains("live bridge required or site not in valid placement list") &&
                now.Feedback==Note+old.Feedback[split..] && now.Feedback.Contains(Prefix) &&
                now.Feedback.Contains("No wonder site verified.") && !now.Feedback.Contains("TotalValidHexes"),
                "only the old coordinate tooltip may change");
        }
        var stale=Session();stale.MarkRefreshFailed();
        Check(Online(v,scope:Session(seat:2)).ErrorCode=="MapUnavailable" &&
            Online(v,scope:Session(turn:27)).ErrorCode=="MapUnavailable" &&
            Online(v,scope:stale).Feedback==Read(v,"201",xy:true).Feedback,"wrong seat, turn or refresh");

        var read=Probe(v);
        string? Notice(Inspect.PlacementRead r,EmpireCompleteHumanView s,string? queued=null) =>
            Inspect.WonderMenuGate.Notice(r,s,1,26,"201",Item,1,1,queued,ctx);
        Check(Notice(read,v)==Note && Inspect.WonderMenuGate.Capture(v,"201",Item,1,1)==null &&
            Inspect.WonderMenuGate.Capture(v,"201",Item,null,null,missingEntry:true)==null &&
            Inspect.WonderMenuGate.Capture(v,"201",Item,16,1,missingEntry:true)==null &&
            Inspect.WonderMenuGate.Notice(read,v,1,26,"201",Item,2,1,null,ctx)==null &&
            Inspect.WonderMenuGate.Notice(read,v,1,26,"201",Item,1,1,null,Session(seat:2))==null &&
            Inspect.WonderMenuGate.Notice(read,v,1,26,"201",Item,1,1,null,new(26,1,new(),null!,null!,null!))==null &&
            Notice(new(v,null),v)==null && Notice(read,Current())==null && Notice(read,v,"Queue proof")==null &&
            Notice(read with {Context="existing evidence"},v)==null && Notice(read with {Failure="ProjectEvaluationTimeout"},v)==null &&
            Notice(read with {FirstIssue="ProjectDispatchUnavailable"},v)==null,"a missing, stale or dispatched read qualified");

        var selected=new DistrictPlacementOptionDto{TileIndex=17,TerritoryIndex=1,Column=1,Row=1,
            BreakdownRequestStatus="Completed",BreakdownFailureFlags="None",BreakdownDistrictGain=new(){Industry=3}};
        var live=new CityPlacement(201,PlacementIdentity.For(v.Meta,v.Settlements[0]),
            new(){DefinitionName=Item,ValidPlacementTiles=[selected]},null,selected);
        Check(LiveMapDatabase.FormatPlacementBreakdown(selected,1,1).Contains("DistrictGain=") &&
            Notice(read with {Placement=live},v)==null && Notice(read with {Placement=live with {Selected=null}},v)==null,
            "a completed placement was hidden by a skipped-request label");

        void Deny(Action<EmpireCompleteHumanView> alter)
        {
            var s=Current();var r=Probe(s);alter(s);
            Check(Notice(r,s)==null,"changed scope or card retained the skipped-request label");
        }
        Deny(s=>s.Meta.GameId="other");
        Deny(s=>s.Meta.LoadId="other");
        Deny(s=>s.Meta.EmpireGuid++);
        Deny(s=>s.Meta.SandboxFrame++);
        Deny(s=>s.Meta.SeatObservationSequence++);
        Deny(s=>s.Meta.CapturedAtUtc=s.Meta.CapturedAtUtc.AddTicks(1));
        Deny(s=>s.UnavailableSections.Add("Domain4.Settlements"));
        Deny(s=>s.Map.ExploredTerritories[0].OwnerEmpireIndex=2);
        Deny(s=>s.Settlements[0].ObservedConstructionQueueLength=null);
        Deny(s=>s.WondersAndProjects.ArtificialWonders[0].CanPlaceNow=true);
        Deny(s=>s.WondersAndProjects.ArtificialWonders[0].ClaimCheckKnown=null);
        Deny(s=>s.WondersAndProjects.ArtificialWonders[0].ClaimedByEmpireIndex=2);
        Deny(s=>s.WondersAndProjects.ArtificialWonders.Add(s.WondersAndProjects.ArtificialWonders[0]));
        Deny(s=>s.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName=Item,EmpireIndex=1,IsAllocated=true}));
        Deny(s=>s.Settlements[0].AvailableConstructions.Add(new(){DefinitionName="Alias",LocalizedName=Item}));

        var q=Current();var city=q.Settlements[0];
        city.ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=81,DefinitionName=Item,
            TargetTileIndex=17,TargetColumn=1,TargetRow=1,FailureFlags="None"});
        city.ObservedConstructionQueueLength=1;
        var queued=Online(q);
        Check(queued.Feedback.Contains("is already queued.") && !queued.Feedback.Contains(Note),"queue receipt hidden");
        var row=city.ConstructionQueue.Single();
        row.DefinitionName="Other";
        Check(Probe(q).UnsentWonder==null,"a different queued item on this tile was missed");
        row.TargetTileIndex=row.TargetColumn=row.TargetRow=-1;
        var unrelated=Probe(q);
        Check(Notice(unrelated,q)==Note,"unrelated queue item blocked an untested coordinate");
        row.ConstructionId++;
        Check(Notice(unrelated,q)==null && trap.Calls==0,"queue changed or transport reached");
    }
}
