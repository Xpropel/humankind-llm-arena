using System.Diagnostics;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool SameAirOrder(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,GameActionResultDto ticket,ulong parent,ulong[] units,int tile)
    {
        if (cmd.ActionType!="air_strike" || !BoundNativeChange(cmd,ticket,"OrderCreateAirStrike",before,after) ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            FieldOperationRules.Check(before,cmd.ActionType,cmd.Parameters)!=null ||
            parent==0 || units is not {Length:>0} || tile<0 || FieldIdentity.Visible(before,tile)==null ||
            before.Military?.ReportAcknowledgements==null || before.Military.OwnStrikeReports==null ||
            FieldIdentity.Squadron(before,parent) is not {OwnRosterVerified:true,IsLockedByAirStrike:false} source ||
            source.Units.Any(u=>u.Operations?.FlightState=="OnMission"))return false;
        var expected=StrikePreviewRules.Parameters(cmd.ActionType,parent,units,tile);
        return cmd.Parameters.Count==expected.Count && expected.All(kv=>cmd.Parameters.GetValueOrDefault(kv.Key)==kv.Value);
    }

    internal static ObservedAirMission? NewAirMissionReport(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        return NewAirMissionReport(before,after,cmd,ticket,out _);
    }

    private static ObservedAirMission? NewAirMissionReport(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,GameActionResultDto ticket,out bool ambiguous)
    {
        ambiguous=false;
        var p=cmd.Parameters;
        if (cmd.ActionType!="air_strike" ||
            !ulong.TryParse(p.GetValueOrDefault("squadronGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var parent) ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
            !FieldIdentity.TryUnits(p.GetValueOrDefault("unitGuids"),out var units) ||
            !SameAirOrder(before,after,cmd,ticket,parent,units,tile) || after.Military?.OwnStrikeReports==null ||
            FieldIdentity.Visible(after,tile)==null)return null;
        string dmgType=StrikePreviewRules.DamageType(cmd.ActionType);
        bool ExactUnits(List<ulong>? ids)=>ids!=null && ids.Count==units.Length &&
            ids.Distinct().Count()==units.Length && ids.Order().SequenceEqual(units.Order());
        bool IsNewReport(OwnStrikeReport? r)=>r?.AsInitiator==true && r.Action==dmgType &&
            r.OwnFormation==parent && r.OwnUnitIds!=null &&
            before.Military.ReportAcknowledgements.All(x=>x?.ReportId!=r.SourceReportId) &&
            before.Military.OwnStrikeReports.All(x=>x?.SourceReportId!=r.SourceReportId);
        bool New(OwnStrikeReport r)=>IsNewReport(r) && r.TileIndex==tile &&
            FieldIdentity.PublishedForViewer(after,r) && ExactUnits(r.OwnUnitIds);
        bool NewOverlap(OwnStrikeReport r)=>IsNewReport(r) && r.OwnUnitIds.Any(id=>units.Contains(id));
        var hits=after.Military.OwnStrikeReports.Where(New).Take(2).ToArray();
        if (hits.Length==0)
        {
            ambiguous=after.Military.OwnStrikeReports.Any(NewOverlap);
            return null;
        }
        if (hits.Length!=1 || after.Military.OwnStrikeReports.Count(x=>x?.AsInitiator==true &&
            x.SourceReportId==hits[0].SourceReportId)!=1 ||
            after.Military.OwnStrikeReports.Count(NewOverlap)!=1)
        {
            ambiguous=true;
            return null;
        }
        var meta=after.Meta;
        return new ObservedAirMission {ActionId=cmd.ActionId,Viewer=meta.EmpireIndex,GameId=meta.GameId,
            LoadId=meta.LoadId,Turn=meta.Turn,ObservedAtFrame=meta.SandboxFrame,SourceReportId=hits[0].SourceReportId,
            SquadronGuid=parent,OwnUnitIds=units,TileIndex=tile};
    }

    internal static bool MatchesAirReceipt(EmpireCompleteHumanView before,EmpireCompleteHumanView latest,
        GameActionCommandDto cmd,GameActionResultDto ticket,ObservedAirMission? proof)
    {
        var m=before.Meta;
        if (proof==null || proof.GameId!=m.GameId || proof.LoadId!=m.LoadId || proof.Turn!=m.Turn ||
            proof.Viewer!=m.EmpireIndex || proof.ActionId!=cmd.ActionId || proof.ObservedAtFrame<=m.SandboxFrame ||
            proof.ObservedAtFrame>latest.Meta.SandboxFrame || proof.SourceReportId is not {Length:64} key || !key.All(Uri.IsHexDigit) ||
            proof.TileIndex is not int tile || proof.OwnUnitIds is not {Length:>0} proofUnits ||
            proofUnits.Distinct().Count()!=proofUnits.Length ||
            !SameAirOrder(before,latest,cmd,ticket,proof.SquadronGuid,proofUnits,tile) ||
            before.Military.ReportAcknowledgements.Any(r=>r?.ReportId==key) ||
            before.Military.OwnStrikeReports.Any(r=>r?.SourceReportId==key))
            return false;
        if (latest.Military?.OwnStrikeReports!=null)
        {
            string dmg=StrikePreviewRules.DamageType(cmd.ActionType);
            var sameKey=latest.Military.OwnStrikeReports.Where(r=>r?.SourceReportId==key && r.AsInitiator).ToArray();
            if (sameKey.Length>0 && (sameKey.Length!=1 || sameKey[0].Action!=dmg ||
                sameKey[0].OwnFormation!=proof.SquadronGuid || sameKey[0].TileIndex!=tile ||
                sameKey[0].OwnUnitIds==null || sameKey[0].OwnUnitIds.Count!=proofUnits.Length ||
                sameKey[0].OwnUnitIds.Distinct().Count()!=proofUnits.Length ||
                !sameKey[0].OwnUnitIds.Order().SequenceEqual(proofUnits.Order())))
                return false;
            if (latest.Military.OwnStrikeReports.Any(r=>r?.AsInitiator==true && r.SourceReportId!=key &&
                r.Action==dmg && r.OwnFormation==proof.SquadronGuid &&
                r.OwnUnitIds!=null && r.OwnUnitIds.Any(id=>proofUnits.Contains(id)) &&
                !before.Military.ReportAcknowledgements.Any(x=>x?.ReportId==r.SourceReportId) &&
                !before.Military.OwnStrikeReports.Any(x=>x?.SourceReportId==r.SourceReportId)))
                return false;
        }
        return true;
    }

    private static string AirUnconfirmedFeedback(GameActionResultDto ticket,bool conflict,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong parent,ulong[]? units,bool onMission)
    {
        string nativeResp=string.IsNullOrWhiteSpace(ticket.PostOrderResponse)
            ? (string.IsNullOrWhiteSpace(ticket.OrderResponse) ? "unknown" : ticket.OrderResponse)
            : $"{ticket.OrderResponse}/{ticket.PostOrderResponse}";
        string proofState=conflict ? "Conflict" : "Unconfirmed";
        var beforeSq=FieldIdentity.Squadron(before,parent);
        var afterSq=FieldIdentity.Squadron(after,parent);
        string mpSummary;
        if (units is not {Length:>0} || beforeSq?.Units==null || afterSq?.Units==null)
        {
            mpSummary="unavailable";
        }
        else
        {
            static decimal? ReadMp(UnitCompleteState? u) => u == null ? null :
                u.MovementRatioExact ?? (u.MovementRatio is float r && float.IsFinite(r) ? (decimal?)r : null);
            mpSummary=string.Join(",",units.Select(id=>
            {
                var bu=beforeSq.Units.Count(u=>u?.UnitGuid==id)==1 ? beforeSq.Units.Single(u=>u?.UnitGuid==id) : null;
                var au=afterSq.Units.Count(u=>u?.UnitGuid==id)==1 ? afterSq.Units.Single(u=>u?.UnitGuid==id) : null;
                decimal? bmp=ReadMp(bu);
                decimal? amp=ReadMp(au);
                if (!bmp.HasValue || !amp.HasValue) return $"{id}:unavailable";
                decimal spent=amp.Value<bmp.Value ? bmp.Value-amp.Value : 0m;
                return $"{id}:{bmp.Value.ToString("0.###",CultureInfo.InvariantCulture)}->{amp.Value.ToString("0.###",CultureInfo.InvariantCulture)}(spent={spent.ToString("0.###",CultureInfo.InvariantCulture)})";
            }));
        }
        string lockNote=afterSq?.IsLockedByAirStrike==true ? "; squadron still locked by air strike" : string.Empty;
        string details=$"NativeAccepted={nativeResp} | TargetProof={proofState} | ObservedMpSpent={mpSummary}{lockNote}";
        return onMission
            ? $"Pending verification for air_strike. The selected aircraft are on mission. No matching result report yet. {details}. Check military reports. Do not resubmit automatically."
            : $"Pending verification for air_strike. {details}. Check your own military air panel before retrying. No damage inferred.";
    }

    private static string AirReceiptFeedback(ObservedAirMission proof)=>
        $"Verified your air_strike for squadron {proof.SquadronGuid} from a new matching mission report at frame {proof.ObservedAtFrame}. "+
        "This report confirms the mission. It does not establish any enemy losses.";

    private static string AirSecondaryFeedback(ulong squadronGuid,string detail)=>
        $"Verified your air_strike for squadron {squadronGuid} without a bombardment aftermath report ({detail}). "+
        "Check your military air panel and visible targets before another mission.";

    // Secondary verification for air_strike when HUMANKIND omits BombardmentAftermathInfo
    // (active-battle target, full interception/shot-down, or fighter-only strike).
    // Never accepts an unchanged snapshot, an in-flight OnMission state with unchanged MP/HP/roster,
    // a competing/ambiguous report, or a fogged target.
    internal static bool HasSecondaryAirStrikeEvidence(int me,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,GameActionResultDto ticket,ulong parent,ulong[] units,int tile,out string detail)
    {
        detail="";
        if (!SameAirOrder(before,after,cmd,ticket,parent,units,tile) ||
            NewAirMissionReport(before,after,cmd,ticket,out bool ambiguous)!=null || ambiguous ||
            !ValidOwnSquadronRosters(after,me)) return false;
        var beforeSq=FieldIdentity.Squadron(before,parent);
        if (beforeSq?.Units==null) return false;
        if (after.Military.OwnSquadrons.Any(s=>s.SquadronGuid!=parent &&
            s.Units.Any(u=>u.UnitGuid is ulong gid && units.Contains(gid)))) return false;
        var afterSq=FieldIdentity.Squadron(after,parent);
        int shotDown=units.Count(id=>!after.Military.OwnSquadrons.Any(s=>s.Units.Any(u=>u.UnitGuid==id)));
        if (afterSq==null)
        {
            if (beforeSq.Units.All(u=>u?.UnitGuid is ulong gid && units.Contains(gid)) &&
                shotDown==units.Length)
            {
                detail=$"all {units.Length} selected aircraft were lost during the mission";
                return true;
            }
            return false;
        }
        if (afterSq.TileIndex!=beforeSq.TileIndex) return false;
        string lockNote=afterSq.IsLockedByAirStrike==true ? "; squadron still locked by air strike" : "";
        if (shotDown>0)
        {
            detail=$"{shotDown} of {units.Length} selected aircraft lost during the mission{lockNote}";
            return true;
        }
        bool allPresent=units.All(id=>
            beforeSq.Units.Count(u=>u?.UnitGuid==id)==1 &&
            afterSq.Units.Count(u=>u.UnitGuid==id)==1);
        if (allPresent)
        {
            if (units.All(id=>UnitMovementDropped(beforeSq.Units.Single(u=>u?.UnitGuid==id),
                afterSq.Units.Single(u=>u.UnitGuid==id))))
            {
                detail=$"selected aircraft consumed mission movement points{lockNote}";
                return true;
            }
            if (units.Any(id=>UnitHealthDropped(beforeSq.Units.Single(u=>u?.UnitGuid==id),
                afterSq.Units.Single(u=>u.UnitGuid==id))))
            {
                detail=$"selected aircraft sustained combat damage during the mission{lockNote}";
                return true;
            }
        }
        if (VisibleTargetDamagedOrKilled(me,tile,before,after,out string targetDetail))
        {
            detail=$"{targetDetail}{lockNote}";
            return true;
        }
        return false;
    }

    internal static async Task<(EmpireCompleteHumanView View,bool ReportConflict)> PollAirMissionAsync(
        EmpireCompleteHumanView before,EmpireCompleteHumanView initial,
        GameActionCommandDto cmd,GameActionResultDto ticket,ulong squadronGuid,
        Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,
        Func<bool> stopPolling,CancellationToken ct)
    {
        if (ticket.ObservedAirReport!=null || !BoundNativeTicket(cmd,ticket,"OrderCreateAirStrike") ||
            !PlayerViewBoundary.SameFrameScope(before,initial) || before.Meta.BridgeVersion!=initial.Meta.BridgeVersion ||
            before.Meta.SandboxFrame>initial.Meta.SandboxFrame || initial.UnavailableSections.Count!=0 ||
            before.UnavailableSections.Count!=0 || cmd.ActionType!="air_strike" ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("squadronGuid"),out var actor) || actor!=squadronGuid ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),out var cell) ||
            !FieldOperationRules.TryUnits(cmd.Parameters.GetValueOrDefault("unitGuids"),out var units))
            return (initial,false);

        ObservedAirMission? observed=null;
        bool conflict=false;
        bool secondaryVerified=false;
        int lastFrame=before.Meta.SandboxFrame;
        int unverifiedNewerFrames=0;

        void Record(EmpireCompleteHumanView sample)
        {
            var receipt=NewAirMissionReport(before,sample,cmd,ticket,out bool ambiguous);
            if (ambiguous) conflict=true;
            if (receipt!=null)
            {
                if (observed!=null && observed.SourceReportId!=receipt.SourceReportId) conflict=true;
                observed??=receipt;
            }
            secondaryVerified=!conflict && observed==null && sample.Meta.SandboxFrame>before.Meta.SandboxFrame &&
                HasSecondaryAirStrikeEvidence(before.Meta.EmpireIndex,before,sample,cmd,ticket,squadronGuid,units,cell,out _);
            if (sample.Meta.SandboxFrame>lastFrame)
            {
                lastFrame=sample.Meta.SandboxFrame;
                if (!ResolvingMission(sample,squadronGuid) && observed==null && !secondaryVerified && !conflict)
                    unverifiedNewerFrames++;
                else
                    unverifiedNewerFrames=0;
            }
        }

        var current=initial;
        Record(current);
        int sameFramePolls=0;
        var clock=Stopwatch.StartNew();
        while (!stopPolling() && clock.Elapsed<TimeSpan.FromSeconds(12))
        {
            bool resolving=ResolvingMission(current,squadronGuid);
            bool stillSameFrame=current.Meta.SandboxFrame<=before.Meta.SandboxFrame;
            bool needEvidence=!conflict && observed==null && !secondaryVerified &&
                ((stillSameFrame && sameFramePolls<16) || (!stillSameFrame && unverifiedNewerFrames<2 && sameFramePolls<16));
            if (!resolving && !needEvidence) break;
            if (resolving && sameFramePolls>=48) break;
            ct.ThrowIfCancellationRequested();
            var newer=await read(current,ct);
            if (!PlayerViewBoundary.SameFrameScope(before,newer) || newer.Meta.BridgeVersion!=before.Meta.BridgeVersion ||
                newer.Meta.SandboxFrame<current.Meta.SandboxFrame)
                throw new InvalidDataException("Selection changed during the mission refresh. No further order sent.");
            if (newer.UnavailableSections.Count!=0 || !newer.Map.HexTilesIncluded) break;
            if (newer.Meta.SandboxFrame<=current.Meta.SandboxFrame) sameFramePolls++;
            else sameFramePolls=0;
            current=newer;
            Record(current);
        }
        if (!conflict && MatchesAirReceipt(before,current,cmd,ticket,observed))
            ticket.ObservedAirReport=observed;
        return (current,conflict);
    }
}
