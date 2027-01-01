using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    sealed record RoleReading(int BattleTurn,RoleLines Roles);
    readonly Dictionary<(string Digest,string Battle),RoleReading> roleReadings=[];
    HashSet<(int Turn,int Seat,int Frame)>? roleFrames;

    // The view was decoded and bound to game, load, seat, turn, frame and hash
    // in ReadView. Retain only the locally verified role tuple, never the map.
    void RememberBattleRoleView(J view,string digest,int t,int seat,int frame)
    {
        if(live || preparation || referenceToken==null)return;
        roleFrames??=tools.Where(x=>x.S("ToolName")=="view_panel" && x.S("TargetKey")=="military" && x.B("Succeeded"))
            .Select(x=>(x.I("Turn"),x.I("EmpireIndex"),x.P("Delivery").I("InputFrame"))).ToHashSet();
        if(!roleFrames.Contains((t,seat,frame)))return;
        var m=view.P("Meta");
        if(m.S("GameId")!=game || m.S("LoadId")!=load || m.I("Turn")!=t || m.I("EmpireIndex")!=seat ||
           m.I("SandboxFrame")!=frame || !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" ||
           m.I("NumberOfMajorEmpires")!=4 || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any())return;
        var active=view.P("Military").List("ActiveBattles").ToArray();
        foreach(var b in active){
            string key=b.P("BattleGuid").Value();
            if(b.P("BattleGuid").ValueKind==K.Number && PositiveId(key) && active.Count(x=>x.P("BattleGuid").Value()==key)==1 &&
               ReadRoleSides(b,seat) is {} reading)roleReadings.TryAdd((digest.ToUpperInvariant(),key),reading);
        }
    }

    static RoleReading? ReadRoleSides(J b,int seat)
    {
        var viewer=b.P("ViewerTurn");var report=b.P("Report");
        string group=viewer.S("OwnGroupRole"),phase=b.S("BattleState");
        int attack=b.I("AttackerEmpireIndex"),defense=b.I("DefenderEmpireIndex");
        var originalA=report.P("Attacker");var originalD=report.P("Defender");
        string identity=seat==attack?"Attacker":seat==defense?"Defender":"Reinforcement";
        if(seat is <0 or >3 || attack is <0 or >3 || defense is <0 or >3 || attack==defense ||
           !FieldFalse(b,"IsFinished") || !viewer.B("OwnContenderVerified") || viewer.I("EmpireIndex")!=seat ||
           viewer.S("ViewerRole")!=identity || viewer.S("BattleState")!=phase || viewer.I("CurrentTurn")<0 ||
           group is not ("Attacker" or "Defender") || !report.B("Available") || !HasRows(report,"Warnings") ||
           report.List("Warnings").Any() || report.S("SimulationBattleState")!=phase || b.I("CurrentRound")<0 ||
           b.I("CurrentRound")!=report.I("RoundCount") || b.I("MaximumRoundCount")<=0 ||
           report.I("AttackerEmpireIndex")!=attack || report.I("DefenderEmpireIndex")!=defense ||
           originalA.S("Role")!="Attacker" || originalD.S("Role")!="Defender")return null;

        int a=originalA.I("LeaderEmpireIndex"),d=originalD.I("LeaderEmpireIndex");
        bool reverse=a==defense && d==attack;
        if(!reverse && (a!=attack || d!=defense) || reverse && b.S("BattleType")!="Siege")return null;
        // A reinforcement must really be a contender of one named group.
        // An army on a join list, an observer or an ally candidate is not one.
        bool Group(J x,int leader,string label)
        {
            if(!HasRows(x,"ThirdPartyReinforcementEmpireIndexes"))return false;
            var members=x.List("ThirdPartyReinforcementEmpireIndexes").ToArray();
            if(members.Any(y=>y.ValueKind!=K.Number || !y.TryGetInt32(out int n) || n<0 || n==a || n==d) ||
               members.Select(y=>y.GetInt32()).Distinct().Count()!=members.Length)return false;
            return (leader==seat || members.Any(y=>y.GetInt32()==seat))==(group==label);
        }
        if(!Group(originalA,a,"Attacker") || !Group(originalD,d,"Defender") ||
           originalA.List("ThirdPartyReinforcementEmpireIndexes").Select(x=>x.GetInt32()).Intersect(
           originalD.List("ThirdPartyReinforcementEmpireIndexes").Select(x=>x.GetInt32())).Any())return null;
        string side=reverse ? group=="Attacker"?"Defender":"Attacker" : group;
        if(identity!="Reinforcement" && identity!=side)return null;
        return new(viewer.I("CurrentTurn"),new(phase,b.I("CurrentRound"),b.I("MaximumRoundCount"),
            attack,defense,identity,group,side,reverse));
    }

    string BattleRolePageStatus(Check fact,RolePanel panel)
    {
        if(panel.At is not {} stamp || panel.Lines==null)return "UnknownClock";
        int t=fact.Turn,e=fact.Seat,f=fact.Frame;
        var all=decisionImages.Where(x=>x.Turn==t && x.Seat==e).ToArray();
        var at=all.Where(x=>x.Frame==f).ToArray();
        var index=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.I("SandboxFrame")==f).ToArray();
        if(all.Any(x=>x.Clock is {} s && !DecisionOrdered(s,stamp) && !DecisionOrdered(stamp,s)) ||
           all.Where(x=>x.Clock!=null).Select(x=>x.Owner).Distinct().Take(2).Count()>1 ||
           index.Any(i=>!at.Any(x=>!x.Opening && x.Digest.Same(i.S("Sha256")))) ||
           openings.TryGetValue((t,e),out int opening) && opening==f && !at.Any(x=>x.Opening))return "ArchiveConflict";
        foreach(var x in at){
            if(x.Clock is not {} clock)return "ArchiveIncomplete";
            if(x.Opening){
                if(!openings.TryGetValue((t,e),out int start) || start!=f ||
                   !signOpeningHashes.TryGetValue((t,e),out var sha) || !sha.Same(x.Digest))return "ArchiveIncomplete";
                continue;
            }
            var rows=index.Where(i=>x.Digest.Same(i.S("Sha256"))).ToArray();
            if(rows.Length==0 || rows.Any(i=>i.I("Seq")<1 || views.Count(j=>j.I("Seq")==i.I("Seq"))!=1 ||
               !EchoedProjectClock(i,clock.Observation,clock.Time) ||
               i.P("CapturedAtUtc").Known() && DecisionUtc(i,"CapturedAtUtc")!=clock.Time))return "ArchiveIncomplete";
        }
        if(at.Length==0)return "NoFrame";
        var ids=at.Where(x=>x.Clock==stamp).Select(x=>x.Digest.ToUpperInvariant()).Distinct().Take(2).ToArray();
        if(ids.Length==0)return "SameFrameOtherRead";
        if(ids.Length!=1)return "ArchiveConflict";
        if(!roleReadings.TryGetValue((ids[0],panel.Battle),out var shown))return "UnverifiedPlayerRoles";
        return shown.BattleTurn==panel.BattleTurn && shown.Roles==panel.Lines?"SameRead":"DifferentPlayerRoles";
    }
}
