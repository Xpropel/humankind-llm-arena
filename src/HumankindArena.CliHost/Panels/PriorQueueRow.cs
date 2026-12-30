namespace HumankindArena.CliHost;

// This is a reminder of confirmed edits, never a reconstruction of the
// current queue. Store only identifiers and positions the viewer already saw.
public sealed record PriorQueueRow(int Slot,string Name,int? Column=null,int? Row=null)
{
    public static bool Identifier(string? value)=>value is {Length:>0 and <=100} &&
        char.IsAsciiLetter(value[0]) && value.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c));
    internal static string Render(FinalToolObservation entry)
    {
        bool science=entry.Tool=="research_queue";
        if(!science && entry.Tool!="city_queue" || entry.Verified is <1 or >8 ||
            entry.QueueChanges is not {Length:>0 and <=8} edits || edits.Any(x=>x==null) ||
            entry.QueueLength is not >=0 || (science?entry.CityId!=null:entry.CityId is not >0))return "";
        bool removed=entry.RemovedFromQueue;
        int size=entry.QueueLength.Value;
        if(removed){
            if(entry.OriginalSlot!=edits[0].Slot || entry.Verified!=1 || entry.RequestedSlot!=null ||
               !science && edits.Length!=1 || !edits.Select(row=>row.Slot).SequenceEqual(edits.Select(row=>row.Slot).Order()))return "";
        }else{
            if(size==0 || edits.Length!=entry.Verified)return "";
            if(entry.OriginalSlot is {} old){
                if(edits.Length!=1 || old<0 || old>=size)return "";
                if(entry.RequestedSlot is {} target){
                    if(!science || target<0 || target>=size || target==old)return "";
                }else if(edits[0].Slot==old)return "";
            }else if(entry.RequestedSlot!=null)return "";
        }
        var positions=new HashSet<int>();
        var names=new HashSet<string>(StringComparer.Ordinal);
        var text=new List<string>();
        foreach(var row in edits){
            if(row==null || row.Slot<0 || row.Slot>=(long)size+(removed?edits.Length:0) || !positions.Add(row.Slot) || !Identifier(row.Name) ||
                row.Column.HasValue!=row.Row.HasValue || row.Column<0 || row.Row<0 ||
                science && (row.Column.HasValue || !names.Add(row.Name)))return "";
            string place=row.Column.HasValue?$"@({row.Column},{row.Row})":"";
            text.Add($"[{row.Slot}]={row.Name}{place}");
        }
        string city=science?"":$" cityId={entry.CityId}";
        string verb=removed?"removed":entry.OriginalSlot.HasValue?$"moved from=[{entry.OriginalSlot}] to":"queued";
        if(entry.RequestedSlot is {} goal && goal!=edits[0].Slot)
            verb=$"requested from=[{entry.OriginalSlot}] to=[{goal}] observed";
        string detail=$"{city} {verb}={string.Join(",",text)} queueSize={entry.QueueLength}";
        if(entry.QueueStop!=null || entry.NotSubmitted!=null){
            if(science || entry.OriginalSlot!=null || entry.QueueStop!="PlacementUnverified" ||
               entry.NotSubmitted is not {Length:>0} unsent || entry.Verified+unsent.Length>8)return "";
            var next=new List<string>();
            foreach(var row in unsent){
                if(row==null || row.Slot!=entry.Verified+next.Count+1 || !Identifier(row.Name) ||
                    row.Column.HasValue!=row.Row.HasValue || row.Column<0 || row.Row<0)return "";
                string pos=row.Column.HasValue?$"@({row.Column},{row.Row})":"";
                next.Add($"#{row.Slot}={row.Name}{pos}");
            }
            detail+=$" partial stop={entry.QueueStop} notSubmitted={string.Join(",",next)}. Recheck placement. Do not repeat confirmed items.";
        }
        return detail.Length<=560?detail:"";
    }
}
