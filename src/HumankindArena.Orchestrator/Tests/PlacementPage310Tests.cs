using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Independent copy of the original scan order. The standalone component
    // validator deliberately retains its unindexed lookup for individual reads.
    private static bool PlacementScan310(EmpireCompleteHumanView view)
    {
        var own=view.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==view.Meta.EmpireIndex)
            .ToLookup(t=>t.SettlementGuid,t=>t.TerritoryIndex);
        var live=view.Map.ExploredHexTiles.Where(PlayerViewBoundary.ExploredSite).ToDictionary(t=>t.TileIndex);
        foreach(var s in view.Settlements)
        {
            var territories=own[s.SettlementGuid].ToHashSet();
            int max=live.Values.Count(h=>territories.Contains(h.TerritoryIndex));
            if(PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                foreach(var d in s.DepositDevelopmentOptions)
                    if(d==null || !live.TryGetValue(d.TileIndex,out var site) || !territories.Contains(site.TerritoryIndex) ||
                       d.Column!=site.Column || d.Row!=site.Row || d.TerritoryIndex!=site.TerritoryIndex ||
                       d.DepositIndex<0 || d.DepositIndex!=site.ResourceDepositIndex || string.IsNullOrEmpty(d.ResourceName) ||
                       d.ResourceName!=site.ResourceDepositName)return false;
            foreach(var ac in s.AvailableConstructions)
            {
                var rows=ac.ValidPlacementTiles;
                int? total=ac.ValidPlacementTilesTotalCount;
                if(PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && ac.IsArtificialWonder==true &&
                   (total>=0 || rows?.Count>0) && !PlayerViewBoundary.EmpirePlacementSelection(view,s.SettlementGuid,ac.DefinitionName))
                    return false;
                if(rows==null || total < -1 || total>max)return false;
                bool current=Version.TryParse(view.Meta.BridgeVersion,out var build) && build>=new Version(0,6,20);
                if(current && (ac.ValidPlacementTilesLimit.HasValue || total<0))return false;
                if(total is not >=0)
                {
                    if(rows.Count!=0 || ac.ValidPlacementTilesTruncated==true || ac.ValidPlacementTilesLimit>=0 ||
                       !string.IsNullOrWhiteSpace(ac.ValidPlacementTileOrder) ||
                       current && ac.ValidPlacementTilesTruncated.HasValue)return false;
                    continue;
                }
                if(rows.Count>total || (current || ac.ValidPlacementTilesTruncated.HasValue || rows.Count<total) &&
                   ac.ValidPlacementTilesTruncated!=(rows.Count<total) ||
                   current && (rows.Count!=total || ac.ValidPlacementTileOrder!="EngineTerritoryOrder"))return false;
                var seen=new HashSet<int>();
                foreach(var t in rows)
                    if(t==null || !seen.Add(t.TileIndex) || !live.TryGetValue(t.TileIndex,out var h) ||
                       t.Column!=h.Column || t.Row!=h.Row || h.TerritoryIndex!=t.TerritoryIndex ||
                       !territories.Contains(h.TerritoryIndex) || PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                       !PlayerViewBoundary.SafePlacementComponents(t,h,live,view))return false;
            }
        }
        return true;
    }

    private static EmpireCompleteHumanView PlacementPage310()
    {
        var v=new EmpireCompleteHumanView();
        v.Meta.BridgeVersion="0.6.20";
        v.Meta.EmpireIndex=1;
        v.Meta.WorldWidth=4;
        v.Meta.WorldHeight=2;
        v.Map.ExploredTerritories=[
            new(){TerritoryIndex=0,OwnerEmpireIndex=1,SettlementGuid=31},
            new(){TerritoryIndex=1,OwnerEmpireIndex=1,SettlementGuid=31},
            new(){TerritoryIndex=2,OwnerEmpireIndex=1,SettlementGuid=32}];
        v.Map.ExploredHexTiles=[
            new(){TileIndex=0,Column=0,TerritoryIndex=0,VisibilityState="LiveVisible",BaseFims=new(){Food=1}},
            new(){TileIndex=1,Column=1,TerritoryIndex=0,VisibilityState="ExploredFogged",BaseFims=new(){Food=2}},
            new(){TileIndex=2,Column=2,TerritoryIndex=1,VisibilityState="Detected"},
            new(){TileIndex=3,Column=3,TerritoryIndex=2,VisibilityState="LiveVisible"}];
        var mask=new EngineFlags{EnumType="FIMSFlags",MaskHex="0x1",Names=["Food"]};
        var t=new DistrictPlacementOptionDto{TileIndex=0,TerritoryIndex=0,Column=0,
            ExploitationRuleFims=mask,RawTileFims=new(){Food=1},
            ExploitationTiles=[new(){TileIndex=1,HasExploitationDistrict=true,CurrentExploitFims=mask,
                RawTerrain=new(){Food=2},Providers=[new(){TileIndex=2,ExploitedFims=mask}]}]};
        v.Settlements=[new(){SettlementGuid=31,AvailableConstructions=[
            new(){DefinitionName="Extension_Sample",ValidPlacementTiles=[t],
                ValidPlacementTilesTotalCount=1,ValidPlacementTilesTruncated=false,ValidPlacementTileOrder="EngineTerritoryOrder"}]},
            new(){SettlementGuid=32}];
        return v;
    }

    // The same fully materialized input can be used for a guarded comparison.
    // Keep fixture construction and timestamp sampling out of the validation loop.
    private static EmpireCompleteHumanView LargePlacementPage310()
    {
        var v=PlacementPage310();
        v.Meta.WorldWidth=64;v.Meta.WorldHeight=64;
        var first=v.Settlements[0].AvailableConstructions[0];
        var source=first.ValidPlacementTiles[0];
        for(int i=3;i<256;i++)
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=i,OwnerEmpireIndex=1,SettlementGuid=31});
        for(int i=4;i<4096;i++)
        {
            int x=i%64,y=i/64,k=3+(i-4)%253;
            v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=x,Row=y,TerritoryIndex=k,VisibilityState="LiveVisible"});
            first.ValidPlacementTiles.Add(new(){TileIndex=i,Column=x,Row=y,TerritoryIndex=k,
                ExploitationRuleFims=source.ExploitationRuleFims,ExploitationTiles=source.ExploitationTiles});
        }
        first.ValidPlacementTilesTotalCount=first.ValidPlacementTiles.Count;
        return v;
    }

    private static void RunPlacementPage310Tests(Action<string,Action> Run)
    {
        static AvailableConstructionDto Item(EmpireCompleteHumanView v)=>v.Settlements[0].AvailableConstructions[0];
        static DistrictPlacementOptionDto Site(EmpireCompleteHumanView v)=>Item(v).ValidPlacementTiles[0];
        static void Check(EmpireCompleteHumanView v,bool expected,string reason)
        {
            Assert(PlacementScan310(v)==expected,"Invalid scan fixture: "+reason);
            Assert(PlayerViewBoundary.HasSafeCityPlacements(v)==expected,"Placement lookup: "+reason);
        }

        Run("PlacementPage310 cross-territory inputs, repeated candidates and independent cities",()=>
        {
            var v=PlacementPage310();
            Check(v,true,"own fogged terrain and detected provider");
            v.Settlements[1].AvailableConstructions.Add(new(){DefinitionName="Extension_Another",
                ValidPlacementTiles=[new(){TileIndex=3,Column=3,TerritoryIndex=2}],
                ValidPlacementTilesTotalCount=1,ValidPlacementTilesTruncated=false,ValidPlacementTileOrder="EngineTerritoryOrder"});
            v.Settlements[0].AvailableConstructions.Add(Item(v));
            Check(v,true,"a separate construction can use the same tile");
            v.Settlements[1].AvailableConstructions.Add(Item(v));
            Check(v,false,"another city cannot use it");
        });
        Run("PlacementPage310 any duplicate invalidates the referenced city in either order",()=>
        {
            foreach(int territory in new[]{0,1})
            foreach(int? owner in new int?[]{null,-1,0,1,2})
            foreach(bool reversed in new[]{false,true})
            {
                var v=PlacementPage310();
                var zones=v.Map.ExploredTerritories;
                zones.Add(new(){TerritoryIndex=territory,OwnerEmpireIndex=owner,SettlementGuid=31});
                if(reversed)zones.Reverse();
                Check(v,false,"ambiguous origin or provider");
                zones.Add(new(){TerritoryIndex=territory,OwnerEmpireIndex=1,SettlementGuid=31});
                Check(v,false,"a third entry must not revive an ambiguous key");
            }
            var other=PlacementPage310();
            other.Map.ExploredTerritories.Add(new(){TerritoryIndex=2,OwnerEmpireIndex=0,SettlementGuid=32});
            Check(other,true,"unreferenced territory at this validation layer");
        });
        Run("PlacementPage310 ownership and visibility are rechecked on every call",()=>
        {
            var v=PlacementPage310();
            var provider=v.Map.ExploredTerritories[1];
            Check(v,true,"first reading");
            provider.SettlementGuid=32;Check(v,false,"other city");
            provider.SettlementGuid=0;Check(v,false,"zero identity");
            provider.SettlementGuid=31;provider.OwnerEmpireIndex=null;Check(v,false,"unknown owner");
            provider.OwnerEmpireIndex=1;Check(v,true,"restored same frame");
            v.Meta.EmpireIndex=2;Check(v,false,"new viewer");
            v.Meta.EmpireIndex=1;v.Map.ExploredHexTiles[2].VisibilityState="Unexplored";
            Check(v,false,"lost exploration");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            Check(v,true,"new observation");
            v.Map.ExploredTerritories.RemoveAt(1);Check(v,false,"missing provider territory");
        });
        Run("PlacementPage310 raw yields, providers and signatures retain strict checks",()=>
        {
            var v=PlacementPage310();
            var site=Site(v);var input=site.ExploitationTiles[0];var source=input.Providers[0];
            input.RawTerrain.Food=3;Check(v,false,"incorrect terrain");
            input.RawTerrain.Food=2;input.Providers.Add(source);Check(v,false,"duplicate provider");
            input.Providers.RemoveAt(1);source.TileIndex=null;Check(v,false,"unknown provider tile");
            source.TileIndex=2;site.ExploitationTiles.Add(input);Check(v,false,"duplicate exploitation");
            site.ExploitationTiles.RemoveAt(1);Check(v,true,"restored source");
            site.ExploitationRuleFims.EnumType="Other";Check(v,false,"mask");
            site.ExploitationRuleFims.EnumType="FIMSFlags";
            v.Map.ExploredHexTiles[2].TerritoryIndex=v.Map.ExploredTerritories[1].TerritoryIndex=-1;
            Check(v,false,"negative territory with matching owner");
        });
        Run("PlacementPage310 historical caps count distinct explored territories and preserve sentinels",()=>
        {
            var v=PlacementPage310();var item=Item(v);
            v.Meta.BridgeVersion="0.6.19";
            item.ValidPlacementTiles=[new(){TileIndex=0,TerritoryIndex=0}];
            item.ValidPlacementTilesTotalCount=3;item.ValidPlacementTilesTruncated=true;
            Check(v,true,"two zones with three cells");
            v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[0]);
            Check(v,true,"membership without a terrain claim");
            item.ValidPlacementTilesTotalCount=4;Check(v,false,"no duplicate or neighbor capacity");
            item.ValidPlacementTilesTotalCount=3;v.Map.ExploredHexTiles[1].VisibilityState="Unexplored";
            Check(v,false,"hidden tile cannot add capacity");
            item.ValidPlacementTiles.Clear();item.ValidPlacementTilesTotalCount=-1;
            item.ValidPlacementTilesTruncated=false;item.ValidPlacementTileOrder="";
            Check(v,true,"legacy missing count");
            v.Meta.BridgeVersion="0.6.20";Check(v,false,"current sentinel rejected");
        });
        Run("PlacementPage310 malformed duplicate hex fails at the original dictionary boundary",()=>
        {
            static bool Duplicate(Func<bool> check)
            {
                try{_ = check();return false;}
                catch(ArgumentException){return true;}
            }
            var v=PlacementPage310();
            v.Settlements.Clear();Check(v,true,"empty city list");
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);
            Assert(Duplicate(()=>PlacementScan310(v)) && Duplicate(()=>PlayerViewBoundary.HasSafeCityPlacements(v)),
                "A duplicate explored hex was ignored.");
        });
        Run("PlacementPage310 the final site still requires a unique owner on a large page",()=>
        {
            var v=LargePlacementPage310();
            Check(v,true,"all locations bound");
            var edge=Item(v).ValidPlacementTiles[^1];
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=256,OwnerEmpireIndex=1,SettlementGuid=31});
            v.Map.ExploredHexTiles[^1].TerritoryIndex=edge.TerritoryIndex=256;
            Check(v,true,"last origin moved to its own unique territory");
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=256,OwnerEmpireIndex=0,SettlementGuid=32});
            Check(v,false,"foreign duplicate only affects the last row");
        });
        Run("PlacementPage310 deterministic randomized scan parity",()=>
        {
            var random=new Random(1287);
            string[] versions=["0.6.16","0.6.17","0.6.19","0.6.20","0.6.21","legacy"];
            int accepted=0;
            for(int i=0;i<512;i++)
            {
                var v=PlacementPage310();var item=Item(v);var site=Site(v);
                v.Meta.BridgeVersion=versions[random.Next(versions.Length)];
                int changes=random.Next(6);
                for(int edit=0;edit<changes;edit++)
                {
                    int zone=random.Next(3),tile=random.Next(4);
                    switch(random.Next(15))
                    {
                        case 0: v.Map.ExploredTerritories[zone].OwnerEmpireIndex=random.Next(-1,4);break;
                        case 1: v.Map.ExploredTerritories[zone].SettlementGuid=(ulong)random.Next(30,34);break;
                        case 2: v.Map.ExploredTerritories.Add(new(){TerritoryIndex=zone,OwnerEmpireIndex=random.Next(3),SettlementGuid=31});break;
                        case 3: v.Map.ExploredHexTiles[tile].VisibilityState="Unexplored";break;
                        case 4: item.ValidPlacementTilesTotalCount=random.Next(-2,6);break;
                        case 5: item.ValidPlacementTilesTruncated=random.Next(2)==1;break;
                        case 6: item.ValidPlacementTilesLimit=1;break;
                        case 7: item.ValidPlacementTiles.Add(site);break;
                        case 8: site.ExploitationTiles[0].Providers[0].TileIndex=random.Next(-1,5);break;
                        case 9: v.Map.ExploredHexTiles[tile].TerritoryIndex=random.Next(-1,4);break;
                        case 10: site.ExploitationTiles[0].RawTerrain.Food=4;break;
                        case 11: v.Map.ExploredTerritories.Reverse();break;
                        case 12: v.Settlements[1].AvailableConstructions.Add(item);break;
                        case 13: site.Synergies=[new(){TileIndex=tile}];break;
                        case 14: v.Settlements[0].DepositDevelopmentOptions.Add(new(){TileIndex=tile});break;
                    }
                }
                bool baseline=PlacementScan310(v);
                if(baseline)accepted++;
                Assert(PlayerViewBoundary.HasSafeCityPlacements(v)==baseline,"Scan parity sample "+i);
            }
            Assert(accepted>0 && accepted<512,"The differential run needs accepted and rejected pages.");
        });
    }
}
