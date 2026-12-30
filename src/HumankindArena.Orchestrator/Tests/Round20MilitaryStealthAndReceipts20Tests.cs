using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round20MilitaryStealthAndReceipts20Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
    private const string DataDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Data.dll";

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source) => Regex.Replace(
        source,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));
            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));
            result[full] = (fields, methods);
        }
        return result;
    }

    private static EmpireCompleteHumanView BuildBaseView(
        int seat = 1, int turn = 40, int frame = 500, bool isReady = false,
        int[]? knownMajors = null, int worldWidth = 12, int worldHeight = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, EmpireName = "R20Seat", EmpireGuid = 1000UL + (ulong)seat,
                IsAlive = true, IsReady = isReady,
                GameId = "r20-game", LoadId = "r20-load", BridgeVersion = ArenaRelease.Current,
                Turn = turn, SandboxFrame = frame,
                WorldWidth = worldWidth, WorldHeight = worldHeight, NumberOfMajorEmpires = 4
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentEraName = "Industrial" }
        };
        v.Economy.MoneyStock = 5000f;
        v.Economy.MoneyStockExact = 5000m;
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        if (knownMajors != null)
        {
            foreach (int m in knownMajors)
                if (m != seat) v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = m, IsSelf = false });
        }
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = worldWidth * worldHeight;
        for (int t = 0; t < 16; t++)
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t, Column = t % worldWidth, Row = t / worldWidth,
                TerrainType = "Plain", VisibilityState = "LiveVisible",
                TerritoryIndex = t < 6 ? 1 : (t < 12 ? 2 : 3),
                BattleUnitIndex = -1, BorderDistance = -1
            });
        }
        v.Map.ExploredTileCount = v.Map.ExploredHexTiles.Count;
        v.Map.VisibleTileCount = v.Map.ExploredHexTiles.Count;
        v.EventsAndNotifications.NotificationCount = 0;
        v.EventsAndNotifications.UnreadableNotificationCount = 0;
        v.EventsAndNotifications.NotificationsTruncated = false;
        return v;
    }

    private static void PutFieldAndPayload(TurnNotificationDto n, string key, object value)
    {
        n.Payload[key] = value;
        n.Fields[key] = Convert.ToString(value, CultureInfo.InvariantCulture)!;
    }

    private static TurnNotificationDto AddBattleAftermath(
        EmpireCompleteHumanView view, ulong battleGuid, int notifId, int firstSeenTurn,
        int? createdTurn, string ownRole, string result, string victoryType,
        string flags, int attacker = 1, int defender = 2, int? viewerOverride = null)
    {
        int me = viewerOverride ?? view.Meta.EmpireIndex;
        var n = new TurnNotificationDto
        {
            Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
            ViewerEmpireIndex = me, NotificationId = notifId, Turn = createdTurn,
            ObservedAtTurn = view.Meta.Turn, FirstSeenTurn = firstSeenTurn,
            IsNewThisTurn = firstSeenTurn == view.Meta.Turn,
            Status = "None", Flags = flags, PayloadComplete = true, Summary = "Aftermath"
        };
        PutFieldAndPayload(n, "BattleGUID", battleGuid);
        PutFieldAndPayload(n, "AttackerEmpireIndex", attacker);
        PutFieldAndPayload(n, "DefenderEmpireIndex", defender);
        PutFieldAndPayload(n, "OwnGroupRole", ownRole);
        PutFieldAndPayload(n, ownRole + "Result", result);
        PutFieldAndPayload(n, ownRole + "Units", 2);
        PutFieldAndPayload(n, ownRole + "DeadUnits", result == "Defeat" ? 2 : 0);
        PutFieldAndPayload(n, "VictoryType", victoryType);
        PutFieldAndPayload(n, "NumberOfRounds", 1);
        PutFieldAndPayload(n, "WasSiege", false);
        PutFieldAndPayload(n, "WasAmbush", false);
        view.EventsAndNotifications.RecentNotifications.Add(n);
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        return n;
    }

    private static BattleCompleteState AddConfirmBattle(EmpireCompleteHumanView view, ulong battleGuid = 900UL, int att = 1, int def = 2)
    {
        int me = view.Meta.EmpireIndex;
        var b = new BattleCompleteState
        {
            BattleGuid = battleGuid, BattleType = "Normal", BattleState = "Confirmation",
            IsFinished = false, IsAmbush = false, CurrentRound = -1, MaximumRoundCount = 3,
            AttackerEmpireIndex = att, DefenderEmpireIndex = def, EmpirePlayingIndex = -1,
            AttackerConfirmationReady = att == me ? false : (bool?)null,
            DefenderConfirmationReady = def == me ? false : (bool?)null,
            ViewerBattleSlot = view.Military.ActiveBattles.Count,
            BattleTileIndex = 1, BattleColumn = 1, BattleRow = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = me, PlayerControlEnabled = true, RequireManualBattles = true,
                BattleState = "Confirmation",
                ViewerRole = att == me ? "Attacker" : "Defender",
                OwnGroupRole = att == me ? "Attacker" : "Defender",
                OwnContenderVerified = true, ForceAIControl = false,
                OwnConfirmationReady = false, CanConfirmNow = true,
                CanRetreatNow = true, OwnRetreatInProgress = false, CurrentTurn = 0,
                VisibleArenaTiles = new List<int> { 0, 1, 2 }
            }
        };
        view.Military.ActiveBattles.Add(b);
        return b;
    }

    private static SquadronCompleteState BuildOwnSquadron(
        int owner = 1, ulong sqGuid = 8801UL, int tile = 5, ulong unitGuid = 88011UL,
        string defName = "Unit_Biplane", float hp = 0.5f, bool hasUpgrade = true,
        string? upgradeTarget = "Unit_Fighter", bool? canUpgrade = true, bool? canHeal = true,
        bool? lockedByBattle = false)
    {
        return new SquadronCompleteState
        {
            SquadronGuid = sqGuid, OwnerEmpireIndex = owner, Name = "1st Wing",
            TileIndex = tile, Column = tile % 12, Row = tile / 12, TerritoryIndex = 1,
            UnitCount = 1, HealthRatio = hp, IsLockedByBattle = lockedByBattle,
            OwnRosterVerified = true, MaxUnitCapacity = 4,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = unitGuid, DefinitionName = defName, HealthRatio = hp,
                    CombatStrength = 48f, CombatStrengthExact = 48m,
                    HasUpgrade = hasUpgrade, UpgradeDefinitionName = upgradeTarget,
                    CanUpgradeNow = canUpgrade, UpgradeResourcesMet = true,
                    UpgradeCost = 200f, UpgradeCostExact = 200m,
                    CanHealNow = canHeal, HealResourcesMet = true,
                    HealCost = 80f, HealCostExact = 80m
                }
            }
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        run("R20-1 (P0-1): T->T+1 post-ready battle closure accepts UsedToBeDeletionLocked (FirstSeen T or T+1) and rejects unflagged/T+2/wrong-battle/non-participant", () =>
        {
            // (a) Exact token matching on Flags
            Assert(ParticipantAftermath.HasFlagToken("UsedToBeDeletionLocked", "UsedToBeDeletionLocked") &&
                   ParticipantAftermath.HasFlagToken("Read | UsedToBeDeletionLocked", "UsedToBeDeletionLocked") &&
                   ParticipantAftermath.HasFlagToken("DeletionLock, UsedToBeDeletionLocked", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken("NotUsedToBeDeletionLocked", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken("UsedToBeDeletionLocked2", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken("DeletionLock", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken("None", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken("", "UsedToBeDeletionLocked") &&
                   !ParticipantAftermath.HasFlagToken(null, "UsedToBeDeletionLocked"),
                "ParticipantAftermath.HasFlagToken must match exact UsedToBeDeletionLocked token only.");

            // (b) TacticalReceipt.HasClosedBattleResult across T->T+1
            var before = BuildBaseView(seat: 1, turn: 40, frame: 500, isReady: true, knownMajors: new[] { 2 });
            var oldBattle = AddConfirmBattle(before, 900UL, att: 1, def: 2);

            // Positive 1: Carried-over from T (FirstSeenTurn=40, IsNewThisTurn=false, UsedToBeDeletionLocked)
            var afterCarryT = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterCarryT, 900UL, 101, firstSeenTurn: 40, createdTurn: 40, "Attacker", "Victory", "Elimination", "UsedToBeDeletionLocked");
            var parsedT = ParticipantAftermath.Recent(afterCarryT).Single();
            Assert(parsedT.UsedToBeDeletionLocked && !parsedT.IsNewThisTurn && parsedT.FirstSeen == 40,
                "ParticipantAftermath.Recent must expose UsedToBeDeletionLocked=true and IsNewThisTurn=false.");
            Assert(SimulationOrderToolHandler.HasClosedBattleResult(before, afterCarryT, oldBattle, out _),
                "T->T+1 closure with UsedToBeDeletionLocked + FirstSeen=T (!IsNewThisTurn) must succeed.");

            // Positive 2 (R20 fix): Post-ready closure first seen on T+1 (FirstSeenTurn=41, IsNewThisTurn=true, UsedToBeDeletionLocked)
            var afterPostReady = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterPostReady, 900UL, 102, firstSeenTurn: 41, createdTurn: 40, "Attacker", "Victory", "Elimination", "Read|UsedToBeDeletionLocked");
            var parsedPostReady = ParticipantAftermath.Recent(afterPostReady).Single();
            Assert(parsedPostReady.UsedToBeDeletionLocked && parsedPostReady.IsNewThisTurn && parsedPostReady.FirstSeen == 41,
                "Post-ready notice must expose UsedToBeDeletionLocked=true and IsNewThisTurn=true.");
            Assert(SimulationOrderToolHandler.HasClosedBattleResult(before, afterPostReady, oldBattle, out _),
                "T->T+1 post-ready closure with UsedToBeDeletionLocked + FirstSeen=T+1 (IsNewThisTurn) must succeed.");

            // Negative 1: Missing UsedToBeDeletionLocked flag (even with FirstSeen=T or FirstSeen=T+1)
            var afterNoFlagT = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterNoFlagT, 900UL, 103, firstSeenTurn: 40, createdTurn: 40, "Attacker", "Victory", "Elimination", "None");
            Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before, afterNoFlagT, oldBattle, out _),
                "T->T+1 notice without UsedToBeDeletionLocked (FirstSeen=T) must be rejected.");

            var afterNoFlagT1 = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterNoFlagT1, 900UL, 104, firstSeenTurn: 41, createdTurn: 41, "Attacker", "Victory", "Elimination", "DeletionLock");
            Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before, afterNoFlagT1, oldBattle, out _),
                "T->T+1 notice with DeletionLock instead of UsedToBeDeletionLocked must be rejected.");

            // Negative 2: T+2 boundary
            var afterT2 = BuildBaseView(seat: 1, turn: 42, frame: 520, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterT2, 900UL, 105, firstSeenTurn: 42, createdTurn: 40, "Attacker", "Victory", "Elimination", "UsedToBeDeletionLocked");
            Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before, afterT2, oldBattle, out _),
                "T->T+2 aftermath must always be rejected.");

            // Negative 3: Wrong battle GUID
            var afterWrongBattle = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            AddBattleAftermath(afterWrongBattle, 999UL, 106, firstSeenTurn: 41, createdTurn: 40, "Attacker", "Victory", "Elimination", "UsedToBeDeletionLocked");
            Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before, afterWrongBattle, oldBattle, out _),
                "Wrong battle GUID must be rejected.");

            // Negative 4: Non-participant empire (battle between 2 and 3, viewer is 1)
            var afterNonPart = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2, 3 });
            AddBattleAftermath(afterNonPart, 900UL, 107, firstSeenTurn: 41, createdTurn: 40, "Attacker", "Victory", "Elimination", "UsedToBeDeletionLocked", attacker: 2, defender: 3);
            Assert(!SimulationOrderToolHandler.HasClosedBattleResult(before, afterNonPart, oldBattle, out _),
                "Non-participant aftermath must be rejected.");

            // (c) OwnRetreatReceipt.ClosedAcrossTurnBoundary across T->T+1
            var retCmd = new GameActionCommandDto { ActionId = "rt-r20", ActionType = "retreat_battle", Parameters = new() { ["battleGuid"] = "900" } };
            var retTicket = new GameActionResultDto
            {
                ActionId = "rt-r20", ActionType = "retreat_battle", Succeeded = true,
                OrderType = "OrderBattleRetreat", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var afterRetPostReady = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            var retNote = AddBattleAftermath(afterRetPostReady, 900UL, 108, firstSeenTurn: 41, createdTurn: 40, "Attacker", "Defeat", "Retreat", "UsedToBeDeletionLocked");
            PutFieldAndPayload(retNote, "NumberOfRounds", 0);
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, retCmd, retTicket, before, afterRetPostReady)?.Outcome == OrderOutcomeKind.Applied,
                "OwnRetreatReceipt T->T+1 post-ready closure (FirstSeen=T+1, IsNewThisTurn=true, UsedToBeDeletionLocked) must be Applied.");

            var afterRetNoFlag = BuildBaseView(seat: 1, turn: 41, frame: 510, isReady: false, knownMajors: new[] { 2 });
            var retNoteNoFlag = AddBattleAftermath(afterRetNoFlag, 900UL, 109, firstSeenTurn: 40, createdTurn: 40, "Attacker", "Defeat", "Retreat", "None");
            PutFieldAndPayload(retNoteNoFlag, "NumberOfRounds", 0);
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, retCmd, retTicket, before, afterRetNoFlag) == null,
                "OwnRetreatReceipt T->T+1 without UsedToBeDeletionLocked must be rejected.");

            var afterRetT2 = BuildBaseView(seat: 1, turn: 42, frame: 520, isReady: false, knownMajors: new[] { 2 });
            var retNoteT2 = AddBattleAftermath(afterRetT2, 900UL, 110, firstSeenTurn: 42, createdTurn: 40, "Attacker", "Defeat", "Retreat", "UsedToBeDeletionLocked");
            PutFieldAndPayload(retNoteT2, "NumberOfRounds", 0);
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, retCmd, retTicket, before, afterRetT2) == null,
                "OwnRetreatReceipt T->T+2 must be rejected.");
        });

        run("R20-2 (P0-2): Tactical stealth TagAsAbilities[27] + Battle.DetectionMap fail-closed in instant_battle and Squadron RequestStealthRegenNet", () =>
        {
            // (a) UnitHasTacticalStealth checks TagAsAbilities[27] AND StealthValue > 0, fail-closed on null/short
            var tagsNone = new bool[32];
            var tagsStealth = new bool[32];
            tagsStealth[27] = true;
            Assert(CombatPreviewChecks.UnitHasTacticalStealth(tagsStealth, 0m),
                "Unit with TagAsAbilities[27]=true must be treated as stealthed even when StealthValue==0.");
            Assert(CombatPreviewChecks.UnitHasTacticalStealth(tagsNone, 15m),
                "Unit with StealthValue>0 must be treated as stealthed even when TagAsAbilities[27]==false.");
            Assert(!CombatPreviewChecks.UnitHasTacticalStealth(tagsNone, 0m),
                "Unit with TagAsAbilities[27]==false and StealthValue==0 must not be flagged stealthed.");
            Assert(CombatPreviewChecks.UnitHasTacticalStealth(null, 0m) &&
                   CombatPreviewChecks.UnitHasTacticalStealth(new bool[27], 0m) &&
                   CombatPreviewChecks.UnitHasTacticalStealth(tagsNone, null),
                "Null/short TagAsAbilities or null StealthValue must fail closed.");

            // (b) IsSimplifiedEnemyVisibleForInstantPreview fail-closed on undetected/undeployed tactical stealth
            Assert(CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(true, false, true, false),
                "Own units stay visible.");
            Assert(CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(false, true, false, false),
                "Visible non-stealth enemy unit stays visible.");
            Assert(!CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(false, false, false, true),
                "Fogged/invisible enemy collection must fail closed.");
            Assert(!CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(false, true, true, false),
                "Tactical-stealth enemy not detected in Battle.DetectionMap (or undeployed) must fail closed.");
            Assert(CombatPreviewChecks.IsSimplifiedEnemyVisibleForInstantPreview(false, true, true, true),
                "Tactical-stealth enemy detected in Battle.DetectionMap with visible collection may pass.");

            // (c) Squadron RequestStealthRegenNet preview checks & panel selector
            var view = BuildBaseView(seat: 1, turn: 40, frame: 500);
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 7701UL, OwnerEmpireIndex = 1, TileIndex = 2 });
            view.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 5));
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealth:8801", view, out var sqReq) &&
                   sqReq != null && sqReq.Kind == CombatPreviewChecks.StealthRegenKind &&
                   sqReq.SquadronGuid == 8801UL && !sqReq.ArmyGuid.HasValue,
                "stealth:<squadronGuid> must bind SquadronGuid when matching own squadron.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealth:squadron:8801", view, out var sqExplicit) &&
                   sqExplicit != null && sqExplicit.SquadronGuid == 8801UL && !sqExplicit.ArmyGuid.HasValue,
                "stealth:squadron:<squadronGuid> must bind SquadronGuid.");
            sqReq!.Viewer = 1; sqReq.Turn = 40; sqReq.GameId = "r20-game"; sqReq.LoadId = "r20-load";
            var sqResp = new NativeCombatQueryResponse
            {
                Selection = sqReq, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                StealthRegen = new StealthRegenPreviewDto
                {
                    ArmyGuid = 0UL, SquadronGuid = 8801UL,
                    Lines = new List<StealthRegenLineDto> { new() { Line = "Base", GainExact = 5m, BaseValue = "5" } }
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, sqReq, sqResp),
                "SafeResponse must accept own Squadron StealthRegen preview.");
            sqResp.StealthRegen.ArmyGuid = 7701UL;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, sqReq, sqResp),
                "SafeResponse must reject StealthRegen response setting both ArmyGuid and SquadronGuid.");
            sqResp.StealthRegen.ArmyGuid = 0UL;
            sqResp.StealthRegen.SquadronGuid = 9999UL;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, sqReq, sqResp),
                "SafeResponse must reject mismatched/foreign SquadronGuid.");

            // (d) Bridge source verification
            string opsCode = StripCSharpComments(File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Operations.cs")));
            Assert(opsCode.Contains("FiUnitTagAsAbilities", StringComparison.Ordinal) &&
                   opsCode.Contains("MiBattleUnitHasUnitTag", StringComparison.Ordinal) &&
                   opsCode.Contains("CombatPreviewReadBattleVision(liveBattle, game, viewer, out var battleVis, out var battleDet)", StringComparison.Ordinal) &&
                   !opsCode.Contains("CombatPreviewReadBattleVision(liveBattle, game, viewer, out var battleVis, out _)", StringComparison.Ordinal) &&
                   opsCode.Contains("q.SquadronGuid", StringComparison.Ordinal),
                "CombatAndAirPreviews.Operations.cs must check TagAsAbilities/HasUnitTag, inspect battleDet without discarding, and support SquadronGuid in InspectStealthRegenPreview.");
        });

        run("R20-3 (P1-3): Third-party ally reinforcement candidate works end-to-end without leaking ambush/fogged/private battle data or triggering hard-locks", () =>
        {
            var before = BuildBaseView(seat: 2, turn: 40, frame: 500, knownMajors: new[] { 0, 1 });
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7201UL, OwnerEmpireIndex = 2, TileIndex = 3, Column = 3, Row = 0,
                UnitsTotalCount = 1, Units = new List<UnitCompleteState> { new() { UnitGuid = 72011UL, DefinitionName = "Unit_Swordsman", HealthRatio = 1f } }
            });
            var allyBattle = new BattleCompleteState
            {
                BattleGuid = 950UL, NativeBattleIndex = 4, BattleState = "ContenderRound", BattleType = null,
                BattleTileIndex = 1, BattleColumn = 1, BattleRow = 0, ArenaSize = -1,
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2, BattleState = "ContenderRound",
                    ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnContenderVerified = false, OwnGroupRole = "Attacker",
                    PlayerControlEnabled = false, CurrentTurn = -1,
                    VisibleArenaTiles = new List<int> { 1, 2 },
                    VisibleReinforcementEdges = new List<int> { 2 }
                },
                Reinforcements = new List<BattleReinforcementDto>
                {
                    new()
                    {
                        ArmyGuid = 7201UL, EmpireIndex = 2, TileIndex = 3,
                        Role = "Attacker", IsThirdParty = true, OwnCandidate = true, IsVisibleToViewer = true,
                        CanJoinHere = false, CanJoin = false, DestinationTileIndex = 2, CanJoinAtDestination = true
                    }
                }
            };
            before.Military.ActiveBattles.Add(allyBattle);
            BattlefieldVisibility.Project(before);

            var visible = new HashSet<int>(before.Map.ExploredHexTiles.Select(h => h.TileIndex));
            Assert(before.Military.ActiveBattles.Count == 1 &&
                   TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) &&
                   !TacticalGuard.Participant(allyBattle, 2) &&
                   MandatoryDecisionService.GetBattleHardLockBattles(before).Count == 0 &&
                   BattleScope.IsSafe(before, visible),
                "Verified allied non-contender candidate must survive projection, pass BattleScope, and never trigger a hard-lock.");

            // CompactSafe accepts ally candidate
            var compact = BuildBaseView(seat: 2, turn: 40, frame: 500, knownMajors: new[] { 0, 1 });
            compact.Map.HexTilesIncluded = false;
            compact.Map.ExploredHexTiles.Clear();
            compact.Military = PublicBattleMarker.WithoutPinLocations(before.Military);
            Assert(PublicBattleMarker.CompactSafe(compact), "CompactSafe must accept verified AllyReinforcementCandidate.");

            // Validator accepts join_battle and goto_and_join_battle to visible edge 2, rejects non-edge tile 4
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionId = "v1", ActionType = "join_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "950", ["armyGuid"] = "7201" } }, before) == null,
                "Allied non-contender candidate must pass join_battle preflight.");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionId = "v2", ActionType = "goto_and_join_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "950", ["armyGuid"] = "7201", ["tileIndex"] = "2" } }, before) == null,
                "Allied non-contender candidate must pass goto_and_join_battle preflight to visible edge.");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionId = "v3", ActionType = "goto_and_join_battle",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "950", ["armyGuid"] = "7201", ["tileIndex"] = "4" } }, before) != null,
                "goto_and_join_battle to non-edge tile must be rejected.");

            // EngagementEvidence accepts transition from AllyReinforcementCandidate -> verified Reinforcement contender
            var afterJoined = BuildBaseView(seat: 2, turn: 40, frame: 505, knownMajors: new[] { 0, 1 });
            afterJoined.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7201UL, OwnerEmpireIndex = 2, TileIndex = 2, Column = 2, Row = 0,
                ViewerBattleSlot = 0, OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = true },
                UnitsTotalCount = 1, Units = new List<UnitCompleteState> { new() { UnitGuid = 72011UL, DefinitionName = "Unit_Swordsman", HealthRatio = 1f } }
            });
            afterJoined.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 950UL, ViewerBattleSlot = 0, BattleState = "ContenderRound", BattleType = "Normal",
                BattleTileIndex = 1, BattleColumn = 1, BattleRow = 0,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2, BattleState = "ContenderRound", ViewerRole = "Reinforcement",
                    OwnContenderVerified = true, OwnGroupRole = "Attacker", CurrentTurn = 0
                }
            });
            var joinCmd = new GameActionCommandDto { ActionId = "jn-1", ActionType = "join_battle", Parameters = new() { ["battleGuid"] = "950", ["armyGuid"] = "7201" } };
            var joinTicket = new GameActionResultDto { ActionId = "jn-1", ActionType = "join_battle", Succeeded = true, OrderType = "OrderJoinBattle", OrderResponse = "Valid", PostOrderResponse = "Valid" };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, joinCmd, joinTicket, before, afterJoined).Outcome == OrderOutcomeKind.Applied,
                "EngagementEvidence must verify ally transition from AllyReinforcementCandidate -> Reinforcement contender.");
            afterJoined.Military.ActiveBattles[0].ViewerTurn.OwnGroupRole = "Defender";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, joinCmd, joinTicket, before, afterJoined).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "EngagementEvidence must reject ally join with mismatched OwnGroupRole.");

            // Negative leak guards: ambush, private fields, units, report, or fogged origin MUST fail
            allyBattle.IsAmbush = true; Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Ambush flag must fail."); allyBattle.IsAmbush = null;
            allyBattle.AttackerEmpireIndex = 0; Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Leaked leader must fail."); allyBattle.AttackerEmpireIndex = -1;
            allyBattle.CurrentRound = 1; Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Leaked round must fail."); allyBattle.CurrentRound = null;
            allyBattle.IsNavalBattle = true; Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Leaked IsNavalBattle must fail."); allyBattle.IsNavalBattle = null;
            allyBattle.Report = new BattleReportDto(); Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Leaked report must fail."); allyBattle.Report = null;
            allyBattle.BattleUnits.Add(new BattleUnitDto { EmpireIndex = 0, TileIndex = 1, Column = 1, Row = 0, IsVisibleToViewer = true });
            Assert(!TacticalGuard.AllyReinforcementCandidate(allyBattle, 2) && !BattleScope.IsSafe(before, visible), "Leaked unit must fail."); allyBattle.BattleUnits.Clear();
            visible.Remove(1);
            Assert(!BattleScope.IsSafe(before, visible), "Fogged battle origin must fail BattleScope.");

            // Source checks on Bridge ally reinforcement gate
            string ownReinfCode = StripCSharpComments(File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "OwnReinforcementFacts.cs")));
            Assert(ownReinfCode.Contains("HasJoinBattleAbility", StringComparison.Ordinal) &&
                   ownReinfCode.Contains("FiBattleIsAmbush", StringComparison.Ordinal) &&
                   ownReinfCode.Contains("if (canJoinAtt == canJoinDef) return false;", StringComparison.Ordinal) &&
                   ownReinfCode.Contains("IsBattleOriginVisibleToViewer", StringComparison.Ordinal) &&
                   ownReinfCode.Contains("CanJoinAtVisibleDestination", StringComparison.Ordinal),
                "OwnReinforcementFacts.cs must enforce !IsAmbush, HasJoinBattleAbility XOR, visible origin, and 0-bit-leak CanJoinAtVisibleDestination.");
        });

        run("R20-4 (P1-4): Squadron upgrade_units and heal_units work across translator, preflight, MaintenanceEvidence, and MilitaryDiffVerifier", () =>
        {
            var before = BuildBaseView(seat: 1, turn: 40, frame: 500);
            before.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 5, unitGuid: 88011UL, defName: "Unit_Biplane", hp: 0.5f));
            var afterUpgraded = BuildBaseView(seat: 1, turn: 40, frame: 505);
            afterUpgraded.Economy.MoneyStock = 4800f;
            afterUpgraded.Economy.MoneyStockExact = 4800m;
            afterUpgraded.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 5, unitGuid: 88011UL, defName: "Unit_Fighter", hp: 0.5f, hasUpgrade: false, upgradeTarget: null, canUpgrade: false));

            var afterHealed = BuildBaseView(seat: 1, turn: 40, frame: 505);
            afterHealed.Economy.MoneyStock = 4920f;
            afterHealed.Economy.MoneyStockExact = 4920m;
            afterHealed.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 5, unitGuid: 88011UL, defName: "Unit_Biplane", hp: 1.0f, canHeal: false));

            // (a) Translator + Preflight positive
            var (upErr, upCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("sq-up-1", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "upgrade", ["armyId"] = "8801", ["units"] = "88011" }, before);
            Assert(upErr == null && upCmd != null && upCmd.ActionType == "upgrade_units" &&
                   upCmd.Parameters["entityGuid"] == "8801" && upCmd.Parameters["upgradeNames"] == "Unit_Fighter",
                $"Squadron upgrade translation failed: {upErr}");
            Assert(SimulationOrderToolHandler.ValidateUpgradeUnitsPreflight(before, upCmd!.Parameters) == null,
                "ValidateUpgradeUnitsPreflight must accept valid own Squadron.");

            var (hlErr, hlCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("sq-hl-1", "army_upkeep",
                new Dictionary<string, string> { ["op"] = "heal", ["armyId"] = "8801", ["units"] = "88011" }, before);
            Assert(hlErr == null && hlCmd != null && hlCmd.ActionType == "heal_units" &&
                   hlCmd.Parameters["entityGuid"] == "8801" && hlCmd.Parameters["unitGuids"] == "88011",
                $"Squadron heal translation failed: {hlErr}");
            Assert(SimulationOrderToolHandler.ValidateHealUnitsPreflight(before, hlCmd!.Parameters) == null,
                "ValidateHealUnitsPreflight must accept valid own Squadron.");

            // (b) Negative preflight guards: battle-locked squadron, full-HP heal, wrong unit ownership
            var lockedView = BuildBaseView(seat: 1, turn: 40, frame: 500);
            lockedView.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 5, lockedByBattle: true));
            Assert(SimulationOrderToolHandler.ValidateUpgradeUnitsPreflight(lockedView, upCmd.Parameters) != null &&
                   SimulationOrderToolHandler.ValidateHealUnitsPreflight(lockedView, hlCmd.Parameters) != null,
                "Battle-locked squadron must be rejected for both upgrade and heal.");
            Assert(SimulationOrderToolHandler.ValidateHealUnitsPreflight(afterHealed, hlCmd.Parameters) != null,
                "Full-HP squadron unit must be rejected for heal.");

            // (c) Live MaintenanceEvidence verification (Bridge >= 0.6.20)
            var upTicket = new GameActionResultDto { ActionId = upCmd.ActionId, ActionType = "upgrade_units", Succeeded = true, OrderType = "OrderUpgradeUnits", OrderResponse = "Valid" };
            // A changed unit without a matching native post result is not an applied command.
            void Unconfirmed(string label)
            {
                var trial=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,upCmd,upTicket,before,afterUpgraded);
                Assert(trial.Outcome==OrderOutcomeKind.PendingOrUnverified,"Unbound squadron upgrade: "+label);
            }
            Unconfirmed("missing post result");
            upTicket.PostOrderResponse="Valid";
            Unconfirmed("missing numeric post code");
            upTicket.PostOrderResponseValue=0;
            Unconfirmed("incorrect post code");
            upTicket.PostOrderResponseValue=1;
            upTicket.ActionId="different";
            Unconfirmed("wrong action");
            upTicket.ActionId=upCmd.ActionId;
            afterUpgraded.Meta.LoadId="different";
            Unconfirmed("another load");
            afterUpgraded.Meta.LoadId=before.Meta.LoadId;
            var upRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, upCmd, upTicket, before, afterUpgraded);
            Assert(upRes.Outcome == OrderOutcomeKind.Applied && upRes.Feedback.Contains("Squadron 8801", StringComparison.Ordinal),
                $"Live Squadron upgrade must verify as Applied, got {upRes.Outcome}: {upRes.Feedback}");
            var upUnchanged = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, upCmd, upTicket, before, BuildBaseView(seat: 1, turn: 40, frame: 505));
            Assert(upUnchanged.Outcome == OrderOutcomeKind.PendingOrUnverified, "Missing Squadron after upgrade must stay PendingOrUnverified.");

            var hlTicket = new GameActionResultDto { ActionId = hlCmd.ActionId, ActionType = "heal_units", Succeeded = true, OrderType = "OrderHealUnits", OrderResponse = "Valid" };
            var hlRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, hlCmd, hlTicket, before, afterHealed);
            Assert(hlRes.Outcome == OrderOutcomeKind.Applied && hlRes.Feedback.Contains("Squadron 8801", StringComparison.Ordinal),
                $"Live Squadron heal must verify as Applied, got {hlRes.Outcome}: {hlRes.Feedback}");

            // (d) Legacy MilitaryDiffVerifier path (Bridge < SupportsLiveOrders)
            before.Meta.BridgeVersion = "0.6.9";
            afterUpgraded.Meta.BridgeVersion = "0.6.9";
            afterHealed.Meta.BridgeVersion = "0.6.9";
            var legUp = SimulationOrderToolHandler.VerifySimulationStateDiff(1, upCmd, upTicket, before, afterUpgraded);
            Assert(legUp.VerifiedOk && legUp.Feedback.Contains("Squadron `8801`", StringComparison.Ordinal),
                $"Legacy MilitaryDiffVerifier must verify Squadron upgrade: {legUp.Feedback}");
            var legHl = SimulationOrderToolHandler.VerifySimulationStateDiff(1, hlCmd, hlTicket, before, afterHealed);
            Assert(legHl.VerifiedOk && legHl.Feedback.Contains("Squadron `8801`", StringComparison.Ordinal),
                $"Legacy MilitaryDiffVerifier must verify Squadron heal: {legHl.Feedback}");
            var foreignAfter = BuildBaseView(seat: 1, turn: 40, frame: 505);
            foreignAfter.Meta.BridgeVersion = "0.6.9";
            foreignAfter.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 2, sqGuid: 8801UL, tile: 5, unitGuid: 88011UL, defName: "Unit_Fighter", hp: 1.0f));
            Assert(!SimulationOrderToolHandler.VerifySimulationStateDiff(1, hlCmd, hlTicket, before, foreignAfter).VerifiedOk,
                "MilitaryDiffVerifier must reject foreign-owned squadron.");
        });

        run("R20-5 (P1-5): Nuclear readiness TargetOutOfRange enforcement, FoW-safe WillDeclareWar auto-war warning, and active nuclear strike unmet-empire masking", () =>
        {
            // (a) Range check boundaries
            Assert(CombatPreviewChecks.IsWithinNuclearRange(0, 6) &&
                   CombatPreviewChecks.IsWithinNuclearRange(6, 6) &&
                   !CombatPreviewChecks.IsWithinNuclearRange(7, 6) &&
                   !CombatPreviewChecks.IsWithinNuclearRange(-1, 6),
                "IsWithinNuclearRange must strictly enforce 0 <= distance <= maxAttackRange.");

            // (b) EvaluateNuclearAutoWar FoW & diplomacy truth table
            var view = BuildBaseView(seat: 1, turn: 40, frame: 500, knownMajors: new[] { 2, 3 });
            view.Military.OwnSquadrons.Add(BuildOwnSquadron(owner: 1, sqGuid: 8801UL, tile: 0));
            // Territory 1 (tiles 0..5): known major 2 (Peace -> WillDeclareWar=true)
            // Territory 2 (tiles 6..11): known major 3 (War -> WillDeclareWar=false)
            // Territory 3 (tiles 12..15): UNMET major 0 (NOT in KnownFameStandings -> WillDeclareWar MUST be null!)
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 2 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 3 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, DiplomaticState = "Peace", IsAtWar = false });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 3, DiplomaticState = "War", IsAtWar = true });

            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == true,
                "Known major target with DiplomaticAbilityCannotNuclearStrike must report WillDeclareWar=true (war declaration required first).");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotAttackAlly") == false,
                "Ally/Vassal/Truce target (DiplomaticAbilityCannotAttackAlly) must report WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 7, "None") == false,
                "Known empire already at War (None) must set WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 13, "DiplomaticAbilityCannotNuclearStrike") == null,
                "Unmet empire territory MUST withhold WillDeclareWar (null) to prevent FoW identity/state leak.");

            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 1; // own
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == false,
                "Own territory must not warn WillDeclareWar.");
            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 5; // minor (>= NumberOfMajorEmpires=4)
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 1, "DiplomaticAbilityCannotNuclearStrike") == false,
                "Minor empire territory must not warn WillDeclareWar.");
            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 2; // restore known major at Peace

            // (c) SafeResponse checks for out-of-range TargetOutOfRange AND WillDeclareWar anti-leak
            var nukeReq = new NativeCombatQueryRequest
            {
                Viewer = 1, Turn = 40, GameId = "r20-game", LoadId = "r20-load",
                Kind = CombatPreviewChecks.NuclearReadinessKind, SquadronGuid = 8801UL, TileIndex = 1
            };
            var outOfRangeResp = new NativeCombatQueryResponse
            {
                Selection = nukeReq, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = null, TargetFailureFlags = "TargetOutOfRange", CanStrikeTarget = false, WillDeclareWar = null
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, nukeReq, outOfRangeResp),
                "SafeResponse must accept out-of-range TargetOutOfRange with CanStrikeTarget=false.");
            outOfRangeResp.NuclearReadiness.CanStrikeTarget = true;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, nukeReq, outOfRangeResp),
                "SafeResponse must reject CanStrikeTarget=true when TargetExists!=true.");

            var warWarnResp = new NativeCombatQueryResponse
            {
                Selection = nukeReq, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 1, TargetColumn = 1, TargetRow = 0,
                    TargetExists = true, TargetFailureFlags = "DiplomaticAbilityCannotNuclearStrike", CanStrikeTarget = false, WillDeclareWar = true
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, nukeReq, warWarnResp),
                "SafeResponse must accept verified WillDeclareWar=true when DiplomaticAbilityCannotNuclearStrike blocks launch until war is declared.");

            // Forged WillDeclareWar on unmet empire tile 13 MUST be rejected by SafeResponse
            var unmetReq = new NativeCombatQueryRequest
            {
                Viewer = 1, Turn = 40, GameId = "r20-game", LoadId = "r20-load",
                Kind = CombatPreviewChecks.NuclearReadinessKind, SquadronGuid = 8801UL, TileIndex = 13
            };
            var unmetLeakResp = new NativeCombatQueryResponse
            {
                Selection = unmetReq, SandboxFrame = 500, Succeeded = true, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 8801UL,
                    Units = new List<NuclearReadinessUnitDto> { new() { UnitGuid = 88011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 13, TargetColumn = 1, TargetRow = 1,
                    TargetExists = true, TargetFailureFlags = "DiplomaticAbilityCannotNuclearStrike", CanStrikeTarget = false, WillDeclareWar = true
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, unmetReq, unmetLeakResp),
                "SafeResponse must reject WillDeclareWar leaked on an unmet empire's territory.");

            // (d) Source checks for Nuclear range check BEFORE GetNuclearFailureFlags + ExtractActiveNuclearStrikes FoW masking
            string root = FindRepoRoot();
            string nukeCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Nuclear.cs")));
            int rangeIdx = nukeCode.IndexOf("SquadronActionFailureFlags.TargetOutOfRange", StringComparison.Ordinal);
            int flagsIdx = nukeCode.IndexOf("MiGetNuclearFailureFlags.Invoke", StringComparison.Ordinal);
            Assert(rangeIdx > 0 && flagsIdx > rangeIdx &&
                   nukeCode.Contains("new WorldPosition(tile).GetDistance(sqPos)", StringComparison.Ordinal) &&
                   nukeCode.Contains("FiSqAttackRangeNuke", StringComparison.Ordinal) &&
                   nukeCode.Contains("EvaluateNuclearAutoWar", StringComparison.Ordinal),
                "CombatAndAirPreviews.Nuclear.cs must check distance > AttackRange BEFORE GetNuclearFailureFlags and surface WillDeclareWar.");

            string milCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs")));
            Assert(milCode.Contains("DiplomaticViewerRules.KnownMajorOrUnknown(meta, ns.InstigatorEmpireIndex)", StringComparison.Ordinal) &&
                   milCode.Contains("DiplomaticViewerRules.KnownMajorOrUnknown(meta, ns.TargetEmpireIndex)", StringComparison.Ordinal),
                "ExtractActiveNuclearStrikes must mask unmet InstigatorEmpireIndex and TargetEmpireIndex via DiplomaticViewerRules.KnownMajorOrUnknown.");
        });

        run("R20-6 (P1-6): Air-patrol visibility over live territory with fogged airbase, IsStealthForBattle TagAsAbilities[27], OwnBattleDeathObserver guard & OwnBattleEligibility caching", () =>
        {
            // (a) Foreign air patrollers counted over live-visible territory when !IsCollectionInvisible
            Assert(CombatPreviewChecks.ShouldCountForeignAirPatroller(true, false),
                "Visible foreign patroller over live-visible territory must be counted regardless of fogged airbase.");
            Assert(!CombatPreviewChecks.ShouldCountForeignAirPatroller(true, true),
                "Stealth-invisible foreign patroller must NOT be counted.");
            Assert(!CombatPreviewChecks.ShouldCountForeignAirPatroller(true, null),
                "Unreadable stealth visibility must fail closed.");
            Assert(!CombatPreviewChecks.ShouldCountForeignAirPatroller(false, false),
                "Fogged territory must NEVER count foreign patrollers.");

            // (b) UnitIsStealthForBattle aligns strictly with Unit.TagAsAbilities[27]
            var tStealth = new bool[32]; tStealth[27] = true;
            var tPlain = new bool[32];
            Assert(CombatPreviewChecks.UnitIsStealthForBattle(tStealth) == true &&
                   CombatPreviewChecks.UnitIsStealthForBattle(tPlain) == false &&
                   CombatPreviewChecks.UnitIsStealthForBattle(new bool[20]) == null &&
                   CombatPreviewChecks.UnitIsStealthForBattle(null) == null,
                "UnitIsStealthForBattle must match Unit.TagAsAbilities[27] strictly.");

            // (c) Source checks across LateWarTelemetryExtractor, OwnBattleDeathObserver, OwnBattleEligibility
            string root = FindRepoRoot();
            string lateWar = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs")));
            Assert(!lateWar.Contains("isStealthForBattle = !hasTrespassing.Value", StringComparison.Ordinal) &&
                   lateWar.Contains("CombatPreviewChecks.UnitIsStealthForBattle(tags)", StringComparison.Ordinal) &&
                   lateWar.Contains("CombatPreviewChecks.ShouldCountForeignAirPatroller(canObservePatroller, ReadForeignCollectionInvisible(col, simMe))", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must remove !hasTrespassing override and gate foreign air patrols on AdminCenter/patroller-tile visibility + IsCollectionInvisible.");

            string deathObs = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OwnBattleDeathObserver.cs")));
            int lethalIdx = deathObs.IndexOf("BattleDeathChecks.NativeMatch", StringComparison.Ordinal);
            int guardIdx = deathObs.LastIndexOf("if (ambiguous || CountUnexpectedAttackChildren(attack)!=0 ||", lethalIdx, StringComparison.Ordinal);
            Assert(lethalIdx > 0 && guardIdx > 0 && guardIdx < lethalIdx &&
                   deathObs.Substring(guardIdx, lethalIdx - guardIdx).Contains("attack.AdditionalData!=unchecked((int)w.Contact)", StringComparison.Ordinal) &&
                   !deathObs.Contains("bool wallOnly=", StringComparison.Ordinal),
                "OwnBattleDeathObserver.cs must remove dead wallOnly and guard lethal death path with ambiguous, unexpected children, and AdditionalData.");

            string elig = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "OwnBattleEligibility.cs")));
            int validateStart = elig.IndexOf("private static bool? Validate(", StringComparison.Ordinal);
            Assert(elig.Contains("FiDepartmentOfBattles", StringComparison.Ordinal) &&
                   elig.Contains("FiDepartmentOfForeignAffairs", StringComparison.Ordinal) &&
                   elig.Contains("MiValidateBattleCreation", StringComparison.Ordinal) &&
                   elig.Contains("MiHasAttackDiplomaticAbility", StringComparison.Ordinal) &&
                   elig.Contains("ConcurrentDictionary<string, MethodInfo> ValidatorCache", StringComparison.Ordinal) &&
                   validateStart > 0 &&
                   !elig.Substring(validateStart).Contains("AccessTools.Field(", StringComparison.Ordinal),
                "OwnBattleEligibility.cs must statically cache DepartmentOfBattles/ForeignAffairs reflection handles.");
        });

        run("R20-7 (P2-7): Battle IsNavalBattle, BattleReportUnitDto IsStealth, Squadron AircraftCarrierArmyGuid/MaxUnitCapacity, Siege NextSiegeEngine/SpawnedSiegeEngineCount + third-party stripping", () =>
        {
            // (a) Nullable fail-closed defaults
            var bDefault = new BattleCompleteState();
            var uDefault = new BattleReportUnitDto();
            var sqDefault = new SquadronCompleteState();
            var sDefault = new SiegeSummaryDto();
            Assert(bDefault.IsNavalBattle == null && uDefault.IsStealth == null &&
                   sqDefault.AircraftCarrierArmyGuid == null && sqDefault.MaxUnitCapacity == null &&
                   sDefault.NextSiegeEngineName == null && sDefault.NextSiegeEngineCost == null && sDefault.SpawnedSiegeEngineCount == null,
                "All new R20 P2 telemetry properties must default to null.");

            // (b) Third-party siege stripping in BattlefieldVisibility + rejection in BattleScope
            var view = BuildBaseView(seat: 1, turn: 40, frame: 500, knownMajors: new[] { 2, 3 });
            var ownSiege = new SiegeSummaryDto
            {
                SiegeGuid = 5001UL, BattleGuid = 6001UL, SettlementGuid = 3001UL, SettlementName = "OwnTarget",
                BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, OriginalOwnerEmpireIndex = 2,
                ViewerRole = BattlePhase.ViewerRoleBesieger, TileIndex = 4, Column = 4, Row = 0,
                IsVisibleToViewer = true, NextSiegeEngineName = "Unit_Siege_Ram",
                NextSiegeEngineCost = 120m, SpawnedSiegeEngineCount = 2
            };
            var thirdPartySiege = new SiegeSummaryDto
            {
                SiegeGuid = 5002UL, BattleGuid = 6002UL, SettlementGuid = 3002UL, SettlementName = "ForeignCity",
                BesiegerEmpireIndex = 2, DefenderEmpireIndex = 3, OriginalOwnerEmpireIndex = 3,
                ViewerRole = BattlePhase.ViewerRoleThirdPartyVisible, TileIndex = 5, Column = 5, Row = 0,
                IsVisibleToViewer = true, NextSiegeEngineName = "Unit_Siege_Tower",
                NextSiegeEngineCost = 180m, SpawnedSiegeEngineCount = 1
            };
            view.Military.ActiveSieges.Add(ownSiege);
            view.Military.ActiveSieges.Add(thirdPartySiege);
            BattlefieldVisibility.Project(view);
            var visible = new HashSet<int>(view.Map.ExploredHexTiles.Select(h => h.TileIndex));

            Assert(ownSiege.NextSiegeEngineName == "Unit_Siege_Ram" && ownSiege.NextSiegeEngineCost == 120m && ownSiege.SpawnedSiegeEngineCount == 2,
                "Participant siege must retain NextSiegeEngineName/Cost and SpawnedSiegeEngineCount.");
            Assert(thirdPartySiege.NextSiegeEngineName == null && thirdPartySiege.NextSiegeEngineCost == null && thirdPartySiege.SpawnedSiegeEngineCount == null &&
                   BattleScope.IsSafe(view, visible),
                "Third-party siege must strip NextSiegeEngineName/Cost and SpawnedSiegeEngineCount and pass BattleScope.");

            thirdPartySiege.NextSiegeEngineName = "Leaked"; Assert(!BattleScope.IsSafe(view, visible), "BattleScope must reject leaked NextSiegeEngineName."); thirdPartySiege.NextSiegeEngineName = null;
            thirdPartySiege.NextSiegeEngineCost = 50m; Assert(!BattleScope.IsSafe(view, visible), "BattleScope must reject leaked NextSiegeEngineCost."); thirdPartySiege.NextSiegeEngineCost = null;
            thirdPartySiege.SpawnedSiegeEngineCount = 1; Assert(!BattleScope.IsSafe(view, visible), "BattleScope must reject leaked SpawnedSiegeEngineCount."); thirdPartySiege.SpawnedSiegeEngineCount = null;
            Assert(BattleScope.IsSafe(view, visible), "Restored third-party siege must pass BattleScope.");

            // (c) PublicBattleMarker rejects IsNavalBattle on BattleGuid == 0 pin
            var pin = PublicBattleMarker.Create(view, 0, "ContenderRound", "Normal", 1, 2, new HashSet<int> { 1, 2 }, _ => true)!;
            view.Military.ActiveBattles.Add(pin);
            BattlefieldVisibility.Project(view);
            Assert(BattleScope.IsSafe(view, visible), "Clean pin must pass BattleScope.");
            pin.IsNavalBattle = true;
            Assert(!BattleScope.IsSafe(view, visible), "Public pin with IsNavalBattle set must fail BattleScope.");

            // (d) Source checks on Bridge extractors & desensitizer
            string root = FindRepoRoot();
            string desens = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "ForeignArmyDesensitizer.cs")));
            Assert(desens.Contains("squadron.AircraftCarrierArmyGuid = null;", StringComparison.Ordinal) &&
                   desens.Contains("squadron.MaxUnitCapacity = null;", StringComparison.Ordinal),
                "ForeignArmyDesensitizer must clear AircraftCarrierArmyGuid and MaxUnitCapacity on foreign squadrons.");
            string siegeMerge = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs")));
            Assert(siegeMerge.Contains("BestSiegeUnitDefinition", StringComparison.Ordinal) &&
                   siegeMerge.Contains("GetSiegeUnitPointCost", StringComparison.Ordinal) &&
                   siegeMerge.Contains("siegeEnginesParticipant", StringComparison.Ordinal) &&
                   siegeMerge.Contains("dto.NextSiegeEngineName = null;", StringComparison.Ordinal),
                "SiegeDataMerge.cs must read native BestSiegeUnitDefinition/GetSiegeUnitPointCost/siegeEnginesParticipant and clear them for third parties.");
        });

        run("R20-8 (Hygiene & PE Metadata): Strict C# 7.3, <= 980 line cap, zero LocalEmpire/EffectMapper, and native PE metadata verification", () =>
        {
            string root = FindRepoRoot();
            string[] guardedFiles =
            {
                "src/PlayerScope/PlayerRules/ParticipantAftermath.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.Stealth.cs",
                "src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs",
                "src/PlayerScope/BridgeGuard/TacticalGuard.cs",
                "src/PlayerScope/BridgeGuard/PublicBattleMarker.cs",
                "src/PlayerScope/BridgeGuard/BattlefieldVisibility.cs",
                "src/HumankindArena.Contracts/NativeCombatPreviewModels.cs",
                "src/HumankindArena.Contracts/NuclearAndStrikeModels.cs",
                "src/HumankindArena.Contracts/BattleReportModels.cs",
                "src/HumankindArena.Contracts/SquadronDetailsModels.cs",
                "src/HumankindArena.Contracts/MilitaryAndDiplomacyModels.cs",
                "src/HumankindArena.Contracts/MapAndSettlementModels.cs",
                "src/HumankindArena.Contracts/MilitaryTelemetryModels.cs",
                "src/HumankindLLMBridge/BattleRoundReader.cs",
                "src/HumankindLLMBridge/ForeignArmyDesensitizer.cs",
                "src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs",
                "src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs",
                "src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryBattleViewerFacts.cs",
                "src/HumankindLLMBridge/Extractors/BattleReportFacts.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs",
                "src/HumankindLLMBridge/Extractors/OwnBattleEligibility.cs",
                "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs",
                "src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs",
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutorCore.V064Helpers.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs"
            };

            foreach (string rel in guardedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 980, $"{rel} exceeds 980-line cap ({lineCount} lines).");
                string code = StripCSharpComments(raw);
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
                    $"{rel} contains non-C# 7.3 syntax.");
            }

            if (File.Exists(FirstpassDllPath) && File.Exists(DataDllPath))
            {
                var fp = ReadPeTypeMembers(FirstpassDllPath,
                    "Amplitude.Mercury.Simulation.Unit",
                    "Amplitude.Mercury.Simulation.BattleUnit",
                    "Amplitude.Mercury.Simulation.Battle",
                    "Amplitude.Mercury.Simulation.BattleGroup",
                    "Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs",
                    "Amplitude.Mercury.Simulation.SquadronActionHelper",
                    "Amplitude.Mercury.Simulation.UnitCollection",
                    "Amplitude.Mercury.Simulation.Siege",
                    "Amplitude.Mercury.Simulation.Empire",
                    "Amplitude.Mercury.Simulation.DepartmentOfDefense",
                    "Amplitude.Mercury.Simulation.SiegeUnitHelper",
                    "Amplitude.Mercury.Simulation.Participant");
                Assert(fp["Amplitude.Mercury.Simulation.Unit"].Fields.Contains("TagAsAbilities"), "Missing Unit.TagAsAbilities");
                Assert(fp["Amplitude.Mercury.Simulation.BattleUnit"].Methods.Contains("HasUnitTag"), "Missing BattleUnit.HasUnitTag");
                Assert(fp["Amplitude.Mercury.Simulation.Battle"].Fields.Contains("IsAmbush") &&
                       fp["Amplitude.Mercury.Simulation.Battle"].Fields.Contains("siegeEnginesParticipant") &&
                       fp["Amplitude.Mercury.Simulation.Battle"].Methods.Contains("IsNavalBattle"), "Missing Battle members");
                Assert(fp["Amplitude.Mercury.Simulation.BattleGroup"].Fields.Contains("LeaderEmpireIndex") &&
                       fp["Amplitude.Mercury.Simulation.BattleGroup"].Fields.Contains("OriginPosition"), "Missing BattleGroup members");
                Assert(fp["Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs"].Methods.Contains("HasJoinBattleAbility"), "Missing HasJoinBattleAbility");
                Assert(fp["Amplitude.Mercury.Simulation.SquadronActionHelper"].Methods.Contains("FillHealUnitsFailuresPerUnit") &&
                       fp["Amplitude.Mercury.Simulation.SquadronActionHelper"].Methods.Contains("FillUpgradeUnitsFailuresPerUnit"), "Missing SquadronActionHelper care methods");
                Assert(fp["Amplitude.Mercury.Simulation.UnitCollection"].Fields.Contains("AttackRange"), "Missing UnitCollection.AttackRange");
                Assert(fp["Amplitude.Mercury.Simulation.Siege"].Fields.Contains("MainBesieger"), "Missing Siege.MainBesieger");
                Assert(fp["Amplitude.Mercury.Simulation.Empire"].Fields.Contains("DepartmentOfDefense"), "Missing Empire.DepartmentOfDefense");
                Assert(fp["Amplitude.Mercury.Simulation.DepartmentOfDefense"].Fields.Contains("BestSiegeUnitDefinition"), "Missing DepartmentOfDefense.BestSiegeUnitDefinition");
                Assert(fp["Amplitude.Mercury.Simulation.SiegeUnitHelper"].Methods.Contains("GetSiegeUnitPointCost"), "Missing SiegeUnitHelper.GetSiegeUnitPointCost");
                Assert(fp["Amplitude.Mercury.Simulation.Participant"].Fields.Contains("UnitsCount"), "Missing Participant.UnitsCount");

                var data = ReadPeTypeMembers(DataDllPath, "Amplitude.Mercury.Data.Simulation.UnitTagAsAbility");
                Assert(data["Amplitude.Mercury.Data.Simulation.UnitTagAsAbility"].Fields.Contains("Stealth"), "Missing UnitTagAsAbility.Stealth");
            }
        });

        run("R20-9: ManualBattleWait grants symmetric TurnFinish wait protection to All-AI Seat 0 without mutating Empire.IsControlledByHuman", () =>
        {
            string root = FindRepoRoot();
            string mbw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "ManualBattleWait.cs"));
            Assert(mbw.Contains("(!isHuman || SpectatorController.AllAiAutoPlay)", StringComparison.Ordinal),
                "ManualBattleWait must allow host Seat 0 in AllAiAutoPlay mode where Simulation.Empire.IsControlledByHuman stays true.");
            Assert(!mbw.Contains("!object.Equals(Human?.GetValue(empire,null),false)", StringComparison.Ordinal),
                "Old Seat-0 asymmetric !isHuman-only check must be removed.");
            Assert(mbw.Contains("ReservedTacticalWait(scope,checkingTurn,seat)", StringComparison.Ordinal),
                "ManualBattleWait must still require ReservedTacticalWait (AllAiAutoPlay && LlmEmpires && AuthorizedEndTurnEmpires).");
        });
    }
}
