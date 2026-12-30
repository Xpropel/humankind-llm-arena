using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Synthetic only. Compare the NonTarget hash on the same machine and culture.
    public static string RunQueuePromise279(bool patched)
    {
        const string site="Extension_Base_Industry",wide="Infrastructure_Science_Family01_01";
        const string all="ConstructionOnValidTiles", unique="UniqueConstructibleInConstruction";
        int checks=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Queue promise "+label);
            checks++;
        }
        static EmpireCompleteHumanView View(bool spatial=true,int copies=1,string version="0.6.20")
        {
            var v=ExplicitQueueView(81);
            v.Meta.BridgeVersion=version;v.Meta.SeatObservationSequence=36;v.Meta.IsAlive=true;
            v.Meta.EmpireGuid=73;v.Meta.NumberOfMajorEmpires=4;v.Meta.WorldSeed=null;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(3);v.UnavailableSections.Clear();
            var c=v.Settlements[0];
            var name=spatial?site:wide;
            string category=spatial?"ExtensionDistrict":"SettlementImprovement";
            c.Districts=[];c.ConstructionQueue=[];c.ObservedConstructionQueueLength=copies;
            c.AvailableConstructions=[new(){DefinitionName=name,Category=category,ProviderEmpireIndex=-1,
                IsPositionable=spatial,IsAvailable=false,IsEmpireWideConstruction=false,IsArtificialWonder=false,
                IsSharedParticipation=false,AllowsBoroughExtension=spatial?true:null,
                FailureFlags=spatial?all:unique,ProductionCost=80,ProductionCostExact=80m}];
            v.Map.ExploredHexTiles.Clear();
            for(int i=0;i<4;i++)v.Map.ExploredHexTiles.Add(new(){Column=i+1,Row=1,TileIndex=77+i,
                TerritoryIndex=3,VisibilityState="LiveVisible",TerrainType="TerrainType_Prairie"});
            v.Map.ExploredTileCount=4;
            for(int i=0;i<copies;i++)
                c.ConstructionQueue.Add(new(){ConstructionId=9007199254740993UL+(ulong)i,QueueIndex=i,DefinitionName=name,
                    Category=category,TargetTileIndex=spatial?77+i:-1,TargetColumn=spatial?1+i:-1,TargetRow=spatial?1:-1,
                    ProductionCost=80,ProductionCostExact=80m,InvestedProduction=12,InvestedProductionExact=12m,
                    FailureFlags="None",Presentation=new(){FailureFlags="None",Frozen=false,ConstructionQueueFrame=77}});
            return v;
        }
        static SettlementCompleteState City(EmpireCompleteHumanView v)=>v.Settlements.Single();
        static AvailableConstructionDto Item(EmpireCompleteHumanView v)=>City(v).AvailableConstructions.Single();
        static QueuedConstructionDto Row(EmpireCompleteHumanView v,int i=0)=>City(v).ConstructionQueue[i];
        static string Map(EmpireCompleteHumanView v,bool compact=true,CityPlacement? live=null)=>
            LiveMapDatabase.ExecuteMapCity(v,"791",Item(v).DefinitionName,compact,false,live);
        static string Menu(EmpireCompleteHumanView v)=>EnginePanelInspector.FormatCitySelectableBuildMenu(City(v),v);
        static bool Promise(string text)=>text.Contains("will build normally") || text.Contains("remain valid") ||
            text.Contains("remains valid");
        static bool SiteCount(string text)=>text.Contains("0 Additional Valid Placement Hexes Remain") ||
            text.Contains("0 remaining valid hexes") || text.Contains("0 remaining unqueued legal placement hexes");
        static CityPlacement Live(EmpireCompleteHumanView v)
        {
            var c=City(v);var a=Item(v).CopyForPlacement();
            a.ValidPlacementTiles=[];a.ValidPlacementTilesTotalCount=0;a.ValidPlacementTilesTruncated=false;
            a.ValidPlacementTileOrder="EngineEvaluation";
            return new CityPlacement(791,PlacementIdentity.For(v.Meta,c),a,null,null);
        }
        ToolProcessOutcome Read(EmpireCompleteHumanView v,int seat=0)
        {
            var ctx=new ToolSessionContext(v.Meta.Turn,seat,new(),null!,null!,null!);
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="read",Name="map_city"},
                TurnToolCatalog.AllSpecs["map_city"],new(){{"cityId","791"}},v,default).GetAwaiter().GetResult();
            Check(result.AuditedActions.Count==0 && ReferenceEquals(v,result.UpdatedView),"no actions");
            return result;
        }

        // Live city-wide path needs no preview request. The queue entry may be paused
        // even though its masked failure flags are clear.
        var frozen=View(false);
        Row(frozen).Presentation.Frozen=true;
        var original=JsonSerializer.Serialize(City(frozen).ConstructionQueue);
        var read=Read(frozen);
        Check(read.Succeeded && read.Feedback.Contains("production paused") &&
            read.Feedback.Contains("QueuedValid")==(!patched) &&
            read.Feedback.Contains("QueueFlags=None UI Frozen=True")==patched,"city-wide frozen row");
        Check(original==JsonSerializer.Serialize(City(frozen).ConstructionQueue),"queue immutable");
        var denied=Read(frozen,1);
        Check(!denied.Succeeded && denied.ErrorCode=="MapUnavailable" && !denied.Feedback.Contains(wide),"seat");
        string linked=Map(frozen);
        Check(!Promise(linked) && linked.Contains("Queue #0 | FailureFlags=None | Frozen=True") &&
            linked.Contains("Already Queued at") && linked.Contains(unique),"modern lock and own queue");
        Check(linked.Contains("Completion of queued rows is unconfirmed.")==patched,"modern completion caution");
        var skip=InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(frozen,0,frozen.Meta.Turn,"791",wide,null,null,
            (_,_,_)=>throw new InvalidOperationException("unexpected preview"),
            _=>throw new InvalidOperationException("unexpected refresh"),default).GetAwaiter().GetResult();
        Check(skip.Failure==null && skip.Placement==null && ReferenceEquals(skip.View,frozen),"no map cursor");

        foreach(string? raw in new string?[]{null,"","  ","None"})
        {
            var v=View(false);
            Row(v).FailureFlags=raw;Row(v).Presentation=null;
            var s=Read(v).Feedback;
            string marker=raw=="None"?"QueueFlags=None":"QueueFlags=?";
            Check(s.Contains(marker)==patched && s.Contains("QueuedValid")==(!patched) &&
                !s.Contains("Frozen=False") && !s.Contains("Frozen=True"),"absent status");
            string facts=Map(v);
            Check(facts.Contains("Frozen=unknown") && !Promise(facts) &&
                (!patched || facts.Contains(raw=="None"?"FailureFlags=None":"FailureFlags=unknown")),"no UI row");
        }
        var blocked=View();
        Row(blocked).FailureFlags="ConstructionInsideBattle";Row(blocked).Presentation.Frozen=true;
        Item(blocked).FailureFlags=unique+"|ConstructionInsideBattle";
        Check(Map(blocked).Contains("FailureFlags=ConstructionInsideBattle | Frozen=True") &&
            Map(blocked).Contains(unique+"|ConstructionInsideBattle") && !Promise(Map(blocked)),"two flag sources");
        var noFlags=View();
        Item(noFlags).FailureFlags=null;
        string? menu=null;
        try { menu=Menu(noFlags); }
        catch(NullReferenceException) when(!patched) { }
        Check(patched?menu!=null && menu.Contains("unknown") && !menu.Contains("AlreadyQueued"):menu==null,
            "missing catalog flags must not crash a linked row");
        Check(Map(noFlags).Contains("Currently Locked ("+"\u0060unknown\u0060)") &&
            !Map(noFlags).Contains("Already Queued"),"catalog opacity");

        // No evaluation was returned. Neither a whole-city site count nor
        // the identity of the blocking item can be inferred from a menu flag.
        var noLink=View(copies:0);
        string unlinked=Map(noLink);
        Check(unlinked.Contains(all) && unlinked.Contains("Currently Locked")==patched &&
            unlinked.Contains("Reserved by Other Queued Constructions")==(!patched) &&
            SiteCount(unlinked)==(!patched) && !unlinked.Contains("Already Queued"),"no matching queue row");
        foreach(string key in new[]{"SomeOtherItem",site.ToLowerInvariant()})
        {
            var v=View();Row(v).DefinitionName=key;Row(v).LocalizedName=Item(v).LocalizedName="Shared display name";
            if(patched)Check(Map(v).Contains("Currently Locked") && !Map(v).Contains("Already Queued") &&
                !Map(v).Contains("Reserved by Other") && !Menu(v).Contains("AlreadyQueued#"),"unlinked title");
            else Check(Map(v).Contains("Reserved by Other") || Map(v).Contains("Already Queued"),"old association");
        }
        var near=View();Item(near).FailureFlags="Not"+all+"Extra";
        Check(Map(near).Contains("Already Queued")==(!patched) && Menu(near).Contains("AlreadyQueued#")==(!patched),
            "substrings are not flags");
        var current=View(copies:2);
        Row(current,1).FailureFlags="StabilityTooLow";Row(current,1).Presentation.Frozen=true;
        string several=Map(current);
        Check(several.Contains("Already Queued (2 copies)") && several.Contains("Queue #0 | FailureFlags=None | Frozen=False") &&
            several.Contains("Queue #1 | FailureFlags=StabilityTooLow | Frozen=True") &&
            SiteCount(several)==(!patched) && !Promise(several),"distinct per-copy flags");
        string catalog=Menu(current);
        Check(catalog.Contains("AlreadyQueued#0@(1,1),#1@(2,1)") && SiteCount(catalog)==(!patched) &&
            catalog.Contains("CatalogFlags="+all)==patched,"full catalog count");
        var live=Live(current);
        string evaluated=Map(current,true,live);
        Check(evaluated.Contains("Preview only.") && evaluated.Contains("TotalValidHexes=") &&
            evaluated.Contains("QueueFlags=StabilityTooLow UI Frozen=True")==patched &&
            !evaluated.Contains("Completion of queued rows") && !Promise(evaluated),"separate live cursor");
        current.Meta.SandboxFrame++;
        Check(Map(current,true,live)==Map(current),"stale cursor discarded");

        foreach(string version in new[]{"","0.6.18","0.6.19","0.6.20"})
        foreach(int n in new[]{1,2})
        foreach(string flag in new[]{all,unique})
        {
            var v=View(copies:n,version:version);
            Item(v).FailureFlags=flag;Row(v).FailureFlags=null;Row(v).Presentation=null;
            if(n==2){Row(v,1).FailureFlags="StabilityTooLow";Row(v,1).Presentation.Frozen=true;}
            string s=Map(v);
            bool old=version is "" or "0.6.18";
            Check(Promise(s)==(old && !patched) && s.Contains("Already Queued") &&
                s.Contains("Queue #0 | FailureFlags=unknown | Frozen=unknown")==(!old || patched),
                "historical branches");
            Check(!patched || n==1 || s.Contains("Queue #1 | FailureFlags=StabilityTooLow | Frozen=True"),
                "all retained rows");
            Check(!patched || (!SiteCount(s) && !s.Contains("only prevents queueing a duplicate copy")),"no future claim");
        }

        // All unaffected text comparisons use synthetic data and identical host settings.
        var control=View();Item(control).IsAvailable=true;Item(control).FailureFlags="None";
        var blockedSite=View();Row(blockedSite).FailureFlags="StabilityTooLow";
        var noQueue=View(copies:0);Item(noQueue).FailureFlags="ConstructionInsideBattle";
        var oldBlock=View(version:"0.6.18");Row(oldBlock).FailureFlags="StabilityTooLow";
        var unchanged=new[]{
            Map(control,false),Map(control,true,Live(control)),Read(control).Feedback,
            Menu(control),Read(blockedSite).Feedback,Read(oldBlock).Feedback,Map(noQueue),
            EnginePanelInspector.FormatCitySelectableBuildMenu(City(blockedSite),blockedSite,compactMode:true),
            EditableQueueToolHandler.FormatLiveCityQueueTimeline(City(frozen),frozen),
            EnginePanelInspector.InspectPanel(frozen,"cities","791:queue")
        };
        Check(unchanged[0].Contains("QueueFlags=None") && unchanged[4].Contains("QueueFlags=StabilityTooLow") &&
            unchanged[5].Contains("QueuedBlocked[StabilityTooLow]") &&
            unchanged[6].Contains("Currently Locked") && !unchanged[6].Contains("Already Queued"),
            "non-target status");
        var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(unchanged))));
        return $"checks={checks} frozen={read.Feedback.Length} linked={linked.Length} unlinked={unlinked.Length} "+
            $"multi={several.Length} menu={catalog.Length} live={evaluated.Length} NonTarget={digest}";
    }
}
