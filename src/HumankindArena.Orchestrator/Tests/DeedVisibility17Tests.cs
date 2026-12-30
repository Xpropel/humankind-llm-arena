using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDeedVisibility17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Seat()
        {
            var v=TacticalView(1);
            v.Military.ActiveBattles.Clear();
            v.WondersAndProjects.CompetitiveDeedsObserved=true;
            v.WondersAndProjects.CompetitiveDeedsEnabled=true;
            return v;
        }
        static CompetitiveDeedDto Deed(bool grouped=false)=>new()
        {
            ViewerEmpireIndex=1,DefinitionName="Fame_CompetitiveDeed_Test",LocalizedName="Test achievement",
            IsSpecified=true,GroupedUntilWon=grouped,DeedType="PerNationalProject",
            ElementName="NationalProjectFamily_Space",IsActive=true,WonByViewer=false,CanBeWonByViewer=true,
            FameRewardExact=50.125m,ViewerFameRewardExact=57.375m,WinningEmpireIndices=[]
        };
        static string Panel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"deeds",null);
        static bool Rejected(EmpireCompleteHumanView v)
        {
            try{PlayerViewBoundary.Check(v,1,"unit-test");return false;}
            catch(InvalidDataException){return true;}
        }
        Run("P11 continent labels bind only the visible card without leaking which territories share it",()=>
        {
            var v=Seat();
            var d=Deed();d.DeedType="PerContinent";d.ElementName=null;d.MapTargetName="Public name";
            v.Map.ExploredTerritories=[new(){TerritoryIndex=0}];
            v.WondersAndProjects.CompetitiveDeeds=[d];
            v.Map.DeedContinentNames=["Public name"];
            Assert(DeedVisibility.Scoped(v),"A verified label was lost.");
            v.Map.DeedContinentNames.Add("Other");
            Assert(!DeedVisibility.Scoped(v),"An unrelated label escaped.");
            v.Map.DeedContinentNames=["Public name","Public name"];
            Assert(!DeedVisibility.Scoped(v),"Duplicate evidence was accepted.");
            v.Map.DeedContinentNames=["Public name"];
            d.ViewerEmpireIndex=0;Assert(!DeedVisibility.Scoped(v),"A foreign target escaped.");
            d.ViewerEmpireIndex=1;
            v.Map.ExploredTerritories[0].ContinentIndex=0;
            Assert(!DeedVisibility.Scoped(v),"The controller's first continent id was exposed.");
            v.Map.ExploredTerritories[0].ContinentIndex=null;
            v.Map.ExploredTerritories.Clear();Assert(!DeedVisibility.Scoped(v),"An unobserved target escaped.");
        });

        Run("Deeds17. Compact observations drop hex-dependent site names on the card and its notification",()=>
        {
            var v=Seat();
            v.Map.ExploredHexTiles[0].NaturalWonderName="Wonder_Site";
            var row=Deed();
            row.DeedType="PerNaturalWonder";row.MapTargetName="Wonder_Site";row.ElementName=null!;
            row.IsActive=false;row.CanBeWonByViewer=false;row.WinningEmpireIndices=[2];
            v.WondersAndProjects.CompetitiveDeeds.Add(row);
            var n=new TurnNotificationDto{Category="CompetitiveDeedLocked",PayloadComplete=true};
            n.Fields["CompetitiveDeedDefinitionName"]=row.DefinitionName;
            n.Fields["CompetitiveDeedMapTarget"]=row.MapTargetName;
            foreach(var pair in n.Fields)n.Payload[pair.Key]=pair.Value;
            v.EventsAndNotifications.RecentNotifications.Add(n);
            Assert(DeedVisibility.Scoped(v),"The original visible site is unbound.");
            var small=Seat();small.Map=new(){HexTilesIncluded=false};
            small.WondersAndProjects=v.WondersAndProjects;
            Assert(!DeedVisibility.Scoped(small),"A detached name appeared without hex evidence.");
            CompactDeeds.Project(v,out var p,out var events);
            small.WondersAndProjects=p;small.EventsAndNotifications=events;
            Assert(DeedVisibility.Scoped(small) && p.CompetitiveDeeds.Single().MapTargetName==null &&
                p.CompetitiveDeeds.Single().ViewerFameRewardExact==row.ViewerFameRewardExact &&
                !JsonSerializer.Serialize(events).Contains("Wonder_Site") &&
                events.RecentNotifications.Single().PayloadComplete==false,"Compact observation mismatch.");
            Assert(n.Fields["CompetitiveDeedMapTarget"]=="Wonder_Site" && n.PayloadComplete==true &&
                row.MapTargetName=="Wonder_Site" && DeedVisibility.Scoped(v),"A compact read changed the full view.");
        });
        Run("Deeds17. A rival can win before this seat on the same turn and unknown winners stay anonymous",()=>
        {
            var v=Seat();
            var deed=Deed();
            deed.WinningEmpireIndices=DeedVisibility.ProjectWinners(v.Meta,1,2,[2,3,0,1]);
            v.WondersAndProjects.CompetitiveDeeds.Add(deed);
            Assert(!Rejected(v) && deed.WinningEmpireIndices.SequenceEqual(new int?[]{2,null}),"Unknown empire or array capacity leaked.");
            string panel=Panel(v);
            Assert(panel.Contains("Open to you") && panel.Contains("Winners E2, unidentified empire") &&
                !panel.Contains("E3") && panel.Contains("50.125") && panel.Contains("57.375"),panel);
            deed.WinningEmpireIndices=DeedVisibility.ProjectWinners(v.Meta,1,3,[2,3,1]);
            deed.WonByViewer=true;deed.CanBeWonByViewer=false;deed.ViewerWinningTurn=v.Meta.Turn;
            Assert(!Rejected(v) && Panel(v).Contains("You won on T127") && Panel(v).Contains("Winners E2, unidentified empire, E1"),
                "A second or later winner was dropped.");
            deed.IsActive=false;
            Assert(!Rejected(v) && Panel(v).Contains("You won"),"An end-turn lock erased the result.");
            deed.ViewerWinningTurn++;
            Assert(Rejected(v),"Future award turn accepted.");
        });
        Run("Deeds17. Hidden winnable targets have one generic card with no identity, count or winner positions",()=>
        {
            var v=Seat();
            var a=Deed(true);a.ElementName="HiddenA";a.WinningEmpireIndices=[2];
            var b=Deed(true);b.ElementName="HiddenB";b.WinningEmpireIndices=[null,2];
            string wire=JsonSerializer.Serialize(DeedVisibility.PanelRows([a]));
            var rows=DeedVisibility.PanelRows([a,b]).ToList();
            Assert(rows.Count==1 && rows[0].IsSpecified==false && rows[0].WinningEmpireIndices==null &&
                wire==JsonSerializer.Serialize(rows) && !wire.Contains("HiddenA"),wire);
            v.WondersAndProjects.CompetitiveDeeds=rows;
            Assert(!Rejected(v) && !Panel(v).Contains("Hidden") && !Panel(v).Contains(" x2"),"Collapsed group disclosed hidden data.");
            rows[0].InstanceIndex=7;
            Assert(Rejected(v),"A raw native map slot was accepted.");
            rows[0].InstanceIndex=null;rows[0].ElementName="HiddenA";
            Assert(Rejected(v),"A target was joined back into an unspecified card.");
            rows[0].ElementName=null;rows.Add(rows[0]);
            Assert(Rejected(v),"Multiple synthetic rows disclosed the target count.");
        });
        Run("Deeds17. A completed instance and a still competitive group are independent UI rows",()=>
        {
            var v=Seat();
            var done=Deed(true);done.IsActive=false;done.CanBeWonByViewer=false;done.WinningEmpireIndices=[2];
            var open=Deed(true);open.ElementName="NotDisclosed";
            var rows=DeedVisibility.PanelRows([done,open]).ToList();
            v.WondersAndProjects.CompetitiveDeeds=rows;
            Assert(!Rejected(v) && rows.Count==2 && rows[0].IsSpecified==false && ReferenceEquals(rows[1],done) &&
                Panel(v).Contains("Closed to you") && Panel(v).Contains("Project family NationalProjectFamily_Space") &&
                !Panel(v).Contains("NotDisclosed"),Panel(v));
            v.WondersAndProjects.CompetitiveDeeds=[open];
            Assert(Rejected(v),"The original grouped row bypassed visibility.");
            var unavailable=Deed();unavailable.IsActive=false;unavailable.CanBeWonByViewer=false;
            Assert(!DeedVisibility.PanelRows([unavailable]).Any(),"Inactive empty row was invented.");
            var common=Deed();common.DeedType="Common";common.ElementName=null;
            Assert(DeedVisibility.PanelRows([common,common]).Count()==1,"Duplicate common cards.");
        });
        Run("Deeds17. Winner, target, scenario, seat and cardinality are rechecked before a player can use the observation",()=>
        {
            var v=Seat();
            Assert(DeedVisibility.ProjectWinners(v.Meta,2,1,[2])==null &&
                DeedVisibility.ProjectWinners(v.Meta,1,2,[2])==null &&
                DeedVisibility.ProjectWinners(v.Meta,1,2,[2,2])==null &&
                DeedVisibility.ProjectWinners(v.Meta,1,1,[4])==null,"Invalid winner shape accepted.");
            var d=Deed();v.WondersAndProjects.CompetitiveDeeds.Add(d);
            d.WinningEmpireIndices=[3];Assert(Rejected(v),"Unknown identity accepted.");
            d.WinningEmpireIndices=[];d.ViewerEmpireIndex=2;Assert(Rejected(v),"Seat switched.");
            d.ViewerEmpireIndex=1;d.ElementName=null;d.DeedType="PerContinent";d.MapTargetName="Hidden land";
            Assert(Rejected(v),"A continent not present on this player map was disclosed.");
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=0,ContinentIndex=0,ContinentName="Hidden land"});
            Assert(!Rejected(v),"An explored map label was lost.");
            d.DeedType="PerNaturalWonder";Assert(Rejected(v),"Mistook a continent for a natural wonder.");
            v.Map.ExploredHexTiles[0].NaturalWonderName=d.MapTargetName;
            Assert(!Rejected(v),"An explored wonder was lost.");
            v.WondersAndProjects.CompetitiveDeedsEnabled=false;
            Assert(Rejected(v) && Panel(v).Contains("disables"),"A disabled scenario supplied achievements.");
        });
        Run("Deeds17. The notification binds one identified panel result and never searches adjacent array slots",()=>
        {
            var v=Seat();
            var a=Deed();a.WinningEmpireIndices=[2,1];a.WonByViewer=true;a.CanBeWonByViewer=false;a.ViewerWinningTurn=126;
            var b=Deed();b.IsActive=false;b.WinningEmpireIndices=[2];b.CanBeWonByViewer=false;b.ElementName="Other";
            v.WondersAndProjects.CompetitiveDeeds=[b,a];
            var n=new TurnNotificationDto{Category="CompetitiveDeedWonByYou",Fields=new(){{"CompetitiveDeedIndex","0"}}};
            Assert(DeedVisibility.Notice(v,n)==null,"A global index was treated as a filtered list position.");
            n.Fields=new(){{"CompetitiveDeedDefinitionName",a.DefinitionName},{"CompetitiveDeedElementName",a.ElementName},
                {"CompetitiveDeedWinningTurn","126"}};
            Assert(DeedVisibility.Notice(v,n)==a,"An exact own win was dropped.");
            n.Payload=n.Fields.ToDictionary(pair=>pair.Key,pair=>(object)pair.Value);
            n.ViewerEmpireIndex=1;n.ObservedAtTurn=127;n.FirstSeenTurn=127;n.IsNewThisTurn=true;
            v.EventsAndNotifications.RecentNotifications.Add(n);
            Assert(!Rejected(v),"An exact own notification was rejected at the player boundary.");
            n.Payload["CompetitiveDeedIndex"]=5;
            Assert(Rejected(v),"A native position leaked through a notification.");
            n.Payload.Remove("CompetitiveDeedIndex");
            n.Payload["CompetitiveDeedElementName"]="Other";
            Assert(Rejected(v),"Mismatched notification payload linked a second target.");
            v.EventsAndNotifications.RecentNotifications.Clear();
            n.Category="CompetitiveDeedLocked";Assert(DeedVisibility.Notice(v,n)==null,"Own result treated as a loss.");
            n.Fields.Remove("CompetitiveDeedWinningTurn");n.Fields["CompetitiveDeedElementName"]="Other";
            Assert(DeedVisibility.Notice(v,n)==b,"Wrong locked target.");
            v.WondersAndProjects.CompetitiveDeeds.Add(b);
            Assert(DeedVisibility.Notice(v,n)==null,"An ambiguous notification was attributed.");
        });
        Run("Deeds17. An achievement name is never converted into a guessed construction or technology prerequisite",()=>
        {
            var v=Seat();
            var d=Deed();d.DefinitionName="Fame_CompetitiveDeed_NuclearUnitCreated";d.ElementName=null;d.DeedType="Common";
            v.WondersAndProjects.CompetitiveDeeds.Add(d);
            v.Technology.AllTechnologies.Add(new(){DefinitionName="Technology_Era6_22",LocalizedName="Unrelated",
                UnlockedConstructibles=["TestNuclearFacility"]});
            string panel=Panel(v);
            Assert(panel.Contains("Fame achievements") && !panel.Contains("Requires Era") &&
                !panel.Contains("Technology_Era6_22") && !panel.Contains("TestNuclearFacility"),panel);
            string native=V065Source("src/HumankindLLMBridge/Extractors/CompetitiveDeedFacts.cs");
            Assert(native.Contains("raw.CanBeWonBy(seat)") && native.Contains("raw.FindWinningTurn(seat)") &&
                native.Contains("ComputeFameRewardWithBonus") && native.Contains("actor.Value.EmpireIndex==seat") &&
                !native.Contains("LocalEmpireInfo"),"Native seat-bound eligibility, turn or reward was replaced.");
        });
    }
}
