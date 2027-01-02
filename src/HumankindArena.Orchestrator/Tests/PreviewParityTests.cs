using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreviewParityTests(Action<string, Action> Run)
    {
        RunApproach11Tests(Run);
        RunPreviewIdentity318Tests(Run);
        Run("A district assault reports a later diplomatic observation separately from the original engine ticket",()=>
        {
            var result=new GameActionResultDto{OrderType="OrderCreateBattle",PostOrderResponse="Invalid",
                ValidationFrame=441,ValidationStatus="Rechecked",
                ValidationReadings=[
                    new(){Source="DepartmentOfBattles.ValidateBattleCreation",Accepted=true},
                    new(){Source="DepartmentOfForeignAffairs.HasAttackDiplomaticAbility",Accepted=false}]};
            string Detail()=>SimulationOrderToolHandler.DirectCheckDetail(result);
            string text=Detail();
            Assert(text.Contains("441") && text.Contains("HasAttackDiplomaticAbility=False") &&
                result.EngineFailureFlags==null && result.PostOrderResponse=="Invalid","A later flag replaced a ticket.");
            result.ValidationReadings[0].Accepted=false;
            Assert(Detail()=="","Impossible sequence of checks.");
            result.ValidationReadings[0].Accepted=true;
            result.ValidationFrame=null;Assert(Detail()=="","A later observation with no date was trusted.");
            result.ValidationFrame=441;result.OrderType="OrderGoToAndCreateBattle";
            Assert(Detail()=="","Projected a direct verdict onto a routed order.");
        });
        Run("A preview must bind the same player, load, target and current visible approach",()=>
        {
            for (int i=0;i<4;i++)
            {
                var v=FieldView(i);
                var p=new BattlePreviewDto
                {
                    ViewerEmpireIndex=i,AttackerEmpireIndex=i,AttackerArmyGuid=33,AttackerTileIndex=0,AttackerPositionTileIndex=1,
                    Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,GameId=v.Meta.GameId,ResultFrame=v.Meta.SandboxFrame,
                    DefenderEmpireIndex=(i+1)%4,DefenderGuid=500,DefenderKind="Army",BattleTileIndex=2,
                    Succeeded=true,IsValid=true,EngineValid=true,IsFinished=false,RequestStatus="Completed",
                    Attacker=new(){EmpireIndex=i,MainCombatStrength=53},Defender=new(){EmpireIndex=(i+1)%4},
                    ApproachStatus=FieldApproachStatus.PathFound,PathResultStatus="Success"
                };
                var r=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(new() {
                    {"targetArmyId","500"},{"maxTurns","30"},{"forcedPenultimateTile","1"}
                },v,33).Request!;
                bool Ok()=>PlayerViewBoundary.VisibleBattlePreview(v,r,p);
                Assert(r.Approach?.MaxTurns==30 && Ok(),"Valid preview lost.");
                var render=InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies.Single(a=>a.ArmyGuid==33),p,33);
                Assert(render.Contains("Direct attack order = UNVERIFIED") && render.Contains("MainStr=`unknown`") &&
                    render.Contains("PathResultStatus=Success"),"A preview cannot prove order success or reveal masked strength.");
                p.DirectOrderAllowed=true;
                Assert(!Ok(),"A routed preview must never carry a direct-order decision.");
                var approach=r.Approach;
                r.Approach=null;
                p.AttackerPositionTileIndex=0;
                p.DirectOrderAllowed=false;
                Assert(Ok(),"A direct rejection and valid preview can coexist.");
                string blocked=InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies.Single(a=>a.ArmyGuid==33),p,33);
                Assert(blocked.Contains("direct order check failed") && blocked.Contains("No order sent"),
                    "Native refusal was hidden behind a valid preview.");
                p.BattleCreationAllowed=true;p.AttackDiplomaticAbility=false;
                string denied=InspectionAndMetaToolHandler.FormatBattlePreviewResult(v,v.Military.OwnArmies.Single(a=>a.ArmyGuid==33),p,33);
                Assert(Ok() && denied.Contains("HasAttackDiplomaticAbility=False") && !denied.Contains("VALID battle combination"),
                    "The direct denial disappeared behind the matchup.");
                p.BattleCreationAllowed=false;Assert(!Ok(),"Diplomatic check present when the first predicate failed.");
                p.BattleCreationAllowed=true;p.DirectOrderAllowed=true;
                Assert(!Ok(),"Conflicting eligibility accepted.");
                p.DirectOrderAllowed=null;Assert(!Ok(),"An orphan diplomatic check was accepted.");
                p.BattleCreationAllowed=null;p.AttackDiplomaticAbility=null;
                r.Approach=approach;p.AttackerPositionTileIndex=1;p.DirectOrderAllowed=null;
                p.LoadId="another";Assert(!Ok(),"Different load.");p.LoadId=r.ExpectedLoadId;
                p.ResultFrame--;Assert(!Ok(),"Stale frame.");p.ResultFrame++;
                p.DefenderGuid=501;Assert(!Ok(),"Changed target.");p.DefenderGuid=500;
                p.AttackerPositionTileIndex=0;Assert(!Ok(),"Forced origin ignored.");p.AttackerPositionTileIndex=1;
                p.BattleAreaTileIndices.Add(3);Assert(!Ok(),"Fog tile exposed.");p.BattleAreaTileIndices.Clear();
                p.Defender.Units.Add(new(){EmpireIndex=(i+1)%4,ArmyGuid=500,TileIndex=2,UnitGuid=100,IsVisibleToViewer=true});
                Assert(!Ok(),"Enemy unit identifier exposed.");p.Defender.Units[0].UnitGuid=null;
                Assert(Ok(),"A visible public defender was lost.");
                p.InstantForecast=new();Assert(!Ok(),"AI-only forecast was forwarded.");
            }
        });

        Run("Only explicit preview selectors and player path options are accepted",()=>
        {
            var v=FieldView();
            BattlePreviewRequestDto? Parse(params (string k,string v)[] args)=>
                InspectionAndMetaToolHandler.BuildBattlePreviewRequest(args.ToDictionary(a=>a.k,a=>a.v),v,33).Request;
            Assert(Parse(("targetCityId","2,0"))==null && Parse(("targetId","500"),("targetTileIndex","2"))==null &&
                   Parse(("targetDistrictId","333"),("targetY","x"))==null && Parse(("targetCityId","0"))==null &&
                   Parse(("targetArmyId","500"),("acceptHostileAtDestination","true"))==null,
                "Guessed or silently ignored a malformed selector.");
            var p=Parse(("targetX","2"),("targetY","0"));
            Assert(p?.TargetTileIndex==2 && p.Approach==null,"Direct selection guessed a path.");
            Assert(Parse(("targetDistrictId","33"))?.TargetDistrictGuid==33 &&
                Parse(("targetCityId","33"))?.TargetSettlementGuid==33,"City/district selector changed.");
        });

        Run("Battle rejection, delayed reply and timeout cannot substitute a second submission",()=>
        {
            var source=Batch2SourceFiles(new[]{"src/HumankindLLMBridge/Orders","src/HumankindArena.Orchestrator/Tools"},true);
            var rows=source.Select(File.ReadAllText).ToArray();
            Assert(rows.All(t=>!t.Contains("CanRetryWithApproach(") && !t.Contains("TryRetryOuterDistrictPreviewAsync(") &&
                !t.Contains("TryResolveNonArmyAttackTargetAsync(")),"Substitution route reintroduced.");
            Assert(rows.Count(t=>t.Contains("TryPreviewBattleAsync(ctx.EmpireIndex,"))==1,
                "Live preview must have exactly one dispatch site.");
        });

        Run("Reinforcements require a viewer-visible live candidate and cannot redirect to an arbitrary tile", () =>
        {
            var view = V065BattleView(1);
            var cmd = new GameActionCommandDto
            {
                ActionType = "reinforce_battle",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["battleGuid"] = "71" }
            };
            string? Check() => SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            string? missing = Check();
            var battle = new BattleCompleteState { BattleGuid = 71, AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleState = "ContenderRound", ViewerTurn = new() { EmpireIndex = 1, OwnContenderVerified = true,
                    BattleState = "ContenderRound", VisibleReinforcementEdges = new() { 500 }, VisibleArenaTiles = new() { 500 } } };
            view.Military.ActiveBattles.Add(battle);
            Assert(missing?.Contains("ReinforcementUnavailable") == true && Check() == missing,
                "Unknown battles and battles with no listed candidate must return the same response.");
            var candidate = new BattleReinforcementDto
            {
                ArmyGuid = 501, EmpireIndex = 2, CanJoin = true, IsVisibleToViewer = true, OwnCandidate = true,
                TileIndex = view.Military.OwnArmies.Single(a=>a.ArmyGuid==501).TileIndex
            };
            battle.Reinforcements.Add(candidate);
            Assert(Check() == missing, "A different empire's candidate cannot authorize joining.");
            candidate.EmpireIndex = 1;
            candidate.IsVisibleToViewer = false;
            Assert(Check() == missing, "An invisible candidate cannot authorize joining.");
            candidate.IsVisibleToViewer = true;
            candidate.OwnCandidate = false;
            Assert(Check() == missing, "An unverified actor cannot authorize joining.");
            candidate.OwnCandidate = true;
            Assert(Check() == null, "An active, visible, eligible own reinforcement must permit a direct join.");
            cmd.Parameters["tileIndex"] = "500";
            Assert(Check()?.Contains("ReinforcementDestination") == true, "Direct admission cannot implicitly move an army.");
            cmd.ActionType = "goto_and_join_battle";
            var hex = new HexTileCompleteState { TileIndex = 500, VisibilityState = "ExploredFogged" };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState> { hex };
            Assert(Check()?.Contains("ReinforcementDestination") == true, "A fogged destination must be withheld.");
            hex.VisibilityState = "LiveVisible";
            Assert(Check() == null, "The visible reinforcement destination must be accepted.");
            cmd.Parameters["tileIndex"] = "499";
            Assert(Check()?.Contains("ReinforcementDestination") == true, "An unrelated tile is not an approach destination.");
            battle.IsFinished = true;
            Assert(Check() == missing, "Finished battles and unknown battles must behave identically.");
        });

        Run("City alternatives exclude occupied and fogged tiles, and never authorize a different defender", () =>
        {
            var view = V065BattleView(1);
            var army = view.Military.OwnArmies[0];
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { OwnerEmpireIndex = 2, TerritoryIndex = 29, SettlementGuid = 2155,
                        SettlementName = "Known city", ExploredRatio = 0.6f }
            };
            var hex = new HexTileCompleteState
            {
                TileIndex = 15 * 76 + 22, Column = 22, Row = 15, TerritoryIndex = 29,
                DistrictName = "District_Industry", VisibilityState = "LiveVisible"
            };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState> { hex };
            view.Meta.BridgeVersion="0.6.19";
            view.Meta.NumberOfMajorEmpires=4;
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=2});
            view.Map.ExploredTerritories[0].SettlementCenterTileIndex=15*76+23;
            InspectionAndMetaToolHandler.VisibleDistrictChoices(view,army,2155,out bool hidden);
            Assert(!hidden,"An explored ratio does not prove live city identity.");
            view.Map.ExploredHexTiles.Add(new(){TileIndex=15*76+23,Column=23,Row=15,TerritoryIndex=29,VisibilityState="LiveVisible"});
            var choices = InspectionAndMetaToolHandler.VisibleDistrictChoices(view, army, 2155, out bool known);
            Assert(known && choices.Count == 1 && InspectionAndMetaToolHandler.FormatVisibleDistrictChoices(choices).Contains("(22,15)"),
                "A visible adjacent district of a known city must be available as an explicit choice.");
            foreach (string visibility in new[] { "ExploredFogged", "Detected", "GodOmniscient" })
            {
                hex.VisibilityState = visibility;
                Assert(InspectionAndMetaToolHandler.VisibleDistrictChoices(view, army, 2155, out _).Count == 0,
                    "Only live player vision can offer a district.");
            }
            hex.VisibilityState = "LiveVisible";
            hex.VisibleArmyGuid = 3709;
            Assert(InspectionAndMetaToolHandler.VisibleDistrictChoices(view, army, 2155, out _).Count == 0,
                "Do not turn a city selection into a battle with a standing army.");
            hex.VisibleArmyGuid = 0;
            view.Map.ExploredTerritories[0].SettlementGuid = 0;
            var previous = InspectionAndMetaToolHandler.VisibleDistrictChoices(view, army, 2155, out bool previousKnown);
            var unknown = InspectionAndMetaToolHandler.VisibleDistrictChoices(view, army, 9999, out bool unknownKnown);
            Assert(!previousKnown && !unknownKnown &&
                   InspectionAndMetaToolHandler.FormatVisibleDistrictChoices(previous) ==
                   InspectionAndMetaToolHandler.FormatVisibleDistrictChoices(unknown),
                "Unresolved IDs must have the same nearby choices without any claim about the hidden center.");
            var preview = new BattlePreviewDto
            {
                Succeeded = true, IsValid = true, DefenderGuid = 2035, DefenderSettlementGuid = 2155,
                BattleTileIndex = hex.TileIndex, DefenderKind = "District"
            };
            Assert(InspectionAndMetaToolHandler.IsSameCityDistrictPreview(preview, 2155, hex.TileIndex),
                "Only the matching settlement and visible district identify a valid alternate preview.");
            Assert(!InspectionAndMetaToolHandler.IsSameCityDistrictPreview(preview, 2156, hex.TileIndex) &&
                   !InspectionAndMetaToolHandler.IsSameCityDistrictPreview(preview, 2155, hex.TileIndex + 1),
                "Reject another city or another tile.");
            preview.DefenderKind = "Army";
            Assert(!InspectionAndMetaToolHandler.IsSameCityDistrictPreview(preview, 2155, hex.TileIndex),
                "A field army can never satisfy a city preview.");
        });

        Run("Bridge path and preview endpoints share viewer and destination checks", () =>
        {
            const string dir = "src/HumankindLLMBridge/Orders/";
            string military = V065Code(dir + "MilitaryAndCombatOrders.cs");
            string route = V065Code(dir + "MilitaryAndCombatOrdersRoutePreview.cs");
            string battle = V065Code(dir + "BattlePreviewOrders.cs");
            string visibility = V065Code(dir + "BattlePreviewOrders.Visibility.cs");
            Assert(military.Contains("TryOrderPath(") && route.Contains("QueryPlayerPath(") &&
                   route.Contains("live.PathfindContext.EmpireIndex!=seat") && !route.Contains("AIPathfindManager") &&
                   route.Contains("result.Steps[result.StepCount-1].TileIndex!=tile") &&
                   route.Contains("route.Steps[count-2].TileIndex") && route.Contains("PathResultStatus.Success"),
                "Player movement and preview must use the native cursor and requested endpoint.");
            Assert(military.Contains("TryResolveVisibleAttackTarget(") && battle.Contains("TryResolveVisibleGuid(") &&
                   visibility.Contains("TryBuildArmyTarget(") && visibility.Contains("TryBuildDistrictTarget(") &&
                   battle.Contains("Fail(response,ReasonNotVisible,ReasonNotVisible)") && !battle.Contains("!inViewerBattle"),
                "Attacks and previews must use the same visible GUID gate, including for ongoing battles.");
            Assert(military.Contains("OrderGoToAndCreateBattle(") && battle.Contains("OrderExecutor.PreviewFieldApproach(") &&
                   !battle.Contains("PostAndWaitOrder("), "A preview can check the approach without issuing orders.");
        });
    }
}
