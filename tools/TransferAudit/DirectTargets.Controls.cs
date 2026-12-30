using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TargetControls(Action<bool,string> verify)
    {
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        void Pass(TargetAssessment result,string label)=>verify(result.State=="Match","21.target."+label);
        void Fail(TargetAssessment result,string label)=>verify(result.State!="Match","21.target.reject."+label);
        SimulationWitness Scope(int frame,J doc)=>new(10,2,frame,7,5,1000,doc,new string('a',64));
        var one=Scope(33,Data(new{Seat=2,Frame=34,Armies=new[]{new{Id=10,Column=3,Row=2,Units=new[]{9,8}},new{Id=11,Column=1,Row=1,Units=new[]{7}}}}));
        var two=Scope(36,Data(new{Seat=2,Frame=37,Armies=new[]{new{Id=10,Column=2,Row=1,Units=new[]{9}},new{Id=11,Column=1,Row=1,Units=new[]{7,8}}}}));
        bool Pair(SimulationWitness v)=>WitnessPair(one,v,10,2,33,36);
        verify(Pair(two),"21.target.clock");
        verify(!Pair(two with{Turn=9}) && !Pair(two with{Width=6}) && !Pair(two with{Scale=1}) &&
            !Pair(two with{Viewer=1}) && !Pair(two with{Actual=Data(new{Seat=2,Frame=36})}) &&
            !Pair(two with{Actual=Data(new{Seat=3,Frame=37})}) && !Pair(one),"21.target.unbound");
        Pass(ArmyDestination(Data(new{armyGuid="10",tileIndex="9"}),one,two),"arrived");
        Fail(ArmyDestination(Data(new{armyGuid="10",tileIndex="11"}),one,two),"route-no-arrival");
        Fail(ArmyDestination(Data(new{armyGuid="11",tileIndex="8"}),one,two),"stationary");
        var transfer=Data(new{sourceArmyGuid="10",targetArmyGuid="11",unitGuids="8"});
        Pass(TransferTarget(transfer,one,two,false),"transfer");
        Fail(TransferTarget(transfer,one,two with{Actual=Data(new{Armies=new[]{new{Id=10,Units=new[]{9,8}},new{Id=11,Units=new[]{8,7}}}})},false),"double-membership");
        Fail(TransferTarget(Data(new{sourceArmyGuid="10",targetArmyGuid="11",unitGuids="9"}),one,two,false),"wrong-soldier");
        var split=Data(new{armyGuid="10",tileIndex="9",unitGuids="8"});
        var third=two with{Actual=Data(new{Armies=new[]{new{Id=10,Column=3,Row=2,Units=new[]{9}},new{Id=12,Column=2,Row=1,Units=new[]{8}}}})};
        Pass(TransferTarget(split,one,third,true),"split");
        Fail(TransferTarget(split,one,two,true),"split-existing-recipient");
        var move=Data(new{battleGuid="45",battleUnitGuid="38",phase="ContenderRound",round="4",from="15",tileIndex="16"});
        J Battle(int pos,int unit)=>Data(new{Battles=new[]{new{Id=45,Role="Attacker",State="ContenderRound",Round=4,Units=new[]{new{Id=unit,Column=pos,Row=2}}}}});
        TargetAssessment BattleMove(int unit,bool trace)=>BattleDestination(move,one with{Actual=Battle(1,38)},two with{Actual=Battle(2,unit)},trace);
        Pass(BattleMove(38,true),"battle");
        Fail(BattleMove(39,true),"wrong-battle-unit");
        Fail(BattleMove(38,false),"battle-without-event");
        TargetAssessment Deploy(string phase="Deployment",int? round=-1,int to=2,string role="Defender",bool eventSeen=false)
        {
            J Project(int x,string side)=>Data(new{Battles=new[]{new{Id=45,Role=side,State=phase,Round=round,
                Units=new[]{new{Id=38,Column=x,Row=2,State="Deployed"}}}}});
            var p=Data(new{battleGuid="45",battleUnitGuid="38",phase,round=round?.ToString()??"-1",from="15",tileIndex="16"});
            return BattleDestination(p,one with{Actual=Project(1,"Defender")},two with{Actual=Project(to,role)},eventSeen);
        }
        verify(Deploy() is {State:"ContextOnly",Evidence:"DeploymentPositionsNoAttributedEvent"},"21.deployment.position-no-event");
        Pass(Deploy(eventSeen:true),"deployment-explicit-event");
        verify(Deploy(phase:"ContenderRound").State=="Mismatch" && Deploy(round:-2).State=="Mismatch","21.invalid-negative-round");
        verify(Deploy(round:null).State=="Unavailable" && Deploy(to:4).State=="Mismatch" &&
            Deploy(role:"Attacker").State=="Mismatch","21.deployment.needs-side-round-and-position");
        TargetAssessment Defeat(int id=71,int hp=0,string role="Defender",int drift=0,int prior=1000,
            bool duplicate=false,int peer=3,int to=2,string state="Dead",bool visible=true)
        {
            SimulationWitness PairAt(int frame,bool post){
                var me=Data(new{Seat=2,Frame=frame+1,Battles=new[]{new{Id=45,Role="Attacker",Round=0,State="ContenderRound",
                    Units=new[]{new{Id=38,Column=1,Row=2,UnitHealth=post?891:1000,State="Deployed"}}}}});
                var unit=new{Id=post?id:71,Column=post?to:2,Row=2,UnitHealth=post?hp:prior,State=post?state:"Deployed"};
                var other=new{Seat=3,Simulation=new{Seat=3,Frame=frame+1+(post?drift:0),Battles=new[]{new{Id=45,
                    Role=role,Round=0,State="ContenderRound",Units=duplicate?new[]{unit,unit}:new[]{unit}}}}};
                return Scope(frame,me) with{Snapshot=Data(new{Turn=10,One=1000,DetailSchema=3,Frame=frame,Seats=new[]{other}})};
            }
            return VerifyDefeat(PairAt(33,false),PairAt(36,true),"45","38",peer,15,visible?16:17,"0");
        }
        verify(Defeat() is {State:"Match",Evidence:"VisibleTargetDeathAndEvent",PeerBefore:{Length:64},PeerAfter:{Length:64}},
            "21.death.same-frame-contact");
        Fail(Defeat(hp:1),"defeat-life-remains");
        Fail(Defeat(state:"Deployed"),"defeat-zero-not-dead");
        Fail(Defeat(drift:1),"defeat-clock");
        Fail(Defeat(id:91),"defeat-id-changed");
        Fail(Defeat(prior:0),"defeat-previously-dead");
        Fail(Defeat(role:"Attacker"),"defeat-same-role");
        Fail(Defeat(duplicate:true),"defeat-duplicate");
        Fail(Defeat(peer:2),"defeat-same-seat");
        Fail(Defeat(to:3),"defeat-wrong-cell");
        Fail(Defeat(visible:false),"defeat-unselected");
        var observation=new ContactHistory(2,3,33,36,15,16,15,"45","38","Attacker",0,.943m,.886m,.638m,.314m,.324m,7);
        TargetAssessment Impact(ContactHistory? sample=null,int id=71,int hp=314,int prior=638,string role="Defender",
            bool duplicate=false,int drift=0,int round=0,int actor=886,int tile=2,int own=38,int peer=3)
        {
            SimulationWitness PairAt(int frame,bool post){
                var me=Data(new{Seat=2,Frame=frame+1,Battles=new[]{new{Id=45,Role="Attacker",Round=0,State="ContenderRound",
                    Units=new[]{new{Id=own,Column=1,Row=2,UnitHealth=post?actor:943,State="Deployed"}}}}});
                var unit=new{Id=post?id:71,Column=post?tile:2,Row=2,UnitHealth=post?hp:prior,State="Deployed"};
                var other=new{Seat=peer,Simulation=new{Seat=peer,Frame=frame+1+(post?drift:0),Battles=new[]{new{Id=45,
                    Role=role,Round=post?round:0,State="ContenderRound",Units=duplicate?new[]{unit,unit}:new[]{unit}}}}};
                return Scope(frame,me) with{Snapshot=Data(new{Turn=10,One=1000,DetailSchema=3,Frame=frame,Seats=new[]{other}})};
            }
            return CorroborateImpact(sample??observation,PairAt(33,false),PairAt(36,true));
        }
        verify(Impact() is {State:"Match",Evidence:"VisibleContactOwnerAndImpact",PeerBefore:{Length:64},PeerAfter:{Length:64}},
            "21.impact.same-frame-two-sided-owner");
        verify(Impact(observation with{Peer=72}) is {State:"Unavailable",Evidence:"NoSameClockContactOwner"} &&
            Impact(observation with{Hit=.323m}) is {State:"ContextOnly",Evidence:"ImpactAndIntervalDiffer"},
            "21.impact.owner-or-amount-unconfirmed");
        verify(Impact(hp:313).State=="Mismatch" && Impact(prior:639).State=="Mismatch" && Impact(actor:890).State=="Mismatch",
            "21.impact.changed-readings");
        Fail(Impact(duplicate:true),"impact-duplicate");Fail(Impact(id:96),"impact-changed-unit");
        Fail(Impact(drift:1),"impact-clock");Fail(Impact(round:1),"impact-next-round");
        Fail(Impact(tile:0),"impact-other-cell");Fail(Impact(own:39),"impact-other-actor");
        Fail(Impact(hp:0),"impact-no-health");Fail(Impact(peer:0),"impact-wrong-owner");
        Fail(Impact(role:"Attacker"),"impact-own-role");
        Fail(Impact(observation with{Viewer=3}),"impact-wrong-seat");
        Fail(Impact(observation with{Start=32}),"impact-stale");
        Fail(Impact(observation with{Hit=-.324m}),"impact-negative");
        Fail(Impact(observation with{Width=8}),"impact-coordinate-system");
        Fail(Impact(observation with{Before=.64m,After=.316m}),"impact-coincident-net");
        var tech=Data(new{technologyName="B",atTop="false"});
        var previous=Data(new{Rows=new[]{new{Index=1,Definition="A"}}});
        var after=Data(new{Rows=new[]{new{Index=1,Definition="A"},new{Index=2,Definition="P"},new{Index=3,Definition="B"}}});
        var prerequisites=Data(new{AutoQueuedPrerequisites=new[]{"P"}});
        Pass(ResearchTarget(tech,previous,after,prerequisites),"expected-technology");
        Fail(ResearchTarget(tech,previous,after,default),"unlisted-prerequisite");
        Fail(ResearchTarget(tech,Data(new{Rows=new[]{new{Index=2,Definition="A"}}}),after,prerequisites),"changed-tech-index");
        Fail(ResearchTarget(Data(new{technologyName="B",atTop="true"}),previous,after,prerequisites),"appended-instead-of-prepend");
        J CityJobs(int sci,int food,int money=1000,int idle=0,int assigned=10)=>Data(new{Science=sci,Food=food,Money=money,Industry=0,Idle=idle,Assigned=assigned,
            ScienceSlots=10000,FoodSlots=10000,MoneySlots=2000,IndustrySlots=3000});
        var job=Data(new{workplace="Science",toWorkplace="Food",delta="4"});
        Pass(WorkerTarget(job,CityJobs(8000,1000),CityJobs(4000,5000),1000),"worker");
        Fail(WorkerTarget(job,CityJobs(8000,1000),CityJobs(4000,5000,0),1000),"other-worker-changed");
        Fail(WorkerTarget(job,CityJobs(8000,1000),CityJobs(4000,5000),100),"scale");
        Fail(WorkerTarget(job,CityJobs(8000,1000,idle:-1000),CityJobs(4000,5000,idle:-1000),1000),"negative-idle");
        Fail(WorkerTarget(job,CityJobs(8000,1000,assigned:99),CityJobs(4000,5000,assigned:99),1000),"assigned-total");
        J Event(int choice,int viewer=2)=>Data(new{Narrative=new[]{new{Id=52,Viewer=viewer,Choice=choice,Trigger=9}}});
        Pass(SelectedChoice(Event(-1),Event(1),"52",2,9,1,10),"retained-choice");
        Fail(SelectedChoice(Event(-1),default,"52",2,9,1,10),"vanished-choice");
        Fail(SelectedChoice(Event(-1),Event(2),"52",2,9,1,10),"other-choice");
        Fail(SelectedChoice(Event(-1),Event(1,3),"52",2,9,1,10),"foreign-choice");
        J Contact(int viewer,string state,int started,int sender)=>Data(new{Viewer=viewer,Peer=1,State=state,Since=started,War=new{Initiator=sender,Turn=started}});
        var peace=Contact(2,"Peace",4,0);
        TargetAssessment War(J other)=>DiplomaticTarget("DeclareFormalWar",peace,other,10,2,1);
        Pass(War(Contact(2,"War",10,2)),"war");
        Fail(War(Contact(3,"War",10,2)),"war-from-other-seat");
        Fail(War(Contact(2,"War",10,1)),"wrong-war-actor");
        Fail(War(Contact(2,"War",9,2)),"earlier-war");
        J Terms(string status,int turn)=>Data(new{Viewer=2,Peer=1,State="Peace",Agreement=new{Initiator=1,Signer=2,
            Category="Military",Status=status,Turn=turn},Levels=new{Military="Low"}});
        J Signed(string level)=>Data(new{Viewer=2,Peer=1,State="Peace",Agreement=(object?)null,Levels=new{Military=level}});
        TargetAssessment Response(string op,J last)=>DiplomaticTarget(op,Terms("Proposed",8),last,10,2,1,"High");
        Pass(Response("IgnoreAgreement",Terms("Refused",8)),"agreement-refused");
        Fail(Response("IgnoreAgreement",Terms("Refused",9)),"agreement-changed-date");
        Pass(Response("SignAgreement",Signed("High")),"agreement-signed");
        Fail(Response("SignAgreement",Signed("Low")),"signed-no-level-change");
        Fail(Response("SignAgreement",Signed("Invented")),"unknown-level");
        Fail(DiplomaticTarget("SignAgreement",Terms("Proposed",8),Signed("High"),10,2,1),"unoffered-level");
        var founder=new ActionWitness(10,2,0,1,36,"goto_and_settle","OrderGoToAndSettle",
            Data(new{armyGuid="10",tileIndex="9",convertIntoCity="false"}),default,default,
            Data(new{Settlements=new[]{new{TileIndex=9,SettlementGuid=88,Status="Camp"}}}),"",null);
        var oldMap=one with{Actual=Data(new{EconomicReadback=1,Armies=new[]{new{Id=10,Column=1,Row=1}},Settlements=Array.Empty<int>()})};
        var newMap=two with{Actual=Data(new{EconomicReadback=1,Armies=new[]{new{Id=10,Column=2,Row=1}},Settlements=new[]{new{Id=88,Column=2,Row=1,Status="Camp"}}})};
        Pass(EconomicTarget(founder,oldMap,newMap),"arrived-with-outpost");
        Fail(EconomicTarget(founder,oldMap,newMap with{Actual=Data(new{EconomicReadback=1,Armies=new[]{new{Id=10,Column=1,Row=1}},
            Settlements=new[]{new{Id=88,Column=2,Row=1,Status="Camp"}}})}),"founder-stayed");
        Fail(EconomicTarget(founder,oldMap with{Actual=Data(new{EconomicReadback=1,Armies=new[]{new{Id=10,Column=1,Row=1},
            new{Id=11,Column=2,Row=1}},Settlements=Array.Empty<int>()})},newMap),"ambiguous-founder");
        var checkRow=Data(new{QueueIndex=2,ConstructionId=25,DefinitionName="Harbor",TargetColumn=2,
            TargetRow=1,TargetTileIndex=9,InvestedProductionExact=5.5m,ProductionCostExact=18m});
        const string display="  - `[2]` Harbor (`Harbor`) @ (2,1) [QueueFlags=None] | `5.5/18` Ind | **`4`t**";
        bool Matches(string body)=>PrintedFinalRow(body,checkRow,false,7,5);
        verify(Matches(display),"29.final-row");
        verify(!Matches(display+"\n"+display),"29.duplicate-final-row");
        verify(!Matches(display.Replace("18","19")),"29.wrong-final-cost");
        verify(!Matches(display.Replace("2,1","3,1")),"29.wrong-final-place");
        verify(!Matches(display.Replace("Harbor","Market")),"29.wrong-final-asset");
        verify(!Matches(display.Replace("[2]","[3]")),"29.wrong-final-position");
        verify(!Matches("Confirmed enqueue_construction in frame 45."),"29.frame-alone");
        verify(!SameQueueItem(checkRow,Data(new{ConstructionId=35,DefinitionName="Harbor",TargetTileIndex=9}),false),"29.replaced-asset");
        const string techLine="  - `[0]` Theology (`Technology_Era3_01`) (`59.341/878` Sci, Game ETA 4t for this item)";
        var theology=Data(new{QueueIndex=0,DefinitionName="Technology_Era3_01",InvestedScienceExact=59.341m,CostExact=878m});
        verify(PrintedFinalRow(techLine,theology,true,7,5),"29.research-head");
        verify(!PrintedFinalRow(techLine.Replace("59.341/","0/"),theology,true,7,5),"29.lost-first-investment");
        var queued=Data(new{settlementGuid="3",constructibleName="Fort",atTop="false",tileIndex="9"});
        var building=Data(new{Count=1,Items=new[]{new{Id=25,Definition="Fort",Placed=true,Column=2,Row=1,Shared=false}}});
        var empty=Data(new{Count=0,Items=Array.Empty<int>()});
        J CityRow(int offset)=>Data(new{ConstructionQueue=new[]{new{QueueIndex=0,ConstructionId=25,DefinitionName="Fort",
            TargetColumn=2,TargetRow=1,TargetTileIndex=9+offset,Category="District"}}});
        J vacant=Data(new{ConstructionQueue=Array.Empty<int>()});
        J Production(params int[] ids)=>Data(new{Count=ids.Length,Items=ids.Select(id=>new{Id=id,Definition="Fort",Placed=true,Column=2,Row=1,Shared=false}).ToArray()});
        J Published(params int[] ids)=>Data(new{ConstructionQueue=ids.Select((id,i)=>new{QueueIndex=i,ConstructionId=id,DefinitionName="Fort",TargetColumn=2,TargetRow=1,TargetTileIndex=9,Category="District"}).ToArray()});
        TargetAssessment Reordered(int[] raw,int[] shown)=>ConstructionTarget("reorder_construction",Data(new{fromIndex="2",toIndex="0"}),
            Production(25,26,27),Production(raw),one,two,[Published(25,26,27)],[Published(shown)]);
        Pass(Reordered([27,25,26],[27,25,26]),"construction-reordered");
        Fail(Reordered([27,26,25],[27,26,25]),"construction-also-changed-survivors");
        Fail(Reordered([27,25,26],[25,26,27]),"construction-old-view");
        Fail(Reordered([29,25,26],[29,25,26]),"construction-wrong-same-name");
        Pass(ConstructionTarget("enqueue_construction",queued,empty,building,one,two,[vacant],[CityRow(0)]),"construction");
        Fail(ConstructionTarget("enqueue_construction",queued,empty,building,one,two,[vacant],[CityRow(1)]),"queue-shown-site");
        Fail(ConstructionTarget("enqueue_construction",queued,building,building,one,two,[CityRow(0)],[CityRow(0)]),"preexisting-item");
        Pass(ConstructionTarget("remove_construction",Data(new{constructionIndex="0"}),building,empty,one,two,[CityRow(0)],[vacant]),"removed");
        Fail(ConstructionTarget("remove_construction",Data(new{constructionIndex="1"}),building,empty,one,two,[CityRow(0)],[vacant]),"wrong-removal-slot");
    }
}
