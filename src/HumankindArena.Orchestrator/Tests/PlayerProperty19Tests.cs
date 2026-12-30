using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPlayerProperty19Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion="0.6.19";v.Meta.GameId="property-game";v.Meta.LoadId="load-property";
            v.Meta.EmpireIndex=1;v.Meta.EmpireGuid=91;v.Meta.SandboxFrame=32;v.Meta.Turn=28;
            v.Meta.EmpireInfo=new(){StrategicResourceAccessCountExact=0,LuxuryResourceAccessCountExact=3.125m};
            v.Economy.MoneyNetExact=0;v.Economy.ResearchNetExact=10;
            v.Settlements=[new(){SettlementGuid=110,Status="City",StabilityTarget=0,Fortification=2,GrowthNet=0,
                FoodProduced=6,Workplaces=[new(){WorkplaceType="Food",GainPerPopulation=0},new(){WorkplaceType="Secret",GainPerPopulation=66}]}];
            return v;
        }
        run("Audit19 Economy access counters are read from this player's observed HUD without a property query",()=>{
            var v=View();
            ToolProcessOutcome Read(string selector,string? page=null,int seat=1)=>
                LiveEmpirePreviewPanel.ReadAsync(v,seat,28,"economy",selector,page,
                    (_,_,_)=>throw new Exception("Unexpected simulation lookup."),default).GetAwaiter().GetResult();
            var menu=Read("prop:list");
            Assert(menu.Succeeded && menu.Feedback.Contains("prop:MoneyNet") && menu.Feedback.Contains("prop:StrategicAccess"),
                "The observed selection list must not depend on the native entity scanner.");
            var strategic=Read("prop:StrategicAccess");
            Assert(strategic.Succeeded && strategic.Feedback.Contains("StrategicAccess=0") &&
                strategic.Feedback.Contains("EmpireInfo.StrategicResourceAccessCount") &&
                Read("prop:LuxuryAccess").Feedback.Contains("LuxuryAccess=3.125"),"Missing or rounded access gauge.");
            v.Meta.EmpireInfo.StrategicResourceAccessCountExact=null;
            Assert(!Read("prop:StrategicAccess").Succeeded && !Read("prop:StrategicAccess",seat:0).Succeeded &&
                Read("prop:LuxuryAccess","-1").ErrorCode=="InvalidPage","Missing or cross-seat gauge appeared valid.");
        });
        run("SR37 own research stock reads the player queue with an exact source and never forwards a breakdown",()=>{
            var v=View();var m=v.Meta;
            m.NumberOfMajorEmpires=4;m.IsAlive=true;m.WorldSeed=null;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch;m.SeatObservationSequence=93;m.ObservationSequence=25;
            v.Technology=new(){QueueObserved=true,QueueViewerEmpireIndex=1,QueueSource=ResearchVisibility.Department,
                ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock",Queue=[],
                CurrentResearchStock=97.676f,ResearchStockExact=97.676m,ResearchNet=210.588f,ResearchNetExact=210.588m};
            ToolProcessOutcome Read(string key,string? page=null,int seat=1,int turn=28,string tab="economy")=>
                LiveEmpirePreviewPanel.ReadAsync(v,seat,turn,tab,key,page,
                    (_,_,_)=>throw new Exception("Stock must not authorize a native property lookup."),default).GetAwaiter().GetResult();
            var stock=Read("prop:ResearchStock");
            Assert(stock.Succeeded && stock.Feedback.Contains("ResearchStock=97.676") && !stock.Feedback.Contains("210.588") &&
                stock.Feedback.Contains("prop:ResearchNet") && stock.Feedback.Contains("E1 T28 frame 32 observation 93") &&
                !stock.AuditedActions.Any() && Read("prop:list").Feedback.Contains("prop:ResearchStock"),"queue balance or source");
            Assert(Read("prop:ScienceStock",tab:"empire").Feedback==stock.Feedback &&
                !Read("prop:ResearchStock","-1").Succeeded && !Read("prop:ResearchStock",seat:0).Succeeded &&
                !Read("prop:ResearchStock",turn:29).Succeeded && !Read("prop:ResearchStock:Dummy").Succeeded,
                "wrong seat, nested property or unknown page");
            var t=v.Technology;t.QueueSource=ResearchVisibility.Ai;t.ResearchStockSource=t.QueueSource+".CurrentResourceStock";
            t.CurrentResearchStock=0;t.ResearchStockExact=0;
            Assert(Read("prop:ResearchStock").Feedback.Contains("ResearchStock=0 "),"lost an observed zero");
            void Denied(){
                var q=Read("prop:ResearchStock");
                Assert(!q.Succeeded && !q.Feedback.Contains("ResearchStock=0") && !Read("prop:list").Feedback.Contains("prop:ResearchStock"),
                    "invented balance outside authoritative scope");
            }
            t.QueueViewerEmpireIndex=2;Denied();t.QueueViewerEmpireIndex=1;
            t.QueueObserved=false;Denied();t.QueueObserved=true;
            t.ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock";Denied();
            t.ResearchStockSource=t.QueueSource+".CurrentResourceStock";
            t.ResearchStockExact=null;Denied();t.ResearchStockExact=0;
            t.CurrentResearchStock=float.NaN;Denied();t.CurrentResearchStock=1;Denied();
            t.CurrentResearchStock=null;Denied();t.CurrentResearchStock=-1;t.ResearchStockExact=-1;Denied();
            t.CurrentResearchStock=0;t.ResearchStockExact=0;
            v.UnavailableSections.Add("Technology");Denied();v.UnavailableSections.Clear();
            m.SeatObservationSequence=null;Denied();m.SeatObservationSequence=94;
            m.LoadId="";Denied();
        });
        run("Own fame bonus uses the observed empire gauge and retains the actual zero",()=>{
            var v=View();var m=v.Meta;
            m.NumberOfMajorEmpires=4;m.IsAlive=true;m.WorldSeed=null;m.FameLeaderboardEnabled=false;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch;m.SeatObservationSequence=4;m.ObservationSequence=11;
            m.KnownFameStandings=[new(){EmpireIndex=2,FameExact=71234}];
            ToolProcessOutcome Read(string key,string? page=null,int seat=1,int turn=28)=>
                LiveEmpirePreviewPanel.ReadAsync(v,seat,turn,"empire",key,page,
                    (_,_,_)=>throw new Exception("A banner label cannot authorize native lookups."),default).GetAwaiter().GetResult();
            m.FameGainBonus=0;
            var zero=Read("prop:FameGainBonus");
            Assert(zero.Succeeded && zero.Feedback.Contains("FameGainBonus=0 (0%)") && !zero.Feedback.Contains("71234") &&
                zero.Feedback.Contains("E1 T28 frame 32") && Read("prop:list").Feedback.Contains("prop:FameGainBonus"),
                "Missing own fame modifier or foreign standings included.");
            m.FameGainBonus=0.125f;
            Assert(Read("prop:FameBonus").Feedback.Contains("0.125 (+12.5%)") &&
                Read("prop:FameGainBonus","-1").ErrorCode=="InvalidPage" && !Read("prop:FameGainBonus",seat:2).Succeeded &&
                !Read("prop:FameGainBonus",turn:29).Succeeded && !Read("prop:FameGainBonus:Source").Succeeded,
                "Scope, child or percentage error on the fame bonus.");
            m.FameGainBonus=-0.025f;
            Assert(Read("prop:FameGainBonus").Feedback.Contains("-0.025 (-2.5%)"),"Modifier sign was lost.");
            foreach(float? absent in new float?[]{null,float.NaN,float.PositiveInfinity,float.NegativeInfinity,float.MaxValue,float.MinValue}){
                m.FameGainBonus=absent;
                Assert(!Read("prop:list").Feedback.Contains("prop:FameGainBonus") &&
                    Read("prop:FameGainBonus").ErrorCode=="EmpirePreviewUnavailable","Invalid modifier presented.");
            }
            m.FameGainBonus=0.25f;m.SeatObservationSequence=null;
            Assert(!Read("prop:FameGainBonus").Succeeded,"Unavailable observation presented.");
        });
        run("T356 Fame is one own HUD value even when ranking is hidden",()=>{
            var v=View();
            ToolProcessOutcome Read(string selector,int seat=1,int turn=28)=>
                LiveEmpirePreviewPanel.ReadAsync(v,seat,turn,"empire",selector,null,
                    (_,_,_)=>throw new Exception("No entity lookup for HUD labels."),default).GetAwaiter().GetResult();
            v.Meta.OwnFameExact=0;v.Meta.OwnFame=7;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=2,FameExact=71234}];
            Assert(Read("prop:list").Feedback.Contains("prop:Fame") && Read("prop:Fame").Succeeded &&
                Read("prop:Fame").Feedback.Contains("Fame=0") && !Read("prop:Fame").Feedback.Contains("71234"),
                "A zero was dropped or another player entered the result.");
            v.Meta.OwnFameExact=310.125m;
            Assert(Read("prop:OwnFame").Feedback.Contains("310.125") && !Read("prop:Fame",2).Succeeded &&
                !Read("prop:Fame",turn:29).Succeeded && !Read("prop:Fame:Rank").Succeeded,
                "An unbound property or stale turn was allowed.");
            v.Meta.OwnFameExact=null;v.Meta.OwnFame=null;
            Assert(!Read("prop:list").Feedback.Contains("prop:Fame") &&
                Read("prop:Fame").ErrorCode=="EmpirePreviewUnavailable","Invented a value from the leaderboard.");
        });
        run("Audit19 Only observed controls and their exact native child binding may request a breakdown",()=>{
            var v=View();
            v.Settlements[0].LiveMeasures=new(){ProductionNetAfterAffinityBonusesExact=0,ExactYields=new(){Industry=0}};
            var menu=PlayerPropertyCatalog.Read(v,110);
            Assert(menu.Contains("ProductionNetAfterAffinityBonuses","ProductionNet") &&
                !menu.Contains("ProductionNetAfterAffinityBonuses",null) &&
                !menu.Contains("ProductionNetAfterAffinityBonuses","ScienceNet"),"Unpaired output exposed.");
            Assert(menu.Contains("GrowthNet","FoodProduced") && menu.Contains("PublicOrderTarget",null) &&
                menu.Contains("FoodWorkplaceGainPerPopulation",null) &&
                !menu.Contains("SecretWorkplaceGainPerPopulation",null) && !menu.Contains("Fortification","FoodProduced") &&
                !menu.Contains("Fortification","Private") && !menu.Contains("ResearchNet",null),
                "Invalid city binding or missing observed zero.");
            var options=menu.Options();
            var reverse=options.ToList();reverse.Reverse();
            var probes=new List<string>();
            string? Title(string key){probes.Add(key);return "NotASelection";}
            Assert(menu.Resolve("HiddenStock",null,Title)==null && probes.All(options.Contains) &&
                !probes.Contains("HiddenStock"),"Unknown name caused an unobserved title lookup.");
            Assert(!menu.Safe(new(){EntityGuid=110,AvailablePropertyNames=reverse},false) &&
                !menu.Safe(new(){EntityGuid=110,AvailablePropertyNames=[..options,"HiddenStock"]},false),
                "A privately ranked list or new private row crossed the response boundary.");
            v.Settlements[0].StabilityTarget=35;
            Assert(options.SequenceEqual(PlayerPropertyCatalog.Read(v,110).Options()),"Zero or nonzero changed public ordering.");
            v.Settlements[0].StabilityTarget=null;
            Assert(!PlayerPropertyCatalog.Read(v,110).Contains("PublicOrderTarget",null),"Unobserved stability remained in scope.");
            v.Settlements.Add(v.Settlements[0]);
            Assert(!PlayerPropertyCatalog.Read(v,110).Owned && !PlayerPropertyCatalog.Read(v,881).Owned,
                "Duplicate or foreign entity allowed.");
        });
        run("Audit19 Property guard rejects unauthorized keys, foreign assets, alias substitution and diagnostic injections",()=>{
            var v=View();
            var request=new NativeEmpireQueryRequest{
                GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,Viewer=1,Turn=28,Kind=EmpirePreviewChecks.PropertyBreakdownKind,
                EntityGuid=110,PropertyName="GrowthNet",SubPropertyName="FoodProduced"};
            var payload=new PropertyBreakdownPreviewDto {PropertyName="GrowthNet",SubPropertyName="FoodProduced",EntityGuid=110,CurrentValueExact=0};
            var reply=new NativeEmpireQueryResponse{Selection=request,SandboxFrame=33,Succeeded=true,RequestStatus="Completed",PropertyBreakdown=payload};
            bool Safe()=>EmpirePreviewChecks.SafeResponse(v,v,request,reply);
            Assert(Safe(),"Valid public child binding rejected.");
            request.SubPropertyName=payload.SubPropertyName="HiddenStock";
            Assert(!EmpirePreviewChecks.CanQuery(v,request) && !Safe(),"Caller controlled a private sub-property.");
            request.SubPropertyName=payload.SubPropertyName=null;
            request.PropertyName=payload.PropertyName="HiddenStock";Assert(!Safe(),"Raw private property escaped.");
            request.PropertyName="Stability";payload.LocalizedPropertyName="Stability";Assert(!Safe(),"Localized display name authorized private key.");
            payload.PropertyName="PublicOrderTarget";Assert(Safe(),"Verified UI title and key rejected.");
            payload.IsEditableStockProperty=true;Assert(!Safe(),"An internal edit flag crossed the boundary.");
            payload.IsEditableStockProperty=null;request.EntityGuid=payload.EntityGuid=555;
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=1,ArmyGuid=555}];
            Assert(!EmpirePreviewChecks.CanQuery(v,request) && !Safe(),"Own army accepted as an economy property source.");
            request.EntityGuid=payload.EntityGuid=110;
            request.PropertyName=payload.PropertyName="Missing";
            reply.Succeeded=false;reply.RequestStatus=EmpirePreviewChecks.UnknownPropertyNameStatus;
            payload.LocalizedPropertyName=null;payload.CurrentValueExact=null;
            payload.AvailablePropertyNames=PlayerPropertyCatalog.Read(v,110).Options();
            Assert(Safe(),"Safe diagnostic list rejected.");
            payload.AvailablePropertyNames.Add("HiddenStock");Assert(!Safe(),"Unexpected diagnostic leaked.");
            payload.AvailablePropertyNames.Remove("HiddenStock");payload.TopMatchedDisplayTitle="InternalLabel";
            Assert(!Safe(),"Unsupported diagnostic metadata exposed.");
        });
        run("Audit19 Property diagnostics are scoped, paged and never reveal rejected payload text",()=>{
            var v=View();
            ToolProcessOutcome Read(string name,string? page=null,bool bad=false)=>
                LiveEmpirePreviewPanel.ReadAsync(v,1,28,"cities",name,page,(q,_,_)=>{
                    if(name.Contains(":",StringComparison.Ordinal) && q.SubPropertyName!=null)throw new Exception("Invalid child reached Bridge.");
                    var keys=PlayerPropertyCatalog.Read(v,110).Options();
                    if(bad)keys.Add("PrivateModifier");
                    return Task.FromResult<NativeEmpireQueryResponse?>(new(){Selection=q,SandboxFrame=32,
                        Succeeded=false,RequestStatus=EmpirePreviewChecks.UnknownPropertyNameStatus,
                        PropertyBreakdown=new(){EntityGuid=110,PropertyName=q.PropertyName,AvailablePropertyNames=keys}});
                },default).GetAwaiter().GetResult();
            var unknown=Read("110:prop:Missing");
            Assert(unknown.ErrorCode=="UnknownPropertyName" && unknown.Feedback.Contains("110:prop:GrowthNet:FoodProduced") &&
                !unknown.Feedback.Contains("PrivateModifier") && !unknown.Feedback.Contains("ranked") &&
                Read("110:prop:Missing","2").ErrorCode=="InvalidPage","Unknown-property paging or menu changed.");
            var injected=Read("110:prop:Missing",bad:true);
            Assert(!injected.Succeeded && !injected.Feedback.Contains("PrivateModifier"),"Diagnostic included unverified content.");
            Assert(Read("110:prop:GrowthNet:HiddenStock").ErrorCode=="UnknownPropertyName","Untrusted child dispatched.");
            Assert(Read("500:prop:GrowthNet").ErrorCode=="EmpirePreviewOutOfScope","Foreign city probe forwarded.");
        });
    }
}
