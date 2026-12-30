using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class CombatPreviews17Tests
{

    private static void TestFormattingAndEndToEndReadAsync()
    {
        var view = BuildCombatView(frame: BaseFrame);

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

        // 1. Retreat
        var resRetreat = CallSync(view, "military", $"battle:{OwnBattleGuid}:retreat", req => Ok(req, r =>
            r.Retreat = new BattleRetreatPreviewDto
            {
                BattleGuid = OwnBattleGuid,
                CanRetreat = false,
                FailureFlags = "AlreadyRetreated"
            }));
        Assert(resRetreat.Succeeded && resRetreat.TargetKey == "military" &&
               resRetreat.Feedback.Contains("Battle Retreat Preview") &&
               resRetreat.Feedback.Contains("CanRetreat: `false`") &&
               resRetreat.Feedback.Contains("AlreadyRetreated"),
            $"Retreat formatting mismatch:\n{resRetreat.Feedback}");

        // 2. InstantBattle (PlannedAssault, own UnitGuid shown, foreign omitted, null preserved as unknown)
        view.Military.ActiveBattles[0].BattleState="Confirmation";
        view.Military.ActiveSieges.Add(new(){BattleGuid=OwnBattleGuid,IsVisibleToViewer=true,SiegeState="Assault"});
        var resInstant = CallSync(view, "military", $"battle:{OwnBattleGuid}:instant:assault", req => Ok(req, r =>
            r.InstantBattle = new InstantBattlePreviewDto
            {
                BattleGuid = OwnBattleGuid,
                BattleType = "PlannedAssault",
                RequestSuccess = true,
                Winner = "Attacker",
                TotalFortificationDamageExact = 12.5m,
                AttackerUnits = new List<UnitSimplifiedPreviewDto>
                {
                    new()
                    {
                        UnitGuid = OwnUnitGuid,
                        CombatStrengthExact = 34.25m,
                        DamageResistanceExact = 0m,
                        HealthRatioExact = 0.75m,
                        AttackRangeExact = 1m,
                        ExperienceToReceiveExact = 10m,
                        IsRanged = false,
                        IsFortification = false,
                        IsOnWater = false,
                        CanRetaliate = true,
                        CanAttackUnits = true,
                        CanAttackFortifications = false
                    }
                },
                DefenderUnits = new List<UnitSimplifiedPreviewDto>
                {
                    new()
                    {
                        UnitGuid = null,
                        CombatStrengthExact = 20m,
                        DamageResistanceExact = null,
                        HealthRatioExact = 0m,
                        AttackRangeExact = 2m,
                        ExperienceToReceiveExact = null,
                        IsRanged = true,
                        IsFortification = null,
                        IsOnWater = false,
                        CanRetaliate = false,
                        CanAttackUnits = true,
                        CanAttackFortifications = false
                    }
                }
            }));
        Assert(resInstant.Succeeded &&
               resInstant.Feedback.Contains("BattleType: `PlannedAssault`") &&
               resInstant.Feedback.Contains("Winner: `Attacker`") &&
               resInstant.Feedback.Contains("TotalFortificationDamage: `12.5`") &&
               resInstant.Feedback.Contains($"unitId=`{OwnUnitGuid}`") &&
               resInstant.Feedback.Contains("Res=`0`") &&
               resInstant.Feedback.Contains("Res=`unknown`") &&
               resInstant.Feedback.Contains("HealthRatio=`0`") &&
               resInstant.Feedback.Contains("Fortification=`unknown`") &&
               !resInstant.Feedback.Contains($"unitId=`{ForeignUnitGuid}`"),
            $"InstantBattle formatting mismatch:\n{resInstant.Feedback}");
        view.Military.ActiveSieges.RemoveAt(view.Military.ActiveSieges.Count-1);
        view.Military.ActiveBattles[0].BattleState="ContenderRound";

        // 3. JoinBattle
        var resJoin = CallSync(view, "military", $"battle:{ThirdPartyBattleGuid}:join:{OwnArmyGuid}:{LiveVisibleTile}", req => Ok(req, r =>
            r.JoinBattle = new JoinBattlePreviewDto
            {
                BattleGuid = ThirdPartyBattleGuid,
                ArmyGuid = OwnArmyGuid,
                TargetTileIndex = LiveVisibleTile,
                CanJoin = true,
                FailureFlags = "None"
            }));
        Assert(resJoin.Succeeded &&
               resJoin.Feedback.Contains("(5,1) [tile=25]") &&
               resJoin.Feedback.Contains("CanJoin: `true`") &&
               resJoin.Feedback.Contains("FailureFlags: `None`"),
            $"JoinBattle formatting mismatch:\n{resJoin.Feedback}");

        // 4. SquadronPatrol
        var resPatrol = CallSync(view, "military", $"patrol:{OwnSquadronGuid}", req => Ok(req, r =>
            r.SquadronPatrol = new SquadronPatrolPreviewDto
            {
                SquadronGuid = OwnSquadronGuid,
                Units = new List<SquadronPatrolUnitPreviewDto>
                {
                    new() { UnitGuid = OwnAirUnit1Guid, CanPatrol = true, FailureFlags = "None" },
                    new() { UnitGuid = OwnAirUnit2Guid, CanPatrol = false, FailureFlags = "NotEnoughMovement" }
                }
            }));
        Assert(resPatrol.Succeeded &&
               resPatrol.Feedback.Contains($"unitId=`{OwnAirUnit1Guid}` | CanPatrol=`true`") &&
               resPatrol.Feedback.Contains($"unitId=`{OwnAirUnit2Guid}` | CanPatrol=`false` | FailureFlags=`NotEnoughMovement`"),
            $"SquadronPatrol formatting mismatch:\n{resPatrol.Feedback}");

        // 5. UseAirport (including IsArrivalAirport=false)
        var resAirport = CallSync(view, "military", $"airport:{OwnArmyGuid}:{FoggedOwnAirportTile}:{LiveVisibleTile}", req => Ok(req, r =>
            r.UseAirport = new UseAirportPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                DepartureTileIndex = FoggedOwnAirportTile,
                ArrivalTileIndex = LiveVisibleTile,
                IsArrivalAirport = false,
                DepartureFailureFlags = "None",
                ArrivalFailureFlags = null,
                CanUse = false
            }));
        Assert(resAirport.Succeeded &&
               resAirport.Feedback.Contains("(6,1) [tile=26]") &&
               resAirport.Feedback.Contains("(5,1) [tile=25]") &&
               resAirport.Feedback.Contains("IsArrivalAirport: `false` | CanUse: `false`") &&
               resAirport.Feedback.Contains("not evaluated (IsArrivalAirport=false)"),
            $"UseAirport formatting mismatch:\n{resAirport.Feedback}");

        // 6. RansackTargets
        var resRansack = CallSync(view, "military", $"ransack:{OwnArmyGuid}:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.RansackTargets = new RansackTargetsPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TerritoryIndex = ExploredTerritoryIndex,
                Targets = new List<RansackTargetPreviewDto>
                {
                    new()
                    {
                        TileIndex = LiveVisibleTile,
                        Column = 5,
                        Row = 1,
                        TargetEmpireIndex = 1,
                        TargetType = "District",
                        DistrictDefinitionName = "Extension_Base_Industry",
                        IsAdministrativeCenter = false,
                        InitialDuration = 2,
                        HealthRatioExact = 1m,
                        ExtraHealthRatioExact = 0m,
                        FoodRewards = new RewardsRangePreviewDto { MinExact = 0m, MaxExact = 0m },
                        ScienceRewards = new RewardsRangePreviewDto { MinExact = 10m, MaxExact = 15.5m },
                        MoneyRewards = new RewardsRangePreviewDto { MinExact = 40m, MaxExact = 60m },
                        FameRewards = null,
                        InfluenceRewards = new RewardsRangePreviewDto { MinExact = 5m, MaxExact = 5m },
                        PopulationReward = new PopulationRewardPreviewDto { MinExact = 1m, MaxExact = 1m, DestinationSettlementGuid = OwnSettlementGuid },
                        DiplomaticMoralGainForInitiatorExact = 5m,
                        DiplomaticMoralGainForTargetExact = -10m,
                        AffectedTradeRouteCount = 3,
                        FailureFlags = "None"
                    }
                }
            }));
        Assert(resRansack.Succeeded &&
               resRansack.Feedback.Contains("Extension_Base_Industry") &&
               resRansack.Feedback.Contains("Science=`10–15.5`") &&
               resRansack.Feedback.Contains("Fame=`unknown`") &&
               resRansack.Feedback.Contains($"destSettlementId={OwnSettlementGuid}") &&
               resRansack.Feedback.Contains("Initiator=`+5`, Target=`-10`") &&
               resRansack.Feedback.Contains("AffectedTradeRoutes=`3`"),
            $"RansackTargets formatting mismatch:\n{resRansack.Feedback}");

        // 7. InfiltrationCandidates
        var resInfCand = CallSync(view, "military", $"infiltrate:{OwnArmyGuid}:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.InfiltrationCandidates = new InfiltrationCandidatesPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                TargetTerritoryIndex = ExploredTerritoryIndex,
                Actions = new List<InfiltrationActionCandidatesDto>
                {
                    new()
                    {
                        ActionType = "WatchCity",
                        CandidateTiles = new List<InfiltrationCandidateTileDto>
                        {
                            new() { TileIndex = LiveVisibleTile, Column = 5, Row = 1 }
                        }
                    },
                    new()
                    {
                        ActionType = "TrackArmy",
                        CandidateTiles = new List<InfiltrationCandidateTileDto>()
                    }
                }
            }));
        Assert(resInfCand.Succeeded &&
               resInfCand.Feedback.Contains("`WatchCity` (1): (5,1) [tile=25]") &&
               resInfCand.Feedback.Contains("`TrackArmy` (0): none"),
            $"InfiltrationCandidates formatting mismatch:\n{resInfCand.Feedback}");

        // 8a. InfiltrationEffects (Mode A active + raw %LocalizationKey sanitization)
        var resInfFxActive = CallSync(view, "military", "infiltrate_fx:active:0", req => Ok(req, r =>
            r.InfiltrationEffects = new InfiltrationEffectsPreviewDto
            {
                InfiltrationInfoIndex = 0,
                InfiltrationType = "WatchCity",
                ArmyGuid = OwnArmyGuid,
                UnitGuid = OwnUnitGuid,
                TileIndex = LiveVisibleTile,
                Effects = "Reveals city vision\n%RawUnresolvedInfiltrationKey bonus"
            }));
        Assert(resInfFxActive.Succeeded &&
               resInfFxActive.Feedback.Contains("Mode: `active` | InfiltrationInfoIndex: `0`") &&
               resInfFxActive.Feedback.Contains("Reveals city vision") &&
               !resInfFxActive.Feedback.Contains("%RawUnresolvedInfiltrationKey") &&
               resInfFxActive.Feedback.Contains("Unknown bonus") &&
               resInfFxActive.Feedback.Contains("Renderer fallback"),
            $"InfiltrationEffects active formatting mismatch:\n{resInfFxActive.Feedback}");

        // 8b. InfiltrationEffects (Mode B preview with unit)
        var resInfFxPreview = CallSync(view, "military", $"infiltrate_fx:{OwnArmyGuid}:{OwnUnitGuid}:TrackArmy:{LiveVisibleTile}", req => Ok(req, r =>
            r.InfiltrationEffects = new InfiltrationEffectsPreviewDto
            {
                InfiltrationInfoIndex = null,
                InfiltrationType = "TrackArmy",
                ArmyGuid = OwnArmyGuid,
                UnitGuid = OwnUnitGuid,
                TileIndex = LiveVisibleTile,
                Effects = "Tracks target army movement for 5 turns."
            }));
        Assert(resInfFxPreview.Succeeded &&
               resInfFxPreview.Feedback.Contains("Mode: `preview`") &&
               resInfFxPreview.Feedback.Contains("InfiltrationType: `TrackArmy`") &&
               resInfFxPreview.Feedback.Contains("Tracks target army movement"),
            $"InfiltrationEffects preview formatting mismatch:\n{resInfFxPreview.Feedback}");

        // 9. StealthRegen
        var resStealthRegen = CallSync(view, "military", $"stealth:{OwnArmyGuid}", req => Ok(req, r =>
            r.StealthRegen = new StealthRegenPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                Lines = new List<StealthRegenLineDto>
                {
                    new() { Line = "Forest cover", GainExact = 2.5m, BaseValue = "Addition" },
                    new() { Line = "Hostile detection", GainExact = -1m, BaseValue = "Addition" }
                }
            }));
        Assert(resStealthRegen.Succeeded &&
               resStealthRegen.Feedback.Contains("`+2.5` | BaseValue=`Addition` | Forest cover") &&
               resStealthRegen.Feedback.Contains("`-1` | BaseValue=`Addition` | Hostile detection"),
            $"StealthRegen formatting mismatch:\n{resStealthRegen.Feedback}");

        // 10. TerritoryStealth (tab = "territories")
        var resTerrStealth = CallSync(view, "territories", $"stealth:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.TerritoryStealth = new TerritoryStealthPreviewDto
            {
                TerritoryIndex = ExploredTerritoryIndex,
                EmpireDetectionExact = 3m,
                HostileDetectionExact = 0m,
                HostileDetectionKnownEmpireIndex = null,
                KnownEmpireDetections = new List<EmpireStealthDetectionDto>
                {
                    new() { EmpireIndex = Seat, DetectionExact = 3m },
                    new() { EmpireIndex = 1, DetectionExact = 0m }
                }
            }));
        Assert(resTerrStealth.Succeeded && resTerrStealth.TargetKey == "territories" &&
               resTerrStealth.Feedback.Contains("EmpireDetection: `3`") &&
               resTerrStealth.Feedback.Contains("HostileDetection: `0` | HostileDetectionKnownEmpire: `unknown`") &&
               resTerrStealth.Feedback.Contains("- E1: Detection=`0`"),
            $"TerritoryStealth formatting mismatch:\n{resTerrStealth.Feedback}");

        // 11. CutForest (both CanCut=true and CanCut=false)
        var resCutForest = CallSync(view, "military", $"cut_forest:{OwnArmyGuid}", req => Ok(req, r =>
            r.CutForest = new CutForestPreviewDto
            {
                ArmyGuid = OwnArmyGuid,
                ArmyFailureFlags = "None",
                Targets = new List<CutForestTargetPreviewDto>
                {
                    new()
                    {
                        TileIndex = LiveVisibleTile,
                        Column = 5,
                        Row = 1,
                        CanCut = true,
                        FailureFlags = "None",
                        Duration = 1,
                        ProductionGainExact = 25m,
                        RecipientSettlementGuid = OwnSettlementGuid,
                        SiegePointNetExact = 5m,
                        RecipientSiegeGuid = VisibleSiegeGuid,
                        PollutionGainExact = 2.5m,
                        DestinationTerrainType = "TerrainType_Grassland"
                    },
                    new()
                    {
                        TileIndex = LiveVisibleTile,
                        Column = 5,
                        Row = 1,
                        CanCut = false,
                        FailureFlags = "NoForest"
                    }
                }
            }));
        Assert(resCutForest.Succeeded &&
               resCutForest.Feedback.Contains("CanCut=`true` | FailureFlags=`None`") &&
               resCutForest.Feedback.Contains("ProductionGain=`25`") &&
               resCutForest.Feedback.Contains($"RecipientSettlementGuid=`{OwnSettlementGuid}`") &&
               resCutForest.Feedback.Contains($"RecipientSiegeGuid=`{VisibleSiegeGuid}`") &&
               resCutForest.Feedback.Contains("DestinationTerrain=`TerrainType_Grassland`") &&
               resCutForest.Feedback.Contains("CanCut=`false` | FailureFlags=`NoForest`"),
            $"CutForest formatting mismatch:\n{resCutForest.Feedback}");

        // Preflight rejections must NOT call the bridge delegate
        static ToolProcessOutcome CallMustNotInvokeBridge(EmpireCompleteHumanView v, string tab, string selector) =>
            LiveCombatPreviewPanel.ReadAsync(
                v, Seat, Turn, tab, selector, null,
                (_, _, _) => throw new InvalidOperationException("Bridge delegate must not be called for out-of-scope/invalid requests."),
                CancellationToken.None).GetAwaiter().GetResult();

        var badSel = CallMustNotInvokeBridge(view, "military", "battle:1001:targets");
        Assert(!badSel.Succeeded && badSel.ErrorCode == "InvalidCombatPreviewSelector",
            $"Expected InvalidCombatPreviewSelector, got {badSel.ErrorCode}.");

        var foreignArmyRes = CallMustNotInvokeBridge(view, "military", $"stealth:{ForeignArmyGuid}");
        Assert(!foreignArmyRes.Succeeded && foreignArmyRes.ErrorCode == "CombatPreviewOutOfScope",
            $"Expected CombatPreviewOutOfScope for foreign army, got {foreignArmyRes.ErrorCode}.");

        var thirdPartyRetreat = CallMustNotInvokeBridge(view, "military", $"battle:{ThirdPartyBattleGuid}:retreat");
        Assert(!thirdPartyRetreat.Succeeded && thirdPartyRetreat.ErrorCode == "CombatPreviewOutOfScope",
            $"Expected CombatPreviewOutOfScope for non-participant retreat, got {thirdPartyRetreat.ErrorCode}.");

        var foggedInfFx = CallMustNotInvokeBridge(view, "military", $"infiltrate_fx:{OwnArmyGuid}:WatchCity:{FoggedNonAirportTile}");
        Assert(!foggedInfFx.Succeeded && foggedInfFx.ErrorCode == "CombatPreviewOutOfScope",
            $"Expected CombatPreviewOutOfScope for fogged infiltration effects tile, got {foggedInfFx.ErrorCode}.");

        var unexploredTerrStealth = CallMustNotInvokeBridge(view, "territories", $"stealth:{UnexploredTerritoryIndex}");
        Assert(!unexploredTerrStealth.Succeeded && unexploredTerrStealth.ErrorCode == "CombatPreviewOutOfScope" &&
               unexploredTerrStealth.TargetKey == "territories",
            $"Expected CombatPreviewOutOfScope on territories tab, got {unexploredTerrStealth.ErrorCode}.");

        // Null query delegate, failed response, unsafe response, and pagination
        var noBridge = LiveCombatPreviewPanel.ReadAsync(
            view, Seat, Turn, "military", $"stealth:{OwnArmyGuid}", null, null, CancellationToken.None)
            .GetAwaiter().GetResult();
        Assert(!noBridge.Succeeded && noBridge.ErrorCode == "CombatPreviewUnavailable",
            $"Expected CombatPreviewUnavailable when query is null, got {noBridge.ErrorCode}.");

        var failedBridge = CallSync(view, "military", $"stealth:{OwnArmyGuid}", req => new NativeCombatQueryResponse
        {
            Selection = req,
            SandboxFrame = BaseFrame,
            Succeeded = false,
            RequestStatus = "DispatchUnavailable"
        });
        Assert(!failedBridge.Succeeded && failedBridge.ErrorCode == "CombatPreviewUnavailable" &&
               failedBridge.Feedback.Contains("DispatchUnavailable"),
            $"Expected CombatPreviewUnavailable on failed response, got {failedBridge.ErrorCode}: {failedBridge.Feedback}");

        var unsafeLeakedEmpire = CallSync(view, "territories", $"stealth:{ExploredTerritoryIndex}", req => Ok(req, r =>
            r.TerritoryStealth = new TerritoryStealthPreviewDto
            {
                TerritoryIndex = ExploredTerritoryIndex,
                HostileDetectionKnownEmpireIndex = 2, // unmet empire
                KnownEmpireDetections = new List<EmpireStealthDetectionDto>()
            }));
        Assert(!unsafeLeakedEmpire.Succeeded && unsafeLeakedEmpire.ErrorCode == "CombatPreviewUnavailable",
            $"Unsafe TerritoryStealth response must be rejected, got {unsafeLeakedEmpire.ErrorCode}.");

        var pagedOk = CallSync(view, "military", $"battle:{OwnBattleGuid}:retreat", req => Ok(req, r =>
            r.Retreat = new BattleRetreatPreviewDto { BattleGuid = OwnBattleGuid, CanRetreat = true, FailureFlags = "None" }),
            page: "1");
        Assert(pagedOk.Succeeded && pagedOk.Feedback.StartsWith("[Panel page 1/", StringComparison.Ordinal),
            $"Expected paginated output for page=1, got:\n{pagedOk.Feedback}");

        var pagedBad = CallSync(view, "military", $"battle:{OwnBattleGuid}:retreat", req => Ok(req, r =>
            r.Retreat = new BattleRetreatPreviewDto { BattleGuid = OwnBattleGuid, CanRetreat = true, FailureFlags = "None" }),
            page: "99");
        Assert(!pagedBad.Succeeded && pagedBad.ErrorCode == "InvalidPage",
            $"Expected InvalidPage for out-of-range page, got {pagedBad.ErrorCode}.");
    }
}
