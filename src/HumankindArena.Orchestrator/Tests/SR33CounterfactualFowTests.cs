using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-33 counterfactual Fog-of-War verification across all 6 cross-seat pairs:
/// (1) hidden foreign-foreign war/treaty mutation outside viewer knowledge,
/// (2) fogged foreign settlement hidden garrison/queue mutation,
/// (3) undetected stealth foreign army (IsInvisible) mutation,
/// (4) unshared foreign tech/civic/resource stock mutation,
/// (5) spectator/observer cache populated vs empty,
/// (6) third-party private surrender/treaty draft between two non-viewer seats.
/// Proves byte-identical player prompt, dynamic tool catalog, all 19 panels, and validator error codes,
/// plus fail-closed rejection of leaky mutants and negative 1-byte mutation detection.
/// </summary>
public static partial class SR33CounterfactualFowTests
{
    private const string GameId = "sr33-cf6-game";
    private const string LoadId = "sr33-cf6-load";
    private const string BridgeVersion = "0.6.20";
    private const int WorldWidth = 20, WorldHeight = 10, TurnNumber = 42, FrameNumber = 1200;
    private const int OwnTile = 21, KnownPeerBorderTile = 22, KnownPeerCityTile = 25, FoggedForeignTile = 46;
    private const ulong OwnCityGuid = 5001UL, KnownPeerCityGuid = 7001UL, FoggedForeignCityGuid = 7002UL;
    private const ulong OwnArmyGuid = 6001UL, OwnUnitGuid = 6101UL;
    private const ulong HiddenForeignArmyGuid = 9101UL, HiddenForeignUnitGuid = 9901UL;

    private static readonly UTF8Encoding StrictUtf8NoBom =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly (int Viewer, int KnownPeer, int ThirdA, int ThirdB)[] SeatRotations =
        { (0, 1, 2, 3), (1, 2, 3, 0), (2, 3, 0, 1), (3, 0, 1, 2) };

    private sealed record SurfaceHashes(
        string PromptSha256, string CatalogSha256, string PanelsSha256, string ValidatorSha256,
        string PromptText, string CatalogJson, string PanelsText, string ValidatorText);

    private sealed record PairAuditResult(
        int Id, string Key, string Title, int SeatsChecked, bool AllByteIdentical,
        bool PromptByteIdentical, bool CatalogByteIdentical, bool PanelsByteIdentical, bool ValidatorByteIdentical,
        bool AllLeakyMutantsRejected, int LeakyMutantsRejected, int LeakyMutantsTotal,
        List<string> Failures, List<object> SeatEvidence);

    private static object Evidence(Projection source, byte[] view, SurfaceHashes rendered) => new
    {
        SourceBytes = source.Source.Length, SourceSha256 = Digest(source.Source),
        ViewBytes = view.Length, ViewSha256 = Digest(view),
        rendered.PromptSha256, rendered.CatalogSha256, rendered.PanelsSha256, rendered.ValidatorSha256
    };

    public static void Register(Action<string, Action> run)
    {
        string repoRoot = FindRepoRoot(null);
        run("SR33-CF6-1: Hidden foreign-foreign war/treaty mutation yields byte-identical surfaces across swapped seats", () =>
            AssertPairClean(EvaluatePair1(repoRoot)));
        run("SR33-CF6-2: Fogged foreign settlement garrison/queue mutation yields byte-identical surfaces across swapped seats", () =>
            AssertPairClean(EvaluatePair2(repoRoot)));
        run("SR33-CF6-3: Undetected stealth foreign army (IsInvisible) mutation yields byte-identical surfaces & sanitizes cleanly", () =>
            AssertPairClean(EvaluatePair3(repoRoot)));
        run("SR33-CF6-4: Unshared foreign tech/civic/resource stock mutation yields byte-identical surfaces across swapped seats", () =>
            AssertPairClean(EvaluatePair4(repoRoot)));
        run("SR33-CF6-5: Spectator/observer cache populated vs empty yields byte-identical surfaces & preserves route isolation", () =>
            AssertPairClean(EvaluatePair5(repoRoot)));
        run("SR33-CF6-6: Third-party private surrender/treaty draft yields byte-identical surfaces across swapped seats", () =>
            AssertPairClean(EvaluatePair6(repoRoot)));
        RegisterSourceControls(run);
        run("SR33-CF6-Neg: Counterfactual byte comparator detects 1-byte drift on prompt, catalog, panels, and validator codes", () =>
            Assert(VerifyNegativeMutationDetection(repoRoot), "Negative 1-byte mutation detection failed."));
    }

