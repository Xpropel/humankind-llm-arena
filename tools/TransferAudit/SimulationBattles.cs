using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the explicit -1 siege sentinel projects to JSON null. A missing
    // property or a live numbered round cannot borrow this exception.
    static string? NoRound(J real,string phase,J shown)=>
        real.S("State") is "Siege" or "SiegeContinued" && phase==real.S("State") &&
        real.P("Round").ValueKind==JsonValueKind.Number && real.P("Round").D()==-1 &&
        shown.ValueKind==JsonValueKind.Null?"NativeSentinel":null;
    // The passive probe reads only the viewer's own contender. A missing
    // simulation view or a different clock is never filled from the AI copy.
    void CompareBattleSeat(J v,J direct,int t,int seat,int frame,int scale,bool primary)
    {
        string stage=primary?"SimulationBattle":"SimulationBattleRepeat";
        var shown=v.At("Military.ActiveBattles");
        var reports=direct.P("Battles");
        void MatchValue(string key,string x,string y,string? verdict=null)=>CheckValue(stage,t,seat,0,frame,key,x,y,verdict);
        if(reports.ValueKind!=JsonValueKind.Array){
            if(shown.ValueKind==JsonValueKind.Array && shown.GetArrayLength()>0)MatchValue("Read","battle","","Unavailable");
            return;
        }
        if(shown.ValueKind!=JsonValueKind.Array){MatchValue("Roster","known","","Missing");return;}
        var instances=reports.EnumerateArray().ToArray();
        var views=shown.EnumerateArray().ToArray();
        // An observed fight may belong to other contenders. A partial view
        // without a verified contender never stands in for this seat's army.
        foreach(var seen in views.Where(x=>!x.P("ViewerTurn").B("OwnContenderVerified"))){
            bool clean=!seen.List("BattleUnits").Any(x=>x.P("OwnBattleUnitGuid").D()>0) &&
                !seen.P("Report").List("Units").Any(x=>x.I("EmpireIndex")==seat && x.P("BattleUnitGuid").D()>0);
            CheckValue("BattleObserverScope",t,seat,0,frame,"NoContenderIdentity","1",clean?"1":"0");
        }
        var battles=views.Where(x=>x.P("ViewerTurn").B("OwnContenderVerified")).ToArray();
        if(instances.Length==0 && battles.Length==0)return;
        var actual=instances.Select(b=>b.P("Id").Value()).Order().ToArray();
        var expected=battles.Select(b=>b.P("BattleGuid").Value()).Order().ToArray();
        MatchValue("Count",instances.Length.ToString(),battles.Length.ToString());
        MatchValue("Ids","bound",actual.All(id=>id.Length>0&&id!="0") && actual.Distinct().Count()==actual.Length &&
            actual.SequenceEqual(expected)?"bound":"different");
        foreach(var real in instances){
            var id=real.P("Id").Value();
            var found=battles.Where(b=>b.P("BattleGuid").Value()==id).ToArray();
            if(found.Length!=1)continue;
            var battle=found[0];
            void Field(string key,string x,string y)=>MatchValue("B"+id+"."+key,x,y);
            Field("State",real.S("State"),battle.S("BattleState"));
            MatchValue("B"+id+".Round",real.P("Round").Value(),battle.P("CurrentRound").Value(),
                NoRound(real,battle.S("BattleState"),battle.P("CurrentRound")));
            Field("Maximum",real.P("MaxRound").Value(),battle.P("MaximumRoundCount").Value());
            Field("Viewer",seat.ToString(),battle.At("ViewerTurn.EmpireIndex").Value());
            Field("Contender","True",battle.At("ViewerTurn.OwnContenderVerified").Value());
            Field("Role",real.S("Role"),battle.At("ViewerTurn.OwnGroupRole").Value());
            CompareOwnBattleReport(v,battle,real,t,seat,frame,scale,primary);
            // Unit publication is phase-dependent. Compare only own entries
            // the viewer actually received, without asserting complete coverage.
            foreach(var row in battle.List("BattleUnits")){
                var sender=row.I("EmpireIndex");var uid=row.P("OwnBattleUnitGuid").Value();
                if(sender!=seat){if(uid!="")Field("ForeignHasOwnId","0","1");continue;}
                if(uid=="" || uid=="0"){MatchValue("B"+id+".Unit","identified","","NotPublished");continue;}
                var members=real.List("Units").Where(u=>u.P("Id").Value()==uid).ToArray();
                Field(uid+".Identity","1",members.Length.ToString());
                if(members.Length!=1)continue;
                var unit=members[0];
                Field(uid+".State",unit.S("State"),row.S("State"));
                if(row.I("TileIndex")>=0 && row.P("Column").D()>=0 && row.P("Row").D()>=0){
                    Field(uid+".Column",unit.P("Column").Value(),row.P("Column").Value());
                    Field(uid+".Row",unit.P("Row").Value(),row.P("Row").Value());
                }
                int hp=unit.I("UnitHealth");
                if(hp>=0 && hp<=scale && row.P("CombatHealthRatio").D()!=null)
                    Field(uid+".Health",Number((decimal)hp/scale),row.P("CombatHealthRatio").Value());
                else MatchValue("B"+id+"."+uid+".Health","known","","Unavailable");
            }
        }
    }
}