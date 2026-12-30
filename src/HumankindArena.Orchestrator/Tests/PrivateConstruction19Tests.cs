using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPrivateConstruction19Tests(Action<string,Action> Run)
    {
        const string native="9007199254740993";
        const string tool="city_buyout";
        static Dictionary<string,string> Pick()=>new(){{"cityId","791"},{"index","0"},{"mode","money"}};
        static EmpireCompleteHumanView View(int tick=60)
        {
            var v=ExplicitQueueView(tick);
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=50;v.Meta.EmpireIndex=0;
            var city=v.Settlements[0];city.Status="City";city.ObservedConstructionQueueLength=1;
            city.ConstructionQueue=[new(){QueueIndex=0,DefinitionName="Workshop",TargetTileIndex=-1,
                ConstructionId=9007199254740993UL,FailureFlags="None",BuyoutMoneyExact=9.125m,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=false,InitialPopulationAffordable=true,FailureFlags="None"}}];
            v.Economy.MoneyStockExact=25.75m;
            return v;
        }
        static bool Clean(string text)=>!text.Contains(native) &&
            !text.Contains("constructionId",StringComparison.OrdinalIgnoreCase) && !text.Contains("expectedQueue");

        Run("Queue37. Native allocation counters cannot be supplied or probed through a player tool",()=>
        {
            var spec=TurnToolCatalog.AllSpecs[tool];
            Assert(!spec.ParameterNames.Contains("constructionId") && Clean(JsonSerializer.Serialize(spec.OpenAiDefinition)),
                "The queue counter was advertised in the player schema.");
            var v=View();
            var (_,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("purchase",tool,Pick(),v);
            Assert(cmd?.Parameters["constructionId"]==native,"Internal native binding lost accuracy.");
            foreach(var version in new[]{"0.6.17","0.6.19","0.6.20"})
            {
                v.Meta.BridgeVersion=version;
                string? rejection=null;
                foreach(var guess in new[]{native,"9007199254740992","0","18446744073709551615","wrong"})
                {
                    var args=Pick();args["constructionId"]=guess;
                    var (error,purchase)=SimulationOrderToolHandler.TranslateToBridgeCommand("guess",tool,args,v);
                    rejection??=error;
                    Assert(purchase==null && error!=null && error==rejection && Clean(error),
                        "Error or validity depended on an internal counter guess.");
                }
            }
        });

        Run("Queue37. Only city, position, definition and native quote reach public purchase readings",()=>
        {
            var v=View();var z=View(61);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("purchase",tool,Pick(),v).Cmd!;
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderBuyoutConstructionAt",Succeeded=false,OrderResponse="Invalid",PostOrderResponse="Invalid"};
            string denied=SimulationOrderToolHandler.PurchaseReadback(cmd,ticket,v,z,false);
            string applied=SimulationOrderToolHandler.ObservedCityState(cmd,v,z);
            string preflight=SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)??"";
            Assert(denied.Contains("cityId=791 [0] Workshop") && denied.Contains("Price=9.125") &&
                applied.Contains("Head [0] Workshop") && applied.Contains("MoneyPrice=9.125") &&
                preflight.Contains("cityId=791 [0] Workshop") &&
                new[]{applied,denied,preflight,EnginePanelInspector.InspectPanel(v,"cities","791:queue"),
                    EditableQueueToolHandler.FormatLiveCityQueueTimeline(v.Settlements[0],v),
                    LiveMapDatabase.ExecuteMapCity(v,"791",null)}.All(Clean),
                "A number leaked or the selected price and identity were suppressed.");
            z.Settlements[0].ConstructionQueue[0].ConstructionId++;
            Assert(!SimulationOrderToolHandler.PurchaseReadback(cmd,ticket,v,z,false).Contains("Price=9.125"),
                "A replacement head supplied an old quote.");
        });

        Run("Queue37. A controlled save can assert a prior native key but cannot use it as a selector",()=>
        {
            var v=View();
            var op=new PreparationOrder{Seat=0,Tool=tool,Args=Pick()};
            op.Args.Add("constructionId",native);
            var input=op.PlayerArguments(v,"operator");
            Assert(op.IsValid(4,50) && !input.ContainsKey("constructionId") && op.Args["constructionId"]==native &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("operator",tool,input,v).Cmd?.Parameters["constructionId"]==native,
                "A legacy controlled branch lost its additional assertion.");
            v.Settlements[0].ConstructionQueue[0].ConstructionId++;
            bool stopped=false;
            try {op.PlayerArguments(v,"operator");} catch(InvalidDataException e){stopped=Clean(e.Message);}
            Assert(stopped,"A changed native row passed the operator's explicit assertion.");
            op.Args.Remove("index");
            Assert(!op.IsValid(4,50),"A private key alone became an order.");
            op.Args["item"]="Workshop";op.Args["available"]="true";
            Assert(!op.IsValid(4,50),"A direct purchase accepted a queue key.");
        });
    }
}
