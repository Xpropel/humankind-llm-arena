using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-14 Alpha verification suite:
/// 1) ActiveTradeTheftDto defaults &amp; ExtractOwnTradeThefts privacy-safe CaptureDiagnostics warnings (never fabricates ArmyGuid)
/// 2) MilitaryAndCombatExtractor.SquadronMeta strict ComputeCanFlyWholeSquadronNow (1m / locks / != "None") &amp; BuildPatrolCoveredTerritories exploration filter
/// 3) PlayerScope zero MP-EMPTY-CATCH debt (7/7 files) + live fail-closed behavior checks
/// 4) Bridge MP-EMPTY-CATCH Batch #4 (LateWarTelemetryExtractor.Diplomacy.cs, LateWarTelemetryExtractor.cs, SandboxAccess.cs) -> CaptureDiagnostics.Unavailable()
/// 5) Line caps (LateWar &lt;= 800, SandboxAccess/CombatProps/SquadronMeta &lt;= 960, PlayerScope &lt;= 980, tests &lt;= 1,000), LF, and C# 7.3 / net472 hygiene
/// </summary>
public static class MR14AirTheftAndPurityTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static string ExtractMethodSlice(string source, string marker, int maxLen = 3500)
        {
            int start = source.IndexOf(marker, StringComparison.Ordinal);
            Assert(start >= 0, $"Could not locate marker '{marker}'.");
            return source.Substring(start, Math.Min(maxLen, source.Length - start));
        }

        static bool HasSilentCatch(string rawSource)
        {
            string noComments = Regex.Replace(rawSource, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            var silent = new Regex(
                @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
                RegexOptions.Singleline);
            return silent.IsMatch(noComments);
        }

        run("MR14-Alpha-1: ActiveTradeTheftDto defaults and ExtractOwnTradeThefts emit privacy-safe diagnostics without fabricating ArmyGuid", () =>
        {
            var dto = new ActiveTradeTheftDto();
            Assert(!dto.AllocationVerified, "AllocationVerified must default to false.");
            Assert(!dto.ArmyGuid.HasValue, "ArmyGuid must default to null (never 0UL).");
            Assert(dto.StealerEmpireIndex == -1 && dto.TileIndex == -1, "Sentinel defaults must match [NativeSentinel] contract.");

            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs"));
            string slice = ExtractMethodSlice(src, "private static void ExtractOwnTradeThefts(", 4000);

            string[] required =
            {
                "ulong? armyGuid=null;",
                "world.Tiles[row.TileIndex].Army",
                "tileArmy.EmpireIndex!=me.EmpireIndex",
                "a.State==\"StealingTrade\"",
                "ArmyGuid=armyGuid",
                "CaptureDiagnostics.Unavailable(\"ExtractOwnTradeThefts.UnmatchedOwnTradeActor\")",
                "CaptureDiagnostics.Unavailable(\"ExtractOwnTradeThefts.TileArmyNull\")",
                "CaptureDiagnostics.Unavailable(\"ExtractOwnTradeThefts.TileArmyForeignOwner\")",
                "ExtractOwnTradeThefts.TileArmyZeroGuid",
                "ExtractOwnTradeThefts.TileArmyNotStealingTrade",
                "CaptureDiagnostics.Unavailable(\"ExtractOwnTradeThefts.WorldTilesUnavailable\")",
                "catch (Exception) { CaptureDiagnostics.Unavailable();"
            };
            foreach (string token in required)
                Assert(slice.Contains(token, StringComparison.Ordinal), $"ExtractOwnTradeThefts missing '{token}'.");

            foreach (Match m in Regex.Matches(slice, @"CaptureDiagnostics\.Unavailable\(([^)]*)\)"))
            {
                string arg = m.Groups[1].Value;
                Assert(!arg.Contains("TileIndex", StringComparison.Ordinal) &&
                       !arg.Contains("EmpireIndex", StringComparison.Ordinal) &&
                       !arg.Contains("candidateGuid", StringComparison.Ordinal) &&
                       !arg.Contains("armyGuid", StringComparison.Ordinal),
                    $"CaptureDiagnostics.Unavailable argument must not leak seat/tile/GUID: {arg}");
            }
            Assert(!HasSilentCatch(src), "MilitaryAndCombatExtractor.CombatProps.cs must have 0 silent catches.");
        });

        run("MR14-Alpha-2: SquadronMeta ComputeCanFlyWholeSquadronNow and BuildPatrolCoveredTerritories stay strictly fail-closed and FoW-gated", () =>
        {
            string root = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.SquadronMeta.cs"));

            string fly = ExtractMethodSlice(src, "internal static bool? ComputeCanFlyWholeSquadronNow(", 900);
            foreach (string token in new[]
                     {
                         "string.IsNullOrEmpty(ownSquadronType)",
                         "!movementRatioExact.HasValue",
                         "!isLockedByBattle.HasValue",
                         "!isLockedByAirStrike.HasValue",
                         "return null;",
                         "movementRatioExact.Value == 1m",
                         "!isLockedByBattle.Value",
                         "!isLockedByAirStrike.Value",
                         "!string.Equals(ownSquadronType, \"None\", StringComparison.Ordinal)"
                     })
                Assert(fly.Contains(token, StringComparison.Ordinal), $"ComputeCanFlyWholeSquadronNow missing '{token}'.");

            string patrol = ExtractMethodSlice(src, "internal static List<int> BuildPatrolCoveredTerritories(", 1200);
            foreach (string token in new[]
                     {
                         "if (squadronTerritoryIndex < 0",
                         "worldTerritoryCount > 0 && squadronTerritoryIndex >= worldTerritoryCount",
                         "if (isTerritoryExplored != null && !isTerritoryExplored(adj))",
                         "continue;",
                         "unique.Add(adj);",
                         "list.Sort();"
                     })
                Assert(patrol.Contains(token, StringComparison.Ordinal), $"BuildPatrolCoveredTerritories missing '{token}'.");

            Assert(src.Contains("HasAnyExploredTileInTerritory(worldSnap, gameSnap, viewerIndex, adj)", StringComparison.Ordinal) &&
                   src.Contains("gameSnap.IsPositionExploredFor(tile, viewerIndex)", StringComparison.Ordinal),
                "PopulateOwnSquadronMeta must filter adjacent patrol territories via IsPositionExploredFor.");
            Assert(!HasSilentCatch(src), "SquadronMeta.cs must have 0 silent catches.");
        });

        run("MR14-Alpha-3: PlayerScope 7 files have 0 silent catches and preserve fail-closed semantics", () =>
        {
            string root = FindRepoRoot();
            string[] playerScopeFiles =
            {
                "src/PlayerScope/BridgeGuard/BuyoutPaymentGuard.cs",
                "src/PlayerScope/BridgeGuard/EntityRename.cs",
                "src/PlayerScope/BridgeGuard/ReviewNumber.cs",
                "src/PlayerScope/BridgeGuard/SettlementCursorBinding.cs",
                "src/PlayerScope/BridgeGuard/TradeBinding.cs",
                "src/PlayerScope/BridgeGuard/ViewerArmyProjection.cs",
                "src/PlayerScope/PlayerRules/EndGameViewerProgress.cs"
            };
            foreach (string rel in playerScopeFiles)
            {
                string raw = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!HasSilentCatch(raw), $"{rel} still contains a silent/empty catch.");
            }
            string renameSrc = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "EntityRename.cs"));
            string endGameSrc = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "PlayerRules", "EndGameViewerProgress.cs"));
            string reviewSrc = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "ReviewNumber.cs"));
            Assert(!StripCommentsAndStrings(renameSrc).Contains("catch", StringComparison.Ordinal),
                "EntityRename.Digest must validate Base64 without try/catch.");
            Assert(!StripCommentsAndStrings(endGameSrc).Contains("catch", StringComparison.Ordinal),
                "EndGameViewerProgress.Reading must use decimal.TryParse without try/catch.");
            Assert(reviewSrc.Contains("Trace.TraceWarning", StringComparison.Ordinal),
                "ReviewNumber.Total must trace overflow warnings.");

            // BuyoutPaymentGuard.Settled live checks
            Assert(BuyoutPaymentGuard.Settled(100m, 40m, 60m), "Exact payment must settle.");
            Assert(!BuyoutPaymentGuard.Settled(100m, 40m, 50m), "Mismatched payment must fail closed.");
            Assert(!BuyoutPaymentGuard.Settled(null, 40m, 60m), "Null balance must fail closed.");
            Assert(!BuyoutPaymentGuard.Settled(100m, 110m, -10m), "Negative sent amount must fail closed.");
            Assert(!BuyoutPaymentGuard.Settled(decimal.MaxValue, decimal.MinValue, 1m), "Overflow must fail closed to false.");

            // EntityRename.Owned digest validation without FormatException catch
            string validDigest = EntityRename.Hash("Alpha");
            var renameView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0 },
                Settlements = new List<SettlementCompleteState>
                {
                    new SettlementCompleteState { SettlementGuid = 101UL, Status = "City" }
                }
            };
            var validChoice = new EntityRenameChoiceDto
            {
                Kind = "city", EntityGuid = 101UL, OwnerEmpireIndex = 0,
                UserNameHash = validDigest, EffectiveNameHash = validDigest
            };
            Assert(EntityRename.Owned(renameView, validChoice), "Canonical SHA-256 base64 digest must pass.");
            foreach (string bad in new[] { "too-short", new string('A', 43) + "!", new string('A', 42) + "==", new string('A', 42) + "B=", " " + validDigest.Substring(1) })
            {
                var badChoice = new EntityRenameChoiceDto
                {
                    Kind = "city", EntityGuid = 101UL, OwnerEmpireIndex = 0,
                    UserNameHash = bad, EffectiveNameHash = validDigest
                };
                Assert(!EntityRename.Owned(renameView, badChoice), $"Invalid digest '{bad}' must fail closed.");
            }

            // TradeBinding.SumUniquePartnerLinkUpkeep deduplication + overflow fail-closed
            var routes = new List<TradeRouteDetailDto>
            {
                new TradeRouteDetailDto { OriginEmpireIndex = 1, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = 12.5m },
                new TradeRouteDetailDto { OriginEmpireIndex = 1, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = 12.5m },
                new TradeRouteDetailDto { OriginEmpireIndex = 2, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = 7.5m },
                new TradeRouteDetailDto { OriginEmpireIndex = 0, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = 99m },
                new TradeRouteDetailDto { OriginEmpireIndex = 3, DestinationEmpireIndex = 1, PartnerLinkUpkeepExact = 99m }
            };
            Assert(TradeBinding.SumUniquePartnerLinkUpkeep(routes, 0) == 20.0m, "Partner upkeep must deduplicate by OriginEmpireIndex.");
            Assert(TradeBinding.SumUniquePartnerLinkUpkeep(new[]
            {
                new TradeRouteDetailDto { OriginEmpireIndex = 1, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = -1m }
            }, 0) == null, "Negative upkeep must fail closed to null.");
            Assert(TradeBinding.SumUniquePartnerLinkUpkeep(new[]
            {
                new TradeRouteDetailDto { OriginEmpireIndex = 1, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = decimal.MaxValue },
                new TradeRouteDetailDto { OriginEmpireIndex = 2, DestinationEmpireIndex = 0, PartnerLinkUpkeepExact = decimal.MaxValue }
            }, 0) == null, "Upkeep overflow must fail closed to null.");

            // EndGameViewerProgress.Counter Reading() decimal.TryParse overflow + NaN + exact precedence
            var fameRule = new EndGameConditionDto { TypeName = "ValueThreshold", ThresholdType = "Fame", IsEnabled = true };
            var egOverflow = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, OwnFame = float.MaxValue,
                    EndGame = new EndGameStatusDto { Conditions = new List<EndGameConditionDto> { fameRule } }
                }
            };
            Assert(EndGameViewerProgress.Counter(egOverflow, fameRule) == "", "Overflow float fame must fail closed.");
            egOverflow.Meta.OwnFame = float.NaN;
            Assert(EndGameViewerProgress.Counter(egOverflow, fameRule) == "", "NaN float fame must fail closed.");
            egOverflow.Meta.OwnFame = 123.5f;
            Assert(EndGameViewerProgress.Counter(egOverflow, fameRule) == "OwnFame=123.5", "Finite legacy float fame must format cleanly.");
            egOverflow.Meta.OwnFameExact = 456.25m;
            Assert(EndGameViewerProgress.Counter(egOverflow, fameRule) == "OwnFame=456.25", "Exact decimal fame must take precedence.");

            // SettlementCursorBinding.Read malformed parameter fails closed
            var badCursor = new Dictionary<string, string>
            {
                [SettlementCursorBinding.Evidence] = "ExploredFogged",
                ["armyGuid"] = "not-a-guid",
                ["tileIndex"] = "1",
                ["maxTurns"] = "1",
                ["convertIntoCity"] = "false",
                ["fromFrame"] = "1",
                ["expectedOrigin"] = "0",
                ["observedRoster"] = "10"
            };
            Assert(SettlementCursorBinding.Read(badCursor, 0, "g", "l", 1) == null, "Malformed armyGuid must fail closed to null.");

            // ViewerArmyProjection.ReadMarkerDistances keeps verified join verdict when nativeDistance throws
            var rein = new BattleReinforcementDto
            {
                ArmyGuid = 50UL, EmpireIndex = 0, TileIndex = 0, OwnCandidate = true,
                IsVisibleToViewer = true, CanJoin = true, DistanceToBattle = 3
            };
            var battleView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, WorldWidth = 4, WorldHeight = 4 },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible" },
                        new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState { ArmyGuid = 50UL, OwnerEmpireIndex = 0, TileIndex = 0, Column = 0, Row = 0 }
                    },
                    ActiveBattles = new List<BattleCompleteState>
                    {
                        new BattleCompleteState
                        {
                            BattleGuid = 99UL, BattleTileIndex = 1, BattleColumn = 1, BattleRow = 0,
                            BattleState = "Running", IsFinished = false,
                            ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, OwnContenderVerified = true, BattleState = "Running" },
                            Reinforcements = new List<BattleReinforcementDto> { rein }
                        }
                    }
                }
            };
            ViewerArmyProjection.ReadMarkerDistances(battleView, (_, _) => throw new InvalidOperationException("sim unavailable"));
            Assert(rein.DistanceToBattle == null && rein.CanJoin == true,
                "Throwing nativeDistance must reset DistanceToBattle to null while preserving CanJoin.");
        });

        run("MR14-Alpha-4: Bridge MP-EMPTY-CATCH Batch #4 clears all 42 catch sites across 3 files via CaptureDiagnostics.Unavailable()", () =>
        {
            string root = FindRepoRoot();
            var expected = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs"] = 16,
                ["src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs"] = 9,
                ["src/HumankindLLMBridge/SandboxAccess.cs"] = 17
            };
            foreach (var kv in expected)
            {
                string raw = File.ReadAllText(Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar)));
                int cdCount = Regex.Matches(raw, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= kv.Value, $"{kv.Key} expected >= {kv.Value} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!HasSilentCatch(raw), $"{kv.Key} still contains a silent/empty catch block.");
            }
        });

        run("MR14-Alpha-5: All MR-14 files obey line caps, LF endings, and C# 7.3 / net472 hygiene", () =>
        {
            string root = FindRepoRoot();
            var lineCaps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs"] = 960,
                ["src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.SquadronMeta.cs"] = 960,
                ["src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs"] = 800,
                ["src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs"] = 800,
                ["src/HumankindLLMBridge/SandboxAccess.cs"] = 960,
                ["src/PlayerScope/BridgeGuard/BuyoutPaymentGuard.cs"] = 980,
                ["src/PlayerScope/BridgeGuard/EntityRename.cs"] = 980,
                ["src/PlayerScope/BridgeGuard/ReviewNumber.cs"] = 980,
                ["src/PlayerScope/BridgeGuard/SettlementCursorBinding.cs"] = 980,
                ["src/PlayerScope/BridgeGuard/TradeBinding.cs"] = 980,
                ["src/PlayerScope/BridgeGuard/ViewerArmyProjection.cs"] = 980,
                ["src/PlayerScope/PlayerRules/EndGameViewerProgress.cs"] = 980,
                ["src/HumankindArena.Orchestrator/Tests/MR14AirTheftAndPurityTests.cs"] = 1000
            };
            foreach (var kv in lineCaps)
            {
                string full = Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{kv.Key} must preserve LF line endings.");
                int lines = raw.Split('\n').Length;
                Assert(lines <= kv.Value, $"{kv.Key} exceeds line cap {kv.Value} (got {lines}).");
                if (kv.Key.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal) ||
                    kv.Key.StartsWith("src/PlayerScope/", StringComparison.Ordinal))
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("double.IsFinite", StringComparison.Ordinal),
                        $"{kv.Key} must not use .NET Core-only IsFinite.");
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                        $"{kv.Key} must not use C# 9 'is not' syntax.");
                }
            }
        });
    }
}
