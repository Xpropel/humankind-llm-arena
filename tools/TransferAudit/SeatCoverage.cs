using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    readonly HashSet<(int Turn,int Seat)> expectedPlayers=[];
    static bool RosterEqual(int[] active,int[] archived)=>active.Length>0 && active.All(e=>e>=0) &&
        active.Distinct().Count()==active.Length && active.Order().SequenceEqual(archived.Order());

    void RegisterControllers(J root,J[] archive,int turn,int frame)
    {
        var raw=root.List("Control").ToArray();
        var controllers=raw.Where(x=>x.B("IsAlive") && x.B("IsLlmControlled")).Select(x=>x.I("EmpireIndex")).ToArray();
        int[] stored=archive.Select(s=>s.I("Seat")).ToArray();
        bool good=RosterEqual(controllers,stored) && raw.All(x=>x.I("EmpireIndex")>=0 &&
            x.P("IsAlive").ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False &&
            x.P("IsLlmControlled").ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) &&
            raw.Select(x=>x.I("EmpireIndex")).Distinct().Count()==raw.Length;
        CheckValue("SeatCoverage",turn,-1,0,frame,"Declared","bound",good?"bound":"different");
        foreach(int seat in controllers)Require(expectedPlayers.Add((turn,seat)),"Duplicate participant in declared turn");
    }

    static bool CorePromptFacts(IEnumerable<Check> data,int turn,int seat,int frame)
    {
        string[] core={"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
            "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"};
        var rows=data.Where(c=>c.Stage=="SeatToPrompt" && c.Turn==turn && c.Seat==seat && c.Frame==frame && c.Round==1).ToLookup(x=>x.Key);
        return core.All(k=>rows[k].Count()==1 && rows[k].Single().Status=="Match");
    }

    void CheckSeatCoverage()
    {
        foreach(var (turn,seat) in expectedPlayers.Order()){
            bool exists=openings.TryGetValue((turn,seat),out int frame);
            var interactive=calls.Where(c=>c.I("Turn")==turn && c.I("EmpireIndex")==seat && c.I("Round")==1 &&
                c.I("SubPhaseIndex")==1 && c.S("PhaseKind")=="Interactive").ToArray();
            void Bind(string key,bool value,string absent="Missing")=>
                CheckValue("SeatCoverage",turn,seat,1,exists?frame:-1,key,"bound",value?"bound":"",value?"Match":
                    live && (interactive.Length==0 || !exists)?"Pending":absent);
            Bind("Opening",exists);
            Bind("Interactive",interactive.Length==1 && Valid(interactive[0]),interactive.Length>1?"Ambiguous":"Missing");
            Bind("Prompt",exists && CorePromptFacts(checks,turn,seat,frame));
            var overview=checks.Where(x=>x.Stage=="OverviewToSeat" && x.Turn==turn && x.Seat==seat && x.Frame==frame).ToArray();
            Bind("Overview",exists && overview.Length==SummaryFields.Length && overview.All(x=>x.Status=="Match"));
            if(referenceToken!=null)Bind("Engine",exists && checks.Any(x=>x.Stage=="EngineFrame" && x.Turn==turn &&
                x.Seat==seat && x.Frame==frame && x.Status=="Match"));
        }
        int orphans=calls.Count(c=>!expectedPlayers.Contains((c.I("Turn"),c.I("EmpireIndex"))));
        CheckValue("SeatCoverage",0,-1,0,-1,"UnregisteredCalls","0",orphans.ToString(),live&&orphans>0?"Pending":null);
    }
}
