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
