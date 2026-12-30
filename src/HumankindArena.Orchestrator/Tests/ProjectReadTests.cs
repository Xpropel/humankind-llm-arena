using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunProjectReadTests(Action<string,Action> Run)
    {
        Run("R275. A city footprint and a wonder card do not establish a placement site",R275WonderCardTests.Run);
        static EmpireCompleteHumanView Sample()
        {
            var v=ExplicitQueueView(100);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="site";v.Meta.LoadId="first";
            v.Meta.Turn=19;v.Meta.SeatObservationSequence=10;v.Meta.WorldWidth=76;v.Meta.WorldHeight=40;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.Meta.IsAlive=true;
            var city=v.Settlements.Single();
            var entry=city.AvailableConstructions.Single(a=>a.DefinitionName=="Temple");
            entry.Category="ArtificialWonder";entry.IsArtificialWonder=true;
            v.WondersAndProjects.ArtificialWonders.Add(new(){DefinitionName="Temple",IsClaimedByViewer=true,Status="Claimed",
                CanPlaceNow=true,PlacementCheckKnown=true,IsInConstruction=false,IsBuilt=false,ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0});
            return v;
        }

        static WonderPlacementPreviewDto Reply(string status="DispatchUnavailable")
        {
            var r=new WonderPlacementPreviewDto {EmpireIndex=0,SettlementGuid=791,DefinitionName="Temple",
                LoadId="first",Turn=19,RequestStatus=status};
            if(status!="Completed")return r;
            r.Succeeded=true;r.ResultFrame=106;r.ValidTileCount=1;r.ValidTileIndices=[77];
            r.ValidTiles=[new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3}];
            r.PerSettlement=[new(){SettlementGuid=791,ValidTileCount=1,ValidTileIndices=[77]}];
            return r;
        }

        static InspectionAndMetaToolHandler.PlacementRead? Preview(EmpireCompleteHumanView view,
            Func<int,WonderPlacementPreviewRequestDto,WonderPlacementPreviewDto?> read,int? xy=null,CancellationToken ct=default)
            =>InspectionAndMetaToolHandler.ReadNationalPlacement(view,0,19,"791","Temple",xy,xy,
                (seat,req,_)=>Task.FromResult(read(seat,req)),ct).GetAwaiter().GetResult();

        Run("Receipt278 a shared project attempt without a reply has no acceptance or placement proof",()=>{
            var v=Sample();
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireIndex=0;v.UnavailableSections.Clear();
            var city=v.Settlements.Single();
            city.Status="City";city.MainTerritoryIndex=3;city.IsAbleToProduce=true;
            city.Districts.Clear();city.ConstructionQueue[0].QueueIndex=0;
            var card=city.AvailableConstructions.Single(x=>x.DefinitionName=="Temple");
            card.IsAvailable=true;card.IsSharedParticipation=false;card.ProviderEmpireIndex=-1;
            var plan=EditableQueueToolHandler.MakeQueuePlan(v,"site",new(){["cityId"]="791",["item"]="Temple",
                ["op"]="start_shared",["x"]="1",["y"]="1"},false);
            int sent=0,reads=0;
            var o=EditableQueueToolHandler.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,
                cmd=>{sent++;throw new System.IO.InvalidDataException("private-marker");},
                _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(null);},default).GetAwaiter().GetResult();
            Assert(plan.Orders.Single().ActionType=="start_empire_wide_construction" && sent==1 && reads==1 &&
                !o.Succeeded && o.ErrorCode==OrderAudit.Pending && OrderAudit.Kind(o.AuditedActions.Single().Res)==OrderAudit.Pending &&
                o.Feedback.Contains("Item 1/1 has no matching reply. Game acceptance is unknown. Do not resubmit.") &&
                o.Feedback.Contains("cityId=791 start_shared request 1/1 (0 confirmed)") &&
                o.Feedback.Contains("Attempted 1/1. Matched replies 0.") && o.Feedback.Contains("Current queue unconfirmed.") &&
                !o.Feedback.Contains("private-marker") && !o.Feedback.Contains("Confirmed start_empire_wide_construction"),
                "A missing response was reported as a receipt or a completed placement");
        });

        Run("R272. A claimed wonder can be unavailable in this city's catalogue",()=>
        {
            var v=Sample();
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireIndex=0;v.UnavailableSections.Clear();
            var city=v.Settlements.Single();
            city.Status="City";city.MainTerritoryIndex=3;city.IsAbleToProduce=true;
            city.Districts.Clear();city.ConstructionQueue[0].QueueIndex=0;
            var a=city.AvailableConstructions.Single(x=>x.DefinitionName=="Temple");
            a.IsAvailable=false;a.IsSharedParticipation=false;a.ProviderEmpireIndex=-1;
            a.FailureFlags="NoValidTileInRegion|ConstructionInsideBattle";
            var card=v.WondersAndProjects.ArtificialWonders.Single(x=>x.DefinitionName=="Temple");
            string Cue()=>EditableQueueToolHandler.ProjectSelectionMessage(v,791,"Temple");
            var plan=EditableQueueToolHandler.MakeQueuePlan(v,"test",new(){["cityId"]="791",["item"]="Temple",
                ["op"]="start_shared",["x"]="1",["y"]="1"},false);
            var action=plan.Orders.Single();
            var stages=new List<string>();int sent=0;
            Assert(!PlayerViewBoundary.EmpirePlacementSelection(v,791,"Temple"),"An empire flag bypassed city availability.");
            var result=EditableQueueToolHandler.ExecuteSteps(v,plan,
                (_,_)=>throw new EditableQueueToolHandler.QueueInputException("ProjectSelectionUnavailable",Cue()),
                _=>{sent++;throw new InvalidOperationException("Unexpected order.");},
                (_,_)=>throw new InvalidOperationException("Unexpected refresh."),CancellationToken.None,
                recordView:(stage,_,_,_)=>stages.Add(stage)).GetAwaiter().GetResult();
            Assert(sent==0 && !result.Succeeded && result.ErrorCode=="ProjectSelectionUnavailable" &&
                result.AuditedActions.Count==0 && action.ActionId=="test_0" && result.UpdatedView==v &&
                stages.SequenceEqual(new[]{"pre_action","post_unsubmitted"}),"Unexpected execution or receipt.");
            string first=result.Feedback.Split('\n')[0];
            Assert(first.Contains("Empire CanPlaceNow=true. City IsAvailable=false (NoValidTileInRegion, ConstructionInsideBattle).") &&
                first.Contains("No site preview requested. No order sent.") && first.Contains("791:catalog") &&
                first.Contains("F100 before this check.") && first.EndsWith("Attempted 0/1. Matched replies 0."),"Unclear city gate.");
            string tag=HumankindArena.CliHost.EnginePanelInspector.FormatWonderClaimDiagnosticsTag(v,card);
            Assert(!tag.Contains("Place=READY") && tag.Contains("Empire CanPlaceNow=true") && tag.Contains("map_city(") &&
                tag.Contains("start_shared"),"The panel skipped the city gate.");
            var lookup=Preview(v,(_,_)=>throw new InvalidOperationException("Unrequested preview."));
            Assert(lookup?.Placement==null,"A locked city offered a tile.");
            a.FailureFlags="ConstructionInsideBattle|opaque";
            Assert(!Cue().Contains("opaque") && !Cue().Contains("NoValidTileInRegion"),"Unknown flag echoed or invented.");
            const string old="Select a current project in this city's construction menu.";
            a.IsAvailable=true;
            Assert(Cue()==old && PlayerViewBoundary.EmpirePlacementSelection(v,791,"Temple"),"Available site blocked.");
            a.IsAvailable=false;a.ProviderEmpireIndex=2;Assert(Cue()==old,"Foreign provider.");a.ProviderEmpireIndex=-1;
            card.ClaimerEmpireIndex=1;Assert(Cue()==old,"Wrong claimant.");card.ClaimerEmpireIndex=0;
            card.PlacementCheckKnown=null;Assert(Cue()==old,"Missing placement check.");card.PlacementCheckKnown=true;
            Assert(EditableQueueToolHandler.ProjectSelectionMessage(null!,791,"Temple")==old,"Missing view.");
            city.AvailableConstructions.Add(null!);Assert(Cue()==old,"Incomplete city catalogue.");
            city.AvailableConstructions.RemoveAt(city.AvailableConstructions.Count-1);
            v.Settlements.Add(null!);Assert(Cue()==old,"Incomplete city list.");
            v.Settlements.RemoveAt(v.Settlements.Count-1);
            var cards=v.WondersAndProjects.ArtificialWonders;
            cards.Add(null!);Assert(Cue()==old,"Incomplete national list.");cards.RemoveAt(cards.Count-1);
            Assert(Cue()!=old,"Intact catalogue lost after a partial read.");
            v.Meta.BridgeVersion="0.6.19";Assert(Cue()==old,"Legacy alert.");
            v.Meta.BridgeVersion="0.6.20";city.AvailableConstructions.Add(a);Assert(Cue()==old,"Duplicate row.");
        });
        Run("R267. An undispatched preview can recheck only this player, city and project",()=>
        {
            foreach(var selected in new int?[]{null,1}){
                var v=Sample();
                var requests=new List<WonderPlacementPreviewRequestDto>();
                var outcome=Preview(v,(seat,req)=>{
                    Assert(seat==0 && req.ExpectedTurn==19 && req.SettlementGuid==791 &&
                        req.LoadId=="first" && req.DefinitionName=="Temple","Changed request identity.");
                    requests.Add(req);
                    return requests.Count==1?Reply():Reply("Completed");
                },selected);
                Assert(outcome?.FirstIssue=="ProjectDispatchUnavailable" && outcome.Failure==null &&
                    outcome.Placement?.Build.ValidPlacementTiles.Count==1 &&
                    (outcome.Placement.Selected!=null)==selected.HasValue &&
                    ReferenceEquals(v,outcome.View) && requests.Count==2 && !ReferenceEquals(requests[0],requests[1]),
                    "No fresh, bound second response.");
                Assert(!v.Settlements[0].AvailableConstructions.Single(x=>x.DefinitionName=="Temple")
                    .ValidPlacementTiles.Any(t=>t.TileIndex==77),"A preview changed the source catalogue.");
            }
        });

        Run("R267. Missing, partial and wrong-scope project replies never become a site list",()=>
        {
            void Refuse(WonderPlacementPreviewDto? reply,string reason)
            {
                var v=Sample();int calls=0;
                var outcome=Preview(v,(_,_)=>{calls++;return reply;});
                Assert(calls==1 && outcome?.Placement==null && outcome?.Failure==reason && outcome.FirstIssue==null,
                    "Unexpected recovery for "+reason+" ("+outcome?.Failure+").");
            }
            Refuse(null,"ProjectReplyUnavailable");
            Refuse(Reply("Stale"),"ProjectPreviewStale");
            Refuse(Reply("Timeout"),"ProjectEvaluationTimeout");
            Refuse(Reply("Incomplete"),"ProjectPreviewIncomplete");
            Refuse(Reply("UnrecognizedStatus"),"ProjectEvaluationUnconfirmed");
            var behind=Reply("Completed");behind.ResultFrame=99;Refuse(behind,"ProjectFrameBehind");
            var shortList=Reply("Completed");shortList.ValidTilesTruncated=true;Refuse(shortList,"ProjectSitesTruncated");
            var wrong=Reply("Completed");wrong.PerSettlement[0].SettlementGuid=81;Refuse(wrong,"ProjectSitesUnverified");
            foreach(Action<WonderPlacementPreviewDto> mutation in new Action<WonderPlacementPreviewDto>[]{
                v=>v.Turn++, v=>v.EmpireIndex=1,v=>v.SettlementGuid=300,v=>v.DefinitionName="Other",v=>v.LoadId="other"})
            {var sample=Reply();mutation(sample);Refuse(sample,"ProjectReplyMismatch");}
            foreach(Action<WonderPlacementPreviewDto> mutation in new Action<WonderPlacementPreviewDto>[]{
                v=>v.ValidTileCount=0,v=>v.ValidTileIndices.Add(77),v=>v.ValidTiles.Add(new()),v=>v.Succeeded=true,
                v=>v.PerSettlement.Add(new()),v=>v.ResultFrame=106,v=>v.ValidTilesTruncated=true,
                v=>v.EngineFimsSortedTileIndices=[77],v=>v.ExclusionRadius=1,v=>v.Warnings.Add("Partial"),
                v=>v.Message="Unbound diagnostics",v=>v.Warnings=null!})
            {var sample=Reply();mutation(sample);Refuse(sample,"ProjectUnconfirmedPayload");}
        });

        Run("R267. Project previews stop at two reads, propagate cancellation and reject changes",()=>
        {
            var v=Sample();int reads=0;
            var repeated=Preview(v,(_,_)=>{reads++;return Reply();});
            Assert(reads==2 && repeated?.Failure=="ProjectDispatchUnavailable" && repeated.Placement==null &&
                repeated.FirstIssue==repeated.Failure,"Unbounded preview.");
            foreach(Action<EmpireCompleteHumanView> mutate in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.EmpireIndex=2,x=>x.Meta.LoadId="other",x=>x.Meta.Turn++,x=>x.Meta.SandboxFrame++,
                x=>x.Meta.SeatObservationSequence++,x=>x.Meta.CapturedAtUtc=x.Meta.CapturedAtUtc.AddTicks(1),
                x=>x.Meta.BridgeVersion="0.6.16",x=>x.Meta.EmpireGuid++,x=>x.Meta.NumberOfMajorEmpires++,
                x=>x.Meta.WorldWidth++,x=>x.Meta.WorldHeight++,x=>x.Meta.WorldWrap=!x.Meta.WorldWrap,
                x=>x.Settlements[0].ConstructionQueue[0].QueueIndex++,x=>x.Meta.WorldSeed=1,
                x=>x.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                x=>x.Map.ExploredTerritories[0].OwnerEmpireIndex=1,
                x=>x.Settlements[0].ConstructionQueue[0].ConstructionId=31,
                x=>x.Settlements[0].ConstructionQueue[0].TargetTileIndex=77,
                x=>x.Settlements[0].AvailableConstructions.Single(t=>t.DefinitionName=="Temple").IsAvailable=false,
                x=>x.Settlements[0].AttachedTerritoryIndices.Add(88)})
            {
                v=Sample();reads=0;
                var changed=Preview(v,(_,_)=>{if(++reads==1)return Reply();mutate(v);return Reply("Completed");});
                Assert(reads==2 && changed?.Failure=="ProjectSelectionChanged" && changed.Placement==null,
                    "Accepted a different observation.");
            }
            v=Sample();reads=0;
            using var cancel=new CancellationTokenSource();
            bool stopped=false;
            try{Preview(v,(_,_)=>{reads++;cancel.Cancel();return Reply();},ct:cancel.Token);}
            catch(OperationCanceledException) when(cancel.IsCancellationRequested){stopped=true;}
            Assert(stopped && reads==1,"Cancellation was lost.");
        });
    }
}
