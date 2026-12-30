using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class CombatPreviews17Tests
{
    private const int Seat = 0;
    private const int Turn = 42;
    private const int BaseFrame = 100;
    private const int WorldWidth = 20;
    private const int WorldHeight = 20;
    private const string GameId = "game-combat-17";
    private const string LoadId = "load-combat-17";

    private const ulong OwnArmyGuid = 501UL;
    private const ulong OwnUnitGuid = 601UL;
    private const ulong OwnUnit2Guid = 602UL;
    private const ulong ForeignArmyGuid = 901UL;
    private const ulong ForeignUnitGuid = 961UL;

    private const ulong OwnSquadronGuid = 701UL;
    private const ulong OwnAirUnit1Guid = 801UL;
    private const ulong OwnAirUnit2Guid = 802UL;
    private const ulong ForeignSquadronGuid = 902UL;

    private const ulong OwnSettlementGuid = 791UL;
    private const ulong ForeignSettlementGuid = 991UL;

    private const ulong OwnBattleGuid = 1001UL;
    private const ulong ThirdPartyBattleGuid = 1002UL;
    private const ulong FinishedBattleGuid = 1003UL;
    private const ulong VisibleSiegeBattleGuid = 1004UL;
    private const ulong VisibleSiegeGuid = 1201UL;
    private const ulong HiddenSiegeGuid = 1202UL;

    private const int ExploredTerritoryIndex = 3;
    private const int UnexploredTerritoryIndex = 99;

    // Tile coordinates on 20x20 grid: (col, row) => row * 20 + col.
    private const int LiveVisibleTile = 25;       // (5,1) LiveVisible
    private const int FoggedOwnAirportTile = 26;  // (6,1) Detected + in AirportTileIndices
    private const int FoggedNonAirportTile = 27;  // (7,1) Detected, not airport
    private const int UnexploredTile = 28;        // (8,1) absent from ExploredHexTiles

    internal static void RunAll()
    {
        TestSelectorParsing();
        TestOwnershipAndFowChecks();
        TestFormattingAndEndToEndReadAsync();
        RunExtendedTests();
        TestReplyOnlyPreviews();
        TestReplyOnlyRefusals284();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildCombatView(int frame = BaseFrame)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = GameId,
                LoadId = LoadId,
                Turn = Turn,
                SandboxFrame = frame,
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight,
                EmpireIndex = Seat,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = Seat, IsSelf = true },
                    new() { EmpireIndex = 1, IsSelf = false }
                    // Empires 2 and 3 are intentionally UNMET.
                }
            }
        };

        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = OwnSettlementGuid,
            Name = "Babylon",
            Status = "City"
        });

        view.Map.HexTilesIncluded = true;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = ExploredTerritoryIndex,
            OwnerEmpireIndex = 1
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth,
            Row = LiveVisibleTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "LiveVisible"
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FoggedOwnAirportTile,
            Column = FoggedOwnAirportTile % WorldWidth,
            Row = FoggedOwnAirportTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "Detected"
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FoggedNonAirportTile,
            Column = FoggedNonAirportTile % WorldWidth,
            Row = FoggedNonAirportTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "Detected"
        });

        view.Military.AirportTileIndices.Add(FoggedOwnAirportTile);
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = OwnArmyGuid,
            OwnerEmpireIndex = Seat,
            TileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth,
            Row = LiveVisibleTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = OwnUnitGuid, DefinitionName = "Unit_Era1_Scout" },
                new() { UnitGuid = OwnUnit2Guid, DefinitionName = "Unit_Era1_Warrior" }
            }
        });
        view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = ForeignArmyGuid,
            OwnerEmpireIndex = 1,
            TileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth,
            Row = LiveVisibleTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex
        });

        view.Military.OwnSquadrons.Add(new SquadronCompleteState
        {
            SquadronGuid = OwnSquadronGuid,
            OwnerEmpireIndex = Seat,
            TileIndex = FoggedOwnAirportTile,
            Column = FoggedOwnAirportTile % WorldWidth,
            Row = FoggedOwnAirportTile / WorldWidth,
            UnitCount = 2,
            OwnRosterVerified = true,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = OwnAirUnit1Guid, DefinitionName = "Unit_Era6_Fighter" },
                new() { UnitGuid = OwnAirUnit2Guid, DefinitionName = "Unit_Era6_Bomber" }
            }
        });

        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = OwnBattleGuid,
            AttackerEmpireIndex = Seat,
            DefenderEmpireIndex = 1,
            IsFinished = false,
            BattleState = "ContenderRound",
            CanHumanInstantResolve = true,
            Report = new BattleReportDto
            {
                Available = true,
                Units = new List<BattleReportUnitDto>
                {
                    new()
                    {
                        EmpireIndex = Seat,
                        UnitGuid = OwnUnitGuid,
                        BattleUnitGuid = 6010UL,
                        IsVisibleToViewer = true
                    },
                    new()
                    {
                        EmpireIndex = 1,
                        UnitGuid = ForeignUnitGuid,
                        BattleUnitGuid = 9610UL,
                        IsVisibleToViewer = true
                    }
                }
            }
        });
        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = ThirdPartyBattleGuid,
            AttackerEmpireIndex = 1,
            DefenderEmpireIndex = 2,
            IsFinished = false,
            BattleState = "ContenderRound"
        });
        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = FinishedBattleGuid,
            AttackerEmpireIndex = Seat,
            DefenderEmpireIndex = 1,
            IsFinished = true,
            BattleState = "Finished"
        });

        view.Military.ActiveSieges.Add(new SiegeSummaryDto
        {
            SiegeGuid = VisibleSiegeGuid,
            BattleGuid = VisibleSiegeBattleGuid,
            IsVisibleToViewer = true,
            ViewerRole = "Besieger"
        });
        view.Military.ActiveSieges.Add(new SiegeSummaryDto
        {
            SiegeGuid = HiddenSiegeGuid,
            BattleGuid = 1099UL,
            IsVisibleToViewer = false,
            ViewerRole = "ThirdPartyVisible"
        });

        view.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
        {
            ArmyGuid = OwnArmyGuid,
            ArmyEmpireIndex = Seat,
            TargetEmpireIndex = 1,
            TileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth,
            Row = LiveVisibleTile / WorldWidth,
            InfiltrationType = "WatchCity"
        });

        view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
        {
            MinorEmpireIndex = 5
        });

        return view;
    }

    private static NativeCombatQueryRequest BindReq(string kind) => new()
    {
        Viewer = Seat,
        GameId = GameId,
        LoadId = LoadId,
        Turn = Turn,
        Kind = kind
    };

    private static void TestSelectorParsing()
    {
        // 1. battle:<battleId>:retreat
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:retreat", out var r1) &&
               r1 != null && r1.Kind == CombatPreviewChecks.RetreatKind && r1.BattleGuid == 1001UL,
            "Failed to parse battle:1001:retreat.");

        // 2. battle:<battleId>:instant / instant:assault / instant:sortie / instant:normal
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:instant", out var r2a) &&
               r2a != null && r2a.Kind == CombatPreviewChecks.InstantBattleKind &&
               r2a.BattleGuid == 1001UL && r2a.BattleType == null,
            "Failed to parse battle:1001:instant.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:instant:assault", out var r2b) &&
               r2b != null && r2b.BattleType == "PlannedAssault",
            "Failed to parse battle:1001:instant:assault.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:instant:sortie", out var r2c) &&
               r2c != null && r2c.BattleType == "PlannedSortie",
            "Failed to parse battle:1001:instant:sortie.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:instant:normal", out var r2d) &&
               r2d != null && r2d.BattleType == "Normal",
            "Failed to parse battle:1001:instant:normal.");

        // 3. battle:<battleId>:join:<armyId>:<tileIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:join:501:25", out var r3) &&
               r3 != null && r3.Kind == CombatPreviewChecks.JoinBattleKind &&
               r3.BattleGuid == 1001UL && r3.ArmyGuid == 501UL && r3.TileIndex == 25,
            "Failed to parse battle:1001:join:501:25.");

        // 4. patrol:<squadronId>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "patrol:701", out var r4) &&
               r4 != null && r4.Kind == CombatPreviewChecks.SquadronPatrolKind && r4.SquadronGuid == 701UL,
            "Failed to parse patrol:701.");

        // 5. airport:<armyId>:<depTileIndex>:<arrTileIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "airport:501:25:26", out var r5) &&
               r5 != null && r5.Kind == CombatPreviewChecks.UseAirportKind &&
               r5.ArmyGuid == 501UL && r5.DepartureTileIndex == 25 && r5.ArrivalTileIndex == 26,
            "Failed to parse airport:501:25:26.");

        // 6. ransack:<armyId>:<territoryIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "ransack:501:3", out var r6) &&
               r6 != null && r6.Kind == CombatPreviewChecks.RansackTargetsKind &&
               r6.ArmyGuid == 501UL && r6.TerritoryIndex == 3,
            "Failed to parse ransack:501:3.");

        // 7. infiltrate:<armyId>:<territoryIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate:501:3", out var r7) &&
               r7 != null && r7.Kind == CombatPreviewChecks.InfiltrationCandidatesKind &&
               r7.ArmyGuid == 501UL && r7.TerritoryIndex == 3,
            "Failed to parse infiltrate:501:3.");

        // 8. infiltrate_fx:active:<infoIndex> / army+type+tile / army+unit+type+tile
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:active:0", out var r8a) &&
               r8a != null && r8a.Kind == CombatPreviewChecks.InfiltrationEffectsKind &&
               r8a.InfiltrationInfoIndex == 0 && !r8a.ArmyGuid.HasValue && !r8a.UnitGuid.HasValue && !r8a.TileIndex.HasValue,
            "Failed to parse infiltrate_fx:active:0.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:501:WatchCity:25", out var r8b) &&
               r8b != null && r8b.Kind == CombatPreviewChecks.InfiltrationEffectsKind &&
               !r8b.InfiltrationInfoIndex.HasValue && r8b.ArmyGuid == 501UL && !r8b.UnitGuid.HasValue &&
               r8b.InfiltrationType == "WatchCity" && r8b.TileIndex == 25,
            "Failed to parse infiltrate_fx:501:WatchCity:25.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:501:watch_city:25", out var r8bSnake) &&
               r8bSnake != null && r8bSnake.InfiltrationType == "WatchCity",
            "Failed to normalize snake_case watch_city to WatchCity.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:501:601:TrackArmy:25", out var r8c) &&
               r8c != null && r8c.Kind == CombatPreviewChecks.InfiltrationEffectsKind &&
               !r8c.InfiltrationInfoIndex.HasValue && r8c.ArmyGuid == 501UL && r8c.UnitGuid == 601UL &&
               r8c.InfiltrationType == "TrackArmy" && r8c.TileIndex == 25,
            "Failed to parse infiltrate_fx:501:601:TrackArmy:25.");

        // 9. stealth:<armyId> (military)
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealth:501", out var r9) &&
               r9 != null && r9.Kind == CombatPreviewChecks.StealthRegenKind && r9.ArmyGuid == 501UL,
            "Failed to parse military stealth:501.");

        // 10. cut_forest:<armyId>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "cut_forest:501", out var r10) &&
               r10 != null && r10.Kind == CombatPreviewChecks.CutForestKind && r10.ArmyGuid == 501UL,
            "Failed to parse cut_forest:501.");

        // 11. stealth:<territoryIndex> (territories), including territoryIndex=0 and case-insensitive tab
        Assert(LiveCombatPreviewPanel.TryParseSelector("territories", "stealth:3", out var r11) &&
               r11 != null && r11.Kind == CombatPreviewChecks.TerritoryStealthKind && r11.TerritoryIndex == 3,
            "Failed to parse territories stealth:3.");
        Assert(LiveCombatPreviewPanel.TryParseSelector(" TERRITORIES ", " Stealth:0 ", out var r11Zero) &&
               r11Zero != null && r11Zero.Kind == CombatPreviewChecks.TerritoryStealthKind && r11Zero.TerritoryIndex == 0,
            "Territory index 0 must be valid on territories tab.");

        // Invalid inputs and non-collision with LiveBattleCellPanel / EnginePanelInspector selectors
        (string? Tab, string? Target)[] invalidCases =
        {
            (null, "patrol:701"),
            ("", "patrol:701"),
            ("military", null),
            ("military", ""),
            ("diplomacy", "stealth:3"),
            ("territories", "cut_forest:501"),
            ("territories", "stealth:-1"),
            ("territories", "stealth:abc"),
            ("territories", "stealth:3:extra"),
            ("military", "stealth:0"),
            ("military", "patrol:0"),
            ("military", "cut_forest:0"),
            ("military", "battle:0:retreat"),
            ("military", "battle:1001:retreat:extra"),
            ("military", "battle:1001:instant:ambush"),
            ("military", "battle:1001:instant:assault:extra"),
            ("military", "battle:1001:join:0:25"),
            ("military", "battle:1001:join:501:-1"),
            ("military", "battle:1001:join:501"),
            ("military", "airport:501:25"),
            ("military", "airport:501:-1:26"),
            ("military", "ransack:501:-1"),
            ("military", "infiltrate:0:3"),
            ("military", "infiltrate_fx:active:-1"),
            ("military", "infiltrate_fx:active:0:extra"),
            ("military", "infiltrate_fx:501:None:25"),
            ("military", "infiltrate_fx:501:Count:25"),
            ("military", "infiltrate_fx:501:123Bad:25"),
            ("military", "infiltrate_fx:501:0:TrackArmy:25"),
            ("military", "battle:1001::retreat"),
            // Existing battle / military selectors must NOT match LiveCombatPreviewPanel
            ("military", "battle:1001"),
            ("military", "battle:1001:targets"),
            ("military", "battle:1001:roster"),
            ("military", "battle:1001:terrain"),
            ("military", "battle:1001:support"),
            ("military", "battle:1001:unit:6010"),
            ("military", "battle:1001:unit:6010:5:1"),
            ("military", "battle:1001:attacks:5:1"),
            ("military", "range:501:2"),
            ("military", "bombard:air_strike:701:801:5:1")
        };

        foreach (var (tab, target) in invalidCases)
        {
            bool parsed = LiveCombatPreviewPanel.TryParseSelector(tab, target, out var bad);
            Assert(!parsed && bad == null,
                $"Selector ({tab ?? "<null>"}, {target ?? "<null>"}) must not parse as a combat preview.");
        }
    }

    private static void TestOwnershipAndFowChecks()
    {
        var before = BuildCombatView(frame: BaseFrame);
        var after = BuildCombatView(frame: BaseFrame + 2);

        // Basic ownership & visibility predicates
        Assert(CombatPreviewChecks.OwnsArmy(before, OwnArmyGuid), "Own army must be recognized.");
        Assert(!CombatPreviewChecks.OwnsArmy(before, ForeignArmyGuid), "Foreign army must not pass OwnsArmy.");
        Assert(CombatPreviewChecks.OwnsSquadron(before, OwnSquadronGuid), "Own squadron must be recognized.");
        Assert(!CombatPreviewChecks.OwnsSquadron(before, ForeignSquadronGuid), "Foreign squadron must not pass OwnsSquadron.");
        Assert(CombatPreviewChecks.OwnsUnitInArmy(before, OwnArmyGuid, OwnUnitGuid), "Own unit in army must pass.");
        Assert(!CombatPreviewChecks.OwnsUnitInArmy(before, OwnArmyGuid, OwnAirUnit1Guid), "Air unit is not in land army.");
        Assert(CombatPreviewChecks.OwnsUnit(before, OwnUnitGuid) &&
               CombatPreviewChecks.OwnsUnit(before, OwnAirUnit1Guid) &&
               CombatPreviewChecks.OwnsUnit(before, 6010UL),
            "OwnsUnit must recognize army, squadron, and own battle-report units.");
        Assert(!CombatPreviewChecks.OwnsUnit(before, ForeignUnitGuid), "Foreign unit must fail OwnsUnit.");

        Assert(CombatPreviewChecks.ParticipatesInBattle(before, OwnBattleGuid), "Participant battle must pass.");
        Assert(!CombatPreviewChecks.ParticipatesInBattle(before, ThirdPartyBattleGuid), "Third-party battle must fail ParticipatesInBattle.");
        Assert(CombatPreviewChecks.VisibleBattle(before, ThirdPartyBattleGuid), "Third-party active battle is visible.");
        Assert(CombatPreviewChecks.VisibleBattle(before, VisibleSiegeBattleGuid), "Visible siege battle must pass VisibleBattle.");
        Assert(!CombatPreviewChecks.ParticipatesInBattle(before, FinishedBattleGuid) &&
               !CombatPreviewChecks.VisibleBattle(before, FinishedBattleGuid),
            "Finished battle must fail both ParticipatesInBattle and VisibleBattle.");

        // Airport FoW rule: visible tile OR (explored + own airport)
        Assert(CombatPreviewChecks.CanInspectAirportTile(before, LiveVisibleTile), "Live-visible tile allowed for airport check.");
        Assert(CombatPreviewChecks.CanInspectAirportTile(before, FoggedOwnAirportTile), "Explored own airport under fog allowed.");
        Assert(!CombatPreviewChecks.CanInspectAirportTile(before, FoggedNonAirportTile), "Fogged non-airport tile must be rejected.");
        Assert(!CombatPreviewChecks.CanInspectAirportTile(before, UnexploredTile), "Unexplored tile must be rejected.");

        // TerritoryStealth: unmet empire redaction check
        var tsReq = BindReq(CombatPreviewChecks.TerritoryStealthKind);
        tsReq.TerritoryIndex = ExploredTerritoryIndex;
        var tsResp = new NativeCombatQueryResponse
        {
            Selection = tsReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            RequestStatus = "Completed",
            TerritoryStealth = new TerritoryStealthPreviewDto
            {
                TerritoryIndex = ExploredTerritoryIndex,
                EmpireDetectionExact = 2m,
                HostileDetectionExact = 1.5m,
                HostileDetectionKnownEmpireIndex = 1,
                KnownEmpireDetections = new List<EmpireStealthDetectionDto>
                {
                    new() { EmpireIndex = Seat, DetectionExact = 2m },
                    new() { EmpireIndex = 1, DetectionExact = 1.5m }
                }
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Valid TerritoryStealth with met empires and monotonic frame must pass SafeResponse.");

        // Unmet hostile empire index (E2) must be rejected
        tsResp.TerritoryStealth.HostileDetectionKnownEmpireIndex = 2;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Unmet HostileDetectionKnownEmpireIndex must fail SafeResponse.");
        tsResp.TerritoryStealth.HostileDetectionKnownEmpireIndex = null;
        Assert(CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Redacted null HostileDetectionKnownEmpireIndex must pass SafeResponse.");

        // Unmet empire row (E2) in KnownEmpireDetections must be rejected
        tsResp.TerritoryStealth.KnownEmpireDetections.Add(new EmpireStealthDetectionDto { EmpireIndex = 2, DetectionExact = 0m });
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Unmet empire in KnownEmpireDetections must fail SafeResponse.");
        tsResp.TerritoryStealth.KnownEmpireDetections.RemoveAt(2);

        // Duplicate empire row must be rejected
        tsResp.TerritoryStealth.KnownEmpireDetections.Add(new EmpireStealthDetectionDto { EmpireIndex = 1, DetectionExact = 1.5m });
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Duplicate empire in KnownEmpireDetections must fail SafeResponse.");
        tsResp.TerritoryStealth.KnownEmpireDetections.RemoveAt(2);

        // Monotonic frame checks
        var regressedAfter = BuildCombatView(frame: BaseFrame - 1);
        Assert(!CombatPreviewChecks.SafeResponse(before, regressedAfter, tsReq, tsResp),
            "Regressed after.Meta.SandboxFrame < before.Meta.SandboxFrame must fail.");
        tsResp.SandboxFrame = BaseFrame - 1;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Response frame < before frame must fail.");
        tsResp.SandboxFrame = BaseFrame + 3;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Response frame > after frame must fail.");
        tsResp.SandboxFrame = null;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Succeeded response with null SandboxFrame must fail.");
        tsResp.SandboxFrame = BaseFrame + 1;

        // Multiple populated payloads must fail
        tsResp.Retreat = new BattleRetreatPreviewDto { BattleGuid = OwnBattleGuid, CanRetreat = true, FailureFlags = "None" };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, tsResp),
            "Response with >1 populated payload must fail SafeResponse.");
        tsResp.Retreat = null;

        // Failed response semantics: zero payloads + monotonic/null frame passes; non-zero payload fails
        var failedResp = new NativeCombatQueryResponse
        {
            Selection = tsReq,
            SandboxFrame = BaseFrame,
            Succeeded = false,
            RequestStatus = "Timeout"
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, tsReq, failedResp),
            "Clean failed response with zero payloads and non-regressed frame passes SafeResponse.");
        failedResp.TerritoryStealth = tsResp.TerritoryStealth;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, failedResp),
            "Failed response carrying a payload must fail SafeResponse.");
        failedResp.TerritoryStealth = null;
        failedResp.SandboxFrame = BaseFrame - 1;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsReq, failedResp),
            "Failed response with regressed frame must fail SafeResponse.");

        // Fogged tile rejections: RansackTargets, InfiltrationCandidates, InfiltrationEffects (Mode B), CutForest
        var ransackReq = BindReq(CombatPreviewChecks.RansackTargetsKind);
        ransackReq.ArmyGuid = OwnArmyGuid;
        ransackReq.TerritoryIndex = ExploredTerritoryIndex;
        var ransackResp = new NativeCombatQueryResponse
        {
            Selection = ransackReq,
            SandboxFrame = BaseFrame,
            Succeeded = true,
            RansackTargets = new RansackTargetsPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                Targets = new List<RansackTargetPreviewDto>
                {
                    new() { TileIndex = FoggedNonAirportTile, TargetEmpireIndex = 1 }
                }
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ransackReq, ransackResp),
            "Ransack target on fogged tile must fail SafeResponse.");
        ransackResp.RansackTargets.Targets[0].TileIndex = LiveVisibleTile;
        ransackResp.RansackTargets.Targets[0].TargetEmpireIndex = 2; // unmet major
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ransackReq, ransackResp),
            "Ransack target with unmet TargetEmpireIndex must fail SafeResponse.");
        ransackResp.RansackTargets.Targets[0].TargetEmpireIndex = 5; // known minor
        ransackResp.RansackTargets.Targets[0].PopulationReward = new PopulationRewardPreviewDto
        {
            MinExact = 1m,
            MaxExact = 1m,
            DestinationSettlementGuid = ForeignSettlementGuid
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ransackReq, ransackResp),
            "Ransack target with non-own PopulationReward.DestinationSettlementGuid must fail SafeResponse.");
        ransackResp.RansackTargets.Targets[0].PopulationReward.DestinationSettlementGuid = OwnSettlementGuid;
        Assert(CombatPreviewChecks.SafeResponse(before, after, ransackReq, ransackResp),
            "Ransack target on visible tile with known minor owner and own destination settlement must pass.");

        // InfiltrationCandidates fogged tile rejection
        var infCandReq = BindReq(CombatPreviewChecks.InfiltrationCandidatesKind);
        infCandReq.ArmyGuid = OwnArmyGuid;
        infCandReq.TerritoryIndex = ExploredTerritoryIndex;
        var infCandResp = new NativeCombatQueryResponse
        {
            Selection = infCandReq,
            SandboxFrame = BaseFrame,
            Succeeded = true,
            InfiltrationCandidates = new InfiltrationCandidatesPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TargetTerritoryIndex = ExploredTerritoryIndex,
                Actions = new List<InfiltrationActionCandidatesDto>
                {
                    new()
                    {
                        ActionType = "WatchCity",
                        CandidateTiles = new List<InfiltrationCandidateTileDto>
                        {
                            new() { TileIndex = FoggedNonAirportTile }
                        }
                    }
                }
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, infCandReq, infCandResp),
            "InfiltrationCandidates with fogged tile must fail SafeResponse.");

        // InfiltrationEffects Mode B fogged tile rejection
        var infFxReq = BindReq(CombatPreviewChecks.InfiltrationEffectsKind);
        infFxReq.ArmyGuid = OwnArmyGuid;
        infFxReq.InfiltrationType = "WatchCity";
        infFxReq.TileIndex = FoggedNonAirportTile;
        var infFxResp = new NativeCombatQueryResponse
        {
            Selection = infFxReq,
            SandboxFrame = BaseFrame,
            Succeeded = true,
            InfiltrationEffects = new InfiltrationEffectsPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                InfiltrationType = "WatchCity",
                TileIndex = FoggedNonAirportTile,
                Effects = "Reveals city"
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, infFxReq, infFxResp),
            "InfiltrationEffects Mode B on fogged tile must fail SafeResponse.");

        // InstantBattle: foreign unit GUID leak rejected; null foreign GUID accepted
        before.Military.ActiveBattles[0].BattleState=after.Military.ActiveBattles[0].BattleState="Confirmation";
        var ibReq = BindReq(CombatPreviewChecks.InstantBattleKind);
        ibReq.BattleGuid = OwnBattleGuid;
        ibReq.BattleType = "Normal";
        var ibResp = new NativeCombatQueryResponse
        {
            Selection = ibReq,
            SandboxFrame = BaseFrame,
            Succeeded = true,
            InstantBattle = new InstantBattlePreviewDto
            {
                BattleGuid = OwnBattleGuid,
                BattleType = "Normal",
                RequestSuccess = true,
                Winner = "Attacker",
                TotalFortificationDamageExact = 0m,
                AttackerUnits = new List<UnitSimplifiedPreviewDto> { new() { UnitGuid = OwnUnitGuid } },
                DefenderUnits = new List<UnitSimplifiedPreviewDto> { new() { UnitGuid = ForeignUnitGuid } }
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ibReq, ibResp),
            "InstantBattle leaking foreign UnitGuid must fail SafeResponse.");
        ibResp.InstantBattle.DefenderUnits[0].UnitGuid = null;
        Assert(CombatPreviewChecks.SafeResponse(before, after, ibReq, ibResp),
            "InstantBattle with own UnitGuid and null foreign UnitGuid must pass SafeResponse.");

        // CutForest: fogged tile, uncomputed fields when CanCut=false, unowned settlement / hidden siege
        var cfReq = BindReq(CombatPreviewChecks.CutForestKind);
        cfReq.ArmyGuid = OwnArmyGuid;
        var cfResp = new NativeCombatQueryResponse
        {
            Selection = cfReq,
            SandboxFrame = BaseFrame,
            Succeeded = true,
            CutForest = new CutForestPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                ArmyFailureFlags = "None",
                Targets = new List<CutForestTargetPreviewDto>
                {
                    new() { TileIndex = FoggedNonAirportTile, CanCut = false, FailureFlags = "OutOfRange" }
                }
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, cfReq, cfResp),
            "CutForest on fogged tile must fail SafeResponse.");
        cfResp.CutForest.Targets[0].TileIndex = LiveVisibleTile;
        cfResp.CutForest.Targets[0].ProductionGainExact = 10m;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, cfReq, cfResp),
            "CutForest with CanCut=false must not carry ProductionGainExact.");
        cfResp.CutForest.Targets[0].CanCut = true;
        cfResp.CutForest.Targets[0].FailureFlags = "None";
        cfResp.CutForest.Targets[0].RecipientSiegeGuid = HiddenSiegeGuid;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, cfReq, cfResp),
            "CutForest referencing a hidden siege GUID must fail SafeResponse.");
        cfResp.CutForest.Targets[0].RecipientSiegeGuid = VisibleSiegeGuid;
        cfResp.CutForest.Targets[0].RecipientSettlementGuid = OwnSettlementGuid;
        Assert(CombatPreviewChecks.SafeResponse(before, after, cfReq, cfResp),
            "CutForest on visible tile with own settlement and visible siege must pass SafeResponse.");
    }

}
