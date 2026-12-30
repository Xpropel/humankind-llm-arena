using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Overview.CityCount is the length of the engine Cities roster. The
    // presentation separately states controlled cities and captured cities.
    // Retain both original readings, even if only the second is sent to players.
    static string CityRoster(J view)
    {
        if(view.P("Settlements").ValueKind!=JsonValueKind.Array)return "";
        var all=view.List("Settlements").ToArray();
        if(all.Any(x=>x.P("SettlementGuid").D() is not >0 || x.S("Status")=="") ||
           all.Select(x=>x.P("SettlementGuid").Value()).Distinct().Count()!=all.Length)return "";
        return all.Count(x=>x.S("Status")=="City").ToString();
    }
    void CompareCityScope(J source,J view,int t,int seat,int frame)
    {
        var counts=view.At("Economy.CityCounts");
        var expected=source.List("Empires").Single(x=>x.I("EmpireIndex")==seat).P("CityCount");
        var controlled=counts.P("CityCount");var captured=counts.P("CapturedCityCount");
        bool bound=counts.I("ViewerEmpireIndex")==seat && counts.I("Turn")==t && counts.I("SandboxFrame")==frame &&
            source.I("Frame")==frame && source.I("Turn")==t;
        var a=expected.D();var b=controlled.D();var c=captured.D();
        var valid=a>=0 && b>=0 && c>=0 && a%1==0 && b%1==0 && c%1==0;
        string identity=!bound?"Unbound":!valid?"Incomplete":a==b && c==0?"EqualReadings":
            a==b+c?"IncludesCaptured":"UnexplainedDifference";
        CheckValue("CityScope",t,seat,1,frame,"OverviewVsControlled",expected.Value(),controlled.Value(),identity);
        if(bound && valid)
            CheckValue("CityBreakdown",t,seat,1,frame,"RosterVsControlledAndCaptured",CityRoster(view),
                Number(b!.Value+c!.Value));
        else CheckValue("CityBreakdown",t,seat,1,frame,"RosterVsControlledAndCaptured","known","",identity);
    }
    void CityDisplay(J view,string[] lines,int t,int seat,int frame)
    {
        var block=lines.Where(l=>l.StartsWith("- **Cities & City Cap Parameters**",StringComparison.Ordinal)).ToArray();
        var eco=view.P("Economy");var counts=eco.P("CityCounts");
        string line=block.Length==1?block[0]:"";
        void Field(string label,J source,string pattern){
            string text=Match(line,pattern);
            CheckValue("CitiesToPrompt",t,seat,1,frame,label,source.Value(),text,block.Length>1?"Ambiguous":null);
        }
        Field("TowardCap",eco.P("CityCountingTowardCap"),@"CityCountingTowardCap = (\d+) /");
        Field("Cap",eco.P("CityCap"),@"CityCountingTowardCap = \d+ / (\d+)");
        Field("Controlled",counts.P("CityCount"),@"UI controlled cities=(\d+)");
        Field("Settlements",counts.P("SettlementCount"),@"settlements=(\d+)");
        Field("Building",counts.P("CityInConstructionCount"),@"in construction=(\d+)");
        Field("Occupied",counts.P("OccupiedCityCount"),@"occupied home=(\d+)");
        Field("Captured",counts.P("CapturedCityCount"),@"captured foreign=(\d+)");
    }
}