    public static string BuildCounterfactualReportJson(string repoRoot)
    {
        string root = FindRepoRoot(repoRoot);
        var results = new[]
        {
            EvaluatePair1(root), EvaluatePair2(root), EvaluatePair3(root),
            EvaluatePair4(root), EvaluatePair5(root), EvaluatePair6(root)
        };
        bool negativeOk = VerifyNegativeMutationDetection(root);
        int passed = results.Count(r => r.AllByteIdentical && r.AllLeakyMutantsRejected && r.Failures.Count == 0);
        var payload = new
        {
            Schema = "PlayerDataAudit-CounterfactualFow6-v2",
            InputKind = "OfflineContractRows",
            SeatTrials = results.Sum(r => r.SeatsChecked),
            BridgeVersion,
            PairsTotal = results.Length,
            PairsPassed = passed,
            AllByteIdentical = results.All(r => r.AllByteIdentical),
            AllLeakyMutantsRejected = results.All(r => r.AllLeakyMutantsRejected),
            NegativeMutationDetectionPassed = negativeOk,
            Pairs = results.Select(r => new
            {
                r.Id, r.Key, r.Title, r.SeatsChecked, r.AllByteIdentical,
                r.PromptByteIdentical, r.CatalogByteIdentical, r.PanelsByteIdentical, r.ValidatorByteIdentical,
                r.AllLeakyMutantsRejected, r.LeakyMutantsRejected, r.LeakyMutantsTotal, r.Failures, r.SeatEvidence
            }).ToArray()
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    public static bool VerifyNegativeMutationDetection(string repoRoot)
    {
        string root = FindRepoRoot(repoRoot);
        var b = EvaluateSurfaces(BuildCleanView(0, 1, 2, 3, includeAllMajorContacts: false), 0, root);
        return !SurfaceEqual(b, b with { PromptText = b.PromptText + "x", PromptSha256 = Sha256Utf8(b.PromptText + "x") }) &&
               !SurfaceEqual(b, b with { CatalogJson = b.CatalogJson + " ", CatalogSha256 = Sha256Utf8(b.CatalogJson + " ") }) &&
               !SurfaceEqual(b, b with { PanelsText = b.PanelsText + "\n", PanelsSha256 = Sha256Utf8(b.PanelsText + "\n") }) &&
               !SurfaceEqual(b, b with { ValidatorText = b.ValidatorText + "!", ValidatorSha256 = Sha256Utf8(b.ValidatorText + "!") }) &&
               SurfaceEqual(b, b);
    }

    private static PairAuditResult EvaluatePair1(string repoRoot) => EvaluatePairCore(
        1, "hidden_foreign_war_treaty",
        "Hidden foreign-foreign war/treaty mutation outside viewer knowledge", repoRoot,
        buildViews: ForeignWar,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var m1 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m1.Diplomacy.MajorRelations[0].IsFullyKnown = false;
            m1.Diplomacy.MajorRelations[0].DiplomaticState = "PartialyKnown";
            m1.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = viewer, PartnerEmpireIndex = knownPeer, EffectiveState = "PartialyKnown",
                KnownThirdPartyRelations = new() { new() { ThirdPartyEmpireIndex = thirdB, DiplomaticState = "War", EffectiveState = "War" } }
            };
            var m2 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m2.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = thirdA, DiplomaticState = "War", IsFullyKnown = true,
                ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = viewer, PartnerEmpireIndex = thirdA },
                Conflict = new EmbassyConflictDto { ViewerEmpireIndex = viewer, PartnerEmpireIndex = thirdA, EffectiveState = "War" },
                PendingTreatyPropositions = new()
            });
            var m3 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m3.Diplomacy.MajorRelations[0].WarInitiatorEmpireIndex = thirdB;
            m3.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto
            { ViewerEmpireIndex = viewer, PartnerEmpireIndex = knownPeer, EffectiveState = "War" };
            return new[]
            {
                ("third_party_conflict_relation", (Action)(() => PlayerViewBoundary.Check(m1, viewer, GameId, TurnNumber))),
                ("unmet_major_relation_injected", (Action)(() => PlayerViewBoundary.Check(m2, viewer, GameId, TurnNumber))),
                ("hidden_war_initiator_injected", (Action)(() => PlayerViewBoundary.Check(m3, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var meta = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false).Meta;
            Assert(!DiplomaticViewerRules.KnowsMajor(meta, thirdA) && !DiplomaticViewerRules.KnowsMajor(meta, thirdB),
                "Unmet third-party seats must not be marked known.");
        });

    private static PairAuditResult EvaluatePair2(string repoRoot) => EvaluatePairCore(
        2, "fogged_foreign_settlement_garrison_queue",
        "Fogged foreign settlement hidden garrison/queue mutation", repoRoot,
        buildViews: FoggedCity,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var m1 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            var ft = m1.Map.ExploredTerritories.First(t => t.TerritoryIndex == 3);
            ft.SettlementGuid = FoggedForeignCityGuid; ft.SettlementCenterTileIndex = FoggedForeignTile; ft.AdminCenterTileIndex = FoggedForeignTile;
            var m2 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m2.Map.ExploredHexTiles.First(h => h.TileIndex == FoggedForeignTile).DistrictName = "District_CityCenter";
            var m3 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            var fh3 = m3.Map.ExploredHexTiles.First(h => h.TileIndex == FoggedForeignTile);
            fh3.MovementCost = 1f; fh3.BorderDistance = 0;
            var m4 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m4.Map.ExploredHexTiles.First(h => h.TileIndex == FoggedForeignTile).VisibleArmyGuid = HiddenForeignArmyGuid;
            var m5 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m5.Economy.CityCounts = new EmpireCityCountsDto { ViewerEmpireIndex = viewer, Turn = TurnNumber, SandboxFrame = FrameNumber, OccupiedCityCount = 1m };
            m5.Map.VisibleOccupiedCities = new()
            {
                new() { SettlementGuid = FoggedForeignCityGuid, TerritoryIndex = 3, CenterTileIndex = FoggedForeignTile, OriginalEmpireIndex = viewer, ControllerEmpireIndex = knownPeer, IsCaptured = true }
            };
            return new[]
            {
                ("fogged_territory_settlement_id", (Action)(() => PlayerViewBoundary.Check(m1, viewer, GameId, TurnNumber))),
                ("fogged_tile_district_name", (Action)(() => PlayerViewBoundary.Check(m2, viewer, GameId, TurnNumber))),
                ("fogged_tile_movement_and_border", (Action)(() => PlayerViewBoundary.Check(m3, viewer, GameId, TurnNumber))),
                ("fogged_tile_garrison_guid", (Action)(() => PlayerViewBoundary.Check(m4, viewer, GameId, TurnNumber))),
                ("fogged_occupied_city_observation", (Action)(() => PlayerViewBoundary.Check(m5, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: null);

    private static PairAuditResult EvaluatePair3(string repoRoot) => EvaluatePairCore(
        3, "undetected_stealth_foreign_army",
        "Undetected stealth foreign army (IsInvisible) mutation", repoRoot,
        buildViews: StealthContact,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            EmpireCompleteHumanView MakeMutant(Action<ArmyCompleteState> mutate)
            {
                var v = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
                var foreign = new ArmyCompleteState
                {
                    ArmyGuid = HiddenForeignArmyGuid, OwnerEmpireIndex = knownPeer,
                    TileIndex = KnownPeerBorderTile, Column = KnownPeerBorderTile % WorldWidth, Row = KnownPeerBorderTile / WorldWidth,
                    TerritoryIndex = 2, UnitsTotalCount = 1, Units = new() { new() { DefinitionName = "Unit_Era1_Scout" } }
                };
                mutate(foreign);
                v.Military.VisibleForeignArmies.Add(foreign);
                v.Map.ExploredHexTiles.First(h => h.TileIndex == KnownPeerBorderTile).VisibleArmyGuid = HiddenForeignArmyGuid;
                v.Map.ExploredTerritories.First(t => t.TerritoryIndex == 2).VisibleArmyGuids.Add(HiddenForeignArmyGuid);
                return v;
            }
            var m5 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m5.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = HiddenForeignArmyGuid, OwnerEmpireIndex = knownPeer,
                TileIndex = FoggedForeignTile, Column = FoggedForeignTile % WorldWidth, Row = FoggedForeignTile / WorldWidth,
                TerritoryIndex = 3, Units = new() { new() { DefinitionName = "Unit_Era1_Scout" } }
            });
            return new[]
            {
                ("foreign_army_is_invisible_flag", (Action)(() => PlayerViewBoundary.Check(MakeMutant(a => a.IsInvisible = true), viewer, GameId, TurnNumber))),
                ("foreign_army_stealth_value", (Action)(() => PlayerViewBoundary.Check(MakeMutant(a => a.StealthValue = 100f), viewer, GameId, TurnNumber))),
                ("foreign_army_upkeep_and_overtime", (Action)(() => PlayerViewBoundary.Check(MakeMutant(a => { a.Upkeep = 25f; a.ActiveOvertimeAction = "SECRET_STEALTH_RANSACK"; }), viewer, GameId, TurnNumber))),
                ("foreign_unit_guid_leak", (Action)(() => PlayerViewBoundary.Check(MakeMutant(a => a.Units[0].UnitGuid = HiddenForeignUnitGuid), viewer, GameId, TurnNumber))),
                ("foreign_army_under_fog", (Action)(() => PlayerViewBoundary.Check(m5, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: (_, knownPeer, _, _) =>
        {
            var dirty = new ArmyCompleteState
            {
                ArmyGuid = HiddenForeignArmyGuid, OwnerEmpireIndex = knownPeer,
                TileIndex = KnownPeerBorderTile, Column = KnownPeerBorderTile % WorldWidth, Row = KnownPeerBorderTile / WorldWidth,
                TerritoryIndex = 2, IsInvisible = true, StealthValue = 100f, StealthMax = 100f, StealthDetection = 20f,
                Upkeep = 25f, UpkeepExact = 25m, ActiveOvertimeAction = "SECRET_STEALTH_RANSACK",
                GoToDestinationTileIndex = OwnTile, GoToDestinationTurn = TurnNumber + 2,
                Units = new() { new() { UnitGuid = HiddenForeignUnitGuid, DefinitionName = "Unit_Era1_Scout", MovementRatio = 0.5f, MovementRatioExact = 0.5m, Upkeep = 5f, UpkeepExact = 5m } }
            };
            ForeignArmyDesensitizer.Sanitize(dirty);
            Assert(dirty.IsInvisible == null && dirty.StealthValue == null && dirty.StealthMax == null &&
                   dirty.StealthDetection == null && dirty.Upkeep == null && dirty.UpkeepExact == null &&
                   string.IsNullOrEmpty(dirty.ActiveOvertimeAction) && dirty.GoToDestinationTileIndex == null &&
                   dirty.Units[0].UnitGuid == null && dirty.Units[0].MovementRatio == null && dirty.Units[0].Upkeep == null,
                "ForeignArmyDesensitizer failed to strip private stealth/upkeep/plan fields.");
        });

    private static PairAuditResult EvaluatePair4(string repoRoot) => EvaluatePairCore(
        4, "unshared_foreign_tech_civic_resource_stock",
        "Unshared foreign tech/civic/resource stock mutation", repoRoot,
        buildViews: ScienceLedger,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var m1 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m1.Technology.AllTechnologies[0].AnonymousResearchContributors = new ResearchContributorsDto
            { ViewerEmpireIndex = viewer, TechnologyDefinitionName = "Technology_Era1_Calendar", KnownEmpireIndices = new() { thirdA }, HasUnidentifiedContributor = true };
            var m2 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m2.Technology.AllTechnologies[0].OtherEmpireContributingFlag = 1 << thirdB;
            var m3 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m3.Economy.Resources.Add(new() { Name = "Resource_Strategic_Iron", MapResourceName = "Resource01", IsStrategic = true, HaveGodAccess = true });
            var m4 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m4.Economy.Resources.Add(new() { Name = "Resource_Luxury_Silk", MapResourceName = "Resource02", HasAppeared = true, IsDiscovered = true, WorldTotalDepositsCount = 99 });
            return new[]
            {
                ("unmet_research_contributor_index", (Action)(() => PlayerViewBoundary.Check(m1, viewer, GameId, TurnNumber))),
                ("raw_unidentified_contributor_bitmask", (Action)(() => PlayerViewBoundary.Check(m2, viewer, GameId, TurnNumber))),
                ("resource_god_access_flag", (Action)(() => PlayerViewBoundary.Check(m3, viewer, GameId, TurnNumber))),
                ("resource_world_total_without_receipt", (Action)(() => PlayerViewBoundary.Check(m4, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var meta = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false).Meta;
            var pA = ResearchVisibility.Project(meta, viewer, "Technology_Era1_Calendar", 1 << thirdA, out int? maskA);
            var pB = ResearchVisibility.Project(meta, viewer, "Technology_Era1_Calendar", 1 << thirdB, out int? maskB);
            Assert(maskA == null && maskB == null && pA != null && pB != null &&
                   pA.KnownEmpireIndices.Count == 0 && pB.KnownEmpireIndices.Count == 0 &&
                   pA.HasUnidentifiedContributor == true && pB.HasUnidentifiedContributor == true,
                "Anonymous research projection must collapse unmet seats identically.");
        });

    private static PairAuditResult EvaluatePair5(string repoRoot) => EvaluatePairCore(
        5, "spectator_observer_cache_populated_vs_empty",
        "Spectator/observer cache populated vs empty", repoRoot,
        buildViews: ObserverCache,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var m1 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m1.Meta.WorldSeed = 777777;
            var m2 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, false);
            m2.Map.ExploredHexTiles.Add(new() { TileIndex = 99, Column = 99 % WorldWidth, Row = 99 / WorldWidth, TerritoryIndex = 3, VisibilityState = "GodOmniscient" });
            m2.Map.ExploredTileCount = m2.Map.ExploredHexTiles.Count;
            return new[]
            {
                ("world_seed_injected", (Action)(() => PlayerViewBoundary.Check(m1, viewer, GameId, TurnNumber))),
                ("god_omniscient_tile_injected", (Action)(() => PlayerViewBoundary.Check(m2, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: (_, _, _, _) =>
        {
            var catalogNames = TurnToolCatalog.AllSpecs.Keys;
            foreach (string f in new[] { "spectator", "overview", "god_view", "human_view", "audit_views", "get_all_telegrams", "execute_actions" })
                Assert(!catalogNames.Contains(f, StringComparer.OrdinalIgnoreCase), $"Forbidden observer/host tool exposed: {f}");
            string serverSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "HumankindLLMBridge", "BridgeHttpServer.cs"), Encoding.UTF8);
            string spectatorSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "HumankindLLMBridge", "SpectatorController.cs"), Encoding.UTF8);
            Assert(serverSrc.Contains("IsObserverCacheOnly(req)", StringComparison.Ordinal) &&
                   serverSrc.Contains("view.Meta.EmpireIndex != empireIdx", StringComparison.Ordinal),
                "BridgeHttpServer lost explicit observer-cache or seat check.");
            Assert(spectatorSrc.Contains("PresentationVisibilityController", StringComparison.Ordinal) &&
                   !spectatorSrc.Contains("typeof(Sandbox.VisibilityController)", StringComparison.Ordinal),
                "SpectatorController must stay presentation-only.");
        });

    private static PairAuditResult EvaluatePair6(string repoRoot) => EvaluatePairCore(
        6, "third_party_private_surrender_treaty_draft",
        "Third-party private surrender/treaty draft between two non-viewer seats", repoRoot,
        buildViews: PrivateOffers,
        buildLeakyMutants: (viewer, knownPeer, thirdA, thirdB) =>
        {
            var m1 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, true);
            m1.Diplomacy.SurrenderPropositions.Add(new() { OfferReference = new string('a', 64), WinnerEmpireIndex = thirdA, LoserEmpireIndex = thirdB, EmpireToFill = thirdA, Status = "Draft", ReceivesEdits = true, SubmissionIncluded = true, MoneyRetributionIncluded = true });
            var m2 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, true);
            m2.Diplomacy.SurrenderPropositions.Add(new() { PoolAllocationIndex = 7, WinnerEmpireIndex = viewer, LoserEmpireIndex = knownPeer, EmpireToFill = viewer, Status = "Draft", ReceivesEdits = true });
            var m3 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, true);
            m3.Diplomacy.MajorRelations[0].PendingTreatyPropositions.Add(new() { TreatyType = "Alliance", PropositionStatus = "Proposed", Title = "SecretThirdPartyAlliance", InitiatorEmpireIndex = thirdA, SignerEmpireIndex = thirdB, TurnProposed = TurnNumber });
            var m4 = BuildCleanView(viewer, knownPeer, thirdA, thirdB, true);
            m4.IncomingTelegrams.Add(new() { MailboxEmpireIndex = viewer, MailboxLoadId = LoadId, TelegramId = 1, Turn = TurnNumber, SenderEmpireIndex = thirdA, RecipientEmpireIndex = thirdB, IsPublicBroadcast = false, Subject = "Private", Message = "SECRET_SURRENDER_DRAFT" });
            return new[]
            {
                ("third_party_surrender_draft", (Action)(() => PlayerViewBoundary.Check(m1, viewer, GameId, TurnNumber))),
                ("surrender_raw_pool_allocation_index", (Action)(() => PlayerViewBoundary.Check(m2, viewer, GameId, TurnNumber))),
                ("third_party_treaty_proposition", (Action)(() => PlayerViewBoundary.Check(m3, viewer, GameId, TurnNumber))),
                ("third_party_private_telegram", (Action)(() => PlayerViewBoundary.Check(m4, viewer, GameId, TurnNumber)))
            };
        },
        extraAssertions: (viewer, _, thirdA, thirdB) =>
        {
            Assert(!DiplomaticViewerRules.CanReadSurrender(viewer, thirdA, thirdB, thirdA, "Draft") &&
                   !DiplomaticViewerRules.CanReadSurrender(viewer, thirdA, thirdB, thirdB, "Proposed"),
                "Viewer must never read a third-party surrender draft or proposal.");
            Assert(!SurrenderBinding.IsPrivateOffer(new SurrenderPropositionDto { PoolAllocationIndex = 7, OfferReference = new string('b', 64) }),
                "Surrender offer carrying PoolAllocationIndex must be rejected.");
        });

    private static PairAuditResult EvaluatePairCore(
        int id, string key, string title, string repoRoot,
        Func<int, int, int, int, Trial> buildViews,
        Func<int, int, int, int, (string Name, Action Verify)[]> buildLeakyMutants,
        Action<int, int, int, int>? extraAssertions)
    {
        bool viewOk = true, promptOk = true, catalogOk = true, panelsOk = true, validatorOk = true;
        int mutantsTotal = 0, mutantsRejected = 0;
        var failures = new List<string>();
        var seatEvidence = new List<object>();

        foreach (var (viewer, knownPeer, thirdA, thirdB) in SeatRotations)
        {
            var (a, b, control, forbidden) = buildViews(viewer, knownPeer, thirdA, thirdB);
            PlayerViewBoundary.Check(a.View, viewer, GameId, TurnNumber);
            PlayerViewBoundary.Check(b.View, viewer, GameId, TurnNumber);
            PlayerViewBoundary.Check(control.View, viewer, GameId, TurnNumber);
            var rawA = Encode(a.View);
            var rawB = Encode(b.View);
            var rawControl = Encode(control.View);
            bool viewEqual = rawA.SequenceEqual(rawB);
            viewOk &= viewEqual;
            if (!viewEqual) failures.Add($"P{id} E{viewer}: complete projected view differs");
            var hBase = EvaluateSurfaces(a.View, viewer, repoRoot);
            var hCf = EvaluateSurfaces(b.View, viewer, repoRoot);
            var hControl = EvaluateSurfaces(control.View, viewer, repoRoot);
            bool controlChanged = !rawControl.SequenceEqual(rawB) &&
                (hControl.PromptText != hCf.PromptText || hControl.PanelsText != hCf.PanelsText);
            if (!controlChanged) failures.Add($"P{id} E{viewer}: public control missing in view or player text");
            bool pEq = hBase.PromptSha256 == hCf.PromptSha256 && string.Equals(hBase.PromptText, hCf.PromptText, StringComparison.Ordinal);
            bool cEq = hBase.CatalogSha256 == hCf.CatalogSha256 && string.Equals(hBase.CatalogJson, hCf.CatalogJson, StringComparison.Ordinal);
            bool panEq = hBase.PanelsSha256 == hCf.PanelsSha256 && string.Equals(hBase.PanelsText, hCf.PanelsText, StringComparison.Ordinal);
            bool vEq = hBase.ValidatorSha256 == hCf.ValidatorSha256 && string.Equals(hBase.ValidatorText, hCf.ValidatorText, StringComparison.Ordinal);
            promptOk &= pEq; catalogOk &= cEq; panelsOk &= panEq; validatorOk &= vEq;
            if (!pEq) failures.Add($"P{id} E{viewer}: prompt SHA mismatch");
            if (!cEq) failures.Add($"P{id} E{viewer}: catalog SHA mismatch");
            if (!panEq) failures.Add($"P{id} E{viewer}: panels SHA mismatch");
            if (!vEq) failures.Add($"P{id} E{viewer}: validator SHA mismatch");

            foreach (string tok in forbidden)
                if (ContainsToken(hBase, tok) || ContainsToken(hCf, tok))
                    failures.Add($"P{id} E{viewer}: forbidden token leaked ({tok}) on {FindTokenSurface(hBase, hCf, tok)}");

            var rejectedNames = new List<string>();
            foreach (var (mutantName, verify) in buildLeakyMutants(viewer, knownPeer, thirdA, thirdB))
            {
                mutantsTotal++;
                bool rejected = false;
                try { verify(); }
                catch (InvalidDataException) { rejected = true; }
                if (rejected) { mutantsRejected++; rejectedNames.Add(mutantName); }
                else failures.Add($"P{id} E{viewer}: leaky mutant NOT rejected ({mutantName})");
            }
            extraAssertions?.Invoke(viewer, knownPeer, thirdA, thirdB);
            seatEvidence.Add(new
            {
                Viewer = viewer, KnownPeer = knownPeer, ThirdPartyA = thirdA, ThirdPartyB = thirdB,
                Base = Evidence(a, rawA, hBase), Hidden = Evidence(b, rawB, hCf), Visible = Evidence(control, rawControl, hControl),
                ViewByteIdentical = viewEqual, VisibleControlChanged = controlChanged, RejectedMutants = rejectedNames
            });
        }

        return new PairAuditResult(
            id, key, title, SeatRotations.Length, viewOk && promptOk && catalogOk && panelsOk && validatorOk,
            promptOk, catalogOk, panelsOk, validatorOk, mutantsRejected == mutantsTotal && mutantsTotal > 0,
            mutantsRejected, mutantsTotal, failures, seatEvidence);
    }

    private static bool TextHasToken(string text, string tok) =>
        tok.Length == 2 && tok[0] == 'E' && char.IsDigit(tok[1])
            ? Regex.IsMatch(text, $@"(?<![A-Za-z0-9_]){Regex.Escape(tok)}(?![0-9])", RegexOptions.CultureInvariant)
            : text.Contains(tok, StringComparison.Ordinal);

    private static bool ContainsToken(SurfaceHashes h, string tok) =>
        TextHasToken(h.PromptText, tok) || TextHasToken(h.CatalogJson, tok) ||
        TextHasToken(h.PanelsText, tok) || TextHasToken(h.ValidatorText, tok);

    private static string FindTokenSurface(SurfaceHashes a, SurfaceHashes b, string tok) =>
        TextHasToken(a.PromptText, tok) || TextHasToken(b.PromptText, tok) ? "prompt" :
        TextHasToken(a.CatalogJson, tok) || TextHasToken(b.CatalogJson, tok) ? "catalog" :
        TextHasToken(a.PanelsText, tok) || TextHasToken(b.PanelsText, tok) ? "panels" : "validator";

    private static SurfaceHashes EvaluateSurfaces(EmpireCompleteHumanView view, int viewer, string repoRoot)
    {
        var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>(StringComparer.Ordinal));
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette, view);
        TurnToolCatalog.ApplyCompactRenameInput(palette, view);

        string prompt = TurnPromptAssembler.Assemble(
            view, new ManualRepository(Path.Combine(repoRoot, "manuals")),
            matchMaxTurns: 600, excludedTools: palette.ExcludedToolsWithReason).PromptMarkdown;
        string catalogJson = JsonSerializer.Serialize(new
        {
            ActiveTools = palette.ActiveToolNames,
            Excluded = palette.ExcludedToolsWithReason.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
            Tools = palette.OpenAiTools
        });

        var panelsSb = new StringBuilder(8192);
        foreach (string tab in EnginePanelInspector.ViewPanelTabs)
            panelsSb.Append("=== TAB:").Append(tab).Append(" ===\n").Append(EnginePanelInspector.InspectPanel(view, tab, null, runDirectory: null)).Append('\n');
        // The summary tab omits individual contributors. Exercise a real filtered player query too.
        panelsSb.Append("=== RESEARCH DETAIL ===\n").Append(EnginePanelInspector.InspectPanel(
            view, "research", "Technology_Era1_Calendar", runDirectory: null)).Append('\n');
        string panelsText = panelsSb.ToString();

        var valSb = new StringBuilder(2048);
        try { PlayerViewBoundary.Check(view, viewer, GameId, TurnNumber); valSb.Append("BOUNDARY=OK\n"); }
        catch (InvalidDataException ex) { valSb.Append("BOUNDARY=ERR:").Append(ex.Message).Append('\n'); }
        foreach (string toolName in TurnToolCatalog.AllSpecs.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(toolName, view);
            valSb.Append("AVAIL:").Append(toolName).Append('=').Append(avail).Append('|').Append(reason).Append('\n');
        }
        int other = (viewer + 2) % 4;
        var probes = new GameActionCommandDto[]
        {
            new() { ActionId = "p-civ", ActionType = "activate_civic", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["civicName"] = "NonExistentCivic", ["choiceIndex"] = "0" } },
            new() { ActionId = "p-won", ActionType = "claim_wonder", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["wonderName"] = "NonExistentWonder" } },
            new() { ActionId = "p-dip", ActionType = "diplomatic_action", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["otherEmpireIndex"] = other.ToString(), ["action"] = "DeclareFormalWar" } },
            new() { ActionId = "p-sur", ActionType = "configure_surrender_terms", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["otherEmpireIndex"] = other.ToString(), ["op"] = "propose", ["submit"] = "false" } },
            new() { ActionId = "p-msg", ActionType = "send_diplomatic_telegram", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["recipientEmpireIndex"] = other.ToString(), ["subject"] = "Hi", ["message"] = "Probe" } },
            new() { ActionId = "p-buy", ActionType = "buyout_construction", Parameters = new(StringComparer.OrdinalIgnoreCase) { ["settlementGuid"] = OwnCityGuid.ToString(), ["constructionIndex"] = "0", ["currency"] = "Money" } }
        };
        foreach (var cmd in probes)
            valSb.Append("VAL:").Append(cmd.ActionId).Append('=').Append(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view) ?? "OK").Append('\n');
        string validatorText = valSb.ToString();

        return new SurfaceHashes(Sha256Utf8(prompt), Sha256Utf8(catalogJson), Sha256Utf8(panelsText), Sha256Utf8(validatorText), prompt, catalogJson, panelsText, validatorText);
    }

    private static EmpireCompleteHumanView BuildCleanView(int viewer, int knownPeer, int thirdA, int thirdB, bool includeAllMajorContacts)
    {
        var standings = new List<FameStandingDto>
        {
            new() { EmpireIndex = viewer, EmpireName = $"Empire{viewer}", EraIndex = 1, Fame = 120f, FameExact = 120m, Rank = 1, IsAlive = true, IsSelf = true },
            new() { EmpireIndex = knownPeer, EmpireName = $"Empire{knownPeer}", EraIndex = 1, Fame = 100f, FameExact = 100m, Rank = 2, IsAlive = true, IsSelf = false }
        };
        var relations = new List<MajorDiplomaticRelationDto> { MakePeaceRelation(viewer, knownPeer) };
        if (includeAllMajorContacts)
        {
            standings.Add(new() { EmpireIndex = thirdA, EmpireName = $"Empire{thirdA}", EraIndex = 1, Fame = 90f, FameExact = 90m, Rank = 3, IsAlive = true, IsSelf = false });
            standings.Add(new() { EmpireIndex = thirdB, EmpireName = $"Empire{thirdB}", EraIndex = 1, Fame = 80f, FameExact = 80m, Rank = 4, IsAlive = true, IsSelf = false });
            relations.Add(MakePeaceRelation(viewer, thirdA));
            relations.Add(MakePeaceRelation(viewer, thirdB));
        }
        var tiles = new List<HexTileCompleteState>
        {
            new() { TileIndex = OwnTile, Column = OwnTile % WorldWidth, Row = OwnTile / WorldWidth, TerritoryIndex = 1, VisibilityState = "LiveVisible", TerrainType = "Plains" },
            new() { TileIndex = KnownPeerBorderTile, Column = KnownPeerBorderTile % WorldWidth, Row = KnownPeerBorderTile / WorldWidth, TerritoryIndex = 2, VisibilityState = "LiveVisible", TerrainType = "Plains" },
            new() { TileIndex = KnownPeerCityTile, Column = KnownPeerCityTile % WorldWidth, Row = KnownPeerCityTile / WorldWidth, TerritoryIndex = 2, VisibilityState = "LiveVisible", TerrainType = "Plains", DistrictName = "District_CityCenter" },
            new() { TileIndex = FoggedForeignTile, Column = FoggedForeignTile % WorldWidth, Row = FoggedForeignTile / WorldWidth, TerritoryIndex = 3, VisibilityState = "ExploredFogged", TerrainType = "Plains", BorderDistance = -1, CollectibleIndex = -1 }
        };
        return new EmpireCompleteHumanView
        {
            Meta = new()
            {
                BridgeVersion = BridgeVersion, GameId = GameId, LoadId = LoadId, Turn = TurnNumber, SandboxFrame = FrameNumber,
                WorldWidth = WorldWidth, WorldHeight = WorldHeight, WorldWrap = true, WorldSeed = null,
                EmpireIndex = viewer, NumberOfMajorEmpires = 4, EmpireGuid = 200UL + (ulong)viewer, EmpireName = $"Empire{viewer}",
                IsAlive = true, FameLeaderboardEnabled = true, OwnFame = 120f, OwnFameExact = 120m, OwnFameRank = 1,
                KnownFameStandings = standings, EndGame = new(), BlockedEmpireActions = new()
            },
            EraAndCulture = new() { CurrentEraIndex = 1, CurrentEraName = "Ancient", CurrentFactionName = "Civilization_Era1_Babylon", CurrentFactionLocalizedName = "Babylonians", EraStarsEarned = 2, EraStarsRequired = 7 },
            Economy = new() { MoneyStock = 100f, MoneyStockExact = 100m, MoneyNet = 10f, InfluenceStock = 60f, InfluenceStockExact = 60m, InfluenceNet = 8f, ResearchNet = 15f, CityCap = 2, CityCountingTowardCap = 1, Resources = new() },
            Settlements = new()
            {
                new()
                {
                    SettlementGuid = OwnCityGuid, Name = "Capital", Status = "City", IsCapital = true, IsAbleToProduce = true,
                    TileIndex = OwnTile, Column = OwnTile % WorldWidth, Row = OwnTile / WorldWidth, MainTerritoryIndex = 1, AttachedTerritoryIndices = new() { 1 },
                    Population = 3f, PopulationLimit = 8f, GrowthStock = 10f, GrowthLimit = 60f, GrowthNet = 4f, FoodProduced = 16f, PopulationConsumption = 12f,
                    StabilityCurrent = 75f, StabilityTarget = 75f, CurrentPublicOrderState = "Settled", TargetPublicOrderState = "Settled",
                    Yields = new() { Food = 16f, Industry = 14f, Money = 10f, Science = 15f },
                    ConstructionQueue = new(), AvailableConstructions = new(), DepositDevelopmentOptions = new()
                }
            },
            Technology = new()
            {
                ResearchNet = 15f, Queue = new(),
                AllTechnologies = new() { new() { DefinitionName = "Technology_Era1_Calendar", LocalizedName = "Calendar", EraIndex = 1, State = "Available", Cost = 100f, PublicEffects = new() } }
            },
            Map = new()
            {
                TotalWorldTiles = WorldWidth * WorldHeight, HexTilesIncluded = true, RawTileYieldsFilteredInBridge = true,
                ExploredTileCount = tiles.Count, VisibleTileCount = tiles.Count(t => t.VisibilityState == "LiveVisible"),
                ExploredTerritories = new()
                {
                    new() { TerritoryIndex = 1, OwnerEmpireIndex = viewer, SettlementGuid = OwnCityGuid, SettlementName = "Capital", SettlementCenterTileIndex = OwnTile, AdminCenterTileIndex = OwnTile, Claimed = true, IsOwnedByCity = true, SettlementStatus = "City", VisibleArmyGuids = new() { OwnArmyGuid } },
                    new() { TerritoryIndex = 2, OwnerEmpireIndex = knownPeer, SettlementGuid = KnownPeerCityGuid, SettlementName = "Neighbor", SettlementCenterTileIndex = KnownPeerCityTile, AdminCenterTileIndex = KnownPeerCityTile, Claimed = true, IsOwnedByCity = true, SettlementStatus = "City", VisibleArmyGuids = new() },
                    new() { TerritoryIndex = 3, OwnerEmpireIndex = null, SettlementGuid = 0UL, SettlementCenterTileIndex = -1, AdminCenterTileIndex = -1, Claimed = true, VisibleArmyGuids = new() }
                },
                ExploredHexTiles = tiles
            },
            Military = new()
            {
                OwnArmyCount = 1,
                OwnArmies = new() { new() { ArmyGuid = OwnArmyGuid, OwnerEmpireIndex = viewer, TileIndex = OwnTile, Column = OwnTile % WorldWidth, Row = OwnTile / WorldWidth, TerritoryIndex = 1, MovementSpeed = 4f, CombatStrength = 15f, HealthRatio = 1f, UnitsTotalCount = 1, Units = new() { new() { UnitGuid = OwnUnitGuid, DefinitionName = "Unit_Era1_Scout", CombatStrength = 15f, HealthRatio = 1f, MovementRatio = 1f } } } },
                VisibleForeignArmies = new(), OwnSquadrons = new(), VisibleForeignSquadrons = new(), ActiveBattles = new(), ActiveSieges = new()
            },
            Diplomacy = new() { MajorRelations = relations, Grievances = new(), Demands = new(), SurrenderPropositions = new(), PendingGifts = new(), KnownMinorFactions = new() }
        };
    }

    private static MajorDiplomaticRelationDto MakePeaceRelation(int viewer, int peer) => new()
    {
        OtherEmpireIndex = peer, OtherEmpireName = $"Empire{peer}", OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
        ViewerAccess = new() { ViewerEmpireIndex = viewer, PartnerEmpireIndex = peer }, PendingTreatyPropositions = new(), AvailableActions = new()
    };

    private static bool SurfaceEqual(SurfaceHashes a, SurfaceHashes b) =>
        a.PromptSha256 == b.PromptSha256 && a.CatalogSha256 == b.CatalogSha256 &&
        a.PanelsSha256 == b.PanelsSha256 && a.ValidatorSha256 == b.ValidatorSha256 &&
        string.Equals(a.PromptText, b.PromptText, StringComparison.Ordinal) &&
        string.Equals(a.CatalogJson, b.CatalogJson, StringComparison.Ordinal) &&
        string.Equals(a.PanelsText, b.PanelsText, StringComparison.Ordinal) &&
        string.Equals(a.ValidatorText, b.ValidatorText, StringComparison.Ordinal);

    private static void AssertPairClean(PairAuditResult r) =>
        Assert(r.AllByteIdentical && r.AllLeakyMutantsRejected && r.Failures.Count == 0,
            $"Pair {r.Id} ({r.Key}) failed: {string.Join("; ", r.Failures)}");

    private static string Sha256Utf8(string text) =>
        Convert.ToHexString(SHA256.HashData(StrictUtf8NoBom.GetBytes(text))).ToLowerInvariant();

    private static string FindRepoRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            string full = Path.GetFullPath(explicitRoot);
            if (File.Exists(Path.Combine(full, "HumankindLLMArena.sln"))) return full;
            throw new DirectoryNotFoundException($"HumankindLLMArena.sln not found under {full}.");
        }
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
