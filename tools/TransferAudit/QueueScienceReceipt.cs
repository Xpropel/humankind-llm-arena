using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only an authenticated following request can bind these figures.
    // Numeric values are compared against the selected view, not a later revision.
    static bool SameScienceResult(J d,J o,J m,int turn,int seat,int frame)
    {
        return m.I("SandboxFrame")==frame && m.I("Turn")==turn && m.I("EmpireIndex")==seat &&
            m.I("SeatObservationSequence")>0 && d.I("ReturnedFrame")==frame && o.I("ReturnedFrame")==frame &&
            d.I("ReturnedObservation")==m.I("SeatObservationSequence") && d.I("Schema")==1 &&
            Stamp(d,"ReturnedCapturedAtUtc") is {} end && end==Stamp(m,"CapturedAtUtc") &&
            o.I("Turn")==turn && o.I("EmpireIndex")==seat && o.S("GameId")==m.S("GameId") && o.S("LoadId")==m.S("LoadId") &&
            !string.IsNullOrEmpty(m.S("GameId")) && !string.IsNullOrEmpty(m.S("LoadId")) &&
            HasRows(o.P("Returned"),"UnavailableSections") && !o.P("Returned").List("UnavailableSections").Any();
    }

    static bool IssuedHead(string body,string reply,string key,decimal before,decimal after,decimal cost)
    {
        const string title="ResearchProgress=@";
        if(!MemoryName(key) || before<0 || before>=after || after>=cost ||
            body.Split("ResearchProgress=").Length!=2 || body.Split("SUCCESS: ").Length!=2 ||
            reply.Contains('\r') || reply.Contains("TechsCompleted=") || reply.Contains("ScienceStock="))return false;
        var line=reply.Split('\n')[0];
        string tag=title.Replace('@',(char)96);
        const string section=" | Observed changes during movement [";
        int i=line.IndexOf(tag,StringComparison.Ordinal),start=line.IndexOf(section,StringComparison.Ordinal);
        if(!line.StartsWith("SUCCESS: Army ",StringComparison.Ordinal) || start<0 ||
            i<start+section.Length || i!=start+section.Length && !line[..i].EndsWith(", ",StringComparison.Ordinal) ||
            line.AsSpan(start,i-start).Contains("]",StringComparison.Ordinal))return false;
        string token="@"+key+"@";
        string tail=(" "+SciText(before)+"->"+SciText(after)+"/"+SciText(cost)+"@").Replace('@',(char)96);
        token=token.Replace('@',(char)96);
        int j=line.IndexOf(tail,i+tag.Length,StringComparison.Ordinal);
        if(j<=i+tag.Length || line.Split(tail).Length!=2 || body.Split(token).Length!=2 ||
            !(line[(j+tail.Length)..].StartsWith("]",StringComparison.Ordinal) ||
              line[(j+tail.Length)..].StartsWith(", ",StringComparison.Ordinal)))return false;
        string label=line[(i+tag.Length)..j];
        if(label==token)return true;
        string suffix=" ("+token+")";
        if(!label.EndsWith(suffix,StringComparison.Ordinal))return false;
        string name=label[..^suffix.Length];
        return name.Length is >=1 and <=120 && name.Trim()==name && char.IsAsciiLetter(name[0]) &&
            name.All(c=>char.IsAsciiLetter(c) || c is ' ' or '-' or '\'' or '.');
    }

    static decimal? PrintedMoveScience(ActionWitness w,J tool,SimulationWitness a,SimulationWitness b)
    {
        var meta=w.Before.P("Meta");int first=meta.I("SandboxFrame");
        if(w.Order!="OrderGoTo" || w.Kind!="move_army" || !DraftCancellationClock(tool,w.Before,w.After) ||
            !WitnessPair(a,b,w.T,w.Seat,first,w.Frame) || !MoveSelection(w.Args,w.Parameters,a.Width,a.Height) ||
            !PositiveId(meta.P("EmpireGuid").Value()) || !SameData(meta.P("EmpireGuid"),w.After.At("Meta.EmpireGuid")) ||
            !meta.B("IsAlive") || meta.P("WorldSeed").Known() || !w.After.P("Meta").B("IsAlive") ||
            w.After.At("Meta.WorldSeed").Known() ||
            Stamp(meta,"CapturedAtUtc") is not {} captured || !(Stamp(b.Snapshot,"BeganUtc")>captured) ||
            !ResearchList(a.Actual.P("Science"),a.Scale,out var prior) ||
            !ResearchList(b.Actual.P("Science"),b.Scale,out var final) || prior.Length!=final.Length ||
            ReadResearchBook(w.Before,a.Actual,w.T,w.Seat,first,a.Scale).State!="Match" ||
            ReadResearchBook(w.After,b.Actual,w.T,w.Seat,w.Frame,b.Scale).State!="Match" ||
            OrderedState(w.Before,w.T,w.Seat,"") is not {} start || OrderedState(w.After,w.T,w.Seat,"") is not {} end ||
            !SameScience(a.Actual.P("Science"),start.Rows,w.Before.P("Technology"),w.Seat,a.Scale) ||
            !SameScience(b.Actual.P("Science"),end.Rows,w.After.P("Technology"),w.Seat,b.Scale) ||
            a.Actual.At("Science.Stock").D()!=b.Actual.At("Science.Stock").D() ||
            w.Before.At("Technology.CompletedCount").D()!=w.After.At("Technology.CompletedCount").D() ||
            prior.Where((row,i)=>row.I("Index")!=final[i].I("Index") || row.S("Definition")!=final[i].S("Definition") ||
                row.I("EraIndex")!=final[i].I("EraIndex") || row.I("Cost")!=final[i].I("Cost") ||
                i>0 && row.I("Invested")!=final[i].I("Invested")).Any())return null;
        var proof=tool.P("Delivery");var trace=proof.P("March");
        var reply=proof.P("OrderText").Known()?BoundOrderBody(w,tool):w.Body;
        if(reply==null || reply!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
            proof.I("MovePairVersion")!=1 || !MarchBody(w,tool,trace) || trace.I("Target")!=trace.List("Positions").Last().I("Tile") ||
            !reply.Split('\n')[0].StartsWith("SUCCESS: Army @".Replace('@',(char)96)+w.Parameters.S("armyGuid")+(char)96+" now at ",StringComparison.Ordinal))return null;
        decimal old=prior[0].I("Invested")/(decimal)a.Scale;
        return IssuedHead(w.Body,reply,final[0].S("Definition"),old,final[0].I("Invested")/(decimal)b.Scale,
            final[0].I("Cost")/(decimal)b.Scale)?old:null;
    }

    void NoteQueueRecipient(ActionWitness w,J tool,TargetAssessment proof,int count,Check[] facts,ScienceChild? step)
    {
        if(w.Kind=="move_technology" && count==1 && step!=null)RememberResearchOrder(w,tool,proof,step);
        bool move=w.Kind=="move_army";
        if(proof.State!="Match" || proof.Pre==null || proof.Post==null || w.Delivery!=null ||
            !directByView.TryGetValue(proof.Pre,out var left) || !directByView.TryGetValue(proof.Post,out var right) ||
            !WitnessPair(left,right,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            left.NativeSha256!=proof.NativeBefore || right.NativeSha256!=proof.NativeAfter ||
            queueCrosschecks.Where(x=>x.View.Same(proof.Post)).Take(2).ToArray() is not [var note] ||
            !(move?transitEchoes:researchReceivers).TryGetValue(tool,out var received) || !received.Immediate ||
            received.Round!=w.Round+1 || received.Issued!=tool.I("ProviderCallSequence") || received.Received<=received.Issued ||
            received.Issued<=0 || received.Tools<=0 || !transitProviders.Contains(received.Issued) ||
            received.ActionSha!=Digest(tool.S("ToolCallId")) || received.ReceiptSha!=Digest(tool.S("ReceiptId")) ||
            !UniqueKeys(tool) || !tool.B("Succeeded") || tool.S("ToolCallId")=="" || tool.S("ReceiptId")=="" ||
            tool.S("ToolName")!=(move?"move_army":"research_queue") || tool.I("EmpireIndex")!=w.Seat ||
            tool.I("Turn")!=w.T || tool.I("Round")!=w.Round || tool.I("OrderRows")!=count || count<1 ||
            tool.I("VerifiedActions")!=count || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            w.Primary.S("ActionId")=="" || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
            VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            !SameScienceResult(tool.P("Delivery"),tool.P("Observation"),w.After.P("Meta"),w.T,w.Seat,w.Frame) ||
            facts.Any(x=>x.Stage is "OrderReceipt" or "ExecutionPair" or "ActionFrames" or "FeedbackFacts" && x.Status!="Match"))return;
        var ids=tool.P("Observation").List("ActionIds").Select(x=>x.Value()).ToArray();
        if(ids.Length!=count || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count()!=count ||
            ids[^1]!=w.Primary.S("ActionId") || !QueueRecipientId(w,tool,proof,count,step))return;
        int items;string channel;decimal? early=null;
        if(move){
            if(count!=1 || PrintedMoveScience(w,tool,left,right) is not decimal prior)return;
            early=prior;channel="MoveHeadOnly";items=1;
        }else{
            var t=w.After.P("Technology");
            if(w.Kind is not ("move_technology" or "enqueue_technology") ||
                !PrintedResearch(t,t.List("Queue").ToArray(),w.Body,out var length,out var paid) ||
                length!=note.DepartmentCount || paid!=note.DepartmentHead)return;
            if(w.Kind=="enqueue_technology"){
                var final=scienceReceipts.Where(x=>x.PlayerViewSha256.Same(note.View)).Take(2).ToArray();
                if(final is not [var one] || one.Status!="Match" || one.Accepted!=count || one.BodySha256!=Digest(w.Body) ||
                    one.SimulationSha256!=note.Native || one.DisplayedInvestment!=paid || one.DisplayedCount!=length)return;
                channel="FinalEnqueueQueue";
            }else{
                if(count!=1 || proof.Evidence!="ExactResearchPosition" || !DraftCancellationClock(tool,w.Before,w.After) ||
                    CheckSelection(w)==null || !new[]{"SelectedChange","OrderConfirmation","RemainingSlots"}.All(k=>
                       facts.Count(x=>x.Stage=="FeedbackFacts" && x.Key==w.Kind+"."+k && x.Frame==w.Frame && x.Status=="Match")==1))return;
                channel="ReorderedQueue";
            }
            items=note.DepartmentCount;
        }
        if(!queueReadings.TryGetValue(note.View,out var found))queueReadings[note.View]=found=[];
        found.Add(new(channel,received.Issued,received.Received,items,note.DepartmentHead,note.Cost,early));
    }

    object QueueCrosscheckReport(){
        var rows=queueCrosschecks.Select(x=>{
            QueueReceipt? delivered=queueReadings.TryGetValue(x.View,out var kept) && kept is [var one] &&
                transitProviders.Contains(one.Received)?one:null;
            return new{x.Turn,x.Seat,x.Frame,x.Revision,x.Observation,x.Findings,x.Relation,x.ProjectedCount,x.DepartmentCount,
                PlayerViewSha256=x.View,SimulationSha256=x.Native,
                x.EqualPrefix,x.Moved,x.ProjectedHead,x.DepartmentHead,x.Cost,x.Updated,x.BookUpdated,x.Later,
                SameViewReceipt=delivered};
        }).ToArray();
        return new{DiagnosticOnly=true,
            Scope="Verified same-seat department, catalog and player readings. Later samples only describe the projection. An empty receipt means no proof under this rule. No attribution.",
            Eligible=discrepancies.Count(x=>x.Stage=="NativeQueue" && x.Field.StartsWith("Tech",StringComparison.Ordinal)),
            Bound=rows.Sum(x=>x.Findings),Observations=rows.Length,Receipts=rows.Count(x=>x.SameViewReceipt!=null),Rows=rows};
    }
}
