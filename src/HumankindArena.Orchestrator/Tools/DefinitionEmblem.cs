using System;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    // Named emblems are public labels. They do not identify the viewer or a map owner.
    private static string FormatCardIcon(string text, Match match)
    {
        string token = match.Groups[1].Value;
        if (!token.StartsWith("EmpireSymbol", StringComparison.OrdinalIgnoreCase))
            return MapIconToken(token);
        if (!LateTelemetryInlineSummaries.TryFormatSpriteOrSymbolToken(token, out var label))
            label = "empire emblem";
        int after = match.Index + match.Length;
        bool lead = match.Index > 0 && (char.IsLetterOrDigit(text[match.Index - 1]) || text[match.Index - 1] is '%' or ']');
        bool trail = after < text.Length && (char.IsLetterOrDigit(text[after]) || text[after] == '[');
        return (lead ? " " : "") + label + (trail ? " " : "");
    }
}
