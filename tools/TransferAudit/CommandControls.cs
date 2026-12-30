using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    void ScienceWireControls(Action<bool,string> check)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        var one=Data(new{DefinitionName="Theology",QueueIndex=0,CostExact=878m,InvestedScienceExact=59.341m});
        var two=Data(new{DefinitionName="Trade",QueueIndex=1,CostExact=921m,InvestedScienceExact=0m});
        J[] shown=[one,two];
        var queue=Data(new{QueueObserved=true,QueueViewerEmpireIndex=2,QueueSource="Simulation.TechnologyQueue",Queue=shown,
            ResearchNetExact=251.284m,ResearchStockExact=0m});
        J Engine(int index=44,int head=59341,int stock=0)=>Data(new{Rate=251284,Stock=stock,
            Rows=new[]{new{Index=10,Definition="Theology",Cost=878000,Invested=head},new{Index=index,Definition="Trade",Cost=921000,Invested=0}}});
        const string rows="- **Live Research Queue (2 tech(s), `+251.284` Sci/turn | Science department)**:\n"+
            "- `[0]` Theology (`Theology`) (`59.341/878` Sci, Game ETA 4t for this item)\n"+
            "- `[1]` Trade (`Trade`) (`0/921` Sci, Game ETA 4t for this item)";
        bool Rendered(string body)=>PrintedResearch(queue,shown,body,out _,out _);
        check(SameScience(Engine(),shown,queue,2,1000) && Rendered(rows),"21.wire.live-queue");
        check(!SameScience(Engine(10),shown,queue,2,1000) && !SameScience(Engine(head:0),shown,queue,2,1000) &&
            !SameScience(Engine(stock:59341),shown,queue,2,1000),"21.wire.queue-stock");
        check(!SameScience(Engine(),shown,queue,0,1000) && !SameScience(Engine(),shown.Reverse().ToArray(),queue,2,1000),
            "21.wire.changed-owner-or-position");
        check(!Rendered(rows.Replace("2 tech","1 tech")) && !Rendered(rows.Replace("Science department","AI snapshot")) &&
            !Rendered(rows.Replace("251.284","251.2")),"21.wire.wrong-head");
        check(!Rendered(rows.Replace("59.341","0")) && !Rendered(rows.Replace("921","922")) &&
            !Rendered(rows.Replace("Trade","Other")),"21.wire.contradictory-rows");
        check(!Rendered(rows+"\n- `[2]` Extra") && !Rendered(rows+"\n"+rows),"21.wire.unexpected-rows");
    }
    void SourceEvidenceControls(Action<bool,string> check)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Evidence(int science=59341,int frame=232,int seat=2,string tech="A",int id=12)=>Data(new{
            Seat=2,Research=new[]{new{Definition="A",Invested=0}},OwnArmies=new[]{new{Id=12},new{Id=15}},
            Simulation=new{Seat=seat,Frame=frame,Armies=new[]{new{Id=id}},
                Science=new{Rows=new[]{new{Definition=tech,Invested=science},new{Definition="B",Invested=0}}}}});
        J Player(int viewer=2,int owner=2)=>Data(new{Meta=new{EmpireIndex=2,SandboxFrame=231},
            Military=new{OwnArmies=new[]{new{ArmyGuid=12,OwnerEmpireIndex=owner}}},
            Technology=new{QueueObserved=true,QueueViewerEmpireIndex=viewer,
                Queue=new[]{new{DefinitionName="A",QueueIndex=0,InvestedScienceExact=59.341m},
                    new{DefinitionName="B",QueueIndex=1,InvestedScienceExact=0m}}}});
        J Head(string name,int price=9000,int era=1)=>Data(new{
            Seat=2,Research=new[]{new{Definition=name,Cost=price,EraIndex=era,Invested=0}},
            Simulation=new{Seat=2,Frame=232,Science=new{Rows=new[]{new{Definition="A",Cost=9000,EraIndex=1,Invested=3000}}}}});
        J ViewHead()=>Data(new{Meta=new{EmpireIndex=2,SandboxFrame=231},
            Technology=new{QueueObserved=true,QueueViewerEmpireIndex=2,
                Queue=new[]{new{DefinitionName="A",QueueIndex=0,EraIndex=1,CostExact=9m,InvestedScienceExact=3m}}}});
        string Detail(J x,string field)=>ResolveFact(x,ViewHead(),2,231,1000,"TechQ0."+field,"AsOf").Status;
        check(Detail(Head("C"),"Definition")=="SimulationAgreesWithPlayer" &&
            Detail(Head("C"),"Invested")=="DifferentTechnology","22.projection.item-first");
        check(Detail(Head("C"),"Cost")=="DifferentTechnology" && Detail(Head("A",8800),"Cost")=="SimulationAgreesWithPlayer" &&
            Detail(Head("A",era:3),"Era")=="SimulationAgreesWithPlayer","22.projection.price-and-era");
        check(Detail(Head("A",int.MinValue),"Cost")=="UncertainCost" &&
            Detail(Head("A",era:-1),"Era")=="UncertainEra" &&
            Detail(Head("A\nother"),"Definition")=="AmbiguousScience","22.projection.invalid-slot");
        checks.Clear();
        CompareDetails(ViewHead(),Head("C"),2,2,231,1000,true);
        check(checks.Count(x=>x.Status=="DifferentQueueItem" && x.Stage=="NativeQueue")==2 &&
            checks.Count(x=>x.Status=="Mismatch" && x.Stage=="NativeQueue")==2,"22.projection.exclude-equal-foreign-cost-and-era");
        checks.Clear();
        var district=new{Id=11,Definition="District",TileIndex=1192,Column=52,Row=15};
        var report=new{ConstructionId=11,DefinitionName="District",QueueIndex=0,TargetTileIndex=1192,TargetColumn=52,TargetRow=15};
        bool Linked(object row)=>BoundQueueItems([Data(district)],[Data(row)],false).Single();
        check(Linked(report) && !Linked(report with{ConstructionId=12}) && !Linked(report with{TargetRow=16}) &&
            !Linked(report with{QueueIndex=2}),"22.projection.district-identity");
        check(!BoundQueueItems([Data(district),Data(district)],[Data(report)],false).Single() &&
            !BoundQueueItems([Data(new{Definition="A"})],[Data(new{DefinitionName="A",QueueIndex=0}),Data(new{DefinitionName="a",QueueIndex=1})],true).Single(),
            "22.projection.duplicate-items");
        const string field="TechQ0.Invested";
        string Get(J sample,string name=field,string basis="AsOf")=>ResolveFact(sample,Player(),2,231,1000,name,basis).Status;
        check(Get(Evidence())=="SimulationAgreesWithPlayer" && Get(Evidence(),"Tech.Count")=="SimulationAgreesWithPlayer",
            "21.source.science");
        check(Get(Evidence(science:0))=="SimulationAgreesWithProjection" && Get(Evidence(science:22))=="ThreeDifferent",
            "21.source.other-reading");
        check(Get(Evidence(),"ArmyCount")=="SimulationAgreesWithPlayer" && Get(Evidence(),"ArmyIDs")=="SimulationAgreesWithPlayer" &&
            Get(Evidence(id:13),"ArmyIDs")=="ThreeDifferent","21.source.force-roster");
        check(Get(Evidence(frame:231))=="NoAsOfSimulation" && Get(Evidence(seat:0))=="NoAsOfSimulation" &&
            Get(Evidence(),basis:"AfterCapture")=="NoAsOfSimulation","21.source.clock");
        check(Get(Evidence(tech:"C"))=="DifferentTechnology" &&
            Get(Evidence(science:int.MinValue))=="UncertainInvestment","21.source.definition-and-sentinel");
        check(ResolveFact(Evidence(),Player(viewer:1),2,231,1000,field,"AsOf").Status=="MissingScience" &&
            ResolveFact(Evidence(),Player(owner:1),2,231,1000,"ArmyIDs","AsOf").Status=="AmbiguousRoster",
            "21.source.other-owner");
    }
    void RangeEvidenceControls(Action<bool,string> check)
    {
        WakeRouteReadControls(check);
        ContinuationDisplayControls(check);
        string[] lines=["Army and battle controls F318. Range result F319. Check current controls before joining.",
            "Native range status Success. The current turn counts as turn 1.","- y=1 · (1,1) (3,1)[ShallowWater:Safe]",
            "- y=3 · (0,3)[DeepWater:AtHighSea/LostAtSea]"];
        check(RangeCells(lines,7,6,out var ids) && ids.SequenceEqual(new[]{8,10,21}),"04.range.printed-index");
        J Receipt(int search=319,string actor="1781")=>JsonSerializer.SerializeToElement(new{SearchFrame=search,
            Army=actor,Origin=0,Horizon=1,Candidates=3,Height=6,CandidateSha256=Digest("8,10,21"),State="Success"});
        check(VerifiedRange(lines,Receipt(),ids,7,318,1,"1781",0),"04.range.later-reader");
        check(!VerifiedRange(lines,Receipt(318),ids,7,318,1,"1781",0) &&
            !VerifiedRange(lines,Receipt(317),ids,7,318,1,"1781",0),"04.range.mixed-stamps");
        check(!VerifiedRange(lines,Receipt(),[8,10,22],7,318,1,"1781",0) &&
            !VerifiedRange(lines,Receipt(),ids,7,318,2,"1781",0) &&
            !VerifiedRange(lines,Receipt(actor:"1782"),ids,7,318,1,"1781",0),"04.range.other-actor-endpoint-or-horizon");
        check(!RangeCells([lines[2],lines[2]],7,6,out _) && !RangeCells(["- y=1 · (2,1) (2,1)"],7,6,out _),
            "04.range.repeated-row");
        check(!RangeCells(["- y=1 · (1,3)"],7,6,out _) && !RangeCells(["- y=3 · (7,3)"],7,6,out _) &&
            !RangeCells(["- y=4 · (1,4)[hidden]"],7,6,out _),"04.range.wrong-row-or-tag");
    }
    void PathDeliveryControls(Action<bool,string> check)
    {
        J Data(object entity)=>JsonSerializer.SerializeToElement(entity);
        var args=Data(new{armyId="2707",x=25,y=10,maxTurns=1});
        string paths="## Army 2707 · (26,10) → (25,10)\nPlayer path status Success. Search horizon 1 turn(s).\n"+
            "Steps 1 · arrival turn index 2. Movement ratio is a share of a turn's movement allowance. Per-step MP spent is unavailable.\n"+
            "Step T1 is the current game turn (93). No step is shown for T93. First projected step T94. Projected arrival T94. The final index exceeds maxTurns=1. "+
            "This preview sends no order. Check the army's actual position after moving.\n"+
            "- T2 (25,10) · movement ratio 1 · MovingOverWater|DeepToShallow";
        var proof=Data(new{Width=76,Height=43,Turn=93,Origin=786,Destination=785,Army=2707,Horizon=1,State="Confirmed",
            AStar=true,Direct=false,Via=(int?)null,Steps=new[]{new{Tile=785,Index=2,Cost=1m,NativeScale=true,
                FlagsDigest=Digest("MovingOverWater|DeepToShallow")}}});
        bool Bound(string line)=>PublishedPath(proof,args,line);
        check(Bound(paths),"04.delivery.path");
        check(!Bound(paths.Replace("T94","T93")) && !Bound(paths.Replace("turn index 2","turn index 1")),"04.delivery.timing");
        check(!Bound(paths.Replace("ratio 1","ratio 0")) && !Bound(paths.Replace("movement ratio 1","transition cost before speed scaling 1")),"04.delivery.unit");
        check(!Bound(paths.Replace("T2 (25","T2 (24")) && !Bound(paths.Replace("DeepToShallow","Other")),"04.delivery.steps");
        check(!Bound(paths+"\n- T2 (25,10) · movement ratio 1 · MovingOverWater|DeepToShallow"),"04.delivery.duplicate");
        check(!PublishedPath(proof,Data(new{armyId="2707",x=25,y=10,maxTurns=2}),paths),"04.delivery.options");
        const string hidden="No confirmable LiveVisible route for Army 2707 (26,10) → (25,10) (no steps or path status were disclosed). No order sent.";
        const string legacyHidden="No confirmable LiveVisible route for Army 2707 (26,10) → (25,10) (the engine path search returned 0 steps/Fail or may have traversed an unobserved intermediate tile; exact failure cause is unconfirmed). No order sent.";
        var noPath=Data(new{Width=76,Height=43,Turn=93,Origin=786,Destination=785,Army=2707,Horizon=1,State="NoDisclosedPath",
            AStar=false,Direct=false,Via=(int?)null,Steps=Array.Empty<object>()});
        check(PublishedPath(noPath,args,hidden) && !PublishedPath(noPath,args,paths) &&
            !PublishedPath(noPath,args,legacyHidden) && !PublishedPath(noPath,args,hidden+"\nPlayer path status Fail.") &&
            !PublishedPath(noPath,args,hidden.Replace("no steps","0 steps")),"04.delivery.undisclosed");
        ForcedOriginControls(check);
        MarchControls(check);
    }
    static void ForcedOriginControls(Action<bool,string> check)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        J Args(int via)=>Data(new{armyId="81",x=1,y=0,maxTurns=1,forcedPenultimateTile=via});
        object Step(int tile,bool priced=true)=>new{Tile=tile,Index=1,Cost=priced?(decimal?)0.25m:null,
            NativeScale=priced,FlagsDigest=Digest("MovingOnRiver")};
        J Page(int? via=2,bool star=true,bool direct=false,bool priced=true,bool prefix=false)=>Data(new{
            Width=8,Height=4,Turn=12,Origin=prefix?3:2,Destination=1,Army=81,Horizon=1,
            State="Confirmed",AStar=star,Direct=direct,Via=via,
            Steps=prefix?new[]{Step(2),Step(1)}:new[]{Step(1,priced)}});
        const string start="## Army 81 · (2,0) → (1,0)\n";
        const string selected="Player path status Success. Search horizon 1 turn(s).\n";
        const string guidance=" · arrival turn index 1. Movement ratio is a share of a turn's movement allowance. Per-step MP spent is unavailable.\n";
        const string unit="native cost 0.25 (unit unknown)";
        const string single=start+selected+"Steps 1"+guidance+"- T1 (1,0) · "+unit+" · MovingOnRiver";
        var args=Args(2);
        bool Match(J page,string body=single)=>PublishedPath(page,args,body);
        check(Match(Page()) && Match(Page(star:false),single.Replace("\n","\r\n")),"290.route.origin");
        check(Match(Page(priced:false),single.Replace(unit,"cost unknown")),"290.route.unknown-cost");
        check(!Match(Page(1)) && !Match(Page(null)) && !PublishedPath(Page(),Args(0),single) &&
            !PublishedPath(Page(0),Args(0),single),"290.route.wrong-approach");
        check(!Match(Page(star:false,direct:true)) && !Match(Page(),single+"\nA* result Unset.") &&
            !Match(Page(),single+"\nProjected arrival T12."),"290.route.direct-or-clock");
        check(!Match(Page(),single.Replace(unit,"movement ratio 0.25")) &&
            !Match(Page(),single.Replace(unit,"transition cost before speed scaling 0.25")) &&
            !Match(Page(),single.Replace("0.25","0.5")),"290.route.wrong-unit-or-cost");
        check(!Match(Page(),single.Replace("(2,0)","(3,0)")) &&
            !Match(Page(),single.Replace("MovingOnRiver","None")) &&
            !Match(Page(),single+"\n- T1 (1,0) · "+unit+" · MovingOnRiver"),"290.route.origin-or-step");
        const string multi="## Army 81 · (3,0) → (1,0)\n"+selected+"Steps 2"+guidance+
            "- T1 (2,0) · movement ratio 0.25 · MovingOnRiver\n"+
            "- T1 (1,0) · transition cost before speed scaling 0.25 · MovingOnRiver";
        check(Match(Page(prefix:true),multi) && !PublishedPath(Page(3,prefix:true),Args(3),multi) &&
            !Match(Page(prefix:true),multi.Replace("movement ratio 0.25",unit)),"290.route.real-prefix");
        J Empty(string state,int? via)=>Data(new{Width=8,Height=4,Turn=12,Origin=2,Destination=1,Army=81,
            Horizon=1,State=state,AStar=false,Direct=false,Via=via,Steps=Array.Empty<object>()});
        const string hidden="No confirmable LiveVisible route for Army 81 (2,0) → (1,0) (no steps or path status were disclosed). No order sent.";
        const string failed=start+"Player path status Fail. Search horizon 1 turn(s).\nNo complete route confirmed. No order sent.";
        var plain=Data(new{armyId="81",x=1,y=0,maxTurns=1});
        string directText=single.Replace(selected,selected+"A* result Unset.\n").Replace(unit,"transition cost before speed scaling 0.25");
        check(PublishedPath(Page(null,star:false,direct:true),plain,directText) &&
            PublishedPath(Empty("Fail",null),plain,failed),"290.route.ordinary");
        check(Match(Empty("NoDisclosedPath",null),hidden) && !Match(Empty("NoDisclosedPath",2),hidden) &&
            !Match(Empty("Fail",2),failed) && !Match(Empty("Confirmed",2),single),"290.route.no-leg");
    }
    void AdditionalCommandControls(Action<bool,string> check)
    {
        J Data(object item)=>JsonSerializer.SerializeToElement(item);
        void Good(TargetAssessment a,string name)=>check(a.State=="Match","21.command."+name);
        void Bad(TargetAssessment a,string name)=>check(a.State!="Match","21.command.refuse."+name);
        var basic=Data(new{DetailSchema=3,EconomicReadback=1,BilateralReadback=1,CommandReadback=1});
        check(CommandVersion(basic)==1 && CommandVersion(Data(new{DetailSchema=3}))==0 &&
            CommandVersion(Data(new{DetailSchema=3,CommandReadback=1}))<0 &&
            CommandVersion(Data(new{DetailSchema=3,EconomicReadback=1,BilateralReadback=1,CommandReadback=2}))<0,"21.command.schema");
        J Culture(string name,bool confirm)=>Data(new{Era=1,Current="Culture_A",Next=name,Confirmed=confirm});
        var v=Culture("",false);var selected=Culture("Culture_B",true);var hold=Culture("Culture_B",false);
        var era=Data(new{CurrentEraIndex=1,CurrentFactionName="Culture_A",NextFactionName="Culture_B",IsNextFactionConfirmed=true,HasChosenNextFaction=true});
        check(CultureStatus(selected,era)&&!CultureStatus(v,era)&&!CultureStatus(hold,era),"21.command.read-selection");
        var pick=Data(new{factionName="Culture_B",confirm="true"});
        Good(PendingFaction("evolve_culture",pick,v,selected),"commit-only");
        Bad(PendingFaction("evolve_culture",pick,v,hold),"reservation-only");
        Bad(PendingFaction("evolve_culture",pick,v,Culture("Culture_C",true)),"different-culture");
        Good(PendingFaction("confirm_culture_change",Data(new{expectedCulture="Culture_B"}),hold,selected),"confirm");
        Good(PendingFaction("cancel_culture_change",Data(new{expectedCulture="Culture_B"}),hold,v),"cancel");
        Bad(PendingFaction("cancel_culture_change",Data(new{expectedCulture="Culture_A"}),hold,v),"cancel-wrong");
        var b=Data(new{battleGuid="5064",phase="ContenderRound",battleTurn="1",round="3"});
        J Battle(string phase="ContenderRound",bool acting=true,int ends=0,int seat=2,bool flag=false,bool automatic=false,
            int id=5064,string role="Attacker",string? result=null)=>
            Data(new{Id=id,State=phase,Role=role,Round=3,Controls=new{Seat=seat,Turn=1,Acting=acting,Automatic=automatic,Role=role,
                Confirmation=flag,Deployment=flag,WantsSiege=flag,EndRoundCount=ends,Victory=result}});
        TargetAssessment End(J old,J now)=>PhaseTarget("end_round",b,old,now,2);
        Good(End(Battle(),Battle(acting:false,ends:1)),"own-end");
        Bad(End(Battle(),Battle(acting:false)),"no-end");
        Bad(End(Battle(),Battle(acting:false,ends:2)),"two-ends");
        Bad(End(Battle(acting:false),Battle(acting:false,ends:1)),"no-control");
        Bad(End(Battle(),Battle(ends:1)),"still-playing");
        Bad(End(Battle(),Battle(acting:false,ends:1,seat:1)),"foreign-end");
        Bad(End(Battle(),Battle(acting:false,ends:1,id:6045)),"different-battle");
        Bad(End(Battle(automatic:true),Battle(acting:false,ends:1)),"automatic");
        Good(PhaseTarget("confirm_battle",b,Battle("Confirmation"),Battle("Confirmation",flag:true),2),"own-confirmation");
        Bad(PhaseTarget("confirm_battle",b,Battle("Confirmation",flag:true),Battle("Confirmation",flag:true),2),"already-confirmed");
        Good(PhaseTarget("continue",b,Battle("Siege"),Battle("Siege",flag:true),2),"siege-vote");
        Bad(PhaseTarget("continue",b,Battle("Siege"),Battle("Siege",flag:true,role:"Defender"),2),"opposite-vote");
        Good(PhaseTarget("end_deployment",b,Battle("Deployment"),Battle("Deployment",flag:true),2),"deployment");
        Bad(PhaseTarget("retreat_battle",b,Battle("Confirmation"),Battle("Result",result:"Retreat"),2),"retreat-unknown-side");
        Good(PhaseTarget("retreat_battle",b,Battle("Confirmation"),Battle("AttackerRetreat"),2),"withdraw");
        string[] jobs={"Money","Industry","Food","Science"};
        check(JobOrder(Data(new{Priority=jobs}),"Priority").SequenceEqual(jobs) && JobOrder(
            Data(new{Priority=new[]{"Food","Food","Science","Industry"}}),"Priority").Length==0,"21.command.priorities");
        J Mark(int tile=786,int? goal=785,bool? activated=true,int empire=2)=>Data(new{ArmyGuid=2707,
            TileIndex=tile,Row=tile/76,Column=tile%76,GoToDestinationTileIndex=goal,TerritoryIndex=4,
            OwnerEmpireIndex=empire,OwnCondition=new{HasGoToAction=activated}});
        var idle=Mark(goal:null,activated:false);
        const string current="SUCCESS: Army `2707` queued `MultiTurnGoTo=(25,10)`. No displacement observed for this order. Current MP=`0.0/1.0`; Army remains at `(26,10)` in Terr#4. Arrival is unconfirmed. Check the army next turn.";
        bool Deferred(string raw,J end)=>DeferredMessage(raw,idle,end,76,43,2,785);
        check(Deferred(current,Mark()),"04.move.zero-current");
        check(!Deferred(current.Replace("Terr#4","Terr#41"),Mark()),"04.move.territory-prefix");
        check(!Deferred(current.Replace("26,10","25,10"),Mark()),"04.move.position");
        check(!Deferred(current.Replace("25,10","26,10"),Mark()),"04.move.destination");
        check(!Deferred(current.Replace("is unconfirmed","was confirmed"),Mark()),"04.move.uncertain-arrival");
        check(!Deferred(current,Mark(activated:false)) && !Deferred(current,Mark(activated:null)) &&
            !Deferred(current,Mark(empire:1)) && !Deferred(current,Mark(goal:784)),"04.move.inactive-or-foreign");
        check(!RouteRecorded(Mark(),Mark(),785,2,76,43),"04.move.persistent-same");
        J Leg(bool active,int? to,int viewer=2)=>Data(new{TravelReadback=1,Travel=new[]{
            new{Id=2707,Viewer=viewer,Column=26,Row=10,Active=active,Destination=to}}});
        string Inspect(J to)=>IndependentRoute(Leg(false,null),to,idle,Mark(),"2707",2,76,43,785);
        check(Inspect(Leg(true,785))=="ConfirmedRouteOnly","04.travel.queued");
        check(Inspect(Leg(true,787))=="Mismatch" && Inspect(Leg(false,null))=="Mismatch" &&
            Inspect(Leg(true,785,0))=="Mismatch","04.travel.wrong-leg");
        check(Inspect(Leg(true,null))=="Unavailable" && Inspect(default)=="NotSampled","04.travel.unavailable");
        check(IndependentRoute(Leg(true,785),Leg(true,785),Mark(),Mark(),"2707",2,76,43,785)=="Mismatch",
            "04.travel.pre-existing");
        check(TravelVersion(Data(new{TravelReadback=1}))<0 && TravelVersion(basic)==0 &&
            TravelVersion(Data(new{DetailSchema=3,EconomicReadback=1,BilateralReadback=1,CommandReadback=1,TravelReadback=1}))==1,
            "04.travel.version");
        const string legacy="SUCCESS: Army `2707` queued `MultiTurnGoTo=(25,10)` for next turn (`0` hexes moved this turn; current MP=`0.0/1.0`; Army remains at `(26,10)` in Terr#4 until start of next turn).";
        check(Deferred(legacy,Mark()),"04.move.legacy");
        const string partial="SUCCESS: Army `2707` now at `(26,10)` in Terr#4 (MP=0, MultiTurnGoTo=`(25,10)`) Destination (25,10) remains active. Arrival is unconfirmed.";
        check(DeferredMessage(partial,Mark(790,null,false),Mark(),76,43,2,785) &&
            !DeferredMessage(partial,idle,Mark(),76,43,2,785),"04.move.partial");
    }
}
