using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    // Read the human battle-preview request with the same target identity and optional cursor path.
    internal static partial class BattlePreviewOrders
    {
        private const string ReasonUnderFog="UnderFog",ReasonNotVisible="NotVisible";
        private const string ReasonNotOwnArmy="NotOwnArmy",ReasonInvalidTarget="InvalidTarget";
        private const string ReasonSandboxUnavailable="SandboxUnavailable";
        public static Task<BattlePreviewDto> TryPreviewAsync(int empireIndex, BattlePreviewRequestDto request)
        {
            return Task.Run(() => PreviewBattle(empireIndex, request));
        }
        /// <summary>
        /// Synchronous implementation behind <c>POST /api/v1/empires/{empireIndex}/battle-preview</c>.
        /// Pure read: no order is ever posted and no simulation state is mutated by the Bridge.
        /// </summary>
        public static BattlePreviewDto PreviewBattle(int empireIndex, BattlePreviewRequestDto request)
        {
            var response = new BattlePreviewDto
            {
                ViewerEmpireIndex = empireIndex,
                IncludeInstantForecast = request != null && request.IncludeInstantForecast
            };
            if (request == null) return Fail(response, ReasonInvalidTarget, "Missing battle-preview request body.");
            if (empireIndex < 0) return Fail(response, ReasonSandboxUnavailable, "Invalid viewer empireIndex.");
            if (!SandboxManager.IsStarted) return Fail(response, ReasonSandboxUnavailable, "Game sandbox is not started; battle preview is unavailable.");
            if (request.ArmyGuid == 0UL) return Fail(response, ReasonNotOwnArmy, "Missing attacker armyGuid.");
            if (request.IncludeInstantForecast)
            {
                // Fairness: the exact instant-resolve prediction is an AI-Brain-only engine API that no human UI
                // screen exposes. The flag is echoed back, but the forecast itself is never filled.
                response.Warnings.Add("InstantForecastWithheld: engine AI-only estimate is not exposed (human-UI parity).");
            }

            AIArmy attackerArmy = null;
            int attackerTile = -1;
            string initReason = null, initMessage = null;
            bool initOk = PreviewLockRetry.TryWorkerLocked(() =>
            {
                initReason = initMessage = null;
                var gs = AISnapshots.Game;
                var ws = AISnapshots.World;
                if (gs?.MajorEmpires == null || gs.ExplorationMap == null || ws?.Tiles == null)
                { initReason = ReasonSandboxUnavailable; initMessage = "AI snapshots are not ready yet; retry on a later frame."; return false; }
                response.GameId = SandboxAccess.GameId;
                response.Turn = gs.Turn;
                if (string.IsNullOrWhiteSpace(request.ExpectedGameId) || response.GameId != request.ExpectedGameId ||
                    request.ExpectedTurn != response.Turn || request.ExpectedTurn < 0 || string.IsNullOrWhiteSpace(request.ExpectedLoadId) ||
                    !SnapshotSyncHook.MatchesLoad(request.ExpectedLoadId))
                { initReason = "Stale"; initMessage = "Refresh the player view before previewing."; return false; }
                response.LoadId = request.ExpectedLoadId;
                int selectors = (request.TargetSettlementGuid != 0 ? 1 : 0) + (request.TargetGuid != 0 ? 1 : 0) + (request.TargetArmyGuid != 0 ? 1 : 0) +
                    (request.TargetDistrictGuid != 0 ? 1 : 0) + (request.TargetTileIndex >= 0 ? 1 : 0);
                if (selectors != 1 || request.TargetTileIndex < -1)
                { initReason = "TargetSelector"; initMessage = "Select one visible target."; return false; }
                AIEmpire viewerEmpire = FindMajorEmpire(gs, empireIndex);
                if (viewerEmpire?.Armies == null)
                { initReason = ReasonSandboxUnavailable; initMessage = "Empire " + empireIndex + " was not found in the current match."; return false; }
                attackerArmy = FindArmyByGuid(viewerEmpire.Armies, request.ArmyGuid);
                if (attackerArmy == null || attackerArmy.EmpireIndex != empireIndex)
                { initReason = ReasonNotOwnArmy; initMessage = "Army " + request.ArmyGuid + " is not owned by Empire " + empireIndex + " (battle_preview only previews attacks of your own armies)."; return false; }
                attackerTile = attackerArmy.TileIndex;
                if (!IsTileInWorld(ws, attackerTile))
                { initReason = ReasonInvalidTarget; initMessage = "Attacking army has no valid world tile (stale snapshot?) — retry next turn."; return false; }
                return true;
            }, out bool initBusy, request.ExpectedLoadId);
            if (!initOk)
                return Fail(response, initBusy ? "DispatchUnavailable" : (initReason ?? ReasonSandboxUnavailable),
                    initBusy ? "AI snapshot mutex busy; retry shortly." : initMessage);

            response.AttackerArmyGuid = request.ArmyGuid;
            response.AttackerEmpireIndex = empireIndex;
            response.AttackerTileIndex = attackerTile;

            var before = SnapshotSyncHook.GetEmpireHumanView(empireIndex,true,true);
            if (before?.Meta?.EmpireIndex!=empireIndex || before.Meta.Turn!=response.Turn ||
                before.Meta.GameId!=response.GameId || before.Meta.LoadId!=response.LoadId ||
                before.Map?.HexTilesIncluded!=true || before.UnavailableSections?.Count!=0 ||
                !PreviewVisibility.MatchesArmy(before,request.ArmyGuid,empireIndex,attackerTile))
                return FailSplit(response,request,"Stale","Refresh the current player view.");
            ResolvedTarget target = null;
            string reason = ReasonNotVisible, message = ReasonNotVisible;
            int col = -1, row = -1;
            bool hasCoords = false;
            // The per-seat concealment lookup touches live simulation entities.
            // Only the short reads run on the main thread, never ticket waits.
            bool resolved = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                target = null; reason = ReasonNotVisible; message = ReasonNotVisible; hasCoords = false;
                if (!IsSamePreviewTurn(response, AISnapshots.Game)) { reason = "Stale"; message = "Refresh the current player view."; return false; }
                var prior = BuildPresentationLookup();
                prior.Bind(before);
                var selectorGame=AISnapshots.Game;
                int selectorFrame=selectorGame.SandboxFrame;
                response.ResultFrame=null;
                if (!TryResolveTarget(empireIndex, request, selectorGame, AISnapshots.World, prior, out target, out reason, out message))
                {
                    if (reason=="AmbiguousTarget" && selectorFrame==before.Meta.SandboxFrame &&
                        ReferenceEquals(selectorGame,AISnapshots.Game) && selectorGame.SandboxFrame==selectorFrame &&
                        IsSamePreviewTurn(response,selectorGame) && SnapshotSyncHook.MatchesLoad(response.LoadId))
                        response.ResultFrame=selectorFrame;
                    return false;
                }
                hasCoords = TryGetTileCoordinates(AISnapshots.World, target.TileIndex, out col, out row);
                return true;
            }, out bool resBusy, out bool resDispatchBusy, response.LoadId, waitForTargetMutex:true);
            if (!resolved)
                return FailSplit(response, request, (resBusy || resDispatchBusy) ? "DispatchUnavailable" : reason,
                    (resBusy || resDispatchBusy) ? "Target resolution busy; retry shortly." : message);
            if (FieldIdentity.Visible(before,target.TileIndex)==null ||
                target.Kind=="Army" && !PreviewVisibility.MatchesArmy(before,target.Guid,target.EmpireIndex,target.TileIndex))
            { response.DirectPreviewStatus="NotVisible"; response.ApproachPreviewStatus=request.Approach!=null?"NotVisible":"Omitted"; return Fail(response,ReasonNotVisible,ReasonNotVisible); }
            // v0.6.5 (P0-4): echo which selector produced the resolved district/city target (targetX/Y and targetArmyId share one path).
            target.ResolvedFrom = request.TargetSettlementGuid!=0 ? "targetCityId" : request.TargetArmyGuid != 0UL ? "targetArmyId"
                : request.TargetDistrictGuid != 0UL ? "targetDistrictGuid"
                : request.TargetGuid != 0UL ? "targetGuid" : "targetX/Y";

            response.TargetSelector=target.ResolvedFrom;
            try { response.AttackerIsAdjacent=WorldPosition.GetTileIndexDistance(attackerTile,target.TileIndex)==1; }
            catch (Exception) { response.AttackerIsAdjacent=null; }
            response.DefenderGuid = target.Guid;
            response.DefenderEmpireIndex = target.EmpireIndex;
            response.DefenderKind = target.Kind;
            if (hasCoords) { response.BattleTileIndex = target.TileIndex; response.BattleColumn = col; response.BattleRow = row; }

            if (!OrderExecutor.PreviewFieldApproach(empireIndex,attackerArmy,target.TileIndex,request,response,
                    out var origin,out var approachReason,out var approachMessage))
            {
                string fr=string.IsNullOrEmpty(approachReason)?"ApproachUnavailable":approachReason, fm=string.IsNullOrEmpty(approachMessage)?"Cannot confirm this route in the current player view.":approachMessage;
                PopulateDirectPreviewAfterApproachFailure(empireIndex,request,response,before,attackerTile,target,fr,fm);
                return Fail(response,fr,fm);
            }
            response.ApproachPreviewStatus=request.Approach!=null?"Confirmed":"Omitted";
            response.AttackerPositionTileIndex=origin;
            bool Current() => CityRead.Locked(() =>
            {
                var now=AISnapshots.Game;
                var world=AISnapshots.World;
                return IsSamePreviewTurn(response,now) && IsTileInWorld(world,origin) &&
                    IsExploredForViewer(now,origin,empireIndex) && IsVisibleForViewer(now,origin,empireIndex) &&
                    TryRefreshParticipants(empireIndex,request.ArmyGuid,attackerTile,target,now,world,BuildPresentationLookup(),out _);
            });
            var native=new RequestBattlePreview();
            native.Clear();
            native.AttackerGUID=new SimulationEntityGUID(request.ArmyGuid);
            native.DefenderGUID=new SimulationEntityGUID(target.Guid);
            native.AttackerPosition=new WorldPosition(origin);
            native.DefenderPosition=new WorldPosition(target.TileIndex);
            bool completed=PreviewLockRetry.TryReadPlayerRequestWithRetry(response.LoadId,
                (out string s, out bool b) => PlayerRequest.Read(native,response.Turn,response.LoadId,Current,out s,out b),
                out var status, out _);
            response.RequestStatus=status;
            var battleAreaRequest=TryReadNativeBattleArea(completed,native,request.ArmyGuid,target.Guid,
                attackerTile,origin,target.TileIndex,response.AttackerIsAdjacent,response.Turn,response.LoadId,Current);
            BattlePreviewDto Changed()=>FailSplit(new BattlePreviewDto { ViewerEmpireIndex=empireIndex,GameId=response.GameId,Turn=response.Turn,LoadId=response.LoadId },
                request,"Stale","The selected entities or their visibility changed. Refresh your view.");
            BattlePreviewDto Project()
            {
                if (!Current())return Changed();
                if (!completed) return FailSplit(response,request,status=="Timeout"?"TimedOut":status,"The game did not return a current battle preview.");
                var gameSnap=AISnapshots.Game;
                var worldSnap=AISnapshots.World;
                var presentation=BuildPresentationLookup();
                presentation.Bind(before);
                if (native.AttackerGUID!=request.ArmyGuid || native.DefenderGUID!=target.Guid ||
                    !TryPreviewCell(worldSnap,native.AttackerPosition,out var source) || source!=origin ||
                    !TryPreviewCell(worldSnap,native.DefenderPosition,out var destination) || destination!=target.TileIndex)
                    return Changed();
                if (target.SettlementGuid!=0UL && IsSettlementCenterVisible(target.SettlementGuid,empireIndex,gameSnap,worldSnap))
                    response.DefenderSettlementGuid=target.SettlementGuid;
                response.ResultFrame=gameSnap.SandboxFrame;
                response.EngineValid=native.IsValid;
                response.IsFinished=native.IsFinished;
                response.DirectPreviewStatus=MapDirectPreviewStatus(native.IsFinished,native.IsValid);
                if (native.IsFinished || !native.IsValid)
                {
                    response.Succeeded=true;
                    // The combination check returns a Boolean. No target-specific rejection code exists here.
                    response.UnavailableReason=native.IsFinished?"Finished":null;
                    response.Message=native.IsFinished?"The game marked this battle finished.":
                        "RequestBattlePreview returned IsValid=false. No rejection code was supplied.";
                    return Current()?response:Changed();
                }
                var actors=native.AttackerBattleGroupPreview.BattlePreviewUnitInfos;
                if (native.AttackerBattleGroupPreview.EmpireIndex!=empireIndex ||
                    native.DefenderBattleGroupPreview.EmpireIndex!=target.EmpireIndex ||
                    actors?.Data==null || actors.Length<1 || actors.Length>actors.Data.Length)
                    return FailSplit(response,request,"Incomplete","The game did not resolve both groups.");
                PopulateViewerSafePayload(response,native,gameSnap,worldSnap,presentation,empireIndex);
                PopulateNativeBattleAreaSummary(response,battleAreaRequest,request.ArmyGuid,target.Guid,
                    origin,target.TileIndex,empireIndex,gameSnap,worldSnap);
                // The native preview is also available for a hypothetical approach, and
                // can succeed where the direct order fails. Read the two decisions separately.
                // A district check can touch its parent siege. Require prior, independent
                // player sight of the center as well as the selected tile.
                if (request.Approach==null && origin==attackerTile &&
                    (target.Kind=="Army" || (response.DefenderSettlementGuid.HasValue &&
                     before.Map.ExploredTerritories.Exists(t=>t.OwnerEmpireIndex==target.EmpireIndex &&
                         t.SettlementGuid==response.DefenderSettlementGuid &&
                         FieldIdentity.Visible(before,t.SettlementCenterTileIndex)!=null))))
                {
                    response.DirectOrderAllowed=OwnBattleEligibility.Direct(empireIndex,request.ArmyGuid,target.Guid);
                    if(response.DirectOrderAllowed.HasValue)
                    {
                        var checks=OwnBattleEligibility.ReadDirectChecks(empireIndex,new OrderCreateBattle(
                            new SimulationEntityGUID(request.ArmyGuid),new SimulationEntityGUID(target.Guid)));
                        response.BattleCreationAllowed=checks.creation;
                        response.AttackDiplomaticAbility=checks.diplomacy;
                    }
                }
                if (!Current() || AISnapshots.Game.SandboxFrame!=response.ResultFrame ||
                    response.ResultFrame<before.Meta.SandboxFrame)return Changed();
                response.IsValid=true;
                response.Succeeded=true;
                response.Message="The game returned a battle preview. No order was sent.";
                return response;
            }
            BattlePreviewDto projected = null;
            bool projOk = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project, out projected);
            if (!projOk)
                return !SnapshotSyncHook.MatchesLoad(response.LoadId)
                    ? Changed()
                    : Fail(response, "DispatchUnavailable", "Battle preview projection busy; retry shortly.");
            return projected ?? Changed();
        }

        private sealed class ResolvedTarget
        {
            public ulong Guid { get; set; }
            public int EmpireIndex { get; set; } = -1;
            public int TileIndex { get; set; } = -1;
            public string Kind { get; set; } = string.Empty;
            // v0.6.5 (P0-4): resolved district/city diagnostics (viewer-safe), echoed in the success/failure message.
            public ulong SettlementGuid { get; set; }
            public string DistrictDefinitionName { get; set; } = string.Empty;
            public bool IsMainBorough { get; set; }
            public string ResolvedFrom { get; set; } = string.Empty;
        }
        private static bool TryResolveTarget(
            int viewerEmpireIndex, BattlePreviewRequestDto request, AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap, PresentationLookup presentation,
            out ResolvedTarget target, out string reason, out string message)
        {
            target = null;
            reason = ReasonInvalidTarget;
            message = string.Empty;
            // Unknown, stale, fogged and stealth-hidden GUIDs must have the same observable result.
            if (request.TargetArmyGuid != 0UL || request.TargetDistrictGuid != 0UL || request.TargetGuid != 0UL || request.TargetSettlementGuid != 0UL)
            {
                if (TryResolveVisibleGuid(viewerEmpireIndex, request, gameSnap, worldSnap, presentation, out target))
                    return true;
                reason = ReasonNotVisible;
                message = ReasonNotVisible;
                return false;
            }
            if (request.TargetTileIndex >= 0)
                return TryResolveTileTarget(viewerEmpireIndex, request.TargetTileIndex, gameSnap, worldSnap, presentation, out target, out reason, out message);
            message = "No target selector was provided (targetArmyGuid / targetDistrictGuid / targetGuid / targetTileIndex).";
            return false;
        }
        private static bool TryResolveTileTarget(
            int viewerEmpireIndex, int tileIndex, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            PresentationLookup presentation, out ResolvedTarget target, out string reason, out string message)
        {
            target = null;
            reason = ReasonInvalidTarget;
            message = string.Empty;
            if (!IsTileInWorld(worldSnap, tileIndex)) { message = "targetTileIndex=" + tileIndex + " is outside the world bounds."; return false; }
            if (!IsExploredForViewer(gameSnap, tileIndex, viewerEmpireIndex))
            {
                reason = ReasonUnderFog;
                message = "Target tile is NOT explored by your empire: battle preview is withheld (fog-of-war fairness; no " +
                          "coordinates or contents are disclosed). Explore toward it first (map_route / auto_explore).";
                return false;
            }
            if (!IsVisibleForViewer(gameSnap, tileIndex, viewerEmpireIndex))
            {
                reason = ReasonNotVisible;
                message = "Target tile is explored but NOT currently visible to your empire: battle preview is withheld. " +
                          "Move a unit into vision range first, then retry.";
                return false;
            }
            AIArmy foreignArmy = FindVisibleForeignArmyAtTile(gameSnap, viewerEmpireIndex, tileIndex);
            if (foreignArmy!=null && TryFindDistrictAtTile(presentation,tileIndex,out var occupied) &&
                occupied.EmpireIndex!=viewerEmpireIndex)
                return RejectAmbiguousTarget(presentation,foreignArmy,occupied,tileIndex,out reason,out message);
            if (foreignArmy != null)
                return TryBuildArmyTarget(viewerEmpireIndex, foreignArmy, gameSnap, worldSnap, out target, out reason, out message);
            if (presentation.DistrictCount > 0 && TryFindDistrictAtTile(presentation, tileIndex, out DistrictInfo district))
                return TryBuildDistrictTarget(viewerEmpireIndex, district, gameSnap, worldSnap, out target, out reason, out message);
            TryGetTileCoordinates(worldSnap, tileIndex, out int column, out int row);
            message = "Tile (" + column + "," + row + ") is visible but has no hostile army and no built district on it — there is " +
                      "nothing to preview. Use map_hex/map_pins to pick an occupied hostile tile.";
            return false;
        }
        private static bool TryBuildArmyTarget(
            int viewerEmpireIndex, AIArmy army, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            out ResolvedTarget target, out string reason, out string message)
        {
            target = null;
            reason = ReasonInvalidTarget;
            message = string.Empty;
            ulong guid = (ulong)army.SimulationEntityGUID;
            if (guid == 0UL) { message = "Target army GUID resolved to an empty engine entity (stale target)."; return false; }
            if (army.EmpireIndex == viewerEmpireIndex)
            {
                message = "Target army belongs to your own empire; battle_preview previews attacks against hostile targets only.";
                return false;
            }
            if (!TryValidateViewerVisibleTile(viewerEmpireIndex, army.TileIndex, gameSnap, worldSnap,
                    "Target army", out reason, out message) || IsArmyInvisibleToViewer(army, viewerEmpireIndex))
                return false;
            target = new ResolvedTarget { Guid = guid, EmpireIndex = army.EmpireIndex, TileIndex = army.TileIndex, Kind = "Army" };
            return true;
        }
        private static bool TryBuildDistrictTarget(
            int viewerEmpireIndex, DistrictInfo district, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            out ResolvedTarget target, out string reason, out string message)
        {
            target = null;
            reason = ReasonInvalidTarget;
            message = string.Empty;
            ulong guid = (ulong)district.SimulationEntityGUID;
            if (guid == 0UL) { message = "Target district GUID resolved to an empty engine entity (stale target)."; return false; }
            if (district.EmpireIndex == viewerEmpireIndex)
            {
                message = "Target district belongs to your own empire; battle_preview previews attacks against hostile targets only.";
                return false;
            }
            if (!TryValidateViewerVisibleTile(viewerEmpireIndex, district.TileIndex, gameSnap, worldSnap, "Target city/district", out reason, out message))
                return false;
            // v0.6.5 (P0-4): resolved district -> owning settlement (main borough vs attached district) diagnostics.
            target = new ResolvedTarget
            {
                Guid = guid,
                EmpireIndex = district.EmpireIndex,
                TileIndex = district.TileIndex,
                Kind = district.IsMainBorough ? "MainBorough" : "District",
                SettlementGuid = (ulong)district.SettlementSimulationEntityGUID,
                DistrictDefinitionName = SafeStaticString(district.DistrictDefinitionName),
                IsMainBorough = district.IsMainBorough
            };
            return true;
        }
        private static bool TryValidateViewerVisibleTile(
            int viewerEmpireIndex, int tileIndex, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            string targetLabel, out string reason, out string message)
        {
            reason = ReasonInvalidTarget;
            message = string.Empty;
            if (!IsTileInWorld(worldSnap, tileIndex)) { message = targetLabel + " has no valid world tile (stale snapshot?)."; return false; }
            if (!IsExploredForViewer(gameSnap, tileIndex, viewerEmpireIndex))
            {
                reason = ReasonUnderFog;
                message = targetLabel + " stands in territory you have not explored: battle preview is withheld (no location disclosed).";
                return false;
            }
            if (!IsVisibleForViewer(gameSnap, tileIndex, viewerEmpireIndex))
            {
                reason = ReasonNotVisible;
                message = targetLabel + " is currently out of your sight: only currently visible targets can be previewed.";
                return false;
            }
            return true;
        }

        // ---- Viewer-safe payload assembly. ----
        private static void PopulateViewerSafePayload(
            BattlePreviewDto response, RequestBattlePreview engineRequest, AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap, PresentationLookup presentation, int viewerEmpireIndex)
        {
            response.Attacker = BuildViewerGroup(response,engineRequest.AttackerBattleGroupPreview, "Attacker",
                viewerEmpireIndex, gameSnap, worldSnap, presentation);
            response.Defender = BuildViewerGroup(response,engineRequest.DefenderBattleGroupPreview, "Defender",
                viewerEmpireIndex, gameSnap, worldSnap, presentation);
            // Top-level neutral reinforcement summary (deduplicated union of both sides' visible reinforcements).
            AddUniqueArmyRefs(response.Reinforcements, response.Attacker.ReinforcementArmies);
            AddUniqueArmyRefs(response.Reinforcements, response.Defender.ReinforcementArmies);
            PopulateCapturePoints(response, engineRequest, viewerEmpireIndex, gameSnap, worldSnap, presentation);
            PopulateBattleArea(response, engineRequest, viewerEmpireIndex, gameSnap, worldSnap, presentation);
            if (engineRequest.LockedArmyInfoIndexes!=null)
            {
                response.LockedArmies=new List<BattlePreviewArmyRefDto>();
                PopulateArmyReferenceList(engineRequest.LockedArmyInfoIndexes,"Locked",response.LockedArmies,
                    viewerEmpireIndex,gameSnap,worldSnap,presentation);
            }
            if (response.Attacker.EmpireIndex == viewerEmpireIndex)
            {
                var area = engineRequest.AttackerBattleGroupPreview.DeploymentArea;
                if (area != null)
                    response.ViewerDeploymentTiles = BattleViewerProjection.VisibleDeploymentArea(
                        area.TileIndexes, area.TileIndexesCount, worldSnap.Tiles.Length,
                        tile => presentation.Visible(gameSnap,tile,viewerEmpireIndex));
            }
        }
        private static BattleGroupPreviewDto BuildViewerGroup(
            BattlePreviewDto preview,BattleGroupPreview group, string role, int viewerEmpireIndex, AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap, PresentationLookup presentation)
        {
            var dto = new BattleGroupPreviewDto
            {
                Role = group.BattleGroupRole.ToString(),
                EmpireIndex = group.EmpireIndex
            };
            PopulateArmyReferenceList(group.ReinforcementArmyInfoIndexes, "Reinforcement",
                dto.ReinforcementArmies, viewerEmpireIndex, gameSnap, worldSnap, presentation);
            var infos = group.BattlePreviewUnitInfos;
            int capacity = infos != null && infos.Data != null ? infos.Data.Length : 0;
            if (infos != null && infos.Length > 0 && infos.Length <= capacity)
                PopulateUnits(preview,dto,group,role,viewerEmpireIndex,gameSnap,worldSnap,presentation);
            PreviewVisibility.FinishGroup(dto, infos?.Length, capacity,
                NativeValue.Number(group.MainCombatStrength), NativeValue.Exact(group.MainCombatStrength));
            // Never return the global total, even when it happens to match this seat's
            // roster. Changing its presence would distinguish a hidden reinforcement.
            PopulateArmyReferenceList(group.PotentialThirdPartyArmyInfoIndexes, "ThirdParty",
                dto.PotentialThirdPartyArmies, viewerEmpireIndex, gameSnap, worldSnap, presentation);
            return dto;
        }

        private static void PopulateUnits(
            BattlePreviewDto preview,BattleGroupPreviewDto dto, BattleGroupPreview group, string role, int viewerEmpireIndex,
            AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, PresentationLookup presentation)
        {
            var infos = group.BattlePreviewUnitInfos;
            for (int i = 0; i < infos.Length; i++)
            {
                BattlePreviewUnitInfo info = infos.Data[i];
                int unitEmpireIndex = info.EmpireIndex;
                bool isOwnUnit=unitEmpireIndex==viewerEmpireIndex;
                bool militia=(ulong)info.ArmyGuid==0;
                if (militia)
                {
                    // GenerateSiegePreviewUnitInfos assigns no formation or unit
                    // identity. Bind only to the visible, rechecked district.
                    if (role!="Defender" || group.EmpireIndex!=unitEmpireIndex || isOwnUnit ||
                        (ulong)info.BattleUnitGuid!=0 || string.IsNullOrEmpty(SafeStaticString(info.UnitDefinitionName)) ||
                        !presentation.Visible(gameSnap,preview.BattleTileIndex,viewerEmpireIndex) ||
                        !PreviewVisibility.VisibleMilitiaSite(presentation.Before,preview))continue;
                }
                else
                {
                    var formation=FindArmyByGuidAnyEmpire(gameSnap,(ulong)info.ArmyGuid);
                    if (formation==null || formation.EmpireIndex!=unitEmpireIndex ||
                        !presentation.Visible(gameSnap,formation.TileIndex,viewerEmpireIndex) ||
                        !PreviewVisibility.MatchesArmy(presentation.Before,info.ArmyGuid,unitEmpireIndex,formation.TileIndex) ||
                        !isOwnUnit && IsArmyInvisibleToViewer(formation,viewerEmpireIndex))continue;
                    bool main=unitEmpireIndex==group.EmpireIndex && (role=="Attacker" ?
                        (ulong)info.ArmyGuid==preview.AttackerArmyGuid : preview.DefenderKind=="Army" ?
                        (ulong)info.ArmyGuid==preview.DefenderGuid : formation.TileIndex==preview.BattleTileIndex);
                    if (!main && !PreviewVisibility.ConfirmedReinforcement(presentation.Before,dto,info.ArmyGuid,unitEmpireIndex))
                        continue;
                    if (role=="Defender" && isOwnUnit)continue;
                }
                bool tileVisible=TryPreviewCell(worldSnap,info.WorldPosition,out int tileIndex) &&
                    presentation.Visible(gameSnap,tileIndex,viewerEmpireIndex);
                if (!militia && !BridgeViewerSafetyRules.ShouldExposeBattlePreviewUnit(isOwnUnit, tileVisible, false))continue;
                // A projected deployment position isn't the army's current location.
                // Never extend world visibility to it, even for a friendly formation.
                var own = isOwnUnit ? FieldIdentity.Army(presentation.Before,info.ArmyGuid) : null;
                string definition = SafeStaticString(info.UnitDefinitionName);
                ulong id = SafeGuid(info.BattleUnitGuid);
                var unitDto = new BattlePreviewUnitDto
                {
                    IsSettlementMilitia = militia,
                    GroupRole = role,
                    EmpireIndex = unitEmpireIndex,
                    ArmyGuid = SafeGuid(info.ArmyGuid),
                    UnitGuid = PreviewVisibility.KnownUnit(own,id,definition) ? (ulong?)id : null,
                    UnitDefinitionName = definition,
                    NavalTransportDefinitionName = SafeStaticString(info.UnitNavalTransportDefinitionName),
                    VisualAffinityName = SafeStaticString(info.VisualAffinityName),
                    TileIndex = tileVisible ? tileIndex : -1,
                    HealthMax = NativeValue.Number(info.HealthMax),
                    HealthRatio = NativeValue.Number(info.HealthRatio),
                    CombatStrength = NativeValue.Number(info.CombatStrength),
                    CombatStrengthExact = NativeValue.Exact(info.CombatStrength),
                    IsVisibleToViewer = true
                };
                int column;
                int row;
                if (unitDto.TileIndex >= 0 && TryGetTileCoordinates(worldSnap, unitDto.TileIndex, out column, out row))
                {
                    unitDto.Column = column;
                    unitDto.Row = row;
                }
                if (!string.IsNullOrEmpty(unitDto.UnitDefinitionName))
                {
                    string localized = LocalizationResolver.LocalizeConstructible(info.UnitDefinitionName);
                    unitDto.LocalizedName = string.IsNullOrEmpty(localized) ? unitDto.UnitDefinitionName : localized;
                }
                dto.Units.Add(unitDto);
            }
        }

        private static void PopulateArmyReferenceList(
            List<int> engineIndexes, string role, List<BattlePreviewArmyRefDto> visibleArmies,
            int viewerEmpireIndex, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, PresentationLookup presentation)
        {
            if (engineIndexes == null) return;
            var seen = new HashSet<ulong>();
            foreach (int index in engineIndexes)
            {
                if (index < 0 || !TryResolveArmyInfo(presentation,index,out var armyInfo) ||
                    !TryBuildArmyReference(armyInfo,role,viewerEmpireIndex,gameSnap,worldSnap,presentation,out var armyRef) ||
                    !seen.Add(armyRef.ArmyGuid)) continue;
                visibleArmies.Add(armyRef);
            }
            visibleArmies.Sort((a,b)=>a.ArmyGuid.CompareTo(b.ArmyGuid));
        }
        private static bool TryBuildArmyReference(
            ArmyInfo armyInfo, string role, int viewerEmpireIndex, AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap, PresentationLookup presentation, out BattlePreviewArmyRefDto armyRef)
        {
            armyRef = null;
            ulong armyGuid = (ulong)armyInfo.SimulationEntityGUID;
            if (armyGuid == 0UL) return false;
            int empireIndex = armyInfo.EmpireIndex;
            bool isOwnArmy = empireIndex == viewerEmpireIndex;
            int tileIndex = armyInfo.TileIndex;
            if (!IsTileInWorld(worldSnap,tileIndex) || !presentation.Visible(gameSnap,tileIndex,viewerEmpireIndex) ||
                !PreviewVisibility.MatchesArmy(presentation.Before,armyGuid,empireIndex,tileIndex)) return false;
            AIArmy army = FindArmyByGuidAnyEmpire(gameSnap,armyGuid);
            if (army == null || army.EmpireIndex!=empireIndex || army.TileIndex!=tileIndex ||
                !BridgeViewerSafetyRules.ShouldExposeBattlePreviewArmy(isOwnArmy,true,
                    !isOwnArmy && IsArmyInvisibleToViewer(army,viewerEmpireIndex)))return false;
            armyRef = new BattlePreviewArmyRefDto
            {
                ArmyGuid = armyGuid,
                EmpireIndex = empireIndex,
                Role = role,
                TileIndex = tileIndex,
                // BattlePreviewPin sums full strengths only after the actor's visibility checks.
                CombatStrength = NativeValue.Number(armyInfo.CombatStrength),
                CombatStrengthExact = NativeValue.Exact(armyInfo.CombatStrength),
                UnitCount = armyInfo.NumberOfUnits,
                IsVisibleToViewer = true
            };
            int column;
            int row;
            if (armyRef.TileIndex >= 0 && TryGetTileCoordinates(worldSnap, armyRef.TileIndex, out column, out row))
            {
                armyRef.Column = column;
                armyRef.Row = row;
            }
            return true;
        }
        private static void PopulateCapturePoints(
            BattlePreviewDto response, RequestBattlePreview engineRequest, int viewerEmpireIndex,
            AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, PresentationLookup presentation)
        {
            var capturePoints = engineRequest.BattleCapturePoints;
            if (capturePoints == null || capturePoints.Length == 0) return;
            for (int i = 0; i < capturePoints.Length; i++)
            {
                BattleCapturePoint point = capturePoints[i];
                if (!TryPreviewCell(worldSnap,point.Position,out int tileIndex) ||
                    !presentation.Visible(gameSnap,tileIndex,viewerEmpireIndex))continue;
                int owner=point.OwnerEmpireIndex;
                var seat=presentation.Before;
                bool known=seat?.Meta?.EmpireIndex==viewerEmpireIndex &&
                    PreviewVisibility.KnownCaptureOwner(seat,owner);
                if (known && owner>=seat.Meta.NumberOfMajorEmpires && owner!=viewerEmpireIndex)
                    known=viewerEmpireIndex>=0 && viewerEmpireIndex<sizeof(int)*8 && gameSnap.MinorEmpires!=null &&
                        Array.Exists(gameSnap.MinorEmpires,m=>m!=null && m.EmpireIndex==owner &&
                            (unchecked((uint)m.MajorEmpireMet)&(1u<<viewerEmpireIndex))!=0);
                // Originator fields are private implementation handles. Match the
                // player's in-battle capture points, including a real empire zero.
                response.CapturePoints.Add(new BattleCapturePointDto
                {
                    TileIndex=tileIndex,Column=point.Position.Column,Row=point.Position.Row,
                    OwnerEmpireIndex=known?owner:-1,
                    OwnerGroup=known || owner<0 ? point.OwnerGroup.ToString() : null,
                    IsVisibleToViewer=true
                });
            }
        }

        private static bool TryPreviewCell(AIWorldSnapshot world,WorldPosition position,out int tile)
        {
            tile=-1;
            try
            {
                if (!position.IsWorldPositionValid())return false;
                int index=position.ToTileIndex();
                if (!TryGetTileCoordinates(world,index,out var x,out var y) ||
                    x!=position.Column || y!=position.Row)return false;
                tile=index;
                return true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static void PopulateBattleArea(
            BattlePreviewDto response, RequestBattlePreview engineRequest, int viewerEmpireIndex,
            AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, PresentationLookup presentation)
        {
            var battleArea = engineRequest.BattleArea;
            if (battleArea == null || battleArea.Count == 0) return;
            for (int i = 0; i < battleArea.Count; i++)
            {
                if (!TryPreviewCell(worldSnap,battleArea[i],out int tileIndex))continue;
                if (!presentation.Visible(gameSnap,tileIndex,viewerEmpireIndex)) continue;
                if (response.BattleAreaTileIndices.Contains(tileIndex)) continue;
                response.BattleAreaTileIndices.Add(tileIndex);
            }
        }
        private static void AddUniqueArmyRefs(List<BattlePreviewArmyRefDto> target, List<BattlePreviewArmyRefDto> source)
        {
            if (source == null || source.Count == 0) return;
            for (int i = 0; i < source.Count; i++)
            {
                BattlePreviewArmyRefDto candidate = source[i];
                if (candidate == null || candidate.ArmyGuid == 0UL) continue;
                bool alreadyPresent = false;
                for (int t = 0; t < target.Count; t++)
                {
                    if (target[t].ArmyGuid == candidate.ArmyGuid) { alreadyPresent = true; break; }
                }
                if (!alreadyPresent) target.Add(candidate);
            }
        }
        private sealed class PresentationLookup
        {
            public DistrictInfo[] Districts;
            public int DistrictCount;
            public ArmyInfo[] ArmyInfos;
            public int ArmyInfoCount;
            public EmpireCompleteHumanView Before;
            private readonly HashSet<int> visible = new HashSet<int>();
            public void Bind(EmpireCompleteHumanView view)
            {
                Before = view;
                foreach (var tile in view.Map.ExploredHexTiles)
                    if (tile.VisibilityState=="LiveVisible") visible.Add(tile.TileIndex);
            }
            public bool Visible(AIGameSnapshot game, int tile, int viewer) => visible.Contains(tile) &&
                IsExploredForViewer(game,tile,viewer) && IsVisibleForViewer(game,tile,viewer);
        }
        private static PresentationLookup BuildPresentationLookup()
        {
            var lookup = new PresentationLookup();
            try
            {
                if (TryPopulateL1Lookup(lookup, out bool hasDistricts, out bool hasArmies))
                    return lookup;
                var uiData = UISnapshots.GameSnapshot?.PresentationData;
                if (uiData == null) return lookup;
                if (!hasDistricts)
                {
                    var districtFrame = uiData.DistrictInfo;
                    lookup.Districts = districtFrame.Data;
                    lookup.DistrictCount = lookup.Districts == null ? 0 : Math.Min(districtFrame.Length, lookup.Districts.Length);
                }
                if (!hasArmies)
                {
                    var armyFrame = uiData.ArmyInfo;
                    lookup.ArmyInfos = armyFrame.Data;
                    lookup.ArmyInfoCount = lookup.ArmyInfos == null ? 0 : Math.Min(armyFrame.Length, lookup.ArmyInfos.Length);
                }
            }
            catch
            {
                // Fail closed: army targets still work; district/army-ref resolution degrades to unavailable.
                lookup.Districts = null;
                lookup.DistrictCount = 0;
                lookup.ArmyInfos = null;
                lookup.ArmyInfoCount = 0;
            }
            return lookup;
        }
        private static bool TryFindDistrictByGuid(PresentationLookup presentation, ulong districtGuid, out DistrictInfo district)
        {
            district = default(DistrictInfo);
            if (presentation.Districts == null || districtGuid == 0UL) return false;
            for (int i = 0; i < presentation.DistrictCount; i++)
            {
                var candidate = presentation.Districts[i];
                if (candidate.PoolAllocationIndex==i && (ulong)candidate.SimulationEntityGUID == districtGuid) { district = candidate; return true; }
            }
            return false;
        }
        /// <summary>Only the settlement's true center main borough may stand for a city ID. Fail closed on mismatch or ambiguity.</summary>
        private static bool TryFindMainBoroughDistrict(PresentationLookup presentation, ulong settlementGuid, out DistrictInfo district) {
            district = default(DistrictInfo); var world = AISnapshots.World;
            if (presentation?.Districts == null || settlementGuid == 0UL || world?.Territories == null) return false;
            int? centerTile = null;
            for (int t = 0; t < world.Territories.Length; t++) {
                var city = world.Territories[t]?.Settlement;
                if (city == null || (ulong)city.SimulationEntityGUID != settlementGuid) continue;
                if (!IsTileInWorld(world, city.TileIndex) || (centerTile.HasValue && centerTile.Value != city.TileIndex)) return false;
                centerTile = city.TileIndex; }
            if (!centerTile.HasValue || (presentation.Before != null && (presentation.Before.Meta == null ||
                !presentation.Visible(AISnapshots.Game, centerTile.Value, presentation.Before.Meta.EmpireIndex)))) return false;
            int matches = 0;
            for (int i = 0; i < presentation.DistrictCount; i++) {
                var candidate = presentation.Districts[i];
                if (candidate.PoolAllocationIndex != i || (ulong)candidate.SimulationEntityGUID == 0UL || !candidate.IsMainBorough ||
                    (ulong)candidate.SettlementSimulationEntityGUID != settlementGuid || candidate.TileIndex != centerTile.Value) continue;
                district = candidate; matches++; }
            if (matches != 1) { district = default(DistrictInfo); return false; }
            return true; }
        private static bool TryFindDistrictAtTile(PresentationLookup presentation, int tileIndex, out DistrictInfo district)
        {
            district = default(DistrictInfo);
            if (presentation.Districts == null) return false;
            for (int i = 0; i < presentation.DistrictCount; i++)
            {
                var candidate = presentation.Districts[i];
                if (candidate.PoolAllocationIndex!=i || (ulong)candidate.SimulationEntityGUID == 0UL || candidate.TileIndex != tileIndex) continue;
                district = candidate;
                return true;
            }
            return false;
        }
        // IncludeArmyAt stores UnitCollection.PoolAllocationIndex. The presentation
        // reads GameSnapshot.ArmyInfo.Data[index] directly for locks and reinforcements.
        // A released slot may never be replaced with a similarly labelled row elsewhere.
        private static bool TryResolveArmyInfo(PresentationLookup presentation, int armyInfoIndex, out ArmyInfo armyInfo)
        {
            armyInfo = default(ArmyInfo);
            if (presentation?.ArmyInfos==null || armyInfoIndex<0 || armyInfoIndex>=presentation.ArmyInfoCount ||
                armyInfoIndex>=presentation.ArmyInfos.Length)return false;
            var direct=presentation.ArmyInfos[armyInfoIndex];
            if (direct.PoolAllocationIndex!=armyInfoIndex || (ulong)direct.SimulationEntityGUID==0)return false;
            armyInfo=direct;
            return true;
        }

        // ---- Snapshot / FoW helper primitives. ----
        private static BattlePreviewDto Fail(BattlePreviewDto response, string reason, string message)
        {
            response.Succeeded = false;
            response.UnavailableReason = reason ?? string.Empty;
            response.Message = message ?? string.Empty;
            return response;
        }
        private static AIEmpire FindMajorEmpire(AIGameSnapshot gameSnap, int empireIndex)
        {
            if (!HasViewerSlot(gameSnap,empireIndex) || gameSnap.MajorEmpires == null) return null;
            try
            {
                var empires = gameSnap.MajorEmpires;
                for (int i = 0; i < empires.Length; i++)
                    if (empires[i] != null && empires[i].EmpireIndex == empireIndex &&
                        unchecked((uint)empires[i].EmpireBits) == (1u << empireIndex)) return empires[i];
            }
            catch
            {
                // fail-open: caller fails closed on null
                CaptureDiagnostics.Unavailable();
            }
            return null;
        }
        private static AIArmy FindArmyByGuid(AIArmy[] armies, ulong armyGuid)
        {
            if (armies == null || armyGuid == 0UL) return null;
            for (int i = 0; i < armies.Length; i++)
                if (armies[i] != null && (ulong)armies[i].SimulationEntityGUID == armyGuid) return armies[i];
            return null;
        }
        private static AIArmy FindArmyByGuidAnyEmpire(AIGameSnapshot gameSnap, ulong armyGuid)
        {
            if (gameSnap.Empires == null || armyGuid == 0UL) return null;
            try
            {
                var empires = gameSnap.Empires;
                for (int e = 0; e < empires.Length; e++)
                {
                    if (empires[e] == null || empires[e].Armies == null) continue;
                    AIArmy army = FindArmyByGuid(empires[e].Armies, armyGuid);
                    if (army != null) return army;
                }
            }
            catch
            {
                // fail-open: caller treats a null army as unresolvable
                CaptureDiagnostics.Unavailable();
            }
            return null;
        }
        private static AIArmy FindVisibleForeignArmyAtTile(AIGameSnapshot gameSnap, int viewerEmpireIndex, int tileIndex)
        {
            if (gameSnap.Empires == null || tileIndex < 0) return null;
            try
            {
                var empires = gameSnap.Empires;
                for (int e = 0; e < empires.Length; e++)
                {
                    if (empires[e] == null || empires[e].Armies == null) continue;
                    for (int a = 0; a < empires[e].Armies.Length; a++)
                    {
                        var army = empires[e].Armies[a];
                        if (army == null || army.TileIndex != tileIndex || army.EmpireIndex == viewerEmpireIndex) continue;
                        if (IsArmyInvisibleToViewer(army, viewerEmpireIndex)) continue;
                        return army;
                    }
                }
            }
            catch
            {
                // fail-open: no army target found, district fallback still applies
                CaptureDiagnostics.Unavailable();
            }
            return null;
        }
        private static bool IsTileInWorld(AIWorldSnapshot worldSnap, int tileIndex) =>
            worldSnap != null && worldSnap.Tiles != null && tileIndex >= 0 && tileIndex < worldSnap.Tiles.Length;
        private static bool HasViewerSlot(AIGameSnapshot game,int viewer) =>
            viewer >= 0 && viewer < sizeof(int)*8 && game?.Empires!=null && viewer<game.Empires.Length &&
            game.Empires[viewer] is AIEmpire seat && seat.EmpireIndex==viewer &&
            unchecked((uint)seat.EmpireBits)==(1u << viewer);
        private static bool IsExploredForViewer(AIGameSnapshot gameSnap, int tileIndex, int viewerEmpireIndex)
        {
            if (!HasViewerSlot(gameSnap,viewerEmpireIndex) || gameSnap.ExplorationMap == null ||
                tileIndex < 0 || tileIndex >= gameSnap.ExplorationMap.Length) return false;
            try { return gameSnap.IsPositionExploredFor(tileIndex, viewerEmpireIndex); }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
        private static bool IsVisibleForViewer(AIGameSnapshot gameSnap, int tileIndex, int viewerEmpireIndex)
        {
            if (!HasViewerSlot(gameSnap,viewerEmpireIndex) || gameSnap.VisibilityMap == null ||
                tileIndex < 0 || tileIndex >= gameSnap.VisibilityMap.Length) return false;
            try { return gameSnap.IsPositionVisibleFor(tileIndex, viewerEmpireIndex); }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
        /// <summary>Fail-closed per-viewer stealth gate (the same human-UI rule used by the extractors).</summary>
        private static bool IsArmyInvisibleToViewer(AIArmy army, int viewerEmpireIndex)
        {
            return CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army,viewerEmpireIndex);
        }
        private static bool TryGetTileCoordinates(AIWorldSnapshot worldSnap, int tileIndex, out int column, out int row)
        {
            column = -1;
            row = -1;
            if (!IsTileInWorld(worldSnap, tileIndex)) return false;
            try
            {
                WorldPosition position = worldSnap.Tiles[tileIndex].WorldPosition;
                column = position.Column;
                row = position.Row;
                return column >= 0 && row >= 0;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
        private static ulong SafeGuid(SimulationEntityGUID guid)
        {
            try { return (ulong)guid; }
            catch { return 0UL; }
        }
        private static string SafeStaticString(StaticString value)
        {
            try { return value.ToString() ?? string.Empty; }
            catch { return string.Empty; }
        }
    }
}
