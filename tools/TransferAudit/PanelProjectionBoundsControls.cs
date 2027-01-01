using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Compare the former unconditional opening projection with the bounded
    // cache. Both audits use the actual legacy consumers, including mismatches.
    static void PanelProjectionBoundsControls(Action<bool,string> check)
    {
        void Test(bool ok,string name)=>check(ok,"R314.projections."+name);
        var time=DateTimeOffset.UnixEpoch.AddMinutes(1);
        const string title="[Map E1 T4 frame 20 page 1/1]";
        const string army="## Own armyId=90 (1,2)";
        const string cell="- **(1,2)** [Terr#2] [`LiveVisible`, Move=1] [Plains,Elev=3]";
        J Tile(int id,int x,int y,string terrain="TerrainType_Plains")=>PJ(new{TileIndex=id,Column=x,Row=y,
            TerritoryIndex=2,VisibilityState="LiveVisible",TerrainType=terrain,Elevation=3,Biome="Temperate"});
        var tiles=new[]{Tile(9,1,2),Tile(5,1,1,"TerrainType_Forest")};
        J View(int n=7,int x=1,J[]? cells=null,int ticks=0)=>PJ(new{
            Meta=new{WorldWidth=4,WorldHeight=3,SeatObservationSequence=n,CapturedAtUtc=time.AddTicks(ticks)},
            Map=new{ExploredTileCount=2,VisibleTileCount=2,DetectedTileCount=0,ExploredHexTiles=cells??tiles},
            Military=new{OwnArmies=new[]{new{ArmyGuid=90,Column=x,Row=2,TerritoryIndex=2,Units=new[]{new{MovementRatio=1}}}}}});
        J Map(string name="map_hex",bool inline=false,int n=7)=>PJ(new{Turn=4,EmpireIndex=1,Round=1,
            ToolName=name,Succeeded=true,ArgumentsJson="{}",StateDiffSummary=title,Delivery=new{
                InputFrame=20,ReturnedFrame=20,InputCapturedAtUtc=time,ReturnedCapturedAtUtc=time,
                InputObservation=n,ReturnedObservation=n,MapPage=inline?new{Turn=4,Viewer=1,Frame=20,
                    Width=4,Height=3,Known=0,Visible=0,Detected=0,Cells=Array.Empty<object>()}:null}});
        J Roster(bool inline=false,bool clock=false)=>PJ(new{Turn=4,EmpireIndex=1,Round=1,
            ToolName="view_panel",Succeeded=true,ArgumentsJson="""{"tab":"military"}""",
            Delivery=new{InputFrame=20,InputCapturedAtUtc=clock?time:(DateTimeOffset?)null,
                ArmyPanel=inline?new{Viewer=3}:null}});
        Trial New(params J[] ledger)=>new(new TransitControl([],ledger));
        void Store(Trial tr,J page,int t=4,int e=1,int f=20){
            tr.StoreOpeningMap(page,t,e,f);
            tr.StoreRosters(page,t,e,f,Digest(page.GetRawText()));
        }
        void Old(Trial tr,J page){
            var m=page.P("Map");var z=page.P("Meta");
            var cells=m.List("ExploredHexTiles").Select(h=>new CellAt(h.I("TileIndex"),h.I("Column"),h.I("Row"),
                h.I("TerritoryIndex"),h.S("VisibilityState"),h.S("TerrainType"),h.I("Elevation"),h.S("Biome"))).ToArray();
            tr.archivedMaps[(4,1,20)]=new(z.I("WorldWidth"),z.I("WorldHeight"),m.I("ExploredTileCount"),
                m.I("VisibleTileCount"),m.I("DetectedTileCount"),cells,z.I("SeatObservationSequence"),Stamp(z,"CapturedAtUtc"));
            tr.armySnapshots[(4,1,20)]=[new(Digest(page.GetRawText()),Stamp(z,"CapturedAtUtc"),ProjectForces(page))];
        }
        var normal=View();
        var skip=New(Map(inline:true),Roster(inline:true));
        for(int turn=1;turn<=32;turn++)for(int seat=0;seat<4;seat++)Store(skip,normal,turn,seat);
        Test(skip.archivedMaps.Count==0 && skip.armySnapshots.Count==0 &&
            skip.PanelBounds.DiscardedRosters.Count==128 && skip.checks.Count==0,"inline-only");
        Test(skip.FromPlayer(skip.tools[0],4,1,20) is {Known:0,Cells.Length:0},"inline-map-authority");
        skip.CheckPlayerArmyPage(skip.tools[1],army,null);
        Test(skip.checks is [{Stage:"MilitaryEvidence",Status:"Mismatch"}],"bad-inline-never-falls-back");
        foreach(string name in new[]{"map_hex","map_pins","map_atlas"}){
            var tool=Map(name);
            var prior=New(tool);var bounded=New(tool);
            Old(prior,normal);Store(bounded,normal);
            string body=title+"\n"+(name=="map_atlas"?
                "**Coverage** Explored `2/12` Live Visible `2` Unexplored Cloud `10` Grey Fog `0`":cell);
            prior.MapReply(4,1,1,tool,body,null);bounded.MapReply(4,1,1,tool,body,null);
            Test(bounded.checks.SequenceEqual(prior.checks) && bounded.checks.Count>2 &&
                bounded.checks.All(c=>c.Status=="Match") && bounded.armySnapshots.Count==0 &&
                bounded.archivedMaps[(4,1,20)].Cells.SequenceEqual(prior.archivedMaps[(4,1,20)].Cells),"legacy-"+name);
        }
        var oldMap=Map();var oldArmy=Roster();var mixed=New(Map(inline:true),Roster(inline:true),oldMap,oldArmy);
        Store(mixed,normal,5);Store(mixed,normal,4,2);Store(mixed,normal,4,1,21);
        Test(mixed.archivedMaps.Count==0 && mixed.armySnapshots.Count==0,"scope");
        Store(mixed,normal);Store(mixed,normal);
        Test(mixed.archivedMaps.Count==1 && mixed.armySnapshots.Count==1 &&
            mixed.armySnapshots[(4,1,20)].Count==1 && mixed.FromPlayer(oldMap,4,1,20) is {Known:2},"mixed-and-repeated");
        mixed.CheckPlayerArmyPage(oldArmy,army,null);
        Test(mixed.checks.Count>=3 && mixed.checks.All(x=>x.Status=="Match"),"legacy-frame-only");
        mixed.checks.Clear();
        var newer=View(8,2,ticks:1);
        mixed.StoreRosters(newer,4,1,20,Digest(newer.GetRawText()));
        mixed.CheckPlayerArmyPage(oldArmy,army,null);
        Test(mixed.checks is [{Stage:"MilitaryEvidence",Status:"Ambiguous"}],"conflicting-rosters");
        var stamped=Roster(clock:true);var exact=New(stamped);
        Store(exact,normal);Store(exact,newer);
        exact.CheckPlayerArmyPage(stamped,army,null);
        Test(exact.armySnapshots[(4,1,20)].Count==2 && exact.checks.Count>=3 &&
            exact.checks.All(c=>c.Status=="Match"),"exact-time-only");
        var changed=New(oldMap);
        Store(changed,newer);
        Test(changed.archivedMaps.Count==0 && changed.FromPlayer(oldMap,4,1,20)==null,"wrong-observation");
        Store(changed,View(ticks:1));
        Test(changed.FromPlayer(oldMap,4,1,20)==null,"wrong-time");
        var duplicate=View(cells:[tiles[0],tiles[0]]);
        var same=New(oldMap);var boundedDuplicate=New(oldMap);
        Old(same,duplicate);Store(boundedDuplicate,duplicate);
        foreach(var tr in new[]{same,boundedDuplicate})tr.MapReply(4,1,1,oldMap,title+"\n"+cell,null);
        Test(boundedDuplicate.checks.SequenceEqual(same.checks) &&
            same.checks.Any(x=>x.Key.EndsWith("ExploredOnce",StringComparison.Ordinal) && x.Status=="Mismatch"),"duplicate-cell");
        var baseline=ReadMap(normal,true)!;
        var other=ReadMap(View(cells:[tiles[1],tiles[0]]),true)!;
        Test(!baseline.Cells.SequenceEqual(other.Cells) &&
            !baseline.Cells.SequenceEqual([baseline.Cells[0] with{Biome="temperate"},baseline.Cells[1]]) &&
            ReadMap(normal,false)==null,"order-and-ordinal-value");
        var failed=New(PE(oldMap,x=>x["Succeeded"]=false),PE(oldArmy,x=>x["Succeeded"]=false));
        Store(failed,normal);
        Test(failed.archivedMaps.Count==0 && failed.armySnapshots.Count==0,"failed-queries");
        var escaped=Parse(oldMap.GetRawText().Replace("map_hex",@"map_\u0068ex",StringComparison.Ordinal));
        var reusable=New(escaped,oldArmy);
        using(var borrowed=JsonDocument.Parse(normal.GetRawText()))Store(reusable,borrowed.RootElement);
        Test(reusable.FromPlayer(escaped,4,1,20)?.Cells.SequenceEqual(baseline.Cells)==true &&
            reusable.armySnapshots[(4,1,20)].Single().Items.Single().Id=="90","escaped-name-and-borrowed-view");
        // An invalid UTF-16 escape is not decoded by the JSON reader until
        // the string is requested. Even an unretained opening must read it.
        var bad=Parse(normal.GetRawText().Replace("Temperate",@"\uD800",StringComparison.Ordinal));
        bool Fails(Action consume){
            try{consume();return false;}catch(InvalidOperationException){return true;}
        }
        Test(Fails(()=>Old(New(),bad)) && Fails(()=>Store(New(),bad)),"unretained-string-validation");
    }
}
