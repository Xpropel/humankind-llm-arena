using HumankindArena.PlayerScope;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RejectQueueInput(EmpireCompleteHumanView v, bool research,
        Dictionary<string,string> args, string code = "InvalidArguments")
    {
        try { QueueTool.MakeQueuePlan(v,"bad",args,research); }
        catch (QueueTool.QueueInputException ex)
        {
            Assert(ex.Code == code, $"Expected {code}, got {ex.Code} ({ex.Message})");
            return;
        }
        throw new InvalidOperationException("Ambiguous queue instruction became an order.");
    }

    private static EmpireCompleteHumanView ExplicitQueueView(int frame = 5)
    {
        var v = BuildBaseEra1View();
        v.Meta.GameId = "queue-check";
        v.Meta.LoadId = "sample";
        v.Meta.SandboxFrame = frame;
        v.Meta.BridgeVersion = "0.6.17";
        var city = v.Settlements[0];
        city.ConstructionQueue[0].ConstructionId = 30;
        city.ConstructionQueue[0].TargetTileIndex = -1;
        city.AvailableConstructions = new()
        {
            new() {DefinitionName="Workshop",IsAvailable=true,IsPositionable=false},
            new() {DefinitionName="Aqueduct",IsAvailable=true,IsPositionable=false},
            new() {DefinitionName="Market",IsAvailable=true,IsPositionable=false},
            new() {DefinitionName="Quarter",IsAvailable=true,IsPositionable=true},
            new() {DefinitionName="Temple",IsAvailable=true,IsPositionable=true,IsEmpireWideConstruction=true}
        };
        v.Map.HexTilesIncluded=true;
        v.Map.ExploredTerritories = new() { new() { TerritoryIndex=3,OwnerEmpireIndex=0,SettlementGuid=791 } };
        v.Map.ExploredHexTiles = new() { new() { TileIndex=77,Column=1,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible" } };
        return v;
    }

    private static void RunExplicitQueue17Tests(Action<string,Action> Run)
    {
        RunPrivateConstruction19Tests(Run);
        Run("R280 an unqualified buyout name miss only suggests a check of the same city catalog",()=>
            Assert(CheckQueueMissHints280(true)==81,"Missing queue miss coverage."));
        Run("R280 direct city buyout binds selection, no-order feedback and the correct catalog",()=>
            Assert(CheckDirectBuyoutHints280(true)==64,"Missing direct purchase coverage."));
        Run("R267. Buyout selection is explicit in both catalogs and in the no-order response", () =>
        {
            var v=ExplicitQueueView();
            var request=new Dictionary<string,string>{{"cityId","791"},{"mode","money"}};
            var missing=SettlementOrderSelection.Check("city_buyout",request,v);
            Assert(missing != null && missing.StartsWith("ERROR [BuyoutSelectionRequired] No order sent.") &&
                missing.Contains("791:queue") && missing.Contains("791:buyout") &&
                missing.Contains("index=0 or a unique item") && missing.Contains("available=true") &&
                missing.Contains("no index") &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("missing","city_buyout",request,v).Cmd==null,
                "Missing selection lost its scoped recovery or silently selected the head.");
            Assert(SettlementOrderSelection.Check("city_buyout",new(request){["available"]="false"},v)==missing &&
                SettlementOrderSelection.Check("city_buyout",new(request){["available"]="true"},v)?.Contains(":queue")==false &&
                SettlementOrderSelection.Check("city_buyout",new(request){["cityId"]="902"},v)?.Contains("[InvalidCityId]")==true &&
                SettlementOrderSelection.Check("city_buyout",new(request){["x"]="0"},v)?.Contains("[BuyoutCoordinates]")==true &&
                SettlementOrderSelection.Check("city_buyout",new(request){["index"]="0"},v)==null &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("correct","city_buyout",
                    new(request){["index"]="0"},v).Cmd?.Parameters["constructionId"]=="30",
                "Queue advice bypassed a guard or required both selectors.");
            var spec=System.Text.Json.JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["city_buyout"].OpenAiDefinition)!.AsObject();
            void CheckFields()
            {
                var fn=spec["function"]!;
                var p=fn["parameters"]!;
                var props=p["properties"]!;
                Assert(fn["description"]!.GetValue<string>().Contains("Supply index=0 or item") &&
                    props["index"]!["description"]!.GetValue<string>().Contains("queue head") &&
                    props["item"]!["description"]!.GetValue<string>().Contains("Required without index") &&
                    p["required"]!.AsArray().Select(n=>n!.GetValue<string>()).SequenceEqual(new[]{"cityId","mode"}),
                    "Catalog hid the conditional selector or made all purchase paths require both fields.");
            }
            CheckFields();
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{spec},v);
            CheckFields();
        });
        Run("City17. Removing a completed improvement requires confirmation, the current family tier and a bound next frame", () =>
        {
            var args = new Dictionary<string,string>
                { ["op"]="remove_improvement",["cityId"]="791",["item"]="Current",["confirm"]="true" };
            static EmpireCompleteHumanView Frame(bool removed=false)
            {
                var view=ExplicitQueueView(removed ? 6 : 5);
                var city=view.Settlements.Single();
                city.Status="City";
                city.BuiltInfrastructuresObserved=true;
                city.BuiltInfrastructures=[
                    new(){DefinitionName="Older",FamilyName="F",IsLastOfFamily=removed},
                    new(){DefinitionName="Other",FamilyName="G",IsLastOfFamily=true}];
                if (!removed)city.BuiltInfrastructures.Insert(1,new(){DefinitionName="Current",FamilyName="F",IsLastOfFamily=true});
                return view;
            }
            var before=Frame();
            GameActionCommandDto? Plan(EmpireCompleteHumanView v, Dictionary<string,string> request) =>
                SimulationOrderToolHandler.TranslateToBridgeCommand("demolish","city_admin",request,v).Cmd;
            var cmd=Plan(before,args)!;
            Assert(cmd != null && cmd.ActionType=="remove_settlement_improvement" && cmd.Parameters.Count==4 &&
                cmd.Parameters["improvementName"]=="Current" && cmd.Parameters["confirm"]=="true" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,before)==null,"Current improvement not selectable.");
            foreach (var bad in new[]{new Dictionary<string,string>(args){["confirm"]="false"},
                new(args){["cityId"]="111"},new(args){["item"]="Older"},new(args){["item"]="F"},
                new(args){["item"]=" Current"},new(args){["targetCityId"]="791"},new(args){["item"]="current"}})
                Assert(Plan(before,bad)==null,"Invalid selection or absent confirmation became a removal.");
            var noConfirm=new Dictionary<string,string>(args);
            noConfirm.Remove("confirm");
            Assert(Plan(before,noConfirm)==null,"Implicit removal confirmation.");
            foreach (Action<SettlementCompleteState> change in new Action<SettlementCompleteState>[]
            {
                c=>c.Status="Camp", c=>c.BuiltInfrastructuresObserved=null,
                c=>c.BuiltInfrastructures[0].IsLastOfFamily=true, c=>c.BuiltInfrastructures[1].IsLastOfFamily=null,
                c=>c.BuiltInfrastructures.Add(c.BuiltInfrastructures[1])
            })
            {
                var invalid=Frame(); change(invalid.Settlements[0]);
                Assert(Plan(invalid,args)==null && SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,invalid)!=null,
                    "A stale, ambiguous or unobserved improvement was accepted.");
            }
            var ticket = new GameActionResultDto { Succeeded=true,ActionType=cmd!.ActionType,ActionId=cmd.ActionId,
                OrderType="OrderRemoveSettlementImprovement",OrderResponse="Valid" };
            OrderOutcomeKind Result(EmpireCompleteHumanView after) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,before,after).Outcome;
            Assert(Result(Frame(true))==OrderOutcomeKind.Applied,"Confirmed return to the previous native tier not recognized.");
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]
            {
                v=>v.Meta.SandboxFrame=5, v=>v.Meta.LoadId="different", v=>v.Meta.EmpireIndex=1,
                v=>v.Settlements[0].BuiltInfrastructuresObserved=null,
                v=>v.Settlements[0].BuiltInfrastructures[0].IsLastOfFamily=false,
                v=>v.Settlements[0].BuiltInfrastructures.RemoveAt(1),v=>v.Settlements[0].FoundationTurn++,
                v=>v.Settlements.Clear()
            })
            {
                var bad=Frame(true); change(bad);
                Assert(Result(bad)!=OrderOutcomeKind.Applied,"Unrelated or unobserved city delta reported as applied.");
            }
            ticket.OrderType="EditorOrderRemoveSettlementImprovement";
            Assert(Result(Frame(true))==OrderOutcomeKind.PendingOrUnverified,"Editor ticket verified a player order.");
            ticket.OrderType="OrderRemoveSettlementImprovement";
            ticket.IsTimeout=true;
            Assert(Result(Frame(true))==OrderOutcomeKind.PendingOrUnverified,"Timeout became success.");
            ticket.IsTimeout=false; ticket.Succeeded=false;
            Assert(Result(Frame(true))==OrderOutcomeKind.Failed,"Declined ticket became success.");
        });

        Run("Queue17. Live city orders require one unambiguous operation, target, mode and worker count", () =>
        {
            var v = ExplicitQueueView();
            var city = v.Settlements.Single();
            var first = city.ConstructionQueue.Single();
            first.DefinitionName = "Workshop";
            GameActionCommandDto? Pick(string tool, params string[] pairs)
            {
                var args = new Dictionary<string,string>();
                for (int i=0;i<pairs.Length;i+=2) args.Add(pairs[i], pairs[i+1]);
                return SimulationOrderToolHandler.TranslateToBridgeCommand("check",tool,args,v).Cmd;
            }
            Assert(Pick("city_admin","op","liberate","cityId","791") == null &&
                   Pick("city_admin","op","merge_city","cityId","791","targetId","791") == null &&
                   Pick("city_admin","op","merge_city","cityId","791","targetCityId","791") == null &&
                   Pick("city_admin","op","policy","cityId","791","priorityOrder","Food,,Industry,Money,Science") == null &&
                   Pick("city_admin","op","procession","cityId","791","durationTurns","8") == null &&
                   Pick("upgrade_outpost","cityId","791") == null &&
                   Pick("detach_territory","cityId","791") == null,
                   "A missing, contradictory or unrelated city parameter became an order.");
            Assert(Pick("city_workers","cityId","791","job","food") == null &&
                   Pick("city_workers","cityId","791","job","food","count","2") == null &&
                   Pick("city_workers","cityId","791","job","food","delta","1","toJob","") == null &&
                   Pick("city_workers","cityId","791","job","food","delta","0") == null &&
                   Pick("city_workers","cityId","791","job","food","delta","1") == null &&
                   Pick("city_workers","cityId","791","job","food","delta","-1","toJob","science") == null &&
                   Pick("city_workers","cityId","791","job","food","delta","2","toJob","science")?.Parameters["delta"]=="2",
                   "The explicit workforce selection changed.");
            Assert(Pick("city_buyout","cityId","791","mode","money") == null &&
                   Pick("city_buyout","cityId","791","index","0") == null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0","item","") == null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0","count","2") == null &&
                   Pick("city_buyout","cityId","791","mode","money","item","Workshop","x","0","y","0") == null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0","currency","Influence") == null &&
                   Pick("city_buyout","cityId","791","mode","money","available","true","item","Quarter") == null,
                   "The tool ignored an incomplete or conflicting buyout selection.");
            city.ConstructionQueue.Add(new() { QueueIndex=1, ConstructionId=31, DefinitionName="Workshop", TargetTileIndex=-1 });
            Assert(Pick("city_buyout","cityId","791","mode","money","item","Workshop")==null &&
                   Pick("city_buyout","cityId","791","mode","money","item","Workshop","index","1")==null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0","constructionId","31")==null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0","constructionId","30")==null &&
                   Pick("city_buyout","cityId","791","mode","money","index","0")?.Parameters["constructionId"]=="30" &&
                   Pick("city_buyout","cityId","791","mode","money","item","Workshop","index","0")?.Parameters["constructionId"]=="30",
                   "Only the reviewed head may be selected. The native key must be bound internally.");
            first.ConstructionId=31;
            Assert(Pick("city_buyout","cityId","791","mode","money","index","0") == null, "Duplicated queue identity accepted.");
            RejectQueueInput(v,false,new() { ["cityId"]="791", ["op"]="remove", ["index"]="0" },"QueueUnverified");
            city.ConstructionQueue.Clear();
            RejectQueueInput(v,false,new() { ["cityId"]="791", ["op"]="clear" });
            v.Settlements.Add(new() { SettlementGuid=791, Status="City" });
            Assert(Pick("city_admin","op","change_capital","cityId","791")==null, "A duplicate city selected the first row.");
        });

        Run("Queue17. Definition duration and production time label their actual source", () =>
        {
            var v=ExplicitQueueView();
            Dictionary<string,string> Card(string type, string duration) => new()
                { ["definitionType"]=type, ["definitionName"]="Status_Test", ["durationTurns"]=duration };
            foreach (string invalid in new[] { "", "1.5", "0", "unknown", "2147483648" })
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(Card("status",invalid),v).Request == null,
                    "Malformed duration silently used the default.");
            Assert(DefinitionInspectFormatter.BuildInspectionRequest(Card("technology","5"),v).Request == null,
                "An unrelated definition accepted a forced duration.");
            var request=DefinitionInspectFormatter.BuildInspectionRequest(Card("status","5"),v).Request!;
            var response=new DefinitionInspectionDto
            {
                ViewerEmpireIndex=v.Meta.EmpireIndex, SandboxFrame=v.Meta.SandboxFrame, GameId=v.Meta.GameId, LoadId=v.Meta.LoadId,
                Turn=v.Meta.Turn, Source=DefinitionInspectionCodes.SourceEngine, Succeeded=true,
                DefinitionName=request.DefinitionName, DefinitionType=request.DefinitionType, EffectiveDurationTurns=6
            };
            Assert(!DefinitionInspectionSession.MatchesRequest(request,response,v), "An unrelated status duration was accepted.");
            response.EffectiveDurationTurns=5;
            Assert(DefinitionInspectionSession.MatchesRequest(request,response,v) &&
                   DefinitionInspectFormatter.FormatResult(response,v,false,requestedDuration:request.DurationTurns)
                       .Contains("Duration preview: 5 turn(s)"), "An explicit preview read as the current effect's lifetime.");
            response.EffectiveDurationTurns=0;
            Assert(!DefinitionInspectionSession.MatchesRequest(request,response,v) &&
                   DefinitionInspectFormatter.FormatResult(response,v,false).Contains("0 (engine value, finite duration unconfirmed)"),
                   "A zero native duration became a forced five-turn preview.");
            response.EffectiveDurationTurns=null;
            Assert(DefinitionInspectFormatter.FormatResult(response,v,false).Contains("Effective duration unavailable."),
                   "The missing duration became an explicit zero.");
            var offer=new AvailableConstructionDto { ProductionCostExact=10m };
            Assert(ConstructionQueueTiming.CatalogTime(offer,3m)=="est. 4" && ConstructionQueueTiming.CatalogTime(offer,null)=="?",
                "A rate estimate became a live quote.");
            offer.NumberOfProductionTurns=offer.ExactTurnsToBuild=0;
            Assert(ConstructionQueueTiming.CatalogTime(offer,3m)=="UI 0", "A genuine zero-turn quote was replaced by a rate estimate.");
        });

        Run("Queue17. Wrong native receipt cannot confirm a matching state change or authorize a second order", () =>
        {
            var v=ExplicitQueueView();
            var next=ExplicitQueueView(6);
            next.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=31,DefinitionName="Workshop",TargetTileIndex=-1 });
            var plan=QueueTool.MakeQueuePlan(v,"batch",new() { ["op"]="add",["cityId"]="791",
                ["items"]="[{\"item\":\"Workshop\"},{\"item\":\"Market\"}]" },false);
            int sends=0, reads=0;
            var result=QueueTool.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,
                cmd=>Task.FromResult(new GameActionResultDto
                {
                    ActionId=cmd.ActionId, ActionType=cmd.ActionType, Succeeded=++sends==1, OrderResponse="Valid",
                    OrderType="OrderRemoveConstructionAt", Message="raw"
                }),
                _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(next);},CancellationToken.None).GetAwaiter().GetResult();
            var raw=result.AuditedActions.Single().Res;
            Assert(!result.Succeeded && result.ErrorCode=="PendingOrUnverified" && sends==1 && reads==0 &&
                   raw.Succeeded && raw.OrderResponse=="Valid" && raw.Message=="raw" &&
                   raw.OutcomeKind==OrderOutcomeKind.PendingOrUnverified, "A different order was credited or an engine reply was rewritten.");
        });

        Run("CityOrders11: an exact project parent in the current catalogue identifies the separate site order",()=>
        {
            var v=ExplicitQueueView();v.Meta.BridgeVersion="0.6.19";
            var c=v.Settlements[0];
            var project=c.AvailableConstructions.Single(x=>x.DefinitionName=="Temple");
            project.DefinitionName="Extension_HolySite_Shamanism";project.IsSharedParticipation=false;
            project.LocalizedName="Shrine";project.IsArtificialWonder=false;
            string Map(string name)=>LiveMapDatabase.ExecuteMapCity(v,"791",name,true);
            string id=project.DefinitionName;
            string op="op=\"start_shared\"";
            Assert(Map(id).Contains(op) && Map("Shrine").Contains("item=\""+id+"\"") &&
                EnginePanelInspector.FormatCatalogConstraintBadges(project).Contains("[op=start_shared]"),
                "A shared project parent appeared as an ordinary queue entry.");
            var order=QueueTool.MakeQueuePlan(v,"site",new() {["op"]="start_shared",["cityId"]="791",
                ["item"]=id,["x"]="1",["y"]="1"},false).Orders.Single();
            Assert(order.ActionType=="start_empire_wide_construction" && order.Parameters["tileIndex"]=="77",
                "Operation syntax no longer maps to its original order.");
            var other=c.AvailableConstructions[0];other.LocalizedName="Shrine";
            Assert(Map("Shrine").StartsWith("ERROR: Ambiguous") && Map(id).Contains(op),
                "An alias collision changed the selected definition.");
            other.LocalizedName=id;
            Assert(Map(id).Contains(op),"A title shadowed an exact project.");
            project.ProviderEmpireIndex=3;Assert(!Map(id).Contains(op),"Unverified foreign provider.");
            project.ProviderEmpireIndex=-1;project.IsSharedParticipation=true;
            Assert(!Map(id).Contains(op) && !EnginePanelInspector.FormatCatalogConstraintBadges(project).Contains("start_shared"),
                "Participation was treated as its parent.");
            project.IsSharedParticipation=false;project.IsEmpireWideConstruction=null;
            Assert(!Map(id).Contains(op),"Type inferred from the name.");
            project.IsEmpireWideConstruction=true;project.IsAvailable=false;
            Assert(!Map(id).Contains(op) && Map(id).Contains("Currently Locked (`unknown`)"),
                "Missing flags crashed the panel or implied permission.");
            project.FailureFlags="UniqueConstructibleInConstruction";
            c.ConstructionQueue[0].DefinitionName=id;
            c.ConstructionQueue[0].FailureFlags="ConstructionInsideBattle";
            c.ConstructionQueue[0].Presentation=new(){Frozen=true};
            string blocked=Map(id);
            Assert(blocked.Contains("FailureFlags=ConstructionInsideBattle | Frozen=True") &&
                !blocked.Contains("will build normally"),"A locked catalogue entry hid queue failure flags.");
        });
        Run("Queue17. Explicit parent, participation, ordinary builds and research have disjoint native payloads", () =>
        {
            var v = ExplicitQueueView();
            GameActionCommandDto City(string op,string name,bool tile)
            {
                var args = new Dictionary<string,string> { ["op"]=op,["item"]=name,["cityId"]="791" };
                if(tile) { args["x"]="1";args["y"]="1"; }
                return QueueTool.MakeQueuePlan(v,"cmd",args,false).Orders.Single();
            }
            var a=City("add","Workshop",false);
            var t=City("top","Quarter",true);
            var w=City("start_shared","Temple",true);
            Assert(a.ActionType=="enqueue_construction" && a.Parameters.Count==3 && a.Parameters["atTop"]=="false" &&
                   t.ActionType=="enqueue_construction" && t.Parameters.Count==4 && t.Parameters["atTop"]=="true" &&
                   t.Parameters["tileIndex"]=="77" && w.ActionType=="start_empire_wide_construction" &&
                   w.Parameters.Count==3 && w.Parameters["tileIndex"]=="77" && !w.Parameters.ContainsKey("atTop"),
                   "Placement action/parameters changed.");
            v.WondersAndProjects.EmpireWideConstructions.Add(new()
            {
                DefinitionName="Temple",ParticipationDefinitionName="FundExact",IsAllocated=true,EmpireIndex=0,
                Status="InConstruction",TileIndex=77
            });
            var s=City("shared","FundExact",false);
            Assert(s.ActionType=="participate_shared_project" && s.Parameters.Count==2 &&
                   s.Parameters["constructibleName"]=="FundExact", "Participation was rewritten.");
            RejectQueueInput(v,false,new() { ["op"]="shared",["item"]="Temple",["cityId"]="791" },"SharedProjectUnavailable");
            RejectQueueInput(v,false,new() { ["op"]="remove", ["index"]="0" },"InvalidCityId");
            RejectQueueInput(v,false,new() { ["op"]="add",["item"]="Temple",["cityId"]="791" });
            RejectQueueInput(v,false,new() { ["op"]="add",["item"]="Workshop",["cityId"]="791",["x"]="1",["y"]="1" });
            RejectQueueInput(v,false,new() { ["op"]="top",["cityId"]="791",["items"]="[{\"item\":\"Workshop\"},{\"item\":\"Market\"}]" });
            RejectQueueInput(v,false,new() { ["op"]="add",["cityId"]="791",["item"]="Workshop",["atTop"]="true" });
            RejectQueueInput(v,false,new() { ["op"]="add",["cityId"]="791",["item"]="workshop" },"UnknownConstructible");
            v.Settlements[0].AvailableConstructions.Single(a=>a.DefinitionName=="Market").IsPositionable=null;
            RejectQueueInput(v,false,new() { ["op"]="add",["cityId"]="791",["item"]="Market" },"PlacementUnverified");
            RejectQueueInput(v,true,new() { ["op"]="top",["techs"]="[\"X\",\"Y\"]" });
            RejectQueueInput(v,true,new() { ["op"]="add",["tech"]="Technology_Era1_Carpentry",["clearQueue"]="true" });
            foreach (string op in new[]{"add","top"})
            {
                var cmd=QueueTool.MakeQueuePlan(v,"research",new() { ["op"]=op,["tech"]="Technology_Era1_Carpentry" },true).Orders.Single();
                Assert(cmd.ActionType=="enqueue_technology" && cmd.Parameters.Count==2 &&
                       cmd.Parameters["atTop"]==(op=="top"?"true":"false") && !cmd.Parameters.ContainsKey("clearQueue"),
                    "Unexpected technology parameters.");
            }
        });

        Run("Queue17. A single city can leave one verified project without affecting its other contributors", () =>
        {
            static EmpireCompleteHumanView Frame(bool joined)
            {
                var v=ExplicitQueueView(joined ? 5 : 6);
                var city=v.Settlements[0];
                city.Status="City";
                if (joined) city.ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=31,
                    DefinitionName="FundExact",TargetTileIndex=-1 });
                v.WondersAndProjects.EmpireWideConstructions.Add(new()
                {
                    DefinitionName="Temple",ParticipationDefinitionName="FundExact",IsAllocated=true,EmpireIndex=0,
                    Status="InConstruction",TileIndex=77,ParticipantsObserved=true,
                    ProjectReference=SharedProjectExit.Bind("view",0,4,77,"Temple","FundExact"),
                    ParticipatingSettlementGuids=joined ? new(){791,793} : new(){793}
                });
                return v;
            }
            var before=Frame(true);
            var request=new Dictionary<string,string> { ["op"]="leave_shared",["cityId"]="791",["item"]="FundExact" };
            var plan=QueueTool.MakeQueuePlan(before,"leave",request,false);
            var cmd=plan.Orders.Single();
            Assert(cmd.ActionType=="leave_shared_project" && cmd.Parameters.Count==4 &&
                cmd.Parameters["constructibleName"]=="FundExact" && cmd.Parameters["settlementGuid"]=="791" &&
                cmd.Parameters["expectedQueue"]==QueueIdentity.For(before,791) &&
                cmd.Parameters["expectedProject"]==SharedProjectExit.Bind("view",0,4,77,"Temple","FundExact"),"Incorrect toggle binding.");
            bool Match(EmpireCompleteHumanView after)=>QueueTool.MatchesQueueEdit(before,after,plan.Orders,false);
            Assert(Match(Frame(false)),"Missing single-city removal proof.");
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]
            {
                v=>v.Meta.SandboxFrame=5,
                v=>v.Settlements[0].ConstructionQueue[0].ConstructionId++,
                v=>v.WondersAndProjects.EmpireWideConstructions.Clear(),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=SharedProjectExit.Bind("view",0,5,77,"Temple","FundExact"),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=SharedProjectExit.Bind("reload",0,4,77,"Temple","FundExact"),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=SharedProjectExit.Bind("view",1,4,77,"Temple","FundExact"),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ProjectReference=null,
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ParticipantsObserved=null,
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids.Add(791),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids.Clear()
            })
            {
                var after=Frame(false); change(after);
                Assert(!Match(after),"A coincidental queue change confirmed withdrawal.");
            }
            foreach (Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]
            {
                v=>v.Settlements[0].ConstructionQueue.RemoveAt(1),
                v=>v.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=2,ConstructionId=501,DefinitionName="FundExact"}),
                v=>v.WondersAndProjects.EmpireWideConstructions[0].Status="Cancelled",
                v=>v.WondersAndProjects.EmpireWideConstructions[0].EmpireIndex=1,
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ParticipantsObserved=null,
                v=>v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids.Clear(),
                v=>v.WondersAndProjects.EmpireWideConstructions.Add(v.WondersAndProjects.EmpireWideConstructions[0])
            })
            {
                var invalid=Frame(true); change(invalid);
                RejectQueueInput(invalid,false,request,"SharedProjectUnavailable");
            }
            RejectQueueInput(before,false,new(request){["item"]="Temple"},"SharedProjectUnavailable");
            RejectQueueInput(before,false,new(request){["item"]=before.Settlements[0].ConstructionQueue[0].DefinitionName},"SharedProjectUnavailable");
            RejectQueueInput(before,false,new(request){["index"]="1"});
            RejectQueueInput(before,true,request);
            foreach (string native in new[]{"OrderRemoveConstructionsByName","OrderRemoveConstructionAt"})
            {
                int submits=0;
                var result=QueueTool.ExecuteSteps(before,plan,(_,_)=>Task.CompletedTask,order=>
                {
                    submits++;
                    return Task.FromResult(new GameActionResultDto { ActionId=order.ActionId,ActionType=order.ActionType,
                        OrderType=native,OrderResponse="Valid",Succeeded=true });
                },_=>Task.FromResult<EmpireCompleteHumanView?>(Frame(false)),default).GetAwaiter().GetResult();
                Assert(submits==1 && result.Succeeded==(native=="OrderRemoveConstructionsByName"),"Wrong toggle ticket or retry.");
            }
        });

        Run("Queue17. Participation requires the same own active project, seat, load and city membership", () =>
        {
            var before=ExplicitQueueView();
            var after=ExplicitQueueView(6);
            foreach(var view in new[] {before,after})
                view.WondersAndProjects.EmpireWideConstructions.Add(new()
                {
                    DefinitionName="Temple",ParticipationDefinitionName="FundExact",IsAllocated=true,EmpireIndex=0,
                    Status="InConstruction",TileIndex=77
                });
            var args = new Dictionary<string,string> { ["op"]="shared",["cityId"]="791",["item"]="FundExact" };
            var project = before.WondersAndProjects.EmpireWideConstructions.Single();
            project.EmpireIndex = 2;
            RejectQueueInput(before,false,args,"SharedProjectUnavailable");
            project.EmpireIndex = 0;
            var plan = QueueTool.MakeQueuePlan(before,"join",args,false);
            var changed = after.WondersAndProjects.EmpireWideConstructions.Single();
            after.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=31,DefinitionName="FundExact",TargetTileIndex=-1 });
            bool Match() => QueueTool.MatchesQueueEdit(before,after,plan.Orders,false);
            Assert(!Match(),"A row without membership was accepted.");
            changed.ParticipatingSettlementGuids.Add(791);
            Assert(Match(),"The exact added membership and participation were missed.");
            changed.DefinitionName="Other";
            Assert(!Match(),"Another project used the same participation name.");
            changed.DefinitionName="Temple";
            changed.TileIndex++;
            Assert(!Match(),"The shared site changed.");
            changed.TileIndex--;
            after.Meta.EmpireIndex=1;
            Assert(!Match(),"A foreign frame was accepted.");
            after.Meta.EmpireIndex=0;
            after.Meta.LoadId="next";
            Assert(!Match(),"A different game load confirmed an order.");
        });

        Run("Queue17. Hidden or ambiguous extractor matches give no location-specific flags", () =>
        {
            var v=ExplicitQueueView();
            var city=v.Settlements[0];
            city.DepositDevelopmentOptions.Add(new() { ExtractorDefinitionName="Mine", Column=1,Row=1,TileIndex=77,
                TerritoryIndex=3, PlacementFailureFlags="VisiblePlacement", FullFailureFlags="VisibleCatalog" });
            string Reason(int? x=1,int? y=1) => QueueTool.DiagnoseMissingCityConstructible(city,v,"Mine","add",0,x,y).Message;
            Assert(Reason().Contains("VisiblePlacement") && Reason().Contains("VisibleCatalog") &&
                   !Reason(1,2).Contains("VisiblePlacement") && !Reason(null,null).Contains("VisibleCatalog"),
                "Extractor flags leaked to another site or an unspecified location.");
            var site=v.Map.ExploredHexTiles.Single();
            site.VisibilityState="ExploredFogged";
            Assert(Reason().Contains("VisiblePlacement"),"Own explored extractor flags were removed with sight.");
            v.Map.ExploredTerritories.Single().OwnerEmpireIndex=1;
            Assert(!Reason().Contains("VisiblePlacement"),"A lost territory retained own extractor flags.");
            v.Map.ExploredTerritories.Single().OwnerEmpireIndex=0;
            site.VisibilityState="LiveVisible";
            city.DepositDevelopmentOptions.Add(city.DepositDevelopmentOptions[0]);
            Assert(!Reason().Contains("VisiblePlacement"),"An ambiguous extractor selection guessed a row.");
        });

        Run("Queue17. A stale or mistargeted site never sends an order, and a refusal cannot switch orders", () =>
        {
            foreach (bool project in new[] {false,true})
            foreach (bool valid in new[] {false,true})
            {
                var v=ExplicitQueueView();
                var site=new DistrictPlacementOptionDto { TileIndex=77,Column=1,Row=1,TerritoryIndex=3 };
                var city=v.Settlements[0];
                string name=project ? "Temple" : "Quarter";
                city.AvailableConstructions.Single(a=>a.DefinitionName==name).ValidPlacementTiles.Add(site);
                var script=new ScriptedObservations();
                using var http=new HttpClient(script) { BaseAddress=new Uri("http://test.invalid") };
                using var bridge=new BridgeApiClient(http);
                var ctx=new ToolSessionContext(v.Meta.Turn,0,new(),bridge,null!,null!);
                if (project)
                    script.Add(new WonderPlacementPreviewDto
                    {
                        Succeeded=true,EmpireIndex=0,DefinitionName=name,SettlementGuid=791,
                        LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,ResultFrame=v.Meta.SandboxFrame,
                        ValidTileCount=1,ValidTileIndices=[77],ValidTiles=[site],
                        PerSettlement=[new() { SettlementGuid=valid?791UL:999UL,ValidTileCount=1,ValidTileIndices=[77] }]
                    });
                else
                    script.Add(new DistrictPlacementPreviewResponseDto
                    {
                        Succeeded=true,ViewerEmpireIndex=0,DistrictDefinitionName=name,SettlementGuid=791,
                        Scope=PlacementIdentity.For(v.Meta,city),ResultFrame=v.Meta.SandboxFrame-(valid?0:1),ValidTiles=[site]
                    });
                string expected=project?"start_empire_wide_construction":"enqueue_construction";
                script.Add(new GameActionBatchResponse
                {
                    EmpireIndex=0,Turn=v.Meta.Turn,TotalCommands=1,FailedCount=1,
                    Results=[new() { ActionId="site_0",ActionType=expected,OrderResponse="Invalid",Message="engine",
                        EngineFailureFlags=["LockedByTechnology"] }]
                });
                var result=new QueueTool().ExecuteAsync(ctx,new() {Id="site",Name="city_queue"},
                    TurnToolCatalog.AllSpecs["city_queue"],new() { ["cityId"]="791",["op"]=project?"start_shared":"add",
                        ["item"]=name,["x"]="1",["y"]="1" },v,CancellationToken.None).GetAwaiter().GetResult();
                Assert(!result.Succeeded && script.Requests.Count==(valid?2:1) &&
                       script.Requests.Count(r=>r.EndsWith("/actions",StringComparison.Ordinal))==(valid?1:0) &&
                       result.AuditedActions.Count==(valid?1:0),
                    $"Unexpected submission count for {name} valid={valid}. {result.Feedback}");
                if (valid)
                    Assert(result.AuditedActions.Single().Cmd.ActionType==expected && result.ErrorCode=="Invalid" &&
                        result.Feedback.Contains("LockedByTechnology"),"A rejection was rerouted or its flags were lost.");
            }
        });

        Run("Queue17. Accepted first row and rejected second row preserve both tickets and stop the batch", () =>
        {
            var v=ExplicitQueueView();
            var next=ExplicitQueueView(6);
            next.Settlements[0].ConstructionQueue.Add(new() { QueueIndex=1,ConstructionId=31,DefinitionName="Workshop",TargetTileIndex=-1 });
            var plan=QueueTool.MakeQueuePlan(v,"batch",new() { ["op"]="add",["cityId"]="791",
                ["items"]="[{\"item\":\"Workshop\"},{\"item\":\"Market\"},{\"item\":\"Aqueduct\"}]" },false);
            int sends=0,reads=0;
            var result=QueueTool.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,
                cmd=>Task.FromResult(new GameActionResultDto
                {
                    ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=++sends==1,
                    OrderType="OrderEnqueueConstructible", OrderResponse=sends==1?"Valid":"Rejected", Message="engine "+sends
                }),
                _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(next);},CancellationToken.None).GetAwaiter().GetResult();
            var first=result.AuditedActions[0].Res;
            var second=result.AuditedActions[1].Res;
            Assert(!result.Succeeded && result.UpdatedView==next && sends==2 && reads==1 && result.AuditedActions.Count==2 &&
                   first.Succeeded && first.Message=="engine 1" && first.OrderResponse=="Valid" &&
                   first.OutcomeKind==OrderOutcomeKind.Applied && !string.IsNullOrEmpty(first.VerificationMessage) &&
                   !second.Succeeded && second.OrderResponse=="Rejected" && second.Message=="engine 2",
                   "The third order was sent, the verified frame was lost, or a ticket was rewritten.");
        });

        Run("Queue17. A delayed T92 research publication is read again without repeating the native command",()=>
        {
            foreach(var mode in new[]{"Delayed","Conflict","OtherLoad","SameFrame","TurnChanged"})
            {
                var initial=ExplicitQueueView();
                initial.Technology.Queue.Clear();
                foreach(var node in initial.Technology.AllTechnologies)node.IsInQueue=false;
                initial.Technology.Queue.Add(new(){QueueIndex=0,DefinitionName="Technology_Era3_05"});
                var pending=ExplicitQueueView(6);
                pending.Technology.Queue.Clear();
                pending.Technology.Queue.Add(new(){QueueIndex=0,DefinitionName="Technology_Era3_05"});
                var latest=ExplicitQueueView(7);
                latest.Technology.Queue.Clear();
                latest.Technology.Queue.Add(new(){QueueIndex=0,DefinitionName="Technology_Era3_05"});
                latest.Technology.Queue.Add(new(){QueueIndex=1,DefinitionName="Technology_Era1_Calendar"});
                if(mode=="Conflict")pending.Technology.Queue.Add(new(){QueueIndex=1,DefinitionName="Other"});
                if(mode=="OtherLoad")pending.Meta.LoadId="changed";
                if(mode=="TurnChanged")pending.Meta.Turn++;
                if(mode=="SameFrame")pending.Meta.SandboxFrame=initial.Meta.SandboxFrame;
                var plan=QueueTool.MakeQueuePlan(initial,"req",new(){["op"]="add",["tech"]="Technology_Era1_Calendar"},true);
                int sent=0,read=0;
                var outcome=QueueTool.ExecuteSteps(initial,plan,(_,_)=>Task.CompletedTask,cmd=>
                {
                    sent++;
                    return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                        Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderEnqueueTechnology"});
                },_=>Task.FromResult<EmpireCompleteHumanView?>(++read==1?pending:latest),CancellationToken.None).GetAwaiter().GetResult();
                bool ok=mode is "Delayed" or "SameFrame";
                Assert(outcome.Succeeded==ok && sent==1 && read==(ok?2:1) &&
                    (ok?outcome.UpdatedView==latest:outcome.ErrorCode=="PendingOrUnverified"),
                    $"Research observation {mode}, {sent} sends, {read} reads. {outcome.ErrorCode}");
            }
        });

        Run("Queue17. No confirmation or timeout stops research without clear, move or fallback", () =>
        {
            foreach(bool timeout in new[]{false,true})
            {
                var v=ExplicitQueueView();
                v.Technology.Queue.Clear();
                foreach(var tech in v.Technology.AllTechnologies) tech.IsInQueue=false;
                var plan=QueueTool.MakeQueuePlan(v,"batch",new() { ["op"]="add",
                    ["techs"]="[\"Technology_Era1_Calendar\",\"Technology_Era1_Domestication\"]" },true);
                var result=QueueTool.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,
                    cmd=>Task.FromResult(new GameActionResultDto
                    {
                        ActionId=cmd.ActionId, ActionType=cmd.ActionType,Succeeded=!timeout,IsTimeout=timeout,
                        OrderType="OrderEnqueueTechnology",Message="ticket",OrderResponse=timeout?"Timeout":"Valid"
                    }),_=>Task.FromResult<EmpireCompleteHumanView?>(v),CancellationToken.None).GetAwaiter().GetResult();
                var (sent,raw)=result.AuditedActions.Single();
                Assert(!result.Succeeded && result.ErrorCode=="PendingOrUnverified" && sent.ActionType=="enqueue_technology" &&
                    raw.Message=="ticket" && raw.IsTimeout==timeout && raw.Succeeded!=timeout &&
                    result.Feedback.Contains("Current queue unconfirmed") && !result.Feedback.Contains("Live Research Queue") &&
                    raw.OutcomeKind==OrderOutcomeKind.PendingOrUnverified && raw.OrderResponse==(timeout?"Timeout":"Valid"),
                    "A stale frame or timeout triggered replay or replaced the ticket.");
            }
        });
    }
}
