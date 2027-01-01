using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool EnvelopeNotice(string part,bool leading)
    {
        if(part.Length is <4 or >8192 ||
           (leading?!part.EndsWith("\n\n",StringComparison.Ordinal):!part.StartsWith("\n",StringComparison.Ordinal)))return false;
        string s=leading?part[..^2]:part[1..];
        string[] rows=s.Split('\n');
        return NoticeWithoutMap(s) && !s.Contains('\r') && !s.Contains('\0') && rows.Length<=64 &&
            rows.All(line=>{
                int n=line.StartsWith("- ",StringComparison.Ordinal)?2:line.StartsWith("  - ",StringComparison.Ordinal)?4:0;
                return n>0 && line.Length>n && !char.IsWhiteSpace(line[n]);
            }) && !new[]{"SUCCESS:","ERROR","Observed army ","Own order ","MultiTurnGoTo","Destination (",
               "Workplaces=[","Changes=[","City Yields:","Empire Totals:","[Player view T","[Superseded T"}
                  .Any(t=>s.Contains(t,StringComparison.OrdinalIgnoreCase));
    }
    static string? FramedBody(J proof,string body,string action,string verified)
    {
        var tag=proof.P("OrderText");
        if(tag.ValueKind!=JsonValueKind.Object || !UniqueKeys(tag) || tag.I("Schema")!=1 ||
           tag.EnumerateObject().Any(x=>x.Name is not ("Leading" or "Reply" or "Trailing" or "Action" or "Schema")) ||
           action is not ("move_army" or "adjust_workplace_population" or "activate_civic" or "buyout_construction" or "buyout_available_construction" or "resolve_osmosis_event" or "diplomatic_action" or "choose_religious_tenet") || tag.S("Action")!=action ||
           string.IsNullOrWhiteSpace(verified) || VerifiedBody(proof,body)!=body)return null;
        var head=tag.P("Leading");var core=tag.P("Reply");var tail=tag.P("Trailing");
        bool Bound(J row,string piece)=>row.ValueKind==JsonValueKind.Object && row.EnumerateObject().Count()==2 &&
           piece.Length>0 && row.I("Chars")==piece.Length && UpperDigest(row.S("Sha256")) && Digest(piece)==row.S("Sha256");
        int left=head.Known()?head.I("Chars"):0,right=tail.Known()?tail.I("Chars"):0;
        if(!head.Known() && !tail.Known() || left is <0 or >8192 || right is <0 or >8192 ||
           left+right>=body.Length || core.I("Chars")!=body.Length-left-right)return null;
        string before=body[..left],after=body[(body.Length-right)..];
        if(head.Known() && (!EnvelopeNotice(before,true) || !Bound(head,before)) ||
           tail.Known() && (!EnvelopeNotice(after,false) || !Bound(tail,after)))return null;
        if(action=="choose_religious_tenet" && (!head.Known() || tail.Known() ||
           !before.StartsWith("- Before pick_tenet at F",StringComparison.Ordinal)))return null;
        if(proof.P("MovementAlert").Known()){
            var move=proof.P("MovementAlert");
            if(action!="move_army" || !UniqueKeys(move) || !Bound(move,before) ||
               !SameData(move,head) || move.P("Chars").ValueKind!=JsonValueKind.Number)return null;
            // A nested reminder requires the complete FramedOrder envelope. The
            // ordinary unframed MovementReply continues to reject all subitems.
            if(before.Contains("\n  - ",StringComparison.Ordinal)){
                if(tail.Known() || !before.StartsWith("- ",StringComparison.Ordinal))return null;
            }else if(MovementReply(move,body,verified)==null)return null;
        }
        if(action=="resolve_osmosis_event" && (!verified.StartsWith("Cultural osmosis `CivicsShakedown`, `Civics_",StringComparison.Ordinal) ||
            !verified.Contains(" resolved via `purchase`.",StringComparison.Ordinal) ||
            !verified.Contains(" Active civic choice F",StringComparison.Ordinal)))return null;
        if(action=="diplomatic_action" && (!SignedSentence(verified) || !SigningSideText(before,after)))return null;
        string actual=body[left..(body.Length-right)];
        return Bound(core,actual) && actual=="SUCCESS: "+verified.TrimEnd() && actual.Split("SUCCESS: ").Length==2 &&
           !actual.Split('\n').Any(l=>l.StartsWith("ERROR",StringComparison.Ordinal)) ? actual:null;
    }
    static bool BoundOrderScope(ActionWitness w,J tool)
    {
        var proof=tool.P("Delivery");string id=tool.S("ToolCallId");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        bool Same(J m,string name)=>proof.P(name+"Frame").D()==m.P("SandboxFrame").D() &&
           proof.P(name+"Observation").D()==m.P("SeatObservationSequence").D() &&
           Stamp(proof,name+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") && m.I("EmpireIndex")==w.Seat && m.I("Turn")==w.T &&
           m.B("IsAlive") && !m.P("WorldSeed").Known();
        if(w.Delivery!=null || !UniqueKeys(tool) || id=="" || id!=w.Primary.S("ActionId") ||
           tool.S("ToolName")!=(w.Kind=="diplomatic_action"?"diplomacy":w.Kind=="move_army"?"move_army":w.Kind=="activate_civic"?"enact_civic":w.Kind is "buyout_construction" or "buyout_available_construction"?"city_buyout":"city_workers") || tool.S("ReceiptId")=="" ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || !tool.B("Succeeded") ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.I("VerifiedActions")!=1 || tool.I("OrderRows")!=1 ||
           tool.I("ProviderCallSequence")<=0 || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           a.I("SandboxFrame")<0 || !(a.I("SandboxFrame")<b.I("SandboxFrame")) ||
           a.P("SeatObservationSequence").D() is not >0 || !(a.P("SeatObservationSequence").D()<b.P("SeatObservationSequence").D()) ||
           !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) || !Same(a,"Input") || !Same(b,"Returned") ||
           a.S("GameId")=="" || a.S("LoadId")=="" || a.S("GameId")!=b.S("GameId") || a.S("LoadId")!=b.S("LoadId"))return false;
        return true;
    }
    static string? BoundOrderBody(ActionWitness w,J tool)
    {
        if(!BoundOrderScope(w,tool))return null;
        return FramedBody(tool.P("Delivery"),w.Body,w.Kind,w.Primary.S("VerificationMessage"));
    }
}
