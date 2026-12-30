#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Filter the source row before copying its payload. The Bridge passes a native reference,
    /// the offline probes pass contract data with the same ownership and visibility inputs.
    /// No callback may consult a different seat to fill a missing result.
    /// </summary>
    public static class SeatReadProjection
    {
        private static bool Bound(TurnMetaAndVictoryState meta, int viewer) =>
            meta != null && viewer >= 0 && viewer < meta.NumberOfMajorEmpires && meta.EmpireIndex == viewer;

        public static T Embassy<T>(TurnMetaAndVictoryState meta, int viewer, int slot, int owner,
            int peer, bool known, T row) where T : class =>
            Bound(meta, viewer) && slot < meta.NumberOfMajorEmpires &&
            DiplomaticViewerRules.BoundContact(viewer, slot, owner, peer, known) ? row : null;

        // The AI settlement list can still contain a city lost in this frame.
        // The extractor additionally checks its live controller and identity before and after reading.
        public static T OwnSettlement<T>(TurnMetaAndVictoryState meta, int viewer, int? owner, T row)
            where T : class => Bound(meta, viewer) && owner == viewer ? row : null;

        // A live hex alone cannot expose a stealth unit. Unknown detection is not a sighting.
        public static T DetectedArmy<T>(TurnMetaAndVictoryState meta, int viewer, int rosterOwner,
            int entityOwner, bool live, bool? invisible, T row) where T : class =>
            Bound(meta, viewer) && rosterOwner >= 0 && rosterOwner != viewer && rosterOwner == entityOwner &&
            live && invisible == false ? row : null;

        // Reject ambiguous matches. The Bridge still independently verifies EmpireBits against
        // the indexed simulation table before reading the treasury, tech tree or civic choices.
        public static T Major<T>(IEnumerable<T> majors, int viewer, Func<T, int> empireIndex) where T : class
        {
            if (majors == null || viewer < 0 || viewer >= 32 || empireIndex == null) return null;
            T selected = null;
            foreach (T row in majors)
            {
                if (row == null || empireIndex(row) != viewer) continue;
                if (selected != null) return null;
                selected = row;
            }
            return selected;
        }

        // Only one reader can run. In particular a missing player row must never cause a read
        // of the observer cache. Check the active load after acquisition, including cache hits.
        public static EmpireCompleteHumanView HumanView(int viewer, bool observerOnly,
            Func<EmpireCompleteHumanView> readPlayer, Func<EmpireCompleteHumanView> readObserver,
            Func<string, bool> matchesLoad)
        {
            if (viewer < 0 || matchesLoad == null) return null;
            var read = observerOnly ? readObserver : readPlayer;
            var view = read?.Invoke();
            if (view?.Meta == null || view.Meta.EmpireIndex != viewer ||
                string.IsNullOrWhiteSpace(view.Meta.LoadId) || !matchesLoad(view.Meta.LoadId)) return null;
            return view;
        }

        public static bool ValidProposalTurn(int proposedTurn, int currentTurn) =>
            proposedTurn >= 0 && proposedTurn <= currentTurn;

        public static bool PendingBilateral(TurnMetaAndVictoryState meta, int peer,
            int initiator, int signer, int currentTurn) =>
            meta != null && Bound(meta, meta.EmpireIndex) && currentTurn == meta.Turn &&
            DiplomaticViewerRules.KnowsMajor(meta, peer) &&
            DiplomaticViewerRules.IsBilateralProposal(meta.EmpireIndex, peer, initiator, signer);
    }
}
