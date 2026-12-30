using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-05 Alpha verification suite:
/// - Dynamic narrowing for all 4 military PropEnum sites (battle_command.action, siege_command.action,
///   attack.mode, army_transfer.op) without mutating TurnToolCatalog.AllSpecs.
/// - [L2.9] / military overview / military:air AirportSpawnSites &amp; ExtraBuiltCityAirports consistency (MR04 P2-3).
/// - ZeroRenderBattleAckShim backoff, Normal-render grace window, retry tracking, state-17 guard,
///   and strict C# 7.3 / forbidden-order hygiene (MR04 P2-2).
/// </summary>
public static class MR05DynamicMilitarySchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR05-MilSchema-1: TurnToolCatalog.AllSpecs stays immutable and preserves all 4 PropEnum templates", () =>
        {
            string beforeAttack = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["attack"].OpenAiDefinition);
            string beforeTransfer = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["army_transfer"].OpenAiDefinition);
            string beforeBattle = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition);
            string beforeSiege = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["siege_command"].OpenAiDefinition);

            Assert(ReadEnum(CloneParams("attack"), "mode").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalAttackModes),
                "attack.mode static template must stay [direct, move].");
            Assert(ReadEnum(CloneParams("army_transfer"), "op").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalArmyTransferOps),
                "army_transfer.op static template must stay [split, merge].");
            Assert(ReadEnum(CloneParams("battle_command"), "action").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalBattleActions),
                "battle_command.action static template must stay CanonicalBattleActions.");
            Assert(ReadEnum(CloneParams("siege_command"), "action").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalSiegeActions),
                "siege_command.action static template must stay CanonicalSiegeActions.");

            var view = BuildCombatView();
            view.Military.OwnArmies.Add(MakeArmy(501UL, 0, 10, 0, 30, 1f, 1f));
            view.Military.OwnArmies.Add(MakeArmy(502UL, 0, 20, 0, 30, 1f));
            view.Military.VisibleForeignArmies.Add(MakeArmy(701UL, 1, 15, 0, 30, 1f));
            view.Map.ExploredHexTiles.Add(MakeHex(15, 0, 30, "LiveVisible"));
            view.Military.ActiveBattles.Add(MakeBattle(91UL, 0, 1, "Confirmation", "Attacker", canConfirm: true, canInstant: true, requireManual: true));
            view.Military.ActiveBattles.Add(MakeBattle(200UL, 0, 1, "Siege", "Besieger", canAbandon: true));
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 201UL,
                BattleGuid = 200UL,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SiegeState = "None",
                CanLaunchAssault = true
            });

            var pAtk = CloneParams("attack");
            var pTrn = CloneParams("army_transfer");
            var pBat = CloneParams("battle_command");
            var pSge = CloneParams("siege_command");

            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pAtk, view, requireManualBattles: true, replyOnly: false);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pTrn, view);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", pBat, view, requireManualBattles: true, replyOnly: false);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("siege_command", pSge, view);

            string atk1 = pAtk.ToJsonString();
            string trn1 = pTrn.ToJsonString();
            string bat1 = pBat.ToJsonString();
            string sge1 = pSge.ToJsonString();

            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pAtk, view, requireManualBattles: true, replyOnly: false);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pTrn, view);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", pBat, view, requireManualBattles: true, replyOnly: false);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("siege_command", pSge, view);

            Assert(pAtk.ToJsonString() == atk1 && pTrn.ToJsonString() == trn1 &&
                   pBat.ToJsonString() == bat1 && pSge.ToJsonString() == sge1,
                "EnrichMilitarySchema must be idempotent for all 4 PropEnum military tools.");

            Assert(JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["attack"].OpenAiDefinition) == beforeAttack &&
                   JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["army_transfer"].OpenAiDefinition) == beforeTransfer &&
                   JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["battle_command"].OpenAiDefinition) == beforeBattle &&
                   JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["siege_command"].OpenAiDefinition) == beforeSiege,
                "EnrichMilitarySchema must never mutate shared TurnToolCatalog.AllSpecs entries.");
        });

        run("MR05-MilSchema-2: battle_command.action and siege_command.action narrow strictly from live eligibility and keep fallback when empty", () =>
        {
            // No live battles/sieges -> preserve static compatibility templates untouched.
            var empty = BuildCombatView();
            var bpEmpty = CloneParams("battle_command");
            var spEmpty = CloneParams("siege_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", bpEmpty, empty);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("siege_command", spEmpty, empty);
            Assert(ReadEnum(bpEmpty, "action").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalBattleActions),
                "battle_command.action must keep static fallback when no live battle eligibility list exists.");
            Assert(ReadEnum(spEmpty, "action").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalSiegeActions),
                "siege_command.action must keep static fallback when no live siege exists.");

            // Live defender siege (sortie allowed, assault not allowed) + third-party siege (excluded).
            var view = BuildCombatView(seat: 1);
            view.Military.ActiveBattles.Add(MakeBattle(300UL, 0, 1, "Siege", "Defender"));
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 301UL,
                BattleGuid = 300UL,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Defender",
                SiegeState = "Sortie",
                CanLaunchAssault = false,
                CanLaunchSortie = true
            });
            view.Military.ActiveBattles.Add(MakeBattle(400UL, 2, 3, "Siege", "ThirdPartyVisible"));
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 401UL,
                BattleGuid = 400UL,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                ViewerRole = "ThirdPartyVisible",
                SiegeState = "None",
                CanLaunchAssault = true,
                CanLaunchSortie = true
            });
            var spDef = CloneParams("siege_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("siege_command", spDef, view);
            string[] sEnum = ReadEnum(spDef, "action");
            Assert(ReadEnum(spDef, "battleId").SequenceEqual(new[] { "300" }) &&
                   sEnum.Contains("sortie") && !sEnum.Contains("assault") && !sEnum.Contains("abandon"),
                $"Defender siege_command must narrow to sortie only on battle 300 (got {string.Join(",", sEnum)}).");

            // Battle phase narrowing: Confirmation without instant in manual mode.
            var bView = BuildCombatView(seat: 0);
            bView.Military.ActiveBattles.Add(MakeBattle(55UL, 0, 1, "Confirmation", "Attacker", canConfirm: true, canInstant: true, requireManual: false));
            bView.Military.ActiveBattles.Add(MakeBattle(56UL, 2, 3, "Confirmation", "Attacker", canConfirm: true, canInstant: true, requireManual: false));
            var bpLive = CloneParams("battle_command");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("battle_command", bpLive, bView, requireManualBattles: true, replyOnly: false);
            string[] bEnum = ReadEnum(bpLive, "action");
            Assert(ReadEnum(bpLive, "battleId").SequenceEqual(new[] { "55" }) &&
                   bEnum.Contains("confirm") && !bEnum.Contains("instant") && !bEnum.Contains("end_round"),
                $"battle_command must narrow to battle 55 phase actions without instant (got {string.Join(",", bEnum)}).");
        });

        run("MR05-MilSchema-3: attack.mode narrows to direct or move only when unambiguous and fails open otherwise", () =>
        {
            // Zero-MP army adjacent to LiveVisible foreign army -> ["direct"].
            var directView = BuildCombatView();
            directView.Military.OwnArmies.Add(MakeArmy(100UL, 0, 10, 0, 30, 0f));
            directView.Military.VisibleForeignArmies.Add(MakeArmy(200UL, 1, 11, 0, 30, 1f));
            directView.Map.ExploredHexTiles.Add(MakeHex(11, 0, 30, "LiveVisible"));
            var pDirect = CloneParams("attack");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pDirect, directView, requireManualBattles: true, replyOnly: false);
            Assert(ReadEnum(pDirect, "mode").SequenceEqual(new[] { "direct" }),
                "Zero-MP army adjacent to LiveVisible foreign army must narrow attack.mode to [direct].");
            Assert(pDirect["properties"]!["useInstantResolve"]!["enum"]!.AsArray().Single()!.GetValue<bool>() == false,
                "Manual battle mode must still constrain useInstantResolve to [false].");

            // Mobile army with distant LiveVisible foreign army only -> ["move"].
            var moveView = BuildCombatView();
            moveView.Military.OwnArmies.Add(MakeArmy(100UL, 0, 10, 0, 30, 1f));
            moveView.Military.VisibleForeignArmies.Add(MakeArmy(200UL, 1, 16, 0, 30, 1f));
            moveView.Map.ExploredHexTiles.Add(MakeHex(16, 0, 30, "LiveVisible"));
            var pMove = CloneParams("attack");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pMove, moveView);
            Assert(ReadEnum(pMove, "mode").SequenceEqual(new[] { "move" }),
                "Mobile army with only distant LiveVisible target must narrow attack.mode to [move].");

            // Mobile army adjacent to LiveVisible foreign district -> both [direct, move] preserved.
            var bothView = BuildCombatView();
            bothView.Military.OwnArmies.Add(MakeArmy(100UL, 0, 10, 0, 30, 1f));
            bothView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 5, OwnerEmpireIndex = 1 });
            var dHex = MakeHex(11, 0, 30, "LiveVisible");
            dHex.TerritoryIndex = 5;
            dHex.DistrictName = "Extension_Base_District";
            bothView.Map.ExploredHexTiles.Add(dHex);
            var pBoth = CloneParams("attack");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pBoth, bothView);
            Assert(ReadEnum(pBoth, "mode").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalAttackModes),
                "Mobile army adjacent to visible target must keep both [direct, move].");

            // Fogged foreign army (no LiveVisible hex) -> fail open to [direct, move].
            var fogView = BuildCombatView();
            fogView.Military.OwnArmies.Add(MakeArmy(100UL, 0, 10, 0, 30, 0f));
            fogView.Military.VisibleForeignArmies.Add(MakeArmy(200UL, 1, 11, 0, 30, 1f));
            fogView.Map.ExploredHexTiles.Add(MakeHex(11, 0, 30, "ExploredFogged"));
            var pFog = CloneParams("attack");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pFog, fogView);
            Assert(ReadEnum(pFog, "mode").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalAttackModes),
                "Ambiguous/fogged foreign army hex must fail open to [direct, move].");

            // Unknown MovementRatio -> fail open to [direct, move].
            var unknownMp = BuildCombatView();
            unknownMp.Military.OwnArmies.Add(MakeArmy(100UL, 0, 10, 0, 30, (float?)null));
            unknownMp.Military.VisibleForeignArmies.Add(MakeArmy(200UL, 1, 11, 0, 30, 1f));
            unknownMp.Map.ExploredHexTiles.Add(MakeHex(11, 0, 30, "LiveVisible"));
            var pUnk = CloneParams("attack");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", pUnk, unknownMp);
            Assert(ReadEnum(pUnk, "mode").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalAttackModes),
                "Unknown unit MovementRatio must fail open to [direct, move].");
        });

        run("MR05-MilSchema-4: army_transfer.op narrows split/merge from live roster, wrap adjacency, and seat isolation", () =>
        {
            // 2-unit mobile army + distant army + adjacent foreign army -> ["split"] only.
            var splitOnly = BuildCombatView();
            splitOnly.Military.OwnArmies.Add(MakeArmy(10UL, 0, 5, 0, 30, 1f, 0f));
            splitOnly.Military.OwnArmies.Add(MakeArmy(11UL, 0, 15, 0, 30, 1f));
            splitOnly.Military.OwnArmies.Add(MakeArmy(12UL, 1, 6, 0, 30, 1f)); // foreign adjacent must never grant merge
            var pSplit = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pSplit, splitOnly);
            Assert(ReadEnum(pSplit, "op").SequenceEqual(new[] { "split" }),
                "2-unit mobile army with no adjacent own army must narrow army_transfer.op to [split].");

            // Two 1-unit own armies adjacent across wrap seam (0,0) <-> (29,0) on width 30 -> ["merge"] only.
            var wrapMerge = BuildCombatView();
            wrapMerge.Meta.WorldWrap = true;
            wrapMerge.Military.OwnArmies.Add(MakeArmy(20UL, 0, 0, 0, 30, 1f));
            wrapMerge.Military.OwnArmies.Add(MakeArmy(21UL, 0, 29, 0, 30, 0f));
            var pMergeWrap = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pMergeWrap, wrapMerge);
            Assert(ReadEnum(pMergeWrap, "op").SequenceEqual(new[] { "merge" }),
                "Adjacent 1-unit own armies across world-wrap seam must narrow army_transfer.op to [merge].");

            // Two 1-unit own armies sharing the same tile -> ["merge"] only.
            var sameTile = BuildCombatView();
            sameTile.Military.OwnArmies.Add(MakeArmy(30UL, 0, 10, 0, 30, 1f));
            sameTile.Military.OwnArmies.Add(MakeArmy(31UL, 0, 10, 0, 30, 1f));
            var pSame = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pSame, sameTile);
            Assert(ReadEnum(pSame, "op").SequenceEqual(new[] { "merge" }),
                "Same-tile 1-unit own armies must narrow army_transfer.op to [merge].");

            // Empty roster or both armies at 0 MP -> preserve [split, merge] cleanly (never empty enum).
            var emptyRoster = BuildCombatView();
            var pEmpty = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pEmpty, emptyRoster);
            Assert(ReadEnum(pEmpty, "op").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalArmyTransferOps),
                "Empty own roster must keep clean [split, merge] schema structure.");

            var zeroMp = BuildCombatView();
            zeroMp.Military.OwnArmies.Add(MakeArmy(40UL, 0, 10, 0, 30, 0f, 0f));
            zeroMp.Military.OwnArmies.Add(MakeArmy(41UL, 0, 11, 0, 30, 0f));
            var pZero = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", pZero, zeroMp);
            Assert(ReadEnum(pZero, "op").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalArmyTransferOps),
                "Zero-MP roster where neither op is immediately valid must fail open cleanly to [split, merge].");
        });

        run("MR05-AirTerminology-1: [L2.9] prompt, military overview, and military:air share AirportSpawnSites and ExtraBuiltCityAirports terminology", () =>
        {
            var view = BuildCombatView();
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Map.TotalWorldTiles = 5000;
            int aeroTile = 10 * 100 + 12;
            int extraPortTile = 20 * 100 + 30;
            view.Military.AirportTileIndices.Add(aeroTile);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 900UL,
                Name = "AeroCity",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 20001UL, DefinitionName = "Extension_Base_Airfield", TileIndex = aeroTile, Status = "Normal" },
                    new() { DistrictGuid = 55101UL, DefinitionName = "Extension_Base_Airport", TileIndex = extraPortTile, Status = "Normal" }
                }
            });

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");

            Assert(prompt.Contains("Aerodromes=`1`", StringComparison.Ordinal) &&
                   prompt.Contains("AirportSpawnSites=`0`", StringComparison.Ordinal) &&
                   prompt.Contains("ExtraBuiltCityAirports=`1`", StringComparison.Ordinal) &&
                   !Regex.IsMatch(prompt, @"\bCityAirports=`") &&
                   !Regex.IsMatch(prompt, @"\bExtraCityAirports=`"),
                $"Prompt [L2.9] must use AirportSpawnSites/ExtraBuiltCityAirports:\n{prompt}");
            Assert(milOverview.Contains("Aerodromes=`1`", StringComparison.Ordinal) &&
                   milOverview.Contains("AirportSpawnSites=`0`", StringComparison.Ordinal) &&
                   milOverview.Contains("ExtraBuiltCityAirports=`1`", StringComparison.Ordinal) &&
                   !Regex.IsMatch(milOverview, @"\bCityAirports=`") &&
                   !Regex.IsMatch(milOverview, @"\bExtraCityAirports=`"),
                $"Military overview must align with [L2.9] AirportSpawnSites wording:\n{milOverview}");
            Assert(airPanel.Contains("AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   airPanel.Contains("districtGuid=55101", StringComparison.Ordinal),
                $"military:air must preserve AirportSpawnSites (0) and DistrictGuid:\n{airPanel}");
        });

        run("MR05-AckShim-1: ZeroRenderBattleAckShim tightens backoff/stuck thresholds, Normal-render grace delay, retry counter, and state-17 guard", () =>
        {
            string root = FindRepoRoot();
            string shimPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs");
            string defsPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "MilitaryAndCombatToolDefs.cs");
            string shim = File.ReadAllText(shimPath);
            string defs = File.ReadAllText(defsPath);
            int shimLines = shim.Split('\n').Length;
            Assert(shimLines <= 960, $"ZeroRenderBattleAckShim.cs must stay <= 960 lines (got {shimLines}).");

            Assert(shim.Contains("ZeroRenderActiveOrderWaitMs = BattleAckShimConstants.DefaultActiveOrderWaitMs;", StringComparison.Ordinal) &&
                   shim.Contains("NormalRenderActiveOrderWaitMs = 1500;", StringComparison.Ordinal) &&
                   shim.Contains("ShimRetryBackoffMs = 3000;", StringComparison.Ordinal) &&
                   shim.Contains("ShimStuckOrderThresholdMs = 20000;", StringComparison.Ordinal) &&
                   shim.Contains("Order153Tracker", StringComparison.Ordinal) &&
                   shim.Contains("Order153RetryCount", StringComparison.Ordinal) &&
                   shim.Contains("Order153InitialCount", StringComparison.Ordinal) &&
                   shim.Contains("item.BattleState != BattleAckShimConstants.StateResultAcknowledge", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must wire MR05 backoff, stuck threshold, Normal-render grace delay, retry split, and BuildOrder state-17 guard.");

            string code = Regex.Replace(shim, @"//[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
            Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                   !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                   !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                   !Regex.IsMatch(code, @"\bswitch\s*\{"),
                "ZeroRenderBattleAckShim.cs must remain strict net472 C# 7.3 compatible.");

            foreach (string forbidden in new[]
            {
                "new OrderBattleConfirmation",
                "new OrderBattleSetInstantResolve",
                "new OrderBattleEndDeployment",
                "new OrderBattleEndRound",
                "new OrderBattleUnitActionAcknowledge",
                "new OrderBattleUnitActionServerAcknowledge"
            })
            {
                Assert(!shim.Contains(forbidden, StringComparison.Ordinal), $"ZeroRenderBattleAckShim.cs must never construct {forbidden}.");
            }

            Assert(defs.Contains("EnrichAttack", StringComparison.Ordinal) &&
                   defs.Contains("EnrichArmyTransfer", StringComparison.Ordinal) &&
                   defs.Contains("EnrichBattleCommand", StringComparison.Ordinal) &&
                   defs.Contains("EnrichSiegeCommand", StringComparison.Ordinal),
                "MilitaryAndCombatToolDefs.cs must document the live native source backing all 4 PropEnum sites.");
        });
    }

    private static JsonObject CloneParams(string toolName)
    {
        var node = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;
        return node["function"]!["parameters"]!.AsObject();
    }

    private static string[] ReadEnum(JsonObject parameters, string propName)
    {
        var prop = parameters["properties"]?[propName]?.AsObject();
        if (prop == null || !prop.TryGetPropertyValue("enum", out JsonNode? node) || node is not JsonArray arr)
            return Array.Empty<string>();
        return arr.Select(x => x?.GetValue<string>() ?? string.Empty).ToArray();
    }

    private static EmpireCompleteHumanView BuildCombatView(int seat = 0) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = ArenaRelease.Current,
            GameId = "mr05-game",
            LoadId = "mr05-load",
            SandboxFrame = 120,
            Turn = 24,
            WorldWidth = 30,
            WorldHeight = 20,
            WorldWrap = false,
            EmpireIndex = seat,
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            EmpireName = $"Empire{seat}",
            KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = seat, IsSelf = true, IsAlive = true } }
        },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Diplomacy = new DiplomacyCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = 600,
            ExploredTerritories = new List<TerritoryCompleteState>(),
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                MakeHex(10, 0, 30, "LiveVisible")
            }
        },
        Military = new MilitaryCompleteState()
    };

    private static HexTileCompleteState MakeHex(int col, int row, int width, string visibility) => new()
    {
        TileIndex = row * width + col,
        Column = col,
        Row = row,
        VisibilityState = visibility,
        TerrainType = "Plain"
    };

    private static ArmyCompleteState MakeArmy(ulong guid, int owner, int col, int row, int width, params float?[] unitMps)
    {
        var units = new List<UnitCompleteState>();
        for (int i = 0; i < unitMps.Length; i++)
        {
            units.Add(new UnitCompleteState
            {
                UnitGuid = guid * 100UL + (ulong)(i + 1),
                DefinitionName = "Unit_Warrior",
                HealthRatio = 1f,
                MovementRatio = unitMps[i]
            });
        }
        return new ArmyCompleteState
        {
            ArmyGuid = guid,
            OwnerEmpireIndex = owner,
            TileIndex = row * width + col,
            Column = col,
            Row = row,
            IsLocked = false,
            UnitsTotalCount = units.Count,
            OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true, IsLockedByBattle = false },
            Units = units
        };
    }

    private static BattleCompleteState MakeBattle(
        ulong guid,
        int attacker,
        int defender,
        string state,
        string role,
        bool canConfirm = false,
        bool canInstant = false,
        bool canAbandon = false,
        bool requireManual = false) => new()
    {
        BattleGuid = guid,
        BattleState = state,
        IsFinished = false,
        AttackerEmpireIndex = attacker,
        DefenderEmpireIndex = defender,
        CanHumanInstantResolve = canInstant,
        ViewerTurn = new BattleViewerTurnDto
        {
            EmpireIndex = role == "Defender" ? defender : attacker,
            BattleState = state,
            ViewerRole = role,
            OwnContenderVerified = role != "ThirdPartyVisible",
            CanConfirmNow = canConfirm,
            CanRequestInstantResolveNow = canInstant,
            CanAbandonSiegeNow = canAbandon,
            RequireManualBattles = requireManual
        }
    };

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
