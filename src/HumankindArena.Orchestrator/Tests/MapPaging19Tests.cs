using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapPaging19Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Map()
        {
            var v=BuildBaseEra1View();
            v.Meta.EmpireIndex=0;
            v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=1}];
            v.Meta.BridgeVersion="0.6.19";
            v.Meta.Turn=52;
            v.Meta.SandboxFrame=213;
            v.Meta.WorldWidth=128;
            v.Meta.WorldHeight=20;
            v.Meta.WorldWrap=true;
            v.Map.TotalWorldTiles=2560;
            v.Map.HexTilesIncluded=true;
            v.Military.OwnArmies=[new(){ArmyGuid=71,OwnerEmpireIndex=0,Column=0,Row=1,TileIndex=128}];
            v.Military.VisibleForeignArmies=[];
            v.Settlements=[];
            v.Map.ExploredTerritories=Enumerable.Range(0,32).Select(id=>new TerritoryCompleteState{
                TerritoryIndex=id,Name="Zone-"+id,OwnerEmpireIndex=id is 1 or 2 ? 1 : 0,IsOcean=id==3,ExploredRatio=1f
            }).ToList();
            v.Map.ExploredTerritories[1].Adjacencies=[new(){AdjacentTerritoryIndex=0,TransitionType="Land"}];
            v.Map.ExploredHexTiles=Enumerable.Range(0,128).Select(x=>new HexTileCompleteState{
                TileIndex=128+x,Column=x,Row=1,TerritoryIndex=0,VisibilityState="LiveVisible",
                TerrainType="TerrainType_Grassland",NodeFlags="Stoppable",MovementType="Ground",MovementCost=1
            }).ToList();
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=71;
            v.Map.ExploredTileCount=v.Map.ExploredHexTiles.Count;
            return v;
        }

        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string name,Dictionary<string,string> args,
            int viewer=0,int turn=52) =>
            InspectionAndMetaToolHandler.ReadMapPage(v,viewer,turn,TurnToolCatalog.AllSpecs[name],args);

        static string Complete(EmpireCompleteHumanView v,string name,Dictionary<string,string> args,out int pages)
        {
            var output=new StringBuilder();
            var p=new Dictionary<string,string>(args);
            pages=0;
            for(;;)
            {
                var reply=Read(v,name,p);
                Assert(reply.Succeeded && reply.Feedback.StartsWith("[Map E0 T52 frame 213 page ",StringComparison.Ordinal) &&
                    reply.AuditedActions.Count==0 && ReferenceEquals(reply.UpdatedView,v),"Invalid player map reply: "+reply.Feedback[..Math.Min(120,reply.Feedback.Length)]);
                int start=reply.Feedback.IndexOf('\n')+1;
                Assert(start>0 && reply.Feedback.Length-start<=InspectionAndMetaToolHandler.MapPageCharacters,"Page budget exceeded.");
                output.Append(reply.Feedback[start..]);
                ++pages;
                Assert(pages<100,"Repeated page without termination.");
                if(!reply.Feedback[..start].Contains("next page="))break;
                p["page"]=(pages+1).ToString();
            }
            p["page"]=(pages+1).ToString();
            Assert(Read(v,name,p).ErrorCode=="InvalidPage","Page after the last was not rejected.");
            return output.ToString();
        }
        static EmpireCompleteHumanView Pins(int count)
        {
            var v=Map();v.Meta.BridgeVersion=ArenaRelease.Current;
            v.EraAndCulture.CurrentEraIndex=1;v.Map.VisibleCollectibles=[];
            for(int i=0;i<count;i++)
            {
                var h=v.Map.ExploredHexTiles[i+1];h.CollectibleIndex=500+i;
                v.Map.VisibleCollectibles.Add(new(){IsAvailableToCollect=true,IsVisible=true,CollectibleIndex=500+i,
                    CollectibleType="Curiosity_Era1_Common",TileIndex=h.TileIndex,Column=h.Column,Row=h.Row,TerritoryIndex=0});
            }
            return v;
        }
        run("SR37 grouped map pins give a paged retry without ignoring or widening filters",()=>{
            var v=Pins(4);
            foreach(string type in TurnToolCatalog.MapPinTypes.Except(["frontiers","curiosities"]))
            {
                foreach(string key in new[]{"limit","offset"}){
                    var arg=new Dictionary<string,string>{{"type",type},{key,"40"}};
                    var reply=Read(v,"map_pins",arg);
                    Assert(!reply.Succeeded && reply.ErrorCode=="InvalidPinsQuery" &&
                        reply.Feedback.Contains($"map_pins(type=\"{type}\", page=1)") && reply.Feedback.Contains("No pins returned.") &&
                        !reply.Feedback.Contains("Terr#") && arg.Count==2 && arg[key]=="40","Ambiguous retry.");
                    arg["armyId"]="71";
                    var same=Read(v,"map_pins",arg);
                    Assert(!same.Succeeded && same.Feedback.Contains("keep the same type and a valid armyId") &&
                        !same.Feedback.Contains("Retry map_pins("),"Reference omitted.");
                }
            }
            var any=Read(v,"map_pins",new(){["limit"]="40"});
            Assert(!any.Succeeded && any.Feedback.Contains("map_pins(type=\"all\", page=1)"),"Missing default.");
            Assert(Read(v,"map_pins",new(){["type"]="all",["page"]="1"}).Succeeded,"Valid retry.");
            foreach(var invalid in new Dictionary<string,string>[]{
                new(){["type"]="all",["offset"]="3",["terrainClass"]="land"},
                new(){["type"]="all",["limit"]="4",["territoryId"]="0"},
                new(){["type"]="bad",["limit"]="4"},new(){["type"]="all",["limit"]="4",["page"]="0"},
                new(){["type"]="all",["limit"]="4",["armyId"]="unknown"}})
                Assert(!Read(v,"map_pins",invalid).Feedback.Contains("Retry map_pins("),"Inapplicable guidance.");
        });
        run("SR37 curiosity windows support an owned reference army and distinguish zero from invalid filters",()=>{
            var v=Pins(0);
            var q=new Dictionary<string,string>{{"type","curiosities"},{"armyId","71"},{"limit","20"}};
            string result=Complete(v,"map_pins",q,out int pages);
            Assert(pages==1 && result.Contains("Collectible rows 0 of 0, offset=0") &&
                result.Contains("None currently visible or detected.") && !result.Contains("Next offset="),"empty");
            foreach(var (field,value) in new[]{("limit","0"),("offset","1"),("offset","-1"),("armyId","999"),
                ("type","all"),("type","wonders"),("territoryId","0"),("terrainClass","land"),("limit","2.5")})
                Assert(!Read(v,"map_pins",new(q){[field]=value}).Succeeded,"unexpected "+field+"="+value);
        });
        run("SR37 curiosity windows filter before slicing and never mutate the unpaged map",()=>{
            var v=Pins(6);
            v.Map.VisibleCollectibles[0].IsCollected=true;
            v.Map.VisibleCollectibles[1].IsAvailableToCollect=false;
            v.Map.ExploredHexTiles[3].CollectibleIndex=992;
            v.Map.ExploredHexTiles[4].VisibilityState="ExploredFogged";
            v.Map.VisibleCollectibles[3].DetectedThroughFog=true;
            v.Map.VisibleCollectibles[3].IsVisible=false;
            string Page(int n)=>Complete(v,"map_pins",new(){["type"]="curiosities",["limit"]="1",["offset"]=n.ToString()},out _);
            var first=Page(0);var second=Page(1);var last=Page(2);
            Assert(first.Contains("Collectible rows 1 of 3") && first.Contains("id=503)") && first.Contains("GLOWING_THROUGH_FOG") &&
                first.Contains("Next offset=1") && !first.Contains("id=504)") && second.Contains("id=504)") &&
                !second.Contains("id=505)") && last.Contains("id=505)") && !last.Contains("Next offset="),"incorrect membership");
            Assert(v.Map.VisibleCollectibles.Count==6 && LiveMapDatabase.GetActionableVisibleCuriosities(v).Count==3,
                "unpaged view altered");
        });
        run("SR37 curiosity offsets are independent of text pagination and accept large integer limits safely",()=>{
            var v=Pins(100);
            var q=new Dictionary<string,string>{{"type","curiosities"},{"offset","10"},{"limit",int.MaxValue.ToString()}};
            var result=Complete(v,"map_pins",q,out int pages);
            Assert(pages>1 && result.Contains("Collectible rows 90 of 100, offset=10") && !result.Contains("Next offset=") &&
                Enumerable.Range(0,100).All(i=>result.Split($"(id={i+500})").Length==(i<10?1:2)),"incorrect multi-page range");
            q["offset"]="100";
            Assert(!Read(v,"map_pins",q).Succeeded,"beyond end");
        });
        run("T10 territory controls cannot alter player prompts, placement menus or any exported player map",()=>
        {
            var v=Map();
            var city=BuildBaseEra1View().Settlements[0];
            city.Column=city.Row=1;city.TileIndex=129;city.MainTerritoryIndex=0;city.AttachedTerritoryIndices=[];
            v.Settlements.Add(city);
            var known=v.Map.ExploredTerritories[1];
            known.SettlementGuid=888; known.SettlementName="SeenCenter";known.SettlementCenterTileIndex=130;
            known.SettlementStatus="City";known.Claimed=true;
            v.Map.ExploredHexTiles[2].TerritoryIndex=1;
            v.Map.ExploredHexTiles[2].DistrictName="Extension_Base_CityCenter";
            var water=v.Map.ExploredTerritories[3];
            water.OwnerEmpireIndex=-1;water.Claimed=false;
            v.Map.ExploredHexTiles[3].TerritoryIndex=3;
            v.Map.ExploredHexTiles[3].IsWater=true;
            var land=v.Map.ExploredTerritories[4];
            land.OwnerEmpireIndex=-1;land.Claimed=false;
            v.Map.ExploredHexTiles[4].TerritoryIndex=4;
            v.Map.ExploredHexTiles[4].NaturalWonderName="SeenWonder";
            v.Military.OwnArmies[0].TerritoryIndex=0;
            string dir=Path.Combine(Path.GetTempPath(),"area-visibility-"+Guid.NewGuid().ToString("N"));
            Dictionary<string,string> Capture()
            {
                LiveMapDatabase.SyncEmpirePlayerMap(dir,v);
                var lines=Directory.GetFiles(Path.Combine(dir,"maps","empire_0")).ToDictionary(
                    p=>Path.GetFileName(p),p=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));
                Assert(lines.Count==3,"Did not exercise all three player exports.");
                foreach (string scope in new[]{"all","oceans","frontiers","unclaimed","empire"})
                    lines[scope]=LiveMapDatabase.ExecuteMapAtlas(v,scope,null);
                lines["city"]=LiveMapDatabase.ExecuteMapCity(v,"791",null);
                lines["foreign"]=LiveMapDatabase.ExecuteMapCity(v,"Terr#1",null);
                lines["hex"]=LiveMapDatabase.ExecuteMapHex(v,4,1,null,null,0);
                lines["pins"]=LiveMapDatabase.ExecuteMapPins(v,"wonders",null);
                lines["territories"]=EnginePanelInspector.InspectPanel(v,"territories",null);
                lines["orientation"]=LiveMapDatabase.BuildCompactPromptSpatialIndex(v);
                lines["prompt"]=V065Prompt(v);
                lines["tools"]=string.Join("|",TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>()).ActiveToolNames);
                return lines;
            }
            try
            {
                var before=Capture();
                Assert(before["oceans"].Contains("Zone-3") && !before["oceans"].Contains("Zone-4") &&
                    before["unclaimed"].Contains("Zone-4") && !before["unclaimed"].Contains("Zone-3") &&
                    before["frontiers"].Contains("Terr#0") && before["foreign"].Contains("SeenCenter") &&
                    before["pins"].Contains("SeenWonder") && before["city"].Contains("791") &&
                    before["territories"].Contains("Zone-0"),"A positive player observation was dropped.");
                foreach (var t in v.Map.ExploredTerritories)
                {
                    t.IsOcean=!t.IsOcean;t.IsIsland=true;t.IsNewWorld=true;t.IsCoastal=true;t.AnyClaimableTile=true;
                    t.SettleInfluenceCost=98214.25f;t.ExploredRatio=.02341f;t.TotalTileCount=96907;
                    t.ContinentIndex=382849;t.ContinentName="NotKnownGeography";
                    foreach (var edge in t.Adjacencies)edge.TransitionType="NotKnownTransition";
                }
                var changed=Capture();
                foreach(var pair in before)
                    Assert(changed[pair.Key]==pair.Value,"Hidden territory attribute affected "+pair.Key);
                foreach (var t in v.Map.ExploredTerritories)
                {
                    t.IsIsland=null;t.IsCoastal=null;t.AnyClaimableTile=null;t.SettleInfluenceCost=null;
                    t.ExploredRatio=null;t.TotalTileCount=null;t.ContinentIndex=0;t.ContinentName=null;
                    foreach (var edge in t.Adjacencies)edge.TransitionType=null;
                }
                var absent=Capture();
                foreach(var pair in before)
                    Assert(absent[pair.Key]==pair.Value,"Omitted optional territory data affected "+pair.Key);
                v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
                Assert(!LiveMapDatabase.ShouldExposeForeignTerritorySettlementGuid(v,known) &&
                    !LiveMapDatabase.ExecuteMapAtlas(v,"all",null).Contains("SeenCenter"),
                    "A previously visible city remained identifiable without sight.");
            }
            finally { if(Directory.Exists(dir))Directory.Delete(dir,true); }
        });

        run("SR37-16 Terr# labels resolve to exactly the same visible map selection and never alter orders",()=>{
            var v=Map();
            ToolProcessOutcome Query(string id)=>Read(v,"map_hex",new(){["territoryId"]=id});
            var choices=v.Map.ExploredHexTiles.Select(x=>x.TerritoryIndex).Distinct().Where(i=>i>=0).ToArray();
            Assert(choices.Length>0,"No occupied map fixture.");
            foreach(int id in choices.Take(3)){
                var request=new Dictionary<string,string>{{"territoryId","Terr#"+id}};
                var labelled=Read(v,"map_hex",request);var number=Query(id.ToString());
                Assert(labelled.Succeeded && number.Succeeded && labelled.Feedback==number.Feedback &&
                    request["territoryId"]=="Terr#"+id,"Wrong territory page or changed wire evidence.");
            }
            foreach(string bad in new[]{"Terr#","Terr#-1","Terr#91","Terr#09","Terr#1.5","Terr#2147483648","Terr#1/2","Terr#1 ","Terr# 1","Terr#1#2"})
                Assert(Query(bad).ErrorCode=="InvalidHexQuery","Malformed or unknown selection accepted.");
            Assert(Read(v,"map_hex",new(){["territoryId"]="Terr#0",["radius"]="1"}).ErrorCode=="InvalidHexQuery" &&
                !Read(v,"map_pins",new(){["type"]="frontiers",["territoryId"]="Terr#0"}).Succeeded,"Alias escaped its selector.");
        });

        run("Audit19 Hex selection requires exactly one known source and respects zero and world-sized radii",()=>{
            var v=Map();
            ToolProcessOutcome Query(Dictionary<string,string> p)=>Read(v,"map_hex",p);
            foreach(var bad in new Dictionary<string,string>[]{
                new(),new(){["x"]="0"},new(){["x"]="0",["y"]="1",["armyId"]="71"},
                new(){["armyId"]="0"},new(){["armyId"]="99"},new(){["armyId"]="71",["x"]="oops"},
                new(){["territoryId"]="0",["radius"]="0"},new(){["territoryId"]="91"},new(){["territoryId"]=""},
                new(){["armyId"]="71",["radius"]="-1"},new(){["x"]="128",["y"]="0"},
                new(){["armyId"]="71",["radius"]="2147483647"},new(){["armyId"]="71",["radius"]="1.5"},
                new(){["armyId"]="71",["raduis"]="2"}})
                Assert(Query(bad).ErrorCode=="InvalidHexQuery","Malformed selector silently changed the selection.");
            var single=Query(new(){["x"]="0",["y"]="1"});
            Assert(single.Succeeded && single.Feedback.Contains("OwnArmy:71") && !single.Feedback.Contains("**(1,1)**") &&
                single.Feedback==Query(new(){["x"]="0",["y"]="1",["radius"]="0"}).Feedback,
                "A missing radius expanded the window or lost tile zero.");
            string ring=Complete(v,"map_hex",new(){["armyId"]="71",["radius"]="6"},out _);
            Assert(ring.Contains("**(6,1)**") && ring.Contains("**(122,1)**") && !ring.Contains("**(7,1)**"),
                "A valid radius above five was clipped or failed to wrap.");
            v.Military.VisibleForeignArmies=[new(){ArmyGuid=82,OwnerEmpireIndex=1,Column=1,Row=1,TileIndex=129}];
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=82;
            var foreign=Query(new(){["armyId"]="82"});
            Assert(foreign.Succeeded && !foreign.Feedback.Contains("LiveMP="),"Visible foreign point missing or private movement leaked.");
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=99;
            Assert(!Query(new(){["armyId"]="82"}).Succeeded &&
                !Query(new(){["x"]="1",["y"]="1"}).Feedback.Contains("ForeignArmy:82"),
                "A stale contact replaced a different observed unit.");
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=82;
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(!Query(new(){["armyId"]="82"}).Succeeded,"Fogged foreign army accepted as center.");
            v.Military.OwnArmies.Add(v.Military.OwnArmies[0]);
            Assert(!Query(new(){["armyId"]="71"}).Succeeded,"Ambiguous own army selected.");
        });
        run("Audit19 Map pages reconstruct every sanitized cell, territory and pin with bounded text",()=>{
            var v=Map();
            void Check(string name,Dictionary<string,string> p,string text)
            {
                Assert(TurnToolCatalog.AllSpecs[name].ParameterNames.Contains("page"),"Missing page in tool schema.");
                var result=Complete(v,name,p,out int pages);
                Assert(pages>1 && result==EnginePanelInspector.SanitizePlayerText(text),"Missing, duplicated or unsanitized page in "+name);
                p["page"]="0";
                Assert(Read(v,name,p).ErrorCode=="InvalidPage","Page zero accepted.");
                p.Remove("page");
                Assert(Read(v,name,p,viewer:1).ErrorCode=="MapUnavailable" && Read(v,name,p,turn:55).ErrorCode=="MapUnavailable",
                    "Cross-seat or stale map accepted.");
                v.Map.HexTilesIncluded=false;
                Assert(Read(v,name,p).ErrorCode=="MapUnavailable","A compact observation was treated as a complete player map.");
                v.Map.HexTilesIncluded=true;
            }
            Check("map_hex",new(){["territoryId"]="0"},LiveMapDatabase.ExecuteMapHex(v,null,null,null,0));
            Check("map_atlas",new(){["scope"]="all"},LiveMapDatabase.ExecuteMapAtlas(v,"all",null));
            Check("map_pins",new(){["type"]="frontiers"},LiveMapDatabase.ExecuteMapPins(v,"frontiers",null));
        });
        run("Audit19 Frontier windows preserve all rows and never assume one army for unfiltered terrain",()=>{
            var v=Map();
            var water=v.Map.ExploredHexTiles[3];
            water.IsWater=true;
            water.MovementType="DeepWater";
            water.TerrainType="TerrainType_Ocean";
            var all=Complete(v,"map_pins",new(){["type"]="frontiers"},out _);
            Assert(all.Contains("128 of 128 matched") && all.Contains("**(3,1)**"),"First army omitted ocean terrain or frontier rows were capped.");
            var subset=Complete(v,"map_pins",new(){["type"]="frontiers",["limit"]="51",["offset"]="31",["armyId"]="71"},out _);
            Assert(subset.Contains("51 of 127 matched") && subset.Contains("next offset=82") &&
                subset.Split('\n').Count(x=>x.StartsWith("- **("))==51,"Window capped at forty or supplied army ignored.");
            foreach(var bad in new Dictionary<string,string>[]{
                new(){["type"]="unknown"},new(){["type"]="wonders",["limit"]="9"},new(){["type"]="frontiers",["armyId"]="99"},
                new(){["type"]="frontiers",["limit"]="0"},new(){["type"]="frontiers",["offset"]="128"},
                new(){["type"]="frontiers",["offset"]="-2"},new(){["type"]="frontiers",["limit"]="many"},
                new(){["type"]="frontiers",["terrainClass"]="space"},new(){["type"]="frontiers",["territoryId"]="89"}})
                Assert(Read(v,"map_pins",bad).ErrorCode=="InvalidPinsQuery","Invalid pin filter downgraded to an unfiltered query.");
        });
        run("Audit19 Project pins can show a visible foreign site without its private cost or progress",()=>{
            var v=Map();
            var t=v.Map.ExploredHexTiles[3];
            var site=new EmpireWideConstructionDto{EmpireIndex=1,TileIndex=t.TileIndex,IsAllocated=true,
                DefinitionName="PublicMarker",VisibleSiteOnly=true};
            v.WondersAndProjects.EmpireWideConstructions=[site];
            string ReadPins()=>Read(v,"map_pins",new(){["type"]="wonders"}).Feedback;
            Assert(ReadPins().Contains("PublicMarker") && ReadPins().Contains("visible site"),"Visible site required a private cost.");
            site.Cost=17865;site.Invested=17832;site.Status="PrivateStatus";
            Assert(!ReadPins().Contains("17865") && !ReadPins().Contains("17832") && !ReadPins().Contains("PrivateStatus"),
                "Progress crossed from another player.");
            t.VisibilityState="ExploredFogged";
            Assert(!ReadPins().Contains("PublicMarker"),"Fogged construction visible.");
            t.VisibilityState="LiveVisible";site.EmpireIndex=2;
            Assert(!ReadPins().Contains("PublicMarker"),"Unidentified owner received a map marker.");
            site.EmpireIndex=1;site.IsAllocated=false;
            Assert(!ReadPins().Contains("PublicMarker"),"Deallocated site listed.");
            t.NaturalWonderName=v.Map.ExploredHexTiles[4].NaturalWonderName="RepeatWonder";
            string positions=ReadPins();
            Assert(positions.Contains("(3,1)") && positions.Contains("(4,1)"),"The first wonder cell suppressed a second known one.");
        });
        run("Audit19 Atlas filters intersect identified empires and report only ocean records for ocean scope",()=>{
            var v=Map();
            v.Map.ExploredHexTiles[3].TerritoryIndex=3;
            v.Map.ExploredHexTiles[3].IsWater=true;
            v.Map.ExploredTerritories[3].IsOcean=false;
            var sea=Read(v,"map_atlas",new(){["scope"]="oceans"});
            Assert(sea.Succeeded && sea.Feedback.Contains("Zone-3") && !sea.Feedback.Contains("Zone-0"),"Ocean scope included land.");
            var border=Read(v,"map_atlas",new(){["scope"]="frontiers",["empireId"]="1"});
            Assert(border.Succeeded && border.Feedback.Contains("Zone-1") && !border.Feedback.Contains("Zone-2"),
                "Empire filter overwrote adjacency.");
            foreach(var bad in new Dictionary<string,string>[]{
                new(){["empireId"]="2"},new(){["empireId"]="invalid"},new(){["scope"]="other"},
                new(){["scope"]="unclaimed",["empireId"]="1"}})
                Assert(Read(v,"map_atlas",bad).ErrorCode=="InvalidAtlasQuery","Unidentified or contradictory atlas filter accepted.");
        });
    }
}
