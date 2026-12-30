using System.Text.Json;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    // Synthetic openings only. Do not adjust the audit baseline or reuse a prior map.
    void CheckOpeningSight(Action<bool,string> check)
    {
        void Test(bool ok,string key)=>check(ok,"21.opening-sight."+key);
        const string turn="# [L2] Turn 3 Empire Situational Overview — Empire #3";
        const string title="## [L2.9] Spatial Orientation, Full Military Rosters & Comprehensive Diplomacy";
        const string dip="### Diplomacy, Trade, Grievances & Independent Peoples";
        const string memo="## [L4] Persistent Cross-Turn Strategic Memory Notebook";
        const string row="### Spatial Orientation Index (Map `3x2`, x:`0..2` East↔West Wrap=`True`, y:`0..1` South..North | Explored `3/6` `50.0%`, LiveVisible `1` | StealthDetected=2 explored tiles with detection coverage (may overlap live vision))";
        string prior=row.Replace("LiveVisible `1`","LiveVisible `2`");
        string zero=row.Replace("LiveVisible `1`","LiveVisible `0`");
        Test(OpeningMapLine([turn,title,row])==row,"current");
        Test(OpeningMapLine([turn,title,zero,memo,prior])==zero,"zero");
        Test(OpeningMapLine([turn,title,row,dip,prior,memo,title,prior])==row,"ignore-later");
        Test(OpeningMapLine([prior,"---",turn,"## [L2.8] Wonders",prior,title,"- Warning",row])==row,"ignore-earlier");
        Test(OpeningMapLine([turn,title,row,prior])=="","two-indices");
        Test(OpeningMapLine([turn,title,row,row])=="","duplicate");
        Test(OpeningMapLine([turn,title,row,title])=="","duplicate-section");
        Test(OpeningMapLine([turn,title+" copy",row])=="","wrong-title");
        Test(OpeningMapLine([turn,title,"### Spatial Orientation Index in notes",row])=="","ambiguous-index");
        Test(OpeningMapLine([turn,prior,memo,row])=="","no-military");
        Test(OpeningMapLine([title,row])=="","no-hud");
        Test(OpeningMapLine([turn,title,dip,prior])=="","diplomacy");
        Test(OpeningMapLine([turn,title,"## [L2.8] Another section",prior])=="","wrong-section");
        Test(OpeningMapLine([turn,title,"- *[compacted to the prompt budget]*",memo,prior])=="","clipped");
        Test(OpeningMapLine([memo,turn,title,row])=="","notebook-only");
        Test(OpeningMapLine([turn,title,memo,row])=="","no-credit-for-identical-paste");
        string[] boundaries=["---","<!-- LAYER 3: DIPLOMATIC MESSAGES -->","# [L3] History","## [L3.1] Inbox",
            "### [L3.1] Messages","<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->",
            "# [L4] Notes",memo,"### [L4.1] Grand Strategy"];
        for(int i=0;i<boundaries.Length;i++){
            Test(OpeningMapLine([turn,title,boundaries[i],prior])=="","boundary-"+i);
            Test(OpeningMapLine([turn,boundaries[i],title,row])=="","pasted-section-"+i);
        }

        static J Cell(int i,string mode)=>JsonSerializer.SerializeToElement(new{
            TileIndex=i,Column=i%3,Row=i/3,VisibilityState=mode});
        static J Full(params J[] cells)=>JsonSerializer.SerializeToElement(new{
            Meta=new{WorldWidth=3,WorldHeight=2,EmpireIndex=3,Turn=3,SandboxFrame=115},
            Map=new{HexTilesIncluded=true,ExploredTileCount=3,VisibleTileCount=1,DetectedTileCount=2,
                ExploredHexTiles=cells},
            Military=new{ActiveBattles=new[]{new{ViewerTurn=new{BattleSightOnly=new[]{5}}}}}});
        var liveCell=Cell(0,"LiveVisible");
        var detected=Cell(1,"Detected");
        var fog=Cell(4,"ExploredFogged");
        var unknown=Cell(5,"ExploredFogged");
        var view=Full(liveCell,detected,fog);
        // Six cells. Tile zero has both strategic visibility and detection.
        // Tile one is detection-only. Tile five is outside the strategic map.
        var native=JsonSerializer.SerializeToElement(new{
            Explored=3,Visible=1,ExploredMask=new byte[]{0x13},VisibleMask=new byte[]{0x01},
            Detection=new{ControllerFrame=116,Mask=new byte[]{0x03},Count=2,LiveOverlap=1}});
        void Masks(string name,J input,int omitted,int leaked=0,int duplicate=0,int sight=0,int invalid=0){
            var facts=new Dictionary<string,string>();
            CompareMasks(input,6,native,(key,expected,seen)=>facts.Add(key,seen));
            Test(facts["OmittedExplored"]==omitted.ToString() &&
                 facts["UnexpectedUnexplored"]==leaked.ToString() && facts["Duplicates"]==duplicate.ToString() &&
                 facts["WrongVisibility"]==sight.ToString() && facts["InvalidMapIndex"]==invalid.ToString(),name);
        }
        Masks("complete",view,0);
        Masks("missing",Full(liveCell,fog),1);
        Masks("empty",Full(),3);
        Masks("repeat-known",Full(liveCell,detected,detected),1,duplicate:1);
        Masks("repeat-unknown",Full(liveCell,detected,fog,unknown,unknown),0,2,1);
        Masks("repeated-surplus-and-missing",Full(liveCell,detected,unknown,unknown),1,2,1);
        Masks("both-kinds",Full(liveCell,liveCell,fog,unknown,unknown,unknown),1,3,3);
        Masks("invalid",Full(liveCell,detected,fog,Cell(-1,"ExploredFogged")),0,invalid:1);
        Masks("battle-only-cannot-extend-map",Full(liveCell,detected,fog,Cell(5,"LiveVisible")),0,1,sight:1);
        Masks("detected-is-not-live",Full(liveCell,Cell(1,"LiveVisible"),fog),0,sight:1);
        Masks("wrong-live-set",Full(Cell(0,"Detected"),Cell(1,"LiveVisible"),fog),0,sight:2);

        int start=checks.Count;
        try{
            void Compare(int f,int visible,string status){
                var overview=JsonSerializer.SerializeToElement(new{Turn=3,Frame=f,Empires=new[]{
                    new{EmpireIndex=3,VisibleTileCount=visible,ExploredTileCount=3}}});
                int at=checks.Count;
                CompareOverview(overview,view,3,3,115);
                Test(checks.Skip(at).Single(c=>c.Key=="VisibleTileCount").Status==status,"clock-"+status);
            }
            Compare(100,2,"FrameDrift");
            Compare(115,1,"Match");
            Compare(115,2,"Mismatch");
            void Modes(J input,string state){
                int at=checks.Count;
                DetectionDetails(input,native,3,3,115,6,true);
                Test(checks.Skip(at).Single(c=>c.Key=="SightModes").Status==state,"detection-"+state);
            }
            Modes(view,"Match");
            Modes(Full(liveCell,Cell(1,"ExploredFogged"),fog),"Mismatch");
        }
        finally{checks.RemoveRange(start,checks.Count-start);}
    }
}
