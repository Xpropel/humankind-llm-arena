using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Orchestrator;

// Some providers reuse an id in a later call or in another seat. Pair each
// tool row with a specific CallSequence and the exact returned argument text.
// Fixed-length component hashes keep ids, names and arguments unambiguous.
internal static class ProviderToolReceipt
{
    internal static string[] Digests(LlmStreamCallResult result) =>
        result.ToolCalls.Select(tc=>Stamp(Stamp(tc.Id)+Stamp(tc.Name)+Stamp(tc.ArgumentsJson))).ToArray();

    private static string Stamp(string? value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value??string.Empty)));
}
