using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // The active roster can omit dead units still present in the report.
    // Compare each projection with the simulation, never equate roster lengths.
    void CompareOwnBattleReport(J view,J battle,J real,int t,int e,int frame,int scale,bool primary)
    {
        string stage=primary?"SimulationReport":"SimulationReportRepeat";
        string prefix="B"+real.P("Id").Value()+".";
        void Read(string key,string origin,string reported,string? state=null)=>
            CheckValue(stage,t,e,0,frame,prefix+key,origin,reported,state);
        var report=battle.P("Report");
        if(!report.B("Available") || report.P("Units").ValueKind!=JsonValueKind.Array){
            Read("Availability","available","","Unavailable");return;
        }
        Read("Phase",real.S("State"),report.S("SimulationBattleState"));
        Read("Round",real.P("Round").Value(),report.P("RoundCount").Value(),
            NoRound(real,report.S("SimulationBattleState"),report.P("RoundCount")));
        if(real.P("Units").ValueKind!=JsonValueKind.Array){
            Read("Direct","known","","Unavailable");return;
        }
        int width=view.P("Meta").I("WorldWidth"),height=view.P("Meta").I("WorldHeight");
        var own=report.List("Units").Where(a=>a.I("EmpireIndex")==e && a.B("IsVisibleToViewer")).ToArray();
        var raw=real.List("Units").ToArray();
        string Key(J item)=>item.P("BattleUnitGuid").Value();
        bool Named(string id)=>ulong.TryParse(id,out var value) && value>0;
        foreach(var row in own){
            string uid=Key(row);var key=uid+".";
            var matched=raw.Where(u=>u.P("Id").Value()==uid).ToArray();
            if(!Named(uid) || matched.Length>1 || own.Count(x=>Key(x)==uid)!=1){
                Read(key+"Identity","one","ambiguous");continue;
            }
            if(matched.Length!=1){
                string state=row.B("IsDead")?"NoCurrentMember":"Mismatch";
                Read(key+"Identity","bound","absent",state);continue;
            }
            Read(key+"Identity","bound","bound");
            var u=matched[0];
            Read(key+"State",u.S("State"),row.S("BattleUnitState"));
            if(u.S("State") is "Dead" or "Deployed")
                Read(key+"Dead",(u.S("State")=="Dead").ToString(),row.P("IsDead").Value());
            if(row.I("TileIndex")>=0 && !row.B("IsUndeployed")){
                int x=u.I("Column"),y=u.I("Row");
                if(x>=0 && y>=0 && x<width && y<height){
                    Read(key+"Column",x.ToString(),row.P("Column").Value());
                    Read(key+"Row",y.ToString(),row.P("Row").Value());
                    Read(key+"Tile",((long)y*width+x).ToString(),row.P("TileIndex").Value());
                }else Read(key+"Tile","coordinate","","Unavailable");
            }else if(!row.B("IsDead") && u.S("State")=="Deployed")
                Read(key+"Tile","located","notPublished","Missing");
            int hp=u.I("UnitHealth");
            if(scale>0 && hp>=0 && hp<=scale && row.P("HealthRatio").D().HasValue)
                Read(key+"Health",Number((decimal)hp/scale),row.P("HealthRatio").Value());
            else Read(key+"Health","known","","Unavailable");
        }
        foreach(var member in raw.Where(m=>m.S("State")=="Deployed")){
            string uid=member.P("Id").Value();
            if(!own.Any(x=>Key(x)==uid))Read(uid+".Display","available","","NotPublished");
        }
    }
}
