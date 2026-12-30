using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 20 Track 3 (Fairness, Events, Prompt Budgeting, Notifications, Vassal Tribute & Platform)
/// comprehensive offline regression tests.
/// </summary>
public static class Round20FairnessEventsPrompt20Tests
{
    private const string GameId = "r20-fairness-game";
    private const string LoadId = "r20-fairness-load";
    private const int Turn = 180;
    private const int Frame = 90;

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static EmpireCompleteHumanView BaseView(int viewer = 1)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = viewer,
                EmpireGuid = 1000UL + (ulong)viewer,
                EmpireName = $"Empire{viewer}",
                NumberOfMajorEmpires = 4,
                GameId = GameId,
                LoadId = LoadId,
                Turn = Turn,
                SandboxFrame = Frame,
                WorldWidth = 80,
                WorldHeight = 50,
                BridgeVersion = "0.6.20",
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, IsSelf = false, IsAlive = true },
                    new() { EmpireIndex = 0, IsSelf = false, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 4,
                CurrentEraName = "Era4_EarlyModern",
                CurrentFactionName = "Faction_Era4_Dutch",
                CurrentFactionLocalizedName = "Dutch",
                EraStarsEarned = 7,
                EraStarsRequired = 14
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 5000f,
                MoneyStockExact = 5000m,
                InfluenceStock = 2000f,
                InfluenceStockExact = 2000m,
                CityCap = 12,
                CityCountingTowardCap = 1,
                PublicOrderCrisisThreshold = 30f,
                PublicOrderEcstaticThreshold = 90f
            }
        };

        v.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 701UL,
            Name = "Amsterdam",
            Status = "City",
            IsCapital = true,
            IsAbleToProduce = true,
            Column = 5,
            Row = 5,
            TileIndex = 5 * 80 + 5,
            MainTerritoryIndex = 10,
            AttachedTerritoryIndices = new List<int> { 10 },
            Districts = new List<DistrictCompleteState>
            {
                new() { DistrictGuid = 7101UL, DefinitionName = "District_CityCenter", DistrictType = "CityCenter", Column = 5, Row = 5, TileIndex = 5 * 80 + 5 },
                new() { DistrictGuid = 7102UL, DefinitionName = "Extension_Base_Food", DistrictType = "Extension", Column = 6, Row = 5, TileIndex = 5 * 80 + 6 }
            },
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Base_Food", Category = "ExtensionDistrict", IsAvailable = true, IsPositionable = true }
            }
        });

        v.Map.HexTilesIncluded = true;
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, Name = "Holland", OwnerEmpireIndex = viewer, SettlementGuid = 701UL });
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 20, Name = "ForeignFogTerr", OwnerEmpireIndex = 2 });
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 21, Name = "ForeignVisTerr", OwnerEmpireIndex = 2 });
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 22, Name = "UnmetTerr", OwnerEmpireIndex = 3 });

        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5 * 80 + 5, Column = 5, Row = 5, TerritoryIndex = 10, VisibilityState = "LiveVisible" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5 * 80 + 6, Column = 6, Row = 5, TerritoryIndex = 10, VisibilityState = "ExploredFogged" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 8 * 80 + 8, Column = 8, Row = 8, TerritoryIndex = 20, VisibilityState = "ExploredFogged" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 9 * 80 + 9, Column = 9, Row = 9, TerritoryIndex = 21, VisibilityState = "LiveVisible" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 9 * 80 + 10, Column = 10, Row = 9, TerritoryIndex = 21, VisibilityState = "ExploredFogged" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 12 * 80 + 12, Column = 12, Row = 12, TerritoryIndex = 22, VisibilityState = "ExploredFogged" });

        v.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = 1, Name = "Reformed" });

        v.Diplomacy.GrievanceViewerEmpireIndex = viewer;
        v.Diplomacy.ExpansionActive = true;
        v.Diplomacy.HasConsulate = true;
        v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 2,
            OtherEmpireName = "French",
            OtherFactionName = "Faction_Era4_French",
            OtherIsAlive = true,
            IsFullyKnown = true,
            DiplomaticState = "Peace",
            IsAtWar = false,
            MyWarSupport = 50f,
            TheirWarSupport = 50f,
            TheirWarSupportKnown = true,
            ConsulateOptions = new List<ConsulateOption>
            {
                new() { Viewer = viewer, Peer = 2, Turn = Turn, Agreement = "BuildOtherEmblematicUnit", Action = "Propose", Flags = "None" }
            }
        });
        v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 0,
            OtherEmpireName = "PartialPeer",
            OtherFactionName = "Faction_Era4_Haudenosaunee",
            OtherIsAlive = true,
            IsFullyKnown = false,
            DiplomaticState = "PartialyKnown",
            IsAtWar = false
        });
        v.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
        {
            MinorEmpireIndex = 5,
            Name = "Venice",
            Status = "Alive",
            IsPeaceful = true,
            MyPatronageStock = 40f,
            MyPatronageStockExact = 40m,
            TerritoryIndices = new List<int> { 30 }
        });

        return v;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R20-1: district_failures closes binary fogged-enemy oracle with 0-bit indistinguishability", () =>
        {
            var view = BaseView();
            int fogTile = 5 * 80 + 6;
            int visTile = 5 * 80 + 5;
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Add(new DistrictPlacementOptionDto { TileIndex = fogTile, Column = 6, Row = 5 });
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Add(new DistrictPlacementOptionDto { TileIndex = visTile, Column = 5, Row = 5 });
            var req = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.DistrictFailuresKind,
                SettlementGuid = 701UL, DefinitionName = "Extension_Base_Food",
                TileIndices = new List<int> { fogTile, visTile }
            };

            // Empty fog tile and hidden-enemy fog tile MUST map to identical DTO fields (CanPlace=true, FailureFlags="None").
            var strippedResp = new NativeEmpireQueryResponse
            {
                Selection = req, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Completed",
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 701UL, DistrictName = "Extension_Base_Food",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = fogTile, Column = 6, Row = 5, CanPlace = true, FailureFlags = "None" },
                        new() { TileIndex = visTile, Column = 5, Row = 5, CanPlace = false, FailureFlags = "EnemyOnPosition" }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, req, strippedResp),
                "Stripped fog tile + LiveVisible EnemyOnPosition must pass SafeResponse.");

            // Leaking EnemyOnPosition on fogged tile MUST fail SafeResponse.
            strippedResp.DistrictFailures.Tiles[0].CanPlace = false;
            strippedResp.DistrictFailures.Tiles[0].FailureFlags = "EnemyOnPosition";
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, req, strippedResp),
                "Leaked EnemyOnPosition on ExploredFogged tile must fail SafeResponse.");

            // Bridge source verification: strips EnemyOnPosition on !tileVisible before deriving CanPlace/FailureFlags.
            string bridgeSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            Assert(bridgeSrc.Contains("var publicFlags = tileVisible ? flags : (flags & ~DistrictPlacementFailureFlags.EnemyOnPosition);", StringComparison.Ordinal) &&
                   !bridgeSrc.Contains("redactFogEnemy", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs must strip EnemyOnPosition on !tileVisible and remove redactFogEnemy null oracle.");
        });

        run("R20-2: faith_religion restricts territory breakdown strictly to viewer-owned territories", () =>
        {
            var view = BaseView();
            NativeEmpireQueryRequest MakeFaithReq(int? terrIdx, ulong? cityGuid = null) => new()
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.FaithReligionKind,
                ReligionIndex = 1, TerritoryIndex = terrIdx, SettlementGuid = cityGuid
            };

            Assert(EmpirePreviewChecks.CanQuery(view, MakeFaithReq(10)), "Own territory must pass faith_religion CanQuery.");
            Assert(EmpirePreviewChecks.CanQuery(view, MakeFaithReq(null, 701UL)), "Own settlement must pass faith_religion CanQuery.");
            Assert(EmpirePreviewChecks.CanQuery(view, MakeFaithReq(null, null)), "Religion-only query must pass CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeFaithReq(20)), "Foreign fogged territory must FAIL faith_religion CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeFaithReq(21)), "Foreign explored territory must FAIL faith_religion CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeFaithReq(22)), "Unmet territory must FAIL faith_religion CanQuery.");

            // Ownership change between before and after must fail SafeResponse.
            var ownReq = MakeFaithReq(10);
            var okResp = new NativeEmpireQueryResponse
            {
                Selection = ownReq, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Completed",
                FaithAndReligion = new FaithAndReligionPreviewDto { ReligionIndex = 1, TerritoryIndex = 10 }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, ownReq, okResp), "Own territory faith response must pass SafeResponse.");
            var lostView = BaseView();
            lostView.Map.ExploredTerritories[0].OwnerEmpireIndex = 2;
            Assert(!EmpirePreviewChecks.SafeResponse(view, lostView, ownReq, okResp), "Lost territory ownership must fail SafeResponse.");

            string socSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs"));
            Assert(socSrc.Contains("if (territoryIndex.HasValue && !LiveOwnsTerritory(viewer, territoryIndex.Value))", StringComparison.Ordinal),
                "LiveFaithReligionScopeValid must require LiveOwnsTerritory.");
        });

        run("R20-3: trade_roads closes fogged trade, harbor-relocation, raw TradeNodeIndex, and unmet TradeRoadCountFlags leaks", () =>
        {
            var view = BaseView();
            NativeEmpireQueryRequest MakeTradeReq(int? terr, int? node = null) => new()
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.TradeRoadsKind,
                TerritoryIndex = terr, TradeNodeIndex = node
            };

            // Pre-query gating
            Assert(EmpirePreviewChecks.CanQuery(view, MakeTradeReq(10)), "Own territory must pass trade_roads CanQuery.");
            Assert(EmpirePreviewChecks.CanQuery(view, MakeTradeReq(21)), "Foreign territory with LiveVisible tile passes CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeTradeReq(20)), "Fogged-only foreign territory must FAIL trade_roads CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeTradeReq(22)), "Unmet fogged territory must FAIL trade_roads CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeTradeReq(null, 4)), "Raw TradeNodeIndex without territory must FAIL CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, MakeTradeReq(10, 4)), "Arbitrary raw TradeNodeIndex even with territory must FAIL CanQuery.");

            // Harbor relocation onto fogged tile in ForeignVisTerr (Terr#21 has visible tile 9*80+9 and fogged tile 9*80+10)
            var visReq = MakeTradeReq(21);
            var harborFogResp = new NativeEmpireQueryResponse
            {
                Selection = visReq, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Completed",
                TradeRoads = new TradeRoadsPreviewDto
                {
                    TerritoryIndex = 21, TradeNodeIndex = 7, NodeTileIndex = 9 * 80 + 10,
                    TradeRoadCountFlags = "None"
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, visReq, harborFogResp),
                "Relocated harbor on fogged tile must FAIL SafeResponse even when another tile in territory is visible.");

            // LiveVisible node tile with unmet-empire TradeRoadCountFlags bit leak MUST fail SafeResponse
            harborFogResp.TradeRoads.NodeTileIndex = 9 * 80 + 9;
            harborFogResp.TradeRoads.TradeRoadCountFlags = "HasExternalTradeRoad, HasExternalResources";
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, visReq, harborFogResp),
                "TradeRoadCountFlags claiming external roads/resources with empty known roads must FAIL SafeResponse (unmet leak).");

            // Consistent empty known roads with TradeRoadCountFlags="None" passes
            harborFogResp.TradeRoads.TradeRoadCountFlags = "None";
            Assert(EmpirePreviewChecks.SafeResponse(view, view, visReq, harborFogResp),
                "LiveVisible node tile with filtered TradeRoadCountFlags='None' must pass SafeResponse.");

            // Bridge live code verification
            string extSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            Assert(extSrc.Contains("if (!requestedTerritoryIndex.HasValue || requestedNodeIndex.HasValue) return false;", StringComparison.Ordinal) &&
                   extSrc.Contains("bool owned = LiveOwnsTerritory(viewer, nodeTerr);", StringComparison.Ordinal) &&
                   extSrc.Contains("var safeFlags = req.TradeRoadCountFlags & filteredFlags;", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs must reject raw TradeNodeIndex, require owned||liveVisible, and mask TradeRoadCountFlags.");
        });

        run("R20-4: shared_units gates on Consulate + non-war + agreement eligibility across PlayerScope, Bridge & CLI", () =>
        {
            var view = BaseView();
            var req = new DiplomaticDetailRequest
            {
                Viewer = 1, Partner = 2, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = WarDiplomacyDetailChecks.SharedUnitsKind
            };

            Assert(WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _),
                "Peaceful full-contact partner with functional Consulate option must allow shared_units.");
            Assert(DiplomaticTargets.Hint(view).Contains("\"2:shared_units\"", StringComparison.Ordinal),
                "DiplomaticTargets.Hint must include 2:shared_units when eligible.");

            // Missing Consulate -> blocked
            view.Diplomacy.HasConsulate = false;
            Assert(!WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "Missing viewer Consulate must block shared_units.");
            Assert(!DiplomaticTargets.Hint(view).Contains(":shared_units", StringComparison.Ordinal), "Hint must omit :shared_units without Consulate.");
            view.Diplomacy.HasConsulate = true;

            // At War -> blocked
            var rel2 = view.Diplomacy.MajorRelations[0];
            rel2.IsAtWar = true;
            rel2.DiplomaticState = "War";
            Assert(!WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "Active War must block shared_units.");
            rel2.IsAtWar = false;
            rel2.DiplomaticState = "Peace";

            // Partner lacks functional Consulate -> blocked
            rel2.ConsulateOptions[0].Flags = "OtherHasNoFunctionalConsulat";
            Assert(!WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "OtherHasNoFunctionalConsulat must block shared_units.");

            // Only NotEnoughInfluence -> still eligible (Consulate card hoverable in native UI!)
            rel2.ConsulateOptions[0].Flags = "NotEnoughInfluence";
            Assert(WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "Non-blocking affordability flag must keep shared_units eligible.");

            // Empty ConsulateOptions + no active/proposed agreement -> fail closed
            rel2.ConsulateOptions.Clear();
            Assert(!WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "No Consulate agreement or option must fail closed.");

            // Active BuildOtherEmblematicUnit agreement -> eligible
            rel2.ConsulateAgreements.Add(new ConsulateAgreementDto { AgreementType = "BuildOtherEmblematicUnit", State = "Accepted" });
            Assert(WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _), "Active BuildOtherEmblematicUnit agreement must allow shared_units.");

            string wdSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs"));
            Assert(wdSrc.Contains("LiveSharedUnitsScopeCurrent(viewer, q.Partner, q.LoadId)", StringComparison.Ordinal) &&
                   wdSrc.Contains("WarDiplomacyDetailChecks.CanQuerySharedUnits(view, q, out _)", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must enforce Consulate + non-war + agreement eligibility on both local and live main-thread checks.");
        });

        run("R20-5: sphere_minor requires IsFullyKnown for major partner and suppresses 0-stock competitors", () =>
        {
            var view = BaseView();
            var fullSphereReq = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.SphereMinorKind, PartnerEmpireIndex = 2
            };
            var partialSphereReq = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.SphereMinorKind, PartnerEmpireIndex = 0
            };

            Assert(EmpirePreviewChecks.CanQuery(view, fullSphereReq), "Full-contact peer must pass sphere_minor CanQuery.");
            Assert(!EmpirePreviewChecks.CanQuery(view, partialSphereReq), "PartialyKnown peer must FAIL sphere_minor CanQuery.");

            // Zero-stock competitor suppression in KnownEmpirePatronageStocks
            var minorReq = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.SphereMinorKind, MinorEmpireIndex = 5
            };
            var minorResp = new NativeEmpireQueryResponse
            {
                Selection = minorReq, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Completed",
                SphereAndMinor = new SphereAndMinorPreviewDto
                {
                    MinorEmpireIndex = 5,
                    KnownEmpirePatronageStocks = new List<EmpirePatronageStockDto>
                    {
                        new() { EmpireIndex = 1, PatronageStockExact = 0m }, // Viewer own 0 is allowed
                        new() { EmpireIndex = 2, PatronageStockExact = 12.5m }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, minorReq, minorResp),
                "Viewer own 0 stock + positive competitor stock must pass SafeResponse.");

            minorResp.SphereAndMinor.KnownEmpirePatronageStocks[1].PatronageStockExact = 0m;
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, minorReq, minorResp),
                "Zero-stock competitor in KnownEmpirePatronageStocks must FAIL SafeResponse to match DiplomacyAndMinorExtractor.Minors.");

            string socSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs"));
            Assert(socSrc.Contains("LiveFullyKnowsMajor(me, viewer, partnerIndex.Value)", StringComparison.Ordinal) &&
                   socSrc.Contains("if (e != viewer && (!stockExact.HasValue || stockExact.Value <= 0m))", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Society.cs must gate sphere_minor on LiveFullyKnowsMajor and suppress <=0 competitor stocks.");
        });

        run("R20-6: ToolOutputContinuationCompactor 35K-Reasoning + 65K-Compactable accounting & callIndexWithinTurn >20 rounds", () =>
        {
            // (a) 35K immutable ReasoningContent + 65K compactable chars (7 read-only tool outputs @ 9,200 each = 64,400 + overhead ~65.4K):
            // Under old bug (currentChars > 60_000), it compacted ALL eligible older outputs down to ~25K compactable!
            // Under R20 fix (currentCompactableChars > 60_000), compacting just 1 oldest read-only output drops compactable
            // from ~65.5K -> ~56.5K (<= 60K), preserving the remaining eligible outputs verbatim!
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn" }
            };
            for (int r = 1; r <= 7; r++)
            {
                msgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = $"Step {r}",
                    ReasoningContent = new string('T', 5_000), // 7 * 5,000 = 35,000 immutable reasoning chars
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"ro_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                });
                msgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"ro_{r}",
                    Name = "view_panel",
                    Content = $"## Panel R{r}\n" + new string('X', 9_200)
                });
            }
            int compactableBefore = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(msgs);
            int totalBefore = ToolOutputContinuationCompactor.MeasureContinuationChars(msgs);
            Assert(compactableBefore is > 64_000 and < 68_000 && totalBefore > 99_000,
                $"Fixture setup sanity check failed: compactable={compactableBefore}, total={totalBefore}.");

            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(msgs);
            int compactableAfter = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(msgs);
            Assert(metrics.CompactedEntries == 1,
                $"35K reasoning + 65K compactable must compact ONLY 1 oldest read-only entry (got {metrics.CompactedEntries}).");
            Assert(compactableAfter <= ToolOutputContinuationCompactor.ReadOnlyTargetChars && compactableAfter > 50_000,
                $"Compactable chars should settle right under 60K target (got {compactableAfter:N0}), never over-compacted to 25K.");
            Assert(msgs.Single(m => m.ToolCallId == "ro_2").Content!.Length == 9_212 &&
                   msgs.Single(m => m.ToolCallId == "ro_3").Content!.Length == 9_212,
                "ro_2 and ro_3 must stay verbatim once compactable chars dropped below 60,000.");

            // (b) 35K reasoning + 70K compactable action dumps (> 80K total, <= 80K compactable): Pass 2 MUST NOT fire!
            var actionMsgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn" }
            };
            for (int r = 1; r <= 7; r++)
            {
                actionMsgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = $"Act {r}",
                    ReasoningContent = new string('R', 5_000),
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"a_{r}", Name = "city_queue", ArgumentsJson = "{}" } }
                });
                actionMsgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"a_{r}",
                    Name = "city_queue",
                    Content = "OK [Verified]: Queue receipt\n" + new string('A', 9_800)
                });
            }
            var actRes = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(actionMsgs);
            Assert(actRes.CompactedEntries == 0 && actRes.RawChars > 100_000,
                $"35K reasoning + 70K compactable action dumps must NOT trigger Pass 2 (compacted={actRes.CompactedEntries}).");

            // (c) callIndexWithinTurn collision-freedom when PlayerRoundsPerTurn > 20 across sub-phases!
            var seenCallIndices = new HashSet<int>();
            for (int r = 1; r <= 55; r++)
                Assert(seenCallIndices.Add(EmpireTurnToolSession.ComputeCallIndexWithinTurn(subPhaseIndex: 1, round: r, maxRounds: 55, configuredPlayerRoundsPerTurn: 55)),
                    $"SubPhase 1 round {r} collided.");
            for (int r = 1; r <= 8; r++)
                Assert(seenCallIndices.Add(EmpireTurnToolSession.ComputeCallIndexWithinTurn(subPhaseIndex: 2, round: r, maxRounds: 8, configuredPlayerRoundsPerTurn: 55)),
                    $"SubPhase 2 wake-up round {r} collided with SubPhase 1 when PlayerRoundsPerTurn=55!");
            Assert(EmpireTurnToolSession.ComputeCallIndexWithinTurn(2, 1, 8, 55) == 56,
                $"Expected SubPhase 2 round 1 callIndex=56, got {EmpireTurnToolSession.ComputeCallIndexWithinTurn(2, 1, 8, 55)}.");
            Assert(EmpireTurnToolSession.ComputeCallIndexWithinTurn(2, 1, 14, 14) == 21,
                "Legacy PlayerRoundsPerTurn<=20 must keep stride 20 (SubPhase 2 round 1 == 21).");
        });

        run("R20-7: [L2.4] Settlements fair per-city budgeting, compact >5-city mode & guaranteed 1-line omitted-city index", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BaseView();
            view.Settlements.Clear();
            // Build 25 large late-game cities so even compact blocks exceed Guard Level 0/2/3 section cap
            for (int i = 0; i < 25; i++)
            {
                bool unrest = i == 24;
                var c = new SettlementCompleteState
                {
                    SettlementGuid = 9001UL + (ulong)i,
                    Name = $"Metropolis_{i:D2}",
                    Status = "City",
                    IsCapital = i == 0,
                    IsAbleToProduce = true,
                    Column = (i % 10) * 5 + 1,
                    Row = (i / 10) * 5 + 1,
                    TileIndex = ((i / 10) * 5 + 1) * 80 + ((i % 10) * 5 + 1),
                    MainTerritoryIndex = 100 + i,
                    AttachedTerritoryIndices = new List<int> { 100 + i },
                    Population = 24f,
                    StabilityCurrent = unrest ? 18f : 85f,
                    StabilityTarget = unrest ? 20f : 88f,
                    IsInCrisis = unrest,
                    Yields = new FimsDto { Food = 100f, Industry = 250f, Money = 150f, Science = 180f, Influence = 90f, Pollution = 10f },
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 6f, MaxSlots = 6f, GainPerPopulation = 6f },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 6f, MaxSlots = 6f, GainPerPopulation = 8f },
                        new() { WorkplaceType = "Money", AssignedPopulation = 6f, MaxSlots = 6f, GainPerPopulation = 7f },
                        new() { WorkplaceType = "Science", AssignedPopulation = 6f, MaxSlots = 6f, GainPerPopulation = 7f }
                    },
                    ConstructionQueue = Enumerable.Range(0, 6).Select(q => new QueuedConstructionDto
                    {
                        QueueIndex = q,
                        DefinitionName = $"Quarter_Ind_{i}_{q}",
                        LocalizedName = $"Makers Quarter {q}",
                        ProductionCost = 600f,
                        InvestedProduction = 100f,
                        TurnsRemainingEstimate = 3f
                    }).ToList(),
                    AvailableConstructions = Enumerable.Range(0, 12).Select(a => new AvailableConstructionDto
                    {
                        DefinitionName = $"Infra_Gen_{a}",
                        LocalizedName = $"Infrastructure {a}",
                        Category = "Infrastructure",
                        IsAvailable = true,
                        ProductionCost = 400f
                    }).ToList()
                };
                view.Settlements.Add(c);
            }

            // (a) 7-city empire at Guard Level 0 must auto-switch to compact multi-city blocks (>5 cities)
            var sevenCityView = BaseView();
            sevenCityView.Settlements.Clear();
            for (int i = 0; i < 7; i++)
                sevenCityView.Settlements.Add(view.Settlements[i]);
            var (sevenPrompt, _, _) = TurnPromptAssembler.AssembleWithReport(sevenCityView, manuals, matchMaxTurns: 300);
            int s24Start = sevenPrompt.IndexOf("## [L2.4]", StringComparison.Ordinal);
            int s25Start = sevenPrompt.IndexOf("## [L2.5]", s24Start, StringComparison.Ordinal);
            string s24 = sevenPrompt[s24Start..s25Start];
            Assert(s24.Contains("**Workplaces (`city_workers`)**: SlotsFilled=", StringComparison.Ordinal),
                "7-city (>5) Guard-0 empire must auto-switch to compact multi-city blocks.");

            // (b) 25-city late-game empire: EVERY city #0..#24 MUST appear (block or Omitted Settlements index), NEVER silently decapitated!
            var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 300);
            int l24Start = prompt.IndexOf("## [L2.4]", StringComparison.Ordinal);
            int l25Start = prompt.IndexOf("## [L2.5]", l24Start, StringComparison.Ordinal);
            Assert(l24Start >= 0 && l25Start > l24Start, "[L2.4] section bounds missing.");
            string l24 = prompt[l24Start..l25Start];

            for (int i = 0; i < 25; i++)
            {
                string idToken = $"cityId=\"{9001UL + (ulong)i}\"";
                string nameToken = $"Metropolis_{i:D2}";
                Assert(l24.Contains(idToken, StringComparison.Ordinal) && l24.Contains(nameToken, StringComparison.Ordinal),
                    $"City #{i} ({nameToken} / {idToken}) was silently decapitated from [L2.4]! (l24Len={l24.Length}, guard={report.GuardLevel})");
            }
            Assert(l24.Contains("Omitted Settlements", StringComparison.Ordinal),
                "25-city over-budget [L2.4] must emit a guaranteed 1-line Omitted Settlements index.");
            Assert(l24.Contains("UNREST", StringComparison.Ordinal),
                "Unrest status of City #24 (Metropolis_24) must survive in block or omitted-city index.");
            Assert(report.TotalChars <= PromptBudget.TargetUserPromptChars,
                $"25-city prompt must still stay <= {PromptBudget.TargetUserPromptChars:N0} chars (got {report.TotalChars:N0}).");
        });

        run("R20-8: [L2.9] Diplomacy hoists urgent items above MajorRelations, folds unbought offers when >=3 peers, and reserves Minors index", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BaseView(viewer: 0);
            view.Meta.NumberOfMajorEmpires = 7;
            view.Meta.KnownFameStandings.Clear();
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, IsSelf = true, IsAlive = true });
            view.Diplomacy.MajorRelations.Clear();
            view.Diplomacy.NumberOfWars = 1;

            // Add 6 verbose major relations with large action lists and 15 trade offers each
            for (int peer = 1; peer <= 6; peer++)
            {
                view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = peer, IsSelf = false, IsAlive = true });
                var offers = new List<TradedResourceOfferDto>
                {
                    new() { ResourceName = "Strategic01", LocalizedName = "Horses", ResourceType = "Strategic", AvailableCount = 3, PurchasedCount = 1, MoneyCostExact = 120m }
                };
                for (int u = 0; u < 14; u++)
                    offers.Add(new TradedResourceOfferDto { ResourceName = $"Luxury{u:D2}", LocalizedName = $"RareSpice_{peer}_{u}", ResourceType = "Luxury", AvailableCount = 2, PurchasedCount = 0, MoneyCostExact = 200m });

                var rel = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = peer,
                    OtherEmpireName = $"VerboseEmpire_{peer}",
                    OtherFactionName = "Faction_Era4_French",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = peer == 1 ? "War" : "Peace",
                    IsAtWar = peer == 1,
                    MyWarSupport = 65f,
                    TheirWarSupport = 35f,
                    TheirWarSupportKnown = true,
                    ActiveAgreements = "OpenBorders, TradeAllResources",
                    ExternalTrade = new TradePartnerStateDto { RoadStatus = "Connected", TradeFailureFlags = "None", IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true, Offers = offers },
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "ProposeAllianceTreaty", IsAvailable = true, CanAfford = true, InfluenceCost = 100f, FailureFlags = "None" },
                        new() { Action = "ProposeCulturalAgreement", IsAvailable = true, CanAfford = true, InfluenceCost = 80f, FailureFlags = "None" },
                        new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, InfluenceCost = 80f, FailureFlags = "None" }
                    }
                };
                if (peer == 2)
                {
                    rel.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                    {
                        InitiatorEmpireIndex = 2, SignerEmpireIndex = 0, TreatyType = "Alliance", PropositionStatus = "Proposed", TurnProposed = Turn
                    });
                }
                view.Diplomacy.MajorRelations.Add(rel);
            }

            // Add urgent items: Surrender, Pending Gift, Demand, Grievance, and 4 Independent Peoples
            view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = 0, Status = "Proposed",
                WinnerWarScoreExact = 140m, OverallDemandCostExact = 100m,
                TerritoryTerms = new List<SurrenderTerritoryTermDto> { new() { TerritoryIndex = 44, Included = true } }
            });
            view.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                InitiatorEmpireIndex = 3, OtherEmpireIndex = 0, Status = "Proposed", MoneyExact = 450m, MoneyCurrent = 450f
            });
            view.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 9, InitiatorEmpireIndex = 4, TargetEmpireIndex = 0, Status = "Valid", TargetGainType = "Money", MoneyValueExact = 300m, MoneyValue = 300f, GrievanceCount = 1, TurnCreated = Turn - 2
            });
            view.Diplomacy.Grievances.Add(new GrievanceDto
            {
                Index = 12, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 5, GrievanceType = "OppressingMyPeople", Status = "Active", TargetGainType = "Money", MoneyValueExact = 250m, MoneyValue = 250f, TurnCreated = Turn - 1
            });
            view.Diplomacy.KnownMinorFactions.Clear();
            for (int mi = 7; mi <= 10; mi++)
            {
                view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
                {
                    MinorEmpireIndex = mi, Name = $"Independent_{mi}", Status = "Alive", IsPeaceful = true,
                    MyPatronageStockExact = 55m, TerritoryIndices = new List<int> { 50 + mi }
                });
            }

            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 300);
            int l29Start = prompt.IndexOf("## [L2.9]", StringComparison.Ordinal);
            int l31Start = prompt.IndexOf("## [L3.1]", l29Start, StringComparison.Ordinal);
            string l29 = l31Start > l29Start ? prompt[l29Start..l31Start] : prompt[l29Start..];

            int idxSurrender = l29.IndexOf("**Active Surrender Terms", StringComparison.Ordinal);
            int idxTreaty = l29.IndexOf("INCOMING TREATY PROPOSITION", StringComparison.Ordinal);
            int idxDemand = l29.IndexOf("**Demand terms and status**", StringComparison.Ordinal);
            int idxGrievance = l29.IndexOf("**Active Grievances", StringComparison.Ordinal);
            int idxFirstMajor = l29.IndexOf("**Empire #1 `VerboseEmpire_1`**", StringComparison.Ordinal);

            Assert(idxSurrender > 0 && idxTreaty > 0 && idxDemand > 0 && idxGrievance > 0,
                $"Urgent diplomacy items were dropped from [L2.9]!\n{l29}");
            Assert(idxFirstMajor < 0 || (idxSurrender < idxFirstMajor && idxTreaty < idxFirstMajor && idxDemand < idxFirstMajor && idxGrievance < idxFirstMajor),
                "Urgent diplomacy items MUST be hoisted strictly ABOVE MajorRelations dumps.");
            Assert(l29.Contains("UnboughtOffers=`14`", StringComparison.Ordinal) &&
                   !l29.Contains("RareSpice_1_0", StringComparison.Ordinal),
                "When MajorRelations.Count >= 3, unbought trade offers must fold to count-only while bought offers stay intact.");
            Assert(l29.Contains("Horses(Strategic)", StringComparison.Ordinal),
                "Active purchased trade license must remain visible when unbought offers fold.");
            Assert(l29.Contains("Independent_7", StringComparison.Ordinal) && l29.Contains("Independent_10", StringComparison.Ordinal),
                $"Independent Peoples MUST survive inside diplomacySubBudget (never silently tail-dropped)!\n{l29}");
        });

        run("R20-9: Narrative OwnTarget broadening, expanded PublicEffect & NarrativeEffects, and disabled-choice Failure lock reason", () =>
        {
            var view = BaseView(viewer: 1);
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 8001UL, OwnerEmpireIndex = 1, Units = new() { new() { UnitGuid = 8101UL } } });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState { SquadronGuid = 8201UL, OwnerEmpireIndex = 1, Units = new() { new() { UnitGuid = 8301UL } } });

            // OwnTarget now recognizes own EmpireGuid, SettlementGuid, DistrictGuid, ArmyGuid, UnitGuid, SquadronGuid, Squadron UnitGuid
            Assert(NarrativeScope.OwnTarget(view, view.Meta.EmpireGuid), "Own EmpireGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 701UL), "Own SettlementGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 7102UL), "Own DistrictGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 8001UL), "Own ArmyGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 8101UL), "Own Army UnitGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 8201UL), "Own SquadronGuid must pass NarrativeScope.OwnTarget.");
            Assert(NarrativeScope.OwnTarget(view, 8301UL), "Own Squadron UnitGuid must pass NarrativeScope.OwnTarget.");
            Assert(!NarrativeScope.OwnTarget(view, 999999UL) && !NarrativeScope.OwnTarget(view, 0UL),
                "Foreign/unknown/0 GUID must fail NarrativeScope.OwnTarget.");

            // Disabled choice Failure lock reason allowed ONLY on FailureFlags=="Disable", STILL blocked on "None"
            var enabledMenu = new NarrativeChoiceDto { ChoiceIndex = 0, IsAvailable = true, FailureFlags = "None" };
            var disabledMenu = new NarrativeChoiceDto { ChoiceIndex = 1, IsAvailable = false, FailureFlags = "Disable" };
            var disabledDetail = new NarrativeChoiceDetailDto { ChoiceIndex = 1, FailureFlags = "Disable", Failure = "Requires 500 Money" };
            var enabledWithFailure = new NarrativeChoiceDetailDto { ChoiceIndex = 0, FailureFlags = "None", Failure = "Internal" };

            Assert(NarrativePreviewScope.SameEffects(disabledMenu, disabledDetail),
                "Disabled choice with non-empty localized Failure lock reason must pass NarrativePreviewScope.SameEffects.");
            Assert(!NarrativePreviewScope.SameEffects(enabledMenu, enabledWithFailure),
                "Available choice (FailureFlags=None) with non-null Failure MUST STILL fail NarrativePreviewScope.SameEffects.");

            // Panel renders LockReason on disabled choice, hides Failure on available choice
            view.EventsAndNotifications.NarrativeListComplete = true;
            view.EventsAndNotifications.HasPendingNarrativeChoice = true;
            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                ViewerEmpireIndex = 1, ObservedAtTurn = Turn, ObservedLoadId = LoadId,
                EventGuid = 9002UL, DefinitionName = "Story_R20", Title = "Empire Council", TriggerTurn = Turn,
                TargetEntityGuid = view.Meta.EmpireGuid,
                LocalizationArgs = new List<string> { "Dutch" },
                Choices = new List<NarrativeChoiceDto> { enabledMenu, disabledMenu }
            });
            var narReq = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = GameId, LoadId = LoadId, Turn = Turn,
                Kind = EmpirePreviewChecks.NarrativeEventKind, NarrativeEventGuid = 9002UL
            };
            var narResp = new NativeEmpireQueryResponse
            {
                Selection = narReq, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Completed",
                NarrativeEvent = new NarrativeEventDetailsPreviewDto
                {
                    NarrativeEventGuid = 9002UL,
                    LocalizedParams = new List<NarrativeLocalizedParamDto> { new() { StringValue = "Dutch" } },
                    Choices = new List<NarrativeChoiceDetailDto>
                    {
                        new() { ChoiceIndex = 0, FailureFlags = "None" },
                        disabledDetail
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, narReq, narResp),
                "Narrative preview with own EmpireGuid target + disabled-choice Failure lock reason must pass SafeResponse.");
            string narPanel = NativeEmpirePreviewPanels.Format(view, narResp);
            Assert(narPanel.Contains("LockReason**: Requires 500 Money", StringComparison.Ordinal) &&
                   narPanel.Contains("Dutch", StringComparison.Ordinal),
                $"Narrative panel must surface disabled-choice LockReason and localized Empire param:\n{narPanel}");

            // Expanded NarrativeEffects.cs formatting for newly extracted SimulationEventEffect_* subclasses
            var choiceFx = new NarrativeChoiceDto
            {
                Effects = new List<NarrativeEffectDto>
                {
                    new() { Kind = "SimulationEventEffect_ForceCivicChoice", DefinitionNames = new() { "Civics_Slavery" }, Amount = 1m },
                    new() { Kind = "SimulationEventEffect_UnlockResource", DefinitionNames = new() { "Luxury_Silk" } },
                    new() { Kind = "SimulationEventEffect_GiveVision", DefinitionNames = new() { "VisionRange=4", "DetectionRange=3" }, Duration = 5 },
                    new() { Kind = "SimulationEventEffect_RevealNewWorld", Amount = 25m },
                    new() { Kind = "SimulationEventEffect_AddOrRemoveWarScore", DefinitionNames = new() { "Event" }, Amount = 15m },
                    new() { Kind = "SimulationEventEffect_ResetAllCivics", DefinitionNames = new() { "ResetAlsoIdeologicalAxis=true" } }
                }
            };
            var renderedFx = NarrativeEffects.Lines(choiceFx, live: true);
            Assert(renderedFx.Any(l => l.Contains("ForceCivicChoice:Civics_Slavery +1", StringComparison.Ordinal)) &&
                   renderedFx.Any(l => l.Contains("UnlockResource:Luxury_Silk", StringComparison.Ordinal)) &&
                   renderedFx.Any(l => l.Contains("GiveVision:VisionRange=4,DetectionRange=3 [duration=5]", StringComparison.Ordinal)) &&
                   renderedFx.Any(l => l.Contains("RevealNewWorld +25", StringComparison.Ordinal)) &&
                   renderedFx.Any(l => l.Contains("War Score:Event +15", StringComparison.Ordinal)) &&
                   renderedFx.Any(l => l.Contains("ResetAllCivics:ResetAlsoIdeologicalAxis=true", StringComparison.Ordinal)),
                $"Expanded NarrativeEffects formatting mismatch: {string.Join(" | ", renderedFx)}");

            // Bridge source check for expanded PublicEffect + nativeChoice.Failure
            string neSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.NarrativeEffects.cs"));
            Assert(neSrc.Contains("SimulationEventEffect_ForceCivicChoice", StringComparison.Ordinal) &&
                   neSrc.Contains("SimulationEventEffect_SpawnArmyFromFamillyAt", StringComparison.Ordinal) &&
                   neSrc.Contains("SimulationEventEffect_GiveVision", StringComparison.Ordinal) &&
                   neSrc.Contains("SimulationEventEffect_KillUnitFromArmy", StringComparison.Ordinal) &&
                   neSrc.Contains("LiveSafeNarrativeLocalizationTarget", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.NarrativeEffects.cs missing expected expanded handlers.");
        });

        run("R20-10: All 6 FoW-safe NotificationPayload cases + Vassal/Liege Tribute extraction & WarAndVassalPanels rendering", () =>
        {
            string notifSrc = StripComments(ReadRepo("src/HumankindLLMBridge/NotificationPayload.cs"));
            string bombSrc = StripComments(ReadRepo("src/HumankindLLMBridge/NotificationPayload.Bombardment.cs"));

            // Verify all 6 notification payload implementations & anti-leak guards
            Assert(notifSrc.Contains("case \"StealthCollectionRevealed\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("case \"StealthSoonOutOfStealth\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("OwnCollection(\"CollectionGUID\");", StringComparison.Ordinal),
                "StealthCollectionRevealed / StealthSoonOutOfStealth must emit verified own CollectionGUID.");
            Assert(notifSrc.Contains("case \"DecoyArmyRevealedByThem\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("OwnDecoyTile(\"TileIndex\");", StringComparison.Ordinal),
                "DecoyArmyRevealedByThem must emit own decoy TileIndex.");
            Assert(notifSrc.Contains("case \"BombardmentSuffered\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("!bombStealthy &&", StringComparison.Ordinal) &&
                   notifSrc.Contains("Known(bombStriker) &&", StringComparison.Ordinal) &&
                   notifSrc.Contains("TryVerifyBombardmentSameStrikerL1(bombStackIdx, bombStriker, me)", StringComparison.Ordinal) &&
                   notifSrc.Contains("Put(\"StrikerEmpireIndex\", bombStriker);", StringComparison.Ordinal) &&
                   bombSrc.Contains("IsEmpireConcerned(seat)", StringComparison.Ordinal) &&
                   bombSrc.Contains("stackPool.Frame == sFrame && infoPool.Frame == iFrame", StringComparison.Ordinal),
                "BombardmentSuffered must gate StrikerEmpireIndex on !IsStealthy && Known && L1 IsFromTheSameStriker with tear-check.");
            Assert(notifSrc.Contains("case \"CultureConversionStarted\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("if (Special(\"TerritoryIndex\")) Value(\"NumberOfTurnBeforeConversion\");", StringComparison.Ordinal) &&
                   notifSrc.Contains("if (TryGetEmpireIndex(\"ContestantIndex\", out int cultureContestant) && Known(cultureContestant))", StringComparison.Ordinal) &&
                   notifSrc.Contains("Put(\"ContestantEmpireIndex\", cultureContestant);", StringComparison.Ordinal),
                "CultureConversionStarted must keep R19 territory gate and emit ContestantEmpireIndex ONLY when Known.");
            Assert(notifSrc.Contains("case \"ArtificialWonderCompletedByYou\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("TryResolveArtificialWonderName(completedWonderIdx, out string completedWonderName)", StringComparison.Ordinal) &&
                   notifSrc.Contains("Put(\"ArtificialWonderDefinitionName\", completedWonderName);", StringComparison.Ordinal),
                "ArtificialWonderCompletedByYou must resolve ArtificialWonderDefinitionName alongside ArtificialWonderIndex.");
            Assert(notifSrc.Contains("case \"ThirdPartyReinforcementOpportunity\":", StringComparison.Ordinal) &&
                   notifSrc.Contains("pendingBattleNotices[row] = new PendingBattleSlotNotice", StringComparison.Ordinal) &&
                   bombSrc.Contains("info.IsStealthy", StringComparison.Ordinal),
                "ThirdPartyReinforcement* notifications must defer ViewerBattleId to post-projection BattleNotificationSlotReconciler, and BombardmentSuffered must reject any stealthy aftermath row.");
            string coreSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs"));
            int projIdx = coreSrc.IndexOf("BattlefieldVisibility.Project(view);", StringComparison.Ordinal);
            int recIdx = coreSrc.IndexOf("BattleNotificationSlotReconciler.Reconcile(view, pendingBattleNotices);", StringComparison.Ordinal);
            Assert(projIdx > 0 && recIdx > projIdx,
                "StateExtractorCore must invoke BattleNotificationSlotReconciler.Reconcile strictly AFTER BattlefieldVisibility.Project(view).");

            // Vassal/Liege tribute viewer-own Economy.MoneyBreakdown ("Effect_Vassal_Tribute") source & strict FoW scope verification (R23 P0-5)
            string vassalSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.VassalTribute.cs"));
            string vassalScopeSrc = StripComments(ReadRepo("src/PlayerScope/BridgeGuard/VassalTributeScope.cs"));
            Assert(vassalSrc.Contains("VassalTributeScope.TryReadFromMoneyBreakdown", StringComparison.Ordinal) &&
                   vassalScopeSrc.Contains("Effect_Vassal_Tribute", StringComparison.Ordinal) &&
                   !vassalSrc.Contains("\"MoneyProducedForLiege\"", StringComparison.Ordinal) &&
                   vassalSrc.Contains("vassalEmp.LiegeIndex != viewer", StringComparison.Ordinal) &&
                   vassalSrc.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, vassalIdx)", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.VassalTribute.cs must read viewer-own Effect_Vassal_Tribute via VassalTributeScope without traversing foreign settlements or dead MoneyProducedForLiege.");

            // WarAndVassalPanels rendering: pays tribute, receives tribute, preserves exact 0, and stays silent when null
            var dip = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 1,
                LiegeEmpireIndex = 0,
                VassalTributePaidToLiegeExact = 42.5m,
                VassalEmpireIndices = new List<int> { 2 },
                LiegeTributeReceivedFromVassalsExact = 0m, // Real zero preserved!
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new() { OtherEmpireIndex = 0, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "VassalToLiege", VassalTributeMoneyPerTurnExact = 42.5m },
                    new() { OtherEmpireIndex = 2, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "VassalToLiege", VassalTributeMoneyPerTurnExact = 0m }
                }
            };
            string status = EnginePanelInspector.FormatLiegeVassalStatusLine(dip);
            Assert(status.Contains("TributePaid=`42.5 Money/t`", StringComparison.Ordinal) &&
                   status.Contains("TributeReceived=`+0 Money/t`", StringComparison.Ordinal),
                $"FormatLiegeVassalStatusLine must render both TributePaid and exact-zero TributeReceived:\n{status}");
            string liegeTag = EnginePanelInspector.FormatLiegeVassalRelationTag(dip, 0);
            string vassalTag = EnginePanelInspector.FormatLiegeVassalRelationTag(dip, 2);
            Assert(liegeTag.Contains("TributePaid=`42.5 Money/t`", StringComparison.Ordinal) &&
                   vassalTag.Contains("TributeReceived=`+0 Money/t`", StringComparison.Ordinal),
                $"FormatLiegeVassalRelationTag tribute tags mismatch: liege='{liegeTag}', vassal='{vassalTag}'");

            // Null tribute omits tribute clause (backward compatible with legacy views)
            dip.VassalTributePaidToLiegeExact = null;
            dip.LiegeTributeReceivedFromVassalsExact = null;
            dip.MajorRelations[0].VassalTributeMoneyPerTurnExact = null;
            dip.MajorRelations[1].VassalTributeMoneyPerTurnExact = null;
            Assert(!EnginePanelInspector.FormatLiegeVassalStatusLine(dip).Contains("Tribute", StringComparison.Ordinal),
                "Null tribute values must never fabricate 0 in WarAndVassalPanels.");
        });

        run("R20-11: Strict C# 7.3, line caps (<=980 / <=900), zero forbidden symbols & zero native route drift across R20 Track 3 files", () =>
        {
            var bridgeAndScopeFiles = new (string Path, int MaxLines)[]
            {
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.cs", 980),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 980),
                ("src/PlayerScope/BridgeGuard/WarDiplomacyDetailChecks.cs", 980),
                ("src/PlayerScope/BridgeGuard/NarrativeScope.cs", 980),
                ("src/PlayerScope/BridgeGuard/NarrativePreviewScope.cs", 980),
                ("src/PlayerScope/BridgeGuard/BattleNotificationSlotReconciler.cs", 980),
                ("src/HumankindArena.Contracts/DiplomacyGraphAndActionModels.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs", 980),
                ("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs", 980),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs", 980),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.NarrativeEffects.cs", 980),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 980),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.VassalTribute.cs", 980),
                ("src/HumankindLLMBridge/NotificationPayload.cs", 980),
                ("src/HumankindLLMBridge/NotificationPayload.Bombardment.cs", 980)
            };

            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in bridgeAndScopeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing R20 file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= maxLines, $"{rel} exceeded line cap {maxLines} (got {lines}).");

                string code = StripComments(File.ReadAllText(full));
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire(Index|Info)?\b") &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"Forbidden symbol (LocalEmpire/EffectMapper) found in {rel}.");
                Assert(!Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{"),
                    $"Forbidden C# 8+ syntax found in net472/netstandard2.0 file {rel}.");
            }
        });
    }
}
