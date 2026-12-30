using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityReceiptTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView City(int frame)
        {
            var v=Batch2BaseView(2);
            v.Meta.Turn=300;
            v.Meta.SandboxFrame=frame;
            v.Meta.BridgeVersion="0.6.17";
            v.Meta.GameId="city-test";
            v.Meta.LoadId="trial";
            v.Economy.MoneyStock=100;
            v.Economy.InfluenceStock=50;
            var s=v.Settlements[0];
            s.Status="City";s.SettlementGuid=19172;s.Population=8;
            s.ProcessionAction=new(){IsAvailable=true,MoneyCost=90,PopulationCost=2,InfluenceCost=30,
                StatusDefinitionName="Festival",EffectDurationTurns=7};
            s.ConstructionQueue=[
                new(){QueueIndex=0,ConstructionId=618,DefinitionName="A",TargetTileIndex=5,BuyoutMoneyCost=4},
                new(){QueueIndex=1,ConstructionId=621,DefinitionName="B",TargetTileIndex=6,BuyoutMoneyCost=8,
                    Presentation=new(){InitialPopulationAffordable=true,FailureFlags="None",InfluenceAllowed=true,InfluenceAffordable=true,InfluenceCost=40,RemainingProductionTurns=3}}];
            return v;
        }
        static GameActionCommandDto Parade()=>new(){ActionType="settlement_procession",Parameters=new(){{"settlementGuid","19172"}}};
        static OrderOutcomeKind Status(EmpireCompleteHumanView a,EmpireCompleteHumanView z, GameActionCommandDto? cmd=null)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd??Parade(),
                cmd==null?new(){Succeeded=true,OrderResponse="Valid"}:
                    NativeBuyoutTicket17(a,cmd,621,"B",6,"OrderBuyoutConstructionAt"),a,z).Outcome;
        Run("T300 unlocked city action must respect every currency, population, and cooldown at the selected city",()=>
        {
            var v=City(20);var city=v.Settlements[0];
            var quote=CityActionQuote.Read(v,city,"procession");
            Assert(quote?.Costs=="90 Money + 30 Influence + 2 Population" && quote.Failure=="","Combined costs lost.");
            string Error()=>SimulationOrderToolHandler.ValidateAgainstLiveState(Parade(),v)??"";
            v.Economy.MoneyStock=-16488.629f;
            Assert(!CityActionQuote.Ready(v,city,"procession") && Error().Contains("InsufficientMoney") &&
                EnginePanelInspector.InspectPanel(v,"cities","19172").Contains("InsufficientMoney"),"Debt presented as affordable.");
            v.Economy.MoneyStock=90;v.Economy.InfluenceStock=29.5f;
            Assert(Error().Contains("InsufficientInfluence"),"Secondary stock ignored.");
            v.Economy.InfluenceStock=30;city.Population=1;
            Assert(Error().Contains("InsufficientPopulation"),"Population ignored.");
            city.Population=8;city.ProcessionAction.RemainingCooldown=3;
            Assert(Error().Contains("ActionNotReady"),"Cooldown ignored.");
            city.ProcessionAction.RemainingCooldown=0;
            Assert(Error()=="" && CityActionQuote.Ready(v,city,"procession"),"Exact available price declined.");
            city.ProcessionAction.IsAvailable=false;city.ProcessionAction.FailureFlags="ActionLocked";
            Assert(Error().Contains("unlock requirement unknown") && !Error().Contains("Civics_Religion"),"Unknown unlock invented.");
            city.ProcessionAction.UnlockSource="Civic|AltCivic|AlternativeRites";
            Assert(Error().Contains("AlternativeRites"),"Current unlock ignored.");
        });
        Run("T300 city status receipt rejects unrelated expenses, other cities, stale statuses, expired effects and cross-load snapshots",()=>
        {
            var a=City(10);var z=City(11);
            z.Economy.MoneyStock-=90;
            var effect=new ActiveStatusDto{DefinitionName="Festival",RemainingTurns=7,InitialDuration=7,TurnWhenApplied=300};
            z.Settlements.Add(new(){SettlementGuid=77777,ActiveStatuses=[effect]});
            var list=z.Settlements[0].ActiveStatuses;
            list.Add(new(){DefinitionName="Different",RemainingTurns=7,TurnWhenApplied=300});
            bool Applied()=>Status(a,z)==OrderOutcomeKind.Applied;
            Assert(Status(a,z)==OrderOutcomeKind.PendingOrUnverified,"Stock change treated as success.");
            list.Add(effect);Assert(Applied(),"Missing applied status.");
            effect.State="Expired";Assert(!Applied(),"Expired.");
            effect.State="Running";effect.TurnWhenApplied=299;Assert(!Applied(),"Old application.");
            effect.TurnWhenApplied=300;a.Settlements[0].ActiveStatuses.Add(effect);
            Assert(!Applied(),"Same active effect credited twice.");
            a.Settlements[0].ActiveStatuses[0]=new(){DefinitionName="Festival",RemainingTurns=5,TurnWhenApplied=299};
            Assert(Applied(),"Renewal lost.");
            z.Meta.SandboxFrame=10;Assert(!Applied(),"Same stamp accepted.");
            z.Meta.SandboxFrame=11;z.Meta.LoadId="other";Assert(!Applied(),"Another branch counted.");
        });
        Run("Queued purchases bind the viewer's exact row, require removal of that row, and honor a UI-only Influence price",()=>
        {
            static EmpireCompleteHumanView Current(int frame)
            {
                var view=City(frame);
                var rows=view.Settlements[0].ConstructionQueue;
                rows.Reverse();rows[0].QueueIndex=0;rows[1].QueueIndex=1;
                return view;
            }
            var a=Current(5);var z=Current(6);
            var (_,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("i","city_buyout",
                new(){{"mode","influence"},{"cityId","19172"},{"index","0"}},a);
            Assert(cmd!=null && cmd.Parameters["constructionId"]=="621" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,a)==null,"No exact purchase command.");
            z.Economy.InfluenceStock=10;z.Economy.MoneyStock=0;
            Assert(Status(a,z,cmd)!=OrderOutcomeKind.Applied,"Unrelated money loss.");
            var q=z.Settlements[0].ConstructionQueue;
            q.RemoveAt(1);
            Assert(Status(a,z,cmd)!=OrderOutcomeKind.Applied,"Adjacent entry accepted.");
            z=Current(6);z.Settlements[0].ConstructionQueue.RemoveAt(0);z.Settlements[0].ConstructionQueue[0].QueueIndex=0;z.Economy.InfluenceStock=10;
            Assert(Status(a,z,cmd)==OrderOutcomeKind.Applied,"Exact row removal lost.");
            var r=a.Settlements[0].ConstructionQueue[0];
            r.Presentation.InfluenceAffordable=false;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,a)?.Contains("InsufficientInfluence")==true,"Not affordable.");
            r.Presentation=null;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,a)?.Contains("InfluenceBuyoutUnavailable")==true,"Missing quote accepted.");
            r.ConstructionId=700;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,a)?.Contains("BuyoutRowChanged")==true,"Changed ID ignored.");
        });
        Run("Following up on a war settlement can reach every contacted player, without re-sending a duplicate",()=>
        {
            var a=new PlayerTelegramHistory(3,20);
            var b=new PlayerTelegramHistory(0,20);
            var message=new DiplomaticTelegramDto {Turn=356,SenderEmpireIndex=3,RecipientEmpireIndex=0,Subject="Talk",Message="Peace"};
            a.Deliver(message);b.Deliver(message);
            Assert(a.SentThisTurn(356,0," Talk ","Peace ") && !a.SentThisTurn(357,0,"Talk","Peace") &&
                !a.SentThisTurn(356,0,"Talk","Revised") && !a.SentThisTurn(356,1,"Talk","Peace") &&
                !b.SentThisTurn(356,3,"Talk","Peace"),"Private or unrelated message consumed a follow-up.");
            Assert(TurnToolCatalog.AllSpecs["send_message"].Cardinality==ToolCardinalityKind.RepeatableEditable,
                "A counterproposal would be suppressed.");
        });
        Run("Complex turns use player rounds for actions and negotiations while keeping private note limits",()=>
        {
            foreach(var name in new[]{"battle_command","view_panel","city_queue","city_workers","city_buyout","attack","map_hex","grievance","send_message"})
                Assert(!TurnToolCatalog.AllSpecs[name].QuotaReached(100),name+" still uses a constant game action limit.");
            foreach(var name in new[]{"send_feedback","save_notes","read_manual"})
                Assert(TurnToolCatalog.AllSpecs[name].QuotaReached(100),name+" lost message bounds.");
        });
    }
}
