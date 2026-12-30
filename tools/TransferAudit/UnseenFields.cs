using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Separate, local census of 21 historically unobserved fields. A real empty
    // array, a zero, an absent parent and null remain distinct. These counts do
    // not modify either fixed ledger or the opening-only historical totals.
    static readonly (string Name,string Parents,string Fields)[] Targets=[
        ("NextFactionChoiceDto","EraAndCulture.NextFactionChoice","FirstObservedPendingTurn"),
        ("QueuePresentationDto","Settlements.ConstructionQueue.Presentation","InfluenceCost InfluenceCostExact"),
        ("TechnologyNodeDto","Technology.AllTechnologies","AnonymousResearchContributors"),
        ("NarrativeEffectDto","Technology.AllTechnologies.PublicEffects EventsAndNotifications.PendingNarrativeEvents.Choices.Effects","AmountRpnDefinition"),
        ("BattleViewerTurnDto","Military.ActiveBattles.ViewerTurn","ConfirmationElapsedSeconds"),
        ("SquadronCompleteState","Military.OwnSquadrons Military.VisibleForeignSquadrons","OwnTurnsToDepleteStealth"),
        ("ActiveRansackDto","Military.ActiveRansacks Military.CompletedRansacks","AffectedTradeRoutes"),
        ("PopulationRewardPreviewDto","Military.ActiveRansacks.PopulationRewardEstimated Military.CompletedRansacks.PopulationRewardEstimated","DestinationSettlementGuid"),
        ("AffectedTradeRouteDto","Military.ActiveRansacks.AffectedTradeRoutes Military.CompletedRansacks.AffectedTradeRoutes",
            "DestinationEmpireIndex ResourceOwnerEmpireIndex"),
        ("ActiveTradeTheftDto","Military.ActiveTradeThefts","AllocationVerified Column IsStealing Row SetupRemainingTurns StealerEmpireIndex TileIndex"),
        ("GrievanceDto","Diplomacy.Grievances","OriginalVictimEmpireIndex"),
        ("MinorCompetitorTreatyDto","Diplomacy.KnownMinorFactions.KnownCompetitorTreaties","KnownMajorEmpireIndices Treaty")];
    readonly HashSet<(string Lane,string Hash)> fieldViews=[];
    sealed class Population
    {
        public int NoParent {get;set;}
        public int Missing {get;set;}
        public int Nulls {get;set;}
        public int ZeroFalseOrEmpty {get;set;}
        public int NonDefault {get;set;}
        public object? FirstPopulated {get;set;}
        public object? FirstNonDefault {get;set;}
    }
    readonly Dictionary<string,Dictionary<string,Population>> fieldCounts=[];
    static IEnumerable<J> Descend(J value,string path)
    {
        IEnumerable<J> current=[value];
        foreach(string segment in path.Split('.')){
            current=current.Select(x=>x.P(segment)).SelectMany(x=>x.ValueKind==JsonValueKind.Array?
                x.EnumerateArray().ToArray():x.ValueKind==JsonValueKind.Object?[x]:Array.Empty<J>()).ToArray();
        }
        return current;
    }
    static bool HasData(J value)=>value.ValueKind switch {
        JsonValueKind.Array=>value.GetArrayLength()>0,JsonValueKind.True=>true,
        JsonValueKind.Object=>value.EnumerateObject().Any(),JsonValueKind.Number=>value.D()!=0,
        JsonValueKind.String=>!string.IsNullOrWhiteSpace(value.GetString()),_=>false};
    void RecordFields(J v,string hash,bool opening,int turn,int seat,int frame)
    {
        string lane=preparation?"Preparation":opening?"TurnOpening":"ActionView";
        if(!fieldViews.Add((lane,hash)))return;
        if(!fieldCounts.TryGetValue(lane,out var counts))fieldCounts[lane]=counts=[];
        var where=new{Turn=turn,Seat=seat,Frame=frame,ViewSha256=hash};
        foreach(var (name,parents,keys) in Targets){
            var parentsHere=parents.Split(' ').SelectMany(p=>Descend(v,p)).ToArray();
            foreach(string key in keys.Split(' ')){
                ContextRows(lane,name,key,parentsHere,turn);
                string label=name+"."+key;
                if(!counts.TryGetValue(label,out var c))counts[label]=c=new();
                if(parentsHere.Length==0){c.NoParent++;continue;}
                var values=parentsHere.Select(x=>x.P(key)).ToArray();
                if(values.All(x=>x.ValueKind==JsonValueKind.Undefined)){c.Missing++;continue;}
                if(!values.Any(x=>x.Known())){c.Nulls++;continue;}
                c.FirstPopulated??=where;
                if(values.Any(HasData)){c.NonDefault++;c.FirstNonDefault??=where;}
                else c.ZeroFalseOrEmpty++;
            }
        }
        Require(counts.Count==21,"Wrong historical field set");
    }
    object FieldReport()=>new{
        Dataset="SR34 previously unseen fields",HistoricalOpeningCountsChanged=false,
        Unit="Distinct validated player view SHA256 per lane",Lanes=fieldCounts.Select(x=>new{
            Lane=x.Key,ViewDigests=fieldViews.Count(i=>i.Lane==x.Key),Fields=x.Value,
            Populated=x.Value.Count(q=>q.Value.FirstPopulated!=null),
            NonDefault=x.Value.Count(q=>q.Value.FirstNonDefault!=null)})};
}