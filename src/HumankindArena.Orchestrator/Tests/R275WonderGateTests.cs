using System.Reflection;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Inspect=HumankindArena.Orchestrator.Tools.InspectionAndMetaToolHandler;
using static HumankindArena.Orchestrator.R275WonderCardTests;

namespace HumankindArena.Orchestrator;

internal static class R275WonderGateTests
{
    private static EmpireCompleteHumanView Claimed()
    {
        var v=Fixture();
        var card=v.WondersAndProjects.ArtificialWonders.Single();
        card.IsClaimedByViewer=true;card.Status="Claimed";
        card.ClaimerEmpireIndex=card.ClaimedByEmpireIndex=card.CurrentEmpireIndex=1;
        card.CanPlaceNow=card.PlacementCheckKnown=true;card.ClaimFailureFlags="None";
        v.Settlements[0].AvailableConstructions.Add(new(){
            DefinitionName=Item,Category="ArtificialWonder",ProviderEmpireIndex=-1,IsArtificialWonder=true,
            IsPositionable=true,IsSharedParticipation=false,IsEmpireWideConstruction=true,IsAvailable=false,
            FailureFlags="NoValidTileInRegion",FullFailureFlags="NoValidTileInRegion"});
        return v;
    }

    private static Inspect.PlacementRead ReadProject(EmpireCompleteHumanView v,int? xy,
        Func<int,WonderPlacementPreviewRequestDto,CancellationToken,Task<WonderPlacementPreviewDto?>>? read=null)
    {
        return Inspect.ReadNationalPlacement(v,1,26,"201",Item,xy,xy,
            read??((_,_,_)=>throw new InvalidOperationException("Unexpected native request.")),default)
            .GetAwaiter().GetResult()??throw new InvalidOperationException("Missing menu read.");
    }

