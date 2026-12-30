using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static string RunSettlingEstimate279(bool patched)
    {
        const string center="Instantiate_Extension_Camp_CampCenter";
        int count=0;
        void Check(bool ok,string key)
        {
            if(!ok)throw new InvalidOperationException("Settling estimate "+key);
            count++;
        }
        static EmpireCompleteHumanView Fixture()
        {
            var v=ExplicitQueueView(75);v.Meta.BridgeVersion="0.6.20";v.UnavailableSections.Clear();
            var c=v.Settlements.Single();
            c.Status="BeingSettled";c.TileIndex=77;c.Column=1;c.Row=1;
            c.AvailableConstructions=[];c.IsAbleToProduce=false;c.EvolveCityAction=null;
            c.ConstructionQueue=[new(){DefinitionName=center,QueueIndex=0,ConstructionId=17,
                ProductionCostExact=35m,ProductionCost=35f,InvestedProductionExact=31.7m,InvestedProduction=31.7f,
                TargetTileIndex=77,TargetColumn=1,TargetRow=1,FailureFlags="None",TurnsRemainingEstimate=1f}];
            c.ObservedConstructionQueueLength=1;
            return v;
        }
        static SettlementCompleteState Site(EmpireCompleteHumanView v)=>v.Settlements.Single();
        static QueuedConstructionDto First(EmpireCompleteHumanView v)=>Site(v).ConstructionQueue.First();
        static string Map(EmpireCompleteHumanView v)=>LiveMapDatabase.ExecuteMapCity(v,"791",null);
        // Same private formatting seam as SR12CityEconTests. No manuals or model call.
        static string Opening(EmpireCompleteHumanView v)
        {
            var method=typeof(TurnPromptAssembler).GetMethod("AppendOutpostStatusAndActions",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var sb=new StringBuilder();
            method.Invoke(null,new object[]{sb,v,Site(v),v.EraAndCulture});
            return sb.ToString();
        }

        var good=Fixture();
        string map=Map(good),opening=Opening(good);
        Check(map.Contains("31.7/35") && map.Contains("1\u0060 turn(s) remaining") &&
            opening.Contains("SettlingTurnsRemaining=\u00601\u0060"),"positive timer");
        Check(map.Contains("inherited automatically")==(!patched) && opening.Contains("flips to")==(!patched) &&
            map.Contains("until \u0060Camp\u0060 ready")==(!patched) && opening.Contains("estimate only")==patched,
            "readiness and inheritance");
        var old=Fixture();old.Meta.BridgeVersion="";First(old).ConstructionId=0;First(old).FailureFlags=null;
        Check(Map(old).Contains("\u006031.7/35\u0060 Ind (**\u00601\u0060 turn(s) remaining**") &&
            Opening(old).Contains("SettlingTurnsRemaining=\u00601\u0060"),"legacy estimate retained");
        foreach(var change in new Action<EmpireCompleteHumanView>[] {
            v=>First(v).DefinitionName="Workshop",v=>First(v).DefinitionName="DifferentCampCenter",
            v=>First(v).QueueIndex=1,v=>First(v).ConstructionId=0,v=>First(v).TargetTileIndex=78,
            v=>First(v).TargetRow=2,v=>First(v).FailureFlags="ConstructionInsideBattle",
            v=>First(v).FailureFlags=null,v=>First(v).Presentation=new(){Frozen=true},
            v=>First(v).CurrentUiRemainingTurns=9,v=>First(v).InvestedProductionExact=35m,
            v=>Site(v).ObservedConstructionQueueLength=2,v=>Site(v).ConstructionQueue.Add(
                new(){DefinitionName="Other",QueueIndex=1,ConstructionId=18,TargetTileIndex=-1}),
            v=>v.UnavailableSections.Add("Domain4.Settlements") })
        {
            var v=Fixture();change(v);
            string a=Map(v),b=Opening(v);
            Check(a.Contains("SettlingProgress")==(!patched) && b.Contains("SettlingTurnsRemaining")==(!patched) &&
                  a.Contains("QUEUED #") && b.Contains("BeingSettled"),"uncertain queue association");
        }
        var empty=Fixture();Site(empty).ConstructionQueue.Clear();Site(empty).ObservedConstructionQueueLength=0;
        Check(Map(empty).Contains("completes in")==(!patched) && !Opening(empty).Contains("SettlingTurnsRemaining"),
            "empty queue");
        var city=Fixture();Site(city).Status="City";
        Check(!Map(city).Contains("Settling Status Note") && !Opening(city).Contains("SettlingTurnsRemaining"),"city");
        return $"checks={count} map={map.Length} opening={opening.Length}";
    }
}
