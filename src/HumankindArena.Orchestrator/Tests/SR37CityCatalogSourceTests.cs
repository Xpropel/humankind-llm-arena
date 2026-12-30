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
