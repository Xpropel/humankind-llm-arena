using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMeetingTermsChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView View(bool full){
            var v=FieldView(3);var m=v.Meta;
            m.EmpireIndex=3;m.GameId="g";m.LoadId="load";m.Turn=5;m.SandboxFrame=full?912:909;
            m.IsAlive=true;m.NumberOfMajorEmpires=4;m.BridgeVersion=ArenaRelease.Current;
            m.SeatObservationSequence=full?22:21;m.KnownFameStandings=[new(){EmpireIndex=2},new(){EmpireIndex=3}];
            v.UnavailableSections.Clear();string state=full?"Peace":"PartialyKnown";
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=full,OtherIsAlive=true,DiplomaticState=state,
                Conflict=new(){ViewerEmpireIndex=3,PartnerEmpireIndex=2,EffectiveState=state},TurnWhenStateBegun=5,IsAtWar=false,
                CurrentLevels=full?new(){Military="Skirmish",Cultural="ClosedBorder",Economical="ForbidNewTrade",Information="ShareCapitalPosition"}:null,
                MaximumLevels=full?new(){Military="NonAggression",Cultural="OpenBorder",Economical="AllResourceTrade",Information="ShareMaps"}:null,
                ActiveAgreements=full?"'Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'":"",
                AvailableActions=[new(){Action="IntroduceYourself",CanAfford=true,IsAvailable=!full,DestinationState="Peace",
                    FailureFlags=full?"WrongDiplomaticAction":"None"}]}];
            return v;
        }
        var command=new GameActionCommandDto{ActionId="a",ActionType="diplomatic_action",Parameters=new(){
            ["action"]="IntroduceYourself",["otherEmpireIndex"]="2"}};
        GameActionResultDto Ticket()=>new(){ActionId="a",ActionType="diplomatic_action",OrderType="OrderDiplomaticAction",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        string Show(EmpireCompleteHumanView x,EmpireCompleteHumanView y,GameActionResultDto? r=null)=>
            SimulationOrderToolHandler.ContactTerms(command,r??Ticket(),x,y,2);
        run("SR37 first contact lists only the active terms after the selected embassy opens",()=>{
            string intro=Show(View(false),View(true));
            Assert(intro.Contains("Full contact with E2 confirmed.") &&
                intro.Contains("[Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition]") &&
                !intro.Contains("NonAggression") && !intro.Contains("AllResourceTrade") && intro.Contains("targetId=\"2\""),
                "Expected active terms.");
            Assert(Show(View(true),View(true))=="" && Show(View(false),View(false))=="","No contact transition.");
        });
        run("SR37 first contact requires the right order, contact state and live levels",()=>{
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId="other",v=>v.Meta.Turn++,v=>v.Meta.SandboxFrame=909,v=>v.Meta.EmpireIndex=1,
                v=>v.Meta.KnownFameStandings.Clear(),v=>v.Diplomacy.MajorRelations.Add(v.Diplomacy.MajorRelations[0]),
                v=>v.Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=1,v=>v.Diplomacy.MajorRelations[0].IsFullyKnown=false,
                v=>v.Diplomacy.MajorRelations[0].OtherIsAlive=false,v=>v.Diplomacy.MajorRelations[0].CurrentLevels.Military="NonAggression",
                v=>v.Diplomacy.MajorRelations[0].AvailableActions[0].IsAvailable=true,v=>v.UnavailableSections.Add("Diplomacy")})
            {var v=View(true);mutate(v);Assert(Show(View(false),v)=="","Unbound diplomacy.");}
            foreach(var mutate in new Action<GameActionResultDto>[]{
                r=>r.ActionId="other",r=>r.IsTimeout=true,r=>r.PostOrderResponseValue=2,r=>r.OrderType="OrderOther"})
            {var r=Ticket();mutate(r);Assert(Show(View(false),View(true),r)=="","Stale ticket.");}
        });
    }
}
