using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The displayed range is evidence about an older selection menu only.
    // Do not use its cells to validate the legality or success of a later move.
    readonly List<object> moveAfterReads=[];
    static bool SameChoiceContext(J source,J current,int round,int start)=>Valid(current) &&
        current.I("Turn")==source.I("Turn") && current.I("EmpireIndex")==source.I("EmpireIndex") &&
        current.I("SubPhaseIndex")==source.I("SubPhaseIndex") && current.S("PhaseKind")==source.S("PhaseKind") &&
        current.I("Round")==round && current.I("CallSequence")>start;
    static bool ReadOnlyHex(J row,int frame,int nextFrame)=>row.S("ToolName")=="map_hex" && row.B("Succeeded") &&
        row.I("VerifiedActions")==0 && row.I("OrderRows")==0 && row.At("Delivery.InputFrame").D()>=frame &&
        row.At("Delivery.ReturnedFrame").D()==row.At("Delivery.InputFrame").D() &&
        row.At("Delivery.ReturnedFrame").D()<=nextFrame;
    static bool ExactIn(J[] transcript,J row,out string content)
    {
        content="";
        var hits=transcript.Where(m=>m.S("role")=="tool" && m.S("tool_call_id")==row.S("ToolCallId")).ToArray();
        if(row.S("ToolCallId")=="" || hits is not [var only] || VerifiedBody(row.P("Delivery"),only.S("content")) is not {} clean)return false;
        content=clean;
        return true;
    }

    void CheckAfterReads(VisibleRangeResult menu,int[] listed,int origin)
    {
        if(menu.Historical || menu.NextRound.HasValue || menu.Frame<0 || origin<0 || menu.Horizon<=0)return;
        var initial=calls.Single(x=>x.I("CallSequence")==menu.Sequence);
        var rows=tools.Where(x=>x.I("ProviderCallSequence")==menu.Sequence).ToArray();
        if(rows is not [var only] || !Valid(initial) || only.At("Delivery.BodySha256").Value()!=menu.BodySha256 ||
            only.I("OrderRows")!=0 || !OneToOne(rows,initial.List("ReturnedToolDigests").Select(d=>d.Value()).ToArray()))return;
        int last=menu.Sequence,round=menu.Round;
        var reads=new List<J>();
        foreach(var call in calls.Where(c=>c.I("CallSequence")>menu.Sequence && c.I("Turn")==menu.Turn &&
            c.I("EmpireIndex")==menu.Seat).OrderBy(c=>c.I("CallSequence"))){
            if(!SameChoiceContext(initial,call,++round,last))return;
            last=call.I("CallSequence");
            var group=tools.Where(x=>x.I("ProviderCallSequence")==last).ToArray();
            if(group.Length==0 || !OneToOne(group,call.List("ReturnedToolDigests").Select(d=>d.Value()).ToArray()) ||
                group.Any(x=>x.I("Turn")!=menu.Turn || x.I("EmpireIndex")!=menu.Seat || x.I("Round")!=round))return;
            if(group.All(x=>ReadOnlyHex(x,menu.Frame,int.MaxValue))){reads.AddRange(group);continue;}
            if(reads.Count==0 || group is not [var pick] || pick.S("ToolName")!="move_army" ||
                pick.I("OrderRows")!=1 || !pick.B("Succeeded"))return;
            var moves=outcomes.Where(x=>x.Turn==menu.Turn && x.Seat==menu.Seat && x.Sequence==last && x.Round==round &&
                x.Action=="move_army" && x.Acknowledged=="Match" && x.State is "Match" or "InTransit").ToArray();
            if(moves is not [var move] || move.InputFrame<menu.Frame || move.Frame<=move.InputFrame)return;
            var order=orders.Where(o=>o.I("Turn")==menu.Turn && o.I("EmpireIndex")==menu.Seat && o.I("Round")==round &&
                o.S("ActionType")=="move_army" && o.S("ToolCallId")==pick.S("ToolCallId") && o.S("ReceiptId")==pick.S("ReceiptId") &&
                SuccessfulOrder(o)).ToArray();
            if(order is not [var command])return;
            var p=command.P("Parameters");var arg=Parse(pick.S("ArgumentsJson"));
            if(p.S("armyGuid")!=menu.Army || p.S("maxTurns")!=menu.Horizon.ToString() || arg.I("maxTurns")!=menu.Horizon ||
                arg.P("armyId").Value()!=menu.Army || !int.TryParse(p.S("tileIndex"),out int target))return;
            var captures=views.Where(v=>v.I("Turn")==menu.Turn && v.I("Seat")==menu.Seat && v.I("SandboxFrame")==move.InputFrame &&
                v.S("ActionId")==command.S("ActionId") && v.S("Stage")=="pre_action" && v.S("ActionType")=="move_army").ToArray();
            if(captures is not [var prior])return;
            var before=DecodeVerifiedView(prior.S("RelativePath"),menu.Turn,menu.Seat,move.InputFrame,prior.S("Sha256"),false);
            int width=before.P("Meta").I("WorldWidth"),height=before.P("Meta").I("WorldHeight"),x=arg.I("x"),y=arg.I("y");
            if(x<0 || x>=width || y<0 || y>=height || (long)y*width+x!=target)return;
            var own=before.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==menu.Army).ToArray();
            if(own is not [var actor] || !KnownPosition(ArmyMark(actor),width,height,menu.Seat) || actor.I("TileIndex")!=origin)return;
            var transcript=Request(call).List("messages").ToArray();
            if(!ExactIn(transcript,only,out _))return;
            int clock=menu.Frame;bool checkedTarget=false;
            var seen=new HashSet<string>(StringComparer.Ordinal){only.S("ToolCallId")};
            foreach(var row in reads){
                if(!seen.Add(row.S("ToolCallId")) || !ReadOnlyHex(row,clock,move.InputFrame) ||
                    !ExactIn(transcript,row,out var hex))return;
                clock=row.P("Delivery").I("InputFrame");
                var xy=Parse(row.S("ArgumentsJson"));
                string stamp=$"[Map E{menu.Seat} T{menu.Turn} frame {clock} page 1/1]\n## Hex Cell Inspection — Center ({x},{y}),";
                if(xy.I("x")==x && xy.I("y")==y && hex.StartsWith(stamp,StringComparison.Ordinal) && clock==move.InputFrame)
                    checkedTarget=true;
            }
            moveAfterReads.Add(new{menu.Turn,menu.Seat,MenuCall=menu.Sequence,MenuFrame=menu.Frame,menu.Army,menu.Horizon,
                menu.Basis,menu.BodySha256,menu.Printed,ReadCount=reads.Count,SameRequestBodies=true,MoveCall=last,
                MoveFrame=move.InputFrame,Origin=origin,Target=target,ListedEarlier=listed.Contains(target),
                TargetReadAtMoveFrame=checkedTarget,ResultFrame=move.Frame,Observed=move.State,
                Limitation="Displayed earlier. No inference of current reachability, intent or arrival."});
            return;
        }
    }
}
