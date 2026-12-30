using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunModeReadingTests(Action<string,Action> run)
    {
        EmpireCompleteHumanView Sample(bool science,bool on,int frame,decimal industry,decimal research,decimal money){
            var v=FieldView(3);var m=v.Meta;m.Turn=3;m.SandboxFrame=frame;m.BridgeVersion=ArenaRelease.Current;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);m.SeatObservationSequence=frame;
            v.Settlements=[new(){Status="City",SettlementGuid=757,TileIndex=14,Column=2,Row=1,MainTerritoryIndex=5,
                IndustryModeActive=!science && on,ScienceModeActive=science && on,
                LiveMeasures=new(){ProductionNetAfterAffinityBonusesExact=industry,ScienceNetAfterAffinityBonusesExact=3,
                    ExactYields=new(){Industry=science && on?0:industry,ProductionNetBeforeAffinityBonus=9,ScienceNetBeforeAffinityBonus=3}}}];
            v.EraAndCulture.AffinityOrientation=science?"Scientist":"Builder";
            v.EraAndCulture.AffinityTargets=new(){Turn=m.Turn,SandboxFrame=frame,ViewerEmpireIndex=3,
                Ability=science?AffinityChoices.Scientist:AffinityChoices.Builder,
                Targets=[new(){TargetId=757,ToggledOn=on,FailureFlags="None",CooldownTurns=0,MinActiveLockTurns=0,CityOrderValid=true}]};
            v.Economy.ResearchNetExact=research;v.Economy.MoneyNetExact=money;return v;
        }
        run("SR37 queue menu remains scoped to the pre-toggle production state",()=>{
            var v=Sample(true,true,395,40,91,0);v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            v.Meta.GameId="g";v.Meta.LoadId="l";var city=v.Settlements[0];
            city.IsAbleToProduce=false;city.AvailableConstructions=[];city.ConstructionQueue=[new()];city.ObservedConstructionQueueLength=1;
            string Hint()=>DynamicActionSchemaPersonalizer.QueueModeHint(v);
            Assert(Hint().Contains("At F395") && Hint().Contains("refreshed queue menu"),"disabled "+Hint());
            city.IsAbleToProduce=true;Assert(Hint()=="","currently able");city.IsAbleToProduce=false;
            city.MoneyModeActive=true;Assert(Hint()=="","conflicting flags");city.MoneyModeActive=false;
            city.ObservedConstructionQueueLength=null;Assert(Hint()=="","unknown");city.ObservedConstructionQueueLength=1;
            v.Meta.SandboxFrame++;Assert(Hint()=="","stale");v.Meta.SandboxFrame--;
            v.EraAndCulture.AffinityTargets.Targets[0].ToggledOn=false;Assert(Hint()=="","opposite toggle");
        });
        run("SR37 production flag is separate from the amount credited to construction",()=>{
            var v=Sample(true,true,395,40,91,0);var w=Sample(true,false,398,40,40,11);
            foreach(var x in new[]{v,w}){
                x.Meta.IsAlive=true;x.Meta.WorldSeed=null;x.Meta.GameId="g";x.Meta.LoadId="l";
                var c=x.Settlements[0];c.IsAbleToProduce=!c.ScienceModeActive;
                c.ObservedConstructionQueueLength=1;c.ConstructionQueue=[new()];
            }
            string ReadStatus()=>SimulationOrderToolHandler.ProductionState(v,w,v.Settlements[0],w.Settlements[0],true,true,false);
            Assert(ReadStatus().Contains("City production for 757: disabled at F395 -> enabled at F398."),ReadStatus());
            w.Settlements[0].IsAbleToProduce=false;Assert(ReadStatus()=="","not enabled");w.Settlements[0].IsAbleToProduce=true;
            v.Settlements[0].ObservedConstructionQueueLength=2;Assert(ReadStatus()=="","queue incomplete");v.Settlements[0].ObservedConstructionQueueLength=1;
            w.Settlements[0].MoneyModeActive=true;Assert(ReadStatus()=="","ambiguous mode");w.Settlements[0].MoneyModeActive=false;
            v.Meta.WorldSeed=8;Assert(ReadStatus()=="","unscoped");
        });
        run("SR37 live mode queue uses actual production income while science diversion is active",()=>{
            var v=Sample(true,false,111,33,36,11);var w=Sample(true,true,114,33,80,0);
            Assert(Read(v,w,true).Contains("city queue Industry -33 | empire Research +44, Money -11 per turn."),
                "Unchanged production modifier was used as a queue amount");
            foreach(var value in new decimal?[]{null,33,1,-2,int.MaxValue}){
                w.Settlements[0].LiveMeasures.ExactYields.Industry=value;
                Assert(Read(v,w,true)=="","Missing or inconsistent queue input "+value);
            }
            w.Settlements[0].LiveMeasures.ExactYields.Industry=0;
            v.Settlements[0].LiveMeasures.ExactYields.Industry=32;
            Assert(Read(v,w,true)=="","Construction input conflicts with modifier while mode is off");
        });
        string Describe(EmpireCompleteHumanView v)=>AffinityChoicePanel.Describe(v,v.EraAndCulture.AffinityTargets.Targets[0]);
        string Read(EmpireCompleteHumanView v,EmpireCompleteHumanView w,bool science=false,bool was=false,bool now=true)=>
            SimulationOrderToolHandler.ObservedModeRates(v,w,v.Settlements[0],w.Settlements[0],science,was,now);

        run("SR37 live mode ticket rejects contradictory actor or state for active city",()=>{
            var v=Sample(true,false,111,33,36,11);var w=Sample(true,true,114,33,80,0);
            var cmd=new GameActionCommandDto{ActionId="sci",ActionType="use_affinity_ability",
                Parameters=new(){{"ability",AffinityChoices.Scientist},{"settlementGuid","757"}}};
            GameActionResultDto Ticket()=>new(){ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType="OrderToggleScienceModeAt",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Good(GameActionResultDto t)=>SimulationOrderToolHandler.BoundCityToggle(cmd,t,v,w,v.Settlements[0],w.Settlements[0],true,false,true);
            Assert(Good(Ticket()),"selected and confirmed");
            foreach(Action<GameActionResultDto> update in new Action<GameActionResultDto>[]{
                x=>x.ActionId="",x=>x.ActionType="other",x=>x.IsTimeout=true,x=>x.OrderResponse="Invalid",
                x=>x.PostOrderResponse="Invalid",x=>x.PostOrderResponseValue=0,x=>x.FailureCode="Error",
                x=>x.EngineFailureFlags=["Unknown"],x=>x.OrderType="OrderToggleIndustryModeAt"}){
                var t=Ticket();update(t);Assert(!Good(t),"wrong ticket");
            }
            w.Settlements[0].ScienceModeActive=false;
            Assert(!Good(Ticket()),"wrong state");
        });
        run("SR37-18 mode card labels single-frame modifiers and reports only realized interval rates",()=>
        {
            var v=Sample(false,false,341,9,3,2.5m);var w=Sample(false,true,344,15,0,-.5m);
            string offer=Describe(v),result=Describe(w);
            Assert(offer.Contains("IndustryMode OFF at F341. Switch outcome unpreviewed") &&
                !offer.Contains("before->after") && !result.Contains("before->after") && offer.Contains("current modifiers only") && offer.Contains("city Ind (base=9, with affinity=9)/Sci (base=3, with affinity=3)") &&
                !offer.Contains("with affinity=15") && !offer.Contains("Observed rates") &&
                result.Contains("IndustryMode ON at F344") && result.Contains("Ind (base=9, with affinity=15)") &&
                result.Contains("empire net Research=0/Money=-0.5"),"Confused same-frame modifiers with an action preview");
            Assert(Read(v,w).Contains("Observed rates F341 -> F344 | city queue Industry +6 | empire Research -3, Money -3 per turn."),
                "Wrong sign, city budget or net resource basis");
            var x=Sample(true,true,600,0,8.625m,0);var y=Sample(true,false,607,9,0,0);
            Assert(Describe(x).Contains("ScienceMode ON") && Describe(y).Contains("ScienceMode OFF") &&
                Read(x,y,true,true,false).Contains("Industry +9 | empire Research -8.625, Money 0 per turn.") &&
                Read(x,y,true,true,true)=="" && Read(x,y,false,true,false)=="","Wrong direction, ability, sign or exact zero");
            w.EraAndCulture.AffinityTargets.Targets[0].ToggledOn=null;
            Assert(Describe(w).Contains("IndustryMode unknown") && Read(v,w)=="","Unknown state promoted to active");
            w.EraAndCulture.CurrentEraIndex=1;
            var order=new GameActionCommandDto{ActionType="use_affinity_ability",
                Parameters=new(){{"ability",AffinityChoices.Builder},{"settlementGuid","757"}}};
            Assert(AffinityChoicePanel.Render(w,1).Contains("ready 0/1") &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",w).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,w)?.Contains("mode unknown")==true,
                "Blindly toggled a switch without its current state");
            w.EraAndCulture.AffinityTargets.Targets[0].FailureFlags="ActionNotReady";
            Assert(Describe(w).Contains("ActionNotReady") && Describe(w).Contains("IndustryMode unknown") &&
                ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",w).Item2.Contains("ActionNotReady"),
                "Missing toggle state hid the native failure reason");
            w.EraAndCulture.AffinityTargets.ViewerEmpireIndex=1;
            Assert(Describe(w)=="current target unavailable","Wrong-seat mode rows disclosed");
        });
        run("SR37-18 suppression of stale, conflicting or incomplete mode rate evidence",()=>
        {
            var v=Sample(false,false,341,9,3,3);
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                a=>a.Meta.EmpireIndex=0,a=>a.Meta.GameId="other",a=>a.Meta.LoadId="other",a=>a.Meta.Turn++,
                a=>a.Meta.BridgeVersion="unknown",a=>a.Meta.SandboxFrame=341,a=>a.Meta.SandboxFrame=330,
                a=>a.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc,a=>a.Meta.SeatObservationSequence=341,
                a=>a.Meta.SeatObservationSequence=null,a=>a.EraAndCulture.AffinityTargets.SandboxFrame--,
                a=>a.EraAndCulture.AffinityTargets.ViewerEmpireIndex++,a=>a.EraAndCulture.AffinityTargets.Targets[0].TargetId++,
                a=>a.Settlements.Add(a.Settlements[0]),a=>a.Settlements[0].TileIndex++,a=>a.Settlements[0].Column++,
                a=>a.Settlements[0].IndustryModeActive=false,a=>a.Settlements[0].ScienceModeActive=true,
                a=>a.Settlements[0].LiveMeasures.ProductionNetAfterAffinityBonusesExact=null,
                a=>a.Economy.ResearchNetExact=null,a=>a.Economy.MoneyNetExact=decimal.MinValue,
                a=>a.Economy.MoneyNetExact=null,a=>a.Economy.ResearchNetExact=int.MaxValue}){
                var w=Sample(false,true,344,15,0,0);change(w);
                Assert(Read(v,w)=="","An ambiguous or stale record generated rates");
            }
        });
    }
}
