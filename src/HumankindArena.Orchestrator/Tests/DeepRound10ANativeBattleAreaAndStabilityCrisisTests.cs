using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound10ANativeBattleAreaAndStabilityCrisisTests
{
    private static readonly string RepoRoot = FindRepoRoot();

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
        throw new InvalidOperationException("Could not locate HumankindLLMArena.sln from test runner directory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string ReadSource(string relPath) =>
        File.ReadAllText(Path.Combine(RepoRoot, relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int LineCount(string relPath) =>
        File.ReadAllLines(Path.Combine(RepoRoot, relPath.Replace('/', Path.DirectorySeparatorChar))).Length;

    private static EmpireCompleteHumanView BuildBattleView(int seat = 1, int turn = 42, int frame = 900) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            EmpireGuid = 77UL,
            NumberOfMajorEmpires = 4,
            WorldWidth = 10,
            WorldHeight = 10,
            WorldWrap = true,
            GameId = "g-r10a",
            LoadId = "l-r10a",
            Turn = turn,
            SandboxFrame = frame,
            IsAlive = true
        },
        Map = new()
        {
            HexTilesIncluded = true,
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", Elevation = 1 },
                new() { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", Elevation = 2 }
            }
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 33UL, OwnerEmpireIndex = seat, TileIndex = 0, Column = 0, Row = 0 }
            },
            VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 500UL, OwnerEmpireIndex = 2, TileIndex = 1, Column = 1, Row = 0 }
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 3 }
        }
    };

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR10A-1: BattlePreviewDto native battle-area fields default strictly to null and format full, partial-exploration, and 0-vs-null summaries cleanly", () =>
        {
            var fresh = new BattlePreviewDto();
            Assert(fresh.BattleAreaTileCount == null &&
                   fresh.BattleAreaExploredTileCount == null &&
                   fresh.AttackerDeploymentTileCount == null &&
                   fresh.DefenderDeploymentTileCount == null &&
                   fresh.BattleAreaTerrainSummary == null,
                "All 5 native battle-area properties on BattlePreviewDto must default strictly to null.");
            Assert(InspectionAndMetaToolHandler.FormatBattleAreaSummaryLine(fresh).Length == 0,
                "FormatBattleAreaSummaryLine must return empty string when all battle-area fields are null.");

            var view = BuildBattleView();
            var army = view.Military.OwnArmies[0];
            var req = new BattlePreviewRequestDto
            {
                ArmyGuid = 33UL,
                TargetArmyGuid = 500UL,
                ExpectedGameId = view.Meta.GameId,
                ExpectedLoadId = view.Meta.LoadId,
                ExpectedTurn = view.Meta.Turn
            };
            var preview = new BattlePreviewDto
            {
                ViewerEmpireIndex = 1,
                AttackerEmpireIndex = 1,
                AttackerArmyGuid = 33UL,
                AttackerTileIndex = 0,
                AttackerPositionTileIndex = 0,
                DefenderEmpireIndex = 2,
                DefenderGuid = 500UL,
                DefenderKind = "Army",
                BattleTileIndex = 1,
                BattleColumn = 1,
                BattleRow = 0,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                ResultFrame = view.Meta.SandboxFrame,
                Succeeded = true,
                IsValid = true,
                EngineValid = true,
                IsFinished = false,
                RequestStatus = "Completed",
                Attacker = new BattleGroupPreviewDto { Role = "Attacker", EmpireIndex = 1 },
                Defender = new BattleGroupPreviewDto { Role = "Defender", EmpireIndex = 2 }
            };

            // (a) No battle-area summary when all 5 fields are null
            string withoutArea = InspectionAndMetaToolHandler.FormatBattlePreviewResult(view, army, preview, 33UL);
            Assert(!withoutArea.Contains("- Battle Arena:", StringComparison.Ordinal),
                $"Preview without battle-area readings must omit Battle Arena line:\n{withoutArea}");

            // (b) Full exploration (28/28 explored) passes PlayerViewBoundary.VisibleBattlePreview and renders cleanly
            preview.BattleAreaTileCount = 28;
            preview.BattleAreaExploredTileCount = 28;
            preview.AttackerDeploymentTileCount = 6;
            preview.DefenderDeploymentTileCount = 6;
            preview.BattleAreaTerrainSummary = "Prairie x14, Forest x8, RockyField x6 | Elev 1..3 | River x2";

            Assert(PlayerViewBoundary.VisibleBattlePreview(view, req, preview),
                "Valid battle preview with native battle-area fields must pass PlayerViewBoundary.VisibleBattlePreview.");
            string fullText = InspectionAndMetaToolHandler.FormatBattlePreviewResult(view, army, preview, 33UL);
            Assert(fullText.Contains(
                       "- Battle Arena: 28 hexes (28 explored; Attacker deploy=6, Defender deploy=6) | Terrain: Prairie x14, Forest x8, RockyField x6 | Elev 1..3 | River x2",
                       StringComparison.Ordinal),
                $"Full-exploration Battle Arena line mismatch:\n{fullText}");

            // (c) Partial exploration (20/28 explored) explicitly discloses omitted unexplored tiles
            preview.BattleAreaExploredTileCount = 20;
            preview.DefenderDeploymentTileCount = 4;
            preview.BattleAreaTerrainSummary = "Prairie x12, Forest x8 | Elev 1..2";
            string partialLine = InspectionAndMetaToolHandler.FormatBattleAreaSummaryLine(preview);
            Assert(partialLine == "- Battle Arena: 28 hexes (20 explored, 8 unexplored omitted; Attacker deploy=6, Defender deploy=4) | Terrain: Prairie x12, Forest x8 | Elev 1..2",
                $"Partial-exploration Battle Arena line mismatch: {partialLine}");

            // (d) Native 0 vs null distinction (never coerce null -> 0 or erase genuine 0)
            preview.BattleAreaExploredTileCount = 0;
            preview.AttackerDeploymentTileCount = 0;
            preview.DefenderDeploymentTileCount = null;
            preview.BattleAreaTerrainSummary = null;
            string zeroNullLine = InspectionAndMetaToolHandler.FormatBattleAreaSummaryLine(preview);
            Assert(zeroNullLine == "- Battle Arena: 28 hexes (0 explored, 28 unexplored omitted; Attacker deploy=0, Defender deploy=unknown)",
                $"Native-0 vs null Battle Arena line mismatch: {zeroNullLine}");
        });

        runTest("DeepR10A-2: BattlePreviewOrders.BattleArea.cs enforces seat-safe RequestBattleArea pre-allocation, FoW gating, and zero forbidden symbols", () =>
        {
            string areaSrc = ReadSource("src/HumankindLLMBridge/Orders/BattlePreviewOrders.BattleArea.cs");
            string mainSrc = ReadSource("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");

            Assert(areaSrc.Contains("new RequestBattleArea()", StringComparison.Ordinal) &&
                   areaSrc.Contains("areaReq.Reset()", StringComparison.Ordinal) &&
                   areaSrc.Contains("areaReq.Positions = new List<WorldPosition>()", StringComparison.Ordinal) &&
                   areaSrc.Contains("areaReq.DeploymentPerGroup", StringComparison.Ordinal) &&
                   areaSrc.Contains("PlayerRequest.Read(areaReq,", StringComparison.Ordinal) &&
                   areaSrc.Contains("originTileIndex != attackerTileIndex || attackerIsAdjacent != true", StringComparison.Ordinal) &&
                   areaSrc.Contains("IsExploredForViewer(gameSnap, tileIdx, viewerEmpireIndex)", StringComparison.Ordinal) &&
                   areaSrc.Contains("worldSnap.TerrainTypeDefinitions", StringComparison.Ordinal) &&
                   areaSrc.Contains("NativeTerrainTypePrefix", StringComparison.Ordinal),
                "BattlePreviewOrders.BattleArea.cs must pre-allocate RequestBattleArea, dispatch via PlayerRequest.Read, guard adjacency/standing origin, and strictly gate terrain & deployment counts by IsExploredForViewer.");

            int exploredCheckIdx = areaSrc.IndexOf("if (!IsExploredForViewer(gameSnap, tileIdx, viewerEmpireIndex))", StringComparison.Ordinal);
            int tileInfoReadIdx = areaSrc.IndexOf("TileInfo ti = tileInfos[tileIdx];", StringComparison.Ordinal);
            Assert(exploredCheckIdx > 0 && tileInfoReadIdx > exploredCheckIdx,
                "TileInfo terrain/elevation reads must occur strictly AFTER IsExploredForViewer gating.");

            Assert(mainSrc.Contains("TryReadNativeBattleArea(", StringComparison.Ordinal) &&
                   mainSrc.Contains("PopulateNativeBattleAreaSummary(", StringComparison.Ordinal),
                "BattlePreviewOrders.cs must wire TryReadNativeBattleArea and PopulateNativeBattleAreaSummary.");

            foreach (string forbidden in new[] { "LocalEmpire", "EffectMapper", "PostAndWaitOrder", "MaxBattleAreaTiles" })
            {
                Assert(!areaSrc.Contains(forbidden, StringComparison.Ordinal),
                    $"BattlePreviewOrders.BattleArea.cs must NOT contain forbidden symbol `{forbidden}`.");
            }
        });

        runTest("DeepR10A-3: Exact UI display-title auto-resolution (prop:Stability -> PublicOrderTarget) passes SafeResponse, renders header note, and blocks tampered mismatches", () =>
        {
            const int seat = 1, turn = 42, frame = 900;
            const ulong ownCity = 818UL;
            var view = BuildBattleView(seat, turn, frame);

            // (a) Exact UI title "Stability" auto-resolved to canonical "PublicOrderTarget"
            var resolvedOutcome = LiveEmpirePreviewPanel.ReadAsync(
                view, seat, turn, "cities", "818:prop:Stability", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    SandboxFrame = frame,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = ownCity,
                        PropertyName = "PublicOrderTarget",
                        LocalizedPropertyName = "Stability",
                        CurrentValueExact = 88m,
                        IsEditableStockProperty = false,
                        Lines = new List<NativeBreakdownLineDto>
                        {
                            new() { GainExact = 100m, BaseValue = "Standard", Line = "+100 Stability base" },
                            new() { GainExact = -12m, BaseValue = "None", Line = "-12 Stability from Districts" }
                        }
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(resolvedOutcome.Succeeded &&
                   resolvedOutcome.Feedback.Contains("## Property Breakdown: `PublicOrderTarget` (resolved from UI title 'Stability') on Assur (`cityId=818`)", StringComparison.Ordinal) &&
                   resolvedOutcome.Feedback.Contains("LocalizedName=`Stability` | CurrentValue = `88`", StringComparison.Ordinal),
                $"Auto-resolved exact UI title breakdown mismatch:\n{resolvedOutcome.Feedback}");

            // (b) Case-insensitive UI title "stability" also resolves cleanly and echoes requested input
            var lowerOutcome = LiveEmpirePreviewPanel.ReadAsync(
                view, seat, turn, "cities", "818:prop:stability", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    SandboxFrame = frame,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = ownCity,
                        PropertyName = "PublicOrderTarget",
                        LocalizedPropertyName = "Stability",
                        CurrentValueExact = 88m,
                        Lines = new List<NativeBreakdownLineDto>()
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(lowerOutcome.Succeeded &&
                   lowerOutcome.Feedback.Contains("`PublicOrderTarget` (resolved from UI title 'stability')", StringComparison.Ordinal),
                $"Case-insensitive exact UI title resolution mismatch:\n{lowerOutcome.Feedback}");

            // (c) Direct canonical property match does NOT emit "(resolved from UI title ...)"
            var directOutcome = LiveEmpirePreviewPanel.ReadAsync(
                view, seat, turn, "cities", "818:prop:Fortification", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    SandboxFrame = frame,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = ownCity,
                        PropertyName = "Fortification",
                        LocalizedPropertyName = "Fortification",
                        CurrentValueExact = 95m,
                        Lines = new List<NativeBreakdownLineDto>()
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(directOutcome.Succeeded &&
                   directOutcome.Feedback.Contains("## Property Breakdown: `Fortification` on Assur (`cityId=818`)", StringComparison.Ordinal) &&
                   !directOutcome.Feedback.Contains("resolved from UI title", StringComparison.Ordinal),
                $"Direct canonical property must not emit UI title resolution note:\n{directOutcome.Feedback}");

            // (d) Tampered / mismatched responses must FAIL EmpirePreviewChecks.SafeResponse
            var reqStab = new NativeEmpireQueryRequest
            {
                Viewer = seat,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = turn,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                EntityGuid = ownCity,
                PropertyName = "Stability"
            };

            var forgedOtherProp = new NativeEmpireQueryResponse
            {
                Selection = reqStab,
                SandboxFrame = frame,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity,
                    PropertyName = "Fortification",
                    LocalizedPropertyName = "Fortification"
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, reqStab, forgedOtherProp),
                "SafeResponse must reject a succeeded PropertyBreakdown whose LocalizedPropertyName does not match the requested UI title.");

            var missingLocTitle = new NativeEmpireQueryResponse
            {
                Selection = reqStab,
                SandboxFrame = frame,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity,
                    PropertyName = "PublicOrderTarget",
                    LocalizedPropertyName = null
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, reqStab, missingLocTitle),
                "SafeResponse must reject a mismatched PropertyName when LocalizedPropertyName is null.");

            var badUnknownMismatch = new NativeEmpireQueryResponse
            {
                Selection = reqStab,
                SandboxFrame = frame,
                Succeeded = false,
                RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity,
                    PropertyName = "PublicOrderTarget",
                    LocalizedPropertyName = "Stability",
                    AvailablePropertyNames = new List<string> { "PublicOrderTarget" }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, reqStab, badUnknownMismatch),
                "SafeResponse must require exact PropertyName match on failed UnknownPropertyName responses.");
        });

        runTest("DeepR10A-4: Partial/unmatched queries keep UnknownPropertyName and Bridge auto-resolution remains 100% dynamic with ZERO hardcoded Stability/PublicOrderTarget aliases", () =>
        {
            const int seat = 1, turn = 42, frame = 900;
            const ulong ownCity = 818UL;
            var view = BuildBattleView(seat, turn, frame);

            foreach (string query in new[] { "PublicOrder", "FooBar" })
            {
                var outcome = LiveEmpirePreviewPanel.ReadAsync(
                    view, seat, turn, "cities", $"818:prop:{query}", null,
                    (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                    {
                        Selection = q,
                        SandboxFrame = frame,
                        Succeeded = false,
                        RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                        PropertyBreakdown = new PropertyBreakdownPreviewDto
                        {
                            EntityGuid = ownCity,
                            PropertyName = query,
                            AvailablePropertyNames = new List<string> { "PublicOrderTarget", "PublicOrderCurrent" }
                        }
                    }),
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == EmpirePreviewChecks.UnknownPropertyNameStatus &&
                       outcome.Feedback.Contains($"ERROR [UnknownPropertyName]: Property `{query}`", StringComparison.Ordinal) &&
                       !outcome.Feedback.Contains("resolved from UI title", StringComparison.Ordinal),
                    $"Non-exact query `{query}` must stay UnknownPropertyName:\n{outcome.Feedback}");
            }

            string detailsSrc = ReadSource("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs");
            string extSrc = ReadSource("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs");

            string scope=ReadSource("src/PlayerScope/BridgeGuard/PlayerPropertyCatalog.cs");
            Assert(detailsSrc.Contains("TryResolveExactPropertyUiTitle(") &&
                   scope.Contains("string.Equals(label.Trim(), request, StringComparison.OrdinalIgnoreCase)") &&
                   scope.Contains("if (unique != null) return null;") &&
                   !detailsSrc.Contains("GetPropertyIndex("),
                "A display title must resolve uniquely within the viewer's visible properties before any entity lookup.");
            Assert(extSrc.Contains("catalog.Resolve(q.PropertyName, subPropName, TryResolveExactPropertyUiTitle)") &&
                   extSrc.Contains("PropertyName = resolvedPropName") &&
                   extSrc.IndexOf("catalog.Contains(resolvedPropName, subPropName)",StringComparison.Ordinal) <
                       extSrc.IndexOf("entity.GetPropertyIndex(resolvedPropName)",StringComparison.Ordinal),
                "Bridge property resolution must require visible UI evidence before native lookup.");

            foreach (string forbidden in new[] { "Stability", "PublicOrderTarget", "PublicOrderCurrent", "EffectMapper", "LocalEmpire", "DefinitionInspector" })
            {
                Assert(!detailsSrc.Contains(forbidden, StringComparison.Ordinal),
                    $"EmpireAndSocietyPreviews.PropertyDetails.cs must NOT contain forbidden/hardcoded token `{forbidden}`.");
                Assert(!extSrc.Contains(forbidden, StringComparison.Ordinal),
                    $"EmpireAndSocietyPreviews.Extended.cs must NOT contain forbidden/hardcoded token `{forbidden}`.");
            }
        });

        runTest("DeepR10A-5: SettlementLiveMeasures extracts live native CrisisProgressionDelay & BadEventProbabilityMultiplier without fabricating 0 for null", () =>
        {
            var fresh = new SettlementLiveMeasuresDto();
            Assert(fresh.CrisisProgressionDelayExact == null &&
                   fresh.BadEventProbabilityMultiplierExact == null,
                "CrisisProgressionDelayExact and BadEventProbabilityMultiplierExact must default strictly to null.");

            var zeroMeasures = new SettlementLiveMeasuresDto
            {
                CrisisProgressionDelayExact = 0m,
                BadEventProbabilityMultiplierExact = 0m
            };
            Assert(zeroMeasures.CrisisProgressionDelayExact == 0m &&
                   zeroMeasures.BadEventProbabilityMultiplierExact == 0m,
                "Native 0m values must remain distinct from null.");

            var liveMeasures = new SettlementLiveMeasuresDto
            {
                CrisisProgressionDelayExact = 3m,
                BadEventProbabilityMultiplierExact = 1.25m
            };
            Assert(liveMeasures.CrisisProgressionDelayExact == 3m &&
                   liveMeasures.BadEventProbabilityMultiplierExact == 1.25m,
                "Exact decimal values for CrisisProgressionDelay and BadEventProbabilityMultiplier must round-trip cleanly.");

            string src = ReadSource("src/HumankindLLMBridge/Extractors/SettlementLiveMeasures.cs");
            Assert(src.Contains("CrisisProgressionDelayExact = ReadExact(\"CrisisProgressionDelay\")", StringComparison.Ordinal) &&
                   src.Contains("BadEventProbabilityMultiplierExact = ReadExact(\"BadEventProbabilityMultiplier\")", StringComparison.Ordinal) &&
                   src.Contains("NativeValue.Exact(raw)", StringComparison.Ordinal) &&
                   src.Contains("OwnsLiveSettlement(city, viewer)", StringComparison.Ordinal),
                "SettlementLiveMeasures.cs must extract CrisisProgressionDelay and BadEventProbabilityMultiplier via ReadExact / NativeValue.Exact under OwnsLiveSettlement ownership checks.");

            foreach (string forbidden in new[] { "LocalEmpire", "EffectMapper", "PropertyMapper" })
            {
                Assert(!src.Contains(forbidden, StringComparison.Ordinal),
                    $"SettlementLiveMeasures.cs must NOT reference `{forbidden}`.");
            }
        });

        runTest("DeepR10A-6: All Round 10A touched and created files strictly obey line caps", () =>
        {
            (string Path, int Cap)[] caps =
            {
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.BattleArea.cs", 980),
                ("src/HumankindArena.Contracts/BattlePreviewModels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 980),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs", 980),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindLLMBridge/Extractors/SettlementLiveMeasures.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound10ANativeBattleAreaAndStabilityCrisisTests.cs", 980)
            };

            foreach (var (rel, cap) in caps)
            {
                int lines = LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
