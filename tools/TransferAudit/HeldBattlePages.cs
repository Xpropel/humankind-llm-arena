using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the observation that opened the signed batch can identify a unit.
    // A later map, another army or another contender cannot supply it.
    static bool HeldUnit(J fight,string id,int seat,int width,int height,out string cell)
    {
        cell="";
        if(!PositiveId(id))return false;
        var current=fight.List("BattleUnits").Where(x=>x.P("OwnBattleUnitGuid").Value()==id).ToArray();
        var report=fight.P("Report").List("Units").Where(x=>x.P("BattleUnitGuid").Value()==id).ToArray();
        if(current.Length>1 || report.Length>1 || current.Length+report.Length==0)return false;
        foreach(var row in current.Concat(report)){
            int x=row.I("Column"),y=row.I("Row"),tile=row.I("TileIndex");
            if(row.I("EmpireIndex")!=seat || !row.B("IsVisibleToViewer") || row.B("IsDead") ||
               x<0 || x>=width || y<0 || y>=height || tile!=(long)y*width+x)return false;
            string now=FormattableString.Invariant($"({x},{y})");
            if(cell!="" && cell!=now)return false;
            cell=now;
        }
        return true;
    }

    static PriorPanel? HeldPanel(J item,string shown,J first,int slot,int t,int e,int r,int open,int retired)
    {
        if(item.S("ToolName")!="view_panel" || shown.Length is <2 or >1000000)return null;
        J q;try{q=Parse(item.S("ArgumentsJson"));}catch(JsonException){return null;}
        if(!WholeObject(q,2) || !UniqueKeys(q) || q.S("tab")!="military")return null;
        var d=item.P("Delivery");string selector=q.S("targetId");
        if(d.P("OrderText").Known() || d.P("MovementAlert").Known() || d.P("ReadAlert").Known())return null;
        if(selector.StartsWith("range:",StringComparison.Ordinal))
            return IssuedArmyPanel(item,shown,first,slot,t,e,r,open,retired);
        var parts=selector.Split(':');
        if(parts.Length is <2 or >5 || parts[0]!="battle" || !PositiveId(parts[1]) ||
           first.P("Military").List("ActiveBattles").ToArray() is not [var battle] ||
           battle.P("BattleGuid").Value()!=parts[1] || d.P("Range").Known())return null;
        string id=parts[1],phase=battle.S("BattleState");
        bool eol=shown.EndsWith("\r\n",StringComparison.Ordinal);
        var wire=eol?shown[..^2]:shown;
        if(wire!=wire.TrimEnd() || VerifiedBody(d,shown)!=null ||
            !ReverseOldPanel(d,wire,t,e,r+1,retired,out var original) || original!=original.TrimEnd() ||
            PanelAnswer(item,original,out var clean)!=(d.P("PanelAlert").Known()?"Separated":"AsRecorded"))return null;
        string prefix=$"[Player view T{t} E{e} F{open}]\n[Panel page 1/1]\n";
        if(!clean.StartsWith(prefix,StringComparison.Ordinal) || clean.Split("[Panel page ").Length!=2)return null;
        var lines=clean[prefix.Length..].Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        if(lines.Any(s=>s.Contains('\r') || s.Contains('\0')) || lines.Length==0)return null;
        var panel=new PriorPanel(slot,original.Length,shown.Length,eol);
        string[] headings=lines.Where(s=>s.StartsWith("## Battle ",StringComparison.Ordinal)).ToArray();
        if(parts is ["battle",_] or ["battle",_,"terrain" or "targets" or "support" or "roster"]){
            if(headings is not [var heading] || !heading.StartsWith($"## Battle {id} ",StringComparison.Ordinal) ||
                !heading.Contains($" | State={phase} | ",StringComparison.Ordinal) ||
                heading.Split(" | State=").Length!=2)return null;
            return panel;
        }
        var m=first.P("Meta");
        if(parts is not (["battle",_,"unit",_] or ["battle",_,"unit",_,"around"]) ||
           !HeldUnit(battle,parts[3],e,m.I("WorldWidth"),m.I("WorldHeight"),out var cell))return null;
        if(parts.Length==4){
            string start=$"## Battle {id} | E{e} T{t} | {phase}";
            if(headings is not [var h] || h!=lines[0] ||
               h!=start && h!=start+" round "+battle.I("CurrentRound").ToString(CultureInfo.InvariantCulture) ||
               lines.Length<2 || lines[1]!=$"Own battleUnitId={parts[3]} at {cell}")return null;
            return panel;
        }
        string lead=$"Battle {id} | own battleUnitId={parts[3]} | cursor preview from {cell} | frame=F";
        if(headings.Length!=0 || phase!="ContenderRound" || !lines[0].StartsWith(lead,StringComparison.Ordinal) ||
            !int.TryParse(lines[0][lead.Length..],NumberStyles.None,CultureInfo.InvariantCulture,out int cursor) ||
            cursor<open || cursor>=retired || lines[0]!=lead+cursor.ToString(CultureInfo.InvariantCulture))return null;
        return panel with{CursorFrame=cursor};
    }

    // Use the current observation of the actual controller for the fixed footer.
    // It need not equal the next tool's later input.
    static bool HeldClock(J previous,string footer,int turn,int seat,int round,int frame,string battle,
        string phase,bool expired,HashSet<string> before,HashSet<string> after)
    {
        if(previous.S("role")!="tool" || footer.Length>1024 || !after.Contains("battle_command"))return false;
        string palette="";
        if(!before.SetEquals(after)){
            if(before.Contains("battle_command") || !after.SetEquals(before.Append("battle_command")))return false;
            palette="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: \u0060battle_command\u0060]";
        }
        string tick=FormattableString.Invariant($"\n\n[T{turn} E{seat} turn response ");
        if(!footer.StartsWith(palette+tick,StringComparison.Ordinal))return false;
        string cap=Match(footer,@"turn response [1-9][0-9]?/([1-9][0-9]{0,2})\]");
        if(!int.TryParse(cap,NumberStyles.None,CultureInfo.InvariantCulture,out int max) || max>100 || max-round<=3)return false;
        string Tag(int r)=>tick+FormattableString.Invariant($"{r}/{max}] {max-r+1} response(s) left including this one.");
        string prior=previous.S("content");
        if(prior.Split(tick,StringSplitOptions.None).Length!=2 || !prior.Contains(Tag(round),StringComparison.Ordinal))return false;
        string end=phase=="Deployment"?"end_deployment":"end_round";
        return footer==palette+Tag(round+1)+(expired?
            $" Tactical instructions from frames before T{turn} E{seat} F{frame} have expired. Check current controls before acting.":"")+
            $" Your observed decisions at frame {frame}: ActiveBattle {battle}.\n"+
            $"Manual input for E{seat} at T{turn} F{frame}. Instant resolution and AI delegation are disabled.\n"+
            $"battleId={battle}, phase={phase}. Inspect view_panel(tab=\"military\",targetId=\"battle:{battle}\"). Use {end} to finish this phase.";
    }
}
