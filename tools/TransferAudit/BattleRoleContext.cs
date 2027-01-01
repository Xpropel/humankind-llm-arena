using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // These records are never consumed by a check, receipt, score or order assessment.
    // Current tactical identity, original contender group and current group side
    // are different fields. Only the original group has an independent native reading.
    sealed record RoleLines(string Phase,int Round,int Maximum,int Attack,int Defense,
        string Identity,string Group,string Side,bool Reversed);
    sealed record RolePanel(int Index,string Battle,RetiredStamp? At,int Revision,int BattleTurn,
        RoleLines? Lines,string? Problem);
    sealed record RoleWire(int From,int To,int Slot);
    sealed record RoleEntry(int CheckNumber,int Turn,int Seat,int Round,int Frame,long? Observation,
        int Call,int? Slot,int? Receiver,int? Revision,string Status,string? OriginalGroup=null,
        string? CurrentIdentity=null,string? CurrentSide=null,string? PlayerPage=null);
    readonly Dictionary<J,RolePanel> roleConflicts=[];
    readonly Dictionary<J,RoleWire> roleWires=[];

    static bool RolePanelRead(J tool,string battle)
    {
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || tool.S("TargetKey")!="military" ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.S("ErrorCode")!="" ||
           !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
           tool.P("ReceiptId").ValueKind!=K.Null || tool.P("Observation").ValueKind!=K.Null ||
           tool.S("ArgumentsJson") is not {Length:>0 and <=1024} text || !PositiveId(battle))return false;
        J a;
        try{a=Parse(text);}catch(JsonException){return false;}
        return a.S("tab")=="military" && WholeObject(a,2) &&
            (a.S("targetId")=="battle:"+battle || a.S("targetId")=="battle:"+battle+":roster");
    }

    static RoleLines? SignedRoleLines(J tool,string body,string battle,int seat,J native)
    {
        var d=tool.P("Delivery");
        if(!RolePanelRead(tool,battle) || body.Length is <1 or >1_000_000 || VerifiedBody(d,body)!=body ||
           d.P("OrderText").Known() || d.P("MovementAlert").Known() || d.P("ReadAlert").Known() ||
           PanelAnswer(tool,body,out string core) is not ("AsRecorded" or "Separated") ||
           core.Contains('\0') || core.Replace("\r\n","\n").Contains('\r'))return null;
        var lines=core.Replace("\r\n","\n").Split('\n');
        string tag=$"T{tool.I("Turn")} E{seat} F{d.I("InputFrame")}]";
        string phase=native.S("State");
        int round=native.I("Round"),maximum=native.I("MaxRound");
        if(lines.Length<7 || lines[0]!="[Player view "+tag || lines[1]!="[Panel page 1/1]" ||
           phase!="ContenderRound" || maximum<1 || round<0 ||
           !lines[2].StartsWith($"## Battle {battle} ",StringComparison.Ordinal) ||
           !lines[2].Contains($" | State={phase} | Round=\u0060{round}/{maximum}\u0060",StringComparison.Ordinal) ||
           lines[2].Split(" | State=").Length!=2 || lines[2].Split("Round=").Length!=2)return null;
        const string role="Current tactical OwnRole=",leaders="Current leaders: attacking ";
        const string origin="Original battle group OwnGroup=",side="Your group is currently ";
        const string reversal=" The tactical roles have reversed. Original group labels stay fixed.";
        // No secondary header, duplicate label, contradictory appendix or unverified order.
        foreach(string key in new[]{"## Battle ",role,leaders,origin,side,"[Panel page "})
            if(body.Split(key,StringSplitOptions.None).Length!=2)return null;
        string group=native.S("Role");
        if(group is not ("Attacker" or "Defender") || !lines[3].StartsWith(role,StringComparison.Ordinal) ||
           !lines[4].StartsWith(leaders,StringComparison.Ordinal))return null;
        string identity=lines[3][role.Length..];
        int at=Array.IndexOf(lines,origin+group+".");
        if(at<5 || at+1>=lines.Length || identity is not ("Attacker" or "Defender" or "Reinforcement") ||
           identity==group)return null;
        var pair=Regex.Match(lines[4],@"\ACurrent leaders: attacking E([0-3]), defending E([0-3])\.\z");
        if(!pair.Success)return null;
        int attack=pair.Groups[1].Value[0]-'0',defense=pair.Groups[2].Value[0]-'0';
        string viewer=seat==attack?"Attacker":seat==defense?"Defender":"Reinforcement";
        if(attack==defense || viewer!=identity)return null;
        string opposite=group=="Attacker"?"Defender":"Attacker";
        bool reversed=lines[at+1]==side+opposite+"."+reversal;
        string current=reversed?opposite:group;
        if(!reversed && lines[at+1]!=side+group+"." || body.Split(reversal,StringSplitOptions.None).Length!=(reversed?2:1) ||
           identity!="Reinforcement" && identity!=current)return null;
        return new(phase,round,maximum,attack,defense,identity,group,current,reversed);
    }

    // Called at the original as-of comparison. Do not look up a same-frame sibling
    // panel by round or key. One call can contain two reads of the same battle.
    void NoteBattleRoleConflict(J tool,string body,J sample,J sim,J native,int first)
    {
        string battle=native.P("Id").Value();
        int index=checks.FindIndex(first,z=>z.Stage=="BattleToModel" && z.Key=="B"+battle+".Role" && z.Status=="Mismatch");
        if(index<0)return;
        var fact=checks[index];int t=fact.Turn,e=fact.Seat,f=fact.Frame;
        var d=tool.P("Delivery");var at=CivicPanelClock(d,"Input");
        var ctl=native.P("Controls");int rev=sample.I("Revision");
        RolePanel Unverified(string reason)=>new(index,battle,at,-1,-1,null,reason);
        RolePanel Read(){
            if(at is not {} stamp || stamp.Frame!=f || CivicPanelClock(d,"Returned")!=stamp ||
               DecisionUtc(d,"InputCapturedAtUtc")!=stamp.Time || DecisionUtc(d,"ReturnedCapturedAtUtc")!=stamp.Time ||
               t<=0 || e is <0 or >3 || !revisions.TryGetValue((t,f),out var group) || rev<0 ||
               RevisionFor(group,stamp.Time)!=rev || !group[rev].Equals(sample) ||
               sample.S("Game")!=game || sample.S("Load")!=load || sample.S("Token")!=referenceToken ||
               sample.I("Turn")!=t || sample.I("Frame")!=f || sample.I("CommandReadback")!=1 ||
               sample.List("Seats").Where(s=>s.I("Seat")==e).ToArray() is not [var own] ||
               !own.B("IsAlive") || !own.P("Simulation").Equals(sim) || sim.I("CommandReadback")!=1 ||
               !OwnCommandState(native,ctl,e) || native.P("Id").ValueKind!=K.Number ||
               native.S("Role")!=fact.Expected)return Unverified("NativeOrClockUnverified");
            if(checks.Skip(first).Any(z=>z.Stage=="BattleToModel" && !ReferenceEquals(z,fact) && z.Status=="Mismatch") ||
               SignedRoleLines(tool,body,battle,e,native) is not {} signed || signed.Identity!=fact.Seen)
                return Unverified("SignedRolesUnverified");
            return new(index,battle,at,rev,ctl.I("Turn"),signed,null);
        }
        roleConflicts.TryAdd(tool,Read());
    }

    // Capture signs the renderer text without its trailing whitespace. Only a
    // non-final successful panel may keep one Windows line ending on the wire.
    // VerifiedBody has already checked the entire signed prefix, including line breaks.
    static bool RolePanelEnding(J tool,string core,string wire)=>
        tool.S("ToolName")=="view_panel" && tool.B("Succeeded") && tool.S("ErrorCode")=="" &&
        tool.I("OrderRows")==0 && tool.I("VerifiedActions")==0 && FieldFalse(tool,"PendingVerification") &&
        FieldFalse(tool,"IsEndTurnGate") && core.Length>0 && !char.IsWhiteSpace(core[^1]) &&
        wire.AsSpan(core.Length).SequenceEqual("\r\n");

    // This hook runs in CompareMessages after the original checks. The receiver's
    // provider proof is still pending here, so publish nothing until export.
    void NoteBattleRoleBatch(J source,J next,J request,J reply,J[] stream,J[] group,HashSet<string> repeated)
    {
        if(roleConflicts.Count==0 || !group.Any(roleConflicts.ContainsKey) ||
           !CivicPanelMenu(source,request,out var menu) ||
           !WonderBatch(source,next,stream,reply,group,menu,repeated,out int start))return;
        var messages=reply.List("messages").ToArray();
        if(start+group.Length!=messages.Length)return;
        int from=source.I("CallSequence"),to=next.I("CallSequence"),seat=source.I("EmpireIndex");
        if(calls.Any(c=>c.I("EmpireIndex")==seat && c.I("CallSequence")>from && c.I("CallSequence")<to) ||
           DecisionUtc(source,"TimestampUtc") is not {} sent || DecisionUtc(next,"TimestampUtc") is not {} received ||
           next.P("TotalElapsedMs").D() is not decimal ms || ms<=0 ||
           DecisionPoint(source.P("DecisionView")) is not {} before || DecisionPoint(next.P("DecisionView")) is not {} after)return;
        var last=before;var done=sent;
        for(int i=0;i<group.Length;i++){
            var tool=group[i];var d=tool.P("Delivery");
            string wire=messages[start+i].S("content");
            if(DecisionUtc(tool,"TimestampUtc") is not {} completed || completed<done ||
               tool.P("PhaseKind").Known() && tool.S("PhaseKind")!=source.S("PhaseKind") ||
               CivicPanelClock(d,"Input") is not {} input || CivicPanelClock(d,"Returned") is not {} result ||
               !DecisionOrdered(last,input) || !DecisionOrdered(input,result) || result.Time>completed ||
               VerifiedBody(d,wire) is not {} core || i+1<group.Length && core!=wire && !RolePanelEnding(tool,core,wire) ||
               wire[core.Length..].Contains("OwnRole=",StringComparison.Ordinal) ||
               wire[core.Length..].Contains("OwnGroup=",StringComparison.Ordinal) ||
               wire[core.Length..].Contains("Your group is currently ",StringComparison.Ordinal) ||
               wire[core.Length..].Contains("Current leaders:",StringComparison.Ordinal) ||
               wire[core.Length..].Contains("The tactical roles have reversed.",StringComparison.Ordinal))return;
            done=completed;last=result;
        }
        if(!DecisionOrdered(last,after) || (received-done).Ticks/10000m-0.005m<ms)return;
        for(int i=0;i<group.Length;i++)
            if(roleConflicts.ContainsKey(group[i]))roleWires.TryAdd(group[i],new(from,to,i+1));
    }

    bool RolePassage(J tool,RoleWire link)
    {
        bool Signed(int seq)=>calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is [var c] &&
            c.I("Attempts")==1 && c.I("Turn")==tool.I("Turn") && c.I("EmpireIndex")==tool.I("EmpireIndex") &&
            DecisionComparison(c).State is "SameRead" or "NoFrame" or "SameFrameOtherRead";
        return link.From==tool.I("ProviderCallSequence") && Signed(link.From) && Signed(link.To) &&
            !orders.Any(x=>x.I("Turn")==tool.I("Turn") && x.I("EmpireIndex")==tool.I("EmpireIndex") &&
                x.S("ToolCallId")==tool.S("ToolCallId"));
    }

    RoleEntry RoleContextRow(J tool,RolePanel panel)
    {
        var k=checks[panel.Index];
        RoleEntry Result(string status,RoleWire? wire=null,RoleLines? label=null,string? page=null)=>new(panel.Index+1,
            k.Turn,k.Seat,k.Round,k.Frame,panel.At?.Observation,tool.I("ProviderCallSequence"),wire?.Slot,wire?.To,
            panel.Revision<0?null:panel.Revision,status,label?.Group,label?.Identity,label?.Side,page);
        if(panel.Problem!=null)return Result(panel.Problem);
        if(!roleWires.TryGetValue(tool,out var link) || !RolePassage(tool,link))
            return Result("UnverifiedPassage");
        string page=BattleRolePageStatus(k,panel);
        string status=page switch{
            "NoFrame" or "SameFrameOtherRead"=>"SignedGroupOnly",
            "SameRead"=>panel.Lines?.Identity=="Reinforcement"?"ReinforcementWithPlayerPage":"ReversalWithPlayerPage",
            _=>"PlayerEvidenceUnverified"
        };
        return Result(status,link,panel.Lines,page);
    }

    object BattleRoleContext()
    {
        var rows=roleConflicts.OrderBy(p=>p.Value.Index).Select(p=>RoleContextRow(p.Key,p.Value)).ToArray();
        return new{DiagnosticOnly=true,ScoreCredit=0,DeliveryCredit=0,OriginalChecksChanged=0,
            Scope="Current BattleToModel role mismatches. One row per comparison, even for multiple tools on one observation. CheckNumber is one-based.",
            Limits="The native source verifies the original group only. Tactical leadership requires a separate, exact player reading. SignedGroupOnly never supplies that reading. No command permission is inferred.",
            Rows=rows};
    }
}
