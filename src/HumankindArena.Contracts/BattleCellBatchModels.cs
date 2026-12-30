using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// A single-page batch of read-only tactical cursor requests (1..4 items)
    /// sharing one viewer, game, load, turn, battle, phase, round, and battle turn.
    /// </summary>
    public sealed class BattleCellBatchRequest
    {
        public List<BattleCellRequest> Items { get; set; } = new List<BattleCellRequest>();
    }

    /// <summary>
    /// Positionally aligned cursor results for a <see cref="BattleCellBatchRequest"/>.
    /// Each slot is validated independently so a failed item never poisons valid siblings.
    /// </summary>
    public sealed class BattleCellBatchResult
    {
        public List<BattleCellResult> Items { get; set; } = new List<BattleCellResult>();
    }
}
