using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Companion controls only. They use synthetic rates, costs and names. They do
// not invoke the bridge, compare secrets, submit a command or prove delivery.
public static class R277ScienceGuardTests
{
    private static readonly string[] Keys=["Demo_4_01","Demo_4_02","Demo_4_03","Demo_4_04","Demo_4_11","Demo_5_10"];
    private static EmpireCompleteHumanView View(int seat)=>new(){
        Meta=new(){BridgeVersion="0.6.20",EmpireIndex=seat,EmpireGuid=400UL+(ulong)seat,NumberOfMajorEmpires=4,
            IsAlive=true,GameId="study",LoadId="same",Turn=56,SandboxFrame=178,SeatObservationSequence=88,
            CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(178)},
        Technology=new(){QueueObserved=false,AllTechnologies=Keys.Select(k=>new TechnologyNodeDto{
            DefinitionName=k,LocalizedName="Same",State="Available",PublicEffects=[],PrerequisiteSatisfied=true
        }).ToList()}
    };

    private static TechnologyCompleteState Read(int seat,int[] positions,bool ai=false)
    {
        string source=ai?ResearchVisibility.Ai:ResearchVisibility.Department;
        var q=new TechnologyCompleteState{QueueSource=source,QueueViewerEmpireIndex=seat,ResearchNet=200,
            ResearchNetExact=200m,ResearchStockSource=source+".CurrentResourceStock",CurrentResearchStock=0,
            QueueConstraints=ai?null!:new List<ResearchQueueLink>()};
        foreach(int i in positions){
            int cost=i==5?1800:900;
            q.Queue.Add(new(){QueueIndex=q.Queue.Count,DefinitionName=Keys[i],LocalizedName="Same",
                EraIndex=i==5?5:4,Cost=cost,CostExact=cost,InvestedScience=0,InvestedScienceExact=0,
                ExactTurnsRemaining=ai?null:2});
        }
        return q;
    }

    private static bool Publish(EmpireCompleteHumanView v,TechnologyCompleteState q)=>
        ResearchVisibility.TryPublish(v,q,q.QueueSource==ResearchVisibility.Department?
            Keys.ToDictionary(k=>k,k=>q.Queue.Any(r=>r.DefinitionName==k),StringComparer.Ordinal):null!);
    private static string Render(EmpireCompleteHumanView v)=>EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v);
    private static string At(string output,int n)=>output.Split('\n').Single(line=>
        line.StartsWith($"  - `[{n}]` ",StringComparison.Ordinal));

    public static int Run()
    {
        int n=0;
        void Check(bool pass,string field){
            if(!pass)throw new InvalidOperationException("ScienceGuard277 "+field);
            n++;
        }
        int[] four=[0,1,2,3],five=[0,1,2,3,5],oldOrder=[0,1,2,3,4,5],newOrder=[0,1,2,3,5,4];
        var full=View(2);
        Check(Publish(full,Read(2,five)) && ResearchVisibility.Scoped(full),"department");
        string snapshot=Render(full);
        Check(snapshot.Contains("5 tech(s)") && snapshot.Contains("Science department") &&
            At(snapshot,4).Contains(Keys[5]) && At(snapshot,4).Contains("0/1800") &&
            At(snapshot,4).Contains("Game ETA 2t"),"complete tail");
        Check(!Publish(full,Read(2,four,true)) && Render(full)==snapshot,"no late overwrite");
        var fallback=View(2);
        Check(Publish(fallback,Read(2,four,true)) && ResearchVisibility.Scoped(fallback),"AI only");
        string projection=Render(fallback);
        Check(projection.Contains("4 tech(s)") && projection.Contains("AI snapshot") &&
            projection.Contains("may lag after edits") && !projection.Contains(Keys[5]) &&
            !projection.Contains("Game ETA") && !projection.Contains("Science department"),"AI label");
        Check(QueueIdentity.For(full,null) is {Length:>0} key && QueueIdentity.For(fallback,null) is {Length:>0} other &&
            key!=other,"different lengths bind differently");

        var earlier=View(0);
        var moved=View(0);
        Check(Publish(earlier,Read(0,oldOrder,true)) && Publish(moved,Read(0,newOrder)) &&
            ResearchVisibility.Scoped(moved),"two sources");
        string now=Render(moved);
        Check(At(Render(earlier),4).Contains(Keys[4]) && At(Render(earlier),4).Contains("0/900") &&
            At(now,4).Contains(Keys[5]) && At(now,4).Contains("0/1800") &&
            At(now,5).Contains(Keys[4]) && At(now,5).Contains("0/900"),"same index different identity");
        Check(moved.Technology.AllTechnologies.Single(t=>t.DefinitionName==Keys[5]) is
              {IsInQueue:true,EraIndex:5,CostExact:1800m},"tree follows department");
        Check(QueueIdentity.For(earlier,null)!=QueueIdentity.For(moved,null),"different orders bind differently");
        Check(!Publish(moved,Read(0,oldOrder,true)) && Render(moved)==now,"no mixed revision");
        var alien=View(2);
        Check(!Publish(alien,Read(1,five)) && !Publish(alien,Read(0,oldOrder,true)) &&
            Render(alien).EndsWith("unavailable",StringComparison.Ordinal),"wrong viewer");
        var malformed=Read(2,five);
        malformed.Queue[2].QueueIndex=1;
        Check(!Publish(alien,malformed) && !Publish(alien,Read(2,[0,1,1])) &&
            alien.Technology.AllTechnologies.All(x=>x.IsInQueue==null),"incomplete group");
        var mixed=Read(2,four,true);
        mixed.Queue[0].ExactTurnsRemaining=1;
        Check(!Publish(alien,mixed) && alien.Technology.Queue.Count==0,"AI cannot donate a timer");
        full.Technology.QueueViewerEmpireIndex=1;
        Check(!ResearchVisibility.Scoped(full) && !Render(full).Contains(Keys[5]),"postpublication seat check");
        return n;
    }
}
