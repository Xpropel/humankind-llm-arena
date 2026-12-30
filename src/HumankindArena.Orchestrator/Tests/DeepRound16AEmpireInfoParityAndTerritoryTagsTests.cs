using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound16AEmpireInfoParityAndTerritoryTagsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 320)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r16a",
                LoadId = "load-r16a",
                SandboxFrame = 3200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsInBattle = false,
                FameLeaderboardEnabled = true,
                OwnFameExact = 12000m,
                OwnFameRank = seat,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, EmpireName = $"Empire{seat}", IsSelf = true, IsAlive = true, EraIndex = 6, Rank = seat }
                },
                EmpireInfo = new EmpireInfoExtraDto()
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentEraName = "Contemporary",
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 12,
                EraStarsRequired = 0,
                IsNextEraUnlocked = false,
                LockedEraStarsCount = 0
            },
            Economy = new EconomyAndResourcesState
            {
                AgentHardCap = 4f,
                AgentHardCapExact = 4m,
                CityCap = 8,
                CityCountingTowardCap = 3,
                TotalCitiesPopulation = 80,
                TotalArmiesPopulation = 0
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>()
            }
        };
    }

    private static string AssembleTurnPrompt(EmpireCompleteHumanView view)
    {
        string manualsDir = Path.Combine(FindRepoRoot(), "manuals");
        var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(manualsDir));
        return prompt;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR16A-1: EmpireStabilityDefinitionName localizes VeryStable/Stable/Unstable cleanly while preserving EmpireStability=0", () =>
        {
            var view = BuildBaseView();
            bool bundleLoaded = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.ResolveOfficialTitle("EmpireStability_Stable"));

            var cases = new (decimal Order, string DefName, string ExpectedBundleTitle)[]
            {
                (100m, "EmpireStability_VeryStable", "Settled"),
                (50m, "EmpireStability_Stable", "Strained"),
                (0m, "EmpireStability_Unstable", "Mutinous")
            };

            foreach (var (order, defName, expectedTitle) in cases)
            {
                view.Meta.EmpireInfo.EmpireStability = (float)order;
                view.Meta.EmpireInfo.EmpireStabilityExact = order;
                view.Meta.EmpireInfo.EmpireStabilityDefinitionName = defName;

                string expectedLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, defName);
                string expectedToken = $"EmpireStability={order:0.###}({expectedLabel})";

                string extra = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view));
                string empirePanel = EnginePanelInspector.InspectPanel(view, "empire", null);
                string economyPanel = EnginePanelInspector.InspectPanel(view, "economy", null);

                foreach (string rendered in new[] { extra, empirePanel, economyPanel })
                {
                    Assert(rendered.Contains(expectedToken, StringComparison.Ordinal) &&
                           !rendered.Contains($"EmpireStability={order:0.###}({defName})", StringComparison.Ordinal),
                        $"Expected localized stability '{expectedToken}' without raw unquoted token:\n{rendered}");
                }

                if (bundleLoaded)
                {
                    Assert(expectedLabel == $"{expectedTitle} (`{defName}`)",
                        $"Official bundle must localize {defName} as '{expectedTitle} (`{defName}`)', got '{expectedLabel}'.");
                    Assert(empirePanel.Contains($"EmpireStability={order:0.###}({expectedTitle} (`{defName}`))", StringComparison.Ordinal),
                        $"Empire panel must show official title '{expectedTitle}' for {defName}:\n{empirePanel}");
                }

                if (order == 0m)
                {
                    Assert(economyPanel.Contains("EmpireStability=0", StringComparison.Ordinal),
                        $"Zero stability must preserve EmpireStability=0 token:\n{economyPanel}");
                }

                string compactExtra = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: true, view));
                Assert(compactExtra.Contains($"EmpireStability={order:0.###}", StringComparison.Ordinal) &&
                       !compactExtra.Contains(defName, StringComparison.Ordinal),
                    $"Compact prompt line must keep EmpireStability={order:0.###} without definition tail:\n{compactExtra}");
            }

            // Empty definition name with zero stability stays clean EmpireStability=0 without empty parens.
            view.Meta.EmpireInfo.EmpireStability = 0f;
            view.Meta.EmpireInfo.EmpireStabilityExact = 0m;
            view.Meta.EmpireInfo.EmpireStabilityDefinitionName = string.Empty;
            string bareZero = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view));
            Assert(bareZero.Contains("EmpireStability=0", StringComparison.Ordinal) &&
                   !bareZero.Contains("EmpireStability=0(", StringComparison.Ordinal),
                $"Empty EmpireStabilityDefinitionName must render plain EmpireStability=0:\n{bareZero}");
        });

        runTest("DeepR16A-2: CapitalSettlement inline resolution, Agents= parity across empire/economy/prompt, fail-closed 0/2 capitals, and localized Militia/NavalTransport", () =>
        {
            var view = BuildBaseView();
            view.Meta.EmpireInfo.CurrentAgentCount = 0f;
            view.Meta.EmpireInfo.CurrentAgentCountExact = 0m;
            view.Meta.EmpireInfo.OverallAgentCount = 0f;
            view.Meta.EmpireInfo.OverallAgentCountExact = 0m;
            view.Meta.EmpireInfo.CapitalSettlementIndex = 3;
            view.Meta.EmpireInfo.MilitiaUnitName = "LandUnit_Era6_Common_Irregulars";
            view.Meta.EmpireInfo.NavalTransportName = "NavalUnit_Era6_Common_TransportShip";
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 949UL,
                Name = "Hàojīng",
                Status = "City",
                IsCapital = true,
                Column = 10,
                Row = 8,
                MainTerritoryIndex = 3
            });

            string empirePanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            string economyPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string prompt = AssembleTurnPrompt(view);

            const string expectedCapital = "CapitalSettlement=Hàojīng (`cityId=949`)";
            const string expectedAgents = "Agents=`0/0` (active slots; AgentHardCap=`4`; espionage/consulate slots inactive)";

            foreach (var (label, rendered) in new[] { ("empire", empirePanel), ("economy", economyPanel), ("prompt", prompt) })
            {
                Assert(rendered.Contains(expectedCapital, StringComparison.Ordinal) &&
                       !rendered.Contains("poolIndex=", StringComparison.Ordinal) &&
                       !rendered.Contains("CapitalSettlement=#3", StringComparison.Ordinal),
                    $"{label} must resolve unique capital inline to '{expectedCapital}' without leaking poolIndex:\n{rendered}");
                Assert(rendered.Contains(expectedAgents, StringComparison.Ordinal),
                    $"{label} must harmonize Agents=0/0 with AgentHardCap=4 and disabled expansion:\n{rendered}");
            }

            // Localized Militia & Naval transport on empire panel
            string expectedMilitia = OfficialEnglishLocalization.FormatDefinitionLabel(null, "LandUnit_Era6_Common_Irregulars");
            string expectedTransport = OfficialEnglishLocalization.FormatDefinitionLabel(null, "NavalUnit_Era6_Common_TransportShip");
            Assert(empirePanel.Contains($"- Militia {expectedMilitia}", StringComparison.Ordinal) &&
                   empirePanel.Contains($"- Naval transport {expectedTransport}", StringComparison.Ordinal),
                $"Empire panel must localize Militia and Naval transport via FormatDefinitionLabel:\n{empirePanel}");
            string? militiaTitle = OfficialEnglishLocalization.ResolveOfficialTitle("LandUnit_Era6_Common_Irregulars");
            if (!string.IsNullOrWhiteSpace(militiaTitle))
            {
                Assert(empirePanel.Contains($"- Militia {militiaTitle} (`LandUnit_Era6_Common_Irregulars`)", StringComparison.Ordinal) &&
                       !militiaTitle.StartsWith("LandUnit_", StringComparison.Ordinal),
                    $"Empire panel must render localized title for LandUnit_Era6_Common_Irregulars when bundle is loaded:\n{empirePanel}");
            }

            // Fail-closed: 0 capitals marked leaves CapitalSettlement=#3 untouched (never guesses)
            view.Settlements[0].IsCapital = false;
            string zeroCapEmpire = EnginePanelInspector.InspectPanel(view, "empire", null);
            string zeroCapPrompt = AssembleTurnPrompt(view);
            Assert(zeroCapEmpire.Contains("CapitalSettlement=#3", StringComparison.Ordinal) &&
                   !zeroCapEmpire.Contains("cityId=949", StringComparison.Ordinal) &&
                   zeroCapPrompt.Contains("CapitalSettlement=#3", StringComparison.Ordinal),
                $"0 marked capitals must stay fail-closed as CapitalSettlement=#3.\nEmpire:\n{zeroCapEmpire}");

            // Fail-closed: 2 capitals marked leaves CapitalSettlement=#3 untouched (never guesses)
            view.Settlements[0].IsCapital = true;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 950UL,
                Name = "DuplicateCap",
                Status = "City",
                IsCapital = true,
                Column = 14,
                Row = 8,
                MainTerritoryIndex = 4
            });
            string twoCapExtra = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view));
            Assert(twoCapExtra.Contains("CapitalSettlement=#3", StringComparison.Ordinal) &&
                   !twoCapExtra.Contains("cityId=949", StringComparison.Ordinal) &&
                   !twoCapExtra.Contains("cityId=950", StringComparison.Ordinal),
                $"2 marked capitals must stay fail-closed as CapitalSettlement=#3:\n{twoCapExtra}");

            // Fail-closed: null view keeps CapitalSettlement=#3 and Agents=`0/0` (active slots)
            string nullViewExtra = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false));
            Assert(nullViewExtra.Contains("CapitalSettlement=#3", StringComparison.Ordinal) &&
                   nullViewExtra.Contains("Agents=`0/0` (active slots)", StringComparison.Ordinal),
                $"Null-view BuildEmpireInfoExtraLines must stay fail-closed:\n{nullViewExtra}");
        });

        runTest("DeepR16A-3: FormatTerritoryStatusTag decodes FoW-safe PatrolledBy=E{i}, falls back to bare Patrolled on null/0 mask, and suppresses the spawn classification", () =>
        {
            var view = BuildBaseView(seat: 0);

            // Single known patroller E1 + NewWorld
            var patrolledE1 = new TerritoryCompleteState
            {
                TerritoryIndex = 7,
                Claimed = true,
                Patrolled = true,
                PatrolledByEmpireBits = 1 << 1,
                IsNewWorld = true
            };
            string tagE1 = V065FollowupRenderFacts.FormatTerritoryStatusTag(patrolledE1, 76);
            Assert(tagE1 == " [Claimed,PatrolledBy=E1]",
                $"Expected ' [Claimed,PatrolledBy=E1]', got '{tagE1}'.");

            // Multiple known patrollers E0 and E2
            var patrolledMulti = new TerritoryCompleteState
            {
                TerritoryIndex = 8,
                Patrolled = true,
                PatrolledByEmpireBits = (1 << 0) | (1 << 2),
                IsNewWorld = false
            };
            string tagMulti = V065FollowupRenderFacts.FormatTerritoryStatusTag(patrolledMulti, 76);
            Assert(tagMulti == " [PatrolledBy=E0,E2]" && !tagMulti.Contains("NewWorld", StringComparison.Ordinal),
                $"Expected ' [PatrolledBy=E0,E2]' without NewWorld, got '{tagMulti}'.");

            // Unmet patroller sanitized by ViewerMapProjection.RestrictTerritoryContacts -> null mask -> bare Patrolled
            var unmetPatrol = new TerritoryCompleteState
            {
                TerritoryIndex = 9,
                Patrolled = true,
                PatrolledByEmpireBits = 1 << 2
            };
            ViewerMapProjection.RestrictTerritoryContacts(view.Meta, unmetPatrol);
            Assert(unmetPatrol.Patrolled == true && unmetPatrol.PatrolledByEmpireBits == null,
                "RestrictTerritoryContacts must mask unmet patroller bitmask to null while keeping Patrolled=true.");
            string tagNullMask = V065FollowupRenderFacts.FormatTerritoryStatusTag(unmetPatrol, 76);
            Assert(tagNullMask == " [Patrolled]" && !tagNullMask.Contains("PatrolledBy=", StringComparison.Ordinal),
                $"Null PatrolledByEmpireBits with Patrolled=true must fall back to bare ' [Patrolled]', got '{tagNullMask}'.");

            // Zero bitmask with Patrolled=true -> bare Patrolled; Patrolled=false & mask=0 -> empty
            var zeroMaskPatrolled = new TerritoryCompleteState { TerritoryIndex = 10, Patrolled = true, PatrolledByEmpireBits = 0 };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(zeroMaskPatrolled, 76) == " [Patrolled]",
                "Patrolled=true with 0 mask must fall back to bare ' [Patrolled]'.");

            var unpatrolledOldWorld = new TerritoryCompleteState { TerritoryIndex = 11, Patrolled = false, PatrolledByEmpireBits = 0, IsNewWorld = false };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(unpatrolledOldWorld, 76) == string.Empty,
                "Unpatrolled non-NewWorld territory with default fields must stay byte-compatible empty.");

            // NewWorld alone renders cleanly
            var newWorldOnly = new TerritoryCompleteState { TerritoryIndex = 12, IsNewWorld = true };
            Assert(V065FollowupRenderFacts.FormatTerritoryStatusTag(newWorldOnly, 76) == string.Empty,
                "Public patrol tags must not include a spawn classification.");
        });

        runTest("DeepR16A-4: BuildBattleReportPanelLines renders InitHex coordinates when valid and omits cleanly when < 0 or worldWidth <= 0", () =>
        {
            const int worldWidth = 76;
            int atkTile = 5 * worldWidth + 12; // (12,5)
            int defTile = 5 * worldWidth + 13; // (13,5)

            BattleCompleteState MakeBattle(int atkIdx, int defIdx) => new()
            {
                BattleGuid = 77701UL,
                BattleType = "Field",
                BattleState = "Battle",
                BattleTileIndex = defTile,
                BattleColumn = 13,
                BattleRow = 5,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                CurrentRound = 1,
                MaximumRoundCount = 3,
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "Battle",
                    RoundCount = 1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    AttackerTileIndex = atkIdx,
                    DefenderTileIndex = defIdx
                }
            };

            // Both attacker and defender origin tiles valid
            string both = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(MakeBattle(atkTile, defTile), 0, worldWidth));
            Assert(both.Contains("InitHex: Atk=(12,5) Def=(13,5)", StringComparison.Ordinal),
                $"Both valid origin tiles must render 'InitHex: Atk=(12,5) Def=(13,5)':\n{both}");

            // Only attacker origin tile valid (defender masked to -1)
            string atkOnly = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(MakeBattle(atkTile, -1), 0, worldWidth));
            Assert(atkOnly.Contains("InitHex: Atk=(12,5)", StringComparison.Ordinal) &&
                   !atkOnly.Contains("Def=(", StringComparison.Ordinal),
                $"Attacker-only origin tile must render 'InitHex: Atk=(12,5)' without Def:\n{atkOnly}");

            // Only defender origin tile valid (attacker masked to -1)
            string defOnly = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(MakeBattle(-1, defTile), 0, worldWidth));
            Assert(defOnly.Contains("InitHex: Def=(13,5)", StringComparison.Ordinal) &&
                   !defOnly.Contains("Atk=(", StringComparison.Ordinal),
                $"Defender-only origin tile must render 'InitHex: Def=(13,5)' without Atk:\n{defOnly}");

            // Both < 0 -> InitHex omitted completely
            string neither = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(MakeBattle(-1, -1), 0, worldWidth));
            Assert(!neither.Contains("InitHex:", StringComparison.Ordinal),
                $"Negative AttackerTileIndex and DefenderTileIndex must omit InitHex:\n{neither}");

            // Explicit worldWidth <= 0 -> InitHex omitted completely
            string zeroWidth = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(MakeBattle(atkTile, defTile), 0, 0));
            Assert(!zeroWidth.Contains("InitHex:", StringComparison.Ordinal),
                $"worldWidth <= 0 must omit InitHex cleanly:\n{zeroWidth}");

            // Military panel 2-arg call path derives exact worldWidth from consistent BattleTileIndex/Column/Row
            var view = BuildBaseView(seat: 0);
            view.Military.ActiveBattles.Add(MakeBattle(atkTile, defTile));
            string militaryPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(militaryPanel.Contains("InitHex: Atk=(12,5) Def=(13,5)", StringComparison.Ordinal),
                $"Military panel must render InitHex coordinates for battle report:\n{militaryPanel}");
        });

        runTest("DeepR16A-5: Strict line caps (V065FollowupRenderFacts.cs <= 975, Helpers <= 250, all others <= 980) and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.Helpers.cs", 250, true),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound02CEconomyCitiesPolishTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound15BEndgameProximityVassalsAndPinnedFleetTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound16AEmpireInfoParityAndTerritoryTagsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 16A owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            // Confirm zero static fields in V065FollowupRenderFacts.Helpers.cs (no cross-partial static init dependency).
            string helpersRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs"));
            Assert(!helpersRaw.Contains("static readonly", StringComparison.Ordinal) &&
                   helpersRaw.Contains("public static partial class V065FollowupRenderFacts", StringComparison.Ordinal),
                "V065FollowupRenderFacts.Helpers.cs must declare public static partial class V065FollowupRenderFacts with zero static field dependencies.");
        });
    }
}
