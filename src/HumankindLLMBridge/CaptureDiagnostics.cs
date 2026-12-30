using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HumankindLLMBridge
{
    // Report a failed reader to the local operator only. Do not expose exception
    // text, entity IDs, selected seats or the number of suppressed records.
    internal static class CaptureDiagnostics
    {
        private static readonly HashSet<string> Reported = new HashSet<string>();

        internal static void Reset()
        {
            lock (Reported)
                Reported.Clear();
        }

        internal static void Unavailable([CallerMemberName] string reader = null)
        {
            lock (Reported)
            {
                if (!Reported.Add(reader)) return;
            }
            Plugin.Log?.LogWarning("[Player view] Missing native reading in " + reader + ".");
        }
    }
}
