using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Inspect=HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void StationLink276()
    {
        const string item="Extension_Base_TrainStation",tech="Technology_Era5_03",id="2547";
        const string selector=id+":prereqs:"+item;
        const string hint="view_panel(tab=\"cities\",targetId=\""+selector+"\")";
        const string scope="Research and other cities' menus do not verify a site here. For prerequisites only, use ";
        EmpireCompleteHumanView Sample()
        {
            var v=R275WonderCardTests.Fixture();
            v.WondersAndProjects.ArtificialWonders.Clear();
            var city=v.Settlements[0];
            city.SettlementGuid=2547;v.Map.ExploredTerritories[0].SettlementGuid=2547;
            city.ConstructionQueue=Enumerable.Range(0,10).Select(i=>new QueuedConstructionDto {
                DefinitionName="Lab_"+i,QueueIndex=i,ConstructionId=(ulong)(100+i),
                TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1}).ToList();
            city.ObservedConstructionQueueLength=10;
            foreach(var c in v.Settlements)
                c.AvailableConstructions=[new(){DefinitionName=c==city?"LocalQuarter":item,
                    Category="ExtensionDistrict",IsPositionable=true,IsArtificialWonder=false,
                    IsSharedParticipation=false,IsEmpireWideConstruction=false,ProviderEmpireIndex=-1,
                    IsAvailable=true,Unicity="OnePerTerritory",AllowsBoroughExtension=false}];
            v.Technology=new(){QueueObserved=true,QueueSource="Simulation.TechnologyQueue",QueueViewerEmpireIndex=1,
                AllTechnologies=[new(){DefinitionName=tech,State="Completed",LocalizedName="Example",
                    IsInQueue=false,NativeUnlocks=[new(){UnlockType="Constructible",UnlockElementName=item}]}]};
            return v;
        }
        string Read(EmpireCompleteHumanView v,string name=item,int? xy=null,int seat=1,int turn=26)
        {
            var read=Inspect.TryHydrateLivePlacementPreviewAsync(v,seat,turn,id,name,xy,xy,
                (_,_,_)=>throw new InvalidOperationException("Unexpected district request."),
                _=>throw new InvalidOperationException("Unexpected view refresh."),default).GetAwaiter().GetResult();
            Assert(read.Placement==null && read.FirstIssue==null && ReferenceEquals(read.View,v),"Unexpected placement.");
            return read.Context??"";
        }
        var current=Sample();var selected=current.Settlements[0];
        string words=Read(current);
        Assert(words.Contains("No matching city menu entry.") && words.Contains("2547:catalog") &&
            words.Contains("LocalQuarter") && words.Contains("Tile validity is unknown.") &&
            words.Contains("In 4 other own city catalog(s)") && words.Contains("Unlock tech="+tech+" (State=Completed)") &&
            words.Contains(scope+hint) && words.Split(":prereqs:").Length==2 && !words.Contains("city_queue(") &&
            !words.Contains("UnlockFailure") && !words.Contains("TotalValidHexes"),"Wrong list hint.");
        string old=LiveMapDatabase.MissingCatalogFacts(current,selected,item);
        Assert(!old.Contains(":prereqs:") && old.Contains("The city menu still lacks this selection") &&
            words.Length<=old.Length+LiveMapDatabase.DistrictMenu(current,selected,true).Length+150 &&
            !Read(current,xy:1).Contains(":prereqs:") && !Read(current,name:item.ToLowerInvariant()).Contains(":prereqs:") &&
            !Read(current,seat:2).Contains(":prereqs:") && !Read(current,turn:27).Contains(":prereqs:") &&
            !LiveMapDatabase.MissingCatalogFacts(current,selected,item,"202").Contains(":prereqs:"),"Context escaped its scope.");

        // A synthetic transport fails on any request. Only the initial read-only miss is expected.
        using var script=new ScriptedObservations();
        using var http=new HttpClient(script,false){BaseAddress=new Uri("http://offline.invalid")};
        using var bridge=new BridgeApiClient(http);
        var command=new Inspect().ExecuteAsync(new ToolSessionContext(26,1,new(),bridge,null!,null!),
            new(){Name="map_city",Id="missing"},TurnToolCatalog.AllSpecs["map_city"],
            new(){{"cityId",id},{"previewItem",item},{"compact","true"}},current,default).GetAwaiter().GetResult();
        Assert(!command.Succeeded && command.ErrorCode=="PlacementUnverified" && command.Feedback.Contains("NoCatalogMatch") &&
            command.Feedback.Contains(scope+hint) && command.Feedback.Split('\n')[0].Length<=180 &&
            command.AuditedActions.Count==0 && script.Requests.Count==0,"A hint became a probe or order.");

        // Only a later explicit read asks for prerequisites. A different city or a stale reply cannot bind.
        int queries=0;
        ToolProcessOutcome Panel(int seat=1,ulong city=2547,int frame=77,string definition=item)=>
            LiveEmpirePreviewPanel.ReadAsync(current,seat,26,"cities",selector,null,(q,v,_)=>{
                queries++;
                Assert(q.Viewer==1 && q.GameId==v.Meta.GameId && q.LoadId==v.Meta.LoadId && q.Turn==26 &&
                    q.SettlementGuid==2547 && q.DefinitionName==item && q.Kind==EmpirePreviewChecks.ConstructiblePrereqsKind,
                    "Prerequisites selected another item, city, seat or clock.");
                return Task.FromResult<NativeEmpireQueryResponse?>(new(){Selection=q,Succeeded=true,SandboxFrame=frame,
                    RequestStatus="Completed",ConstructiblePrereqs=new(){SettlementGuid=city,
                        DefinitionName=definition,AnyMissingDistricts=false}});
            },default).GetAwaiter().GetResult();
        var details=Panel();
        Assert(details.Succeeded && details.AuditedActions.Count==0 && details.Feedback.Contains("AnyMissingDistricts") &&
            details.Feedback.Contains("No order sent.") && !Panel(seat:2).Succeeded && queries==1 &&
            !Panel(city:202).Succeeded && !Panel(frame:76).Succeeded && !Panel(definition:"LocalQuarter").Succeeded &&
            queries==4,"Prerequisite reply was not bound to the explicit request.");

        foreach(var alter in new Action<EmpireCompleteHumanView>[]{
            v=>v.Meta.IsAlive=false,v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.EmpireGuid=0,
            v=>v.Meta.BridgeVersion="0.6.19",v=>v.UnavailableSections.Add("Domain4.Settlements"),
            v=>v.Settlements[0].ObservedConstructionQueueLength=9,v=>v.Settlements[0].IsAbleToProduce=false,
            v=>v.Settlements[0].ConstructionQueue[0].DefinitionName=item,
            v=>v.Settlements[0].Districts.Add(new(){DefinitionName=item}),
            v=>v.Settlements[0].BuiltInfrastructures.Add(new(){DefinitionName=item}),
            v=>v.Settlements.RemoveRange(1,4),v=>v.Settlements.Add(v.Settlements[1]),
            v=>v.Settlements[1].AvailableConstructions.Add(v.Settlements[1].AvailableConstructions[0]),
            v=>v.Settlements[1].AvailableConstructions[0].IsAvailable=false,
            v=>v.Settlements[1].AvailableConstructions[0].ProviderEmpireIndex=2,
            v=>v.Settlements[1].AvailableConstructions[0].Unicity="Any",
            v=>v.Settlements[1].AvailableConstructions[0].AllowsBoroughExtension=null,
            v=>v.Settlements[1].AvailableConstructions[0].IsSharedParticipation=true,
            v=>v.Technology.AllTechnologies[0].State="Available",v=>v.Technology.AllTechnologies[0].IsInQueue=true,
            v=>v.Technology.AllTechnologies[0].IsEraLocked=true,v=>v.Technology.AllTechnologies[0].IsPrerequisiteLocked=true,
            v=>v.Technology.QueueViewerEmpireIndex=2,v=>v.Technology.Queue.Add(new(){DefinitionName=tech}),
            v=>v.Technology.AllTechnologies[0].NativeUnlocks[0].UnlockType="Resource",
            v=>v.Technology.AllTechnologies[0].NativeUnlocks[0].UnlockElementName=item.ToLowerInvariant(),
            v=>v.Technology.AllTechnologies[0].NativeUnlocks.Add(new(){UnlockType="Constructible",UnlockElementName=item})
        }){
            var v=Sample();alter(v);
            Assert(!Read(v).Contains(":prereqs:"),"Unbound or redundant help.");
        }
        var listed=Sample();listed.Settlements[0].AvailableConstructions[0].DefinitionName=item;
        Assert(!LiveMapDatabase.MissingCatalogFacts(listed,listed.Settlements[0],item,id).Contains(":prereqs:"),
            "A current local menu item was treated as missing.");
    }
}
