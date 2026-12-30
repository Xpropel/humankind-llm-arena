using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 tactical patch verification suite:
/// - SR18-MT-1 (FB#1/#2/#3 + IL #679): PlayerPath/PathFailureDetail group [Destination]/[Actor]
///   ahead of [Origin context], qualify diplomatic CanCrossTerritory=False, show own trespass flags,
///   and explain pre-A* PathResultStatus=6 detection-bit check while preserving fog &amp; SR03 pins.
/// - SR18-MT-2 (FB#4 + IL #679): Success route warning for acceptFriendlyAtDestination=true onto
///   an occupied own city center + MilitaryAndCombatToolDefs/MilitaryAndCombatOrders notes.
/// - SR18-MT-3 (#671 ActiveTradeTheftDto): Drops misleading SetupLeft=0 when IsStealing &amp; setup=0,
///   adds armyId/tile/Phase/stop hint while preserving finite/permanent/unknown timer strings.
/// - SR18-MT-4 (TC[382]/AA[128]): IsVerifiedInTransitGoToAndSettle + [RouteCommittedInTransit] tag.
/// - SR18-MT-5 (#668 A04): ExecuteMapHex emits marker-desync hint when tile marker disagrees.
/// - SR18-MT-6 (Order 153 + SR17-P1-1 + manuals): Order153Diag C# 7.3 purity, line caps, pinned
///   3000/20000/2 constants, and manuals/01 &amp; 04 IL truth clarifications.
/// </summary>
public static class SR18MilTacticalPatchTests
{
    private const int Seat = 0;
    private const int Foe = 2;
    private const int Width = 20;
    private const int Height = 20;

