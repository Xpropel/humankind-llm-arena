using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Same typed bridge reply, real handler, menu and receipt factory as RunPreviewIssueChecks276.
    // These checks serialize a local message list. There is no provider request or game order.
    private static void RunPreviewIdentity282(Action<string,Action> run,Func<int,int,EmpireCompleteHumanView> live,
        Func<EmpireCompleteHumanView,DynamicToolPaletteSnapshot> menu,Func<DynamicToolPaletteSnapshot,string> description,
        Func<bool,ulong,int,string,bool?,LlmToolCall> call,Func<EmpireCompleteHumanView,bool,bool,BattlePreviewDto> reply,
        Func<EmpireCompleteHumanView,LlmToolCall,BattlePreviewDto,ToolProcessOutcome> read,
        Func<EmpireCompleteHumanView,LlmToolCall,ToolProcessOutcome,long,string?,ToolCallAuditLine> ticket)
    {
        const string code="BattlePreviewUnavailable";
        // Independent old wire text. Five platform line endings and two literal LFs.
        string nl=new StringBuilder().AppendLine().ToString();
        string old=
            "ERROR [BattlePreviewUnavailable]: Cannot confirm this route in the current player view."+nl+
            "- UnavailableReason=`ApproachUnavailable`. No combat verdict was returned." +nl+
            "- READ-ONLY: NO order was dispatched and no attack semantics were changed." +nl+
            "- Next steps: The current view establishes neither a route nor a blocker. Check the army position and target visibility."+ "\n"+
            "The requested approach has no visible result. Neither a path nor a blocker is established. "+
            "Destination options are requests only. No applied route settings were reported. "+
            "A direct preview requires adjacency. Route options cannot move the army. "+
            "Recheck current positions and visibility. Wait for a change before repeating this preview."+nl+
            "[DirectEngagementPreview] Status=NotAdjacent \u2014 Attacker is not adjacent to the target tile for a direct preview without movement. No order sent."+nl+
            "[ApproachRoutePreview] Status=Unavailable \u2014 EntireRouteVisible preserved; no fog path revealed."+ "\n"+
            "[BattleCreationEligibility] Visible=unknown@F? | Previewable=unknown | DirectOrderValid=unknown@F? | GoToOrderValid=unknown | PublicReason=ApproachUnavailable";
        static string Label(ulong army,int turns)=>
            FormattableString.Invariant($"\nRequest only. Own armyId={army}, requested maxTurns={turns}.");
        static string Hash(string body)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        static BattlePreviewRequestDto Query(EmpireCompleteHumanView v,LlmToolCall c,ulong army=33)=>
            InspectionAndMetaToolHandler.BuildBattlePreviewRequest(
                TurnToolCatalog.ParseArgumentsToStringMap(c.Name,c.ArgumentsJson),v,army).Request!;

        (LlmToolCall Call,ToolProcessOutcome Result,ToolCallAuditLine Ticket) Issue(
            EmpireCompleteHumanView v,ulong actor,int turns,string id,bool alternative=false)
        {
            var c=call(false,500,turns,id,null);
            var p=reply(v,false,false);
            if(actor==77){
                c.ArgumentsJson=c.ArgumentsJson.Replace("\"33\"","\"77\"",StringComparison.Ordinal);
                p.AttackerArmyGuid=77;p.AttackerTileIndex=4;
            }
            if(alternative){
                p.RequestStatus="Unavailable";
                p.ApproachFailureMessage="Synthetic internal detail must not appear.";
            }
            string raw=c.ArgumentsJson;
            var r=read(v,c,p);
            string body=old+Label(actor,turns);
            var t=ticket(v,c,r,9,null);
            Assert(c.ArgumentsJson==raw && !r.Succeeded && r.ErrorCode==code && r.AuditedActions.Count==0 &&
                r.Feedback==body && r.TargetKey=="battle_preview:"+actor &&
                r.PreviewIssue is {City:false,Resolved:false,Body:{} b} && b==ReadAlertBoundary.From(body) &&
                !t.Succeeded && t.ErrorCode==code && t.ReceiptId==null && t.OrderRows==0 && t.VerifiedActions==0 &&
                t.Observation==null && !t.PendingVerification && t.ArgumentsJson==raw && t.ToolCallId==id &&
                t.Delivery is {Schema:1} d && d.BodyChars==body.Length && d.BodySha256==Hash(body) &&
                d.InputFrame==v.Meta.SandboxFrame && d.ReturnedFrame==d.InputFrame &&
                d.InputObservation==v.Meta.SeatObservationSequence && d.ReturnedObservation==d.InputObservation &&
                d.InputCapturedAtUtc==v.Meta.CapturedAtUtc && d.ReturnedCapturedAtUtc==d.InputCapturedAtUtc &&
                d.HasFullBody(body) && !d.HasFullBody(old) && !JsonSerializer.Serialize(r).Contains("PreviewIssue"),
                "Identity missing inside the signed result, unexpected disclosure, or ticket drift.");
            return (c,r,t);
        }

        run("R282 original preview signature, no marker, and legacy options",()=>{
            var v=live(34,1);
            var legacy=call(false,500,3,"",null);
            var extra=call(false,500,3,"option",false);
            var r=read(v,legacy,reply(v,false,false));
            var s=read(v,extra,reply(v,false,false));
            var d=ticket(v,extra,s,9,null).Delivery!;
            Assert(old.Split('\n').Length==8 && !r.Succeeded && r.PreviewIssue==null && r.Feedback==old &&
                !s.Succeeded && s.Feedback==old && d.BodyChars==old.Length && d.BodySha256==Hash(old) &&
                d==ticket(v,legacy,r,9,null).Delivery && d.HasFullBody(old) &&
                d.HasFullBody(old+Label(33,3)) && d.BodyChars!=(old+Label(33,3)).Length,
                "Legacy proof changed, or a signed prefix was misread as covering appended characters.");
            var blank=new ToolProcessOutcome(false,old+Label(33,3),[],v,code,extra.Name+":33");
            Assert(!new BattlePreviewIssues().Record(ticket(v,extra,blank,9,null),v,blank,blank.Feedback,1),
                "Quoted request identity created a marker.");
        });
        run("R282 same visible pair and different horizons retain the exact old eight lines",()=>{
            var v=live(34,2);
            var a=Issue(v,33,1,"short");var b=Issue(v,33,3,"long");
            var repeat=Issue(v,33,3,"same",true);
            var middle=Issue(v,33,2,"middle");
            var same=Issue(v,33,3,"repeat");
            Assert(same.Result.Feedback==b.Result.Feedback && same.Ticket.Delivery==b.Ticket.Delivery &&
                !new BattlePreviewIssues().Record(same.Ticket,v,b.Result,b.Result.Feedback,1),
                "Same text from another call authenticated an unrelated read.");
            var pair=new BattlePreviewIssues();
            Assert(pair.Record(a.Ticket,v,a.Result,a.Result.Feedback,1) &&
                pair.Record(b.Ticket,v,b.Result,b.Result.Feedback,2),"Same pair could not retain separate signed slots.");
            List<LlmChatMessage> rows=[new(){Role="assistant",ToolCalls=[a.Call,b.Call]},
                new(){Role="tool",Name=a.Call.Name,ToolCallId=a.Call.Id,Content=a.Result.Feedback},
                new(){Role="tool",Name=b.Call.Name,ToolCallId=b.Call.Id,Content=b.Result.Feedback}];
            EmpireTurnToolSession.ReportRemainingResponses(rows,v,2,v.Meta.Turn,5,80,false);
            Assert(rows[2].HostClock!=null && pair.NextMenu(menu(v),v,rows,2,v.Meta.Turn,5,80)==null,
                "A repeated actor in one batch became two historical actors.");
            Assert(a.Result.Feedback!=b.Result.Feedback && b.Result.Feedback!=middle.Result.Feedback &&
                a.Ticket.Delivery!.BodyChars==b.Ticket.Delivery!.BodyChars &&
                a.Ticket.Delivery!.BodySha256!=b.Ticket.Delivery!.BodySha256 &&
                !a.Ticket.Delivery!.HasFullBody(b.Result.Feedback) && b.Ticket.Delivery==repeat.Ticket.Delivery &&
                a.Result.PreviewIssue!.Pair==b.Result.PreviewIssue!.Pair &&
                a.Result.PreviewIssue!.Call!=b.Result.PreviewIssue!.Call &&
                !new BattlePreviewIssues().Record(a.Ticket,v,b.Result,b.Result.Feedback,1),
                "Horizon, hidden reply details, or request identity affected the wrong boundary.");
        });
        foreach(bool reverse in new[]{false,true})
        run("R282 one actor and horizon, two visible army targets, reversed "+reverse,()=>{
            const int seat=1;
            EmpireCompleteHumanView Both(int frame)
            {
                var x=live(frame,seat);
                x.Map.ExploredHexTiles.Add(new(){TileIndex=12,Column=0,Row=1,VisibilityState="LiveVisible"});
                x.Map.ExploredHexTiles.Add(new(){TileIndex=24,Column=0,Row=2,VisibilityState="LiveVisible",VisibleArmyGuid=501});
                x.Map.ExploredTileCount=x.Map.ExploredHexTiles.Count;
                x.Map.VisibleTileCount=x.Map.ExploredHexTiles.Count(cell=>cell.VisibilityState=="LiveVisible");
                x.Military.VisibleForeignArmies.Add(new(){OwnerEmpireIndex=2,ArmyGuid=501,TileIndex=24,Column=0,Row=2});
                x.Military.VisibleForeignArmyCount=x.Military.VisibleForeignArmiesTotalCount=2;
                return x;
            }
            BattlePreviewDto Answer(EmpireCompleteHumanView x,ulong target,bool ok)
            {
                var p=reply(x,false,ok);
                if(target==501){
                    p.DefenderGuid=501;p.BattleTileIndex=24;p.BattleColumn=0;p.BattleRow=2;
                    if(ok)p.AttackerPositionTileIndex=12;
                }
                return p;
            }
            var v=Both(34);
            var next=live(60,seat);
            next.Meta.Turn=v.Meta.Turn+1;
            string Note(BattlePreviewIssues h)=>h.Opening(null,next,seat,next.Meta.Turn)?.Single()??"";
            var a=Issue(v,33,3,"target-a");
            var c=call(false,501,3,"target-b",null);
            var r=read(v,c,Answer(v,501,false));
            var b=(Call:c,Result:r,Ticket:ticket(v,c,r,9,null));
            Assert(!r.Succeeded && r.ErrorCode==code && r.AuditedActions.Count==0 &&
                b.Ticket is {OrderRows:0,VerifiedActions:0,PendingVerification:false,ReceiptId:null,Observation:null} &&
                a.Result.Feedback==r.Feedback && a.Ticket.TargetKey==b.Ticket.TargetKey &&
                a.Ticket.Delivery==b.Ticket.Delivery && b.Ticket.Delivery!.HasFullBody(a.Result.Feedback) &&
                a.Result.PreviewIssue is {Resolved:false,City:false,Contact:not null} firstMark &&
                r.PreviewIssue is {Resolved:false,City:false,Contact:not null} secondMark &&
                firstMark.Pair!=secondMark.Pair && firstMark.Contact!=secondMark.Contact &&
                firstMark.Call!=secondMark.Call && firstMark.Query!=secondMark.Query,
                "Equal request labels must retain separate private selectors.");
            var ctx=new ToolSessionContext(v.Meta.Turn,seat,new(),null!,null!,null!){CurrentRoundIndex=4};
            var asked=Query(v,c);
            var stamp=BattlePreviewIssues.Capture(ctx,c,v,asked);
            Assert(stamp!=null && BattlePreviewIssues.Bind(stamp,ctx,c,v,asked,Answer(v,500,false))==null,
                "A response for the first army was accepted for the second selector.");
            var wrongArgs=ticket(v,a.Call,a.Result,9,null);
            wrongArgs.ArgumentsJson=b.Call.ArgumentsJson;
            var wrongId=ticket(v,b.Call,b.Result,9,null);
            wrongId.ToolCallId=a.Call.Id;
            var rejected=new BattlePreviewIssues();
            Assert(!rejected.Record(a.Ticket,v,b.Result,r.Feedback,1) &&
                !rejected.Record(b.Ticket,v,a.Result,a.Result.Feedback,2) &&
                !rejected.Record(wrongArgs,v,a.Result,a.Result.Feedback,1) &&
                !rejected.Record(wrongId,v,b.Result,r.Feedback,2) && Note(rejected)=="",
                "Matching text authenticated another call or changed selector.");
            var pair=new[]{a,b};
            if(reverse)Array.Reverse(pair);
            var history=new BattlePreviewIssues();
            foreach(int count in new[]{1,2}){
                var h=count==1?new BattlePreviewIssues():history;
                var calls=pair.Take(count).Select(s=>s.Call).ToList();
                List<LlmChatMessage> rows=[new(){Role="assistant",ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(calls)}];
                for(int i=0;i<count;i++){
                    var s=pair[i];
                    Assert(h.Record(s.Ticket,v,s.Result,s.Result.Feedback,i+1),"Failed to bind a legitimate slot.");
                    rows.Add(new(){Role="tool",Name=s.Call.Name,ToolCallId=s.Call.Id,Content=s.Result.Feedback});
                }
                EmpireTurnToolSession.ReportRemainingResponses(rows,v,seat,v.Meta.Turn,5,80,false);
                var hint=h.NextMenu(menu(v),v,rows,seat,v.Meta.Turn,5,80);
                Assert(rows[^1].HostClock!=null && (count==1
                    ? hint!=null && description(hint).Contains("own army IDs 33.")
                    : hint==null),"Single-target cue lost or repeated actor conflated.");
            }
            string pending=Note(history);
            Assert(pending.Contains("city center 0, army 2") && !pending.Contains("500") && !pending.Contains("501"),
                "Unexpected cross-target merge or target disclosure.");
            void Confirm(ulong target,int seq)
            {
                var current=seq==9?v:Both(34+seq-9);
                var q=call(false,target,3,"confirmed-"+seq,null);
                var result=read(current,q,Answer(current,target,true));
                Assert(result.Succeeded && result.AuditedActions.Count==0 && result.PreviewIssue is {Resolved:true} issued &&
                    issued.Pair==(target==500?a.Result:r).PreviewIssue!.Pair &&
                    history.Record(ticket(current,q,result,seq,null),current,result,result.Feedback,seq==9?3:1),
                    "Expected a later visible preview for the selected pair.");
            }
            ulong selected=reverse?501UL:500UL;
            Confirm(selected,9);
            Assert(Note(history)==pending,"Same-batch success cleared a failure.");
            Confirm(selected,10);
            string remaining=Note(history);
            Assert(remaining.Contains("city center 0, army 1"),"A later preview failed to clear exactly one pair.");
            Confirm(selected,11);
            Assert(Note(history)==remaining,"A second confirmation cleared the other target.");
            Confirm(reverse?500UL:501UL,12);
            Assert(Note(history)=="","Second target was not cleared by its own later success.");
        });
        foreach(var (left,right) in new[]{(3,3),(2,2),(1,3)})
        foreach(bool swapped in new[]{false,true})
        foreach(bool withReads in left==2?new[]{false,true}:new[]{false})
        run("R288 two actors "+left+" and "+right+" reverse slots "+swapped+" with earlier reads "+withReads,()=>{
            var v=live(withReads?111:34,swapped?1:2);int e=v.Meta.EmpireIndex;
            var h=new BattlePreviewIssues();
            var pair=new[]{Issue(v,33,left,"actor-left"),Issue(v,77,right,"actor-right")};
            if(swapped)Array.Reverse(pair);
            // Earlier range and path reads have separate horizons and clocks.
            var calls=new List<LlmToolCall>();
            if(withReads){
                foreach(var id in new[]{"33","77"})
                    calls.Add(new(){Name="view_panel",Id="range-"+id,ArgumentsJson=JsonSerializer.Serialize(
                        new{tab="military",targetId="range:"+id+":1"})});
                foreach(var id in new[]{"33","77"})
                    calls.Add(new(){Name="map_route",Id="map-"+id,ArgumentsJson=JsonSerializer.Serialize(
                        new{armyId=id,x=1,y=0,maxTurns=3,acceptHostileAtDestination=true})});
            }
            int prefix=calls.Count;
            calls.AddRange(pair.Select(s=>s.Call));
            List<LlmChatMessage> rows=[new(){Role="system",Content="S"},new(){Role="user",Content="U"},
                new(){Role="assistant",ReasoningContent="",ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(calls)}];
            foreach(var c in calls.Take(prefix)){
                rows.Add(new(){Role="tool",ToolCallId=c.Id,Name=c.Name,Content=c.Name=="view_panel"
                    ? "Army and battle controls F111. Range result F114.":"Search horizon 3 turn(s). No order sent."});
            }
            for(int i=0;i<pair.Length;i++){
                var s=pair[i];
                string wire=EmpireTurnToolSession.FramePlayerPanel(s.Call,v,s.Result.Feedback);
                Assert(h.Record(s.Ticket,v,s.Result,wire,prefix+i+1) && !pair[1-i].Ticket.Delivery!.HasFullBody(wire),
                    "Equal legacy bodies were accepted in the wrong signed slot.");
                rows.Add(new(){Role="tool",ToolCallId=s.Call.Id,Name=s.Call.Name,Content=wire});
            }
            EmpireTurnToolSession.ReportRemainingResponses(rows,v,e,v.Meta.Turn,5,80,false);
            string clock=$"\n\n[T{v.Meta.Turn} E{e} turn response 5/80] 76 response(s) left including this one.";
            var palette=menu(v);
            var next=h.NextMenu(palette,v,rows,e,v.Meta.Turn,5,80);
            string actors=swapped?"77, 33":"33, 77";
            Assert(next!=null && description(next).Contains("own army IDs "+actors+".") &&
                !description(next).Contains("500") && rows[3+prefix].HostClock==null &&
                rows[4+prefix].HostClock?.At==pair[1].Result.Feedback.Length+2,"Menu or last-slot clock drift.");
            var xs=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
            using var payload=JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                xs,rows,false,next!.OpenAiTools,"auto",true));
            var m=payload.RootElement.GetProperty("messages");
            var echo=m[2].GetProperty("tool_calls");
            Assert(m.GetArrayLength()==5+prefix && echo.GetArrayLength()==2+prefix,"Wire rows not conserved.");
            var sentMenu=payload.RootElement.GetProperty("tools")[1].GetProperty("function").GetProperty("parameters")
                .GetProperty("properties").GetProperty("maxTurns").GetProperty("description").GetString()!;
            var hint=sentMenu[description(palette).Length..];
            string horizons=swapped?$"77={right}, 33={left}":$"33={left}, 77={right}";
            Assert(sentMenu==description(next) && hint.Length<=300 && hint.Contains("Requested maxTurns by army "+horizons+".") &&
                (!withReads || hint.Contains("Past preview input T"+v.Meta.Turn+" R4 F111.") &&
                    !hint.Contains("F114") && !hint.Contains("Search horizon") && !hint.Contains("check military")) &&
                hint.Contains("NotAdjacent") && hint.Contains("No blocker confirmed") &&
                hint.Contains("range:<armyId>:1") && hint.Contains("map_route") &&
                !hint.Contains("targetArmyId") && !hint.Contains("500") && !description(palette).Contains("Past preview"),
                "Paired preview guidance lost the requested horizons or leaked a hidden target.");
            for(int i=0;i<pair.Length;i++){
                var s=pair[i];var f=echo[prefix+i].GetProperty("function");var tool=m[3+prefix+i];
                string sent=tool.GetProperty("content").GetString()!;
                Assert(echo[prefix+i].GetProperty("index").GetInt32()==prefix+i && echo[prefix+i].GetProperty("id").GetString()==s.Call.Id &&
                    f.GetProperty("name").GetString()==s.Call.Name && f.GetProperty("arguments").GetString()==s.Call.ArgumentsJson &&
                    tool.GetProperty("role").GetString()=="tool" && tool.GetProperty("tool_call_id").GetString()==s.Call.Id &&
                    sent==s.Result.Feedback+(i==1?clock:"") && s.Ticket.Delivery!.HasFullBody(sent),
                    "Next request lost the signed identity or exchanged actor slots.");
            }
            string saved=rows[3+prefix].Content!;
            rows[3+prefix].Content=saved.Replace("requested maxTurns=", "requested maxTurns=0",StringComparison.Ordinal);
            Assert(h.NextMenu(palette,v,rows,e,v.Meta.Turn,5,80)==null,"Altered request horizon preserved the menu.");
            rows[3+prefix].Content=pair[1].Result.Feedback;rows[4+prefix].Content=pair[0].Result.Feedback+clock;
            Assert(h.NextMenu(palette,v,rows,e,v.Meta.Turn,5,80)==null,"A swapped body preserved eligibility.");
            rows[3+prefix].Content=old;rows[4+prefix].Content=old+clock;
            Assert(h.NextMenu(palette,v,rows,e,v.Meta.Turn,5,80)==null,"Removing the identity preserved the menu.");
        });

        // Mutate one component between Capture and Bind. A fresh, internally consistent
        // second observation cannot stand in for the missing or different issuing read.
        void Probe(string mode)
        {
            var v=live(34,1);
            var c=call(false,500,3,"bound",mode=="option"?false:null);
            var ctx=new ToolSessionContext(v.Meta.Turn,v.Meta.EmpireIndex,new(),null!,null!,null!){CurrentRoundIndex=4};
            var q=Query(v,c);
            var p=reply(v,false,false);
            var own=v.Military.OwnArmies[0];var foe=v.Military.VisibleForeignArmies[0];
            var cell=v.Map.ExploredHexTiles[2];
            if(mode=="prior-fog")cell.VisibilityState="ExploredFogged";
            if(mode=="prior-missing")own.OwnCondition!.OwnRosterVerified=false;
            if(mode=="numeric-id")c.ArgumentsJson=c.ArgumentsJson.Replace("\"33\"","33",StringComparison.Ordinal);
            if(mode=="string-turn")c.ArgumentsJson=c.ArgumentsJson.Replace(":3}",":\"3\"}",StringComparison.Ordinal);
            if(mode=="duplicate-key")c.ArgumentsJson=c.ArgumentsJson[..^1]+",\"maxTurns\":3}";
            if(mode=="leading-zero")c.ArgumentsJson=c.ArgumentsJson.Replace("\"33\"","\"033\"",StringComparison.Ordinal);
            if(mode=="escaped-key")c.ArgumentsJson=c.ArgumentsJson.Replace("armyId","army\\u0049d",StringComparison.Ordinal);
            if(mode=="long-wire")c.ArgumentsJson+=new string(' ',513);
            var mark=BattlePreviewIssues.Capture(ctx,c,v,q);
            if(mode=="no-mark")mark=null;
            if(mode=="wrong-mark")mark=mark! with {Call="unbound"};
            var issued=BattlePreviewIssues.RequestStamp.Capture(mark,ctx,c,v,q);
            if(mode=="no-stamp")issued=null;
            if(mode=="prior-fog")cell.VisibilityState="LiveVisible";
            if(mode=="prior-missing")own.OwnCondition!.OwnRosterVerified=true;
            string text=old,error=code;
            switch(mode)
            {
                case "reply-detail":p.RequestStatus="Unavailable";p.ApproachFailureMessage="Internal";break;
                case "round":ctx.CurrentRoundIndex++;break;
                case "closed":ctx.AfterReady=true;break;
                case "stale":ctx.MarkRefreshFailed();break;
                case "seat":ctx=new(v.Meta.Turn,0,new(),null!,null!,null!){CurrentRoundIndex=4};break;
                case "owner":own.OwnerEmpireIndex=0;break;
                case "other-id":c.Id+="x";break;
                case "args":c.ArgumentsJson+=" ";break;
                case "horizon":c=call(false,500,1,c.Id,null);q=Query(v,c);break;
                case "request":q.Approach.MaxTurns=1;break;
                case "other-game":v.Meta.GameId+="x";p.GameId=q.ExpectedGameId=v.Meta.GameId;break;
                case "other-load":v.Meta.LoadId+="x";p.LoadId=q.ExpectedLoadId=v.Meta.LoadId;break;
                case "turn":v.Meta.Turn++;p.Turn=q.ExpectedTurn=v.Meta.Turn;break;
                case "frame":v.Meta.SandboxFrame++;break;
                case "observation":v.Meta.SeatObservationSequence++;break;
                case "global":v.Meta.ObservationSequence=91;break;
                case "utc":v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1);break;
                case "partial":v.UnavailableSections.Add("Domain9.Military");break;
                case "active":v.Military.ActiveBattles.Add(new(){BattleGuid=41});break;
                case "locked":own.IsLocked=true;break;
                case "retreat":own.IsRetreating=true;break;
                case "roster":own.Units[0].UnitGuid=912;break;
                case "incomplete":own.UnitsTotalCount++;break;
                case "own-marker":v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;break;
                case "enemy-marker":cell.VisibleArmyGuid=0;break;
                case "different-owner":p.DefenderEmpireIndex=foe.OwnerEmpireIndex=0;break;
                case "different-actor":p.AttackerArmyGuid=77;p.AttackerTileIndex=4;break;
                case "different-origin":p.AttackerTileIndex++;break;
                case "other-selector":p.TargetSelector="targetCityId";break;
                case "hidden":cell.VisibilityState="ExploredFogged";break;
                case "invisible":foe.IsInvisible=true;break;
                case "duplicate-contact":v.Military.VisibleForeignArmies.Add(foe);break;
                case "moved-contact":
                    cell.VisibleArmyGuid=0;v.Map.ExploredHexTiles[1].VisibleArmyGuid=foe.ArmyGuid;
                    foe.TileIndex=1;foe.Column=1;p.BattleColumn=p.BattleTileIndex=1;
                    break;
                case "late-cell":p.BattleColumn++;break;
                case "city-field":p.DefenderSettlementGuid=9;break;
                case "result-frame":p.ResultFrame=v.Meta.SandboxFrame;break;
                case "engine-invalid":p.EngineValid=false;break;
                case "other-verdict":p.DirectEngineValid=true;break;
                case "ended":p.IsFinished=true;break;
                case "path":p.PathResultStatus="Fail";break;
                case "approach":p.ApproachStatus=FieldApproachStatus.NoPath;break;
                case "adjacent":p.AttackerIsAdjacent=true;break;
                case "effective":p.EffectiveApproach=new(){MaxTurns=3};break;
                case "map":p.BattleAreaTileIndices.Add(3);break;
                case "warning":p.Warnings.Add("unrelated");break;
                case "message":p.Message+="X";break;
                case "reply-seat":p.ViewerEmpireIndex++;break;
                case "ready":v.Meta.IsReady=true;break;
                case "battle-index":own.NativeBattleIndex=0;break;
                case "visible-no-origin":v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                case "spurious-forecast":p.IncludeInstantForecast=true;break;
                case "reveal-count":p.BattleAreaTileCount=1;break;
                case "echo-identical":p.ApproachFailureMessage=p.Message;break;
                case "direct-message":p.DirectPreviewMessage+="X";break;
                case "wrong-code":error="BattlePreviewNotAdjacent";break;
                case "signed-edit":text="X"+text[1..];break;
                case "signed-trim":text=text[..^1];break;
                case "signed-repeat":text+=Label(33,3);break;
                case "signed-other":text+=Label(77,1);break;
            }
            var bound=BattlePreviewIssues.Bind(mark,ctx,c,v,q,p);
            if(mode is "no-mark" or "wrong-mark" or "horizon" or "other-id" or "args" or "other-game" or "other-load" or "turn")
                bound=BattlePreviewIssues.Bind(BattlePreviewIssues.Capture(ctx,c,v,q),ctx,c,v,q,p);
            if(mode=="not-bound")bound=null;
            if(mode=="capture-only")bound=mark;
            if(mode=="fabricated-contact")bound=bound! with {Contact="altered"};
            if(mode=="recorded")bound=bound! with {Body=ReadAlertBoundary.From(old)};
            if(mode=="resolved")bound=bound! with {Resolved=true};
            string output=BattlePreviewIssues.RequestIdentity(issued,bound,ctx,c,v,q,p,error,text);
            string expected=mode is "original" or "reply-detail" or "echo-identical" ? old+Label(33,3) : text;
            Assert(output==expected,"Request identity boundary failed "+mode);
        }
        foreach(string mode in new[]{
            "original","option","prior-fog","prior-missing","numeric-id","string-turn","duplicate-key",
            "leading-zero","escaped-key","long-wire","no-mark","wrong-mark","no-stamp","reply-detail",
            "round","closed","stale","seat","owner","other-id","args","horizon","request","other-game",
            "other-load","turn","frame","observation","global","utc","partial","active","locked","retreat",
            "roster","incomplete","own-marker","enemy-marker","different-owner","different-actor",
            "different-origin","other-selector","hidden","invisible","duplicate-contact","moved-contact",
            "late-cell","city-field","result-frame","engine-invalid","other-verdict","ended","path",
            "approach","adjacent","effective","map","warning","message","reply-seat","ready","battle-index",
            "visible-no-origin","spurious-forecast","reveal-count","echo-identical","direct-message",
            "wrong-code","signed-edit","signed-trim","signed-repeat","signed-other","not-bound",
            "capture-only","fabricated-contact","recorded","resolved"})
            run("R282 preview identity "+mode,()=>Probe(mode));
    }
}
