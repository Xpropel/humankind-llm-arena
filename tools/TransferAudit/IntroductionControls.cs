using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void IntroductionControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string op="IntroduceYourself",kind="diplomatic_action",native="OrderDiplomaticAction";
        J Row(object p)=>JsonSerializer.SerializeToElement(p);
        var terms=new{Military="Skirmish",Economical="ForbidNewTrade",Cultural="ClosedBorder",Information="ShareCapitalPosition"};
        J View(bool full)
        {
            string state=full?"Peace":"PartialyKnown";
            return Row(new{Meta=new{EmpireIndex=3,Turn=5,SandboxFrame=full?912:909,SeatObservationSequence=full?21:20,GameId="g",
                LoadId="l",BridgeVersion="0.6.20",NumberOfMajorEmpires=4,KnownFameStandings=new[]{new{EmpireIndex=2}},IsAlive=true},
                UnavailableSections=Array.Empty<string>(),Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=2,
                    DiplomaticState=state,Conflict=new{ViewerEmpireIndex=3,PartnerEmpireIndex=2,EffectiveState=state},
                    IsFullyKnown=full,IsAtWar=false,OtherIsAlive=true,TurnWhenStateBegun=5,CurrentLevels=full?terms:null,
                    ActiveAgreements=full?"'Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'":"",
                    AvailableActions=new[]{new{Action=op,DestinationState="Peace",FailureFlags=full?"WrongDiplomaticAction":"None",
                        IsAvailable=!full,CanAfford=true}}}}}});
        }
        SimulationWitness Read(bool full){
            int f=full?912:909;
            var partner=new{Viewer=3,Peer=2,Since=5,State="Peace",Levels=terms};
            var sim=new{Frame=f+1,Seat=3,BilateralReadback=1,ContactReadback=1,
                Contacts=new[]{new{Viewer=3,Peer=2,Updated=full?910:900,Visible=full?"Peace":"PartialyKnown",Agrees=true}},
                Partners=full?new[]{partner}:[]};
            return new(5,3,f,76,40,1000,Row(sim),"digest",Row(new{DetailSchema=3,BilateralReadback=1,EconomicReadback=1,ContactReadback=1,
                Seats=new[]{new{Seat=3,Simulation=sim}}}));
        }
        var ticket=Row(new{ActionType=kind,OrderType=native,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(5,3,1,10,912,kind,native,Row(new{action=op,otherEmpireIndex="2"}),Row(new{action=op,empireId=2}),
            View(false),View(true),"",null){Primary=ticket};
        var a=Read(false);var b=Read(true);
        string Result(SimulationWitness x,SimulationWitness y)=>ContactTransition(w,x,y,2).State;
        check(ContactSchema(a.Snapshot)==1 && ContactSchema(Row(new{}))==0 && ContactSchema(edit(a.Snapshot,n=>n["ContactReadback"]=2))<0 &&
            ContactSchema(edit(b.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["ContactReadback"]=null))<0,"38.contact-channel");
        check(MeetingTransition(w,2) && Result(a,b)=="Match","38.contact-and-terms");
        check(!MeetingTransition(w with{Primary=edit(ticket,n=>n["PostOrderResponseValue"]=2)},2) &&
            !MeetingTransition(w with{Args=edit(w.Args,n=>n["empireId"]=1)},2) &&
            !MeetingTransition(w with{Parameters=edit(w.Parameters,n=>n["otherEmpireIndex"]="3")},2),"38.contact-request");
        foreach(var (k,f) in new (string,Action<JsonNode>)[]{
            ("state",n=>n["DiplomaticState"]="Alliance"),("since",n=>n["TurnWhenStateBegun"]=4),("alive",n=>n["OtherIsAlive"]=false),
            ("war",n=>n["IsAtWar"]=true),("contact",n=>n["IsFullyKnown"]=false),("party",n=>n["Conflict"]!["ViewerEmpireIndex"]=1),
            ("terms",n=>n["CurrentLevels"]!["Military"]="NonAggression"),
            ("availability",n=>n["AvailableActions"]![0]!["IsAvailable"]=true),
            ("duplicate",n=>n["ActiveAgreements"]="'Skirmish, Skirmish, ClosedBorder, ShareCapitalPosition'")})
            check(!MeetingTransition(w with{After=edit(w.After,n=>f(n["Diplomacy"]!["MajorRelations"]![0]!))},2),"38.contact-"+k);
        foreach(var (k,f) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Meta"]!["LoadId"]="other"),("seat",n=>n["Meta"]!["EmpireIndex"]=1),
            ("term",n=>n["Meta"]!["Turn"]=4),("stamp",n=>n["Meta"]!["SeatObservationSequence"]=21),
            ("unmet",n=>n["Meta"]!["KnownFameStandings"]=null),("unknown",n=>n["Diplomacy"]!["MajorRelations"]![0]!["DiplomaticState"]="Unknown"),
            ("blocked",n=>n["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["FailureFlags"]="Blocked"),
            ("hidden",n=>n["Diplomacy"]!["MajorRelations"]![0]!["ActiveAgreements"]="Skirmish")})
            check(!MeetingTransition(w with{Before=edit(w.Before,f)},2),"38.prior-"+k);
        string Raw(Action<JsonNode> f)=>Result(a with{Actual=edit(a.Actual,f)},b);
        check(Raw(n=>n.AsObject().Remove("ContactReadback"))=="ContextOnly" &&
            Raw(n=>n["Contacts"]=null)=="Unavailable","38.contact-legacy");
        foreach(var (k,f,expect) in new (string,Action<JsonNode>,string)[]{
            ("stamp",n=>n["Updated"]=911,"Unavailable"),("owner",n=>n["Viewer"]=1,"Unavailable"),
            ("lost",n=>n["Peer"]=1,"Unavailable"),("wrong",n=>n["Visible"]="Peace","Mismatch"),
            ("disagree",n=>n["Agrees"]=false,"Mismatch"),("unknown",n=>n["Visible"]="Unknown","Unavailable")})
            check(Raw(n=>f(n["Contacts"]![0]!))==expect,"38.contact-source-"+k);
        check(Result(a,b with{Actual=edit(b.Actual,n=>n["Partners"]![0]!["Levels"]!["Military"]="NonAggression")})=="Mismatch" &&
            Result(a,b with{Actual=edit(b.Actual,n=>n["Partners"]=null)})=="Unavailable","38.contact-initial-levels");
    }
}
