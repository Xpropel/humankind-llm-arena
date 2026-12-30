using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using Inspect=HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void CheckWonderLink276()
    {
        const string key=R275WonderCardTests.Item;
        const string link="4 listed. view_panel(tab=\"wonders\"). Once yours, map_city(cityId=\"<id>\",previewItem=\"<def>\").";
        const string old="Claimable wonders (4); check view_panel(tab='cities', targetId='<cityId>:placements') for site rules.";
        var ready=ExplicitQueueView();
        ready.Meta.BridgeVersion="0.6.20";
        string[] names=[key,key+"_A",key+"_B",key+"_C"];
        ready.WondersAndProjects.ArtificialWonders=names.Reverse().Select(name=>new ArtificialWonderDto{
            DefinitionName=name,Status="Unclaimed",ClaimCheckKnown=true,CanClaimNow=true,ClaimFailureFlags="None"
        }).ToList();
        var held=new ArtificialWonderDto{DefinitionName=key+"_Held",Status="Claimed",ClaimCheckKnown=true,
            ClaimedByEmpireIndex=1,ClaimerEmpireIndex=1,CanClaimNow=false};
        ready.WondersAndProjects.ArtificialWonders.Add(held);
        ready.WondersAndProjects.ClaimableWondersTotalCount=4;
        var spec=TurnToolCatalog.AllSpecs["claim_wonder"];
        string original=JsonSerializer.Serialize(spec.OpenAiDefinition);
        var used=new HashSet<string>();
        var menu=TurnToolCatalog.EvaluateDynamicPalette(ready,used);
        int at=menu.ActiveToolNames.IndexOf("claim_wonder");
        Assert(at>=0 && menu.ActiveToolNames.Contains("map_city") && menu.ActiveToolNames.Contains("view_panel"),
            "Missing claim or read-only entry.");
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(menu,ready);
        var tool=JsonSerializer.SerializeToNode(menu.OpenAiTools[at])!.AsObject();
        string initial=tool.ToJsonString(RequestBudgetCheck.Utf8Wire);
        var single=new List<JsonObject>{tool};
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(single,ready);
        string wire=tool.ToJsonString(RequestBudgetCheck.Utf8Wire);
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(single,ready);
        var prop=tool["function"]!["parameters"]!["properties"]!["wonder"]!;
        string text=prop["description"]!.GetValue<string>();
        Assert(text.EndsWith(link,StringComparison.Ordinal) && !text.Contains(":placements") &&
            text.Split(" Live note:").Length==2 && initial==wire && tool.ToJsonString(RequestBudgetCheck.Utf8Wire)==wire &&
            prop["enum"]!.AsArray().Select(x=>x!.GetValue<string>()).SequenceEqual(names,StringComparer.Ordinal) &&
            original==JsonSerializer.Serialize(spec.OpenAiDefinition),"Changed menu, base schema or repeated lookup.");
        prop["description"]=text.Replace(link,old,StringComparison.Ordinal);
        Assert(System.Text.Encoding.UTF8.GetByteCount(wire)<=System.Text.Encoding.UTF8.GetByteCount(
            tool.ToJsonString(RequestBudgetCheck.Utf8Wire)) && link.Length<=old.Length,
            "The new hint increased wire size.");
        Assert(TurnToolCatalog.TryParseArguments("view_panel","{\"tab\":\"wonders\"}",out var panel) &&
            panel.Count==1 && panel["tab"]=="wonders" &&
            TurnToolCatalog.TryParseArguments("map_city",JsonSerializer.Serialize(new{cityId="201",previewItem=key}),out var map) &&
            map.Count==2 && map["cityId"]=="201" && map["previewItem"]==key,"Bad example parameters.");
        used.Add("claim_wonder");
        Assert(!TurnToolCatalog.EvaluateDynamicPalette(ready,used).ActiveToolNames.Contains("claim_wonder"),
            "A consumed claim reappeared.");
        used.Clear();
        var v=R275WonderCardTests.Fixture();
        var card=v.WondersAndProjects.ArtificialWonders.Single();
        card.ClaimFailureFlags="NotEnoughWonderCulturalStock";
        v.WondersAndProjects.ClaimableWondersTotalCount=0;
        Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder",v).IsAvailable &&
            EnginePanelInspector.WonderClaimCard(v,card).Contains("CanClaimNow=False") &&
            R275WonderCardTests.Read(v,"201").Feedback.Contains("No wonder site verified."),
            "An unclaimed card became claimable or selectable.");
        card.CanClaimNow=true;card.ClaimFailureFlags="None";
        v.WondersAndProjects.ClaimableWondersTotalCount=1;
        Assert(EnginePanelInspector.WonderClaimCard(v,card).Contains("CanClaimNow=True") &&
            R275WonderCardTests.Read(v,"201").Feedback.Contains("No wonder site verified.") &&
            !PlayerViewBoundary.EmpirePlacementSelection(v,201,key),"A claim quote authorized placement.");

        card.Status="Claimed";card.IsClaimedByViewer=true;card.CanClaimNow=false;
        card.ClaimerEmpireIndex=card.ClaimedByEmpireIndex=card.CurrentEmpireIndex=1;
        card.CanPlaceNow=card.PlacementCheckKnown=true;
        v.WondersAndProjects.ClaimableWondersTotalCount=0;
        var city=v.Settlements[0];
        var item=new AvailableConstructionDto{DefinitionName=key,Category="ArtificialWonder",ProviderEmpireIndex=-1,
            IsArtificialWonder=true,IsPositionable=true,IsSharedParticipation=false,IsEmpireWideConstruction=true,
            IsAvailable=false,FailureFlags="NoValidTileInRegion",FullFailureFlags="NoValidTileInRegion"};
        city.AvailableConstructions.Add(item);
        int probes=0;
        Inspect.PlacementRead? Sites(string id)=>Inspect.ReadNationalPlacement(v,1,26,id,key,null,null,(viewer,q,_)=>{
            probes++;
            Assert(viewer==1 && q.SettlementGuid==201 && q.DefinitionName==key &&
                q.LoadId==v.Meta.LoadId && q.ExpectedTurn==26,"Wrong city, item or scope.");
            return Task.FromResult<WonderPlacementPreviewDto?>(new(){Succeeded=true,EmpireIndex=1,
                DefinitionName=key,SettlementGuid=201,LoadId=v.Meta.LoadId,Turn=26,ResultFrame=77,
                RequestStatus="Completed",ValidTileCount=0,PerSettlement=[new(){SettlementGuid=201,ValidTileCount=0}]});
        },default).GetAwaiter().GetResult();
        Assert(Sites("202")==null && Sites("201") is {UnsentWonder:not null,Placement:null} && probes==0,
            "Missing or unavailable city item caused a cursor request.");
        item.IsAvailable=true;item.FailureFlags=item.FullFailureFlags="None";
        int districts=0;
        city.AvailableConstructions.Add(new(){DefinitionName="Quarter",Category="ExtensionDistrict",ProviderEmpireIndex=-1,
            IsAvailable=true,IsPositionable=true,IsEmpireWideConstruction=false,IsArtificialWonder=false,
            IsSharedParticipation=false,AllowsBoroughExtension=false});
        var page=Inspect.ReadPlacementPage(v,1,26,"201:placements","1",(viewer,q,_)=>{
            districts++;
            Assert(viewer==1 && q.SettlementGuid==201 && q.DistrictDefinitionName=="Quarter",
                "The ordinary district survey tried to preview a wonder.");
            return Task.FromResult<DistrictPlacementPreviewResponseDto?>(null);
        },default).GetAwaiter().GetResult();
        Assert(page.Succeeded && districts==1 && page.Feedback.Contains("Quarter") && !page.Feedback.Contains(key) &&
            page.AuditedActions.Count==0 && probes==0,"The ordinary survey route changed.");
        Assert(Sites("201") is {Placement:not null,UnsentWonder:null} && probes==1 && city.ConstructionQueue.Count==0,
            "The available wonder did not reach the exact city cursor, or the read changed the queue.");
    }
}
