using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback304Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string InvokeNationalProjectsOverview(EmpireCompleteHumanView view, bool compact)
    {
        var mi = typeof(EnginePanelInspector).GetMethod("NationalProjectsOverview", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (string)mi.Invoke(null, new object[] { view, compact })!;
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            EmpireGuid = 7304UL,
            Turn = 99,
            SandboxFrame = 9952,
            BridgeVersion = "0.6.20",
            GameId = "g-304",
            LoadId = "l-304",
            IsAlive = true,
            WorldWidth = 24,
            WorldHeight = 14,
            SeatObservationSequence = 1370,
            CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(99)
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f,
            MoneyStockExact = 5000m,
            MoneyStockRaw = 5000000,
            FixedPointScale = 1000
        },
        WondersAndProjects = new WondersAndProjectsState()
    };

    public static void Register(Action<string, Action> run)
    {
        run("R304 1: map_city NationalProject 0-site gap surfaces ExclusionRadius target, LiveVisible ring rule, and territory sight", () =>
        {
            var view = BuildBaseView();
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "NuclearTest",
                DefinitionName = "Extension_NationalProject_NuclearTest_Level3",
                NationalProjectLevel = 3,
                IsUnlocked = true,
                IsForbidden = false,
                LockOnCompletion = true,
                ExclusionRadius = 3
            });
            view.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                Family = "NuclearTest",
                EmpireIndex = 0,
                IsOwnEmpire = true,
                LastCompletionTileIndex = 24 * 2 + 5
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2149UL,
                Name = "Babylon",
                Status = "City",
                MainTerritoryIndex = 11,
                AttachedTerritoryIndices = new List<int> { 12 },
                TileIndex = 24 * 1 + 4,
                Column = 4,
                Row = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_NationalProject_NuclearTest_Level3",
                        Category = "NationalProject",
                        IsAvailable = true,
                        IsPositionable = true,
                        FailureFlags = "None",
                        ValidPlacementTilesTotalCount = 0
                    }
                }
            });
            view.Map = new()
            {
                ExploredTerritories = new()
                {
                    new() { TerritoryIndex = 11, OwnerEmpireIndex = 0, SettlementGuid = 2149UL, Claimed = true },
                    new() { TerritoryIndex = 12, OwnerEmpireIndex = 0, SettlementGuid = 2149UL, Claimed = true }
                },
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 24 * 1 + 4, Column = 4, Row = 1, TerritoryIndex = 11, VisibilityState = "LiveVisible", Biome = "Grassland" },
                    new() { TileIndex = 24 * 1 + 5, Column = 5, Row = 1, TerritoryIndex = 11, VisibilityState = "LiveVisible", Biome = "Grassland" },
                    new() { TileIndex = 24 * 2 + 5, Column = 5, Row = 2, TerritoryIndex = 12, VisibilityState = "ExploredFogged", Biome = "Grassland" }
                }
            };

            string preview = LiveMapDatabase.ExecuteMapCity(view, "2149", "Extension_NationalProject_NuclearTest_Level3");
            Check(preview.Contains("ExclusionRadius=3 is checked against placed National Project districts and queued map constructions", StringComparison.Ordinal) &&
                  preview.Contains("full radius-3 ring to be LiveVisible", StringComparison.Ordinal) &&
                  preview.Contains("City territory sight: 2 LiveVisible, 1 ExploredFogged hex(es)", StringComparison.Ordinal) &&
                  preview.Contains("Family LastCompletion=(5,2).", StringComparison.Ordinal),
                $"map_city project gap missing ExclusionRadius/LiveVisible sight diagnostics:\n{preview}");
        });

        run("R304 2: FormatInvalidWonderPlacementMessage appends ExclusionRadius/LiveVisible note only when ExclusionRadius>0 and ValidTileCount==0", () =>
        {
            var zeroRadius = new WonderPlacementPreviewDto
            {
                Succeeded = true,
                ValidTileCount = 0,
                ExclusionRadius = 3,
                ValidTiles = new List<DistrictPlacementOptionDto>()
            };
            string msg0 = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(4227, "Extension_NationalProject_NuclearTest_Level3", 2149UL, zeroRadius);
            Check(msg0.Contains("ValidTileCount=0, ExclusionRadius=3", StringComparison.Ordinal) &&
                  msg0.Contains("ExclusionRadius=3 is checked against placed National Project districts/queued map constructions", StringComparison.Ordinal) &&
                  msg0.Contains("full radius-3 ring to be LiveVisible", StringComparison.Ordinal),
                $"Zero-tile ExclusionRadius message missing sight explanation:\n{msg0}");

            var nonZero = new WonderPlacementPreviewDto
            {
                Succeeded = true,
                ValidTileCount = 2,
                ExclusionRadius = 3,
                ValidTiles = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 10, Column = 10, Row = 0 }
                }
            };
            string msgNonZero = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(4227, "Extension_NationalProject_NuclearTest_Level3", 2149UL, nonZero);
            Check(!msgNonZero.Contains("full radius-3 ring", StringComparison.Ordinal),
                $"Non-zero valid tile preview should keep concise wording:\n{msgNonZero}");

            var noRadius = new WonderPlacementPreviewDto
            {
                Succeeded = true,
                ValidTileCount = 0,
                ExclusionRadius = null,
                ValidTiles = new List<DistrictPlacementOptionDto>()
            };
            string msgNoRadius = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(4227, "Extension_ArtificialWonder_Era3_AngkorWat", 2149UL, noRadius);
            Check(!msgNoRadius.Contains("ExclusionRadius=", StringComparison.Ordinal),
                $"Null ExclusionRadius wonder message must remain unchanged:\n{msgNoRadius}");
        });

        run("R304 3: NationalProjectsOverview always emits LockOnCompletion=True on eligible definitions and hints when all cities have 0 sites", () =>
        {
            var view = BuildBaseView();
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "SpaceRace",
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                NationalProjectLevel = 1,
                IsUnlocked = true,
                IsForbidden = false,
                LockOnCompletion = true,
                ExclusionRadius = 2
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2398UL,
                Name = "San Lorenzo",
                Status = "City",
                TileIndex = 10,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                        Category = "NationalProject",
                        IsAvailable = true,
                        IsPositionable = true,
                        ValidPlacementTilesTotalCount = 0
                    }
                }
            });

            string overview = InvokeNationalProjectsOverview(view, compact: false);
            Check(overview.Contains("IsUnlocked=True IsForbidden=False LockOnCompletion=True", StringComparison.Ordinal) &&
                  overview.Contains("0-site catalog: 1 city [PlacementCount=0, unplaceable this turn]", StringComparison.Ordinal) &&
                  overview.Contains("check map_city ExclusionRadius/LiveVisible sight and unlock_fail", StringComparison.Ordinal),
                $"NationalProjectsOverview missing unconditional LockOnCompletion or 0-site hint:\n{overview}");
        });

        run("R304 4: Deeds panel surfaces player-scoped feasibility notes for locked NationalProject deeds and zero-world Smorgasbord resources without leaking fog", () =>
        {
            var view = BuildBaseView();
            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "SpaceRace",
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                NationalProjectLevel = 1,
                IsUnlocked = true,
                IsForbidden = false,
                LockOnCompletion = true
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 2398UL,
                Name = "San Lorenzo",
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                        Category = "NationalProject",
                        IsAvailable = true,
                        ValidPlacementTilesTotalCount = 0
                    }
                }
            });
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Luxury31",
                LocalizedName = "Weapons",
                IsStrategic = false,
                IsDiscovered = true,
                HasAppeared = true,
                TotalAccessCountExact = 0m,
                WorldTotalDepositsCount = 0
            });
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Luxury05",
                LocalizedName = "Pearls",
                IsStrategic = false,
                IsDiscovered = true,
                HasAppeared = true,
                TotalAccessCountExact = 0m,
                WorldTotalDepositsCount = null
            });
            view.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Strategic01",
                LocalizedName = "Copper",
                IsStrategic = true,
                IsDiscovered = true,
                HasAppeared = true,
                TotalAccessCountExact = 3m,
                WorldTotalDepositsCount = 12
            });

            var npDeed = new CompetitiveDeedDto
            {
                DefinitionName = "Fame_CompetitiveDeed_NationalProjectCompleted",
                DeedType = "PerNationalProject",
                ViewerEmpireIndex = 0,
                IsSpecified = true,
                CanBeWonByViewer = true,
                WonByViewer = false,
                ElementName = "NationalProjectFamily_SpaceRace",
                FameReward = 50
            };
            var smorg = new CompetitiveDeedDto
            {
                DefinitionName = "Fame_CompetitiveDeed_AllResourcesAccessed",
                LocalizedName = "Smorgasbord",
                Description = "Get access to every Strategic and Luxury resource.",
                DeedType = "Common",
                ViewerEmpireIndex = 0,
                IsSpecified = true,
                CanBeWonByViewer = true,
                WonByViewer = false,
                FameReward = 150
            };
            view.WondersAndProjects.CompetitiveDeeds.Add(npDeed);
            view.WondersAndProjects.CompetitiveDeeds.Add(smorg);

            string panel = EnginePanelInspector.InspectPanel(view, "deeds", null);
            Check(panel.Contains("Catalog check: 0 own cities report >0 placement sites (1 city/cities report PlacementCount=0; LockOnCompletion=True)", StringComparison.Ordinal) &&
                  panel.Contains("Ledger check: 2 listed resource(s) at 0 own access (1 report WorldTotalDepositsCount=0: Weapons); open deed status does not guarantee visible suppliers or world existence (unexplored fog is unknown).", StringComparison.Ordinal),
                $"Deeds panel missing feasibility hints:\n{panel}");

            // Short notification format (includeDescription=false) must stay concise without panel feasibility notes.
            string shortTag = EnginePanelInspector.FormatCompetitiveDeedRequirementTag(view, smorg, false);
            Check(!shortTag.Contains("Ledger check:", StringComparison.Ordinal),
                $"Short deed requirement tag must not append panel ledger check:\n{shortTag}");
        });
    }
}
