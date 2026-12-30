using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLedger17Tests(Action<string,Action> Run)
    {
        static EmpireResourceStateDto Copper()=>new()
        {
            Name="Strategic02",MapResourceName="Resource41",LocalizedName="Copper",
            IsStrategic=true,HasAppeared=true,IsDiscovered=true,HaveGodAccess=false
        };
        static EmpireCompleteHumanView View(EmpireResourceStateDto row)
        {
            var view=new EmpireCompleteHumanView();
            view.Meta.EmpireIndex=1;view.Meta.Turn=299;view.Meta.NumberOfMajorEmpires=4;
            view.Meta.BridgeVersion="0.6.17";
            view.Meta.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=2}];
            view.Economy.Resources=[row];
            return view;
        }
        static string Panel(EmpireCompleteHumanView view)=>EnginePanelInspector.InspectPanel(view,"economy",null);

        Run("Resources11: native supremacy depends on production even when imported access meets a city card",()=>
        {
            var r=new EmpireResourceStateDto{Name="Luxury19",MapResourceName="Resource07",IsDiscovered=true,
                HasAppeared=true,HaveGodAccess=false,IsWondrous=false,WondrousDefinitionName="Workshop_07",
                HasResourceSupremacy=false,WondrousTechnologyKnown=true,WondrousTechnologyResearched=true,
                WondrousTechnologyName="Tech_X",ResourceDepositSupremacyRatioExact=0.375m,WorldTotalDepositsCount=7,
                SupremacyConstructionMinimum=3,SupremacyConstructionOptimal=3,NativeSupremacyRequiredCount=3,
                ProducedAccessCount=1,TotalAccessCount=5,TotalAccessCountExact=5};
            var v=View(r);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.KnownFameStandings.AddRange([new(){EmpireIndex=0},new(){EmpireIndex=3}]);
            var item=new AvailableConstructionDto{DefinitionName=r.WondrousDefinitionName,RequiredResources=[
                new(){ResourceDefinitionName=r.Name,ResourceName=r.MapResourceName,MinimalLevelAccess=3,OptimalLevelAccess=3}]};
            string Read(bool full=true)=>CatalogQuote.Access(v,item,full);
            const string expected="Supremacy produced=1, required=3, met=False";
            Assert(Read().Contains("access 5, min 3, optimal 3") && Read().Contains(expected) && Read(false).Contains(expected),
                "Pooled access replaced the production test.");
            r.NativeSupremacyRequiredCount=null;
            Assert(ResourceLedger.Required(v,r)==null && Read().Contains("Supremacy produced=1, met=False") &&
                !Read().Contains("required="),"An ordinary amount replaced a missing supremacy threshold.");
            r.ProducedAccessCount=null;
            Assert(Read().Contains("produced=unknown"),"Missing production became zero.");
            item.DefinitionName="Normal_07";
            Assert(!Read().Contains("Supremacy"),"Ordinary resource access became a monopoly.");
            item.DefinitionName=r.WondrousDefinitionName;r.HaveGodAccess=true;
            Assert(Read()=="","Hidden resource disclosed.");
        });

        Run("Economy19 open supply and native seller budgets never combine into synthetic buying power",()=>
        {
            var r=Copper();var v=View(r);v.Meta.BridgeVersion=ArenaRelease.Current;
            r.TotalAccessCount=1;r.TotalAccessCountExact=1;
            var offer=new TradedResourceOfferDto{ResourceName=r.Name,ResourceType=r.MapResourceName,IsStrategic=true,
                PurchasedCount=1,AvailableCount=4,AffordableCount=0,MoneyCost=13.25f,MoneyCostExact=13.25m,
                IncreaseTradeFailures="None"};
            var link=new TradePartnerStateDto{TradeFailureFlags="None",IsStrategicTradeAllowed=true,Offers=[offer]};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,ExternalTrade=link}];
            string Detail()=>EnginePanelInspector.TryInspectResource(v,"resource:"+r.Name,out var result)?result:"";
            string text=Detail();
            Assert(ResourceLedger.Offers(v,r).OpenCapacity==3 && text.Contains("AffordableCount=`0`") &&
                text.Contains("additional license=`13.25`") && r.BuyableAccesses==null,
                "Additional supply was sold as affordable units.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            Assert(ResourceLedger.Offers(v,r).OpenCapacity==null,"An unavailable known partner became zero capacity.");
            v.Meta.KnownFameStandings.RemoveAll(x=>x.EmpireIndex==3);
            offer.AffordableCount=-1;
            Assert(Detail().Contains("AffordableCount=`-1`") && !Detail().Contains("short supply"),
                "A negative quote was lost or treated as a supplier receipt.");
            offer.AffordableCount=2;link.TradeFailureFlags="War";
            Assert(ResourceLedger.Offers(v,r).OpenCapacity==0 && ResourceLedger.Offers(v,r).Bought==1 &&
                Detail().Contains("PartnerFlags=`War`"),"Blocked link contributed capacity or lost the purchase.");
            link.TradeFailureFlags="None";link.IsStrategicTradeAllowed=false;
            Assert(ResourceLedger.Offers(v,r).OpenCapacity==0,"A forbidden category contributed supply.");
            link.IsStrategicTradeAllowed=true;link.TradeFailureFlags="";
            Assert(ResourceLedger.Offers(v,r).OpenCapacity==null && !Detail().Contains("AffordableCount"),
                "Missing link information became an observed budget.");
            link.TradeFailureFlags="None";v.Meta.KnownFameStandings.RemoveAll(a=>a.EmpireIndex==2);
            Assert(!Detail().Contains("13.25") && ResourceLedger.Offers(v,r).OpenCapacity==null,
                "An uncontacted supplier entered the estimate.");
        });
        Run("Economy19 frozen sources explain a possible gap without changing access or counting a source twice",()=>
        {
            var r=Copper();var v=View(r);
            v.Settlements=[new(){SettlementGuid=22}];
            r.TotalAccessCount=4;r.TotalAccessCountExact=4m;
            r.Receipt=new(){Cities=1,Foreign=1,AccessesFromCities=[new(){SettlementGuid=22,Value=2,Frozen=true}],
                AccessesFromOutposts=[]};
            string Text()=>EnginePanelInspector.ResourceReceiptText(v,r,false);
            Assert(Text().Contains("Visible frozen subtotal=`2`") && Text().Contains("same size as the ledger gap") &&
                Text().Contains("do not add to TotalAccess") && ResourceLedger.Access(r)==4 && r.Receipt.Cities==1,
                "A frozen contribution was silently added back.");
            r.TotalAccessCount=2;r.TotalAccessCountExact=2m;
            Assert(!Text().Contains("same size as") && Text().Contains("Visible frozen subtotal"),
                "A frozen source incorrectly guaranteed a discrepancy.");
            r.Receipt.AccessesFromOutposts=null;
            Assert(!Text().Contains("Visible frozen subtotal"),"A partial receipt was called a complete subtotal.");
        });
        Run("Production and extraction use different native measures on the T300 copper row",()=>
        {
            var row=Copper();
            row.ExtractedInOwnTerritories=29;row.DepositsInOwnTerritories=29;
            row.ProducedAccessCount=45;row.TotalAccessCountExact=58;row.TotalAccessCount=58;
            var v=View(row);
            foreach(bool compact in new[]{false,true})
            {
                string text=EnginePanelInspector.FormatOwnResourceAccessSummary(v,row,compact);
                Assert(text.Contains("OwnExtracted=`29`") && text.Contains("Produced=`45`") &&
                    text.Contains("OwnAccesses=`29/29`"),"Production or owned access units replaced extracted counts.");
            }
        });
        Run("Ledger 17: missing source metadata, zero, false and fractional quantities survive serialization",()=>
        {
            var empty=JsonSerializer.Deserialize<EmpireResourceStateDto>("{}")!;
            Assert(empty.TotalAccessCount==null && empty.ProducedAccessCount==null &&
                empty.ExtractedInOwnTerritories==null && empty.DepositsInOwnTerritories==null &&
                empty.WorldTotalDepositsCount==null && empty.BuyableAccesses==null && empty.SupremacyRequiredCount==null &&
                empty.IsWondrous==null && empty.HaveGodAccess==null && empty.IsResourceUnlocked==null &&
                empty.IsExtractionUnlocked==null && empty.WondrousTechnologyResearched==null,
                "Missing rows acquired a default measurement.");
            var row=Copper();
            row.TotalAccessCount=0.00390625f;row.TotalAccessCountExact=0.00390625m;
            row.ProducedAccessCount=0m;row.IsWondrous=false;
            var restored=JsonSerializer.Deserialize<EmpireResourceStateDto>(JsonSerializer.Serialize(row))!;
            Assert(restored.ProducedAccessCount==0 && restored.IsWondrous==false &&
                ResourceLedger.Total(restored)=="0.00390625","Observed zero or subunit lost.");
            restored.TotalAccessCountExact=1;
            Assert(ResourceLedger.Access(restored)==null,"Different snapshots merged.");
        });
        Run("Ledger 17: exact resource identity and access distinguish missing, unknown and unavailable types",()=>
        {
            var row=Copper();var view=View(row);
            var text=Panel(view);
            Assert(text.Contains("ResourceId=`Strategic02`") && text.Contains("MapId=`Resource41`") &&
                text.Contains("TotalAccess=`unknown`") && text.Contains("Produced=`unknown`") &&
                !text.Contains("Missing among revealed types") && !text.Contains("0 base per-copy"),"Unreported ledger hidden or called missing. "+text);
            row.TotalAccessCount=0;
            Assert(Panel(view).Contains("Missing among revealed types (1)"),"Measured zero not recognized.");
            row.TotalAccessCount=0.00390625f;
            Assert(Panel(view).Contains("Accessed=`1/1`") && Panel(view).Contains("TotalAccess=`0.00390625`"),
                "Positive subunit counted as absent.");
            row.HasAppeared=false;
            Assert(!Panel(view).Contains("Strategic02"),"Unappeared resource disclosed.");
            row.HasAppeared=true;row.IsDiscovered=false;
            Assert(!Panel(view).Contains("Strategic02"),"Undiscovered resource disclosed.");
            row.IsDiscovered=true;row.HaveGodAccess=true;
            Assert(!Panel(view).Contains("Strategic02") && ResourceLedger.Access(row)==null,"Observer ledger entered a player panel.");
        });
        Run("Ledger 17: exploit status and unbuilt areas are observations, not access forecasts",()=>
        {
            var row=Copper();var view=View(row);
            row.ExtractedInOwnTerritories=7;row.DepositsInOwnTerritories=15;row.ProducedAccessCount=1.25m;
            ResourceDepositDto Deposit(int id,bool? extractor)=>new(){DepositIndex=id,TileIndex=id,TerritoryIndex=3,
                OwnerEmpireIndex=1,ResourceName="Resource41",HasExtractor=extractor,ExtractorStateKnown=extractor.HasValue};
            var hidden=Deposit(5,true);hidden.OwnerEmpireIndex=3;
            var other=Deposit(6,true);other.ResourceName="Resource02";
            view.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=1,
                ExploredResourceDeposits=[Deposit(0,null),Deposit(1,true),Deposit(2,false),hidden,other]}];
            string text=EnginePanelInspector.FormatOwnResourceAccessSummary(view,row,false);
            Assert(text.Contains("7/15") && text.Contains("1.25") && text.Contains("extractor=1, absent=1, unknown=1") &&
                !text.Contains("+8"),"A substitute resource, fogged mine or foreign territory changed the ledger.");
        });
        Run("Ledger 17: licenses, shared access, market availability and actual foreign delivery remain independent",()=>
        {
            var row=Copper();var view=View(row);
            row.TotalAccessCount=10;row.BuyableAccesses=13;row.Receipt=new(){Foreign=2,Cities=7,Spy=1};
            var offer=new TradedResourceOfferDto{ResourceName=row.Name,ResourceType=row.MapResourceName,AvailableCount=8,
                PurchasedCount=4,SharedCount=1,IncreaseTradeFailures="None"};
            view.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,ExternalTrade=new(){Offers=[offer]}}];
            string text=Panel(view);
            Assert(text.Contains("BoughtFromForeign=`4`") && text.Contains("Foreign=`2`") &&
                !text.Contains("LedgerBuyable") && text.Contains("OpenOfferCapacity=`4`") &&
                text.Contains("Shared=`1`"),"License was substituted for observed supply.");
            row.TotalAccessCount=null;
            Assert(Panel(view).Contains("Foreign=`2`") && Panel(view).Contains("TotalAccess=`unknown`"),
                "A missing total erased the separately measured delivery.");
            offer.IncreaseTradeFailures=null!;
            Assert(ResourceLedger.Offers(view,row).OpenCapacity==null,"Missing market permission treated as enabled.");
            view.Diplomacy.MajorRelations[0].OtherEmpireIndex=3;
            Assert(ResourceLedger.Offers(view,row).Bought==null,"An uncontacted partner contributed license data.");
        });
        Run("Ledger 17: a scenario minimum of zero still needs a visible measurement",()=>
        {
            var frames=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            var plan=new ScenarioPlan{SeatCount=4,SourceTitle="stock",SourceTurn=127,TargetTurn=127,
                Require={new(){Seat=1,MinimumAccess=new(){{"Strategic02",0}}}}};
            var item=Copper();frames[1].Economy.Resources=[item];
            Assert(plan.Check(frames).Any(),"Missing access passed a nonnegative minimum.");
            item.TotalAccessCount=0;
            Assert(!plan.Check(frames).Any(),"Known zero failed a zero minimum.");
            item.HasAppeared=false;
            Assert(plan.Check(frames).Any(),"An unrevealed resource affected the experiment.");
            item.HasAppeared=true;item.HaveGodAccess=true;
            Assert(plan.Check(frames).Any(),"An observer-only reading affected the experiment.");
        });
        Run("Ledger 17: native values come from the same seat without local cursor leakage",()=>
        {
            var tooltip=V065Code("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs");
            var ai=V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Assert(tooltip.Contains("CheckResourceSupremacyPrerequisite") && !tooltip.Contains("FixedPoint.Ceiling(") &&
                tooltip.Contains("!DiplomaticViewerRules.KnowsMajor(viewer,i)") &&
                tooltip.Contains("if (met || !complete") && tooltip.Contains("dto.WondrousTechnologyResearched!=true") &&
                !tooltip.Contains("new RequestResourceEffectEvaluation") && ai.Contains("uiInfo.Value.EmpireIndex!=viewer") &&
                ai.Contains("index != slot") && tooltip.Contains("(int)rt!=slot") && ai.Contains("ui.ResourceUnlockInfo.ResourceType!=resource"),
                "Unbound UI row or unverified global denominator.");
        });
        Run("Ledger 17: static unlock metadata and current permission do not override each other",()=>
        {
            var row=Copper();row.NeedToBeUnlocked=true;row.UnlockInfo="Technology|T4|";
            string Tag()=>Panel(View(row));
            Assert(Tag().Contains("ResourceUnlocked=unknown") && !Tag().Contains("NeedsUnlock"),"Static definition became a current prohibition.");
            row.IsResourceUnlocked=true;
            Assert(!Tag().Contains("NeedsUnlock") && Tag().Contains("UnlockSource=Technology|T4|"),"Completed unlock still shown pending.");
            row.IsResourceUnlocked=false;
            Assert(Tag().Contains("NeedsUnlock(Technology|T4|)"),"Confirmed lock lost.");
        });
        Run("Ledger 19: only a current, positive native supremacy slot reaches the visible luxury tooltip",()=>
        {
            var row=new EmpireResourceStateDto{Name="Luxury19",MapResourceName="Resource07",HasAppeared=true,
                IsDiscovered=true,IsWondrous=false,ProducedAccessCount=2.5m,ResourceDepositSupremacyRatioExact=0.375m,
                WorldTotalDepositsCount=7,WondrousTechnologyKnown=true,WondrousTechnologyName="UnlockedTech",
                WondrousTechnologyResearched=true,HasResourceSupremacy=false,HaveGodAccess=false,
                WondrousDefinitionName="Wondrous",SupremacyConstructionMinimum=3m,SupremacyConstructionOptimal=3m};
            var view=View(row);view.Meta.BridgeVersion=ArenaRelease.Current;
            int? Count()=>ResourceSupremacyScope.VisibleCount(view.Meta,row);
            Assert(Count()==null,"An incomplete contact list disclosed the map threshold.");
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            Assert(Count()==3 && ResourceLedger.NativeRequirement(view,row)==null,
                "A missing forwarded value was inferred by the client.");
            row.NativeSupremacyRequiredCount=Count();
            Assert(ResourceLedger.NativeRequirement(view,row)==3 && ResourceLedger.ScopedPrerequisites(view,row) &&
                Panel(view).Contains("native supremacy requirement") && Panel(view).Contains("Supremacy=`2.5/3`"),
                "A current seat-bound count did not reach the economics panel.");
            row.NativeSupremacyRequiredCount=4;
            Assert(!ResourceLedger.ScopedPrerequisites(view,row) && !Panel(view).Contains("native supremacy requirement"),
                "Contradictory native count credited.");
            row.NativeSupremacyRequiredCount=3;
            foreach(var mutation in new Action<EmpireResourceStateDto>[] {
                r=>r.WondrousTechnologyKnown=null,r=>r.WondrousTechnologyResearched=false,
                r=>r.WondrousOwnerEmpireIndex=3,r=>r.IsWondrous=true,r=>r.HaveGodAccess=null,
                r=>r.IsStrategic=true,r=>r.HasAppeared=false,r=>r.IsDiscovered=false,
                r=>r.WorldTotalDepositsCount=0,r=>r.ResourceDepositSupremacyRatioExact=null,
                r=>r.HasResourceSupremacy=true,r=>r.ProducedAccessCount=3m,r=>r.ProducedAccessCount=null,
                r=>r.SupremacyConstructionOptimal=null,r=>r.SupremacyConstructionOptimal=4m,
                r=>r.SupremacyConstructionMinimum=r.SupremacyConstructionOptimal=0m,
                r=>r.SupremacyConstructionMinimum=r.SupremacyConstructionOptimal=3.125m,
                r=>r.SupremacyRequiredCount=3 })
            {
                var changed=JsonSerializer.Deserialize<EmpireResourceStateDto>(JsonSerializer.Serialize(row))!;
                mutation(changed);
                Assert(ResourceSupremacyScope.VisibleCount(view.Meta,changed)==null &&
                    !ResourceLedger.ScopedPrerequisites(view,changed),"Unsafe or non-integral count accepted.");
            }
            view.Meta.BridgeVersion="0.6.18";
            Assert(ResourceLedger.NativeRequirement(view,row)==null,"An archived formula was read as a native slot.");
        });

        Run("Ledger 17: supremacy uses only a public luxury denominator and separates native verdict from UI calculation",()=>
        {
            var row=new EmpireResourceStateDto{Name="Luxury19",MapResourceName="Resource07",HasAppeared=true,IsDiscovered=true,
                ProducedAccessCount=2.5m,ResourceDepositSupremacyRatioExact=0.375m,WorldTotalDepositsCount=7,
                WondrousTechnologyResearched=true,HasResourceSupremacy=false,HaveGodAccess=false};
            var view=View(row);
            Assert(ResourceLedger.Required(view,row)==null && !Panel(view).Contains("world access units"),
                "An incomplete contact set exposed the world supply.");
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            string text=Panel(view);
            Assert(ResourceLedger.Required(view,row)==null && text.Contains("minimum unavailable") &&
                text.Contains("Supremacy=`2.5/unknown`") && text.Contains("SupremacyMet=`False`"),
                "Invented a threshold from world count and ratio.");
            row.NativeSupremacyRequiredCount=3;
            Assert(ResourceLedger.Required(view,row)==null && !Panel(view).Contains("recorded, world"),"Legacy calculation leaked into live data.");
            row.WondrousDefinitionName="Manufactory";
            row.SupremacyConstructionMinimum=5.125m;
            row.SupremacyConstructionOptimal=7.5m;
            Assert(ResourceLedger.Required(view,row)==5.125m && Panel(view).Contains("Supremacy=`2.5/5.125`") &&
                Panel(view).Contains("Construction optimal=`7.5`") && ResourceLedger.ScopedPrerequisites(view,row),
                "Native quantity was recomputed or rounded.");
            row.SupremacyConstructionMinimum=0;
            Assert(ResourceLedger.Required(view,row)==0,"Native zero lost.");
            row.WorldTotalDepositsCount=null;
            Assert(!ResourceLedger.ScopedPrerequisites(view,row) && !Panel(view).Contains("Construction optimal="), "Unscoped requirement visible.");
            Assert(ResourceLedger.Required(view,row)==null && !Panel(view).Contains("world access units"),"Missing global denominator inferred.");
            row.WorldTotalDepositsCount=7;row.WondrousTechnologyResearched=false;
            Assert(ResourceLedger.Required(view,row)==null && !Panel(view).Contains("world access units"),"Locked tooltip made a quote.");
            row.SupremacyRequiredCount=3;
            Assert(ResourceLedger.Required(view,row)==null,"A legacy computed threshold bypassed live fog of war.");
        });
    }
}
