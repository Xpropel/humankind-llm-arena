using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class MandatoryDecisionService
{
    // The same seat can receive another gift or a second agreement of the same
    // status on the same turn. Compare actual terms and enabled replies. Do not
    // wake on a different frame, another partner or unrelated treasury income.
    private static string DiplomaticWakeVersion(EmpireCompleteHumanView v,MandatoryDecisionItem item,int peer)
    {
        int me=v.Meta.EmpireIndex;
        var rel=v.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==peer);
        var parts=new List<string?> {v.Meta.LoadId,me.ToString(),peer.ToString(),v.Meta.Turn.ToString(),
            item.Category,rel?.OtherIsAlive?.ToString()};
        bool treaty=item.ReferenceId.Contains(":Treaty:",StringComparison.Ordinal);
        bool Selected(string action)=>item.Category switch
        {
            "DiplomaticGift"=>action is "AcceptGift" or "RefuseGift",
            "DiplomaticProposal"=>BilateralOrderRules.IsReply(action) &&
                action.EndsWith(treaty?"Treaty":"Agreement",StringComparison.Ordinal),
            "EnforcedDemand"=>action is "AcceptDemands" or "RefuseDemands",
            "SurrenderDraft"=>action is "CancelSurrenderProposition" or "ProposeToSurrender" or "DeclareSurrender",
            "ForcedSurrender" or "SurrenderProposal"=>action is "AcceptSurrender" or "RefuseSurrender",
            _=>false
        };
        if (rel?.AvailableActions!=null)
            foreach(var option in rel.AvailableActions.Where(x=>x!=null && Selected(x.Action))
                .OrderBy(x=>x.Action,StringComparer.Ordinal))
                parts.Add($"{option.Action}/{option.IsAvailable}/{option.CanAfford}/{option.FailureFlags}");
        switch(item.Category)
        {
            case "DiplomaticGift":
                var gift=BilateralOrderRules.Incoming(v,peer);
                if (gift!=null)parts.Add(BilateralOrderRules.Gift(me,peer,gift));
                break;
            case "DiplomaticProposal" when rel!=null:
                parts.Add(BilateralOrderRules.Reply(me,rel,treaty?"IgnoreTreaty":"IgnoreAgreement"));
                if (!treaty && rel.PendingAgreementProposition is {} proposal)
                {
                    parts.Add(rel.CurrentLevels?.Level(proposal.Category));
                    parts.Add(rel.NextLevels?.Level(proposal.Category));
                }
                break;
            case "EnforcedDemand":
                parts.Add(DemandBinding.Review(v.Meta,v.Diplomacy.Demands,peer,"AcceptDemands"));
                parts.Add(DemandBinding.Review(v.Meta,v.Diplomacy.Demands,peer,"RefuseDemands"));
                break;
            case "ConsulateProposal" when rel?.PendingConsulateProposition is {} consulate:
                parts.Add(BilateralOrderRules.Offer(me,peer,consulate.AgreementType,consulate.Status,
                    consulate.InitiatorEmpireIndex,consulate.SignerEmpireIndex,consulate.TurnProposed,consulate.Bribe,consulate.BribeExact));
                // A proposal can be visible before its reply matrix. Only the panel's
                // enabled replies matter, since other agreements can repeat the flags.
                if (v.Diplomacy.ExpansionActive==true && EnginePanelInspector.IncomingConsulate(v,rel))
                    parts.AddRange(rel.ConsulateOptions.Where(x=>ConsulateChoice.Offered(v.Meta,rel,x))
                        .Select(x=>x.Action).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
                break;
            case "SurrenderDraft":
            case "SurrenderProposal":
            case "ForcedSurrender":
                var visible=v.Diplomacy.SurrenderPropositions.Where(s=>s!=null &&
                    (s.WinnerEmpireIndex==peer && s.LoserEmpireIndex==me || s.WinnerEmpireIndex==me && s.LoserEmpireIndex==peer) &&
                    (item.Category=="SurrenderDraft" ? SurrenderSelection.IsDraft(s) && SurrenderSelection.ForceSlot(s) && s.EmpireToFill==me :
                    SurrenderSelection.ReplyEmpire(s)==me && s.IsForced==(item.Category=="ForcedSurrender")));
                parts.AddRange(visible.Select(SurrenderSelection.Review).Order(StringComparer.Ordinal));
                break;
        }
        // This digest stays inside the coordinator. The original private
        // receipts are never part of a model prompt, ReferenceId or banner.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",parts))));
    }
}
