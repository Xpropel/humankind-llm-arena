using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    private void CheckQueue(ActionWitness w,J pre,J post,int position,int length,string batch,int confirmed)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Fact(string key,bool ok)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,"yes",ok?"yes":"no");
        void Reply(string key,string expected,string shown)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,expected,shown,delivery);
        int i=position+1;
        bool research=kind=="enqueue_technology";
        bool removal=kind=="remove_construction";
        bool shared=kind=="participate_shared_project";
        int requestedCount=removal||shared?1:ReadRequested(arg,research).Length;
        bool proof=pre.I("ItemIndex")==i && post.I("ItemIndex")==i && pre.I("BatchTotal")==requestedCount &&
            length>0 && (requestedCount==length || requestedCount>length && provenSplits.Contains((t,e,batch))) &&
            post.I("BatchTotal")==requestedCount && pre.S("BatchId")==batch && post.S("BatchId")==batch &&
            pre.S("NativeOrder")==order && post.S("NativeOrder")==order &&
            pre.S("Disposition")=="pre_action" && post.S("Disposition")=="confirmed";
        Fact("ItemBinding",proof);
        if(requestedCount>length)Reply("UnsubmittedTail","specific",deliveredSplits.Contains((t,e,batch))?"specific":"");
        bool top=shared || arg.S("op")=="top";
        bool intent=bool.TryParse(p.P("atTop").Value(),out var requestedTop)&&requestedTop==top &&
            arg.S("op") is "top" or "add";
        string wanted=p.S(research?"technologyName":"constructibleName");
        int requestedTile=-1;
        J[]? Entries(J v)
        {
            if(research){
                var d=v.P("Technology");
                if(!d.B("QueueObserved")||d.I("QueueViewerEmpireIndex")!=e||d.P("Queue").ValueKind!=JsonValueKind.Array)return null;
                return d.List("Queue").OrderBy(x=>x.I("QueueIndex")).ToArray();
            }
            var owners=v.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==p.P("settlementGuid").Value()).ToArray();
            if(owners.Length!=1 || owners[0].P("ConstructionQueue").ValueKind!=JsonValueKind.Array)return null;
            return owners[0].List("ConstructionQueue").OrderBy(x=>x.I("QueueIndex")).ToArray();
        }
        var initial=Entries(b);var final=Entries(f);
        if(research){
            var names=arg.List("techs").Select(a=>a.Value()).ToArray();
            if(names.Length==0)names=[arg.S("tech")];
            intent&=requestedCount==names.Length && position<names.Length && names[position]==wanted && !p.P("tileIndex").Known();
        }else if(shared){
            intent=position==0 && length==1 && SharedIntent(arg,p);
        }else if(removal){
            intent=arg.S("op")=="remove" && position==0 && length==1 && arg.I("index")>=0 &&
                arg.I("index").ToString()==p.S("constructionIndex") && p.S("settlementGuid")==arg.P("cityId").Value() &&
                p.S("settlementGuid")!="" && p.S("expectedQueue")!="";
        }else{
            var requested=arg.List("items").ToArray();
            if(requested.Length==0)requested=[arg];
            var row=position<requested.Length?requested[position]:default;
            string named=row.ValueKind==JsonValueKind.String?row.Value():row.S("item");
            intent&=p.P("settlementGuid").Value()==arg.P("cityId").Value() && requestedCount==requested.Length && named==wanted;
            if(row.P("x").Known() || row.P("y").Known()){
                int x=row.I("x"),y=row.I("y"),width=b.P("Meta").I("WorldWidth");
                requestedTile=width*y+x;
                intent&=x>=0 && y>=0 && x<width && y<b.P("Meta").I("WorldHeight") && requestedTile.ToString()==p.P("tileIndex").Value();
            }else intent&=!p.P("tileIndex").Known();
        }
        Fact("Intent",intent && (removal || wanted!=""));
        bool Present(J[]? a)=>a!=null && a.Select((x,n)=>x.I("QueueIndex")==n && x.S("DefinitionName")!="" &&
            (research || x.P("ConstructionId").D()>0)).All(ok=>ok) &&
            a.Select(x=>research?x.S("DefinitionName"):x.P("ConstructionId").Value()).Distinct().Count()==a.Length;
        bool complete=Present(initial) && Present(final);
        Fact("RowsBound",complete);if(!complete || initial==null || final==null)return;
        bool immediate=research && initial.Length==0 && final.Length==0;
        J newEntry=default;
        if(shared)CheckParticipation(w,initial,final);
        if(immediate){
            var study=InstantReading(w);
            Fact("InstantCompletion",study!=null && !post.List("AutoQueuedPrerequisites").Any());
            Reply("CompletionAndStock","exact",study!=null && InstantLine(study,frame,body)?"exact":"");
        }else if(removal){
            InspectCityEdit(w);
            int at=arg.I("index");
            string Label(string text)=>text.Length+":"+text+"|";
            var meta=b.P("Meta");
            string signature="C|"+Label(meta.S("GameId"))+Label(meta.S("LoadId"))+e+"|"+t+"|"+p.S("settlementGuid")+"|"+initial.Length+"|";
            string Mark(J entry)=>Label(entry.S("DefinitionName"))+entry.P("ConstructionId").Value()+"|"+entry.I("TargetTileIndex")+"|";
            signature+=string.Concat(initial.Select(Mark));
            Fact("ExpectedQueue",meta.S("GameId")!="" && meta.S("LoadId")!="" &&
                initial.All(x=>x.P("TargetTileIndex").ValueKind==JsonValueKind.Number) && p.S("expectedQueue")==signature);
            Fact("Removed",at>=0 && at<initial.Length && final.Length==initial.Length-1 &&
                initial.Where((_,index)=>index!=at).Select(Mark).SequenceEqual(final.Select(Mark)));
            if(at>=0 && at<initial.Length && final.Length==initial.Length-1)
                RememberQueueRow(w,post,initial[at],final.Length,frame,true);
            if(final.Length==0)Reply("Empty","yes",body.Contains("Live Queue**: `[EMPTY]`")?"yes":"");
        }else{
            var prior=initial.Select(x=>research?x.S("DefinitionName"):x.P("ConstructionId").Value()).ToHashSet();
            var fresh=final.Where(x=>!prior.Contains(research?x.S("DefinitionName"):x.P("ConstructionId").Value())).ToArray();
            var auto=post.List("AutoQueuedPrerequisites").Select(x=>x.Value()).ToArray();
            var added=fresh.Where(x=>x.S("DefinitionName")==wanted && (research || x.I("TargetTileIndex")==requestedTile)).ToArray();
            Fact("Added",added.Length==1 && fresh.Length==1+auto.Length &&
                fresh.Where(x=>x.S("DefinitionName")!=wanted).Select(x=>x.S("DefinitionName")).SequenceEqual(auto));
            if(added.Length!=1)return;
            newEntry=added[0];
            string Signature(J row)=>research?row.S("DefinitionName"):
               row.P("ConstructionId").Value()+" "+row.S("DefinitionName")+" "+row.I("TargetTileIndex");
            var retained=final.ExceptBy(fresh.Select(Signature),Signature).Select(Signature);
            Fact("ExistingOrder",initial.Select(Signature).SequenceEqual(retained));
            int index=added[0].I("QueueIndex");
            Fact("InsertedPosition",index==(top?auto.Length:final.Length-1));
            if(research && intent && initial.Length==0 && final.Length==1)RecordInitialResearch(w);
        }
        var announcements=Regex.Matches(body,@"Confirmed "+Regex.Escape(kind)+@" in frame (\d+)\.",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        Reply("ConfirmationFrame",frame.ToString(),announcements.Count==confirmed?announcements[position].Groups[1].Value:"");
        var totals=Regex.Matches(body,@"Matched replies (\d+)\.",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        Reply("BatchSize",length.ToString(),totals.Count==1?totals[0].Groups[1].Value:"");
        if(!removal && !immediate){
            J tail=ConfirmedTail(post,confirmed,batch);
            bool endBound=tail.Known();
            Fact("TailBound",endBound);
            bool printed=false;
            if(endBound){
                var last=i==confirmed?f:DecodeVerifiedView(tail.S("RelativePath"),t,e,tail.I("SandboxFrame"),tail.S("Sha256"),false);
                var items=Entries(last);
                var matches=items?.Where(row=>SameQueueItem(newEntry,row,research)).ToArray();
                Fact("RetainedAtBatchEnd",Present(items) && matches is [_]);
                if(Present(items) && matches is [var saved])RememberQueueRow(w,post,saved,items!.Length,tail.I("SandboxFrame"),false);
                var meta=last.P("Meta");
                printed=matches is [var retainedAtEnd] && PrintedFinalRow(body,retainedAtEnd,research,meta.I("WorldWidth"),meta.I("WorldHeight")) &&
                    PrintedRowIdentities(body,items,research,meta.I("WorldWidth"),meta.I("WorldHeight"));
            }
            Reply("PrintedFinalItem","present",printed?"present":"");
        }
        if(i!=confirmed)return;
        if(research && final.Length>0)ResearchToPlayer(w,post,final,length);
        foreach(var item in final){
            int j=item.I("QueueIndex");
            string mark="["+j.ToString()+"]";
            var rendered=body.Split('\n').Where(line=>line.TrimStart().StartsWith("- `"+mark+"` ",StringComparison.Ordinal)).ToArray();
            string display=rendered.Length==1?rendered[0]:"";
            Reply("QueueRow"+j,item.S("DefinitionName"),Match(display,@"\(`([^`]+)`\)"));
            if(!research && item.I("TargetTileIndex")>=0){
                int x=item.I("TargetColumn"),y=item.I("TargetRow"),width=f.P("Meta").I("WorldWidth");
                Fact("Coordinates",x>=0&&x<width&&y>=0&&y<f.P("Meta").I("WorldHeight")&&y*width+x==item.I("TargetTileIndex"));
                Reply("Target"+j,x+","+y,Match(display,@" @ \((\d+,\d+)\)"));
            }
            string symbol=research?"Sci":"Ind";
            foreach(bool cost in new[]{false,true}){
                string field=research?(cost?"CostExact":"InvestedScienceExact"):(cost?"ProductionCostExact":"InvestedProductionExact");
                var amount=DecimalOf(Match(display,@"`([+\-\d.]+)/([+\-\d.]+)` "+symbol,cost?2:1));
                Reply(field+j,item.P(field).Value(),amount.HasValue?Number(amount.Value):"");
            }
        }
    }
}
