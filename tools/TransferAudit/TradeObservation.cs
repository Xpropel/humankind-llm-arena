using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void CompareActiveTrade(J v,J simulation,int t,int seat,int frame,bool first)
    {
        string stage=first?"SimulationTrade":"SimulationTradeRepeat";
        void Report(string key,string x,string y,string? verdict=null)=>CheckValue(stage,t,seat,0,frame,key,x,y,verdict);
        var source=simulation.P("TradeOperations");
        var visible=v.At("Military.ActiveTradeThefts");
        bool hasRows=visible.ValueKind==JsonValueKind.Array && visible.GetArrayLength()>0;
        var known=v.P("Military").List("OwnArmies").Where(a=>a.S("State")=="StealingTrade" && a.I("OwnerEmpireIndex")==seat).ToArray();
        if(source.ValueKind!=JsonValueKind.Array){
            if(hasRows || known.Length>0)Report("Read","army","", "Unavailable");return;
        }
        if(source.GetArrayLength()==0 && !hasRows && known.Length==0)return;
        if(visible.ValueKind!=JsonValueKind.Array){Report("Published","yes","","Missing");return;}
        var rows=visible.EnumerateArray().ToArray();var truth=source.EnumerateArray().ToArray();
        Report("Count",truth.Length.ToString(),rows.Length.ToString());
        string[] Ids(IEnumerable<J> entries,string name)=>entries.Select(x=>x.P(name).Value()).Order(StringComparer.Ordinal).ToArray();
        var ids=Ids(truth,"Army");
        Report("Roster","bound",ids.Distinct().Count()==ids.Length && ids.All(id=>ulong.TryParse(id,out var n)&&n>0) &&
            ids.SequenceEqual(Ids(known,"ArmyGuid")) && ids.SequenceEqual(Ids(rows,"ArmyGuid"))?"bound":"different");
        foreach(var actual in truth){
            string uid=actual.P("Army").Value();
            var found=rows.Where(a=>a.P("ArmyGuid").Value()==uid).ToArray();
            var roster=known.Where(a=>a.P("ArmyGuid").Value()==uid).ToArray();
            if(found.Length!=1 || roster.Length!=1)continue;
            var mapped=found[0];var army=roster[0];string prefix="A"+uid+".";
            int width=v.P("Meta").I("WorldWidth"),height=v.P("Meta").I("WorldHeight");
            int x=actual.I("Column"),y=actual.I("Row");
            bool valid=actual.B("AllocationVerified") && actual.I("Owner")==seat && x>=0 && x<width && y>=0 && y<height &&
                (long)y*width+x==actual.I("Tile") && army.I("TileIndex")==actual.I("Tile") &&
                army.I("Column")==x && army.I("Row")==y && !mapped.P("PoolAllocationIndex").Known() && !mapped.P("StealingTradeInfoIndex").Known();
            Report(prefix+"AllocationVerified","True",valid && mapped.B("AllocationVerified")?"True":"False");
            foreach(var (a,b) in new[]{("Owner","StealerEmpireIndex"),("Tile","TileIndex"),("Column","Column"),("Row","Row"),
                ("Active","IsStealing"),("Remaining","SetupRemainingTurns")})
                Report(prefix+b,actual.P(a).Value(),mapped.P(b).Value());
        }
    }
}
