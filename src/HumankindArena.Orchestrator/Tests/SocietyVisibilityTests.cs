using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyVisibilityTests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        Run("R281.Religion. A missing or unidentified territory is not a negative observation",()=>{
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion="0.6.20";v.Meta.NumberOfMajorEmpires=4;
            var home=v.Settlements[0];home.MainTerritoryIndex=3;home.AttachedTerritoryIndices=[3,4];
            home.LiveMeasures=new(){FollowerCount=0};
            v.Religion.StateReligionIndex=5;v.Religion.StateReligionName="Own";
            v.Religion.KnownReligions=[new(){ReligionIndex=5,Name="Own",FollowersCount=0},
                new(){ReligionIndex=6,Name="Other",FollowersCount=20}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,SettlementGuid=791,OwnerEmpireIndex=0,DominantReligionIndex=6},
                                      new(){TerritoryIndex=4,SettlementGuid=791,OwnerEmpireIndex=0,DominantReligionIndex=6}];
            var rows=v.Religion.TerritoryReligiousSpheres;
            rows.Add(new(){TerritoryIndex=3,DominantIndex=6});
            void Check(string count,bool hint)
            {
                // Modern digest, in-memory fixture with no run directory.
                string prompt=TurnPromptAssembler.Assemble(v,null!).PromptMarkdown;
                Assert(prompt.Contains("OwnTerrsFollowingState=`"+count+"/2`") &&
                    prompt.Contains("competing religion/Atheism currently dominates your territories")==hint,
                    "The ratio needs two unambiguous observations. A zero-follower explanation also needs the local count.");
                string panel=EnginePanelInspector.InspectPanel(v,"religion",null);
                Assert(panel.Contains("Follower Reconciliation")==hint,"The religion panel inferred zero from incomplete data.");
            }
            Check("?",false);
            rows.Add(new(){TerritoryIndex=4,DominantIndex=6});Check("0",true);
            home.LiveMeasures.FollowerCount=null;Check("0",false);home.LiveMeasures.FollowerCount=0;
            rows[1].DominantIndex=5;v.Map.ExploredTerritories[1].DominantReligionIndex=5;Check("1",false);
            rows.Add(new(){TerritoryIndex=4,DominantIndex=6});Check("?",false);
            rows.Reverse();Check("?",false);rows.Reverse();rows.RemoveAt(2);
            rows[1].DominantIndex=99;v.Map.ExploredTerritories[1].DominantReligionIndex=99;
            global::HumankindArena.PlayerScope.SocietyVisibility.Project(v);
            Assert(rows[1].DominantIndex<0 && global::HumankindArena.PlayerScope.SocietyVisibility.Matches(v),
                "Fixture must reproduce an accepted, sanitized unknown belief.");
            Check("?",false);
        });
        Run("17 observation joins religious and cultural contact to the same map",()=>
        {
            var v=View();
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=48,DominantCultureEmpireIndex=2,DominantCultureBeliefIndex=77,DominantReligionIndex=113},
                new(){TerritoryIndex=49,DominantCultureEmpireIndex=93,DominantCultureBeliefIndex=74,DominantReligionIndex=119}];
            v.Religion.KnownReligions=[new(){ReligionIndex=113}];
            v.Religion.TerritoryReligiousSpheres=[new(){TerritoryIndex=48,DominantIndex=113,ContestantBeliefIndex=119},
                new(){TerritoryIndex=58,DominantIndex=113}];
            v.CultureAndCivics.TerritoryCulturalSpheres=[new(){TerritoryIndex=49,DominantIndex=74},new(){TerritoryIndex=48}];
            Assert(!SocietyVisibility.Matches(v),"Unknown empire and religion passed the player boundary.");
            var map=LiveMapDatabase.ExecuteMapAtlas(v,"all",null);
            Assert(map.Contains("CultureDom=E2") && map.Contains("RelDom=Rel#113") &&
                !map.Contains("Rel#119") && !map.Contains("CultureDom=E93"),"Atlas associated an unidentified belief.");
            SocietyVisibility.Project(v);
            Assert(SocietyVisibility.Matches(v) && v.Map.ExploredTerritories[1].DominantReligionIndex<0 &&
                v.Map.ExploredTerritories[1].DominantCultureBeliefIndex<0 &&
                v.Religion.TerritoryReligiousSpheres.Count==1 &&
                v.Religion.TerritoryReligiousSpheres[0].ContestantBeliefIndex<0 &&
                v.CultureAndCivics.TerritoryCulturalSpheres[0].DominantIndex<0 &&
                v.CultureAndCivics.TerritoryCulturalSpheres[1].DominantIndex==77,"Contact lost or linked by array position.");
            string panel=EnginePanelInspector.InspectPanel(v,"religion",null);
            Assert(panel.Contains("Dioceses**: `unknown`"),"Missing diocese count reported as zero.");
            v.Religion.EmpireDioceseCount=0;
            Assert(EnginePanelInspector.InspectPanel(v,"religion",null).Contains("Dioceses**: `0`"),"Observed zero hidden.");
        });

        Run("17 observation rejects missing notification provenance without counting hidden notices",()=>
        {
            var v=View();
            var tag=new TurnNotificationDto{Category="WrongSeat",NotificationId=4,FirstSeenTurn=v.Meta.Turn-2};
            v.EventsAndNotifications.RecentNotifications=[tag];
            v.EventsAndNotifications.NotificationCount=1;
            string Panel()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
            Assert(!SocietyVisibility.Matches(v) && !Panel().Contains("WrongSeat") && !Panel().Contains("1/1"),
                "An unbound archive notice entered a live panel.");
            tag.ObservedAtTurn=v.Meta.Turn;
            tag.ViewerEmpireIndex=2;
            Assert(!SocietyVisibility.Matches(v) && !Panel().Contains("WrongSeat"),"Foreign notice passed.");
            tag.ViewerEmpireIndex=v.Meta.EmpireIndex;
            tag.FirstSeenTurn=v.Meta.Turn+1;
            Assert(!SocietyVisibility.Matches(v) && !Panel().Contains("WrongSeat"),"Future event passed.");
            tag.FirstSeenTurn=v.Meta.Turn-1;
            Assert(SocietyVisibility.Matches(v) && Panel().Contains("1/1"),"Own notice with unknown trigger date lost.");
        });

        Run("17 observation screens hidden grievance objects and unknown demand territories",()=>
        {
            var v=View();
            v.Map.ExploredTerritories=[new(){TerritoryIndex=48}];
            var g=new GrievanceDto{Index=7,OffenderEmpireIndex=2,AggrievedEmpireIndex=1,TargetEntityGuid=628877};
            v.Diplomacy.Grievances=[g];
            Assert(!SocietyVisibility.Matches(v),"Foreign entity id escaped.");
            g.TargetEntityGuid=0;
            var d=new DemandDto{Index=7,InitiatorEmpireIndex=2,TargetEmpireIndex=1,Status="Valid",TargetGainType="Territory",
                TargetTerritoryIndex=931};
            v.Diplomacy.Demands=[d];
            Assert(!SocietyVisibility.Matches(v) &&
                !EnginePanelInspector.FormatGrievanceOrDemandGainSummary("Territory",null,931,0,v).Contains("931"),
                "A grievance displayed terrain outside the map.");
            d.TargetTerritoryIndex=-1;
            string Review(string op)=>DemandBundle.Review(v.Meta,v.Diplomacy.Demands,2,op);
            Assert(SocietyVisibility.Matches(v) && Review("AcceptDemands")=="" && Review("RefuseDemands")!="",
                "An unknown territorial commitment was treated as an informed acceptance.");
            var rel=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2);
            rel.IsAtWar=false;rel.DiplomaticState="Peace";
            rel.AvailableActions=[new(){Action="AcceptDemands",CanAfford=true,IsAvailable=true,FailureFlags="None"},
                new(){Action="RefuseDemands",CanAfford=true,IsAvailable=true,FailureFlags="None"}];
            var menu=EnginePanelInspector.FormatDemandResponseActions(rel,view:v);
            Assert(!menu.Contains("AcceptDemands") && menu.Contains("RefuseDemands"),"Hidden target still mounted for acceptance.");
            d.TargetTerritoryIndex=48;
            Assert(Review("AcceptDemands")!="" && EnginePanelInspector.FormatDemandResponseActions(rel,view:v).Contains("AcceptDemands") &&
                EnginePanelInspector.FormatGrievanceOrDemandGainSummary(
                "Territory",null,48,0,v).Contains("Terr=#48"),"Explored claim lost.");
        });

        Run("17 observation incomplete surrender allows refusal or cancellation without signing",()=>
        {
            var v=View();
            var peer=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2);
            foreach (var op in new[]{"ProposeToSurrender","CancelSurrenderProposition","AcceptSurrender","RefuseSurrender"})
                peer.AvailableActions.Add(new(){Action=op,CanAfford=true,IsAvailable=true,FailureFlags="None"});
            var terms=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,Status="None",
                ReceivesEdits=true,EditorSlot="CurrentSurrenderToOtherProposition",IncludedTermsComplete=false};
            v.Diplomacy.SurrenderPropositions=[terms];
            bool Ready(string op)=>new SurrenderSelection{Op=op,Other=2,Submit=op=="propose"}.Check(v)==null;
            string hash=SurrenderSelection.Review(terms);
            Assert(!Ready("propose") && Ready("cancel") && SurrenderLedger.Read(terms).KnownDebit==null,
                "An incomplete agreement was accepted or could not be closed.");
            terms.IncludedTermsComplete=true;
            Assert(Ready("propose") && hash!=SurrenderSelection.Review(terms),"Completeness was absent from review.");
            terms.Status="Proposed";terms.IsForced=true;terms.EmpireToFill=2;
            Assert(!Ready("accept") && !Ready("refuse"),"A stale editor slot became an incoming offer.");
            terms.EditorSlot=null!;terms.ReceivesEdits=null;terms.ProposedAtTurn=v.Meta.Turn;
            terms.IncludedTermsComplete=false;
            Assert(!Ready("accept") && Ready("refuse") && SurrenderBalance.Reply(v,terms,2).Contains("accept=False, refuse=True"),
                "Incomplete proposal required acceptance.");
            terms.IncludedTermsComplete=true;
            terms.TerritoryTerms=[new(){TerritoryIndex=938,Included=true}];
            terms.IncludedTerritoryIndices=[938];
            Assert(!Ready("accept") && !SocietyVisibility.Matches(v) &&
                !EnginePanelInspector.InspectPanel(v,"diplomacy","2").Contains("Terr#938"),"Unexplored term leaked.");
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=938});
            Assert(Ready("accept") && Ready("refuse") && SocietyVisibility.Matches(v),"Complete offer lost its actions.");
        });

        Run("17 observation compares exact leverage amounts and preserves signed effects",()=>
        {
            var v=View();
            var peer=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2);
            var row=new LeverageActionDto{Name="LeverageReduceWarScore",IsAvailable=true,FailureFlags="None",
                LeveragePointCost=32768,LeveragePointCostExact=32768.001m,Value=-1,ValueExact=-1};
            peer.LeverageActions=[row];
            v.Diplomacy.ExpansionActive=true;v.Diplomacy.HasConsulate=true;
            var args=new Dictionary<string,string>{{"action",row.Name},{"otherEmpireIndex","2"}};
            string Review()=>ConsulateChoice.Review(v,"leverage_action",args);
            Assert(ConsulateChoice.LeverageStock(peer)==null && Review()=="" && ConsulateChoice.Effect(row)==-1,
                "Absent inventory or a signed effect became a dummy amount.");
            peer.MyLeverageStock=-1;
            Assert(ConsulateChoice.LeverageStock(peer)==null,"Legacy sentinel became spendable stock.");
            peer.MyLeverageStock=32768;peer.MyLeverageStockExact=32768m;
            Assert(Review()=="" && !ConsulateChoice.AvailableFor(peer,row),"Single precision admitted an over-budget action.");
            peer.MyLeverageStockExact=32768.001m;
            Assert(Review()!="" && ConsulateChoice.AvailableFor(peer,row) &&
                EnginePanelInspector.InspectPanel(v,"diplomacy","2").Contains("32768.001"),"Exact price disappeared.");
        });
    }
}
