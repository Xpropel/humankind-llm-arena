using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback305Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildStrikeView(string? targetDistrictName, string targetVisibility = "LiveVisible")
    {
        return new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = 0,
                EmpireGuid = 7305UL,
                Turn = 100,
                SandboxFrame = 181,
                BridgeVersion = "0.6.20",
                GameId = "g-305",
                LoadId = "l-305",
                IsAlive = true,
                WorldWidth = 10,
                WorldHeight = 6,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = 0, IsSelf = true },
                    new() { EmpireIndex = 1 }
                },
                SeatObservationSequence = 65,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(100)
            },
            Military = new()
            {
                OwnSquadrons = new()
                {
                    new()
                    {
                        OwnerEmpireIndex = 0,
                        SquadronGuid = 701UL,
                        TileIndex = 1,
                        Column = 1,
                        Row = 0,
                        OwnRosterVerified = true,
                        IsLockedByBattle = false,
                        IsLockedByAirStrike = false,
                        UnitCount = 1,
                        AttackRange = 20f,
                        SquadronState = "Idle",
                        Units = new()
                        {
                            new()
                            {
                                UnitGuid = 73UL,
                                DefinitionName = "AirUnit_Era6_Common_NuclearWarheads",
                                OwnAbilityTags = new() { "MissileStrike", "UseNuclearWeapon" },
                                HealthRatio = 1f,
                                MovementRatio = 1f,
                                Operations = new() { FlightState = "Idle", StrikeRadius = 20 }
                            }
                        }
                    },
                    new()
                    {
                        OwnerEmpireIndex = 0,
                        SquadronGuid = 700UL,
                        TileIndex = 0,
                        Column = 0,
                        Row = 0,
                        OwnRosterVerified = true,
                        IsLockedByBattle = false,
                        IsLockedByAirStrike = false,
                        UnitCount = 1,
                        AttackRange = 10f,
                        SquadronState = "Idle",
                        Units = new()
                        {
                            new()
                            {
                                UnitGuid = 71UL,
                                DefinitionName = "AirUnit_Era6_Common_Fighter",
                                OwnAbilityTags = new() { "AirStrike" },
                                HealthRatio = 1f,
                                MovementRatio = 1f,
                                Operations = new() { FlightState = "Idle", StrikeRadius = 10 }
                            }
                        }
                    }
                },
                VisibleForeignArmies = new()
                {
                    new()
                    {
                        OwnerEmpireIndex = 1,
                        ArmyGuid = 500UL,
                        Name = "Border Force",
                        TileIndex = 2,
                        Column = 2,
                        Row = 0,
                        UnitsTotalCount = 1,
                        Units = new()
                        {
                            new() { AntiAirCombatStrength = 0f }
                        }
                    }
                }
            },
            Map = new()
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 1, VisibilityState = "LiveVisible", Biome = "Grassland" },
                    new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 1, VisibilityState = "LiveVisible", Biome = "Grassland" },
                    new()
                    {
                        TileIndex = 2,
                        Column = 2,
                        Row = 0,
                        TerritoryIndex = 2,
                        VisibilityState = targetVisibility,
                        Biome = "Grassland",
                        DistrictName = targetDistrictName ?? string.Empty,
                        VisibleArmyGuid = targetVisibility == "LiveVisible" ? 500UL : 0UL
                    }
                }
            }
        };
    }

    private static EmpireCompleteHumanView BuildSiloQueueView(bool includeQueuedSilo, bool includeOtherBuiltSilo)
    {
        var settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 2768UL,
                Name = "Sippar",
                Status = "City",
                IsAbleToProduce = true,
                MainTerritoryIndex = 10,
                TileIndex = 10,
                Column = 0,
                Row = 1,
                ConstructionQueue = includeQueuedSilo
                    ? new()
                    {
                        new() { QueueIndex = 0, DefinitionName = "Extension_Base_MissileSilo", TargetTileIndex = 11 }
                    }
                    : new(),
                AvailableConstructions = new()
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_MissileSilo",
                        Category = "Extension",
                        IsAvailable = true,
                        IsPositionable = true,
                        FailureFlags = "None"
                    },
                    new()
                    {
                        DefinitionName = "AirUnit_Era6_Common_NuclearWarheads",
                        Category = "Missile",
                        IsAvailable = false,
                        IsPositionable = false,
                        FailureFlags = "NoMissileSpawnPointAvailable",
                        FullFailureFlags = "NoMissileSpawnPointAvailable"
                    }
                }
            }
        };
        if (includeOtherBuiltSilo)
        {
            settlements.Add(new()
            {
                SettlementGuid = 9381UL,
                Name = "Sydney",
                Status = "City",
                IsAbleToProduce = true,
                MainTerritoryIndex = 12,
                TileIndex = 20,
                Column = 0,
                Row = 2,
                Districts = new()
                {
                    new()
                    {
                        DistrictGuid = 9901UL,
                        DefinitionName = "Extension_Base_MissileSilo",
                        Status = "Active",
                        InactiveFlags = "None",
                        TileIndex = 21,
                        Column = 1,
                        Row = 2
                    }
                }
            });
            settlements.Add(new()
            {
                SettlementGuid = 9550UL,
                Name = "Melbourne",
                Status = "City",
                IsAbleToProduce = true,
                MainTerritoryIndex = 13,
                TileIndex = 30,
                Column = 0,
                Row = 3,
                Districts = new()
                {
                    new()
                    {
                        DistrictGuid = 9902UL,
                        DefinitionName = "Extension_Base_MissileSilo",
                        Status = "Inactive",
                        InactiveFlags = "CityBesieged",
                        TileIndex = 31,
                        Column = 1,
                        Row = 3
                    }
                }
            });
        }
        return new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = 0,
                EmpireGuid = 7305UL,
                Turn = 100,
                SandboxFrame = 190,
                BridgeVersion = "0.6.20",
                GameId = "g-305",
                LoadId = "l-305",
                IsAlive = true,
                WorldWidth = 10,
                WorldHeight = 6,
                SeatObservationSequence = 72,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(100)
            },
            Map = new()
            {
                HexTilesIncluded = true,
                ExploredTerritories = new()
                {
                    new() { TerritoryIndex = 10, OwnerEmpireIndex = 0, SettlementGuid = 2768UL, Claimed = true }
                },
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 10, Column = 0, Row = 1, TerritoryIndex = 10, VisibilityState = "LiveVisible", Biome = "Grassland" },
                    new() { TileIndex = 11, Column = 1, Row = 1, TerritoryIndex = 10, VisibilityState = "LiveVisible", Biome = "Grassland" }
                }
            },
            Settlements = settlements
        };
    }

    public static void Register(Action<string, Action> run)
    {
        run("R305 1: LiveStrikePanel appends nuclear launch-eligibility note on valid nuclear_strike preview only", () =>
        {
            var viewEmpty = BuildStrikeView(null);
            StrikeAnswer MakeAnswer(EmpireCompleteHumanView v, string op, string dmgType, ulong sq, ulong unit)
            {
                var q = StrikePreviewRules.Select(v, op, sq, new[] { unit }, 2);
                Check(q != null, $"StrikePreviewRules.Select returned null for {op}");
                var row = new BombardResultDto
                {
                    TargetEntityType = "Army",
                    TileIndex = 2,
                    EntityGuid = 500UL,
                    EmpireIndex = 1,
                    HealthDamageMinimum = 100m,
                    HealthDamageMaximum = 100m
                };
                row.EntityName = StrikePreviewRules.ObservedName(v, q, row);
                return new StrikeAnswer
                {
                    Selection = q,
                    SandboxFrame = v.Meta.SandboxFrame,
                    Preview = new()
                    {
                        Available = true,
                        IsValid = true,
                        DamageActionType = dmgType,
                        AttackerEmpireIndex = 0,
                        CenterTileIndex = 2,
                        FailureFlags = "None",
                        FailureMasks =
                        [
                            new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x0", Names = [] },
                            new() { EnumType = "ArmyActionFailureFlags_Part2", MaskHex = "0x0", Names = [] }
                        ],
                        Results = new() { row }
                    }
                };
            }

            var nukeAns = MakeAnswer(viewEmpty, "nuclear_strike", "NuclearStrike", 701UL, 73UL);
            var nukeOut = LiveStrikePanel.ReadAsync(viewEmpty, 0, 100, "bombard:nuclear_strike:701:73:2,0", null,
                (_, _) => Task.FromResult<StrikeAnswer?>(nukeAns), CancellationToken.None).GetAwaiter().GetResult();
            Check(nukeOut.Succeeded &&
                  nukeOut.Feedback.Contains("Nuclear launch eligibility note:", StringComparison.Ordinal) &&
                  nukeOut.Feedback.Contains("targetId=\"nuclear:701:2,0\"", StringComparison.Ordinal) &&
                  nukeOut.Feedback.Contains("no visible district observed on target hex", StringComparison.Ordinal),
                $"nuclear_strike preview missing launch-eligibility note:\n{nukeOut.Feedback}");

            var viewDistrict = BuildStrikeView("Extension_Base_Military");
            var nukeDistAns = MakeAnswer(viewDistrict, "nuclear_strike", "NuclearStrike", 701UL, 73UL);
            var nukeDistOut = LiveStrikePanel.ReadAsync(viewDistrict, 0, 100, "bombard:nuclear_strike:701:73:2,0", null,
                (_, _) => Task.FromResult<StrikeAnswer?>(nukeDistAns), CancellationToken.None).GetAwaiter().GetResult();
            Check(nukeDistOut.Succeeded &&
                  nukeDistOut.Feedback.Contains("visible DistrictName=Extension_Base_Military", StringComparison.Ordinal),
                $"nuclear_strike preview missing visible DistrictName:\n{nukeDistOut.Feedback}");

            var airAns = MakeAnswer(viewEmpty, "air_strike", "AirStrike", 700UL, 71UL);
            var airOut = LiveStrikePanel.ReadAsync(viewEmpty, 0, 100, "bombard:air_strike:700:71:2,0", null,
                (_, _) => Task.FromResult<StrikeAnswer?>(airAns), CancellationToken.None).GetAwaiter().GetResult();
            Check(airOut.Succeeded && !airOut.Feedback.Contains("Nuclear launch eligibility note:", StringComparison.Ordinal),
                $"air_strike preview should not emit nuclear eligibility note:\n{airOut.Feedback}");
        });

        run("R305 2: CityQueueHandler NoMissileSpawnPointAvailable explains queued silo and lists active silo cities only when applicable", () =>
        {
            var handler = new EditableQueueToolHandler();
            var spec = TurnToolCatalog.AllSpecs["city_queue"];

            var plainView = BuildSiloQueueView(includeQueuedSilo: false, includeOtherBuiltSilo: false);
            var plainCtx = new ToolSessionContext(100, 0, new ArenaMatchConfig(), null!, null!, null!);
            var plainRes = handler.ExecuteAsync(plainCtx, new LlmToolCall { Id = "q1", Name = "city_queue" }, spec,
                new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "2768", ["item"] = "AirUnit_Era6_Common_NuclearWarheads" },
                plainView, CancellationToken.None).GetAwaiter().GetResult();
            Check(!plainRes.Succeeded && plainRes.ErrorCode == "ConstructibleLocked" &&
                  !plainRes.Feedback.Contains("Extension_Base_MissileSilo", StringComparison.Ordinal),
                $"Plain NoMissileSpawnPointAvailable should remain unchanged:\n{plainRes.Feedback}");

            var richView = BuildSiloQueueView(includeQueuedSilo: false, includeOtherBuiltSilo: true);
            var richCtx = new ToolSessionContext(100, 0, new ArenaMatchConfig(), null!, null!, null!);
            var richRes = handler.ExecuteAsync(richCtx, new LlmToolCall { Id = "q2", Name = "city_queue" }, spec,
                new Dictionary<string, string>
                {
                    ["op"] = "add",
                    ["cityId"] = "2768",
                    ["items"] = "[{\"item\":\"Extension_Base_MissileSilo\",\"x\":1,\"y\":1},{\"item\":\"AirUnit_Era6_Common_NuclearWarheads\"}]"
                },
                richView, CancellationToken.None).GetAwaiter().GetResult();
            Check(!richRes.Succeeded && richRes.ErrorCode == "ConstructibleLocked" &&
                  richRes.Feedback.Contains("does not satisfy NoMissileSpawnPointAvailable until silo construction completes", StringComparison.Ordinal) &&
                  richRes.Feedback.Contains("Sydney(cityId=9381)", StringComparison.Ordinal) &&
                  !richRes.Feedback.Contains("Melbourne(cityId=9550)", StringComparison.Ordinal) &&
                  richRes.Feedback.Contains("view_panel(tab=\"military\", targetId=\"air\")", StringComparison.Ordinal),
                $"Batch/built-silo NoMissileSpawnPointAvailable guidance mismatch:\n{richRes.Feedback}");
        });

        run("R305 3: FormatSquadronStrikeFailureEcho surfaces LiveVisible target district status and nuclear readiness selector on nuclear_strike", () =>
        {
            var emptyView = BuildStrikeView(null);
            var p = new Dictionary<string, string> { ["squadronGuid"] = "701", ["unitGuid"] = "73", ["tileIndex"] = "2" };
            string emptyEcho = SimulationOrderToolHandler.FormatSquadronStrikeFailureEcho("nuclear_strike", p, emptyView);
            Check(emptyEcho.Contains("TargetHex=LiveVisible(no district observed)", StringComparison.Ordinal) &&
                  emptyEcho.Contains("targetId=\"nuclear:701:2,0\"", StringComparison.Ordinal) &&
                  emptyEcho.Contains("CanStrikeTarget/TargetFailureFlags", StringComparison.Ordinal),
                $"nuclear_strike failure echo missing empty-hex guidance:\n{emptyEcho}");

            var distView = BuildStrikeView("Extension_Base_Science");
            string distEcho = SimulationOrderToolHandler.FormatSquadronStrikeFailureEcho("nuclear_strike", p, distView);
            Check(distEcho.Contains("TargetHex=LiveVisible(District=Extension_Base_Science)", StringComparison.Ordinal) &&
                  distEcho.Contains("targetId=\"nuclear:701:2,0\"", StringComparison.Ordinal),
                $"nuclear_strike failure echo missing visible DistrictName:\n{distEcho}");

            string airEcho = SimulationOrderToolHandler.FormatSquadronStrikeFailureEcho("air_strike",
                new Dictionary<string, string> { ["squadronGuid"] = "700", ["unitGuid"] = "71", ["tileIndex"] = "2" }, distView);
            Check(!airEcho.Contains("CanStrikeTarget/TargetFailureFlags", StringComparison.Ordinal) &&
                  !airEcho.Contains("TargetHex=", StringComparison.Ordinal),
                $"air_strike failure echo should not include nuclear readiness suffix:\n{airEcho}");
        });

        run("R305 4: FormatSquadronStrikeFailureEcho fails closed on fogged hexes and never leaks fogged DistrictName", () =>
        {
            var fogView = BuildStrikeView("Extension_Secret_Silo", targetVisibility: "ExploredFogged");
            var p = new Dictionary<string, string> { ["squadronGuid"] = "701", ["unitGuid"] = "73", ["tileIndex"] = "2" };
            string fogEcho = SimulationOrderToolHandler.FormatSquadronStrikeFailureEcho("nuclear_strike", p, fogView);
            Check(fogEcho.Contains("TargetHex=not LiveVisible", StringComparison.Ordinal) &&
                  !fogEcho.Contains("Extension_Secret_Silo", StringComparison.Ordinal) &&
                  fogEcho.Contains("targetId=\"nuclear:701:2,0\"", StringComparison.Ordinal),
                $"Fogged hex leaked DistrictName or missed fail-closed marker:\n{fogEcho}");
        });
    }
}
