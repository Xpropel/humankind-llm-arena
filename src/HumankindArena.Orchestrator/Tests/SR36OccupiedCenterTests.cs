using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class SR36OccupiedCenterTests
{
    private const int Turn=23, Width=12, Center=17;
    private const string Fact="Your city at tile 17 is occupied.";
    private const string Detail="Visible city center (5,1). Observation only.";
    private const string Hint="Check the visible center with map_hex(x=5, y=1, radius=0).";

    private static EmpireCompleteHumanView View(int seat=1,int tile=Center)
    {
        int rival=(seat+1)%4;
        var view=new EmpireCompleteHumanView
        {
            Meta=new() { EmpireIndex=seat,Turn=Turn,SandboxFrame=441,GameId="test",LoadId="current",
                IsAlive=true,BridgeVersion=ArenaRelease.Current,WorldWidth=Width,WorldHeight=5,NumberOfMajorEmpires=4,
                KnownFameStandings=[new(){EmpireIndex=seat,IsSelf=true},new(){EmpireIndex=rival}] },
            Economy=new() { CityCounts=new() { ViewerEmpireIndex=seat,Turn=Turn,SandboxFrame=441,OccupiedCityCount=1 } },
            Map=new() { HexTilesIncluded=true,TotalWorldTiles=60,VisibleTileCount=2,ExploredTileCount=2,
                ExploredTerritories=[new() { TerritoryIndex=9,SettlementGuid=731,SettlementStatus="City",
                    Claimed=true,IsOwnedByCity=true,SettlementCenterTileIndex=tile,OwnerEmpireIndex=rival }],
                VisibleOccupiedCities=[new() { TerritoryIndex=9,SettlementGuid=731,OriginalEmpireIndex=seat,
                    ControllerEmpireIndex=rival,CenterTileIndex=tile,IsCaptured=true }] }
        };
        foreach(int position in new[]{tile,tile+1})
            view.Map.ExploredHexTiles.Add(new() { TileIndex=position,Column=position%Width,Row=position/Width,
                TerritoryIndex=9,VisibilityState="LiveVisible",TerrainType="Plains",NodeFlags="Stoppable" });
        return view;
    }

    private static Dictionary<string,string> Query(int x=5,int y=1)=>new(){["x"]=x.ToString(),["y"]=y.ToString()};
    private static ToolProcessOutcome Read(EmpireCompleteHumanView view, Dictionary<string,string> args,
        int seat=1,int turn=Turn)
    {
        var ctx=new ToolSessionContext(turn,seat,new ArenaMatchConfig(),null!,null!,null!);
        return new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="center",Name="map_hex"},
            TurnToolCatalog.AllSpecs["map_hex"],args,view,default).GetAwaiter().GetResult();
    }
    private static void Need(bool ok,string why)
    {
        if(!ok)throw new InvalidOperationException(why);
    }
    private static bool HasCue(string text)=>text.Contains("Your city at tile ") || text.Contains("Visible city center (");

    public static void Register(Action<string,Action> run)
    {
        run("SR36 map_hex checks the exact occupied home center from the opening on every seat",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            {
                var v=View(seat);
                Need(CityControlVisibility.Safe(v),"Invalid occupied-city fixture.");
                var prompt=PlayerDecisionReadout.Render(v,seat,Turn);
                Need(prompt.Contains("\n"+Fact+"\n"+Hint+"\n"),"Opening lacks a separate exact map query.");
                var args=Query();
                var response=Read(v,args,seat);
                Need(response.Succeeded && ReferenceEquals(response.UpdatedView,v) && response.AuditedActions.Count==0 &&
                    response.Feedback.StartsWith($"[Map E{seat} T23 frame 441 page 1/") &&
                    response.Feedback.Contains("]\n"+Fact+"\n"+Detail+"\n") && response.Feedback.Split(Fact).Length==2,
                    "Read did not return the observed center once, or fabricated an action.");
                args["radius"]="0";
                args["page"]="1";
                Need(Read(v,args,seat).Feedback==response.Feedback,"Explicit radius or page changed the selected cell.");
            }
            Need(Read(View(tile:0),Query(0,0)).Feedback.Contains("Your city at tile 0 is occupied."),
                "The visible first cell was treated as missing.");
        });
        run("SR36 map_hex does not attach a home occupation to another selector, seat, turn or page",()=>
        {
            var v=View();
            Need(!Read(v,Query(),seat:2).Succeeded && !Read(v,Query(),turn:Turn+1).Succeeded,"Mismatched map scope accepted.");
            Need(PlayerDecisionReadout.Render(v,2,Turn)=="" && PlayerDecisionReadout.Render(v,1,Turn+1)=="",
                "Mismatched opening got a query hint.");
            foreach (var args in new Dictionary<string,string>[] {
                Query(6,1),new() {["territoryId"]="9"},new() {["x"]="5",["y"]="1",["radius"]="1"},
                new() {["x"]="5",["y"]="1",["armyId"]="41"},new() {["x"]="5"},
                new() {["x"]="5",["y"]="1",["page"]="0"},new() {["x"]="17",["y"]="0"} })
                Need(!HasCue(Read(v,args).Feedback),"Non-center query disclosed an occupation fact.");
            v.Military.OwnArmies=[new() { ArmyGuid=41,OwnerEmpireIndex=1,TileIndex=17,Column=5,Row=1,TerritoryIndex=9 }];
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=41;
            var army=Read(v,new(){["armyId"]="41"});
            Need(army.Succeeded && !HasCue(army.Feedback),"An army selector acted as an exact home-center query.");
            v.Map.ExploredHexTiles[0].LandmarkName=new string('Z',6000);
            var page1=Read(v,Query());
            var page2=Read(v,new(){["x"]="5",["y"]="1",["page"]="2"});
            Need(page1.Succeeded && page1.Feedback.Contains("next page=2") && page1.Feedback.Contains(Detail) &&
                page2.Succeeded && !HasCue(page2.Feedback),"Map pages repeated or lost the center.");
        });
        run("SR36 home occupation needs an observed count, current live sight, unique center and known controller",()=>
        {
            void Reject(Action<EmpireCompleteHumanView> change)
            {
                var v=View(); change(v);
                var prompt=PlayerDecisionReadout.Render(v,1,Turn);
                var response=Read(v,Query());
                Need(!HasCue(prompt) && !prompt.Contains(Hint) && !HasCue(response.Feedback) && response.AuditedActions.Count==0,
                    "Unverified occupied-center observation crossed the player boundary.");
            }
            Reject(v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged");
            Reject(v=>v.Map.ExploredHexTiles[0].VisibilityState="Detected");
            Reject(v=>v.Map.ExploredHexTiles[0].Column++);
            Reject(v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]));
            Reject(v=>v.Map.ExploredTerritories[0].SettlementCenterTileIndex++);
            Reject(v=>v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[0]));
            Reject(v=>v.Map.VisibleOccupiedCities.Add(v.Map.VisibleOccupiedCities[0]));
            Reject(v=>v.Map.VisibleOccupiedCities[0].OriginalEmpireIndex=2);
            Reject(v=>v.Map.VisibleOccupiedCities[0].ControllerEmpireIndex=3);
            Reject(v=>v.Map.VisibleOccupiedCities[0].SettlementGuid=747);
            Reject(v=>v.Map.VisibleOccupiedCities[0].IsCaptured=false);
            Reject(v=>v.Map.VisibleOccupiedCities.Clear());
            Reject(v=>v.Meta.KnownFameStandings.RemoveAt(1));
            Reject(v=>v.Meta.IsAlive=false);
            Reject(v=>v.Map.HexTilesIncluded=false);
            Reject(v=>v.UnavailableSections.Add("Domain4.Settlements"));
            Reject(v=>v.Economy.CityCounts.ViewerEmpireIndex=2);
            Reject(v=>v.Economy.CityCounts.Turn++);
            Reject(v=>v.Economy.CityCounts.SandboxFrame++);
            Reject(v=>v.Economy.CityCounts.OccupiedCityCount=0);
            Reject(v=>v.Settlements.Add(new() { SettlementGuid=731,Status="City",TileIndex=17 }));
        });
    }
}
