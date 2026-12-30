using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunResourceSelectorTests(Action<string,Action> Run)
    {
        RunFuelScopeTests(Run);
        static EmpireCompleteHumanView Ledger()
        {
            var v=FieldView(1);
            v.Meta.BridgeVersion="0.6.19";
            v.Economy.Resources=[new(){Name="Test",MapResourceName="Type01",IsDiscovered=true,HaveGodAccess=false,
                HasAppeared=true,IsStrategic=true,TotalAccessCount=0,TotalAccessCountExact=0}];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=1,ExternalTrade=new(){Offers=[new(){ResourceName="Test",
                ResourceType="Type01",PurchasedCount=782}]}},new(){OtherEmpireIndex=701,ExternalTrade=new(){Offers=[
                new(){ResourceName="Test",ResourceType="Type01",PurchasedCount=582}]}}];
            return v;
        }
        Run("T41 resource ledger resolves exact visible map keys on economy and trade without inventing a suffix",()=>{
            var v=Ledger();var r=v.Economy.Resources[0];
            r.IsStrategic=false;
            foreach (var key in new[]{"15","18","25"})
            {
                r.Name="Luxury"+key;r.MapResourceName="Resource"+key;
                string primary=EnginePanelInspector.InspectPanel(v,"economy","resource:"+r.Name);
                Assert(primary.Contains("MapId=`"+r.MapResourceName+"`") &&
                    EnginePanelInspector.InspectPanel(v,"economy","resource:"+r.MapResourceName)==primary &&
                    EnginePanelInspector.InspectPanel(v,"trade",r.MapResourceName)==primary &&
                    EnginePanelInspector.InspectPanel(v,"trade","resource:"+r.Name)==primary,"Unresolvable map key.");
            }
            r.Name="UnrelatedName";
            Assert(EnginePanelInspector.TryInspectResource(v,"resource:Resource25",out var text) &&
                text.Contains("UnrelatedName") && !EnginePanelInspector.TryInspectResource(v,"resource:Luxury25",out _),
                "Fabricated a name from the numeric suffix.");
            Assert(EnginePanelInspector.TradeResourceSelector("internal")==null && EnginePanelInspector.TradeResourceSelector("2")==null &&
                EnginePanelInspector.TradeResourceSelector("")==null,"A network or partner selector was repurposed.");
        });
        Run("Map key collisions, discovery and privilege checks are local to the selected ledger",()=>{
            var v=Ledger();var r=v.Economy.Resources[0];
            string Show()=>EnginePanelInspector.InspectPanel(v,"trade","Type01");
            string hidden=EnginePanelInspector.InspectPanel(v,"trade","NoSuchKey");
            Assert(Show()!=hidden,"Visible map key hidden.");
            r.IsDiscovered=false;Assert(Show()==hidden,"Undiscovered key.");
            r.IsDiscovered=true;r.HaveGodAccess=null;Assert(Show()==hidden,"Unknown access.");
            r.HaveGodAccess=true;Assert(Show()==hidden,"God access.");
            r.HaveGodAccess=false;var visible=Show();
            var second=new EmpireResourceStateDto{Name="Type01",MapResourceName="Other",IsDiscovered=false,HasAppeared=true,HaveGodAccess=false};
            v.Economy.Resources.Add(second);
            Assert(Show()==visible,"Duplicate detection disclosed an undiscovered type.");
            second.IsDiscovered=true;Assert(Show()==hidden,"Cross-namespace collision.");
            second.Name="Other";second.MapResourceName="Type01";Assert(Show()==hidden,"Ambiguous map key.");
            second.Name=r.Name;second.MapResourceName="Other";Assert(Show()==hidden,"Ambiguous resource.");
        });
        Run("Resources11: a visible strategic amount, its unlock state and a pending research entry coexist",()=>
        {
            var v=Ledger();var r=v.Economy.Resources[0];
            r.IsResourceUnlocked=false;r.IsExtractionUnlocked=false;r.NeedToBeUnlocked=true;
            r.TotalAccessCount=2;r.TotalAccessCountExact=2;r.UnlockInfo="TechnologyDefinition|TechIron|";
            var science=v.Technology;
            science.QueueViewerEmpireIndex=v.Meta.EmpireIndex;science.QueueObserved=true;
            science.QueueSource=ResearchVisibility.Department;science.Queue=[new(){DefinitionName="TechIron"}];
            var node=new TechnologyNodeDto{DefinitionName="TechIron",State="Available",IsInQueue=true,
                NativeUnlocks=[new(){UnlockType="Resource",UnlockElementName="Test"}]};
            science.AllTechnologies=[node];
            string Detail()=>EnginePanelInspector.InspectPanel(v,"economy","resource:Test");
            string detail=Detail();
            Assert(detail.Contains("TotalAccess="+(char)96+"2") && detail.Contains("ExtractionUnlocked=False") &&
                detail.Contains("technology=TechIron | state=Available | queued=True"),"Available imports replaced the unlock state.");
            science.QueueViewerEmpireIndex=77;
            Assert(Detail().Contains("queued=unknown"),"Another seat's queue was exposed.");
            node.NativeUnlocks[0].UnlockElementName="Similar";
            Assert(!Detail().Contains("state=Available"),"The unlock name was guessed.");
            node.NativeUnlocks[0].UnlockElementName="Test";science.AllTechnologies.Add(node);
            Assert(!Detail().Contains("state=Available"),"Ambiguous technology.");
            science.AllTechnologies.RemoveAt(1);v.UnavailableSections.Add("Domain5.Technology");
            Assert(!Detail().Contains("state=Available"),"Stale unavailable technology.");
        });
        Run("Resources11: single resource inspection uses the native private slot, withholds world figures on a partial contact set",()=>
        {
            var v=Ledger();var r=v.Economy.Resources[0];r.IsStrategic=false;
            v.Meta.EmpireIndex=1;v.Meta.NumberOfMajorEmpires=2;v.Meta.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true}];
            r.WondrousDefinitionName="Workshop";r.WondrousTechnologyKnown=true;r.WondrousTechnologyName="Tech_A";
            r.IsWondrous=false;r.WondrousTechnologyResearched=true;r.HasResourceSupremacy=false;
            r.ProducedAccessCount=1;r.WorldTotalDepositsCount=7;r.ResourceDepositSupremacyRatioExact=0.375m;
            r.SupremacyConstructionMinimum=r.SupremacyConstructionOptimal=3;r.NativeSupremacyRequiredCount=3;
            string Read()=>EnginePanelInspector.InspectPanel(v,"economy","resource:Test");
            Assert(Read().Contains("Supremacy produced=1") && !Read().Contains("WorldAccessUnits=") &&
                !Read().Contains("NativeSupremacyRequiredCount="),"A partial contact set revealed the denominator.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            Assert(Read().Contains("WorldAccessUnits=7") && Read().Contains("NativeSupremacyRequiredCount=3"),
                "A bound threshold was dropped.");
            r.NativeSupremacyRequiredCount=null;
            Assert(!Read().Contains("NativeSupremacyRequiredCount="),"A threshold was inferred.");
            r.WondrousOwnerEmpireIndex=77;
            Assert(!Read().Contains("Owner=E77") && !Read().Contains("WorldAccessUnits="),"Ownership or denominator leaked.");
        });

        Run("Resource inspection binds the exact visible ID and distinguishes zero, missing and hidden suppliers",()=>
        {
            var v=Ledger();
            Assert(EnginePanelInspector.TryInspectResource(v,"resource:Test",out var ok) &&
                ok.Contains("TotalAccess=`0`") && !ok.Contains("782") && !ok.Contains("582") &&
                EnginePanelInspector.InspectPanel(v,"treasury","resource:Test")==ok,"Incorrect count, hidden supplier or inconsistent panel.");
            v.Economy.Resources[0].TotalAccessCountExact=null;
            v.Economy.Resources[0].TotalAccessCount=null;
            v.UnavailableSections.Add("Domain10.Diplomacy");
            Assert(EnginePanelInspector.TryInspectResource(v,"resource:Test",out var text) &&
                text.Contains("TotalAccess=`unknown`") && text.Contains("Supplier readings unavailable."),"Missing became zero.");
            v.UnavailableSections.Add("Domain3.Economy");
            Assert(!EnginePanelInspector.TryInspectResource(v,"resource:Test",out var miss) &&
                miss.Contains("Unavailable this frame") && miss.Contains("ResourceUnavailable") && !miss.Contains("Test"),
                "Prefixed diagnostic incorrectly marked a successful resource read.");
        });
        Run("Resource inspection cannot distinguish unknown, hidden, God, old undiscovered or duplicate identifiers",()=>
        {
            var v=Ledger();
            var row=v.Economy.Resources[0];
            string Miss(string? query)
            {
                Assert(!EnginePanelInspector.TryInspectResource(v,query,out var text),"An unavailable ID resolved.");
                return text;
            }
            var miss=Miss("resource:Missing");
            foreach (string? q in new string?[]{null,"resource:","resource:test","prop:Test","resource:Test:extra"})
                Assert(Miss(q)==miss,"Unexpected failure oracle.");
            row.HaveGodAccess=true;
            Assert(Miss("resource:Test")==miss,"God read.");
            row.HaveGodAccess=null;
            Assert(Miss("resource:Test")==miss,"Unknown mode disclosed.");
            row.HaveGodAccess=false;
            v.Meta.BridgeVersion="0.6.15";
            row.IsDiscovered=false;
            Assert(Miss("resource:Test")==miss,"Legacy hidden read.");
            row.IsDiscovered=true;
            v.Economy.Resources.Add(row);
            Assert(Miss("resource:Test")==miss,"Duplicate resolved.");
        });
    }
}
