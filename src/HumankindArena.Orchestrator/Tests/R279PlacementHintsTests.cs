using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // false = unchanged host, true = candidate. No bridge. Successful selections stop at planning.
    public static int RunPlacementHints279(bool patched)
    {
        const string item="Extension_Base_Military", other="Extension_Base_Science";
        const string fog="FoggedTileRequiresLiveVision", tool="city_queue";
        const string pointer="map_city(cityId=\"791\", previewItem=\"Extension_Base_Military\", compact=true)";
        const string sample="Other LiveVisible menu examples";
        int count=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Placement hints: "+label);
            count++;
        }

        static EmpireCompleteHumanView Fixture()
        {
            var v=ExplicitQueueView(76);
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.EmpireGuid=99;m.EmpireIndex=0;m.IsAlive=true;
            m.Turn=61;m.SeatObservationSequence=57;m.WorldSeed=null;m.NumberOfMajorEmpires=4;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(61);
            v.UnavailableSections.Clear();
            var c=v.Settlements[0];
            var a=new AvailableConstructionDto {DefinitionName=item,Category="ExtensionDistrict",
                IsPositionable=true,IsAvailable=true,IsSharedParticipation=false,IsEmpireWideConstruction=false,
                IsArtificialWonder=false,AllowsBoroughExtension=false,ProviderEmpireIndex=-1,
                VisibilityConstraint="True",VisibilityStatus="Visible",Unicity="Any",
                ValidPlacementTileOrder="EngineTerritoryOrder",ValidPlacementTilesTruncated=false,
                ValidPlacementTilesTotalCount=18};
            c.AvailableConstructions=[a,new(){DefinitionName="Workshop",IsAvailable=true,IsPositionable=false}];
            c.ConstructionQueue=[new(){ConstructionId=19,QueueIndex=0,DefinitionName=other,
                TargetTileIndex=80,TargetColumn=4,TargetRow=1,FailureFlags="None"}];
            c.ObservedConstructionQueueLength=1;
            c.Districts=[new(){DistrictGuid=10,DistrictType="Extension",DefinitionName=item,Column=5,Row=1,TileIndex=81},
                         new(){DistrictGuid=11,DistrictType="Extension",DefinitionName=other,Column=6,Row=1,TileIndex=82}];
            v.Map.ExploredHexTiles.Clear();
            for(int x=1;x<=18;x++)
            {
                v.Map.ExploredHexTiles.Add(new(){TileIndex=76+x,Column=x,Row=1,TerritoryIndex=3,
                    VisibilityState=x switch{1=>"ExploredFogged",3=>"Detected",_=>"LiveVisible"}});
                a.ValidPlacementTiles.Add(new(){TileIndex=76+x,Column=x,Row=1,TerritoryIndex=3,
                    OverbuiltDistrictDefinitionName=x==7?other:""});
            }
            v.Map.ExploredTileCount=v.Map.ExploredHexTiles.Count;
            return v;
        }
        static Dictionary<string,string> Add(params int[] cols)=>new()
        {
            ["op"]="add",["cityId"]="791",["items"]=JsonSerializer.Serialize(cols.Select(x=>new {item,x,y=1}))
        };
        string Reject(EmpireCompleteHumanView v, Dictionary<string,string> args, string code=fog,
            int seat=0,int turn=61,bool stale=false,bool waiting=false)
        {
            var c=v.Settlements[0];
            var ctx=new ToolSessionContext(turn,seat,new(),null!,null!,null!);
            if(stale)ctx.MarkRefreshFailed();
            if(waiting)ctx.NeedsFreshViewBeforeNextMutation=true;
            var queue=c.ConstructionQueue;var a=c.AvailableConstructions[0];
            var sites=a.ValidPlacementTiles.ToArray();
            var r=new QueueTool().ExecuteAsync(ctx,new(){Name=tool,Id="fog-check"},TurnToolCatalog.AllSpecs[tool],
                args,v,default).GetAwaiter().GetResult();
            Check(!r.Succeeded && r.ErrorCode==code && r.AuditedActions.Count==0 && ReferenceEquals(r.UpdatedView,v) &&
                ReferenceEquals(c.ConstructionQueue,queue) && queue.Count==1 && queue[0].ConstructionId==19 &&
                sites.SequenceEqual(a.ValidPlacementTiles),"refusal scope or side effects");
            return r.Feedback;
        }

        var view=Fixture();
        Check(PlayerViewBoundary.HasSafeCityPlacements(view),"site visibility boundary");
        string reply=Reject(view,Add(1,2,3));
        Check(reply.Contains("request 1/3 (1,1)") && reply.Contains("No orders sent from this batch (0/3)") &&
              !reply.Contains("(3,1)"),"first blocker and no other fogged coordinates");
        Check(reply.Contains(pointer)==patched && reply.Contains("F76 O57 sight check only. 2/3 sites lack LiveVisible.")==patched,
              "whole batch sight count and exact read");
        Check(reply.Contains("hexes right now")==(!patched) &&
              reply.Contains("(4,1)[Terr#3]")==(!patched) && reply.Contains("(5,1)[Terr#3]")==(!patched),
              "old list suggests an occupied or identical site");
        Check(reply.Contains("(2,1)[Terr#3]")==(!patched) && reply.Contains("(6,1)[Terr#3]")==(!patched) &&
              reply.Contains("(7,1)[Terr#3]")==(!patched),"submitted and replacement sites");
        Check(reply.Contains("(8,1)[Terr#3]") && reply.Contains("(13,1)[Terr#3]") &&
              reply.Contains("(14,1)[Terr#3]")==(!patched) && reply.Contains(sample)==patched,"bounded sample");
        Check(!patched || (reply.Length<=620 && reply[..177].Contains("LiveVisible required") &&
               reply.Contains("Placement remains unconfirmed.")),"short rejection and preview scope");

        var dozen=Fixture();
        int[] cells=Enumerable.Range(8,11).Prepend(1).ToArray();
        foreach(var h in dozen.Map.ExploredHexTiles.Where(h=>cells.Contains(h.Column)))h.VisibilityState="ExploredFogged";
        var blockedTwelve=Reject(dozen,Add(cells));
        Check(blockedTwelve.Contains("request 1/12 (1,1)") && blockedTwelve.Contains("(0/12)") &&
              blockedTwelve.Contains("12/12 sites lack LiveVisible.")==patched &&
              !blockedTwelve.Contains("(8,1)"),"twelve fogged requests");
        string later=Reject(Fixture(),Add(2,3,1));
        Check(later.Contains("request 2/3 (3,1)") && later.Contains("(0/3)") &&
              later.Contains("2/3 sites lack LiveVisible")==patched,"Detected on second planned site");
        var mixed=Add(1);
        mixed["items"]="[{\"item\":\"Workshop\"},"+mixed["items"][1..];
        string mixedText=Reject(Fixture(),mixed);
        Check(!mixedText.Contains("sight check only") && mixedText.Contains(pointer)==patched &&
              !mixedText.Contains(sample),"mixed batch never generalized");

        foreach(var blocked in new[]{Reject(Fixture(),Add(1,3),stale:true),Reject(Fixture(),Add(1,3),turn:62),
                                    Reject(Fixture(),Add(1,3),waiting:true),Reject(Fixture(),Add(1,3),"SnapshotUnavailable",seat:1)})
            Check(!blocked.Contains(pointer) && !blocked.Contains(sample) && !blocked.Contains("sight check only"),
                  "invalid session");
        foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[] {
            v=>v.Map.ExploredHexTiles.RemoveAt(2),v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]),
            v=>v.Map.ExploredHexTiles[2].Column=9,v=>v.Map.ExploredHexTiles[2].VisibilityState="Unknown",
            v=>v.Map.ExploredTerritories[0].SettlementGuid=792,v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=2,
            v=>v.Meta.SeatObservationSequence=null,v=>v.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=2 })
        {
            var invalid=Fixture();change(invalid);
            string s=Reject(invalid,Add(1,3));
            Check(!s.Contains("sight check only") && !s.Contains(sample),"unbound sight or foreign city");
        }
        foreach(Action<AvailableConstructionDto> change in new Action<AvailableConstructionDto>[] {
            a=>a.ValidPlacementTilesTruncated=true,a=>a.ValidPlacementTilesTotalCount=null,
            a=>a.ValidPlacementTiles[1].TileIndex=a.ValidPlacementTiles[0].TileIndex,
            a=>a.Unicity="OnePerTerritory",a=>a.ValidPlacementTileOrder="EngineEvaluation" })
        {
            var bad=Fixture();change(bad.Settlements[0].AvailableConstructions[0]);
            string s=Reject(bad,Add(1,3));
            Check(!s.Contains(sample) && s.Contains("2/2 sites lack LiveVisible")==patched,
                  "incomplete or differently scoped menu");
        }
        var none=Fixture();
        var option=none.Settlements[0].AvailableConstructions[0];
        option.ValidPlacementTiles.Clear();option.ValidPlacementTilesTotalCount=0;
        string absent=Reject(none,Add(1,3));
        Check(!absent.Contains(sample) && absent.Contains(pointer)==patched &&
              !absent.Contains("0 valid"),"missing examples do not rule out placement");
        var large=Reject(Fixture(),Add(Enumerable.Range(1,33).ToArray()));
        Check(!large.Contains(sample) && !large.Contains("sight check only") && large.Contains(pointer)==patched,
              "oversized sets offer only a read");
        var old=Fixture();old.Meta.BridgeVersion="0.6.19";
        Check(Reject(old,Add(1,3)).Contains("hexes right now") && !Reject(old,Add(1)).Contains(pointer),
              "old input compatibility");
        Reject(Fixture(),Add(4),"DuplicateQueuedHex");
        Reject(Fixture(),Add(5),"SameDistrictAlreadyBuilt");
        Reject(Fixture(),Add(1,1),"DuplicateQueuedHexInBatch");
        var locked=Fixture();locked.Settlements[0].AvailableConstructions[0].IsAvailable=false;
        Reject(locked,Add(1),"ConstructibleLocked");
        var plan=QueueTool.MakeQueuePlan(Fixture(),"p",Add(2,8),false);
        Check(plan.Orders.Count==2 && plan.Orders[0].Parameters["tileIndex"]=="78" &&
              plan.Orders[1].Parameters["tileIndex"]=="84","valid selection and order retained");
        var ordinary=Fixture();ordinary.Settlements[0].AvailableConstructions[0].VisibilityConstraint="Any";
        Check(QueueTool.MakeQueuePlan(ordinary,"p",Add(1),false).Orders.Single().Parameters["tileIndex"]=="77",
              "no blanket vision rule");

        var schema=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)!.AsObject();
        void CheckShape()
        {
            var p=schema["function"]!["parameters"]!;
            var items=p["properties"]!["items"]!;
            var note=items["description"]!.GetValue<string>();
            Check(note.StartsWith("add only, instead of item.") && note.Contains("[NeedsLiveVision]")==patched &&
                  note.Contains("LiveVisible sites in map_city for that city and item")==patched &&
                  items["items"]!["required"]!.AsArray().Single()!.GetValue<string>()=="item" &&
                  p["required"]!.AsArray().Select(x=>x!.GetValue<string>()).SequenceEqual(new[]{"cityId","op"}),
                  "batch site rule and required fields");
        }
        CheckShape();
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{schema},view);
        CheckShape();
        // A separate no-menu read (no x/y). Do not infer a cap from a name or a simple count.
        const string hamlet="Extension_Base_VillageCenter";
        var noMenu=Fixture();var owner=noMenu.Settlements[0];
        owner.AvailableConstructions=[];
        owner.TileIndex=78;owner.MainTerritoryIndex=3;owner.AttachedTerritoryIndices=[3];
        owner.Districts=[new(){DistrictGuid=99,TileIndex=84,Column=8,Row=1,DefinitionName=hamlet,
            ConstructibleType="ExtensionDistrict",Unicity="OnePerTerritory",DistrictType="Extension"}];
        var area=noMenu.Map.ExploredTerritories[0];area.SettlementStatus="City";area.SettlementCenterTileIndex=78;
        var hex=noMenu.Map.ExploredHexTiles[7];hex.DistrictName=hamlet;hex.VisibleDistrictGuid=99;
        string ReadMissing()
        {
            var x=InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(noMenu,0,61,"791",hamlet,null,null,
                (_,_,_)=>throw new InvalidOperationException("unexpected placement request"),
                _=>throw new InvalidOperationException("unexpected refresh"),default).GetAwaiter().GetResult();
            Check(x.Failure=="NoCatalogMatch" && x.Placement==null && ReferenceEquals(noMenu,x.View) &&
                x.Context?.Contains("791:catalog")==true && x.Context.Contains("Built here: 1"),"missing menu scope");
            return x.Context??"";
        }
        Check(ReadMissing().Contains("Every linked territory has a built entry."),"observed full coverage");
        hex.VisibilityState="ExploredFogged";hex.VisibleDistrictGuid=null;
        Check(!ReadMissing().Contains("OnePerTerritory"),"fog conceals the exact coverage link");
        hex.VisibilityState="LiveVisible";hex.VisibleDistrictGuid=99;owner.Districts[0].Unicity=null;
        Check(!ReadMissing().Contains("OnePerTerritory"),"no inferred unicity from a name");
        return count;
    }
}
