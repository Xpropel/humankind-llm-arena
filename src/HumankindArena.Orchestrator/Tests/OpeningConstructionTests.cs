using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOpeningConstructionTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Sample()
        {
            var v=ExplicitQueueView();
            v.Meta.IsAlive=true;v.Meta.EmpireIndex=0;v.Meta.WorldWidth=76;v.Meta.WorldHeight=64;
            var city=v.Settlements[0];city.Status="City";city.SettlementGuid=791;
            city.MainTerritoryIndex=2;city.AttachedTerritoryIndices=[2,3];
            v.Map.ExploredTerritories.Single().SettlementStatus="City";
            city.Districts=[new(){DefinitionName="Satellite",DistrictGuid=30017,TileIndex=77}];
            city.ConstructionQueue=[new(){DefinitionName="First",ConstructionId=53,QueueIndex=0,TargetTileIndex=-1},
                new(){DefinitionName="BuildSatellite",ConstructionId=77,QueueIndex=1,TargetTileIndex=-1}];
            city.ObservedConstructionQueueLength=2;
            v.Settlements=[city];
            v.WondersAndProjects=new()
            {
                NationalProjectDefinitions=[new(){DefinitionName="Satellite",Family="Space",ViewerEmpireIndex=0}],
                NationalProjects=[new(){Family="Space",EmpireIndex=0,IsOwnEmpire=true,IsPlacedOnTerrain=true,
                    DistrictGuid=30017,TileIndex=77,CurrentTileIndex=77,LastCompletionTileIndex=52}],
                EmpireWideConstructions=[new(){DefinitionName="Satellite",TileIndex=77,IsAllocated=true,EmpireIndex=0,
                    VisibleSiteOnly=false,Status="InConstruction",IsArtificialWonder=false,
                    ParticipationDefinitionName="BuildSatellite",ParticipantsObserved=true,ParticipatingSettlementGuids=[791],
                    ProjectReference=SharedProjectExit.Bind("session",0,7,77,"Satellite","BuildSatellite")}]
            };
            return v;
        }
        Run("Operator queue reads require a native zero or a complete ordered roster and never edit the source",()=>
        {
            var v=Sample();var city=v.Settlements.Single();
            var test=new OpeningConstruction{Kind="Queue",CityId=791,ExactQueue=["First","BuildSatellite"]};
            Assert(test.Valid() && test.Matches(v,0) && !test.Matches(v,1),"Wrong seat or queue order.");
            test.ExactQueue=["BuildSatellite","First"];
            Assert(!test.Matches(v,0) && city.ConstructionQueue[0].DefinitionName=="First","Expectation rewrote the actual queue.");
            test.ExactQueue=["First","BuildSatellite"];
            city.ConstructionQueue[0].ConstructionId=77;
            Assert(!test.Matches(v,0),"Duplicate native queue IDs were accepted.");
            city.ConstructionQueue.Clear();test.ExactQueue=[];
            Assert(!test.Matches(v,0),"Mismatched queue length.");
            city.ObservedConstructionQueueLength=null;
            Assert(!test.Matches(v,0),"An unobserved empty list was treated as an idle city.");
            city.ObservedConstructionQueueLength=0;
            Assert(test.Matches(v,0),"The native zero was lost.");
            test.ExactQueue=null;
            Assert(!test.Valid(),"Omitted queue became a request for an empty queue.");
            test.Kind="Infrastructure";test.Definition="Granary";
            city.BuiltInfrastructures=[new(){DefinitionName="Granary"}];
            Assert(!test.Matches(v,0),"Roster availability was not checked.");
            city.BuiltInfrastructuresObserved=true;
            Assert(test.Matches(v,0),"Verified infrastructure missing.");
            test.Tile=77;Assert(!test.Valid(),"Extraneous tile silently ignored.");
        });
        Run("Attachment and project evidence stays in the intended city, area, active stage and contributor queue",()=>
        {
            var v=Sample();var city=v.Settlements.Single();
            var area=new OpeningConstruction{Kind="Attachment",CityId=791,Territory=3};
            var site=new OpeningConstruction{Kind="NationalSite",CityId=791,Tile=77,Definition="Satellite",Family="Space"};
            var district=new OpeningConstruction{Kind="District",CityId=791,Tile=77,Definition="Satellite"};
            var member=new OpeningConstruction{Kind="Participant",CityId=791,Tile=77,Definition="Satellite"};
            Assert(area.Matches(v,0) && site.Matches(v,0) && district.Matches(v,0) && member.Matches(v,0),
                "A valid site was not verified from the bound records.");
            var territory=v.Map.ExploredTerritories.Single();
            territory.SettlementGuid=43;
            Assert(!area.Matches(v,0) && !site.Matches(v,0) && !district.Matches(v,0),
                "A district attached to another city established ownership.");
            territory.SettlementGuid=791;territory.OwnerEmpireIndex=null;
            Assert(!site.Matches(v,0),"Hidden territory ownership was guessed.");
            territory.OwnerEmpireIndex=0;
            var family=v.WondersAndProjects.NationalProjects[0];
            family.CurrentTileIndex=null;family.LastCompletionTileIndex=77;
            Assert(!site.Matches(v,0),"A past site became an active one.");
            family.CurrentTileIndex=77;family.DistrictGuid=700;
            Assert(!site.Matches(v,0),"Another district was credited.");
            family.DistrictGuid=30017;site.Family="Other";
            Assert(!site.Matches(v,0) && family.Family=="Space","Wrong family was accepted or replaced.");
            var task=v.WondersAndProjects.EmpireWideConstructions.Single();
            task.ParticipatingSettlementGuids=[];
            Assert(!member.Matches(v,0),"A queue alone proved participation.");
            member.Kind="NotParticipating";
            Assert(!member.Matches(v,0),"A participant list alone proved withdrawal.");
            city.ConstructionQueue.RemoveAt(1);city.ObservedConstructionQueueLength=1;
            Assert(member.Matches(v,0),"A confirmed withdrawal was lost.");
            task.ParticipantsObserved=null;
            Assert(!member.Matches(v,0),"An unobserved participant list proved withdrawal.");
        });
        Run("Population and extractor checks require the exact settlement kind and observed numbers",()=>
        {
            var v=Sample();
            var city=v.Settlements[0];
            var pop=new OpeningConstruction{Kind="Population",CityId=791,ExactPopulation=6m};
            city.Population=6;city.LiveMeasures=null!;
            Assert(!pop.Matches(v,0),"A missing exact value was taken from the rounded display.");
            city.LiveMeasures=new(){ExactYields=new(){Population=6.0001m}};
            Assert(!pop.Matches(v,0),"A nonmatching population was rounded into acceptance.");
            city.LiveMeasures.ExactYields.Population=6m;
            Assert(pop.Matches(v,0),"The exact population was lost.");
            var site=new OpeningConstruction{Kind="CampExtractor",CityId=791,Tile=77,Definition="Extractor"};
            city.Districts=[new(){DistrictGuid=1325,DefinitionName="Extractor",TileIndex=77}];
            Assert(!site.Matches(v,0),"A city district proved an outpost purchase.");
            city.Status="Camp";city.MainTerritoryIndex=3;
            var area=v.Map.ExploredTerritories[0];area.SettlementStatus="Camp";
            Assert(site.Matches(v,0) && !pop.Matches(v,0),"A confirmed outpost extractor was lost.");
            area.OwnerEmpireIndex=2;Assert(!site.Matches(v,0),"A foreign territory passed.");
            area.OwnerEmpireIndex=0;city.Districts[0].DistrictGuid=0;
            Assert(!site.Matches(v,0),"An unallocated district passed.");
        });
        Run("Wonder opening states distinguish an empire claim, a release and an owned tile under construction",()=>
        {
            var v=Sample();
            var check=new OpeningConstruction{Kind="WonderReleased",Definition="Tower"};
            var card=new ArtificialWonderDto{DefinitionName="Tower",Status="Unclaimed"};
            var w=v.WondersAndProjects;
            w.ArtificialWonders=[card];
            Assert(check.Matches(v,0),"Confirmed free card was lost.");
            check.Kind="WonderClaim";
            Assert(!check.Matches(v,0),"A free wonder was credited as an owned reservation.");
            card.IsClaimedByViewer=true;card.Status="Claimed";
            card.ClaimerEmpireIndex=card.ClaimedByEmpireIndex=card.CurrentEmpireIndex=0;
            Assert(check.Matches(v,0),"Own unplaced claim missing.");
            check.Kind="WonderSite";check.CityId=791;check.Tile=77;
            Assert(!check.Matches(v,0),"Claim alone was counted as construction.");
            card.Status="InConstruction";card.IsInConstruction=true;card.BuiltTileIndex=77;
            card.PlacementSettlementGuid=791;card.ParticipationDefinitionName="SupportTower";
            w.EmpireWideConstructions=[new(){DefinitionName="Tower",TileIndex=77,IsAllocated=true,EmpireIndex=0,
                VisibleSiteOnly=false,Status="InConstruction",IsArtificialWonder=true,ParticipationDefinitionName="SupportTower"}];
            Assert(check.Matches(v,0),"A wonder awaiting its first participant should verify its site.");
            card.PlacementSettlementGuid=553;
            Assert(!check.Matches(v,0),"The wrong placement city was accepted.");
            card.PlacementSettlementGuid=791;w.EmpireWideConstructions[0].VisibleSiteOnly=true;
            Assert(!check.Matches(v,0),"A visible foreign site confirmed the viewer's work.");
        });
    }
}
