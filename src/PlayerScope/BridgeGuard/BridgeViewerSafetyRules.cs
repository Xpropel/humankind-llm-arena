#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    /// <summary>
    /// Pure, stateless fairness helpers shared by the Bridge extractors / order executor and the offline
    /// unit tests. Identical inputs always produce identical outputs for every viewer empire index
    /// (four-empire symmetry): no hidden state, no I/O, no game-engine dependency.
    /// </summary>
    public static class BridgeViewerSafetyRules
    {
        /// <summary>
        /// Army private stats (upkeep, experience, stealth, upgrade / go-to plans, overtime actions, ...)
        /// are exposed only for the viewer's own armies; every foreign army is desensitized.
        /// </summary>
        public static bool CanExposeForeignArmyPrivateStats(bool isOwnArmy)
        {
            return isOwnArmy;
        }

        /// <summary>
        /// Fail-closed deposit visibility: a deposit is visible only when the resource has appeared for
        /// the viewer AND the viewer's empire ledger actually contains the resource. Unresolved ledger
        /// lookups must be passed as false so a missing entry can never silently reveal a deposit.
        /// </summary>
        public static bool IsDepositResourceVisible(bool resourceAppeared, bool resourceFoundInEmpireLedger)
        {
            return resourceFoundInEmpireLedger && resourceAppeared;
        }

        /// <summary>
        /// Own-only order guard: only entities whose resolved owner is exactly the viewer empire may be
        /// targeted by own-only actions. Unknown owners (negative sentinel index / unresolvable GUID) and
        /// foreign owners always return false.
        /// </summary>
        public static bool IsEntityOwnedByViewer(int viewerEmpireIndex, int? entityOwnerEmpireIndex)
        {
            if (viewerEmpireIndex < 0) return false;
            if (entityOwnerEmpireIndex < 0) return false;
            return viewerEmpireIndex == entityOwnerEmpireIndex;
        }

        /// <summary>
        /// Length of the explored prefix of a route, in the range 0..stepExplored.Count. The first
        /// unexplored step truncates the result; null / empty input returns 0.
        /// </summary>
        public static int CountExploredRoutePrefix(IReadOnlyList<bool> stepExplored)
        {
            if (stepExplored == null) return 0;
            int count = stepExplored.Count;
            for (int i = 0; i < count; i++)
            {
                if (!stepExplored[i]) return i;
            }
            return count;
        }

        /// <summary>
        /// Classifies an order outcome using the Batch 1 three-state truth table:
        /// <list type="bullet">
        /// <item><c>Succeeded &amp;&amp; stateDiffConfirmed</c> =&gt; <see cref="OrderOutcomeKind.Applied"/></item>
        /// <item><c>OrderResponse</c> contains "Timeout" (any casing) =&gt; <c>stateDiffConfirmed ? Applied : PendingOrUnverified</c>;
        /// a Timeout is never classified as <see cref="OrderOutcomeKind.Failed"/></item>
        /// <item><c>Succeeded &amp;&amp; !stateDiffConfirmed</c> =&gt; <see cref="OrderOutcomeKind.PendingOrUnverified"/></item>
        /// <item>everything else (Invalid / Rejected / Exception / NullTicket / null response) =&gt; <see cref="OrderOutcomeKind.Failed"/></item>
        /// </list>
        /// </summary>
        public static OrderOutcomeKind ClassifyOrderOutcome(string orderResponse, bool succeeded, bool stateDiffConfirmed)
        {
            if (succeeded && stateDiffConfirmed) return OrderOutcomeKind.Applied;
            if (ContainsTimeout(orderResponse)) return stateDiffConfirmed ? OrderOutcomeKind.Applied : OrderOutcomeKind.PendingOrUnverified;
            if (succeeded) return OrderOutcomeKind.PendingOrUnverified;
            return OrderOutcomeKind.Failed;
        }

        private static bool ContainsTimeout(string orderResponse)
        {
            return !string.IsNullOrEmpty(orderResponse)
                && orderResponse.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---------------------------------------------------------------------------------------------
        // Batch 2 (P0-B) pure fairness rules (shared by Bridge extractors, order previews and offline tests).
        // ---------------------------------------------------------------------------------------------

        /// <summary>
        /// Classifies a siege for the viewer: "Besieger" / "Defender" get full fields; a third party gets
        /// "ThirdPartyVisible" only when the siege tile is currently visible to the viewer. An invisible
        /// third-party siege returns "" (empty string) and the caller MUST drop the whole row — including
        /// any count, so "sieges under the fog" are never revealed.
        /// </summary>
        public static string ResolveSiegeViewerRole(bool viewerIsBesieger, bool viewerIsDefender, bool siegeTileVisibleToViewer)
        {
            if (viewerIsBesieger) return BattlePhase.ViewerRoleBesieger;
            if (viewerIsDefender) return BattlePhase.ViewerRoleDefender;
            return siegeTileVisibleToViewer ? BattlePhase.ViewerRoleThirdPartyVisible : string.Empty;
        }

        /// <summary>
        /// Full siege fields (works/fatigue/CanLaunch*/strengths/failure flags) are participant-only.
        /// Third-party-visible rows must expose only the public summary fields.
        /// </summary>
        public static bool CanExposeSiegeFullFields(string viewerRole)
        {
            return string.Equals(viewerRole, BattlePhase.ViewerRoleBesieger, StringComparison.Ordinal)
                || string.Equals(viewerRole, BattlePhase.ViewerRoleDefender, StringComparison.Ordinal);
        }

        /// <summary>
        /// A battle-preview unit is emitted only when it is the viewer's own unit, or when its tile is
        /// visible AND its army is not invisible/stealthed to the viewer. Negative/unknown inputs are
        /// fail-closed (false).
        /// </summary>
        public static bool ShouldExposeBattlePreviewUnit(bool isViewerOwnUnit, bool tileVisibleToViewer, bool armyInvisibleToViewer)
        {
            if (isViewerOwnUnit) return true;
            return tileVisibleToViewer && !armyInvisibleToViewer;
        }

        /// <summary>
        /// Same gate for a battle-preview army reference (reinforcements / potential third parties):
        /// viewer-owned armies always pass; foreign armies only when visible and not invisible.
        /// </summary>
        public static bool ShouldExposeBattlePreviewArmy(bool isViewerOwnArmy, bool tileVisibleToViewer, bool armyInvisibleToViewer)
        {
            return ShouldExposeBattlePreviewUnit(isViewerOwnArmy, tileVisibleToViewer, armyInvisibleToViewer);
        }

        /// <summary>
        /// Final end-game rankings / Final Fame may only be emitted when the engine status is exactly
        /// "EndGame". NotEnded / LastTurn / "" (unknown) all return false — no early outcome leak.
        /// </summary>
        public static bool CanExposeFinalRankings(string endGameStatus)
        {
            return string.Equals(endGameStatus, "EndGame", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// <c>EndGameConditionStates</c> is the engine activation switch (enabled rules), never a progress
        /// or "met" indicator. This helper exists so callers express that intent in code.
        /// </summary>
        public static bool IsEndGameConditionEnabled(bool activationSwitch)
        {
            return activationSwitch;
        }
    }
}
