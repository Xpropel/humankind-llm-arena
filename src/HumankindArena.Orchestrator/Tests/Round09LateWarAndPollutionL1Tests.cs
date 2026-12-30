using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round09LateWarAndPollutionL1Tests
{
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

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildPollutionAndWarView(int viewer = 1)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "round09-latewar-pollution-l1",
                LoadId = "load-r09",
                SandboxFrame = 812,
                Turn = 195,
                WorldWidth = 10,
                WorldHeight = 10,
                WorldWrap = false,
                EmpireIndex = viewer,
                EmpireGuid = 4096UL,
                EmpireName = "Germans",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsControlledByHuman = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "French", IsSelf = false, IsAlive = true, EraIndex = 5, Fame = 4200f, FameExact = 4200m, Rank = 0 },
                    new() { EmpireIndex = viewer, EmpireName = "Germans", IsSelf = true, IsAlive = true, EraIndex = 5, Fame = 3900f, FameExact = 3900m, Rank = 1 }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 0,
                        OtherEmpireName = "French",
                        OtherIsAlive = true,
                        IsFullyKnown = true
                    }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                FixedPointScale = 1000,
                MoneyStockRaw = 500000,
                MoneyStockExact = 500m,
                MoneyStock = 500f,
                InfluenceStockRaw = 250000,
                InfluenceStockExact = 250m,
                InfluenceStock = 250f,
                Stability = 80f,
                CityCap = 6,
                CityCountingTowardCap = 4,
                PollutionEnabled = true,
                EmpirePollutionStock = 0f,
                EmpirePollutionStockExact = 0m,
                EmpirePollutionNet = 0f,
                EmpirePollutionNetExact = 0m,
                GlobalPollutionStock = 140f,
                GlobalPollutionStockExact = 140m,
                GlobalPollutionNet = 12f,
                GlobalPollutionNetExact = 12m,
                GlobalLowPollutionThreshold = 2000f,
                GlobalLowPollutionThresholdExact = 2000m,
                GlobalEndGamePollutionThreshold = 10000f,
                GlobalEndGamePollutionThresholdExact = 10000m,
                TopPolluterEmpireIndex = 0,
                GlobalPollutionParticipants = new List<GlobalPollutionParticipantDto>
                {
                    new() { EmpireIndex = 0, PollutionStock = 95f, PollutionNet = 8f, IsTopPolluter = true },
                    new() { EmpireIndex = viewer, PollutionStock = 0f, PollutionNet = 0f, IsTopPolluter = false }
                },
                Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Strategic06",
                        MapResourceName = "Resource06",
                        LocalizedName = "Oil",
                        IsStrategic = true,
                        HasAppeared = true,
                        IsDiscovered = true,
                        IsExtractionUnlocked = true,
                        HaveGodAccess = false,
                        TotalAccessCount = 3f,
                        TotalAccessCountExact = 3m
                    }
                }
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 1,
                        Claimed = true,
                        OwnerEmpireIndex = viewer,
                        SettlementGuid = 501UL,
                        SettlementCenterTileIndex = 12,
                        AdminCenterTileIndex = 12
                    },
                    new()
                    {
                        TerritoryIndex = 2,
                        Claimed = true,
                        OwnerEmpireIndex = 0,
                        SettlementGuid = 601UL,
                        SettlementCenterTileIndex = 25,
                        AdminCenterTileIndex = 25
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 12, Column = 2, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible", VisibleDistrictGuid = 5011UL, DistrictName = "Extension_Base_CityCenter" },
                    new() { TileIndex = 25, Column = 5, Row = 2, TerritoryIndex = 2, VisibilityState = "LiveVisible", VisibleDistrictGuid = 6011UL, DistrictName = "Extension_Base_Garrison" }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 501UL,
                    Name = "Berlin",
                    Status = "City",
                    MainTerritoryIndex = 1,
                    TileIndex = 12,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = 5011UL, TileIndex = 12, DefinitionName = "Extension_Base_CityCenter" }
                    }
                }
            },
            LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = viewer,
                Turn = 195,
                SandboxFrame = 812,
                OwnAirInfrastructure = new OwnAirInfrastructureDto
                {
                    AirFieldsInProgressCount = 1,
                    AirFieldsInProgressTileIndices = new List<int> { 12 },
                    UseAirportResourceAccess = new List<ResourceAccessDetailDto>
                    {
                        new()
                        {
                            Resource = "Resource06",
                            ResourceDefinitionName = "Strategic06",
                            MinimalLevelAccessExact = 2m,
                            OptimalLevelAccessExact = 2m
                        }
                    }
                },
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new()
                    {
                        SettlementGuid = 501UL,
                        DistrictGuid = 5011UL,
                        TileIndex = 12,
                        IsOwnedByViewer = true,
                        FortificationBonusExact = 10m,
                        FortificationHealthRatioExact = 1m,
                        AntiAirCombatStrengthExact = 40m
                    },
                    new()
                    {
                        SettlementGuid = 601UL,
                        DistrictGuid = 6011UL,
                        TileIndex = 25,
                        IsOwnedByViewer = false,
                        FortificationBonusDisplay = "6",
                        FortificationBonusDisplaySource = "FixedPointExtension.Format"
                    }
                }
            }
        };
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round09B-1: LateWarL1Pools binds all IL-verified synchronous World pools, AirportUseOilPrerequisite, and MajorEmpires/WorldAtmosphere pollution with zero UI snapshots", () =>
        {
            string root = FindRepoRoot();
            string poolsRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarL1Pools.cs"));
            string poolsCode = StripCSharpComments(poolsRaw);

            Assert(!poolsCode.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !poolsCode.Contains("PresentationData", StringComparison.Ordinal) &&
                   !poolsCode.Contains("PollutionSnapshot", StringComparison.Ordinal),
                "LateWarL1Pools.cs must be pure synchronous L1/AI with zero UI snapshot reads.");

            foreach (string token in new[]
                     {
                         "Field(SandboxType, \"World\")",
                         "Field(SandboxType, \"MajorEmpires\")",
                         "Field(SandboxType, \"NumberOfMajorEmpires\")",
                         "Field(SandboxType, \"PollutionManager\")",
                         "Field(WorldSimType, \"DistrictInfo\")",
                         "Field(WorldSimType, \"DistrictInfoMap\")",
                         "Field(WorldSimType, \"SquadronInfo\")",
                         "Field(WorldSimType, \"ArmyInfo\")",
                         "Field(WorldSimType, \"ArmyPathNodes\")",
                         "Field(EmpireSimType, \"AirportUseOilPrerequisite\")",
                         "Field(EmpireSimType, \"PollutionStock\")",
                         "Field(EmpireSimType, \"PollutionNet\")",
                         "Field(MajorEmpireSimType, \"PonctualPollution\")",
                         "Field(DeptResourcesType, \"ResourceDefinitionByResourceType\")",
                         "ResourceType.Resource06",
                         "Field(PollutionMgrType, \"WorldAtmosphere\")",
                         "Field(WorldAtmosphereType, \"TopPolluter\")",
                         "DiplomaticViewerRules.KnowsMajor(meta, empIdx)",
                         "DiplomaticViewerRules.KnownMajorOrUnknown(meta, rawTop)",
                         "DiplomaticViewerRules.KnowsMajor(meta, emp.EmpireIndex)"
                     })
            {
                Assert(poolsCode.Contains(token, StringComparison.Ordinal),
                    $"LateWarL1Pools.cs missing required IL-verified L1 binding or guard `{token}`.");
            }
        });

        Run("Round09B-2: LateWarTelemetryExtractor & ForeignDistrict read L1 World pools & AirportUseOilPrerequisite primary with guarded UI fallback and strict FoW/redaction", () =>
        {
            string root = FindRepoRoot();
            string mainCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs")));
            string foreignCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.ForeignDistrict.cs")));

            foreach (string token in new[]
                     {
                         "LateWarL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap)",
                         "LateWarL1Pools.TryGetDistrictInfoPool(out var l1DistPool, out int l1DistCap)",
                         "LateWarL1Pools.TryGetDistrictInfoMapAndPool(out int[] l1DistMap, out var l1DistPool, out int l1DistCap)",
                         "LateWarL1Pools.TryReadUseAirportResourceAccess(simMe, viewerIndex, out ResourceAccessInfo[] airportAccess)",
                         "LateWarL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap)",
                         "LateWarL1Pools.TryGetArmyPathNodesPool(out var l1PathPool, out int l1PathCap)",
                         "!hasL1Sq && uiGameData != null ? uiGameData.SquadronInfo",
                         "!hasL1Dist && uiGameData != null ? uiGameData.DistrictInfo",
                         "!hasL1Army && uiGameData != null ? uiGameData.ArmyInfo",
                         "!hasL1Path && uiGameData != null ? uiGameData.ArmyPathNode",
                         "if (!hasL1Airport)"
                     })
            {
                Assert(mainCode.Contains(token, StringComparison.Ordinal),
                    $"LateWarTelemetryExtractor.cs missing synchronous L1 primary or guarded fallback `{token}`.");
            }

            Assert(foreignCode.Contains("if(hasL1Dist)", StringComparison.Ordinal) &&
                   foreignCode.Contains("l1DistMap[tile]!=slot", StringComparison.Ordinal) &&
                   foreignCode.Contains("bound.PoolAllocationIndex!=slot", StringComparison.Ordinal) &&
                   foreignCode.Contains("bound.SimulationEntityGUID!=di.SimulationEntityGUID", StringComparison.Ordinal) &&
                   foreignCode.Contains("else if(frame?.DistrictInfoIndexMap==null", StringComparison.Ordinal) &&
                   foreignCode.Contains("!scope.ForeignDefinition(tile,di.SimulationEntityGUID,di.EmpireIndex,di.DistrictDefinitionName.ToString())", StringComparison.Ordinal) &&
                   foreignCode.Contains("LateMapVisibility.PublicDistrictCard(row)", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.ForeignDistrict.cs must verify L1 DistrictInfoMap/DistrictInfo primary with guarded UI fallback and strict ForeignDefinition + PublicDistrictCard guards.");

            // Runtime FoW & Airport requirement verification
            var view = BuildPollutionAndWarView(1);
            Assert(LateMapVisibility.Scoped(view), "Valid own + live-visible foreign district card must pass LateMapVisibility.Scoped.");
            Assert(UnitResourceScope.MatchesAirportValue(view, view.LateWarTelemetry, 2m),
                "L1 Resource06 / Strategic06 airport requirement must match UnitResourceScope.");

            // Real 0 airport oil requirement remains distinct from null.
            view.LateWarTelemetry.OwnAirInfrastructure.UseAirportResourceAccess[0].MinimalLevelAccessExact = 0m;
            view.LateWarTelemetry.OwnAirInfrastructure.UseAirportResourceAccess[0].OptimalLevelAccessExact = 0m;
            Assert(UnitResourceScope.MatchesAirportValue(view, view.LateWarTelemetry, 0m),
                "Real 0m airport prerequisite must stay valid and distinct from null.");

            // Fogged foreign district must fail LateMapVisibility.Scoped.
            view.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged";
            Assert(!LateMapVisibility.Scoped(view), "Fogged foreign district must be rejected by LateMapVisibility.Scoped.");

            // Private field injected onto live foreign district must also be rejected.
            view.Map.ExploredHexTiles[1].VisibilityState = "LiveVisible";
            view.LateWarTelemetry.DistrictCombatDetails[1].AntiAirCombatStrengthExact = 15m;
            Assert(!LateMapVisibility.Scoped(view), "Foreign district with private AntiAirCombatStrengthExact must be rejected.");
        });

        Run("Round09B-3: MetaEraEconomyExtractor GlobalPollutionParticipants uses L1 primary + AI secondary + guarded UI fallback with strict KnowsMajor isolation", () =>
        {
            string root = FindRepoRoot();
            string metaCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));

            Assert(metaCode.Contains("if (LateWarL1Pools.TryReadGlobalPollutionParticipants(view.Meta, e.TopPolluterEmpireIndex, out var l1PollParticipants))", StringComparison.Ordinal) &&
                   metaCode.Contains("else if (LateWarL1Pools.TryReadAiPollutionParticipants(view.Meta, AISnapshots.Game?.MajorEmpires, e.TopPolluterEmpireIndex, out var aiPollParticipants))", StringComparison.Ordinal) &&
                   metaCode.Contains("UISnapshots.PollutionSnapshot?.PresentationData", StringComparison.Ordinal) &&
                   metaCode.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, part.EmpireIndex)", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must read GlobalPollutionParticipants from L1 primary, AI secondary, and guarded PollutionSnapshot fallback only.");

            // Runtime KnowsMajor isolation check: viewer=1 knows self (1) and E0, does NOT know E2 or E3.
            var view = BuildPollutionAndWarView(1);
            Assert(DiplomaticViewerRules.KnowsMajor(view.Meta, 1) &&
                   DiplomaticViewerRules.KnowsMajor(view.Meta, 0) &&
                   !DiplomaticViewerRules.KnowsMajor(view.Meta, 2) &&
                   !DiplomaticViewerRules.KnowsMajor(view.Meta, 3) &&
                   DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, 0) == 0 &&
                   DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, 2) == -1 &&
                   DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, 3) == -1,
                "DiplomaticViewerRules must admit only self and met majors while redacting unmet TopPolluter indices to -1.");

            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("Global Polluters", StringComparison.Ordinal) &&
                   econPanel.Contains("E0 (French): `95` (`+8.0/t`) [TopPolluter]", StringComparison.Ordinal) &&
                   econPanel.Contains("E1 (You): `0` (`0.0/t`)", StringComparison.Ordinal) &&
                   !econPanel.Contains("E2 ", StringComparison.Ordinal) &&
                   !econPanel.Contains("E3 ", StringComparison.Ordinal),
                $"Economy panel must render known GlobalPollutionParticipants (preserving real 0 stock/net and TopPolluter badge) without leaking unmet empires.\n{econPanel}");

            // Unmet top polluter redacted to -1 must render Unknown rather than leaking an empire index.
            view.Economy.TopPolluterEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, 3);
            view.Economy.GlobalPollutionParticipants[0].IsTopPolluter = false;
            string redactedPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(redactedPanel.Contains("TopPolluter=`Unknown`", StringComparison.Ordinal) &&
                   !redactedPanel.Contains("[TopPolluter]", StringComparison.Ordinal),
                $"Redacted unmet TopPolluter must render Unknown without marking any known empire.\n{redactedPanel}");
        });

        Run("Round09B-4: C# 7.3 / net472 hygiene and zero forbidden symbols across all Round 9 Track B Bridge files", () =>
        {
            string root = FindRepoRoot();
            string forbiddenLocal = "Local" + "Empire";
            string[] forbiddenTokens =
            {
                "EffectMapper",
                "DefinitionInspector",
                "inspect_definition",
                "CuriositySnapshot",
                "DistrictCursorSnapshot",
                "ArmyCursorSnapshot",
                "SettlementCursorSnapshot",
                "CivilizationSnapshot",
                "DiplomaticSnapshot",
                "AllSettlementsWindowSnapshot",
                "OtherAmbassy"
            };
            string[] bridgeFiles =
            {
                "src/HumankindLLMBridge/Extractors/LateWarL1Pools.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.ForeignDistrict.cs",
                "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs"
            };

            var fileScopedNs = new Regex(@"^\s*namespace\s+[^\r\n;{]+;", RegexOptions.Multiline | RegexOptions.Compiled);
            var targetTypedNew = new Regex(@"(?<![A-Za-z0-9_\.])new\s*\(\s*\)", RegexOptions.Compiled);

            foreach (string rel in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 9 Track B Bridge file: {rel}");
                string raw = File.ReadAllText(full);
                string code = StripCSharpComments(raw);

                Assert(!raw.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase),
                    $"{rel} must never reference forbidden desktop-seat cursor token anywhere.");
                foreach (string bad in forbiddenTokens)
                {
                    Assert(!code.Contains(bad, StringComparison.Ordinal),
                        $"{rel} must never reference `{bad}`.");
                }

                // Strict C# 7.3 / net472 syntax checks
                Assert(!fileScopedNs.IsMatch(code) &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !code.Contains("??=", StringComparison.Ordinal) &&
                       !targetTypedNew.IsMatch(code),
                    $"{rel} contains C# 8+ syntax incompatible with net472 / C# 7.3.");
            }
        });

        Run("Round09B-5: Strict line-count ceilings and preserved legacy invariants across LateWar and MetaEra files", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines)[] caps =
            {
                ("src/HumankindLLMBridge/Extractors/LateWarL1Pools.cs", 970),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.ForeignDistrict.cs", 970),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs", 800),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/Round09LateWarAndPollutionL1Tests.cs", 970)
            };

            foreach (var (relPath, maxLines) in caps)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Owned file missing: {relPath}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines && lines <= 970,
                    $"{relPath} has {lines} lines (limit <= {maxLines}).");
            }

            // Confirm key legacy invariants on LateWarTelemetryExtractor.cs remain intact.
            string warRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.cs"));
            string warCode = StripCSharpComments(warRaw);
            Assert(warCode.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   warCode.Contains("BuildLiveEntityMaps()", StringComparison.Ordinal) &&
                   warCode.Contains("ReadForeignCollectionInvisible(col, simMe)", StringComparison.Ordinal) &&
                   warCode.Contains("fortHealthExact.Value > 0m && fortHealthExact.Value < 1m", StringComparison.Ordinal) &&
                   warCode.Contains("di.DistrictType == DistrictTypes.Extension", StringComparison.Ordinal) &&
                   !warRaw.Contains("Field(DistrictSimType, \"HealthRegen\")", StringComparison.Ordinal) &&
                   !warRaw.Contains("FortificationHealthRegenExact =", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs broke an existing legacy source-invariant contract.");
        });
    }
}
