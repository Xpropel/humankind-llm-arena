#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Only a previously published, still addressable input of this same human
    // participant can qualify. The host rechecks the simulation for every poll.
    public static class ManualBattleWindow
    {
        public static bool Published(EmpireCompleteHumanView view,BattleCompleteState b,int seat,
            string game,string load,int turn)
        {
            var meta=view?.Meta;
            var t=b?.ViewerTurn;
            if (seat<0 || turn<0 || string.IsNullOrEmpty(game) || string.IsNullOrEmpty(load) ||
                meta==null || meta.EmpireIndex!=seat || meta.GameId!=game || meta.LoadId!=load ||
                meta.Turn!=turn || meta.SandboxFrame<0 || !meta.IsAlive || view.UnavailableSections==null ||
                view.UnavailableSections.Any(s=>s=="Domain9.Military" || s=="Domain1.Meta" || s=="Map.ViewerIdentity") ||
                t==null || b.BattleGuid==0 || b.IsFinished || !TacticalGuard.Participant(b,seat) ||
                !ReferenceEquals(TacticalGuard.Find(view,b.BattleGuid),b) ||
                !t.RequireManualBattles || !t.PlayerControlEnabled || t.OwnContenderVerified!=true ||
                t.EmpireIndex!=seat || t.CurrentTurn<0 || t.ForceAIControl!=false ||
                (t.OwnGroupRole!="Attacker" && t.OwnGroupRole!="Defender") || t.BattleState!=b.BattleState ||
                !BattlePhase.MatchesRound(b.BattleState,b.CurrentRound,b.CurrentRound))return false;
            return b.BattleState==BattlePhase.StateConfirmation
                ? t.OwnConfirmationReady==false && t.CanConfirmNow==true
                : TacticalGuard.InputBound(b,seat);
        }

        // A cached button cannot extend the wait after input. The native
        // eligibility check is additional to the exact seat and phase binding.
        public static bool Current(BattleCompleteState b,int seat,ulong battleId,string phase,
            int? turn,int? round,bool? finished,int? contender,string group,bool? forceAI,
            bool? confirmationReady,bool? deploymentReady,int? playing,bool? allowed)
        {
            var t=b?.ViewerTurn;
            if (seat<0 || t==null || t.EmpireIndex!=seat || !t.RequireManualBattles ||
                !t.PlayerControlEnabled || t.OwnContenderVerified!=true || !TacticalGuard.Participant(b,seat) ||
                t.ForceAIControl!=false || forceAI!=false || b.IsFinished || finished!=false ||
                battleId==0 || b.BattleGuid!=battleId || t.CurrentTurn<0 || turn!=t.CurrentTurn ||
                t.BattleState!=phase || phase!=b.BattleState || !BattlePhase.MatchesRound(phase,round,b.CurrentRound) ||
                contender!=seat || (group!="Attacker" && group!="Defender") || t.OwnGroupRole!=group || allowed!=true)
                return false;
            if (phase==BattlePhase.StateConfirmation)
                return t.CanConfirmNow==true && t.OwnConfirmationReady==false && confirmationReady==false;
            if (phase==BattlePhase.StateDeployment)
                return t.DeploymentReady==false && deploymentReady==false;
            return phase==BattlePhase.StateContenderRound && b.EmpirePlayingIndex==seat && playing==seat;
        }

        // Pure simulation-thread predicate for live battles in Sandbox.BattleRepository.
        // Emits no DTO, no foreign state, and no order; covers all actionable combat phases.
        public static bool LiveActionable(int seat,ulong battleId,string phase,bool? finished,
            int? contender,bool? forceAI,bool? confirmationReady,bool? deploymentReady,
            bool isEmpirePlaying,bool? hasEmpireAcknowledged,bool? allowed)
        {
            if (seat<0 || battleId==0 || finished!=false || contender!=seat || forceAI!=false)
                return false;
            if (phase==BattlePhase.StateConfirmation)
                return confirmationReady==false && allowed==true;
            if (phase==BattlePhase.StateDeployment)
                return deploymentReady==false && allowed==true;
            if (phase==BattlePhase.StateContenderRound)
                return isEmpirePlaying && allowed==true;
            if (phase==BattlePhase.StateResult || phase==BattlePhase.StateResultAcknowledge)
                return hasEmpireAcknowledged==false && allowed!=false;
            return false;
        }

        // IL-verified (SR01b_battle_force_ai_confirm.il.txt): BattleBrain::Run in BattleState.Confirmation (3)
        // checks only IsEmpireControlledByHuman[emp] and never reads ForceAIControl. Published/Current/LiveActionable
        // keep forceAI==false for the manual-battle wait shim; use these helpers to detect Confirmation states that
        // still require an explicit human confirm/instant/retreat even after ForceAIControl=true.
        public static bool ConfirmationNeedsHumanEvenWithAi(string phase,bool? finished,int? contender,
            int seat,bool? confirmationReady,bool? allowed,bool? forceAI) =>
            seat>=0 && phase==BattlePhase.StateConfirmation && finished==false && contender==seat &&
            confirmationReady==false && allowed!=false && (forceAI==false || forceAI==true);

        public static bool ConfirmationRequiresHuman(BattleCompleteState b,int seat)
        {
            var t=b?.ViewerTurn;
            if (seat<0 || b==null || t==null || b.IsFinished || b.BattleGuid==0 ||
                b.BattleState!=BattlePhase.StateConfirmation || t.BattleState!=BattlePhase.StateConfirmation ||
                t.EmpireIndex!=seat || !TacticalGuard.Participant(b,seat) || t.OwnContenderVerified==false)
                return false;
            return TacticalGuard.Confirmation(b,seat)==false &&
                (t.CanConfirmNow==true || t.CanRequestInstantResolveNow==true || t.CanRetreatNow==true);
        }
    }
}
