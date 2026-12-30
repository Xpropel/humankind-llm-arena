using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Three-state classification for a posted order. "Unknown" (Timeout / not yet verified) must never
    /// be reported as a hard failure, otherwise a caller may blindly retry an order that already applied.
    /// </summary>
    public enum OrderOutcomeKind
    {
        /// <summary>Definitive rejection: Invalid / Rejected / Exception / NullTicket.</summary>
        Failed = 0,

        /// <summary>Order was accepted and its resulting state change was confirmed.</summary>
        Applied = 1,

        /// <summary>Order may have been applied (Timeout or no state-diff confirmation yet); never auto-retry.</summary>
        PendingOrUnverified = 2
    }
}
