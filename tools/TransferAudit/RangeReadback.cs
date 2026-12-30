using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;
internal sealed partial class Trial
{
    sealed record VisibleRangeResult(int Turn,int Seat,int Round,int Sequence,int Frame,int? SearchFrame,string Army,int Horizon,string BodySha256,
        bool Historical,string Basis,int Printed,int? NextRound,int? NextFrame,int? Target,bool? Listed);
    readonly List<VisibleRangeResult> rangeHistory=[];
    static bool RangeCells(string[] lines,int width,int height,out int[] locations)
    {
        locations=[];
        var result=new List<int>();int previous=-1,priorRow=-1;
        if(width<=0 || height<=0 || (long)width*height>1_000_000)return false;
        foreach(string line in lines.Where(s=>s.StartsWith("- y=",StringComparison.Ordinal))){
            string tag=Match(line,@"^- y=(\d+) · ");
            if(!int.TryParse(tag,out int row) || row<=priorRow || row>=height)return false;
            priorRow=row;
            string prefix=$"- y={row} · ";
            if(!line.StartsWith(prefix,StringComparison.Ordinal))return false;
            foreach(string cell in line[prefix.Length..].Split(' ')){
                var m=Regex.Match(cell,@"^\((\d+),(\d+)\)(?:\[(?:DeepWater(?::AtHighSea/LostAtSea)?|ShallowWater:Safe|Water)\])?$",
                    RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromSeconds(1));
                if(!m.Success || !int.TryParse(m.Groups[1].Value,out int x) || !int.TryParse(m.Groups[2].Value,out int y) ||
                    x>=width || y!=row || y*width+x<=previous)return false;
                previous=y*width+x;result.Add(previous);
            }
        }
        locations=result.ToArray();
        return true;
    }

    static bool VerifiedRange(string[] lines,J item,int[] cells,int width,int frame,int horizon,string id,int start,
        WakeRouteSlot? delayed=null)
    {
        int returned=item.I("SearchFrame");string state=item.S("State");
        if(start<0 || start>=(long)width*item.I("Height") || start!=item.I("Origin") || frame<0 ||
            returned<frame || item.P("Army").Value()!=id || item.I("Horizon")!=horizon ||
            item.I("Candidates")!=cells.Length || cells.Contains(start) ||
            Digest(string.Join(",",cells))!=item.S("CandidateSha256") || state is not ("Success" or "Fail") ||
            state=="Fail" && cells.Length!=0)return false;
        string expected=$"Army and battle controls F{frame}. Range result F{returned}."+
            (frame==returned?"":delayed!=null && delayed.Tool.At("Delivery.Range").Equals(item)
                ?" Different frames.":" Check current controls before joining.");
        return lines.Count(x=>x==expected)==1 &&
            lines.Count(x=>x==$"Native range status {state}. The current turn counts as turn 1.")==1 &&
            lines.Count(x=>x.StartsWith("Army and battle controls F",StringComparison.Ordinal))==1;
    }
    void RangeAudit(J tool,string body,bool retired,WakeRouteSlot? wake=null)
    {
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded"))return;
        var args=Parse(tool.S("ArgumentsJson"));
        string[] parts=args.S("targetId").Split(':',StringSplitOptions.TrimEntries);
        if(args.S("tab")!="military" || parts.Length!=3 || !parts[0].Same("range") || !PositiveId(parts[1]) ||
            !int.TryParse(parts[2],out int horizon) || horizon<1)return;
        var proof=tool.P("Delivery");var note=proof.P("Range");int frame=proof.I("InputFrame");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");string id=parts[1];
        void Record(string key,string state)=>CheckValue(retired?"HistoricalRange":"RangeToPlayer",t,e,r,frame,key,"bound",
            state=="Match"?"bound":"",state);
        if(frame<0 || proof.I("ReturnedFrame")!=frame || VerifiedBody(proof,body)!=body){Record("Stamp","Unbound");return;}
        var lines=body.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        if(!lines.Contains("[Panel page 1/1]")){Record("Range","PagedOrUnmarked");return;}
        bool opening=armyOpenings.TryGetValue((t,e),out var seat);
        int width=seat?.Width??note.I("Width"),height=seat?.Height??note.I("Height");
        if(!opening && !note.Known()){Record("Range","NoMapDimensions");return;}
        string head=$"## Visible movement range · {horizon} turn(s) · armyId={id} at ";
        var headers=lines.Where(x=>x.StartsWith(head,StringComparison.Ordinal)).ToArray();
        string row=headers.Length==1?headers[0][head.Length..]:"";
        bool ok=int.TryParse(Match(row,@"^\((\d+),\d+\)$"),out int x) &&
            x<width && int.TryParse(Match(row,@"^\(\d+,(\d+)\)$"),out int y) && y<height;
        if(!ok || !RangeCells(lines,width,height,out var cells) || lines.Count(l=>l==$"Listed candidates {cells.Length}.")!=1 ||
            lines.Count(l=>l.StartsWith("Listed candidates ",StringComparison.Ordinal))!=1){
            Record("PrintedSet","Mismatch");return;
        }
        int origin=x+int.Parse(Match(row,@"^\(\d+,(\d+)\)$"))*width;
        if(cells.Contains(origin)){Record("Origin","Mismatch");return;}
        Record("PrintedSet","Match");
        bool confirmed=note.Known() && note.I("Viewer")==e && note.I("Turn")==t && note.I("InputFrame")==frame &&
            note.S("Scope")==Digest(Digest(game)+Digest(load)) && note.I("Width")==width && note.I("Height")==height &&
            VerifiedRange(lines,note,cells,width,frame,horizon,id,origin,
                !retired && WakeRangeClock(wake,tool,body)?wake:null);
        Record("FilteredNativeSet",!note.Known()?"NoRangeEvidence":confirmed?"Match":"Mismatch");
        int seq=tool.I("ProviderCallSequence");
        var prior=calls.Where(q=>q.I("CallSequence")==seq).ToArray();
        var follow=calls.Where(q=>q.I("Turn")==t && q.I("EmpireIndex")==e && q.I("Round")==r+1 && Valid(q) &&
            prior.Length==1 && prior[0].I("SubPhaseIndex")==q.I("SubPhaseIndex")).ToArray();
        // Deferral is intentional. When this code runs the next order need not
        // have been audited yet. Bind it after collecting the complete ledger.
        ranges.Add((new(t,e,r,seq,frame,note.Known()?note.I("SearchFrame"):null,id,horizon,proof.S("BodySha256"),retired,
            confirmed?"FilteredNativeSet":"PlayerMessageOnly",cells.Length,null,null,null,null),cells,origin,follow.Length==1?follow[0].I("CallSequence"):-1));
    }

