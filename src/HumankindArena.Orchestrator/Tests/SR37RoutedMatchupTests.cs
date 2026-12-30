using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRoutedMatchupTests(Action<string,Action> run)
    {
        BattlePreviewDto Sample()=>new(){DirectPreviewStatus="Confirmed",ApproachPreviewStatus="Confirmed",
            PathResultStatus="Success",ApproachStatus=FieldApproachStatus.PathFound,AttackerTileIndex=936,
            AttackerPositionTileIndex=785,ResultFrame=27,EngineValid=true,IsFinished=false,IsValid=true,Succeeded=true,
            EffectiveApproach=new(){MaxTurns=2,AcceptHostileAtDestination=true}};
        BattlePreviewRequestDto Request()=>new(){ArmyGuid=2768,TargetArmyGuid=2707,
            Approach=new(){MaxTurns=2,AcceptHostileAtDestination=true},ExpectedGameId="g",ExpectedLoadId="l",ExpectedTurn=94};
        string Read(BattlePreviewDto p)=>InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(Request(),p);
        run("SR37 routed preview distinguishes a projected attacker origin and never authorizes an order",()=>{
            var p=Sample();
            string text=Read(p);
            Assert(text.Contains("[DirectEngagementPreview] Status=NotChecked") &&
                text.Contains("[ApproachRoutePreview] Status=Confirmed maxTurns=2") &&
                text.Contains("Matchup=Confirmed at approach tile 785.") && text.Contains("GoToOrderValid=unverified") &&
                text.Contains("DirectOrderValid=unverified@F27") && !text.Contains("GoToOrderValid=true"),text);
            p.AttackerPositionTileIndex=936;
            Assert(Read(p).Contains("DirectEngagementPreview] Status=Confirmed") && Read(p).Contains("GoToOrderValid=unverified") &&
                !Read(p).Contains("Matchup=Confirmed"),"one step");
            p.ApproachPreviewStatus="Omitted";p.PathResultStatus=null;p.DirectOrderAllowed=true;
            Assert(Read(p).Contains("DirectOrderValid=true@F27") && Read(p).Contains("GoToOrderValid=omitted"),"direct");
        });
        run("SR37 path rejection and the penultimate tile do not test movement attack order validity",()=>{
            foreach(string status in new[]{"Fail","PenultimateMismatch"}){
                var p=Sample();p.ApproachPreviewStatus=status;p.PathResultStatus=status=="Fail"?"Fail":"Success";
                p.IsValid=false;p.EngineValid=false;
                var text=Read(p);
                Assert(RoutedMatchup.GoTo(p)=="unverified" && text.Contains("GoToOrderValid=unverified") &&
                    text.Contains("Pathfinding did not validate a movement attack order.") &&
                    !text.Contains("GoToOrderValid=false") && !text.Contains("Matchup=Confirmed"),status);
            }
        });
        run("SR37 routed preview withholds an unbound projected tile and any missing route verdict",()=>{
            for(int i=0;i<11;i++){
                var p=Sample();
                switch(i){
                    case 0:p.Succeeded=false;break;
                    case 1:p.AttackerTileIndex=-1;break;
                    case 2:p.AttackerPositionTileIndex=null;break;
                    case 3:p.PathResultStatus="Fail";break;
                    case 4:p.ApproachStatus=FieldApproachStatus.NoPath;break;
                    case 5:p.ResultFrame=null;break;
                    case 6:p.IsValid=false;break;
                    case 7:p.EngineValid=null;break;
                    case 8:p.DirectPreviewStatus="Unknown";break;
                    case 9:p.IsFinished=true;break;
                    case 10:p.AttackerPositionTileIndex=-1;break;
                }
                string s=Read(p);
                Assert(!s.Contains("Matchup=Confirmed") && !s.Contains("GoToOrderValid=true") &&
                    !s.Contains("DirectOrderValid=true"),"unbound route "+i);
            }
            foreach(string reason in new[]{"Unavailable","Busy","NotVisible","UnderFog","TimedOut","Stale"}){
                var p=Sample();p.ApproachPreviewStatus=reason;
                Assert(RoutedMatchup.GoTo(p)=="unknown" && RoutedMatchup.Caption(p)=="","availability "+reason);
            }
            var q=Request();
            var hidden=new BattlePreviewDto{DirectPreviewStatus="NotAdjacent",AttackerIsAdjacent=false,UnavailableReason="ApproachUnavailable"};
            string withheld=BattleApproachFeedback.Unconfirmed(q,hidden);
            Assert(withheld.Contains("requires adjacency") && !withheld.Contains("map_route") &&
                !withheld.Contains("acceptHostileAtDestination") && !withheld.Contains("PathResultStatus=") &&
                !withheld.Contains("omit all route fields"),"nonadjacent advice");
        });
    }
}