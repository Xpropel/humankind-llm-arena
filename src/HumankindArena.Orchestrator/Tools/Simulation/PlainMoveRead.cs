using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// The order path and the live-visible preview have different search scopes.
// Freeze only the current player's selection, before any bridge await.
internal sealed record PlainMoveRead(string Game,string Load,string Version,int Seat,int Turn,int Round,int Frame,
    long Observation,DateTimeOffset Captured,int Width,int Height,bool Wrap,string Action,ulong Army,int Origin,
    string Roster,int Tile,int Turns)
{
    internal static PlainMoveRead? Capture(ToolSessionContext ctx,EmpireCompleteHumanView v,
        string toolId,GameActionCommandDto cmd)
    {
        if (cmd is not {ActionType:"move_army",Parameters:{Count:3} p} ||
            string.IsNullOrWhiteSpace(toolId) || cmd.ActionId!=toolId || ctx.InputClosed ||
            p.Keys.Any(k=>k is not ("armyGuid" or "tileIndex" or "maxTurns")) ||
            v?.Meta is not {} m || m.SeatObservationSequence is not long observation || observation<=0 ||
            m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn ||
            !HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            !ulong.TryParse(p["armyGuid"],NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id.ToString(CultureInfo.InvariantCulture)!=p["armyGuid"] ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
            tile.ToString(CultureInfo.InvariantCulture)!=p["tileIndex"] ||
            !int.TryParse(p["maxTurns"],NumberStyles.None,CultureInfo.InvariantCulture,out var turns) ||
            turns<1 || turns.ToString(CultureInfo.InvariantCulture)!=p["maxTurns"] ||
            FieldIdentity.Army(v,id) is not {} a || a.TileIndex==tile || a.GoToDestinationTileIndex>=0 ||
            a.IsAutoExplore==true || a.IsRetreating || PreviewReadAdvice.OwnReadKey(v,id,a.TileIndex) is not {} key ||
            !RouteDisclosure.CurrentCell(v,tile) || FieldIdentity.Visible(v,tile) is not {VisibleArmyGuid:0} ||
            v.Military.OwnArmies.Any(x=>x.TileIndex==tile))return null;
        return new(m.GameId,m.LoadId,m.BridgeVersion,m.EmpireIndex,m.Turn,ctx.CurrentRoundIndex,m.SandboxFrame,
            observation,m.CapturedAtUtc,m.WorldWidth,m.WorldHeight,m.WorldWrap,
            toolId,id,a.TileIndex,key,tile,turns);
    }

    internal string Hint(ToolSessionContext ctx,EmpireCompleteHumanView v,string toolId,
        GameActionCommandDto cmd,GameActionResultDto r)
    {
        bool adjacent=r is {PathResultStatus:"Fail",
            Message:"Direct adjacent step failed with native PathResultStatus=Fail (0 steps returned). No order sent."};
        if (!adjacent && r is not {PathResultStatus:null,Message:"A complete player route could not be confirmed. No order sent."} ||
            r is not {ActionType:"move_army",OrderResponse:"PlayerPathUnavailable",Succeeded:false,IsTimeout:false,
            OutcomeKind:OrderOutcomeKind.Failed,PostOrderResponse:null,PostOrderResponseValue:null,
            SubmittedTargetTile:null,ValidationFrame:null} ||
            r.ActionId!=Action || !string.IsNullOrEmpty(r.OrderType) || !string.IsNullOrEmpty(r.FailureCode) ||
            !string.IsNullOrEmpty(r.ValidationStatus) || r.EngineFailureFlags is {Count:>0} ||
            r.ValidationReadings is {Count:>0} || Capture(ctx,v,toolId,cmd)!=this)return "";
        if(adjacent){
            // The receipt reports one particular failure. Identify the frozen input, never a
            // refreshed position, a hidden obstacle or the outcome of a different search.
            if(Turns!=1 || Version!="0.6.20" || Round<=0 || Captured.Offset!=TimeSpan.Zero ||
               ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed || ctx.NeedsFreshViewBeforeNextMutation ||
               v.Meta.IsReady!=false || v.Meta.CapturedAtUtc.Offset!=TimeSpan.Zero ||
               r.SubmittedVisibleSettlement!=null || !string.IsNullOrEmpty(r.SubmittedTargetKind) ||
               !string.IsNullOrEmpty(r.EngagementReceipt) || !string.IsNullOrEmpty(r.VerificationMessage) ||
               FieldIdentity.Army(v,Army) is not {IsAutoExplore:false,GoToDestinationTileIndex:null,GoToDestinationTurn:null,
                   OwnCondition.HasGoToAction:false} a || a.NativeBattleIndex>=0 ||
               v.Military.VisibleForeignArmies.Any(x=>x.TileIndex==Tile) ||
               HumankindArena.CliHost.LiveMapDatabase.EstimateWrappedHexDistance(
                   Origin%Width,Origin/Width,Tile%Width,Tile/Width,Width,Wrap)!=1)return "";
            return FormattableString.Invariant($" Own army {Army} at ({Origin%Width},{Origin/Width}) on input F{Frame}. This failed step does not establish whether a detour is possible.");
        }
        string note=FormattableString.Invariant($" Optional read-only map_route(armyId=\"{Army}\",x={Tile%Width},y={Tile/Width},maxTurns={Turns}) searches only current live sight. It cannot authorize a move.");
        if(ctx.AfterReady || ctx.LastRefreshFailed || ctx.NeedsFreshViewBeforeNextMutation || Round<=0 ||
           !HasBorderContext(v))return note;
        return note+" maxTurns sets the search horizon. Border flags alone do not explain this result. "+PreviewReadAdvice.RangeRead(Army);
    }

    // Only expand denials that already have a viewer-specific border observation.
    // No inference about the cause, a detour or the result of a future search.
    private bool HasBorderContext(EmpireCompleteHumanView v)
    {
        if(v.Meta.IsReady!=false ||
           FieldIdentity.Army(v,Army) is not {IsAutoExplore:false,GoToDestinationTileIndex:null,GoToDestinationTurn:null,
               OwnCondition:{HasGoToAction:false,CanFurtherGoToAction:false},Units:{Count:>0} units} ||
           units.Any(u=>u?.MovementRatio is not (>0f and <=1f)) ||
           v.Military.VisibleForeignArmies.Any(a=>a.TileIndex==Tile) ||
           FieldIdentity.Visible(v,Origin) is not {} from || FieldIdentity.Visible(v,Tile) is not {} to ||
           v.Map.ExploredTerritories is not {} lands || v.Diplomacy?.MajorRelations is not {} peers ||
           lands.Any(t=>t==null) || peers.Any(x=>x==null))return false;
        bool Shown(int territory,bool destination) =>
            territory>=0 && lands.Where(t=>t.TerritoryIndex==territory).Take(2).ToArray() is [var land] &&
            land.OwnerEmpireIndex is int owner && owner>=0 && owner<v.Meta.NumberOfMajorEmpires && owner!=Seat &&
            peers.Where(x=>x.OtherEmpireIndex==owner).Take(2).ToArray() is [var peer] &&
            peer.ViewerAccess is {} access && access.ViewerEmpireIndex==Seat && access.PartnerEmpireIndex==owner &&
            (!destination || !access.CanCrossTerritory);
        return Shown(to.TerritoryIndex,true) ||
            from.TerritoryIndex!=to.TerritoryIndex && Shown(from.TerritoryIndex,false);
    }
}
