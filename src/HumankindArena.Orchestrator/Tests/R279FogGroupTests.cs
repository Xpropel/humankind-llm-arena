using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSnapshotFogGroups279(Action<string,Action> run)
    {
        const string fog="  [Fog | skip] ",extra="  [Snapshot | skip] ";
        const string name="Extension_Base_Military";
        // Synthetic cardinalities only. Do not infer a particular player's list from the counts.
        (EmpireCompleteHumanView View,CityPlacement Live) Make(int count,bool needsSight=true,bool mixed=false)
        {
            var v=ExplicitQueueView(228);
            v.Meta.BridgeVersion="0.6.20";
            v.Meta.SeatObservationSequence=70;
            var city=v.Settlements.Single();
            city.ConstructionQueue.Clear();
            var ac=city.AvailableConstructions.Single(x=>x.DefinitionName=="Quarter");
            ac.DefinitionName=name;
            ac.Category="ExtensionDistrict";
            ac.IsEmpireWideConstruction=false;
            ac.IsArtificialWonder=false;
            ac.IsSharedParticipation=false;
            ac.AllowsBoroughExtension=false;
            ac.VisibilityConstraint=needsSight?"True":"Any";
            ac.VisibilityStatus="Visible";
            v.Map.ExploredHexTiles.Clear();
            var answer=new DistrictPlacementPreviewResponseDto{Scope=PlacementIdentity.For(v.Meta,city),
                Succeeded=true,RequestStatus="Completed",ViewerEmpireIndex=0,SettlementGuid=791,
                DistrictDefinitionName=name,ResultFrame=228,SnapshotOnlyTiles=[]};
            void Add(int tile,bool supplementary,string sight)
            {
                int x=tile%76,y=tile/76;
                var entry=new DistrictPlacementOptionDto{TileIndex=tile,Column=x,Row=y,TerritoryIndex=3};
                v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=x,Row=y,TerritoryIndex=3,VisibilityState=sight});
                ac.ValidPlacementTiles.Add(entry);
                if(supplementary)answer.SnapshotOnlyTiles.Add(new(){TileIndex=tile,Column=x,Row=y,TerritoryIndex=3});
                else answer.ValidTiles.Add(entry);
            }
            foreach(int tile in Enumerable.Range(80,109))Add(tile,false,"LiveVisible");
            for(int i=0;i<count;i++)Add(300+i,true,mixed && i==1?"LiveVisible":mixed && i==2?"Detected":"ExploredFogged");
            ac.ValidPlacementTilesTotalCount=109+count;
            var live=InspectionAndMetaToolHandler.ReadCityPreview(v,city,ac,(_,_,_)=>Task.FromResult<DistrictPlacementPreviewResponseDto?>(answer),
                CancellationToken.None).GetAwaiter().GetResult() ?? throw new InvalidOperationException("Synthetic map could not bind.");
            return (v,live);
        }
        string Render((EmpireCompleteHumanView View,CityPlacement Live) q,bool compact=false,bool free=false,
            int page=1,int? size=null,bool high=true)=>LiveMapDatabase.ExecuteMapCity(q.View,"791",name,compact,free,q.Live,page,size,high);
        string[] Lines(string text)=>text.Replace("\r","").Split('\n');
        string[] Groups(string text)=>Lines(text).Where(s=>s.StartsWith(fog,StringComparison.Ordinal) ||
            s.StartsWith(extra,StringComparison.Ordinal)).ToArray();
        string[] Cells(string text)=>Groups(text).SelectMany(s=>s[(s.IndexOf("] ",StringComparison.Ordinal)+2)..]
            .Split(' ',StringSplitOptions.RemoveEmptyEntries)).ToArray();
        string XY(int tile)=>$"({tile%76},{tile/76})";
        string[] LiveRows(string s)=>Lines(s).Where(l=>l.StartsWith("- `(",StringComparison.Ordinal) &&
            l.Contains("[Terr#3, ",StringComparison.Ordinal)).ToArray();
        run("FogGroup279. Default city preview keeps each snapshot warning next to its coordinates",()=>
        {
            var q=Make(58);
            string text=Render(q);
            var labels=Groups(text);
            var expected=Enumerable.Range(300,58).Select(XY).ToArray();
            Assert(text.StartsWith("## 3-Tier Spatial Footprint") && text.Contains("Snapshot only (58)") &&
                text.Contains("TotalValidHexes=`109`") && text.Contains("Recheck map_city") &&
                text.Contains("requires live vision") && text.Contains("Read only.") &&
                !text.Contains("Placement page ") && LiveRows(text).Length==109,"Default source or count changed.");
            Assert(labels.Length==10 && labels.All(s=>s.StartsWith(fog) && s.Length<=72 && s.Count(c=>c=='(')<=6) &&
                Cells(text).SequenceEqual(expected) && !text.Contains(string.Join(" ",expected.Take(12))),
                "A snapshot position moved, vanished, or lost its local warning.");
            string supplement=text[text.IndexOf("- Snapshot only (",StringComparison.Ordinal)..];
            supplement=supplement[..supplement.IndexOf(LiveRows(text)[0],StringComparison.Ordinal)];
            string original="- Snapshot only (58) · excluded from the live placement counts. Placement and site details unconfirmed. "+
                string.Join(" ",expected)+"\n";
            Assert(supplement.Length-original.Length is >0 and <=320,"Unexpected cost for 58 fog cells.");
            var compacted=ContinuationPromptBudget.BuildToolSummary(supplement+new string('z',4000),1800,"map_city");
            var oldSummary=ContinuationPromptBudget.BuildToolSummary(original+new string('z',4000),1800,"map_city");
            Assert(!oldSummary.Contains(expected[^1]) && compacted.Contains("[compacted from ") && Cells(compacted).SequenceEqual(expected),
                "A single oversized coordinate line lost its tail at the line cap.");
            Assert(q.Live.Selected==null && q.Live.Build.ValidPlacementTiles.Count==109 && q.Live.SnapshotOnlyTiles?.Count==58 &&
                q.View.Settlements[0].AvailableConstructions.Single(x=>x.DefinitionName==name).ValidPlacementTiles.Count==167,
                "The label changed selection or the player's source list.");
            RejectQueueInput(q.View,false,new(){{"cityId","791"},{"op","add"},{"item",name},{"x","72"},{"y","3"}},
                "FoggedTileRequiresLiveVision");
        });
        run("FogGroup279. Compact, freeOnly and page limits preserve both lists",()=>
        {
            var q=Make(58);
            string full=Render(q),brief=Render(q,true,true);
            Assert(brief.StartsWith("## Compact Placement Preview") && Groups(full).SequenceEqual(Groups(brief)) &&
                LiveRows(full).SequenceEqual(LiveRows(brief)),"Compact or freeOnly changed the source partition.");
            string one=LiveMapDatabase.ExecuteMapCity(q.View,"791",name,live:q.Live);
            string three=Render(q,page:3,high:false),four=Render(q,page:4,high:false);
            Assert(one.Contains("Placement page 1/5") && Cells(one).SequenceEqual(Enumerable.Range(300,24).Select(XY)) &&
                three.Contains("Placement page 3/5") && Cells(three).SequenceEqual(Enumerable.Range(348,10).Select(XY)) &&
                Cells(four).Length==0 && LiveRows(four).Length==24,"A supplemental page borrowed another page's cells.");
            Assert(Cells(Render(q,true,true,2,7)).SequenceEqual(Enumerable.Range(307,7).Select(XY)) &&
                Render(q,page:6,high:false).StartsWith("ERROR [InvalidPage]"),"Changed explicit page size or end.");
            string noExtra=Render(Make(0));
            Assert(!noExtra.Contains("Snapshot only (") && !noExtra.Contains("Skip these snapshot") &&
                LiveRows(noExtra).SequenceEqual(LiveRows(full)),"New instructions contaminated a normal preview.");
        });
        run("FogGroup279. A snapshot difference alone is no evidence of fog or of a sight requirement",()=>
        {
            var q=Make(4,false,true);
            string text=Render(q);
            Assert(Groups(text).SequenceEqual(new[]{fog+XY(300),extra+XY(301),fog+XY(302)+" "+XY(303)}) &&
                !text.Contains("This item also requires live vision.") && text.Contains("Skip these snapshot coordinates.") &&
                !LiveRows(text).Any(l=>l.Contains(XY(301))),"Mixed visibility was promoted to eligibility or a prerequisite.");
            var cell=q.View.Map.ExploredHexTiles.Single(x=>x.TileIndex==302);
            cell.VisibilityState="Unexplored";
            Assert(Groups(Render(q)).Length==0 && !Render(q).Contains(XY(302)),"An unbound cell leaked.");
            cell.VisibilityState="Detected";
            q.View.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            Assert(Groups(Render(q)).Length==0,"Foreign owner accepted.");
            q.View.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            q.View.Meta.LoadId="another";
            Assert(Groups(Render(q)).Length==0,"An old placement supplied the new load's snapshot labels.");
            q.View.Meta.LoadId="sample";
            q.View.Meta.EmpireIndex=1;
            Assert(Groups(Render(q)).Length==0,"A different viewer inherited the snapshot group.");
        });
    }
}
