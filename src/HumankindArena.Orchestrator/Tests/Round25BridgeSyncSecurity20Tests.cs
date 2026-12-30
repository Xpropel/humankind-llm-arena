using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 25 Track 1 (Bridge Sync Dispatch, Thread Safety, FoW/Stealth Security &amp; Narrative Static Descriptors)
/// deterministic offline unit test suite.
/// Covers A-P0-4, A-P0-3, A-P1-2, A-P0-1, A-P0-2, A-P1-1, A-P2-1, A-P2-2, A-P2-3, C-P0-2 (Bridge),
/// and strict C# 7.3 / line-cap / isolation invariants.
/// </summary>
public static class Round25BridgeSyncSecurity20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    private static EmpireCompleteHumanView BuildR25View(
        int seat = 0,
        int turn = 120,
        int frame = 2000,
        int width = 20,
        int height = 10,
        bool wrap = true,
        int numberOfMajorEmpires = 4,
        int ownArmyTile = 21, // col=1, row=1
        float? movementSpeed = 4f)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "r25-game",
                LoadId = "r25-load",
                EmpireIndex = seat,
                EmpireGuid = (ulong)(4000 + seat),
                NumberOfMajorEmpires = numberOfMajorEmpires,
                Turn = turn,
                SandboxFrame = frame,
                IsAlive = true,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = wrap
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6, CurrentEraName = "Contemporary" }
        };
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = false });
        view.Map.HexTilesIncluded = true;
        view.Map.TotalWorldTiles = width * height;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 1,
            OwnerEmpireIndex = seat,
            Claimed = true,
            SettlementGuid = 791UL,
            AdminCenterTileIndex = 20,
            TotalTileCount = 40
        });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 2,
            OwnerEmpireIndex = 1,
            Claimed = true,
            SettlementGuid = 892UL,
            AdminCenterTileIndex = 25,
            TotalTileCount = 40
        });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 3,
            OwnerEmpireIndex = 4, // minor faction (>= NumberOfMajorEmpires)
            Claimed = true,
            SettlementGuid = 993UL,
            AdminCenterTileIndex = 22,
            TotalTileCount = 20
        });

        for (int t = 0; t < width * height; t++)
        {
            int col = t % width;
            int row = t / width;
            int terr = col < 2 ? 1 : (col == 2 && row == 1 ? 3 : 2);
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t,
                Column = col,
                Row = row,
                TerritoryIndex = terr,
                VisibilityState = row < 4 ? "LiveVisible" : "ExploredFogged"
            });
        }

        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 5201UL,
            OwnerEmpireIndex = seat,
            TileIndex = ownArmyTile,
            Column = ownArmyTile % width,
            Row = ownArmyTile / width,
            MovementSpeed = movementSpeed,
            UnitsTotalCount = 1,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 6201UL, DefinitionName = "Unit_Era6_SpecOps", HealthRatio = 1f }
            }
        });

        view.Military.OwnSquadrons.Add(new SquadronCompleteState
        {
            SquadronGuid = 8801UL,
            OwnerEmpireIndex = seat,
            TileIndex = 20,
            Column = 0,
            Row = 1,
            UnitCount = 1,
            OwnRosterVerified = true,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 88011UL, DefinitionName = "Unit_Era6_ICBM", HealthRatio = 1f }
            }
        });

        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 9501UL,
            BattleTileIndex = 23,
            IsFinished = false
        });

        return view;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R25-1 (A-P0-4 + A-P0-3 + A-P1-2): AIController.LateUpdate sync dispatch, off-sync mutator routing & frame-keyed SandboxCostCache", () =>
        {
            string root = FindRepoRoot();
            string lateUpdate = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");
            string syncHook = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            string singleSeat = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.SingleSeat.cs");
            string orderCore = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs");
            string costCache = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SandboxCostCache.cs");

            // A-P0-4: AIController.LateUpdate Harmony Postfix, zero-overhead fast path, non-blocking apiMutex, bounded queue
            Assert(lateUpdate.Contains("[HarmonyPatch(\"Amplitude.Mercury.AI.AIController, Amplitude.Mercury.Firstpass\", \"LateUpdate\")]", StringComparison.Ordinal) &&
                   lateUpdate.Contains("internal static bool HasPendingSyncWork()", StringComparison.Ordinal) &&
                   lateUpdate.Contains("internal static bool TryExecuteOnSandboxSyncThread<T>(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("Monitor.TryEnter(mutex, 0, ref taken)", StringComparison.Ordinal) &&
                   lateUpdate.Contains("IsSandboxReadyForSyncDispatch(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("CaptureAllInsideSafeBoundary(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("ProcessPendingSingleSeatOnSyncThread(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("DrainSyncWorkItemsOnSandboxThread(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("RunLateUpdateCallerHeldSyncWork(", StringComparison.Ordinal) &&
                   lateUpdate.Contains("static void Prefix(object __instance)", StringComparison.Ordinal) &&
                   lateUpdate.Contains("MaxSyncWorkItemsPerTick", StringComparison.Ordinal) &&
                   lateUpdate.Contains("Monitor.IsEntered(mutex)", StringComparison.Ordinal) &&
                   lateUpdate.Contains("IsOnSandboxSyncThread = prevSync;", StringComparison.Ordinal) &&
                   lateUpdate.Contains("Monitor.Exit(mutex);", StringComparison.Ordinal),
                "SnapshotSyncHook.LateUpdate.cs must hook AIController.LateUpdate with zero-overhead fast path, non-blocking apiMutex, readiness guard, bounded drain, and strict finally restoration.");

            Assert(syncHook.Contains("AbortPendingSyncWork();", StringComparison.Ordinal) &&
                   syncHook.Contains("Interlocked.Increment(ref _pendingFullCaptureCount);", StringComparison.Ordinal) &&
                   syncHook.Contains("Interlocked.Decrement(ref _pendingFullCaptureCount);", StringComparison.Ordinal) &&
                   syncHook.Contains("ReadLiveSandboxFrameInternal()", StringComparison.Ordinal) &&
                   syncHook.Contains("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal),
                "SnapshotSyncHook.cs must wire _pendingFullCaptureCount, AbortPendingSyncWork on ClearLocked, ReadLiveSandboxFrameInternal, and sync-work draining.");

            Assert(singleSeat.Contains("Interlocked.Increment(ref _pendingSingleSeatCount);", StringComparison.Ordinal) &&
                   singleSeat.Contains("Interlocked.Add(ref _pendingSingleSeatCount,", StringComparison.Ordinal) &&
                   singleSeat.Contains("bool prevSync = IsOnSandboxSyncThread;", StringComparison.Ordinal) &&
                   singleSeat.Contains("IsOnSandboxSyncThread = prevSync;", StringComparison.Ordinal),
                "SnapshotSyncHook.SingleSeat.cs must maintain _pendingSingleSeatCount and preserve outer IsOnSandboxSyncThread.");

            // A-P0-3: Every P0-3 off-sync mutator routes through TryExecuteOnSandboxSyncThread or gates on IsOnSandboxSyncThread
            string tooltip = ReadCode(root, "src", "HumankindLLMBridge", "SandboxTooltipEvaluators.cs");
            string district = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DistrictPlacementDetails.cs");
            string diagCity = ReadCode(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.CityAndEconomy.cs");
            string legPop = ReadCode(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs");
            string expansion = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementExpansion.cs");
            string sandboxAccess = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");
            string minors = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.Minors.cs");
            string dipExt = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs");
            string dipL1 = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorL1Access.cs");
            string grievPrev = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "GrievancePreviewAccess.cs");
            string grievBatch = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "GrievanceBatchOrders.cs");
            string investor = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "InvestorQuotes.cs");
            string ownBattle = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "OwnBattleEligibility.cs");

            Assert(tooltip.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "SandboxTooltipEvaluators.Read<T> must execute on Sandbox sync thread via TryExecuteOnSandboxSyncThread.");
            Assert(district.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread<int?>(", StringComparison.Ordinal) &&
                   district.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>", StringComparison.Ordinal),
                "DistrictPlacementDetails must route GetDistrictBuildTime and FillExploitationTileIndicesFor via TryExecuteOnSandboxSyncThread.");
            Assert(diagCity.Contains("TryInvokeSyncCityEcon(", StringComparison.Ordinal) &&
                   diagCity.Contains("InvokeSyncCityEcon(MiCanDetachTerritoryFromCityCityEcon", StringComparison.Ordinal) &&
                   diagCity.Contains("InvokeSyncCityEcon(MiCanTerritoryBeAttachedToCityCityEcon", StringComparison.Ordinal) &&
                   diagCity.Contains("InvokeSyncCityEcon(MiCanCityBeMergedIntoCityCityEcon", StringComparison.Ordinal) &&
                   diagCity.Contains("InvokeSyncCityEcon(MiGetForeignTerritoryBuyoutFlagsCityEcon", StringComparison.Ordinal) &&
                   diagCity.Contains("TryInvokeSyncCityEcon(MiDepositComputeInfosCityEcon", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy must route mutating RPN/scratch helpers through TryExecuteOnSandboxSyncThread.");

            int overbuildIdx = legPop.IndexOf("EvaluateHasValidOverbuildTile(", StringComparison.Ordinal);
            Assert(overbuildIdx > 0 &&
                   legPop.Substring(overbuildIdx, 600).Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal),
                "EvaluateHasValidOverbuildTile must gate on IsOnSandboxSyncThreadSafe().");

            Assert(expansion.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   sandboxAccess.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   minors.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   dipExt.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   dipL1.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   grievPrev.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal) &&
                   grievBatch.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   investor.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   ownBattle.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                "All remaining P0-3 off-sync fallback callers must dispatch via TryExecuteOnSandboxSyncThread or gate on IsOnSandboxSyncThread.");

            // A-P1-2: In-loop InvalidateCache() after each successful sim order & (LoadId, Turn, SandboxFrame) SandboxCostCache keying
            int loopStart = orderCore.IndexOf("for (int i = 0; i < request.Commands.Count; i++)", StringComparison.Ordinal);
            int loopEnd = orderCore.IndexOf("if (mustInvalidateCache || (anySimOrderSucceeded", loopStart, StringComparison.Ordinal);
            Assert(loopStart > 0 && loopEnd > loopStart, "OrderExecutorCore batch loop bounds not found.");
            string loopBody = orderCore.Substring(loopStart, loopEnd - loopStart);
            Assert(loopBody.Contains("if (res.Succeeded && isSimOrder)", StringComparison.Ordinal) &&
                   loopBody.Contains("SnapshotSyncHook.InvalidateCache();", StringComparison.Ordinal),
                "A-P1-2: OrderExecutorCore must call SnapshotSyncHook.InvalidateCache() immediately after EACH successful simulation order inside the loop.");

            Assert(costCache.Contains("_scopeSandboxFrame", StringComparison.Ordinal) &&
                   costCache.Contains("SnapshotSyncHook.ReadLiveSandboxFrameInternal()", StringComparison.Ordinal) &&
                   costCache.Contains("MatchesScopeLocked(string loadId, int turn, int sandboxFrame)", StringComparison.Ordinal) &&
                   costCache.Contains("EnsureScopeLocked(string loadId, int turn, int sandboxFrame)", StringComparison.Ordinal),
                "A-P1-2: SandboxCostCache must key validity on (LoadId, Turn, SandboxFrame).");
        });

        run("R25-2 (A-P0-1): FormationMenu proximity FoW/stealth guard for TrackArmy/DisorganizeArmy and district infiltrations", () =>
        {
            // (a) Own army at (col=1, row=1) tile 21, MovementSpeed=4 => reach = ceil(4)+1 = 5.
            // Cylindrical world wrap width=20: tile 37 = (col=17, row=1) => wrapped distance = 4 <= 5 (in reach!).
            var viewWrap = BuildR25View(width: 20, height: 10, wrap: true, ownArmyTile: 21, movementSpeed: 4f);
            var selWrap = FormationRoster.Select(viewWrap, false, 5201UL);
            Assert(selWrap != null, "Own army selection must succeed.");

            // Distant foreign major army at (col=10, row=1) tile 30 => distance 9 > reach 5 -> MUST WITHHOLD!
            viewWrap.Map.ExploredHexTiles.First(h => h.TileIndex == 30).VisibleArmyGuid = 9101UL;
            viewWrap.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9101UL, OwnerEmpireIndex = 1, TileIndex = 30, Column = 10, Row = 1, IsInvisible = false
            });
            Assert(FormationMenuChecks.HasVisibleForeignArmy(viewWrap),
                "Map-wide HasVisibleForeignArmy is true for distant army.");
            Assert(!FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewWrap, selWrap),
                "A-P0-1: Distant foreign army at distance 9 (> reach 5) must NOT unlock TrackArmy/DisorganizeArmy.");

            foreach (string btn in new[] { "TrackArmy", "DisorganizeArmy" })
            {
                var leak = new FormationMenu
                {
                    Selection = selWrap, Frame = 2000,
                    Buttons = new List<FormationButton>
                    {
                        new() { Name = btn, Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                    }
                };
                Assert(!leak.InView(viewWrap), $"A-P0-1: {btn} Ready=true MUST fail InView when only foreign army is out of reach.");
                leak.Buttons[0].Ready = null;
                leak.Buttons[0].FailureFlags = null;
                Assert(leak.InView(viewWrap), $"A-P0-1: Withheld {btn} MUST pass InView when no foreign army is in reach.");
            }

            // (b) Invisible army at distance 1 -> MUST FAIL CLOSED!
            viewWrap.Map.ExploredHexTiles.First(h => h.TileIndex == 22).VisibleArmyGuid = 9102UL;
            viewWrap.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9102UL, OwnerEmpireIndex = 1, TileIndex = 22, Column = 2, Row = 1, IsInvisible = true
            });
            Assert(!FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewWrap, selWrap),
                "A-P0-1: Invisible foreign army at distance 1 must NEVER unlock TrackArmy/DisorganizeArmy.");

            // (c) Minor faction army (OwnerEmpireIndex=4 >= NumberOfMajorEmpires=4) at distance 1 -> MUST FAIL CLOSED!
            viewWrap.Military.VisibleForeignArmies.Clear();
            viewWrap.Map.ExploredHexTiles.First(h => h.TileIndex == 22).VisibleArmyGuid = 9103UL;
            viewWrap.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9103UL, OwnerEmpireIndex = 4, TileIndex = 22, Column = 2, Row = 1, IsInvisible = false
            });
            Assert(!FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewWrap, selWrap),
                "A-P0-1: Minor faction army at distance 1 must NEVER unlock TrackArmy/DisorganizeArmy.");

            // (d) Cylindrical wrap in-reach foreign major army at (col=17, row=1) tile 37 => distance 4 <= 5 -> PASSES!
            viewWrap.Map.ExploredHexTiles.First(h => h.TileIndex == 37).VisibleArmyGuid = 9104UL;
            viewWrap.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9104UL, OwnerEmpireIndex = 1, TileIndex = 37, Column = 17, Row = 1, IsInvisible = false
            });
            Assert(FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewWrap, selWrap),
                "A-P0-1: Cylindrical-wrapped live-visible non-invisible foreign major army at distance 4 (<= reach 5) MUST unlock.");

            var wrappedOk = new FormationMenu
            {
                Selection = selWrap, Frame = 2000,
                Buttons = new List<FormationButton>
                {
                    new() { Name = "TrackArmy", Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                }
            };
            Assert(wrappedOk.InView(viewWrap), "In-reach wrapped foreign major army must allow TrackArmy in InView.");

            // (e) Unknown world dimensions or invalid/unknown movement speed -> fail closed
            var viewNoDims = BuildR25View(width: 20, height: 10, wrap: true, ownArmyTile: 21, movementSpeed: -1f);
            viewNoDims.Map.ExploredHexTiles.First(h => h.TileIndex == 22).VisibleArmyGuid = 9105UL;
            viewNoDims.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9105UL, OwnerEmpireIndex = 1, TileIndex = 22, Column = 2, Row = 1, IsInvisible = false
            });
            var selBadSpeed = FormationRoster.Select(viewNoDims, false, 5201UL);
            Assert(selBadSpeed != null && !FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewNoDims, selBadSpeed),
                "A-P0-1: Negative movementSpeed must fail closed even for adjacent visible foreign army.");

            var viewNullSpeedFar = BuildR25View(width: 20, height: 10, wrap: true, ownArmyTile: 21, movementSpeed: null);
            viewNullSpeedFar.Map.ExploredHexTiles.First(h => h.TileIndex == 23).VisibleArmyGuid = 9106UL;
            viewNullSpeedFar.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9106UL, OwnerEmpireIndex = 1, TileIndex = 23, Column = 3, Row = 1, IsInvisible = false
            });
            var selNullSpeed = FormationRoster.Select(viewNullSpeedFar, false, 5201UL);
            Assert(selNullSpeed != null && !FormationMenuChecks.HasVisibleForeignMajorArmyInReach(viewNullSpeedFar, selNullSpeed),
                "A-P0-1: Unknown MovementSpeed=null must fail closed for non-adjacent targets (distance 2).");

            // (f) District infiltrations: WatchCity, ManipulateCity, ExploitDistrict, DisruptDistrict
            var distView = BuildR25View(width: 20, height: 10, wrap: true, ownArmyTile: 21, movementSpeed: 3f); // reach = 4
            var distSel = FormationRoster.Select(distView, false, 5201UL);
            Assert(distSel != null, "District infiltration selection must succeed.");

            // Own district (terr 1, tile 20), minor district (terr 3, tile 22), fogged foreign district (row 4, tile 81), and distant foreign district (col 10, tile 30) -> ALL must fail!
            distView.Map.ExploredHexTiles.First(h => h.TileIndex == 20).DistrictName = "District_Own";
            distView.Map.ExploredHexTiles.First(h => h.TileIndex == 22).DistrictName = "District_Minor";
            distView.Map.ExploredHexTiles.First(h => h.TileIndex == 81).DistrictName = "District_FoggedForeign";
            distView.Map.ExploredHexTiles.First(h => h.TileIndex == 30).DistrictName = "District_DistantForeign";
            Assert(!FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(distView, distSel),
                "A-P0-1: Own, minor, fogged, or out-of-reach foreign districts must NOT unlock district infiltrations.");

            foreach (string dBtn in new[] { "WatchCity", "ManipulateCity", "ExploitDistrict", "DisruptDistrict" })
            {
                var dLeak = new FormationMenu
                {
                    Selection = distSel, Frame = 2000,
                    Buttons = new List<FormationButton>
                    {
                        new() { Name = dBtn, Ready = false, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                    }
                };
                Assert(!dLeak.InView(distView), $"A-P0-1: Non-withheld {dBtn} MUST fail InView when no live-visible foreign major district is in reach.");
                dLeak.Buttons[0].Ready = null;
                dLeak.Buttons[0].FailureFlags = null;
                Assert(dLeak.InView(distView), $"A-P0-1: Withheld {dBtn} MUST pass InView.");
            }

            // Now add live-visible foreign major district at (col=5, row=1) tile 25 => distance 4 <= reach 4 -> PASSES!
            distView.Map.ExploredHexTiles.First(h => h.TileIndex == 25).DistrictName = "Extension_Base_Food";
            Assert(FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(distView, distSel),
                "A-P0-1: Live-visible foreign major district at distance 4 (<= reach 4) MUST unlock district infiltrations.");
            var dOk = new FormationMenu
            {
                Selection = distSel, Frame = 2000,
                Buttons = new List<FormationButton>
                {
                    new() { Name = "WatchCity", Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() },
                    new() { Name = "DisruptDistrict", Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                }
            };
            Assert(dOk.InView(distView), "In-reach live-visible foreign major district must allow WatchCity/DisruptDistrict in InView.");

            // Bridge source check on FormationMenus.cs
            string menusCode = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "FormationMenus.cs");
            Assert(menusCode.Contains("FormationMenuChecks.HasVisibleForeignMajorArmyInReach(before, q)", StringComparison.Ordinal) &&
                   menusCode.Contains("FormationMenuChecks.HasVisibleForeignMajorArmyInReach(current, q)", StringComparison.Ordinal) &&
                   menusCode.Contains("FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(before, q)", StringComparison.Ordinal) &&
                   menusCode.Contains("FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(current, q)", StringComparison.Ordinal) &&
                   menusCode.Contains("ArmyActionType.WatchCity", StringComparison.Ordinal) &&
                   menusCode.Contains("ArmyActionType.ManipulateCity", StringComparison.Ordinal) &&
                   menusCode.Contains("ArmyActionType.ExploitDistrict", StringComparison.Ordinal) &&
                   menusCode.Contains("ArmyActionType.DisruptDistrict", StringComparison.Ordinal),
                "FormationMenus.cs must enforce proximity checks on before & current for both army and district infiltration buttons.");
        });

        run("R25-3 (A-P0-2): route-preview & army-cursor LiveVisible Area scoping, 0-step Fail oracle closure & detour cross-check", () =>
        {
            string root = FindRepoRoot();
            string routeCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrdersRoutePreview.cs");
            string cursorCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ArmyCursor.cs");

            // Route preview LiveVisible CustomWorldArea + 0-step Fail oracle closure
            Assert(routeCode.Contains("BuildLiveVisibleWorldArea(", StringComparison.Ordinal) &&
                   routeCode.Contains("new CustomWorldArea()", StringComparison.Ordinal) &&
                   routeCode.Contains("q.Area = visibleScope;", StringComparison.Ordinal) &&
                   routeCode.Contains("restrictToLiveVisibleArea:true", StringComparison.Ordinal) &&
                   routeCode.Contains("sourceTile != targetTile && q.AStarResults.StepCount == 0", StringComparison.Ordinal) &&
                   routeCode.Contains("MatchesLiveVisibleCursorPath(", StringComparison.Ordinal),
                "MilitaryAndCombatOrdersRoutePreview.cs must scope preview queries to LiveVisible CustomWorldArea, reject 0-step Fail when source != target, and host MatchesLiveVisibleCursorPath.");

            // ArmyCursor 0-step Fail rejection, non-Success fail-closed, multi-step detour cross-check, and ZERO duplicate RequestPathfindAsync
            Assert(cursorCode.Contains("sourceTile != targetTile && result.StepCount == 0", StringComparison.Ordinal) &&
                   cursorCode.Contains("q.PathToTarget.ResultStatus != PathResultStatus.Success", StringComparison.Ordinal) &&
                   cursorCode.Contains("q.PathToTarget.StepCount > 1 && !MatchesLiveVisibleCursorPath(viewer, selection, q)", StringComparison.Ordinal) &&
                   !cursorCode.Contains("new RequestPathfindAsync", StringComparison.Ordinal),
                "ArmyCursor.cs must close 0-step Fail and multi-step detour oracles while creating ZERO duplicate RequestPathfindAsync constructors.");
        });

        run("R25-4 (A-P1-1): CombatAndAirPreviews.Nuclear third-party strike oracle closure via 2-arg GetNuclearFailureFlags(Squadron, District)", () =>
        {
            string nukeCode = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Nuclear.cs");

            Assert(!nukeCode.Contains("parsedTargetFlags &= ~SquadronActionFailureFlags.CannotNuclearStrikeSameTarget;", StringComparison.Ordinal),
                "A-P1-1: Nuclear preview must NOT blindly strip CannotNuclearStrikeSameTarget into canStrikeTarget=true.");
            Assert(nukeCode.Contains("Amplitude.Mercury.Simulation.World+Maps", StringComparison.Ordinal) &&
                   nukeCode.Contains("\"DistrictMap\"", StringComparison.Ordinal) &&
                   nukeCode.Contains("new[] { SimSquadronTypeNuke, SimDistrictTypeNuke }", StringComparison.Ordinal) &&
                   nukeCode.Contains("TryEvaluateNuclearDistrictFlags(simSq, tile, out parsedTargetFlags)", StringComparison.Ordinal) &&
                   nukeCode.Contains("failureStatus = \"Unavailable\";", StringComparison.Ordinal),
                "A-P1-1: Nuclear preview must resolve District via World+Maps.DistrictMap + SimulationEntityRepository and invoke 2-arg GetNuclearFailureFlags(Squadron, District) with fail-closed Unavailable.");

            // PlayerScope verification: unexplained CannotNuclearStrikeSameTarget is rejected, genuine 2-arg flags pass
            var view = BuildR25View();
            var req = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.NuclearReadinessKind, Viewer = 0, Turn = 120,
                GameId = "r25-game", LoadId = "r25-load", SquadronGuid = 8801UL, TileIndex = 25
            };
            var resp = new NativeCombatQueryResponse
            {
                Selection = req, Succeeded = true, SandboxFrame = 2000, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 25, TargetColumn = 5, TargetRow = 1,
                    TargetExists = true, TargetFailureFlags = "CannotNuclearStrikeSameTarget", CanStrikeTarget = false
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, resp),
                "Unexplained CannotNuclearStrikeSameTarget must be rejected by CombatPreviewChecks.");

            resp.NuclearReadiness.TargetFailureFlags = "DiplomaticAbilityCannotAttackAlly";
            resp.NuclearReadiness.CanStrikeTarget = false;
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, resp),
                "2-arg fallback DiplomaticAbilityCannotAttackAlly must pass CombatPreviewChecks.");
        });

        run("R25-5 (A-P2-1 / A-P2-2 / A-P2-3): BattleArea explored count, AntiAir stealth fail-closed & join_battle OccupiedPosition fail-closed", () =>
        {
            string root = FindRepoRoot();
            string battleArea = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "BattlePreviewOrders.BattleArea.cs");
            string antiAir = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.AntiAir.cs");
            string combat = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs");

            // A-P2-1: BattleAreaTileCount never leaks unexplored tile total
            Assert(!battleArea.Contains("response.BattleAreaTileCount = uniqueArenaTiles.Count;", StringComparison.Ordinal) &&
                   battleArea.Contains("response.BattleAreaTileCount = exploredCount == uniqueArenaTiles.Count ? exploredCount : (int?)null;", StringComparison.Ordinal),
                "A-P2-1: BattlePreviewOrders.BattleArea.cs must omit BattleAreaTileCount (null) whenever unexplored tiles exist.");

            // A-P2-2 (superseded & strengthened by R30 P1-3 zero-oracle visible-only foreign AA evaluation)
            Assert(antiAir.Contains("InspectForeignAntiAirPreview", StringComparison.Ordinal) &&
                   antiAir.Contains("IsCollectionInvisible", StringComparison.Ordinal) &&
                   antiAir.Contains("IsLocked", StringComparison.Ordinal),
                "A-P2-2/R30 P1-3: CombatAndAirPreviews.AntiAir.cs must evaluate visible-only foreign AA using StealthAncillary.IsCollectionInvisible and unlocked armies.");

            // A-P2-3: join_battle unexplained OccupiedPosition fails closed (never flips to CanJoin=true)
            int jbStart = combat.IndexOf("private static NativeCombatQueryResponse InspectJoinBattlePreview(", StringComparison.Ordinal);
            int jbEnd = combat.IndexOf("private static NativeCombatQueryResponse InspectSquadronPatrolPreview(", jbStart, StringComparison.Ordinal);
            Assert(jbStart > 0 && jbEnd > jbStart, "InspectJoinBattlePreview bounds not found.");
            string jbBody = combat.Substring(jbStart, jbEnd - jbStart);
            Assert(!jbBody.Contains("publicFlags &= ~BattleReinforcementFailureFlags.OccupiedPosition;", StringComparison.Ordinal) &&
                   jbBody.Contains("flagsDesc = null;", StringComparison.Ordinal) &&
                   jbBody.Contains("canJoin = null;", StringComparison.Ordinal),
                "A-P2-3: InspectJoinBattlePreview must fail closed (FailureFlags=null, CanJoin=null) instead of stripping OccupiedPosition into CanJoin=true.");

            // Behavioral PlayerScope verification on JoinBattle fail-closed response
            var view = BuildR25View();
            var jbReq = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.JoinBattleKind, Viewer = 0, Turn = 120,
                GameId = "r25-game", LoadId = "r25-load", BattleGuid = 9501UL, ArmyGuid = 5201UL, TileIndex = 25
            };
            var jbResp = new NativeCombatQueryResponse
            {
                Selection = jbReq, Succeeded = true, SandboxFrame = 2000, RequestStatus = "Completed",
                JoinBattle = new JoinBattlePreviewDto
                {
                    BattleGuid = 9501UL, ArmyGuid = 5201UL, TargetTileIndex = 25,
                    FailureFlags = null, CanJoin = null
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, jbReq, jbResp),
                "A-P2-3: Fail-closed join_battle (FailureFlags=null, CanJoin=null) must pass CombatPreviewChecks.");
            jbResp.JoinBattle.CanJoin = true;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, jbReq, jbResp),
                "A-P2-3: FailureFlags=null with CanJoin=true must be rejected by CombatPreviewChecks.");
        });

        run("R25-6 (C-P0-2 Bridge): Narrative unresolved {0} suppression & static StatusDefinition/Descriptor/FactionTrait EffectLines extraction", () =>
        {
            string root = FindRepoRoot();
            string society = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs");
            string statusRead = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "NarrativeStatusReading.cs");
            string formatter = ReadCode(root, "src", "HumankindLLMBridge", "NativeDescriptorEffectFormatter.cs");

            // Unresolved {0} suppression in SocietyWondersEventsExtractor
            Assert(society.Contains("UnresolvedNarrativePlaceholderRegex", StringComparison.Ordinal) &&
                   society.Contains(@"\{\d+\}", StringComparison.Ordinal) &&
                   society.Contains("!UnresolvedNarrativePlaceholderRegex.IsMatch(loc)", StringComparison.Ordinal) &&
                   society.Contains("NativeDescriptorEffectFormatter.PopulateNarrativeDescriptorEffects(", StringComparison.Ordinal) &&
                   society.Contains("NativeDescriptorEffectFormatter.PopulateNarrativeFactionTraitEffects(", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.cs must suppress unresolved {0} descriptions and populate EffectLines for ApplyDescriptor and AddEmpirePermanentFactionTrait.");

            // NarrativeStatusReading static descriptor population
            Assert(statusRead.Contains("NativeDescriptorEffectFormatter.PopulateNarrativeStatusEffects(row, status);", StringComparison.Ordinal),
                "NarrativeStatusReading.Bind must populate row.EffectLines from StatusDefinition static descriptors.");

            // NativeDescriptorEffectFormatter static helpers & placeholder/bookkeeping hygiene (zero EffectMapper)
            Assert(formatter.Contains("PopulateNarrativeStatusEffects(NarrativeEffectDto row, StatusDefinition statusDef)", StringComparison.Ordinal) &&
                   formatter.Contains("PopulateNarrativeDescriptorEffects(NarrativeEffectDto row, StaticString descriptorKey)", StringComparison.Ordinal) &&
                   formatter.Contains("PopulateNarrativeFactionTraitEffects(", StringComparison.Ordinal) &&
                   formatter.Contains("ContainsUnresolvedPlaceholder(", StringComparison.Ordinal) &&
                   formatter.Contains("IsFilteredEngineBookkeepingFallbackLine(line)", StringComparison.Ordinal),
                "NativeDescriptorEffectFormatter.cs must provide static Narrative Status/Descriptor/FactionTrait EffectLines helpers with bookkeeping & placeholder hygiene.");

            // Regex behavior & NarrativeEffectDto.EffectLines contract sanity
            var rx = new Regex(@"\{\d+\}");
            Assert(rx.IsMatch("{0} on {0} for {0} [Turn]"), "Regex must catch {0} placeholders.");
            Assert(rx.IsMatch("Grants {1} Food per turn"), "Regex must catch {1} placeholders.");
            Assert(!rx.IsMatch("+2 Stability on City for 10 Turns"), "Regex must preserve clean localized descriptions.");
            var effectDto = new NarrativeEffectDto { Kind = "SimulationEventEffect_ApplyStatus" };
            Assert(effectDto.EffectLines != null && effectDto.EffectLines.Count == 0,
                "NarrativeEffectDto.EffectLines must default to an empty non-null list.");
        });

        run("R25-7 (Hygiene): Strict C# 7.3, line caps, zero LocalEmpire / EffectMapper / sk- secrets & PlayerScope isolation across all R25 files", () =>
        {
            string root = FindRepoRoot();
            var checkedFiles = new (string Rel, int Cap, bool StrictCs73NewFile, bool PlayerScopePure)[]
            {
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 960, false, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960, true, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 980, false, false),
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs", 980, false, false),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", 980, false, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 980, false, false),
                ("src/HumankindLLMBridge/SandboxAccess.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/GrievancePreviewAccess.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/GrievanceBatchOrders.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs", 980, true, false),
                ("src/PlayerScope/BridgeGuard/FormationMenu.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/FormationMenus.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/ArmyCursor.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.BattleArea.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.AntiAir.cs", 980, false, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs", 980, false, false),
                ("src/HumankindLLMBridge/Extractors/NarrativeStatusReading.cs", 980, false, false),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 980, false, false)
            };

            string testSelfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round25BridgeSyncSecurity20Tests.cs");
            Assert(File.Exists(testSelfPath), "R25 test file missing.");
            string testSelfRaw = File.ReadAllText(testSelfPath);
            int testSelfLines = testSelfRaw.Split('\n').Length;
            Assert(testSelfLines <= 980, $"Round25BridgeSyncSecurity20Tests.cs has {testSelfLines} lines (cap 980).");
            Assert(!Regex.IsMatch(testSelfRaw, @"sk-[A-Za-z0-9]{10,}"), "Round25BridgeSyncSecurity20Tests.cs must not contain synthetic sk- secrets.");

            foreach (var (rel, cap, isNew, isPlayerScope) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R25 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");

                if (isNew)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"New bridge file {rel} must obey strict C# 7.3 syntax.");
                }

                if (isPlayerScope)
                {
                    Assert(!code.Contains("Amplitude.", StringComparison.Ordinal) &&
                           !code.Contains("HarmonyLib", StringComparison.Ordinal) &&
                           !code.Contains("UnityEngine", StringComparison.Ordinal),
                        $"PlayerScope file {rel} must maintain pure Contracts-only isolation.");
                }
            }
        });
    }
}
