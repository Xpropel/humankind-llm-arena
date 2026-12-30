using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void Audit18ProjectForwarding(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var view=new EmpireCompleteHumanView();
            view.Meta.EmpireIndex=2;
            view.Meta.Turn=356;
            view.Meta.SandboxFrame=51;
            view.Meta.LoadId="branch";
            view.Meta.GameId="test";
            view.Meta.BridgeVersion=ArenaRelease.Current;
            view.Settlements.Add(new() { SettlementGuid=939, Status="City" });
            return view;
        }

        Run("LateSupply11: shared project quote preserves raw stalled, frozen and zero timer states",()=>
        {
            var v=View();
            var work=new EmpireWideConstructionDto{DefinitionName="Project",EmpireIndex=2,IsAllocated=true,
                Status="InConstruction",VisibleSiteOnly=false,RawProductionTimer=int.MaxValue,IsFrozen=false};
            v.WondersAndProjects.EmpireWideConstructions.Add(work);
            string Read()=>PlayerProjectCostPanel.Read(v,"Project",null)??"";
            Assert(Read().Contains("ProductionTimer=no finite ETA") && !Read().Contains("2147483647") &&
                work.RawProductionTimer==int.MaxValue,"Unlimited timer became a duration.");
            work.RawProductionTimer=-2;
            Assert(Read().Contains("ProductionTimer=unknown"),"A negative code diagnosed a freeze.");
            work.RawProductionTimer=5;work.IsFrozen=true;
            Assert(Read().Contains("ProductionTimer=frozen") && !Read().Contains("ProductionTimer=5"),
                "A stale count overrode the frozen state.");
            work.RawProductionTimer=0;work.IsFrozen=false;
            Assert(Read().Contains("ProductionTimer=0"),"Measured zero dropped.");
            work.EmpireIndex=1;
            Assert(Read()=="","Foreign information leaked.");
        });

        Run("Audit18.20 Shared wonder quote, investment and city membership match native T356 observations",()=>
        {
            var v=View();
            const string name="Extension_ArtificialWonder_Era5_EiffelTower", contribution="ParticipationFromNative";
            var w=new ArtificialWonderDto {DefinitionName=name, CurrentEmpireIndex=2, ClaimerEmpireIndex=2,
                ParticipationDefinitionName=contribution, IsInConstruction=true, IsClaimedByViewer=true, ProductionCostSource="L1Ewc",
                IsEngineProductionCostExact=true, EngineProductionCostExact=11200, PlacementSettlementGuid=939};
            var p=new EmpireWideConstructionDto {DefinitionName=name, ParticipationDefinitionName=contribution,
                EmpireIndex=2, VisibleSiteOnly=false, Status="InConstruction", IsAllocated=true, IsArtificialWonder=true,
                CostExact=11200, InvestedExact=7336.25m, ProductionGainPerTurnExact=494.42m, ParticipantsObserved=true,
                RawProductionTimer=8, IsFrozen=false};
            v.WondersAndProjects.ArtificialWonders.Add(w);
            v.WondersAndProjects.EmpireWideConstructions.Add(p);
            v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName=contribution, IsAvailable=true});
            ToolProcessOutcome Read(string key, int seat=2, string? page=null) =>
                LiveEmpirePreviewPanel.ReadAsync(v,seat,356,"wonders","project_cost:"+key,page,
                    (_,_,_)=>throw new InvalidOperationException("Shared works must not dispatch a national-project request."),
                    default).GetAwaiter().GetResult();
            var a=Read(name+":939");
            Assert(a.Succeeded && a.AuditedActions.Count==0 && a.Feedback.Contains("OwnProjectCost=11200") &&
                a.Feedback.Contains("Invested=7336.25") && a.Feedback.Contains("ProductionPerTurn=494.42") &&
                a.Feedback.Contains("ProductionTimer=8") && a.Feedback.Contains("Participating=false") &&
                a.Feedback.Contains("IsAvailable=true") && !a.Feedback.Contains("LeftProductionCost"),a.Feedback);
            Assert(Read(contribution+":939").Feedback==a.Feedback,"Did not resolve the observed participation definition.");
            Assert(!Read(name+":818").Succeeded && !Read(name,1).Succeeded && !Read(name,2,"-1").Succeeded &&
                !Read("Extension_ArtificialWonderParticipation_Era5_EiffelTower").Succeeded,"Accepted a guessed name or another seat.");
            p.InvestedExact=0;
            p.ProductionGainPerTurnExact=null;
            p.ParticipatingSettlementGuids.Add(939);
            p.ProductionGainRatio=0.044m;
            string updated=Read(name+":939").Feedback;
            Assert(updated.Contains("Participating=true") && updated.Contains("ProductionPerTurn=unknown") &&
                updated.Contains("Invested=0 "),"Derived a rate from the ratio or lost real zero.");
            p.CostExact=900;
            Assert(!Read(name).Succeeded,"Merged contradictory readings.");
            p.CostExact=11200;
            v.WondersAndProjects.EmpireWideConstructions.Add(p);
            Assert(!Read(name).Succeeded,"Ambiguous shared build.");
            v.WondersAndProjects.EmpireWideConstructions.Clear();
            w.IsClaimedByViewer=false;
            w.ClaimerEmpireIndex=w.CurrentEmpireIndex=1;
            ProjectViewerRules.RestrictWonder(v.Meta,w,20,_=>false);
            Assert(!Read(name).Feedback.Contains("11200") && w.EngineProductionCostExact==null,
                "Foreign owner investment reached the viewer.");
            w.IsEngineProductionCostExact=true;
            w.ProductionCostSource="EngineDefCost";
            w.EngineProductionCostExact=8400;
            p.EmpireIndex=1;
            v.WondersAndProjects.EmpireWideConstructions.Add(p);
            var own=Read(name);
            Assert(own.Succeeded && own.Feedback.Contains("ViewerDefinitionCost=8400") && !own.Feedback.Contains("Invested=") &&
                !own.Feedback.Contains("ProductionPerTurn=") && !own.Feedback.Contains("11200"),"Viewer price crossed with another owner's data.");
            w.EngineProductionCostExact=0;
            Assert(Read(name).Feedback.Contains("ViewerDefinitionCost=0 Industry"),"Free viewer quote dropped.");
            w.EngineProductionCostExact=null;w.ProductionCost=800;
            Assert(Read(name).Feedback.Contains("ViewerDefinitionCost=unknown"),"Manufactured an exact quotation.");
        });
        Run("Live wonder quotes separate missing source, native zero, unavailable cost and lost ownership",()=>
        {
            var v=View();
            var row=new ArtificialWonderDto();
            Assert(row.FameSource==null && row.ProductionCostSource==null &&
                row.IsEngineProductionCostExact==null && row.FirstOwnerFameBaseAmount==null,
                "An unobserved quote acquired a source or a numeric value.");
            row.IsClaimedByViewer=true;
            row.ClaimerEmpireIndex=row.CurrentEmpireIndex=2;
            row.EngineProductionCostExact=0;
            row.ProductionCostSource="L1Ewc";
            row.IsEngineProductionCostExact=true;
            row.FirstOwnerFameBaseAmount=60;
            row.ViewerFameAtCurrentBonusExact=72.125m;
            ProjectViewerRules.RestrictWonder(v.Meta,row,-1,_=>false);
            Assert(row.ViewerFameAtCurrentBonusExact==72.125m && row.IsEngineProductionCostExact==true &&
                row.EngineProductionCostExact==0,"Lost genuine zero or current player estimate.");
            row.CurrentEmpireIndex=1;
            ProjectViewerRules.RestrictWonder(v.Meta,row,-1,_=>false);
            Assert(row.IsEngineProductionCostExact==null && row.ProductionCostSource==null &&
                row.EngineProductionCostExact==null && row.ViewerFameAtCurrentBonusExact==null &&
                row.FirstOwnerFameBaseAmount==60, "A private price or live personal estimate followed a foreign owner.");
            var open=new ArtificialWonderDto{ClaimCheckKnown=true,CanClaimNow=true,ViewerFameAtCurrentBonusExact=95};
            ProjectViewerRules.RestrictWonder(v.Meta,open,-1,_=>false);
            Assert(open.ViewerFameAtCurrentBonusExact==95,"Unclaimed eligible viewer estimate lost.");
            open.IsBuilt=true;
            ProjectViewerRules.RestrictWonder(v.Meta,open,-1,_=>false);
            Assert(open.ViewerFameAtCurrentBonusExact==null,"Estimated fame after settlement.");
        });
        Run("Audit18.20 National reduction needs the exact own-city card and the same signed selection",()=>
        {
            var v=View();
            var card=new AvailableConstructionDto {DefinitionName="VisibleStage",Category="NationalProject"};
            var q=new NativeEmpireQueryRequest { Viewer=2, Turn=356, GameId="test", LoadId="branch",
                DefinitionName=card.DefinitionName, Kind=EmpirePreviewChecks.NationalProjectCostKind, SettlementGuid=939 };
            bool Allowed()=>EmpirePreviewChecks.CanQuery(v,q);
            Assert(!Allowed(),"Unseen definition reached the game.");
            v.Settlements[0].AvailableConstructions.Add(card);
            Assert(Allowed(),"Current card missing.");
            q.SettlementGuid=null;
            Assert(!Allowed(),"Default GUID went to the request.");
            q.SettlementGuid=939;
            q.AxisName="extra";
            Assert(!Allowed(),"Ignored extra national-project axes.");
            q.AxisName=null;
            var cost=new NationalProjectCostPreviewDto { SettlementGuid=939, DefinitionName=card.DefinitionName,
                StartingProductionExact=0,LeftProductionCostExact=0 };
            var r=new NativeEmpireQueryResponse { Selection=q, Succeeded=true, RequestStatus="Completed", SandboxFrame=51,
                NationalProjectCost=cost };
            bool Result()=>EmpirePreviewChecks.SafeResponse(v,v,q,r);
            Assert(Result(),"Valid zero quote dropped.");
            cost.DefinitionName="AnotherStage";
            Assert(!Result(),"Wrong definition reached the player.");
            cost.DefinitionName=card.DefinitionName;
            r.SandboxFrame=50;
            Assert(!Result(),"Old quote reached the player.");
            r.SandboxFrame=51;
            v.Settlements[0].AvailableConstructions.Add(card);
            Assert(!Allowed(),"Ambiguous card.");
            v.Settlements[0].AvailableConstructions.Clear();
            v.Settlements[0].ConstructionQueue.Add(new(){DefinitionName="VisibleStage", Category="NationalProject"});
            Assert(Allowed(),"Real queued stage excluded.");
            v.Settlements.Add(v.Settlements[0]);
            Assert(!Allowed(),"Duplicate city.");
        });

        Run("Audit18.20 Project pool ordinals do not serialize and bindings are scoped to load and seat",()=>
        {
            var v=View();
            var token=SharedProjectExit.Bind("private",2,37,111,"Wonder","Contribute");
            var work=new EmpireWideConstructionDto { EmpireIndex=2, PoolAllocationIndex=37, ProjectReference=token };
            v.WondersAndProjects.EmpireWideConstructions.Add(work);
            v.WondersAndProjects.ArtificialWonders.Add(new() { EmpireWideConstructionIndex=37 });
            var encoded=JsonSerializer.Serialize(v.WondersAndProjects,PlayerArchiveJson.Write);
            Assert(!encoded.Contains("PoolAllocationIndex") && !encoded.Contains("EmpireWideConstructionIndex") &&
                token.Length==64 && encoded.Contains(token) && SharedProjectExit.Identity(work)==token &&
                SharedProjectExit.Bind("another",2,37,111,"Wonder","Contribute")!=token &&
                SharedProjectExit.Bind("private",1,37,111,"Wonder","Contribute")!=token &&
                SharedProjectExit.Bind("private",2,37,111,"Wonder","Other")!=token,"Pool or reference mismatch.");
        });
    }
}
