using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Read lines actually delivered in the next request. Only parse visible
    // own rows, never infer targets or hidden forces from a missing row.
    void CheckTacticalPanel(J tool,string body,string? delivery,bool historical=false)
    {
        if(referenceToken==null || tool.S("ToolName")!="view_panel" || !tool.B("Succeeded"))return;
        var query=Parse(tool.S("ArgumentsJson"));
        if(query.S("tab")!="military")return;
        string id=Match(query.S("targetId"),@"^battle:([1-9]\d*)(?:$|:)");
        if(id.Length==0)return;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        var receipt=tool.P("Delivery");int frame=receipt.I("InputFrame"),length=receipt.I("BodyChars");
        void Missing(string cause)=>CheckValue(historical?"HistoricalBattle":"BattleToModel",t,e,r,frame,"B"+id+".Body","available","",cause);
        if(delivery!=null){Missing(delivery);return;}
        if(frame<0 || receipt.I("ReturnedFrame")!=frame || receipt.I("Schema")!=1 ||
            length<=0 || length>body.Length || !Digest(body[..length]).Same(receipt.S("BodySha256")) ||
            body.Length>length && !char.IsWhiteSpace(body[length])){
            Missing(body.StartsWith("[Superseded T",StringComparison.Ordinal)?"RetiredView":"UnboundBody");return;
        }
        var pages=body[..length].Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        bool FrameTag(string line)=>line.StartsWith("[Panel input T",StringComparison.Ordinal) ||
            line.StartsWith("[Player view T",StringComparison.Ordinal);
        if(pages.Count(FrameTag)!=1 || !pages.Any(x=>x==$"[Player view T{t} E{e} F{frame}]" || x==$"[Panel input T{t} E{e} F{frame}]")){
            Missing("NoPanelClock");return;
        }
        if(!ReferenceFor(t,e,frame,Stamp(receipt,"InputCapturedAtUtc"),"battle-view",out var sample)){
            Missing("NoNativeFrame");return;
        }
        var player=sample.List("Seats").Single(x=>x.I("Seat")==e);
        var sim=player.P("Simulation");
        if(sample.I("DetailSchema")!=3 || sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),frame) || sample.I("One")<=0){
            Missing("NoSameFrameSimulation");return;
        }
        if(pages.Any(line=>line.Contains("[Source=LiveAftermathNotification;",StringComparison.Ordinal))){
            CheckNotification(receipt,pages,id,t,e,r,frame,sim.P("Battles"),historical);return;
        }
        var direct=sim.List("Battles").Where(x=>x.P("Id").Value()==id).ToArray();
        if(direct.Length!=1){Missing("NoUniqueSource");return;}
        int firstFact=checks.Count;
        MatchOwnTacticalOutput(direct[0],pages,t,e,r,frame,sample.I("One"),historical);
        if(!historical && !live && !preparation)
            NoteBattleRoleConflict(tool,body,sample,sim,direct[0],firstFact);
        if(!historical && tool.I("Round")>0 &&
            AttackerPage(direct[0],pages,t,e,r,frame,receipt.S("BodySha256")) is {} page)currentBattlePages.Add(page);
    }

    void MatchOwnTacticalOutput(J direct,string[] lines,int t,int e,int r,int frame,int scale,bool historical=false)
    {
        string id=direct.P("Id").Value();
        void Fact(string key,string source,string shown,string? status=null)=>
            CheckValue(historical?"HistoricalBattle":"BattleToModel",t,e,r,frame,"B"+id+"."+key,source,shown,status);
        var headers=lines.Where(l=>l.StartsWith("## Battle ",StringComparison.Ordinal) && l.Contains(" | State=",StringComparison.Ordinal)).ToArray();
        var own=lines.Where(l=>l.StartsWith("- Own ",StringComparison.Ordinal) && l.Contains(" battleUnitId=",StringComparison.Ordinal)).ToArray();
        if(headers.Length>1){Fact("Header","one","ambiguous");return;}
        if(headers.Length==1){
            string header=headers[0];
            Fact("Identity",id,Match(header,@"^## Battle (\d+)\b"));
            Fact("Phase",direct.S("State"),Match(header,@" \| State=(\w+)"));
            if(direct.I("Round")>=0 && header.Contains("Round=",StringComparison.Ordinal)){
                Fact("Round",direct.P("Round").Value(),Match(header,@"\bRound=\x60?(\d+)/"));
                Fact("Maximum",direct.P("MaxRound").Value(),Match(header,@"\bRound=\x60?\d+/(\d+)"));
            }
        }else if(own.Length==0){
            Fact("Body","roster","","OtherBattlePage");return;
        }
        var role=lines.Where(l=>l.StartsWith("Current tactical OwnRole=",StringComparison.Ordinal)).ToArray();
        if(role.Length>0)Fact("Role",direct.S("Role"),role.Length==1?role[0].Split('=')[1]:"duplicate");
        var ids=new HashSet<string>();
        foreach(string line in own){
            string uid=Match(line,@" battleUnitId=([1-9]\d*)(?=\s|$)");
            var rows=direct.List("Units").Where(x=>x.P("Id").Value()==uid).ToArray();
            if(!ids.Add(uid) || uid==""){Fact("Unit","one","ambiguous");continue;}
            if(rows.Length!=1){
                Fact(uid+".Identity","bound","unbound",rows.Length==0 && line.Contains(" DEAD",StringComparison.Ordinal)?"NoCurrentMember":null);
                continue;
            }
            var member=rows[0];
            Fact(uid+".Identity","bound","bound");
            Fact(uid+".State",member.S("State"),Match(line,@" State=(\w+)"));
            bool dead=Regex.IsMatch(line,@"\bDEAD\b");
            if(member.S("State") is "Dead" or "Deployed")Fact(uid+".Dead",(member.S("State")=="Dead").ToString(),dead.ToString());
            string coords=Match(line,@" (?:@|entry) \((\d+,\d+)\)");
            if(member.I("Column")>=0 && member.I("Row")>=0 && (coords!="" || member.S("State")=="Deployed"))
                Fact(uid+".Position",member.I("Column")+","+member.I("Row"),coords);
            int hp=member.I("UnitHealth");
            if(hp<0 || hp>scale || scale<=0){Fact(uid+".Health","known","","Unknown");continue;}
            string percent=((decimal)hp*100/scale).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture);
            Fact(uid+".Health",percent,Match(line,@" HP=(\d+(?:\.\d+)?)%"));
        }
    }
}
