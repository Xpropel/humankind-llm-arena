using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunVisibleMoneyReceipts(Action<string,Action> run)
    {
        const string arguments="{\"empireId\":1,\"action\":\"demand_all\",\"grievanceIds\":\"7,1\"}";
        const string first="E1 CreateDemand confirmed for grievance IDs [7,1]. Grievance#7 → Demand#11 created, validity=Valid. "+
            "Grievance#1 → Demand#8 created, validity=Valid.";
        const string summary="Your embassy asks E1 to pay Money (new Demand#11=1250, Demand#8=2000). "+
            "Your treasury read 300.125 at F314 and F317. Acceptance and payment are unconfirmed.";
        EmpireCompleteHumanView Page(bool end)
        {
            var v=Batch2BaseView(2);var m=v.Meta;
            m.GameId="test";m.LoadId="instance";m.EmpireGuid=104;m.Turn=60;m.BridgeVersion="0.6.20";
            m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;m.SandboxFrame=end?317:314;
            m.IsAlive=true;m.IsReady=false;m.SeatObservationSequence=end?41:39;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.KnownFameStandings=[new(){EmpireIndex=1,IsAlive=true}];
            v.UnavailableSections.Clear();
            v.Economy=new(){MoneyStockRaw=300125,FixedPointScale=1000,MoneyStockExact=300.125m,MoneyStock=300.125f};
            var relation=new MajorDiplomaticRelationDto{OtherEmpireIndex=1,IsFullyKnown=true,OtherIsAlive=true,
                IsAtWar=false,DiplomaticState="Peace",TurnWhenStateBegun=31,TheirWarSupportKnown=true,
                MyWarSupport=34,TheirWarSupport=52,GrievanceOpportunities=[],
                Conflict=new(){ViewerEmpireIndex=2,PartnerEmpireIndex=1,CrisisStatus=end?"OnGoing":"DemandRefused",
                    DemandSourcesRead=true,HasStalled=false,MustAnswerEnforcedDemand=false}};
            v.Diplomacy=new(){GrievanceViewerEmpireIndex=2,MajorRelations=[relation],Grievances=[],Demands=[]};
            foreach(var (id,born,slot,cost) in new[]{(1,60,8,2000),(6,57,0,1250),(7,59,11,1250)}){
                v.Diplomacy.Grievances.Add(new(){Index=id,GrievanceType="UnprovokedAttack",AggrievedEmpireIndex=2,
                    OffenderEmpireIndex=1,IsCurrentlyValid=true,MaxDuration=10,TurnCreated=born,Status="Active",
                    Renounced=false,OverridedByDemand=false,LinkedDemandIndex=end || id==6?slot:-1,
                    TargetGainType="Money",TargetGainParamName="",TargetTerritoryIndex=-1,MoneyValue=cost,MoneyValueExact=cost});
                if(end || id==6)v.Diplomacy.Demands.Add(new(){Index=slot,TurnCreated=id==6?58:60,
                    GrievanceCount=1,GrievanceType="UnprovokedAttack",Status="Valid",InitiatorEmpireIndex=2,TargetEmpireIndex=1,
                    TargetGainType="Money",TargetGainParamName="",TargetTerritoryIndex=-1,MoneyValue=cost,MoneyValueExact=cost});
            }
            if(!end)foreach(string op in new[]{"RenounceGrievance","CreateDemand"})foreach(int id in new[]{7,1})
                relation.GrievanceOpportunities.Add(new(){GrievanceIndex=id,GrievanceType="UnprovokedAttack",Action=op,
                    Category="Aggression",TurnObserved=id==7?59:60,MaxDuration=10,NumberOfUsableGrievances=2,
                    IsAvailable=true,FailureFlags="None",BatchAvailable=true,MoralGainExact=0,OtherMoralGainExact=0});
            return v;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView v)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
            "bound","grievance",new() {["action"]="demand_all",["empireId"]="1",["grievanceIds"]="7,1"},v).Cmd!;
        static GameActionResultDto Result()=>new(){ActionId="bound",ActionType="grievance_action_batch",
            Succeeded=true,PostOrderResponse="Valid",OrderResponse="Valid",PostOrderResponseValue=1,
            OrderType="OrderExecuteGrievanceActionBatch",OutcomeKind=OrderOutcomeKind.Applied,VerificationMessage=first};

        run("Additional outgoing demands preserve the native ticket and only price new slots in reviewed order",()=>{
            var input=Page(false);var output=Page(true);var cmd=Command(input);var ticket=Result();
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,input,output);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==first,"Native link proof changed.");
            Assert(MoneyRequestDetail.Read(2,60,arguments,cmd.Parameters,result.Feedback,input,output)==summary,
                "Wrong direction, stale slot or inferred transfer.");
            int index=0;
            foreach(var fault in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]{
                (a,b)=>a.Meta.EmpireIndex=1,(a,b)=>b.Meta.EmpireGuid++,(a,b)=>b.Meta.Turn++,
                (a,b)=>b.Meta.LoadId="new",(a,b)=>b.Meta.GameId="other",(a,b)=>b.Meta.WorldSeed=7,
                (a,b)=>a.Meta.SeatObservationSequence=null,(a,b)=>b.Meta.SeatObservationSequence=39,
                (a,b)=>b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,(a,b)=>b.Meta.SandboxFrame=a.Meta.SandboxFrame,
                (a,b)=>b.UnavailableSections.Add("Diplomacy"),(a,b)=>a.Meta.IsReady=true,
                (a,b)=>a.Meta.KnownFameStandings.Clear(),(a,b)=>b.Meta.KnownFameStandings[0].IsAlive=false,
                (a,b)=>b.Diplomacy.GrievanceViewerEmpireIndex=1,(a,b)=>a.Diplomacy.MajorRelations[0].IsFullyKnown=false,
                (a,b)=>a.Diplomacy.MajorRelations[0].Conflict.ViewerEmpireIndex=3,
                (a,b)=>b.Diplomacy.MajorRelations[0].Conflict.CrisisStatus="DemandRefused",
                (a,b)=>a.Diplomacy.MajorRelations[0].Conflict.CrisisStatus="None",
                (a,b)=>b.Diplomacy.MajorRelations[0].Conflict.HasStalled=true,
                (a,b)=>a.Diplomacy.MajorRelations[0].GrievanceOpportunities[2].BatchAvailable=null,
                (a,b)=>b.Diplomacy.MajorRelations[0].TheirWarSupportKnown=false,
                (a,b)=>b.Diplomacy.MajorRelations[0].TheirWarSupport=51,
                (a,b)=>a.Economy.MoneyStockRaw=null,(a,b)=>b.Economy.MoneyStockExact=null,
                (a,b)=>b.Economy.MoneyStock=999,(a,b)=>a.Economy.FixedPointScale=1,
                (a,b)=>{b.Economy.MoneyStockRaw=301000;b.Economy.MoneyStock=301;b.Economy.MoneyStockExact=301;},
                (a,b)=>b.Diplomacy.Grievances[0].IsCurrentlyValid=null,(a,b)=>b.Diplomacy.Grievances[2].Renounced=true,
                (a,b)=>b.Diplomacy.Grievances[2].LinkedDemandIndex=0,
                (a,b)=>b.Diplomacy.Grievances[0].LinkedDemandIndex=11,
                (a,b)=>b.Diplomacy.Grievances[1].TurnCreated--,(a,b)=>b.Diplomacy.Grievances[0].TileIndex=99,
                (a,b)=>a.Diplomacy.Grievances[0].TargetEntityGuid=12,
                (a,b)=>a.Diplomacy.Demands.Clear(),(a,b)=>b.Diplomacy.Demands[1].TurnCreated--,
                (a,b)=>b.Diplomacy.Demands[1].GrievanceCount=2,(a,b)=>b.Diplomacy.Demands[2].InitiatorEmpireIndex=1,
                (a,b)=>b.Diplomacy.Demands[2].TargetEmpireIndex=0,(a,b)=>b.Diplomacy.Demands[0].Status="Invalid",
                (a,b)=>b.Diplomacy.Demands[1].ConversionGainExact=0,(a,b)=>b.Diplomacy.Demands[0].IncomingReference="other",
                (a,b)=>b.Diplomacy.Demands[2].MoneyValue=2000,(a,b)=>b.Diplomacy.Demands[1].MoneyValueExact=null,
                (a,b)=>b.Diplomacy.Demands.Add(b.Diplomacy.Demands[2])}){
                var a=Page(false);var b=Page(true);fault(a,b);
                Assert(MoneyRequestDetail.Read(2,60,arguments,cmd.Parameters,first,a,b)==null,"Unexpected demand detail "+(++index));
            }
            foreach(string bad in new[]{arguments.Replace("7,1","1,7"),arguments.Replace("demand_all","renounce_all"),
                arguments.Replace(":1,",":\"1\","),arguments.Replace(":1,",":0,\"empireId\":1,"),"{}","{"})
                Assert(MoneyRequestDetail.Read(2,60,bad,cmd.Parameters,first,input,output)==null,"Unbound tool arguments.");
            Assert(MoneyRequestDetail.Read(2,60,arguments,cmd.Parameters,first.Replace("Demand#11","Demand#0"),input,output)==null,
                "An older equal-price claim replaced the new slot.");
            cmd.Parameters["review"]=new string('0',64);
            Assert(MoneyRequestDetail.Read(2,60,arguments,cmd.Parameters,first,input,output)==null,"Unbound review.");
        });

        run("Money supplements reject unknown and inconsistent relationship history without hiding decode failures",()=>{
            var a=Page(false);var b=Page(true);var cmd=Command(a);
            var count=MoneyRequestDetail.MalformedReads;
            Assert(MoneyRequestDetail.Read(2,60,"{",cmd.Parameters,first,a,b)==null &&
                MoneyRequestDetail.MalformedReads>count,"Malformed input diagnostic missing.");
            foreach(int? since in new int?[]{null,-1,59,61}){
                a=Page(false);b=Page(true);
                a.Diplomacy.MajorRelations[0].TurnWhenStateBegun=since;
                b.Diplomacy.MajorRelations[0].TurnWhenStateBegun=since;
                var candidate=Command(a);
                Assert(MoneyRequestDetail.Read(2,60,arguments,candidate.Parameters,first,a,b)==null,
                    "An earlier demand requires a known relationship already in effect.");
            }
        });

        run("Only the live interactive receipt can add a money request line",()=>{
            foreach(string mode in new[]{"ok","old-round","bad-sequence","wake","closed","pre","post","scope-ended","duplicate",
                "other-command","other-ticket","failed-refresh","recheck","uncertain","already","stale","changed-call","ticket","timeout"}){
                var a=Page(false);var b=Page(true);var cmd=Command(a);var ticket=Result();
                var tc=new LlmToolCall{Id=cmd.ActionId,Name="grievance",ArgumentsJson=arguments};
                var ctx=new ToolSessionContext(60,2,new(),null!,null!,null!){CurrentRoundIndex=3};
                using var scope=new InterruptedTool(ctx,tc,3,1,mode=="wake"?"WakeUp":"Interactive",17);
                try{
                    scope.Dispatched(cmd);scope.Received(cmd,ticket);
                    var item=new ToolProcessOutcome(true,"SUCCESS: "+first,[(cmd,ticket)],b);
                    switch(mode){
                        case "old-round":ctx.CurrentRoundIndex++;break;
                        case "closed":ctx.AfterReady=true;break;
                        case "pre":item=item.PrependReadAlert("other");break;
                        case "post":item=item.AppendTurnAlert("other");break;
                        case "scope-ended":scope.Completed();break;
                        case "duplicate":scope.Dispatched(cmd);break;
                        case "other-command":item.AuditedActions[0]=(Command(a),ticket);break;
                        case "other-ticket":item.AuditedActions[0]=(cmd,Result());break;
                        case "failed-refresh":ctx.MarkRefreshFailed();break;
                        case "recheck":ticket.ValidationStatus="Rechecked";break;
                        case "uncertain":ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                        case "already":item=item with{Feedback=item.Feedback+"\n"+summary};break;
                        case "changed-call":tc.ArgumentsJson+=" ";break;
                        case "ticket":ticket.PostOrderResponseValue=0;break;
                        case "timeout":ticket.IsTimeout=true;break;
                    }
                    var observed=scope.WithMoneyRequests(tc,mode=="bad-sequence"?18:17,a,mode=="stale"?Page(true):b,item);
                    Assert((mode=="ok"?observed.Feedback==item.Feedback+"\n"+summary:ReferenceEquals(observed,item)) &&
                        ReferenceEquals(item.AuditedActions,observed.AuditedActions) && ReferenceEquals(item.UpdatedView,observed.UpdatedView) &&
                        ticket.VerificationMessage==first,"Changed original order or bad trigger "+mode);
                }finally{scope.Completed();}
            }
        });
    }
}
