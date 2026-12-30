using System.Text;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): canonical <c>diplomacy.action</c> normalization.
/// <para>
/// The tool schema exposes a STATIC enum of the human-actionable canonical engine
/// <c>Amplitude.Mercury.Data.Simulation.DiplomaticAction</c> names (identical for all four empires); the
/// translator still accepts the legacy aliases / case variations and rejects the cheat, numeric and UI
/// multi-step values with a fix-it message. Bridge keeps its strict <c>Enum.TryParse</c> as the second line
/// of defense.
/// </para>
/// </summary>
public static class DiplomacyActionCanonicalizer
{
    public enum Route
    {
        /// <summary>Canonical engine <c>DiplomaticAction</c> name for <c>diplomatic_action</c>.</summary>
        Canonical = 0,

        /// <summary>Gift action: translated to <c>configure_gift</c> (op in <c>Payload</c>).</summary>
        ConfigureGift = 1,

        /// <summary>Surrender-terms action: translated to <c>configure_surrender_terms</c> (op in <c>Payload</c>).</summary>
        ConfigureSurrenderTerms = 2,

        /// <summary>Rejected before dispatch (error text in <c>Error</c>).</summary>
        Rejected = 3
    }

    public sealed class Resolution
    {
        public Route Route { get; init; }
        public string Action { get; init; } = string.Empty;
        public string Payload { get; init; } = string.Empty;
        public string Error { get; init; } = string.Empty;
    }

    /// <summary>
    /// Static canonical enum for the tool schema: 56 engine values − <c>Count</c> − 12 cheat/debug values −
    /// 4 UI multi-step internals (StartToFillSurrender/GiftProposition, CancelSurrender/GiftProposition,
    /// which stay reachable through <c>configure_gift</c>/<c>surrender_terms</c> only).
    /// </summary>
    public static readonly string[] CanonicalActions =
    {
        // War / peace / alliance
        "DeclareSurpriseWar", "DeclareFormalWar", "DeclareEndOfAlliance", "DeclareSurrender",
        "ProposeEndWarTreaty", "ProposeEndCrisisTreaty", "ProposeEndRebellionTreaty", "ProposeAllianceTreaty",
        // Demands / vassalage
        "RefuseDemands", "WithdrawDemands", "AcceptDemands", "IntroduceYourself", "FreeVassal", "StallForTime",
        // Treaty responses
        "SignTreaty", "CounterTreaty", "IgnoreTreaty", "InsultTreaty",
        // Bilateral agreements
        "ProposeEconomicalAgreement", "ProposeInformationAgreement", "ProposeCulturalAgreement",
        "ProposeMilitaryAgreement", "SignAgreement", "CounterAgreement", "IgnoreAgreement", "InsultAgreement",
        // Agreement breaks
        "BreakEconomicalAgreement", "BreakInformationAgreement", "BreakCulturalAgreement", "BreakMilitaryAgreement",
        // Surrender negotiation
        "ProposeToSurrender", "RefuseSurrender", "AcceptSurrender",
        // Gifts (routed to configure_gift by the translator)
        "ProposeGift", "AcceptGift", "RefuseGift",
        // The consulate has its own typed order and requires an agreement.
        "DeclareInternationalCrisis", "ProposeInternationalCrisisCompliance"
    };

    private static readonly HashSet<string> CanonicalSet = new(CanonicalActions, StringComparer.OrdinalIgnoreCase);

