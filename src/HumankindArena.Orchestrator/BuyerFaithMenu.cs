using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal sealed partial class OtherCityFaithMenu
{
    private sealed record BuyerStamp(DateTimeOffset At,int Chars,int Site,int Other);

    private static bool Shown(EmpireCompleteHumanView view,SettlementCompleteState town,int tile)
    {
        if(town.Districts.Where(d=>d.TileIndex==tile).Take(2).ToArray() is not
            [{DistrictType:"Extension",InactiveFlags:"None",DistrictGuid:>0} row] ||
           FieldIdentity.Visible(view,tile) is not {} h || h.TerritoryIndex!=town.MainTerritoryIndex ||
           tile!=town.TileIndex && row.ExtractResource!=false || h.VisibleDistrictGuid!=row.DistrictGuid || h.DistrictName!=row.DefinitionName ||
           h.Row!=row.Row || h.Column!=row.Column)return false;
        return view.Map.ExploredHexTiles.Count(t=>t.TileIndex==tile || t.VisibleDistrictGuid==row.DistrictGuid ||
            t.Row==h.Row && t.Column==h.Column)==1;
    }

    // Called after the ordinary single-order and full tool body checks. No data
    // from the companion city_queue is used as evidence for this purchase.
    private static Prior? Buyer(LlmCallAuditRecord a,ToolCallAuditLine t,EmpireCompleteHumanView input,
        EmpireCompleteHumanView after,GameActionCommandDto cmd,GameActionResultDto result,string scope)
    {
        if(a.ReturnedToolDigests is not [var earlier,var paid] || earlier==paid ||
            a.CallIndexWithinTurn!=a.Round || a.ActiveTools.Count(n=>n=="city_queue")!=1 ||
            t.Delivery is not {BodyChars:>0 and <=8192} d || !(d.InputFrame<d.ReturnedFrame) ||
            !(d.InputObservation<d.ReturnedObservation) || !(d.InputCapturedAtUtc<d.ReturnedCapturedAtUtc) ||
            result.ObservedBuyout is not {SettlementGuid:var id,TileIndex:int tile} ||
            input.Settlements.Single(c=>c.SettlementGuid==id) is not {Districts:{Count:>=3 and <=4096} prior,
                LiveMeasures.ExactYields.Faith:decimal field} old ||
            after.Settlements.Single(c=>c.SettlementGuid==id) is not {Districts:{} rows,
                LiveMeasures.SumOfFaithInSettlementExact:decimal total} town ||
            rows.Count!=prior.Count || old.TileIndex!=town.TileIndex || old.MainTerritoryIndex!=town.MainTerritoryIndex ||
            !EnginePanelInspector.CurrentFaithAgreement(input,old,field) ||
            !EnginePanelInspector.CurrentFaithGap(after,town,field,total))return null;

        var baseline=prior.ToDictionary(row=>row.TileIndex);
        int other=-1;
        foreach(var now in rows)
        {
            if(!baseline.TryGetValue(now.TileIndex,out var was) || now.DistrictGuid!=was.DistrictGuid ||
               now.Column!=was.Column || now.Row!=was.Row || string.IsNullOrWhiteSpace(now.DefinitionName) ||
               (now.TileIndex==tile ? now.DefinitionName==was.DefinitionName : now.DefinitionName!=was.DefinitionName))return null;
            if(now.Yields.Faith==was.Yields.Faith)continue;
            if(other>=0 || now.TileIndex==tile || now.TileIndex==town.TileIndex)return null;
            other=now.TileIndex;
        }
        if(other<0 || tile==town.TileIndex || !baseline.TryGetValue(tile,out var previous) ||
           previous.Yields.Faith!=0 || !Shown(input,old,tile) || !Shown(after,town,tile) ||
           !Shown(input,old,other) || !Shown(after,town,other) ||
           !Shown(input,old,town.TileIndex) || !Shown(after,town,town.TileIndex) ||
           !SimulationOrderToolHandler.ExactReplacement(cmd,result,input,after,old,town,
                previous,rows.Single(x=>x.TileIndex==tile)))return null;
        var m=after.Meta;
        return new(scope,a.Round,1,MarchReading.Digest(earlier+paid),d.BodySha256,
            m.SandboxFrame,m.SeatObservationSequence!.Value,t.TimestampUtc,id,town.TileIndex,town.MainTerritoryIndex,
            rows.Count,field,total,Roster(town),new(m.CapturedAtUtc,d.BodyChars,tile,other));
    }

    private static string? BuyerLine(Prior p,BuyerStamp x,EmpireCompleteHumanView view,
        List<LlmChatMessage> messages,int seat,int turn,int round)
    {
        // Use exactly the view which supplied the buyer's readings. Any later
        // observation, even one on the same frame, makes this menu cue ineligible.
        if(round!=p.Round+1 || Scope(view,seat,turn)!=p.Scope || view.Meta.SandboxFrame!=p.Frame ||
           view.Meta.SeatObservationSequence!=p.Observation || view.Meta.CapturedAtUtc!=x.At ||
           view.Settlements.Where(c=>c.SettlementGuid==p.City).Take(2).ToArray() is not [var city] ||
           city.TileIndex!=p.Center || city.MainTerritoryIndex!=p.Region || city.Districts.Count!=p.Count ||
           !EnginePanelInspector.CurrentFaithGap(view,city,p.Field,p.Total) || Roster(city)!=p.Roster ||
           !Shown(view,city,x.Site) || !Shown(view,city,x.Other) || !Shown(view,city,p.Center) ||
           messages.Count<3 || messages[^3] is not {Role:"assistant",ToolCalls:[var first,var last]} ||
           first.Name!="city_queue" || last.Name!="city_buyout" || first.Id==last.Id ||
           string.IsNullOrWhiteSpace(first.Id) || string.IsNullOrWhiteSpace(last.Id) ||
           MarchReading.Digest(Stamp(first.Id,first.Name,first.ArgumentsJson)+Stamp(last.Id,last.Name,last.ArgumentsJson))!=p.Batch ||
           messages[^2] is not {Role:"tool",Name:"city_queue",HostClock:null} prev || prev.ToolCallId!=first.Id ||
           messages[^1] is not {Role:"tool",Name:"city_buyout",HostClock:{} clock,HostLimit:null,Content:string body} final ||
           final.ToolCallId!=last.Id || messages.Count(r=>r.Role=="tool" && r.ToolCallId==first.Id)!=1 ||
           messages.Count(r=>r.Role=="tool" && r.ToolCallId==last.Id)!=1 || clock.At!=x.Chars+2 ||
           body.Length!=clock.At+clock.Line.Length || !body.EndsWith("\n\n"+clock.Line,StringComparison.Ordinal) ||
           MarchReading.Digest(body[..x.Chars])!=p.Reply)return null;
        string start=FormattableString.Invariant($"[T{turn} E{seat} turn response {round}/");
        int end=clock.Line.IndexOf(']');
        if(end<=start.Length || !clock.Line.StartsWith(start,StringComparison.Ordinal) ||
            !int.TryParse(clock.Line.AsSpan(start.Length,end-start.Length),NumberStyles.None,
                CultureInfo.InvariantCulture,out int limit) || limit<=round || limit>100 ||
            clock.Line!=start+FormattableString.Invariant($"{limit}] {limit-round+1} response(s) left including this one."))return null;
        return FormattableString.Invariant($" Own faith/t, city {p.City} T{turn} F{p.Frame} O{p.Observation} | field FaithNetFromDistricts={p.Field:G29}, {p.Count} shown district rows sum={p.Total:G29}, city total={p.Total:G29}. Readings differ. Cause unknown. Recheck cities {p.City}:overview.");
    }
}
