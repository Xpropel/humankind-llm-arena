using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBoundaryReaudit17Tests(Action<string,Action> Run)
    {
        Run("Idle game and unknown prices remain distinct from native zero, including non-wrapping maps",()=>
        {
            var idle=JsonSerializer.Deserialize<GameOverviewDto>("{}")!;
            Assert(idle.Turn==null && idle.SandboxFrame==null && idle.WorldWidth==null && idle.WorldHeight==null &&
                idle.WorldWrap==null && idle.WorldSeed==null && idle.NumberOfMajorEmpires==null &&
                new TurnBarrierEmpireStateDto().MandatoryBlockerCount==null &&
                new BridgeHealthDto().Turn==null && new TurnBarrierStatusDto().Turn==null &&
                new GiftPropositionDto().MoneyCurrent==null && new GiftPropositionDto().InfluenceCurrent==null &&
                new FormationTarget().Tile<0 && new SpectatorConfigDto().VisionMode==null &&
                new SessionStatusDto().RuntimeState==null,"Idle readings used the start of a game.");
            try { idle.ReadTurn(); throw new Exception("Action used an absent game turn."); }
            catch(InvalidDataException) { }
            var real=JsonSerializer.Deserialize<GameOverviewDto>(JsonSerializer.Serialize(
                new GameOverviewDto{Turn=0,SandboxFrame=0,WorldWrap=false,WorldSeed=0,IsInGame=true}))!;
            Assert(real.ReadTurn()==0 && real.ReadFrame()==0 && real.WorldWrap==false && real.WorldSeed==0,"Native zero lost.");
        });
        Run("Controller absence never creates a broadcast, free payment, technology rate or zero-power army",()=>
        {
            Assert(new SendTelegramRequest().RecipientEmpireIndex==null &&
                new SendTelegramRequest{RecipientEmpireIndex=-1}.RecipientEmpireIndex==-1,
                "An incomplete telegram was public.");
            var v=new EmpireCompleteHumanView();
            Assert(v.Meta.GameSpeedMultiplier==null && v.Military.ArmyMaximumSize==null &&
                v.Military.TotalCombatStrength==null && v.Technology.ResearchNet==null &&
                v.Economy.PublicOrderCrisisThreshold==null && new EmpireResourceStateDto().TotalAccessCount==null &&
                new MajorDiplomaticRelationDto().WarSupportDeltaOverTime==null &&
                new DemandPaymentDto().MoneyDueOnAcceptance==null,"Absent signal became zero.");
            v.Military.TotalCombatStrength=0;
            var r=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(v))!;
            Assert(r.Military.TotalCombatStrength==0 && r.Military.ArmyMaximumSize==null,"A real zero was masked.");
        });
        Run("T92 sortie deployment retains the native pre-round marker and cannot become an ordinary turn",()=>
        {
            var v=TacticalView();
            var b=v.Military.ActiveBattles[0];
            b.BattleState=b.ViewerTurn.BattleState=BattlePhase.StateDeployment;
            b.ViewerTurn.DeploymentReady=false;
            b.EmpirePlayingIndex=-1;
            b.CurrentRound=-1;
            b.Report.RoundCount=-1;
            var q=TacticalGuard.Select(v,99,88,1,"inspect");
            Assert(q!=null && q.Round==-1 && q.Target=="open" && TacticalGuard.Same(q,
                TacticalGuard.Resolve(v,TacticalGuard.Bind(q,TacticalGuard.Move))) &&
                TacticalGuard.Select(v,99,0,-1,TacticalGuard.EndPlacement)?.Round==-1,"Lost the deployment round.");
            b.ViewerTurn.DeploymentReady=true;
            Assert(!TacticalGuard.InputBound(b,1),"Reopened a completed deployment.");
            b.ViewerTurn.DeploymentReady=false;
            b.EmpirePlayingIndex=1;
            b.BattleState=b.ViewerTurn.BattleState=BattlePhase.StateContenderRound;
            Assert(!TacticalGuard.InputBound(b,1),"Negative combat round allowed.");
            b.CurrentRound=0;
            Assert(TacticalGuard.InputBound(b,1),"Round zero was lost.");
        });
        Run("Formation targets require an independently observed identity at the very same visible position",()=>
        {
            var v=FieldView();
            var cell=v.Map.ExploredHexTiles[2];
            var target=new FormationTarget{Tile=2,Entity=3445};
            cell.DistrictName="ObservedDistrict";
            Assert(!FormationMenuChecks.Visible(v,target),"Unseen district identifier.");
            cell.VisibleDistrictGuid=3445;
            Assert(FormationMenuChecks.Visible(v,target),"Visible district discarded.");
            target.Tile=1;
            Assert(!FormationMenuChecks.Visible(v,target),"District on a different tile.");
            target.Tile=2;
            cell.VisibilityState="ExploredFogged";
            Assert(!FormationMenuChecks.Visible(v,target),"Fogged identity.");
            var active=TacticalView(1);
            var b=active.Military.ActiveBattles[0];
            b.BattleTileIndex=0;
            target.Entity=b.BattleGuid;target.Tile=0;
            Assert(FormationMenuChecks.Visible(active,target),"Participating battle discarded.");
            b.IsFinished=true;
            Assert(!FormationMenuChecks.Visible(active,target),"Finished battle returned a live target.");
            target.Entity=0;
            Assert(!FormationMenuChecks.Visible(active,target),"Empty identity.");
        });
        Run("Live battle hints use the requesting army and its verified viewer slot",()=>
        {
            var v=TacticalView();
            var battle=v.Military.ActiveBattles[0];
            var army=new ArmyCompleteState{ArmyGuid=2268,OwnerEmpireIndex=1,ViewerBattleSlot=0};
            battle.ViewerBattleSlot=0;
            string Hint()=>Tools.InspectionAndMetaToolHandler.CurrentEngagement(v,army);
            Assert(Hint().Contains($"battle:{battle.BattleGuid}"),"Omitted the current engagement.");
            army.OwnerEmpireIndex=2;
            Assert(Hint().Length==0,"Foreign viewer engagement.");
            army.OwnerEmpireIndex=1;
            battle.ViewerBattleSlot=1;
            Assert(Hint().Length==0,"Reused slot.");
            battle.ViewerBattleSlot=0;
            battle.IsFinished=true;
            Assert(Hint().Length==0,"Finished engagement.");
        });
        Run("Two equal city breakdowns in a different allocation order yield the same first prompt without changing the raw list",()=>
        {
            var city=new SettlementCompleteState{StabilityTarget=85};
            var floor=new PropertyBreakdownLineDto{Label="Settlement",Operation="Max",GainExact=0};
            var cap=new PropertyBreakdownLineDto{Label="Settlement",Operation="Min",GainExact=-8};
            var bonus=new PropertyBreakdownLineDto{Label="District",Operation="Add",GainExact=46.5m};
            city.StabilityBreakdown=[cap,bonus,bonus,floor];
            var x=CliHost.EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
            Assert(ReferenceEquals(city.StabilityBreakdown[0],cap),"Client changed wire order.");
            city.StabilityBreakdown.Reverse();
            var y=CliHost.EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
            Assert(x==y && y.FormattedLines.Split("+46.5").Length==3 && y.FormattedLines.Contains("CapClamp_85%") &&
                !y.FormattedLines.Contains("FloorClamp_85%"),"Unexpected source ordering or dropped row.");
            bonus.GainExact=null;
            Assert(CliHost.EnginePanelInspector.ComputeUncappedStabilitySum(city)==null,"Missing contribution synthesized a sum.");
        });
        Run("A ballot is still identifiable when client voting advice rules it out",()=>
        {
            var v=FieldView();
            var x=CongressExample();
            x.ActiveCivicVote.MyChoiceIndex=0;
            var a=new Dictionary<string,string>{{"action","VoteForCivicChoiceIndex"},{"civicChoiceIndex","2"}};
            Assert(CongressRules.Select(v.Meta,x,"vote_congress",a,out _)==null &&
                VoteBinding.Select(v.Meta,x,"vote_congress",a,out var review)==x.Options[1] && review.Length>0,
                "Voting policy crossed into the transmission layer.");
            x.Options[1].ViewerEmpireIndex=2;
            Assert(VoteBinding.Select(v.Meta,x,"vote_congress",a,out _)==null,"Foreign ballot binding.");
        });
        Run("Native surrender terms preserve new statuses and per-grievance values, including obsolete removal",()=>
        {
            var v=FieldView();
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                EditorSlot="CurrentSurrenderToOtherProposition",ReceivesEdits=true,Status="None",PoolAllocationIndex=0};
            var term=new SurrenderDemandTermDto{DemandIndex=0,NumberOfGrievances=2,DemandGainType="Money",IsObsolete=true,Included=true};
            p.DemandTerms.Add(term);
            var d=new DemandDto{Index=0,InitiatorEmpireIndex=2,TargetEmpireIndex=1,GrievanceCount=2,TargetGainType="Money",
                Status="FutureStatus",GrievanceType="Known",MoneyValueExact=6,TurnCreated=v.Meta.Turn};
            SurrenderBinding.Bind(v.Meta,p,term,[d]);
            Assert(term.CurrentStatus==d.Status && term.MoneyPerGrievanceExact==6 && term.MoneyAmount==null &&
                term.CurrentValidity==null,"The wire inferred a verdict or total.");
            var first=SurrenderBinding.Review(p);
            d.Status="Valid";SurrenderBinding.Bind(v.Meta,p,term,[d]);
            Assert(SurrenderBinding.Review(p)!=first && term.MoneyAmount==null && SurrenderLedger.Amount(term)==12,"Unbound price.");
            d.Status="Invalid";SurrenderBinding.Bind(v.Meta,p,term,[d]);
            var select=new SurrenderSelection{Other=2,Op="propose"};
            select.Demands.Add(0,false);
            term.Included=false;
            Assert(select.TermsMatch(p),"Obsolete term removal cannot be verified.");
            term.CurrentStatus="Valid";
            term.CurrentValidity=true;
            term.DemandGainType="Territory";
            term.TargetTerritoryIndex=-1;
            Assert(!SurrenderBinding.ObservedClaim(v,term),"Redacted territory counted as reviewed.");
            term.TargetTerritoryIndex=50;
            Assert(!SurrenderBinding.ObservedClaim(v,term),"Unexplored territory counted as reviewed.");
        });
        Run("Plugin project imports only isolated scope helpers and no client rule sources",()=>
        {
            var file=Path.Combine(Batch1RepoRoot,"src","HumankindLLMBridge","HumankindLLMBridge.csproj");
            var project=System.Xml.Linq.XDocument.Load(file);
            var imports=project.Descendants("Compile").Select(x=>(string?)x.Attribute("Include")).ToArray();
            Assert(imports.SequenceEqual(new[]{"../PlayerScope/BridgeGuard/**/*.cs"}) &&
                !project.Descendants("ProjectReference").Any(x=>((string?)x.Attribute("Include"))?.Contains("CliHost")==true),
                "Client files are compiled in the plugin.");
        });
    }
}
