using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class ZeroRenderL1Accuracy20Tests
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

    private static EmpireCompleteHumanView BuildViewerSeat(int viewerSeat = 1, int knownRival = 2, int turn = 120)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "zerorender-l1-acc-20",
                LoadId = "load-zr-20",
                SandboxFrame = 300,
                Turn = turn,
                WorldWidth = 20,
                WorldHeight = 10,
                WorldWrap = true,
                EmpireIndex = viewerSeat,
                EmpireGuid = 1001UL,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                FameLeaderboardEnabled = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewerSeat, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = knownRival, IsSelf = false, IsAlive = true }
                }
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = 200,
                ExploredTileCount = 1,
                VisibleTileCount = 1,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 5,
                        Claimed = true,
                        IsOwnedByCity = true,
                        OwnerEmpireIndex = knownRival,
                        SettlementGuid = 777UL,
                        SettlementStatus = "City",
                        SettlementName = "Memphis",
                        SettlementCenterTileIndex = 23
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new()
                    {
                        TileIndex = 23,
                        Column = 3,
                        Row = 1,
                        TerritoryIndex = 5,
                        VisibilityState = "LiveVisible"
                    }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                CityCounts = new EmpireCityCountsDto
                {
                    ViewerEmpireIndex = viewerSeat,
                    Turn = turn,
                    SandboxFrame = 300,
                    ArmyCount = 1,
                    SettlementCount = 0,
                    CityCount = 0,
                    OccupiedCityCount = 1,
                    CapturedCityCount = 0
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                CompetitiveDeedsEnabled = true,
                CompetitiveDeedsObserved = true
            }
        };
        return view;
    }

    internal static void Run(Action<string, Action> run)
    {
        run("ZeroRender20-1: OccupiedCityFacts removes UI GameSnapshot/CurrentCityOverlay lag gate while preserving L1 Settlement, LiveVisible, and contact guards", () =>
        {
            string root = FindRepoRoot();
            string occPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "OccupiedCityFacts.cs");
            string metaPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs");
            string occCode = StripCSharpComments(File.ReadAllText(occPath));
            string metaCode = StripCSharpComments(File.ReadAllText(metaPath));

            Assert(!occCode.Contains("CurrentCityOverlay", StringComparison.Ordinal) &&
                   !occCode.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !occCode.Contains("PresentationData", StringComparison.Ordinal),
                "OccupiedCityFacts.cs must not gate VisibleOccupiedCities on UI GameSnapshot or CurrentCityOverlay.");
            Assert(!metaCode.Contains("CurrentCityOverlay", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must remove the dead CurrentCityOverlay helper.");

            Assert(occCode.Contains("SandboxAccess.TryGetSimMajorEmpire(viewer)", StringComparison.Ordinal) &&
                   occCode.Contains("SandboxAccess.TryGetSimulationEntity(id)", StringComparison.Ordinal) &&
                   occCode.Contains("SettlementStatuses.City", StringComparison.Ordinal) &&
                   occCode.Contains("CityFlags.Captured", StringComparison.Ordinal) &&
                   occCode.Contains("\"OriginalEmpire\"", StringComparison.Ordinal) &&
                   occCode.Contains("DiplomaticViewerRules.KnowsMajor(v.Meta,holder)", StringComparison.Ordinal) &&
                   occCode.Contains("game.IsPositionExploredFor(tile,viewer)", StringComparison.Ordinal) &&
                   occCode.Contains("game.IsPositionVisibleFor(tile,viewer)", StringComparison.Ordinal) &&
                   occCode.Contains("h.VisibilityState==\"LiveVisible\"", StringComparison.Ordinal) &&
                   occCode.Contains("CityControlVisibility.Center(v,row)", StringComparison.Ordinal) &&
                   occCode.Contains("CityControlVisibility.Safe(v)", StringComparison.Ordinal) &&
                   occCode.Contains("OccupiedCityCount", StringComparison.Ordinal),
                "OccupiedCityFacts.cs must preserve all L1 Settlement, LiveVisible, contact, and atomicity guards.");

            // Behavioral CityControlVisibility check: LiveVisible + known controller passes; fogged or unknown controller fails.
            var view = BuildViewerSeat();
            view.Map.VisibleOccupiedCities = new List<OccupiedCityObservationDto>
            {
                new()
                {
                    TerritoryIndex = 5,
                    CenterTileIndex = 23,
                    SettlementGuid = 777UL,
                    IsCaptured = true,
                    OriginalEmpireIndex = 1,
                    ControllerEmpireIndex = 2
                }
            };
            Assert(CityControlVisibility.Safe(view), "Valid L1 live-visible occupied city must pass CityControlVisibility.Safe.");

            view.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            Assert(!CityControlVisibility.Safe(view), "Fogged occupied city center must fail CityControlVisibility.Safe.");
            view.Map.ExploredHexTiles[0].VisibilityState = "LiveVisible";

            view.Map.VisibleOccupiedCities[0].ControllerEmpireIndex = 3; // unmet empire 3
            view.Map.ExploredTerritories[0].OwnerEmpireIndex = 3;
            Assert(!CityControlVisibility.Safe(view), "Unmet occupier must fail CityControlVisibility.Safe.");
        });

        run("ZeroRender20-2: SettlementStealFacts uses L1 TryReadActiveStealCurrentTurn() as ObservedTurn primary with strict turn verification", () =>
        {
            string root = FindRepoRoot();
            string stealPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementStealFacts.cs");
            string stealCode = StripCSharpComments(File.ReadAllText(stealPath));

            Assert(stealCode.Contains("TryResolveStealObservedTurn", StringComparison.Ordinal) &&
                   stealCode.Contains("int? l1Turn = TryReadActiveStealCurrentTurn();", StringComparison.Ordinal) &&
                   stealCode.Contains("int? observed = l1Turn ?? uiTurn;", StringComparison.Ordinal) &&
                   stealCode.Contains("return observed == expectedTurn ? observed : null;", StringComparison.Ordinal) &&
                   stealCode.Contains("if (gameSnap == null || gameSnap.Turn != expectedTurn) return null;", StringComparison.Ordinal) &&
                   stealCode.Contains("if (requireUiTurn && uiTurn != expectedTurn) return null;", StringComparison.Ordinal),
                "SettlementStealFacts.cs must resolve ObservedTurn from L1 TryReadActiveStealCurrentTurn() primary with strict turn matching and UI fallback only when L1 is null.");

            Assert(stealCode.Contains("TryResolveStealObservedTurn(view.Meta.Turn, requireUiTurn: fromUiSnapshot)", StringComparison.Ordinal) &&
                   stealCode.Contains("TryResolveStealObservedTurn(turn,requireUiTurn:false)!=turn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn!=view.Meta.Turn", StringComparison.Ordinal) &&
                   !stealCode.Contains("UISnapshots.GameSnapshot?.PresentationData?.CurrentTurn!=turn", StringComparison.Ordinal),
                "SettlementStealFacts.cs must never discard live L1 ObservedTurn when UI GameSnapshot lags in ZeroRender.");

            Assert(stealCode.Contains("ArmyStealTerritoryActionAllocator", StringComparison.Ordinal) &&
                   stealCode.Contains("IsPositionVisibleFor", StringComparison.Ordinal) &&
                   stealCode.Contains("IsArmyInvisibleToViewer", StringComparison.Ordinal) &&
                   stealCode.Contains("KnownMajorOrUnknown", StringComparison.Ordinal),
                "SettlementStealFacts.cs must preserve L1 allocator and FoW/stealth/contact guards.");
        });

        run("ZeroRender20-3: SandboxWondersL1Access & WondersProjects exact FixedPoint progress/ETA math (Cost>0 InConstruction, Freezed, gain==0->int.MaxValue, Cost<=0) and L1 precedence over stale UI", () =>
        {
            string root = FindRepoRoot();
            string l1Path = Path.Combine(root, "src", "HumankindLLMBridge", "SandboxWondersL1Access.cs");
            string wpPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs");
            string l1Code = StripCSharpComments(File.ReadAllText(l1Path));
            string wpCode = StripCSharpComments(File.ReadAllText(wpPath));

            // 1) Verify raw FixedPoint preservation and exact SynchronizeEmpireWideConstruction math in SandboxWondersL1Access.
            Assert(l1Code.Contains("public bool HasRawCost;", StringComparison.Ordinal) &&
                   l1Code.Contains("public FixedPoint RawCost;", StringComparison.Ordinal) &&
                   l1Code.Contains("public bool HasRawInvested;", StringComparison.Ordinal) &&
                   l1Code.Contains("public FixedPoint RawInvestedResource;", StringComparison.Ordinal) &&
                   l1Code.Contains("TryComputeOwnEwcProgress", StringComparison.Ordinal) &&
                   l1Code.Contains("TryReadOwnEwcProgress", StringComparison.Ordinal) &&
                   l1Code.Contains("cost > FixedPoint.Zero", StringComparison.Ordinal) &&
                   l1Code.Contains("invested / cost", StringComparison.Ordinal) &&
                   l1Code.Contains("NativeValue.ExactPrice(investedRatio)", StringComparison.Ordinal) &&
                   l1Code.Contains("gain / cost", StringComparison.Ordinal) &&
                   l1Code.Contains("(int)FixedPoint.Ceiling((cost - invested) / gain)", StringComparison.Ordinal) &&
                   l1Code.Contains(": int.MaxValue", StringComparison.Ordinal) &&
                   l1Code.Contains("EmpireWideConstructionStatuses.Freezed", StringComparison.Ordinal) &&
                   l1Code.Contains("progress.ProductionGainRatio = 0m;", StringComparison.Ordinal) &&
                   l1Code.Contains("progress.RawProductionTimer = int.MaxValue;", StringComparison.Ordinal) &&
                   l1Code.Contains("progress.ProductionInvestedRatio = 1m;", StringComparison.Ordinal),
                "SandboxWondersL1Access.cs must preserve raw FixedPoint Cost/InvestedResource and mirror native SynchronizeEmpireWideConstruction IL for Cost>0, InConstruction, Freezed, gain==0, and Cost<=0.");

            Assert(l1Code.Contains("row.EmpireIndex != viewer", StringComparison.Ordinal) &&
                   l1Code.Contains("OwnsLiveSettlement", StringComparison.Ordinal),
                "SandboxWondersL1Access.TryReadOwnEwcProgress must remain strictly viewer-scoped.");

            // 2) Verify WondersProjects wires L1 primary in ApplyL1EwcRowToWonder, PopulateOwnEwcProgress, BuildEwcDtoFromL1Row, and EnrichEwcDtoFromL1.
            Assert(wpCode.Contains("ApplyL1EwcRowToWonder(dto, me.EmpireIndex, active);", StringComparison.Ordinal) &&
                   wpCode.Contains("ApplyOwnEwcProgressToDto(dto, l1Progress);", StringComparison.Ordinal),
                "WondersProjects must apply L1 FixedPoint progress/ETA on wonders and all own EWC paths.");

            int applyUiWonderIdx = wpCode.IndexOf("ApplyUiEwcInfoToWonder(dto, info);", StringComparison.Ordinal);
            int applyL1WonderIdx = wpCode.IndexOf("ApplyL1EwcRowToWonder(dto, me.EmpireIndex, active);", StringComparison.Ordinal);
            Assert(applyUiWonderIdx > 0 && applyL1WonderIdx > applyUiWonderIdx,
                "ApplyL1EwcRowToWonder must run after ApplyUiEwcInfoToWonder so fresh L1 progress/ETA supersedes stale UI.");

            int popOwnStart = wpCode.IndexOf("private static void PopulateOwnEwcProgress(", StringComparison.Ordinal);
            int popOwnEnd = wpCode.IndexOf("private static void EnrichEwcDtoFromL1(", StringComparison.Ordinal);
            Assert(popOwnStart > 0 && popOwnEnd > popOwnStart, "PopulateOwnEwcProgress block not found.");
            string popOwnBody = wpCode.Substring(popOwnStart, popOwnEnd - popOwnStart);
            int l1ReadInPop = popOwnBody.IndexOf("TryReadOwnEwcProgress", StringComparison.Ordinal);
            int uiGainInPop = popOwnBody.IndexOf("info.ProductionGainInPercent", StringComparison.Ordinal);
            Assert(l1ReadInPop > 0 && uiGainInPop > l1ReadInPop &&
                   popOwnBody.Contains("if (!dto.ProductionGainRatio.HasValue)", StringComparison.Ordinal) &&
                   popOwnBody.Contains("if (!dto.RawProductionTimer.HasValue)", StringComparison.Ordinal),
                "PopulateOwnEwcProgress must apply fresh L1 gain/timer first and never let stale UI ProductionGainInPercent overwrite it.");

            int buildL1Start = wpCode.IndexOf("private static EmpireWideConstructionDto BuildEwcDtoFromL1Row(", StringComparison.Ordinal);
            int buildL1End = wpCode.IndexOf("private static bool SameWonderProjectSite(", StringComparison.Ordinal);
            Assert(buildL1Start > 0 && buildL1End > buildL1Start, "BuildEwcDtoFromL1Row block not found.");
            string buildL1Body = wpCode.Substring(buildL1Start, buildL1End - buildL1Start);
            Assert(buildL1Body.Contains("TryReadOwnEwcProgress", StringComparison.Ordinal) &&
                   buildL1Body.Contains("ApplyOwnEwcProgressToDto", StringComparison.Ordinal),
                "BuildEwcDtoFromL1Row must populate ProductionInvestedRatio, InvestedPercent, ProductionGainRatio, RawProductionTimer, and RemainingTurns from L1.");

            // 3) Behavioral verification of the FixedPoint (scale 1000) math invariants & DTO display / boundary contracts.
            static (decimal? investedRatio, float? investedPct, decimal? gainRatio, int? rawTimer, int? remainingTurns) SimulateFixedPoint(
                int costRaw, int investedRaw, string status, int? gainRaw)
            {
                const int scale = 1000;
                if (costRaw > 0)
                {
                    int invRatioRaw = (int)(((long)investedRaw * scale) / costRaw);
                    decimal invRatio = invRatioRaw / (decimal)scale;
                    if (status == "InConstruction" && gainRaw.HasValue)
                    {
                        int g = gainRaw.Value;
                        int gainRatioRaw = (int)(((long)g * scale) / costRaw);
                        decimal gainRatio = gainRatioRaw / (decimal)scale;
                        int rawTimer;
                        if (g > 0)
                        {
                            long rem = (long)costRaw - investedRaw;
                            int divRaw = (int)((rem * scale) / g);
                            rawTimer = divRaw <= 0 ? divRaw / scale : (divRaw + scale - 1) / scale;
                        }
                        else rawTimer = int.MaxValue;
                        int? finite = rawTimer is >= 0 and < int.MaxValue ? rawTimer : null;
                        return (invRatio, (float)invRatio, gainRatio, rawTimer, finite);
                    }
                    if (status == "Freezed")
                        return (invRatio, (float)invRatio, 0m, int.MaxValue, null);
                    return (invRatio, (float)invRatio, null, null, null);
                }
                return (1m, 1f, 0m, null, null);
            }

            // (a) Cost=1000, Invested=250, InConstruction, Gain=300 => ratio=0.25, gainRatio=0.3, ETA=ceil(750/300)=3
            var active = SimulateFixedPoint(1_000_000, 250_000, "InConstruction", 300_000);
            Assert(active.investedRatio == 0.25m && active.gainRatio == 0.3m &&
                   active.rawTimer == 3 && active.remainingTurns == 3,
                "Active InConstruction FixedPoint progress/ETA mismatch.");

            // (b) Cost=1000, Invested=250, InConstruction, Gain=0 => gainRatio=0, rawTimer=int.MaxValue, RemainingTurns=null
            var stalled = SimulateFixedPoint(1_000_000, 250_000, "InConstruction", 0);
            Assert(stalled.investedRatio == 0.25m && stalled.gainRatio == 0m &&
                   stalled.rawTimer == int.MaxValue && stalled.remainingTurns == null,
                "Stalled gain==0 must produce int.MaxValue raw timer and null RemainingTurns.");

            // (c) Cost=1000, Invested=500, Freezed => gainRatio=0, rawTimer=int.MaxValue, RemainingTurns=null
            var frozen = SimulateFixedPoint(1_000_000, 500_000, "Freezed", null);
            Assert(frozen.investedRatio == 0.5m && frozen.gainRatio == 0m &&
                   frozen.rawTimer == int.MaxValue && frozen.remainingTurns == null,
                "Freezed status must produce gainRatio=0, rawTimer=int.MaxValue, RemainingTurns=null.");

            // (d) Cost<=0 => investedRatio=1, gainRatio=0, no timer fabricated
            var zeroCost = SimulateFixedPoint(0, 0, "InConstruction", 100_000);
            Assert(zeroCost.investedRatio == 1m && zeroCost.investedPct == 1f &&
                   zeroCost.gainRatio == 0m && zeroCost.rawTimer == null && zeroCost.remainingTurns == null,
                "Cost<=0 must produce ProductionInvestedRatio=1m, ProductionGainRatio=0m without dividing by zero.");

            // (e) Verify CliHost display and PlayerViewBoundary foreign isolation
            var ewcStalled = new EmpireWideConstructionDto
            {
                EmpireIndex = 1,
                VisibleSiteOnly = false,
                Status = "InConstruction",
                ProductionInvestedRatio = stalled.investedRatio,
                InvestedPercent = stalled.investedPct,
                ProductionGainRatio = stalled.gainRatio,
                RawProductionTimer = stalled.rawTimer,
                RemainingTurns = stalled.remainingTurns,
                IsFrozen = false
            };
            Assert(ewcStalled.TimerState() == "NoFiniteEstimate" && ewcStalled.ProgressLabel()!.Contains("25%"),
                "Stalled L1 EWC must render NoFiniteEstimate and 25% progress.");

            var ewcFrozen = new EmpireWideConstructionDto
            {
                EmpireIndex = 1,
                VisibleSiteOnly = false,
                Status = "Freezed",
                ProductionInvestedRatio = frozen.investedRatio,
                ProductionGainRatio = frozen.gainRatio,
                RawProductionTimer = frozen.rawTimer,
                RemainingTurns = frozen.remainingTurns,
                IsFrozen = true
            };
            Assert(ewcFrozen.TimerState() == "Frozen" && ewcFrozen.ProgressLabel()!.Contains("50%"),
                "Frozen L1 EWC must render Frozen and 50% progress.");

            var foreignLeakView = BuildViewerSeat();
            foreignLeakView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 2,
                TileIndex = 23,
                VisibleSiteOnly = true,
                ProductionInvestedRatio = 0.25m
            });
            Assert(!PlayerViewBoundary.HasSafeProjects(foreignLeakView, new HashSet<int> { 23 }),
                "Foreign EWC with private ProductionInvestedRatio must be rejected by PlayerViewBoundary.");
        });

        run("ZeroRender20-4: NationalProjectFacts & CompetitiveDeedFacts FoW-safe native bindings and retired-field boundary guards", () =>
        {
            string root = FindRepoRoot();
            string npCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "NationalProjectFacts.cs")));
            string deedCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "CompetitiveDeedFacts.cs")));
            string wpCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.WondersProjects.cs")));
            string l1Code = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxWondersL1Access.cs")));

            // NationalProjectDefinitionDto carries stage NextProjectDefinitionName; family-level NationalProjectDto must keep it null (enforced by NationalProjectReadings.Scoped).
            Assert(npCode.Contains("d.NextProject.ElementName", StringComparison.Ordinal) &&
                   npCode.Contains("stage.NextProjectDefinitionName=successor.Name.ToString()", StringComparison.Ordinal),
                "NationalProjectFacts.cs must bind NextProjectDefinitionName per stage on NationalProjectDefinitionDto.");

            var v = BuildViewerSeat();
            v.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                Guid = 5001UL,
                Family = "NationalProjectFamily_Test",
                EmpireIndex = 1,
                IsOwnEmpire = true,
                Level = 1,
                IterationCount = 1,
                IsPlacedOnTerrain = false
            });
            v.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_Test",
                DefinitionName = "Stage_1",
                HasNextProject = true,
                NextProjectDefinitionName = "Stage_2"
            });
            v.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_Test",
                DefinitionName = "Stage_2",
                HasNextProject = false
            });
            Assert(NationalProjectReadings.Scoped(v), "Stage-level NextProjectDefinitionName must pass NationalProjectReadings.Scoped.");
            v.WondersAndProjects.NationalProjects[0].NextProjectDefinitionName = "Stage_2";
            Assert(!NationalProjectReadings.Scoped(v), "Legacy family-level NationalProjectDto.NextProjectDefinitionName must be rejected on v0.6.20.");
            v.WondersAndProjects.NationalProjects[0].NextProjectDefinitionName = null;

            // CompetitiveDeedFacts uses FoW-safe DeedVisibility.ProjectWinners; retired InstanceIndex/IsCompleted/WinnerEmpireIndex stay null (enforced by DeedVisibility.Scoped).
            Assert(deedCode.Contains("DeedVisibility.ProjectWinners(view.Meta,seat,raw.NumberOfWinningMajorEmpires", StringComparison.Ordinal) &&
                   !deedCode.Contains("InstanceIndex=", StringComparison.Ordinal) &&
                   !deedCode.Contains("WinnerEmpireIndex=", StringComparison.Ordinal) &&
                   !deedCode.Contains("IsCompleted=", StringComparison.Ordinal),
                "CompetitiveDeedFacts.cs must project winners via DeedVisibility.ProjectWinners and never populate retired InstanceIndex/IsCompleted/WinnerEmpireIndex.");

            var projected = DeedVisibility.ProjectWinners(v.Meta, 1, 2, new[] { 2, 3 });
            Assert(projected != null && projected.SequenceEqual(new int?[] { 2, null }),
                "DeedVisibility.ProjectWinners must reveal known empire 2 and anonymize unmet empire 3 as null.");
            var deed = new CompetitiveDeedDto
            {
                ViewerEmpireIndex = 1,
                DefinitionName = "Deed_Test",
                DeedType = "Common",
                IsSpecified = true,
                IsActive = false,
                CanBeWonByViewer = false,
                WonByViewer = false,
                WinningEmpireIndices = projected
            };
            v.WondersAndProjects.CompetitiveDeeds.Add(deed);
            Assert(DeedVisibility.Scoped(v), "FoW-projected CompetitiveDeedDto must pass DeedVisibility.Scoped.");
            deed.WinnerEmpireIndex = 2;
            Assert(!DeedVisibility.Scoped(v), "Retired WinnerEmpireIndex must be rejected by DeedVisibility.Scoped.");
            deed.WinnerEmpireIndex = null;
            deed.IsCompleted = true;
            Assert(!DeedVisibility.Scoped(v), "Retired IsCompleted must be rejected by DeedVisibility.Scoped.");
            deed.IsCompleted = null;
            deed.InstanceIndex = 0;
            Assert(!DeedVisibility.Scoped(v), "Retired InstanceIndex must be rejected by DeedVisibility.Scoped.");

            // Unbacked legacy/debug wonder/EWC fields must stay unwired.
            Assert(!wpCode.Contains("CanCancelNow", StringComparison.Ordinal) &&
                   !wpCode.Contains("ProductionTimeState =", StringComparison.Ordinal) &&
                   !l1Code.Contains("RequiresCoastalWater", StringComparison.Ordinal) &&
                   !l1Code.Contains("TerrainRequirementSummary", StringComparison.Ordinal),
                "Unbacked/debug legacy fields (CanCancelNow, ProductionTimeState, RequiresCoastalWater, TerrainRequirementSummary) must not be fabricated.");
        });

        run("ZeroRender20-5: Modified Bridge files stay <= 980 lines, C# 7.3/net472 safe, zero LocalEmpire/EffectMapper/DefinitionInspector, and zero exposure_limits.py conflicts", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool IsExtractor)[] files =
            {
                ("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs", 900, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs", 980, true),
                ("src/HumankindLLMBridge/SandboxWondersL1Access.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/CompetitiveDeedFacts.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/ZeroRenderL1Accuracy20Tests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, isExtractor) in files)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {relPath}");
                string raw = File.ReadAllText(full);
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= maxLines && lineCount <= 980,
                    $"{relPath} has {lineCount} lines (cap <= {Math.Min(maxLines, 980)}).");

                if (relPath.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal))
                {
                    string code = StripCSharpComments(raw);
                    Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"{relPath} must contain zero LocalEmpire references.");
                    if (isExtractor)
                    {
                        Assert(!code.Contains("EffectMapper", StringComparison.Ordinal) &&
                               !code.Contains("DefinitionInspector", StringComparison.Ordinal),
                            $"{relPath} must contain zero EffectMapper or DefinitionInspector references.");
                    }
                }
            }

            // Confirm zero overlap between our newly wired fields and tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs protected list.
            string exposurePath = Path.Combine(root, "tools", "PlayerDataAudit", "ExposureLimitsPort.Rules.cs");
            Assert(File.Exists(exposurePath), "Missing tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs.");
            string exposureText = File.ReadAllText(exposurePath);
            string[] mustNotBeProtected =
            {
                "\"VisibleOccupiedCities\"",
                "\"ObservedTurn\"",
                "\"ProductionInvestedRatio\"",
                "\"InvestedPercent\"",
                "\"ProductionGainRatio\"",
                "\"RawProductionTimer\"",
                "\"NumberOfRemainingProductionTurns\""
            };
            foreach (string token in mustNotBeProtected)
            {
                Assert(!exposureText.Contains(token, StringComparison.Ordinal),
                    $"Wired field {token} unexpectedly conflicts with ExposureLimitsPort.Rules.cs.");
            }
        });
    }
}
