using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A second counter can follow the three-line route confirmation. Compare the
    // original confirmation verbatim, then bind the independent influence stock.
    // Nothing here attributes either change to the action or changes order scoring.
    private static bool BoundInfluenceNotice(string[] lines,string expected,string issued,J earlier,J later,
        SimulationWitness l,SimulationWitness h)
    {
        if(lines.Length!=4 || lines[2]!=expected || lines.Any(x=>x.IndexOfAny(['\r','\n','\0'])>=0) ||
            expected.Length==0 || !lines[0].StartsWith("SUCCESS: ",StringComparison.Ordinal) ||
            !lines[1].StartsWith($"Own routes F{l.Frame} -> F{h.Frame} | ",StringComparison.Ordinal) ||
            !expected.StartsWith($"Own research F{l.Frame} -> F{h.Frame} | [0] ",StringComparison.Ordinal) ||
            !expected.EndsWith(". Cause unknown.",StringComparison.Ordinal) ||
            issued.Replace("\r\n","\n",StringComparison.Ordinal)!=(lines[0][9..]+"\n"+lines[1]+"\n"+expected) ||
            issued.Contains("**Updated this turn**",StringComparison.OrdinalIgnoreCase) ||
            issued.Split("Own research F",StringSplitOptions.None).Length!=2 ||
            !WitnessPair(l,h,l.Turn,l.Viewer,l.Frame,h.Frame))return false;
        static decimal? Balance(J view,SimulationWitness s){
            var a=view.P("Meta");var b=view.P("Economy");var sim=s.Actual;
            if(a.I("EmpireIndex")!=s.Viewer || a.I("Turn")!=s.Turn || a.I("SandboxFrame")!=s.Frame ||
                b.I("FixedPointScale")!=s.Scale || sim.I("EconomicReadback")!=1 ||
                !UniqueKeys(sim.P("Balances")) || NativeDecimal(sim.At("Balances.Influence"),s.Scale) is not decimal native ||
                b.P("InfluenceStockExact").D()!=native || NativeDecimal(b.P("InfluenceStockRaw"),s.Scale)!=native ||
                b.P("InfluenceStock").ValueKind!=JsonValueKind.Number ||
                !b.P("InfluenceStock").TryGetSingle(out float visible) || !float.IsFinite(visible) || visible!=(float)native)
                return null;
            return native;
        }
        return Balance(earlier,l) is decimal was && Balance(later,h) is decimal now && was!=now &&
            lines[3]=="- **Updated this turn** Influence="+Number(now);
    }

    private static void RouteScienceAlertControls(Action<bool,string> validate)
    {
        int counter=0;
        void Test(bool ok)=>validate(ok,"route research counter "+(++counter));
        const string begin="SUCCESS: The selected routes advanced or ended for 27. No end-turn order was submitted.";
        const string route="Own routes F21 -> F26 | armyId=27 (1,2) -> (1,3), destination (1,4). Route still active, destination not reached.";
        const string science="Own research F21 -> F26 | [0] StudyA 30.1/87 -> 33.1/87 Science (+3). Cause unknown.";
        string issued=begin[9..]+"\n"+route+"\n"+science;
        const string notice="- **Updated this turn** Influence=14.225";
        string[] full=[begin,route,science,notice];
        J View(int f,int stock,int e=1,int t=9,int scale=1000,decimal? amount=null,float? visible=null)=>
            JsonSerializer.SerializeToElement(new{Meta=new{EmpireIndex=e,Turn=t,SandboxFrame=f},Economy=new{
                FixedPointScale=scale,InfluenceStockRaw=stock,InfluenceStockExact=amount??stock/1000m,
                InfluenceStock=visible??stock/1000f}});
        SimulationWitness Raw(int f,int stock,int seat=1,int turn=9,int scale=1000,int lag=1,int read=1,int source=1)=>
            new(turn,seat,f,32,22,scale,JsonSerializer.SerializeToElement(new{Seat=source,Frame=f+lag,
                EconomicReadback=read,Balances=new{Influence=stock}}),"test");
        var va=View(21,11225);var vb=View(26,14225);var la=Raw(21,11225);var lb=Raw(26,14225);
        bool Match(string[]? text=null,string? original=null,J? first=null,J? last=null,SimulationWitness? a=null,SimulationWitness? b=null,string wanted=science)=>
            BoundInfluenceNotice(text??full,wanted,original??issued,first??va,last??vb,a??la,b??lb);
        Test(Match());Test(Match(original:issued.Replace("\n","\r\n")));
        foreach(var s in new[]{"",notice+" ",notice+"0",notice+" Science=3",notice+"\r",notice+"\n",notice+"\0",
            notice+" | Money=0",notice+" Influence=14.225",notice.Replace("14.225","11.225"),
            notice.Replace("14.225","14,225"),notice.Replace("14.225","+14.225"),notice.Replace("Influence","Money"),
            notice.Replace("Influence","influence"),notice.Replace("Updated","Changed"),notice.Replace("14.225","NaN")})
            Test(!Match([begin,route,science,s]));
        foreach(string[] rows in new[]{Array.Empty<string>(),full[..3],full[..2],new[]{begin,route,science,notice,notice},
            new[]{begin,route,notice,science},new[]{begin,route+"X",science,notice},new[]{begin,route,science+" ",notice},
            new[]{begin.Replace("27","37"),route,science,notice}})Test(!Match(rows));
        foreach(string old in new[]{issued+" ",issued+"\r",issued+"\n"+notice,issued.Replace("27","37"),
            issued.Replace("F21","F22"),issued.Replace("3.1","4.1"),issued.Replace("unknown","confirmed"),""})Test(!Match(original:old));
        Test(!Match(wanted:science.Replace("3.1","4.1")));
        foreach(var view in new[]{View(21,11226),View(21,11225,0),View(22,11225),View(21,11225,t:10),
             View(21,11225,scale:10),View(21,11225,amount:11.226m),View(21,11225,visible:11.1f),vb})Test(!Match(first:view));
        foreach(var view in new[]{View(26,14226),View(26,14225,0),View(21,14225),View(26,14225,t:8),
             View(26,14225,scale:100),View(26,14225,amount:14.22m),View(26,14225,visible:14),va})Test(!Match(last:view));
        foreach(var frame in new[]{Raw(21,11224),Raw(21,11225,seat:2),Raw(21,11225,source:2),
            Raw(21,11225,turn:7),Raw(21,11225,lag:0),Raw(21,11225,lag:2),Raw(21,11225,scale:100),Raw(21,11225,read:0),lb})
            Test(!Match(a:frame));
        foreach(var frame in new[]{Raw(26,14226),Raw(26,14225,seat:2),Raw(26,14225,source:2),
            Raw(26,14225,turn:7),Raw(26,14225,lag:0),Raw(26,14225,lag:2),Raw(26,14225,scale:100),Raw(26,14225,read:0),la})
            Test(!Match(b:frame));
        Test(!Match(first:View(21,14225),a:Raw(21,14225)));
        Test(Match(first:View(21,17225),a:Raw(21,17225)));
        Test(Match([begin,route,science,"- **Updated this turn** Influence=0"],last:View(26,0),b:Raw(26,0)));
    }
}
