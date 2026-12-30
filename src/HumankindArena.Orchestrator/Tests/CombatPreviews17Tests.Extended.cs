using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class CombatPreviews17Tests
{
    private const int FullyVisibleTerritoryIndex = 4;
    private const int FullyVisibleTile1 = 41; // (1,2) LiveVisible
    private const int FullyVisibleTile2 = 42; // (2,2) LiveVisible
    private const ulong VisibleForeignSettlementGuid = 992UL;
    private const ulong FoggedForeignSettlementGuid = 993UL;

    private static void RunExtendedTests()
    {
        TestExtendedSelectorParsing();
        TestExtendedOwnershipAndFowChecks();
        TestExtendedFormattingAndEndToEndReadAsync();
    }

    private static EmpireCompleteHumanView BuildExtendedCombatView(int frame = BaseFrame)
    {
        var view = BuildCombatView(frame);

        var terr3 = view.Map.ExploredTerritories[0];
        terr3.TotalTileCount = 3; // Only 1 of 3 tiles (LiveVisibleTile) is LiveVisible; 2 are Detected.
        terr3.SettlementGuid = FoggedForeignSettlementGuid;
        terr3.SettlementCenterTileIndex = FoggedNonAirportTile;

        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = FullyVisibleTerritoryIndex,
            OwnerEmpireIndex = 1,
            TotalTileCount = 2,
            SettlementGuid = VisibleForeignSettlementGuid,
            SettlementCenterTileIndex = FullyVisibleTile1
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FullyVisibleTile1,
            Column = FullyVisibleTile1 % WorldWidth,
            Row = FullyVisibleTile1 / WorldWidth,
            TerritoryIndex = FullyVisibleTerritoryIndex,
            VisibilityState = "LiveVisible"
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FullyVisibleTile2,
            Column = FullyVisibleTile2 % WorldWidth,
            Row = FullyVisibleTile2 / WorldWidth,
            TerritoryIndex = FullyVisibleTerritoryIndex,
            VisibilityState = "LiveVisible"
        });

        view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
        {
            AllocationVerified = true,
            StealerEmpireIndex = Seat,
            TileIndex = LiveVisibleTile,
            Column = LiveVisibleTile % WorldWidth,
            Row = LiveVisibleTile / WorldWidth,
            SetupRemainingTurns = 0,
            IsStealing = true
        });

        return view;
    }

    private static void TestExtendedSelectorParsing()
    {
        // 12. anti_air:<territoryIndex>[:<empireId>]
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "anti_air:3", out var r12a) &&
               r12a != null && r12a.Kind == CombatPreviewChecks.AntiAirKind &&
               r12a.TerritoryIndex == 3 && !r12a.EmpireIndex.HasValue,
            "Failed to parse anti_air:3.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "anti_air:0", out var r12z) &&
               r12z != null && r12z.TerritoryIndex == 0 && !r12z.EmpireIndex.HasValue,
            "Failed to parse anti_air:0.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "anti_air:4:1", out var r12b) &&
               r12b != null && r12b.Kind == CombatPreviewChecks.AntiAirKind &&
               r12b.TerritoryIndex == 4 && r12b.EmpireIndex == 1,
            "Failed to parse anti_air:4:1.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "anti_air:4:0", out var r12c) &&
               r12c != null && r12c.TerritoryIndex == 4 && r12c.EmpireIndex == 0,
            "Failed to parse anti_air:4:0.");

        // 13. ransack_trade:<tileIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:25", out var r13a) &&
               r13a != null && r13a.Kind == CombatPreviewChecks.RansackTradeNodeKind && r13a.TileIndex == 25,
            "Failed to parse ransack_trade:25.");
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:0", out var r13z) &&
               r13z != null && r13z.TileIndex == 0,
            "Failed to parse ransack_trade:0.");

        // 14. steal_target:<armyId>:<territoryIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "steal_target:501:3", out var r14) &&
               r14 != null && r14.Kind == CombatPreviewChecks.StealTargetKind &&
               r14.ArmyGuid == 501UL && r14.TerritoryIndex == 3,
            "Failed to parse steal_target:501:3.");

        // 15. leech:<armyId>:<territoryIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "leech:501:3", out var r15) &&
               r15 != null && r15.Kind == CombatPreviewChecks.LeechTargetsKind &&
               r15.ArmyGuid == 501UL && r15.TerritoryIndex == 3,
            "Failed to parse leech:501:3.");

        // 16. stealing_trade:<infoIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealing_trade:0", out var r16) &&
               r16 != null && r16.Kind == CombatPreviewChecks.StealingTradeKind && r16.StealingTradeInfoIndex == 0,
            "Failed to parse stealing_trade:0.");

        // 17. manipulated:<cityId>
        Assert(LiveCombatPreviewPanel.TryParseSelector("military", "manipulated:791", out var r17) &&
               r17 != null && r17.Kind == CombatPreviewChecks.ManipulatedStatusKind && r17.SettlementGuid == 791UL,
            "Failed to parse manipulated:791.");

        // 18. territories stealth_breakdown:<territoryIndex>
        Assert(LiveCombatPreviewPanel.TryParseSelector("territories", "stealth_breakdown:3", out var r18a) &&
               r18a != null && r18a.Kind == CombatPreviewChecks.TerritoryStealthBreakdownKind && r18a.TerritoryIndex == 3,
            "Failed to parse territories stealth_breakdown:3.");
        Assert(LiveCombatPreviewPanel.TryParseSelector(" TERRITORIES ", " Stealth_Breakdown:0 ", out var r18z) &&
               r18z != null && r18z.Kind == CombatPreviewChecks.TerritoryStealthBreakdownKind && r18z.TerritoryIndex == 0,
            "Territory index 0 must be valid for territories stealth_breakdown.");

        (string? Tab, string? Target)[] invalidCases =
        {
            ("territories", "anti_air:3"),
            ("military", "anti_air:-1"),
            ("military", "anti_air:3:-1"),
            ("military", "anti_air:3:1:extra"),
            ("territories", "ransack_trade:25"),
            ("military", "ransack_trade:-1"),
            ("military", "ransack_trade:25:1"),
            ("territories", "steal_target:501:3"),
            ("military", "steal_target:0:3"),
            ("military", "steal_target:501:-1"),
            ("military", "steal_target:501"),
            ("territories", "leech:501:3"),
            ("military", "leech:0:3"),
            ("military", "leech:501:-1"),
            ("military", "leech:501"),
            ("territories", "stealing_trade:0"),
            ("military", "stealing_trade:-1"),
            ("military", "stealing_trade:0:extra"),
            ("territories", "manipulated:791"),
            ("military", "manipulated:0"),
            ("military", "manipulated:abc"),
            ("military", "manipulated:791:extra"),
            ("military", "stealth_breakdown:3"),
            ("territories", "stealth_breakdown:-1"),
            ("territories", "stealth_breakdown:3:extra"),
            ("diplomacy", "stealth_breakdown:3")
        };

        foreach (var (tab, target) in invalidCases)
        {
            bool parsed = LiveCombatPreviewPanel.TryParseSelector(tab, target, out var bad);
            Assert(!parsed && bad == null,
                $"Extended selector ({tab ?? "<null>"}, {target ?? "<null>"}) must not parse.");
        }
    }

    private static void TestExtendedOwnershipAndFowChecks()
    {
        var before = BuildExtendedCombatView(frame: BaseFrame);
        var after = BuildExtendedCombatView(frame: BaseFrame + 2);

        // New helper predicates
        Assert(CombatPreviewChecks.TerritoryFullyLiveVisible(before, FullyVisibleTerritoryIndex),
            "Territory 4 (2/2 LiveVisible tiles) must pass TerritoryFullyLiveVisible.");
        Assert(!CombatPreviewChecks.TerritoryFullyLiveVisible(before, ExploredTerritoryIndex),
            "Territory 3 (1/3 LiveVisible tiles) must fail TerritoryFullyLiveVisible.");
        Assert(!CombatPreviewChecks.TerritoryFullyLiveVisible(before, UnexploredTerritoryIndex),
            "Unexplored territory must fail TerritoryFullyLiveVisible.");

        Assert(CombatPreviewChecks.CanInspectAntiAir(before, Seat, ExploredTerritoryIndex),
            "Own anti_air on partially fogged explored territory must be allowed.");
        Assert(!CombatPreviewChecks.CanInspectAntiAir(before, 1, ExploredTerritoryIndex),
            "Enemy anti_air on partially fogged territory must be rejected.");
        Assert(CombatPreviewChecks.CanInspectAntiAir(before, 1, FullyVisibleTerritoryIndex),
            "Known enemy anti_air on fully live-visible territory must be allowed.");
        Assert(!CombatPreviewChecks.CanInspectAntiAir(before, 2, FullyVisibleTerritoryIndex),
            "Unmet enemy anti_air must be rejected even on fully live-visible territory.");

        Assert(CombatPreviewChecks.VisibleSettlement(before, OwnSettlementGuid),
            "Own settlement must pass VisibleSettlement.");
        Assert(CombatPreviewChecks.VisibleSettlement(before, VisibleForeignSettlementGuid),
            "Visible foreign settlement must pass VisibleSettlement.");
        Assert(!CombatPreviewChecks.VisibleSettlement(before, FoggedForeignSettlementGuid),
            "Fogged foreign settlement must fail VisibleSettlement.");
        Assert(!CombatPreviewChecks.VisibleSettlement(before, ForeignSettlementGuid),
            "Unknown foreign settlement must fail VisibleSettlement.");

        Assert(CombatPreviewChecks.HasActiveTradeTheft(before, LiveVisibleTile),
            "Verified active own trade theft must pass HasActiveTradeTheft.");
        Assert(!CombatPreviewChecks.HasActiveTradeTheft(before, FoggedNonAirportTile),
            "Tile without own trade theft must fail HasActiveTradeTheft.");

        // SameRequest must compare new fields
        var eqA = BindReq(CombatPreviewChecks.AntiAirKind);
        eqA.TerritoryIndex = FullyVisibleTerritoryIndex;
        eqA.EmpireIndex = 1;
        var eqB = BindReq(CombatPreviewChecks.AntiAirKind);
        eqB.TerritoryIndex = FullyVisibleTerritoryIndex;
        eqB.EmpireIndex = 2;
        Assert(!CombatPreviewChecks.SameRequest(eqA, eqB), "SameRequest must distinguish EmpireIndex.");

        var eqC = BindReq(CombatPreviewChecks.StealingTradeKind);
        eqC.StealingTradeInfoIndex = 0;
        var eqD = BindReq(CombatPreviewChecks.StealingTradeKind);
        eqD.StealingTradeInfoIndex = 1;
        Assert(!CombatPreviewChecks.SameRequest(eqC, eqD), "SameRequest must distinguish StealingTradeInfoIndex.");

        var eqE = BindReq(CombatPreviewChecks.ManipulatedStatusKind);
        eqE.SettlementGuid = OwnSettlementGuid;
        var eqF = BindReq(CombatPreviewChecks.ManipulatedStatusKind);
        eqF.SettlementGuid = VisibleForeignSettlementGuid;
        Assert(!CombatPreviewChecks.SameRequest(eqE, eqF), "SameRequest must distinguish SettlementGuid.");

        // 12. AntiAir SafeResponse
        var aaReq = BindReq(CombatPreviewChecks.AntiAirKind);
        aaReq.TerritoryIndex = FullyVisibleTerritoryIndex;
        aaReq.EmpireIndex = 1;
        var aaResp = new NativeCombatQueryResponse
        {
            Selection = aaReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            AntiAir = new AntiAirStrengthPreviewDto
            {
                EmpireIndex = 1,
                TerritoryIndex = FullyVisibleTerritoryIndex,
                TotalAntiAirStrengthExact = 45m,
                Lines = new List<CombatBreakdownLineDto>
                {
                    new() { Line = "Anti-Air Units (2)", GainExact = 45m, BaseValue = "None" }
                }
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, aaReq, aaResp),
            "Valid foreign AntiAir on fully live-visible territory must pass SafeResponse.");
        aaReq.EmpireIndex = 2;
        aaResp.AntiAir.EmpireIndex = 2;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, aaReq, aaResp),
            "Unmet empire AntiAir must fail SafeResponse.");
        aaReq.EmpireIndex = 1;
        aaReq.TerritoryIndex = ExploredTerritoryIndex;
        aaResp.AntiAir.EmpireIndex = 1;
        aaResp.AntiAir.TerritoryIndex = ExploredTerritoryIndex;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, aaReq, aaResp),
            "Foreign AntiAir on partially fogged territory must fail SafeResponse.");
        aaReq.EmpireIndex = null;
        aaResp.AntiAir.EmpireIndex = Seat;
        Assert(CombatPreviewChecks.SafeResponse(before, after, aaReq, aaResp),
            "Own AntiAir (default EmpireIndex=null) on explored territory must pass SafeResponse.");

        // 13. RansackTradeNode SafeResponse
        var rtnReq = BindReq(CombatPreviewChecks.RansackTradeNodeKind);
        rtnReq.TileIndex = LiveVisibleTile;
        var rtnResp = new NativeCombatQueryResponse
        {
            Selection = rtnReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            RansackTradeNode = new RansackTradeNodePreviewDto
            {
                TargetTileIndex = LiveVisibleTile,
                HasTarget = true,
                InitiatorEmpireIndex = Seat,
                TargetEmpireIndex = 1,
                MoneyRewardEstimatedExact = 80m,
                FoodRewardEstimatedExact = 0m,
                DiplomaticMoralGainForInitiatorExact = 5m,
                DiplomaticMoralGainForTargetExact = -5m
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "Valid RansackTradeNode on visible tile with known empire must pass.");
        rtnResp.RansackTradeNode.TargetEmpireIndex = 2;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "RansackTradeNode leaking unmet TargetEmpireIndex must fail.");
        rtnResp.RansackTradeNode.TargetEmpireIndex = null;
        Assert(CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "RansackTradeNode with redacted null TargetEmpireIndex must pass.");
        rtnResp.RansackTradeNode.HasTarget = false;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "RansackTradeNode with HasTarget=false carrying reward/initiator fields must fail.");
        rtnResp.RansackTradeNode = new RansackTradeNodePreviewDto
        {
            TargetTileIndex = LiveVisibleTile,
            HasTarget = false
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "RansackTradeNode with HasTarget=false and null rewards must pass.");
        rtnReq.TileIndex = FoggedNonAirportTile;
        rtnResp.RansackTradeNode.TargetTileIndex = FoggedNonAirportTile;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, rtnReq, rtnResp),
            "RansackTradeNode on fogged tile must fail.");

        // 14. StealTarget SafeResponse
        var stReq = BindReq(CombatPreviewChecks.StealTargetKind);
        stReq.ArmyGuid = OwnArmyGuid;
        stReq.TerritoryIndex = ExploredTerritoryIndex;
        var stResp = new NativeCombatQueryResponse
        {
            Selection = stReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            StealTarget = new StealTargetPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                HasStealableTarget = true,
                StealableTileIndex = FoggedNonAirportTile
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, stReq, stResp),
            "StealTarget returning a fogged StealableTileIndex must fail.");
        stResp.StealTarget.StealableTileIndex = LiveVisibleTile;
        Assert(CombatPreviewChecks.SafeResponse(before, after, stReq, stResp),
            "StealTarget returning a visible StealableTileIndex must pass.");
        stResp.StealTarget.HasStealableTarget = false;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, stReq, stResp),
            "StealTarget with HasStealableTarget=false and non-null StealableTileIndex must fail.");
        stResp.StealTarget.StealableTileIndex = null;
        Assert(CombatPreviewChecks.SafeResponse(before, after, stReq, stResp),
            "StealTarget with HasStealableTarget=false and null tile must pass.");

        // 15. LeechTargets SafeResponse
        var ltReq = BindReq(CombatPreviewChecks.LeechTargetsKind);
        ltReq.ArmyGuid = OwnArmyGuid;
        ltReq.TerritoryIndex = ExploredTerritoryIndex;
        var ltResp = new NativeCombatQueryResponse
        {
            Selection = ltReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            LeechTargets = new LeechTargetsPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                Targets = new List<LeechTargetPreviewDto>
                {
                    new() { TileIndex = FoggedNonAirportTile, CanLeech = true, FailureFlags = "None" }
                }
            }
        };
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ltReq, ltResp),
            "LeechTargets exposing a fogged tile must fail.");
        ltResp.LeechTargets.Targets[0].TileIndex = LiveVisibleTile;
        ltResp.LeechTargets.Targets[0].FailureFlags = null;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, ltReq, ltResp),
            "LeechTargets with null FailureFlags and non-null CanLeech must fail.");
        ltResp.LeechTargets.Targets[0].FailureFlags = "None";
        Assert(CombatPreviewChecks.SafeResponse(before, after, ltReq, ltResp),
            "LeechTargets with visible tile and explicit flags must pass.");

        // 16. StealingTrade SafeResponse
        var trReq = BindReq(CombatPreviewChecks.StealingTradeKind);
        trReq.StealingTradeInfoIndex = 0;
        var trResp = new NativeCombatQueryResponse
        {
            Selection = trReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            StealingTrade = new StealingTradeBreakdownPreviewDto
            {
                StealingTradeInfoIndex = 0,
                ArmyGuid = OwnArmyGuid,
                TileIndex = LiveVisibleTile,
                IsStealing = true,
                SetupDurationRemaining = 0,
                KnownEmpires = new List<StealingTradeEmpireBreakdownDto>
                {
                    new()
                    {
                        EmpireIndex = 1,
                        OverallResources = 3,
                        NumberOfDifferentResources = 1,
                        IsFrozen = false,
                        IsStolen = true,
                        Resources = new List<StealingTradeResourceDto>
                        {
                            new() { ResourceIndex = 2, ResourceName = "Resource_Iron", MaxTransit = 3 }
                        }
                    }
                }
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, trReq, trResp),
            "Valid StealingTrade for own active trade theft and met empire must pass.");
        trResp.StealingTrade.KnownEmpires.Add(new StealingTradeEmpireBreakdownDto
        {
            EmpireIndex = 2,
            Resources = new List<StealingTradeResourceDto>()
        });
        Assert(!CombatPreviewChecks.SafeResponse(before, after, trReq, trResp),
            "StealingTrade leaking unmet empire E2 must fail.");
        trResp.StealingTrade.KnownEmpires.RemoveAt(1);
        trResp.StealingTrade.TileIndex = FoggedNonAirportTile;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, trReq, trResp),
            "StealingTrade referencing non-active theft tile must fail.");
        trResp.StealingTrade.TileIndex = LiveVisibleTile;
        trResp.StealingTrade.ArmyGuid = ForeignArmyGuid;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, trReq, trResp),
            "StealingTrade referencing foreign ArmyGuid must fail.");

        // 17. ManipulatedStatus SafeResponse
        var msReq = BindReq(CombatPreviewChecks.ManipulatedStatusKind);
        msReq.SettlementGuid = VisibleForeignSettlementGuid;
        var msResp = new NativeCombatQueryResponse
        {
            Selection = msReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            ManipulatedStatus = new ManipulatedStatusPreviewDto
            {
                SettlementGuid = VisibleForeignSettlementGuid,
                Categories = new List<ManipulatedStatusCategoryDto>
                {
                    new()
                    {
                        Category = "StatusCategory_Negative",
                        EffectLines = new List<string> { "-20% Science" },
                        CostModifierLines = new List<string>()
                    }
                }
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, msReq, msResp),
            "ManipulatedStatus on visible foreign settlement must pass.");
        msReq.SettlementGuid = FoggedForeignSettlementGuid;
        msResp.ManipulatedStatus.SettlementGuid = FoggedForeignSettlementGuid;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, msReq, msResp),
            "ManipulatedStatus on fogged foreign settlement must fail.");
        msReq.SettlementGuid = OwnSettlementGuid;
        msResp.ManipulatedStatus.SettlementGuid = OwnSettlementGuid;
        Assert(CombatPreviewChecks.SafeResponse(before, after, msReq, msResp),
            "ManipulatedStatus on own settlement must pass.");

        // 18. TerritoryStealthBreakdown SafeResponse + multi-payload rejection
        var tsbReq = BindReq(CombatPreviewChecks.TerritoryStealthBreakdownKind);
        tsbReq.TerritoryIndex = ExploredTerritoryIndex;
        var tsbResp = new NativeCombatQueryResponse
        {
            Selection = tsbReq,
            SandboxFrame = BaseFrame + 1,
            Succeeded = true,
            TerritoryStealthBreakdown = new TerritoryStealthBreakdownPreviewDto
            {
                TerritoryIndex = ExploredTerritoryIndex,
                Lines = new List<CombatBreakdownLineDto>
                {
                    new() { Line = "Garrison Watch", GainExact = -2m, BaseValue = "Standard" }
                }
            }
        };
        Assert(CombatPreviewChecks.SafeResponse(before, after, tsbReq, tsbResp),
            "TerritoryStealthBreakdown on explored territory must pass.");
        tsbResp.AntiAir = aaResp.AntiAir;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsbReq, tsbResp),
            "Response carrying multiple extended payloads must fail SafeResponse.");
        tsbResp.AntiAir = null;
        tsbReq.TerritoryIndex = UnexploredTerritoryIndex;
        tsbResp.TerritoryStealthBreakdown.TerritoryIndex = UnexploredTerritoryIndex;
        Assert(!CombatPreviewChecks.SafeResponse(before, after, tsbReq, tsbResp),
            "TerritoryStealthBreakdown on unexplored territory must fail.");
    }

    private static void TestExtendedFormattingAndEndToEndReadAsync()
    {
        var view = BuildExtendedCombatView(frame: BaseFrame);

        static ToolProcessOutcome CallSync(
            EmpireCompleteHumanView v,
            string tab,
            string selector,
            Func<NativeCombatQueryRequest, NativeCombatQueryResponse?> builder,
            string? page = null) =>
            LiveCombatPreviewPanel.ReadAsync(
                v, Seat, Turn, tab, selector, page,
                (req, _, _) => Task.FromResult(builder(req)),
                CancellationToken.None).GetAwaiter().GetResult();

        static NativeCombatQueryResponse Ok(NativeCombatQueryRequest req, Action<NativeCombatQueryResponse> fill)
        {
            var resp = new NativeCombatQueryResponse
            {
                Selection = req,
                SandboxFrame = BaseFrame,
                Succeeded = true,
                RequestStatus = "Completed"
            };
            fill(resp);
            return resp;
        }

        // 12. AntiAir (own default & foreign on fully visible territory)
        var resAa = CallSync(view, "military", $"anti_air:{FullyVisibleTerritoryIndex}:1", req => Ok(req, r =>
            r.AntiAir = new AntiAirStrengthPreviewDto
            {
                EmpireIndex = 1,
                TerritoryIndex = FullyVisibleTerritoryIndex,
                TotalAntiAirStrengthExact = 62.5m,
                Lines = new List<CombatBreakdownLineDto>
                {
                    new() { Line = "Anti-Air Units", GainExact = 40m, BaseValue = "None" },
                    new() { Line = "Anti-Air Districts", GainExact = 22.5m, BaseValue = "None" }
                }
            }));
        Assert(resAa.Succeeded && resAa.TargetKey == "military" &&
               resAa.Feedback.Contains("Anti-Air Strength Breakdown") &&
               resAa.Feedback.Contains("Empire: `E1` | TerritoryIndex: `4`") &&
               resAa.Feedback.Contains("TotalAntiAirStrength: `62.5`") &&
               resAa.Feedback.Contains("`+40` | Anti-Air Units") &&
               !resAa.Feedback.Contains("BaseValue=`None`"),
            $"AntiAir formatting mismatch:\n{resAa.Feedback}");

        // 13. RansackTradeNode (HasTarget=true with zero and negative values, plus HasTarget=false)
        var resRtn = CallSync(view, "military", $"ransack_trade:{LiveVisibleTile}", req => Ok(req, r =>
            r.RansackTradeNode = new RansackTradeNodePreviewDto
            {
                TargetTileIndex = LiveVisibleTile,
                Column = 5,
                Row = 1,
                HasTarget = true,
                InitiatorEmpireIndex = Seat,
                TargetEmpireIndex = 1,
                FoodRewardEstimatedExact = 0m,
                ScienceRewardEstimatedExact = 12.5m,
                MoneyRewardEstimatedExact = 75m,
                FameRewardEstimatedExact = null,
                InfluenceRewardEstimatedExact = 5m,
                PopulationRewardEstimatedExact = 0m,
                DiplomaticMoralGainForInitiatorExact = 3m,
                DiplomaticMoralGainForTargetExact = -6m
            }));
        Assert(resRtn.Succeeded &&
               resRtn.Feedback.Contains("Ransack Trade Node Preview") &&
               resRtn.Feedback.Contains("(5,1) [tile=25] | HasTarget: `true`") &&
               resRtn.Feedback.Contains("Food=`0`, Science=`12.5`, Money=`75`, Fame=`unknown`") &&
               resRtn.Feedback.Contains("Initiator=`+3`, Target=`-6`"),
            $"RansackTradeNode formatting mismatch:\n{resRtn.Feedback}");

        var resRtnEmpty = CallSync(view, "military", $"ransack_trade:{LiveVisibleTile}", req => Ok(req, r =>
            r.RansackTradeNode = new RansackTradeNodePreviewDto
            {
                TargetTileIndex = LiveVisibleTile,
                Column = 5,
                Row = 1,
                HasTarget = false
            }));
        Assert(resRtnEmpty.Succeeded &&
               resRtnEmpty.Feedback.Contains("HasTarget: `false`") &&
               resRtnEmpty.Feedback.Contains("Target Evaluation: none"),
            $"RansackTradeNode empty formatting mismatch:\n{resRtnEmpty.Feedback}");

        // 14. StealTarget (found & none)
        var resSt = CallSync(view, "military", $"steal_target:{OwnArmyGuid}:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.StealTarget = new StealTargetPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                HasStealableTarget = true,
                StealableTileIndex = LiveVisibleTile,
                Column = 5,
                Row = 1
            }));
        Assert(resSt.Succeeded &&
               resSt.Feedback.Contains("Steal Territory Target Preview") &&
               resSt.Feedback.Contains("HasStealableTarget: `true`") &&
               resSt.Feedback.Contains("StealableTile: (5,1) [tile=25]"),
            $"StealTarget formatting mismatch:\n{resSt.Feedback}");

        var resStNone = CallSync(view, "military", $"steal_target:{OwnArmyGuid}:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.StealTarget = new StealTargetPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                HasStealableTarget = false
            }));
        Assert(resStNone.Succeeded &&
               resStNone.Feedback.Contains("HasStealableTarget: `false`") &&
               resStNone.Feedback.Contains("StealableTile: none"),
            $"StealTarget none formatting mismatch:\n{resStNone.Feedback}");

        // 15. LeechTargets
        var resLt = CallSync(view, "military", $"leech:{OwnArmyGuid}:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.LeechTargets = new LeechTargetsPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                Targets = new List<LeechTargetPreviewDto>
                {
                    new() { TileIndex = LiveVisibleTile, Column = 5, Row = 1, CanLeech = true, FailureFlags = "None" }
                }
            }));
        Assert(resLt.Succeeded &&
               resLt.Feedback.Contains("Trade Leech Targets Preview") &&
               resLt.Feedback.Contains("(5,1) [tile=25] | CanLeech=`true` | FailureFlags=`None`"),
            $"LeechTargets formatting mismatch:\n{resLt.Feedback}");

        // 16. StealingTrade
        var resTrade = CallSync(view, "military", "stealing_trade:0", req => Ok(req, r =>
            r.StealingTrade = new StealingTradeBreakdownPreviewDto
            {
                StealingTradeInfoIndex = 0,
                ArmyGuid = OwnArmyGuid,
                TileIndex = LiveVisibleTile,
                Column = 5,
                Row = 1,
                IsStealing = true,
                SetupDurationRemaining = 0,
                KnownEmpires = new List<StealingTradeEmpireBreakdownDto>
                {
                    new()
                    {
                        EmpireIndex = 1,
                        OverallResources = 4,
                        NumberOfDifferentResources = 2,
                        IsFrozen = false,
                        IsStolen = true,
                        Resources = new List<StealingTradeResourceDto>
                        {
                            new() { ResourceIndex = 1, ResourceName = "Resource_Copper", MaxTransit = 2 },
                            new() { ResourceIndex = 3, ResourceName = "Resource_Saffron", MaxTransit = 2 }
                        }
                    }
                }
            }));
        Assert(resTrade.Succeeded &&
               resTrade.Feedback.Contains("Stealing Trade Breakdown") &&
               resTrade.Feedback.Contains("StealingTradeInfoIndex: `0`") &&
               resTrade.Feedback.Contains("IsStealing: `true` | SetupDurationRemaining: `0`") &&
               resTrade.Feedback.Contains("E1 | OverallResources=`4` | DifferentResources=`2`") &&
               resTrade.Feedback.Contains("`Resource_Copper` [idx=1]: MaxTransit=`2`"),
            $"StealingTrade formatting mismatch:\n{resTrade.Feedback}");

        // 17. ManipulatedStatus (including %LocalizationKey sanitization & pagination)
        var resManip = CallSync(view, "military", $"manipulated:{VisibleForeignSettlementGuid}", req => Ok(req, r =>
            r.ManipulatedStatus = new ManipulatedStatusPreviewDto
            {
                SettlementGuid = VisibleForeignSettlementGuid,
                Categories = new List<ManipulatedStatusCategoryDto>
                {
                    new()
                    {
                        Category = "StatusCategory_Manipulated",
                        EffectLines = new List<string> { "-15% Science", "%RawUnresolvedManipKey penalty" },
                        CostModifierLines = new List<string> { "+25% District Industry Cost" }
                    }
                }
            }));
        Assert(resManip.Succeeded &&
               resManip.Feedback.Contains("Manipulated Status Effects Preview") &&
               resManip.Feedback.Contains($"SettlementGuid: `{VisibleForeignSettlementGuid}`") &&
               resManip.Feedback.Contains("Category: `StatusCategory_Manipulated`") &&
               resManip.Feedback.Contains("-15% Science") &&
               resManip.Feedback.Contains("+25% District Industry Cost") &&
               !resManip.Feedback.Contains("%RawUnresolvedManipKey") &&
               resManip.Feedback.Contains("Unknown penalty"),
            $"ManipulatedStatus formatting mismatch:\n{resManip.Feedback}");

        var resManipPaged = CallSync(view, "military", $"manipulated:{OwnSettlementGuid}", req => Ok(req, r =>
            r.ManipulatedStatus = new ManipulatedStatusPreviewDto
            {
                SettlementGuid = OwnSettlementGuid,
                Categories = new List<ManipulatedStatusCategoryDto>()
            }), page: "1");
        Assert(resManipPaged.Succeeded &&
               resManipPaged.Feedback.StartsWith("[Panel page 1/", StringComparison.Ordinal) &&
               resManipPaged.Feedback.Contains("Status Categories (0): none"),
            $"ManipulatedStatus pagination mismatch:\n{resManipPaged.Feedback}");

        // 18. TerritoryStealthBreakdown (tab = "territories")
        var resTsb = CallSync(view, "territories", $"stealth_breakdown:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.TerritoryStealthBreakdown = new TerritoryStealthBreakdownPreviewDto
            {
                TerritoryIndex = ExploredTerritoryIndex,
                Lines = new List<CombatBreakdownLineDto>
                {
                    new() { Line = "Hostile Garrison Detection", GainExact = -1.5m, BaseValue = "Standard" },
                    new() { Line = "Neutral Sensor", GainExact = 0m, BaseValue = "None" }
                }
            }));
        Assert(resTsb.Succeeded && resTsb.TargetKey == "territories" &&
               resTsb.Feedback.Contains("Territory Stealth Detection Breakdown") &&
               resTsb.Feedback.Contains($"TerritoryIndex: `{ExploredTerritoryIndex}`") &&
               resTsb.Feedback.Contains("`-1.5` | BaseValue=`Standard` | Hostile Garrison Detection") &&
               resTsb.Feedback.Contains("`0` | Neutral Sensor") &&
               !resTsb.Feedback.Contains("BaseValue=`None`"),
            $"TerritoryStealthBreakdown formatting mismatch:\n{resTsb.Feedback}");

        // Preflight rejections must NOT invoke the bridge delegate
        static ToolProcessOutcome CallMustNotInvokeBridge(EmpireCompleteHumanView v, string tab, string selector) =>
            LiveCombatPreviewPanel.ReadAsync(
                v, Seat, Turn, tab, selector, null,
                (_, _, _) => throw new InvalidOperationException("Bridge delegate must not be called for out-of-scope extended request."),
                CancellationToken.None).GetAwaiter().GetResult();

        Assert(!CallMustNotInvokeBridge(view, "military", $"anti_air:{ExploredTerritoryIndex}:1").Succeeded,
            "Enemy anti_air on partially fogged territory must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "military", $"anti_air:{FullyVisibleTerritoryIndex}:2").Succeeded,
            "Unmet enemy anti_air on fully visible territory must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "military", $"ransack_trade:{FoggedNonAirportTile}").Succeeded,
            "ransack_trade on fogged tile must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "military", $"steal_target:{ForeignArmyGuid}:{ExploredTerritoryIndex}").Succeeded,
            "steal_target with foreign army must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "military", $"leech:{OwnArmyGuid}:{UnexploredTerritoryIndex}").Succeeded,
            "leech on unexplored territory must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "military", $"manipulated:{FoggedForeignSettlementGuid}").Succeeded,
            "manipulated on fogged foreign settlement must reject in preflight.");
        Assert(!CallMustNotInvokeBridge(view, "territories", $"stealth_breakdown:{UnexploredTerritoryIndex}").Succeeded,
            "stealth_breakdown on unexplored territory must reject in preflight.");

        var noTheftView = BuildCombatView(frame: BaseFrame);
        var noTheftRes = CallMustNotInvokeBridge(noTheftView, "military", "stealing_trade:0");
        Assert(!noTheftRes.Succeeded && noTheftRes.ErrorCode == "CombatPreviewOutOfScope",
            $"stealing_trade with no active own trade theft must reject with CombatPreviewOutOfScope, got {noTheftRes.ErrorCode}.");
    }
}
