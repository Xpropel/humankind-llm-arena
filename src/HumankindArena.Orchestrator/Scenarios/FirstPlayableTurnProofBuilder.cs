using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class FirstPlayableTurnProofBuilder
{
    internal static FirstPlayableTurnProofDto Build(
        GameOverviewDto game,
        TurnBarrierStatusDto? authority,
        IReadOnlyDictionary<int, EmpireCompleteHumanView> views,
        IReadOnlyCollection<int> seats,
        string preparationId)
    {
        var preArm = authority?.PreArmProof;
        var preArmBySeat = preArm?.Seats?
            .Where(s => s != null)
            .GroupBy(s => s.Seat)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single());
        var orderedSeats = seats.OrderBy(s => s).ToArray();
        var proof = new FirstPlayableTurnProofDto
        {
            Schema = 1,
            // Keep the native identifier. A receipt cannot repair a missing or mismatched pre-arm event.
            PreparationId = preArm?.PreparationId ?? string.Empty,
            TargetTurn = preArm?.TargetTurn,
            FirstObservedSandboxTurn = preArm?.FirstObservedSandboxTurn,
            PreArmedBeforeTurn1 = preArm is { PreArmedBeforeTurn1: true, HoldTransitionSucceeded: true } &&
                !string.IsNullOrWhiteSpace(preparationId) && preArm.PreparationId == preparationId,
            EnableAllAiPreserved = preArm?.EnableAllAiPreserved == true && game.Spectator?.AllAiAutoPlay == true,
            Seats = new List<FirstPlayableTurnSeatProofDto>(orderedSeats.Length)
        };

        foreach (int seat in orderedSeats)
        {
            views.TryGetValue(seat, out var view);
            int settlements = 0;
            int outposts = 0;
            if (view?.Settlements != null)
            {
                foreach (var s in view.Settlements)
                {
                    if (s == null) continue;
                    if (s.Status == "City") settlements++;
                    else if (s.Status is "Camp" or "Outpost" or "BeingSettled") outposts++;
                }
            }

            var armies = view?.Military?.OwnArmies;
            int armyCount = armies == null ? 0 : armies.Count(a => a != null && a.OwnerEmpireIndex == seat);
            int? movedUnits = CountPriorMoves(armies, seat);

            int completedTech = 0;
            if (view?.Technology?.AllTechnologies != null)
            {
                foreach (var t in view.Technology.AllTechnologies)
                    if (t != null && t.State == "Completed") completedTech++;
            }
            int queuedTech = 0;
            if (view?.Technology?.Queue != null)
            {
                foreach (var t in view.Technology.Queue)
                    if (t != null) queuedTech++;
            }

            PreArmSeatProofDto? pa = null;
            if (preArmBySeat != null) preArmBySeat.TryGetValue(seat, out pa);

            proof.Seats.Add(new FirstPlayableTurnSeatProofDto
            {
                Seat = seat,
                Turn = view?.Meta?.EmpireIndex == seat ? view.Meta.Turn : null,
                EraIndex = view?.EraAndCulture?.CurrentEraIndex,
                SettlementCount = settlements,
                OutpostCount = outposts,
                ArmyCount = armyCount,
                PriorMovedUnitsCount = movedUnits,
                PickedTechCount = completedTech + queuedTech,
                NativeAiOrdersOnControlledSeats = pa?.PreArmDispatchedNativeOrderCount,
                PreArmSuppressedAiBrainRunCount = pa?.PreArmSuppressedAiBrainRunCount,
                PreArmBlockedOrderEmpireReadyCount = pa?.PreArmBlockedOrderEmpireReadyCount,
                PreArmUnsuppressedAiBrainRunCount = pa?.PreArmUnsuppressedAiBrainRunCount
            });
        }

        return proof;
    }

    // A clean zero needs at least one unit and a valid reading for every unit.
    // A partial count would incorrectly certify the unobserved remainder.
    private static int? CountPriorMoves(IReadOnlyCollection<ArmyCompleteState>? armies, int seat)
    {
        if (armies is not { Count: > 0 }) return null;
        int moved = 0;
        foreach (var army in armies)
        {
            if (army == null || army.OwnerEmpireIndex != seat || army.Units is not { Count: > 0 }) return null;
            foreach (var unit in army.Units)
            {
                if (unit == null) return null;
                if (unit.MovementRatioExact is decimal exact)
                {
                    if (exact is < 0 or > 1 || unit.MovementRatio is float displayed && displayed != (float)exact) return null;
                    if (exact < 1m) moved++;
                }
                else if (unit.MovementRatio is float ratio && float.IsFinite(ratio) && ratio is >= 0 and <= 1)
                {
                    if (ratio < 1f) moved++;
                }
                else return null;
            }
        }
        return moved;
    }
}
