using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle3APurityAndFixesTests(Action<string, Action> Run)
    {
        Run("Audit18.03 Instant hover follows current confirmation and siege choice only",()=>{
            var v=BuildCycle3ACombatView(true,false);
            Assert(CombatPreviewChecks.InstantMode(v,1001)=="Normal","Wrong ordinary mode.");
            var b=v.Military.ActiveBattles[0];
            b.BattleState="ContenderRound";
            Assert(CombatPreviewChecks.InstantMode(v,1001)==null,"Post-confirmation preview.");
            b.BattleState="Confirmation";
            v.Military.ActiveSieges.Add(new(){BattleGuid=1001,IsVisibleToViewer=true,SiegeState="Sortie"});
            Assert(CombatPreviewChecks.InstantMode(v,1001)=="PlannedSortie","Sortie was not selected.");
            var denied=LiveCombatPreviewPanel.ReadAsync(v,0,42,"military","battle:1001:instant:assault",null,
                (_,_,_)=>throw new InvalidOperationException("Unexpected hypothetical query."),CancellationToken.None).GetAwaiter().GetResult();
            Assert(!denied.Succeeded,"Arbitrary mode accepted.");
            v.Military.ActiveSieges[0].SiegeState="";
            Assert(CombatPreviewChecks.InstantMode(v,1001)==null,"Unknown siege state guessed.");
            v.Military.ActiveSieges[0].SiegeState="Assault";
            Assert(CombatPreviewChecks.InstantMode(v,1001)=="PlannedAssault","Assault not bound.");
        });
        Run("Cycle3A-P0-1: Instant battle preview enforces RequireManualBattles, CanHumanInstantResolve and hidden-enemy FoW guards", () =>
        {
            var view = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: false);

            // Session & palette manual-battle enforcement
            Assert(EmpireTurnToolSession.IsManualBattleInstantPreviewBlocked("view_panel",
                       new Dictionary<string, string> { ["tab"] = "military", ["targetId"] = "battle:1001:instant" }) &&
                   EmpireTurnToolSession.IsManualBattleInstantPreviewBlocked("view_panel",
                       new Dictionary<string, string> { ["tab"] = "military", ["targetId"] = "battle:1001:instant:assault" }) &&
                   !EmpireTurnToolSession.IsManualBattleInstantPreviewBlocked("view_panel",
                       new Dictionary<string, string> { ["tab"] = "military", ["targetId"] = "battle:1001:retreat" }) &&
                   !EmpireTurnToolSession.IsManualBattleInstantPreviewBlocked("view_panel",
                       new Dictionary<string, string> { ["tab"] = "military", ["targetId"] = "battle:1001" }),
                "IsManualBattleInstantPreviewBlocked must match only battle:<id>:instant selectors.");

            var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
            EmpireTurnToolSession.OnlyManualBattleInput(palette);
            int vpIdx = palette.ActiveToolNames.IndexOf("view_panel");
            string vpJson = vpIdx >= 0 ? System.Text.Json.JsonSerializer.Serialize(palette.OpenAiTools[vpIdx]) : "";
            Assert(vpIdx >= 0 && !vpJson.Contains(":instant", StringComparison.Ordinal),
                "OnlyManualBattleInput must remove :instant preview advertisement from view_panel schema.");

            static ToolProcessOutcome RejectBeforeBridge(EmpireCompleteHumanView v, string selector, bool manual = false) =>
                LiveCombatPreviewPanel.ReadAsync(
                    v, 0, 42, "military", selector, null,
                    (_, _, _) => throw new InvalidOperationException("Bridge must not be called when preflight rejects."),
                    CancellationToken.None, requireManualBattles: manual).GetAwaiter().GetResult();

            // 1) Session RequireManualBattles=true rejects before Bridge
            var manualCfg = RejectBeforeBridge(view, "battle:1001:instant", manual: true);
            Assert(!manualCfg.Succeeded && manualCfg.ErrorCode == "ManualBattles" &&
                   manualCfg.Feedback.Contains("Do not retry", StringComparison.Ordinal),
                $"Manual-battle config must block instant preview cleanly. Got: {manualCfg.ErrorCode} | {manualCfg.Feedback}");

            // 2) Battle ViewerTurn.RequireManualBattles=true rejects before Bridge and in CombatPreviewChecks
            var manualBattleView = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: true);
            Assert(!CombatPreviewChecks.CanInstantResolveBattle(manualBattleView, 1001UL),
                "CanInstantResolveBattle must reject when ViewerTurn.RequireManualBattles=true.");
            var manualTurnRes = RejectBeforeBridge(manualBattleView, "battle:1001:instant");
            Assert(!manualTurnRes.Succeeded && manualTurnRes.ErrorCode == "ManualBattles",
                $"ViewerTurn.RequireManualBattles must block instant preview. Got: {manualTurnRes.ErrorCode}");

            // 3) CanHumanInstantResolve=false and null (unknown) both fail closed
            foreach (bool? flag in new bool?[] { false, null })
            {
                var blocked = BuildCycle3ACombatView(canInstantResolve: flag, manualBattles: false);
                Assert(!CombatPreviewChecks.CanInstantResolveBattle(blocked, 1001UL),
                    $"CanInstantResolveBattle must reject CanHumanInstantResolve={flag?.ToString() ?? "null"}.");
                var res = RejectBeforeBridge(blocked, "battle:1001:instant");
                Assert(!res.Succeeded && res.ErrorCode == "CombatPreviewOutOfScope",
                    $"CanHumanInstantResolve={flag?.ToString() ?? "null"} must reject preflight. Got: {res.ErrorCode}");
            }

            // 4) Hidden enemy unit in report fails closed
            var hiddenEnemyView = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: false);
            hiddenEnemyView.Military.ActiveBattles[0].Report!.Units.Add(new BattleReportUnitDto
            {
                EmpireIndex = 1, UnitGuid = 962UL, BattleUnitGuid = 9620UL, IsVisibleToViewer = false, IsDead = false
            });
            Assert(!CombatPreviewChecks.CanInstantResolveBattle(hiddenEnemyView, 1001UL),
                "CanInstantResolveBattle must reject when a live enemy report unit is not visible.");
            var hiddenPre = RejectBeforeBridge(hiddenEnemyView, "battle:1001:instant");
            Assert(!hiddenPre.Succeeded && hiddenPre.ErrorCode == "CombatPreviewOutOfScope",
                $"Hidden enemy report unit must reject preflight. Got: {hiddenPre.ErrorCode}");

            // Legacy failures must not turn into a hidden-unit signal.
            ToolProcessOutcome Failed(string? status) => LiveCombatPreviewPanel.ReadAsync(
                view, 0, 42, "military", "battle:1001:instant", null,
                (req, _, _) => Task.FromResult<NativeCombatQueryResponse?>(status==null ? null : new NativeCombatQueryResponse
                {
                    Selection = req, SandboxFrame = 100, Succeeded = false, RequestStatus = status
                }), CancellationToken.None).GetAwaiter().GetResult();
            var absent=Failed(null);
            foreach(string status in new[]{"HiddenEnemyUnits","DispatchUnavailable","Stale","Unavailable","Timeout"})
            {
                var result=Failed(status);
                Assert(!result.Succeeded && result.ErrorCode==absent.ErrorCode && result.Feedback==absent.Feedback &&
                    !result.Feedback.Contains("hidden",StringComparison.OrdinalIgnoreCase),
                    "Failed reads must be indistinguishable at the player boundary.");
            }

            // 6) Bridge source contract: L1 visibility + IsCollectionInvisible + IsManualBattleSeat + CanHumanInstantResolve
            string previewSrc = V065Source("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs");
            string opsSrc = V065Source("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs");
            Assert(previewSrc.Contains("LlmTurnBarrierController.IsManualBattleSeat(viewer)", StringComparison.Ordinal) &&
                   previewSrc.Contains("CanHumanInstantResolve != true", StringComparison.Ordinal) &&
                   previewSrc.Contains("CombatPreviewAllEnemyContendersVisible", StringComparison.Ordinal) &&
                   previewSrc.Contains("CombatPreviewAllSimplifiedEnemiesVisible", StringComparison.Ordinal) &&
                   !previewSrc.Contains("\"HiddenEnemyUnits\"", StringComparison.Ordinal) &&
                   opsSrc.Contains("IsCollectionInvisible", StringComparison.Ordinal),
                "Bridge instant battle preview must enforce manual-seat lock, CanHumanInstantResolve==true, and L1 stealth/visibility checks.");
        });

        Run("Cycle3A-P0-2: Army-addressed infiltrate_fx:active and stealing_trade plus (x,y) coordinate selectors", () =>
        {
            var view = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: false);

            // Army-addressed active infiltration (without exposing global PoolAllocationIndex)
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:active:501", out var infArmy) &&
                   infArmy != null && infArmy.Kind == CombatPreviewChecks.InfiltrationEffectsKind &&
                   infArmy.ArmyGuid == 501UL && !infArmy.InfiltrationInfoIndex.HasValue && !infArmy.TileIndex.HasValue,
                "infiltrate_fx:active:501 must parse as army-addressed active infiltration.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:active:army:501", out var infArmy2) &&
                   infArmy2 != null && infArmy2.ArmyGuid == 501UL && !infArmy2.InfiltrationInfoIndex.HasValue,
                "infiltrate_fx:active:army:501 must parse as army-addressed active infiltration.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:active:0", out var infIdx) &&
                   infIdx != null && infIdx.InfiltrationInfoIndex == 0 && !infIdx.ArmyGuid.HasValue,
                "infiltrate_fx:active:0 legacy fallback must remain supported.");

            // Army-addressed stealing_trade (without exposing global PoolAllocationIndex)
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealing_trade:army:501", out var stArmy) &&
                   stArmy != null && stArmy.Kind == CombatPreviewChecks.StealingTradeKind &&
                   stArmy.ArmyGuid == 501UL && !stArmy.StealingTradeInfoIndex.HasValue,
                "stealing_trade:army:501 must parse as army-addressed stealing_trade.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "stealing_trade:0", out var stIdx) &&
                   stIdx != null && stIdx.StealingTradeInfoIndex == 0 && !stIdx.ArmyGuid.HasValue,
                "stealing_trade:0 legacy fallback must remain supported.");

            // End-to-end active infiltration by armyId (no PoolAllocationIndex leak)
            var resInf = LiveCombatPreviewPanel.ReadAsync(view, 0, 42, "military", "infiltrate_fx:active:501", null,
                (req, _, _) => Task.FromResult<NativeCombatQueryResponse?>(new NativeCombatQueryResponse
                {
                    Selection = req, SandboxFrame = 100, Succeeded = true, RequestStatus = "Completed",
                    InfiltrationEffects = new InfiltrationEffectsPreviewDto
                    {
                        InfiltrationInfoIndex = null, InfiltrationType = "WatchCity",
                        ArmyGuid = 501UL, UnitGuid = 601UL, TileIndex = 25, Effects = "Reveals city vision."
                    }
                }), CancellationToken.None).GetAwaiter().GetResult();
            Assert(resInf.Succeeded && resInf.Feedback.Contains("Mode: `active`", StringComparison.Ordinal) &&
                   !resInf.Feedback.Contains("InfiltrationInfoIndex:", StringComparison.Ordinal) &&
                   resInf.Feedback.Contains("ArmyGuid: `501`", StringComparison.Ordinal),
                $"Army-addressed active infiltration formatting mismatch:\n{resInf.Feedback}");

            // SafeResponse rejects leaked InfiltrationInfoIndex when queried by ArmyGuid
            var leakInfReq = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 42,
                Kind = CombatPreviewChecks.InfiltrationEffectsKind, ArmyGuid = 501UL
            };
            var leakInfResp = new NativeCombatQueryResponse
            {
                Selection = leakInfReq, SandboxFrame = 100, Succeeded = true,
                InfiltrationEffects = new InfiltrationEffectsPreviewDto
                {
                    InfiltrationInfoIndex = 7, InfiltrationType = "WatchCity", ArmyGuid = 501UL, TileIndex = 25
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, leakInfReq, leakInfResp),
                "Army-addressed infiltration response leaking PoolAllocationIndex must fail SafeResponse.");

            // End-to-end stealing_trade by armyId (StealingTradeInfoIndex == -1, no global slot leak)
            var resTrade = LiveCombatPreviewPanel.ReadAsync(view, 0, 42, "military", "stealing_trade:army:501", null,
                (req, _, _) => Task.FromResult<NativeCombatQueryResponse?>(new NativeCombatQueryResponse
                {
                    Selection = req, SandboxFrame = 100, Succeeded = true, RequestStatus = "Completed",
                    StealingTrade = new StealingTradeBreakdownPreviewDto
                    {
                        StealingTradeInfoIndex = -1, ArmyGuid = 501UL, TileIndex = 25, Column = 5, Row = 1,
                        IsStealing = true, SetupDurationRemaining = 0,
                        KnownEmpires = new List<StealingTradeEmpireBreakdownDto>()
                    }
                }), CancellationToken.None).GetAwaiter().GetResult();
            Assert(resTrade.Succeeded && resTrade.Feedback.Contains("ArmyGuid: `501`", StringComparison.Ordinal) &&
                   !resTrade.Feedback.Contains("StealingTradeInfoIndex:", StringComparison.Ordinal),
                $"Army-addressed stealing_trade failed:\n{resTrade.Feedback}");

            var leakTradeReq = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 42,
                Kind = CombatPreviewChecks.StealingTradeKind, ArmyGuid = 501UL
            };
            var leakTradeResp = new NativeCombatQueryResponse
            {
                Selection = leakTradeReq, SandboxFrame = 100, Succeeded = true,
                StealingTrade = new StealingTradeBreakdownPreviewDto
                {
                    StealingTradeInfoIndex = 4, ArmyGuid = 501UL, TileIndex = 25,
                    KnownEmpires = new List<StealingTradeEmpireBreakdownDto>()
                }
            };
            Assert(!CombatPreviewChecks.SafeResponse(view, view, leakTradeReq, leakTradeResp),
                "Army-addressed stealing_trade leaking global pool index must fail SafeResponse.");

            // (x,y) coordinate conversion on 20x20 grid: (5,1) -> 25, (6,1) -> 26
            Assert(LiveCombatPreviewPanel.TryParseSelector("military", "airport:501:6,1:5,1", view, out var airXy) && airXy?.DepartureTileIndex == 26 && airXy.ArrivalTileIndex == 25 &&
                   LiveCombatPreviewPanel.TryParseSelector("military", "airport:501:26:5,1", view, out var airMix) && airMix?.DepartureTileIndex == 26 && airMix.ArrivalTileIndex == 25 &&
                   LiveCombatPreviewPanel.TryParseSelector("military", "battle:1001:join:501:5,1", view, out var joinXy) && joinXy?.TileIndex == 25 &&
                   LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:501:WatchCity:5,1", view, out var inf4Xy) && inf4Xy?.TileIndex == 25 &&
                   LiveCombatPreviewPanel.TryParseSelector("military", "infiltrate_fx:501:601:TrackArmy:5,1", view, out var inf5Xy) && inf5Xy?.TileIndex == 25 && inf5Xy.UnitGuid == 601UL &&
                   LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:5,1", view, out var rtXy) && rtXy?.TileIndex == 25,
                "x,y coordinate selector conversion failed.");
            Assert(!LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:20,1", view, out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "airport:501:0,20:5,1", view, out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:-1,1", view, out _) &&
                   !LiveCombatPreviewPanel.TryParseSelector("military", "ransack_trade:1,2,3", view, out _),
                "Out-of-bounds and malformed x,y selectors must be rejected.");

            // Bridge source contracts for PoolAllocationIndex == i && matches != 1
            string opsSrc = V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs");
            string extSrc = V065Code("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs");
            Assert(opsSrc.Contains("info.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   opsSrc.Contains("matches != 1", StringComparison.Ordinal) &&
                   extSrc.Contains("st.PoolAllocationIndex != i", StringComparison.Ordinal) &&
                   extSrc.Contains("matches != 1", StringComparison.Ordinal),
                "Bridge army-addressed infiltration/stealing_trade scans must require PoolAllocationIndex==i and matches==1.");
        });

        Run("Cycle3A-P0-3/P0-4: Pool-slot invariants in Society previews and Terraformation hex FoW guard on Bridge", () =>
        {
            string socSrc = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs");
            string empSrc = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs");
            Assert(socSrc.Contains("if (info.PoolAllocationIndex != i || info.EmpireIndex != viewer", StringComparison.Ordinal) &&
                   !socSrc.Contains("if (!CompleteHumanStateExtractor.PlayerNarrativeMenu(info, i, viewer, def))\n                    return false;", StringComparison.Ordinal) &&
                   !socSrc.Contains("if (!CompleteHumanStateExtractor.PlayerNarrativeMenu(info, i, viewer, def))\r\n                    return false;", StringComparison.Ordinal) &&
                   socSrc.Contains("if (osm.PoolAllocationIndex != i || osm.ReceivingEmpireIndex != viewer", StringComparison.Ordinal),
                "LiveFindPendingNarrativeEvent and LiveFindOsmosisEvent must enforce PoolAllocationIndex==i and continue on mismatch.");
            Assert(empSrc.Contains("IncludeHexesForEmpirePreview", StringComparison.Ordinal) &&
                   empSrc.Contains("EmpirePreviewChecks.TerraformationKind", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.cs must enable includeHexes for TerraformationKind at both before and after snapshots.");

            // Verify EmpirePreviewChecks rejects unexplored Terraformation tiles when HexTilesIncluded=true
            var view = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: false);
            var tReq = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 42,
                Kind = EmpirePreviewChecks.TerraformationKind, SettlementGuid = 791UL, DefinitionName = "Terraformation_Forest"
            };
            var tResp = new NativeEmpireQueryResponse
            {
                Selection = tReq, SandboxFrame = 100, Succeeded = true,
                Terraformation = new TerraformationPreviewDto
                {
                    SettlementGuid = 791UL, TerraformationName = "Terraformation_Forest",
                    ValidTiles = new List<TerraformationValidTileDto> { new() { TileIndex = 28, Column = 8, Row = 1 } } // unexplored!
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, tReq, tResp),
                "Terraformation SafeResponse must reject unexplored tile when HexTilesIncluded=true.");
            tResp.Terraformation.ValidTiles[0] = new TerraformationValidTileDto { TileIndex = 25, Column = 5, Row = 1 };
            Assert(EmpirePreviewChecks.SafeResponse(view, view, tReq, tResp),
                "Terraformation SafeResponse must accept explored tile.");
        });

        Run("Audit18.18 T356: fogged cities must not bypass visibility through legacy control metadata", () =>
        {
            const string legacy="""{"EmpireIndex":3,"IsAlive":true,"Turn":356,"SandboxFrame":18,"OwnOccupiedHomeCities":[{"SettlementGuid":923,"Name":"UnverifiedCity","OccupyingEmpireIndex":0,"OccupyingEmpireName":"HiddenParty","CenterX":4,"CenterY":2,"IsCenterVisible":false}]}""";
            var v=TacticalView(3);
            v.Meta=System.Text.Json.JsonSerializer.Deserialize<TurnMetaAndVictoryState>(legacy)!;
            v.Economy.CityCounts=new(){ViewerEmpireIndex=3,Turn=356,SandboxFrame=18,OccupiedCityCount=2,CapturedCityCount=0};
            v.Map.VisibleOccupiedCities=[];
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0}];
            var output=new StringBuilder();
            OccupationReading.AppendPanel(output,v);
            var text=output.ToString()+OccupationReading.Status(v)+System.Text.Json.JsonSerializer.Serialize(v.Meta);
            Assert(text.Contains("OccupiedCityCount=2") && text.Contains("VisibleOccupiedCenterTiles=[]") &&
                !text.Contains("OwnOccupiedHomeCities") && !text.Contains("UnverifiedCity") && !text.Contains("HiddenParty") &&
                !text.Contains("(4,2)"), "Fogged occupation metadata appeared in a new player projection.");
            string occ=V065Source("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs");
            Assert(!occ.Contains("\"OccupiedCities\"") && occ.Contains("game.IsPositionVisibleFor(tile,viewer)") &&
                occ.Contains("CurrentOccupation(") && occ.Contains("CityControlVisibility.Center(v,row)"),
                "Occupied-city detail must require same-seat current center visibility.");
        });

        Run("Cycle3A-5: SavedWarScore, WhitePeace preview regardless of IsAvailable, Siege CurrentRound null, SpyingOsmosis, P2-4 & P2-1", () =>
        {
            // DTO zero-defaults
            var freshRel = new MajorDiplomaticRelationDto();
            Assert(freshRel.MySavedWarScoreFromPreviousConflictExact == null &&
                   freshRel.TheirSavedWarScoreFromPreviousConflictExact == null,
                "Saved war score fields on MajorDiplomaticRelationDto must default to null.");
            Assert(new CulturalOsmosisDto().SpyingOsmosis == null,
                "CulturalOsmosisDto.SpyingOsmosis must default to null.");

            // WarAndVassalPanels: SavedWarScoreFromPreviousConflict renders when non-war and > 0m
            var relSaved = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, IsAtWar = false,
                MySavedWarScoreFromPreviousConflictExact = 35m,
                TheirSavedWarScoreFromPreviousConflictExact = 0m
            };
            string detailSaved = EnginePanelInspector.FormatWarSupportPanelDetail(relSaved);
            Assert(detailSaved.Contains("SavedWarScoreFromPreviousConflict=`yours=35, theirs=0`", StringComparison.Ordinal),
                $"Expected SavedWarScoreFromPreviousConflict line, got:\n{detailSaved}");

            var relZeroSaved = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, IsAtWar = false,
                MySavedWarScoreFromPreviousConflictExact = 0m,
                TheirSavedWarScoreFromPreviousConflictExact = 0m
            };
            Assert(!EnginePanelInspector.FormatWarSupportPanelDetail(relZeroSaved).Contains("SavedWarScoreFromPreviousConflict", StringComparison.Ordinal),
                "SavedWarScoreFromPreviousConflict must be omitted when both sides are 0m.");

            // ProposeEndWarTreaty / DeclareSurpriseWar previews render even when IsAvailable == false
            string wpTag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(new DiplomaticActionOptionDto
            {
                Action = "ProposeEndWarTreaty", IsAvailable = false, FailureFlags = "NotEnoughInfluence",
                LocalWarScoreThatWillBeSaved = 20m, OtherWarScoreThatWillBeSaved = 5m
            });
            string swTag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(new DiplomaticActionOptionDto
            {
                Action = "DeclareSurpriseWar", IsAvailable = false, FailureFlags = "WrongMoral",
                OtherEmpiresLeverageGain = 15m
            });
            Assert(wpTag.Contains("local=20, other=5", StringComparison.Ordinal) &&
                   swTag.Contains("Leverage change for each non-allied empire=15", StringComparison.Ordinal),
                $"Action previews must render when IsAvailable=false. Got: {wpTag} | {swTag}");

            // P2-4: WarDiplomacyDetailPanels prints "unknown" when TotalWarScoreExact is null, "0" when 0m
            var view = BuildCycle3ACombatView(canInstantResolve: true, manualBattles: false);
            var warRel = new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, IsAtWar = true, DiplomaticState = "War" };
            var wsPanel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(view, warRel, new DiplomaticDetailResponse
            {
                SandboxFrame = 100,
                MyWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = null },
                TheirWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = 0m }
            });
            Assert(wsPanel.Contains("- Total War Score: `unknown`", StringComparison.Ordinal) &&
                   wsPanel.Contains("- Total War Score: `0`", StringComparison.Ordinal),
                $"WarDiplomacyDetailPanels must distinguish null ('unknown') from 0m ('0'). Got:\n{wsPanel}");

            // Bridge source contracts for Cycle 3A items
            string dipExtSrc = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string dipL1Src = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            string brrSrc = V065Source("src/HumankindLLMBridge/BattleRoundReader.cs");
            string socExtSrc = V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            string dipOrdSrc = V065Code("src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");
            string bilOrdSrc = V065Code("src/HumankindLLMBridge/Orders/BilateralOrders.cs");

            Assert(!dipExtSrc.Contains("if (option.IsAvailable && hasSimContext", StringComparison.Ordinal) &&
                   !dipL1Src.Contains("|| !row.IsAvailable", StringComparison.Ordinal) &&
                   dipL1Src.Contains("WarScoreFromPreviousConflict", StringComparison.Ordinal) &&
                   dipL1Src.Contains("TryGetSavedWarScoresFromPreviousConflict", StringComparison.Ordinal) &&
                   dipExtSrc.Contains("MySavedWarScoreFromPreviousConflictExact", StringComparison.Ordinal),
                "Diplomacy extractor & L1 access must forward war-score/leverage previews regardless of IsAvailable and populate SavedWarScoreFromPreviousConflict.");
            Assert(brrSrc.Contains("BattlePhase.ProjectRound(battleState, rawCurrentRound)", StringComparison.Ordinal) &&
                   BattlePhase.ProjectRound("Siege",-1) == null && BattlePhase.ProjectRound("Siege",0) == 0,
                "Only the native siege pre-round marker projects to no active round.");
            Assert(socExtSrc.Contains("SpyingOsmosis = osm.SpyingOsmosis", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor must forward CulturalOsmosisEventInfo.SpyingOsmosis.");
            Assert(!dipOrdSrc.Contains("IndexOf(\"Surrender\"", StringComparison.Ordinal) &&
                   !dipOrdSrc.Contains("IndexOf(\"GiftProposition\"", StringComparison.Ordinal) &&
                   dipOrdSrc.Contains("IsDedicatedChannelDiplomaticAction", StringComparison.Ordinal) &&
                   !bilOrdSrc.Contains("EndsWith(\"Agreement\"", StringComparison.Ordinal) &&
                   bilOrdSrc.Contains("IsAgreementReplyAction", StringComparison.Ordinal),
                "P2-1: DiplomacyAndCongressOrders & BilateralOrders must use typed DiplomaticAction enum checks instead of string IndexOf/EndsWith.");
        });
    }

    private static EmpireCompleteHumanView BuildCycle3ACombatView(bool? canInstantResolve, bool manualBattles)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17", GameId = "game-c3a", LoadId = "load-c3a", Turn = 42, SandboxFrame = 100,
                WorldWidth = 20, WorldHeight = 20, EmpireIndex = 0, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true },
                    new() { EmpireIndex = 1, IsSelf = false }
                }
            }
        };
        view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 791UL, Name = "Babylon", Status = "City" });
        view.Map.HexTilesIncluded = true;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 1 });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 26, Column = 6, Row = 1, TerritoryIndex = 3, VisibilityState = "Detected" });
        view.Military.AirportTileIndices.Add(26);
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 501UL, OwnerEmpireIndex = 0, TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 3,
            Units = new List<UnitCompleteState> { new() { UnitGuid = 601UL, DefinitionName = "Unit_Era1_Scout" } }
        });
        view.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 1001UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, IsFinished = false,
            BattleState = "Confirmation", CanHumanInstantResolve = canInstantResolve,
            ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Confirmation", RequireManualBattles = manualBattles },
            Report = new BattleReportDto
            {
                Available = true, CanHumanInstantResolve = canInstantResolve,
                Units = new List<BattleReportUnitDto>
                {
                    new() { EmpireIndex = 0, UnitGuid = 601UL, BattleUnitGuid = 6010UL, IsVisibleToViewer = true },
                    new() { EmpireIndex = 1, UnitGuid = 961UL, BattleUnitGuid = 9610UL, IsVisibleToViewer = true }
                }
            }
        });
        view.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
        {
            ArmyGuid = 501UL, ArmyEmpireIndex = 0, TargetEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1,
            InfiltrationType = "WatchCity"
        });
        view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
        {
            AllocationVerified = true, StealerEmpireIndex = 0, TileIndex = 25, Column = 5, Row = 1, IsStealing = true
        });
        return view;
    }
}
