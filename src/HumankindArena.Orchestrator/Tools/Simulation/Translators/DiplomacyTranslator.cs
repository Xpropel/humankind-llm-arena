using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): <c>diplomacy</c> tool translation. The model-facing <c>action</c> is a static canonical
/// <c>DiplomaticAction</c> enum; this helper still accepts legacy aliases/case variants, rejects numeric
/// ordinals, cheat/debug values and UI multi-step internals before any HTTP round-trip, and routes the gift
/// family through <c>configure_gift</c> exactly as Batch 1 did.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    private static (string? Error, string? BridgeAction) TranslateDiplomacyCommand(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p)
    {
        string rawAct = (args.GetValueOrDefault("action") ?? string.Empty).Trim();
        string otherEmpireIndex = (args.GetValueOrDefault("empireId") ?? string.Empty).Trim();
        if (!int.TryParse(otherEmpireIndex, NumberStyles.Integer, CultureInfo.InvariantCulture, out int otherIdx) || otherIdx < 0)
        {
            return ($"ERROR [MissingEmpireId]: `diplomacy` requires integer `empireId` >= 0 of a met Major Empire (got `{otherEmpireIndex}`; use `send_message(empireId=-1, ...)` for a public broadcast).", null);
        }
        p["otherEmpireIndex"] = otherIdx.ToString(CultureInfo.InvariantCulture);

        var resolved = DiplomacyActionCanonicalizer.Resolve(rawAct);
        if (resolved.Route == DiplomacyActionCanonicalizer.Route.Rejected)
            return (resolved.Error, null);

        bool live=PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion);
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
        {
            if (resolved.Route==DiplomacyActionCanonicalizer.Route.ConfigureGift)
                return TranslateGiftEdit(args,view,otherIdx,resolved.Action,p);
            if (args.Keys.Any(k=>k is not ("action" or "empireId")))
                return ("ERROR [UnexpectedGift]: Select a gift editor action to change one part of a draft.",null);
        }
        if (live && (args.ContainsKey("giftMoney") || args.ContainsKey("giftInfluence")))
        {
            if (resolved.Route!=DiplomacyActionCanonicalizer.Route.ConfigureGift || resolved.Action!="propose")
                return ("ERROR [UnexpectedGift]: Include amounts only with ProposeGift.",null);
            foreach (string field in new[]{"giftMoney","giftInfluence"})
                if (args.TryGetValue(field,out var amount) && (!decimal.TryParse(amount.Trim(),NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out var value) || value<0 || !ExperimentFiles.ValidStock(value)))
                    return ("ERROR [InvalidGift]: Choose a nonnegative amount with up to three decimals from your current stocks.",null);
        }
        if (args.TryGetValue("giftEntityId", out var requestedAsset))
        {
            var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
            if (resolved.Route != DiplomacyActionCanonicalizer.Route.ConfigureGift || resolved.Action != "propose" ||
                !ulong.TryParse(requestedAsset?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                rel == null || !GiftOfferRules.CanSelect(view, rel, id))
                return ("ERROR [GiftAssetUnavailable]: ProposeGift requires an eligible own giftEntityId listed for this recipient in view_panel(tab='diplomacy').", null);
            p["entityGuid"] = id.ToString(CultureInfo.InvariantCulture);
        }

        if (resolved.Route == DiplomacyActionCanonicalizer.Route.ConfigureGift)
        {
            p["op"] = resolved.Action;
            if (args.TryGetValue("giftMoney", out string? gm) && !string.IsNullOrWhiteSpace(gm)) p["money"] = gm.Trim();
            if (args.TryGetValue("giftInfluence", out string? gi) && !string.IsNullOrWhiteSpace(gi)) p["influence"] = gi.Trim();
            if (live && resolved.Action is "accept" or "refuse")
            {
                var incoming=BilateralOrderRules.Incoming(view,otherIdx);
                if (incoming==null)return ("ERROR [GiftUnavailable]: Select a current incoming gift from this partner.",null);
                p["review"]=BilateralOrderRules.Gift(view.Meta.EmpireIndex,otherIdx,incoming);
            }
            return (null, "configure_gift");
        }

        if (live && resolved.Action is "AcceptSurrender" or "RefuseSurrender" or "ProposeToSurrender" or "DeclareSurrender")
        {
            p["op"]=resolved.Action switch
            {
                "AcceptSurrender"=>"accept","RefuseSurrender"=>"refuse","ProposeToSurrender"=>"propose",_=>"force"
            };
            if (p["op"] is "propose" or "force")p["submit"]="true";
            var request=SurrenderSelection.Parse(p);
            if (request?.Current(view) is not {} existing || request.Check(view)!=null)
                return ("ERROR [SurrenderReview]: "+(request?.Check(view)??"No current draft to submit. Refresh this negotiation."),null);
            p["review"]=SurrenderSelection.Review(existing);
            return (null,"configure_surrender_terms");
        }
        if (live && DemandBundle.IsResponse(resolved.Action))
        {
            var observed=view.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==otherIdx)?.Conflict;
            if (observed!=null && observed.DemandSourcesRead!=true)
                return ("ERROR [DemandUnavailable]: The current demand list could not be verified.",null);
            string bundle=DemandBundle.Review(view.Meta,view.Diplomacy.Demands,otherIdx,resolved.Action);
            if (bundle.Length==0)
            {
                bool hasDirected = view.Diplomacy.Demands?.Any(d => d != null &&
                    (resolved.Action == "WithdrawDemands"
                        ? d.InitiatorEmpireIndex == view.Meta.EmpireIndex && d.TargetEmpireIndex == otherIdx
                        : d.InitiatorEmpireIndex == otherIdx && d.TargetEmpireIndex == view.Meta.EmpireIndex)) == true;
                string crisisTag = observed?.CrisisStatus is { Length: > 0 } cs ? $" CrisisStatus={cs}." : string.Empty;
                string reason = hasDirected
                    ? "No unambiguous active terms for this response."
                    : "No matching demand currently remains in the live snapshot (it may have cleared or been withdrawn since turn start).";
                return ($"ERROR [DemandUnavailable]: {reason}{crisisTag} Refresh diplomacy.", null);
            }
            p["review"]=bundle;
        }
        if (live && BilateralOrderRules.IsReply(resolved.Action))
        {
            var row=view.Diplomacy.MajorRelations.FirstOrDefault(x=>x.OtherEmpireIndex==otherIdx);
            string offer=BilateralOrderRules.Reply(view.Meta.EmpireIndex,row,resolved.Action);
            if (string.IsNullOrEmpty(offer))return ("ERROR [ProposalUnavailable]: Recheck the proposal and current signer in your embassy.",null);
            // Only these explicit aliases name a treaty type. The canonical
            // SignTreaty and generic AcceptTreaty can answer any eligible offer.
            if (resolved.Action=="SignTreaty" && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
                NamedTreaty(rawAct) is {} kind && row?.PendingTreatyPropositions is [{ } treaty] &&
                treaty.TreatyType!=kind)
                return ("ERROR [TreatyTypeMismatch] No order sent. The named treaty type does not match this offer. "+
                    "Check view_panel(tab=\"diplomacy\") before deciding again.",null);
            p["review"]=offer;
        }
        p["action"] = resolved.Action;
        return (null, "diplomatic_action");
    }

    private static string? NamedTreaty(string action) =>
        action.Equals("AcceptAlliance",StringComparison.OrdinalIgnoreCase)?"Alliance":
        action.Equals("AcceptPeace",StringComparison.OrdinalIgnoreCase) ||
        action.Equals("AcceptPeaceDeal",StringComparison.OrdinalIgnoreCase) ||
        action.Equals("SignPeace",StringComparison.OrdinalIgnoreCase)?"EndWar":null;

    private static (string? Error, string? BridgeAction) TranslateGiftEdit(
        Dictionary<string,string> args,EmpireCompleteHumanView view,int peer,string op,Dictionary<string,string> p)
    {
        const string refresh="ERROR [GiftUnavailable]: Review the current gift editor for this recipient.";
        var rel=view.Diplomacy.MajorRelations.SingleOrDefault(r=>r.OtherEmpireIndex==peer);
        if (rel==null || !DiplomaticViewerRules.KnowsMajor(view.Meta,peer) || peer==view.Meta.EmpireIndex)
            return (refresh,null);
        if (args.Keys.Any(k=>k is not ("action" or "empireId") &&
            !(op=="entity" && k is "include" or "giftEntityId") &&
            !(op=="amount" && k is "amount" or "currency")))
            return ("ERROR [UnexpectedGift]: Change one field or submit separately with ProposeGift.",null);
        p["op"]=op;
        if (op=="open")
        {
            if (!GiftOfferRules.CanStart(view,rel))return (refresh,null);
        }
        else if (op is "accept" or "refuse")
        {
            var incoming=BilateralOrderRules.Incoming(view,peer);
            if (incoming==null || !EnginePanelInspector.GiftReplyOffered(view,peer,op=="accept"?"AcceptGift":"RefuseGift"))
                return ("ERROR [GiftUnavailable] Select a current enabled reply in the diplomacy panel.",null);
            p["review"]=BilateralOrderRules.Gift(view.Meta.EmpireIndex,peer,incoming);
        }
        else
        {
            if (!GiftOfferRules.CanReview(view,rel) || rel.GiftDraft is not {} draft ||
                op!="cancel" && draft.CancelOnly)return (refresh,null);
            p["review"]=draft.Review;
            switch (op)
            {
                case "cancel":break;
                case "propose":
                    if (!rel.AvailableActions.Any(a=>a.Action=="ProposeGift" && a.IsAvailable && a.CanAfford &&
                            a.FailureFlags=="None") || draft.Entities.Count==0 && draft.Money==0 && draft.Influence==0)
                        return (refresh,null);
                    break;
                case "amount":
                    string rawCurrency = (args.GetValueOrDefault("currency") ?? string.Empty).Trim();
                    string? currency = rawCurrency.Equals("Money", StringComparison.OrdinalIgnoreCase)
                        ? "Money"
                        : rawCurrency.Equals("Influence", StringComparison.OrdinalIgnoreCase)
                            ? "Influence"
                            : null;
                    if (currency == null ||
                        !decimal.TryParse(args.GetValueOrDefault("amount"), NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out var value) || value < 0 ||
                        value == (currency == "Money" ? draft.Money : draft.Influence))
                        return ("ERROR [InvalidGift]: Choose Money or Influence and a changed, nonnegative amount.", null);
                    p["currency"] = currency;
                    p["amount"] = value.ToString(CultureInfo.InvariantCulture);
                    break;
                case "entity":
                    if (!ulong.TryParse(args.GetValueOrDefault("giftEntityId"),NumberStyles.None,
                        CultureInfo.InvariantCulture,out var id) || id==0 ||
                        !bool.TryParse(args.GetValueOrDefault("include"),out var include) ||
                        draft.Entities.Contains(id)==include || include && !GiftOfferRules.CanSelect(view,rel,id))
                        return ("ERROR [GiftAssetUnavailable]: Use one listed asset ID and include=true to add or false to remove.",null);
                    p["entityGuid"]=id.ToString(CultureInfo.InvariantCulture);
                    p["include"]=include.ToString();
                    break;
                default:return (refresh,null);
            }
        }
        return (null,"configure_gift");
    }

    /// <summary>
    /// Batch 2: echoes the viewer's own engine diplomatic-action failure flags for the failing action from the
    /// <c>AvailableActions</c> list that the extractor already mirrors from the viewer's AI embassy snapshot.
    /// Viewer-safe: only the viewer's own relation snapshot is read.
    /// </summary>
    internal static string FormatDiplomaticActionFailureEcho(GameActionCommandDto cmd, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy?.MajorRelations == null || cmd?.Parameters == null) return string.Empty;
        if (!int.TryParse(cmd.Parameters.GetValueOrDefault("otherEmpireIndex"), out int otherIdx)) return string.Empty;
        var relation = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        if (relation == null) return string.Empty;

        if (cmd.ActionType.Equals("configure_gift", StringComparison.OrdinalIgnoreCase))
        {
            var gift = view.Diplomacy.PendingGifts?.FirstOrDefault(g =>
                ActionAvailabilityEvaluator.IsActionablePendingGift(view, g) &&
                ((g.OtherEmpireIndex == otherIdx && g.InitiatorEmpireIndex == view.Meta.EmpireIndex) ||
                 (g.InitiatorEmpireIndex == otherIdx && g.OtherEmpireIndex == view.Meta.EmpireIndex)));
            if (gift == null)
                return $" [Diplomacy: no pending Gift proposition with Empire #{otherIdx} in the viewer snapshot — inspect `view_panel(tab=\"diplomacy\", targetId=\"{otherIdx}\")`.]";
            return $" [Diplomacy gift: Status={gift.Status}, IsInitiator={gift.IsInitiator}, Money={DiplomacyNumbers.Amount(gift.MoneyExact,gift.MoneyCurrent)}, Influence={DiplomacyNumbers.Amount(gift.InfluenceExact,gift.InfluenceCurrent)}]";
        }

        string action = cmd.Parameters.GetValueOrDefault("action") ?? string.Empty;
        bool Callable(DiplomaticActionOptionDto option) =>
            DiplomacyActionCanonicalizer.CanonicalActions.Contains(option.Action, StringComparer.OrdinalIgnoreCase) &&
            ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, relation, option);
        var available = relation.AvailableActions?.FirstOrDefault(a =>
            string.Equals(a.Action, action, StringComparison.OrdinalIgnoreCase));
        if (available == null)
        {
            string actionable = string.Join(", ", (relation.AvailableActions ?? new List<DiplomaticActionOptionDto>())
                .Where(Callable)
                .Select(a => a.Action));
            return $" [Diplomatic live state: `{action}` is not in this relation's engine action list right now (Relation State={relation.DiplomaticState}, Agreements=[{relation.ActiveAgreements}])" +
                   (string.IsNullOrEmpty(actionable) ? string.Empty : $"; currently listed actions: {actionable}") + "]";
        }

        var parts = new List<string>(6)
        {
            $"CanDoNow={Callable(available)}",
            $"FailureFlags={available.FailureFlags}"
        };
        if (!available.CanAfford)
        {
            parts.Add($"CanAfford=False");
            if (DiplomacyNumbers.Read(available.MoneyCostExact,available.MoneyCost) is decimal money)
                parts.Add($"MoneyCost={money.ToString("G29",CultureInfo.InvariantCulture)}");
            if (DiplomacyNumbers.Read(available.InfluenceCostExact,available.InfluenceCost) is decimal influence)
                parts.Add($"InfluenceCost={influence.ToString("G29",CultureInfo.InvariantCulture)}");
        }
        if (!string.IsNullOrEmpty(available.DestinationState)) parts.Add($"DestinationState={available.DestinationState}");
        if (!string.IsNullOrEmpty(available.DestinationAgreements)) parts.Add($"DestinationAgreements={available.DestinationAgreements}");
        if (relation.PendingTreatyPropositions != null && relation.PendingTreatyPropositions.Count > 0)
            parts.Add($"PendingTreaties={relation.PendingTreatyPropositions.Count}");
        if (relation.PendingAgreementProposition != null &&
            !string.Equals(relation.PendingAgreementProposition.Status, "None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"PendingAgreement={relation.PendingAgreementProposition.Category}:{relation.PendingAgreementProposition.Status}");
        return $" [Diplomacy: action={action}, " + string.Join(", ", parts) + "]";
    }
}
