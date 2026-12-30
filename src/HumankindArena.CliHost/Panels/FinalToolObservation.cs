namespace HumankindArena.CliHost;

// Only player-known fields from a successfully verified tool. No model-authored note,
// private audit identifier, raw engine response, or arbitrary text is interpolated.
public sealed record FinalToolObservation(int Turn,int Seat,int Frame,string Tool,int Verified,
    ulong? EventId=null,int? Choice=null)
{
    public string? NextCulture {get;init;}
    public string? Selection {get;init;}
    public ulong? CityId {get;init;}
    public int? QueueLength {get;init;}
    public int? OriginalSlot {get;init;}
    public int? RequestedSlot {get;init;}
    public bool RemovedFromQueue {get;init;}
    public PriorQueueRow[]? NotSubmitted {get;init;}
    public string? QueueStop {get;init;}
    public PriorQueueRow[]? QueueChanges {get;init;}
    public ulong? ArmyId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PriorWorkers? WorkerTransfer {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpertPriority {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PriorInformationOffer? InformationOffer {get;init;}
    public int? ObservedX {get;init;}
    public int? ObservedY {get;init;}
    public int? TargetX {get;init;}
    public int? TargetY {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PriorExploreChange? Exploration {get;init;}
    private string Detail()
    {
        if(Tool is "research_queue" or "city_queue")return PriorQueueRow.Render(this);
        if(Verified!=1)return "";
        if(Tool=="auto_explore" && Exploration is {} change && change.Matches(this))
            return FormattableString.Invariant($" armyId={ArmyId} AutoExplore={change.Before}->{change.After}");
        if(Tool=="diplomacy")return InformationOffer?.Detail(this)??"";
        if(Tool=="city_workers")return WorkerTransfer?.Detail()??"";
        if(Tool=="city_admin" && CityId is >0 && ExpertPriority is {Length:>0 and <40} order &&
           order.Split(',') is {Length:4} jobs && jobs.Distinct(StringComparer.Ordinal).Count()==4 &&
           jobs.All(j=>j is "Food" or "Industry" or "Money" or "Science"))
            return FormattableString.Invariant($" cityId={CityId} observedExpert={order}");
        if(Tool=="resolve_event" && EventId is >0 && Choice is >=0)
            return $" eventId={EventId} choice={Choice}";
        if(NextCulture is {Length:>16 and <=96} && NextCulture.StartsWith("Civilization_Era",StringComparison.Ordinal) &&
            NextCulture.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c)) &&
            (Tool=="culture_transition" && Selection is "cleared" or "confirmed" ||
                Tool=="advance_era" && Selection is "reserved" or "confirmed"))
            return $" nextCulture={NextCulture} reservation={Selection}";
        if(Tool=="move_army" && ArmyId is >0 && ObservedX>=0 && ObservedY>=0 && TargetX>=0 && TargetY>=0){
            string status=ObservedX==TargetX && ObservedY==TargetY?"arrived":"in-transit";
            return $" armyId={ArmyId} observed=({ObservedX},{ObservedY}) target=({TargetX},{TargetY}) {status}";
        }
        return "";
    }
    internal static string Format(EmpireStrategicNotebookDto notebook)
    {
        var rows=(notebook.FinalBatch??[]).Where(a=>a!=null && a.Seat==notebook.EmpireIndex &&
                a.Turn==notebook.LastUpdatedTurn && a.Turn>0 && a.Frame>=0 && a.Verified>0 &&
                a.Tool is {Length:>0 and <=64} && a.Tool.All(c=>c=='_' || c is >= 'a' and <= 'z' || char.IsAsciiDigit(c)))
            .ToList();
        if(rows.Count==0 || notebook.EmpireIndex<0 || string.IsNullOrWhiteSpace(notebook.GameId) ||
            string.IsNullOrWhiteSpace(notebook.LoadId))return "";
        int queueBudget=1200;
        var details=new List<string>();
        foreach(var r in rows.Take(12)){
            string detail=r.Detail();
            if(r.Tool is "research_queue" or "city_queue"){
                if(detail.Length>queueBudget)detail="";
                else queueBudget-=detail.Length;
            }
            string suffix=r.QueueStop!=null && detail.Length==0?" partial. Recheck the queue before retrying.":"";
            details.Add($"{r.Tool}{detail} verified={r.Verified} F{r.Frame}{suffix}");
        }
        string extra=rows.Count>12?$" (+{rows.Count-12} more tools)":"";
        return $"- [Final batch T{notebook.LastUpdatedTurn} E{notebook.EmpireIndex}] "+string.Join(" | ",details)+extra+
            ". Prior observations only. Check the current state for arrival and completion.";
    }
}

// A prior setting change says nothing about movement or the current setting.
public sealed record PriorExploreChange(int Turn,int Seat,int Frame,ulong Army,bool? Before,bool? After)
{
    internal bool Matches(FinalToolObservation row) =>
        Turn>0 && Seat>=0 && Frame>0 && Army>0 && Before.HasValue && After.HasValue && Before!=After &&
        row.Tool=="auto_explore" && row.Verified==1 && row.Turn==Turn && row.Seat==Seat &&
        row.Frame==Frame && row.ArmyId==Army;
}

// A proposal is a dated observation. Never store a message or arbitrary level label.
public sealed record PriorInformationOffer(int Turn,int Seat,int Frame,int MajorCount,int? Peer,string Active,string Offered)
{
    public string Detail(FinalToolObservation? row)
    {
        if(row==null || row.Tool!="diplomacy" || row.Verified!=1 || row.Turn!=Turn || row.Seat!=Seat || row.Frame!=Frame ||
            Turn<=0 || Frame<0 || Seat<0 || Seat>=MajorCount || Peer is not >=0 || Peer>=MajorCount || Peer==Seat ||
            (Active,Offered) is not (("ShareVision","ScientificAgreement") or ("ShareCapitalPosition","ShareMaps")))return "";
        return FormattableString.Invariant($" proposed Information={Offered} to E{Peer} (then active={Active}, reply pending)");
    }
}
