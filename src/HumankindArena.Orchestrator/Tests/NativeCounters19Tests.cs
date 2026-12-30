using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void NativeCounters19Tests(Action<string,Action> run)
    {
        run("Current pollution source values keep zero and reject foreign, repeated or stale readings",()=>{
            var v=LateMapExample();
            var reading=new EmpirePonctualPollutionDto {EmpireIndex=v.Meta.EmpireIndex,Turn=v.Meta.Turn,SourceName="NarrativeEvent",PollutionAmountExact=0};
            var c=new ClimateAndTimelineDto { MetEmpirePonctualPollutions=[reading] };
            v.LateSocietyEconomy!.ClimateAndTimeline=c;
            string Panel()=>LateSocietyEconomyPanels.FormatClimateAndTimeline(v,c);
            bool Valid()=>PlayerViewBoundary.ScopedLateWar(v);
            Assert(Valid() && Panel().Contains("Amount=`0`") && Panel().Contains("Source=`NarrativeEvent`"),"Measured zero dropped.");
            reading.EmpireIndex=1;
            Assert(!Valid() && !Panel().Contains("NarrativeEvent"),"Foreign cause exposed after contact.");
            reading.EmpireIndex=v.Meta.EmpireIndex;
            reading.Turn++;
            Assert(!Valid() && !Panel().Contains("NarrativeEvent"),"Counter retained at a different turn.");
            reading.Turn=v.Meta.Turn;
            c.MetEmpirePonctualPollutions.Add(reading);
            Assert(!Valid(),"Repeated source accepted.");
            c.MetEmpirePonctualPollutions.RemoveAt(1);
            reading.PollutionAmountExact=null;
            Assert(!Valid() && Panel().Contains("No current reading"),"Unknown counter displayed as zero.");
            c.MetEmpirePonctualPollutions.Clear();
            Assert(Valid() && Panel().Contains("No current reading"),"Unavailable array mislabeled.");
        });
        run("Own mission shows the chosen tile without a reusable enemy handle or unknown target",()=>{
            var v=LateMapExample();
            var row=new ActiveInfiltrationDto{ArmyEmpireIndex=0,ArmyGuid=25,TileIndex=3,TargetGuid=103,TargetEmpireIndex=2,
                Gains=new(){LeverageAgainstEmpireIndex=2,LeverageGain=7}};
            v.Military.ActiveInfiltrations=[row];
            BattlefieldVisibility.Project(v);
            Assert(row.TargetGuid==null && row.TargetEmpireIndex==null && row.Gains.LeverageAgainstEmpireIndex==null &&
                row.Gains.LeverageGain==null && row.TileIndex==3 &&
                !JsonSerializer.Serialize(row,PlayerArchiveJson.Write).Contains("TargetGuid"),"Unknown target leaked through own mission or its yield.");
        });
        run("Battle outcome linkage needs this current inbox, receipt identity, specific battle and known parties",()=>{
            var v=FieldView(2);
            v.Meta.BridgeVersion="0.6.19";
            TurnNotificationDto Banner(int id)=>new(){ NotificationId=id, Category="BattleWon",DataType="BattleWonNotificationData",
                ViewerEmpireIndex=2,ObservedAtTurn=127,FirstSeenTurn=127,IsNewThisTurn=true,
                Fields={{"OtherEmpireIndex","1"},{"IsAmbush","False"},{"IsSiege","False"}}};
            var one=EndNote(2,1);
            one.ViewerEmpireIndex=2;one.ObservedAtTurn=127;one.Fields["WasAmbush"]="False";
            one.Fields["VictoryType"]="None";one.Fields["AttackerResult"]="Draw";
            var notes=v.EventsAndNotifications.RecentNotifications;
            notes.Clear();notes.Add(Banner(22));notes.Add(Banner(24));notes.Add(one);
            var proof=new BattleNoticeBinding.Evidence(2,1,22,99);
            void Link(params BattleNoticeBinding.Evidence[] links)
            {
                one.ParticipantVerdictNotificationId=null;
                BattleNoticeBinding.Attach(v.Meta,notes,links.ToList());
            }
            Link(proof);
            Assert(one.ParticipantVerdictNotificationId==22 && BattleNoticeBinding.Consistent(v.Meta,notes)
                && ParticipantAftermath.Recent(v).Single(x=>x.Id==99).VerdictNotice==22,
                "The actual older notice was lost or replaced by an unrelated one.");
            notes[0].ViewerEmpireIndex=1;
            Assert(!BattleNoticeBinding.Consistent(v.Meta,notes),"Foreign verdict.");
            notes[0].ViewerEmpireIndex=2;notes[0].Fields["IsSiege"]="True";
            Assert(!BattleNoticeBinding.Consistent(v.Meta,notes),"Mismatched siege flag.");
            notes[0].Fields["IsSiege"]="False";
            Link(proof,new BattleNoticeBinding.Evidence(2,1,24,99));
            Assert(!one.ParticipantVerdictNotificationId.HasValue,"Conflicting reports accepted.");
            foreach (var invalid in new[] {new BattleNoticeBinding.Evidence(2,1,22,123),
                new BattleNoticeBinding.Evidence(1,2,22,99),new BattleNoticeBinding.Evidence(2,0,22,99),
                new BattleNoticeBinding.Evidence(2,1,101,99)})
            {
                Link(invalid);
                Assert(one.ParticipantVerdictNotificationId==null,"Wrong battle, player, peer or message joined.");
            }
            notes[0].ObservedAtTurn=126;Link(proof);
            Assert(one.ParticipantVerdictNotificationId==null,"Stale notification accepted.");
            string b=V065Code("src/HumankindLLMBridge/Extractors/BattleVerdictNotice.cs");
            Assert(b.Contains("scope.CacheKey!=captureKey") && b.Contains("own.List.Count!=own.Count+1") &&
                b.Contains("link.Scope!=scope") && b.Contains("ConditionalWeakTable<Notification,Delivery>"),
                "The link must be based on a new, directly observed native message of this load.");
        });
        run("Military panel distinguishes principal battle counts, phase control and public pins",()=>{
            var v=FieldView(1);
            var fight = new BattleCompleteState{ BattleGuid=4994,AttackerEmpireIndex=6,DefenderEmpireIndex=1,
                IsFinished=false,BattleState="ContenderRoundAcknowledge"};
            v.Military.ActiveBattles=[fight,new(){BattleGuid=0,AttackerEmpireIndex=-1,DefenderEmpireIndex=-1}];
            string Read()=>EnginePanelInspector.MilitaryRosterReading(v);
            Assert(Read().Contains("Active battles involving you=1") && Read().Contains("input phases for you=0") &&
                Read().Contains("Awaiting battle control data=1"),"No input was mistaken for nonparticipation.");
            fight.DefenderEmpireIndex=3;
            Assert(Read().Contains("Active battles involving you=0"),"A marker or a foreign battle counted as your own.");
            fight.ViewerTurn=new(){EmpireIndex=1,ViewerRole="Reinforcement",OwnGroupRole="Attacker",
                OwnContenderVerified=true,BattleState=fight.BattleState};
            Assert(Read().Contains("Active battles involving you=1"),"Verified reinforcement omitted.");
            fight.IsFinished=true;
            Assert(Read().Contains("Active battles involving you=0"),"Finished battle counted as active.");
            v.UnavailableSections.Add("Domain9.Military");
            Assert(Read().Contains("unavailable"),"A failed section read became a false zero.");
        });
        run("Native integer end turn and signed UI countdown co-exist and remain distinct from null",()=>{
            var origin=new BilateralWarExhaustionDto { OtherEmpireIndex=1, TimeoutEndTurn=0, NumberOfTurnsBeforeCanProposeAgain=-75};
            var row=JsonSerializer.Deserialize<BilateralWarExhaustionDto>(JsonSerializer.Serialize(origin))!;
            Assert(row.TimeoutEndTurn==0 && row.NumberOfTurnsBeforeCanProposeAgain==-75 &&
                new BilateralWarExhaustionDto().TimeoutEndTurn==null, "Native proposal clocks coerced.");
            string b=V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs");
            Assert(b.Contains("if (boxed is int nativeInt)") && b.Contains("RelationSummaryAccess.Synchronize.Invoke") &&
                b.Contains("peer.NumberOfTurnsBeforeCanProposeAgain") && b.Contains("native.Turn == turn") &&
                b.Contains("peer.OwnerEmpireIndex!=viewer || peer.OtherEmpireIndex!=other"),"Viewer-local relation summary missing.");
            string c=V065Code("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs");
            Assert(!c.Contains("FiSandboxMajorEmpires") && c.Contains("FiMajorPonctualPollution?.GetValue(simViewer)") &&
                !c.Contains("PonctualPollution_"),"Foreign punctual pollution source or fallback label.");
        });
    }
}
