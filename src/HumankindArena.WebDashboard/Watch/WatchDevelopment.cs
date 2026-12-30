using System.Text.Json;

namespace HumankindArena.WebDashboard;

internal sealed record WatchPeople(int Id,string Name);
internal sealed record WatchRelation(int A,int B,string State,int? Liege,int? Since);
internal sealed record WatchWork(int Seat,string Kind,int At,string Name,double? Done,double? Cost,double? Turns,bool? Paused,int? UiTurns,bool? Besieged,
    double? ProductionPerTurn,int? RawTimer);
internal sealed record WatchEconomy(int Seat,double? Stability,double? InfluenceNet,double? Pollution,
    int? Technologies,int? Followers,string Faith,double? PollutionNet,double? WarStabilityPenalty);

internal sealed partial class WatchProjection
{
    private readonly List<WatchPeople> peoples=new();
    private readonly List<WatchRelation> relations=new();
    private readonly List<WatchEconomy> accounts=new();
    private readonly List<WatchWork> projects=new();

    private void ReadPeople()
    {
        // These are already recorded contacts of this player. Never look up
        // a minor by index outside the current frame to recover a name.
        foreach(var v in views.Values)
        foreach(var faction in v.Get("Diplomacy").Rows("KnownMinorFactions"))
        {
            if(faction.Int("MinorEmpireIndex") is not int i || i<count || !known.Add(i))continue;
            peoples.Add(new(i,faction.Label("Name")));
        }
        if(!God)return;
        foreach(var b in root.Rows("AllActiveBattles"))
        foreach(string field in new[]{"AttackerEmpireIndex","DefenderEmpireIndex"})
            if(b.Int(field) is int id && id>=count && known.Add(id))peoples.Add(new(id,""));
    }

