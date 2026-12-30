using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound15BEndgameProximityVassalsAndPinnedFleetTests
{
    private const string ExpectedPinnedLabel =
        "Locked (Pinned in third-party battle arena — not a participant)";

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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 420)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r15b",
                LoadId = "load-r15b",
                SandboxFrame = 4200,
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
                OwnFameExact = 15000m,
                OwnFameRank = seat,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Americans", IsSelf = seat == 0, IsAlive = true, EraIndex = 6, Rank = 0 },
                    new() { EmpireIndex = 1, EmpireName = "Egyptians", IsSelf = seat == 1, IsAlive = true, EraIndex = 6, Rank = 1 },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true, EraIndex = 6, Rank = 2 },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", IsSelf = seat == 3, IsAlive = true, EraIndex = 6, Rank = 3 }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentEraName = "Contemporary",
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 21,
                EraStarsRequired = 0,
                IsNextEraUnlocked = false,
                LockedEraStarsCount = 0
            },
            Economy = new EconomyAndResourcesState
            {
                AgentHardCap = 4f,
                AgentHardCapExact = 4m,
                CityCap = 12,
                CityCountingTowardCap = 9,
                TotalCitiesPopulation = 1309,
                TotalArmiesPopulation = 0
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>()
            }
        };
        return view;
    }

    private static EndGameStatusDto BuildLastHumanStandingEndGame(bool includeTurnLimit = false, int? turnLimit = null)
    {
        var end = new EndGameStatusDto
        {
            DefinitionName = "EndGameDefinition_LastHumanStanding",
            ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
            EndGameStatus = "NotEnded",
            IsEndless = !includeTurnLimit,
            TurnLimit = includeTurnLimit ? turnLimit : null,
            Conditions = new List<EndGameConditionDto>
            {
                new() { DefinitionName = "EndGameCondition_EmpireEliminated", TypeName = "EmpireEliminated", IsEnabled = true },
                new() { DefinitionName = "EndGameCondition_AllEmpireVassalized", TypeName = "AllEmpireVassalized", IsEnabled = true },
                new() { DefinitionName = "EndGameCondition_Pollution", TypeName = "Pollution", IsEnabled = false }
            }
        };
        if (includeTurnLimit)
        {
            end.Conditions.Insert(0, new EndGameConditionDto
            {
                DefinitionName = "EndGameCondition_TurnLimit",
                TypeName = "TurnLimit",
                IsEnabled = true,
                TurnLimit = turnLimit
            });
        }
        return end;
    }

    private static string PromptEndGameLine(EmpireCompleteHumanView view)
    {
        string manualsDir = Path.Combine(FindRepoRoot(), "manuals");
        var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(manualsDir));
        foreach (string line in prompt.Split('\n'))
        {
            if (line.Contains("- **End-Game Rules (engine truth)**", StringComparison.Ordinal))
                return line.TrimEnd('\r');
        }
        return string.Empty;
    }

    private static EmpireCompleteHumanView BuildPinnedFleetView(bool battleTileVisible = true)
    {
        var view = BuildBaseView(seat: 1, turn: 420);
        const int col = 20;
        const int row = 12;
        int tile = row * view.Meta.WorldWidth + col;

        view.Map.HexTilesIncluded = true;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = tile,
            Column = col,
            Row = row,
            TerritoryIndex = 5,
            VisibilityState = battleTileVisible ? "LiveVisible" : "ExploredFogged",
            IsWater = true
        });

        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 0UL,
            ViewerBattleSlot = 0,
            BattleState = BattlePhase.StateContenderRound,
            BattleType = null,
            IsFinished = false,
            ArenaSize = -1,
            AttackerEmpireIndex = -1,
            DefenderEmpireIndex = -1,
            EmpirePlayingIndex = -1,
            BattleTileIndex = tile,
            BattleColumn = col,
            BattleRow = row
        });

        var fleet = new ArmyCompleteState
        {
            ArmyGuid = 8801UL,
            OwnerEmpireIndex = 1,
            Name = "Task Force Alpha",
            Column = col,
            Row = row,
            TileIndex = tile,
            TerritoryIndex = 5,
            State = "Idle",
            IsOnWater = true,
            CanMoveOnWater = true,
            MovementSpeed = 8f,
            CombatStrengthExact = 124m,
            UpkeepExact = 45m,
            IsLocked = true,
            ViewerBattleSlot = null,
            OwnCondition = new OwnArmyConditionDto
            {
                IsLockedByBattle = true,
                BattleRole = string.Empty
            },
            UnitsTotalCount = 1,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = 88011UL,
                    DefinitionName = "Unit_Era6_MissileCruiser",
                    LocalizedName = "Missile Cruiser",
                    HealthRatio = 1f,
                    MovementRatio = 1f,
                    LandSpeed = 0f,
                    NavalSpeed = 8f,
                    AttackRange = 4f,
                    CombatStrengthExact = 124m,
                    UpkeepExact = 45m,
                    OwnAbilityTags = new List<string> { "Artillery", "ScreeningShip" },
                    Operations = new UnitOperationsDto { BombardPerTurn = 1f }
                }
            }
        };
        view.Military.OwnArmies.Add(fleet);
        view.Military.OwnArmyCount = 1;
        view.Military.OwnArmiesTotalCount = 1;
        return view;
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
        runTest("DeepR15B-1: Four-seat vassalage parity eliminates E2 self-referential direct-ties bug and keeps Sovereign counts strictly null/absent", () =>
        {
            // E2 is a vassal of E1; E1 holds E2; E0 and E3 are independent third parties.
            var e0 = BuildBaseView(seat: 0);
            e0.Meta.EndGame = BuildLastHumanStandingEndGame();

            var e1 = BuildBaseView(seat: 1);
            e1.Meta.EndGame = BuildLastHumanStandingEndGame();
            e1.Diplomacy.VassalEmpireIndices = new List<int> { 2 };

            var e2 = BuildBaseView(seat: 2);
            e2.Meta.EndGame = BuildLastHumanStandingEndGame();
            e2.Diplomacy.LiegeEmpireIndex = 1;

            var e3 = BuildBaseView(seat: 3);
            e3.Meta.EndGame = BuildLastHumanStandingEndGame();

            // E2 (vassal): NEVER self-referential Vassalized in your direct diplomatic ties=[E2]; clearly reports liege E1.
            var e2Progress = EndGameViewerProgress.FromView(e2);
            var e2Proximity = EndGameViewerProgress.ReadProximity(e2);
            Assert(e2Progress.SovereignMajorEmpireCount == null &&
                   e2Progress.OnlyOneSovereignRemains == null &&
                   e2Progress.VassalizedEmpireIndices.Count == 0 &&
                   e2Proximity.VerifiedLiegeEmpireIndex == 1 &&
                   e2Proximity.DirectVassalEmpireIndices.Count == 0,
                "E2 (vassal) FromView must keep Sovereign counts null and never list E2 itself as an external direct vassal.");

            string e2Panel = EnginePanelInspector.FormatEndGameStatusLine(e2);
            string e2Prompt = PromptEndGameLine(e2);
            foreach (string rendered in new[] { e2Panel, e2Prompt })
            {
                Assert(rendered.Contains("Your vassalage status: You (E2) are a direct vassal of E1", StringComparison.Ordinal) &&
                       !rendered.Contains("Vassalized in your direct diplomatic ties=[E2]", StringComparison.Ordinal) &&
                       !rendered.Contains("direct diplomatic ties=[E2]", StringComparison.Ordinal) &&
                       !rendered.Contains("Sovereign", StringComparison.Ordinal) &&
                       !rendered.Contains("sovereign=", StringComparison.OrdinalIgnoreCase),
                    $"E2 endgame readout must clearly report direct vassalage to E1 without self-referential ties or Sovereign wording:\n{rendered}");
            }

            // E1 (liege): sees Direct vassals=1/3 other living majors (direct diplomatic ties=[E2]).
            var e1Progress = EndGameViewerProgress.FromView(e1);
            Assert(e1Progress.SovereignMajorEmpireCount == null &&
                   e1Progress.OnlyOneSovereignRemains == null &&
                   e1Progress.VassalizedEmpireIndices.SequenceEqual(new[] { 2 }),
                "E1 (liege) FromView must keep Sovereign counts null and list only verified living direct vassal [2].");

            string e1Panel = EnginePanelInspector.FormatEndGameStatusLine(e1);
            string e1Prompt = PromptEndGameLine(e1);
            foreach (string rendered in new[] { e1Panel, e1Prompt })
            {
                Assert(rendered.Contains("Direct vassals=1/3 other living majors (direct diplomatic ties=[E2])", StringComparison.Ordinal) &&
                       !rendered.Contains("Your vassalage status", StringComparison.Ordinal) &&
                       !rendered.Contains("Sovereign", StringComparison.Ordinal) &&
                       !rendered.Contains("sovereign=", StringComparison.OrdinalIgnoreCase),
                    $"E1 endgame readout must show 1/3 direct vassals and direct diplomatic ties=[E2] without Sovereign wording:\n{rendered}");
            }

            // E0 & E3 (independent third parties): see neither liege status nor E1/E2 direct ties; zero Sovereign leaks.
            foreach (var independent in new[] { e0, e3 })
            {
                var p = EndGameViewerProgress.FromView(independent);
                Assert(p.SovereignMajorEmpireCount == null &&
                       p.OnlyOneSovereignRemains == null &&
                       p.VassalizedEmpireIndices.Count == 0,
                    $"Independent seat E{independent.Meta.EmpireIndex} must have null Sovereign counts and no direct vassals.");

                string panel = EnginePanelInspector.FormatEndGameStatusLine(independent);
                string prompt = PromptEndGameLine(independent);
                foreach (string rendered in new[] { panel, prompt })
                {
                    Assert(rendered.Contains("Living majors in public standings=4/4 (eliminated=0; EmpireEliminated requires <=1 living)", StringComparison.Ordinal) &&
                           !rendered.Contains("Your vassalage status", StringComparison.Ordinal) &&
                           !rendered.Contains("Direct vassals=", StringComparison.Ordinal) &&
                           !rendered.Contains("direct diplomatic ties", StringComparison.Ordinal) &&
                           !rendered.Contains("Sovereign", StringComparison.Ordinal) &&
                           !rendered.Contains("sovereign=", StringComparison.OrdinalIgnoreCase),
                        $"Independent seat E{independent.Meta.EmpireIndex} must not see third-party vassal ties or Sovereign wording:\n{rendered}");
                }
            }

            // Fail-closed FoW: unavailable Domain10.Diplomacy suppresses personal vassal status while keeping public standings.
            e2.UnavailableSections.Add("Domain10.Diplomacy");
            string e2NoDip = EnginePanelInspector.FormatEndGameStatusLine(e2);
            Assert(!e2NoDip.Contains("Your vassalage status", StringComparison.Ordinal) &&
                   e2NoDip.Contains("Living majors in public standings=4/4", StringComparison.Ordinal),
                $"Unavailable Domain10.Diplomacy must suppress vassal status while preserving public standings:\n{e2NoDip}");
        });

        runTest("DeepR15B-2: Public endgame proximity surfaces Living majors, Turns remaining, and preset vs enabled activation switches without leaking hidden rules", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420);
            view.Meta.EndGame = BuildLastHumanStandingEndGame(includeTurnLimit: true, turnLimit: 600);
            view.Meta.KnownFameStandings[3].IsAlive = false; // E3 eliminated in public standings

            string panel = EnginePanelInspector.FormatEndGameStatusLine(view);
            string prompt = PromptEndGameLine(view);
            Assert(panel.Contains("Definition=`EndGameDefinition_LastHumanStanding` (ruleset preset container; active match-end triggers: enabled=[TurnLimit, EmpireEliminated, AllEmpireVassalized])", StringComparison.Ordinal) &&
                   !panel.Contains("enabled=[TurnLimit, EmpireEliminated, AllEmpireVassalized, Pollution]", StringComparison.Ordinal) &&
                   panel.Contains("Turns remaining=180", StringComparison.Ordinal) &&
                   prompt.Contains("Turns remaining=180", StringComparison.Ordinal) &&
                   panel.Contains("Living majors in public standings=3/4 (eliminated=1; EmpireEliminated requires <=1 living)", StringComparison.Ordinal) &&
                   prompt.Contains("Living majors in public standings=3/4 (eliminated=1; EmpireEliminated requires <=1 living)", StringComparison.Ordinal) &&
                   panel.Contains("Known eliminations from standings=[E3]", StringComparison.Ordinal),
                $"Endgame proximity must clarify preset vs enabled switches, show 3/4 living majors, and show Turns remaining=180:\nPANEL:\n{panel}\nPROMPT:\n{prompt}");

            // Hidden TurnLimit must never leak countdown or TurnLimit scalar.
            view.Meta.EndGame.Conditions[0].IsHidden = true;
            string hiddenPanel = EnginePanelInspector.FormatEndGameStatusLine(view);
            string hiddenPrompt = PromptEndGameLine(view);
            foreach (string rendered in new[] { hiddenPanel, hiddenPrompt })
            {
                Assert(!rendered.Contains("Turns remaining=", StringComparison.Ordinal) &&
                       !rendered.Contains("600", StringComparison.Ordinal) &&
                       !rendered.Contains("TurnLimit", StringComparison.Ordinal),
                    $"Hidden TurnLimit must not leak countdown or limit:\n{rendered}");
            }

            // Scenario-scoped EmpireEliminated must not claim default <=1 living requirement.
            view.Meta.EndGame.Conditions[1].ParameterNotes.Add("OptionalEmpireIndexes=2,3");
            string scopedPanel = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(scopedPanel.Contains("Living majors in public standings=3/4 (eliminated=1; scenario-scoped)", StringComparison.Ordinal) &&
                   !scopedPanel.Contains("EmpireEliminated requires <=1 living", StringComparison.Ordinal),
                $"Scenario-scoped EmpireEliminated must stay scenario-scoped:\n{scopedPanel}");
        });

        runTest("DeepR15B-3: Empire panel shows final-era stars, Settlement Population scope with observed army total, and disabled Agent cap clarity", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420);
            view.Meta.EmpireInfo.PopulationTotal = 1309f;
            view.Meta.EmpireInfo.PopulationTotalExact = 1309m;
            view.Meta.EmpireInfo.CurrentAgentCount = 0f;
            view.Meta.EmpireInfo.OverallAgentCount = 0f;
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1001UL,
                OwnerEmpireIndex = 0,
                UnitsTotalCount = 3,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 10011UL },
                    new() { UnitGuid = 10012UL },
                    new() { UnitGuid = 10013UL }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 2001UL,
                OwnerEmpireIndex = 0,
                UnitCount = 2,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 20011UL },
                    new() { UnitGuid = 20012UL }
                }
            });
            view.Military.OwnArmiesTotalCount = 1;

            // An absent transition list alone is not proof that the timeline ends in this era.
            string noThreshold = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(!noThreshold.Contains("stars 21 earned (final era)", StringComparison.Ordinal),
                "An empty list of choices without a published final era was treated as a terminal era.");
            view.Meta.EndGameEraLimit = view.EraAndCulture.CurrentEraIndex;
            string empireFinal = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empireFinal.Contains("stars 21 earned (final era)", StringComparison.Ordinal) &&
                   !empireFinal.Contains("no threshold listed", StringComparison.Ordinal) &&
                   empireFinal.Contains("- Settlement Population 1309 (Armies=5, Total Empire Pop=1314)", StringComparison.Ordinal) &&
                   empireFinal.Contains("Population 1309", StringComparison.Ordinal) &&
                   empireFinal.Contains("Settlement Pop", StringComparison.Ordinal) &&
                   empireFinal.Contains("- Agent cap 4 (Diplomacy expansion disabled)", StringComparison.Ordinal) &&
                   empireFinal.Contains("Agents=`0/0` (active slots; AgentHardCap=`4`; espionage/consulate slots inactive)", StringComparison.Ordinal),
                $"Final-era empire panel must clarify final era stars, Settlement Population + armies total, and disabled Diplomacy expansion agent cap:\n{empireFinal}");

            // Unavailable military must never fabricate Armies=0.
            view.UnavailableSections.Add("Domain9.Military");
            string empireNoMil = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert((empireNoMil.Contains("- Settlement Population 1309\n", StringComparison.Ordinal) ||
                    empireNoMil.Contains("- Settlement Population 1309\r\n", StringComparison.Ordinal)) &&
                   !empireNoMil.Contains("(Armies=", StringComparison.Ordinal) &&
                   !empireNoMil.Contains("Total Empire Pop", StringComparison.Ordinal),
                $"Unavailable Domain9.Military must show only Settlement Population without fabricated army total:\n{empireNoMil}");

            // Non-final era with Diplomacy expansion active and unknown AgentHardCap preserves exact semantics.
            var mid = BuildBaseView(seat: 0, turn: 150);
            mid.EraAndCulture.CurrentEraIndex = 4;
            mid.EraAndCulture.EraStarsEarned = 5;
            mid.EraAndCulture.EraStarsRequired = 7;
            mid.Diplomacy.ExpansionActive = true;
            mid.Economy.AgentHardCap = null;
            mid.Economy.AgentHardCapExact = null;
            string empireMid = EnginePanelInspector.InspectPanel(mid, "empire", null);
            Assert(empireMid.Contains("stars 5/7", StringComparison.Ordinal) &&
                   !empireMid.Contains("(final era)", StringComparison.Ordinal) &&
                   empireMid.Contains("- Agent cap unknown |", StringComparison.Ordinal) &&
                   !empireMid.Contains("Diplomacy expansion disabled", StringComparison.Ordinal),
                $"Mid-era empire panel must preserve earned/required stars, unknown AgentHardCap, and omit disabled tag when active:\n{empireMid}");
        });

        runTest("DeepR15B-4: Non-participant fleet pinned in observed third-party battle arena renders explicit pinned label in MilitaryRosterDetail, military overview, and FieldOperationsPanel", () =>
        {
            var view = BuildPinnedFleetView(battleTileVisible: true);
            var fleet = view.Military.OwnArmies[0];

            string lockSummary = EnginePanelInspector.FormatOwnArmyLockSummary(view, fleet);
            Assert(lockSummary == ExpectedPinnedLabel,
                $"FormatOwnArmyLockSummary must return '{ExpectedPinnedLabel}', got '{lockSummary}'.");

            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            string detail = EnginePanelInspector.InspectPanel(view, "military", "8801");
            string ops = EnginePanelInspector.InspectPanel(view, "military", "operations");

            Assert(overview.Contains(ExpectedPinnedLabel, StringComparison.Ordinal) &&
                   !overview.Contains("Locked (InBattle)", StringComparison.Ordinal),
                $"Military overview must label pinned non-participant fleet cleanly:\n{overview}");

            Assert(detail.Contains("Lock=" + ExpectedPinnedLabel, StringComparison.Ordinal) &&
                   !detail.Contains("Lock=Locked (InBattle)", StringComparison.Ordinal),
                $"MilitaryRosterDetail must label pinned non-participant fleet cleanly:\n{detail}");

            Assert(ops.Contains("### armyId=8801 @ (20,12) | " + ExpectedPinnedLabel, StringComparison.Ordinal) &&
                   !ops.Contains("| Locked (InBattle)", StringComparison.Ordinal),
                $"FieldOperationsPanel must label pinned non-participant fleet cleanly:\n{ops}");

            // FoW safety: if the third-party battle tile is NOT currently visible, never leak it via pinned label.
            var foggedView = BuildPinnedFleetView(battleTileVisible: false);
            var foggedFleet = foggedView.Military.OwnArmies[0];
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(foggedView, foggedFleet) == "Locked (InBattle)",
                "Unseen/fogged third-party battle tile must fail closed to 'Locked (InBattle)' without leaking hidden battle presence.");
        });

        runTest("DeepR15B-5: Participating armies, Meta.IsInBattle=true/null, missing third-party battles, and non-battle locks preserve exact existing labels", () =>
        {
            // (a) No observed third-party battle (matches DeepR6A-5) -> Locked (InBattle).
            var noBattleView = BuildPinnedFleetView(battleTileVisible: true);
            noBattleView.Military.ActiveBattles.Clear();
            var aNoBattle = noBattleView.Military.OwnArmies[0];
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(noBattleView, aNoBattle) == "Locked (InBattle)" &&
                   EnginePanelInspector.InspectPanel(noBattleView, "military", "8801").Contains("Lock=Locked (InBattle)", StringComparison.Ordinal) &&
                   EnginePanelInspector.InspectPanel(noBattleView, "military", "operations").Contains("| Locked (InBattle)", StringComparison.Ordinal),
                "Without an observed third-party battle, battle lock must remain 'Locked (InBattle)'.");

            // (b) Meta.IsInBattle == true -> Locked (InBattle).
            var inBattleView = BuildPinnedFleetView(battleTileVisible: true);
            inBattleView.Meta.IsInBattle = true;
            var aInBattle = inBattleView.Military.OwnArmies[0];
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(inBattleView, aInBattle) == "Locked (InBattle)" &&
                   EnginePanelInspector.InspectPanel(inBattleView, "military", "8801").Contains("Lock=Locked (InBattle)", StringComparison.Ordinal) &&
                   EnginePanelInspector.InspectPanel(inBattleView, "military", "operations").Contains("| Locked (InBattle)", StringComparison.Ordinal),
                "When Meta.IsInBattle=true, battle lock must remain 'Locked (InBattle)'.");

            // (c) ViewerBattleSlot >= 0 -> Locked (InBattle).
            var slotView = BuildPinnedFleetView(battleTileVisible: true);
            var aSlot = slotView.Military.OwnArmies[0];
            aSlot.ViewerBattleSlot = 0;
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(slotView, aSlot) == "Locked (InBattle)" &&
                   EnginePanelInspector.InspectPanel(slotView, "military", "8801").Contains("Lock=Locked (InBattle)", StringComparison.Ordinal) &&
                   EnginePanelInspector.InspectPanel(slotView, "military", "operations").Contains("| Locked (InBattle)", StringComparison.Ordinal),
                "Participating army with ViewerBattleSlot>=0 must remain 'Locked (InBattle)'.");

            // (d) Non-empty OwnCondition.BattleRole -> Locked (InBattle).
            var roleView = BuildPinnedFleetView(battleTileVisible: true);
            var aRole = roleView.Military.OwnArmies[0];
            aRole.OwnCondition.BattleRole = "Reinforcement";
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(roleView, aRole) == "Locked (InBattle)" &&
                   EnginePanelInspector.InspectPanel(roleView, "military", "8801").Contains("Lock=Locked (InBattle)", StringComparison.Ordinal) &&
                   EnginePanelInspector.InspectPanel(roleView, "military", "operations").Contains("| Locked (InBattle)", StringComparison.Ordinal),
                "Participating army with non-empty BattleRole must remain 'Locked (InBattle)'.");

            // (e) Unknown Meta.IsInBattle == null -> never assume false, keep Locked (InBattle).
            var nullInBattleView = BuildPinnedFleetView(battleTileVisible: true);
            nullInBattleView.Meta.IsInBattle = null;
            Assert(EnginePanelInspector.FormatOwnArmyLockSummary(nullInBattleView, nullInBattleView.Military.OwnArmies[0]) == "Locked (InBattle)",
                "Null Meta.IsInBattle (unknown) must never assume false and must keep 'Locked (InBattle)'.");

            // (f) Non-battle lock (IsLocked=true, IsLockedByBattle=false) preserves native distinction.
            var nonBattleLockView = BuildPinnedFleetView(battleTileVisible: true);
            var aOtherLock = nonBattleLockView.Military.OwnArmies[0];
            aOtherLock.OwnCondition.IsLockedByBattle = false;
            string otherLock = EnginePanelInspector.FormatOwnArmyLockSummary(nonBattleLockView, aOtherLock);
            Assert(otherLock.Contains("Locked=`True`", StringComparison.Ordinal) &&
                   otherLock.Contains("IsLockedByBattle=False", StringComparison.Ordinal) &&
                   !otherLock.Contains("Pinned in third-party", StringComparison.Ordinal) &&
                   !otherLock.Contains("Locked (InBattle)", StringComparison.Ordinal),
                $"Non-battle lock must preserve Locked=`True`, IsLockedByBattle=False, got: {otherLock}");
        });

        runTest("DeepR15B-6: Strict Round 15B line caps (<= 980) and zero LocalEmpire/EffectMapper in all owned runtime files", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/PlayerScope/PlayerRules/EndGameViewerProgress.cs", 980, true),
                ("src/HumankindArena.CliHost/EndGameVisibility.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound15BEndgameProximityVassalsAndPinnedFleetTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 15B owned file: {relPath}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 15B owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 15B runtime file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
