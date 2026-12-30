using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the announced live Confirmation shape may precede the refusal.
    // It never supplies a city, coordinate or proof of dispatch.
    const string SelectionNotice="  - Simultaneous-Turn Notice. Battle state may change before your command arrives. "+
        "If you receive `BattleClosed`, check your current military panel and any available report.";
    static bool SelectionLead(J view,string prefix)
    {
        var m=view.P("Meta");int width=m.I("WorldWidth"),viewer=m.I("EmpireIndex");
        if(!EnvelopeNotice(prefix,true) || prefix.Split('\n') is not [var a,var b,SelectionNotice,"",""] ||
           view.P("Military").List("ActiveBattles").ToArray() is not [var battle] ||
           battle.S("BattleState")!="Confirmation" || !FieldFalse(battle,"IsFinished") ||
           !battle.P("ViewerTurn").B("OwnContenderVerified") || battle.P("ViewerTurn").I("EmpireIndex")!=viewer ||
           battle.P("ViewerTurn").S("BattleState")!="Confirmation")return false;
        int p=battle.I("AttackerEmpireIndex"),q=battle.I("DefenderEmpireIndex"),tile=battle.I("BattleTileIndex");
        string id=JoinedNumber(battle.P("BattleGuid"));
        if(p<0 || q<0 || p==q || viewer!=p && viewer!=q || Math.Max(p,q)>=m.I("NumberOfMajorEmpires") ||
           id=="" || width<=0 || tile<0 || tile>=(long)width*m.I("WorldHeight"))return false;
        string token="battleId=\""+id+"\"",location=$"`{token}` @ ({tile%width},{tile/width})";
        string state=$"State=`Confirmation`, Attacker=E{p} ";
        return a.StartsWith(Notice+location+" ("+state,StringComparison.Ordinal) &&
            b.StartsWith(Detail+location+" | "+state,StringComparison.Ordinal) &&
            a.Contains($" vs Defender=E{q} ",StringComparison.Ordinal) && b.Contains($" vs Defender=E{q} ",StringComparison.Ordinal) &&
            a.Split(token).Length==3 && b.Split(token).Length==2 && a.Split("battleId=").Length==3 &&
            b.Split("battleId=").Length==2 && a.Contains("battle_command("+token+", action=",StringComparison.Ordinal);
    }

    static string SelectionAdvice(RejectedSelection x,int frame)=>
        $"Empire CanPlaceNow=true. City IsAvailable=false ({x.Availability}). No site preview requested. No order sent. "+
        $"Check view_panel(tab=\"cities\",targetId=\"{x.City}:catalog\") before changing coordinates. Queue below is from F{frame} before this check.";
    static string? SelectionHeading(string body,J tool,J view,RejectedSelection x,out bool alert)
    {
        alert=false;
        if(VerifiedBody(tool.P("Delivery"),body)!=body || body.Contains('\0') ||
           body.Split("ERROR [").Length!=2 || body.Split("Attempted ").Length!=2 ||
           body.Split("Matched replies ").Length!=2 || body.Contains("SUCCESS",StringComparison.Ordinal))return null;
        int at=body.IndexOf("ERROR [",StringComparison.Ordinal);
        if(at>0 && !SelectionLead(view,body[..at]))return null;
        alert=at>0;
        int end=body.IndexOf('\n',at);if(end<=at)return null;
        string head=body[at..end];
        string prefix=$"ERROR [{ProjectSelectionStop}] cityId={x.City} start_shared request 1/1 (0 confirmed) {x.Item} ({x.X},{x.Y}). ";
        const string tail=" Attempted 0/1. Matched replies 0.";
        var m=view.P("Meta");int frame=m.I("SandboxFrame"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        string? form=head==prefix+ProjectGateOld+tail?"GenericSelection":
            head==prefix+SelectionAdvice(x,frame)+tail?"EmpireAndCitySeparated":null;
        if(form==null || view.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==x.City).Take(2).ToArray()
            is not [var city])return null;
        string queue=body[(end+1)..].Replace("\r\n","\n",StringComparison.Ordinal);var lines=queue.Split('\n');
        var rows=city.List("ConstructionQueue").ToArray();int count=rows.Length;
        if(count==0 || count!=city.I("ObservedConstructionQueueLength") || lines.Length!=count+3 || queue.Contains('\r') ||
           !lines[0].StartsWith("- **",StringComparison.Ordinal) ||
           !lines[0].Contains($" Live Construction Queue ({count} item(s), Industry=",StringComparison.Ordinal) ||
           !lines[1].StartsWith($"- Population for new recruitment F{frame} | ",StringComparison.Ordinal) ||
           !lines[2].StartsWith("  - **[Queue Paused — `ConstructionInsideBattle`]**:",StringComparison.Ordinal) ||
           !rows.Any(r=>r.S("FailureFlags").Contains("ConstructionInsideBattle",StringComparison.Ordinal)) ||
           !PrintedRowIdentities(queue,rows,false,width,height) || !rows.All(r=>PrintedFinalRow(queue,r,false,width,height)))return null;
        return form;
    }

    // The authorized caller has already checked the provider's request file,
    // unique typed echo, digest, menu and next call. Verify the whole batch
    // order too. An unsigned tail can never supply the refusal line.
    static bool SelectionEnvelope(J source,J receiver,J[] stream,J next,J[] issued,J tool,string body,out int extra)
    {
        extra=0;
        if(!ContiguousToolResults(next,issued,1) || !OneToOne(issued,source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} ||
           source.S("PhaseKind")!="Interactive" || receiver.S("PhaseKind")!="Interactive" || source.I("SubPhaseIndex")!=1 ||
           source.S("ServedModel")=="" || source.S("ServedModel")!=receiver.S("ServedModel") ||
           source.I("CallIndexWithinTurn")<=0 || receiver.I("CallIndexWithinTurn")!=(long)source.I("CallIndexWithinTurn")+1 ||
           source.I("Round")!=tool.I("Round") || source.I("EmpireIndex")!=tool.I("EmpireIndex") ||
           source.I("Turn")!=tool.I("Turn") || issued.Length==0 || !issued[0].Equals(tool))return false;
        var messages=next.List("messages").ToArray();
        int at=Array.FindIndex(messages,m=>m.S("role")=="assistant" && m.List("tool_calls")
            .Any(x=>x.S("id")==tool.S("ToolCallId")));
        if(at<0 || (long)at+issued.Length>=messages.Length)return false;
        var assistant=messages[at].List("tool_calls").ToArray();
        for(int i=0;i<issued.Length;i++){
            var request=issued[i];var response=messages[at+i+1];
            if(!TypedEcho(assistant[i],request) || request.I("ProviderCallSequence")!=source.I("CallSequence") ||
               request.I("Turn")!=tool.I("Turn") || request.I("EmpireIndex")!=tool.I("EmpireIndex") ||
               request.I("Round")!=tool.I("Round") || response.S("role")!="tool" ||
               response.S("tool_call_id")!=request.S("ToolCallId") ||
               response.P("name").Known() && response.S("name")!=request.S("ToolName") ||
               messages.Count(m=>m.S("role")=="tool" && m.S("tool_call_id")==request.S("ToolCallId"))!=1)return false;
        }
        string sent=messages[at+1].S("content");
        if(VerifiedBody(tool.P("Delivery"),sent)!=body || !sent.StartsWith(body,StringComparison.Ordinal))return false;
        extra=sent.Length-body.Length;
        if(extra==0)return true;
        if(issued.Length!=1)return false;
        string suffix=sent[body.Length..];
        return (suffix.StartsWith("\r\n",StringComparison.Ordinal) || suffix.StartsWith("\n",StringComparison.Ordinal)) &&
            !new[]{"ERROR [","Attempted ","Matched replies ","SUCCESS","start_shared request "}.Any(suffix.Contains);
    }
}
