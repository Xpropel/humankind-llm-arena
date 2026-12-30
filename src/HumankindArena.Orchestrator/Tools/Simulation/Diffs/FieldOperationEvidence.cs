using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback)? FieldOperationEvidence(int me,
        GameActionCommandDto cmd, GameActionResultDto ticket, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        string op=cmd.ActionType;
        if (!FieldOperationRules.Covered(op) || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion)) return null;
        if (!ticket.Succeeded && !IsTimeoutResult(ticket))
            return (OrderOutcomeKind.Failed,"The current operation was rejected. Refresh the military panel.");
        bool air=FieldOperationRules.Air(op);
        var wait=(OrderOutcomeKind.PendingOrUnverified,
            FieldOperationRules.RequiresArmyContact(op)
                ? "Do not resubmit automatically. Operation unverified. Check your military operations panel."
                : $"Pending verification for {op}. Check your own military {(air?"air":"operations")} panel before retrying. No damage inferred.");
        var p=cmd.Parameters;
        if (before.Meta.SandboxFrame >= after.Meta.SandboxFrame || after.UnavailableSections.Count!=0 ||
            FieldOperationRules.Check(before,op,p)!=null ||
            !ulong.TryParse(p.GetValueOrDefault(air?"squadronGuid":"armyGuid"),out ulong parent)) return wait;
        int cell=int.TryParse(p.GetValueOrDefault("tileIndex"),out var t)?t:-1;
        FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuid")??p.GetValueOrDefault("unitGuids"),out var units);
        bool stop=bool.TryParse(p.GetValueOrDefault("stop"),out bool cancel) && cancel;
        bool verified=false;
        string evidence="";
        var oldA=FieldOperationRules.Army(before,parent);
        var newA=FieldOperationRules.Army(after,parent);

        if (op=="air_strike")
        {
            if (NewAirMissionReport(before,after,cmd,ticket,out bool ambiguous) is {} receipt)
                return (OrderOutcomeKind.Applied,AirReceiptFeedback(receipt));
            if (!ambiguous && ticket.ObservedAirReport is {} saved &&
                MatchesAirReceipt(before,after,cmd,ticket,saved))
                return (OrderOutcomeKind.Applied,AirReceiptFeedback(saved));
            bool onMission=!ambiguous && SameAirOrder(before,after,cmd,ticket,parent,units,cell) &&
                FieldIdentity.Squadron(after,parent) is {OwnRosterVerified:true,IsLockedByAirStrike:true} now &&
                units.All(id=>now.Units.Count(u=>u.UnitGuid==id && u.Operations?.FlightState=="OnMission")==1);
            return (OrderOutcomeKind.PendingOrUnverified,
                AirUnconfirmedFeedback(ticket,ambiguous,before,after,parent,units,onMission));
        }

        if (op.EndsWith("_strike",StringComparison.Ordinal))
        {
            bool Match(OwnStrikeReport r) => FieldOperationRules.SafeReport(r,me) && r.AsInitiator &&
                r.OwnFormation==parent && r.TileIndex==cell && r.Action==StrikePreviewRules.DamageType(op) &&
                units.Length>0 && units.Order().SequenceEqual(r.OwnUnitIds.Order());
            bool reportsReadable = before.Military?.OwnStrikeReports != null && after.Military?.OwnStrikeReports != null;
            int beforeReportMatches = reportsReadable ? before.Military!.OwnStrikeReports.Count(Match) : 0;
            int afterReportMatches = reportsReadable ? after.Military!.OwnStrikeReports.Count(Match) : 0;
            verified = reportsReadable && afterReportMatches == beforeReportMatches + 1;
            evidence="new matching own mission report";
            string obsNote = reportsReadable && afterReportMatches > beforeReportMatches + 1
                ? "; multiple new matching own strike reports observed"
                : string.Empty;
            if (!verified && op=="nuclear_strike" && units.Length==1 &&
                BoundNativeChange(cmd,ticket,"OrderNuclearStrike",before,after) &&
                ValidOwnSquadronRosters(after,me) &&
                before.Military?.ActiveNuclearStrikes!=null && after.Military?.ActiveNuclearStrikes!=null)
            {
                ulong launcherId=units[0];
                var beforeSq=FieldOperationRules.Squadron(before,parent);
                var afterSq=FieldOperationRules.Squadron(after,parent);
                bool alreadyLaunching=before.Military.ActiveNuclearStrikes.Any(s=>s!=null &&
                    s.InstigatorEmpireIndex==me && s.OwnLauncherUnitGuid==launcherId && s.IsCanceled!=true);
                bool anyOwnLauncherGuid = after.Military.ActiveNuclearStrikes.Any(s =>
                    s != null && s.InstigatorEmpireIndex == me && s.OwnLauncherUnitGuid != null);
                bool BaseLaunch(NuclearStrikeDto s) => s != null && s.InstigatorEmpireIndex == me &&
                    s.TargetTileIndex == cell && s.TurnLaunched == after.Meta.Turn &&
                    s.TurnToTrigger >= s.TurnLaunched && s.IsCanceled != true;
                int beforeBound = before.Military.ActiveNuclearStrikes.Count(s => BaseLaunch(s) && s.OwnLauncherUnitGuid == launcherId);
                int afterBound = after.Military.ActiveNuclearStrikes.Count(s => BaseLaunch(s) && s.OwnLauncherUnitGuid == launcherId);
                int beforeNull = before.Military.ActiveNuclearStrikes.Count(s => BaseLaunch(s) && s.OwnLauncherUnitGuid == null);
                int afterNull = after.Military.ActiveNuclearStrikes.Count(s => BaseLaunch(s) && s.OwnLauncherUnitGuid == null);
                if (beforeSq!=null && !alreadyLaunching)
                {
                    bool missileConsumed=!after.Military.OwnSquadrons.Any(s=>s.Units.Any(u=>u.UnitGuid==launcherId)) &&
                        (afterSq==null
                            ? beforeSq.Units.All(u=>u.UnitGuid==launcherId)
                            : afterSq.TileIndex==beforeSq.TileIndex);
                    bool missionState=LauncherEnteredMissionState(before,after,parent,launcherId);
                    var bUnit=beforeSq.Units.SingleOrDefault(u=>u.UnitGuid==launcherId);
                    var aUnit=afterSq?.Units.SingleOrDefault(u=>u.UnitGuid==launcherId);
                    if (afterBound==beforeBound+1 && missileConsumed)
                    {
                        verified=true;
                        evidence="new matching nuclear launch in progress (missile consumed)";
                    }
                    else if (afterBound==beforeBound+1 && missionState)
                    {
                        verified=true;
                        evidence="new matching nuclear launch in progress (launcher committed to mission)";
                    }
                    else if (!anyOwnLauncherGuid && afterNull==beforeNull+1 && missileConsumed)
                    {
                        verified=true;
                        evidence="new matching nuclear launch in progress (missile consumed; OwnLauncherUnitGuid omitted)";
                    }
                    else if (afterBound==beforeBound+1 && UnitMovementDropped(bUnit,aUnit))
                    {
                        obsNote+="; launcher spent movement without mission-state or consumption proof";
                    }
                    else if (afterNull>beforeNull && anyOwnLauncherGuid)
                    {
                        obsNote+="; ActiveNuclearStrikes row omitted OwnLauncherUnitGuid while other own launches carry launcher GUIDs";
                    }
                    else if (afterNull>beforeNull)
                    {
                        obsNote+="; ActiveNuclearStrikes row omitted OwnLauncherUnitGuid without consumption proof";
                    }
                    else if (missionState)
                    {
                        obsNote+="; launcher reported mission state without matching ActiveNuclearStrikes row";
                    }
                }
            }
            else if (!verified && op=="missile_strike" && units.Length==1 &&
                BoundNativeChange(cmd,ticket,"OrderMissileStrike",before,after) &&
                ValidOwnSquadronRosters(after,me))
            {
                ulong missileId=units[0];
                var beforeSq=FieldOperationRules.Squadron(before,parent);
                var afterSq=FieldOperationRules.Squadron(after,parent);
                bool movedElsewhere=after.Military?.OwnSquadrons?.Any(s=>s.SquadronGuid!=parent &&
                    s.Units.Any(u=>u.UnitGuid==missileId))==true;
                if (!movedElsewhere && beforeSq!=null)
                {
                    bool consumed=after.Military?.OwnSquadrons?.Any(s=>s.Units.Any(u=>u.UnitGuid==missileId))!=true &&
                        (afterSq==null
                            ? beforeSq.Units.All(u=>u.UnitGuid==missileId)
                            : afterSq.TileIndex==beforeSq.TileIndex);
                    if (consumed)
                    {
                        verified=true;
                        evidence="selected missile unit was consumed";
                    }
                    else
                    {
                        var bUnit=beforeSq.Units.SingleOrDefault(u=>u.UnitGuid==missileId);
                        var aUnit=afterSq!=null && afterSq.TileIndex==beforeSq.TileIndex
                            ? afterSq.Units.SingleOrDefault(u=>u.UnitGuid==missileId) : null;
                        if (LauncherEnteredMissionState(before,after,parent,missileId))
                            obsNote+="; missile unit reported mission/lock state without consumption or matching strike report";
                        else if (UnitMovementDropped(bUnit,aUnit))
                            obsNote+="; missile unit spent movement without consumption or matching strike report";
                        if (VisibleTargetDamagedOrKilled(me,cell,before,after,out string targetDetail))
                            obsNote+=$"; visible target delta observed without matching strike report ({targetDetail})";
                    }
                }
            }
            else if (!verified && op=="artillery_strike" && units.Length==1 &&
                BoundNativeChange(cmd,ticket,"OrderArtilleryStrike",before,after) &&
                oldA!=null)
            {
                ulong artilleryId=units[0];
                var beforeUnit=oldA.Units.SingleOrDefault(u=>u.UnitGuid==artilleryId);
                var afterUnit=newA!=null && newA.TileIndex==oldA.TileIndex
                    ? newA.Units.SingleOrDefault(u=>u.UnitGuid==artilleryId) : null;
                if (afterUnit!=null)
                {
                    if (oldA.State!="Bombarding" && newA!.State=="Bombarding")
                        obsNote+="; army State=Bombarding without matching strike report";
                    if (UnitMovementDropped(beforeUnit,afterUnit))
                        obsNote+="; artillery unit spent movement without matching strike report";
                    if (VisibleTargetDamagedOrKilled(me,cell,before,after,out string targetDetail))
                        obsNote+=$"; visible target delta observed without matching strike report ({targetDetail})";
                }
            }
            if (!verified)
                return (OrderOutcomeKind.PendingOrUnverified,
                    StrikeUnconfirmedFeedback(op,ticket,before,after,parent,units,air,obsNote));
        }
        else if (air)
        {
            var previous = FieldOperationRules.Squadron(before,parent);
            var current = FieldOperationRules.Squadron(after,parent);
            if (previous==null || previous.Units.Any(u=>u.UnitGuid is null or 0) || after.Military.OwnSquadrons.Any(s=>s.Units.Any(u=>u.UnitGuid is null or 0) || s.OwnerEmpireIndex!=me || s.OwnRosterVerified!=true ||
                s.UnitCount!=s.Units.Count || s.Units.Count==0)) return wait;
            static ulong[] Ids(SquadronCompleteState? s) =>
                s?.Units.Select(u=>u.UnitGuid!.Value).Order().ToArray() ?? Array.Empty<ulong>();
            var previousIds=Ids(previous);
            var keep=previousIds.Except(units).Order().ToArray();
            bool pattern=Ids(current).SequenceEqual(keep) && (keep.Length==0 || current?.TileIndex==previous.TileIndex);
            if (after.Military.OwnSquadrons.SelectMany(s=>s.Units).GroupBy(u=>u.UnitGuid).Any(g=>g.Key==0 || g.Count()!=1))
                return wait;
            switch(op)
            {
                case "fly_squadron":
                    verified=current?.TileIndex==cell && previous.TileIndex!=cell && Ids(current).SequenceEqual(previousIds);
                    evidence="the selected squadron and its units arrived";
                    break;
                case "toggle_squadron_patrol":
                    bool enable=bool.Parse(p["enabled"]);
                    verified=ticket.Succeeded && !IsTimeoutResult(ticket) && ticket.OrderType=="OrderToggleUnitsPatrol" &&
                        current!=null && Ids(current).SequenceEqual(previousIds) &&
                        units.Any(id=>previous.Units.Single(u=>u.UnitGuid==id).IsPatrolling==!enable) &&
                        units.All(id=>current.Units.Single(u=>u.UnitGuid==id).IsPatrolling==enable);
                    evidence=$"patrol={enable} for {units.Length} selected units";
                    break;
                case "merge_squadron":
                    if (!ulong.TryParse(p.GetValueOrDefault("targetSquadronGuid"),out var to)) return wait;
                    var prior=FieldOperationRules.Squadron(before,to);
                    var target=FieldOperationRules.Squadron(after,to);
                    verified=pattern && prior!=null && target?.TileIndex==cell &&
                        Ids(target).SequenceEqual(Ids(prior).Concat(units).Order());
                    evidence="the selected units joined squadron "+to;
                    break;
                case "split_squadron":
                    var rows=after.Military.OwnSquadrons.Where(s=>s.TileIndex==cell && s.SquadronGuid!=parent &&
                        FieldOperationRules.Squadron(before,s.SquadronGuid)==null &&
                        Ids(s).SequenceEqual(units.Order())).Take(2).ToList();
                    verified=pattern && rows.Count==1;
                    if (verified) evidence="new squadronId="+rows[0].SquadronGuid+" with just those units";
                    break;
            }
        }
        else if (op=="use_airport")
        {
            if (ticket.Succeeded && !IsTimeoutResult(ticket) && oldA!=null && oldA.TileIndex!=cell &&
                oldA.Units.Count>0 && oldA.Units.All(u=>u?.UnitGuid is >0))
            {
                string destLabel=FormatAirportDestinationLabel(after,cell);
                if (newA!=null)
                {
                    verified=newA.TileIndex==cell &&
                        newA.Units.Count==oldA.Units.Count &&
                        newA.Units.All(u=>u?.UnitGuid is >0) &&
                        newA.Units.Select(u=>u.UnitGuid!.Value).Order().SequenceEqual(oldA.Units.Select(u=>u.UnitGuid!.Value).Order());
                    if (verified)
                        evidence=$"the same army and {oldA.Units.Count} unit(s) reached destination {destLabel}{FormatAirliftMpNote(oldA.Units,newA.Units)}";
                }
                else if (VerifiedAirportAutoMerge(me,parent,cell,oldA,before,after,out ulong mergedDestGuid))
                {
                    var mergedArmy=FieldOperationRules.Army(after,mergedDestGuid);
                    verified=true;
                    evidence=$"all {oldA.Units.Count} unit(s) arrived at destination {destLabel} and merged into own army {mergedDestGuid}{FormatAirliftMpNote(oldA.Units,mergedArmy?.Units)}";
                }
            }
        }
        else if (op=="create_army_decoy")
        {
            verified=units.Length==1 && oldA?.Units.Any(u=>u.UnitGuid==units[0] && u.OwnCondition?.HasPlacedDecoyThisTurn==false)==true &&
                newA?.Units.Any(u=>u.UnitGuid==units[0] && u.OwnCondition?.HasPlacedDecoyThisTurn==true)==true;
            evidence="selected unit placed its decoy this turn";
        }
        else if (FieldOperationRules.Agent(op) && oldA!=null && newA!=null)
        {
            if (FieldOperationRules.RequiresArmyContact(op))
            {
                var read=ReadAgentTarget(me,cmd,ticket,before,after);
                if (read==AgentTargetRead.LostContact)
                    return (OrderOutcomeKind.PendingOrUnverified,
                        "Do not resubmit automatically. This view no longer confirms the selected army. Result unverified. Check your military operations panel.");
                if (read!=AgentTargetRead.Active) return wait;
                return (OrderOutcomeKind.Applied,$"Verified {op} for formation {parent}. Observed matching operation in progress.");
            }
            bool prior=FieldOperationRules.Active(before,op,parent,cell);
            bool active=FieldOperationRules.Active(after,op,parent,cell);
            bool ended=after.Military.ActiveInfiltrations.Any(i=>i.ArmyGuid==parent && i.TileIndex==cell &&
                i.ArmyEmpireIndex==me && i.InfiltrationType==FieldOperationRules.Tag(op) && i.IsFinished);
            verified=stop ? ticket.Succeeded && prior && !active && !ended : !prior && active;
            evidence=stop?"matching operation stopped":"matching operation in progress";
        }
        if (!verified) return wait;
        return (OrderOutcomeKind.Applied,$"Verified {op} for formation {parent}. Observed {evidence}.");
    }

    private enum AgentTargetRead { Unknown, LostContact, Active }

    // Detection can change while the old hex stays visible. Stop at the same observed loss
    // as before, without certifying an effect or searching later frames for a replacement.
    private static AgentTargetRead ReadAgentTarget(int me, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        string op=cmd.ActionType;
        if (!FieldOperationRules.RequiresArmyContact(op) || before.Meta.EmpireIndex!=me ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion)) return AgentTargetRead.Unknown;
        string order=op=="track_army"?"OrderTrackArmy":"OrderDisorganizeArmy";
        var p=cmd.Parameters;
        if (!BoundNativeChange(cmd,ticket,order,before,after) || ticket.PostOrderResponseValue!=1 ||
            HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            !string.IsNullOrEmpty(ticket.ValidationStatus) || ticket.ValidationFrame.HasValue ||
            ticket.ValidationReadings is { Count:>0 } || FieldOperationRules.Check(before,op,p)!=null ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),out var army) ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"),out var cell) ||
            !FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuid"),out var ids) || ids.Length!=1 ||
            FieldOperationRules.Army(after,army)==null ||
            !ViewerUnitFacts.TryLocate(after,ids[0],out var actor,out _) || actor.ArmyGuid!=army ||
            FieldOperationRules.VisibleForeignArmy(before,cell) is not {} first || first.IsInvisible==true ||
            before.Military.ActiveInfiltrations==null || after.Military.VisibleForeignArmies==null ||
            FieldOperationRules.Visible(after,cell) is not {} site) return AgentTargetRead.Unknown;

        string tag=FieldOperationRules.Tag(op);
        bool Matches(ActiveInfiltrationDto x) => x!=null && x.ArmyEmpireIndex==me && x.ArmyGuid==army &&
            x.TileIndex==cell && x.InfiltrationType==tag;
        if (before.Military.ActiveInfiltrations.Any(x=>x==null || Matches(x) && !x.IsFinished)) return AgentTargetRead.Unknown;
        if (site.VisibleArmyGuid==0 && !after.Military.VisibleForeignArmies.Any(a=>a?.ArmyGuid==first.ArmyGuid))
            return AgentTargetRead.LostContact;

        // Only a new, unambiguous own operation with the original visible contact can verify progress.
        if (FieldOperationRules.VisibleForeignArmy(after,cell) is not {} current || current.IsInvisible==true ||
            current.ArmyGuid!=first.ArmyGuid || current.OwnerEmpireIndex!=first.OwnerEmpireIndex ||
            first.Column!=site.Column || first.Row!=site.Row || current.Column!=site.Column || current.Row!=site.Row ||
            before.Military.VisibleForeignArmies.Count(a=>a?.ArmyGuid==first.ArmyGuid)!=1 ||
            after.Military.VisibleForeignArmies.Count(a=>a?.ArmyGuid==first.ArmyGuid)!=1 ||
            before.Military.ActiveInfiltrations.Any(Matches) || after.Military.ActiveInfiltrations==null ||
            after.Military.ActiveInfiltrations.Any(x=>x==null) ||
            !ViewerUnitFacts.TryLocate(before,ids[0],out var prior,out _) || prior.ArmyGuid!=army)
            return AgentTargetRead.Unknown;
        var rows=after.Military.ActiveInfiltrations.Where(Matches).Take(2).ToArray();
        return rows.Length==1 && !rows[0].IsFinished && !rows[0].TurnCompleted.HasValue &&
            rows[0].OwnUnitGuid==ids[0] && (!rows[0].TargetEmpireIndex.HasValue ||
            rows[0].TargetEmpireIndex==first.OwnerEmpireIndex) ? AgentTargetRead.Active : AgentTargetRead.Unknown;
    }

    private static bool ValidOwnSquadronRosters(EmpireCompleteHumanView view,int me) =>
        view.Military?.OwnSquadrons!=null &&
        !view.Military.OwnSquadrons.Any(s=>s==null || s.Units==null || s.OwnerEmpireIndex!=me || s.OwnRosterVerified!=true ||
            s.UnitCount!=s.Units.Count || s.Units.Any(u=>u?.UnitGuid is null or 0)) &&
        !view.Military.OwnSquadrons.SelectMany(s=>s.Units).GroupBy(u=>u.UnitGuid)
            .Any(g=>g.Key is null or 0 || g.Count()!=1);

    private static bool UnitMovementDropped(UnitCompleteState? beforeUnit,UnitCompleteState? afterUnit)
    {
        if (beforeUnit==null || afterUnit==null) return false;
        if (beforeUnit.MovementRatioExact is decimal bExact and >=0m and <=1m &&
            afterUnit.MovementRatioExact is decimal aExact and >=0m and <=1m)
            return aExact<bExact;
        if (beforeUnit.MovementRatio is float bFloat && float.IsFinite(bFloat) && bFloat is >=0f and <=1f &&
            afterUnit.MovementRatio is float aFloat && float.IsFinite(aFloat) && aFloat is >=0f and <=1f)
            return aFloat<bFloat;
        return false;
    }

    private static bool UnitHealthDropped(UnitCompleteState? beforeUnit,UnitCompleteState? afterUnit)
    {
        if (beforeUnit?.HealthRatio is not float bHp || !float.IsFinite(bHp) || bHp<=0f) return false;
        if (afterUnit?.HealthRatio is not float aHp || !float.IsFinite(aHp) || aHp<0f) return false;
        return aHp<bHp;
    }

    private static bool LauncherEnteredMissionState(EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,ulong squadronGuid,ulong unitGuid)
    {
        var beforeSq=FieldOperationRules.Squadron(before,squadronGuid);
        var afterSq=FieldOperationRules.Squadron(after,squadronGuid);
        if (beforeSq==null || afterSq==null || beforeSq.OwnRosterVerified!=true || afterSq.OwnRosterVerified!=true ||
            afterSq.TileIndex!=beforeSq.TileIndex) return false;
        var beforeUnit=beforeSq.Units.SingleOrDefault(u=>u.UnitGuid==unitGuid);
        var afterUnit=afterSq.Units.SingleOrDefault(u=>u.UnitGuid==unitGuid);
        if (beforeUnit==null || afterUnit==null) return false;
        return (beforeUnit.Operations?.FlightState!="OnMission" && afterUnit.Operations?.FlightState=="OnMission") ||
            (beforeSq.IsLockedByAirStrike!=true && afterSq.IsLockedByAirStrike==true) ||
            (beforeSq.SquadronState!="OnMission" && afterSq.SquadronState=="OnMission");
    }

    private static string StrikeUnconfirmedFeedback(string op,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong parent,ulong[]? units,bool air,string obsNote)
    {
        string nativeResp=string.IsNullOrWhiteSpace(ticket.PostOrderResponse)
            ? (string.IsNullOrWhiteSpace(ticket.OrderResponse) ? "unknown" : ticket.OrderResponse)
            : $"{ticket.OrderResponse}/{ticket.PostOrderResponse}";
        List<UnitCompleteState>? beforeUnits=air
            ? FieldOperationRules.Squadron(before,parent)?.Units
            : FieldOperationRules.Army(before,parent)?.Units;
        List<UnitCompleteState>? afterUnits=air
            ? FieldOperationRules.Squadron(after,parent)?.Units
            : FieldOperationRules.Army(after,parent)?.Units;
        string mpSummary;
        if (units is not {Length:>0} || beforeUnits==null || afterUnits==null)
        {
            mpSummary="unavailable";
        }
        else
        {
            static decimal? ReadMp(UnitCompleteState? u) => u==null ? null :
                u.MovementRatioExact ?? (u.MovementRatio is float r && float.IsFinite(r) ? (decimal?)r : null);
            mpSummary=string.Join(",",units.Select(id=>
            {
                var bu=beforeUnits.Count(u=>u?.UnitGuid==id)==1 ? beforeUnits.Single(u=>u?.UnitGuid==id) : null;
                var au=afterUnits.Count(u=>u?.UnitGuid==id)==1 ? afterUnits.Single(u=>u?.UnitGuid==id) : null;
                decimal? bmp=ReadMp(bu);
                decimal? amp=ReadMp(au);
                if (!bmp.HasValue || !amp.HasValue) return $"{id}:unavailable";
                decimal spent=amp.Value<bmp.Value ? bmp.Value-amp.Value : 0m;
                return $"{id}:{bmp.Value.ToString("0.###",CultureInfo.InvariantCulture)}->{amp.Value.ToString("0.###",CultureInfo.InvariantCulture)}(spent={spent.ToString("0.###",CultureInfo.InvariantCulture)})";
            }));
        }
        string details=$"NativeAccepted={nativeResp} | TargetProof=Unconfirmed | ObservedMpSpent={mpSummary}{obsNote}";
        return $"Pending verification for {op}. {details}. Check your own military {(air?"air":"operations")} panel before retrying. No damage inferred.";
    }

    // Strict live-visible, seat-isolated target delta check for strike secondary proof.
    // Never inspects fogged tiles and never treats a merely vanished world army as a confirmed hit.
    private static bool VisibleTargetDamagedOrKilled(int me,int cell,EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,out string detail)
    {
        detail="";
        if (cell<0 || FieldIdentity.Visible(before,cell) is not {} bHex ||
            FieldIdentity.Visible(after,cell) is not {} aHex) return false;

        if (before.Military?.ActiveBattles!=null && after.Military?.ActiveBattles!=null)
        {
            foreach (var bBefore in before.Military.ActiveBattles)
            {
                if (bBefore==null || bBefore.BattleGuid==0 || bBefore.ViewerTurn?.EmpireIndex!=me ||
                    bBefore.Report?.Units==null) continue;
                var afterMatches=after.Military.ActiveBattles.Where(b=>b!=null &&
                    b.BattleGuid==bBefore.BattleGuid && b.ViewerTurn?.EmpireIndex==me).Take(2).ToArray();
                if (afterMatches.Length!=1 || afterMatches[0].Report?.Units==null) continue;
                var bAfter=afterMatches[0];

                var bTargets=bBefore.Report.Units.Where(u=>u!=null && u.TileIndex==cell &&
                    u.EmpireIndex>=0 && u.EmpireIndex!=me && u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed)
                    .Take(2).ToArray();
                if (bTargets.Length==1)
                {
                    var uBefore=bTargets[0];
                    var aMatches=uBefore.BattleUnitGuid!=0
                        ? bAfter.Report.Units.Where(u=>u!=null && u.BattleUnitGuid==uBefore.BattleUnitGuid &&
                            u.EmpireIndex==uBefore.EmpireIndex && u.IsVisibleToViewer).Take(2).ToArray()
                        : bAfter.Report.Units.Where(u=>u!=null && u.TileIndex==cell &&
                            u.EmpireIndex==uBefore.EmpireIndex && u.DefinitionName==uBefore.DefinitionName &&
                            u.IsVisibleToViewer && !u.IsUndeployed).Take(2).ToArray();
                    if (aMatches.Length==1)
                    {
                        var uAfter=aMatches[0];
                        if (uAfter.IsDead)
                        {
                            detail="visible battle target killed at target tile";
                            return true;
                        }
                        if (uAfter.TileIndex==cell &&
                            uBefore.HealthRatio is float bh && float.IsFinite(bh) && bh>0f &&
                            uAfter.HealthRatio is float ah && float.IsFinite(ah) && ah>=0f && ah<bh)
                        {
                            detail="visible battle target took health damage at target tile";
                            return true;
                        }
                    }
                    else if (uBefore.BattleUnitGuid==0)
                    {
                        bool cellCleared=!bAfter.Report.Units.Any(u=>u!=null && u.TileIndex==cell &&
                            u.EmpireIndex==uBefore.EmpireIndex && u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed);
                        int beforeDead=bBefore.Report.Units.Count(u=>u!=null && u.EmpireIndex==uBefore.EmpireIndex &&
                            u.DefinitionName==uBefore.DefinitionName && u.IsVisibleToViewer && u.IsDead);
                        int afterDead=bAfter.Report.Units.Count(u=>u!=null && u.EmpireIndex==uBefore.EmpireIndex &&
                            u.DefinitionName==uBefore.DefinitionName && u.IsVisibleToViewer && u.IsDead);
                        if (cellCleared && afterDead>beforeDead)
                        {
                            detail="visible battle target killed at target tile";
                            return true;
                        }
                    }
                }

                if (bBefore.ViewerTurn.VisibleFortifications!=null && bAfter.ViewerTurn?.VisibleFortifications!=null)
                {
                    var bf=bBefore.ViewerTurn.VisibleFortifications.Where(f=>f!=null && f.TileIndex==cell &&
                        f.EmpireIndex>=0 && f.EmpireIndex!=me).Take(2).ToArray();
                    if (bf.Length==1 && bf[0].HealthRatio is float bfh && float.IsFinite(bfh) && bfh>0f)
                    {
                        var af=bAfter.ViewerTurn.VisibleFortifications.Where(f=>f!=null && f.TileIndex==cell &&
                            f.EmpireIndex==bf[0].EmpireIndex).Take(2).ToArray();
                        if (af.Length==1 && af[0].HealthRatio is float afh && float.IsFinite(afh) &&
                            afh>=0f && afh<bfh)
                        {
                            detail="visible battle fortification damaged at target tile";
                            return true;
                        }
                    }
                }
            }
        }

        var bArmy=FieldIdentity.VisibleForeignArmy(before,cell);
        var aArmy=FieldIdentity.VisibleForeignArmy(after,cell);
        if (bArmy!=null && aArmy!=null && bArmy.ArmyGuid==aArmy.ArmyGuid &&
            bArmy.OwnerEmpireIndex==aArmy.OwnerEmpireIndex && bArmy.IsInvisible!=true && aArmy.IsInvisible!=true)
        {
            if (bArmy.HealthRatio is float bh && float.IsFinite(bh) && bh>0f &&
                aArmy.HealthRatio is float ah && float.IsFinite(ah) && ah>=0f && ah<bh)
            {
                detail="visible foreign army took health damage at target tile";
                return true;
            }
            if ((bArmy.UnitsTotalCount>0 && aArmy.UnitsTotalCount>=0 && aArmy.UnitsTotalCount<bArmy.UnitsTotalCount) ||
                (bArmy.Units.Count>0 && aArmy.Units.Count<bArmy.Units.Count &&
                 (bArmy.UnitsTotalCount<0 || bArmy.UnitsTotalCount==bArmy.Units.Count)))
            {
                detail="visible foreign army lost unit(s) at target tile";
                return true;
            }
        }

        static SquadronCompleteState? ForeignSquadronAt(EmpireCompleteHumanView v,int tile,HexTileCompleteState hex)
        {
            if (hex.VisibleSquadronGuid==0 || v.Military?.VisibleForeignSquadrons==null) return null;
            var rows=v.Military.VisibleForeignSquadrons.Where(s=>s!=null && s.TileIndex==tile &&
                s.OwnerEmpireIndex>=0 && s.OwnerEmpireIndex!=v.Meta.EmpireIndex &&
                s.SquadronGuid==hex.VisibleSquadronGuid && s.IsInvisible!=true).Take(2).ToArray();
            return rows.Length==1 ? rows[0] : null;
        }
        var bSq=ForeignSquadronAt(before,cell,bHex);
        var aSq=ForeignSquadronAt(after,cell,aHex);
        if (bSq!=null && aSq!=null && bSq.SquadronGuid==aSq.SquadronGuid &&
            bSq.OwnerEmpireIndex==aSq.OwnerEmpireIndex)
        {
            if (bSq.HealthRatio is float bh && float.IsFinite(bh) && bh>0f &&
                aSq.HealthRatio is float ah && float.IsFinite(ah) && ah>=0f && ah<bh)
            {
                detail="visible foreign squadron took health damage at target tile";
                return true;
            }
            if (bSq.UnitCount>0 && aSq.UnitCount>=0 && aSq.UnitCount<bSq.UnitCount)
            {
                detail="visible foreign squadron lost aircraft at target tile";
                return true;
            }
        }
        return false;
    }

    private static bool VerifiedAirportAutoMerge(int me, ulong parent, int cell, ArmyCompleteState oldA,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, out ulong mergedDestGuid)
    {
        mergedDestGuid = 0;
        if (before.Military?.OwnArmies == null || after.Military?.OwnArmies == null) return false;
        if (after.Military.OwnArmies.Any(a => a == null || a.ArmyGuid == parent)) return false;

        static HashSet<ulong>? VerifiedUnits(ArmyCompleteState army, int owner)
        {
            if (army.OwnerEmpireIndex != owner || army.Units == null || army.Units.Count == 0 ||
                (army.UnitsTotalCount >= 0 && army.UnitsTotalCount != army.Units.Count) ||
                army.OwnCondition?.OwnRosterVerified == false)
                return null;
            var ids = new HashSet<ulong>();
            foreach (var u in army.Units)
            {
                if (u?.UnitGuid is not ulong guid || guid == 0 || !ids.Add(guid))
                    return null;
            }
            return ids;
        }

        var movedUnits = VerifiedUnits(oldA, me);
        if (movedUnits == null) return false;

        var destBeforeCandidates = before.Military.OwnArmies
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.ArmyGuid != parent && a.ArmyGuid != 0 && a.TileIndex == cell)
            .Take(2).ToArray();
        if (destBeforeCandidates.Length != 1) return false;
        var destBefore = destBeforeCandidates[0];
        if (FieldOperationRules.Army(before, destBefore.ArmyGuid) != destBefore) return false;

        var destAfterCandidates = after.Military.OwnArmies
            .Where(a => a != null && a.OwnerEmpireIndex == me && a.TileIndex == cell)
            .Take(2).ToArray();
        if (destAfterCandidates.Length != 1) return false;
        var destAfter = destAfterCandidates[0];
        if (destAfter.ArmyGuid != destBefore.ArmyGuid || FieldOperationRules.Army(after, destAfter.ArmyGuid) != destAfter)
            return false;

        var destBeforeUnits = VerifiedUnits(destBefore, me);
        var destAfterUnits = VerifiedUnits(destAfter, me);
        if (destBeforeUnits == null || destAfterUnits == null || destBeforeUnits.Overlaps(movedUnits))
            return false;

        var expected = new HashSet<ulong>(destBeforeUnits);
        expected.UnionWith(movedUnits);
        if (!destAfterUnits.SetEquals(expected)) return false;

        foreach (ulong uid in expected)
        {
            if (!ViewerUnitFacts.TryLocate(after, uid, out var owner, out _) || owner != destAfter)
                return false;
        }

        mergedDestGuid = destAfter.ArmyGuid;
        return true;
    }

    private static string FormatAirportDestinationLabel(EmpireCompleteHumanView view, int tileIndex)
    {
        if (tileIndex < 0) return "tile unknown";
        if (view.Meta is { WorldWidth: > 0 } meta &&
            (meta.WorldHeight <= 0 || (long)tileIndex < (long)meta.WorldWidth * meta.WorldHeight))
            return $"tile {tileIndex} ({tileIndex % meta.WorldWidth},{tileIndex / meta.WorldWidth})";
        return $"tile {tileIndex}";
    }

    private static string FormatAirliftMpNote(List<UnitCompleteState> beforeUnits, List<UnitCompleteState>? afterUnits)
    {
        if (afterUnits == null || beforeUnits.Count == 0) return "; MP delta unknown";
        int observed = 0, dropped = 0;
        foreach (var bu in beforeUnits)
        {
            if (bu?.UnitGuid is not ulong id || id == 0) return "; MP delta unknown";
            var au = afterUnits.FirstOrDefault(u => u?.UnitGuid == id);
            if (au == null) return "; MP delta unknown";
            bool hasBefore = TryReadUnitMovementRatio(bu, out decimal br);
            bool hasAfter = TryReadUnitMovementRatio(au, out decimal ar);
            if (!hasBefore || !hasAfter) continue;
            observed++;
            if (ar < br) dropped++;
        }
        if (observed == 0) return "; MP delta unknown";
        if (dropped == beforeUnits.Count) return "; MP consumed";
        if (dropped > 0) return $"; MP consumed on {dropped}/{beforeUnits.Count} unit(s)";
        if (observed == beforeUnits.Count) return "; MP unchanged";
        return "; MP delta partially observed";
    }

    private static bool TryReadUnitMovementRatio(UnitCompleteState unit, out decimal ratio)
    {
        if (unit.MovementRatioExact is decimal exact and >= 0m and <= 1m)
        {
            ratio = exact;
            return true;
        }
        if (unit.MovementRatio is float f && float.IsFinite(f) && f is >= 0f and <= 1f)
        {
            ratio = (decimal)f;
            return true;
        }
        ratio = 0m;
        return false;
    }
}
