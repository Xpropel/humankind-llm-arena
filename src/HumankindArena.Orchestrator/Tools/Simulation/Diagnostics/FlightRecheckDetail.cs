using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only the two actor checks are available after an OrderFlyTo rejection.
    // The ordinary post-reject refresh may advance the observation within one frame.
    internal static string FlightRecheckDetail(ToolSessionContext ctx,string id,GameActionCommandDto cmd,
        GameActionResultDto result,EmpireCompleteHumanView input,EmpireCompleteHumanView after)
    {
        const string source="DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadron";
        static bool Passed(OrderValidationReading? r,string key) =>
            r is {Accepted:true,OwnUnitId:null,ProviderEmpireIndex:null,Masks:null,Conditions:null,CampPrice:null} &&
            r.Source==key;

        if (cmd is not {ActionType:"fly_squadron",Parameters:{Count:2} p} || string.IsNullOrWhiteSpace(id) ||
            cmd.ActionId!=id || result is not {ActionType:"fly_squadron",OrderType:"OrderFlyTo",
                Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,
                OrderResponse:"Invalid",PostOrderResponse:"Invalid",PostOrderResponseValue:2,FailureCode:null,
                Message:"Order OrderFlyTo returned Invalid. Check current player restrictions and refresh the target.",
                VerificationMessage:null,PathResultStatus:null,ObservedAirReport:null,EngagementReceipt:null,
                SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,
                EngineFailureFlags:null or [],ValidationStatus:"Rechecked",ValidationFrame:int frame,
                ValidationReadings:[var actor,var movement]} || result.ActionId!=id ||
            !Passed(actor,source) || !Passed(movement,source+"Movement")) return "";

        var inv=CultureInfo.InvariantCulture;
        if (p.Keys.Any(k=>k is not ("squadronGuid" or "tileIndex")) ||
            !ulong.TryParse(p["squadronGuid"],NumberStyles.None,inv,out ulong squadron) ||
            squadron==0 || squadron.ToString(inv)!=p["squadronGuid"] ||
            !int.TryParse(p["tileIndex"],NumberStyles.None,inv,out int tile) || tile.ToString(inv)!=p["tileIndex"]) return "";

        bool Bound(EmpireCompleteHumanView v) =>
            v?.Meta is {BridgeVersion:"0.6.20",WorldSeed:null,IsAlive:true,IsReady:false,EmpireGuid:>0,Turn:>0,
                SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m && IdentifiedObservation(v) &&
            m.EmpireIndex==ctx.EmpireIndex && m.EmpireIndex<m.NumberOfMajorEmpires && m.Turn==ctx.Turn &&
            m.CapturedAtUtc!=default && m.CapturedAtUtc.Offset==TimeSpan.Zero && (m.ObservationSequence is null or >0) &&
            v.UnavailableSections is {Count:0} && RouteDisclosure.CurrentCell(v,tile) &&
            FieldIdentity.Squadron(v,squadron) is {CanFlyWholeSquadronNow:true,MovementRatioExact:1m,
                IsLockedByBattle:false,IsLockedByAirStrike:false} own && own.TileIndex!=tile &&
            own.Column==own.TileIndex%m.WorldWidth && own.Row==own.TileIndex/m.WorldWidth;

        if (ctx.InputClosed || ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed ||
            !Bound(input) || !Bound(after) || !PlayerViewBoundary.SameFrameScope(input,after) ||
            FormationRoster.Select(input,true,squadron)?.Matches(after)!=true) return "";
        var a=input.Meta;
        var b=after.Meta;
        if (a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            frame<a.SandboxFrame || frame!=b.SandboxFrame || b.SeatObservationSequence<=a.SeatObservationSequence ||
            a.ObservationSequence.HasValue!=b.ObservationSequence.HasValue || b.ObservationSequence<=a.ObservationSequence ||
            b.CapturedAtUtc<=a.CapturedAtUtc) return "";

        var site=DamagedRuin(input,tile) is {} first && DamagedRuin(after,tile)==first
            ? " Both settlement readings showed Ruin (Damaged) there." : "";
        return FormattableString.Invariant($" Squadron {squadron} passed the formation and movement rechecks at F{frame}.")+
            FormattableString.Invariant($" No destination recheck for ({tile%a.WorldWidth},{tile/a.WorldWidth}). Cause unknown.")+
            site+" Check the intended base and its status. See view_panel(tab=\"military\",targetId=\"air\").";
    }

    // The live hex may omit the district marker. Only a unique, stable own district
    // can supply this optional label. Never infer a missing facility or print a name.
    private static (ulong Settlement,ulong District)? DamagedRuin(EmpireCompleteHumanView v,int tile)
    {
        var h=FieldIdentity.Visible(v,tile);
        if (h==null || h.DistrictName is not (null or "" or "Ruin") || v.Settlements is not {} cities ||
            cities.Any(s=>s?.Districts==null || s.Districts.Any(d=>d==null))) return null;
        var hits=(from city in cities from d in city.Districts where d.TileIndex==tile
                  select (city,d)).Take(2).ToArray();
        if (hits.Length!=1) return null;
        var (owner,district)=hits[0];
        if (owner.SettlementGuid==0 || cities.Count(s=>s.SettlementGuid==owner.SettlementGuid)!=1 ||
            district is not {DistrictGuid:>0,DistrictType:"Ruin",DefinitionName:"Ruin",Status:"Damaged"} ||
            district.Column!=h.Column || district.Row!=h.Row ||
            h.VisibleDistrictGuid is {} visible && visible!=district.DistrictGuid ||
            cities.Sum(s=>s.Districts.Count(d=>d.DistrictGuid==district.DistrictGuid))!=1) return null;
        return (owner.SettlementGuid,district.DistrictGuid);
    }
}
