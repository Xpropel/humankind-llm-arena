using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExplicitTrade17Tests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        static GameActionCommandDto? Send(EmpireCompleteHumanView v,params string[] pairs)
        {
            var args=new Dictionary<string,string>{{"empireId","2"}};
            for(int i=0;i<pairs.Length;i+=2)args[pairs[i]]=pairs[i+1];
            return SimulationOrderToolHandler.TranslateToBridgeCommand("choice","trade_buy",args,v).Cmd;
        }
        static TradePartnerStateDto Offer(EmpireCompleteHumanView v)
        {
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            return r.ExternalTrade=new TradePartnerStateDto{IsLuxuryTradeAllowed=true,TradeFailureFlags="None",Offers=[
                new(){ResourceType="Resource12",ResourceName="Luxury12",LocalizedName="Sage",PurchasedCount=2,
                    AvailableCount=6,AffordableCount=2,IncreaseTradeFailures="None",DecreaseTradeFailures="None"},
                new(){ResourceType="Resource21",ResourceName="Luxury21",LocalizedName="Incense",PurchasedCount=1,
                    AvailableCount=4,AffordableCount=1,IncreaseTradeFailures="None",DecreaseTradeFailures="None"}]};
        }

        Run("17 explicit trade operations require a positive total or one unambiguous bulk selection",()=>
        {
            var v=View();var t=Offer(v);
            GameActionCommandDto? Buy(params string[] args)=>Send(v,["op","buy","resource","Resource12",..args]);
            Assert(Send(v,"resource","Resource12","count","3")==null && Send(v,"category","Luxury")==null &&
                Send(v,"resource","Resource12","buyAllAffordable","true")==null && Buy()==null &&
                Buy("buyAllAffordable","false")==null && Buy("buyAllAffordable","1")==null &&
                Buy("count","3","buyAllAffordable","true")==null && Buy("count","3","cancelAll","true")==null &&
                Buy("count","3","unexpected","ignore")==null,"An incomplete or conflicting order produced a purchase.");
            foreach(string count in new[]{"","0","-1","-5","1.2","3.0","+3","3e0","2147483648","NaN"})
                Assert(Buy("count",count)==null,"An invalid total became a purchase.");
            var typed=Buy("count","3");
            var over=Buy("count","5");
            Assert(typed?.Parameters["count"]=="3" && over?.Parameters["count"]=="5" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(over,v)?.Contains("TradeBudget")==true &&
                Buy("buyAllAffordable","true")?.Parameters["count"]=="4","A total was silently rewritten.");
            t.Offers[0].AffordableCount=int.MaxValue;
            Assert(Buy("buyAllAffordable","true")?.Parameters["count"]=="6","An explicit slider maximum overflowed.");
            var category=Send(v,"op","buy","category","Luxury");
            Assert(category?.Parameters["buyAllCategory"]=="Luxury" && !category.Parameters.ContainsKey("count") &&
                Send(v,"op","buy","category","Luxury","count","1")==null &&
                Send(v,"op","buy","category","Luxury","buyAllAffordable","true")==null,
                "Category and quantity operations overlapped.");
        });

        Run("17 explicit trade cancellation never expands omitted, malformed or ambiguous selections",()=>
        {
            var v=View();var t=Offer(v);
            Assert(Send(v,"op","cancel")==null && Send(v,"op","cancel","cancelAll","false")==null &&
                Send(v,"op","cancel","cancelAll","1")==null && Send(v,"op","cancel","resource","Resource12,")==null &&
                Send(v,"op","cancel","resource","Resource12,,Resource21")==null &&
                Send(v,"op","cancel","resource","Resource12,Luxury12")==null &&
                Send(v,"op","cancel","resource","Resource12","cancelAll","true")==null &&
                Send(v,"op","cancel","cancelAll","true","count","0")==null,"Invalid cancellation expanded.");
            t.Offers[1].LocalizedName="Sage";
            Assert(Send(v,"op","reduce","resource","Sage","count","0")==null &&
                Send(v,"op","cancel","resource","Resource21")==null && Send(v,"op","cancel","cancelAll","true")==null &&
                Send(v,"op","reduce","resource","Resource21","count","0")?.Parameters["resourceType"]=="Resource21",
                "A bulk or ambiguous selection passed, or an exact zero total failed.");
            var validator=new GameActionCommandDto{ActionType="trade_resource",
                Parameters=new(){{"otherEmpireIndex","2"},{"resourceType","Resource12"}}};
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(validator,v)?.Contains("InvalidTradeCount")==true,
                "Preflight invented a missing amount.");
            validator.Parameters["count"]="broken";
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(validator,v)?.Contains("InvalidTradeCount")==true,
                "Preflight corrected a malformed amount.");
        });

        Run("17 trade schema and help require intent and old bridge snapshots remain read only",()=>
        {
            var v=View();Offer(v);
            var spec=TurnToolCatalog.AllSpecs["trade_buy"];
            var schema=JsonSerializer.SerializeToElement(spec.OpenAiDefinition).GetProperty("function").GetProperty("parameters");
            var required=schema.GetProperty("required").EnumerateArray().Select(x=>x.GetString()).ToList();
            string help=EnginePanelInspector.InspectPanel(v,"trade","2");
            Assert(required.Contains("op") && required.Contains("empireId") && help.Contains("buyAllAffordable=true") &&
                !help.Contains("cancelAll=true") && help.Contains("count=0") && help.Contains("TOTAL"),"Trade schema or help permits an implicit choice.");
            v.Meta.BridgeVersion="0.6.16";
            var outcome=new SimulationOrderToolHandler().ExecuteAsync(new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,
                new(),null!,null!,null!),new(){Name="trade_buy",Id="old"},spec,
                new(){{"op","buy"},{"empireId","2"},{"resource","Resource12"},{"count","3"}},v,CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!outcome.Succeeded && outcome.ErrorCode=="TradeReadOnly" && outcome.AuditedActions.Count==0 &&
                EnginePanelInspector.InspectPanel(v,"trade","2").Contains("E2"),
                "An archived frame authorized an order or stopped rendering.");
        });
    }
}
