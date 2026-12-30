using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Synthetic city, menu, balance and queue. Never supply a transport.
    public static int RunOccupied278Controls()
    {
        int count=0;
        void Check(bool pass,string key) { Assert(pass,"Occupied278 "+key); count++; }
        const string id="Extension_Base_Military";
        const string selector="view_panel(tab=\"cities\",targetId=\"1025:queue\")";
        const string issue="ERROR [DuplicateQueuedHex]";
        const string blocked="available=true cannot buy queued work.";
        const string behind="This row is behind the head.";
        const string quote="MoneyQuote=64 Treasury=180 CatalogMoneyAffordable=True";
        const string limits="Affordability does not confirm site validity.";
        EmpireCompleteHumanView View()
        {
            var snapshot=Batch2BaseView(0); var m=snapshot.Meta;
            m.GameId="synthetic";m.LoadId="load";m.BridgeVersion="0.6.20";m.EmpireGuid=100;m.Turn=58;
            m.IsAlive=true;m.WorldSeed=null;m.WorldWidth=76;m.WorldHeight=43;m.SandboxFrame=49;
            m.SeatObservationSequence=44;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(5);
            snapshot.UnavailableSections=[];snapshot.Map.HexTilesIncluded=true;
            snapshot.Map.ExploredHexTiles=[
                new(){TileIndex=2590,Column=6,Row=34,TerritoryIndex=5,VisibilityState="LiveVisible"},
                new(){TileIndex=2591,Column=7,Row=34,TerritoryIndex=5,VisibilityState="LiveVisible"}];
            snapshot.Map.ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=0,SettlementGuid=1025}];
            snapshot.Economy.MoneyStock=180;snapshot.Economy.MoneyStockExact=180m;
            snapshot.Economy.FixedPointScale=1000;snapshot.Economy.MoneyStockRaw=180000;
            snapshot.Settlements=[new(){SettlementGuid=1025,Name="Fixture",Status="City",MainTerritoryIndex=5,
                IsAbleToProduce=true,ObservedConstructionQueueLength=18,
                ConstructionQueue=Enumerable.Range(0,18).Select(n=>new QueuedConstructionDto{
                    QueueIndex=n,ConstructionId=9007199254740993UL+(ulong)n,
                    DefinitionName=n==1?id:"Demo_"+n,LocalizedName="Fixture",FailureFlags="None",
                    Category=n==1?"ExtensionDistrict":"SettlementImprovement",
                    TargetTileIndex=n==1?2590:-1,TargetColumn=n==1?6:-1,TargetRow=n==1?34:-1}).ToList(),
                AvailableConstructions=[new(){DefinitionName=id,Category="ExtensionDistrict",ProviderEmpireIndex=-1,
                    IsPositionable=true,AllowsBoroughExtension=false,IsAvailable=true,IsSharedParticipation=false,
                    IsArtificialWonder=false,IsEmpireWideConstruction=false,FailureFlags="None",FullFailureFlags="None",
                    BuyoutInputs=new(){SettlementStatus="City",Captured=false,BuyoutWithMoney=true,
                        DefinitionAllowsBuyout=true,MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=64,PopulationInstantCost=0,InfluenceInstantCost=0},
                    CanAffordMoneyBuyout=true,ValidPlacementTiles=[new(){TileIndex=2591,Column=7,Row=34,TerritoryIndex=5}]}]}];
            return snapshot;
        }
        Dictionary<string,string> Args()=>new(){["cityId"]="1025",["item"]=id,["available"]="true",
            ["mode"]="money",["x"]="6",["y"]="34"};
        GameActionCommandDto Cmd(EmpireCompleteHumanView current)=>
            Sim.TranslateToBridgeCommand("one","city_buyout",Args(),current).Cmd!;
        var a=View();
        var call=new LlmToolCall{Id="one",Name="city_buyout",
            ArgumentsJson="""{"cityId":"1025","item":"Extension_Base_Military","available":true,"mode":"money","x":6,"y":34}"""};
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];
        var denied=new Sim().ExecuteAsync(new ToolSessionContext(58,0,new(),null!,null!,null!),call,
            spec,Args(),a,default).GetAwaiter().GetResult();
        var (cmd,result)=denied.AuditedActions.Single();
        var text=denied.Feedback;
        Check(!denied.Succeeded && denied.ErrorCode=="DuplicateQueuedHex" && ReferenceEquals(a,denied.UpdatedView) &&
            !result.Succeeded && result.OrderType=="PreFlightValidation" && result.OrderResponse==denied.ErrorCode &&
            result.PostOrderResponse==null && result.PostOrderResponseValue==null && result.Message==text &&
            OrderAudit.Kind(result)==OrderAudit.Rejected && OrderAudit.VerifiedActions(new[]{result})==0,"preflight");
        Check(cmd.ActionType=="buyout_available_construction" && cmd.Parameters.Count==4 &&
            cmd.Parameters["settlementGuid"]=="1025" && cmd.Parameters["constructibleName"]==id &&
            cmd.Parameters["tileIndex"]=="2590" && cmd.Parameters["currency"]=="Money" &&
            !text.Contains("900719925") && !text.Contains("index=0") && !text.Contains("city_queue("),"no redirect");
        Check(text.StartsWith(issue+" F49 cityId=1025 (6,34) is occupied by queue [1]. Same item. No order sent.") &&
            text.Contains(blocked) && text.Contains(behind) && text.Contains("Neither its name nor x,y can buy it.") &&
            text.Contains(selector) && text.Contains(quote) && text.Contains(limits) && text.Length<400,"recovery");
        Assert(text.Contains("No order sent. Other calls are separate.") &&
            !text.Contains("No calls executed") && !text.Contains("automatically"),"Explain this call only.");
        var panel=EnginePanelInspector.InspectPanel(a,"cities","1025:queue");
        Check(panel.Split('\n').Any(line=>line.Contains("`[1]`") && line.Contains(id) && line.Contains("@ (6,34)")),
            "read-only selector");
        var args=Args();args.Remove("available");
        var bySite=Sim.TranslateToBridgeCommand("other","city_buyout",args,a);
        Check(bySite.Cmd==null && bySite.Error?.Contains("BuyoutCurrentOnly")==true,"no coordinate bypass");
        args.Remove("x");args.Remove("y");
        Check(Sim.TranslateToBridgeCommand("other","city_buyout",args,a).Error?.Contains("BuyoutCurrentOnly")==true,
            "no name bypass");
        args=Args();args["index"]="0";
        Check(Sim.TranslateToBridgeCommand("other","city_buyout",args,a).Cmd==null,"no mixed selector");

        var v=View();var city=v.Settlements.Single();
        string Read()=>Sim.ValidateAgainstLiveState(cmd,v)??"";
        var q=city.ConstructionQueue;
        q[1].DefinitionName="AnotherDistrict";
        Check(Read().Contains("Different item.") && Read().Contains("queued for another item") &&
            !Read().Contains(behind) && !Read().Contains("AnotherDistrict") && Read().Contains(selector),"different item");
        var ac=city.AvailableConstructions.Single();
        ac.ValidPlacementTiles!.Add(new(){TileIndex=2590,Column=6,Row=34,TerritoryIndex=5});
        var filtered=LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city,ac,v.Map.ExploredTerritories,
            v.Map.ExploredHexTiles.ToDictionary(h=>h.TileIndex),76,liveView:true);
        Check(filtered.Count==1 && filtered[0].TileIndex==2591 && Read().Contains(issue),"stale candidate");
        q[1].DefinitionName=id;
        (q[0],q[1])=(q[1],q[0]);q[0].QueueIndex=0;q[1].QueueIndex=1;
        Check(Read().Contains("queue [0]. Same item.") && Read().Contains(blocked) &&
            !Read().Contains(behind) && !Read().Contains("index=0"),"head still distinct");
        var byHead=Args();byHead.Remove("available");
        var after=Sim.TranslateToBridgeCommand("another","city_buyout",byHead,v);
        Check(after.Cmd is {ActionType:"buyout_construction"} selected &&
            selected.Parameters["constructionIndex"]=="0" && selected.Parameters["constructionId"]=="9007199254740994",
            "separate queued route, explicitly selected");
        ac.CanAffordMoneyBuyout=false;
        Check(Read().Contains("CatalogMoneyAffordable=False") && Read().Contains(issue),"negative budget");
        ac.UiBuyoutPrices=null!;
        Check(!Read().Contains("MoneyQuote") && !Read().Contains(limits) && Read().Contains(issue),"unseen quote");

        foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
            x=>x.Settlements[0].ObservedConstructionQueueLength=19,
            x=>x.Settlements[0].ConstructionQueue[1].TargetColumn=7,
            x=>x.Settlements[0].ConstructionQueue[1].ConstructionId=x.Settlements[0].ConstructionQueue[0].ConstructionId,
            x=>x.Settlements[0].ConstructionQueue[2].TargetTileIndex=2590,
            x=>x.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=1,
            x=>x.Settlements[0].AvailableConstructions[0].AllowsBoroughExtension=null,
            x=>x.Map.ExploredTerritories[0].OwnerEmpireIndex=1,
            x=>x.Map.ExploredTerritories[0].SettlementGuid=987,
            x=>x.Map.ExploredHexTiles[0].VisibilityState="Unknown",
            x=>x.UnavailableSections.Add("Domain4.Settlements"),
            x=>x.Meta.BridgeVersion="0.6.19"
        }){
            v=View();mutate(v);
            string assessment=Read();
            Check(!assessment.Contains(issue) && !assessment.Contains(selector),"no new site conclusion");
        }
        v=View();var row=v.Settlements[0].ConstructionQueue[1];
        row.TargetTileIndex=row.TargetColumn=row.TargetRow=-1;
        row.Category="EmpireWideConstructionParticipation";row.DefinitionName="Shared";
        var other=View().Settlements[0];other.SettlementGuid=877;
        v.Settlements.Add(other);
        Check(!Read().Contains(issue) && !Read().Contains(selector),"city-wide participation and different city");
        v=View();var next=Args();next["x"]="7";
        var alternate=Sim.TranslateToBridgeCommand("other","city_buyout",next,v).Cmd!;
        Check(alternate.Parameters["tileIndex"]=="2591" &&
            Sim.ValidateAgainstLiveState(alternate,v)==null,"separate site");
        cmd=Cmd(v);cmd.Parameters["review"]="invalid";
        Check(!Read().Contains(issue) && !Read().Contains(selector),"deposit review has a separate guard");

        var node=JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!.AsObject();
        void CheckSchema(){
            var f=node["function"]!;var p=f["parameters"]!;
            string title=f["description"]!.GetValue<string>();
            string flag=p["properties"]!["available"]!["description"]!.GetValue<string>();
            string itemHint=p["properties"]!["item"]!["description"]!.GetValue<string>();
            Assert(title.Contains("Recheck a new head next response.") && title.Contains("exact item (+x,y for sites)") &&
                itemHint.Contains("Match [0] uniquely") && title.Length+flag.Length+itemHint.Length<=306,
                "Head review, site and selector hints stay within the previous size.");
            Check(title.Contains("Supply index=0 or item") && title.Contains("only the current construction") &&
                title.Contains("available=true") && flag.Contains("Affordable districts need an unqueued site.") &&
                flag.Contains("Omit for queue.") && title.Length+flag.Length<=253 &&
                p["required"]!.AsArray().Select(n=>n!.GetValue<string>()).SequenceEqual(new[]{"cityId","mode"}),
                "bound schema");
        }
        CheckSchema();
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{node},View());
        CheckSchema();
        var modeView=View();
        var town=modeView.Settlements[0];var permissions=town.AvailableConstructions[0].BuyoutInputs!;
        town.ConstructionQueue[0].Presentation=new(){MoneyAllowed=true,MoneyAffordable=true};
        permissions.BuyoutWithInfluence=false;
        permissions.DefinitionAllowsPopulation=false;
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{node},modeView);
        CheckSchema();
        v=modeView;cmd=Cmd(v);
        Check(node["function"]!["parameters"]!["properties"]!["mode"]!["enum"]!.AsArray().Single()!.GetValue<string>()=="money" &&
            Read().Contains(issue),"narrowed money option still cannot select an occupied site");
        return count;
    }
}
