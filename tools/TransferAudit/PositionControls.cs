using System.Text.Json;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    static void PositionControls(Action<bool,string> check)
    {
        J Item(int index,int id,int x,int y,string name="Artisans")=>JsonSerializer.SerializeToElement(new{
            DefinitionName=name,ConstructionId=id,QueueIndex=index,TargetTileIndex=y*76+x,TargetColumn=x,TargetRow=y,
            InvestedProductionExact=0,ProductionCostExact=23});
        var rows=new[]{Item(0,14,55,16),Item(1,15,53,18),Item(2,16,54,17,"Garrison")};
        const string title="Repeated names carry read-only RowId values. Use current 0-based [n] positions for index or from/to.";
        const string first="  - `[0]` Quarter (`Artisans`) @ (55,16) | `0/23` Ind | RowId=14";
        const string second="  - `[1]` Quarter (`Artisans`) @ (53,18) | `0/23` Ind | RowId=15";
        const string other="  - `[2]` Post (`Garrison`) @ (54,17) | `0/23` Ind";
        string text=string.Join("\n",title,first,second,other);
        bool Good(string body)=>PrintedRowIdentities(body,rows,false,76,43);
        check(Good(text) && Good(text.Replace("\n","\r\n")) && !PrintedRowIdentities(text,rows,true,76,43),"29.city-row.category");
        check(!Good(text.Replace("RowId=15","RowId=14")) && !Good(text.Replace("RowId=14","RowId=140")),"29.city-row.wrong-id");
        check(!Good(text.Replace(title,"")) && !Good(text.Replace(" | RowId=15","")) && !Good(text.Replace(second,first)),"29.city-row.missing");
        check(!Good(text.Replace("55,16","53,18")) && !Good(text+" | RowId=16") && !Good(text.Replace("0/23","0/24")),"29.city-row.position");
        check(Good(text.Replace(" | RowId=14","").Replace(" | RowId=15","").Replace(title,"")),"29.city-row.unmarked-legacy");
        string swapped=string.Join("\n",title,second,first,other);
        string Plain(string body)=>body.Replace(" | RowId=14","").Replace(" | RowId=15","").Replace(title,"");
        check(!Good(swapped) && !Good(Plain(swapped)),"29.city-row.printed-order");
        check(!Good(Plain(text).Replace(second.Split(" | RowId=")[0],"")) &&
            !Good(Plain(text)+"\n"+other),"29.city-row.unmarked-count");
        check(PrintedRowIdentities(Plain(text),rows,true,76,43) &&
            !PrintedRowIdentities(Plain(swapped),rows,true,76,43),"29.queue-row.science-slot-sequence");
        check(!PrintedRowIdentities(text,[rows[0],rows[0],rows[2]],false,76,43) &&
            !PrintedRowIdentities(text,[rows[0],Item(1,14,53,18),rows[2]],false,76,43),"29.city-row.mutated-player-list");
    }
}
