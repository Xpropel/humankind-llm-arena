using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class SR36CampInfluenceTests
{
    internal static void Register(Action<string,Action> run)
    {
        var view = new EmpireCompleteHumanView { Meta = new() { EmpireIndex=1, Turn=3, SandboxFrame=91, BridgeVersion="0.6.20" } };
        view.Economy.InfluenceStockExact = 80m;
        var ui = new QueuePresentationDto
        {
            InfluenceAllowed=true, InfluenceAffordable=false, InfluenceCostExact=80.0001m, InfluenceCost=80f,
            InitialPopulationAffordable=true, FailureFlags="None", ConstructionQueueFrame=42
        };
        var head = new QueuedConstructionDto
        {
            ConstructionId=900, QueueIndex=0, DefinitionName="Extension_Base_Harbour", Presentation=ui
        };
        var camp = new SettlementCompleteState
        {
            SettlementGuid=5001, Status="Camp", Name="Camp", ConstructionQueue=[head]
        };
        view.Settlements=[camp];
        string Panel() => EnginePanelInspector.InspectPanel(view,"cities","5001:buyout");
        string? Validate()
        {
            var (error,cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("check","city_buyout",
                new() { ["mode"]="influence", ["cityId"]="5001", ["index"]="0" },view);
            if (cmd == null || cmd.Parameters["constructionId"] != "900") throw new InvalidOperationException(error);
            return SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,view);
        }
        static void Need(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }
        run("SR36 camp panel and purchase validation retain the exact Influence quote",() =>
        {
            string panel = Panel();
            Need(panel.Contains("Camp cityId=5001") && panel.Contains("index=0") && panel.Contains("row 900") &&
                panel.Contains("queue frame 42") && panel.Contains("80.0001 (short 0.0001)") &&
                !panel.Contains("MoneyBuyout") && !panel.Contains("PopBuyout"),panel);
            Need(Validate()?.Contains("Requires 80.0001 Influence") == true,"Rounded validation price.");
        });
        run("SR36 camp zero, absent and forbidden Influence quotes are distinct",() =>
        {
            ui.InfluenceAffordable=true;
            ui.InfluenceCostExact=0m;
            Need(Panel().Contains("InfluenceBuyout=`0 (") && Validate()==null,"Explicit zero lost.");
            ui.InfluenceCostExact=null;
            ui.InfluenceCost=null;
            Need(Panel().Contains("price unavailable") && Validate()?.Contains("InfluenceBuyoutUnavailable")==true,
                "Missing price should remain unavailable.");
            ui.InfluenceCostExact=12m;
            ui.InfluenceAllowed=false;
            Need(!Panel().Contains("InfluenceBuyout=") && Validate()?.Contains("CannotBuyoutOutpost")==true,
                "Suppressed price surfaced.");
        });
        run("SR36 camp quotes require a unique head and current seat",() =>
        {
            ui.InfluenceAllowed=true;
            head.QueueIndex=1;
            Need(BuyoutLedger.Influence(head,80m)=="" && !Panel().Contains("InfluenceBuyout="),"Later row surfaced.");
            head.QueueIndex=0;
            camp.ConstructionQueue.Add(new() { QueueIndex=0, ConstructionId=900, Presentation=ui });
            Need(!Panel().Contains("InfluenceBuyout="),"Ambiguous queue head.");
            camp.ConstructionQueue.RemoveAt(1);
            var other = new EmpireCompleteHumanView();
            Need(!BuyoutLedger.Render(other,[camp]).Contains("InfluenceBuyout="),"Foreign quote.");
        });
    }
}
