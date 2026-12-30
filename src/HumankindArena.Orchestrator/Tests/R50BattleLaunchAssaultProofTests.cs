using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    /// <summary>
    /// R50: IL-verified hardening proofs for <c>OrderBattleLaunchCityAssault</c>.
    /// Real game IL (<c>DepartmentOfBattles.ValidateOrderBattleLaunchCityAssault</c>) checks
    /// <c>BattleState == 2</c> and <c>CanEmpireLaunchSortie</c> ONLY for <c>AssaultRole == 1</c> (Defender);
    /// for <c>AssaultRole == 0</c> (Attacker), native <c>Validate*</c> omits both
    /// <c>AttackerEmpireIndex == agency.Empire.Index</c> and <c>CanEmpireLaunchAssault</c>.
    /// </summary>
    internal static void RunR50BattleLaunchAssaultProofTests(Action<string, Action> run)
    {
        static (BattleCompleteState Battle, SiegeSummaryDto Siege) MakeSiegePair(
            int viewer,
            int attacker = 1,
            int defender = 2,
            string battleState = "Siege",
            string siegeRole = "Besieger",
            bool stale = false,
            bool finished = false,
            bool? canAssault = true,
            bool? canSortie = false,
            bool? canAbandon = true,
            bool? canSurrender = false)
        {
            var battle = new BattleCompleteState
            {
                BattleGuid = 9001UL,
                BattleState = battleState,
                IsFinished = finished,
                AttackerEmpireIndex = attacker,
                DefenderEmpireIndex = defender,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = viewer,
                    BattleState = battleState,
                    ViewerRole = viewer == attacker ? "Attacker" : viewer == defender ? "Defender" : "Reinforcement",
                    OwnGroupRole = viewer == attacker ? "Attacker" : viewer == defender ? "Defender" : "Attacker",
                    OwnContenderVerified = viewer == attacker || viewer == defender,
                    CurrentTurn = 1,
                    CanContinueSiegeNow = false,
                    WantsToContinueSiege = false,
                    CanAbandonSiegeNow = canAbandon,
                    CanSurrenderNow = canSurrender
                }
            };
            var siege = new SiegeSummaryDto
            {
                SiegeGuid = 8001UL,
                BattleGuid = 9001UL,
                BesiegerEmpireIndex = attacker,
                DefenderEmpireIndex = defender,
                ViewerRole = siegeRole,
                SiegeState = "Siege",
                SiegeDataStale = stale,
                CanLaunchAssault = canAssault,
                CanLaunchSortie = canSortie,
                WaitingForBesiegerFirstAction = false
            };
            return (battle, siege);
        }

        run("R50-1: PlayerBattleOrders enforces explicit AttackerEmpireIndex, L1 Siege state, LiveSiegeLaunchAllowed, and anchor invariants", () =>
        {
            string root = TestProjectRoot;
            string bridge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"));
            string siegeMerge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs"));

            Assert(bridge.Contains("bool attacking=b.AttackerEmpireIndex==viewer;", StringComparison.Ordinal) &&
                   bridge.Contains("choice == \"assault\" && (defending || !attacking || siege.CanLaunchAssault != true)", StringComparison.Ordinal) &&
                   bridge.Contains("choice == \"abandon\" && (defending || !attacking || b.ViewerTurn.CanAbandonSiegeNow != true)", StringComparison.Ordinal) &&
                   bridge.Contains("choice == \"sortie\" && (!defending || siege.CanLaunchSortie != true)", StringComparison.Ordinal),
                "R50: PlayerBattleOrders must explicitly verify AttackerEmpireIndex == viewer and CanLaunchAssault == true for assault (native Validate* omits both).");

            Assert(bridge.Contains("CompleteHumanStateExtractor.LiveSiegeLaunchAllowed(cityAssault,facts.LiveBattle,viewer,cityAssaultSortie)!=true", StringComparison.Ordinal) &&
                   bridge.Contains("facts.SimulationBattleState!=BattlePhase.StateSiege", StringComparison.Ordinal) &&
                   bridge.Contains("facts.AttackerEmpireIndex!=b.AttackerEmpireIndex", StringComparison.Ordinal) &&
                   bridge.Contains("facts.DefenderEmpireIndex!=b.DefenderEmpireIndex", StringComparison.Ordinal) &&
                   bridge.Contains("cityAssaultSortie ? facts.DefenderEmpireIndex!=viewer : facts.AttackerEmpireIndex!=viewer", StringComparison.Ordinal),
                "R50: Current() must re-verify L1 report state, both leader indices, viewer side, and live CanEmpireLaunchAssault/Sortie right before dispatch.");

            Assert(bridge.Contains("live.AttackerTileIndex == live.DefenderTileIndex", StringComparison.Ordinal) &&
                   bridge.Contains("!attacker.IsWorldPositionValid() || !defender.IsWorldPositionValid()", StringComparison.Ordinal) &&
                   bridge.Contains("attacker.ToTileIndex() != live.AttackerTileIndex", StringComparison.Ordinal) &&
                   bridge.Contains("defender.ToTileIndex() != live.DefenderTileIndex", StringComparison.Ordinal),
                "R50: Assault/sortie anchor lookup must reject degenerate, invalid, or mismatched L1 engagement tiles even under fog.");

            Assert(bridge.Contains("string.Equals(k, \"assaultPosition\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   bridge.Contains("string.Equals(k, \"assaultDirection\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   bridge.Contains("string.Equals(k, \"assaultRole\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   !bridge.Contains("p[\"assaultPosition\"]", StringComparison.Ordinal) &&
                   !bridge.Contains("p[\"assaultDirection\"]", StringComparison.Ordinal) &&
                   !bridge.Contains("new OrderBattleInstantResolve(", StringComparison.Ordinal),
                "R50: manage_siege must reject any caller-supplied position/direction/role parameters and never construct OrderBattleInstantResolve.");

            Assert(bridge.Contains("stillCurrent: () => CityRead.Locked(Current)", StringComparison.Ordinal) &&
                   bridge.Contains("MainThreadWork.TryRun(() => CityRead.Locked(() =>", StringComparison.Ordinal) &&
                   bridge.Contains("BattlePhase.MatchesRound(b.BattleState, facts.CurrentRound, b.CurrentRound)", StringComparison.Ordinal),
                "R50: PlayerBattleOrders must retain CityRead.Locked around both anchor derivation and stillCurrent dispatch verification.");

            Assert(siegeMerge.Contains("internal static bool? LiveSiegeLaunchAllowed(SiegeSummaryDto selected,object battle,int viewer,bool sortie)", StringComparison.Ordinal) &&
                   siegeMerge.Contains("sortie ? viewer!=selected.DefenderEmpireIndex : viewer!=selected.BesiegerEmpireIndex", StringComparison.Ordinal) &&
                   siegeMerge.Contains("BattleRoundReader.MatchesBattle(battle,selected.BattleGuid)", StringComparison.Ordinal) &&
                   siegeMerge.Contains("object.ReferenceEquals(FiSiegeMergeSiegeBattle?.GetValue(siege),battle)", StringComparison.Ordinal) &&
                   siegeMerge.Contains("sortie ? MiSiegeMergeCanLaunchSortie : MiSiegeMergeCanLaunchAssault", StringComparison.Ordinal),
                "R50: SiegeDataMerge.LiveSiegeLaunchAllowed must bind the exact live L1 siege/battle pair and viewer role before calling native launch predicates.");
        });

        run("R50-2: TacticalGuard.SiegeRole and BattleActionPolicy.ForActiveSiege isolate Attacker/Defender/ThirdParty/Stale/Non-Siege", () =>
        {
            var (attBattle, attSiege) = MakeSiegePair(viewer: 1, attacker: 1, defender: 2, siegeRole: BattlePhase.ViewerRoleBesieger, canAssault: true, canSortie: false);
            Assert(TacticalGuard.SiegeRole(attSiege, attBattle, 1) == BattlePhase.ViewerRoleBesieger,
                "Besieger leader must resolve ViewerRoleBesieger.");
            var attDecision = BattleActionPolicy.ForActiveSiege(attSiege, attBattle, 1);
            Assert(attDecision.ViewerIsParticipant &&
                   attDecision.AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandAssault) &&
                   !attDecision.AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandSortie),
                "Besieger with CanLaunchAssault=true must get assault and never sortie.");

            var (attBlockedBattle, attBlockedSiege) = MakeSiegePair(viewer: 1, attacker: 1, defender: 2, siegeRole: BattlePhase.ViewerRoleBesieger, canAssault: false, canSortie: true);
            Assert(!BattleActionPolicy.ForActiveSiege(attBlockedSiege, attBlockedBattle, 1).AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandAssault),
                "Besieger with CanLaunchAssault=false must never get assault.");

            var (attNullBattle, attNullSiege) = MakeSiegePair(viewer: 1, attacker: 1, defender: 2, siegeRole: BattlePhase.ViewerRoleBesieger, canAssault: null, canSortie: false);
            Assert(!BattleActionPolicy.ForActiveSiege(attNullSiege, attNullBattle, 1).AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandAssault),
                "Besieger with unknown CanLaunchAssault=null must fail closed.");

            var (defBattle, defSiege) = MakeSiegePair(viewer: 2, attacker: 1, defender: 2, siegeRole: BattlePhase.ViewerRoleDefender, canAssault: true, canSortie: true, canSurrender: true);
            Assert(TacticalGuard.SiegeRole(defSiege, defBattle, 2) == BattlePhase.ViewerRoleDefender,
                "Defender leader must resolve ViewerRoleDefender.");
            var defDecision = BattleActionPolicy.ForActiveSiege(defSiege, defBattle, 2);
            Assert(defDecision.AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandSortie) &&
                   !defDecision.AllowedSiegeCommands.Contains(BattleActionPolicy.SiegeCommandAssault),
                "Defender must never receive assault even if CanLaunchAssault is stale-true.");

            var (thirdBattle, thirdSiege) = MakeSiegePair(viewer: 3, attacker: 1, defender: 2, siegeRole: BattleActionPolicy.ViewerRoleThirdPartyVisible, canAssault: true, canSortie: true);
            Assert(TacticalGuard.SiegeRole(thirdSiege, thirdBattle, 3) == null &&
                   BattleActionPolicy.ForActiveSiege(thirdSiege, thirdBattle, 3).AllowedSiegeCommands.Count == 0,
                "Third-party/reinforcing seat must never receive SiegeRole or assault/sortie authority.");

            var (spoofBattle, spoofSiege) = MakeSiegePair(viewer: 3, attacker: 1, defender: 2, siegeRole: BattlePhase.ViewerRoleBesieger, canAssault: true, canSortie: false);
            Assert(TacticalGuard.SiegeRole(spoofSiege, spoofBattle, 3) == null,
                "Spoofed Besieger role where AttackerEmpireIndex != viewer must fail closed.");

            var (staleBattle, staleSiege) = MakeSiegePair(viewer: 1, stale: true);
            Assert(TacticalGuard.SiegeRole(staleSiege, staleBattle, 1) == null,
                "Stale siege row must fail closed.");

            var (wrongStateBattle, wrongStateSiege) = MakeSiegePair(viewer: 1, battleState: "Deployment");
            Assert(TacticalGuard.SiegeRole(wrongStateSiege, wrongStateBattle, 1) == null,
                "Non-Siege battle state must fail closed (mirrors IL BattleState == 2 check).");

            var (finishedBattle, finishedSiege) = MakeSiegePair(viewer: 1, finished: true);
            Assert(TacticalGuard.SiegeRole(finishedSiege, finishedBattle, 1) == null,
                "Finished siege battle must fail closed.");
        });

        run("R50-3: Modified Bridge siege files stay strictly <= 950 lines", () =>
        {
            string root = TestProjectRoot;
            string[] files =
            {
                "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs",
                "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs",
                "src/HumankindArena.Orchestrator/Tests/R50BattleLaunchAssaultProofTests.cs"
            };
            foreach (string rel in files)
            {
                int lines = File.ReadAllLines(Path.Combine(root, rel)).Length;
                Assert(lines <= 950, $"{rel} exceeded 950-line budget ({lines} lines).");
            }
        });
    }
}