    /// <summary>Aliases the model commonly writes -> canonical engine name (case-insensitive).</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DeclareWar"] = "DeclareFormalWar",
        ["FormalWar"] = "DeclareFormalWar",
        ["SurpriseWar"] = "DeclareSurpriseWar",
        ["ProposeAlliance"] = "ProposeAllianceTreaty",
        ["Alliance"] = "ProposeAllianceTreaty",
        ["ProposePeace"] = "ProposeEndWarTreaty",
        ["MakePeace"] = "ProposeEndWarTreaty",
        ["EndWar"] = "ProposeEndWarTreaty",
        ["ProposeEndWar"] = "ProposeEndWarTreaty",
        ["AcceptTreaty"] = "SignTreaty",
        ["AcceptPeace"] = "SignTreaty",
        ["SignPeace"] = "SignTreaty",
        ["RejectTreaty"] = "IgnoreTreaty",
        ["DeclineTreaty"] = "IgnoreTreaty",
        ["BreakTreaty"] = "IgnoreTreaty",
        ["BreakAlliance"] = "DeclareEndOfAlliance",
        ["EndAlliance"] = "DeclareEndOfAlliance",
        ["ProposeTradeAgreement"] = "ProposeEconomicalAgreement",
        ["ProposeTrade"] = "ProposeEconomicalAgreement",
        ["TradeAgreement"] = "ProposeEconomicalAgreement",
        ["ProposeEconomicAgreement"] = "ProposeEconomicalAgreement",
        ["DeclareCrisis"] = "DeclareInternationalCrisis",
        ["ProposeCrisisCompliance"] = "ProposeInternationalCrisisCompliance",
        ["AcceptAlliance"] = "SignTreaty",
        ["ProposeSurrender"] = "ProposeToSurrender",
        ["DeclineSurrender"] = "RefuseSurrender",
        ["AcceptPeaceDeal"] = "SignTreaty",
        ["Introduce"] = "IntroduceYourself"
    };

    /// <summary>Names that are NOT canonical but get a targeted fix-it error instead of "invalid".</summary>
    private static readonly Dictionary<string, string> RejectedWithGuidance = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OpenBorders"] = "For border access, inspect crossing rights, agreement levels and actions for this partner. Only the designated signer can answer a proposal.",
        ["ProposeOpenBorders"] = "For border access, inspect crossing rights, agreement levels and actions for this partner. Only the designated signer can answer a proposal.",
        ["Demand"] = "Demands are created with the `grievance` tool (`grievance(action=\"demand\")`) and withdrawn via `diplomacy(action=\"WithdrawDemands\")`.",
        ["IssueDemand"] = "Demands are created with the `grievance` tool (`grievance(action=\"demand\")`); use `diplomacy(action=\"WithdrawDemands\")` to retract them."
    };

    /// <summary>4 UI multi-step internals: reject direct dispatch and point at the wrapper tool.</summary>
    private static readonly Dictionary<string, string> InternalSteps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["StartToFillSurrenderProposition"] = "`surrender_terms(op=\"propose\", ...)`",
        ["StartToFillGiftProposition"] = "`diplomacy(action=\"OpenGift\")`",
        ["CancelSurrenderProposition"] = "`surrender_terms(op=\"cancel\", ...)`",
        ["CancelGiftProposition"] = "`diplomacy(action=\"CancelGift\")`"
    };

    public static bool IsCanonical(string raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        return trimmed.Length > 0 && CanonicalSet.Contains(trimmed);
    }

    public static bool IsForbiddenCheat(string raw) =>
        !string.IsNullOrWhiteSpace(raw) && SimulationOrderToolHandler.IsForbiddenCheatDiplomaticAction(raw);

    /// <summary>
    /// Canonicalizes a model-supplied action name. Never returns a raw unknown value: unknown/invalid input
    /// is <see cref="Route.Rejected"/> with an explicit error and (when possible) a closest legal candidate.
    /// </summary>
    public static Resolution Resolve(string? rawAction)
    {
        string raw = (rawAction ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return Reject("ERROR [MissingAction]: `action` is required for `diplomacy` (e.g. `action=\"DeclareFormalWar\"`). " + AvailableSuffix());
        }

        if (raw.Equals("ProposeConsulatAgreement",StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("ProposeConsulateAgreement",StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("ProposeConsulate",StringComparison.OrdinalIgnoreCase))
            return Reject("ERROR [ConsulateChoiceRequired]: Choose a specific agreement and enabled action in consulate_action.");

        bool allDigits = raw.All(char.IsDigit);
        if (allDigits)
        {
            return Reject($"ERROR [InvalidActionName]: `{raw}` is a numeric enum ordinal — pass the canonical `DiplomaticAction` NAME instead. {AvailableSuffix()}");
        }

        if (IsForbiddenCheat(raw))
        {
            return Reject($"ERROR [AntiCheatRejected]: Diplomatic action `{raw}` is an internal/debug cheat action and is strictly forbidden.");
        }

        if (raw.Equals("OpenGift", StringComparison.OrdinalIgnoreCase)) return Gift("open");
        if (raw.Equals("SetGiftAmount", StringComparison.OrdinalIgnoreCase)) return Gift("amount");
        if (raw.Equals("SetGiftEntity", StringComparison.OrdinalIgnoreCase)) return Gift("entity");
        // Gift wrappers: canonical gift names keep routing through configure_gift (Batch 1 behaviour).
        if (raw.Equals("ProposeGift", StringComparison.OrdinalIgnoreCase)) return Gift("propose");
        if (raw.Equals("AcceptGift", StringComparison.OrdinalIgnoreCase)) return Gift("accept");
        if (raw.Equals("RefuseGift", StringComparison.OrdinalIgnoreCase)) return Gift("refuse");
        if (raw.Equals("CancelGift", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("CancelGiftProposition", StringComparison.OrdinalIgnoreCase))
        {
            return Gift("cancel");
        }
        if (InternalSteps.TryGetValue(raw, out string? wrapper))
        {
            return Reject($"ERROR [InternalDiplomaticStep]: `{raw}` is a UI multi-step internal action and cannot be issued directly — use {wrapper} instead.");
        }

        if (Aliases.TryGetValue(raw, out string? aliased))
        {
            return new Resolution { Route = Route.Canonical, Action = aliased };
        }

        if (CanonicalSet.Contains(raw))
        {
            // Preserve the engine's exact spelling (Enum.TryParse in the Bridge is case-insensitive but the
            // AvailableActions comparison and the error echoes use the canonical name).
            foreach (string canonical in CanonicalActions)
            {
                if (string.Equals(canonical, raw, StringComparison.OrdinalIgnoreCase))
                    return new Resolution { Route = Route.Canonical, Action = canonical };
            }
        }

        if (RejectedWithGuidance.TryGetValue(raw, out string? guidance))
        {
            return Reject($"ERROR [InvalidActionName]: {guidance} {AvailableSuffix()}");
        }

        string? closest = FindClosest(raw);
        string closestPart = string.IsNullOrEmpty(closest) ? string.Empty : $" Did you mean `{closest}`?";
        return Reject($"ERROR [InvalidActionName]: `{raw}` is not a valid canonical `DiplomaticAction` name.{closestPart} {AvailableSuffix()}");
    }

    /// <summary>Compact suffix directing callers to the pooled action enum (errors must stay token-cheap).</summary>
    public static string AvailableSuffix() =>
        "The live-filtered `diplomacy.action` enum pools native AvailableActions across contacts. Check the selected empireId in its diplomacy panel. Gift actions route to configure_gift.";

    private static Resolution Gift(string op) => new()
    {
        Route = Route.ConfigureGift,
        Action = op,
        Payload = "configure_gift"
    };

    private static Resolution Reject(string error) => new() { Route = Route.Rejected, Error = error };

    private static string? FindClosest(string raw)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        string lower = raw.ToLowerInvariant();
        foreach (string candidate in CanonicalActions)
        {
            int distance = EditDistance(lower, candidate.ToLowerInvariant());
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }
        // Only suggest for genuinely near misses; a completely unrelated string must not produce noise.
        return bestDistance <= 3 ? best : null;
    }

    private static int EditDistance(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            var swap = previous;
            previous = current;
            current = swap;
        }
        return previous[b.Length];
    }

    /// <summary>One-line canonical dump used by the tool description / prompts.</summary>
    public static string FormatCompactCanonicalList()
    {
        var sb = new StringBuilder(CanonicalActions.Length * 24);
        foreach (string action in CanonicalActions)
        {
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(action);
        }
        return sb.ToString();
    }
}
