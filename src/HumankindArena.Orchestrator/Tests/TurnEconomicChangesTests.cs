using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTurnEconomicTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Read(int observation,decimal food,int frame=10)
        {
            var v=new EmpireCompleteHumanView {
                Meta=new(){BridgeVersion="0.6.20",GameId="economic",LoadId="single",EmpireIndex=2,Turn=15,
                    SandboxFrame=frame,SeatObservationSequence=observation,
                    CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(observation),
                    IsAlive=true, WorldWidth=12,WorldHeight=12,WorldWrap=true},
                Economy=new(){MoneyNetExact=food,ResearchNetExact=food*2},
                Settlements=[new(){SettlementGuid=736,Name="River",TileIndex=44,Status="City",Column=8,Row=3,
                    LiveMeasures=new(){ExactYields=new(){Population=9,Industry=2,StabilityTarget=90},Growth=new(){Net=food}}},
                    new(){SettlementGuid=1014,Name="Hills",TileIndex=51,Column=3,Row=4,Status="City",
                    LiveMeasures=new(){ExactYields=new(){Population=5,Industry=1,StabilityTarget=68},Growth=new(){Net=-food}}}],
                UnavailableSections=[]
            };
            return v;
        }
        static List<string> Result(TurnEconomicChanges x,EmpireCompleteHumanView v,bool quiet=false)
        {
            var lines=new List<string>();if(!quiet)lines.Add("other");
            x.Observe(v,2,15,lines);
            return lines;
        }
        run("City and treasury comparisons advance without generating an unrelated alert",()=>{
            var x=new TurnEconomicChanges();
            x.Seed(Read(45,15.38m),2,15);
            var quiet=Read(46,6.82m);
            Assert(Result(x,quiet,true).Count==0,"quiet");
            quiet.Settlements[0].LiveMeasures.Growth.Net=300;
            quiet.Economy.MoneyNetExact=300;
            var b=Read(47,8.755m);b.Settlements[0].LiveMeasures.ExactYields.Population=8;
            var rows=Result(x,b);
            Assert(rows.Count==3 && rows[1].EndsWith("River: Pop `9->8`, FoodNet `+6.82->+8.755/t`; Hills: FoodNet `-6.82->-8.755/t`") &&
                rows[2].EndsWith("MoneyNet `+6.82->+8.755/t`, SciNet `+13.64->+17.51/t`"),"previous snapshot only");
            Assert(Result(x,b).Count==1,"no repeated delta");
        });
        var invalid=new (string Name,Action<EmpireCompleteHumanView> Break)[]{
            ("wrong viewer",v=>v.Meta.EmpireIndex=1),("negative viewer",v=>v.Meta.EmpireIndex=-1),
            ("different game",v=>v.Meta.GameId="other"),("different load",v=>v.Meta.LoadId="other"),
            ("empty game",v=>v.Meta.GameId=""),("empty load",v=>v.Meta.LoadId=""),
            ("next turn",v=>v.Meta.Turn++),("dead",v=>v.Meta.IsAlive=false),("unsupported scope",v=>v.Meta.WorldSeed=2),
            ("shape",v=>v.Meta.WorldHeight++),("wrap",v=>v.Meta.WorldWrap=false),("width",v=>v.Meta.WorldWidth=0),
            ("missing capture",v=>v.Meta.CapturedAtUtc=default),("missing observation",v=>v.Meta.SeatObservationSequence=null),
            ("zero observation",v=>v.Meta.SeatObservationSequence=0),("duplicate city",v=>v.Settlements.Add(v.Settlements[0])),
            ("invalid id",v=>v.Settlements[0].SettlementGuid=0),("no city section",v=>v.Settlements=null!),
            ("location invalid",v=>v.Settlements[0].TileIndex=144),("missing row",v=>v.Settlements.Add(null!)),
            ("bridge change",v=>v.Meta.BridgeVersion="other"),("partial snapshot",v=>v.UnavailableSections.Add("Settlements"))
        };
        foreach(var t in invalid)run("No city delta across "+t.Name,()=>{
            var x=new TurnEconomicChanges();x.Seed(Read(10,1),2,15);
            var b=Read(11,2);t.Break(b);
            Assert(Result(x,b).Count==1,"invalid frame");
            Assert(Result(x,Read(12,3)).Count==1,"break continuity");
            Assert(Result(x,Read(13,4)).Count==3,"recover");
        });
        foreach(var source in new[]{Read(9,120),Read(10,122),Read(11,123,9)})run("Ignore older city data "+source.Meta.SeatObservationSequence,()=>{
            var x=new TurnEconomicChanges();x.Seed(Read(10,2),2,15);
            Assert(Result(x,source).Count==1,"out of order");
            var rows=Result(x,Read(12,3));
            Assert(rows.Count==3 && rows[1].Contains("+2.0->+3.0/t") && rows[2].Contains("+2.0->+3.0/t"),"advance only");
        });
        foreach(int i in Enumerable.Range(0,4))run("Compare same city only "+i,()=>{
            var x=new TurnEconomicChanges();x.Seed(Read(10,1),2,15);
            var b=Read(11,2);
            var city=b.Settlements[0];
            if(i==0)city.TileIndex++;
            else if(i==1)city.SettlementGuid=77;
            else if(i==2)city.Name="Delta";
            else city.Status="Camp";
            var rows=Result(x,b);
            Assert(rows.Count==3 && rows[1].Contains("Hills:") && !rows[1].Contains("River:") && !rows[1].Contains("Delta:"),"identity");
        });
        run("Preserve unknown economic rates without zero substitution",()=>{
            var x=new TurnEconomicChanges();x.Seed(Read(10,1),2,15);
            var b=Read(11,2);b.Economy=null!;b.Settlements[0].LiveMeasures.Growth.Net=null;
            var rows=Result(x,b);
            Assert(rows.Count==2 && !rows[1].Contains("River:"),"missing");
            rows=Result(x,Read(12,3));
            Assert(rows.Count==2 && rows[1].Contains("Hills:") && !rows[1].Contains("River:"),"not zero");
        });
    }
}