    // Exercise the actual final formatter without a bridge, real handlers or requests.
    private static string Render(Inspect.PlacementRead read,int? xy,string? queued=null)
    {
        var type=typeof(Inspect);
        var ctor=type.GetNestedType("CityMapQuery",BindingFlags.NonPublic)!
            .GetConstructors(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .Single(c=>c.GetParameters().Length==9);
        object query=ctor.Invoke(new object?[]{"201",Item,false,false,1,xy,xy,queued,""});
        var method=type.GetMethod("RenderCityMap",BindingFlags.Static|BindingFlags.NonPublic)!;
        var output=(ToolProcessOutcome)method.Invoke(null,new object[]{
            new ToolSessionContext(26,1,new(),null!,null!,null!),read.View,
            new List<(GameActionCommandDto,GameActionResultDto)>(),read,query})!;
        Check(output.Succeeded && output.AuditedActions.Count==0 && ReferenceEquals(output.UpdatedView,read.View),
            "rendering changed read contract");
        return output.Feedback;
    }

    internal static void Run()
    {
        foreach(int? xy in new int?[]{null,1})
        {
            var v=Claimed();
            Check(!PlayerViewBoundary.EmpirePlacementSelection(v,201,Item),"blocked selection unexpectedly authorized");
            var read=ReadProject(v,xy);
            string body=Render(read,xy);
            Check(body.StartsWith("[Wonder menu T26 E1 F77 O15 cityId=201] Empire CanPlaceNow=true. City IsAvailable=false (NoValidTileInRegion).") &&
                body.Contains("No site preview requested.") && body.Contains("Site count unknown.") &&
                body.Contains("201:catalog") && body.Contains("Coordinates untested.")==xy.HasValue &&
                !body.Contains("site not in valid placement list") && !body.Contains("TotalValidHexes") &&
                body.EndsWith("No current placement list was verified for this city."),"menu vs site result");
            string old=Render(read with {UnsentWonder=null},xy);
            Check(xy.HasValue==old.Contains("live bridge required or site not in valid placement list") &&
                body[(body.IndexOf('\n')+1)..]==(xy.HasValue?old[(old.IndexOf('\n')+1)..]:old),
                "old tooltip or original signed page content");
            Check(v.Settlements[0].ConstructionQueue.Count==0 && !PlayerViewBoundary.EmpirePlacementSelection(v,201,Item),
                "read changed selection");
            if(xy.HasValue)Check(Render(read,xy,"Queue proof").StartsWith("Queue proof\n"),"queued evidence lost");
        }

        var original=Claimed();var ticket=ReadProject(original,1);
        string? Note(Inspect.PlacementRead proof,EmpireCompleteHumanView sample,int seat=1,int turn=26,string id="201",
            string item=Item,int? x=1)=>Inspect.WonderMenuGate.Notice(proof,sample,seat,turn,id,item,x,1,null);
        Check(Note(ticket,original)!=null && Note(ticket,Claimed())==null && Note(ticket,original,seat:2)==null &&
            Note(ticket,original,turn:27)==null && Note(ticket,original,id:"202")==null &&
            Note(ticket,original,item:"different")==null && Note(ticket,original,x:2)==null &&
            Note(ticket with {Failure="ProjectEvaluationTimeout"},original)==null &&
            Note(ticket with {FirstIssue="ProjectDispatchUnavailable"},original)==null &&
            Note(new(original,null),original)==null,"unbound notice");
        void Deny(Action<EmpireCompleteHumanView> change)
        {
            var v=Claimed();var read=ReadProject(v,1);change(v);
            Check(Note(read,v)==null,"stale gate reused");
        }
        Deny(v=>v.Meta.LoadId="other");
        Deny(v=>v.Meta.GameId="other");
        Deny(v=>v.Meta.SeatObservationSequence++);
        Deny(v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1));
        Deny(v=>v.Meta.SandboxFrame++);
        Deny(v=>v.UnavailableSections.Add("Domain4.Settlements"));
        Deny(v=>v.WondersAndProjects.ArtificialWonders[0].ClaimerEmpireIndex=0);
        Deny(v=>v.WondersAndProjects.ArtificialWonders[0].CanPlaceNow=null);
        Deny(v=>v.WondersAndProjects.ArtificialWonders[0].IsInConstruction=true);
        Deny(v=>v.WondersAndProjects.ArtificialWonders.Add(v.WondersAndProjects.ArtificialWonders[0]));
        Deny(v=>v.Settlements[0].AvailableConstructions.Add(v.Settlements[0].AvailableConstructions[0]));
        Deny(v=>v.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=2);
        Deny(v=>v.Settlements[0].AvailableConstructions[0].IsAvailable=true);
        Deny(v=>v.Settlements[0].AvailableConstructions[0].FullFailureFlags="Other");
        Deny(v=>v.Settlements[0].ConstructionQueue.Add(new(){DefinitionName=Item}));

        var masked=Claimed();masked.Settlements[0].AvailableConstructions[0].FullFailureFlags="HiddenTest";
        var neutral=Render(ReadProject(masked,1),1).Split('\n')[0];
        Check(neutral.Contains("City IsAvailable=false.") && !neutral.Contains("HiddenTest") &&
            !neutral.Contains("NoValidTileInRegion"),"conflicting raw flags leaked");
        var missing=Claimed();missing.Settlements[0].AvailableConstructions.Clear();
        var absent=Inspect.TryHydrateLivePlacementPreviewAsync(missing,1,26,"201",Item,1,1,
            (_,_,_)=>throw new InvalidOperationException("district fallback"),
            _=>throw new InvalidOperationException("refresh"),default).GetAwaiter().GetResult();
        string missingLine=Render(absent,1).Split('\n')[0];
        Check(missingLine.Contains("No matching entry") && !missingLine.Contains("IsAvailable=") &&
            missingLine.Contains("Coordinates untested."),"missing row inferred unavailable");

        var available=Claimed();var row=available.Settlements[0].AvailableConstructions.Single();
        row.IsAvailable=true;row.FailureFlags=row.FullFailureFlags="None";
        int calls=0;
        var empty=ReadProject(available,null,(_,_,_)=>{
            calls++;
            return Task.FromResult<WonderPlacementPreviewDto?>(new(){Succeeded=true,EmpireIndex=1,
                DefinitionName=Item,SettlementGuid=201,LoadId="example-load",Turn=26,RequestStatus="Completed",
                ResultFrame=77,ValidTileCount=0,PerSettlement=[new(){SettlementGuid=201,ValidTileCount=0}]});
        });
        Check(calls==1 && empty.Placement!=null && empty.UnsentWonder==null &&
            Render(empty,null).Contains("The current evaluation returned zero sites"),"real zero became unknown");
        var timedOut=ReadProject(available,null,(_,_,_)=>{
            calls++;
            return Task.FromResult<WonderPlacementPreviewDto?>(new(){EmpireIndex=1,DefinitionName=Item,
                SettlementGuid=201,LoadId="example-load",Turn=26,RequestStatus="Timeout"});
        });
        Check(calls==2 && timedOut.UnsentWonder==null && timedOut.Failure=="ProjectEvaluationTimeout",
            "dispatched timeout became a skipped probe");
    }
}
