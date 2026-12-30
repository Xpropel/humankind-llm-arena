using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResourcePrereqTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Capture()
        {
            var v=new EmpireCompleteHumanView{
                Meta=new(){GameId="g",LoadId="l",EmpireIndex=2,Turn=6,SandboxFrame=166,
                    NumberOfMajorEmpires=4,BridgeVersion=ArenaRelease.Current,
                    KnownFameStandings=[new(){EmpireIndex=2,IsSelf=true}]},
                Settlements=[new(){Status="City",SettlementGuid=3},new(){Status="City",SettlementGuid=4}]
            };
            v.Economy.Resources=[new(){Name="Luxury19",MapResourceName="Resource07",IsDiscovered=true,
                HasAppeared=true,HaveGodAccess=false,IsWondrous=false,WondrousDefinitionName="Mine_A"}];
            return v;
        }
        static NativeEmpireQueryRequest Query(string id="Mine_A")=>new(){GameId="g",LoadId="l",Turn=6,Viewer=2,
            Kind=EmpirePreviewChecks.ConstructiblePrereqsKind,SettlementGuid=3,DefinitionName=id};
        static NativeEmpireQueryResponse Response(NativeEmpireQueryRequest q)=>new(){Succeeded=true,
            Selection=q,RequestStatus="Completed",SandboxFrame=166,
            ConstructiblePrereqs=new(){SettlementGuid=3,DefinitionName=q.DefinitionName,
                Resources=[new(){Resource="Resource07",ResourceDefinitionName="Luxury19",
                    MinimalLevelAccessExact=3,OptimalLevelAccessExact=3}]}};
        static void Public(EmpireCompleteHumanView v)
        {
            v.Meta.KnownFameStandings.AddRange([new(){EmpireIndex=0},new(){EmpireIndex=1},new(){EmpireIndex=3}]);
            var r=v.Economy.Resources[0];
            r.WondrousTechnologyName="Tech";r.WondrousTechnologyKnown=true;r.WondrousTechnologyResearched=true;
            r.ProducedAccessCount=1;r.HasResourceSupremacy=false;r.WorldTotalDepositsCount=7;
            r.ResourceDepositSupremacyRatioExact=0.375m;r.SupremacyConstructionMinimum=3;
            r.SupremacyConstructionOptimal=3;r.NativeSupremacyRequiredCount=3;
        }
        Run("Resources11: a definition string cannot probe a hidden supremacy quantity",()=>
        {
            var v=Capture();int dispatches=0;
            bool Inspect(string id)=>LiveEmpirePreviewPanel.ReadAsync(v,2,6,"cities","3:prereqs:"+id,null,
                (q,_,_)=>{dispatches++;return Task.FromResult<NativeEmpireQueryResponse?>(Response(q));},
                CancellationToken.None).GetAwaiter().GetResult().Succeeded;
            Assert(!Inspect("Mine_A") && !Inspect("Unknown") && dispatches==0,"Unbound definition reached the bridge.");
            v.Technology.AllTechnologies=[new(){DefinitionName="Tech",NativeUnlocks=[
                new(){UnlockType="Constructible",UnlockElementName="Unit_A"},
                new(){UnlockType="Constructible",UnlockElementName="Mine_A"},
                new(){UnlockType="Resource",UnlockElementName="Supply_A"}]}];
            Assert(!Inspect("Mine_A") && !Inspect("Supply_A") && dispatches==0 &&
                Inspect("Unit_A") && dispatches==1,"A treasury-dependent slot used an ordinary unlock, or T6 tech access was lost.");
            var q=Query("Unit_A");
            Assert(!EmpirePreviewChecks.MayPreviewSupremacy(v,q,"Resource07"),
                "A different definition inherited the luxury key.");
            q.TerritoryIndex=1;
            Assert(!EmpirePreviewChecks.CanQuery(v,q),"Mixed selectors accepted.");
        });
        Run("Resources11: supremacy inspection requires the public native slot in both observations",()=>
        {
            var v=Capture();var after=Capture();
            Public(v);Public(after);
            var q=Query();var a=Response(q);var item=a.ConstructiblePrereqs.Resources[0];
            bool Check()=>EmpirePreviewChecks.SafeResponse(v,after,q,a);
            Assert(Check() && EmpirePreviewChecks.MayPreviewSupremacy(v,q,"Resource07") &&
                !EmpirePreviewChecks.MayPreviewSupremacy(v,q,"Resource08"),"Unverified map or ledger pair.");
            item.MinimalLevelAccessExact=4;
            Assert(!Check(),"Changed minimum allowed.");
            item.MinimalLevelAccessExact=3;item.OptimalLevelAccessExact=3.001m;
            Assert(!Check(),"Changed optimal allowed.");
            item.OptimalLevelAccessExact=3;item.Resource="Resource19";
            Assert(!Check(),"Map alias inferred by suffix.");
            item.Resource="Resource07";a.ConstructiblePrereqs.Resources.Add(item);
            Assert(!Check(),"Duplicate slot accepted.");
            a.ConstructiblePrereqs.Resources.RemoveAt(1);
            after.Economy.Resources[0].WondrousTechnologyResearched=false;
            Assert(!Check(),"Technology change ignored.");
            after.Economy.Resources[0].WondrousTechnologyResearched=true;
            after.Meta.KnownFameStandings.RemoveAt(1);
            Assert(!Check(),"Contact change ignored.");
            after=Capture();Public(after);
            after.Economy.Resources[0].WondrousOwnerEmpireIndex=1;
            Assert(!Check(),"New owner ignored.");
            after=Capture();Public(after);
            after.Economy.Resources[0].NativeSupremacyRequiredCount=null;
            Assert(!Check(),"Unforwarded requirement guessed.");
        });
        Run("Resources11: the selected city's own card can prove its positive displayed amount only",()=>
        {
            var v=Capture();var q=Query();var a=Response(q);
            var card=new AvailableConstructionDto{DefinitionName="Mine_A",RequiredResources=[
                new(){ResourceDefinitionName="Luxury19",ResourceName="Resource07",MinimalLevelAccess=3,OptimalLevelAccess=3}]};
            var need=card.RequiredResources[0];
            bool Check()=>EmpirePreviewChecks.SafeResponse(v,v,q,a);
            v.Settlements[1].AvailableConstructions.Add(card);
            Assert(!Check(),"Borrowed requirement from another settlement.");
            v.Settlements[0].AvailableConstructions.Add(card);
            Assert(Check() && v.Economy.Resources[0].WorldTotalDepositsCount==null,
                "A public card quantity was dropped or used to reconstruct world supply.");
            need.MinimalLevelAccess=0;
            Assert(!Check(),"Zero construction slot quoted as a public threshold.");
            need.MinimalLevelAccess=3;
            v.Settlements[0].AvailableConstructions.Add(card);
            Assert(!Check(),"Ambiguous card.");
            v.Settlements[0].AvailableConstructions.RemoveAt(1);
            v.Economy.Resources[0].IsDiscovered=false;
            Assert(!Check(),"Hidden resource.");
            v.Economy.Resources[0].IsDiscovered=true;
            v.Economy.Resources.Add(new(){MapResourceName="Resource07",Name="Other"});
            Assert(!Check(),"Ambiguous ledger alias.");
        });
    }
}
