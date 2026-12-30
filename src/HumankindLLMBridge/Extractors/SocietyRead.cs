using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HumankindLLMBridge
{
    // Diagnostics stay on the operator log. Include only the static call site,
    // never the exception text, seat, hidden target or game data.
    internal static class SocietyRead
    {
        private static readonly HashSet<string> FailedReaders=new HashSet<string>();

        internal static void Reset()
        {
            lock (FailedReaders)
                FailedReaders.Clear();
        }

        internal static int? Count(int value)=>value>=0 ? value : (int?)null;

        internal static void Unavailable([CallerMemberName] string reader=null)
        {
            lock (FailedReaders)
                if (!FailedReaders.Add(reader))return;
            Plugin.Log?.LogWarning("[Society] Read unavailable in "+reader+". Missing values remain unknown.");
        }
    }
}