    public static void Register(Action<string, Action> run)
    {
        run("R279 read-only one-turn check stays attached to the exact live border denial", () =>
        {
            var v=BuildTacticalView(39,Seat,40,Foe,false);
            v.Meta.BridgeVersion="0.6.20";v.Meta.IsReady=false;v.Meta.NumberOfMajorEmpires=4;
            v.Meta.EmpireGuid=11;v.Meta.SeatObservationSequence=2;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1);
            var a=v.Military.OwnArmies.Single();
            a.IsAutoExplore=false;a.State="Idle";a.IsLocked=false;a.UnitsTotalCount=1;
            a.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false};
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=a.ArmyGuid;
            var tile=v.Map.ExploredHexTiles[1];
            var access=v.Diplomacy.MajorRelations.Single().ViewerAccess!;
            var ctx=new ToolSessionContext(v.Meta.Turn,Seat,new(),null!,null!,null!){CurrentRoundIndex=4};
            var cmd=new GameActionCommandDto{ActionId="a",ActionType="move_army",
                Parameters=new(){["armyGuid"]="14525",["maxTurns"]="2",["tileIndex"]="106"}};
            var r=new GameActionResultDto{ActionId="a",ActionType="move_army",OrderResponse="PlayerPathUnavailable",
                Succeeded=false,IsTimeout=false,OutcomeKind=OrderOutcomeKind.Failed,
                Message="A complete player route could not be confirmed. No order sent."};
            PlainMoveRead? Capture()=>PlainMoveRead.Capture(ctx,v,"a",cmd);
            var first=Capture()??throw new Exception("Plain denial fixture missing.");
            string Hint()=>first.Hint(ctx,v,"a",cmd,r);
            const string old=" Optional read-only map_route(armyId=\"14525\",x=6,y=5,maxTurns=2) searches only current live sight. It cannot authorize a move.";
            string positive=old+" maxTurns sets the search horizon. Border flags alone do not explain this result. "+PreviewReadAdvice.RangeRead(14525);
            Assert(Hint()==positive && Hint().Contains("range:14525:1") && !Hint().Contains("range:14525:2"),"Range inherited search horizon.");
            cmd.Parameters["maxTurns"]="1";
            Assert(Hint()=="" && Capture()?.Hint(ctx,v,"a",cmd,r)==positive.Replace("maxTurns=2","maxTurns=1"),"Wrong search horizon bound.");
            cmd.Parameters["maxTurns"]="2";cmd.Parameters.Add("acceptHostileAtDestination","false");
            Assert(Hint()=="","Explicit options silently removed.");cmd.Parameters.Remove("acceptHostileAtDestination");
            r.ActionId="b";Assert(Hint()=="","Cross-action advice.");r.ActionId="a";
            r.PostOrderResponse="Valid";Assert(Hint()=="","Posted advice.");r.PostOrderResponse=null;
            r.IsTimeout=true;Assert(Hint()=="","Applied to timeout.");r.IsTimeout=false;
            r.PathResultStatus="Fail";Assert(Hint()=="","Conflated unknown and Fail.");r.PathResultStatus=null;
            v.Meta.SeatObservationSequence++;Assert(Hint()=="","Stale input.");v.Meta.SeatObservationSequence--;
            v.Meta.LoadId="another";Assert(Hint()=="","Cross-load advice.");v.Meta.LoadId="sr18-l";
            tile.VisibilityState="ExploredFogged";Assert(Hint()=="","Disclosed a hidden stop.");tile.VisibilityState="LiveVisible";
            ctx.NeedsFreshViewBeforeNextMutation=true;Assert(Hint()==old,"Stale menu.");ctx.NeedsFreshViewBeforeNextMutation=false;
            a.OwnCondition.HasGoToAction=true;Assert(Hint()==old,"Existing route.");a.OwnCondition.HasGoToAction=false;
            a.OwnCondition.CanFurtherGoToAction=null;Assert(Hint()==old,"Missing route flag.");a.OwnCondition.CanFurtherGoToAction=false;
            access.ViewerEmpireIndex=1;Assert(Hint()==old,"Wrong viewer.");access.ViewerEmpireIndex=Seat;
            access.CanCrossTerritory=true;Assert(Hint()==old,"Changed the bare denial.");access.CanCrossTerritory=false;
            v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[1]);
            Assert(Hint()==old,"Duplicate authority.");v.Map.ExploredTerritories.RemoveAt(2);
            a.Units[0].MovementRatio=0f;Assert(Capture()?.Hint(ctx,v,"a",cmd,r)==old,"Spent movement.");a.Units[0].MovementRatio=1f;
            Assert(Hint()==positive && cmd.Parameters.Count==3 && !r.Succeeded && r.PostOrderResponse==null,"Read altered the order.");
        });

        run("R279 an unclassified district provides no invitation to send a combat order", () =>
        {
            var v=BuildTacticalView(39,Seat,40,Foe,false);
            var h=v.Map.ExploredHexTiles[1];h.DistrictName="Extension_Demo";
            var cmd=new GameActionCommandDto{ActionId="a",ActionType="move_army",
                Parameters=new(){["armyGuid"]="14525",["maxTurns"]="1",["tileIndex"]="106"}};
            var r=new GameActionResultDto{ActionId="a",ActionType="move_army",OrderResponse="PlayerPathUnavailable",
                Succeeded=false,IsTimeout=false,OutcomeKind=OrderOutcomeKind.Failed};
            string Detail()=>SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
            Assert(Detail().Contains("A district alone does not confirm a combat target") &&
                Detail().Contains("battle_preview is read-only. attack requests combat") &&
                !Detail().Contains("check attack or battle_preview"),"Conflated an inspection and an order.");
            h.VisibilityState="ExploredFogged";Assert(!Detail().Contains("Extension_Demo") &&
                !Detail().Contains("requests combat"),"Leaked a fogged district.");
            h.VisibilityState="LiveVisible";h.DistrictName="";
            Assert(!Detail().Contains("requests combat"),"Gave combat hint for empty terrain.");
        });

        run("SR18-MT-1 (FB#1/#2/#3 + #679): PlayerPath and PathFailureDetail disambiguate Destination vs Origin context, own trespass flags, and PathResultStatus=6", () =>
        {
            var view = BuildTacticalView(originTerr: 40, originOwner: Foe, destTerr: 39, destOwner: Seat, canCross: false);
            var army = view.Military.OwnArmies[0];
            army.IsTrespassing = false;
            army.OwnCondition = new OwnArmyConditionDto { CanTrespass = true, TrespassingDemilitarized = false };

            int destTile = 5 * Width + 6;
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 8918UL, OwnerEmpireIndex = Seat, TileIndex = destTile, Column = 6, Row = 5
            });

            var failResp = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = false, RequestStatus = "Completed",
                PathResultStatus = "Fail", AStarResultStatus = "Fail",
                ViewerEmpireIndex = Seat, ArmyGuid = army.ArmyGuid,
                OriginTileIndex = army.TileIndex, TargetTileIndex = destTile,
                LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                EffectiveOptions = new RouteOptions { MaxTurns = 3 },
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1,
                Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string routeText = LiveMapDatabase.FormatRoutePreview(view, army, 6, 5, failResp);
            int idxDest = routeText.IndexOf("[Destination] Destination (6,5) is occupied by own armyId=8918", StringComparison.Ordinal);
            int idxActor = routeText.IndexOf("[Actor] Own trespass flags: IsTrespassing=False, CanTrespass=True, TrespassingDemilitarized=False", StringComparison.Ordinal);
            int idxOrigin = routeText.IndexOf("[Origin context] Origin territory E2 ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal);
            Assert(idxDest >= 0 && idxActor > idxDest && idxOrigin > idxActor &&
                   routeText.Contains("no exit-trap rule", StringComparison.Ordinal) &&
                   routeText.Contains("The failure cause is unconfirmed.", StringComparison.Ordinal),
                $"Expected grouped Destination -> Actor -> Origin context order:\n{routeText}");

            var cmd = new GameActionCommandDto
            {
                ActionId = "sr18-mt-1", ActionType = "move_army",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = army.ArmyGuid.ToString(),
                    ["tileIndex"] = destTile.ToString(),
                    ["maxTurns"] = "3"
                }
            };
            var res = new GameActionResultDto
            {
                ActionId = "sr18-mt-1", ActionType = "move_army", Succeeded = false, IsTimeout = false,
                OutcomeKind = OrderOutcomeKind.Failed, OrderResponse = "PlayerPathUnavailable", PathResultStatus = "Fail"
            };
            string detail = SimulationOrderToolHandler.PathFailureDetail(cmd, res, view);
            int dDest = detail.IndexOf("[Destination] destination occupied by own armyId=8918", StringComparison.Ordinal);
            int dOrigin = detail.IndexOf("[Origin context] Origin territory E2 ViewerAccess.CanCrossTerritory=False", StringComparison.Ordinal);
            Assert(dDest >= 0 && dOrigin > dDest && detail.Contains("no exit-trap rule", StringComparison.Ordinal),
                $"PathFailureDetail must place Destination ahead of Origin context:\n{detail}");

            var status6 = new RoutePreviewResponseDto
            {
                Succeeded = false, TerrainOnly = false, RequestStatus = "Completed",
                PathResultStatus = "6", AStarResultStatus = "6",
                ViewerEmpireIndex = Seat, ArmyGuid = army.ArmyGuid,
                OriginTileIndex = army.TileIndex, TargetTileIndex = destTile,
                LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                EffectiveOptions = new RouteOptions { MaxTurns = 3 },
                TotalSteps = 0, UnexploredBoundaryTileIndex = -1,
                Steps = new List<RouteStepDto>(), StepTileIndices = new List<int>()
            };
            string s6Text = LiveMapDatabase.FormatRoutePreview(view, army, 6, 5, status6);
            Assert(s6Text.Contains("PathResultStatus=6", StringComparison.Ordinal) &&
                   s6Text.Contains("detection bits", StringComparison.Ordinal) &&
                   s6Text.Contains("IsTrespassing=False, CanTrespass=True", StringComparison.Ordinal),
                $"PathResultStatus=6 must explain detection-bit pre-search check:\n{s6Text}");
        });

        run("SR18-MT-2 (FB#4 + #679): Success route warns when acceptFriendlyAtDestination targets occupied own city center", () =>
        {
            var view = BuildTacticalView(originTerr: 39, originOwner: Seat, destTerr: 39, destOwner: Seat, canCross: true);
            var army = view.Military.OwnArmies[0];
            int destTile = 5 * Width + 6;
            var destHex = view.Map.ExploredHexTiles.Single(h => h.TileIndex == destTile);
            destHex.DistrictName = "Extension_Base_CityCenter";
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7301UL, OwnerEmpireIndex = Seat, TileIndex = destTile, Column = 6, Row = 5
            });

            var okResp = new RoutePreviewResponseDto
            {
                Succeeded = true, TerrainOnly = false, RequestStatus = "Completed",
                PathResultStatus = "Success", AStarResultStatus = "Success",
                ViewerEmpireIndex = Seat, ArmyGuid = army.ArmyGuid,
                OriginTileIndex = army.TileIndex, TargetTileIndex = destTile,
                LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                EffectiveOptions = new RouteOptions { MaxTurns = 5, AcceptFriendlyAtDestination = true },
                TotalSteps = 1, TurnsRequired = 0,
                StepTileIndices = new List<int> { destTile },
                Steps = new List<RouteStepDto>
                {
                    new RouteStepDto
                    {
                        StepIndex = 0, TileIndex = destTile, Column = 6, Row = 5, TurnIndex = 0,
                        TransitionCost = 1m, TransitionFlags = "None", IsExplored = true
                    }
                }
            };
            string okText = LiveMapDatabase.FormatRoutePreview(view, army, 6, 5, okResp);
            Assert(okText.Contains("acceptFriendlyAtDestination=true allowed pathfinding onto own armyId=7301", StringComparison.Ordinal) &&
                   okText.Contains("district=Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   okText.Contains("OrderGoTo rejects stopping on any tile occupied by another army", StringComparison.Ordinal),
                $"Expected non-blocking OrderGoTo warning on occupied own city center:\n{okText}");

            string root = FindRepoRoot();
            string defs = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "MilitaryAndCombatToolDefs.cs"));
            string orders = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrders.cs"));
            Assert(defs.Contains("plain move_army (OrderGoTo) rejects stopping on any occupied own army tile", StringComparison.Ordinal) &&
                   orders.Contains("OrderGoTo.ValidateDestination rejects any army occupying the destination tile", StringComparison.Ordinal) &&
                   orders.Contains("\r\n", StringComparison.Ordinal),
                "ToolDefs and MilitaryAndCombatOrders must document IL-verified OrderGoTo behavior (and keep CRLF).");
        });

        run("SR18-MT-3 (#671 ActiveTradeTheftDto): Drops misleading SetupLeft=0 when IsStealing=true and preserves active timers", () =>
        {
            var view = BuildTacticalView(originTerr: 39, originOwner: Seat, destTerr: 39, destOwner: Seat, canCross: true);
            view.Military.OwnArmies[0].ArmyGuid = 5501UL;
            view.Military.OwnArmies[0].State = "StealingTrade";
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = 5501UL, StealerEmpireIndex = Seat, TileIndex = 5 * Width + 5, Column = 5, Row = 5,
                IsStealing = true, SetupRemainingTurns = 0
            });

            string ops = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(ops.Contains("armyId=5501 Trade theft @ (5,5) [tile 105]", StringComparison.Ordinal) &&
                   ops.Contains("Phase=Stealing (setup complete)", StringComparison.Ordinal) &&
                   ops.Contains("Stop: agent_action(op=steal_trade, armyId=5501, x=5, y=5, stop=true)", StringComparison.Ordinal) &&
                   !ops.Contains("SetupLeft=0", StringComparison.Ordinal),
                $"FieldOperationsPanel must hide SetupLeft=0 when setup is complete and show stop hint:\n{ops}");

            string mil = EnginePanelInspector.InspectPanel(view, "military", "");
            Assert(mil.Contains("Phase=`Stealing (setup complete)`", StringComparison.Ordinal) &&
                   !mil.Contains("SetupLeft=`0`", StringComparison.Ordinal),
                $"Military roster must hide SetupLeft=0 when setup is complete:\n{mil}");

            string armyActions = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(armyActions.Contains("Phase=`Stealing (setup complete)`", StringComparison.Ordinal) &&
                   !armyActions.Contains("SetupLeft=`0`", StringComparison.Ordinal),
                $"ArmyActions/Ransacks panel must hide SetupLeft=0 when setup is complete:\n{armyActions}");
        });

        run("SR18-MT-4 (TC[382]/AA[128]): IsVerifiedInTransitGoToAndSettle matches valid in-transit OrderGoToAndSettle only", () =>
        {
            int destTile = 5 * Width + 6;
            var before = BuildTacticalView(originTerr: 39, originOwner: Seat, destTerr: 39, destOwner: Seat, canCross: true);
            var after = BuildTacticalView(originTerr: 39, originOwner: Seat, destTerr: 39, destOwner: Seat, canCross: true);
            after.Meta.SandboxFrame = before.Meta.SandboxFrame + 1;
            after.Military.OwnArmies[0].GoToDestinationTileIndex = destTile;
            after.Military.OwnArmies[0].OwnCondition = new OwnArmyConditionDto { HasGoToAction = true };

            var cmd = new GameActionCommandDto
            {
                ActionId = "sr18-settle-1", ActionType = "goto_and_settle",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = before.Military.OwnArmies[0].ArmyGuid.ToString(),
                    ["tileIndex"] = destTile.ToString(),
                    ["convertIntoCity"] = "false"
                }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr18-settle-1", ActionType = "goto_and_settle",
                OrderType = "OrderGoToAndSettle", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            Assert(SimulationOrderToolHandler.RouteCommittedInTransitTag == "RouteCommittedInTransit" &&
                   SimulationOrderToolHandler.IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after),
                "Valid in-transit OrderGoToAndSettle must match IsVerifiedInTransitGoToAndSettle.");
            string oldLoad=after.Meta.LoadId; after.Meta.LoadId="different-load";
            Assert(!SimulationOrderToolHandler.IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after),
                "SR36-27: route from another load incorrectly confirmed.");
            after.Meta.LoadId=oldLoad;
            ticket.IsTimeout=true;
            Assert(!SimulationOrderToolHandler.IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after),
                "SR36-27: timeout cannot attribute a committed route.");
            ticket.IsTimeout=false;

            after.Military.OwnArmies[0].OwnCondition.HasGoToAction = false;
            Assert(!SimulationOrderToolHandler.IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after),
                "OrderGoToAndSettle without HasGoToAction=true must NOT classify as verified in transit.");

            after.Military.OwnArmies[0].OwnCondition.HasGoToAction = true;
            after.Military.OwnArmies[0].GoToDestinationTileIndex = destTile + 1;
            Assert(!SimulationOrderToolHandler.IsVerifiedInTransitGoToAndSettle(cmd, ticket, before, after),
                "OrderGoToAndSettle with mismatched GoToDestinationTileIndex must NOT classify as verified in transit.");
        });

        run("SR18-MT-5 (#668 A04): ExecuteMapHex emits marker-desync hint when VisibleForeignArmies disagrees with LiveVisible tile", () =>
        {
            var view = BuildTacticalView(originTerr: 39, originOwner: Seat, destTerr: 39, destOwner: Seat, canCross: true);
            int foreignTile = 5 * Width + 6;
            view.Map.ExploredHexTiles.Single(h => h.TileIndex == foreignTile).VisibleArmyGuid = 9999UL;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4242UL, OwnerEmpireIndex = Foe, TileIndex = foreignTile, Column = 6, Row = 5
            });
            string hexRes = LiveMapDatabase.ExecuteMapHex(view, null, null, 4242UL, null, null);
            Assert(hexRes.Contains("disagrees with its LiveVisible tile marker", StringComparison.Ordinal) &&
                   hexRes.Contains("VisibleArmyGuid=9999", StringComparison.Ordinal),
                $"Expected A04 marker-desync hint from ExecuteMapHex:\n{hexRes}");
        });

        run("SR18-MT-6 (Order 153 + SR17-P1-1 + manuals): Order153Diag purity, line caps, pinned backoff, and manual IL updates", () =>
        {
            string root = FindRepoRoot();
            string diagPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.Order153Diag.cs");
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            string tel = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.Telemetry.cs"));
            string sum = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.BattleSummary.cs"));
            string diag = File.ReadAllText(diagPath);
            string code = Regex.Replace(diag, @"//[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

            Assert(shim.Split('\n').Length <= 960 && tel.Split('\n').Length <= 200 &&
                   sum.Split('\n').Length <= 150 && diag.Split('\n').Length <= 150,
                "AckShim partial line caps exceeded.");
            Assert(BattleAckShimConstants.DefaultRetryBackoffMs == 3000 &&
                   BattleAckShimConstants.DefaultStuckOrderThresholdMs == 20000 &&
                   BattleAckOrder153Tracker.RetryWarningThreshold == 2,
                "Pinned Order 153 thresholds drifted.");
            Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                   !Regex.IsMatch(code, @"\bswitch\s*[\x7b]") &&
                   !code.Contains("?? 0", StringComparison.Ordinal) &&
                   !code.Contains("catch { }", StringComparison.Ordinal) &&
                   code.Contains("FormatOrder153DiagLine(", StringComparison.Ordinal) &&
                   code.Contains("ClassifyOrder153WaitReason(", StringComparison.Ordinal) &&
                   code.Contains("ClassifyBattleValidateSaturation(", StringComparison.Ordinal),
                "Order153Diag.cs must remain strict net472 C# 7.3 with zero forbidden fallbacks.");

            string m1 = File.ReadAllText(Path.Combine(root, "manuals", "01_neolithic_and_era_evolution.md"));
            string m4 = File.ReadAllText(Path.Combine(root, "manuals", "04_diplomacy_grievances_and_war_support.md"));
            Assert(m1.Contains("PathResultStatus=6", StringComparison.Ordinal) &&
                   m1.Contains("no** exit-trap rule", StringComparison.Ordinal) &&
                   m4.Contains("plain `OrderGoTo` rejects stopping on any tile occupied by an own or enemy army", StringComparison.Ordinal),
                "Manuals 01 and 04 must reflect IL-verified #679 findings.");
        });

        run("SR18-MT-7 (SR17-P1-1): OwnBattleEligibility bounds optional probe timeouts with scope-local fail-closed cooldown while preserving dispatch budget and MR29b/MR30/MR12 pins", () =>
        {
            string root = FindRepoRoot();
            string elig = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "OwnBattleEligibility.cs"));
            string code = Regex.Replace(elig, @"//[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

            int diagCatchCount = Regex.Matches(code, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
            int totalCatchCount = Regex.Matches(code, @"\bcatch\b").Count;
            int popStart = code.IndexOf("internal static void PopulateSingleDispatchButton", StringComparison.Ordinal);
            int popEnd = code.IndexOf("internal static bool? Direct(", StringComparison.Ordinal);
            Assert(popStart >= 0 && popEnd > popStart, "PopulateSingleDispatchButton block missing.");
            string popBlock = code.Substring(popStart, popEnd - popStart);
            int falseArgCount = Regex.Matches(popBlock, @",\s*false\s*\)\s*;").Count;

            Assert(elig.Split('\n').Length <= 980 &&
                   !elig.Contains("\r", StringComparison.Ordinal) &&
                   diagCatchCount == 1 &&
                   totalCatchCount == 2 &&
                   !Regex.IsMatch(code, @"=\s*-1\b") &&
                   !code.Contains("is not ", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                   code.Contains("private const int OptionalProbeTimeoutMs = 1500;", StringComparison.Ordinal) &&
                   code.Contains("SnapshotSyncHook.ObservedScope", StringComparison.Ordinal) &&
                   code.Contains("bool callerHoldsApiMutex = apiMutex != null && System.Threading.Monitor.IsEntered(apiMutex);", StringComparison.Ordinal) &&
                   code.Contains("int timeoutMs = isOptionalProbe ? OptionalProbeTimeoutMs : 0;", StringComparison.Ordinal) &&
                   falseArgCount == 3 &&
                   elig.TrimEnd().EndsWith("\x7d\n    \x7d\n\x7d", StringComparison.Ordinal),
                $"OwnBattleEligibility.cs violated SR17-P1-1 cooldown or pinned MR12/MR29b/MR30 invariants (diagCatch={diagCatchCount}, totalCatch={totalCatchCount}, falseArgs={falseArgCount}).");
        });
    }

    private static EmpireCompleteHumanView BuildTacticalView(int originTerr, int originOwner, int destTerr, int destOwner, bool canCross)
    {
        int originTile = 5 * Width + 5;
        int destTile = 5 * Width + 6;
        var territories = new List<TerritoryCompleteState>
        {
            new TerritoryCompleteState { TerritoryIndex = originTerr, OwnerEmpireIndex = originOwner }
        };
        if (destTerr != originTerr)
            territories.Add(new TerritoryCompleteState { TerritoryIndex = destTerr, OwnerEmpireIndex = destOwner });

        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = 202, SandboxFrame = 100, IsAlive = true,
                WorldWidth = Width, WorldHeight = Height, GameId = "sr18-g", LoadId = "sr18-l",
                BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredTerritories = territories,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState
                    {
                        TileIndex = originTile, Column = 5, Row = 5, TerritoryIndex = originTerr,
                        VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie",
                        Neighbors = new List<HexNeighborEdgeDto> { new HexNeighborEdgeDto { TileIndex = destTile, Column = 6, Row = 5 } }
                    },
                    new HexTileCompleteState
                    {
                        TileIndex = destTile, Column = 6, Row = 5, TerritoryIndex = destTerr,
                        VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie"
                    }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = Foe, DiplomaticState = "Peace", IsAtWar = false,
                        ViewerAccess = new EmbassyAccessDto
                        {
                            ViewerEmpireIndex = Seat, PartnerEmpireIndex = Foe,
                            CanCrossTerritory = canCross, CanCrossCity = false
                        }
                    }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new ArmyCompleteState
                    {
                        ArmyGuid = 14525UL, OwnerEmpireIndex = Seat, TileIndex = originTile, Column = 5, Row = 5,
                        TerritoryIndex = originTerr, MovementSpeed = 4f,
                        Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = 1f } }
                    }
                }
            }
        };
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(parent) || parent == dir) break;
            dir = parent;
        }
        throw new InvalidOperationException("HumankindLLMArena.sln not found.");
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }
}
