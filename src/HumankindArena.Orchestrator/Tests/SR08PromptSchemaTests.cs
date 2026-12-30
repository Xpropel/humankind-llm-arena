using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-08 tests for DynamicActionSchemaPersonalizer readiness on T296/T202 workflows
/// (gift_empire, treaty_proposal, evolve_culture, resolve_event osmosis, use_affinity/develop_deposit)
/// and SR06-P2-2 FoW-safe battle_preview schema guidance.
/// </summary>
public static class SR08PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR08-1 (SR06-P2-2): EnrichBattlePreview surfaces active-battle redirect and strictly LiveVisible targetArmyId guidance idempotently", () =>
        {
            var view = BuildBaseView();
            view.Map.HexTilesIncluded = true;
            view.Map.TotalWorldTiles = 200;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 26, Column = 6, Row = 1, TerritoryIndex = 1, VisibilityState = "Fogged"
            });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 7701UL,
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleState = "Confirmation"
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4001UL, OwnerEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1, IsInvisible = false
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4002UL, OwnerEmpireIndex = 1, TileIndex = 26, Column = 6, Row = 1, IsInvisible = false
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4003UL, OwnerEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1, IsInvisible = true
            });

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["armyId"] = new JsonObject { ["type"] = "string", ["description"] = "Own attacking armyId." },
                    ["targetArmyId"] = new JsonObject { ["type"] = "string", ["description"] = "Visible foreign armyId." }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("battle_preview", parameters, view);
            DynamicActionSchemaPersonalizer.Enrich("battle_preview", parameters, view); // idempotency

            string armyDesc = parameters["properties"]!["armyId"]!["description"]!.GetValue<string>();
            string targetDesc = parameters["properties"]!["targetArmyId"]!["description"]!.GetValue<string>();
            Assert(armyDesc.Contains("battle:7701", StringComparison.Ordinal) &&
                   armyDesc.Contains("BattlePreviewUnavailable", StringComparison.Ordinal) &&
                   armyDesc.Split(" Live note:").Length == 2,
                $"armyId guidance invalid or duplicated: {armyDesc}");
            Assert(targetDesc.Contains("4001", StringComparison.Ordinal) &&
                   !targetDesc.Contains("4002", StringComparison.Ordinal) &&
                   !targetDesc.Contains("4003", StringComparison.Ordinal) &&
                   targetDesc.Contains("BattlePreviewNotVisible", StringComparison.Ordinal) &&
                   targetDesc.Split(" Live note:").Length == 2,
                $"targetArmyId guidance leaked fogged/invisible army or duplicated: {targetDesc}");
        });

        run("SR08-2 (T296/T202): EnrichDiplomacy keeps gift editor and treaty proposal verbs reachable while keeping currency clearable", () =>
        {
            var view = BuildBaseView();
            view.Economy.MoneyStockExact = 0m;
            view.Economy.InfluenceStockExact = 120m;
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                IsFullyKnown = true,
                OtherIsAlive = true,
                DiplomaticState = "Peace",
                GiftDraft = new OwnGiftDraftDto { Money = 50m },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new DiplomaticActionOptionDto { Action = "ProposeAllianceTreaty", IsAvailable = true },
                    new DiplomaticActionOptionDto { Action = "SignTreaty", IsAvailable = true },
                    new DiplomaticActionOptionDto { Action = "ProposeGift", IsAvailable = true }
                }
            });

            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["empireId"] = new JsonObject { ["type"] = "integer" },
                    ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("ProposeAllianceTreaty"), ["description"] = "static" },
                    ["currency"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Money", "Influence"), ["description"] = "static" }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("diplomacy", parameters, view);

            var actions = (parameters["properties"]!["action"]!["enum"] as JsonArray)!
                .Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            foreach (string expected in new[] { "OpenGift", "SetGiftAmount", "SetGiftEntity", "CancelGift", "ProposeGift", "ProposeAllianceTreaty", "SignTreaty" })
                Assert(actions.Contains(expected), $"Missing diplomacy action '{expected}' in [{string.Join(", ", actions)}].");

            var currencies = (parameters["properties"]!["currency"]!["enum"] as JsonArray)!
                .Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            Assert(currencies.Contains("Money") && currencies.Contains("Influence"),
                $"Money must remain clearable when GiftDraft.Money=50m even with 0 stock: [{string.Join(", ", currencies)}]");
        });

        run("SR08-3: EnrichBattlePreview fails safe when zero targets are LiveVisible", () =>
        {
            var view = BuildBaseView();
            view.Map.HexTilesIncluded = true;
            view.Map.TotalWorldTiles = 200;
            var parameters = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["armyId"] = new JsonObject { ["type"] = "string", ["description"] = "Own attacking armyId." },
                    ["targetArmyId"] = new JsonObject { ["type"] = "string", ["description"] = "Visible foreign armyId." }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("battle_preview", parameters, view);
            string targetDesc = parameters["properties"]!["targetArmyId"]!["description"]!.GetValue<string>();
            Assert(targetDesc.Contains("none currently visible", StringComparison.Ordinal) &&
                   targetDesc.Contains("BattlePreviewNotVisible", StringComparison.Ordinal),
                $"Expected zero-visible warning: {targetDesc}");
        });

        run("SR08-4: SR-08 prompt/schema files stay within line caps, pure LF, zero BOM, and strict hygiene", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new (string Path, int Max)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR08PromptSchemaTests.cs", 1_000)
            })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF.");
                string text = Encoding.UTF8.GetString(raw);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 296,
            SandboxFrame = 2000,
            WorldWidth = 20,
            WorldHeight = 10,
            IsAlive = true,
            LoadId = "sr08-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto>
            {
                new FameStandingDto { EmpireIndex = 0 },
                new FameStandingDto { EmpireIndex = 1 }
            }
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
