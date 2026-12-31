using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string FormatActiveOsmosisEventLine(
        EmpireCompleteHumanView view,
        CulturalOsmosisDto os,
        int index,
        string originTag,
        string fromTag,
        string terrTag,
        string itemPart,
        string choicePart,
        string detailsPart)
    {
        var sb = new StringBuilder(192);
        sb.Append($"- `{os.OsmosisType}`{originTag} | From={fromTag}{terrTag}{itemPart}{choicePart}{detailsPart}");
        if (!os.Receiver.HasValue)
            return sb.ToString();

        if (os.SettlementGuid > 0UL)
            sb.Append($", cityId={os.SettlementGuid}");
        if (!string.IsNullOrWhiteSpace(os.EffectsDefinition))
            sb.Append($", Effects=`{os.EffectsDefinition}`{PlayerEventReadings.OsmosisPreviewHint(view, os)}");

        bool hasTerms = os.AcceptMoneyCostExact.HasValue || os.AcceptMoneyCost.HasValue ||
                        os.DiscardInfluenceCostExact.HasValue || os.DiscardInfluenceCost.HasValue ||
                        os.DiscardScienceBoostExact.HasValue || os.DiscardScienceBoost.HasValue ||
                        os.CivicsPublicOrderPenaltyExact.HasValue || os.CivicsPublicOrderPenalty.HasValue ||
                        os.PurchaseOrderValid.HasValue || os.DiscardOrderValid.HasValue ||
                        !string.IsNullOrWhiteSpace(os.AcceptFailureFlags) ||
                        !string.IsNullOrWhiteSpace(os.DiscardFailureFlags) ||
                        V065RenderFacts.HasEngineFlags(os.DiscardTriggeringGrievanceType);
        if (hasTerms)
        {
            static string ButtonStatus(CulturalOsmosisDto row, bool buy, string? flags)
            {
                bool? enabled = PlayerEventReadings.Button(row, buy);
                if (!enabled.HasValue) return "unreported";
                if (enabled == true)
                    return V065RenderFacts.HasEngineFlags(flags) ? $"available (native flag {flags})" : "available";
                return V065RenderFacts.HasEngineFlags(flags) ? $"blocked ({flags})" : "blocked";
            }

            sb.Append($" [purchase={ButtonStatus(os, true, os.AcceptFailureFlags)}");
            if (os.AcceptMoneyCostExact is decimal quotedMoney && quotedMoney >= 0m)
                sb.Append($", cost {quotedMoney:G29} Money");
            else if (os.AcceptMoneyCost is float money && money >= 0f && !V065RenderFacts.IsEngineSentinel(money))
                sb.Append($", cost {money:R} Money");
            sb.Append($"] [discard={ButtonStatus(os, false, os.DiscardFailureFlags)}");
            if (os.DiscardInfluenceCostExact is decimal quotedInfluence && quotedInfluence >= 0m)
                sb.Append($", cost {quotedInfluence:G29} Influence");
            else if (os.DiscardInfluenceCost is float influence && influence >= 0f && !V065RenderFacts.IsEngineSentinel(influence))
                sb.Append($", cost {influence:R} Influence");
            if (os.DiscardScienceBoostExact is decimal exactBoost)
                sb.Append($", {exactBoost:+0.############################;-0.############################;0} Science");
            else if (os.DiscardScienceBoost is float boost && boost > 0f && !V065RenderFacts.IsEngineSentinel(boost))
                sb.Append($", +{boost:R} Science");
            if (os.CivicsPublicOrderPenaltyExact is decimal nativePenalty)
                sb.Append($", public order penalty value {nativePenalty:G29}");
            else if (os.CivicsPublicOrderPenalty is float penalty && penalty != 0f && !V065RenderFacts.IsEngineSentinel(penalty))
                sb.Append($", Stability penalty {Math.Abs(penalty):R}");
            if (V065RenderFacts.HasEngineFlags(os.DiscardTriggeringGrievanceType))
                sb.Append($", grievance={os.DiscardTriggeringGrievanceType}");
            sb.Append(']');
        }

        if (os.IsChoice == true)
        {
            string popup = PlayerEventIdentity.Label(os, index);
            if (!string.IsNullOrWhiteSpace(popup))
                sb.Append($", eventId=\"{popup}\"");
            bool actionableType = os.OsmosisType is "TechnologyForSale" or "CivicsShakedown";
            if (actionableType && !string.IsNullOrWhiteSpace(popup))
            {
                bool live = LiveSocietyReadout.Current(view);
                bool canBuy = live ? PlayerEventReadings.CanOsmosis(view, os, true) : PlayerEventReadings.Button(os, true) == true;
                bool canDiscard = live ? PlayerEventReadings.CanOsmosis(view, os, false) : PlayerEventReadings.Button(os, false) == true;
                var choices = new List<string>(2);
                if (canBuy) choices.Add("\"purchase\"");
                if (canDiscard) choices.Add("\"discard\"");
                if (choices.Count > 0)
                    sb.Append($" => resolve_event(eventId=\"{popup}\", choice={string.Join(" | ", choices)})");
            }
        }
        return sb.ToString();
    }
}
