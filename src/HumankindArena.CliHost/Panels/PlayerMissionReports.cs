using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Use only the participant rows retained for the requested player. A recipient
// sees their own losses. There is no inference about the sender or adjacent cells.
public static class PlayerMissionReports
{
    public static IEnumerable<OwnStrikeReport> Visible(EmpireCompleteHumanView v)
    {
        if (v?.Military?.OwnStrikeReports==null || v.Meta==null || v.Map?.HexTilesIncluded!=true ||
            v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0)return Array.Empty<OwnStrikeReport>();
        return v.Military.OwnStrikeReports.Where(r=>FieldOperationRules.SafeReport(r,v.Meta.EmpireIndex) &&
            r.TileIndex<(long)v.Meta.WorldWidth*v.Meta.WorldHeight && FieldOperationRules.Visible(v,r.TileIndex)!=null);
    }

    public static IEnumerable<PendingReportAck> Pending(EmpireCompleteHumanView v)
    {
        if(v?.Military?.ReportAcknowledgements==null || v.Meta==null ||
            v.Meta.EmpireIndex<0 || v.Meta.Turn<0)return Array.Empty<PendingReportAck>();
        return v.Military.ReportAcknowledgements.Where(a=>FieldOperationRules.CurrentAck(v,a))
            .GroupBy(a=>a.ReportId,StringComparer.Ordinal).Where(g=>g.Count()==1)
            .OrderBy(g=>g.Key,StringComparer.Ordinal).Select(g=>g.Single());
    }

    public static string Describe(OwnStrikeReport row,int width)
    {
        string what = row.AsInitiator ? "Your mission" : "Your forces affected";
        string lost = row.AsInitiator ? $"air combat={row.OwnAirLosses}" :
            $"land={row.OwnLandLosses}, naval={row.OwnNavalLosses}, air={row.OwnAirLosses}, districts={row.OwnDistrictLosses}";
        return $"{what} {row.Action} @ ({row.TileIndex%width},{row.TileIndex/width}) | Own losses {lost}"+
            $", own war support change={row.OwnWarSupportGainExact?.ToString("G29")??row.OwnWarSupportGain?.ToString("0.###")??"unknown"}";
    }

    public static string Summary(EmpireCompleteHumanView v)
    {
        var rows=Visible(v).ToList();
        var pending=Pending(v).ToArray();
        int receipts=pending.Length;
        if (rows.Count==0 && receipts==0)return "";
        var victims=rows.Where(r=>!r.AsInitiator).ToList();
        string detail=victims.Count==0 ? "" :
            $" Your reported losses include land {victims.Sum(x=>(long)x.OwnLandLosses!.Value)}, naval {victims.Sum(x=>(long)x.OwnNavalLosses!.Value)}, "+
            $"air {victims.Sum(x=>(long)x.OwnAirLosses)}, districts {victims.Sum(x=>(long)x.OwnDistrictLosses!.Value)}.";
        int pins=pending.Count(a=>a.Action==BattlePin.Action);
        if(pins>0)return $"- Strike reports: {rows.Count} on file, {victims.Count} affecting your side.{detail} "+
            $"Pending acknowledgements: {receipts}. Battle pins: {pins}. IDs: view_panel(tab=\"military\", targetId=\"reports\").";
        return $"- Military reports visible now · {rows.Count} on file, {victims.Count} affecting your side. {receipts} acknowledgements pending.{detail} "+
            "Read view_panel(tab=\"military\", targetId=\"reports\").";
    }

    public static string Panel(EmpireCompleteHumanView v)
    {
        string[] lines=Visible(v).Select(r=>"- "+Describe(r,v.Meta.WorldWidth))
            .Concat(Pending(v)
                .Select(a=>(a.ResultBattleGuid is ulong battle?$"- Dismiss your result pin for battle {battle} (notification Phase={a.Phase}; dismisses notification pin only, distinct from OrderBattleResultAcknowledge and BarrierRelease)":$"- {a.Phase}")+(a.TileIndex is int tile ? $" at ({tile%v.Meta.WorldWidth},{tile/v.Meta.WorldWidth})" : "")+" · "+
                    $"acknowledge_report(reportId=\"{a.ReportId}\")")).ToArray();
        return lines.Length==0 ? "No current mission reports visible to your seat." :
            "## Reports affecting your empire\nUse only a listed reportId to acknowledge. Titles and coordinates are descriptive.\n"+string.Join("\n",lines);
    }
}
