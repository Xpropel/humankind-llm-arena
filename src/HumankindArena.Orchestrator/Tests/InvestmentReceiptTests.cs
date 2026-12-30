using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunInvestmentReceiptTests(Action<string,Action> run)
    {
        const string action="patronize_minor";
        static EmpireCompleteHumanView Board(bool next,bool stop,bool money)
        {
            var v=new EmpireCompleteHumanView();var meta=v.Meta;
            meta.GameId="fixture";meta.LoadId="copy";meta.BridgeVersion="0.6.20";meta.IsAlive=true;
            meta.Turn=65;meta.EmpireIndex=0;meta.EmpireGuid=987;meta.WorldWidth=8;meta.WorldHeight=5;
            meta.NumberOfMajorEmpires=4;meta.SandboxFrame=next?25:22;
            meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(meta.SandboxFrame);
            meta.SeatObservationSequence=next?26:25;
            int level=next?(stop?0:2):(stop?2:1);
            int? started=level==0?null:next?65:62;
            int gain=level==0?0:level==2?6:3;
            MinorFactionRelationDto row=new(){MinorEmpireIndex=4,PatronageLevelApplied=1,
                MoneyInvestmentLevel=money?level:0,MoneyInvestmentTurnBegin=money?started:null,
                InfluenceInvestmentLevel=money?0:level,InfluenceInvestmentTurnBegin=money?null:started,
                MyPatronageNetExact=gain,MyPatronageNet=gain,
                LowMoneyPatronageCost=10,MediumMoneyPatronageCost=20,
                LowInfluencePatronageCost=10,MediumInfluencePatronageCost=20};
            foreach(var currency in new[]{"Money","Influence"}){
                row.InvestmentTiers.Add(new(){Currency=currency,Tier="Low",Cost=10,CostExact=10m});
                row.InvestmentTiers.Add(new(){Currency=currency,Tier="Medium",Cost=20,CostExact=20m});
            }
            v.Diplomacy.KnownMinorFactions.Add(row);
            var e=v.Economy;e.FixedPointScale=1000;
            e.InfluenceStock=488;e.InfluenceStockRaw=488000;e.InfluenceStockExact=488m;
            e.MoneyStock=114.738f;e.MoneyStockRaw=114738;e.MoneyStockExact=114.738m;
            e.MoneyNetExact=-16.75m-(money?level*10:0);
            e.MoneyNet=(float)e.MoneyNetExact.Value;
            e.InfluenceNetExact=26-(money?0:level*10);
            e.InfluenceNet=(float)e.InfluenceNetExact.Value;
            return v;
        }
        static GameActionCommandDto Cmd(bool stop,bool money)=>new(){ActionId="invest",ActionType=action,
            Parameters=new(){{"minorEmpireIndex","4"},{"currency",money?"Money":"Influence"},{"investment",stop?"None":"Medium"}}};
        static GameActionResultDto Ticket()=>new(){ActionId="invest",ActionType=action,OrderType="OrderPatronizeMinorEmpire",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        foreach(bool money in new[]{true,false})foreach(bool stop in new[]{true,false})
        {
            string currency=money?"Money":"Influence", timing=stop?"stopped":"active from T65";
            string cost=stop?"20 -> 0":"10 -> 20";
            string rate=money?(stop?"-36.75 -> -16.75":"-26.75 -> -36.75"):(stop?"6 -> 26":"16 -> 6");
            string funds=money?"114.738 -> 114.738":"488 -> 488";
            run("Investment 198 "+currency+" "+timing,()=>{
                var reply=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,Cmd(stop,money),Ticket(),Board(false,stop,money),Board(true,stop,money));
                Assert(reply.Outcome==OrderOutcomeKind.Applied &&
                    reply.Feedback.EndsWith($" {currency} investment {timing}. Cost per turn {cost}. Observed empire net {rate} per turn, stock {funds}. Applied patronage tier 1 -> 1.",StringComparison.Ordinal),
                    "The investment, ongoing cost, current funds and applied tier are distinct.");
            });
        }
        void Changed(string name,Action<EmpireCompleteHumanView,MinorFactionRelationDto,GameActionResultDto,GameActionCommandDto> change,bool effects=false)
        {
            run("Investment 198 "+name,()=>{
                var a=Board(false,true,false);var b=Board(true,true,false);
                var ticket=Ticket();var cmd=Cmd(true,false);
                change(b,b.Diplomacy.KnownMinorFactions.Single(),ticket,cmd);
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert((result.Outcome==OrderOutcomeKind.Applied)==effects && !result.Feedback.Contains("Cost per turn") &&
                    !result.Feedback.Contains("Observed empire net"),"Mixed or unverified context "+name);
            });
        }
        Changed("contradictory tier",(_,r,_,_)=>r.InfluenceInvestmentTurnBegin=63);
        Changed("other stream changed",(_,r,_,_)=>{r.MoneyInvestmentLevel=1;r.MoneyInvestmentTurnBegin=65;});
        Changed("invalid tier",(_,r,_,_)=>r.MoneyInvestmentLevel=4);
        Changed("same observation",(b,_,_,_)=>b.Meta.SeatObservationSequence=25);
        Changed("same capture",(b,_,_,_)=>b.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(22));
        Changed("foreign load",(b,_,_,_)=>b.Meta.LoadId="other");
        Changed("duplicate faction",(b,r,_,_)=>b.Diplomacy.KnownMinorFactions.Add(r));
        Changed("missing exact patronage",(_,r,_,_)=>r.MyPatronageNetExact=null);
        Changed("wrong patronage",(_,r,_,_)=>r.MyPatronageNetExact=2);
        Changed("inactive viewer",(b,_,_,_)=>b.Meta.IsAlive=false);
        Changed("wrong faction",(_,r,_,_)=>r.MinorEmpireIndex=1);
        Changed("unbound result",(_,_,t,_)=>t.ActionId="different");
        Changed("missing native code",(_,_,t,_)=>t.PostOrderResponseValue=null);
        Changed("mixed command",(_,_,_,cmd)=>cmd.Parameters["other"]="1");
        Changed("missing raw funds",(b,_,_,_)=>b.Economy.InfluenceStockRaw=null,true);
        Changed("wrong raw funds",(b,_,_,_)=>b.Economy.InfluenceStockRaw=77,true);
        Changed("wrong flow",(b,_,_,_)=>b.Economy.InfluenceNetExact=99,true);
        Changed("unknown tier",(_,r,_,_)=>r.PatronageLevelApplied=null,true);
        Changed("duplicate quote",(_,r,_,_)=>r.InvestmentTiers.Add(r.InvestmentTiers.Last()),true);
        Changed("conflicting quote",(_,r,_,_)=>r.MediumInfluencePatronageCost=9,true);
        Changed("ambiguous scale",(b,_,_,_)=>b.Economy.FixedPointScale=10,true);
    }
}
