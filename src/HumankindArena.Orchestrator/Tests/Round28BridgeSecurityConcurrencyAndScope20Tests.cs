using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 28 Track 1 (Bridge Security, Concurrency, PlayerScope Whitelist, Exposure Limits,
/// Non-Blocking TurnBarrier Status &amp; Tactical Fast-Capture Parity) offline unit test suite.
/// </summary>
public static class Round28BridgeSecurityConcurrencyAndScope20Tests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int frame = 200)
    {
        const int width = 20;
        const int height = 10;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                EmpireGuid = 100UL + (ulong)seat,
                IsAlive = true,
                GameId = "r28-game",
                LoadId = "r28-load",
                Turn = 42,
                SandboxFrame = frame,
                BridgeVersion = "0.6.20",
                WorldWidth = width,
                WorldHeight = height,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = seat == 0 },
                    new() { EmpireIndex = 1, IsSelf = seat == 1 }
                }
            },
            Map = new MapVisionState
            {
                TotalWorldTiles = width * height,
                HexTilesIncluded = true,
                RawTileYieldsFilteredInBridge = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 3,
                        OwnerEmpireIndex = 1,
                        SettlementGuid = 7001UL,
                        SettlementCenterTileIndex = 25,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City"
                    },
                    new()
                    {
                        TerritoryIndex = 4,
                        OwnerEmpireIndex = 1,
                        SettlementGuid = 7002UL,
                        SettlementCenterTileIndex = 46,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City"
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 26, Column = 6, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 46, Column = 6, Row = 2, TerritoryIndex = 4, VisibilityState = "ExploredFogged" },
                    new() { TileIndex = 47, Column = 7, Row = 2, TerritoryIndex = 4, VisibilityState = "ExploredFogged" },
                    new() { TileIndex = 65, Column = 5, Row = 3, TerritoryIndex = 0, VisibilityState = "ExploredFogged" }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 5001UL,
                    Name = "HomeCity",
                    Status = "City",
                    TileIndex = 65,
                    MainTerritoryIndex = 0,
                    Districts = new List<DistrictCompleteState>
                    {
                        new() { DistrictGuid = 5101UL, TileIndex = 65, DistrictType = "Main" },
                        new() { DistrictGuid = 5102UL, TileIndex = 66, DistrictType = "Extension" }
                    }
                }
            },
            Military = new MilitaryCompleteState
            {
                AirportTileIndices = new List<int> { 25, 65 },
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 6001UL,
                        OwnerEmpireIndex = seat,
                        TileIndex = 25,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 6101UL, DefinitionName = "Unit_Spy" }
                        }
                    }
                },
                OwnSquadrons = new List<SquadronCompleteState>
                {
                    new()
                    {
                        SquadronGuid = 6201UL,
                        OwnerEmpireIndex = seat,
                        TileIndex = 65,
                        OwnRosterVerified = true,
                        UnitCount = 1,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 6211UL, DefinitionName = "Unit_Fighter" }
                        }
                    }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 8001UL,
                        OwnerEmpireIndex = 1,
                        TileIndex = 26
                    }
                },
                ActiveBattles = new List<BattleCompleteState>
                {
                    new()
                    {
                        BattleGuid = 9001UL,
                        AttackerEmpireIndex = seat,
                        DefenderEmpireIndex = 1,
                        BattleTileIndex = 26,
                        BattleState = "ContenderRound"
                    }
                },
                ActiveInfiltrations = new List<ActiveInfiltrationDto>()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                Grievances = new List<GrievanceDto>()
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                RecentNotifications = new List<TurnNotificationDto>()
            }
        };
    }

    public static void Register(Action<string, Action> run)
    {
        run("R28-1 (P0-1): InspectManipulatedStatusPreview closes covert third-party spy leak via active own ManipulateCity checks across before, L1 Current(), and after", () =>
        {
            var before = BuildBaseView(seat: 0, frame: 200);
            var after = BuildBaseView(seat: 0, frame: 202);

            // 1. Behavioral PlayerScope checks: visible foreign city 7001 with NO own ManipulateCity must fail
            Assert(CombatPreviewChecks.VisibleSettlement(before, 7001UL),
                "Setup precondition: 7001 must be a visible foreign settlement.");
            Assert(!CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Visible foreign city without own active ManipulateCity must fail HasActiveOwnManipulateCityOnSettlement.");

            // Unfinished setup ManipulateCity must fail (prevents probing third-party sabotage during setup)
            before.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 6001UL,
                ArmyEmpireIndex = 0,
                TileIndex = 25,
                InfiltrationType = "ManipulateCity",
                IsFinished = false,
                InfiltrationTurnsRemaining = 2,
                EffectTurnsRemaining = 5
            });
            Assert(!CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Unfinished ManipulateCity setup must NOT authorize manipulated_status inspection.");

            // Expired ManipulateCity (EffectTurnsRemaining == 0) must fail
            before.Military.ActiveInfiltrations[0].IsFinished = true;
            before.Military.ActiveInfiltrations[0].EffectTurnsRemaining = 0;
            Assert(!CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Expired ManipulateCity with EffectTurnsRemaining == 0 must fail.");

            // Wrong infiltration type (WatchCity) must fail
            before.Military.ActiveInfiltrations[0].InfiltrationType = "WatchCity";
            before.Military.ActiveInfiltrations[0].EffectTurnsRemaining = 4;
            Assert(!CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Non-ManipulateCity infiltration (WatchCity) must fail.");

            // Foreign empire infiltration row must fail
            before.Military.ActiveInfiltrations[0].InfiltrationType = "ManipulateCity";
            before.Military.ActiveInfiltrations[0].ArmyEmpireIndex = 2;
            Assert(!CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Foreign ArmyEmpireIndex infiltration must fail.");

            // Active own finished ManipulateCity on foreign city center tile (25) must pass
            before.Military.ActiveInfiltrations[0].ArmyEmpireIndex = 0;
            Assert(CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7001UL),
                "P0-1: Active own finished ManipulateCity on city center tile must pass.");

            // Active own finished ManipulateCity on non-center district tile (47 in territory 4 -> fogged city 7002) must pass
            before.Military.ActiveInfiltrations.Clear();
            before.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 6001UL,
                ArmyEmpireIndex = 0,
                TileIndex = 47,
                InfiltrationType = "ManipulateCity",
                IsFinished = true,
                EffectTurnsRemaining = 3
            });
            after.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
            {
                ArmyGuid = 6001UL,
                ArmyEmpireIndex = 0,
                TileIndex = 47,
                InfiltrationType = "ManipulateCity",
                IsFinished = true,
                EffectTurnsRemaining = 3
            });
            Assert(!CombatPreviewChecks.VisibleSettlement(before, 7002UL) &&
                   CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, 7002UL),
                "P0-1: Active own ManipulateCity on explored district tile of fogged settlement 7002 must pass.");

            var req = new NativeCombatQueryRequest
            {
                Viewer = 0,
                GameId = "r28-game",
                LoadId = "r28-load",
                Turn = 42,
                Kind = CombatPreviewChecks.ManipulatedStatusKind,
                SettlementGuid = 7002UL
            };
            var resp = new NativeCombatQueryResponse
            {
                Selection = req,
                SandboxFrame = 201,
                Succeeded = true,
                ManipulatedStatus = new ManipulatedStatusPreviewDto
                {
                    SettlementGuid = 7002UL,
                    Categories = new List<ManipulatedStatusCategoryDto>()
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, resp),
                "P0-1: SafeResponse must accept fogged foreign settlement with active own ManipulateCity.");
            after.Military.ActiveInfiltrations.Clear();
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, resp),
                "P0-1: SafeResponse must reject fogged foreign settlement once own ManipulateCity ends in after.");

            // 2. Static Bridge check: InspectManipulatedStatusPreview must strictly enforce L1 ManipulateCity for foreign cities
            string root = FindRepoRoot();
            string ext = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs");
            int helperIdx = ext.IndexOf("private static bool CombatPreviewHasActiveOwnManipulateCityL1(", StringComparison.Ordinal);
            int fnIdx = ext.IndexOf("private static NativeCombatQueryResponse InspectManipulatedStatusPreview(", StringComparison.Ordinal);
            Assert(helperIdx > 0 && fnIdx > helperIdx, "ManipulatedStatus helper/method boundaries not found.");
            string helperBody = ext.Substring(helperIdx, fnIdx - helperIdx);
            string fnBody = ext.Substring(fnIdx);

            Assert(helperBody.Contains("MilitaryL1Pools.TryGetInfiltrationInfoPool(out var l1Pool, out int l1Cap)", StringComparison.Ordinal) &&
                   helperBody.Contains("int frame0 = l1Pool.Frame;", StringComparison.Ordinal) &&
                   helperBody.Contains("info.PoolAllocationIndex == i", StringComparison.Ordinal) &&
                   helperBody.Contains("info.ArmyEmpireIndex == viewer", StringComparison.Ordinal) &&
                   helperBody.Contains("info.InfiltrationType == InfiltrationType.ManipulateCity", StringComparison.Ordinal) &&
                   helperBody.Contains("(ulong)info.SettlementGUID == settlementGuid", StringComparison.Ordinal) &&
                   helperBody.Contains("info.InfiltrationFinished", StringComparison.Ordinal) &&
                   helperBody.Contains("info.InfiltratedEffectTurnsRemaining > 0", StringComparison.Ordinal) &&
                   helperBody.Contains("return matched && l1Pool.Frame == frame0;", StringComparison.Ordinal),
                "P0-1: CombatPreviewHasActiveOwnManipulateCityL1 must strictly verify L1 InfiltrationInfoAllocator slot, viewer ownership, ManipulateCity type, SettlementGUID, active finished state, and frame0 stability.");

            Assert(!fnBody.Contains("CombatPreviewChecks.VisibleSettlement(", StringComparison.Ordinal) &&
                   !fnBody.Contains("IsPositionVisibleFor(", StringComparison.Ordinal) &&
                   fnBody.Contains("CombatPreviewChecks.OwnsSettlement(before, settlementGuid)", StringComparison.Ordinal) &&
                   fnBody.Contains("CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(before, settlementGuid)", StringComparison.Ordinal) &&
                   fnBody.Contains("if (ownerEmpireIndex == viewer)", StringComparison.Ordinal) &&
                   fnBody.Contains("return CombatPreviewHasActiveOwnManipulateCityL1(viewer, settlementGuid);", StringComparison.Ordinal) &&
                   fnBody.Contains("CombatPreviewChecks.OwnsSettlement(after, settlementGuid)", StringComparison.Ordinal) &&
                   fnBody.Contains("CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(after, settlementGuid)", StringComparison.Ordinal),
                "P0-1: InspectManipulatedStatusPreview must replace VisibleSettlement/IsPositionVisibleFor with strict own active ManipulateCity checks in before, Current() L1, and after.");
        });

        run("R28-2 (P0-2): SyncWorkItem uses TaskCompletionSource<bool> (RunContinuationsAsynchronously) with zero ManualResetEventSlim / Dispose / ObjectDisposedException", () =>
        {
            string root = FindRepoRoot();
            string late = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");

            Assert(!late.Contains("ManualResetEventSlim", StringComparison.Ordinal) &&
                   !late.Contains(".Dispose(", StringComparison.Ordinal) &&
                   !late.Contains("ObjectDisposedException", StringComparison.Ordinal) &&
                   late.Contains("internal TaskCompletionSource<bool> Done;", StringComparison.Ordinal) &&
                   late.Contains("new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)", StringComparison.Ordinal) &&
                   late.Contains("item.Done.Task.Wait(boundedWait)", StringComparison.Ordinal) &&
                   late.Contains("item.Done.Task.Wait();", StringComparison.Ordinal) &&
                   late.Contains("item.Done?.TrySetResult(true);", StringComparison.Ordinal) &&
                   late.Contains("item.Done.TrySetResult(true);", StringComparison.Ordinal),
                "P0-2: SnapshotSyncHook.LateUpdate.cs must replace ManualResetEventSlim with TaskCompletionSource<bool>(RunContinuationsAsynchronously), TrySetResult(true), and Task.Wait without Dispose.");

            // Behavioral stress check: concurrent timeout vs TrySetResult never throws ObjectDisposedException
            for (int iter = 0; iter < 100; iter++)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var producer = Task.Run(() =>
                {
                    if ((iter & 1) == 0) Thread.SpinWait(50);
                    tcs.TrySetResult(true);
                });
                bool completed = tcs.Task.Wait(1);
                if (!completed)
                    tcs.TrySetResult(true);
                producer.Wait();
                Assert(tcs.Task.IsCompletedSuccessfully && tcs.Task.Result,
                    "P0-2: TaskCompletionSource<bool> must complete cleanly under concurrent timeout/completion races.");
            }
        });

        run("R28-3 (P0-3): CloneWithoutHexes preserves RawTileYieldsFilteredInBridge while omitting VisibleOccupiedCities per CityControlVisibility.Safe", () =>
        {
            string root = FindRepoRoot();
            string sync = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            int start = sync.IndexOf("private static EmpireCompleteHumanView CloneWithoutHexes(", StringComparison.Ordinal);
            int end = sync.IndexOf("Patch_RunPostSynchronizationPasses", start, StringComparison.Ordinal);
            Assert(start > 0 && end > start, "CloneWithoutHexes bounds not found.");
            string cloneBody = sync.Substring(start, end - start);

            Assert(cloneBody.Contains("RawTileYieldsFilteredInBridge = src.Map.RawTileYieldsFilteredInBridge", StringComparison.Ordinal) &&
                   cloneBody.Contains("HexTilesIncluded = false", StringComparison.Ordinal) &&
                   !cloneBody.Contains("VisibleOccupiedCities", StringComparison.Ordinal),
                "P0-3: CloneWithoutHexes must copy RawTileYieldsFilteredInBridge and continue omitting VisibleOccupiedCities on HexTilesIncluded=false views.");

            // Behavioral invariant check: compact hex-free view with null VisibleOccupiedCities passes CityControlVisibility.Safe,
            // while non-null VisibleOccupiedCities on HexTilesIncluded=false fails CityControlVisibility.Safe.
            var compact = BuildBaseView(seat: 0, frame: 200);
            compact.Economy.CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0,
                Turn = 42,
                SandboxFrame = 200,
                ArmyCount = 1,
                SettlementCount = 1,
                CityCount = 1,
                OccupiedCityCount = 0,
                CapturedCityCount = 0
            };
            compact.Map.HexTilesIncluded = false;
            compact.Map.ExploredHexTiles = new List<HexTileCompleteState>();
            compact.Map.VisibleOccupiedCities = null;
            Assert(CityControlVisibility.Safe(compact) && compact.Map.RawTileYieldsFilteredInBridge == true,
                "P0-3: Hex-free clone with RawTileYieldsFilteredInBridge=true and null VisibleOccupiedCities must pass CityControlVisibility.Safe.");
            compact.Map.VisibleOccupiedCities = new List<OccupiedCityObservationDto>();
            Assert(!CityControlVisibility.Safe(compact),
                "P0-3: Non-null VisibleOccupiedCities on HexTilesIncluded=false must be rejected by CityControlVisibility.Safe.");
        });

        run("R28-4 (P0-4): SocietyVisibility.KnownEntity accepts own districts/squadrons/units, explored foreign settlements, visible foreign armies & active battles while rejecting fogged/unknown GUIDs", () =>
        {
            var view = BuildBaseView(seat: 0, frame: 200);

            // Positive whitelist matches (all GUIDs already serialized in view)
            Assert(SocietyVisibility.KnownEntity(view, 5001UL), "Own settlement GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 5101UL), "Own main district GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 5102UL), "Own extension district GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 6001UL), "Own army GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 6101UL), "Own army unit GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 6201UL), "Own squadron GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 6211UL), "Own squadron unit GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 7001UL), "Explored foreign settlement GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 7002UL), "Explored fogged foreign settlement GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 8001UL), "Visible foreign army GUID must match KnownEntity.");
            Assert(SocietyVisibility.KnownEntity(view, 9001UL), "Visible active battle GUID must match KnownEntity.");

            // Negative / anti-leak checks
            Assert(!SocietyVisibility.KnownEntity(view, 0UL), "Zero GUID must fail KnownEntity.");
            Assert(!SocietyVisibility.KnownEntity(view, 999999UL), "Fogged/unknown entity GUID must fail KnownEntity.");

            // Foreign-owned squadron accidentally injected into OwnSquadrons must NOT match
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 6299UL,
                OwnerEmpireIndex = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 6298UL } }
            });
            Assert(!SocietyVisibility.KnownEntity(view, 6299UL) && !SocietyVisibility.KnownEntity(view, 6298UL),
                "Squadron/unit with OwnerEmpireIndex != viewer must fail KnownEntity.");

            // GrievanceDto integration with SocietyVisibility.Matches and SocietyVisibility.Project
            view.Diplomacy.Grievances = new List<GrievanceDto>
            {
                new() { Index = 1, OffenderEmpireIndex = 1, AggrievedEmpireIndex = 0, TargetEntityGuid = 5102UL },
                new() { Index = 2, OffenderEmpireIndex = 1, AggrievedEmpireIndex = 0, TargetEntityGuid = 6201UL },
                new() { Index = 3, OffenderEmpireIndex = 1, AggrievedEmpireIndex = 0, TargetEntityGuid = 7001UL },
                new() { Index = 4, OffenderEmpireIndex = 1, AggrievedEmpireIndex = 0, TargetEntityGuid = 8001UL },
                new() { Index = 5, OffenderEmpireIndex = 1, AggrievedEmpireIndex = 0, TargetEntityGuid = 9001UL }
            };
            Assert(SocietyVisibility.Matches(view),
                "P0-4: Grievances targeting own districts/squadrons, explored settlements, visible foreign armies, and visible battles must pass SocietyVisibility.Matches.");

            view.Diplomacy.Grievances.Add(new GrievanceDto
            {
                Index = 6,
                OffenderEmpireIndex = 1,
                AggrievedEmpireIndex = 0,
                TargetEntityGuid = 888888UL
            });
            Assert(!SocietyVisibility.Matches(view),
                "P0-4: Grievance carrying unknown fogged TargetEntityGuid must fail SocietyVisibility.Matches.");
            SocietyVisibility.Project(view);
            Assert(view.Diplomacy.Grievances[5].TargetEntityGuid == null &&
                   view.Diplomacy.Grievances[0].TargetEntityGuid == 5102UL &&
                   view.Diplomacy.Grievances[4].TargetEntityGuid == 9001UL &&
                   SocietyVisibility.Matches(view),
                "P0-4: SocietyVisibility.Project must null stale unknown grievance TargetEntityGuid while preserving known entity GUIDs.");
        });

        run("R28-5 (P1-1): DiplomaticPropositionDto.TurnRefused registered as UnwrittenNativeMember with IL documentation", () =>
        {
            string root = FindRepoRoot();
            string limitsCs = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "ExposureLimitsPort.Rules.cs"));
            string diploFactsRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyRelationFacts.cs"));

            Assert(limitsCs.Contains("new ExposureRule(\"UnwrittenNativeMember\", \"DiplomaticPropositionDto\", \"TurnRefused\",", StringComparison.Ordinal) &&
                   limitsCs.Contains("\"src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs\"", StringComparison.Ordinal),
                "P1-1: ExposureLimitsPort.Rules.cs must register DiplomaticPropositionDto.TurnRefused as UnwrittenNativeMember citing DiplomacyRelationFacts.cs.");
            Assert(diploFactsRaw.Contains("DiplomaticPropositionInfo::TurnWhenRefused", StringComparison.Ordinal) &&
                   diploFactsRaw.Contains("Amplitude.Mercury.Firstpass.dll", StringComparison.Ordinal),
                "P1-1: DiplomacyRelationFacts.cs must document the IL-proven -1 TurnWhenRefused behavior.");
        });

        run("R28-6 (P1-2): Pre-capture and post-capture DrainSyncWorkItemsOnSandboxThread(true) eliminate 450ms capture starvation", () =>
        {
            string root = FindRepoRoot();
            string late = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");
            int dispatchIdx = late.IndexOf("private static void RunLateUpdateSyncDispatch(", StringComparison.Ordinal);
            int prefixIdx = late.IndexOf("private static void RunLateUpdateCallerHeldSyncWork(", dispatchIdx, StringComparison.Ordinal);
            Assert(dispatchIdx > 0 && prefixIdx > dispatchIdx, "RunLateUpdateSyncDispatch bounds not found.");
            string dispatchBody = late.Substring(dispatchIdx, prefixIdx - dispatchIdx);

            int lateFirstDrain = dispatchBody.IndexOf("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal);
            int lateLastDrain = dispatchBody.LastIndexOf("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal);
            int lateCapture = dispatchBody.IndexOf("CaptureAllInsideSafeBoundary(", StringComparison.Ordinal);
            int lateSingle = dispatchBody.IndexOf("ProcessPendingSingleSeatOnSyncThread(", StringComparison.Ordinal);
            Assert(lateFirstDrain > 0 && lateCapture > lateFirstDrain && lateSingle > lateCapture && lateLastDrain > lateSingle,
                "P1-2: RunLateUpdateSyncDispatch must drain pending sync work BOTH before captures and after captures.");

            string sync = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            int patchIdx = sync.IndexOf("Patch_RunPostSynchronizationPasses", StringComparison.Ordinal);
            Assert(patchIdx > 0, "Patch_RunPostSynchronizationPasses not found.");
            string patchBody = sync.Substring(patchIdx);

            int postFirstDrain = patchBody.IndexOf("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal);
            int postLastDrain = patchBody.LastIndexOf("DrainSyncWorkItemsOnSandboxThread(true);", StringComparison.Ordinal);
            int postCapture = patchBody.IndexOf("CaptureAllInsideSafeBoundary(", StringComparison.Ordinal);
            int postSingle = patchBody.IndexOf("ProcessPendingSingleSeatOnSyncThread(", StringComparison.Ordinal);
            Assert(postFirstDrain > 0 && postCapture > postFirstDrain && postSingle > postCapture && postLastDrain > postSingle,
                "P1-2: Patch_RunPostSynchronizationPasses must drain pending sync work BOTH before captures and after captures.");
        });

        run("R28-7 (P1-3): LlmTurnBarrierController.GetStatus guards AISnapshots.Game and L1 turn-flag reads with non-blocking Monitor.TryEnter(apiMutex, 50) after releasing BarrierLock", () =>
        {
            string root = FindRepoRoot();
            string barrier = ReadCode(root, "src", "HumankindLLMBridge", "LlmTurnBarrierController.cs");
            int gsStart = barrier.IndexOf("public static TurnBarrierStatusDto GetStatus()", StringComparison.Ordinal);
            int gsEnd = barrier.IndexOf("[HarmonyPatch(typeof(AIPlayer)", gsStart, StringComparison.Ordinal);
            Assert(gsStart > 0 && gsEnd > gsStart, "GetStatus bounds not found.");
            string gsBody = barrier.Substring(gsStart, gsEnd - gsStart);

            int lockStart = gsBody.IndexOf("lock (BarrierLock)", StringComparison.Ordinal);
            int braceOpen = gsBody.IndexOf('{', lockStart);
            int depth = 0;
            int lockEnd = -1;
            for (int i = braceOpen; i < gsBody.Length; i++)
            {
                if (gsBody[i] == '{') depth++;
                else if (gsBody[i] == '}' && --depth == 0) { lockEnd = i; break; }
            }
            Assert(lockStart > 0 && lockEnd > braceOpen, "Failed to bound lock (BarrierLock) in GetStatus.");

            string beforeLock = gsBody.Substring(0, lockStart);
            string insideLock = gsBody.Substring(braceOpen, lockEnd - braceOpen + 1);
            string afterLock = gsBody.Substring(lockEnd + 1);

            Assert(!beforeLock.Contains("AISnapshots.Game", StringComparison.Ordinal) &&
                   !insideLock.Contains("Monitor.TryEnter", StringComparison.Ordinal) &&
                   !insideLock.Contains("GetAiApiMutex", StringComparison.Ordinal) &&
                   !insideLock.Contains("EndGameL1Scoreboard", StringComparison.Ordinal),
                "P1-3: GetStatus must never read AISnapshots.Game before locking apiMutex and must never acquire apiMutex inside BarrierLock.");

            int tryEnterIdx = afterLock.IndexOf("Monitor.TryEnter(apiMutex, MutexWaitMs, ref mutexTaken)", StringComparison.Ordinal);
            int snapIdx = afterLock.IndexOf("AISnapshots.Game", StringComparison.Ordinal);
            int l1Idx = afterLock.IndexOf("EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags)", StringComparison.Ordinal);
            int exitIdx = afterLock.IndexOf("Monitor.Exit(apiMutex);", StringComparison.Ordinal);
            int waitIdx = afterLock.IndexOf("HumankindLLMBridge.ManualBattleWait.Status(scope, trackedTurnCopy, tacticalWaitEnabledCopy)", StringComparison.Ordinal);
            Assert(tryEnterIdx > 0 && snapIdx > tryEnterIdx && l1Idx > snapIdx && exitIdx > l1Idx && waitIdx > exitIdx &&
                   afterLock.Contains("ReferenceEquals(apiMutex, SandboxAccess.GetAiApiMutex())", StringComparison.Ordinal),
                "P1-3: GetStatus must wrap AISnapshots.Game + EndGameL1Scoreboard reads in Monitor.TryEnter(apiMutex, MutexWaitMs, ref mutexTaken) with ReferenceEquals validation and finally Monitor.Exit, leaving ManualBattleWait.Status outside both locks.");
        });

        run("R28-8 (P1-4): BattleScopeExtraction.EnrichBattleScopeViewerFacts binds withdrawal facts while preserving tactical fast-capture isolation", () =>
        {
            string root = FindRepoRoot();
            string scope = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "BattleScopeExtraction.cs");
            int enrichIdx = scope.IndexOf("private static void EnrichBattleScopeViewerFacts(", StringComparison.Ordinal);
            Assert(enrichIdx > 0, "EnrichBattleScopeViewerFacts not found.");
            string enrichBody = scope.Substring(enrichIdx);

            int roleIdx = enrichBody.IndexOf("battleDto.ViewerTurn.ViewerRole =", StringComparison.Ordinal);
            int bindIdx = enrichBody.IndexOf("BattleReportL1Reader.BindWithdrawal(battleDto, l1Snapshot.LiveBattle, me.EmpireIndex);", StringComparison.Ordinal);
            int fieldIdx = enrichBody.IndexOf("ReadVisibleBattlefield(", StringComparison.Ordinal);
            Assert(roleIdx > 0 && bindIdx > roleIdx && fieldIdx > bindIdx,
                "P1-4: EnrichBattleScopeViewerFacts must invoke BattleReportL1Reader.BindWithdrawal after ViewerRole and before ReadVisibleBattlefield.");
            Assert(!scope.Contains("ParticipantSupport.Fill", StringComparison.Ordinal) &&
                   !scope.Contains("FillBattleReinforcements", StringComparison.Ordinal),
                "P1-4: BattleScopeExtraction must preserve TacticalFastCapture20Tests isolation by omitting external supports and reinforcements.");
        });

        run("R28-9 (P1-5): InspectUseAirportPreview redacts fogged arrival ForeignArmyOnTop/BattleOnTop and InspectRansackTradeNodePreview nulls diplomatic morale for unmet target empire", () =>
        {
            var before = BuildBaseView(seat: 0, frame: 200);
            var after = BuildBaseView(seat: 0, frame: 202);

            // 1. Behavioral UseAirport SafeResponse anti-leak on fogged own airport tile 65
            var airReq = new NativeCombatQueryRequest
            {
                Viewer = 0,
                GameId = "r28-game",
                LoadId = "r28-load",
                Turn = 42,
                Kind = CombatPreviewChecks.UseAirportKind,
                ArmyGuid = 6001UL,
                DepartureTileIndex = 25,
                ArrivalTileIndex = 65 // ExploredFogged own airport
            };
            NativeCombatQueryResponse MakeAirResp(string arrFlags, bool canUse) => new()
            {
                Selection = airReq,
                SandboxFrame = 201,
                Succeeded = true,
                UseAirport = new UseAirportPreviewDto
                {
                    ArmyGuid = 6001UL,
                    DepartureTileIndex = 25,
                    ArrivalTileIndex = 65,
                    IsArrivalAirport = true,
                    DepartureFailureFlags = "None",
                    ArrivalFailureFlags = arrFlags,
                    CanUse = canUse
                }
            };

            Assert(!CombatPreviewChecks.SafeResponse(before, after, airReq, MakeAirResp("ForeignArmyOnTop", false)),
                "P1-5: Fogged arrival airport leaking ForeignArmyOnTop must fail SafeResponse.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, airReq, MakeAirResp("BattleOnTop", false)),
                "P1-5: Fogged arrival airport leaking BattleOnTop must fail SafeResponse.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, airReq, MakeAirResp("DistrictDamaged, ForeignArmyOnTop", false)),
                "P1-5: Fogged arrival airport leaking combined ForeignArmyOnTop must fail SafeResponse.");
            Assert(CombatPreviewChecks.SafeResponse(before, after, airReq, MakeAirResp("DistrictDamaged", false)),
                "P1-5: Fogged arrival airport with non-occupancy flag (DistrictDamaged) must pass SafeResponse.");
            Assert(CombatPreviewChecks.SafeResponse(before, after, airReq, MakeAirResp("None", true)),
                "P1-5: Fogged arrival airport with redacted None must pass SafeResponse.");

            // Live-visible arrival airport tile 25 MAY legitimately report ForeignArmyOnTop / BattleOnTop
            airReq.DepartureTileIndex = 65;
            airReq.ArrivalTileIndex = 25;
            var visAirResp = new NativeCombatQueryResponse
            {
                Selection = airReq,
                SandboxFrame = 201,
                Succeeded = true,
                UseAirport = new UseAirportPreviewDto
                {
                    ArmyGuid = 6001UL,
                    DepartureTileIndex = 65,
                    ArrivalTileIndex = 25,
                    IsArrivalAirport = true,
                    DepartureFailureFlags = "None",
                    ArrivalFailureFlags = "ForeignArmyOnTop",
                    CanUse = false
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(before, after, airReq, visAirResp),
                "P1-5: Live-visible arrival airport reporting ForeignArmyOnTop must pass SafeResponse.");

            // 2. Static checks on CombatAndAirPreviews.cs & CombatAndAirPreviews.Extended.cs
            string root = FindRepoRoot();
            string airCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs");
            int airStart = airCode.IndexOf("private static NativeCombatQueryResponse InspectUseAirportPreview(", StringComparison.Ordinal);
            int airEnd = airCode.IndexOf("private static NativeCombatQueryResponse InspectRansackTargetsPreview(", airStart, StringComparison.Ordinal);
            Assert(airStart > 0 && airEnd > airStart, "InspectUseAirportPreview bounds not found.");
            string airBody = airCode.Substring(airStart, airEnd - airStart);

            Assert(airBody.Contains("bool arrVisible = CombatPreviewChecks.VisibleTile(before, arrivalTile) &&", StringComparison.Ordinal) &&
                   airBody.Contains("CombatPreviewChecks.VisibleTile(after, arrivalTile);", StringComparison.Ordinal) &&
                   airBody.Contains("AvailableAirportFailureFlags.ForeignArmyOnTop", StringComparison.Ordinal) &&
                   airBody.Contains("AvailableAirportFailureFlags.BattleOnTop", StringComparison.Ordinal) &&
                   airBody.Contains("effectiveArrivalFailures &= ~hiddenOccupancyMask;", StringComparison.Ordinal) &&
                   airBody.Contains("NativeFlags.Describe(effectiveArrivalFailures)", StringComparison.Ordinal) &&
                   airBody.Contains("effectiveArrivalFailures == AvailableAirportFailureFlags.None", StringComparison.Ordinal),
                "P1-5: InspectUseAirportPreview must redact ForeignArmyOnTop/BattleOnTop into effectiveArrivalFailures when !arrVisible and derive BOTH ArrivalFailureFlags and CanUse from effectiveArrivalFailures.");

            string extCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs");
            int rtnStart = extCode.IndexOf("private static NativeCombatQueryResponse InspectRansackTradeNodePreview(", StringComparison.Ordinal);
            int rtnEnd = extCode.IndexOf("private static NativeCombatQueryResponse InspectStealTargetPreview(", rtnStart, StringComparison.Ordinal);
            Assert(rtnStart > 0 && rtnEnd > rtnStart, "InspectRansackTradeNodePreview bounds not found.");
            string rtnBody = extCode.Substring(rtnStart, rtnEnd - rtnStart);

            Assert(rtnBody.Contains("bool redactUnmetTargetDiplomacy = req.TargetEmpireIndex >= 0 && !safeTargetEmpire.HasValue;", StringComparison.Ordinal) &&
                   rtnBody.Contains("dto.DiplomaticMoralGainForInitiatorExact = redactUnmetTargetDiplomacy", StringComparison.Ordinal) &&
                   rtnBody.Contains("dto.DiplomaticMoralGainForTargetExact = redactUnmetTargetDiplomacy", StringComparison.Ordinal),
                "P1-5: InspectRansackTradeNodePreview must null DiplomaticMoralGainForInitiatorExact and DiplomaticMoralGainForTargetExact when TargetEmpireIndex >= 0 is unmet.");
        });

        run("R28-10 (Hygiene): Strict C# 7.3, line caps <= 960, zero LocalEmpire / EffectMapper / sk- secrets across all R28 Track 1 files", () =>
        {
            string root = FindRepoRoot();
            var strictNet472Files = new (string Rel, int Cap)[]
            {
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 960),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 960),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 960),
                ("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs", 960),
                ("src/HumankindLLMBridge/LlmTurnBarrierController.cs", 960),
                ("src/HumankindLLMBridge/Extractors/BattleScopeExtraction.cs", 960),
                ("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250),
                ("src/PlayerScope/BridgeGuard/SocietyVisibility.cs", 960),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs", 960),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs", 960)
            };

            foreach (var (rel, cap) in strictNet472Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R28 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain sk- secrets.");
                Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                       !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{"),
                    $"Bridge/BridgeGuard file {rel} must obey strict C# 7.3 / net472 syntax.");
            }
        });
    }
}
