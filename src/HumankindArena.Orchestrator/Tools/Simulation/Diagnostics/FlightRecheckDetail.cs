using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The ordinary post-reject refresh may advance the observation within one frame.
    internal static string FlightRecheckDetail(ToolSessionContext ctx,string id,GameActionCommandDto cmd,
        GameActionResultDto result,EmpireCompleteHumanView input,EmpireCompleteHumanView after)
    {
        if (cmd is {ActionType:"missile_strike"})return MissileRecheckDetail(ctx,id,cmd,result,input,after);
        if (cmd is {ActionType:"nuclear_strike"})return NuclearRecheckDetail(ctx,id,cmd,result,input,after);
        // Only the two actor checks are available after an OrderFlyTo rejection.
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

    // The recheck describes one own unit. An existing mission is a separate observation.
    private static string NuclearRecheckDetail(ToolSessionContext ctx,string id,GameActionCommandDto cmd,
        GameActionResultDto result,EmpireCompleteHumanView input,EmpireCompleteHumanView after)
    {
        if (ctx.InputClosed || ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed ||
            string.IsNullOrWhiteSpace(id) || cmd.ActionId!=id || cmd.Parameters is not {Count:3} p ||
            result is not {ActionType:"nuclear_strike",OrderType:"OrderNuclearStrike",
                Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,FailureCode:null,
                OrderResponse:"Invalid",PostOrderResponse:"Invalid",PostOrderResponseValue:2,
                Message:"Order OrderNuclearStrike returned Invalid. Check current player restrictions and refresh the target.",
                VerificationMessage:null,PathResultStatus:null,ObservedAirReport:null,EngagementReceipt:null,
                SubmittedTargetTile:null,SubmittedTargetKind:null,SubmittedVisibleSettlement:null,
                ObservedEndRound:null,ObservedEndDeployment:null,ObservedTargetDeath:null,ObservedTargetImpact:null,
                ObservedBattleMove:null,ObservedWallBreach:null,ObservedPingAcknowledgement:null,
                ObservedBuyout:null,ObservedDisband:null,ObservedLicenseChange:null,
                EngineFailureFlags:null or [],ValidationStatus:"Rechecked",ValidationFrame:int frame,
                ValidationReadings:[{Source:"SquadronActionHelper.FillNuclearFailuresPerUnit",Accepted:null,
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
            v?.Meta is {BridgeVersion:"0.6.20",WorldSeed:null,IsAlive:true,IsReady:false,EmpireGuid:>0,Turn:>0,
                SeatObservationSequence:>0,ObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m &&
            m.EmpireIndex==ctx.EmpireIndex && m.EmpireIndex>=0 && m.EmpireIndex<m.NumberOfMajorEmpires &&
            m.Turn==ctx.Turn && m.SandboxFrame==frame && IdentifiedObservation(v) &&
            m.CapturedAtUtc!=default && m.CapturedAtUtc.Offset==TimeSpan.Zero && v.UnavailableSections is {Count:0} &&
            RouteDisclosure.CurrentCell(v,tile);

        bool Single(EmpireCompleteHumanView v) => v.Meta is {} m &&
            FieldIdentity.Squadron(v,squadron) is {OwnRosterVerified:true,UnitCount:1,
                IsLockedByBattle:false,IsLockedByAirStrike:false,Units:[{UnitGuid:ulong member} selected]} own &&
            member==unit && FieldOperationRules.TagMatches(selected,"nuclear_strike") &&
            own.TileIndex!=tile && own.Column==own.TileIndex%m.WorldWidth && own.Row==own.TileIndex/m.WorldWidth &&
            !v.Military.OwnSquadrons.Any(s=>s?.Units==null || s!=own && s.Units.Any(u=>u==null || u.UnitGuid==unit)) &&
            v.Military.OwnArmies!=null && !v.Military.OwnArmies.Any(a=>a?.Units==null || a.ArmyGuid==squadron ||
                a.Units.Any(u=>u==null || u.UnitGuid==unit)) &&
            v.Military.ActiveNuclearStrikes!=null && !v.Military.ActiveNuclearStrikes.Any(s=>s==null ||
                s.InstigatorEmpireIndex==m.EmpireIndex && (s.OwnLauncherUnitGuid==unit ||
                    s.TargetTileIndex==tile && s.OwnLauncherUnitGuid is null or 0));

        if (!Bound(input) || !Bound(after) || !PlayerViewBoundary.SameFrameScope(input,after) ||
            FormationRoster.Select(input,true,squadron)?.Matches(after)!=true) return "";
        var a=input.Meta;
        var b=after.Meta;
        if (a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
            b.SeatObservationSequence<=a.SeatObservationSequence || b.ObservationSequence<=a.ObservationSequence ||
            b.CapturedAtUtc<=a.CapturedAtUtc) return "";

        if (FieldIdentity.Squadron(input,squadron) is {UnitCount:>1})
            return SameOtherMemberMission(input,after,squadron,unit,tile)
                ? "\nEngine rejection. Another member of this squadron still has a listed mission."+
                  " The selected member's empty flag mask confirms neither target validity nor the reason for rejection."
                : "";
        if (!Single(input) || !Single(after)) return "";
        return " Engine rejection. Unit check only. No target verdict or cause."+
            FormattableString.Invariant($" No flags for unit {unit} at F{frame}. Check view_panel(tab=\"military\",targetId=\"nuclear:{squadron}:{tile%a.WorldWidth},{tile/a.WorldWidth}\").");
    }

    // Both pages already passed the ticket, clock, current-cell and stable-roster checks.
    // Correlate the pre-existing row only. This cannot authenticate a previous order.
    private static bool SameOtherMemberMission(EmpireCompleteHumanView input,EmpireCompleteHumanView after,
        ulong squadron,ulong unit,int tile)
    {
        NuclearStrikeDto? Listed(EmpireCompleteHumanView v)
        {
            int me=v.Meta.EmpireIndex, width=v.Meta.WorldWidth;
            if (!ValidOwnSquadronRosters(v,me) ||
                FieldIdentity.Squadron(v,squadron) is not {OwnRosterVerified:true,UnitCount:>1,
                    IsLockedByBattle:false,IsLockedByAirStrike:true,SquadronState:"OnMission"} own ||
                own.TileIndex==tile || own.Column!=own.TileIndex%width || own.Row!=own.TileIndex/width ||
                v.Military.OwnArmies is not {} armies || v.Military.ActiveNuclearStrikes is not {} rows)
                return null;
            var members=own.Units.Select(u=>u.UnitGuid!.Value).ToHashSet();
            if (armies.Any(a=>a?.Units==null || a.ArmyGuid==squadron ||
                    a.Units.Any(u=>u?.UnitGuid is not ulong member || member==0 || members.Contains(member))) ||
                rows.Any(r=>r==null || (r.InstigatorEmpireIndex==me
                    ? r.OwnLauncherUnitGuid is null or 0 || r.OwnLauncherUnitGuid==unit
                    : r.OwnLauncherUnitGuid.HasValue))) return null;
            var matching=rows.Where(r=>r.TargetTileIndex==tile).Take(2).ToArray();
            if (matching is not [{IsCanceled:false,Radius:>0,OwnLauncherUnitGuid:ulong other} row] ||
                row.InstigatorEmpireIndex!=me || row.TurnLaunched!=v.Meta.Turn ||
                row.TurnToTrigger<=v.Meta.Turn || row.TurnToTrigger==int.MaxValue ||
                row.TargetColumn!=tile%width || row.TargetRow!=tile/width ||
                rows.Count(r=>r.OwnLauncherUnitGuid==other)!=1 || other==unit ||
                !members.Contains(unit) || !members.Contains(other) ||
                own.Units.Any(u=>(u.UnitGuid==unit || u.UnitGuid==other) &&
                    !FieldOperationRules.TagMatches(u,"nuclear_strike"))) return null;
            return row;
        }

        return Listed(input) is {} a && Listed(after) is {} b &&
            a.OwnLauncherUnitGuid==b.OwnLauncherUnitGuid && a.TurnToTrigger==b.TurnToTrigger &&
            a.Radius==b.Radius && a.TargetEmpireIndex==b.TargetEmpireIndex &&
            a.IsFirst==b.IsFirst && a.IsFirstCapital==b.IsFirstCapital;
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
