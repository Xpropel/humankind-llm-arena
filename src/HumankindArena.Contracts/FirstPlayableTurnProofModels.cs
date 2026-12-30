using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class PreArmSeatProofDto
    {
        public int Seat { get; set; }
        public long? PreArmSuppressedAiBrainRunCount { get; set; }
        public long? PreArmBlockedOrderEmpireReadyCount { get; set; }
        public long? PreArmUnsuppressedAiBrainRunCount { get; set; }
        public long? PreArmDispatchedNativeOrderCount { get; set; }
    }

    public sealed class PreArmTurnBarrierProofDto
    {
        public string PreparationId { get; set; } = string.Empty;
        public int? TargetTurn { get; set; }
        public int? FirstObservedSandboxTurn { get; set; }
        public bool PreArmedBeforeTurn1 { get; set; }
        public bool EnableAllAiPreserved { get; set; }
        public bool HoldTransitionSucceeded { get; set; }
        public List<PreArmSeatProofDto> Seats { get; set; } = new List<PreArmSeatProofDto>();
    }

    public sealed class FirstPlayableTurnSeatProofDto
    {
        public int Seat { get; set; }
        public int? Turn { get; set; }
        public int? EraIndex { get; set; }
        public int SettlementCount { get; set; }
        public int OutpostCount { get; set; }
        public int ArmyCount { get; set; }
        public int? PriorMovedUnitsCount { get; set; }
        public int PickedTechCount { get; set; }
        public long? NativeAiOrdersOnControlledSeats { get; set; }
        public long? PreArmSuppressedAiBrainRunCount { get; set; }
        public long? PreArmBlockedOrderEmpireReadyCount { get; set; }
        public long? PreArmUnsuppressedAiBrainRunCount { get; set; }
    }

    public sealed class FirstPlayableTurnProofDto
    {
        public int Schema { get; set; } = 1;
        public string PreparationId { get; set; } = string.Empty;
        public int? TargetTurn { get; set; }
        public int? FirstObservedSandboxTurn { get; set; }
        public bool PreArmedBeforeTurn1 { get; set; }
        public bool EnableAllAiPreserved { get; set; }
        public List<FirstPlayableTurnSeatProofDto> Seats { get; set; } = new List<FirstPlayableTurnSeatProofDto>();
    }
}
