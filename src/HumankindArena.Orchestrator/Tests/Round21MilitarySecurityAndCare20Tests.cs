using System.Globalization;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 21 Track 1 (Military Security &amp; Care) deterministic offline unit tests:
/// P0-A1 Nuclear readiness concurrency lock / IsLockedByBattle / IL-exact WillDeclareWar,
/// P0-A2 TerritoryAirPatrols Scoped(view) validation &amp; single-tile patrol side-channel closure,
/// P1-A1 Squadron heal/upgrade formation+money+resource flags &amp; CityRead.Locked,
/// P1-A2 AllyReinforcementCandidate Siege↔Battle linking &amp; JoinBattle-without-ShareVision closure,
/// P1-A3 OwnRetreatReceipt cross-turn 3 missing guards &amp; Seat-0 StatusRead pin-retention symmetry,
/// P2-A1 Mode B ArmyDecoy rejection, P2-A2 BombardmentSuffered ack suppression, and R21 hygiene.
/// </summary>
public static class Round21MilitarySecurityAndCare20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripCSharpComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static EmpireCompleteHumanView BuildBaseView(
        int seat = 1, int turn = 40, int frame = 500, bool isReady = false, int[]? knownMajors = null)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "r21-game",
                LoadId = "r21-load",
                EmpireIndex = seat,
                EmpireGuid = (ulong)(1000 + seat),
                NumberOfMajorEmpires = 4,
                Turn = turn,
                SandboxFrame = frame,
                IsAlive = true,
                IsReady = isReady,
                WorldWidth = 10,
                WorldHeight = 10
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6, CurrentEraName = "Contemporary" }
        };

        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        if (knownMajors != null)
        {
            foreach (int k in knownMajors)
                if (k != seat) view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = k, IsSelf = false });
        }

        view.Map.HexTilesIncluded = true;
        view.Map.TotalWorldTiles = 100;
        view.EventsAndNotifications.NotificationCount = 0;
        view.EventsAndNotifications.UnreadableNotificationCount = 0;
        view.EventsAndNotifications.NotificationsTruncated = false;

        for (int t = 0; t < 20; t++)
        {
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t,
                Column = t % 10,
                Row = t / 10,
                TerritoryIndex = t < 6 ? 1 : (t < 12 ? 2 : 3),
                VisibilityState = "LiveVisible"
            });
        }
        return view;
    }

    private static SquadronCompleteState BuildOwnSquadron(
        int owner, ulong sqGuid, int tile, ulong unitGuid, bool isPatrolling = false, string state = "Idle") =>
        new()
        {
            SquadronGuid = sqGuid,
            OwnerEmpireIndex = owner,
            TileIndex = tile,
            Column = tile % 10,
            Row = tile / 10,
            TerritoryIndex = tile < 6 ? 1 : (tile < 12 ? 2 : 3),
            SquadronState = state,
            OwnRosterVerified = true,
            UnitCount = 1,
            IsLockedByBattle = false,
            IsLockedByAirStrike = false,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = unitGuid,
                    DefinitionName = "Unit_Fighter",
                    IsPatrolling = isPatrolling
                }
            }
        };

    private static void PutFieldAndPayload(TurnNotificationDto n, string key, object val)
    {
        n.Fields[key] = Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
        n.Payload[key] = val;
    }

    private static TurnNotificationDto AddRetreatAftermath(
        EmpireCompleteHumanView view,
        ulong battleGuid,
        int notifId,
        int firstSeenTurn,
        int? createdTurn,
        string ownRole,
        string flags,
        int attacker = 1,
        int? defender = 2,
        bool wasSiege = false,
        bool wasAmbush = false,
        int rounds = 0)
    {
        var n = new TurnNotificationDto
        {
            NotificationId = notifId,
            ViewerEmpireIndex = view.Meta.EmpireIndex,
            ObservedAtTurn = view.Meta.Turn,
            FirstSeenTurn = firstSeenTurn,
            IsNewThisTurn = firstSeenTurn == view.Meta.Turn,
            Turn = createdTurn,
            Category = "BattleAftermath",
            DataType = "BattleAftermathNotificationData",
            Status = "None",
            Flags = flags,
            PayloadComplete = true,
            Fields = new Dictionary<string, string>(StringComparer.Ordinal),
            Payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        };
        PutFieldAndPayload(n, "BattleGUID", battleGuid);
        PutFieldAndPayload(n, "AttackerEmpireIndex", attacker);
        if (defender.HasValue)
            PutFieldAndPayload(n, "DefenderEmpireIndex", defender.Value);
        PutFieldAndPayload(n, ownRole + "Result", "Defeat");
        PutFieldAndPayload(n, "VictoryType", "Retreat");
        PutFieldAndPayload(n, "NumberOfRounds", rounds);
        PutFieldAndPayload(n, ownRole + "Units", 2);
        PutFieldAndPayload(n, ownRole + "DeadUnits", 0);
        PutFieldAndPayload(n, "WasSiege", wasSiege);
        PutFieldAndPayload(n, "WasAmbush", wasAmbush);
        view.EventsAndNotifications.RecentNotifications.Add(n);
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        return n;
    }

    private static TurnNotificationDto AddBattleLostVerdict(
        EmpireCompleteHumanView view,
        int notifId,
        int firstSeenTurn,
        int? createdTurn,
        int otherEmpire,
        bool isRetreat = true,
        bool isSiege = false,
        bool isAmbush = false,
        int moralLoss = -10)
    {
        var n = new TurnNotificationDto
        {
            NotificationId = notifId,
            ViewerEmpireIndex = view.Meta.EmpireIndex,
            ObservedAtTurn = view.Meta.Turn,
            FirstSeenTurn = firstSeenTurn,
            IsNewThisTurn = firstSeenTurn == view.Meta.Turn,
            Turn = createdTurn,
            Category = "BattleLost",
            DataType = "BattleLostNotificationData",
            Status = "None",
            Flags = "UsedToBeDeletionLocked",
            PayloadComplete = true,
            Fields = new Dictionary<string, string>(StringComparer.Ordinal),
            Payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        };
        PutFieldAndPayload(n, "OtherEmpireIndex", otherEmpire);
        PutFieldAndPayload(n, "IsRetreat", isRetreat);
        PutFieldAndPayload(n, "IsSiege", isSiege);
        PutFieldAndPayload(n, "IsAmbush", isAmbush);
        PutFieldAndPayload(n, "MoralLoss", moralLoss);
        view.EventsAndNotifications.RecentNotifications.Add(n);
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        return n;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R21-1 (P0-A1): Nuclear readiness PreviewLockRetry lock, IsLockedByBattle flag merge, IL-exact WillDeclareWar, and panel guidance", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 40, frame: 500, knownMajors: new[] { 2, 3 });
            view.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 0, unitGuid: 88011UL));
            // Territory 1: known major 2 (Peace or Ally — diplomacy state must NOT drive WillDeclareWar!)
            // Territory 2: known major 3 (War)
            // Territory 3: UNMET major 0 (must ALWAYS stay null!)
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 2 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 3 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, DiplomaticState = "Alliance", IsAtWar = false });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 3, DiplomaticState = "War", IsAtWar = true });

            // (a) IL-exact EvaluateNuclearAutoWar truth table: strictly DiplomaticAbilityCannotNuclearStrike, NEVER !rel.IsAtWar
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == true,
                "DiplomaticAbilityCannotNuclearStrike on known major must yield WillDeclareWar=true.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotAttackAlly") == false,
                "DiplomaticAbilityCannotAttackAlly (Ally/Vassal/Truce with IsAtWar=false) MUST yield WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "None") == false,
                "None target flags MUST yield WillDeclareWar=false even if IsAtWar=false in DTO.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "SquadronLockedByBattle|DiplomaticAbilityCannotNuclearStrike") == false,
                "Combined SquadronLockedByBattle|DiplomaticAbilityCannotNuclearStrike must yield WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, null) == null &&
                   CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "") == null,
                "Null/empty target flags must fail closed (null).");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 7, "None") == false,
                "Already at war (None) must yield WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 13, "DiplomaticAbilityCannotNuclearStrike") == null,
                "Unmet major empire MUST withhold WillDeclareWar (null) to prevent FoW leak.");

            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 1;
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == false,
                "Own territory must yield false.");
            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 5;
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == false,
                "Minor territory must yield false.");
            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 2;

            // (b) SafeResponse strict validation for WillDeclareWar & IsLockedByBattle consistency
            var req = new NativeCombatQueryRequest
            {
                Viewer = 1, Turn = 40, GameId = "r21-game", LoadId = "r21-load",
                Kind = CombatPreviewChecks.NuclearReadinessKind, SquadronGuid = 8801UL, TileIndex = 1
            };
            var okWarFirst = new NativeCombatQueryResponse
            {
                Selection = req, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = true, TargetFailureFlags = "DiplomaticAbilityCannotNuclearStrike",
                    CanStrikeTarget = false, WillDeclareWar = true
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, okWarFirst),
                "SafeResponse must accept DiplomaticAbilityCannotNuclearStrike with CanStrikeTarget=false & WillDeclareWar=true.");

            var badCanStrikeWithFlag = new NativeCombatQueryResponse
            {
                Selection = req, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = true, TargetFailureFlags = "DiplomaticAbilityCannotNuclearStrike",
                    CanStrikeTarget = true, WillDeclareWar = true
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, badCanStrikeWithFlag),
                "SafeResponse must reject CanStrikeTarget=true when TargetFailureFlags != None.");

            var badAllyWarWarn = new NativeCombatQueryResponse
            {
                Selection = req, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = true, TargetFailureFlags = "DiplomaticAbilityCannotAttackAlly",
                    CanStrikeTarget = false, WillDeclareWar = true
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, badAllyWarWarn),
                "SafeResponse must reject WillDeclareWar=true on DiplomaticAbilityCannotAttackAlly.");

            var okLockedByBattle = new NativeCombatQueryResponse
            {
                Selection = req, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto>
                    {
                        new() { UnitGuid = 88011UL, FailureFlags = "SquadronLockedByBattle", CanLaunch = false }
                    },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = true, TargetFailureFlags = "SquadronLockedByBattle",
                    CanStrikeTarget = false, WillDeclareWar = false
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, req, okLockedByBattle),
                "SafeResponse must accept battle-locked SquadronLockedByBattle with CanLaunch=false & CanStrikeTarget=false.");
            okLockedByBattle.NuclearReadiness.Units[0].CanLaunch = true;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, req, okLockedByBattle),
                "SafeResponse must reject CanLaunch=true when unit FailureFlags carries SquadronLockedByBattle.");

            // (c) Panel rendering explicitly tells model declaring war first is required (NOT auto-declare)
            string panelWarFirst = NativeCombatPreviewPanels.Format(view, okWarFirst);
            Assert(panelWarFirst.Contains("WillDeclareWar", StringComparison.Ordinal) &&
                   panelWarFirst.Contains("declaring war first is required", StringComparison.Ordinal) &&
                   panelWarFirst.Contains("does NOT auto-declare war", StringComparison.Ordinal),
                $"FormatNuclearReadiness must clarify war must be declared first (not auto-declared):\n{panelWarFirst}");
            okWarFirst.NuclearReadiness.WillDeclareWar = false;
            string panelNoWar = NativeCombatPreviewPanels.Format(view, okWarFirst);
            Assert(panelNoWar.Contains("WarDeclarationRequiredFirst (WillDeclareWar): `false`", StringComparison.Ordinal) &&
                   !panelNoWar.Contains("does NOT auto-declare war", StringComparison.Ordinal),
                $"FormatNuclearReadiness with WillDeclareWar=false mismatch:\n{panelNoWar}");

            // (d) Bridge source verification: PreviewLockRetry.TryMainThreadLocked, IsLockedByBattle, DiplomaticAbilityCannotNuclearStrike
            string nukeCode = StripCSharpComments(File.ReadAllText(Path.Combine(
                FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Nuclear.cs")));
            Assert(nukeCode.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) &&
                   !nukeCode.Contains("MainThreadWork.TryRun(", StringComparison.Ordinal) &&
                   nukeCode.Contains("Amplitude.Mercury.Simulation.UnitCollection", StringComparison.Ordinal) &&
                   nukeCode.Contains("\"IsLockedByBattle\"", StringComparison.Ordinal) &&
                   nukeCode.Contains("SquadronActionFailureFlags.SquadronLockedByBattle", StringComparison.Ordinal) &&
                   nukeCode.Contains("SquadronActionFailureFlags.DiplomaticAbilityCannotNuclearStrike", StringComparison.Ordinal),
                "CombatAndAirPreviews.Nuclear.cs must use PreviewLockRetry.TryMainThreadLocked, check IsLockedByBattle, and derive WillDeclareWar from DiplomaticAbilityCannotNuclearStrike.");
        });

        run("R21-2 (P0-A2): TerritoryAirPatrols Scoped(view) boundary guard & single-border-tile enemy patrol leak closure", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 40, frame: 500, knownMajors: new[] { 2 });
            // Territory 1 (tiles 0..5): fully live-visible (TotalTileCount=6; AdminCenterTileIndex=2)
            // Territory 2 (tiles 6..11): partially fogged (TotalTileCount=12; AdminCenterTileIndex=-1)
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 1, OwnerEmpireIndex = 2, Claimed = true, AdminCenterTileIndex = 2, TotalTileCount = 6
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 2, OwnerEmpireIndex = 2, Claimed = true, AdminCenterTileIndex = -1, TotalTileCount = 12
            });
            view.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 0, unitGuid: 88011UL, isPatrolling: true, state: "Patrolling"));
            view.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8802UL, tile: 1, unitGuid: 88022UL, isPatrolling: false, state: "Idle"));

            // (a) TerritoryAirPatrols ALONE (empty districts/stealth/links) MUST NOT bypass Scoped(view)!
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1, Turn = 40, SandboxFrame = 500,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    // Single-border-tile leak: Territory 2 has no visible AdminCenter and no visible foreign squadron!
                    new() { TerritoryIndex = 2, ForeignPatrollingUnitCount = 2, PatrollingUnitCount = 2 }
                }
            };
            Assert(!LateMapVisibility.Scoped(view) && !PlayerViewBoundary.ScopedLateWar(view),
                "Scoped(view) MUST NOT early-return and MUST reject non-zero foreign patrol count without AdminCenter or visible foreign squadron proof.");

            // (b) Disguised via PatrollingUnitCount > ownCount with ForeignPatrollingUnitCount = null MUST ALSO reject
            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 2, ForeignPatrollingUnitCount = null, PatrollingUnitCount = 1 }
            };
            Assert(!LateMapVisibility.Scoped(view), "Implied foreign patrol count via PatrollingUnitCount must also require visibility proof.");

            // (c) Adding a visible foreign squadron on a LiveVisible tile of Territory 2 proves visibility -> PASSES
            view.Military.VisibleForeignSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9901UL, OwnerEmpireIndex = 2, TileIndex = 7, Column = 7, Row = 0, TerritoryIndex = 2,
                UnitCount = 2, SquadronState = string.Empty
            });
            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 2, ForeignPatrollingUnitCount = 2, PatrollingUnitCount = 2 }
            };
            Assert(LateMapVisibility.Scoped(view) && PlayerViewBoundary.ScopedLateWar(view),
                "Visible foreign squadron on LiveVisible tile of territory 2 must authorize ForeignPatrollingUnitCount.");
            view.Military.VisibleForeignSquadrons.Clear();

            // (d) Fully LiveVisible Territory 1 authorizes ForeignPatrollingUnitCount -> PASSES;
            //     partially fogged Territory 1 with ONLY LiveVisible AdminCenterTileIndex -> REJECTED (R22 P1-C2)
            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new()
                {
                    TerritoryIndex = 1,
                    OwnPatrollingUnitGuids = new List<ulong> { 88011UL },
                    ForeignPatrollingUnitCount = 1,
                    PatrollingUnitCount = 2
                }
            };
            Assert(LateMapVisibility.Scoped(view) && PlayerViewBoundary.ScopedLateWar(view),
                "Fully LiveVisible territory + verified own patrolling unit must pass Scoped(view).");
            view.Map.ExploredTerritories[0].TotalTileCount = 10;
            Assert(!LateMapVisibility.Scoped(view),
                "R22 P1-C2: LiveVisible AdminCenterTileIndex alone on a partially fogged territory must NOT authorize ForeignPatrollingUnitCount.");
            view.Map.ExploredTerritories[0].TotalTileCount = 6;

            // (e) Negative guards: non-patrolling own unit, foreign unit, unexplored territory, duplicate territory, count mismatch
            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 88022UL } }
            };
            Assert(!LateMapVisibility.Scoped(view), "Non-patrolling own unit in OwnPatrollingUnitGuids must be rejected.");

            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 99999UL } }
            };
            Assert(!LateMapVisibility.Scoped(view), "Unknown/foreign unit in OwnPatrollingUnitGuids must be rejected.");

            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 99, OwnPatrollingUnitGuids = new List<ulong> { 88011UL } }
            };
            Assert(!LateMapVisibility.Scoped(view), "Unexplored territory in TerritoryAirPatrols must be rejected.");

            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 88011UL }, ForeignPatrollingUnitCount = 1, PatrollingUnitCount = 5 }
            };
            Assert(!LateMapVisibility.Scoped(view), "PatrollingUnitCount != own + foreign must be rejected.");

            // (f) Own patrol on fogged-admin territory with ForeignPatrollingUnitCount=null passes cleanly
            view.LateWarTelemetry.TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
            {
                new() { TerritoryIndex = 2, OwnPatrollingUnitGuids = new List<ulong> { 88011UL }, ForeignPatrollingUnitCount = null, PatrollingUnitCount = null }
            };
            Assert(LateMapVisibility.Scoped(view), "Own patrol with null foreign count on territory without visible AdminCenter must pass.");

            // (g) Bridge source verification: single-border-tile & AdminCenter shortcuts removed; full-territory or patroller-tile visibility enforced
            string lateWarCode = StripCSharpComments(File.ReadAllText(Path.Combine(
                FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs")));
            Assert(!lateWarCode.Contains("HasAnyLiveVisibleTile", StringComparison.Ordinal) &&
                   !lateWarCode.Contains("ResolveTerritoryAdminCenterTile", StringComparison.Ordinal) &&
                   lateWarCode.Contains("BuildFullyLiveVisibleTerritories", StringComparison.Ordinal) &&
                   lateWarCode.Contains("IsForeignPatrolCollectionTileVisible", StringComparison.Ordinal) &&
                   lateWarCode.Contains("FiUnitColWorldPos.GetValue(col)", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must close single-tile & AdminCenter enemy patrol count leaks using full-territory or patroller-tile LiveVisible.");
        });

        run("R21-3 (P1-A1): Squadron heal/upgrade formation+battle-lock+money+resource failure flags and CityRead.Locked dispatch guard", () =>
        {
            string root = FindRepoRoot();
            string careCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxAccess.ArmyCare.cs")));
            Assert(careCode.Contains("\"FillHealUnitsFailures\"", StringComparison.Ordinal) &&
                   careCode.Contains("\"FillUpgradeUnitsFailures\"", StringComparison.Ordinal) &&
                   careCode.Contains("\"IsLockedByBattle\"", StringComparison.Ordinal) &&
                   careCode.Contains("\"CanAfford\"", StringComparison.Ordinal) &&
                   careCode.Contains("SquadronActionFailureFlags.SquadronLockedByBattle", StringComparison.Ordinal) &&
                   careCode.Contains("SquadronActionFailureFlags.NotEnoughMoney", StringComparison.Ordinal) &&
                   careCode.Contains("SquadronActionFailureFlags.NotEnoughStrategicResources", StringComparison.Ordinal) &&
                   careCode.Contains("SquadronFormationCareMask(false,collection)", StringComparison.Ordinal) &&
                   careCode.Contains("SquadronFormationCareMask(true,collection)", StringComparison.Ordinal),
                "SandboxAccess.ArmyCare.cs must invoke SquadronActionHelper.FillHealUnitsFailures/FillUpgradeUnitsFailures and merge SquadronLockedByBattle, NotEnoughMoney, and NotEnoughStrategicResources.");

            string ordersCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrders.cs")));
            int lockedCount = Regex.Matches(ordersCode, @"CityRead\.Locked\(\(\)=>CompleteHumanStateExtractor\.TryResolveOwnSquadronTile\(").Count;
            int totalCalls = Regex.Matches(ordersCode, @"TryResolveOwnSquadronTile\(").Count;
            Assert(lockedCount == 2 && totalCalls == 2,
                $"MilitaryAndCombatOrders.cs must wrap BOTH upgrade_units & heal_units TryResolveOwnSquadronTile calls inside CityRead.Locked (locked={lockedCount}, total={totalCalls}).");
        });

        run("R21-4 (P1-A2): AllyReinforcementCandidate Siege↔Battle ViewerBattleSlot linking & JoinBattle-without-ShareVision closure", () =>
        {
            // (a) Siege↔Battle linking across BattlefieldVisibility.Project AND BattleScope.IsSafe
            var view = BuildBaseView(seat: 2, turn: 40, frame: 500, knownMajors: new[] { 0, 1 });
            var visible = new HashSet<int>(Enumerable.Range(0, 20));
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 950UL,
                NativeBattleIndex = 7,
                BattleType = "Siege",
                BattleState = "ContenderRound",
                ArenaSize = -1,
                IsFinished = false,
                IsAmbush = null,
                BattleTileIndex = 5,
                BattleColumn = 5,
                BattleRow = 0,
                AttackerEmpireIndex = -1,
                DefenderEmpireIndex = -1,
                EmpirePlayingIndex = -1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2,
                    BattleState = "ContenderRound",
                    ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnContenderVerified = false,
                    OwnGroupRole = "Defender",
                    PlayerControlEnabled = false,
                    CurrentTurn = -1,
                    VisibleArenaTiles = new List<int> { 5 }
                }
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 0,
                BattleGuid = 0,
                NativeBattleIndex = 7,
                TileIndex = 5,
                Column = 5,
                Row = 0,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = BattlePhase.ViewerRoleThirdPartyVisible,
                IsVisibleToViewer = true
            });

            BattlefieldVisibility.Project(view);
            Assert(view.Military.ActiveBattles.Count == 1 && view.Military.ActiveBattles[0].ViewerBattleSlot == 0,
                "AllyReinforcementCandidate Siege battle must survive projection at ViewerBattleSlot=0.");
            Assert(view.Military.ActiveSieges.Count == 1 && view.Military.ActiveSieges[0].ViewerBattleSlot == 0,
                "ThirdPartyVisible Siege on matching tile must link ViewerBattleSlot=0 to AllyReinforcementCandidate Siege battle.");
            Assert(BattleScope.IsSafe(view, visible),
                "BattleScope.IsSafe must accept ThirdPartyVisible Siege linked to verified AllyReinforcementCandidate Siege battle.");

            // Mismatched battle type ("Normal") must NOT link in BattleScope or BattlefieldVisibility
            view.Military.ActiveBattles[0].BattleType = "Normal";
            Assert(!BattleScope.IsSafe(view, visible),
                "BattleScope.IsSafe must reject ThirdPartyVisible Siege linked to non-Siege AllyReinforcementCandidate battle.");
            view.Military.ActiveBattles[0].BattleType = "Siege";

            // (b) Bridge source check for JoinBattle-without-ShareVision FoW closure
            string reinfCode = StripCSharpComments(File.ReadAllText(Path.Combine(
                FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "OwnReinforcementFacts.cs")));
            Assert(reinfCode.Contains("\"potentialThirdPartyReinforcement\"", StringComparison.Ordinal) &&
                   reinfCode.Contains("ThirdPartyReinforcementOpportunityNotificationData", StringComparison.Ordinal) &&
                   reinfCode.Contains("bool alliedOriginVisible = canJoinAtt ? attOriginVisible : defOriginVisible;", StringComparison.Ordinal) &&
                   reinfCode.Contains("if (!alliedOriginVisible &&", StringComparison.Ordinal) &&
                   reinfCode.Contains("HasNativeThirdPartyReinforcementAuthorization(liveBattle, viewer, alliedLeader)", StringComparison.Ordinal),
                "OwnReinforcementFacts.cs must require either allied leader origin LiveVisible OR native ThirdPartyReinforcementOpportunity / potentialThirdPartyReinforcement authorization.");
        });

        run("R21-5 (P1-A3): OwnRetreatReceipt cross-turn 3 missing guards & Seat-0 StatusRead pin-retention symmetry", () =>
        {
            var before = BuildBaseView(seat: 1, turn: 40, frame: 500, isReady: true, knownMajors: new[] { 2, 3 });
            var oldBattle = new BattleCompleteState
            {
                BattleGuid = 900UL,
                BattleType = "Normal",
                BattleState = "Confirmation",
                CurrentRound = -1,
                IsFinished = false,
                IsAmbush = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                EmpirePlayingIndex = -1,
                AttackerConfirmationReady = false,
                BattleTileIndex = 1,
                BattleColumn = 1,
                BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 1,
                    BattleState = "Confirmation",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    OwnConfirmationReady = false,
                    CanRetreatNow = true,
                    PlayerControlEnabled = true,
                    CurrentTurn = 40,
                    OwnRetreatInProgress = false
                }
            };
            before.Military.ActiveBattles.Add(oldBattle);
            var cmd = new GameActionCommandDto { ActionId = "rt-r21", ActionType = "retreat_battle", Parameters = new() { ["battleGuid"] = "900" } };
            var ticket = new GameActionResultDto
            {
                ActionId = "rt-r21", ActionType = "retreat_battle", Succeeded = true,
                OrderType = "OrderBattleRetreat", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };

            // (a) Valid cross-turn retreat with matching peer AND verified linked BattleLost verdict -> ACCEPTED
            var afterValid = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2, 3 });
            var validLost = AddBattleLostVerdict(afterValid, notifId: 100, firstSeenTurn: 40, createdTurn: 40, otherEmpire: 2, isRetreat: true, isSiege: false, isAmbush: false);
            var validNote = AddRetreatAftermath(afterValid, 900UL, notifId: 101, firstSeenTurn: 40, createdTurn: 40, ownRole: "Attacker", flags: "UsedToBeDeletionLocked", attacker: 1, defender: 2);
            validNote.ParticipantVerdictNotificationId = validLost.NotificationId;
            Assert(OwnRetreatReceipt.ClosedAcrossTurnBoundary(cmd, ticket, before, afterValid, oldBattle) != null,
                "Valid T->T+1 retreat aftermath with matching peer and compatible carried-over BattleLost must be accepted.");

            // (b) Guard 2: Wrong opponent peer identity MUST be rejected
            var afterWrongPeer = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2, 3 });
            AddRetreatAftermath(afterWrongPeer, 900UL, notifId: 102, firstSeenTurn: 40, createdTurn: 40, ownRole: "Attacker", flags: "UsedToBeDeletionLocked", attacker: 1, defender: 3);
            Assert(OwnRetreatReceipt.ClosedAcrossTurnBoundary(cmd, ticket, before, afterWrongPeer, oldBattle) == null,
                "ClosedAcrossTurnBoundary MUST reject aftermath with mismatched opponent DefenderEmpireIndex.");

            // (c) Guard 3: Incompatible BattleLost verdict (IsRetreat=false) MUST be rejected
            var afterBadVerdict = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2, 3 });
            var badLost = AddBattleLostVerdict(afterBadVerdict, notifId: 103, firstSeenTurn: 40, createdTurn: 40, otherEmpire: 2, isRetreat: false, isSiege: false, isAmbush: false);
            var badVerdictNote = AddRetreatAftermath(afterBadVerdict, 900UL, notifId: 104, firstSeenTurn: 40, createdTurn: 40, ownRole: "Attacker", flags: "UsedToBeDeletionLocked", attacker: 1, defender: 2);
            badVerdictNote.ParticipantVerdictNotificationId = badLost.NotificationId;
            Assert(OwnRetreatReceipt.ClosedAcrossTurnBoundary(cmd, ticket, before, afterBadVerdict, oldBattle) == null,
                "ClosedAcrossTurnBoundary MUST reject BattleAftermath linked to incompatible BattleLost (IsRetreat=false).");

            // (d) Guard 1: Non-siege role mismatch (ViewerRole != OwnGroupRole && !siege) MUST be rejected
            var beforeRoleSwap = BuildBaseView(seat: 1, turn: 40, frame: 500, isReady: true, knownMajors: new[] { 2 });
            var siegeSortieOld = new BattleCompleteState
            {
                BattleGuid = 901UL,
                BattleType = "Siege",
                BattleState = "Confirmation",
                CurrentRound = -1,
                IsFinished = false,
                IsAmbush = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                EmpirePlayingIndex = -1,
                AttackerConfirmationReady = false,
                BattleTileIndex = 1,
                BattleColumn = 1,
                BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 1,
                    BattleState = "Confirmation",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Defender",
                    OwnContenderVerified = true,
                    OwnConfirmationReady = false,
                    CanRetreatNow = true,
                    PlayerControlEnabled = true,
                    CurrentTurn = 40,
                    OwnRetreatInProgress = false
                }
            };
            beforeRoleSwap.Military.ActiveBattles.Add(siegeSortieOld);
            var cmd901 = new GameActionCommandDto { ActionId = "rt-r21-s", ActionType = "retreat_battle", Parameters = new() { ["battleGuid"] = "901" } };
            var ticket901 = new GameActionResultDto
            {
                ActionId = "rt-r21-s", ActionType = "retreat_battle", Succeeded = true,
                OrderType = "OrderBattleRetreat", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var afterRoleSwapNonSiege = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddRetreatAftermath(afterRoleSwapNonSiege, 901UL, notifId: 105, firstSeenTurn: 40, createdTurn: 40, ownRole: "Defender", flags: "UsedToBeDeletionLocked", attacker: 2, defender: 1, wasSiege: false);
            Assert(OwnRetreatReceipt.ClosedAcrossTurnBoundary(cmd901, ticket901, beforeRoleSwap, afterRoleSwapNonSiege, siegeSortieOld) == null,
                "ClosedAcrossTurnBoundary MUST reject ViewerRole != OwnGroupRole when WasSiege=false.");

            // (e) Seat-0 StatusRead pin-retention symmetry in BattlePin & BattlePinRetention
            Assert(BattlePin.StatusRead == 1, "BattlePin.StatusRead must equal native NotificationStatus.Read (1).");
            Assert(BattlePin.ShouldRetainNotification(10, BattlePin.StatusNone, 0, 50, true, false) &&
                   BattlePin.ShouldRetainNotification(10, BattlePin.StatusRead, 0, 50, true, false) &&
                   BattlePin.ShouldRetainNotification(10, BattlePin.StatusRead, 0, null, true, false) &&
                   !BattlePin.ShouldRetainNotification(10, BattlePin.StatusDismissed, 0, 50, true, true) &&
                   !BattlePin.ShouldRetainNotification(10, BattlePin.StatusRead, BattlePin.FlagUsedToBeDeletionLocked, 50, true, true) &&
                   !BattlePin.ShouldRetainNotification(10, BattlePin.StatusRead, 0, 50, false, false),
                "BattlePin.ShouldRetainNotification must retain both StatusNone (0) and StatusRead (1) for unacked own BattleAftermath until Dismissed, with strict 1-turn max.");

            string retentionCode = StripCSharpComments(File.ReadAllText(Path.Combine(
                FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "BattlePinRetention.cs")));
            Assert(retentionCode.Contains("n.NotificationStatus != NotificationStatus.None && n.NotificationStatus != NotificationStatus.Read", StringComparison.Ordinal),
                "BattlePinRetention.cs must retain both NotificationStatus.None and NotificationStatus.Read.");
        });

        run("R21-6 (P2-A1 & P2-A2): Mode B ArmyDecoy rejection & already-acknowledged BombardmentSuffered suppression", () =>
        {
            string root = FindRepoRoot();
            string opsCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Operations.cs")));
            int modeBStart = opsCode.IndexOf("Enum.TryParse(q.InfiltrationType", StringComparison.Ordinal);
            Assert(modeBStart > 0, "Mode B Enum.TryParse(q.InfiltrationType) not found.");
            string modeBHeader = opsCode.Substring(modeBStart, Math.Min(300, opsCode.Length - modeBStart));
            Assert(modeBHeader.Contains("infType == InfiltrationType.ArmyDecoy", StringComparison.Ordinal),
                "Mode B InspectInfiltrationEffectsPreview must reject InfiltrationType.ArmyDecoy.");

            string turnNotifCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "TurnNotificationExtractor.cs")));
            string bombCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "NotificationPayload.Bombardment.cs")));
            Assert(turnNotifCode.Contains("case BombardmentSufferedNotificationData bombardment:", StringComparison.Ordinal) &&
                   turnNotifCode.Contains("NotificationPayload.IsBombardmentStackAcknowledgedByViewer(", StringComparison.Ordinal) &&
                   bombCode.Contains("IsBombardmentStackAcknowledgedByViewer(", StringComparison.Ordinal) &&
                   bombCode.Contains("AcknowledgeEmpireBits", StringComparison.Ordinal) &&
                   bombCode.Contains("info.IsEmpireConcerned(viewerIndex)", StringComparison.Ordinal) &&
                   bombCode.Contains("stackPool.Frame == sFrame && infoPool.Frame == iFrame", StringComparison.Ordinal) &&
                   !bombCode.Contains("PostOrder", StringComparison.Ordinal) &&
                   !turnNotifCode.Contains("PostOrder", StringComparison.Ordinal),
                "TurnNotificationExtractor & NotificationPayload.Bombardment must suppress already-acknowledged BombardmentSuffered notices via AcknowledgeEmpireBits + IsEmpireConcerned with L1 tear-check and zero extra orders.");
        });

        run("R21-7 (Hygiene): Line caps (<= 980), C# 7.3 compliance, and zero LocalEmpire/EffectMapper across Track 1 files", () =>
        {
            string root = FindRepoRoot();
            string[] bridgeAndScopeFiles =
            {
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs",
                "src/PlayerScope/BridgeGuard/LateMapVisibility.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs",
                "src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs",
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs",
                "src/PlayerScope/BridgeGuard/BattlefieldVisibility.cs",
                "src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs",
                "src/PlayerScope/BridgeGuard/BattlePin.cs",
                "src/HumankindLLMBridge/Extractors/BattlePinRetention.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/NotificationPayload.Bombardment.cs",
                "src/HumankindLLMBridge/TurnNotificationExtractor.cs"
            };
            foreach (string rel in bridgeAndScopeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 980, $"{rel} exceeds 980-line cap ({lines.Length} lines).");
                string code = StripCSharpComments(string.Join("\n", lines));
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must NEVER reference LocalEmpire.");
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must NEVER reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !code.Contains("using var ", StringComparison.Ordinal),
                    $"{rel} must remain strict C# 7.3.");
            }

            string[] hostFiles =
            {
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs",
                "src/HumankindArena.Orchestrator/BattleScope.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/OwnRetreatReceipt.cs",
                "src/HumankindArena.Orchestrator/Tests/Round21MilitarySecurityAndCare20Tests.cs"
            };
            foreach (string rel in hostFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 980, $"{rel} exceeds 980-line cap ({lineCount} lines).");
            }
        });
    }
}