    readonly List<(VisibleRangeResult Proof,int[] Cells,int Origin,int Next)> ranges=[];
    void LinkRanges()
    {
        foreach(var item in ranges){
            var d=item.Proof;
            var moves=outcomes.Where(o=>o.Turn==d.Turn && o.Seat==d.Seat && o.Round==d.Round+1 && o.Action=="move_army" &&
                o.InputFrame>=d.Frame && o.Sequence==item.Next && o.Acknowledged=="Match").ToArray();
            foreach(var move in moves){
                var pair=views.Where(v=>v.I("Turn")==d.Turn && v.I("Seat")==d.Seat && v.I("SandboxFrame")==move.InputFrame &&
                    v.S("Stage")=="pre_action" && v.S("ActionType")=="move_army").ToArray();
                if(pair.Length!=1)continue;
                var order=orders.Where(o=>o.I("Turn")==d.Turn && o.I("EmpireIndex")==d.Seat && o.I("Round")==move.Round &&
                    o.S("ActionId")==pair[0].S("ActionId") && o.S("ActionType")=="move_army" && SuccessfulOrder(o) &&
                    o.P("Parameters").S("armyGuid")==d.Army).ToArray();
                if(order.Length!=1 || !int.TryParse(order[0].P("Parameters").S("tileIndex"),out int target) ||
                    !int.TryParse(order[0].P("Parameters").S("maxTurns"),out int requested) || requested!=d.Horizon)continue;
                var v=DecodeVerifiedView(pair[0].S("RelativePath"),d.Turn,d.Seat,move.InputFrame,pair[0].S("Sha256"),false);
                var actor=v.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==d.Army).Take(2).ToArray();
                if(actor.Length!=1 || actor[0].I("OwnerEmpireIndex")!=d.Seat || actor[0].I("TileIndex")!=item.Origin)continue;
                d=d with{NextRound=move.Round,NextFrame=move.InputFrame,Target=target,Listed=item.Cells.Contains(target)};
                break;
            }
            rangeHistory.Add(d);
            CheckAfterReads(d,item.Cells,item.Origin);
        }
    }
}
