using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlementAdminLiveTests(Action<string, Action> Run)
    {
        RunOpeningConstructionTests(Run);
        Run("Settlement administration follows outpost completion, city status and current policy", () =>
        {
            var city = new SettlementCompleteState { SettlementGuid = 56, PopulationAssignmentPolicyName = "Balanced" };
            var rows = city.SettlementActionSummaries;
            foreach (string status in new[] { "BeingSettled", "Camp", "Evolving", "City" })
            {
                city.Status = status;
                rows.Clear();
                SettlementAdminProjection.AddLocalRows(rows, city, true);
                Assert(rows.Count==1 && rows[0].OperationName=="policy" && rows[0].AvailabilityKnown==true &&
                    rows[0].CanDoNow==(status=="City"),"Only an owned city has a workplace policy.");
            }
            string panel = EnginePanelInspector.FormatCityAdminActionSummaryLine(city, BuildBaseEra1View());
            Assert(panel.Contains("policy=READY") && panel.Contains("Balanced"), "An enabled policy must retain the current assignment.");
            rows.Clear();
            SettlementAdminProjection.AddLocalRows(rows, city, false);
            Assert(rows.All(s => s.AvailabilityKnown == false && !s.CanDoNow && string.IsNullOrEmpty(s.ItemName)),
                "An unverified settlement supplies neither commands nor private policy.");
        });

        Run("Wonder handoff verifies the named fresh claim and its exact native Influence charge before releasing", () =>
        {
            const string key="Lighthouse";
            static void Refuse(Action run)
            {
                try {run();} catch (InvalidDataException){return;}
                throw new Exception("An unverified or mismatched wonder step was accepted.");
            }
            var claim=new PreparationOrder{Seat=3,Tool="claim_wonder",ExpectedClaimInfluence=250m,
                Args=new(){{"wonder",key}}};
            var release=new PreparationOrder{Seat=3,Tool="city_admin",Args=new(){{"op","unclaim_wonder"},{"item",key}}};
            ScenarioPlan Plan(params PreparationOrder[] choices)=>new(){SourceTitle="trial",SourceFile="trial.ctr",
                SourceSha256=new string('B',64),SourceTurn=26,TargetTurn=26,SeatCount=4,AtHandoff=choices.ToList()};
            var plan=Plan(claim,release);
            plan.Validate();Plan(claim).Validate();
            Refuse(()=>Plan(release).Validate());
            Refuse(()=>Plan(claim,claim).Validate());
            Refuse(()=>Plan(claim,release,release).Validate());
            var bare=Plan(claim);bare.SourceFile=bare.SourceSha256=null;
            Refuse(()=>bare.Validate());
            release.Args["item"]="Different";Refuse(()=>plan.Validate());release.Args["item"]=key;
            release.Args["cityId"]="818";Refuse(()=>plan.Validate());release.Args.Remove("cityId");
            release.Seat=1;Refuse(()=>plan.Validate());release.Seat=3;
            claim.ExpectedClaimInfluence=null;Refuse(()=>plan.Validate());claim.ExpectedClaimInfluence=250m;
            release.ExpectedClaimInfluence=1m;Refuse(()=>plan.Validate());release.ExpectedClaimInfluence=null;
            EmpireCompleteHumanView View(int frame,bool owned,decimal balance)
            {
                var v=ExplicitQueueView();
                var m=v.Meta;
                m.GameId="trial";m.LoadId="copy";m.SandboxFrame=frame;m.EmpireIndex=3;m.Turn=26;
                m.NumberOfMajorEmpires=4;m.BridgeVersion=ArenaRelease.Current;m.IsAlive=true;
                v.Economy.InfluenceStockExact=balance;v.Economy.InfluenceStock=(float)balance;
                v.WondersAndProjects=new(){ClaimInfluenceExact=owned ? 450m:250m,ArtificialWonders=[
                    new(){DefinitionName=key,ClaimCheckKnown=true,ClaimFailureFlags=owned?"AlreadyClaimed":"None",
                        Status=owned?"Claimed":"Unclaimed",IsClaimedByViewer=owned,CanClaimNow=!owned,
                        ClaimerEmpireIndex=owned?3:-1,ClaimedByEmpireIndex=owned?3:-1,CurrentEmpireIndex=owned?3:-1,
                        UnclaimAvailabilityKnown=owned,CanUnclaimNow=owned,UnclaimFailureFlags="None"}]};
                return v;
            }
            var game=new GameOverviewDto{GameId="trial",LoadId="copy",Turn=26,SandboxFrame=33,
                PluginVersion=ArenaRelease.Current,NumberOfMajorEmpires=4};
            var held=new PreparationOrder.PreparedWonders(game,plan);
            var before=View(34,false,261.125m);
            var claimed=View(35,true,11.125m);
            var free=View(36,false,11.125m);
            Refuse(()=>held.Review(release,claimed,"release"));
            Refuse(()=>held.Review(claim,claimed,"claim"));
            before.WondersAndProjects.ClaimInfluenceExact=250.01m;
            Refuse(()=>held.Review(claim,before,"claim"));before.WondersAndProjects.ClaimInfluenceExact=250m;
            var start=held.Review(claim,before,"claim")!;
            ToolProcessOutcome Reply(PreparationOrder step,string id,string native,
                EmpireCompleteHumanView actor,EmpireCompleteHumanView result)
            {
                var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand(id,step.Tool,new(step.Args),actor).Cmd!;
                var ticket=new GameActionResultDto{ActionId=id,ActionType=cmd.ActionType,Succeeded=true,OrderType=native,
                    OrderResponse="Valid",PostOrderResponse="Valid",OutcomeKind=OrderOutcomeKind.Applied};
                return new(true,"",[(cmd,ticket)],result);
            }
            var posted=Reply(claim,"claim","OrderClaimArtificialWonder",before,claimed);
            Refuse(()=>held.Confirm(start,Reply(claim,"claim","OrderClaimArtificialWonder",before,View(35,true,11.126m))));
            claimed.Meta.SandboxFrame=34;Refuse(()=>held.Confirm(start,posted));claimed.Meta.SandboxFrame=35;
            claimed.Meta.LoadId="other";Refuse(()=>held.Confirm(start,posted));claimed.Meta.LoadId="copy";
            claimed.Meta.EmpireIndex=1;Refuse(()=>held.Confirm(start,posted));claimed.Meta.EmpireIndex=3;
            posted.AuditedActions[0].Cmd.Parameters["wonderName"]="Elsewhere";Refuse(()=>held.Confirm(start,posted));
            posted.AuditedActions[0].Cmd.Parameters["wonderName"]=key;
            held.Confirm(start,posted);Refuse(()=>held.Confirm(start,posted));
            var card=claimed.WondersAndProjects.ArtificialWonders.Single();
            card.IsInConstruction=true;Refuse(()=>held.Review(release,claimed,"release"));card.IsInConstruction=false;
            card.CanUnclaimNow=false;Refuse(()=>held.Review(release,claimed,"release"));card.CanUnclaimNow=true;
            var check=held.Review(release,claimed,"release")!;
            Refuse(()=>held.Confirm(check,Reply(release,"release","OrderUnclaimArtificialWonder",claimed,View(36,false,261.125m))));
            var done=Reply(release,"release","OrderUnclaimArtificialWonder",claimed,free);
            held.Confirm(check,done);Refuse(()=>held.Confirm(check,done));
            var used=new HashSet<string>{"claim_wonder","use_affinity"};
            bool Reopen(ToolProcessOutcome reply,EmpireCompleteHumanView start)
            {
                var (cmd,ticket)=reply.AuditedActions.Single();
                return SimulationOrderToolHandler.RecheckWonderClaim(used,3,cmd,ticket,start,reply.UpdatedView);
            }
            Assert(!Reopen(done,claimed) && used.Contains("claim_wonder"),"Insufficient remaining Influence.");
            var alternative=new PreparationOrder{Seat=3,Tool="claim_wonder",ExpectedClaimInfluence=250m,
                Args=new(){{"wonder","Temple"}}};
            var sequence=Plan(claim,release,alternative);
            sequence.Validate();
            var fresh=new PreparationOrder.PreparedWonders(game,sequence);
            var rich=View(40,false,5888.635m);var firstHeld=View(41,true,5638.635m);
            var unclaimed=View(42,false,5638.635m);var last=View(43,false,5388.635m);
            var next=View(42,false,5638.635m).WondersAndProjects.ArtificialWonders.Single();
            var owner=View(43,true,5388.635m).WondersAndProjects.ArtificialWonders.Single();
            next.DefinitionName=owner.DefinitionName="Temple";
            unclaimed.WondersAndProjects.ArtificialWonders.Add(next);
            last.WondersAndProjects.ArtificialWonders.Add(owner);
            var initial=fresh.Review(claim,rich,"q1")!;
            fresh.Confirm(initial,Reply(claim,"q1","OrderClaimArtificialWonder",rich,firstHeld));
            var drop=fresh.Review(release,firstHeld,"q2")!;
            var releaseResult=Reply(release,"q2","OrderUnclaimArtificialWonder",firstHeld,unclaimed);
            fresh.Confirm(drop,releaseResult);
            Refuse(()=>fresh.Review(alternative,rich,"q3"));
            Refuse(()=>fresh.Review(alternative,unclaimed,"q2"));
            var original=unclaimed.WondersAndProjects.ArtificialWonders[0];
            original.ClaimFailureFlags="ActionLocked";original.CanClaimNow=false;
            next.ClaimCheckKnown=null;
            Assert(!Reopen(releaseResult,firstHeld),"Unverified claim check reopened the tool.");
            next.ClaimCheckKnown=true;
            var ticket=releaseResult.AuditedActions.Single().Res;
            ticket.PostOrderResponse="Rejected";
            Assert(!Reopen(releaseResult,firstHeld),"Rejected release reopened the tool.");
            ticket.PostOrderResponse="Valid";
            unclaimed.Meta.SandboxFrame=41;
            Assert(!Reopen(releaseResult,firstHeld),"The original frame reopened the tool.");
            unclaimed.Meta.SandboxFrame=42;
            unclaimed.Meta.LoadId="other";
            Assert(!Reopen(releaseResult,firstHeld),"A different game reopened the tool.");
            unclaimed.Meta.LoadId="copy";
            Assert(!TurnToolCatalog.EvaluateDynamicPalette(unclaimed,used).ActiveToolNames.Contains("claim_wonder") &&
                Reopen(releaseResult,firstHeld) && used.SetEquals(["use_affinity"]) &&
                TurnToolCatalog.EvaluateDynamicPalette(unclaimed,used).ActiveToolNames.Contains("claim_wonder"),
                "A verified release did not restore exactly one live capability.");
            unclaimed.WondersAndProjects.ClaimInfluenceExact=450m;
            Refuse(()=>fresh.Review(alternative,unclaimed,"q3"));
            unclaimed.WondersAndProjects.ClaimInfluenceExact=250m;
            var final=fresh.Review(alternative,unclaimed,"q3")!;
            var receipt=Reply(alternative,"q3","OrderClaimArtificialWonder",unclaimed,last);
            fresh.Confirm(final,receipt);Refuse(()=>fresh.Confirm(final,receipt));
        });

        Run("P04 E0: wonder release is one empire action with the exact item and no city ID", () =>
        {
            const string id="Extension_ArtificialWonder_Era4_TajMahal";
            var v=ExplicitQueueView();
            v.Meta.BridgeVersion="0.6.19";
            var c=v.Settlements[0];
            c.SettlementGuid=7267;
            c.SettlementActionSummaries=[new(){OperationName="unclaim_wonder"}];
            var w=new ArtificialWonderDto{DefinitionName=id,Status="Claimed",IsClaimedByViewer=true,
                ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0,UnclaimAvailabilityKnown=true,CanUnclaimNow=true};
            v.WondersAndProjects.ArtificialWonders=[w];
            var call="city_admin(op=\"unclaim_wonder\", item=\""+id+"\")";
            var line=EnginePanelInspector.WonderRelease(v);
            string prompt=Batch2Prompt(v);
            Assert(line!=null && line.Contains(call) && line.Contains("Omit cityId") &&
                EnginePanelInspector.InspectPanel(v,"wonders",null).Contains(call) &&
                !EnginePanelInspector.FormatCityAdminActionSummaryLine(c,v).Contains("unclaim_wonder") &&
                prompt.Contains(call) && !prompt.Contains("unclaim_wonder=READY"),
                "An empire release was advertised on the individual city.");
            var bad=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("r18","city_admin",
                new(){{"op","unclaim_wonder"},{"item",id},{"cityId","7267"}},v);
            var good=Tools.SimulationOrderToolHandler.TranslateToBridgeCommand("r19","city_admin",
                new(){{"op","unclaim_wonder"},{"item",id}},v);
            Assert(bad.Cmd==null && bad.Error?.Contains("Omit cityId")==true && good.Cmd?.Parameters.Count==1 &&
                good.Cmd.Parameters["wonderName"]==id,"The release hint and command disagree.");
            w.ClaimerEmpireIndex=1;
            Assert(EnginePanelInspector.WonderRelease(v)==null,"Foreign claim offered.");
            w.ClaimerEmpireIndex=0;w.BuiltTileIndex=0;
            Assert(EnginePanelInspector.WonderRelease(v)==null,"Already placed wonder offered.");
            w.BuiltTileIndex=-1;w.UnclaimAvailabilityKnown=false;
            Assert(EnginePanelInspector.WonderRelease(v)==null,"Unknown verdict became ready.");
        });

        Run("Empire administration uses only proven viewer targets and automatic revolution phase", () =>
        {
            var view = BuildBaseEra1View();
            var city = view.Settlements[0];
            var project = new SettlementActionSummaryDto { OperationName = "cancel_project" };
            var wonder = new SettlementActionSummaryDto { OperationName = "unclaim_wonder" };
            var revolution = new SettlementActionSummaryDto { OperationName = "revolution" };
            city.SettlementActionSummaries = new() { project, wonder, revolution };
            var ewc = new EmpireWideConstructionDto { EmpireIndex = 1, IsAllocated = true, Status = "Freezed",
                DefinitionName = "SharedProject", CanCancelNow = true };
            var claim = new ArtificialWonderDto { ClaimerEmpireIndex = 1, IsClaimedByViewer = true,
                DefinitionName = "ClaimedWonder", Status = "Claimed", CanUnclaimNow = true, UnclaimAvailabilityKnown = true };
            view.WondersAndProjects.EmpireWideConstructions = new() { ewc };
            view.WondersAndProjects.ArtificialWonders = new() { claim };
            SettlementAdminProjection.RefreshEmpireRows(view, 0);
            Assert(project.AvailabilityKnown == null && wonder.AvailabilityKnown == false, "Foreign projects must not affect own verdicts.");
            ewc.EmpireIndex = 0;
            claim.ClaimerEmpireIndex = 0;
            view.Meta.RevolutionState = "PostRevolution";
            SettlementAdminProjection.RefreshEmpireRows(view, 0);
            Assert(!project.CanDoNow && !SettlementAdminProjection.Read(view,city).Any(x => x.OperationName=="cancel_project") && wonder.CanDoNow && revolution.ItemName == "PostRevolution" && !revolution.CanDoNow,
                "Expose the claim verdict alone.  A revolution transition is never a player action.");
            ewc.Status = "Cancelled";
            claim.CanUnclaimNow = false;
            claim.UnclaimFailureFlags = "TooLateToUnclaim";
            SettlementAdminProjection.RefreshEmpireRows(view, 0);
            Assert(!project.CanDoNow && project.ItemName.Length == 0 && !wonder.CanDoNow &&
                   wonder.AvailabilityKnown == true && wonder.FailureFlags == "TooLateToUnclaim",
                "Stale targets must be cleared and real refusal flags retained.");
            Assert(!V065Code("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs").Contains("OrderChangeRevolutionState"),
                "No direct bridge setter for game-managed revolution state.");
        });
    }
}
