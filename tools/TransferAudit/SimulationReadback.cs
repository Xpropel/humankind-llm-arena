using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The simulation department and its AI projection can have different clocks.
    // Retain the AI comparison even when a direct same-frame reading is available.
    // In the supported engine GameSnapshot.Synchronize publishes Sandbox.Frame - 1.
    // Do not use either nearest-frame matching or sample values to choose the offset.
    static bool PublishedAt(int simulation,int published)=>published>=0 && (long)published+1==simulation;
    void CompareDirect(J view,J player,int t,int e,int frame,int scale,bool first)
    {
        var direct=player.P("Simulation");
        void Write(string stage,string key,string expected,string shown,string? state=null)=>
            CheckValue(first?stage:stage+"Repeat",t,e,0,frame,key,expected,shown,state);
        if(!direct.Known()){Write("SimulationClock","Seat","available","","Unavailable");return;}
        Write("SimulationClock","Viewer",e.ToString(),direct.P("Seat").Value());
        if(direct.I("Seat")!=e)return;
        bool same=PublishedAt(direct.I("Frame"),frame);
        Write("SimulationClock","Frame",((long)frame+1).ToString(),direct.P("Frame").Value(),same?null:"OffClock");
        if(!same)return;
        CompareBattleSeat(view,direct,t,e,frame,scale,first);
        CompareActiveTrade(view,direct,t,e,frame,first);
        CompareBuyer(view,direct,t,e,frame,scale,first);
        CompareRouteClock(view,player,t,e,frame,first);
        var science=direct.P("Science");
        void Queue(string key,string expected,string shown,string? verdict=null)=>Write("SimulationQueue",key,expected,shown,verdict);
        var v=view.P("Technology");
        void Amount(string key,J raw,J mapped,bool signed=false){
            var value=raw.D();
            bool readable=value is >int.MinValue and <int.MaxValue && (signed || value>=0);
            if(!readable){
                Queue(key,"",mapped.Value(),raw.Known()&&!mapped.Known()?"NativeSentinel":"Unknown");return;
            }
            Queue(key,Number(value!.Value/scale),mapped.Value());
        }
        if(!science.Known() || science.P("Rows").ValueKind!=JsonValueKind.Array)
            Queue("Read","available","","Unavailable");
        else if(!v.B("QueueObserved") || v.I("QueueViewerEmpireIndex")!=e)
            Queue("Viewer",e.ToString(),v.P("QueueViewerEmpireIndex").Value(),"Missing");
        else{
            var truth=science.List("Rows").ToArray();
            var queue=v.List("Queue").ToArray();
            if(v.S("QueueSource")=="Simulation.TechnologyQueue"){
                Amount("Stock",science.P("Stock"),v.P("ResearchStockExact"));
                Amount("Rate",science.P("Rate"),v.P("ResearchNetExact"),true);
            }else Queue("Source","Simulation.TechnologyQueue",v.S("QueueSource"),"DifferentSource");
            Queue("Count",truth.Length.ToString(),v.P("Queue").ValueKind==JsonValueKind.Array?queue.Length.ToString():"");
            var indices=truth.Select(x=>x.I("Index")).ToArray();
            Queue("DistinctIndices","1",indices.All(i=>i>=0) && indices.Distinct().Count()==truth.Length?"1":"0");
            for(int n=0;n<Math.Min(truth.Length,queue.Length);n++){
                var row=truth[n];var sent=queue[n];string label="Tech"+n+".";
                Queue(label+"Position",n.ToString(),sent.P("QueueIndex").Value());
                Queue(label+"Definition",row.S("Definition"),sent.S("DefinitionName"));
                Queue(label+"Era",row.P("EraIndex").Value(),sent.P("EraIndex").Value());
                Amount(label+"Cost",row.P("Cost"),sent.P("CostExact"));
                Amount(label+"Invested",row.P("Invested"),sent.P("InvestedScienceExact"));
            }
        }
        var forces=direct.P("Armies");
        void Army(string key,string x,string y,string? verdict=null)=>Write("SimulationArmy",key,x,y,verdict);
        if(forces.ValueKind!=JsonValueKind.Array){Army("Roster","known","","Unavailable");return;}
        var sentUnits=view.At("Military.OwnArmies");
        if(sentUnits.ValueKind!=JsonValueKind.Array){Army("Roster","known","","Missing");return;}
        var units=sentUnits.EnumerateArray().ToArray();var observed=forces.EnumerateArray().ToArray();
        static string[] IDs(J[] items,string key)=>items.Select(x=>x.P(key).Value()).Order().ToArray();
        static bool Unique(string[] a)=>a.All(s=>s!="" && s!="0") && a.Distinct().Count()==a.Length;
        var ids=IDs(observed,"Id");
        Army("Count",observed.Length.ToString(),units.Length.ToString());
        Army("IDs","bound",Unique(ids)&&ids.SequenceEqual(IDs(units,"ArmyGuid"))?"bound":"different");
        foreach(var army in observed){
            string id=army.P("Id").Value();
            var matching=units.Where(x=>x.P("ArmyGuid").Value()==id).ToArray();
            if(matching.Length!=1)continue;
            var row=matching[0];
            Army(id+".Owner",e.ToString(),row.P("OwnerEmpireIndex").Value());
            if(direct.I("ExploreReadback")==1){
                var (setting,cached,awake)=ReadSwitches(army,row,player,e);
                foreach(var (key,state) in new[]{("AutoExplore",setting),("AwakeState",awake),("ProjectionAutoExplore",cached)})
                    Write("SimulationExplore",id+"."+key,"same",state=="Match"?"same":"different",state);
            }
            foreach(string key in new[]{"Column","Row","State"})Army(id+"."+key,army.P(key).Value(),row.P(key).Value());
            string[] members=army.List("Units").Select(x=>x.Value()).Order().ToArray();
            Army(id+".Units","bound",Unique(members) && row.P("Units").ValueKind==JsonValueKind.Array &&
                army.P("Units").ValueKind==JsonValueKind.Array && members.SequenceEqual(IDs(row.List("Units").ToArray(),"UnitGuid"))
                ?"bound":"different");
        }
    }
}