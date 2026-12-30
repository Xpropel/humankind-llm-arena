using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyMeasurements17Tests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        Run("17 measurements discard wrapped diversification amounts only when the native estimate is missing",()=>
        {
            var v=View();
            var link=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2).ExternalTrade=new TradePartnerStateDto
            {
                BaseUpkeep=0,BaseUpkeepExact=0,CurrentUpkeep=25.9f,CurrentUpkeepExact=25.9m
            };
            foreach(var flags in new[]{"NoPath","OnGoingCrisis"})
            {
                link.TradeFailureFlags=flags;
                TradeSelection.SetForecast(link,null,858993.458m,468151.421m,936302.868m,1644972.473m);
                Assert(link.TradeFailureFlags==flags && link.HasUpkeepPreview==false && link.BaseUpkeepExact==0 &&
                    link.CurrentUpkeepExact==25.9m && link.UpkeepPreview==null && link.IncreaseResourceUpkeep==null &&
                    link.DecreaseResourceUpkeep==null && link.BuyAllLuxuriesUpkeep==null && link.BuyAllStrategicsUpkeep==null &&
                    link.IncreaseResourceUpkeepExact==null && link.DecreaseResourceUpkeepExact==null &&
                    link.BuyAllLuxuriesUpkeepExact==null && link.BuyAllStrategicsUpkeepExact==null,
                    "A dependent quote survived an unusable basis or the observed charge was lost.");
                string panel=EnginePanelInspector.InspectPanel(v,"trade","2");
                Assert(panel.Contains(flags) && panel.Contains("Current=25.9/t") && panel.Contains("Base=0/t") && !panel.Contains("858993"),
                    "Flags and actual maintenance must remain visible.");
                TradeSelection.SetForecast(link,0,858993.458m,0,0,50.101m);
                Assert(link.HasUpkeepPreview==true && link.IncreaseResourceUpkeepExact==858993.458m &&
                    link.DecreaseResourceUpkeepExact==0 && link.BuyAllStrategicsUpkeepExact==50.101m,
                    "A failure flag or an arbitrary ceiling suppressed a valid estimate.");
            }
        });

        Run("Economy19 frozen phase supersedes a finite presentation estimate without rewriting its raw timer",()=>
        {
            var v=View();
            var w=new ArtificialWonderDto{IsClaimedByViewer=true,IsInConstruction=true,ClaimerEmpireIndex=v.Meta.EmpireIndex,
                IsFrozen=true,RawProductionTimer=4,RemainingTurns=4,NumberOfRemainingProductionTurns=4};
            var p=new EmpireWideConstructionDto{EmpireIndex=v.Meta.EmpireIndex,IsAllocated=true,VisibleSiteOnly=false,
                Status="Freezed",IsFrozen=true,RawProductionTimer=4,RemainingTurns=4,NumberOfRemainingProductionTurns=4};
            string card=EnginePanelInspector.FormatWonderProgressTag(v,w),site=EnginePanelInspector.FormatEwcProgressTag(v,p);
            Assert(card.Contains("FROZEN") && site.Contains("FROZEN") && !card.Contains("never") && !site.Contains("never") &&
                !card.Contains("~4t") && !site.Contains("~4t") && w.RawProductionTimer==4 && p.RemainingTurns==4,
                "The lifecycle was overwritten by a presentation timer or the original value changed.");
        });
        Run("Wonder claim reports first-owner base and only the current viewer estimate",()=>{
            var v=View();var seat=v.Meta.EmpireIndex;v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            var w=new ArtificialWonderDto{DefinitionName="Extension_ArtificialWonder_Test",Status="Claimed",
                ClaimedByEmpireIndex=seat,CurrentEmpireIndex=seat,ClaimerEmpireIndex=seat,IsClaimedByViewer=true,
                FameSource="FirstOwnerAddFame",FameOnFirstCompletion=100,FameReward=100,FirstOwnerFameBaseAmount=100,
                ViewerFameAtCurrentBonusExact=120.375m};
            v.WondersAndProjects.ArtificialWonders=[w];
            string Label()=>SimulationOrderToolHandler.ClaimFamePreview(seat,v,w);
            Assert(Label()=="Base first-owner Fame=`100`, your current-bonus estimate=`120.375` (may change before completion)",
                "Current preview or timing missing");
            w.ViewerFameAtCurrentBonusExact=null;Assert(Label()=="Base first-owner Fame=`100`","Missing estimate invented");
            w.ViewerFameAtCurrentBonusExact=0;Assert(Label().Contains("estimate=`0`"),"Explicit zero discarded");
            w.ViewerFameAtCurrentBonusExact=135;w.IsClaimedByViewer=false;Assert(!Label().Contains("135"),"Wrong owner");
            w.IsClaimedByViewer=true;w.CurrentEmpireIndex=seat+1;Assert(!Label().Contains("135"),"Transfer");
            w.CurrentEmpireIndex=seat;w.IsBuilt=true;Assert(!Label().Contains("135"),"Completed");
            w.IsBuilt=false;w.FameReward=80;Assert(!Label().Contains("135"),"Conflicting base");
            w.FameReward=100;v.WondersAndProjects.ArtificialWonders.Add(w);Assert(!Label().Contains("135"),"Duplicate card");
        });
        Run("Economy19 first owner base Fame and the current native viewer quote have distinct timing",()=>
        {
            var v=View();
            var w=new ArtificialWonderDto{DefinitionName="Visible",Status="InConstruction",IsClaimedByViewer=true,
                IsInConstruction=true,ClaimerEmpireIndex=v.Meta.EmpireIndex,CurrentEmpireIndex=v.Meta.EmpireIndex,
                FirstOwnerFameBaseAmount=100,ViewerFameAtCurrentBonusExact=120.375m,FameOnFirstCompletion=100};
            v.WondersAndProjects.ArtificialWonders=new(){w};
            string card=EnginePanelInspector.FormatWonderFameTag(w);
            Assert(card.Contains("Base first-owner Fame=`100`") && card.Contains("estimate=`120.375`") &&
                card.Contains("may change") && !card.Contains("CompletionFame") &&
                EnginePanelInspector.FormatDistrictBuildFameTag(v,w.DefinitionName).Contains("estimate=`120.375`"),
                "A definition amount was promised as a final reward or a precise current quote disappeared.");
            w.IsBuilt=true;
            Assert(!EnginePanelInspector.FirstOwnerFameLabel(w).Contains("120.375"),"A completed wonder got an anachronistic quote.");
            w.IsBuilt=false;w.IsClaimedByViewer=false;
            Assert(!EnginePanelInspector.FirstOwnerFameLabel(w).Contains("120.375"),"A foreign project got a private estimate.");
            w.IsInConstruction=false;w.ClaimerEmpireIndex=w.CurrentEmpireIndex=-1;w.ClaimCheckKnown=true;w.CanClaimNow=true;
            Assert(EnginePanelInspector.FirstOwnerFameLabel(w).Contains("120.375"),"An open wonder lost a live quote.");
            w.ViewerFameAtCurrentBonusExact=null;
            Assert(!EnginePanelInspector.FirstOwnerFameLabel(w).Contains("estimate"),"A missing bonus quote was synthesized.");
            w.FirstOwnerFameBaseAmount=0;
            Assert(EnginePanelInspector.FirstOwnerFameLabel(w).EndsWith("`0`"),"The explicit zero disappeared.");
        });
        Run("Economy19 progress preserves fractional native ratios without asserting completion",()=>
        {
            var v=View();
            var w=new ArtificialWonderDto{IsClaimedByViewer=true,IsInConstruction=true,ClaimerEmpireIndex=v.Meta.EmpireIndex,
                ProgressPercent=100,ProductionInvestedRatio=0.999m};
            var p=new EmpireWideConstructionDto{EmpireIndex=v.Meta.EmpireIndex,IsAllocated=true,VisibleSiteOnly=false,
                Status="InConstruction",ProductionInvestedRatio=0.001m,InvestedPercent=0f,ProgressPercent=0,
                CostExact=123.456m,InvestedExact=0.001m};
            string former=EnginePanelInspector.FormatWonderProgressTag(v,w), active=EnginePanelInspector.FormatEwcProgressTag(v,p);
            Assert(former.Contains("99.9%") && !former.Contains("100%") && active.Contains("0.1%") &&
                active.Contains("client display of native ratio") && w.ProgressPercent==100 && p.ProgressPercent==0,
                "Rounded archive data replaced the live ratio or rendering rewrote the wire.");
            w.ProductionInvestedRatio=0m;
            Assert(w.ProgressLabel().Contains("0%"),"Native zero disappeared.");
            w.ProductionInvestedRatio=1.01m;
            Assert(w.ProgressLabel()==null,"An out-of-range ratio was clipped to completion.");
            w.ProductionInvestedRatio=1m;w.IsBuilt=true;
            Assert(w.ProgressLabel()==null,"A completed wonder reused a live project.");
            p.Status="Freezed";p.IsFrozen=false;p.RawProductionTimer=int.MaxValue;
            Assert(p.TimerState()=="Frozen","A status-level freeze was lost to the UI failure flag getter.");
            p.Status="Finished";Assert(p.ProgressLabel()==null,"A finished slot retained current progress.");
            p.Status="InConstruction";p.VisibleSiteOnly=true;
            Assert(p.ProgressLabel()==null,"A public site marker gained private progress.");
            p.VisibleSiteOnly=false;p.EmpireIndex++;
            Assert(EnginePanelInspector.FormatEwcProgressTag(v,p)=="","A foreign row exposed a timer.");
        });

        Run("17 measurements distinguish project finish states and keep every foreign progress field private",()=>
        {
            var v=View();
            var w=new ArtificialWonderDto{IsClaimedByViewer=true,IsInConstruction=true,ProgressPercent=0,
                ProductionInvestedRatio=0,IsFrozen=false,ClaimerEmpireIndex=1,CurrentEmpireIndex=1};
            void Set(int raw)
            {
                w.RawProductionTimer=raw;
                w.RemainingTurns=w.NumberOfRemainingProductionTurns=raw is >=0 and <int.MaxValue ? raw : null;
            }
            Set(int.MaxValue);
            string panel=EnginePanelInspector.FormatWonderProgressTag(v,w);
            Assert(w.RemainingTurns==null && w.TimerState()=="NoFiniteEstimate" &&
                panel.Contains("no finite ETA") && !panel.Contains("2147483647") && panel.Contains("0%"),
                "An unbounded timer became a real count or a real zero percent was lost.");
            w.IsFrozen=true;
            Assert(w.RawProductionTimer==int.MaxValue && EnginePanelInspector.FormatWonderProgressTag(v,w).Contains("FROZEN"),
                "The native freeze getter must remain independent from the unbounded timer.");
            w.IsFrozen=false;
            Set(-2);
            Assert(w.RemainingTurns==null && w.TimerState()==null && !EnginePanelInspector.FormatWonderProgressTag(v,w).Contains("FROZEN"),
                "A legacy convention became a live frozen flag.");
            Set(-1);
            Assert(w.RemainingTurns==null && w.TimerState()==null,"Unavailable completion gained a status.");
            Set(0);
            Assert(w.TimerState()=="Finite" && w.RemainingTurns==0,"Immediate completion disappeared.");
            w.IsClaimedByViewer=false;w.ClaimerEmpireIndex=w.CurrentEmpireIndex=2;
            v.WondersAndProjects.ArtificialWonders=[w];
            Assert(!PlayerViewBoundary.HasSafeProjects(v,[]),"Private progress reached the host.");
            ProjectViewerRules.RestrictWonder(v.Meta,w,-1,null);
            Assert(!ProjectViewerRules.HasPrivateProgress(w) && PlayerViewBoundary.HasSafeProjects(v,[]),
                "A foreign wonder retained a private reading.");
            w.RawProductionTimer=-1;
            Assert(!PlayerViewBoundary.HasSafeProjects(v,[]),"A foreign raw timer code is private.");
            w.RawProductionTimer=null;
            w.IsFrozen=false;
            Assert(!PlayerViewBoundary.HasSafeProjects(v,[]),"Even a negative foreign freeze flag is private.");
        });

        Run("17 measurements preserve absent, partial and zero wonder placement counts",()=>
        {
            var w=new ArtificialWonderDto();
            var preview=new WonderPlacementPreviewDto{Succeeded=true};
            Assert(!WonderPlacementEnricher.ApplyPreviewResult(w,preview) && w.ValidPlacementSiteCount==null &&
                preview.ExclusionRadius==null && w.ValidPlacementSitesKnown!=true,"A missing count became zero.");
            preview.ValidTileCount=1;
            preview.PerSettlement=[new(){SettlementGuid=10}];
            Assert(WonderPlacementEnricher.ApplyPreviewResult(w,preview) && w.ValidPlacementSiteCount==1 &&
                w.ValidPlacementCityCount==null,"A missing settlement breakdown became zero legal cities.");
            preview.ValidTileCount=0;preview.PerSettlement[0].ValidTileCount=0;
            Assert(WonderPlacementEnricher.ApplyPreviewResult(w,preview) && w.ValidPlacementSiteCount==0 &&
                w.ValidPlacementCityCount==0,"An observed zero was lost.");
        });

        Run("17 measurements preserve real spiritual thresholds, absent followers and observed conversion refusal",()=>
        {
            var v=View();
            var rel=v.Religion;
            rel.StateReligionIndex=1;
            var own=new ReligionSummaryDto{ReligionIndex=1,Name="Example",ConversionKnown=true};
            rel.KnownReligions=[own];
            rel.TenetTiers=[new(){TierIndex=1}];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"religion",null);
            Assert(rel.StateReligionHolySiteCap==null && Panel().Contains("Followers=`unknown`") &&
                LiveSocietyReadout.Conversion(own,v)=="Unknown" &&
                ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(rel,1,v)<0,
                "Unobserved followers, limits or conversion became known.");
            own.CanConvertTo=false; own.FollowersCount=0; rel.StateReligionHolySiteCap=0;
            rel.TenetTiers[0].FollowersThreshold=0;rel.TenetTiers[0].NumberOfRemainingTenets=0;
            Assert(Panel().Contains("holy site cap `0`") && Panel().Contains("Followers=`0`") &&
                ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(rel,1,v)==0 &&
                ActionAvailabilityEvaluator.ResolveTenetTierRemainingTenets(rel,1)==0 &&
                LiveSocietyReadout.Conversion(own,v)=="False","A true zero or refusal became unknown.");
        });

        Run("17 measurements preserve precise treaty prices, unknown contact readings and zero cooldown",()=>
        {
            var v=View();
            var m=new MinorFactionRelationDto{MinorEmpireIndex=4,LiveTreatyQuotes=true,EnactedTreatiesKnown=true,
                PatronizeFailures="NotInContactWithMinor",EnactTreatyFailures=["OpenContact=None"],
                EnactTreatyCosts=[32768],EnactTreatyCostsExact=[32768.001m]};
            v.Diplomacy.KnownMinorFactions=[m];
            v.Economy.InfluenceStock=32768;v.Economy.InfluenceStockExact=32768;
            Assert(!ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m) &&
                EnginePanelInspector.FormatMinorPatronagePanelDetail(m).Contains("32768.001") &&
                m.IsPeaceful==null && m.SameReligion==null && m.EnactedTreatiesCount==null &&
                m.MoneyInvestmentLevel==null && m.PatronageLevelApplied==null,"A rounded quote or unknown state enabled contact.");
            v.Economy.InfluenceStockExact=32768.001m;
            Assert(ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m),"The exact balance must suffice.");
            m.EnactTreatyCostsExact[0]=null;
            Assert(m.TreatyInfluenceCostExact(0)==null && !ActionAvailabilityEvaluator.CanInteractWithMinorNow(v,m),
                "A missing exact price fell back to an incidental Single.");
            m.EnactTreatyCostsExact[0]=0;
            Assert(m.TreatyInfluenceCostExact(0)==0,"A zero influence cost was lost.");
            var q=new GrievanceOpportunityDto();
            var zone=new DemilitarizationState();
            Assert(q.CooldownTurns==null && q.NumberOfUsableGrievances==null && zone.Cooldown==null,
                "Missing expiry, count or cooldown was measured as zero.");
            zone.Cooldown=0; q.NumberOfUsableGrievances=0;
            Assert(zone.Cooldown==0 && q.NumberOfUsableGrievances==0,"A zero expiry/count was lost.");
        });
    }
}
