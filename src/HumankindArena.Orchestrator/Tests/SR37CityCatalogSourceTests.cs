using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunCatalogSourceTests(Action<string,Action> run)
    {
        const string target="catalog_effects:757:LandUnit_Fixture";
        EmpireCompleteHumanView Source()
        {
            var v=FieldView(1);
            v.Meta.IsAlive=true;
            v.Meta.Turn=19;
            v.Meta.SandboxFrame=77;
            v.Settlements=[new(){SettlementGuid=757,Name="Fixture",Status="City",IsAbleToProduce=true,
                AvailableConstructions=[new(){Category="Unit",DefinitionName="LandUnit_Fixture",
                    IsAvailable=false,EffectLines=["+1 Food","+2 Industry","+1 food","flavor"]}]},
                new(){SettlementGuid=753,Name="Other",Status="City",IsAbleToProduce=true,
                    AvailableConstructions=[new(){Category="Unit",DefinitionName="LandUnit_Fixture",
                        IsAvailable=true,EffectLines=["+900 Money"]}]}];
            return v;
        }
        var read=(EmpireCompleteHumanView v,string key)=>CityCatalogClauses.Read(v,1,19,"cities",key,null);
        const string reversed="757:effects:Repeatable_Sample";
        const string generic="ERROR [InvalidCatalogSelection] Start with catalog_effects:<cityId>:<definitionName> for the listed clauses "+
            "or effects:<cityId>:<definitionName> for a live card. Copy the exact name and numeric ID from the same city catalog.";
        EmpireCompleteHumanView Repeatable()
        {
            var v=Source();var m=v.Meta;
            m.BridgeVersion="0.6.20";m.EmpireGuid=41;m.SeatObservationSequence=24;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2);
            foreach(var city in v.Settlements)city.AvailableConstructions=[new(){DefinitionName="Repeatable_Sample",
                Category="Repeatable",IsAvailable=true,ProviderEmpireIndex=-1,IsSharedParticipation=false,
                IsEmpireWideConstruction=false,IsPositionable=false,LocalizedName="Repeatable_Title"}];
            return v;
        }
        string Failure(EmpireCompleteHumanView v,string key=reversed,string tab="cities",bool page=false,bool stale=false)
        {
            var ctx=new ToolSessionContext(19,1,new(),null!,null!,null!);
            if(stale)ctx.MarkRefreshFailed();
            string raw=page?System.Text.Json.JsonSerializer.Serialize(new{tab,targetId=key,page=1}):
                System.Text.Json.JsonSerializer.Serialize(new{tab,targetId=key});
            var args=TurnToolCatalog.ParseArgumentsToStringMap("view_panel",raw);
            var r=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="test",Name="view_panel",ArgumentsJson=raw},
                TurnToolCatalog.AllSpecs["view_panel"],args,v,default).GetAwaiter().GetResult();
            Assert(!r.Succeeded && r.ErrorCode=="InvalidCatalogSelection" && r.TargetKey==tab &&
                r.AuditedActions.Count==0 && ReferenceEquals(v,r.UpdatedView) && args["targetId"]==key &&
                r.Feedback.Length<=generic.Length,"Misplaced selector was consumed or expanded.");
            return r.Feedback;
        }
        run("City effects correction preserves refusal and points at the selected live-card parser",()=>{
            var v=Repeatable();
            const string selector="effects:757:Repeatable_Sample";
            Assert(Failure(v)=="ERROR [InvalidCatalogSelection] Try view_panel(tab=\"cities\",targetId=\""+selector+"\") "+
                "for a live card (unverified). Use catalog_effects:<cityId>:<definitionName> only for listed clauses.",
                "Missing correction or inferred result.");
            int hits=0;
            var r=LiveEffectPanel.ReadAsync(v,1,"cities",selector,null,(seat,q,_)=>{
                Assert(seat==1 && q.ContextCityId=="757" && q.DefinitionType=="constructible" &&
                    q.DefinitionName=="Repeatable_Sample","Wrong city or item on explicit read.");
                hits++;return Task.FromResult<DefinitionInspectionDto?>(null);
            },default).GetAwaiter().GetResult();
            Assert(hits==1 && !r.Succeeded && r.ErrorCode=="DefinitionInspectUnavailable","Assumed a live result.");
        });
        run("City effects correction never reuses other observations, settlements or uncertain rows",()=>{
            var old=Repeatable();Assert(Failure(old)!=generic,"Fixture did not bind.");
            old.Meta.SeatObservationSequence++;old.Settlements[0].AvailableConstructions.Clear();
            Assert(Failure(old)==generic && Failure(Repeatable(),stale:true)==generic,"Reused stale or foreign item.");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex++,v=>v.Meta.Turn++,v=>v.Meta.LoadId="",v=>v.Meta.BridgeVersion="0.6.19",
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.CapturedAtUtc=default,v=>v.Meta.EmpireGuid=0,
                v=>v.UnavailableSections.Add("Settlements"),v=>v.Settlements[0].Status="Camp",
                v=>v.Settlements[0].IsAbleToProduce=false,v=>v.Settlements[1].SettlementGuid=757,
                v=>v.Settlements.Add(null!),v=>v.Settlements[0].AvailableConstructions.Add(null!),
                v=>v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName="REPEATABLE_SAMPLE"}),
                v=>v.Economy.CityCounts=new(){ViewerEmpireIndex=1,Turn=19,SandboxFrame=76}
            }){var v=Repeatable();change(v);Assert(Failure(v)==generic,"Unbound city exposed a concrete selector.");}
            foreach(Action<AvailableConstructionDto> change in new Action<AvailableConstructionDto>[]{
                r=>r.Category="Unit",r=>r.IsAvailable=false,r=>r.ProviderEmpireIndex=0,r=>r.IsPositionable=true,
                r=>r.IsEmpireWideConstruction=true,r=>r.IsSharedParticipation=null,r=>r.DefinitionName="Repeatable_SAMPLE"
            }){var v=Repeatable();change(v.Settlements[0].AvailableConstructions[0]);Assert(Failure(v)==generic,"Guessed item.");}
        });
        run("City effects correction preserves generic syntax for every other selection shape",()=>{
            var v=Repeatable();
            Assert(Failure(v,page:true)==generic && Failure(v,tab:"settlements")==generic,"Crossed selector scope.");
            foreach(var key in new[]{"0"+reversed,reversed+" ","757:effects:Repeatable_Title","757:effects:Repeatable_None",
                "757:catalog_effects:Repeatable_Sample","757:Effects:Repeatable_Sample",reversed+":1","222:effects:Repeatable_Sample"})
                Assert(Failure(v,key)==generic,"Echoed a different or malformed selection.");
            string longName="Repeatable_"+new string('A',96);
            v.Settlements[0].AvailableConstructions[0].DefinitionName=longName;
            Assert(Failure(v,"757:effects:"+longName)==generic && generic.Length==224,"Correction exceeded old budget.");
        });
        run("SR37 catalog expansion binds the city and exact definition while keeping availability separate",()=>{
            var v=Source();
            var x=read(v,target);
            Assert(x.Succeeded && x.Feedback.Contains("T19 E1 F77 | cityId=757") &&
                x.Feedback.Contains("Visible clauses=2 ") && x.Feedback.Contains("Listed available=False") &&
                x.Feedback.Contains("[1/2]") && x.Feedback.Contains("[2/2]") && !x.Feedback.Contains("900") &&
                !x.Feedback.Contains("flavor"),"Catalog clauses.");
            foreach(string key in new[]{target.ToLowerInvariant(),target+":x",target.Replace("757","0757"),
                target.Replace("757","0"),target.Replace("757","33"),target.Replace("Fixture","Invalid")}){
                var rejected=read(v,key);
                Assert(!rejected.Succeeded && !rejected.Feedback.Contains("Food"),"Malformed selection reached a catalog.");
            }
            var city=v.Settlements[0];
            city.AvailableConstructions.Add(new(){DefinitionName="LANDUNIT_FIXTURE",EffectLines=["+900 Money"]});
            Assert(!read(v,target).Succeeded,"Duplicate selection by case.");
            city.AvailableConstructions.RemoveAt(1);
            v.Settlements[1].SettlementGuid=757;
            Assert(!read(v,target).Succeeded,"Duplicate settlement identity.");
        });
        run("SR37 catalog source rejects incomplete and crossed observations",()=>{
            foreach(Action<EmpireCompleteHumanView> vary in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.IsAlive=false,v=>v.Meta.WorldSeed=1,v=>v.Meta.GameId="",v=>v.Meta.LoadId="",
                v=>v.Meta.Turn=20,v=>v.Meta.EmpireIndex=0,v=>v.Meta.SandboxFrame=-1,
                v=>v.UnavailableSections=null!,v=>v.UnavailableSections.Add("Settlements"),
                v=>v.Settlements[0].IsAbleToProduce=false,v=>v.Settlements[0].Status="Camp"
            }){
                var v=Source();vary(v);
                Assert(!read(v,target).Succeeded,"Foreign or incomplete input.");
            }
            var valid=Source();valid.Meta.Turn=0;
            Assert(!CityCatalogClauses.Read(valid,1,0,"cities",target,null).Succeeded,"Pre-game catalog.");
        });
        run("SR37 reversed effect selectors are never ordinary city suffixes",()=>{
            foreach(string tab in new[]{"cities","economy","cultures","settlements"})
                foreach(string key in new[]{"757:catalog_effects:Unit","757:effects:Unit","757:catalog:effects:Unit",
                    "757:catalog_effects=Unit"})
                    Assert(CityCatalogClauses.Misplaced(tab,key),"Unexpected panel fallback.");
            foreach(string key in new[]{target,"effects:757:LandUnit_Fixture","757:catalog:compact",
                "757:buyout:effects","757:prereqs:catalog_effects"})
                Assert(!CityCatalogClauses.Misplaced("cities",key),"Valid selection blocked.");
        });
    }
}
