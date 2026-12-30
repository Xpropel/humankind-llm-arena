using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityPurchasePages20Tests(Action<string,Action> run)
    {
        RunScienceReceipt282Tests(run);
        RunFoodReadings283Tests(run);
        static AvailableConstructionDto Price(string name,decimal cost,bool? affordable) => new()
        {
            Category="Repeatable",IsAvailable=true,DefinitionName=name,LocalizedName=name,IsPositionable=false,
            ProductionCostExact=500m,BuyoutMoneyExact=cost,MoneyInstantExact=0m,
            BuyoutInputs=new(){SettlementStatus="City",Captured=false,DefinitionAllowsBuyout=true,
                BuyoutWithMoney=true,MoneyOnly=false,InfluenceOnly=false},
            UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=cost,MoneyCost=0m},
            CanAffordMoneyBuyout=affordable,FailureFlags="None",FullFailureFlags="None"
        };
        static EmpireCompleteHumanView Build()
        {
            var v=Batch2BaseView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.Turn=72;v.Meta.EmpireIndex=2;v.Meta.SandboxFrame=10449;v.Meta.WorldSeed=null;
            v.Settlements=[new(){SettlementGuid=732,Status="City",Name="Town",
                AvailableConstructions=Enumerable.Range(0,29).Select(i=>Price($"Listed_{i:D3}",i,true)).ToList()},
                new(){SettlementGuid=1350,Status="City",AvailableConstructions=[Price("Repeatable_Food",875,false)]}];
            v.Settlements[0].AvailableConstructions.Add(Price("Repeatable_Food",1313,true));
            v.Settlements[1].AvailableConstructions[0].IsAvailable=false;
            return v;
        }
        static ToolProcessOutcome Panel(EmpireCompleteHumanView v,string sel,string? page=null,int seat=2)
        {
            var args=new Dictionary<string,string>{{"tab","cities"},{"targetId",sel}};
            if(page!=null)args.Add("page",page);
            return new InspectionAndMetaToolHandler().ExecuteAsync(new(72,seat,new(),null!,null!,null!),
                new(){Id="show",Name="view_panel"},TurnToolCatalog.AllSpecs["view_panel"],
                args,v,default).GetAwaiter().GetResult();
        }
        run("Food status retained after expiry needs one matching new running entry and a disjoint old interval",()=>
        {
            static ActiveStatusDto Status(bool prior)=>new(){DefinitionName="Status_City_RepeatableFood",
                CategoryName="StatusCategory_City_RepeatableFood",State=prior?"TimedOut":"Running",
                TurnWhenApplied=prior?48:51,InitialDuration=2,RemainingTurns=prior?0:2};
            var old=Status(true);var now=Status(false);
            static ActiveStatusDto? Read(ActiveStatusDto[]? first,ActiveStatusDto[]? last)=>
                SimulationOrderToolHandler.FoodPurchaseStatus(first,last,51);
            Assert(ReferenceEquals(Read([], [now]),now) && ReferenceEquals(Read([old],[now]),now),
                "Lost new application or verified expired predecessor.");
            Assert(Read(null,[now])==null && Read([old],null)==null && Read([old],[])==null &&
                Read([old,old],[now])==null && Read([old],[now,now])==null,"Incomplete or ambiguous statuses.");
            foreach(var change in new Action<ActiveStatusDto>[]{
                x=>x.DefinitionName="Other",x=>x.CategoryName="Other",x=>x.State="Disabled",x=>x.InitialDuration=3,
                x=>x.RemainingTurns=1,x=>x.TurnWhenApplied=0,x=>x.TurnWhenApplied=49,x=>x.TurnWhenApplied=int.MaxValue})
            {
                var a=Status(true);var b=Status(false);change(a);change(b);
                Assert(Read([a],[now])==null && Read([old],[b])==null,"Mismatched old or new status.");
            }
            old.State="Running";
            Assert(Read([old],[now])==null,"A zero timer alone established expiration.");
        });
        run("T72 all direct prices remain reachable in a 30-row ledger and by exact definition",()=>
        {
            var v=Build();
            const string sel="732:buyout:item:Repeatable_Food";
            foreach(string raw in new[]{"732:buyout","732:buyout:full","732:buyout:compact",sel})
            {
                var r=Panel(v,raw);
                Assert(r.Succeeded && r.Feedback.Contains("Money=1313") && r.Feedback.Contains("Repeatable_Food") &&
                    !r.Feedback.Contains("875") && r.AuditedActions.Count==0,"A listed entry was lost or read from another city. "+raw);
                if(raw==sel)Assert(!r.Feedback.Contains("Listed_"),"Drill-down silently expanded to a catalog.");
                else Assert(r.Feedback.Contains("30 priced available") && r.Feedback.Contains("732:buyout:item:"),
                    "Complete list or drill-down unavailable.");
            }
            Assert(!Panel(v,sel,"2").Succeeded && !Panel(v,sel,null,1).Succeeded,"Wrong page or viewer.");
            foreach(string bad in new[]{"1350:buyout:item:Repeatable_Food","999:buyout:item:Repeatable_Food",
                "732:buyout:item:Repeatable_","732:buyout:item:","732:buyout:bogus","732:buyout:item:Repeatable_Food:extra"})
            {
                var result=Panel(v,bad);
                Assert(!result.Succeeded && result.AuditedActions.Count==0 && !result.Feedback.Contains("Listed_") &&
                    !result.Feedback.Contains("Money="),"Rejected selector silently changed target.");
            }
            var city=v.Settlements[0];city.AvailableConstructions.Add(city.AvailableConstructions.Last());
            Assert(!Panel(v,sel).Succeeded,"Ambiguous definition was resolved automatically.");
        });
        run("Large buyout panels use the same page field without loss or hidden substitution",()=>
        {
            var v=Build();
            var list=v.Settlements[0].AvailableConstructions;
            list.AddRange(Enumerable.Range(29,270).Select(i=>Price($"Listed_{i:D3}",i,false)));
            var first=Panel(v,"732:buyout");
            Assert(first.Succeeded && first.Feedback.Contains("next page=2"),"Missing standard pagination.");
            var all=new System.Text.StringBuilder();
            int page=1;
            for(;page<=20;page++)
            {
                var reply=Panel(v,"732:buyout",page.ToString());
                if(!reply.Succeeded){Assert(reply.ErrorCode=="InvalidPage","Unexpected selection failure.");break;}
                all.Append(reply.Feedback);
            }
            var text=all.ToString();
            Assert(page>2 && page<=20 && text.Split("    - ").Length-1==list.Count &&
                list.All(q=>text.Contains(q.DefinitionName)) && !text.Contains("1350:buyout:"),"Partial or repeated list.");
        });
        run("Unknown direct price or catalog affordability never becomes a free or approved purchase",()=>
        {
            var v=Build();const string sel="732:buyout:item:Repeatable_Food";
            var row=v.Settlements[0].AvailableConstructions.Last();row.CanAffordMoneyBuyout=null;
            row.UiBuyoutPrices!.TotalBuyoutWithMoneyCost=0m;
            Assert(Panel(v,sel).Feedback.Contains("Money=0 [catalog unknown]"),"A missing game flag became positive.");
            row.UiBuyoutPrices.TotalBuyoutWithMoneyCost=null;
            Assert(!Panel(v,sel).Succeeded,"A missing game total was replaced by a component.");
            row.UiBuyoutPrices.TotalBuyoutWithMoneyCost=1313m;row.FullFailureFlags="CanNeverBeBoughtOut";
            Assert(!Panel(v,sel).Succeeded,"Blocked price leaked.");
        });
    }
}
