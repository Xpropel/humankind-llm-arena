using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Check the new receipt line against both city snapshots and the request.
    // Legacy receipts are explicitly ungraded on this dimension.
    const string EditPrefix="City queue edit |";
    static string MatchCityEdit(string body,J before,J after,string city,int source,int destination)
    {
        if(!body.Contains(EditPrefix,StringComparison.Ordinal))return "NoEditDetail";
        var start=before.P("Meta");var end=after.P("Meta");
        int t=start.I("Turn"),seat=start.I("EmpireIndex");
        var old=OrderedState(before,t,seat,city);var final=OrderedState(after,t,seat,city);
        if(!PositiveId(city) || start.S("GameId")!=end.S("GameId") || start.S("LoadId")!=end.S("LoadId") ||
            start.I("WorldWidth")!=end.I("WorldWidth") || start.I("WorldHeight")!=end.I("WorldHeight") ||
            start.I("SandboxFrame")<0 || end.I("SandboxFrame")<=start.I("SandboxFrame") ||
            old==null || final==null || source<0 || source>=old.Rows.Length ||
            destination< -1 || destination>=old.Rows.Length || source==destination)return "Mismatch";
        bool removed=destination<0;
        var selected=old.Rows[source];
        var expected=old.Rows.ToList();
        expected.RemoveAt(source);
        if(!removed)expected.Insert(destination,selected);
        if(expected.Count!=final.Rows.Length ||
            !expected.Select((x,i)=>SameQueueItem(x,final.Rows[i],false)).All(v=>v))return "Mismatch";
        string spot=selected.I("TargetTileIndex")<0?"":$" @ ({selected.I("TargetColumn")},{selected.I("TargetRow")})";
        string verb=removed?$"removed from [{source}]":$"moved [{source}] -> [{destination}]";
        string wanted=$"{EditPrefix} city {city} | {selected.S("DefinitionName")}{spot} | row {selected.P("ConstructionId").Value()} | {verb} | F{start.I("SandboxFrame")} -> F{end.I("SandboxFrame")}";
        return body.Split(EditPrefix).Length==2 && body.Split('\n').Count(line=>line.Trim()==wanted)==1?"Match":"Mismatch";
    }

    void InspectCityEdit(ActionWitness w)
    {
        int origin=w.Kind=="remove_construction"?w.Args.I("index"):w.Args.I("from");
        int destination=w.Kind=="remove_construction"?-1:w.Args.I("to");
        string state=w.Delivery??MatchCityEdit(w.Body,w.Before,w.After,w.Parameters.S("settlementGuid"),origin,destination);
        CheckValue("CityEditDelivery",w.T,w.Seat,w.Round,w.Frame,w.Kind,"verified",state=="Match"?"verified":"",state);
        if(w.Body.Contains(EditPrefix,StringComparison.Ordinal))
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".RowTransition","verified",
                state=="Match"?"verified":"",state);
    }

    static void CityEditControls(Action<bool,string> ok)
    {
        object Item(int i,string key,int n,int x)=>new{QueueIndex=i,DefinitionName=key,ConstructionId=n,
            TargetTileIndex=16*76+x,TargetColumn=x,TargetRow=16};
        J View(int f,params object[] rows)=>JsonSerializer.SerializeToElement(new{
            Meta=new{EmpireIndex=3,GameId="C",LoadId="X",Turn=2,SandboxFrame=f,WorldWidth=76,WorldHeight=43},
            Settlements=new[]{new{SettlementGuid=757,ConstructionQueue=rows,ObservedConstructionQueueLength=rows.Length}}});
        var a=View(287,Item(0,"Artisans",14,55),Item(1,"Artisans",15,53));
        var b=View(290,Item(0,"Artisans",15,53),Item(1,"Artisans",14,55));
        var c=View(290,Item(0,"Artisans",15,53));
        string cue="City queue edit | city 757 | Artisans @ (55,16) | row 14 | moved [0] -> [1] | F287 -> F290";
        string drop=cue.Replace("moved [0] -> [1]","removed from [0]");
        bool Accepted(string text,J final,int to=1)=>MatchCityEdit(text,a,final,"757",0,to)=="Match";
        ok(Accepted(cue,b) && Accepted(drop,c,-1) && !Accepted(cue,c,-1) && !Accepted(drop,b),"29.receipt.operation");
        ok(!Accepted(cue.Replace("55,16","53,16"),b) && !Accepted(cue.Replace("row 14","row 15"),b) &&
            !Accepted(cue.Replace("F287","F286"),b),"29.receipt.row");
        ok(!Accepted(cue+"\n"+cue,b) && !Accepted(cue,View(290,Item(0,"Artisans",15,53),Item(1,"Artisans",22,55))) &&
            !Accepted(cue,View(290,Item(0,"Artisans",14,55),Item(1,"Artisans",15,53))),"29.receipt.same-name");
        ok(MatchCityEdit("Queue edits confirmed.",a,b,"757",0,1)=="NoEditDetail","29.receipt.legacy-ungraded");
    }
}
