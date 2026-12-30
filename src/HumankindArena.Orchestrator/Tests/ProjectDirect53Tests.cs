using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunProjectDirect53Tests(Action<string,Action> run)
    {
        const string item="Participation",parent="Parent";
        const string native="OrderBuyoutAvailableConstructionWithPopulation";
        static EmpireCompleteHumanView Frame(bool initial)
        {
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.Turn=56;v.Meta.SandboxFrame=initial?123:125;v.Meta.WorldSeed=null;
            v.Settlements=[new(){Status="City",SettlementGuid=1350,Population=initial?25:13,
                ConstructionQueue=[new(){DefinitionName="Other",ConstructionId=795,QueueIndex=0,TargetTileIndex=-1}],
                ObservedConstructionQueueLength=1}];
            if(initial)
            {
                v.Settlements[0].AvailableConstructions=[new(){DefinitionName=item,Category="EmpireWideConstructionParticipation",
                    IsSharedParticipation=true,IsPositionable=false,IsAvailable=true,FullFailureFlags="None",FailureFlags="None",
                    CanAffordPopulationBuyout=true,PopulationInstantExact=0,BuyoutPopulationExact=12,
                    BuyoutInputs=new(){DefinitionAllowsPopulation=true,DefinitionAllowsBuyout=false,BuyoutWithPopulation=true},
                    UiBuyoutPrices=new(){PopulationInstantCost=0,TotalBuyoutWithPopulationCost=12}}];
                v.WondersAndProjects.EmpireWideConstructions=[new(){DefinitionName=parent,ParticipationDefinitionName=item,
                    EmpireIndex=2,VisibleSiteOnly=false,IsAllocated=true,Status="InConstruction",TileIndex=142,
                    ParticipantsObserved=true,ParticipatingSettlementGuids=[732],ProjectReference="private-project"}];
            }
            else v.WondersAndProjects.EmpireWideConstructions=[];
            return v;
        }
        static GameActionCommandDto Select(EmpireCompleteHumanView v)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("direct","city_buyout",
                new(){{"cityId","1350"},{"available","true"},{"mode","pop"},{"item",item}},v).Cmd!;
        static GameActionResultDto Ticket(EmpireCompleteHumanView v,GameActionCommandDto cmd)=>new(){
            ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse="Valid",PostOrderResponse="Valid",
            Succeeded=true,OrderType=native,ObservedBuyout=new(){ActionId=cmd.ActionId,ViewerEmpireIndex=2,
                Turn=56,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,OrderType=native,
                SettlementGuid=1350,ConstructionId=801,DefinitionName=item,PopulationInvested=12,
                Project=new(){DefinitionName=parent,Status="Finished",FailureFlags="None",BuyOutType="Population",
                    PopulationBoughtOutPaidExact=12m}}};

        run("Project53: direct population participation binds a transient head, its payment and the initial non-funder",()=>
        {
            var v=Frame(true);var z=Frame(false);var cmd=Select(v);var result=Ticket(v,cmd);
            var request=new GameActionBatchRequest{ExpectedTurn=56,Commands=[cmd]};
            var reply=new GameActionBatchResponse{EmpireIndex=2,Turn=56,TotalCommands=1,Results=[result]};
            (OrderOutcomeKind Outcome,string Feedback) Check()=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,result,v,z);
            bool Done()=>Check().Outcome==OrderOutcomeKind.Applied;
            Assert(cmd.ActionType=="buyout_available_construction" && cmd.Parameters.Count==3 &&
                !cmd.Parameters.ContainsKey("constructionId") && !cmd.Parameters.ContainsKey("tileIndex") &&
                PlayerViewBoundary.Matches(2,request,reply) && Done() && !Check().Feedback.Contains("801") &&
                Check().Feedback.Contains("12 Population"),"A completed direct project was lost or exposed its internal head.");
            result.ObservedBuyout!.Project!.PopulationBoughtOutPaidExact=11;Assert(!Done(),"Wrong event price.");
            result.ObservedBuyout=Ticket(v,cmd).ObservedBuyout;
            result.ObservedBuyout!.ConstructionId=795;Assert(!Done(),"An old queue member was used.");
            result.ObservedBuyout=Ticket(v,cmd).ObservedBuyout;
            cmd.Parameters["tileIndex"]="142";Assert(!Done(),"Direct purchase accepted a forged site.");cmd.Parameters.Remove("tileIndex");
            cmd.Parameters["constructibleName"]="Wrong";Assert(!Done(),"Different command child.");cmd.Parameters["constructibleName"]=item;
            var p=v.WondersAndProjects.EmpireWideConstructions[0];
            p.ParticipatingSettlementGuids.Add(1350);Assert(!Done(),"Already funding city.");p.ParticipatingSettlementGuids.Remove(1350);
            p.ParticipantsObserved=false;Assert(!Done(),"Missing initial membership.");p.ParticipantsObserved=true;
            p.EmpireIndex=1;Assert(!Done(),"Foreign project.");p.EmpireIndex=2;
            z.WondersAndProjects.EmpireWideConstructions.Add(p);Assert(!Done(),"Parent still active.");
            z.WondersAndProjects.EmpireWideConstructions.Clear();
            var row=v.Settlements[0].AvailableConstructions[0];row.IsPositionable=true;Assert(!Done(),"Positionable item.");row.IsPositionable=false;
            v.Settlements[0].AvailableConstructions.Add(row);Assert(!Done(),"Ambiguous selection.");
            v.Settlements[0].AvailableConstructions.Clear();Assert(!Done(),"Missing selected catalog row.");
            v=Frame(true);result.ObservedBuyout=null;Assert(!Done(),"Quantity and balance movements were treated as completion.");
        });

        run("Project53: input catalog and funding are independent of the released project and later prices",()=>
        {
            var v=Frame(true);var z=Frame(false);var cmd=Select(v);
            JsonElement Log(EmpireCompleteHumanView frame)=>JsonSerializer.SerializeToElement(CityOrderObservation.Select(frame,cmd,v));
            var input=Log(v);var catalog=input.GetProperty("Catalog");var project=input.GetProperty("Project");
            Assert(catalog.GetProperty("Population").GetDecimal()==12 && catalog.GetProperty("PopulationInstantCost").GetDecimal()==0 &&
                catalog.GetProperty("CanAffordPopulationBuyout").GetBoolean() &&
                catalog.GetProperty("BuyoutInputs").GetProperty("DefinitionAllowsPopulation").GetBoolean() &&
                project.GetProperty("DefinitionName").GetString()==parent && project.GetProperty("EmpireIndex").GetInt32()==2 &&
                !project.GetProperty("SelectedCityFunding").GetBoolean() && !input.ToString().Contains("732") &&
                !input.ToString().Contains("private-project"),"Missing direct context or another contributor's identifier.");
            var later=Log(z);
            Assert(later.GetProperty("Project").ValueKind==JsonValueKind.Null &&
                later.GetProperty("Catalog").ValueKind==JsonValueKind.Null,"The released project used the old observation.");
            z=Frame(true);z.Meta.SandboxFrame=124;z.Settlements[0].AvailableConstructions[0].UiBuyoutPrices.TotalBuyoutWithPopulationCost=7;
            Assert(Log(z).GetProperty("Catalog").GetProperty("Population").GetDecimal()==7,"A later price was spliced into the purchase.");
            z.Meta.EmpireIndex=1;
            Assert(Log(z).GetProperty("Project").ValueKind==JsonValueKind.Null,"Foreign project was attached to this command.");
        });
    }
}
