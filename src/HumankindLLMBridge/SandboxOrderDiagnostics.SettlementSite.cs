using System;
using System.Linq;
using System.Collections.Generic;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        internal static bool VisibleSiteDeposit(int viewer,int tile)
        {
            var game=AISnapshots.Game;
            if (viewer<0 || game?.MajorEmpires==null || tile<0 || tile>=(game.ExplorationMap?.Length??0) ||
                !game.IsPositionExploredFor(tile,viewer) || !game.IsPositionVisibleFor(tile,viewer))return false;
            var seats=game.MajorEmpires.Where(s=>s!=null && s.EmpireIndex==viewer).Take(2).ToArray();
            return seats.Length==1 && SeatDeposit(AISnapshots.World,seats[0],tile,true)>=0;
        }
    }

    internal static partial class SandboxOrderDiagnostics
    {
        // No additional placement request or speculative territory scan. Outbound
        // prices are absent on partial outputs and on unbound views.
        private static CampPlacementPriceDto ObserveCampPrice(object[] args,int viewer,ulong army,int tile,List<EngineFlags> masks)
        {
            try
            {
                var game=AISnapshots.Game;
                if (game==null || game.Turn<0 || game.SandboxFrame<0 || viewer<0 || army==0 ||
                    args?.Length!=6 || !(args[1] is int target) || target!=tile || !Visible(viewer,tile) ||
                    !(args[3] is Amplitude.FixedPoint money) || !(args[4] is Amplitude.FixedPoint influence) ||
                    !(args[5] is Amplitude.FixedPoint units))return null;
                var price=new CampPlacementPriceDto
                {
                    GameId=SandboxAccess.GameId,LoadId=SnapshotSyncHook.CurrentRulesLoadId,Viewer=viewer,
                    Turn=game.Turn,Frame=game.SandboxFrame,ArmyGuid=army,Tile=tile,
                    InstantMoneyCostExact=NativeValue.ExactPrice(money),
                    InstantInfluenceCostExact=NativeValue.ExactPrice(influence),
                    InstantUnitCostExact=NativeValue.ExactPrice(units)
                };
                // The failure tooltip substitutes only the component named by
                // the flagged cost. Other slots may still be initial zeroes.
                if (!SettlementSiteScope.ObservedCampChannels(price,masks))return null;
                return price;
            }
            catch(Exception){ CaptureDiagnostics.Unavailable(); return null; }
        }

        // The generic army buttons do not validate a particular site. Inspect
        // only the exact occupied cell of this caller's currently selected army.
        internal static CurrentSettlementSiteDto CurrentSettlementSite(FormationSelection request,EmpireCompleteHumanView before)
        {
            if (request.Air || !request.Matches(before) || !SettlementSiteScope.Visible(before,request.Tile))return null;
            CurrentSettlementSiteDto result=null;
            try
            {
                bool Capture()
                {
                    var game=AISnapshots.Game;
                    int seat=request.Viewer;
                    bool Present()=>game!=null && game.Turn==request.Turn && SnapshotSyncHook.MatchesLoad(request.LoadId) &&
                        SandboxAccess.GameId==request.GameId && Visible(seat,request.Tile) &&
                        OwnArmy(seat,request.Formation,out _,out int tile,out var units) && tile==request.Tile &&
                        units.Count==request.Units.Length && request.Units.All(units.ContainsKey);
                    if (!Present())return false;
                    int frame=game.SandboxFrame;
                    if (frame<before.Meta.SandboxFrame)return false;
                    OrderValidationReading AtOrigin(bool convert)
                    {
                        var rows=new List<OrderValidationReading>();
                        ReadSettle(rows,seat,request.Formation,null,convert,null);
                        return rows.Count==1 ? rows[0] : null;
                    }
                    var camp=AtOrigin(false);
                    var city=AtOrigin(true);
                    if (camp==null && city==null || !Present() || !ReferenceEquals(AISnapshots.Game,game) ||
                        game.SandboxFrame!=frame)return false;
                    result=new CurrentSettlementSiteDto {Tile=request.Tile,Frame=frame,
                        CreateCamp=camp?.Masks,FoundCity=city?.Masks,CampPrice=camp?.CampPrice};
                    return true;
                }
                return PreviewLockRetry.TryMainThreadLocked(Capture,out _,out _,request.LoadId) ? result : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
