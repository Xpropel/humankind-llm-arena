using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record OwnAlert(int Turn,int Seat,int Round,int Frame,string Battle,string Army,int Peer,string State);
    readonly List<OwnAlert> verifiedAlerts=[];
    // A military page can show a fresh alert before a matching pre-action
    // view is captured. Treat that alert separately from an indexed roster.
    static OwnAlert? ConfirmAlert(string[] lines,string requested,int t,int seat,int round,int frame,J sim)
    {
        requested=RosterTarget(requested);
        if(seat<0 || frame<0 || t<=0 || !PositiveId(requested) || sim.I("Seat")!=seat ||
            !PublishedAt(sim.I("Frame"),frame) || !HasRows(sim,"Battles") || !HasRows(sim,"Armies"))return null;
        const string alert="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** ";
        var header=lines.Where(s=>s.StartsWith(alert,StringComparison.Ordinal)).ToArray();
        var detail=lines.Where(s=>s.StartsWith("  - Telemetry: `battleId=",StringComparison.Ordinal)).ToArray();
        if(header.Length!=1 || detail.Length!=1)return null;
        string id=Match(header[0],"^"+Regex.Escape(alert)+"`battleId=\\\"([1-9]\\d*)\\\"` @ ");
        if(!PositiveId(id))return null;
        var battle=Identified(sim,"Battles",id);
        if(!battle.Known() || battle.S("Role")!="Attacker" || battle.S("State")!="Confirmation")return null;
        var army=Identified(sim,"Armies",requested);
        if(!army.Known() || army.I("Column")<0 || army.I("Row")<0)return null;
        string at=$"({army.I("Column")},{army.I("Row")})";
        string prefix=$"`battleId=\"{id}\"` @ {at}";
        string peer=Match(header[0]," vs Defender=E([0-9]+) ");
        if(!int.TryParse(peer,out int foe) || foe<0 || foe==seat || foe.ToString()!=peer)return null;
        string tag=$"`Confirmation`, Attacker=E{seat} (You) vs Defender=E{peer} ";
        if(!header[0].StartsWith(alert+prefix+" (State="+tag,StringComparison.Ordinal) ||
            !detail[0].StartsWith("  - Telemetry: "+prefix+" | State="+tag,StringComparison.Ordinal) ||
            detail[0].Split($"EngagedArmies=[Atk: Army {requested}(",StringSplitOptions.None).Length!=2 ||
            lines.Count(s=>ArmyHeader(s) && Match(s,"armyId=\"?([0-9]+)")==requested &&
                Match(s,@"\((\d+,\d+)\)")==army.I("Column")+","+army.I("Row"))!=1)return null;
        return new(t,seat,round,frame,id,requested,foe,battle.S("State"));
    }

    static bool SameAlert(PendingFight q,OwnFight observed,OwnAlert seen)=>LaterFight(q,observed) &&
        seen.Seat==q.Seat && seen.Turn>=q.Turn && seen.Turn==observed.Turn &&
        seen.Frame>q.Frame && seen.Frame<=observed.Frame && seen.Battle==observed.Battle &&
        seen.Army==q.Army && seen.Peer==q.Peer && seen.State==observed.State;

    static TargetAssessment ObserveApproach(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        const string kind="goto_and_create_battle";
        bool Bound(string field)=>rows.Count(c=>c.Stage=="GameEffect" && c.Key==kind+"."+field &&
            c.Status=="Match" && c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame)==1;
        if(!new[]{"Intent","Actor","VisibleTarget","Route","NewApproach"}.All(Bound))return Unread("UnboundApproach");
        string id=w.Parameters.S("attackerArmyGuid");
        int target=SelectedArmyCell(w.Before,w.Args,w.Parameters,w.Seat);
        if(!PositiveId(id) || target<0 ||
            target>=(long)a.Width*a.Height)return Unread("InvalidApproach");
        J Own(J v){
            var x=v.P("Military").List("OwnArmies").Where(u=>u.P("ArmyGuid").Value()==id).ToArray();
            return x is [var one]?one:default;
        }
        var first=Own(w.Before);var last=Own(w.After);
        var left=Identified(a.Actual,"Armies",id);var right=Identified(b.Actual,"Armies",id);
        if(!first.Known() || !last.Known() || !left.Known() || !right.Known())return Unread("NoApproachPair");
        if(!ExactSite(left,first,a.Width,a.Height) || !ExactSite(right,last,b.Width,b.Height) ||
            !RouteRecorded(first,last,target,w.Seat,a.Width,a.Height))return Observed(false,"ApproachPosition");
        string route=IndependentRoute(a.Actual,b.Actual,first,last,id,w.Seat,a.Width,a.Height,target);
        return route switch{
            "ConfirmedRouteOnly"=>new("InTransit","ApproachRouteNoCombat"),
            "Mismatch"=>Observed(false,"ApproachRoute"),
            _=>Unread("PositionsOnlyNoNativeEndpoint")
        };
    }
}
