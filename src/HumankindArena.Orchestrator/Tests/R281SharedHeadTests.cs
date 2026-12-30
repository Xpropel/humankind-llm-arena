using System;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Synthetic R277 in-memory view and the actual L2.4 renderer. Run(false) checks
// the old host with the test file only. No reads, engine, menu request or orders.
public static class R281SharedHeadTests
{
    private const string Ui=", UI step ";
    private const string OldTimer=" (native project timer)";
    private static MethodInfo Fixture(string name)=>
        typeof(R277SharedTailTests).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)
        ?? throw new MissingMethodException(name);
    private static EmpireWideConstructionDto Parent(EmpireCompleteHumanView v)=>v.WondersAndProjects.EmpireWideConstructions[0];
    private static QueuedConstructionDto Row(EmpireCompleteHumanView v,int i=0)=>v.Settlements[i].ConstructionQueue[0];
    private static string Opening(EmpireCompleteHumanView v,int i=0)=>
        (string)Fixture("Opening").Invoke(null,[v,v.Settlements[i]])!;
    private static EmpireCompleteHumanView Sample(bool solo=false)
    {
        var v=(EmpireCompleteHumanView)Fixture("Sample").Invoke(null,null)!;
        var p=Parent(v);var m=v.Meta;
        m.Turn=solo?65:64;m.SandboxFrame=solo?80:18;
        p.IsArtificialWonder=true;p.PresentationFailureFlags="None";
        decimal cost=solo?2835m:2800m,done=solo?1122.88m:2467.16m,gain=solo?1122.88m:832.36m;
        p.CostExact=cost;p.Cost=(float)cost;
        p.InvestedExact=done;p.Invested=p.InvestedResource=(float)done;
        p.ProductionGainPerTurnExact=gain;p.ProductionGainPerTurn=(float)gain;
        p.RawProductionTimer=p.NumberOfRemainingProductionTurns=p.RemainingTurns=solo?2:1;
        v.Settlements[0].ConstructionQueue.RemoveAt(0);
        if(solo)
        {
            m.EmpireIndex=p.EmpireIndex=2;m.EmpireGuid=222;
            v.Settlements.RemoveAt(1);v.Map.ExploredTerritories.RemoveAt(1);
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            v.Settlements[0].SettlementGuid=1363;v.Map.ExploredTerritories[0].SettlementGuid=1363;
            p.ParticipatingSettlementGuids=[1363UL];
        }
        foreach(var c in v.Settlements)
        {
            decimal city=solo?561.44m:c.SettlementGuid==746?541.32m:291.04m;
            decimal step=c.SettlementGuid==746?332.84m:city;
            c.Yields.Industry=(float)city;c.LiveMeasures=new(){ExactYields=new(){Industry=city}};
            c.ObservedConstructionQueueLength=1;c.CurrentProductionInvested=done;
            var q=c.ConstructionQueue[0];q.QueueIndex=0;q.TurnsRemainingEstimate=null;
            q.InvestedProductionExact=done;q.InvestedProduction=(float)done;
            q.ProductionCostExact=cost;q.ProductionCost=(float)cost;
            q.Presentation.RemainingProductionTurns=null;q.Presentation.ConstructionQueueFrame=solo?61:2;
            q.Presentation.ProductionGainExact=step;q.Presentation.ProductionGain=(float)step;
        }
        return v;
    }

    public static int Run(bool patched=true)
    {
        int n=0;
        void Check(bool ok,string why)
        {
            if(!ok)throw new InvalidOperationException("SharedHead281/"+why);
            n++;
        }
        void Positive(bool solo,int i,string rate,string cityTag,string projectTag)
        {
            var v=Sample(solo);var town=v.Settlements[i];var head=Row(v,i);
            var t=ConstructionQueueTiming.For(head,town,v);
            string cityOld=" [**ACTIVE SHARED — funding +"+rate+" Ind/t**]";
            string text=Opening(v,i);
            string first=text.Split('\n').Single(s=>s.StartsWith("  - `[0]` ",StringComparison.Ordinal)).TrimEnd('\r');
            string amounts=solo?"1122.88/2835":"2467.16/2800";
            string clock=solo?"2":"1";
            Check(t.ActiveCities==(solo?1:2) && t.ProjectTimer && t.ProjectRate && t.PooledTag()==OldTimer &&
                t.Duration==clock && t.Rate==Parent(v).ProductionGainPerTurnExact && t.UiTurns==null,"timer");
            Check(first.Contains(patched?cityTag:cityOld) && first.Contains(Ui)==patched &&
                first.Contains("funding ")!=patched && first.Contains(OldTimer)!=patched,"two tags");
            Check(first.Contains("| `"+amounts+"` Ind | **`"+clock+"`t**"+(patched?projectTag:OldTimer)+
                " (Cumul ~`"+clock+"`t)") &&
                first.EndsWith(" [Empire-wide progress. Count once per project. City UI invested/cost 0/? Ind.]",
                    StringComparison.Ordinal),"order and scope");
            string before=cityOld+OldTimer,after=cityTag+projectTag;
            Check(before.Length==67 && after.Length==(solo?67:65) &&
                Encoding.UTF8.GetByteCount(after)<=Encoding.UTF8.GetByteCount(before),"budget");
            Check(!first.Contains("Buyout=`") && !BuyoutLedger.HasMoneyPrice(head,v) &&
                !first.Contains("4934.32") && !first.Contains("623.88"),"no invented payment or sum");
            var receipt=EditableQueueToolHandler.FormatLiveCityQueueTimeline(town,v);
            Check(receipt.Contains(cityOld) && receipt.Contains(OldTimer) &&
                receipt.Contains("shared project total "+amounts+" Ind") && receipt.Contains("local participation UI 0/? Ind") &&
                !receipt.Contains(Ui),"receipt unchanged");
            Check(Opening(v,i)==text && head.Presentation.ConstructionFrame==null &&
                head.Presentation.ConstructionQueueFrame==(solo?61:2) && head.Presentation.ProductionInvestedExact==0 &&
                town.CurrentProductionInvested==Parent(v).InvestedExact,"repeat and no mutation");
        }
        Positive(false,0,"541.32"," [F18 city 541.32/t, UI step 332.84 q stamp 2]"," (project 832.36/t)");
        Positive(false,1,"291.04"," [F18 city 291.04/t, UI step 291.04 q stamp 2]"," (project 832.36/t)");
        Positive(true,0,"561.44"," [F80 city 561.44/t, UI step 561.44 q stamp 61]"," (project 1122.88/t)");

        void Reject(string name,Action<EmpireCompleteHumanView> change)
        {
            var v=Sample();change(v);
            string s=Opening(v);
            Check(!s.Contains(Ui) && !s.Contains(" (project 832.36/t)"),name);
        }
        Reject("duplicate parent",v=>v.WondersAndProjects.EmpireWideConstructions.Add(Parent(v)));
        Reject("missing participant",v=>Parent(v).ParticipatingSettlementGuids.RemoveAt(1));
        Reject("hidden",v=>Parent(v).VisibleSiteOnly=true);
        Reject("another seat",v=>Parent(v).EmpireIndex=1);
        Reject("unallocated",v=>Parent(v).IsAllocated=false);
        Reject("unobserved",v=>Parent(v).ParticipantsObserved=null);
        Reject("not wonder",v=>Parent(v).IsArtificialWonder=false);
        Reject("frozen",v=>Parent(v).IsFrozen=true);
        Reject("unconfirmed timer",v=>Parent(v).RawProductionTimer=int.MaxValue);
        Reject("clock contradiction",v=>Parent(v).NumberOfRemainingProductionTurns=2);
        Reject("unavailable rate",v=>Parent(v).ProductionGainPerTurnExact=null);
        Reject("rate conflict",v=>Parent(v).ProductionGainPerTurn=800f);
        Reject("parent conflict",v=>Parent(v).InvestedResource=0f);
        Reject("future stamp",v=>Row(v).Presentation.ConstructionQueueFrame=19);
        Reject("absent stamp",v=>Row(v).Presentation.ConstructionQueueFrame=null);
        Reject("invalid peer stamp",v=>Row(v,1).Presentation.ConstructionQueueFrame=int.MaxValue);
        Reject("missing empire identity",v=>v.Meta.EmpireGuid=0);
        Reject("incomplete view",v=>v.UnavailableSections.Add("fixture"));
        Reject("no load",v=>v.Meta.LoadId="");
        Reject("older protocol",v=>v.Meta.BridgeVersion="0.6.19");
        Reject("wrong fixed point",v=>v.Economy.FixedPointScale=1);
        Reject("missing capture",v=>v.Meta.CapturedAtUtc=default);
        Reject("no observation",v=>v.Meta.SeatObservationSequence=0);
        Reject("head status",v=>Row(v).FailureFlags="ConstructionInsideBattle");
        Reject("suppressed peer",v=>v.Settlements[1].IsAbleToProduce=false);
        Reject("disputed peer",v=>v.Settlements[1].CurrentProductionInvested=0m);
        Reject("queue incomplete",v=>v.Settlements[1].ObservedConstructionQueueLength=2);
        Reject("frozen peer",v=>Row(v,1).Presentation.Frozen=true);
        Reject("step null",v=>Row(v).Presentation.ProductionGainExact=null);
        Reject("step mirror",v=>Row(v).Presentation.ProductionGain=541.32f);
        Reject("unknown cost scope",v=>Row(v).Presentation.ProductionCostExact=2800m);
        Reject("city UI nonzero",v=>Row(v).Presentation.ProductionInvestedExact=1m);
        Reject("nonzero reserve",v=>v.Settlements[0].CurrentProductionStock=1);
        Reject("city mirror",v=>v.Settlements[0].Yields.Industry=332.84f);
        Reject("rate basis",v=>v.Settlements[0].LiveMeasures.ProductionNetAfterAffinityBonusesExact=1m);
        Reject("fractional step",v=>{
            Row(v).Presentation.ProductionGainExact=332.8401m;Row(v).Presentation.ProductionGain=332.8401f;});
        Reject("no divergent basis",v=>{
            Row(v).Presentation.ProductionGainExact=541.32m;Row(v).Presentation.ProductionGain=541.32f;});
        Reject("no additional space",v=>v.Meta.SandboxFrame=123456);
        var valid=Sample();Row(valid).Presentation.ConstructionQueueFrame=0;
        Check(Opening(valid).Contains("UI step 332.84 q stamp 0]")==patched,"real zero queue stamp");
        return n;
    }
}
