using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Orchestrator.Llm;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37QueuePanelCoverage(Action<string,Action> run)
    {
        run("SR37-15 current affinity action has a scoped read-only lookup with target cost, no activation",()=>
        {
            var v=Blitz(361);
            (DefinitionInspectionRequestDto? Request,string? Error,string ErrorCode) Lookup(string name="aesthete_culture_bomb")=>
                DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionType","unitAbility"},{"definitionName",name}},v);
            var x=Lookup();
            var again=DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionType","factionTrait"},
                {"definitionName","aesthete_culture_bomb"}},v);
            Assert(again.Request==null && again.ErrorCode==x.ErrorCode && again.Error==x.Error,"Trait and unit queries disagree.");
            Assert(x.Request==null && x.ErrorCode=="DefinitionTypeMismatch" && x.Error!=null &&
                x.Error.Contains("territoryId=22 10 Money") && x.Error.Contains("view_panel(tab=\"cultures\")") &&
                x.Error.Contains("sent no order") && !x.Error.Contains("use_affinity("),"Invalid read-only guidance.");
            Assert(Lookup("UnitAbility_Bogus").Request!=null,"An unrelated unit lookup was consumed.");
            (DefinitionInspectionRequestDto? Request,string? Error,string ErrorCode) Diplomatic(string name,string? choice=null)
            {
                Dictionary<string,string> options=new(){{"definitionType","diplomaticAbility"},{"definitionName",name}};
                if(choice!=null)options.Add("choiceName",choice);
                return DefinitionInspectFormatter.BuildInspectionRequest(options,v);
            }
            Assert(Diplomatic("aesthete_culture_bomb").Error==x.Error &&
                Diplomatic("aesthete_culture_bomb","Choice01").ErrorCode!="DefinitionTypeMismatch" &&
                Diplomatic("DiplomaticAbility_Trade").Request!=null,"Diplomatic ability lookup intercepted or quote missing.");
            var set=v.EraAndCulture.AffinityTargets;
            set.Targets.Single().MoneyCost=null;
            Assert(Lookup().Error?.Contains("territoryId=")==false,"Assumed missing price was zero.");
            set.Targets.Single().MoneyCost=10;
            set.Targets.Single().CooldownTurns=1;
            Assert(Lookup().Error?.Contains("territoryId=")==false,"Offered a cooling target.");
            set.Targets.Single().CooldownTurns=0;set.SandboxFrame++;
            Assert(Lookup().Request!=null && Diplomatic("aesthete_culture_bomb").Request!=null,"Reused a stale quote.");
            set.SandboxFrame--;v.Map.ExploredTerritories.Single().OwnerEmpireIndex=0;
            Assert(Lookup().Request!=null,"Read a foreign quote.");
        });
        run("SR37 U distinguishes exact public affinity action names from engine unit ability definitions",()=>
        {
            var v=Blitz(361);
            v.Meta.IsAlive=true;
            (DefinitionInspectionRequestDto? Request,string? Error,string ErrorCode) Lookup(string name,string type="unitAbility")=>
                DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionName",name},{"definitionType",type}},v);
            foreach(string name in SimulationOrderToolHandler.AffinityAbilityKeys.Where(k=>k!=AffinityChoices.Cultural)){
                var x=Lookup(name);
                Assert(x.Request==null && x.ErrorCode=="DefinitionTypeMismatch" && x.Error is {} msg &&
                    msg.Contains(name+" is a use_affinity action key.") && msg.Contains("menu lists aesthete_culture_bomb.") &&
                    msg.Contains("view_panel(tab=\"cultures\")") && msg.Contains("sent no order") &&
                    !msg.Contains("Money") && !msg.Contains("territoryId=") && !msg.Contains("use_affinity("),
                    "Action classification suggested a non-current target.");
            }
            Assert(Lookup("Scientist_science_mode").Request!=null && Lookup("builder_industry_mode_extra").Request!=null &&
                Lookup("scientist_science_mode","factionTrait").Request!=null &&
                Lookup("builder_industry_mode","diplomaticAbility").Request!=null,"A definition lookup was consumed.");
            var set=v.EraAndCulture.AffinityTargets;
            set.SandboxFrame++;
            Assert(Lookup("builder_industry_mode").Request!=null,"Stale menu was quoted.");
            set.SandboxFrame--;set.ViewerEmpireIndex++;
            Assert(Lookup("builder_industry_mode").Request!=null,"Different viewer accepted.");
            set.ViewerEmpireIndex--;v.Meta.IsAlive=false;
            Assert(Lookup("scientist_science_mode").Request!=null,"Eliminated player menu.");
        });
        run("SR37 current and alternative affinity labels require a live scoped player view",()=>
        {
            (DefinitionInspectionRequestDto? Request,string? Error,string ErrorCode) Lookup(EmpireCompleteHumanView view,string name)=>
                DefinitionInspectFormatter.BuildInspectionRequest(new(){{"definitionName",name},{"definitionType","unitAbility"}},view);
            const string own="aesthete_culture_bomb";
            foreach(var key in new[]{own,"scientist_science_mode","builder_industry_mode"}){
                foreach(var invalidate in new Action<EmpireCompleteHumanView>[]{
                    v=>v.Meta.IsAlive=false,v=>v.Meta.WorldSeed=0,v=>v.Meta.WorldSeed=1,
                    v=>v.EraAndCulture.AffinityTargets.ViewerEmpireIndex++,v=>v.EraAndCulture.AffinityTargets.SandboxFrame++,
                    v=>v.UnavailableSections.Add("Map")}){
                    var v=Blitz(361);invalidate(v);
                    var x=Lookup(v,key);
                    Assert(x.Request!=null && x.ErrorCode!="DefinitionTypeMismatch","An invalid menu was quoted.");
                }
            }
            foreach(var mutate in new Action<AffinityChoice>[]{
                q=>{q.Annexing=true;q.CooldownTurns=3;},
                q=>{q.Annexing=false;q.TerritoryActionTurns=1;q.CooldownTurns=null;},
                q=>{q.ToggledOn=true;q.MinActiveLockTurns=0;q.CooldownTurns=3;}}){
                var v=Blitz(361);mutate(v.EraAndCulture.AffinityTargets.Targets.Single());
                var x=Lookup(v,own);
                Assert(x.ErrorCode=="DefinitionTypeMismatch" && x.Error?.Contains("territoryId=")==false,
                    "A non-cultural flag made the first territory appear ready.");
            }
            Assert(Lookup(Blitz(361),own).Error?.Contains("territoryId=22 10 Money")==true,"Current quote was withheld.");
        });
        run("SR37-28 Cultural Blitz requires original receipt, actual quoted spend, cooldown and observable effect",()=>
        {
            var cmd=new GameActionCommandDto{ActionId="q1",ActionType="use_affinity_ability",
                Parameters=new(){{"ability","aesthete_culture_bomb"},{"territoryIndex","22"}}};
            var ack=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderUseCulturalAffinity",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var pre=Blitz(361);
            var post=Blitz(364);
            (OrderOutcomeKind Outcome,string Feedback) Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ack,pre,post);
            var yes=Check();
            Assert(yes.Outcome==OrderOutcomeKind.Applied && yes.Feedback.Contains("QuotedMoneyCost=10") &&
                yes.Feedback.Contains("territoryId=22"),"Did not bind a complete cultural order.");
            void Wait()=>Assert(Check().Outcome==OrderOutcomeKind.PendingOrUnverified,"Cultural result was overstated.");
            ack.ActionId="other";Wait();ack.ActionId=cmd.ActionId;
            ack.PostOrderResponseValue=null;Wait();ack.PostOrderResponseValue=1;
            ack.FailureCode="declined";Wait();ack.FailureCode="";
            post.Economy.MoneyStockRaw=91000;post.Economy.MoneyStockExact=91m;post.Economy.MoneyStock=91;Wait();
            post=Blitz(364);post.Economy.InfluenceStockRaw=100000;
            post.Economy.InfluenceStockExact=100m;post.Economy.InfluenceStock=100;Wait();
            pre.Map.ExploredTerritories[0].DominantCultureEmpireIndex=-1;Wait();
            pre.Map.ExploredTerritories[0].DominantCultureEmpireIndex=2;
            Assert(Check().Outcome==OrderOutcomeKind.Applied,"Known change of dominant culture lost.");
            post.Economy.MoneyStockRaw=null;Wait();
        });
        static EmpireCompleteHumanView Blitz(int frame)
        {
            var v=FieldView(1);var m=v.Meta;m.IsAlive=true;
            m.SandboxFrame=frame;m.BridgeVersion=ArenaRelease.Current;
            bool after=frame>361;
            v.EraAndCulture.AffinityOrientation="Cultural";
            v.Map.ExploredTerritories=[new(){TerritoryIndex=22,OwnerEmpireIndex=1,DominantCultureEmpireIndex=1}];
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=1,Turn=m.Turn,SandboxFrame=frame,Ability="aesthete_culture_bomb",
                Targets=[new(){TargetId=22,MoneyCost=10,CooldownTurns=after?4:0,FailureFlags=after?"Cooldown":"None"}]};
            var e=v.Economy;e.FixedPointScale=1000;e.MoneyStockRaw=after?90000:100000;
            e.MoneyStockExact=after?90m:100m;e.MoneyStock=after?90:100;
            e.InfluenceStockRaw=after?110000:100000;e.InfluenceStockExact=after?110m:100m;e.InfluenceStock=after?110:100;
            return v;
        }
        run("SR37-12 moving to a battle edge distinguishes non-disclosure from a visible native path failure",()=>
        {
            var cmd=new GameActionCommandDto{ActionType="goto_and_join_battle",ActionId="route",
                Parameters=new(){{"armyGuid","2380"},{"maxTurns","1"},{"battleGuid","5275"},{"tileIndex","1130"}}};
            var status=new GameActionResultDto{ActionId="route",ActionType=cmd.ActionType,OrderResponse="PlayerPathUnavailable",
                Message="A complete player route could not be confirmed. No order sent."};
            string Hint()=>SimulationOrderToolHandler.PathFailureDetail(cmd,status);
            string hidden=Hint();
            Assert(hidden.Contains("No route status was disclosed.") && hidden.Contains("No battle order was posted.") &&
                hidden.Contains("range:2380:1") && !hidden.Contains("blocked") && !hidden.Contains("Fail"),
                "Undisclosed path assigned a blocker or lost the visible recovery guide.");
            status.ActionId="other";
            Assert(!Hint().Contains("No battle order was posted."),"A different command used this denial.");
            status.ActionId="route";status.PathResultStatus="Fail";
            Assert(Hint().Contains("Battle admission was not tested.") && !Hint().Contains("disclosed"),
                "Explicit path result lost.");
            status.PathResultStatus=null;status.PostOrderResponseValue=2;
            Assert(Hint()=="","A posted order inherited missing-path advice.");
        });
        run("SR37-29 F453 shared progress stays distinct from city 949's zero local participation",()=>
        {
            var project=new QueuedConstructionDto{QueueIndex=0,ConstructionId=671,
                Category="EmpireWideConstructionParticipation",DefinitionName="WonderParticipation",
                InvestedProductionExact=415.73m,ProductionCostExact=700m,
                Presentation=new(){ProductionInvestedExact=0m,ProductionCostExact=null,ProductionGainExact=238m}};
            var timing=new ConstructionQueueTiming(700m,415.73m,true,1,true,238m,2);
            string text=BuyoutLedger.NativeProgress(project,timing);
            Assert(text.Contains("shared project total 415.73/700 Ind") && text.Contains("local participation UI 0/? Ind") &&
                !text.Contains("UI progress 0/"),"A local zero reads as pooled progress.");
            project.Presentation.ProductionInvestedExact=300m;
            Assert(BuyoutLedger.NativeProgress(project,timing).Contains("local participation UI 300/? Ind") &&
                !BuyoutLedger.NativeProgress(project,timing).Contains("715.73"),"Local reading counted twice.");
            Assert(BuyoutLedger.NativeProgress(project,timing with{Invested=null,Cost=null}).Contains("shared project total ?/? Ind"),
                "Missing parent progress was inferred from a contribution.");
            project.Category="Unit";project.Presentation.ProductionCostExact=600m;
            Assert(BuyoutLedger.NativeProgress(project,timing with{IsShared=false}).Contains("UI progress 300/600 Ind"),
                "Ordinary city line no longer conveys local production.");
        });
        run("SR37-29 one-time production reserve stays distinct from a shared project's recurring income",()=>
        {
            var v=BuildBaseEra1View();
            var city=v.Settlements.Single();
            city.Yields.Industry=238;
            city.CurrentProductionStock=177.8f;
            var q=new QueuedConstructionDto{QueueIndex=0,ConstructionId=671,DefinitionName="SharedPart",
                Category="EmpireWideConstructionParticipation",ProductionCostExact=700m,InvestedProductionExact=0m,
                Presentation=new(){ConstructionQueueFrame=293,ProductionGainExact=415.8m}};
            city.ConstructionQueue=[q];
            string Render()=>BuyoutLedger.NativeProgress(q,ConstructionQueueTiming.For(q,city,null));
            string s=Render();
            Assert(s.Contains("displayed gain 415.8 Ind") && s.Contains("city rate 238 + one-time reserve 177.8"),
                "Shared head lost the separate current allocation and income.");
            q.Presentation.ProductionGainExact=300m;q.ProductionCostExact=300m;
            Assert(Render().Contains("remaining cost caps"),"Capped shared progress counted the whole stock.");
            q.Presentation.ProductionGainExact=299m;
            Assert(!Render().Contains("one-time reserve"),"Conflicting UI amount was explained away.");
            q.Presentation.ProductionGainExact=300m;q.Presentation.ConstructionQueueFrame=null;
            Assert(!Render().Contains("one-time reserve"),"Unstamped presentation was treated as live.");
            q.Presentation.ConstructionQueueFrame=293;q.Presentation.Frozen=true;
            Assert(!Render().Contains("one-time reserve"),"Frozen production counted an allocation.");
            q.Presentation.Frozen=false;q.QueueIndex=1;
            Assert(!Render().Contains("allocation for this step"),"Queued row acquired a head allocation.");
            q.QueueIndex=0;city.CurrentProductionStock=null;
            Assert(!Render().Contains("one-time reserve"),"Missing reserve turned into a computed value.");
        });
        run("SR37-13 research and treasury panel selectors use the observed frame while notes remain historical",()=>
        {
            var v=FieldView(1);
            foreach(var tab in new[]{"research","economy","resources","treasury"}){
                var call=new LlmToolCall{Name="view_panel",ArgumentsJson="{\"tab\":\""+tab+"\"}"};
                Assert(EmpireTurnToolSession.FramePlayerPanel(call,v,"queue").StartsWith("[Panel input T"),
                    "Missing input frame for "+tab);
            }
        });
        run("SR37-29 specialist results keep exact empire nets and reject contradictory native status",()=>
        {
            EmpireCompleteHumanView Jobs(int frame,bool after){
                var v=BuildBaseEra1View();var m=v.Meta;
                m.BridgeVersion=ArenaRelease.Current;m.GameId="specialists";m.LoadId="live";m.SandboxFrame=frame;
                v.Settlements[0].Workplaces=[
                    new(){WorkplaceType="Food",AssignedPopulation=after?3:2,MaxSlots=6},
                    new(){WorkplaceType="Science",AssignedPopulation=after?2:3,MaxSlots=13}];
                return v;
            }
            var before=Jobs(100,false);var after=Jobs(103,true);
            var c=new GameActionCommandDto{ActionId="observed",ActionType="adjust_workplace_population",
                Parameters=new(){{"settlementGuid","791"},{"workplace","Science"},{"toWorkplace","Food"},{"delta","1"}}};
            var ack=new GameActionResultDto{ActionId=c.ActionId,ActionType=c.ActionType,Succeeded=true,
                OrderType="OrderMoveWorkplacePopulation",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            (OrderOutcomeKind Outcome,string Feedback) Verify()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,ack,before,after);
            var eco=after.Economy;
            eco.MoneyNetExact=5.61m;eco.MoneyNet=5.61f;eco.ResearchNetExact=244.11m;eco.ResearchNet=244.11f;
            Assert(Verify().Outcome==OrderOutcomeKind.Applied && Verify().Feedback.Contains("Science=`+244.11/t`, MoneyNet=`+5.61/t`"),
                "Lost measured net precision.");
            eco.MoneyNetExact=null;eco.MoneyNet=null;eco.ResearchNetExact=-1.751m;eco.ResearchNet=-1.751f;
            Assert(Verify().Feedback.Contains("Science=`-1.751/t`, MoneyNet=`unknown/t`"),"Invented sign or balance.");
            ack.PostOrderResponseValue=2;
            Assert(Verify().Outcome==OrderOutcomeKind.PendingOrUnverified,"Contradictory post value was accepted.");
            ack.PostOrderResponseValue=1;ack.FailureCode="Rejected";
            Assert(Verify().Outcome==OrderOutcomeKind.PendingOrUnverified,"Conflict in the same receipt was lost.");
        });
        static EmpireCompleteHumanView Catalog(int count)
        {
            var v=BuildBaseEra1View();
            var c=v.Settlements.Single();
            c.SettlementGuid=903;
            c.ConstructionQueue=[];
            c.Districts=[new(){DistrictType="Extension",Status="Built",DefinitionName="Extension_Base_Industry",
                DistrictGuid=111,TileIndex=200}];
            c.AvailableConstructions=[new(){
                IsPositionable=true,IsAvailable=true,DefinitionName="Extension_Base_Food",Category="ExtensionDistrict",
                AllowsBoroughExtension=true,ValidPlacementTileOrder="EngineTerritoryOrder",ValidPlacementTilesTotalCount=count,
                ValidPlacementTiles=Enumerable.Range(200,count).Select(t=>new DistrictPlacementOptionDto{
                    Column=t%76,Row=t/76,TerritoryIndex=3,TileIndex=t,RawTileFims=new(){Industry=1},
                    OverbuiltDistrictDefinitionName=t==203?"Extension_Base_Military":string.Empty
                }).ToList()
            }];
            return v;
        }
        static string City(EmpireCompleteHumanView v,bool full=true) =>
            EnginePanelInspector.InspectPanel(v,"cities","903:catalog",null,null,null,null,full);

        run("SR37-29 snapshot replacement signs agree with visible tags and exclude queued cells",()=>
        {
            var v=Catalog(11);var c=v.Settlements.Single();
            c.ConstructionQueue=[new(){TargetTileIndex=201,DefinitionName="Extension_Base_Science"}];
            string s=City(v);
            Assert(s.Contains("marked ReplacesBuilt 2/10") && !s.Contains("snapshot free only") &&
                !s.Contains("free snapshot hexes only") && !s.Contains("free unqueued") &&
                !s.Contains("(49,2)[Terr") && s.Contains("(48,2)[Terr") && s.Contains("(51,2)[Terr"),
                "Snapshot free-only claim contradicted marked replacements or reserved tile.");
            string shortPage=City(v,false);
            Assert(shortPage.Contains("showing 6 of 10 unqueued") && shortPage.Contains("marked ReplacesBuilt 2/10"),
                "Capped catalog confused the number of shown sites with known replacements.");
            c.AvailableConstructions.Single().ValidPlacementTileOrder="EngineEvaluation";
            string live=City(v);
            Assert(live.Contains("live visible · free 8, ReplacesBuilt 2") &&
                !live.Contains("snapshot · marked"),"Live and snapshot labels crossed.");
        });
        run("SR37 each visible project site page preserves its required queue operation and location",()=>
        {
            foreach(bool project in new[]{true,false}){
                var v=Catalog(1100);var item=v.Settlements.Single().AvailableConstructions.Single();
                item.Category=project?"HolySite":"ExtensionDistrict";
                if(project)item.DefinitionName="Extension_HolySite_Polytheism";
                item.IsEmpireWideConstruction=project;
                item.IsSharedParticipation=false;
                string full=City(v);
                var seen=new List<int>();
                int pages=0;
                for(int p=1;p<=20;p++){
                    if(!PanelPages.ReadSelection(full,p.ToString(),out string text,true))break;
                    pages++;
                    foreach(var line in text.Split('\n').Where(z=>z.Contains("[Terr#"))){
                        Assert(line.Contains("[cityId=903 item="+item.DefinitionName+"]") &&
                            line.Contains("[op=start_shared]")==project && line.Length<=1901,"missing site operation on page "+p);
                        foreach(Match loc in Regex.Matches(line,@"\((\d+),(\d+)\)\[Terr#"))
                            seen.Add(int.Parse(loc.Groups[1].Value)+76*int.Parse(loc.Groups[2].Value));
                    }
                }
                Assert(pages>=2 && seen.SequenceEqual(Enumerable.Range(200,1100)),"lost a tile or site labeling crossed pages");
            }
        });
        run("SR37-29 full city pages bind each coordinate row to city and definition without gaps",()=>
        {
            var v=Catalog(1400);
            string full=City(v);
            var cells=new List<int>();
            int parts=0;
            for(int page=1;page<=20;page++)
            {
                if(!PanelPages.ReadSelection(full,page.ToString(),out string part,true))break;
                parts++;
                foreach(string line in part.Split('\n').Where(s=>s.Contains("[Terr#")))
                {
                    Assert(line.Contains("[cityId=903 item=Extension_Base_Food]") && line.Length<=1901,
                        "A coordinate row was split or its item name disappeared.");
                    foreach(Match m in Regex.Matches(line,@"\((\d+),(\d+)\)\[Terr#"))
                        cells.Add(int.Parse(m.Groups[1].Value)+76*int.Parse(m.Groups[2].Value));
                }
            }
            Assert(parts>=3 && cells.SequenceEqual(Enumerable.Range(200,1400)),
                "Placement coordinates disappeared, duplicated or changed order at a page boundary.");
        });
        run("SR37-29 exact placement refresh is scoped and never substitutes a site or resubmits",()=>
        {
            string msg=EditableQueueToolHandler.PlacementRefresh(903,"Extension_Base_Food");
            Assert(msg.Contains("""map_city(cityId="903", previewItem="Extension_Base_Food", compact=true)""") &&
                !msg.Contains("city_queue") && !msg.Contains("(13,"),"Refresh must be a read for the exact city/item.");
        });
    }
}
