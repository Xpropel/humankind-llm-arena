using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    /// <summary>
    /// Resolves the raw engine status duration inputs matching
    /// <c>GameSpeedController.GetDurationWithGameSpeed(StatusDefinition, int forcedDuration)</c>:
    /// if a Narrative Event's <c>SimulationEventEffect_ApplyStatus.Duration</c> specifies a positive
    /// <c>forcedDuration</c>, HUMANKIND applies it directly (unscaled); otherwise (when <c>Duration &lt;= 0</c>,
    /// e.g. <c>-1</c>), HUMANKIND uses <c>StatusDefinition.DefaultDuration</c> scaled by the live
    /// <c>CurrentGameSpeedDefinition.StatusDurationMultiplier</c> unless <c>StatusDefinition.IgnoreGameSpeed</c> is true.
    /// Never assumes a hardcoded speed multiplier: callers that need effective turns must pass live
    /// <see cref="HumankindArena.Contracts.MatchRulesSnapshotDto"/> into <see cref="TryResolveEffectiveStatusDuration"/>.
    /// </summary>
    public static bool TryResolveStatusDuration(
        string? narrativeEventDefName,
        string? statusDefName,
        out int baseTurns,
        out bool ignoreGameSpeed,
        out bool isForcedUnscaled)
    {
        baseTurns = 0;
        ignoreGameSpeed = false;
        isForcedUnscaled = false;
        if (string.IsNullOrWhiteSpace(statusDefName))
            return false;

        string stClean = statusDefName.Trim();
        var tables = GetLegacyMercuryDb();

        if (!string.IsNullOrWhiteSpace(narrativeEventDefName))
        {
            string key = $"{narrativeEventDefName.Trim()}|{stClean}";
            if (tables.NarrativeStatusForcedDurationByEventAndStatus.TryGetValue(key, out int forced) && forced > 0)
            {
                baseTurns = forced;
                ignoreGameSpeed = true;
                isForcedUnscaled = true;
                return true;
            }
        }

        if (tables.StatusDurationByName.TryGetValue(stClean, out var defInfo) &&
            defInfo.DefaultDuration > 0 &&
            defInfo.DefaultDuration != int.MaxValue)
        {
            baseTurns = defInfo.DefaultDuration;
            ignoreGameSpeed = defInfo.IgnoreGameSpeed;
            isForcedUnscaled = false;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Evaluates the effective duration of a status using strictly live
    /// <see cref="HumankindArena.Contracts.GameSpeedRulesDto.StatusDurationMultiplier"/> (exact IL parity
    /// with <c>GameSpeedController.GetDurationWithGameSpeed</c>: <c>(int)Math.Truncate(baseTurns * StatusDurationMultiplier)</c>).
    /// When the status is speed-scaled and live <c>StatusDurationMultiplier</c> is absent or non-positive,
    /// <paramref name="effectiveTurns"/> remains <see langword="null"/> (unknown — never falls back to a hardcoded speed).
    /// </summary>
    public static bool TryResolveEffectiveStatusDuration(
        string? narrativeEventDefName,
        string? statusDefName,
        HumankindArena.Contracts.MatchRulesSnapshotDto? matchRules,
        out int? effectiveTurns,
        out int baseTurns,
        out bool ignoreGameSpeed,
        out bool isForcedUnscaled)
    {
        effectiveTurns = null;
        if (!TryResolveStatusDuration(narrativeEventDefName, statusDefName, out baseTurns, out ignoreGameSpeed, out isForcedUnscaled))
            return false;

        if (isForcedUnscaled || ignoreGameSpeed)
        {
            effectiveTurns = baseTurns;
            return true;
        }

        decimal? mult = matchRules?.GameSpeed?.StatusDurationMultiplier;
        if (mult.HasValue && mult.Value > 0m)
            effectiveTurns = (int)Math.Truncate(baseTurns * mult.Value);
        return true;
    }

    private static void ParseStatusDefaultDurations(
        byte[] b,
        Dictionary<string, (int DefaultDuration, bool IgnoreGameSpeed)> target)
    {
        if (b == null || b.Length < 1024) return;
        byte[] sig = { 0xA7, 0x53, 0x12, 0x84, 0x8E, 0x40, 0x31, 0xC8 };
        string latin = Encoding.Latin1.GetString(b);
        string sigStr = Encoding.Latin1.GetString(sig);

        int pos = 0;
        while ((pos = latin.IndexOf(sigStr, pos, StringComparison.Ordinal)) >= 0)
        {
            int cur = pos + 8;
            pos += 8;
            if (cur + 4 >= b.Length) break;
            int nameLen = BitConverter.ToInt32(b, cur);
            cur += 4;
            if (nameLen <= 7 || nameLen > 120 || cur + nameLen >= b.Length) continue;

            string name = Encoding.ASCII.GetString(b, cur, nameLen);
            if (!name.StartsWith("Status_", StringComparison.Ordinal)) continue;

            int fpIdx = latin.IndexOf("Amplitude.Mercury.Firstpass", cur, StringComparison.Ordinal);
            if (fpIdx <= cur || fpIdx - cur > 450) continue;

            int aqStart = latin.LastIndexOf("Amplitude.Mercury.Simulation.", fpIdx, StringComparison.Ordinal);
            if (aqStart < 4 || aqStart <= cur) continue;

            int aqLen = BitConverter.ToInt32(b, aqStart - 4);
            if (aqLen <= 0 || aqLen > 240) continue;

            int p2 = aqStart + Align4(aqLen);
            if (p2 + 8 >= b.Length) continue;

            int inhCnt = BitConverter.ToInt32(b, p2);
            p2 += 4;
            if (inhCnt < 0 || inhCnt > 40) continue;

            bool ok = true;
            for (int k = 0; k < inhCnt; k++)
            {
                if (p2 + 4 >= b.Length) { ok = false; break; }
                int sl = BitConverter.ToInt32(b, p2);
                p2 += 4;
                if (sl < 0 || sl > 120 || p2 + Align4(sl) >= b.Length) { ok = false; break; }
                p2 += Align4(sl);
            }
            if (!ok || p2 + 4 >= b.Length) continue;

            int canCnt = BitConverter.ToInt32(b, p2);
            p2 += 4;
            if (canCnt < 0 || canCnt > 40) continue;

            for (int k = 0; k < canCnt; k++)
            {
                if (p2 + 4 >= b.Length) { ok = false; break; }
                int sl = BitConverter.ToInt32(b, p2);
                p2 += 4;
                if (sl < 0 || sl > 120 || p2 + Align4(sl) >= b.Length) { ok = false; break; }
                p2 += Align4(sl);
            }
            if (!ok || p2 + 8 > b.Length) continue;

            int defDur = BitConverter.ToInt32(b, p2);
            bool ignoreSpeed = b[p2 + 4] != 0;
            if (defDur >= -1 && (defDur <= 500 || defDur == int.MaxValue))
                target[name] = (defDur, ignoreSpeed);
        }
    }

    private static void ParseNarrativeEventForcedStatusDurations(
        byte[] b,
        Dictionary<string, int> target)
    {
        if (b == null || b.Length < 1024) return;
        string ascii = Encoding.ASCII.GetString(b);
        var headerMatches = Regex.Matches(ascii, @"(?<![A-Za-z0-9_%])NarrativeEvent_[A-Za-z0-9_]+(?![A-Za-z0-9_])", RegexOptions.CultureInvariant);
        byte[] u16Duration = Encoding.Unicode.GetBytes("Duration");
        var statusRe = new Regex(@"Status_[A-Za-z0-9_]+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        foreach (Match h in headerMatches)
        {
            string evName = h.Value;
            if (evName.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
                evName.EndsWith("Description", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(evName, @"Choice\d+$", RegexOptions.CultureInvariant))
                continue;

            int titleIdx = ascii.IndexOf(evName + "Title", h.Index + evName.Length, StringComparison.Ordinal);
            if (titleIdx < 0) continue;
            int span = titleIdx - h.Index;
            if (span < 40 || span > 45000) continue;

            for (int parity = 0; parity <= 1; parity++)
            {
                int byteLen = span - parity;
                if (byteLen < 24) continue;
                string u16 = Encoding.Unicode.GetString(b, h.Index + parity, byteLen);
                foreach (Match sm in statusRe.Matches(u16))
                {
                    int stEndByte = h.Index + parity + (sm.Index + sm.Length) * 2;
                    int searchEnd = Math.Min(h.Index + span - u16Duration.Length - 4, stEndByte + 24);
                    for (int off = stEndByte; off <= searchEnd; off++)
                    {
                        bool match = true;
                        for (int j = 0; j < u16Duration.Length; j++)
                        {
                            if (b[off + j] != u16Duration[j]) { match = false; break; }
                        }
                        if (!match) continue;
                        int val = BitConverter.ToInt32(b, off + u16Duration.Length);
                        if (val >= -1 && val <= 500)
                        {
                            string key = $"{evName}|{sm.Value}";
                            if (!target.ContainsKey(key))
                                target[key] = val;
                        }
                        break;
                    }
                }
            }
        }
    }
}
