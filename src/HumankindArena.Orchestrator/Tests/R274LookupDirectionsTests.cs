using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using DeedPanel279=HumankindArena.CliHost.EnginePanelInspector;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLookupDirections274(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page()
        {
            var v=new EmpireCompleteHumanView();var m=v.Meta;
            m.EmpireIndex=2;m.Turn=14;m.SandboxFrame=29;m.SeatObservationSequence=40;
            m.GameId="fixture";m.LoadId="sandbox";m.BridgeVersion="0.6.20";m.IsAlive=true;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1);
            return v;
        }
        run("Era rules distinguish ordinary objectives from the read-only Catch-Up label",()=>{
            const string label="Fame_EraStar_Catchup",guide="Catch-Up is a read-only rule label.";
            var v=Page();
            var request=new DefinitionInspectionRequestDto{DefinitionType="era",DefinitionName=label};
            DefinitionInspectionDto Missing()=>new(){ViewerEmpireIndex=2,Turn=14,GameId="fixture",LoadId="sandbox",
                SandboxFrame=29,DefinitionType="era",DefinitionName=label,FailureReason="DefinitionNotFound",Message="fixture miss"};
            var result=DefinitionInspectFormatter.FormatFailureForInput(request,Missing(),v);
            var schema=JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["inspect_definition"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("definitionName").GetProperty("description").GetString()!;
            Assert(schema.Contains("under Era Stars") && schema.Contains("Skip Catch-Up and ThresholdRpn.") &&
                result.ErrorCode=="DefinitionNotFound" && result.Text.Contains("Engine message: fixture miss") &&
                result.Text.Contains("no order was dispatched") && result.Text.Contains(guide) &&
                result.Text.Contains("view_panel(tab=\"rules\",targetId=\"eras_stars\")") &&
                result.Text.Contains("view_panel(tab=\"cultures\",targetId=\"stars\")") &&
                !result.Text.Contains("verify the EXACT") && !result.Text.Contains("Current Era ID:") &&
                !result.Text.Contains("formulas:") && !result.Text.Contains(label+"_Threshold"),
                "Failed card became a definition or guaranteed a formula.");
            foreach(var mutation in new Action<DefinitionInspectionDto>[]{
                x=>x.ViewerEmpireIndex=1,x=>x.Turn++,x=>x.SandboxFrame--,x=>x.GameId="other",x=>x.LoadId="other",
                x=>x.CacheHit=true,x=>x.Message="AmbiguousDefinition",x=>x.DefinitionName=label+"_Threshold",
                x=>x.DefinitionName=label.ToUpperInvariant(),x=>x.ChoiceName="other",
                x=>x.FailureReason="UnknownDefinition",x=>x.FailureReason="TimedOut"}){
                var miss=Missing();mutation(miss);
                var legacy=DefinitionInspectFormatter.FormatFailure(miss,v);
                var text=legacy.Text+ConstructionLookupHint.For(request,miss,v,legacy.ErrorCode)+
                    PlayerLookupRecovery.Hint(request,miss,v,legacy.ErrorCode);
                var observed=DefinitionInspectFormatter.FormatFailureForInput(request,miss,v);
                Assert(observed.ErrorCode==legacy.ErrorCode && observed.Text==text && !text.Contains(guide),
                    "Unrelated, stale or ambiguous failure was relabeled.");
            }
            foreach(string key in new[]{label.ToLowerInvariant(),label+"_Threshold",label+"2","Fame_EraStar_Scientist"}){
                var q=new DefinitionInspectionRequestDto{DefinitionType="era",DefinitionName=key};
                var miss=Missing();miss.DefinitionName=key;
                Assert(!DefinitionInspectFormatter.FormatFailureForInput(q,miss,v).Text.Contains(guide),"Accepted a similar key.");
            }
            request.ContextTileIndex=0;
            Assert(!DefinitionInspectFormatter.FormatFailureForInput(request,Missing(),v).Text.Contains(guide),"Context dropped.");
            request.ContextTileIndex=-1;v.Meta.BridgeVersion="0.6.19";
            Assert(!DefinitionInspectFormatter.FormatFailureForInput(request,Missing(),v).Text.Contains(guide),"Legacy changed.");
        });

        RunCatalogDirection277(run);
        const string direction=" | Check listed Industry costs in view_panel(tab=\"cities\",targetId=\"<cityId>:projects\").";
        static CompetitiveDeedDto Ceremony(string id="Repeatable_Science")=>new(){
            DefinitionName="Fame_CompetitiveDeed_RepeatableCompleted_ScienceExperiment",DeedType="PerRepeatable",
            IsSpecified=true,ViewerEmpireIndex=2,ElementName=id,CanBeWonByViewer=true,FameReward=50};
        run("ProjectTarget279. The disclosed deed points to the filtered city listing",()=>{
            var v=Page();var deeds=v.WondersAndProjects.CompetitiveDeeds;
            var first=Ceremony();deeds.Add(first);deeds.Add(Ceremony("Repeatable_Food"));
            string Deeds()=>DeedPanel279.InspectPanel(v,"deeds",null);
            string a=Deeds(),b=DeedPanel279.InspectPanel(v,"wonders",null);
            foreach(var panel in new[]{a,b}){
                var line=panel.Split('\n').Single(x=>x.Contains("Repeatable target Repeatable_Science"));
                Assert(line.Contains(direction,StringComparison.Ordinal) &&
                    panel.Split(direction,StringSplitOptions.None).Length==2 && direction.Length==88,
                    "Expected one direction on the first ceremony row.");
            }
            Assert(b.Contains("project_cost:<Def>[:<cityId>]") && !a.Contains("project_cost:Repeatable") &&
                !DeedPanel279.FormatCompetitiveDeedRequirementTag(v,first,false).Contains(direction),
                "Changed preview syntax or annotated the short notice.");
            var city=new SettlementCompleteState{SettlementGuid=711,Name="Local",Status="City",IsAbleToProduce=true};
            v.Settlements.Add(city);
            city.AvailableConstructions.Add(new(){DefinitionName="Repeatable_Science",Category="Repeatable",
                IsPositionable=false,IsSharedParticipation=false,IsAvailable=true,FailureFlags="None",
                ProductionCostExact=391,ProductionCost=391});
            Assert(Deeds()==a && !a.Contains("711") && !a.Contains("391"),"Leaked the city or its offer.");
            var parsed=DeedPanel279.ParseCitiesPanelTargetFilter("711:projects");
            var menu=DeedPanel279.FormatCitySelectableBuildMenu(city,v,categoryFilter:parsed.SectionFilter);
            Assert(parsed.CityQuery=="711" && parsed.SectionFilter=="projects" &&
                menu.Contains("Repeatable_Science") && menu.Contains("Cost=`391` Ind"),"Missing filtered city cost.");
            city.AvailableConstructions[0].IsAvailable=false;city.AvailableConstructions[0].FailureFlags="Locked";
            Assert(Deeds()==a && !DeedPanel279.FormatCitySelectableBuildMenu(city,v,categoryFilter:"projects")
                .Contains("Cost=`391` Ind"),"Inferred a current offer from a deed.");
            while(deeds.Count<5)deeds.Add(Ceremony());
            Assert(!DeedPanel279.InspectPanel(v,"wonders",null).Contains(direction) &&
                   Deeds().Split(direction,StringSplitOptions.None).Length==2,"Annotated a summary without rows.");
        });
        run("ProjectTarget279. No guidance from hidden, malformed or unrelated names",()=>{
            var v=Page();var deeds=v.WondersAndProjects.CompetitiveDeeds;
            void Reject(CompetitiveDeedDto row){
                deeds.Clear();deeds.Add(row);
                Assert(!DeedPanel279.InspectPanel(v,"deeds",null).Contains(direction),"Unverified ceremony target.");
            }
            foreach(string id in new[]{"Repeatable_","Repeatable_X-Y","repeatable_Science","Repeatable_ A",
                "XRepeatable_Science","Repeatable_"+new string('X',97),"ProjectFamily_SpaceRace"})Reject(Ceremony(id));
            var foreign=Ceremony();foreign.ViewerEmpireIndex=1;Reject(foreign);
            var unknown=Ceremony();unknown.ViewerEmpireIndex=null;Reject(unknown);
            var grouped=Ceremony();grouped.IsSpecified=false;Reject(grouped);
            var other=Ceremony();other.DeedType="PerNationalProject";other.Description="Repeatable target Repeatable_Science";
            Reject(other);
            deeds.Add(Ceremony());
            Assert(DeedPanel279.InspectPanel(v,"deeds",null).Split(direction,StringSplitOptions.None).Length==2,
                "An unrelated row consumed the one eligible direction.");
        });
        run("Shared project displays distinguish own, local UI and empire estimates",()=>
            Assert(R277SharedTailTests.Run(true)>0,"Missing shared project controls."));
        run("R280. A shared project with no finite timer keeps its local UI and payment basis",()=>
            Assert(R280SharedClockTests.Run(true)>0,"Missing shared project timer controls."));
        run("R281. Shared opening shows separate city, stamped UI step and project rates",()=>
            Assert(R281SharedHeadTests.Run(true)==60,"Missing shared head controls."));
        run("Science publication and edit guards reject different queue identities",()=>
            Assert(R277ScienceGuardTests.Run()>0,"Missing science guards."));
        run("Research links warn before a swap or removal and are re-read after edits",()=>
            Assert(R280ResearchLinkTests.Run(true)>0,"Missing research link controls."));
        run("A pending research edit cannot advertise the old dependency slots as current",()=>
            Assert(R280ResearchLinkTests.MenuClock(true)==37,"Missing menu clock controls."));
        run("Repeatable price lookup retains rejection without inferring a settlement, unlock or price",()=>{
            const string item="Repeatable_Science",hint="For Repeatable_ items";
            var v=Page();v.Settlements.Add(new(){SettlementGuid=711,Status="City"});
            int queries=0;
            ToolProcessOutcome Read(string target,int seat=2)=>LiveEmpirePreviewPanel.ReadAsync(
                v,seat,14,"wonders","project_cost:"+target,null,(q,_,_)=>{
                    queries++;
                    Assert(q.Kind==EmpirePreviewChecks.NationalProjectCostKind && q.SettlementGuid==711 &&
                        q.DefinitionName=="NationalProject_Test","Unexpected preview call.");
                    return Task.FromResult<NativeEmpireQueryResponse?>(null);
                },default).GetAwaiter().GetResult();
            var miss=Read(item+":711");
            Assert(!miss.Succeeded && miss.ErrorCode=="EmpirePreviewOutOfScope" && miss.TargetKey=="wonders" &&
                miss.AuditedActions.Count==0 && ReferenceEquals(miss.UpdatedView,v) && miss.Feedback.Contains(hint) &&
                miss.Feedback.Contains("view_panel(tab=\"cities\",targetId=\"<cityId>:catalog\")") &&
                !miss.Feedback.Contains("711") && !miss.Feedback.Contains(item),"Missing private-scope rejection.");
            Assert(miss.Feedback.Length==227 && miss.Feedback=="ERROR [EmpirePreviewOutOfScope]: "+
                "For Repeatable_ items check view_panel(tab=\"cities\",targetId=\"<cityId>:catalog\"). "+
                "Replace <cityId> with your own city ID. A deed or definition alone confirms neither local cost nor availability.",
                "Changed an existing rejection or disclosed a guessed offer.");
            var c=new LlmToolCall{Name="view_panel",Id="fixture",
                ArgumentsJson="{\"tab\":\"wonders\",\"targetId\":\"project_cost:Repeatable_Science:711\"}"};
            Assert(EmpireTurnToolSession.FramePlayerPanel(c,v,miss.Feedback)=="[Panel input T14 E2 F29]\n"+miss.Feedback,
                "The frame stamp changed.");
            Assert(Read(item+":9471").Feedback==miss.Feedback && Read(item).Feedback==miss.Feedback &&
                Read("Repeatable_Food:711").Feedback==miss.Feedback && Read("Repeatable_Unlisted:711").Feedback==miss.Feedback,
                "City or item existence inferred.");
            v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName=item,Category="Repeatable",IsAvailable=true,
                ProductionCostExact=391});
            Assert(Read(item+":711").Feedback==miss.Feedback && Read(item+":711",0).ErrorCode=="EmpirePreviewUnavailable",
                "Presence of a city card disclosed or wrong seat accepted.");
            foreach(var name in new[]{"Repeatable_","repeatable_Science","Repeatable_A-1","Repeatable_"+new string('A',97),
                "UnknownProject"}){
                var invalid=Read(name+":711");
                Assert(!invalid.Succeeded && invalid.ErrorCode=="EmpirePreviewOutOfScope" && !invalid.Feedback.Contains(hint) &&
                    invalid.Feedback.Contains("empire-wide") && !invalid.Feedback.Contains("one city's quote"),
                    "Classified an unrecognized input as a repeatable.");
            }
            Assert(Read(item+":0").ErrorCode=="InvalidEmpirePreviewSelector" &&
                Read(item+":711:1").ErrorCode=="InvalidEmpirePreviewSelector" && queries==0,
                "Invalid selector or repeatable was dispatched.");
            v.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName="SharedWork",EmpireIndex=2,
                IsAllocated=true,VisibleSiteOnly=false,Status="InConstruction",CostExact=150});
            var work=Read("SharedWork:711");
            Assert(work.Succeeded && work.Feedback.Contains("OwnProjectCost=150") && work.Feedback.Contains("context only") &&
                queries==0,"Existing local work lost its quote.");
            v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName="NationalProject_Test",Category="NationalProject"});
            Assert(Read("NationalProject_Test:711").ErrorCode=="EmpirePreviewUnavailable" && queries==1,
                "Local hint suppressed the national-project request or invented a quote.");
        });
    }
}
