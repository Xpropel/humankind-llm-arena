using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void StallInboxControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        const int sender=2,seat=1,t=23;
        J Term(int i,int money)=>D(new{Index=75+i,InitiatorEmpireIndex=sender,TargetEmpireIndex=seat,
            GrievanceType="UnprovokedAttack",Status="Valid",TargetTerritoryIndex=-1,TargetGainType="Money",
            TargetGainParamName="",MoneyValue=money,MoneyValueExact=money,GrievanceCount=1,
            ConversionGain=(int?)null,ConversionGainExact=(int?)null,WarScoreCost=(int?)null,
            WarScoreCostExact=(int?)null,TurnCreated=t,IncomingReference=new string((char)('A'+i),64)});
        J Native(int i,int money)=>D(new{Viewer=sender,Target=seat,Created=t,Kind="UnprovokedAttack",
            Count=1,Gain="Money",Money=money,Valid=false,Active=true,Slot=i+20,StoredValidity=false,EffectiveMoneyValidity=true});
        J[] terms=[Term(0,600),Term(1,600),Term(2,450)];
        J[] native=[Native(0,450),Native(1,600),Native(2,600)];
        J[] Change(J[] rows,int n,Action<JsonNode> act){
            var copy=rows.ToArray();copy[n]=edit(copy[n],act);return copy;
        }
        bool Observe(J[] p,J[] q,J[] a,J[] b)=>SameStallRoster(p,q,a,b,sender,seat,t);
        void C(bool test,string name)=>check(test,"RepeatedTerms."+name);
        C(Observe(terms,terms.Reverse().ToArray(),native,native.Reverse().ToArray()),"separate-orders");
        C(!Observe(terms,terms,native[..2],native),"lost-before");
        C(!Observe(terms,terms[..2],native,native),"lost-after");
        C(!Observe(terms,terms,native,native[..2]),"hidden-after");
        C(!Observe([],[],[],[]),"empty");
        C(!Observe([terms[0]],[terms[0]],[native[1]],[native[1]]),"preserve-single-route");
        var wrong=new[]{Native(0,300),Native(1,600),Native(2,750)};
        C(!Observe(terms,terms,wrong,wrong),"equal-total-different-prices");
        var old=new[]{Native(0,600),Native(1,450),Native(2,600)};
        C(!Observe(terms,terms,native,old),"same-multiset-swapped-slot");
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("reuse-id",x=>x["Index"]=75),("reuse-reference",x=>x["IncomingReference"]=new string('A',64)),
            ("invalid-alias",x=>x["IncomingReference"]=new string('Z',64)),("type",x=>x["TargetGainType"]="Territory"),
            ("sender",x=>x["InitiatorEmpireIndex"]=0),("recipient",x=>x["TargetEmpireIndex"]=0),
            ("missing-money",x=>x["MoneyValueExact"]=null),("zero-count",x=>x["GrievanceCount"]=0),
            ("inactive",x=>x["Status"]="Expired"),("war-price",x=>x["WarScoreCost"]=20),
            ("other-type",x=>x["GrievanceType"]="Trespassing"),("now",x=>x["TurnCreated"]=t-1),
            ("mirror",x=>x["MoneyValue"]=599),("conversion",x=>x["ConversionGain"]=1)}){
            var bad=Change(terms,1,change);
            C(!Observe(bad,bad,native,native),"visible."+name);
            C(!Observe(terms,bad,native,native),"transition."+name);
        }
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("duplicate",x=>x["Slot"]=20),("missing",x=>x.AsObject().Remove("Slot")),
            ("typed",x=>x["Active"]=1),("inactive",x=>x["Active"]=false),
            ("invalid",x=>x["EffectiveMoneyValidity"]=false),("unpublished",x=>x["EffectiveMoneyValidity"]=null),
            ("mirror",x=>x["StoredValidity"]=true),("recipient",x=>x["Target"]=0),("sender",x=>x["Viewer"]=0),
            ("wrong-kind",x=>x["Kind"]="Trespassing"),("wrong-count",x=>x["Count"]=2),
            ("future",x=>x["Created"]=t+1),("amount",x=>x["Money"]=599),("other",x=>x["Gain"]="Land")}){
            var bad=Change(native,1,change);
            C(!Observe(terms,terms,bad,bad),"native."+name);
            C(!Observe(terms,terms,native,bad),"retained."+name);
        }
        J[] identical=[Term(0,900),Term(1,900),Term(2,900)];
        J[] own=[Native(0,900),Native(1,900),Native(2,900)];
        C(Observe(identical,identical,own,own),"triple");
        C(!Observe(identical,identical,own,[own[0],own[0],own[1]]),"duplicate-after");
        C(!Observe(identical,[identical[1],identical[1],identical[2]],own,own),"duplicate-visible-after");
        string Clock(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
        J View(int f,bool late)=>D(new{
            Meta=new{Turn=t,EmpireIndex=seat,EmpireGuid=800,NumberOfMajorEmpires=4,SeatObservationSequence=f,
                SandboxFrame=f,WorldSeed=(int?)null,BridgeVersion="0.6.20",IsAlive=true,CapturedAtUtc=Clock(f+2),GameId="g",LoadId="l"},
            UnavailableSections=Array.Empty<string>(),Diplomacy=new{Demands=identical,MajorRelations=new[]{new{
                OtherEmpireIndex=sender,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState="Peace",IsAtWar=false,
                Conflict=new{ViewerEmpireIndex=seat,PartnerEmpireIndex=sender,DemandSourcesRead=true,
                    CrisisStatus="OnGoing",MustAnswerEnforcedDemand=false,HasStalled=late},
                AvailableActions=new[]{new{Action="StallForTime",IsAvailable=!late,FailureFlags=late?"AlreadyStalling":"None"}}
            }}}});
        SimulationWitness Point(int f,bool late){
            J Side(int viewer)=>D(new{Seat=viewer,Frame=f+1,TermReadback=1,PersonalReadback=1,
                OutgoingDemands=viewer==seat?Array.Empty<J>():own,Partners=new[]{new{Viewer=viewer,
                    Peer=viewer==seat?sender:seat,State="Peace",Since=17,Updated=f-1,Stalled=late&&viewer==seat}}});
            var player=Side(seat);
            var root=D(new{Turn=t,Frame=f,TermReadback=1,PersonalReadback=1,BeganUtc=Clock(f),Utc=Clock(f+1),
                Token="fixture",Process=789,Game="g",Load="l",Seats=new[]{new{Seat=seat,IsAlive=true,Simulation=player},
                    new{Seat=sender,IsAlive=true,Simulation=Side(sender)}}});
            return new(t,seat,f,10,10,1000,player,Digest(player.GetRawText()),root);
        }
        var command=D(new{ActionId="example",ActionType="diplomatic_action",OrderType="OrderDiplomaticAction",Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        const string op="StallForTime";
        var par=D(new{action=op,otherEmpireIndex="2",review=ResponseReview(identical,seat,sender,t,op)});
        var witness=new ActionWitness(t,seat,1,5,15,"diplomatic_action","OrderDiplomaticAction",par,
            D(new{action=op,empireId=sender}),View(10,false),View(15,true),"",null){Primary=command};
        var first=Point(10,false);var last=Point(15,true);
        bool Matches(ActionWitness w,SimulationWitness a,SimulationWitness b)=>
            ConfirmStall(w,a,b,sender,new("ContextOnly","StallFlagWithoutClaimRows"))
                is {State:"Match",Evidence:"StallWithUnchangedPublishedMoneySet"};
        C(Matches(witness,first,last),"full-transition");
        C(!Matches(witness with{Phase=2},first,last),"phase");
        C(!Matches(witness with{Primary=edit(command,x=>x["IsTimeout"]=true)},first,last),"timeout");
        C(!Matches(witness with{Parameters=edit(par,x=>x["review"]=new string('A',64))},first,last),"other-reviewed-list");
        C(!Matches(witness with{Args=edit(witness.Args,x=>x["action"]="RefuseDemands")},first,last),"verb");
        C(!Matches(witness,first,last with{NativeSha256="bad"}),"other-observation");
        C(!Matches(witness,first,Point(15,false)),"stall-not-observed");
        void V(string label,Action<JsonNode> m)=>C(!Matches(witness with{After=edit(witness.After,m)},first,last),label);
        V("other-game",x=>x["Meta"]!["GameId"]="different");
        V("same-observation",x=>x["Meta"]!["SeatObservationSequence"]=10);
        V("unknown-view",x=>x["UnavailableSections"]!.AsArray().Add("Crisis"));
        V("viewer",x=>x["Meta"]!["EmpireIndex"]=3);
        V("menu",x=>x["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["IsAvailable"]=true);
        V("refusal",x=>x["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["CrisisStatus"]="DemandRefused");
        V("fresh-id",x=>x["Diplomacy"]!["Demands"]![0]!["Index"]=500);
        void N(string label,Action<JsonNode> m)=>C(!Matches(witness,first,last with{Snapshot=edit(last.Snapshot,m)}),label);
        N("other-process",x=>x["Process"]=10);
        N("overlap",x=>x["BeganUtc"]=Clock(11));
        N("source-time",x=>x["Utc"]=Clock(20));
        N("stalled-peer",x=>x["Seats"]![1]!["Simulation"]!["Partners"]![0]!["Stalled"]=true);
        N("duplicate-slot",x=>x["Seats"]![1]!["Simulation"]!["OutgoingDemands"]![0]!["Slot"]=21);
        N("mirror-lost",x=>x["Seats"]![0]!["Simulation"]!["Partners"]![0]!["Stalled"]=false);
        N("skipped-probe",x=>x["Seats"]![1]!["Simulation"]!["TermReadback"]=0);
    }
}
