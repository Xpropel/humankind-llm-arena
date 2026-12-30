using System;
using System.Collections.Generic;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round20Block1ReconcilerTests
{
    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    public static void Register(Action<string, Action> run)
    {
        run("R20-BLOCK1: BattleNotificationSlotReconciler post-projection ViewerBattleId & NotificationReadout Striker/Contestant empire labels", () =>
        {
            var reconView = new EmpireCompleteHumanView();
            reconView.Meta.GameId = "g-r20-block1";
            reconView.Meta.LoadId = "l-r20-block1";
            reconView.Meta.EmpireIndex = 1;
            reconView.Meta.Turn = 42;
            reconView.Meta.WorldWidth = 10;
            reconView.Meta.WorldHeight = 10;
            reconView.Meta.NumberOfMajorEmpires = 4;
            reconView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 0, IsAlive = true });
            reconView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 1, IsAlive = true, IsSelf = true });
            reconView.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2, IsAlive = true });
            reconView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 23,
                Column = 3,
                Row = 2,
                VisibilityState = "LiveVisible"
            });

            // Hidden foreign battle (native slot 0) — removed by BattlefieldVisibility.Project
            reconView.Military.ActiveBattles.Add(new()
            {
                BattleGuid = 9001UL,
                NativeBattleIndex = 0,
                BattleTileIndex = 77,
                BattleColumn = 7,
                BattleRow = 7,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 3,
                BattleState = "Deployment"
            });

            // Visible battle where viewer (E1) is an ally reinforcement candidate (native slot 1 -> projected ViewerBattleSlot 0)
            reconView.Military.ActiveBattles.Add(new()
            {
                BattleGuid = 9002UL,
                NativeBattleIndex = 1,
                BattleTileIndex = 23,
                BattleColumn = 3,
                BattleRow = 2,
                ArenaSize = -1,
                AttackerEmpireIndex = -1,
                DefenderEmpireIndex = -1,
                EmpirePlayingIndex = -1,
                BattleState = "Deployment",
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 1,
                    ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnContenderVerified = false,
                    OwnGroupRole = "Attacker",
                    BattleState = "Deployment",
                    CurrentTurn = -1
                }
            });

            var noticeVisibleComplete = new TurnNotificationDto { Category = "ThirdPartyReinforcementOpportunity", PayloadComplete = false };
            var noticeVisibleUnmetAlly = new TurnNotificationDto { Category = "ThirdPartyReinforcementJoined", PayloadComplete = false };
            var noticeHiddenBattle = new TurnNotificationDto { Category = "ThirdPartyReinforcementOpportunity", PayloadComplete = false };
            var pending = new Dictionary<TurnNotificationDto, PendingBattleSlotNotice>
            {
                [noticeVisibleComplete] = new PendingBattleSlotNotice { BattleGuid = 9002UL, OtherFieldsComplete = true },
                [noticeVisibleUnmetAlly] = new PendingBattleSlotNotice { BattleGuid = 9002UL, OtherFieldsComplete = false },
                [noticeHiddenBattle] = new PendingBattleSlotNotice { BattleGuid = 9001UL, OtherFieldsComplete = true }
            };

            BattlefieldVisibility.Project(reconView);
            BattleNotificationSlotReconciler.Reconcile(reconView, pending);

            Assert(reconView.Military.ActiveBattles.Count == 1 && reconView.Military.ActiveBattles[0].ViewerBattleSlot == 0,
                "Expected hidden battle dropped and visible AllyReinforcementCandidate battle renumbered to ViewerBattleSlot=0.");
            Assert(noticeVisibleComplete.PayloadComplete == true &&
                   noticeVisibleComplete.Payload != null &&
                   noticeVisibleComplete.Payload.TryGetValue("ViewerBattleId", out object? slotObj) &&
                   slotObj != null && Convert.ToInt32(slotObj) == 0 &&
                   noticeVisibleComplete.Fields != null && noticeVisibleComplete.Fields["ViewerBattleId"] == "0",
                "Visible battle notice with complete other fields must receive post-projection ViewerBattleId=0 and restore PayloadComplete=true.");
            Assert(noticeVisibleUnmetAlly.PayloadComplete == false &&
                   noticeVisibleUnmetAlly.Fields != null && noticeVisibleUnmetAlly.Fields["ViewerBattleId"] == "0",
                "Visible battle notice with unmet ally (OtherFieldsComplete=false) must emit ViewerBattleId=0 while keeping PayloadComplete=false.");
            Assert(noticeHiddenBattle.PayloadComplete == false &&
                   (noticeHiddenBattle.Payload == null || !noticeHiddenBattle.Payload.ContainsKey("ViewerBattleId")) &&
                   (noticeHiddenBattle.Fields == null || !noticeHiddenBattle.Fields.ContainsKey("ViewerBattleId")),
                "Hidden battle notice must omit ViewerBattleId and stay PayloadComplete=false.");

            // NotificationReadout polish: StrikerEmpireIndex & ContestantEmpireIndex resolve empire labels via InspectPanel
            reconView.Diplomacy.MajorRelations.Add(new()
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                IsFullyKnown = true,
                OtherPersonaName = "Hittites"
            });
            reconView.EventsAndNotifications.RecentNotifications.Add(new()
            {
                Category = "BombardmentSuffered",
                ViewerEmpireIndex = 1,
                Turn = 42,
                FirstSeenTurn = 42,
                ObservedAtTurn = 42,
                PayloadComplete = true,
                Fields = new Dictionary<string, string> { ["StrikerEmpireIndex"] = "2" }
            });
            reconView.EventsAndNotifications.RecentNotifications.Add(new()
            {
                Category = "CultureConversionStarted",
                ViewerEmpireIndex = 1,
                Turn = 42,
                FirstSeenTurn = 42,
                ObservedAtTurn = 42,
                PayloadComplete = true,
                Fields = new Dictionary<string, string> { ["TerritoryIndex"] = "5", ["ContestantEmpireIndex"] = "2" }
            });
            string notifPanel = EnginePanelInspector.InspectPanel(reconView, "notifications", null);
            Assert(notifPanel.Contains("StrikerEmpire=E2", StringComparison.Ordinal) &&
                   notifPanel.Contains("ContestantEmpire=E2", StringComparison.Ordinal),
                $"NotificationReadout must resolve empire labels for StrikerEmpireIndex and ContestantEmpireIndex:\n{notifPanel}");
        });
    }
}
