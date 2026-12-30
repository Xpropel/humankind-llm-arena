using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityQueueContext19Tests(Action<string,Action> Run)
    {
        Run("R279 menu restrictions do not predict queue progress", () =>
            Assert(RunQueuePromise279(true).StartsWith("checks=83 ",StringComparison.Ordinal), "Queue status controls incomplete."));
        Run("R279 settling estimates require a bound first construction", () =>
            Assert(RunSettlingEstimate279(true).StartsWith("checks=19 ",StringComparison.Ordinal), "Settling controls incomplete."));
        const string product="LandUnit_Era2_Persia_Immortals";
        const string built="Infrastructure_PublicOrder_Family02_01";
        const string district="Extension_Base_Food";
        const string tool="city_queue";
        static EmpireCompleteHumanView View(int n=0)
        {
            var v=ExplicitQueueView(100+n);
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=27;v.Meta.EmpireIndex=2;
            var c=new SettlementCompleteState{SettlementGuid=1350,Status="City",Name="Sample",ObservedConstructionQueueLength=n,
                BuiltInfrastructuresObserved=true,BuiltInfrastructures=[new(){DefinitionName=built}],
                AvailableConstructions=[
                    new(){DefinitionName=product,Category="Unit",IsAvailable=true,IsPositionable=false},
                    new(){DefinitionName=district,Category="ExtensionDistrict",IsAvailable=true,IsPositionable=true}]};
            for (int i=0;i<n;i++)
                c.ConstructionQueue.Add(new(){QueueIndex=i,ConstructionId=9007199254740993UL+(ulong)i,
                    TargetTileIndex=-1,DefinitionName=product});
            v.Settlements=[c];
            return v;
        }
        static ToolProcessOutcome Prepare(EmpireCompleteHumanView v,Dictionary<string,string> args)=>
            new Editor().ExecuteAsync(new ToolSessionContext(27,2,new(),null!,null!,null!),
                new(){Id="review",Name=tool},TurnToolCatalog.AllSpecs[tool],args,v,default).GetAwaiter().GetResult();

        string[] ids={"Extension_Base_PublicOrder","Extension_Base_Industry","Extension_Base_Science"};
        string[] titles={"Commons Quarter","Makers Quarter","Research Quarter"};
        EmpireCompleteHumanView Quarters(int done=0)
        {
            var v=View(1+done);
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireGuid=92;v.Meta.SeatObservationSequence=7+done;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(5+done);
            var city=v.Settlements.Single();
            city.IsAbleToProduce=true;city.MainTerritoryIndex=3;city.TileIndex=0;city.Column=0;city.Row=0;
            city.ConstructionQueue[0].TargetColumn=city.ConstructionQueue[0].TargetRow=-1;
            city.AvailableConstructions=ids.Select((id,i)=>new AvailableConstructionDto{DefinitionName=id,
                LocalizedName=titles[i],Category="ExtensionDistrict",IsAvailable=true,IsPositionable=true}).ToList();
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=2,SettlementGuid=1350}];
            v.Map.ExploredHexTiles.Clear();
            for(int i=0;i<6;i++)
            {
                int tile=v.Meta.WorldWidth+i+1;
                v.Map.ExploredHexTiles.Add(new(){TileIndex=tile,Column=i+1,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"});
                if(i>=done)continue;
                var row=city.ConstructionQueue[i+1];
                row.DefinitionName=ids[i%3];row.TargetTileIndex=tile;row.TargetColumn=i+1;row.TargetRow=1;
            }
            return v;
        }
        Dictionary<string,string> Batch(int firstBad=6)=>TurnToolCatalog.ParseArgumentsToStringMap(tool,
            JsonSerializer.Serialize(new{op="add",cityId="1350",items=Enumerable.Range(0,6).Select(i=>
                new{item=(i<firstBad?ids:titles)[i%3],x=i+1,y=1})}));

        Run("Queue282. Both item selectors distinguish names before and after menu personalization",()=>{
            var original=TurnToolCatalog.AllSpecs[tool].OpenAiDefinition;
            var def=JsonSerializer.SerializeToNode(original)!.AsObject();
            void Check()
            {
                var fn=def["function"]!;
                var p=fn["parameters"]!;
                var fields=p["properties"]!;
                var member=fields["items"]!["items"]!;
                var nested=member["properties"]!["item"]!;
                string tip=fn["description"]!.GetValue<string>();
                Assert(fields["item"]!["type"]!.GetValue<string>()=="string" &&
                    fields["item"]!["description"]!.GetValue<string>()=="add/top use exact DefinitionName." &&
                    fields["items"]!["type"]!.GetValue<string>()=="array" &&
                    member["required"]!.AsArray().Single()!.GetValue<string>()=="item" &&
                    nested["type"]!.GetValue<string>()=="string" && nested["description"]!.GetValue<string>()=="Exact DefinitionName. Omit title." &&
                    p["required"]!.AsArray().Select(n=>n!.GetValue<string>()).SequenceEqual(new[]{"cityId","op"}) &&
                    tip.Contains("shared/leave_shared use ParticipationDefinitionName.") && tip.Contains("0-based") &&
                    tip.Contains("move edits one row") && tip.Contains("per city/response") && tip.Contains("next response"),
                    "Display names, participation keys or queue edit boundaries became ambiguous.");
            }
            Check();
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{def},Quarters());
            Check();
            Assert(def["function"]!["parameters"]!["properties"]!["op"]!["description"]!.GetValue<string>()
                .StartsWith("Live queue ops:",StringComparison.Ordinal),"Personalization was skipped.");
            Assert(JsonSerializer.SerializeToUtf8Bytes(original).Length<1400 && JsonSerializer.Serialize(
                TurnToolCatalog.AllSpecs.Values.Select(s=>s.OpenAiDefinition).ToList()).Length<=52_000,"Queue schema budget.");
        });

        foreach(int bad in new[]{0,1,5})
            Run($"Queue282. Display title at {bad+1}/6 invalidates even the legal prefix",()=>{
                var v=Quarters();var args=Batch(bad);var before=args["items"];
                var r=Prepare(v,args);
                Assert(!r.Succeeded && r.ErrorCode=="UnknownConstructible" && r.TargetKey=="1350" &&
                    r.AuditedActions.Count==0 && ReferenceEquals(r.UpdatedView,v) && args["items"]==before &&
                    v.Settlements.Single().ConstructionQueue.Single().DefinitionName==product &&
                    r.Feedback.Contains($"cityId=1350 add request {bad+1}/6 ({bad+1},1). No orders sent from this batch (0/6).") &&
                    r.Feedback.Contains("Earlier requests are unchanged.") && r.Feedback.Contains("targetId=\"1350:catalog\"") &&
                    r.Feedback.Contains($"`{titles[bad%3]}` (at items[{bad}])") && r.Feedback.Split("ERROR [UnknownConstructible]").Length==2 &&
                    titles.Count(t=>r.Feedback.Contains(t))==1 && !r.Feedback.Contains(ids[bad%3]),
                    "A title was resolved, submitted or blamed on a different item.");
            });

        Run("Queue282. Another city's exact catalog or queue row never resolves a local miss",()=>{
            var v=Quarters();var other=View(1).Settlements.Single();other.SettlementGuid=2200;
            other.Name="Neighbor";other.IsAbleToProduce=true;other.ConstructionQueue[0].ConstructionId=4321;
            other.ConstructionQueue[0].DefinitionName="Workshop";v.Settlements.Add(other);
            foreach(string input in new[]{district,"Workshop",titles[0],ids[0].ToLowerInvariant(),"`"+ids[0]+"`"})
            {
                var r=Prepare(v,new(){{"op","top"},{"cityId","1350"},{"item",input},{"x","1"},{"y","1"}});
                Assert(r.ErrorCode=="UnknownConstructible" && !r.Succeeded && r.AuditedActions.Count==0 &&
                    r.Feedback.Contains("cityId=1350 top request 1/1 (1,1). No order sent for this request.") &&
                    r.Feedback.Contains("1350:catalog") && !r.Feedback.Contains("2200") && !r.Feedback.Contains("batch") &&
                    !r.Feedback.Contains("Neighbor") && !r.Feedback.Contains("ALREADY queued"),
                    "Wrong catalog, queue or dispatch scope.");
            }
            var cmd=Editor.MakeQueuePlan(v,"single",new(){{"op","top"},{"cityId","1350"},{"item",ids[0]},
                {"x","1"},{"y","1"}},false).Orders.Single();
            Assert(cmd.Parameters["constructibleName"]==ids[0] && cmd.Parameters["atTop"]=="true" &&
                cmd.Parameters["settlementGuid"]=="1350","A corrected single item inherited an earlier failure.");
        });

        Run("Queue282. Only a corrected request enqueues all six exact definitions once and in order",()=>{
            var v=Quarters();
            Assert(Prepare(v,Batch(0)).AuditedActions.Count==0,"The refused request was posted.");
            var plan=Editor.MakeQueuePlan(v,"corrected",Batch(),false);
            int sent=0;
            Task<GameActionResultDto> Submit(GameActionCommandDto cmd)
            {
                var p=cmd.Parameters;
                Assert(cmd.ActionId==$"corrected_{sent}" && cmd.ActionType=="enqueue_construction" &&
                    p["constructibleName"]==ids[sent%3] && p["settlementGuid"]=="1350" && p["atTop"]=="false" &&
                    p["tileIndex"]==(v.Meta.WorldWidth+1+sent).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "Reordered, substituted or redirected a corrected row.");
                sent++;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    OrderType="OrderEnqueueConstructible",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1});
            }
            var result=Editor.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,Submit,
                _=>Task.FromResult<EmpireCompleteHumanView?>(Quarters(sent)),default).GetAwaiter().GetResult();
            Assert(sent==6 && result.Succeeded && result.AuditedActions.Count==6 &&
                result.AuditedActions.All(a=>a.Res.OutcomeKind==OrderOutcomeKind.Applied),"Corrections leaked across requests.");
        });

        Run("Queue37. Preserve the city and the blocked selection without guessing a lock reason",()=>
        {
            var v=View();var c=v.Settlements[0];
            var missing=Prepare(v,new(){{"cityId","1350"},{"op","add"},{"item",built}});
            Assert(missing.ErrorCode=="AlreadyBuiltInCity" && missing.Feedback.Contains("cityId=1350") &&
                missing.Feedback.Contains(built) && missing.AuditedActions.Count==0,"Unidentified built item.");
            c.AvailableConstructions.Add(new(){DefinitionName=built,Category="Infrastructure",IsAvailable=false,
                IsPositionable=false,FailureFlags="DescriptorNotUseful"});
            ToolProcessOutcome Check()=>Prepare(v,new(){{"cityId","1350"},{"op","add"},{"items",
                JsonSerializer.Serialize(new[]{new {item=product},new {item=built}})}});
            var locked=Check();
            Assert(locked.ErrorCode=="ConstructibleLocked" && locked.Feedback.Contains("cityId=1350 add request 2/2") &&
                locked.Feedback.Contains("Listed as built here.") && locked.Feedback.Contains("DescriptorNotUseful") &&
                locked.AuditedActions.Count==0,"A locked row lost its flags, membership, or exact position.");
            c.BuiltInfrastructuresObserved=null;
            Assert(!Check().Feedback.Contains("Listed as built here."),"An incomplete built list supplied a new claim.");
        });

        Run("SR37 city validation rejects the whole add batch even when earlier entries were individually legal",()=>{
            for(int index=0;index<4;index++){
                var v=View(1);var city=v.Settlements[0];
                var rows=Enumerable.Range(0,4).Select(i=>new{item=i==index?"MissingProject":product}).ToArray();
                var result=Prepare(v,new(){{"cityId","1350"},{"op","add"},{"items",JsonSerializer.Serialize(rows)}});
                Assert(result.ErrorCode=="UnknownConstructible" && !result.Succeeded && result.AuditedActions.Count==0 &&
                    ReferenceEquals(v,result.UpdatedView) && city.ConstructionQueue.Count==1 &&
                    result.Feedback.Contains($"cityId=1350 add request {index+1}/4. No orders sent from this batch (0/4).") &&
                    result.Feedback.Contains("Earlier requests are unchanged.") &&
                    result.Feedback.Contains("targetId=\"1350:catalog\"") &&
                    result.Feedback.Split("ERROR [UnknownConstructible]").Length==2,"error did not describe batch "+index);
            }
            var one=Prepare(View(),new(){{"cityId","1350"},{"op","add"},{"item","MissingProject"}});
            Assert(one.Feedback.Contains("No order sent for this request.") && !one.Feedback.Contains("0/4") &&
                one.AuditedActions.Count==0,"single dispatch scope");
        });

        Run("SR37 definition cards distinguish this seat's city menu and the operation for shared sites",()=>{
            const string name="Extension_HolySite_Polytheism";
            for(int i=0;i<34;i++){
                var v=View();var city=v.Settlements[0];
                var m=v.Meta;m.BridgeVersion="0.6.20";m.IsAlive=true;m.WorldSeed=null;m.SeatObservationSequence=13;
                city.IsAbleToProduce=true;
                var entry=new AvailableConstructionDto{DefinitionName=name,IsAvailable=true,IsEmpireWideConstruction=true,
                    IsPositionable=true,Category="HolySite",IsSharedParticipation=false,FailureFlags="None",
                    FullFailureFlags="None",ProviderEmpireIndex=-1};
                city.AvailableConstructions.Add(entry);
                var request=new DefinitionInspectionRequestDto{DefinitionName=name,DefinitionType=DefinitionInspectionCodes.DefinitionTypeConstructible};
                var reply=new DefinitionInspectionDto{DefinitionName=name,DefinitionType=request.DefinitionType,Succeeded=true,
                    Source=DefinitionInspectionCodes.SourceEngine,ViewerEmpireIndex=2,Turn=27,SandboxFrame=100,GameId=m.GameId,LoadId=m.LoadId};
                void Add(ulong id)=>v.Settlements.Add(new(){Status="City",IsAbleToProduce=true,SettlementGuid=id,AvailableConstructions=[entry]});
                switch(i){
                    case 1:Add(1111);break;
                    case 2:reply.ContextCityId=request.ContextCityId="1350";Add(1111);break;
                    case 3:entry.Category="SettlementImprovement";entry.IsPositionable=false;entry.IsEmpireWideConstruction=false;break;
                    case 4:m.LoadId="wrong";break;
                    case 5:reply.ViewerEmpireIndex=3;break;
                    case 6:reply.GameId="other";break;
                    case 7:reply.Turn++;break;
                    case 8:reply.SandboxFrame--;break;
                    case 9:reply.Succeeded=false;break;
                    case 10:reply.DefinitionName="Other";break;
                    case 11:request.DefinitionType="status";break;
                    case 12:v.UnavailableSections.Add("Settlements");break;
                    case 13:m.WorldSeed=7;break;
                    case 14:m.IsAlive=false;break;
                    case 15:m.SeatObservationSequence=null;break;
                    case 16:city.AvailableConstructions.Add(entry);break;
                    case 17:Add(1350);break;
                    case 18:city.IsAbleToProduce=false;break;
                    case 19:city.Status="Camp";break;
                    case 20:entry.IsAvailable=false;break;
                    case 21:entry.IsPositionable=false;break;
                    case 22:entry.IsEmpireWideConstruction=false;break;
                    case 23:entry.IsSharedParticipation=true;break;
                    case 24:entry.FailureFlags="Blocked";break;
                    case 25:entry.FullFailureFlags=null!;break;
                    case 26:entry.ProviderEmpireIndex=3;break;
                    case 27:request.ContextCityId=reply.ContextCityId="7777";break;
                    case 28:reply.ResolvedFromParticipationName="Alias";break;
                    case 29:entry.DefinitionName=request.DefinitionName=reply.DefinitionName="x\n";break;
                    case 30:reply.Source="fallback";break;
                    case 31:reply.ContextCityId="1350";break;
                    case 32:entry.Category="EmpireWideConstructionParticipation";break;
                    case 33:for(int j=10;j<=21;j++)Add((ulong)j);break;
                }
                string cue=ConstructionLookupHint.MenuOperation(request,reply,v);
                if(i<4)Assert(cue.Contains(i==1?"cityId=[1111, 1350]":"cityId=[1350]") &&
                    cue.Contains(i==3?"op=add or top without coordinates":"op=start_shared") &&
                    cue.Contains("F100"),"operation "+i);
                else Assert(cue=="","unsupported menu selection "+i);
            }
        });

        Run("Queue37. Own site conflicts identify the submitted hex and an existing queue position",()=>
        {
            var v=View();var c=v.Settlements[0];
            var args=new Dictionary<string,string>{{"cityId","1350"},{"op","add"},{"item",district},{"x","1"},{"y","1"}};
            int tile=v.Meta.WorldWidth+1;
            c.Districts.Add(new(){DefinitionName=district,TileIndex=tile});
            var same=Prepare(v,args);
            Assert(same.ErrorCode=="SameDistrictAlreadyBuilt" && same.Feedback.Contains("cityId=1350") &&
                same.Feedback.Contains("(1,1)") && same.Feedback.Contains(district) && same.AuditedActions.Count==0,
                "Site coordinates lost.");
            c.Districts.Clear();c.ObservedConstructionQueueLength=1;
            c.ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=9007199254740993UL,TargetTileIndex=tile,
                DefinitionName="Extension_Base_Industry"});
            var other=Prepare(v,args);
            Assert(other.ErrorCode=="DuplicateQueuedHex" && other.Feedback.Contains("(1,1)") &&
                other.Feedback.Contains("[0] Extension_Base_Industry") && !other.Feedback.Contains("9007199254740993") &&
                other.AuditedActions.Count==0,"An occupied site leaked a private key or lost its existing row.");
        });

        Run("Queue37. The abbreviated rejection identifies the third of four rows and keeps the first two confirmed",()=>
        {
            // Controlled T27-style sequence. A long synthetic message exercises the actual carry-over limit.
            var v=View();
            var plan=Editor.MakeQueuePlan(v,"batch",new(){{"cityId","1350"},{"op","add"},{"items",
                JsonSerializer.Serialize(Enumerable.Repeat(new {item=product},4))}},false);
            int n=0;
            Task<GameActionResultDto> Submit(GameActionCommandDto cmd)
            {
                bool ok=++n<=2;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    OrderType="OrderEnqueueConstructible",Succeeded=ok,OrderResponse=ok?"Valid":"Invalid",
                    PostOrderResponse=ok?"Valid":"Invalid",Message=ok?"":new string('x',320),
                    EngineFailureFlags=ok?[]:["NotEnoughPopulation"]});
            }
            var result=Editor.ExecuteSteps(v,plan,(_,_)=>Task.CompletedTask,Submit,
                _=>Task.FromResult<EmpireCompleteHumanView?>(View(n)),default).GetAwaiter().GetResult();
            var ctx=new ToolSessionContext(27,2,new(),null!,null!,null!);
            ctx.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,result.Succeeded,result.ErrorCode,result.Feedback);
            string next=ctx.CollectTopUnrecoverableRejections().Single();
            Assert(n==3 && result.AuditedActions.Count(x=>x.Res.OutcomeKind==OrderOutcomeKind.Applied)==2 &&
                result.ErrorCode=="Invalid" && next.Contains("cityId=1350 add request 3/4 (2 confirmed)") &&
                next.Contains(product) && next.Contains("NotEnoughPopulation") && !next.Contains("900719925474099"),
                "Partial execution was hidden, repeated, or attributed to the wrong request.");
        });
    }
}
