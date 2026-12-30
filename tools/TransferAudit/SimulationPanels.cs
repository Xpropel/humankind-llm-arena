using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // An independent identity/location check remains possible even when an
    // older host did not retain the player's exact stamped projection.
    void CheckArmyHeaderAgainstGame(J tool,string[] lines,string body,int turn,int seat,int round,int frame)
    {
        if(referenceToken==null)return;
        var proof=tool.P("Delivery");
        void Write(string field,string expected,string read,string? state=null)=>
            CheckValue("SimulationArmyToModel",turn,seat,round,frame,field,expected,read,state);
        bool Marker(string l)=>l.StartsWith("[Player view T",StringComparison.Ordinal) || l.StartsWith("[Panel input T",StringComparison.Ordinal);
        if(VerifiedBody(proof,body)==null || proof.I("ReturnedFrame")!=frame || lines.Count(Marker)!=1 ||
            !lines.Any(l=>l==$"[Player view T{turn} E{seat} F{frame}]" || l==$"[Panel input T{turn} E{seat} F{frame}]")){
            Write("Scope","stamped","","Unbound");return;
        }
        if(!ReferenceFor(turn,seat,frame,Stamp(proof,"InputCapturedAtUtc"),"army-view",out var raw)){
            Write("Clock","as-of","","NoClockedFrame");return;
        }
        var native=raw.List("Seats").Single(s=>s.I("Seat")==seat).P("Simulation");
        if(raw.I("DetailSchema")!=3 || native.I("Seat")!=seat || !PublishedAt(native.I("Frame"),frame) ||
            native.P("Armies").ValueKind!=JsonValueKind.Array){
            Write("Sim","same clock","","NoDirectSnapshot");return;
        }
        if(ConfirmAlert(lines,Parse(tool.S("ArgumentsJson")).S("targetId"),turn,seat,round,frame,native) is {} alert)
            verifiedAlerts.Add(alert);
        var data=native.List("Armies").ToArray();
        foreach(string line in lines.Where(ArmyHeader)){
            string id=Match(line,"armyId=\"?([0-9]+)");
            var found=data.Where(a=>a.P("Id").Value()==id).ToArray();
            Write("Army"+id+".Identity","1",PositiveId(id)?found.Length.ToString():"");
            if(found.Length!=1 || !PositiveId(id))continue;
            var row=found[0];
            string location=row.I("Column")>=0 && row.I("Row")>=0?row.I("Column")+","+row.I("Row"):"";
            Write("Army"+id+".Location",location,Match(line,@"\((\d+,\d+)\)"));
        }
    }

    void CheckNotification(J proof,string[] lines,string id,int turn,int seat,int round,int frame,J active,bool historical=false)
    {
        var closed=proof.P("ClosedBattle");
        void Fact(string label,string expected,string shown,string? state=null)=>
            CheckValue(historical?"HistoricalClosedBattle":"ClosedBattleToModel",turn,seat,round,frame,"B"+id+"."+label,expected,shown,state);
        bool empty=active.ValueKind==JsonValueKind.Array && !active.EnumerateArray().Any(x=>x.P("Id").Value()==id);
        Fact("Retired","yes",empty?"yes":"no");
        var summaries=lines.Where(l=>l.StartsWith("Battle "+id+" closed | ",StringComparison.Ordinal) &&
            l.Contains(" Source is your battle result notification. No active command. [Source=LiveAftermathNotification;",StringComparison.Ordinal)).ToArray();
        if(summaries.Length!=1 || !empty){Fact("Scope","one","different");return;}
        if(!closed.Known()){Fact("Receipt","same player","","LegacyNoNotificationReading");return;}
        bool own=closed.I("Turn")==turn && closed.I("Viewer")==seat && closed.I("Frame")==frame &&
            closed.P("Id").Value()==id && closed.I("FirstSeen")>=0 && closed.I("FirstSeen")<=turn;
        Fact("Scope","current",own?"current":"other");
        if(!own)return;
        string text=summaries[0];
        string result=closed.S("Result")=="Unconfirmed"?"outcome unconfirmed":closed.S("Result");
        Fact("Verdict",result,Match(text,@" closed \| (outcome unconfirmed|Victory|Defeat|Draw)\b"));
        if(closed.P("Resolution").Known())Fact("Resolution",closed.S("Resolution"),Match(text,@" closed \| \w+ \((\w+)\)"));
        Fact("Rounds",closed.P("Rounds").Value(),Match(text,@", rounds=(\d+),"));
        Fact("Siege",closed.P("Siege").Value(),Match(text,@", siege=(True|False),"));
        string marker=closed.B("Reinforcement")?"your losses":"own side losses";
        Fact("Losses",closed.P("SideLosses").Known()?closed.P("SideLosses").Value():"unknown",Match(text,marker+@"=(unknown|\d+)/"));
        Fact("Units",closed.P("SideUnits").Value(),Match(text,marker+@"=(?:unknown|\d+)/(\d+),"));
        Fact("FirstSeen",closed.P("FirstSeen").Value(),Match(text,@", first observed T(\d+)\."));
    }
}
