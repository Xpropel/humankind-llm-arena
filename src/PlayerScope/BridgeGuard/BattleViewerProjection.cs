#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleViewerProjection
    {
        /// <summary>Keep visible cells only. The game reuses the remaining space in each buffer.</summary>
        public static List<int> VisibleDeploymentArea(IList<int> tiles, int count, int worldSize, Func<int, bool> visible)
        {
            if (tiles == null || count < 0 || count > tiles.Count || worldSize <= 0 || visible == null) return null;
            var result = new List<int>();
            var seen = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int tile = tiles[i];
                if (tile >= 0 && tile < worldSize && seen.Add(tile) && visible(tile)) result.Add(tile);
            }
            return result;
        }

        // RefreshRetreatActions hides the choice once this contender has
        // confirmed, except during a tactical round. The native retreat
        // validator alone does not test the previous confirmation.
        public static bool RetreatVisible(BattleCompleteState b,int seat)
        {
            if (seat<0 || b==null || b.BattleGuid==0 || b.IsFinished ||
                (seat!=b.AttackerEmpireIndex && seat!=b.DefenderEmpireIndex) ||
                (b.ViewerTurn!=null && (b.ViewerTurn.EmpireIndex!=seat ||
                    b.ViewerTurn.BattleState!=b.BattleState || b.ViewerTurn.OwnContenderVerified==false)))return false;
            if (b.BattleState==BattlePhase.StateContenderRound)return true;
            if (b.BattleState!=BattlePhase.StateConfirmation)return false;
            bool? strategic=seat==b.AttackerEmpireIndex ? b.AttackerConfirmationReady : b.DefenderConfirmationReady;
            return strategic!=true && b.ViewerTurn?.OwnConfirmationReady!=true && TacticalGuard.Confirmation(b,seat)==false;
        }

        // The ordinary instant button submits only this participant's preference.
        // The native order validator does not check the scenario flag in the
        // participant report. Never use the all-empires debug shortcut.
        private static bool InstantInput(BattleViewerTurnDto turn,int seat) =>
            seat>=0 && turn!=null && turn.EmpireIndex==seat &&
            !turn.RequireManualBattles && turn.BattleState==BattlePhase.StateConfirmation &&
            turn.OwnContenderVerified==true && turn.OwnConfirmationReady==false &&
            turn.CanRequestInstantResolveNow==true &&
            (turn.OwnGroupRole=="Attacker" || turn.OwnGroupRole=="Defender");

        public static bool InstantPreferenceVisible(BattleCompleteState b,int seat)
        {
            if (b==null || b.BattleGuid==0 || b.IsFinished || b.BattleState!=BattlePhase.StateConfirmation ||
                !InstantInput(b.ViewerTurn,seat) || !TacticalGuard.Participant(b,seat) || b.CanHumanInstantResolve!=true ||
                b.Report!=null && (!b.Report.Available || b.Report.CanHumanInstantResolve!=true))return false;
            var t=b.ViewerTurn;
            if (b.AttackerEmpireIndex==seat)
                return b.DefenderEmpireIndex!=seat && b.AttackerConfirmationReady!=true && t.ViewerRole=="Attacker";
            if (b.DefenderEmpireIndex==seat)
                return b.DefenderConfirmationReady!=true && t.ViewerRole=="Defender";
            // Reinforcements vote on their own behalf, never on a leader's behalf.
            return TacticalGuard.VerifiedReinforcement(b,seat);
        }

        // At dispatch the live contender has not been decorated with ViewerRole.
        // Compare the original group and the selected seat, including in a sortie.
        public static bool CurrentInstantPreference(BattleCompleteState b,int seat,BattleViewerTurnDto current,
            bool hasReport,bool? reportAllows,bool nativeHuman) =>
            InstantPreferenceVisible(b,seat) && InstantInput(current,seat) &&
            (nativeHuman || current.PlayerControlEnabled && b.ViewerTurn.PlayerControlEnabled) &&
            current.OwnGroupRole==b.ViewerTurn.OwnGroupRole && current.CurrentTurn==b.ViewerTurn.CurrentTurn &&
            (hasReport ? reportAllows==true : b.Report==null && !reportAllows.HasValue);

        public static bool SameRetreatWindow(BattleCompleteState before,BattleCompleteState after,int seat) =>
            RetreatVisible(before,seat) && RetreatVisible(after,seat) && before.BattleGuid==after.BattleGuid &&
            before.AttackerEmpireIndex==after.AttackerEmpireIndex && before.DefenderEmpireIndex==after.DefenderEmpireIndex &&
            before.BattleState==after.BattleState && before.CurrentRound==after.CurrentRound &&
            before.ViewerTurn?.CurrentTurn==after.ViewerTurn?.CurrentTurn &&
            before.EmpirePlayingIndex==after.EmpirePlayingIndex;

        /// <summary>Attach only the acting seat's current native verdicts. Missing readings remain unknown.</summary>
        public static void BindWithdrawalOptions(BattleCompleteState battle, int viewer, bool? retreat, bool? surrender)
        {
            var turn = battle?.ViewerTurn;
            if (turn == null) return;
            bool authorized = viewer >= 0 && turn.EmpireIndex == viewer && battle.BattleGuid != 0 &&
                !battle.IsFinished && !string.IsNullOrEmpty(turn.BattleState) && turn.BattleState == battle.BattleState &&
                (battle.AttackerEmpireIndex == viewer || battle.DefenderEmpireIndex == viewer);
            turn.CanRetreatNow = authorized && (retreat!=true || RetreatVisible(battle,viewer)) ? retreat : null;
            turn.CanSurrenderNow = authorized ? surrender : null;
        }
    }
}