    private void ReadDevelopment(int i,JsonElement v)
    {
        if(v.Get("Meta").Int("EmpireIndex")!=i)return;
        var e=v.Get("Economy");
        var faith=v.Get("Religion");
        var tech=v.Get("Technology");
        static double? Amount(JsonElement o,string prop) =>
            o.Value(prop) is double n && n>=0?n:null;
        accounts.Add(new(i,Amount(e,"Stability"),e.Value("InfluenceNetExact")??e.Value("InfluenceNet"),Amount(e,"EmpirePollutionStockExact")??Amount(e,"EmpirePollutionStock"),
            WatchJson.NonNegative(tech.Int("CompletedCount")),WatchJson.NonNegative(faith.Int("FollowersCount")),
            faith.Label("StateReligionName"),e.Value("EmpirePollutionNetExact")??e.Value("EmpirePollutionNet"),e.Value("AllOutWarStabilityPenaltyExact")??e.Value("AllOutWarStabilityPenalty")));
        // MaxValue is the native indefinite-turn marker. No arbitrary time horizon.
        static int? Turns(JsonElement row,string key) =>
            row.Value(key) is double n && n>=0 && n<int.MaxValue && n==(int)n?(int)n:null;
        void Add(JsonElement row,string kind,int at,string amount,string cost,string turns,bool? paused=null,
            int? ui=null,bool? siege=null)
        {
            var name=row.Label("LocalizedName",96);
            if(name=="")name=row.Label("DefinitionName",96);
            if(name=="")return;
            var presentation=row.Get("Presentation");
            var progress=Amount(row,amount+"Exact")??Amount(presentation,"ProductionInvestedExact")??Amount(row,amount);
            var needed=Amount(row,cost+"Exact")??Amount(presentation,"ProductionCostExact")??Amount(row,cost);
            if(kind=="city" && row.Text("Category")=="EmpireWideConstructionParticipation"){
                // The city's presentation amount only describes the local row.
                // Resolve totals against this seat's sole active parent.
                var nameOfItem=row.Text("DefinitionName");
                var parents=v.Get("WondersAndProjects").Rows("EmpireWideConstructions").Where(p=>
                    nameOfItem!="" && p.Int("EmpireIndex")==i && p.Flag("VisibleSiteOnly")!=true &&
                    p.Flag("IsAllocated")==true && p.Text("Status") is "InConstruction" or "Freezed" &&
                    p.Text("ParticipationDefinitionName")==nameOfItem).Take(2).ToArray();
                progress=parents.Length==1?Amount(parents[0],"InvestedExact")??Amount(parents[0],"InvestedResource"):null;
                needed=parents.Length==1?Amount(parents[0],"CostExact")??Amount(parents[0],"Cost"):null;
            }
            // A native 0 is an observation, including a zero-cost project.
            var eta=Amount(row,turns);
            if(eta>=int.MaxValue || paused==true || siege==true)eta=null;
            projects.Add(new(i,kind,at,name,progress,needed,eta,paused,ui,siege,
                kind=="project" ? row.Value("ProductionGainPerTurnExact") : null,
                kind=="project" ? row.Int("RawProductionTimer") : null));
        }
        var active=tech.Rows("Queue").Where(t=>t.Int("QueueIndex")==0).Take(2).ToArray();
        if(active.Length==1)
        {
            var ui=v.Get("Meta").Get("EmpireInfo").Get("CurrentTechnologyInfo");
            string name=active[0].Text("DefinitionName");
            bool match=name!="" && ui.Int("IndexInQueue")==0 && name==ui.Text("TechnologyDefinitionName");
            Add(active[0],"research",-1,"InvestedScience","Cost","TurnsRemainingEstimate",
                ui:match?Turns(ui,"NumberOfRemainingResearchTurn"):null);
        }
        foreach(var c in v.Rows("Settlements"))
        {
            int at=Index(c);
            if(!Here(c,at) || !visible.Contains(at) || c.Text("Status")!="City" ||
                !cities.Any(city=>city.At==at && city.Seat==i))continue;
            var head=c.Rows("ConstructionQueue").Where(q=>q.Int("QueueIndex")==0).Take(2).ToArray();
            if(head.Length==1)
            {
                var ui=head[0].Get("Presentation");
                var flags=c.Text("CityFlags").Split(',',StringSplitOptions.TrimEntries);
                var blocked=head[0].Text("FailureFlags").Split(',',StringSplitOptions.TrimEntries);
                bool? paused=blocked.Contains("ConstructionInsideBattle") || blocked.Contains("SettlementBesieged") ||
                    flags.Contains("Captured") && c.Flag("IsAbleToProduce")==false ? true : ui.Flag("Frozen");
                Add(head[0],"city",at,"InvestedProduction","ProductionCost","TurnsRemainingEstimate",paused,
                    Turns(head[0],"CurrentUiRemainingTurns")??Turns(ui,"RemainingProductionTurns"),
                    c.Text("CityFlags")==""?null:flags.Contains("Besieged"));
            }
        }
        foreach(var p in v.Get("WondersAndProjects").Rows("EmpireWideConstructions"))
        {
            if(p.Int("EmpireIndex")!=i || p.Flag("VisibleSiteOnly")==true || p.Flag("IsAllocated")==false ||
                p.Text("Status") is not ("InConstruction" or "Freezed"))continue;
            Add(p,"project",visible.Contains(Index(p))?Index(p):-1,"Invested","Cost","RemainingTurns",
                p.Flag("IsFrozen")??(p.Text("Status")=="Freezed" ? true : null),Turns(p,"NumberOfRemainingProductionTurns"));
        }
        foreach(var rel in v.Get("Diplomacy").Rows("MajorRelations"))
        {
            int other=Owner(rel.Int("OtherEmpireIndex"));
            string state=rel.Label("DiplomaticState");
            if(other<0 || other>=count || other==i || state is "" or "Unknown" or "None" or "War" ||
                rel.Flag("IsAtWar")==true || state=="Peace" && rel.Flag("IsAtWar")!=false ||
                relations.Any(r=>r.A==other && r.B==i))continue;
            int? liege=state is "VassalToLiege" or "LiegeToVassal"?Liege(v.Get("Diplomacy"),i,other):null;
            int? since=WatchJson.NonNegative(rel.Int("TurnWhenStateBegun"));
            relations.Add(new(i,other,state,liege,since<=turn?since:null));
        }
    }
}
