using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunVisibilitySettings17Tests(Action<string,Action> Run)
    {
        Run("Pre-dispatch inspection failures are distinct from player order rejection or uncertain submission",()=>
        {
            const string folder="src/HumankindLLMBridge/Orders/";
            string source=V065Code(folder+"OrderExecutorCore.cs");
            string lookup=V065Code(folder+"ProgressionAndEventsOrders.cs");
            string tx=V065Source(folder+"SurrenderOrders.cs");
            Assert(source.Contains("if (notSent!=null)return NoPost(actionId,actionType,notSent);") &&
                source.Contains("if (!enteredPost && postError!=null)") &&
                source.Contains("response.OrderResponse=reason;") &&
                source.Contains("insideOrderCheck=false; checkIssue=null;") &&
                lookup.Contains("if (!taken)return CheckUnavailable(busy:true);") &&
                tx.Contains("checkIssue=\"ReviewedTermsChanged\"") &&
                source.Split("SandboxManager.PostAndTrackOrder(order, empireIndex)").Length==2,
                "A failed read can be retried as a post or described as a completed ticket.");
        });
        Run("A hidden fame leaderboard never exposes live scores, ranks or trends from other channels",()=>
        {
            foreach(bool? enabled in new bool?[]{null,false})
            {
                var v=TacticalView();var m=v.Meta;
                m.FameLeaderboardEnabled=enabled;
                var self=m.KnownFameStandings.Single(r=>r.IsSelf);
                var other=m.KnownFameStandings.Single(r=>!r.IsSelf);
                self.Fame=0;self.FameExact=0;other.EraStarsCount=3;other.EraStarsRequired=7;
                bool Valid()=>PlayerViewBoundary.LeaderboardScope(m);
                Assert(Valid(),"Self fame or independent era progress was suppressed.");
                m.OwnFameRank=0;Assert(!Valid(),"Viewer rank escaped.");m.OwnFameRank=null;
                other.Fame=0;Assert(!Valid(),"A zero score escaped.");other.Fame=null;
                other.FameExact=1;Assert(!Valid(),"An exact score escaped.");other.FameExact=null;
                other.Rank=1;Assert(!Valid(),"A peer ranking escaped.");other.Rank=null;
                m.EmpireInfo.BaselineRank=0;Assert(!Valid(),"Baseline rank escaped.");m.EmpireInfo.BaselineRank=null;
                m.EmpireInfo.RankSinceTurn=0;Assert(!Valid(),"Live rank timing escaped.");m.EmpireInfo.RankSinceTurn=null;
                m.EmpireInfo.FameTrend="Up";Assert(!Valid(),"Trend escaped.");m.EmpireInfo.FameTrend="";
                Assert(Valid(),"No hidden values remain.");
                if(enabled==false)
                    Assert(EnginePanelInspector.InspectPanel(v,"empire",null).Contains("leaderboard disabled"),
                        "The setting was not explained to the player.");
            }
        });
        Run("An active fame leaderboard still requires valid, unique identities and a matching viewer",()=>
        {
            var m=TacticalView().Meta;
            m.FameLeaderboardEnabled=true;
            var row=m.KnownFameStandings.Single(r=>!r.IsSelf);
            row.Fame=12.5f;row.FameExact=12.5m;row.Rank=0;
            bool Valid()=>PlayerViewBoundary.LeaderboardScope(m);
            Assert(Valid(),"A public reading was lost.");
            row.IsSelf=true;Assert(!Valid(),"A foreign standing was attributed to the player.");row.IsSelf=false;
            m.KnownFameStandings.Add(row);Assert(!Valid(),"Conflicting identities were accepted.");
            m.KnownFameStandings.Remove(row);row.EmpireIndex=m.NumberOfMajorEmpires;Assert(!Valid(),"Out-of-range rank.");
        });
    }
}
