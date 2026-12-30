using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    [Flags]
    private enum Cycle1SensitiveTestFlags : ulong
    {
        None = 0,
        SafeBit = 1UL << 0,
        TargetIsADecoy = 1UL << 1,
        CannotBombardAnAmbush = 1UL << 2,
        InvisibleArmy = 1UL << 3,
        HiddenArmy = 1UL << 4,
        IsDecoy = 1UL << 5,
        IsAmbush = 1UL << 6,
        CannotJoinAmbushBattle = 1UL << 7,
        InvisibleForBattle = 1UL << 8,
        InvisibleForWorld = 1UL << 9
    }

    internal static void RunCycle1PureForwardingTests(Action<string, Action> Run)
    {
        Run("Cycle1A-1: White-Peace saved war score preview pairs viewer with own embassy and peer with other embassy", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            Assert(src.Contains("var localPreview=Read(viewer,own);", StringComparison.Ordinal) &&
                   src.Contains("var otherPreview=Read(peer,other);", StringComparison.Ordinal),
                "ReadActionPreview must pair viewer with own embassy and peer with other embassy regardless of Left/Right order.");
            Assert(!src.Contains("Read(left,own)", StringComparison.Ordinal) &&
                   !src.Contains("Read(right,other)", StringComparison.Ordinal),
                "Swapped Left/Right war-score preview pairing must not remain.");
        });

        Run("Cycle1A-2: ArtilleryParticipant includes defending own armies, own settlements/districts, and owned territory centers", () =>
        {
            string src = V065Code("src/HumankindLLMBridge/Orders/PlayerReportOrders.cs");
            Assert(src.Contains("me?.Armies", StringComparison.Ordinal) &&
                   src.Contains("a.TileIndex == targetTile", StringComparison.Ordinal) &&
                   src.Contains("me?.Settlements", StringComparison.Ordinal) &&
                   src.Contains("worldSnap.TerritoryInfo", StringComparison.Ordinal) &&
                   src.Contains("terrInfo.EmpireIndex == seat && terrInfo.SettlementGUID != 0UL", StringComparison.Ordinal) &&
                   src.Contains("dRow.PoolAllocationIndex == slot", StringComparison.Ordinal),
                "ArtilleryParticipant must detect defending non-battle armies and owned districts/settlement centers at targetTile.");
        });

        Run("Cycle1A-3: All 13+ pool scans require PoolAllocationIndex == slot, ArmyReadiness fails closed, and TargetNotVisible uses typed enum bits", () =>
        {
            string helpers = V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.V064Helpers.cs");
            Assert(helpers.Contains("sq.PoolAllocationIndex == i", StringComparison.Ordinal) &&
                   helpers.Contains("ai.PoolAllocationIndex == i", StringComparison.Ordinal),
                "OrderExecutorCore.V064Helpers must require PoolAllocationIndex == i for SquadronInfo and ArmyInfo.");

            string readiness = V065Code("src/HumankindLLMBridge/Orders/ArmyReadiness.cs");
            Assert(readiness.Contains("if (EnabledMethod == null) return false;", StringComparison.Ordinal) &&
                   !readiness.Contains("if (EnabledMethod == null) return true;", StringComparison.Ordinal) &&
                   readiness.Contains("row.PoolAllocationIndex==i", StringComparison.Ordinal),
                "ArmyReadiness must fail closed when EnabledMethod is null and require row.PoolAllocationIndex == i.");

            string mapLive = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");
            Assert(V067CountOccurrences(mapLive, "col.PoolAllocationIndex != i") >= 3 &&
                   mapLive.Contains("armyInfo.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   mapLive.Contains("merc.PoolAllocationIndex != i", StringComparison.Ordinal),
                "MapAndSettlementLiveDataHelpers must enforce PoolAllocationIndex == i on all 5 pool loops.");

            string stateCore = V065Code("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");
            Assert(V067CountOccurrences(stateCore, "col.PoolAllocationIndex != c") >= 2,
                "StateExtractorCore GodView collectible loops must enforce PoolAllocationIndex == c.");

            string dipExt = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            Assert(dipExt.Contains("g.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   dipExt.Contains("FillCurrentGift(view, relDto, simRelation)", StringComparison.Ordinal) &&
                   !dipExt.Contains("AISnapshots.Gifts", StringComparison.Ordinal) &&
                   V065Code("src/HumankindLLMBridge/Extractors/GiftCandidates.cs").Contains("GiftBinding.PublishedSlot(viewer,peer,slot,gift.PoolAllocationIndex", StringComparison.Ordinal) &&
                   dipExt.Contains("ArmyActionFailureFlags_Part1.TargetNotVisible", StringComparison.Ordinal) &&
                   !dipExt.Contains("IndexOf(TargetNotVisible", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor must require PoolAllocationIndex == i and check TargetNotVisible via typed enum bits.");

            string socExt = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            Assert(socExt.Contains("osm.PoolAllocationIndex!=i", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor osmosis loop must require osm.PoolAllocationIndex == i.");

            string wondersExt = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs");
            Assert(wondersExt.Contains("ewc.PoolAllocationIndex != i", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.WondersProjects EWC loop must require ewc.PoolAllocationIndex == i.");

            string wondersL1 = V065Code("src/HumankindLLMBridge/SandboxWondersL1Access.cs");
            Assert(wondersL1.Contains("view.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   wondersL1.Contains("ewc.PoolAllocationIndex != i", StringComparison.Ordinal),
                "SandboxWondersL1Access must require PoolAllocationIndex == i on both EWC loops.");

            string deposit = V065Code("src/HumankindLLMBridge/Extractors/ObservedDepositState.cs");
            Assert(deposit.Contains("entries[slot].PoolAllocationIndex == slot", StringComparison.Ordinal),
                "ObservedDepositState must require PoolAllocationIndex == slot.");
        });

        Run("Cycle1A-4: FormationMenu allows visible non-participant/multi-hex battles & empty-district settlement targets, keeps coordinate-only targets, and deduplicates sensitive flags", () =>
        {
            // (a) Non-participant visible battle and multi-hex battle tiles.
            var view = FieldView(seat: 1);
            var thirdPartyBattle = new BattleCompleteState
            {
                BattleGuid = 9901,
                IsFinished = false,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                BattleTileIndex = 0,
                ViewerTurn = null,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { EmpireIndex = 2, TileIndex = 1, IsVisibleToViewer = true },
                    new() { EmpireIndex = 3, TileIndex = 2, IsVisibleToViewer = false }
                }
            };
            view.Military.ActiveBattles.Add(thirdPartyBattle);

            Assert(FormationMenuChecks.Visible(view, new FormationTarget { Tile = 0, Entity = 9901 }),
                "Visible non-participant battle center tile must be accepted.");
            Assert(FormationMenuChecks.Visible(view, new FormationTarget { Tile = 1, Entity = 9901 }),
                "Multi-hex battle tile with visible battle unit must be accepted.");
            Assert(!FormationMenuChecks.Visible(view, new FormationTarget { Tile = 2, Entity = 9901 }),
                "Battle tile with only non-visible battle unit and outside arena must be rejected.");

            thirdPartyBattle.ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 1,
                VisibleArenaTiles = new List<int> { 0, 1, 2 }
            };
            Assert(FormationMenuChecks.Visible(view, new FormationTarget { Tile = 2, Entity = 9901 }),
                "Multi-hex battle tile in VisibleArenaTiles must be accepted.");

            thirdPartyBattle.IsFinished = true;
            Assert(!FormationMenuChecks.Visible(view, new FormationTarget { Tile = 0, Entity = 9901 }),
                "Finished battle must still be rejected.");

            // (b) Settlement/nuke target on visible explored territory even when DistrictName is empty.
            var hex = view.Map.ExploredHexTiles[1];
            hex.DistrictName = string.Empty;
            hex.TerritoryIndex = 7;
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 7,
                SettlementGuid = 4455
            });
            Assert(FormationMenuChecks.Visible(view, new FormationTarget { Tile = 1, Entity = 4455 }),
                "Visible explored territory settlement target must not require non-empty DistrictName.");
            Assert(!FormationMenuChecks.Visible(view, new FormationTarget { Tile = 1, Entity = 0 }),
                "Zero settlement entity ID must still be rejected.");

            // (c) Coordinate-only targets without FailureFlags remain valid in FormationMenuChecks and FormationMenus.cs.
            var coordTarget = new FormationTarget { Tile = 1, Entity = null, FailureFlags = null };
            Assert(FormationMenuChecks.Visible(view, coordTarget),
                "Coordinate-only target on visible hex must pass Visible.");
            var btn = new FormationButton { Name = "NuclearStrike", Targets = new List<FormationTarget> { coordTarget } };
            Assert(btn.Safe(air: true), "Coordinate-only target with null FailureFlags must pass FormationButtonChecks.Safe.");

            string menusSrc = V065Code("src/HumankindLLMBridge/Orders/FormationMenus.cs");
            Assert(menusSrc.Contains("if (i<flagsLength)", StringComparison.Ordinal),
                "FormationMenus.VisibleTargets must check TargetsFailureFlags bounds before dropping coordinate-only targets.");

            // (d) Single deduplicated sensitive flag blacklist shared by BridgeGuard and NativeFlags.
            string[] expectedSensitive =
            {
                "TargetIsADecoy", "CannotBombardAnAmbush", "InvisibleArmy", "HiddenArmy",
                "IsDecoy", "IsAmbush", "CannotJoinAmbushBattle", "InvisibleForBattle", "InvisibleForWorld"
            };
            foreach (string name in expectedSensitive)
                Assert(FormationButtonChecks.IsSensitiveFlagName(name), $"Expected sensitive flag {name} to be blocked.");
            Assert(!FormationButtonChecks.IsSensitiveFlagName("NotEnoughMovement") &&
                   !FormationButtonChecks.IsSensitiveFlagName(string.Empty) &&
                   !FormationButtonChecks.IsSensitiveFlagName(null),
                "Non-sensitive or empty flag names must not match sensitive blacklist.");

            foreach (var hidden in new[]
            {
                Cycle1SensitiveTestFlags.TargetIsADecoy, Cycle1SensitiveTestFlags.CannotBombardAnAmbush,
                Cycle1SensitiveTestFlags.InvisibleArmy, Cycle1SensitiveTestFlags.HiddenArmy,
                Cycle1SensitiveTestFlags.IsDecoy, Cycle1SensitiveTestFlags.IsAmbush,
                Cycle1SensitiveTestFlags.CannotJoinAmbushBattle, Cycle1SensitiveTestFlags.InvisibleForBattle,
                Cycle1SensitiveTestFlags.InvisibleForWorld
            })
            {
                Assert(NativeFlags.Read(hidden | Cycle1SensitiveTestFlags.SafeBit) == null &&
                       NativeFlags.Describe(hidden | Cycle1SensitiveTestFlags.SafeBit) == null,
                    $"NativeFlags must redact sensitive flag {hidden}.");
            }
            Assert(NativeFlags.Read(Cycle1SensitiveTestFlags.SafeBit)?.Names.SequenceEqual(new[] { "SafeBit" }) == true,
                "NativeFlags must preserve non-sensitive flags.");

            string nativeFlagsSrc = V065Code("src/HumankindLLMBridge/NativeFlags.cs");
            Assert(nativeFlagsSrc.Contains("FormationButtonChecks.IsSensitiveFlagName", StringComparison.Ordinal) &&
                   !nativeFlagsSrc.Contains("TargetIsADecoy", StringComparison.Ordinal),
                "NativeFlags.cs must reuse BridgeGuard's shared sensitive flag helper without duplicating the 9-string list.");
        });

        Run("Cycle1A-5: WarDiplomacyDetails removes all ?? 0m coercions and hardcoded 26/45 line caps", () =>
        {
            string detailsSrc = V065Code("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");
            Assert(!detailsSrc.Contains("?? 0m", StringComparison.Ordinal) &&
                   !detailsSrc.Contains("??0m", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must fail closed rather than coercing unreadable FixedPoint values to 0m.");
            Assert(detailsSrc.Contains("DiplomaticMoralOvertimeInfluenceType.Count", StringComparison.Ordinal) &&
                   detailsSrc.Contains("DiplomaticMoralInfluenceType.Count", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must size morale buffers dynamically from native enum counts.");

            Assert(typeof(WarDiplomacyDetailChecks).GetField("MaxOverTimeLines") == null &&
                   typeof(WarDiplomacyDetailChecks).GetField("MaxInstantLines") == null,
                "WarDiplomacyDetailChecks must not hardcode MaxOverTimeLines=26 or MaxInstantLines=45.");

            // Behavioral test: > 26 overtime lines and > 45 instant lines with matching sums pass Safe().
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 3;
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.GameId = "game-c1";
            v.Meta.LoadId = "load-c1";
            v.Meta.Turn = 200;
            v.Meta.SandboxFrame = 10;
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 3, IsSelf = true },
                new() { EmpireIndex = 1, IsSelf = false }
            };
            v.Diplomacy.GrievanceViewerEmpireIndex = 3;
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                WarScoreStatus = "None"
            });
            var req = new DiplomaticDetailRequest
            {
                Viewer = 3, Partner = 1, GameId = "game-c1", LoadId = "load-c1", Turn = 200,
                Kind = WarDiplomacyDetailChecks.MoraleKind
            };
            var manyOverTime = Enumerable.Range(1, 30)
                .Select(i => new MoraleDeltaLineDto { InfluenceCode = $"ModOverTime_{i}", Occurrences = 1, ValueExact = 1m, Label = $"+1 #{i}" })
                .ToList();
            var manyInstant = Enumerable.Range(1, 50)
                .Select(i => new MoraleDeltaLineDto { InfluenceCode = $"ModInstant_{i}", Occurrences = 1, ValueExact = -1m, Label = $"-1 #{i}" })
                .ToList();
            var reply = new DiplomaticDetailResponse
            {
                Selection = req,
                SandboxFrame = 10,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 3, OpponentEmpireIndex = 1, MoraleExact = 50m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m, DeltaOverTimeTotalExact = 30m, OverTimeLines = manyOverTime,
                    DeltaInstantTotalExact = -50m, InstantLines = manyInstant
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 3, MoraleExact = 50m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m, DeltaOverTimeTotalExact = 0m, DeltaInstantTotalExact = 0m
                }
            };
            Assert(WarDiplomacyDetailChecks.Safe(v, req, reply),
                "WarDiplomacyDetailChecks.Safe must accept modded/DLC morale breakdowns with >26 overtime or >45 instant lines when sums match.");
        });

        Run("Cycle1A-6: MovementOverlay retries transient AiApiMutex contention off main thread and surfaces AiSnapshotBusy vs DispatchUnavailable", () =>
        {
            string overlaySrc = V065Code("src/HumankindLLMBridge/Orders/MovementOverlay.cs");
            Assert(overlaySrc.Contains("MaxDispatchRetries = 3", StringComparison.Ordinal) &&
                   overlaySrc.Contains("DispatchRetryDelayMs = 25", StringComparison.Ordinal) &&
                   overlaySrc.Contains("Thread.Sleep(DispatchRetryDelayMs)", StringComparison.Ordinal) &&
                   overlaySrc.Contains("SnapshotSyncHook.MatchesLoad(q.LoadId)", StringComparison.Ordinal) &&
                   overlaySrc.Contains("AiSnapshotBusy", StringComparison.Ordinal),
                "MovementOverlay must retry transient DispatchUnavailable up to 3x25ms checking MatchesLoad and report AiSnapshotBusy.");

            string reqSrc = V065Code("src/HumankindLLMBridge/Orders/PlayerRequest.cs");
            Assert(reqSrc.Contains("NotifyDispatchBusy", StringComparison.Ordinal) &&
                   reqSrc.Contains("out bool dispatchBusy", StringComparison.Ordinal),
                "PlayerRequest must expose dispatchBusy tracking for main-thread mutex contention.");

            // Behavioral test: AiSnapshotBusy and DispatchUnavailable both pass MovementRangeExtensions.Safe.
            var view = FieldView(seat: 1);
            var sel = MovementSearch.TrySelect(view, 33, 1, out var issue);
            Assert(sel != null && issue == null, "Test army selection must succeed.");
            var busyRange = new MovementRange
            {
                Selection = sel,
                RequestStatus = "DispatchUnavailable",
                ObservationIssue = "AiSnapshotBusy",
                SandboxFrame = view.Meta.SandboxFrame
            };
            Assert(busyRange.Safe(view, sel!), "MovementRange with AiSnapshotBusy ObservationIssue must pass Safe.");
        });

        Run("Cycle1A-7: confirm_culture_change and cancel_culture_change enforce strict params, unconfirmed state, CanConfirm/CanCancel, and turn scope", () =>
        {
            string progSrc = V065Code("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            int start = progSrc.IndexOf("case confirm_culture_change:", StringComparison.Ordinal);
            int end = progSrc.IndexOf("case enqueue_technology:", StringComparison.Ordinal);
            Assert(start >= 0 && end > start, "Could not locate confirm_culture_change branch.");
            string branch = progSrc[start..end];
            Assert(branch.Contains("StrictInput.Only(p,expectedCulture)", StringComparison.Ordinal) &&
                   branch.Contains("AISnapshots.Game?.Turn!=currentTurn", StringComparison.Ordinal) &&
                   branch.Contains("info.IsConfirmed==false", StringComparison.Ordinal) &&
                   branch.Contains("info.CanConfirm==true", StringComparison.Ordinal) &&
                   branch.Contains("info.CanCancel==true", StringComparison.Ordinal),
                "confirm/cancel_culture_change must verify strict input, currentTurn, IsConfirmed==false, and CanConfirm/CanCancel.");
        });

        Run("Cycle1A-8: Pure-forwarding P1 fixes (TreatyType Enum.IsDefined, typed CityFlags/ConstructionFailureFlags, affinity diagnostics fail-closed, ExecuteBatch Turn=-1)", () =>
        {
            string dipFacts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            Assert(dipFacts.Contains("Enum.IsDefined(typeof(TreatyType), treatyType)", StringComparison.Ordinal) &&
                   !dipFacts.Contains("TreatyType.EndWar + 1", StringComparison.Ordinal),
                "DiplomacyRelationFacts must use Enum.IsDefined(typeof(TreatyType), ...) instead of TreatyType.EndWar + 1.");

            string mapExt = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Assert(mapExt.Contains("CityFlags.ScienceMode", StringComparison.Ordinal) &&
                   mapExt.Contains("CityFlags.IndustryMode", StringComparison.Ordinal) &&
                   mapExt.Contains("CityFlags.NotUsed_MoneyMode", StringComparison.Ordinal) &&
                   mapExt.Contains("ConstructionFailureFlags.UniqueConstructibleInConstruction", StringComparison.Ordinal) &&
                   !mapExt.Contains("IndexOf(ScienceMode", StringComparison.Ordinal) &&
                   !mapExt.Contains("IndexOf(IndustryMode", StringComparison.Ordinal) &&
                   !mapExt.Contains("IndexOf(MoneyMode", StringComparison.Ordinal) &&
                   !mapExt.Contains("IndexOf(UniqueConstructibleInConstruction", StringComparison.Ordinal),
                "MapAndSettlementExtractor must use typed CityFlags and ConstructionFailureFlags bit checks instead of string IndexOf.");

            string sandbox = V065Code("src/HumankindLLMBridge/SandboxAccess.cs");
            Assert(!sandbox.Contains("return failureFlags!=null;", StringComparison.Ordinal) &&
                   sandbox.Contains("FiSimStealPopCooldown==null || MiGetStealPopCost==null", StringComparison.Ordinal) &&
                   sandbox.Contains("FiSimRaiseReservistCooldown==null", StringComparison.Ordinal) &&
                   sandbox.Contains("FiSimStealTerrCooldown==null", StringComparison.Ordinal),
                "SandboxAccess affinity diagnostics must fail closed when cooldown/cost reflection handles are null or throw.");

            string core = V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            Assert((core.Contains("int currentTurn = gameSnap?.Turn ?? -1;", StringComparison.Ordinal) ||
                    core.Contains("int currentTurn = gameSnap != null ? gameSnap.Turn : -1;", StringComparison.Ordinal)) &&
                   !core.Contains("int currentTurn = gameSnap?.Turn ?? 0;", StringComparison.Ordinal) &&
                   !core.Contains("int currentTurn = gameSnap != null ? gameSnap.Turn : 0;", StringComparison.Ordinal),
                "OrderExecutorCore.ExecuteBatch must not fabricate Turn=0 when gameSnap is null.");
        });
    }
}
