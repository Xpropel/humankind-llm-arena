using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBattleResultHistoryTests(Action<string,Action> Run)
    {
        RetainedBattleResult Report(int seat=1)=>new()
        {
            GameId="unit-test",LoadId="current",ViewerEmpireIndex=seat,NotificationId=0,
            ObservedAtTurn=126,ObservedAtFrame=330,BattleGuid=99,OwnGroupRole="Defender",GroupResult="Defeat",
            VictoryType="Extermination",NumberOfRounds=0,WasSiege=true,WasAmbush=false,NumberOfOwnUnits=1,
            OwnUnits=[new(){EmpireIndex=seat,UnitGuid=44,HealthRatioBefore=0.75m,HealthRatioAfter=0,IsDead=true}]
        };
        EmpireCompleteHumanView Result(int seat=1)
        {
            var v=TacticalView(seat);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Military.ActiveBattles.Clear();
            return v;
        }
        string Panel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"military","battle:99");
        Run("An expired own notification is available once across the turn and never becomes an acknowledgment",()=>
        {
            var ledger=new BattleResultHistory();
            var v=Result(0);
            var source=Report(0);
            ledger.Observe("unit-test","current",0,126,330,[source]);
            source.OwnUnits[0].EmpireIndex=2;
            v.Military.RetainedBattleResults=ledger.Read(v.Meta,v.Meta.LoadId);
            var panel=Panel(v);
            Assert(BattleResultHistory.Safe(v) && panel.Contains("Defeat") && panel.Contains("your losses=1/1") &&
                panel.Contains("observed at T126 frame 330") && panel.Contains("0.75 → 0") &&
                panel.Contains("rounds=0") && v.Military.ReportAcknowledgements.Count==0 &&
                v.EventsAndNotifications.RecentNotifications.Count==0 && !ParticipantAftermath.Recent(v).Any(),panel);
            v.Military.RetainedBattleResults.Single().OwnUnits[0].EmpireIndex=2;
            Assert(!BattleResultHistory.Safe(v) && !Panel(v).Contains("Defeat"),"Foreign roster accepted.");
            Assert(ledger.Read(v.Meta,v.Meta.LoadId).Single().OwnUnits[0].EmpireIndex==0,"Cache retained a mutable wire object.");
        });

        Run("PinReview283: a captured withdrawal can be read next turn without recreating a pending pin",()=>
        {
            var v=Result(0);
            var row=Report(0);
            row.VictoryType="Retreat";row.WasSiege=false;
            row.OwnUnits[0].HealthRatioAfter=0.75m;row.OwnUnits[0].IsDead=false;
            Assert(!BattlePin.ShouldRetainNotification(0,BattlePin.StatusDismissed,0,0,true,false),
                "A dismissed notification must not be kept as a pending pin.");
            // The synthetic history starts at the output of the cleanup projection.
            // No acknowledgment ticket or assumed next request populates it.
            var ledger=new BattleResultHistory();
            ledger.Observe("unit-test","current",0,126,330,[row]);
            v.Military.RetainedBattleResults=ledger.Read(v.Meta,v.Meta.LoadId);
            string detail=Panel(v);
            Assert(BattleResultHistory.Safe(v) && detail.Contains("Defeat (Retreat)") &&
                detail.Contains("your losses=0/1") && detail.Contains("Source=ArchivedAftermath") &&
                detail.Contains("AckPin=not_pending_in_current_view") && !PlayerMissionReports.Pending(v).Any() &&
                !detail.Contains("acknowledge_report(") && !detail.Contains("battle_command("),detail);
            v.Meta.Turn++;
            Assert(ledger.Read(v.Meta,v.Meta.LoadId).Count==0 && !Panel(v).Contains("Defeat (Retreat)"),
                "An old defense resurfaced outside the one-turn archive.");
        });

        Run("Battle history excludes another seat, loaded save, game, future frame and expired turn",()=>
        {
            var ledger=new BattleResultHistory();
            ledger.Observe("unit-test","current",1,126,330,[Report()]);
            var m=Result().Meta;
            int Read()=>ledger.Read(m,m.LoadId).Count;
            Assert(Read()==1,"Missing own notice.");
            m.EmpireIndex=2;Assert(Read()==0,"Seat leak.");
            m.EmpireIndex=1;m.GameId="other";Assert(Read()==0,"Game leak.");
            m.GameId="unit-test";m.LoadId="reload";Assert(Read()==0,"Same-turn save leak.");
            m.LoadId="current";m.SandboxFrame=329;Assert(Read()==0,"Future notice.");
            m.SandboxFrame=332;m.Turn=126;Assert(Read()==0,"Native event double counted.");
            m.Turn=128;Assert(Read()==0,"Stale notice.");
        });

        Run("Closed siege history preserves native ambiguity, never infers a verdict or fills losses",()=>
        {
            var v=Result();
            var row=Report();
            row.VictoryType="None";row.GroupResult="Draw";row.OwnUnits=null;
            v.Military.RetainedBattleResults.Add(row);
            string text=Panel(v);
            Assert(text.Contains("outcome unconfirmed (native Draw, None)") && text.Contains("losses=unknown/1"),text);
            v.Military.ActiveBattles.Add(TacticalView().Military.ActiveBattles.Single());
            Assert(!BattleResultHistory.Safe(v) && !Panel(v).Contains("outcome unconfirmed"),"Overrode a current battle.");
            v.Military.ActiveBattles.Clear();row.LoadId="other";
            Assert(!BattleResultHistory.Safe(v) && !Panel(v).Contains("Draw"),"Stale replay escaped the UI.");
        });

        Run("Ambiguous and malformed participant reports cannot produce battle history",()=>
        {
            var v=Result();
            int Count(params RetainedBattleResult[] rows)
            {
                var ledger=new BattleResultHistory();
                ledger.Observe("unit-test","current",1,126,330,rows.ToList());
                return ledger.Read(v.Meta,v.Meta.LoadId).Count;
            }
            var b=Report();b.NotificationId=1;
            Assert(Count(Report(),b)==0,"Duplicate battle id.");
            b.BattleGuid=100;b.NotificationId=0;Assert(Count(Report(),b)==0,"Duplicate notification id.");
            b.OwnUnits[0].EmpireIndex=2;Assert(Count(b)==0,"Unrelated battle participant.");
            b=Report();b.OwnUnits[0].IsDead=false;Assert(Count(b)==0,"Conflicting native health and death flags.");
            b=Report();b.WasAmbush=null;Assert(Count(b)==0,"Missing boolean became false.");
            b=Report();b.NumberOfRounds=null;Assert(Count(b)==0,"Unknown round became zero.");
            b=Report();b.OwnUnits.Add(b.OwnUnits[0]);b.NumberOfOwnUnits=2;Assert(Count(b)==0,"Duplicate casualty.");
        });
    }
}
