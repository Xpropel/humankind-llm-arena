using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 23 Track 1 (Bridge + PlayerScope) deterministic offline unit test suite.
/// Covers P0-1, P0-2, P2-3, P0-3, P0-4, P0-5, Auditor B P1-3, Auditor B P1-5, and Auditor A P1-2/P1-3.
/// </summary>
public static class Round23BridgeContractsPlayerScope20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    private static EmpireCompleteHumanView BuildR23View(
        int seat = 0, int turn = 93, int frame = 900, int width = 10, int height = 10, bool wrap = true, bool includeHexes = true)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "r23-game",
                LoadId = "r23-load",
                EmpireIndex = seat,
                EmpireGuid = (ulong)(2000 + seat),
                NumberOfMajorEmpires = 4,
                Turn = turn,
                SandboxFrame = frame,
                IsAlive = true,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = wrap
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6, CurrentEraName = "Contemporary" }
        };
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = false });
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsSelf = false });
        view.Map.HexTilesIncluded = includeHexes;
        view.Map.TotalWorldTiles = width * height;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 1, OwnerEmpireIndex = seat, Claimed = true,
            SettlementGuid = 791UL, AdminCenterTileIndex = 12, TotalTileCount = 50
        });
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 791UL, Name = "Cap", Status = "City", IsCapital = true,
            TileIndex = 12, Column = 2, Row = 1, MainTerritoryIndex = 1,
            AttachedTerritoryIndices = new List<int> { 1 },
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Extension_Extractor_Strategic", Category = "ExtensionDistrict", IsPositionable = true },
                new() { DefinitionName = "Extension_Base_Food", Category = "ExtensionDistrict", IsPositionable = true },
                new() { DefinitionName = "NationalProject_TestSite", Category = "ExtensionDistrict", IsPositionable = true }
            }
        });
        if (includeHexes)
        {
            for (int t = 0; t < 50; t++)
            {
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = t, Column = t % width, Row = t / width,
                    TerritoryIndex = 1,
                    VisibilityState = t < 30 ? "LiveVisible" : "ExploredFogged"
                });
            }
        }
        return view;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R23-1 (P0-1): OrderExecutorCore replaces blocking 14s end_turn GetOverview(fresh: true) with InvalidateCache", () =>
        {
            string core = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs");
            Assert(!core.Contains("SnapshotSyncHook.GetOverview(fresh: true)", StringComparison.Ordinal),
                "OrderExecutorCore must never block POST /actions with SnapshotSyncHook.GetOverview(fresh: true).");
            Assert(core.Contains("anySimOrderSucceeded && !response.EmpireMarkedReady", StringComparison.Ordinal) &&
                   core.Contains("anySimOrderSucceeded && response.EmpireMarkedReady", StringComparison.Ordinal),
                "OrderExecutorCore must handle both mid-turn and end-turn invalidation paths.");
            int readyIdx = core.IndexOf("anySimOrderSucceeded && response.EmpireMarkedReady", StringComparison.Ordinal);
            Assert(readyIdx > 0 && core.IndexOf("SnapshotSyncHook.InvalidateCache();", readyIdx, StringComparison.Ordinal) > readyIdx,
                "OrderExecutorCore must invoke SnapshotSyncHook.InvalidateCache() on EmpireMarkedReady.");
        });

        run("R23-2 (P0-2 & P2-3): All 10 remaining EmpireInfo fields + CurrentTechnologyInfo backed synchronously from L1", () =>
        {
            string root = FindRepoRoot();
            string facts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "EmpireInfoFacts.cs");
            string l1 = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.EmpireInfo.cs");

            // All 10 L1 fields + lock check for GetSiegeUnitPointCost + static ArmyUnitSlotUnlockInfo.GetValue(null)
            foreach (string sym in new[]
                     {
                         "BestMilitiaDefinition",
                         "BestNavalTransportDefinition",
                         "BestSiegeUnitDefinition",
                         "GetSiegeUnitPointCost",
                         "HoldsAiApiLock()",
                         "AgentCountingTowardHardCap",
                         "OverallQueuedAgent",
                         "ArmyUnitSlotUnlockInfo",
                         "FiDeptSciArmyUnitSlotUnlockInfo.GetValue(null)",
                         "ArmyReinforcementCap",
                         "KnowledgeStock",
                         "Capital",
                         "PoolAllocationIndex",
                         "TechnologyQueue",
                         "TechnologyIndices",
                         "GetNumberOfRemainingResearchTurn",
                         "ResearchNet",
                         "TryReadCurrentTechnologyInfo"
                     })
            {
                Assert(l1.Contains(sym, StringComparison.Ordinal),
                    $"MetaEraL1Facts.EmpireInfo.cs missing synchronous L1 backing symbol `{sym}`.");
            }

            // P2-3: static field reads in EmpireInfoFacts.cs must pass null (not dept instance)
            Assert(facts.Contains("FiDeptArmySlotUnlockInfo.GetValue(null)", StringComparison.Ordinal) &&
                   !facts.Contains("FiDeptArmySlotUnlockInfo.GetValue(dept)", StringComparison.Ordinal) &&
                   facts.Contains("TryReadCurrentTechnologyFromL1(view, me.EmpireIndex)", StringComparison.Ordinal),
                "EmpireInfoFacts.cs must read static ArmyUnitSlotUnlockInfo with null target and prefer synchronous L1 CurrentTechnologyInfo.");

            // Verify L1 CurrentTechnologyInfo runs before uiInfo fallback
            int l1TechIdx = facts.IndexOf("TryReadCurrentTechnologyFromL1(view, me.EmpireIndex)", StringComparison.Ordinal);
            int uiTechIdx = facts.IndexOf("ReadCurrentTechnology(view, uiInfo.Value)", StringComparison.Ordinal);
            Assert(l1TechIdx > 0 && uiTechIdx > l1TechIdx,
                "FillTechnologyEngineFactsFromL1 must prefer synchronous L1 CurrentTechnologyInfo before uiInfo fallback.");
        });

        run("R23-3a (P0-3 PlayerScope): Fail-closed compact IsFoggedTileInView, NationalProjectRadius, Overlap & POIPrerequisiteNo*", () =>
        {
            // (a) Compact view (HexTilesIncluded == false): ALL fog/deposit/radius flags must fail CLOSED
            // Test both current bridge version and legacy "0.6.19" (bypassing ObservedCityTiles) to prove
            // SafeExtendedResponse's own IsFoggedTileInView / HasVisibleDeposit* / NationalProject* checks fail closed.
            foreach (string compactVer in new[] { ArenaRelease.Current, "0.6.19" })
            {
                var compact = BuildR23View(includeHexes: false);
                compact.Meta.BridgeVersion = compactVer;
                compact.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
                {
                    DefinitionName = "NationalProject_TestSite", Family = "NuclearTest", ExclusionRadius = 1
                });
                compact.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
                {
                    EmpireIndex = 1, IsOwnEmpire = false, CurrentTileIndex = 14, ExclusionRadius = 2
                });
                foreach (var (defName, flag) in new[]
                         {
                             ("Extension_Base_Food", "EnemyOnPosition"),
                             ("Extension_Extractor_Strategic", "InvalidExtractor"),
                             ("Extension_Base_Food", "POIPrerequisiteNoResourceDeposit"),
                             ("Extension_Base_Food", "POIPrerequisiteNoStrategicDeposit"),
                             ("Extension_Base_Food", "POIPrerequisiteNoLuxuryDeposit"),
                             ("NationalProject_TestSite", "NationalProjectRadiusOnOtherEmpire"),
                             ("NationalProject_TestSite", "TileNotExplored")
                         })
                {
                    var req = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 93,
                        GameId = "r23-game", LoadId = "r23-load", SettlementGuid = 791UL,
                        DefinitionName = defName, TileIndices = new List<int> { 12 }
                    };
                    var resp = new NativeEmpireQueryResponse
                    {
                        Selection = req, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 900,
                        DistrictFailures = new DistrictPlacementFailuresPreviewDto
                        {
                            SettlementGuid = 791UL, DistrictName = defName,
                            Tiles = new List<DistrictTileFailureDto>
                            {
                                new() { TileIndex = 12, Column = 2, Row = 1, CanPlace = false, FailureFlags = flag }
                            }
                        }
                    };
                    Assert(!EmpirePreviewChecks.SafeResponse(compact, compact, req, resp),
                        $"Compact view (HexTilesIncluded=false, ver={compactVer}) must fail closed for `{flag}`.");
                }
            }

            // (b) Missing ExclusionRadius fails CLOSED on AllTilesInNationalProjectRadiusLiveVisible
            var view = BuildR23View();
            Assert(!EmpirePreviewChecks.AllTilesInNationalProjectRadiusLiveVisible(view, "NationalProject_TestSite", 12),
                "AllTilesInNationalProjectRadiusLiveVisible must fail closed when no positive ExclusionRadius is known.");

            view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                DefinitionName = "NationalProject_TestSite", Family = "NuclearTest", ExclusionRadius = 1
            });
            Assert(EmpirePreviewChecks.AllTilesInNationalProjectRadiusLiveVisible(view, "NationalProject_TestSite", 12),
                "AllTilesInNationalProjectRadiusLiveVisible must pass when Definition ExclusionRadius=1 is fully LiveVisible.");

            // (c) A-P0-1 unseen-radius CanPlace guard (replaces dead NationalProjectRadiusOverlap)
            var natUnseenReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 93,
                GameId = "r23-game", LoadId = "r23-load", SettlementGuid = 791UL,
                DefinitionName = "NationalProject_TestSite", TileIndices = new List<int> { 22 }
            };
            var natUnseenTrueResp = new NativeEmpireQueryResponse
            {
                Selection = natUnseenReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 900,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "NationalProject_TestSite",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 22, Column = 2, Row = 2, CanPlace = true, FailureFlags = "None" }
                    }
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, natUnseenReq, natUnseenTrueResp),
                "CanPlace=true must fail SafeResponse when unseen tiles exist in National Project radius (row 3 fogged).");
            natUnseenTrueResp.DistrictFailures.Tiles[0].CanPlace = null;
            Assert(EmpirePreviewChecks.SafeResponse(view, view, natUnseenReq, natUnseenTrueResp),
                "CanPlace=null with FailureFlags=None must pass SafeResponse when unseen tiles exist in National Project radius.");

            // (d) Unrevealed deposit POIPrerequisiteNo* oracle closure
            var poiReq = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind, Viewer = 0, Turn = 93,
                GameId = "r23-game", LoadId = "r23-load", SettlementGuid = 791UL,
                DefinitionName = "Extension_Base_Food", TileIndices = new List<int> { 13 }
            };
            foreach (string poiFlag in new[]
                     {
                         "POIPrerequisiteNoResourceDeposit",
                         "POIPrerequisiteNoStrategicDeposit",
                         "POIPrerequisiteNoLuxuryDeposit"
                     })
            {
                var poiResp = new NativeEmpireQueryResponse
                {
                    Selection = poiReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 900,
                    DistrictFailures = new DistrictPlacementFailuresPreviewDto
                    {
                        SettlementGuid = 791UL, DistrictName = "Extension_Base_Food",
                        Tiles = new List<DistrictTileFailureDto>
                        {
                            new() { TileIndex = 13, Column = 3, Row = 1, CanPlace = false, FailureFlags = poiFlag }
                        }
                    }
                };
                Assert(!EmpirePreviewChecks.SafeResponse(view, view, poiReq, poiResp),
                    $"{poiFlag} on tile without revealed deposit must fail SafeResponse (unrevealed Uranium/Oil oracle).");
            }

            // Visible non-deposit POI authorizes POIPrerequisiteNoResourceDeposit (NoPOI) but NOT NoStrategic/NoLuxury
            var hex13 = view.Map.ExploredHexTiles.First(h => h.TileIndex == 13);
            hex13.PoiName = "POI_Oasis";
            var noResResp = new NativeEmpireQueryResponse
            {
                Selection = poiReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 900,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL, DistrictName = "Extension_Base_Food",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 13, Column = 3, Row = 1, CanPlace = false, FailureFlags = "POIPrerequisiteNoResourceDeposit" }
                    }
                }
            };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, poiReq, noResResp),
                "POIPrerequisiteNoResourceDeposit on tile with visible PoiName must pass SafeResponse.");
            noResResp.DistrictFailures.Tiles[0].FailureFlags = "POIPrerequisiteNoStrategicDeposit";
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, poiReq, noResResp),
                "POIPrerequisiteNoStrategicDeposit on non-deposit POI tile must still fail SafeResponse.");

            // Revealed deposit authorizes all three POIPrerequisiteNo* flags
            hex13.ResourceDepositIndex = 7;
            hex13.ResourceDepositName = "Resource_Iron";
            Assert(EmpirePreviewChecks.SafeResponse(view, view, poiReq, noResResp),
                "POIPrerequisiteNoStrategicDeposit on tile with revealed deposit must pass SafeResponse.");
        });

        run("R23-3b (P0-3 HexTileDistance & Bridge L1): Cylindrical wrap exactness + Bridge DistrictFailures/NationalProjectFacts", () =>
        {
            // Guards
            Assert(EmpirePreviewChecks.HexTileDistance(5, 5, 1, true) == 0, "Same tile distance must be 0 even for width=1.");
            Assert(EmpirePreviewChecks.HexTileDistance(0, 1, 0, true) == int.MaxValue, "Invalid width<=0 must return MaxValue.");
            Assert(EmpirePreviewChecks.HexTileDistance(-1, 2, 10, true) == int.MaxValue, "Negative tile must return MaxValue.");

            // Odd-width cylindrical wrap bug check: width=5, (0,0) -> (2,0) must be 2 (NOT 3!)
            Assert(EmpirePreviewChecks.HexTileDistance(0, 2, 5, true) == 2,
                "Odd-width wrap: (0,0) to (2,0) on width=5 must be 2.");
            Assert(EmpirePreviewChecks.HexTileDistance(0, 4, 5, true) == 1,
                "Odd-width wrap: (0,0) to (4,0) on width=5 must wrap to 1.");

            // Even-width odd-row antipode bug check: width=10, (0,1)=10 to (5,0)=5 must be 5 (NOT 6!)
            Assert(EmpirePreviewChecks.HexTileDistance(10, 5, 10, true) == 5,
                "Even-width antipode: (0,1) to (5,0) on width=10 must be 5.");
            Assert(EmpirePreviewChecks.HexTileDistance(0, 15, 10, true) == 5,
                "Even-width antipode: (0,0) to (5,1) on width=10 must be 5.");

            // Non-wrap does not wrap across seam
            Assert(EmpirePreviewChecks.HexTileDistance(0, 9, 10, false) == 9,
                "Non-wrapping map must compute linear distance 9 across width=10.");

            // Symmetry check across odd width=7 and even width=10
            foreach (int w in new[] { 7, 10 })
            {
                for (int a = 0; a < w * 4; a++)
                {
                    for (int b = 0; b < w * 4; b++)
                    {
                        int d1 = EmpirePreviewChecks.HexTileDistance(a, b, w, true);
                        int d2 = EmpirePreviewChecks.HexTileDistance(b, a, w, true);
                        Assert(d1 == d2, $"HexTileDistance asymmetry on width={w}: d({a},{b})={d1} != d({b},{a})={d2}.");
                    }
                }
            }

            // Bridge source verification
            string root = FindRepoRoot();
            string npFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "NationalProjectFacts.cs");
            string dfBridge = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.DistrictFailures.cs");
            string extBridge = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs");

            Assert(npFacts.Contains("EvaluateNationalProjectExclusionRadiusL1(", StringComparison.Ordinal) &&
                   npFacts.Contains("ExclusionRadius=exclusionRadius", StringComparison.Ordinal) &&
                   npFacts.Contains("ProductionCostExact=productionCostExact", StringComparison.Ordinal) &&
                   npFacts.Contains("IterationCountZero", StringComparison.Ordinal),
                "NationalProjectFacts.cs must populate ExclusionRadius and ProductionCostExact synchronously from L1.");

            int unseenVisIdx = dfBridge.IndexOf("if (!centerVisible || game == null", StringComparison.Ordinal);
            int radZeroIdx = dfBridge.IndexOf("if (exclusionRadius <= 0) return false;", StringComparison.Ordinal);
            Assert(unseenVisIdx > 0 && radZeroIdx > unseenVisIdx,
                "HasUnseenTileInNationalProjectRadius must check !centerVisible/null maps BEFORE exclusionRadius <= 0.");
            Assert(dfBridge.Contains("EvaluateNationalProjectExclusionRadiusL1(", StringComparison.Ordinal) &&
                   dfBridge.Contains("StripUnrevealedDepositPoiFlags(", StringComparison.Ordinal) &&
                   dfBridge.Contains("POIPrerequisiteNoStrategicDeposit", StringComparison.Ordinal) &&
                   dfBridge.Contains("POIConstraint.Forbidden", StringComparison.Ordinal) &&
                   dfBridge.Contains("HasUnexploredTileInNationalProjectRadius(", StringComparison.Ordinal) &&
                   extBridge.Contains("StripUnrevealedDepositPoiFlags(distDef, publicFlags)", StringComparison.Ordinal),
                "Bridge DistrictFailures must use L1 radius primary and strip unrevealed deposit POIPrerequisiteNo* flags.");
        });

        run("R23-4 (P0-4): BridgeHttpServer idempotent Dispose, ReadTimeoutMs body clock, IsRunning & bounded heavy worker pool", () =>
        {
            string root = FindRepoRoot();
            string http = ReadCode(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs") + "\n" +
                ReadCode(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Transport.cs");
            string workers = ReadCode(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Workers.cs");

            Assert(http.Contains("public bool IsRunning => Volatile.Read(ref _disposed) == 0 && _listener != null;", StringComparison.Ordinal),
                "BridgeHttpServer.IsRunning must check Volatile.Read(ref _disposed) == 0 && _listener != null.");
            Assert(!http.Contains("_clientSlots.Dispose()", StringComparison.Ordinal),
                "BridgeHttpServer must not call racy _clientSlots.Dispose().");
            Assert(http.Contains("int remaining = ReadTimeoutMs - (int)bodyClock.ElapsedMilliseconds;", StringComparison.Ordinal) &&
                   !http.Contains("WriteTimeoutMs - (int)bodyClock.ElapsedMilliseconds", StringComparison.Ordinal),
                "BridgeHttpServer body read clock must use ReadTimeoutMs instead of WriteTimeoutMs.");
            Assert(http.Contains("TaskCreationOptions.LongRunning", StringComparison.Ordinal) &&
                   http.Contains("StartHeavyWorkerPool();", StringComparison.Ordinal) &&
                   http.Contains("ExecuteOnHeavyWorkerAsync(req)", StringComparison.Ordinal) &&
                   http.Contains("Interlocked.Increment(ref _activeClients);", StringComparison.Ordinal) &&
                   http.Contains("Interlocked.Decrement(ref _activeClients);", StringComparison.Ordinal),
                "BridgeHttpServer must isolate accept loop & heavy routes and track active clients via Interlocked.");
            Assert(workers.Contains("HeavyWorkerCount = 8;", StringComparison.Ordinal) &&
                   workers.Contains("MaxHeavyQueueDepth = 24;", StringComparison.Ordinal) &&
                   workers.Contains("Interlocked.Exchange(ref _disposed, 1)", StringComparison.Ordinal) &&
                   workers.Contains("StopHeavyWorkerPool();", StringComparison.Ordinal) &&
                   workers.Contains("Volatile.Read(ref _activeClients) > 0", StringComparison.Ordinal) &&
                   workers.Contains("/api/v1/health", StringComparison.Ordinal) &&
                   workers.Contains("/actions", StringComparison.Ordinal) &&
                   workers.Contains("/human-view", StringComparison.Ordinal) &&
                   workers.Contains("/preview/", StringComparison.Ordinal),
                "BridgeHttpServer.Workers.cs must implement idempotent bounded Dispose and isolated 8-worker heavy route queue.");
        });

        run("R23-5 (P0-5 / Auditor C P0-2): Viewer-own Effect_Vassal_Tribute MoneyBreakdown reading (zero foreign settlement walks)", () =>
        {
            // (a) Behavioral tests on VassalTributeScope.TryReadFromMoneyBreakdown
            VassalTributeScope.TryReadFromMoneyBreakdown(null, out decimal? rNull, out decimal? pNull);
            Assert(rNull == null && pNull == null, "Null MoneyBreakdown must fail closed to null.");

            var lines = new List<PropertyBreakdownLineDto>
            {
                new() { DescriptorName = "CityMoneyProduction", Operation = "Add", GainExact = 200m },
                new() { DescriptorName = "Effect_Vassal_Tribute", Operation = "Add", GainExact = 18.25m },
                new() { DescriptorName = "Effect_Vassal_Tribute", Operation = "Add", GainExact = 11.75m },
                new() { DescriptorName = "Effect_Vassal_Tribute", Operation = "Percent", GainExact = -42.5m },
                new() { DescriptorName = "ArmyUpkeep", Operation = "Add", GainExact = -50m }
            };
            VassalTributeScope.TryReadFromMoneyBreakdown(lines, out decimal? recv, out decimal? paid);
            Assert(recv == 30.00m && paid == 42.5m,
                $"Expected recv=30.00m and paid=42.5m from Effect_Vassal_Tribute lines, got recv={recv}, paid={paid}.");

            // Zero-tribute explicit line preserved
            VassalTributeScope.TryReadFromMoneyBreakdown(
                new List<PropertyBreakdownLineDto>
                {
                    new() { DescriptorName = "Effect_Vassal_Tribute", Operation = "Add", GainExact = 0m }
                },
                out decimal? recvZero, out decimal? paidNone);
            Assert(recvZero == 0m && paidNone == null,
                $"Explicit 0m Effect_Vassal_Tribute Add line must preserve 0m (got recv={recvZero}, paid={paidNone}).");

            // (b) Bridge source verification: zero MoneyProducedForLiege / foreign settlement walk; single-vassal only split
            string vassalSrc = ReadCode(FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.VassalTribute.cs");
            Assert(vassalSrc.Contains("VassalTributeScope.TryReadFromMoneyBreakdown(", StringComparison.Ordinal) &&
                   vassalSrc.Contains("view.Economy.MoneyBreakdown", StringComparison.Ordinal) &&
                   vassalSrc.Contains("dip.VassalEmpireIndices.Count == 1 && confirmedVassals.Count == 1", StringComparison.Ordinal) &&
                   !vassalSrc.Contains("MoneyProducedForLiege", StringComparison.Ordinal) &&
                   !vassalSrc.Contains("FiEmpireSettlements", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.VassalTribute.cs must read viewer-own Economy.MoneyBreakdown Effect_Vassal_Tribute only.");
        });

        run("R23-6 (Auditor B P1-3): BattlefieldVisibility retains siege identity for Besieger and own active battle sight", () =>
        {
            // (a) Besieger (me=0) besieging enemy city Sidon on fogged tile 35 -> retains TileIndex/Column/Row/Guid/Name
            var view = BuildR23View(seat: 0);
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 5001UL, BattleGuid = 9001UL,
                BesiegerEmpireIndex = 0, MainBesiegerEmpireIndex = 0, DefenderEmpireIndex = 1,
                TileIndex = 35, Column = 5, Row = 3,
                SettlementGuid = 888UL, SettlementName = "Sidon",
                IsVisibleToViewer = true, ViewerRole = "Besieger"
            });
            // (b) Third-party siege on fogged tile 36 covered by own battle's BattleSightOnly -> retains location/name, scrubs private siege fields
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9002UL, NativeBattleIndex = 0,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleTileIndex = 12, BattleColumn = 2, BattleRow = 1,
                BattleState = "ContenderRound", CurrentRound = 1, ArenaSize = 10,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, CurrentTurn = 1, BattleState = "ContenderRound",
                    ViewerRole = "Reinforcement", OwnGroupRole = "Attacker",
                    OwnContenderVerified = true,
                    VisibleArenaTiles = new List<int> { 12, 13 },
                    BattleSightOnly = new List<int> { 36 }
                },
                Report = new BattleReportDto
                {
                    Available = true, SimulationBattleState = "ContenderRound", RoundCount = 1,
                    AttackerEmpireIndex = 1, DefenderEmpireIndex = 2
                }
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 5002UL, BattleGuid = 9002UL,
                BesiegerEmpireIndex = 1, MainBesiegerEmpireIndex = 1, DefenderEmpireIndex = 2,
                TileIndex = 36, Column = 6, Row = 3,
                SettlementGuid = 889UL, SettlementName = "Byblos",
                SiegeWorksStock = 50f,
                IsVisibleToViewer = true, ViewerRole = "ThirdPartyVisible"
            });
            // (c) Third-party siege on LiveVisible tile 13 covered by own battle's VisibleArenaTiles -> retains location/name
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 5004UL, BattleGuid = 9002UL,
                BesiegerEmpireIndex = 1, MainBesiegerEmpireIndex = 1, DefenderEmpireIndex = 2,
                TileIndex = 13, Column = 3, Row = 1,
                SettlementGuid = 891UL, SettlementName = "Tyre",
                SiegeWorksStock = 25f,
                IsVisibleToViewer = true, ViewerRole = "ThirdPartyVisible"
            });
            // (d) Uninvolved third-party siege on fogged tile 45 OUTSIDE own battle sight -> still removed!
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 5003UL, BattleGuid = 9003UL,
                BesiegerEmpireIndex = 1, MainBesiegerEmpireIndex = 1, DefenderEmpireIndex = 2,
                TileIndex = 45, Column = 5, Row = 4,
                SettlementGuid = 890UL, SettlementName = "HiddenCity",
                IsVisibleToViewer = true, ViewerRole = "ThirdPartyVisible"
            });

            BattlefieldVisibility.Project(view);

            Assert(view.Military.ActiveSieges.Count == 3,
                $"Expected 3 retained sieges (own besieger + BattleSightOnly + VisibleArenaTiles), got {view.Military.ActiveSieges.Count}.");
            var ownSiege = view.Military.ActiveSieges[0];
            Assert(ownSiege.TileIndex == 35 && ownSiege.Column == 5 && ownSiege.Row == 3 &&
                   ownSiege.SettlementGuid == 888UL && ownSiege.SettlementName == "Sidon",
                "Besieger siege must retain TileIndex/Column/Row/SettlementGuid/SettlementName even when tile is not LiveVisible.");

            var battleSightSiege = view.Military.ActiveSieges[1];
            Assert(battleSightSiege.TileIndex == 36 && battleSightSiege.Column == 6 && battleSightSiege.Row == 3 &&
                   battleSightSiege.SettlementGuid == 889UL && battleSightSiege.SettlementName == "Byblos" &&
                   battleSightSiege.SiegeGuid == 0UL && battleSightSiege.SiegeWorksStock == null,
                "Own-battle BattleSightOnly siege must retain location/settlement identity while still scrubbing third-party private metrics.");

            var arenaSightSiege = view.Military.ActiveSieges[2];
            Assert(arenaSightSiege.TileIndex == 13 && arenaSightSiege.Column == 3 && arenaSightSiege.Row == 1 &&
                   arenaSightSiege.SettlementGuid == 891UL && arenaSightSiege.SettlementName == "Tyre" &&
                   arenaSightSiege.SiegeGuid == 0UL && arenaSightSiege.SiegeWorksStock == null,
                "Own-battle VisibleArenaTiles siege must retain location/settlement identity while still scrubbing third-party private metrics.");
        });

        run("R23-7 (Auditor B P1-5): apiMutex protection on FindMajorEmpire/IsOwnSettlementGuid + stillCurrent guards on all settlement & wonder orders", () =>
        {
            string root = FindRepoRoot();
            string core = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs");
            string own = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutor.Ownership.cs");
            string gifts = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "PlayerGiftOrders.cs");
            string minor = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "MinorArmyOrders.cs");
            string dep = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "DepositOrders.cs");
            string cons = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ConsulateOrders.cs");
            string prog = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ProgressionAndEventsOrders.cs");
            string sett = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs");

            int findMajIdx = core.IndexOf("private static AIEmpire FindMajorEmpire(int empireIndex)", StringComparison.Ordinal);
            Assert(findMajIdx > 0, "FindMajorEmpire not found.");
            string findMajBody = core.Substring(findMajIdx, Math.Min(900, core.Length - findMajIdx));
            Assert(findMajBody.Contains("SandboxAccess.GetAiApiMutex()", StringComparison.Ordinal) &&
                   findMajBody.Contains("Monitor.TryEnter(mutex, timeout, ref taken)", StringComparison.Ordinal),
                "FindMajorEmpire must acquire AiApiMutex safely.");

            Assert(own.Contains("private static bool IsOwnSettlementGuid(int empireIndex, ulong guid) =>", StringComparison.Ordinal) &&
                   own.Contains("OwnSettlementOnTurn(", StringComparison.Ordinal) &&
                   own.Contains("OwnSettlementsOnTurn(", StringComparison.Ordinal),
                "OrderExecutor.Ownership.cs must guard IsOwnSettlementGuid/OwnSettlementOnTurn/OwnSettlementsOnTurn with CityRead.Locked.");

            foreach (var (name, code) in new[]
                     {
                         ("PlayerGiftOrders.cs", gifts),
                         ("MinorArmyOrders.cs", minor),
                         ("DepositOrders.cs", dep),
                         ("ConsulateOrders.cs", cons),
                         ("ProgressionAndEventsOrders.cs", prog),
                         ("SettlementAndEconomyOrders.cs", sett)
                     })
            {
                Assert(code.Contains("CityRead.Locked(", StringComparison.Ordinal) ||
                       code.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal),
                    $"{name} must guard snapshot reads in stillCurrent with CityRead.Locked or TryExecuteOnSandboxSyncThread.");
                Assert(!code.Contains("BarrierLock", StringComparison.Ordinal),
                    $"{name} must never acquire BarrierLock (zero lock inversion).");
            }

            // Verify every previously unguarded settlement & wonder order now passes stillCurrent
            foreach (string orderCase in new[]
                     {
                         "case \"evolve_outpost_to_city\":",
                         "case \"participate_shared_project\":",
                         "case \"merge_city\":",
                         "case \"buy_neighbour_territory\":",
                         "case \"liberate_settlement\":",
                         "case \"change_capital\":",
                         "case \"settlement_procession\":",
                         "case \"settlement_inquisition\":",
                         "case \"settlement_banish\":",
                         "case \"settlement_sacrifice\":",
                         "case \"set_assignment_policy\":",
                         "case \"adjust_workplace_population\":"
                     })
            {
                int idx = sett.IndexOf(orderCase, StringComparison.Ordinal);
                Assert(idx > 0, $"Missing case `{orderCase}` in SettlementAndEconomyOrders.cs.");
                int nextCase = sett.IndexOf("case \"", idx + orderCase.Length, StringComparison.Ordinal);
                string body = nextCase > idx ? sett.Substring(idx, nextCase - idx) : sett.Substring(idx);
                Assert(body.Contains("stillCurrent:", StringComparison.Ordinal),
                    $"Order `{orderCase}` in SettlementAndEconomyOrders.cs must pass stillCurrent ownership+turn guard.");
            }

            int claimIdx = prog.IndexOf("case \"claim_wonder\":", StringComparison.Ordinal);
            int unclaimIdx = prog.IndexOf("case \"unclaim_wonder\":", StringComparison.Ordinal);
            int moveTechIdx = prog.IndexOf("case \"move_technology\":", StringComparison.Ordinal);
            Assert(claimIdx > 0 && unclaimIdx > claimIdx && moveTechIdx > unclaimIdx &&
                   prog.Substring(claimIdx, unclaimIdx - claimIdx).Contains("stillCurrent:", StringComparison.Ordinal) &&
                   prog.Substring(unclaimIdx, moveTechIdx - unclaimIdx).Contains("stillCurrent:", StringComparison.Ordinal),
                "claim_wonder and unclaim_wonder must both pass stillCurrent guards.");
        });

        run("R23-8 (Auditor A P1-2/P1-3 + Hygiene): Native District/EWC/NationalProject metadata & strict C# 7.3/line-cap invariants", () =>
        {
            // (a) All 7 new R23 DTO properties default cleanly to null (legacy snapshot compatibility)
            var d = new DistrictCompleteState();
            Assert(d.IsHolySite == null && d.ConstructibleType == null && d.ExtractResource == null &&
                   d.IsWondrous == null && d.ExtractorPoiConstraint == null && d.ExtractorResourceName == null,
                "DistrictCompleteState R23 metadata properties must default to null.");
            var ac = new AvailableConstructionDto();
            Assert(ac.IsHolySite == null && ac.ExtractResource == null && ac.IsWondrous == null &&
                   ac.ExtractorPoiConstraint == null && ac.ExtractorResourceName == null,
                "AvailableConstructionDto R23 metadata properties must default to null.");
            var ewc = new EmpireWideConstructionDto();
            Assert(ewc.IsHolySite == null && ewc.ConstructibleType == null,
                "EmpireWideConstructionDto R23 metadata properties must default to null.");
            var npd = new NationalProjectDefinitionDto();
            Assert(npd.ExclusionRadius == null && npd.ProductionCostExact == null,
                "NationalProjectDefinitionDto R23 properties must default to null.");

            // (b) Bridge metadata emission source checks
            string root = FindRepoRoot();
            string dm = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.DistrictMeta.cs");
            string map = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs");
            string wp = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs");

            Assert(dm.Contains("district.IsHolySite", StringComparison.Ordinal) &&
                   dm.Contains("def.ConstructibleType.ToString()", StringComparison.Ordinal) &&
                   dm.Contains("ext.ExtractResource", StringComparison.Ordinal) &&
                   dm.Contains("ext.IsWondrous", StringComparison.Ordinal) &&
                   dm.Contains("district.PointOfInterestPrerequisite.Constraint.ToString()", StringComparison.Ordinal) &&
                   dm.Contains("ResolveExtractorResourceName(", StringComparison.Ordinal) &&
                   map.Contains("PopulateDistrictDefinitionMetadata(", StringComparison.Ordinal) &&
                   map.Contains("PopulateAvailableConstructionMetadata(", StringComparison.Ordinal) &&
                   wp.Contains("PopulateEmpireWideConstructionMetadata(", StringComparison.Ordinal),
                "Bridge extractors must emit native District/AvailableConstruction/EWC metadata.");

            // (c) Strict C# 7.3, line caps, zero LocalEmpire / unauthorized EffectMapper / synthetic secrets
            var checkedFiles = new (string Rel, int Cap, bool AllowEffectMapper)[]
            {
                ("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/PlayerGiftOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/MinorArmyOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/ConsulateOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.EmpireInfo.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.VassalTribute.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 960, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.DistrictMeta.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900, false),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.DistrictFailures.cs", 980, false),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 980, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.Workers.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900, false),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.DistrictFailures.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/BattlefieldVisibility.cs", 980, false),
                ("src/PlayerScope/BridgeGuard/VassalTributeScope.cs", 980, false)
            };

            foreach (var (rel, cap, allowEffectMapper) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Track 1 file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
                string code = StripComments(File.ReadAllText(full));
                if (!allowEffectMapper)
                    Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire(Info)?\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !code.Contains("using var ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+;"),
                    $"{rel} must obey strict C# 7.3 syntax.");
                Assert(!Regex.IsMatch(code, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic secrets.");
            }
            int testLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round23BridgeContractsPlayerScope20Tests.cs")).Length;
            Assert(testLines <= 980, $"Round23BridgeContractsPlayerScope20Tests.cs has {testLines} lines (cap 980).");
        });
    }
}
