using System.Globalization;
using System.Text.Json;
using System.Net.Http;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPreviewIssueChecks276(Action<string,Action> run)
    {
        const string code="BattlePreviewUnavailable", key="battle_preview:33";
        static EmpireCompleteHumanView View(bool next=false,int seat=2)
        {
            var v=FieldView(seat);
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.EmpireGuid=(ulong)(40000+seat);
            m.Turn=next?56:55;m.SandboxFrame=next?60:24;m.SeatObservationSequence=next?58:31;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(next?2:1);
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=33;
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=4,SettlementGuid=9501,
                OwnerEmpireIndex=(seat+1)%4,SettlementCenterTileIndex=2});
            return v;
        }
        static LlmToolCall Call(bool city,ulong target,int horizon=3,string id="one",bool? option=null)
        {
            var args=new Dictionary<string,object>{{"armyId","33"},
                {city?"targetCityId":"targetArmyId",target.ToString(CultureInfo.InvariantCulture)}};
            if(horizon>0)args["maxTurns"]=horizon;
            if(option.HasValue)args["acceptHostileAtDestination"]=option.Value;
            return new(){Id=id,Name="battle_preview",ArgumentsJson=JsonSerializer.Serialize(args)};
        }
        static BattlePreviewDto Reply(EmpireCompleteHumanView v,bool city,bool ok=false)
        {
            var m=v.Meta;int foe=(m.EmpireIndex+1)%4;
            var p=new BattlePreviewDto
            {
                GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,ViewerEmpireIndex=m.EmpireIndex,
                TargetSelector=city?"targetCityId":"targetArmyId",DefenderKind=city?"MainBorough":"Army",
                DefenderGuid=city?9701UL:500UL,DefenderEmpireIndex=foe,AttackerArmyGuid=33,
                AttackerEmpireIndex=m.EmpireIndex,AttackerTileIndex=0,AttackerIsAdjacent=false,
                BattleTileIndex=2,BattleColumn=2,BattleRow=0
            };
            if(ok)
            {
                p.Succeeded=p.IsValid=true;p.EngineValid=true;p.IsFinished=false;
                p.RequestStatus="Completed";p.ResultFrame=m.SandboxFrame;p.AttackerPositionTileIndex=1;
                p.DirectPreviewStatus=p.ApproachPreviewStatus="Confirmed";p.PathResultStatus="Success";
                p.ApproachStatus=FieldApproachStatus.PathFound;
                p.Attacker=new(){EmpireIndex=m.EmpireIndex};p.Defender=new(){EmpireIndex=foe};
                if(city)p.DefenderSettlementGuid=9501;
            }
            else
            {
                p.UnavailableReason=p.ApproachFailureReason="ApproachUnavailable";
                p.ApproachPreviewStatus="Unavailable";p.DirectPreviewStatus="NotAdjacent";
                p.Message="Cannot confirm this route in the current player view.";
                p.DirectPreviewMessage="Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.";
            }
            return p;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,LlmToolCall call,BattlePreviewDto reply)
        {
            var fake=new ScriptedObservations();fake.Add(reply);
            using var bridge=new BridgeApiClient(new HttpClient(fake){BaseAddress=new Uri("http://fixture.invalid")});
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(),bridge,null!,null!);
            var args=TurnToolCatalog.ParseArgumentsToStringMap(call.Name,call.ArgumentsJson);
            var read=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs["battle_preview"],args,v,default)
                .GetAwaiter().GetResult();
            Assert(fake.Requests.Count==1 && fake.Requests[0].EndsWith("/battle-preview") &&
                read.AuditedActions.Count==0 && ReferenceEquals(read.UpdatedView,v),"Expected a single preview only.");
            return read;
        }
        static ToolCallAuditLine Ticket(EmpireCompleteHumanView v,LlmToolCall call,ToolProcessOutcome result,
            long seq=9,string? text=null)=>new()
        {
            ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,Turn=v.Meta.Turn,EmpireIndex=v.Meta.EmpireIndex,
            Round=checked((int)seq-5),ProviderCallSequence=seq,OrderRows=0,TimestampUtc=v.Meta.CapturedAtUtc.AddMilliseconds(seq),
            Succeeded=result.Succeeded,ErrorCode=result.ErrorCode,TargetKey=result.TargetKey,
            Delivery=ToolDeliveryProof.Capture(text??result.Feedback,v.Meta.EmpireIndex,v.Meta.Turn,v,v,
                call.Name,call.ArgumentsJson,action:call.Id)
        };
        static bool Put(BattlePreviewIssues history,EmpireCompleteHumanView v,LlmToolCall c,ToolProcessOutcome r,long seq=9)=>
            history.Record(Ticket(v,c,r,seq),v,r,r.Feedback);
        static string Note(BattlePreviewIssues history,EmpireCompleteHumanView? next=null)=>
            history.Opening(null,next??View(true),2,56)?.Single()??"";

        RunR277PreviewMenuChecks(run,View,Call,Reply,Read,Ticket);
        run("Preview276 separate failure scopes, unchanged bodies and independent recovery",()=>
        {
            var v=View();var city=Call(true,9501);var army=Call(false,500,id:"two");
            var a=Read(v,city,Reply(v,true));var b=Read(v,army,Reply(v,false));
            var old=new ToolSessionContext(55,2,null!,null!,null!,null!);
            foreach(var row in new[]{a,b})old.RecordToolOutcomeForRejectionFeedback("battle_preview",row.TargetKey,false,row.ErrorCode,row.Feedback);
            Assert(a.TargetKey==key && b.TargetKey==key && a.ErrorCode==code && b.ErrorCode==code &&
                old.CollectTopUnrecoverableRejections().Count==1,"Legacy same-army collision not reproduced.");
            old.RecordToolOutcomeForRejectionFeedback("battle_preview",key,true,"","");
            Assert(old.CollectTopUnrecoverableRejections().Count==0,"Legacy target-wide clearing not reproduced.");
            var history=new BattlePreviewIssues();
            Assert(Put(history,v,city,a) && Put(history,v,army,b),"Different requests lost.");
            string note=Note(history);
            Assert(note.Contains("city center 1, army 1") && note.Length<=180 &&
                new[]{"unit-test","current","9501","9701","500","33","maxTurns","(2,0)",a.PreviewIssue!.Pair}
                    .All(s=>!note.Contains(s,StringComparison.Ordinal)),"Target or raw metadata in reminder.");
            Assert(!JsonSerializer.Serialize(a).Contains("PreviewIssue",StringComparison.Ordinal) &&
                !JsonSerializer.Serialize(a).Contains(a.PreviewIssue!.Pair,StringComparison.Ordinal),"Private marker serialized.");
            var noMetadata=Read(v,new(){Name="battle_preview",Id="",ArgumentsJson=army.ArgumentsJson},Reply(v,false));
            Assert(noMetadata.PreviewIssue==null && noMetadata.Feedback==b.Feedback &&
                Ticket(v,army,noMetadata).Delivery==Ticket(v,army,b).Delivery,"Changed body or signature.");
            var other=View();
            other.Military.VisibleForeignArmies.Single(x=>x.ArmyGuid==500).ArmyGuid=501;
            other.Map.ExploredHexTiles[2].VisibleArmyGuid=501;
            var third=Call(false,501,3,"third");var answer=Reply(other,false,true);answer.DefenderGuid=501;
            Assert(Put(history,other,third,Read(other,third,answer),10) && Note(history)==note,
                "Another army target cleared a pending issue.");
            var cityOk=Call(true,9501,4,"later");
            Assert(Put(history,v,cityOk,Read(v,cityOk,Reply(v,true,true)),11) &&
                Note(history).Contains("city center 0, army 1"),"A successful city preview cleared the army.");
            var armyOk=Call(false,500,3,"final");
            Assert(Put(history,v,armyOk,Read(v,armyOk,Reply(v,false,true)),12) && Note(history)=="","Army not cleared.");
            Assert(!Put(history,v,army,b,9) && Note(history)=="","Older failure resurrected.");
        });
        run("Preview276 options, identity, quota and repeated-read notice remain distinct",()=>
        {
            var history=new BattlePreviewIssues();var v=View();var c=Call(false,500);var p=Reply(v,false);
            var s=new PlayerReadFeedback();string? body=null;
            for(int n=1;n<=8;n++)
            {
                var variation=Call(false,500,n,"option"+n,n%2==0);
                var r=Read(v,variation,p);body??=r.Feedback;
                Assert(r.Feedback==body && s.Observe(variation,false)=="" && Put(history,v,variation,r,9+n),"Option variation.");
            }
            Assert(s.Observe(c,false)=="" && s.Observe(c,false).Contains("failed 2 times") &&
                Note(history).Contains("city center 0, army 1") && !TurnToolCatalog.AllSpecs[c.Name].UsesExtraQuota,
                "The per-call warning or quota changed.");
            var route=Call(false,500,0);
            var ctx=new ToolSessionContext(55,2,null!,null!,null!,null!);
            BattlePreviewRequestDto Build(LlmToolCall item)=>InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                TurnToolCatalog.ParseArgumentsToStringMap(item.Name,item.ArgumentsJson),v,33).Request!;
            Assert(BattlePreviewIssues.Capture(ctx,route,v,Build(route))==null,"Direct-only read cleared a route.");
            var q=Build(c);var stamp=BattlePreviewIssues.Capture(ctx,c,v,q);
            Assert(stamp!=null && BattlePreviewIssues.Capture(ctx,Call(false,501),v,q)==null,"Mismatched wire target.");
            q.Approach.MaxTurns=6;
            Assert(BattlePreviewIssues.Bind(stamp,ctx,c,v,q,p)==null,"Mutable query reused.");
            q=Build(c);v.Meta.SeatObservationSequence++;
            Assert(BattlePreviewIssues.Bind(stamp,ctx,c,v,q,p)==null,"Mutable observation reused.");
            v.Meta.SeatObservationSequence--;
            foreach(var change in new Action<BattlePreviewDto>[]{
                z=>z.DefenderGuid++,z=>z.AttackerArmyGuid++,z=>z.ViewerEmpireIndex++,z=>z.LoadId+="x",
                z=>z.GameId+="x",z=>z.Turn++,z=>z.TargetSelector="targetCityId",z=>z.DirectPreviewStatus="Stale",
                z=>z.PathResultStatus="Fail",z=>z.ApproachStatus=FieldApproachStatus.NoPath,z=>z.EngineValid=false,
                z=>z.AttackerIsAdjacent=true,z=>z.ApproachPreviewStatus="UnderFog",z=>z.ResultFrame=v.Meta.SandboxFrame})
            {
                var wrong=Reply(v,false);change(wrong);
                Assert(BattlePreviewIssues.Bind(stamp,ctx,c,v,q,wrong)==null,"Unbound response accepted.");
            }
        });
        run("Preview276 full receipt and fresh next opening only",()=>
        {
            var history=new BattlePreviewIssues();var v=View();var c=Call(false,500);var r=Read(v,c,Reply(v,false));
            foreach(long? missing in new long?[]{null,0,-1}){
                var badSequence=Ticket(v,c,r);
                badSequence.ProviderCallSequence=missing;
                Assert(!history.Record(badSequence,v,r,r.Feedback) && Note(history)=="","Invalid request sequence retained.");
            }
            Assert(!Put(history,v,c,new(false,r.Feedback,new(),v,code,key)) && !Put(history,v,c,r with {Succeeded=true}) &&
                !Put(history,v,c,r with {Feedback="replacement"}) &&
                !Put(history,v,c,r with {AuditedActions=[(new(),new())]}),"Unstamped or posted result accepted.");
            foreach(var change in new Action<ToolCallAuditLine>[]{
                t=>t.ToolCallId+="x",t=>t.ArgumentsJson+=" ",t=>t.TargetKey+="x",t=>t.ToolName="map_route",
                t=>t.EmpireIndex++,t=>t.Turn++,t=>t.OrderRows=1,t=>t.PendingVerification=true,t=>t.VerifiedActions=1,
                t=>t.ReceiptId="x",t=>t.Delivery=null,t=>t.Delivery=t.Delivery! with {BodySha256=new string('0',64)},
                t=>t.Delivery=t.Delivery! with {InputObservation=0},t=>t.Delivery=t.Delivery! with {ReturnedFrame=25},
                t=>t.Delivery=t.Delivery! with {ReturnedCapturedAtUtc=DateTimeOffset.UnixEpoch}})
            {
                var t=Ticket(v,c,r);change(t);
                Assert(!history.Record(t,v,r,r.Feedback),"Forged receipt accepted.");
            }
            Assert(Note(history)=="" && !history.Record(Ticket(v,c,r),v,r,r.Feedback+" extra"),"Truncated or extra text.");
            var withRepeat=r.Feedback+"\nThis exact read has failed 2 times in this player session.";
            Assert(history.Record(Ticket(v,c,r,text:withRepeat),v,r,withRepeat),"Signed repetition note not supported.");
            var decorated=r.PrependReadAlert("fixture-only");
            Assert(Put(history,v,c,decorated) && !Note(history).Contains("fixture-only"),"Alert content in summary.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.GameId+="x",x=>x.Meta.LoadId+="x",x=>x.Meta.EmpireGuid++,x=>x.Meta.EmpireIndex=0,
                x=>x.Meta.Turn=57,x=>x.Meta.IsAlive=false,x=>x.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc,
                x=>x.Meta.SandboxFrame=24,x=>x.Meta.SeatObservationSequence=31,x=>x.Meta.WorldWidth++,
                x=>x.UnavailableSections.Add("Domain9.Military")})
            {
                var next=View(true);change(next);
                Assert(Note(history,next)=="","Cross-seat, load or time reminder.");
            }
            var current=View(true);string[] other=["a","b","c","d","e"];
            var merged=history.Opening(other[..4],current,2,56);
            Assert(Note(new BattlePreviewIssues())=="" && history.Opening(null,View(true,1),1,56)==null &&
                ReferenceEquals(other,history.Opening(other,current,2,56)) && merged is {Count:5} &&
                merged.Take(4).SequenceEqual(other[..4]) && ReferenceEquals(merged,history.Opening(merged,current,2,56)),
                "Mixed runs, overwritten errors or duplicate reminder.");
        });
        run("Preview276 active wrapper, concurrent options and later recheck",()=>
        {
            var v=View();v.Military.ActiveBattles.Add(new(){BattleGuid=40999});
            var c=Call(false,500);var d=Call(false,500,2,"second");
            var fail=Read(v,c,Reply(v,false)).PrependReadAlert("alert-only");
            var ok=Read(v,d,Reply(v,false,true));
            string a=EmpireTurnToolSession.FramePlayerPanel(c,v,fail.Feedback);
            string b=EmpireTurnToolSession.FramePlayerPanel(d,v,ok.Feedback);
            var history=new BattlePreviewIssues();
            Assert(a.StartsWith("[Player view T55 E2 F24]\n",StringComparison.Ordinal) &&
                !Put(history,v,c,fail) && !Put(history,v,d,ok),"Active header was optional.");
            string wrong=a.Replace("E2 F24","E1 F24",StringComparison.Ordinal);
            Assert(!history.Record(Ticket(v,c,fail,text:wrong),v,fail,wrong),"Cross-seat header.");
            Assert(history.Record(Ticket(v,c,fail,text:a),v,fail,a) &&
                history.Record(Ticket(v,d,ok,text:b),v,ok,b) &&
                Note(history).Contains("city center 0, army 1"),"Concurrent response erased an issue.");
            var same=Ticket(v,d,ok,10,b);same.Round=4;
            Assert(history.Record(same,v,ok,b) && !string.IsNullOrEmpty(Note(history)),"Same round erased an issue.");
            Assert(history.Record(Ticket(v,d,ok,11,b),v,ok,b) && Note(history)=="","Later verified read lost.");
        });
        run("Preview276 no cross-load, cross-seat or duplicate opening",()=>
        {
            var h=new BattlePreviewIssues();var v=View();var c=Call(false,500);var r=Read(v,c,Reply(v,false));
            var other=View(false,1);var city=Call(true,9501);
            Assert(Put(h,v,c,r) && Put(h,other,city,Read(other,city,Reply(other,true))),"Seat setup.");
            var next=View(true);
            Assert(Note(h).Contains("city center 0, army 1") &&
                h.Opening(null,View(true,1),1,56) is [var theirs] && theirs.Contains("city center 1, army 0"),
                "Mixed seat counters.");
            var reload=View();reload.Meta.LoadId="another";
            Assert(!Put(h,reload,c,Read(reload,c,Reply(reload,false,true)),10) &&
                Note(h).Contains("city center 0, army 1"),"Different load cleared a pair.");
            var once=h.Opening(null,next,2,56);
            Assert(once is {Count:1} && ReferenceEquals(once,h.Opening(once,next,2,56)),"Repeated opening.");
            var old=new ToolSessionContext(55,2,null!,null!,null!,null!);
            old.RecordToolOutcomeForRejectionFeedback(c.Name,r.TargetKey,false,r.ErrorCode,r.Feedback);
            var legacy=old.CollectTopUnrecoverableRejections();
            Assert(ReferenceEquals(legacy,h.Opening(legacy,next,2,56)) && Note(h)==once![0],
                "Duplicate actor-wide reminder or false settlement by text.");
            Assert(h.Opening([legacy[0].Replace("preview:33","preview:34",StringComparison.Ordinal)],next,2,56)
                is {Count:2},"Unrelated actor suppressed this reminder.");
            Assert(h.Opening(["unrelated"],next,2,56) is ["unrelated",_],"Other reminder lost.");
        });
        run("Preview276 distinct same-kind and bounded anonymous history",()=>
        {
            var v=View();var history=new BattlePreviewIssues();
            var sameId=new BattlePreviewIssues();var c1=Call(true,500);var c2=Call(false,500,id:"next");
            Assert(Put(sameId,v,c1,Read(v,c1,Reply(v,true))) && Put(sameId,v,c2,Read(v,c2,Reply(v,false))) &&
                Note(sameId).Contains("city center 1, army 1"),"Target kind lost.");
            for(int i=0;i<=BattlePreviewIssues.Limit;i++)
            {
                var c=Call(true,(ulong)(9501+i),id:"s"+i);
                Assert(Put(history,v,c,Read(v,c,Reply(v,true)),9+i),"City request missing.");
                if(i==1)Assert(Note(history).Contains("city center 2, army 0"),"Different cities collapsed.");
                if(i==BattlePreviewIssues.Limit-1)Assert(Note(history).Contains("city center 64, army 0"),"Premature cap.");
            }
            Assert(Note(history).Contains("history incomplete") && !Note(history).Contains("64"),"Unbounded or misleading count.");
        });
    }
}
