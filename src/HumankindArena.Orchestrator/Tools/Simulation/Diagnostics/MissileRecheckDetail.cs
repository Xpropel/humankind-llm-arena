using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The native checks describe the squadron and selected unit only. Report
    // empty flags on the recheck without attributing a cause to the ticket.
    private static string MissileRecheckDetail(ToolSessionContext ctx,string id,GameActionCommandDto cmd,
        GameActionResultDto result,EmpireCompleteHumanView input,EmpireCompleteHumanView after)
    {
        if (ctx.InputClosed || ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed ||
            string.IsNullOrWhiteSpace(id) || cmd is not {ActionType:"missile_strike",Parameters:{Count:3} p} ||
            cmd.ActionId!=id || result is not {ActionType:"missile_strike",OrderType:"OrderMissileStrike",
                Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,FailureCode:null,
                OrderResponse:"Invalid",PostOrderResponse:"Invalid",PostOrderResponseValue:2,
                Message:"Order OrderMissileStrike returned Invalid. Check current player restrictions and refresh the target.",
                VerificationMessage:null,PathResultStatus:null,ObservedAirReport:null,EngagementReceipt:null,
                SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,
                ObservedEndRound:null,ObservedEndDeployment:null,ObservedTargetDeath:null,ObservedTargetImpact:null,
                ObservedBattleMove:null,ObservedWallBreach:null,ObservedPingAcknowledgement:null,
                ObservedBuyout:null,ObservedDisband:null,ObservedLicenseChange:null,
                EngineFailureFlags:null or [],ValidationStatus:"Rechecked",ValidationFrame:int frame,
                ValidationReadings:[
                    {Source:"SquadronActionHelper.FillMissileStrikeFailures_SquadronPart",Accepted:null,
                     OwnUnitId:null,ProviderEmpireIndex:null,Conditions:null,CampPrice:null,
                     Masks:[{EnumType:"SquadronActionFailureFlags",MaskHex:"0x0",Names:[]}]},
                    {Source:"SquadronActionHelper.FillMissileStrikeFailuresPerUnit",Accepted:null,
                     OwnUnitId:ulong unit,ProviderEmpireIndex:null,Conditions:null,CampPrice:null,
                     Masks:[{EnumType:"SquadronActionFailureFlags",MaskHex:"0x0",Names:[]}]}]} ||
            result.ActionId!=id || unit==0) return "";

        var inv=CultureInfo.InvariantCulture;
        if (p.Keys.Any(k=>k is not ("squadronGuid" or "unitGuid" or "tileIndex")) ||
            p["unitGuid"]!=unit.ToString(inv) ||
            !ulong.TryParse(p["squadronGuid"],NumberStyles.None,inv,out ulong squadron) ||
            squadron==0 || squadron.ToString(inv)!=p["squadronGuid"] ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,inv,out int tile) || tile.ToString(inv)!=p["tileIndex"]) return "";

        bool Bound(EmpireCompleteHumanView v) =>
            v?.Meta is {BridgeVersion:"0.6.20",WorldSeed:null,IsAlive:true,IsReady:false,EmpireGuid:>0,
                Turn:>0,EmpireIndex:>=0,SeatObservationSequence:>0,ObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m &&
            m.EmpireIndex==ctx.EmpireIndex && m.EmpireIndex<m.NumberOfMajorEmpires && m.Turn==ctx.Turn &&
            m.SandboxFrame==frame && IdentifiedObservation(v) && m.CapturedAtUtc!=default &&
            m.CapturedAtUtc.Offset==TimeSpan.Zero && v.UnavailableSections is {Count:0} &&
            v.Map is {HexTilesIncluded:true,ExploredHexTiles:{} cells} map &&
            map.TotalWorldTiles==(long)m.WorldWidth*m.WorldHeight && map.ExploredTileCount==cells.Count &&
            RouteDisclosure.CurrentCell(v,tile) &&
            cells.Count(h=>h.Column==tile%m.WorldWidth && h.Row==tile/m.WorldWidth)==1 &&
            FieldIdentity.Squadron(v,squadron) is {OwnRosterVerified:true,UnitCount:1,SquadronState:"Idle",
                IsLockedByBattle:false,IsLockedByAirStrike:false,
                Units:[{UnitGuid:ulong member,Operations:{FlightState:"Idle"}} selected]} own &&
            member==unit && FieldOperationRules.TagMatches(selected,"missile_strike") && own.TileIndex!=tile &&
            own.Column==own.TileIndex%m.WorldWidth && own.Row==own.TileIndex/m.WorldWidth &&
            !v.Military.OwnSquadrons.Any(s=>s?.Units==null || s!=own && s.Units.Any(u=>u==null || u.UnitGuid==unit)) &&
            v.Military.OwnArmies!=null && !v.Military.OwnArmies.Any(a=>a?.Units==null || a.ArmyGuid==squadron ||
                a.Units.Any(u=>u==null || u.UnitGuid==unit));

        if (!Bound(input) || !Bound(after) || !PlayerViewBoundary.SameFrameScope(input,after) ||
            FormationRoster.Select(input,true,squadron) is not {} roster ||
            ctx.Bridge?.MatchesStrikeRead(roster)!=true || !roster.Matches(after)) return "";
        var a=input.Meta;
        var b=after.Meta;
        if (a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            b.SeatObservationSequence<=a.SeatObservationSequence || b.ObservationSequence<=a.ObservationSequence ||
            b.CapturedAtUtc<=a.CapturedAtUtc) return "";

        // Keep the first line unchanged for the next turn's rejection history.
        return "\nThe squadron and selected unit showed no flags on recheck. Target validity and rejection cause remain unknown.";
    }
}
