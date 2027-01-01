using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback303Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string InvokeEndGameRulesLine(EmpireCompleteHumanView view)
    {
        var mi = typeof(EnginePanelInspector).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Single(m => m.Name == "FormatEndGameEngineRulesLine" && m.GetParameters().Length == 1);
        return (string)mi.Invoke(null, new object[] { view })!;
    }

    private static string InvokeNationalProjectsOverview(EmpireCompleteHumanView view, bool compact)
    {
        var mi = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverview", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (string)mi.Invoke(null, new object[] { view, compact })!;
    }

    private static EmpireCompleteHumanView BuildBaseView(bool pollutionDisabled) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            EmpireGuid = 7303UL,
            Turn = 96,
            SandboxFrame = 420,
            BridgeVersion = "0.6.20",
            GameId = "g-303",
            LoadId = "l-303",
            IsAlive = true,
            WorldWidth = 24,
            WorldHeight = 14,
            SeatObservationSequence = 88,
            CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(45),
            EndGame = new()
            {
                ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true },
                    new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true },
                    new() { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllEmpireVassalized", IsEnabled = true }
                }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 2400f,
            MoneyStockExact = 2400m,
            MoneyStockRaw = 2400000,
            FixedPointScale = 1000,
            PollutionEnabled = !pollutionDisabled
        },
        LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
        {
            ViewerEmpireIndex = 0,
            Turn = 96,
            SandboxFrame = 420,
            ClimateAndTimeline = new ClimateAndTimelineDto
            {
                IsPollutionDisabled = pollutionDisabled
            }
        },
        WondersAndProjects = new WondersAndProjectsState
        {
            ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                    LocalizedName = "Angkor Wat",
                    EraIndex = 3,
                    Status = "Unclaimed",
                    ClaimCheckKnown = true,
                    CanClaimNow = true
                }
            }
        }
    };

    public static void Register(Action<string, Action> run)
    {
        run("R303 1: Compact End-Game Rules prompt line surfaces SessionOverrides=[Pollution=OFF] within 320-char budget", () =>
        {
            var disabledView = BuildBaseView(pollutionDisabled: true);
            string compact = InvokeEndGameRulesLine(disabledView);
            Check(compact.Contains("SessionOverrides=[Pollution=OFF]", StringComparison.Ordinal) &&
                  compact.Contains("view_panel(tab=\"rules\", targetId=\"speed_endgame\")", StringComparison.Ordinal) &&
                  compact.Length <= 320,
                $"Expected compact override tag within 320 chars (len={compact.Length}):\n{compact}");

            var enabledView = BuildBaseView(pollutionDisabled: false);
            string normal = InvokeEndGameRulesLine(enabledView);
            Check(!normal.Contains("SessionOverrides=", StringComparison.Ordinal) && normal.Length <= 320,
                $"Normal match must not emit SessionOverrides:\n{normal}");

            var longView = BuildBaseView(pollutionDisabled: true);
            longView.Meta.EndGame.Conditions.Add(new() { TypeName = "TurnLimit", IsEnabled = true });
            longView.Meta.EndGame.Conditions.Add(new() { TypeName = "EndOfEra", IsEnabled = true });
            longView.Meta.EndGame.Conditions.Add(new() { TypeName = "AllTechnologiesResearched", IsEnabled = true });
            longView.Meta.EndGame.Conditions.Add(new() { TypeName = "SpaceRace", IsEnabled = false });
            longView.Meta.EndGame.Conditions.Add(new() { TypeName = "FameRankThreshold", IsEnabled = false });
            longView.Meta.EndGame.TurnLimit = 300;
            string longLine = InvokeEndGameRulesLine(longView);
            Check(longLine.Contains("view_panel(tab=\"rules\", targetId=\"speed_endgame\")", StringComparison.Ordinal) &&
                  (longLine.Length <= 320 || !longLine.Contains("SessionOverrides=", StringComparison.Ordinal)),
                $"Override tag must never push line over budget (len={longLine.Length}):\n{longLine}");
        });

        run("R303 2: Wonders panel and rules:speed_endgame report live SpaceRace presence without leaking hidden conditions", () =>
        {
            var lhsView = BuildBaseView(pollutionDisabled: true);
            string lhsWonders = EnginePanelInspector.InspectPanel(lhsView, "wonders", null);
            Check(lhsWonders.Contains("Unclaim refunds 0 Influence; cannot unclaim once InConstruction (ArtificialWonderTooLateToUnclaim=1024).", StringComparison.Ordinal) &&
                  lhsWonders.Contains("SpaceRace note (quirk B3): `EndGameCondition_SpaceRace` triggers even if disabled in rules (see EndGame rules; engine ignores disabled toggle).", StringComparison.Ordinal) &&
                  lhsWonders.Contains("Absent from EndGameDefinition_LastHumanStanding unless listed in rules:speed_endgame.", StringComparison.Ordinal) &&
                  lhsWonders.Contains("SpaceRace not listed in live EndGame.Conditions.", StringComparison.Ordinal),
                $"LHS wonders panel missing live SpaceRace absence suffix or MR27 notes:\n{lhsWonders}");

            var hiddenSrView = BuildBaseView(pollutionDisabled: true);
            hiddenSrView.Meta.EndGame.Conditions.Add(new()
            {
                TypeName = "SpaceRace",
                DefinitionName = "EndGameCondition_SpaceRace",
                IsEnabled = true,
                IsHidden = true
            });
            string hiddenWonders = EnginePanelInspector.InspectPanel(hiddenSrView, "wonders", null);
            Check(hiddenWonders.Contains("SpaceRace not listed in live EndGame.Conditions.", StringComparison.Ordinal) &&
                  !hiddenWonders.Contains("SpaceRace listed in live EndGame.Conditions", StringComparison.Ordinal),
                $"Hidden SpaceRace condition must never leak into wonders panel:\n{hiddenWonders}");

            var activeSrView = BuildBaseView(pollutionDisabled: false);
            activeSrView.Meta.EndGame.Conditions.Add(new()
            {
                TypeName = "SpaceRace",
                DefinitionName = "EndGameCondition_SpaceRace",
                IsEnabled = true,
                IsHidden = false
            });
            string activeWonders = EnginePanelInspector.InspectPanel(activeSrView, "wonders", null);
            Check(activeWonders.Contains("SpaceRace listed in live EndGame.Conditions (enabled=True).", StringComparison.Ordinal),
                $"Visible SpaceRace condition must surface in wonders panel:\n{activeWonders}");

            var rulesLhs = new MatchRulesSnapshotDto
            {
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_LastHumanStanding",
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true },
                        new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true }
                    }
                }
            };
            string rulesLhsText = CurrentRulesPanel.Format(lhsView, rulesLhs, null, "speed_endgame");
            Check(rulesLhsText.Contains("SpaceRaceConditionPresence: NOT PRESENT in EndGameDefinition_LastHumanStanding", StringComparison.Ordinal),
                $"rules:speed_endgame must state SpaceRace NOT PRESENT on LHS:\n{rulesLhsText}");

            var rulesSr = new MatchRulesSnapshotDto
            {
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_Default",
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { TypeName = "SpaceRace", DefinitionName = "EndGameCondition_SpaceRace", IsEnabled = false }
                    }
                }
            };
            string rulesSrText = CurrentRulesPanel.Format(activeSrView, rulesSr, null, "speed_endgame");
            Check(rulesSrText.Contains("SpaceRaceConditionPresence: PRESENT (EndGameCondition_SpaceRace, enabled=False).", StringComparison.Ordinal),
                $"rules:speed_endgame must state SpaceRace PRESENT when listed:\n{rulesSrText}");
        });

        run("R303 3: NationalProjects and map_city surface active project lock, LockOnCompletion, and separate 0-site catalog cities", () =>
        {
            var view = BuildBaseView(pollutionDisabled: true);
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "SpaceRace",
                DefinitionName = "NationalProject_SpaceRace_Level3",
                NationalProjectLevel = 3,
                IsUnlocked = true,
                IsForbidden = false,
                LockOnCompletion = true,
                ExclusionRadius = 2
            });
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "SpaceRace",
                DefinitionName = "NationalProject_SpaceRace_Level1",
                NationalProjectLevel = 1,
                IsUnlocked = true,
                IsForbidden = true,
                LockOnCompletion = true
            });
            view.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0,
                DefinitionName = "NationalProject_SpaceRace_Level3",
                Status = "InConstruction",
                IsArtificialWonder = false
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 301UL,
                Name = "Sydney",
                Status = "City",
                TileIndex = 25,
                Column = 1,
                Row = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "NationalProject_SpaceRace_Level3",
                        Category = "NationalProject",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCostExact = 12000m,
                        ValidPlacementTilesTotalCount = 2
                    },
                    new()
                    {
                        DefinitionName = "NationalProject_SpaceRace_Level1",
                        Category = "NationalProject",
                        IsAvailable = false,
                        IsPositionable = true,
                        FailureFlags = "Locked"
                    }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 302UL,
                Name = "Perth",
                Status = "City",
                MainTerritoryIndex = 1,
                TileIndex = 30,
                Column = 6,
                Row = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "NationalProject_SpaceRace_Level3",
                        Category = "NationalProject",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCostExact = 12000m,
                        ValidPlacementTilesTotalCount = 0
                    }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 303UL,
                Name = "Darwin",
                Status = "City",
                TileIndex = 35,
                Column = 11,
                Row = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "NationalProject_SpaceRace_Level3",
                        Category = "NationalProject",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCostExact = 12000m,
                        ValidPlacementTilesTotalCount = null
                    }
                }
            });
            view.Map = new()
            {
                ExploredTerritories = new()
                {
                    new() { TerritoryIndex = 1, OwnerEmpireIndex = 0, SettlementGuid = 302UL, Claimed = true }
                },
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 30, Column = 6, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible", Biome = "Grassland" }
                }
            };

            string overview = InvokeNationalProjectsOverview(view, compact: false);
            Check(overview.Contains("Active Empire National Project Lock", StringComparison.Ordinal) &&
                  overview.Contains("NationalProject_SpaceRace_Level3", StringComparison.Ordinal) &&
                  overview.Contains("LockOnCompletion=True", StringComparison.Ordinal) &&
                  overview.Contains("Buildable: Sydney(12000), Darwin(12000)", StringComparison.Ordinal) &&
                  overview.Contains("0-site catalog: 1 city [PlacementCount=0, unplaceable this turn]", StringComparison.Ordinal) &&
                  !overview.Contains("Perth", StringComparison.Ordinal),
                $"NationalProjectsOverview did not separate 0-site catalog cities or surface active lock:\n{overview}");

            string mapPreview = LiveMapDatabase.ExecuteMapCity(view, "302", "NationalProject_SpaceRace_Level3");
            Check(mapPreview.Contains("Active own National Project `InConstruction`: NationalProject_SpaceRace_Level3", StringComparison.Ordinal) &&
                  mapPreview.Contains("LockOnCompletion=True", StringComparison.Ordinal) &&
                  mapPreview.Contains("unlock_fail:NationalProject_SpaceRace_Level3:302", StringComparison.Ordinal),
                $"map_city preview missing active project lock or unlock_fail diagnostic:\n{mapPreview}");
        });

        run("R303 4: found_outpost schema preserves R298 contracts and clarifies Settler, NoOutpostCenter deposit, and RouteCommittedInTransit", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["found_outpost"];
            var fn = JsonSerializer.SerializeToElement(spec.OpenAiDefinition).GetProperty("function");
            string desc = fn.GetProperty("description").GetString()!;
            Check(desc.Contains("A route alone does not confirm founding.", StringComparison.Ordinal) &&
                  desc.Contains("NoOutpostCenter/NoPOIAllowed", StringComparison.Ordinal) &&
                  desc.Contains("army_upkeep(op=\"move_settler_found\")", StringComparison.Ordinal) &&
                  desc.Contains("RouteCommittedInTransit", StringComparison.Ordinal),
                $"found_outpost description missing R303 clarifications:\n{desc}");
        });
    }
}
