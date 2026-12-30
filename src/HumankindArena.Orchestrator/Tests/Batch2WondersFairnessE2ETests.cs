using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 2 (P0-B) regression suite part 3 (Tests #147-#150):
/// wonder / shared-project / national-project engine truth (no hardcoded Fame or name heuristics), the
/// fairness/whitelist gate (comment-aware UI-snapshot ban extension, four-empire symmetry, foreign private
/// field redaction), the prompt end-to-end integration (excluded-tool summary + legacy byte-compatible gate)
/// and the Batch 2 test-suite hygiene checks.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunBatch2WondersFairnessE2ETests(Action<string, Action> Run)
    {
        Run("Project visibility checks current owner, contact, fog, coordinates, and private project links", () =>
        {
            for (int e = 0; e < 4; e++)
            {
                int other = (e + 1) % 4;
                var meta = new TurnMetaAndVictoryState { EmpireIndex = e, NumberOfMajorEmpires = 4, WorldWidth = 10, WorldHeight = 8 };
                ArtificialWonderDto Sample(int owner) => new() { Row = 0, Column = 0, BuiltTileIndex = 0, IsBuilt = true,
                    CurrentEmpireIndex = owner, ClaimerEmpireIndex = e, ClaimedByEmpireIndex = e, IsClaimedByViewer = true,
                    EmpireWideConstructionIndex = 8, PlacementSettlementGuid = 33, PlacementSettlementName = "private" };
                var unknown = Sample(other);
                ProjectViewerRules.RestrictWonder(meta, unknown, 0, _ => true);
                Assert(unknown.CurrentEmpireIndex == null && unknown.Column == -1 && unknown.Row == -1 &&
                    unknown.BuiltTileIndex == -1 && unknown.EmpireWideConstructionIndex == -1 &&
                    unknown.PlacementSettlementGuid == 0 && unknown.PlacementSettlementName.Length == 0, "Contact bypass.");
                meta.KnownFameStandings.Add(new() { EmpireIndex = other });
                var fog = Sample(other);
                ProjectViewerRules.RestrictWonder(meta, fog, 0, _ => false);
                Assert(fog.Column < 0 && fog.Row < 0 && fog.BuiltTileIndex < 0 && fog.CurrentEmpireIndex == other,
                    "A previous owner retained live position.");
                var seen = Sample(other);
                ProjectViewerRules.RestrictWonder(meta, seen, 0, index => index == 0);
                Assert(seen.BuiltTileIndex == 0 && seen.EmpireWideConstructionIndex < 0, "Tile zero or foreign slot.");
                var view = new EmpireCompleteHumanView { Meta = meta };
                view.WondersAndProjects.ArtificialWonders.Add(seen);
                var site = new EmpireWideConstructionDto { EmpireIndex = other, TileIndex = 0,
                    IsAllocated = true, Status = "Visible" };
                view.WondersAndProjects.EmpireWideConstructions.Add(site);
                Assert(PlayerViewBoundary.HasSafeProjects(view, new() { 0 }) &&
                    !PlayerViewBoundary.HasSafeProjects(view, new()), "Host did not verify current tile.");
                site.VisibleSiteOnly=true;
                site.Status=null;
                Assert(PlayerViewBoundary.HasSafeProjects(view,new(){0}),"A visible site needs no fabricated project status.");
                site.PresentationFailureFlags="None";
                Assert(!PlayerViewBoundary.HasSafeProjects(view,new(){0}),"A private eligibility flag leaked.");
                site.PresentationFailureFlags=null;
                site.Status="InConstruction";
                Assert(!PlayerViewBoundary.HasSafeProjects(view,new(){0}),"Foreign state leaked with a visible-site label.");
                site.Status=null;
                site.Invested = 0;
                Assert(!PlayerViewBoundary.HasSafeProjects(view, new() { 0 }), "Foreign investment reached host.");
                site.Invested = null;
                site.CostExact = 0m;
                Assert(!PlayerViewBoundary.HasSafeProjects(view, new() { 0 }), "Foreign exact cost reached host.");
                site.CostExact = null;
                site.ProductionGainRatio = 0m;
                Assert(!PlayerViewBoundary.HasSafeProjects(view, new() { 0 }), "Foreign gain ratio reached host.");
                site.ProductionGainRatio = null;
                site.NumberOfRemainingProductionTurns = 0;
                Assert(!PlayerViewBoundary.HasSafeProjects(view, new() { 0 }), "Foreign raw timer reached host.");
                site.NumberOfRemainingProductionTurns = null;
                seen.Column = 1;
                Assert(!PlayerViewBoundary.HasSafeProjects(view, new() { 0 }), "Inconsistent coordinates reached host.");
                var own = Sample(e);
                ProjectViewerRules.RestrictWonder(meta, own, 0, _ => false);
                Assert(own.Column == 0 && own.PlacementSettlementGuid == 33, "Own project lost.");
                Assert(!ProjectViewerRules.VisibleSite(meta, other, 80, _ => true), "Out of bounds.");
                ProjectViewerRules.RestrictWonder(meta, own, 1, _ => true);
                Assert(own.Column == -1 && own.BuiltTileIndex == -1, "Mixed coordinates.");
            }
        });
        Run("147. Batch2 Wonders/EWC/National Projects: Engine Fame & Cost (No +100 Guess), Shared-Project Ratio/Frozen Progress, Independent Placement and Claim Checks & Legacy Degradation", () =>
        {
            // (a) ArtificialWonder engine fields render real values; unknown stays Unknown and never the old +100.
            var wonder = Batch2MakeWonder();
            Batch2AssertContains(EnginePanelInspector.FormatWonderFameTag(wonder), "+250", "engine FirstOwner Fame must render the real amount");
            Batch2AssertContains(EnginePanelInspector.FormatWonderCostTag(wonder), "Cost=`1200` Ind", "engine production cost must render the real amount");
            Batch2AssertContains(EnginePanelInspector.FormatWonderCostTag(wonder), "CostSource=`EngineDefCost`", "wonder cost provenance");
            Batch2AssertContains(EnginePanelInspector.FormatWonderPlacementTag(wonder), "Land; not Ocean", "structured placement requirement summary");
            Assert(EnginePanelInspector.ResolveWonderFameValue(wonder) == 250f,
                "ResolveWonderFameValue must return the structured engine Fame.");

            var unknownFameWonder = Batch2MakeWonder();
            unknownFameWonder.FameOnFirstCompletion = null;
            unknownFameWonder.FameReward = null;
            string unknownFameTag = EnginePanelInspector.FormatWonderFameTag(unknownFameWonder);
            Batch2AssertContains(unknownFameTag, "Fame=`Unknown`", "an unresolved wonder Fame must render Unknown");
            Batch2AssertNotContains(unknownFameTag, "+100", "an unresolved wonder Fame must never fall back to the old +100 guess.");
            Assert(EnginePanelInspector.ResolveWonderFameValue(unknownFameWonder) == null,
                "ResolveWonderFameValue must return null when no structured Fame exists.");

            var unknownCostWonder = Batch2MakeWonder();
            unknownCostWonder.EngineProductionCost = null;
            unknownCostWonder.ProductionCost = null;
            Batch2AssertContains(EnginePanelInspector.FormatWonderCostTag(unknownCostWonder), "Cost=`Unknown`", "unknown wonder cost must stay Unknown");

            var zeroSiteWonder = Batch2MakeWonder();
            zeroSiteWonder.ValidPlacementSiteCount = 0;
            zeroSiteWonder.ValidPlacementCityCount = 0;
            string zeroSiteTag = EnginePanelInspector.FormatWonderClaimDiagnosticsTag(Batch2BaseView(0), zeroSiteWonder);
            Batch2AssertContains(zeroSiteTag, "0 ENGINE-VALID PLACEMENT SITES", "0 placement-site claim pre-check warning");
            Batch2AssertContains(zeroSiteTag, "check the claim flags separately", "Placement and claim checks are independent.");
            Batch2AssertContains(EnginePanelInspector.FormatWonderClaimDiagnosticsTag(Batch2BaseView(0), wonder),
                "ValidSites=`3`, cities=`1`", "positive placement-site evidence must render the engine count");

            var globalBlockView = Batch2BaseView(0);
            globalBlockView.WondersAndProjects.ClaimAnyWonderFailures = "NotEnoughInfluence";
            var unclaimableView = Batch2BaseView(0);
            var wonderDefaults = new ArtificialWonderDto();
            Assert(wonderDefaults.ClaimerEmpireIndex == null && wonderDefaults.CurrentEmpireIndex == null &&
                   wonderDefaults.EraAtWhichItWasClaimed == -1 && wonderDefaults.NumberOfRemainingProductionTurns == null &&
                   !wonderDefaults.CanUnclaimNow && wonderDefaults.UnclaimFailureFlags.Length == 0 && !wonderDefaults.IsBuilt &&
                   wonderDefaults.WonderInfluenceThreshold == null && !wonderDefaults.IsClaimedByViewer && wonderDefaults.CanPlaceNow == null &&
                   wonderDefaults.EngineProductionCost == null && wonderDefaults.IsEngineProductionCostExact==null &&
                   wonderDefaults.ProductionCostSource == null && wonderDefaults.FameOnFirstCompletion == null &&
                   wonderDefaults.FameSource == null && wonderDefaults.ProgressPercent == null && wonderDefaults.RemainingTurns == null &&
                   wonderDefaults.IsFrozen==null && wonderDefaults.ValidPlacementSitesKnown == null &&
                   wonderDefaults.ValidPlacementSiteCount == null && wonderDefaults.ValidPlacementCityCount == null &&
                   wonderDefaults.TerrainRequirementSummary == null && wonderDefaults.RequiresCoastalWater == null &&
                   wonderDefaults.PlacementRequirements == null && wonderDefaults.PlacementRulesKnown == null,
                "ArtificialWonderDto must default every Batch 2 lifecycle/progress field fail-closed.");
            Batch2AssertContains(EnginePanelInspector.FormatWonderClaimDiagnosticsTag(globalBlockView, new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                Status = "Available",
                ClaimedByEmpireIndex = -1,
                CanClaimNow = false
            }), "ClaimAny=LOCKED(`NotEnoughInfluence`)", "global CanClaimAnyArtificialWonder flags must be surfaced");

            // (b) Wonder lifecycle progress/claim diagnostics are viewer-only (foreign rows never leak them).
            var ownClaimedWonder = Batch2MakeWonder();
            ownClaimedWonder.ClaimedByEmpireIndex = 0;
            ownClaimedWonder.ClaimerEmpireIndex = 0;
            ownClaimedWonder.CurrentEmpireIndex = 0;
            ownClaimedWonder.IsClaimedByViewer = true;
            ownClaimedWonder.Status = "Claimed";
            ownClaimedWonder.CanPlaceNow = true;
            ownClaimedWonder.CanUnclaimNow = true;
            ownClaimedWonder.ProgressPercent = 40;
            ownClaimedWonder.RemainingTurns = 3;
            ownClaimedWonder.PlacementSettlementGuid = 791UL;
            ownClaimedWonder.PlacementSettlementName = "Babylon";
            string ownViewTag = EnginePanelInspector.FormatWonderClaimDiagnosticsTag(Batch2BaseView(0), ownClaimedWonder);
            Batch2AssertContains(ownViewTag, "Unclaim=READY", "own claimed wonder unclaim availability");
            Batch2AssertContains(ownViewTag, "Place=READY via `city_queue(cityId, op=\"start_shared\"", "own claimed wonder placement availability");
            string ownProgressTag = EnginePanelInspector.FormatWonderProgressTag(Batch2BaseView(0), ownClaimedWonder);
            Batch2AssertContains(ownProgressTag, "Progress=`40%`", "wonder own-build progress percent");
            Batch2AssertContains(ownProgressTag, "Remaining=`~3t`", "wonder own-build remaining turns");
            Batch2AssertContains(ownProgressTag, "PlacedIn=`Babylon`", "wonder placement settlement");
            var frozenWonder = Batch2MakeWonder();
            frozenWonder.IsClaimedByViewer = true;
            frozenWonder.RemainingTurns = -2;
            Batch2AssertContains(EnginePanelInspector.FormatWonderProgressTag(Batch2BaseView(0), frozenWonder),
                "Remaining=`FROZEN/never`", "RemainingTurns=-2 must render as frozen/never");
            var productionTurnsWonder = Batch2MakeWonder();
            productionTurnsWonder.IsClaimedByViewer = true;
            productionTurnsWonder.NumberOfRemainingProductionTurns = 5;
            Batch2AssertContains(EnginePanelInspector.FormatWonderProgressTag(Batch2BaseView(0), productionTurnsWonder),
                "Remaining=`~5t`", "legacy NumberOfRemainingProductionTurns fallback");
            var lockedUnclaimWonder = Batch2MakeWonder();
            lockedUnclaimWonder.ClaimedByEmpireIndex = 0;
            lockedUnclaimWonder.IsClaimedByViewer = true;
            lockedUnclaimWonder.CanUnclaimNow = false;
            lockedUnclaimWonder.UnclaimFailureFlags = "OtherArtificialWonderInConstruction";
            Batch2AssertContains(EnginePanelInspector.FormatWonderClaimDiagnosticsTag(Batch2BaseView(0), lockedUnclaimWonder),
                "Unclaim=LOCKED(`OtherArtificialWonderInConstruction`)", "locked unclaim engine flags");

            var foreignWonder = Batch2MakeWonder();
            foreignWonder.ClaimedByEmpireIndex = 1;
            foreignWonder.ClaimerEmpireIndex = 1;
            foreignWonder.IsClaimedByViewer = false;
            foreignWonder.ProgressPercent = 80;
            foreignWonder.RemainingTurns = 2;
            foreignWonder.CanUnclaimNow = true;
            foreignWonder.UnclaimFailureFlags = "ShouldNeverRender";
            Assert(EnginePanelInspector.FormatWonderProgressTag(Batch2BaseView(0), foreignWonder).Length == 0,
                "A foreign wonder's build progress/remaining turns must never render for the viewer.");
            string foreignWonderDiag = EnginePanelInspector.FormatWonderClaimDiagnosticsTag(Batch2BaseView(0), foreignWonder);
            Batch2AssertNotContains(foreignWonderDiag, "Unclaim", "A foreign claimed wonder must not surface viewer unclaim diagnostics.");
            Batch2AssertNotContains(foreignWonderDiag, "ShouldNeverRender", "A foreign wonder's private unclaim flags must never leak.");
            Batch2AssertNotContains(foreignWonderDiag, "Progress", "A foreign claimed wonder row must not surface progress.");

            // (c) Panel + legacy degradation gate: a pre-0.6.1 bridge keeps the historical wording verbatim.
            var engineView = Batch2BaseView(0);
            engineView.Meta.BridgeVersion = "0.6.1";
            engineView.WondersAndProjects.ArtificialWonders.Add(ownClaimedWonder);
            string wondersPanel = EnginePanelInspector.InspectPanel(engineView, "wonders", null);
            Batch2AssertContains(wondersPanel, "+250", "engine-capable wonders panel must render the real FirstOwner Fame");
            Batch2AssertContains(wondersPanel, "Cost=`1200` Ind", "engine-capable wonders panel must render the real Industry cost");
            Batch2AssertNotContains(wondersPanel, "typically **`+100` Fame**", "engine-capable wonders panel must not keep the hardcoded +100 rule wording.");

            var legacyView = Batch2BaseView(0);
            legacyView.Meta.BridgeVersion = string.Empty;
            Assert(!EnginePanelInspector.SupportsWonderEngineFields(legacyView),
                "A legacy/archived view without Batch 2 wonder fields must be detected as legacy.");
            Assert(!EnginePanelInspector.SupportsWonderEngineFields(null),
                "A null view must not be treated as engine-capable.");
            var legacyWonder = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 0,
                Status = "Available",
                ClaimedByEmpireIndex = -1,
                FameReward = 100f
            };
            legacyView.WondersAndProjects.ArtificialWonders.Add(legacyWonder);
            string legacyPanel = EnginePanelInspector.InspectPanel(legacyView, "wonders", null);
            Batch2AssertContains(legacyPanel, "+100", "a legacy bridge must keep the historical +100 wonder Fame wording.");
            Assert(EnginePanelInspector.FormatDistrictBuildFameTag(legacyView, "Extension_Wondrous_Silk").Length == 0 &&
                EnginePanelInspector.FormatDistrictBuildFameTag(legacyView, "Extension_Wondrous_Silk", true)
                    == ", **Fame on Build** (amount unknown)",
                "A name or production flag must never imply a fixed Fame award.");
            Assert(EnginePanelInspector.FormatDistrictBuildFameTag(engineView, "Extension_Wondrous_Silk").Length == 0,
                "On an engine-capable bridge a non-wonder Wondrous row must not fabricate a Fame tag.");
            Assert(EnginePanelInspector.SupportsWonderEngineFields(engineView),
                "BridgeVersion >= 0.6.1 must enable engine wonder fields.");
            var dtoEvidenceView = Batch2BaseView(0);
            dtoEvidenceView.WondersAndProjects.ArtificialWonders.Add(Batch2MakeWonder());
            Assert(EnginePanelInspector.SupportsWonderEngineFields(dtoEvidenceView),
                "Populated Batch 2 wonder DTO evidence must enable engine wonder fields (synthetic views).");
            var unknownBuildFameView = Batch2BaseView(0);
            unknownBuildFameView.Meta.BridgeVersion = "0.6.1";
            var noFameWonder = Batch2MakeWonder();
            noFameWonder.FameOnFirstCompletion = null;
            unknownBuildFameView.WondersAndProjects.ArtificialWonders.Add(noFameWonder);
            Batch2AssertContains(EnginePanelInspector.FormatDistrictBuildFameTag(unknownBuildFameView, noFameWonder.DefinitionName),
                "Fame=Unknown", "an engine-capable bridge must render unknown build Fame as Unknown, never +100");
            var knownBuildFameView = Batch2BaseView(0);
            knownBuildFameView.Meta.BridgeVersion = "0.6.1";
            knownBuildFameView.WondersAndProjects.ArtificialWonders.Add(Batch2MakeWonder());
            Batch2AssertContains(EnginePanelInspector.FormatDistrictBuildFameTag(knownBuildFameView, noFameWonder.DefinitionName),
                "+250", "an engine-capable bridge must render the real wonder build Fame");

            // (d) Empire-wide constructions: 0..1 ratio → %, frozen/never, participants; foreign rows stay private.
            var ewcView = Batch2BaseView(0);
            var ownEwc = Batch2MakeEwc(0);
            string ownEwcProgress = EnginePanelInspector.FormatEwcProgressTag(ewcView, ownEwc);
            Batch2AssertContains(ownEwcProgress, "Progress=`50%`", "EWC engine progress percent");
            Batch2AssertContains(ownEwcProgress, "`250/500` Ind", "EWC invested/cost engine amounts");
            Batch2AssertContains(ownEwcProgress, "Remaining=`FROZEN/never`", "EWC RemainingTurns=-2 must render frozen/never");
            Batch2AssertContains(ownEwcProgress, "**FROZEN**", "EWC frozen flag");
            Batch2AssertNotContains(ownEwcProgress, "FailureFlags", "a 'None' EWC failure mask must not render noise.");
            var ewcRatioOnly = Batch2MakeEwc(0);
            ewcRatioOnly.ProgressPercent = -1;
            Batch2AssertContains(EnginePanelInspector.FormatEwcProgressTag(ewcView, ewcRatioOnly), "Progress=`50.0%`",
                "EWC ratio-only progress must still render (InvestedPercent fallback).");
            ewcRatioOnly.InvestedPercent = 0.25f;
            Batch2AssertContains(EnginePanelInspector.FormatEwcProgressTag(ewcView, ewcRatioOnly), "Progress=`25.0%`",
                "EWC 0..1 ratio 0.25 must render 25.0%.");
            var ewcRemaining = Batch2MakeEwc(0);
            ewcRemaining.RemainingTurns = 3;
            ewcRemaining.IsFrozen = false;
            Batch2AssertContains(EnginePanelInspector.FormatEwcProgressTag(ewcView, ewcRemaining), "Remaining=`~3t`",
                "EWC positive remaining turns");
            Batch2AssertContains(EnginePanelInspector.FormatEwcProgressTag(ewcView, ewcRemaining), "Gain=`+12/t`",
                "EWC per-turn production gain");
            var ewcFlags = Batch2MakeEwc(0);
            ewcFlags.FailureFlags = "NotEnoughIndustry";
            Batch2AssertContains(EnginePanelInspector.FormatEwcProgressTag(ewcView, ewcFlags), "FailureFlags=`NotEnoughIndustry`",
                "EWC engine failure flags");
            var foreignEwc = Batch2MakeEwc(1);
            foreignEwc.InvestedResource = 0f;
            Assert(EnginePanelInspector.FormatEwcProgressTag(ewcView, foreignEwc).Length == 0,
                "A foreign EWC row must never render progress for the viewer.");
            Assert(EnginePanelInspector.FormatEwcParticipantsFromGuids(ewcView, foreignEwc).Length == 0,
                "A foreign EWC row must never render participating settlement names.");
            Batch2AssertContains(EnginePanelInspector.FormatEwcParticipantsFromGuids(ewcView, ownEwc),
                "Participants=[Babylon]", "own EWC participating settlement names");
            Batch2AssertContains(EnginePanelInspector.FormatEwcParticipantsFromGuids(ewcView, ownEwc),
                "1 own city", "own EWC participant count");

            var ownEwcPanelView = Batch2BaseView(0);
            ownEwcPanelView.WondersAndProjects.EmpireWideConstructions.Add(ownEwc);
            string ownEwcPanel = EnginePanelInspector.InspectPanel(ownEwcPanelView, "wonders", null);
            Batch2AssertContains(ownEwcPanel, "Active Shared / Wonder Constructions", "wonders panel shared-project section");
            Batch2AssertContains(ownEwcPanel, "Progress=`50%`", "wonders panel own EWC engine progress");
            Batch2AssertContains(ownEwcPanel, "Participants=[Babylon]", "wonders panel own EWC participants");

            var foreignEwcPanelView = Batch2BaseView(0);
            foreignEwcPanelView.WondersAndProjects.EmpireWideConstructions.Add(foreignEwc);
            string foreignEwcPanel = EnginePanelInspector.InspectPanel(foreignEwcPanelView, "wonders", null);
            Batch2AssertContains(foreignEwcPanel, "Active Shared / Wonder Constructions", "wonders panel foreign shared-project row");
            Batch2AssertNotContains(foreignEwcPanel, "Progress=`", "wonders panel must not render a foreign EWC progress.");
            Batch2AssertNotContains(foreignEwcPanel, "Participants=[", "wonders panel must not render foreign EWC participants.");
            var foreignPromptView = Batch2BaseView(0);
            foreignPromptView.WondersAndProjects.EmpireWideConstructions.Add(foreignEwc);
            string foreignPromptLine = Batch2LineContaining(Batch2Prompt(foreignPromptView), "Active Wonder / Holy Site Constructions");
            Assert(foreignPromptLine.Length > 0, "[L2.8] must render the active shared construction line.");
            Batch2AssertNotContains(foreignPromptLine, "Progress=`", "[L2.8] must not render foreign EWC progress.");
            Batch2AssertNotContains(foreignPromptLine, "Participants=[", "[L2.8] must not render foreign EWC participants.");

            // (e) Historical records do not authorize placement or identify the next stage.
            string npLine = EnginePanelInspector.FormatNationalProjectLine(Batch2MakeNationalProject(), 76);
            foreach (string token in new[]{"NationalProject_Forest", "Owner=E0", "Level=`2`", "Iteration=`3`",
                "LastCompleted=(22,15)", "Placed=`False`", "ExclusionRadius=`2`", "Guid=`777`"})
                Batch2AssertContains(npLine,token,"national-project lifecycle");
            Assert(!npLine.Contains("placement is the next step") && !npLine.Contains("PoolIndex") &&
                !npLine.Contains("Site=") && !npLine.Contains("DistrictGuid") && !npLine.Contains("Next="),
                "A legacy unplaced family record advertised a site or a next stage.");
            var npDefaults = new NationalProjectDto();
            Assert(npDefaults.ExclusionRadius==null && npDefaults.CurrentTileIndex==null && npDefaults.LastCompletionTileIndex==null &&
                npDefaults.IterationCount==null && npDefaults.PoolAllocationIndex==null && npDefaults.DistrictGuid==null &&
                npDefaults.EmpireWideConstructionPoolAllocationIndex==null && !npDefaults.IsOwnEmpire &&
                npDefaults.NextProjectDefinitionName==null && npDefaults.Level==null && npDefaults.IsPlacedOnTerrain==null,
                "Unobserved project states must be unknown.");
            var npView = Batch2BaseView(0);
            npView.WondersAndProjects.NationalProjects.Add(Batch2MakeNationalProject());
            string npPanel = EnginePanelInspector.InspectPanel(npView, "wonders", null);
            Batch2AssertContains(npPanel, "### National Projects", "wonders panel national-project section");
            Batch2AssertContains(npPanel, "ExclusionRadius=`2`", "wonders panel national-project exclusion radius");

            // (f) Claim and placement are two independent native actions.
            var ready = ExplicitQueueView();
            var claimed = ExplicitQueueView(6);
            const string key = "ExactWonder";
            ready.WondersAndProjects.ArtificialWonders=[new()
            {
                DefinitionName=key,Status="Unclaimed",CanClaimNow=true,ClaimCheckKnown=true,
                ValidPlacementSitesKnown=true,ValidPlacementSiteCount=0,ValidPlacementCityCount=0
            }];
            var selected = new ArtificialWonderDto
            {
                DefinitionName=key,Status="Claimed",IsClaimedByViewer=true,ClaimerEmpireIndex=0,
                ClaimedByEmpireIndex=0,UnclaimAvailabilityKnown=true,CanUnclaimNow=true
            };
            claimed.WondersAndProjects.ArtificialWonders=[selected];
            var (mapError,claim)=SimulationOrderToolHandler.TranslateToBridgeCommand("claim","claim_wonder",
                new() { ["wonder"]=key },ready);
            Assert(mapError==null && claim!=null && claim.ActionType=="claim_wonder" && claim.Parameters.Count==1 &&
                   claim.Parameters["wonderName"]==key && SimulationOrderToolHandler.ValidateAgainstLiveState(claim,ready)==null &&
                   ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder",ready).IsAvailable,
                "A zero-site placement result overrode a valid claim.");
            var accepted = new GameActionResultDto { Succeeded=true,OrderResponse="Valid",ActionType="claim_wonder",
                OrderType="OrderClaimArtificialWonder",ActionId="claim" };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,claim!,accepted,ready,claimed).Outcome==OrderOutcomeKind.Applied,
                "A valid ticket and the selected newly claimed wonder were not recognized.");
            accepted.OrderType="OrderStartEmpireWideConstruction";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,claim!,accepted,ready,claimed).Outcome==OrderOutcomeKind.PendingOrUnverified,
                "A placement ticket confirmed a claim.");
            var (unclaimError,unclaim)=SimulationOrderToolHandler.TranslateToBridgeCommand("release","city_admin",
                new() { ["op"]="unclaim_wonder",["item"]=key },claimed);
            Assert(unclaimError==null && unclaim!=null && unclaim.Parameters.Count==1 &&
                   SimulationOrderToolHandler.ValidateAgainstLiveState(unclaim,claimed)==null,
                "Own unplaced wonder was unavailable for release.");
            var released = ExplicitQueueView(7);
            released.WondersAndProjects.ArtificialWonders=[new() { DefinitionName=key,Status="Unclaimed" }];
            var releaseTicket = new GameActionResultDto { Succeeded=true,OrderResponse="Valid",ActionType="unclaim_wonder",
                OrderType="OrderUnclaimArtificialWonder",ActionId="release" };
            OrderOutcomeKind Release()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,unclaim!,releaseTicket,claimed,released).Outcome;
            Assert(Release()==OrderOutcomeKind.Applied,"Unclaim not confirmed.");
            released.WondersAndProjects.ArtificialWonders[0].DefinitionName="Other";
            Assert(Release()==OrderOutcomeKind.PendingOrUnverified,"Another unclaimed wonder confirmed this request.");
            released.WondersAndProjects.ArtificialWonders[0].DefinitionName=key;
            released.Meta.LoadId="other";
            Assert(Release()==OrderOutcomeKind.PendingOrUnverified,"Another load confirmed this request.");
            released.Meta.LoadId=claimed.Meta.LoadId;
            selected.ClaimerEmpireIndex=1;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(unclaim!,claimed)!=null &&
                Release()==OrderOutcomeKind.PendingOrUnverified,"A foreign claim was released.");
            string bridgeOrdersRoot = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", "Orders");
            string progressionOrders = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeOrdersRoot, "ProgressionAndEventsOrders.cs")));
            int begin=progressionOrders.IndexOf("case claim_wonder:",StringComparison.Ordinal);
            int end=progressionOrders.IndexOf("case unclaim_wonder:",StringComparison.Ordinal);
            Assert(begin>=0 && end>begin,"Missing claim order branch.");
            string claimCode=progressionOrders[begin..end];
            Assert(claimCode.Contains("OrderClaimArtificialWonder") && !claimCode.Contains("Placement") &&
                !claimCode.Contains("OrderStart") && !claimCode.Contains("InfluenceStock"),
                "The bridge chained another operation or simulated settlement/finance checks.");
            string wonderPreviewOrderCode = StripCSharpComments(File.ReadAllText(Path.Combine(bridgeOrdersRoot, "WonderPlacementPreviewOrders.cs")));
            foreach (string marker in new[] { "TryPreviewAsync", "RequestEmpireWideConstructionPlacement", "ValidTileCount",
                "IsVisibleCityPlacement", "PerSettlement", "ResultFrame" })
                Batch2AssertContains(wonderPreviewOrderCode, marker, $"Bridge wonder placement preview order marker `{marker}`");

            var wonderPreviewDefaults = new WonderPlacementPreviewDto();
            Assert(!wonderPreviewDefaults.Succeeded && wonderPreviewDefaults.Message.Length == 0 &&
                   wonderPreviewDefaults.ValidTileCount == null && wonderPreviewDefaults.ExclusionRadius == null &&
                   wonderPreviewDefaults.ValidTileIndices.Count == 0 && wonderPreviewDefaults.ValidTiles.Count == 0 &&
                   wonderPreviewDefaults.PerSettlement.Count == 0 && !wonderPreviewDefaults.ValidTilesTruncated &&
                   wonderPreviewDefaults.Warnings.Count == 0,
                "WonderPlacementPreviewDto must default fail-closed (a failed preview never reports a fabricated site count).");
            var wonderPreviewDefaultsBySite = new WonderPlacementSiteDto();
            Assert(wonderPreviewDefaultsBySite.ValidTileCount == null && wonderPreviewDefaultsBySite.ValidTileIndices.Count == 0,
                "WonderPlacementSiteDto must default an unknown valid-tile count of -1.");
        });

        Run("148. Batch2 Fairness: Comment-Aware UI-Snapshot Ban Extension (All Projects), Four-Empire Symmetry & Foreign Private-Field Redaction", () =>
        {
            // (a) E0/cursor UI snapshot ban extends to EVERY product project (not just the Bridge extractors).
            string[] forbiddenSnapshots =
            {
                "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot", "SettlementCursorSnapshot",
                "ArmyCursorSnapshot", "DiplomaticCursorSnapshot", "MinorPatronageSnapshot", "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot", "ArtificialWondersSnapshot"
            };
            string[] productRoots = { "src/HumankindLLMBridge", "src/HumankindArena.Contracts", "src/HumankindArena.Orchestrator", "src/HumankindArena.CliHost" };
            var productFiles = Batch2SourceFiles(productRoots, excludeTests: true);
            Assert(productFiles.Count >= 100, $"Fairness source scan expected >=100 product .cs files, found {productFiles.Count}.");
            var snapshotViolations = new List<string>();
            foreach (string file in productFiles)
            {
                string code = StripCSharpComments(File.ReadAllText(file));
                foreach (string snapshot in forbiddenSnapshots)
                {
                    if (code.Contains(snapshot, StringComparison.Ordinal))
                        snapshotViolations.Add($"{Path.GetFileName(file)} references {snapshot}");
                }
            }
            Assert(snapshotViolations.Count == 0,
                "Batch 2 forbids E0/cursor-only UI snapshot reads anywhere in product code. Violations: " + string.Join("; ", snapshotViolations));

            // The scanner must be genuinely comment-aware: the Bridge documentation names some banned snapshots.
            string documentedExtractor = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs");
            Assert(File.Exists(documentedExtractor), $"Expected Bridge extractor at {documentedExtractor}");
            string documentedRaw = File.ReadAllText(documentedExtractor);
            string documentedCode = StripCSharpComments(documentedRaw);
            Assert(documentedRaw.Contains("DiplomaticSnapshot", StringComparison.Ordinal) &&
                   !documentedCode.Contains("DiplomaticSnapshot", StringComparison.Ordinal),
                "The comment-aware scanner must strip documentation-only mentions of banned snapshots (otherwise the scan is vacuous).");

            // Batch 2 must not pull EffectMapper/EffectLines calculation into the synchronous extraction path.
            // Batch 3 (P1) deliberately adds the read-only EffectMapper adapters (EffectMapperAccess.cs,
            // DefinitionEffectCache.cs, DefinitionInspector.cs) plus the single HTTP route that calls them; those
            // files are NOT part of the per-turn synchronous extraction path and are therefore allowed. The red line
            // stays: no EffectMapper reference may appear in the Bridge Extractors/** tree or in SnapshotSyncHook.cs
            // (recon_b3/effectmapper_inspect.md T10).
            var bridgeExtractorSources = Batch2SourceFiles(new[] { "src/HumankindLLMBridge/Extractors" }, excludeTests: false);
            string snapshotSyncHookPath = Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            Assert(File.Exists(snapshotSyncHookPath), $"Expected Bridge snapshot hook at {snapshotSyncHookPath}");
            bridgeExtractorSources.Add(snapshotSyncHookPath);
            Assert(bridgeExtractorSources.Count >= 10,
                $"EffectMapper extraction-path scan expected >=10 Bridge extractor files, found {bridgeExtractorSources.Count}.");
            var effectMapperViolations = bridgeExtractorSources
                .Select(path => (Path: path, Code: StripCSharpComments(File.ReadAllText(path))))
                .Where(pair => pair.Code.Contains("EffectMapper", StringComparison.Ordinal))
                .Select(pair => Path.GetFileName(pair.Path))
                .ToList();
            Assert(effectMapperViolations.Count == 0,
                "Batch 2/3 forbid EffectMapper inside the synchronous extraction path (Bridge Extractors/** + SnapshotSyncHook). " +
                "Violations: " + string.Join(", ", effectMapperViolations));
            // The read-only Batch 3 adapter files are the ONLY Bridge files allowed to reference the mapper; the
            // per-turn HumanView extraction entry points must never call them.
            foreach (string adapterFile in new[] { "EffectMapperAccess.cs", "DefinitionEffectCache.cs", "DefinitionInspector.cs" })
                Assert(File.Exists(Path.Combine(Batch2RepoRoot, "src", "HumankindLLMBridge", adapterFile)),
                    $"Batch 3 EffectMapper adapter `{adapterFile}` must exist.");
            var allowedEffectMapperFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "EffectMapperAccess.cs", "DefinitionInspector.cs", "BridgeHttpServer.cs"
            };
            var effectMapperBridgeFiles = Batch2SourceFiles(new[] { "src/HumankindLLMBridge" }, excludeTests: false)
                .Where(path => StripCSharpComments(File.ReadAllText(path)).Contains("EffectMapper", StringComparison.Ordinal))
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var unexpectedEffectMapperFiles = effectMapperBridgeFiles
                .Where(name => name == null || !allowedEffectMapperFiles.Contains(name!))
                .ToList();
            Assert(unexpectedEffectMapperFiles.Count == 0,
                "Only the read-only Batch 3 EffectMapper adapters (EffectMapperAccess / DefinitionInspector) may reference the mapper. " +
                "Unexpected files: " + string.Join(", ", unexpectedEffectMapperFiles));

            // (b) Four-empire symmetry: the same helper/DTO input yields identical text for every viewer index.
            string? baselineAdmin = null;
            string? baselineDeposits = null;
            string? baselineUpgradeTag = null;
            string? baselineEwc = null;
            string? baselineEndGame = null;
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = Batch2BaseView(viewer);
                var city = view.Settlements[0];
                city.SettlementActionSummaries.Add(Batch2MakeSummary("procession", true, moneyCost: 50f));
                city.SettlementActionSummaries.Add(Batch2MakeSummary("inquisition", false, failureFlags: "ActionNotReady", remainingCooldown: 2, cooldownDuration: 3));
                city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(true, false, 55, 14, recommended: "develop_deposit(x=55,y=14)"));
                city.DepositDevelopmentOptions.Add(Batch2MakeDepositOption(false, false, 60, 12, blockReason: "TechLocked", fullFlags: "MissingTechnology",
                    extractor: "Extension_Base_Strategic03", resourceLabel: "Saltpeter"));
                var army = Batch2MakeUpgradeArmy(ready: true);
                army.OwnerEmpireIndex = viewer;
                var ewc = Batch2MakeEwc(viewer);
                var endGame = new EndGameStatusDto
                {
                    DefinitionName = "EndGameDefinition_TurnLimit",
                    ActiveDefinitionName = "EndGameDefinition_TurnLimit",
                    EndGameStatus = "NotEnded",
                    TurnLimit = 300,
                    Conditions = { new EndGameConditionDto { TypeName = "TurnLimit", IsEnabled = true, TurnLimit = 300 } }
                };
                view.Meta.EndGame = endGame;

                string admin = EnginePanelInspector.FormatCityAdminActionSummaryLine(city, view);
                string deposits = EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city);
                string upgradeTag = EnginePanelInspector.FormatArmyUpgradeStatusTag(army);
                string ewcText = EnginePanelInspector.FormatEwcProgressTag(view, ewc) + "||" + EnginePanelInspector.FormatEwcParticipantsFromGuids(view, ewc);
                string endGameText = EnginePanelInspector.FormatEndGameStatusLine(view);
                baselineAdmin ??= admin;
                baselineDeposits ??= deposits;
                baselineUpgradeTag ??= upgradeTag;
                baselineEwc ??= ewcText;
                baselineEndGame ??= endGameText;
                Assert(admin == baselineAdmin, $"E{viewer}: city-admin op summary must be identical for all four empires.");
                Assert(deposits == baselineDeposits, $"E{viewer}: deposit diagnostics must be identical for all four empires.");
                Assert(upgradeTag == baselineUpgradeTag, $"E{viewer}: army upgrade diagnostics must be identical for all four empires.");
                Assert(ewcText == baselineEwc, $"E{viewer}: own EWC progress/participants must be identical for all four empires.");
                Assert(endGameText == baselineEndGame, $"E{viewer}: end-game rules block must be identical for all four empires.");
            }

            // Pure fairness helpers are actor-neutral: identical results for every viewer index.
            for (int viewer = 0; viewer < 4; viewer++)
            {
                for (int owner = 0; owner < 4; owner++)
                {
                    Assert(BridgeViewerSafetyRules.IsEntityOwnedByViewer(viewer, owner) == (viewer == owner),
                        $"Ownership matrix asymmetry: viewer E{viewer} vs owner E{owner}.");
                    Assert(BridgeViewerSafetyRules.CanExposeForeignArmyPrivateStats(owner == viewer) == (owner == viewer),
                        $"Foreign-army private stats must be exposed iff own: viewer E{viewer} owner E{owner}.");
                }
                foreach (bool tileVisible in new[] { false, true })
                {
                    Assert(BridgeViewerSafetyRules.ResolveSiegeViewerRole(false, false, tileVisible) ==
                           (tileVisible ? BattleActionPolicy.ViewerRoleThirdPartyVisible : string.Empty),
                        $"E{viewer}: third-party siege role must depend only on tile visibility.");
                    Assert(BridgeViewerSafetyRules.ShouldExposeBattlePreviewUnit(false, tileVisible, false) == tileVisible,
                        $"E{viewer}: foreign battle-preview units may be exposed exactly when their tile is visible.");
                    Assert(!BridgeViewerSafetyRules.ShouldExposeBattlePreviewUnit(false, true, true),
                        $"E{viewer}: invisible/stealthed foreign battle-preview units must stay hidden even on a visible tile.");
                    Assert(!BridgeViewerSafetyRules.CanExposeSiegeFullFields(tileVisible
                            ? BattleActionPolicy.ViewerRoleThirdPartyVisible
                            : string.Empty),
                        $"E{viewer}: third-party siege rows must never gain full fields.");
                }
            }
            Assert(BridgeViewerSafetyRules.ShouldExposeBattlePreviewArmy(true, false, true),
                "A viewer-owned battle-preview army must always be exposed to its owner.");
            Assert(!BridgeViewerSafetyRules.CanExposeFinalRankings("NotEnded"),
                "Final rankings must stay hidden for every viewer until EndGame.");

            // (c) Foreign private fields never leak into wonder/EWC/siege rendering for any viewer.
            for (int viewer = 0; viewer < 4; viewer++)
            {
                int foreignOwner = (viewer + 1) % 4;
                var view = Batch2BaseView(viewer);
                var privateEwc = Batch2MakeEwc(foreignOwner);
                privateEwc.InvestedResource = 0f;
                var privateWonder = Batch2MakeWonder();
                privateWonder.ClaimedByEmpireIndex = foreignOwner;
                privateWonder.ClaimerEmpireIndex = foreignOwner;
                privateWonder.IsClaimedByViewer = false;
                privateWonder.ProgressPercent = 90;
                privateWonder.RemainingTurns = 1;
                privateWonder.ValidPlacementSitesKnown = false;
                Assert(EnginePanelInspector.FormatEwcProgressTag(view, privateEwc).Length == 0,
                    $"E{viewer}: a foreign (E{foreignOwner}) EWC row must never expose progress.");
                Assert(EnginePanelInspector.FormatEwcParticipantsFromGuids(view, privateEwc).Length == 0,
                    $"E{viewer}: a foreign (E{foreignOwner}) EWC row must never expose participating settlements.");
                Assert(EnginePanelInspector.FormatSiegeLine(Batch2MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible), view)
                        .IndexOf("CanLaunchAssault", StringComparison.Ordinal) < 0,
                    $"E{viewer}: a third-party siege must not expose assault availability.");
                Assert(EnginePanelInspector.FormatWonderProgressTag(view, privateWonder).Length == 0,
                    $"E{viewer}: a foreign (E{foreignOwner}) wonder must never expose progress/remaining turns.");
                Assert(EnginePanelInspector.FormatWonderClaimDiagnosticsTag(view, privateWonder).Length == 0,
                    $"E{viewer}: a foreign (E{foreignOwner}) wonder must never expose viewer unclaim/claim diagnostics.");
            }
        });

        Run("149. Batch2 E2E Integration: [L2.1] Excluded-Tool Summary (<=6 Entries/<=600 Chars), Legacy Byte-Compatible Prompt Gate & battle_preview Registration Consistency", () =>
        {
            // (a) Legacy view: every Batch 2 prompt line is conditional, so the archival prompt is unchanged.
            var legacyView = Batch2BaseView(0);
            string legacyPrompt = Batch2Prompt(legacyView);
            string[] batch2PromptMarkers =
            {
                "Unavailable Actions This Turn",
                "End-Game Rules (engine truth)",
                "FINAL RANKINGS",
                "City Admin ops (`city_admin`",
                "Deposit Development (`develop_deposit`",
                "Technology Prerequisites & Unlocks",
                "Upgrade / Heal Diagnostics (`army_upkeep`)",
                "ACTIVE SIEGE",
                "Active Siege Telemetry",
                "Pre-Battle Preview"
            };
            foreach (string marker in batch2PromptMarkers)
                Batch2AssertNotContains(legacyPrompt, marker,
                    $"A legacy view with no Batch 2 engine fields must not render the new prompt line `{marker}`.");
            Batch2AssertContains(legacyPrompt, "[L2.4]", "the legacy prompt must still carry its original [L2] layers.");
            Assert(Batch2Prompt(Batch2BaseView(0)) == legacyPrompt,
                "Prompt assembly must stay deterministic/stateless for identical legacy views (no hidden per-empire state).");

            // (b) [L2.1] excluded-tool summary: reason → next-step hint, <=6 entries, <=600 chars.
            var excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["claim_wonder"] = "NoClaimableWonderNow",
                ["city_admin"] = "NoCityAdminActionAvailable",
                ["develop_deposit"] = "NoDevelopableDepositDiagnostics",
                ["diplomacy"] = "NoMetMajorEmpires",
                ["grievance"] = "NoMetMajorEmpires",
                ["trade_buy"] = "NoBuyableForeignResources",
                ["minor_action"] = "NoKnownMinorFactions",
                ["spread_religion"] = "NoAvailableUnclaimedTenets",
                ["use_affinity"] = "AffinityOnCooldown",
                ["attack"] = "NoVisibleHostileTargetOrActiveWar",
                ["read_manual"] = "FixedToolAlwaysOn",
                ["end_turn"] = "ConsumedOnceThisTurn"
            };
            string availability = TurnPromptAssembler.FormatToolAvailabilitySummary(excluded, legacyView);
            Assert(availability.Length > 0 && availability.Length <= TurnPromptAssembler.ToolAvailabilityMaxChars,
                $"[L2.1] tool availability line must be <= {TurnPromptAssembler.ToolAvailabilityMaxChars} chars (got {availability.Length}).");
            Batch2AssertContains(availability, "- **Unavailable Actions This Turn (`tool` hidden)**:", "[L2.1] availability line header");
            Batch2AssertContains(availability, "`claim_wonder`=NoClaimableWonderNow", "[L2.1] pruned tool name + reason");
            Batch2AssertContains(availability, "no wonder is claimable now", "[L2.1] reason→next-step hint");
            Batch2AssertContains(availability, "(+", "[L2.1] overflow marker when more than 6 tools are hidden");
            Batch2AssertNotContains(availability, "`use_affinity`", "[L2.1] already-explained domain rows must be excluded.");
            Batch2AssertNotContains(availability, "`attack`", "[L2.1] already-explained attack row must be excluded.");
            Batch2AssertNotContains(availability, "`read_manual`", "[L2.1] fixed tools must never appear in the pruned summary.");
            Batch2AssertNotContains(availability, "`end_turn`", "[L2.1] consumed-turn tools must never appear in the pruned summary.");
            Assert(CountOccurrences(availability, "`") == 12,
                $"At most {TurnPromptAssembler.ToolAvailabilityMaxItems} entries may render in [L2.1] (backtick count suggests otherwise): {Batch2Truncate(availability)}");
            string placedAvailability = TurnPromptAssembler.FormatToolAvailabilitySummary(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["claim_wonder"] = "NoClaimableWonderWithValidPlacementSite" }, legacyView);
            Batch2AssertContains(placedAvailability, "0 engine-valid placement sites", "[L2.1] 0-valid-site wonder reason→next-step hint");
            Assert(TurnPromptAssembler.FormatToolAvailabilitySummary(null, legacyView).Length == 0,
                "[L2.1] a null exclusion map must render nothing (legacy path byte-compatible).");
            Assert(TurnPromptAssembler.FormatToolAvailabilitySummary(new Dictionary<string, string>(), legacyView).Length == 0,
                "[L2.1] an empty exclusion map must render nothing (legacy path byte-compatible).");

            // End-to-end: passing excludedTools through TurnPromptAssembler surfaces the line in the real prompt.
            string promptWithExclusions = Batch2Prompt(legacyView, excluded);
            string promptAvailabilityLine = Batch2LineContaining(promptWithExclusions, "- **Unavailable Actions This Turn (`tool` hidden)**");
            Assert(promptAvailabilityLine.Length > 0, "TurnPromptAssembler.Assemble(excludedTools: ...) must surface the [L2.1] availability line.");
            Assert(promptAvailabilityLine.Length <= TurnPromptAssembler.ToolAvailabilityMaxChars,
                $"The in-prompt [L2.1] availability line must stay <= {TurnPromptAssembler.ToolAvailabilityMaxChars} chars (got {promptAvailabilityLine.Length}).");
            Batch2AssertContains(promptAvailabilityLine, "`claim_wonder`", "the assembled prompt must carry the pruned tool name");
            Assert(promptWithExclusions.Length > legacyPrompt.Length,
                "Passing exclusions must add the [L2.1] line on top of the otherwise-identical legacy prompt.");

            // (c) battle_preview must be registered consistently across system prompt / catalog / handler / parallel-safe set.
            var battleSpec = TurnToolCatalog.AllSpecs["battle_preview"];
            Assert(battleSpec.IsFixedPanelTool && battleSpec.Cardinality == ToolCardinalityKind.ReadOnlyInspection,
                "battle_preview catalog registration must stay Zone A / read-only.");
            Assert(new InspectionAndMetaToolHandler().HandledTools.Contains("battle_preview"),
                "battle_preview must be handled by the inspection handler.");
            Assert(EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("battle_preview"),
                "battle_preview must be parallel-safe read-only.");
            string systemPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Babylonians", 600, 4);
            Batch2AssertContains(systemPrompt, "Zone A — 12 Fixed", "the system prompt must keep the 12 fixed tools header");
            Batch2AssertContains(systemPrompt, "`battle_preview(armyId", "the system prompt must document battle_preview");
            // Batch 3 (P1): the 12th Zone A tool must be registered consistently as well (system prompt / catalog /
            // handler / parallel-safe set). The legacy assertions above are preserved verbatim.
            var inspectSpec = TurnToolCatalog.AllSpecs["inspect_definition"];
            Assert(inspectSpec.IsFixedPanelTool && inspectSpec.Cardinality == ToolCardinalityKind.ReadOnlyInspection,
                "inspect_definition catalog registration must be Zone A / read-only.");
            Assert(new InspectionAndMetaToolHandler().HandledTools.Contains("inspect_definition"),
                "inspect_definition must be handled by the inspection handler.");
            Assert(EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains("inspect_definition"),
                "inspect_definition must be parallel-safe read-only.");
            Batch2AssertContains(systemPrompt, "`inspect_definition(definitionType", "the system prompt must document inspect_definition");
            var palette = TurnToolCatalog.EvaluateDynamicPalette(legacyView, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert(palette.ActiveToolNames.Contains("battle_preview"),
                "battle_preview must be mounted in the active fixed palette.");
            Assert(palette.ActiveToolNames.Contains("inspect_definition"),
                "inspect_definition must be mounted in the active fixed palette.");
        });

        Run("150. Batch2 Test-Suite Hygiene: New-File Line Caps, Zero Legacy-Gain Residue, Manual 00 Budget & RunAll Hook", () =>
        {
            // (a) Every Batch 2 test file (including the fixtures) stays modular.
            var batch2TestFiles = Directory.GetFiles(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tests"), "Batch2*.cs")
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Assert(batch2TestFiles.Count >= 4, $"Expected at least 4 Batch 2 test files (fixtures + 3 suites), found {batch2TestFiles.Count}.");
            foreach (string testFile in batch2TestFiles)
            {
                int lines = File.ReadAllLines(testFile).Length;
                Assert(lines <= 1000, $"Batch 2 test file {Path.GetFileName(testFile)} exceeds the 1,000-line modularity cap ({lines}).");
            }

            // (b) Batch 2 production files stay below the line cap and exist (Battle2 contracts / tools / renderers).
            string[] batch2ProductionFiles =
            {
                "src/HumankindArena.Contracts/BattlePreviewModels.cs",
                "src/HumankindArena.Contracts/EndGameModels.cs",
                "src/HumankindArena.CliHost/Rules/BattleActionPolicy.cs",
                "src/HumankindArena.Contracts/WonderPlacementPreviewModels.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/BattlePreviewToolDefs.cs",
                "src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.cs",
                "src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.WondersAndProjects.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.CatalogReason.cs",
                "src/HumankindArena.CliHost/CliSelfTestCommand.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs"
            };
            foreach (string relativePath in batch2ProductionFiles)
            {
                string file = Path.Combine(Batch2RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(file), $"Batch 2 production file must exist: {relativePath}");
                int lines = File.ReadAllLines(file).Length;
                Assert(lines <= 1000, $"Batch 2 production file {Path.GetFileName(file)} exceeds the 1,000-line cap ({lines}).");
            }
            foreach (string simulationDir in new[] { "Translators", "Diagnostics", "Validators" })
            {
                string dir = Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", simulationDir);
                Assert(Directory.Exists(dir), $"Expected Batch 2 Orchestrator simulation directory {simulationDir}.");
                Assert(Directory.GetFiles(dir, "*.cs").Length > 0, $"Expected Batch 2 simulation files under {simulationDir}.");
                foreach (string file in Directory.GetFiles(dir, "*.cs"))
                    Assert(File.ReadAllLines(file).Length <= 1000, $"Simulation file {Path.GetFileName(file)} exceeds the 1,000-line cap.");
            }

            // (c) The legacy gain-field rename has zero residue across the whole repo.
            string legacyGainField = "Estimated" + "Gain";
            var residue = Batch2SourceFiles(new[] { "src" }, excludeTests: false)
                .Where(path => File.ReadAllText(path).Contains(legacyGainField, StringComparison.Ordinal))
                .Select(Path.GetFileName)
                .ToList();
            Assert(residue.Count == 0, "The renamed placement field must have zero residual occurrences: " + string.Join(", ", residue));

            // (d) Manual 00 single-source-of-truth budget is unchanged (up to 15,589 chars).
            string manual00 = Path.Combine(Batch2RepoRoot, "manuals", "00_core_rules_charter.md");
            Assert(File.Exists(manual00), $"Manual 00 must exist: {manual00}");
            int manualChars = File.ReadAllText(manual00).Length;
            Assert(manualChars is > 0 and <= 15_589, $"manual/00_core_rules_charter.md must stay within 15,589 chars (found {manualChars}).");

            // (e) The Batch 2 suites must actually be hooked into RunAll (otherwise the tests would silently never run).
            string unitTestEntry = File.ReadAllText(Path.Combine(Batch2RepoRoot, "src", "HumankindArena.Orchestrator", "Tests", "ArchitectureUnitTests.cs"));
            foreach (string hook in new[]
                     {
                         "RunBatch2BattleSiegeEndGameTests(Run);",
                         "RunBatch2LegalityEconomyTests(Run);",
                         "RunBatch2WondersFairnessE2ETests(Run);"
                     })
                Batch2AssertContains(unitTestEntry, hook, $"Batch 2 suite hook `{hook}` must be wired into ArchitectureUnitTests.RunAll.");

            // (f) Version-agnostic safety: the suite must not pin the plugin version (the lead bumps 0.6.1 after Batch 2).
            string pluginVersionToken = "Plugin" + "Version";
            foreach (string testFile in batch2TestFiles)
            {
                string code = File.ReadAllText(testFile);
                Batch2AssertNotContains(code, pluginVersionToken,
                    "Batch 2 tests must not pin the assembly plugin version (it is bumped during final acceptance).");
            }
        });
    }
}
