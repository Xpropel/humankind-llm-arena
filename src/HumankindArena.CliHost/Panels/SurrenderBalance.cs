using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class SurrenderBalance
{
    /// <summary>Formats a viewer-safe empire index without exposing negative native sentinels as <c>E-1</c>.</summary>
    public static string FormatEmpireSeat(int empireIndex) =>
        empireIndex >= 0 ? $"E{empireIndex}" : "unknown";

    /// <summary>Formats optional proposed/refused turn suffixes when non-negative native turns are present.</summary>
    public static string FormatAgreementTurnSuffix(int turnProposed, int? turnRefused = null)
    {
        string proposed = turnProposed >= 0 ? FormattableString.Invariant($", Proposed=T{turnProposed}") : string.Empty;
        string refused = turnRefused is int tr && tr >= 0 ? FormattableString.Invariant($", Refused=T{tr}") : string.Empty;
        return proposed + refused;
    }

    public static string Reply(EmpireCompleteHumanView v,SurrenderPropositionDto p,int peer)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,17))
            return $"Review the listed terms and choose accept or refuse for E{peer}.";
        bool Ready(string op)
        {
            var choice=new SurrenderSelection {Other=peer,Op=op};
            return choice.Current(v)==p && choice.Check(v)==null;
        }
        bool accept=Ready("accept"),refuse=Ready("refuse");
        var status=$"Controls for E{peer} · accept={accept}, refuse={refuse}. ";
        if (!SurrenderSelection.Confirmed(v,p))status+="Some included terms cannot be verified. ";
        if (!accept && !refuse)return status+"Refresh the diplomacy panel for a current response.";
        return status+$"Use `surrender_terms(empireId={peer},op="+
            (accept && refuse?"\"accept\" | \"refuse\"":accept?"\"accept\"":"\"refuse\"")+")`.";
    }

    /// <summary>
    /// Formats optional <c>[ClientEstimate]</c> pure arithmetic totals for complete drafts;
    /// returns <c>string.Empty</c> when <c>IncludedTermsComplete == false</c> or exact inputs are absent.
    /// Contains no war-score threshold and synthesizes no native verdict.
    /// </summary>
    public static string FormatBalanceEcho(SurrenderPropositionDto? p)
    {
        if (p == null || p.WinnerWarScoreExact is not decimal score)
            return string.Empty;
        if (!SurrenderWarScoreMath.TryComputeClientEstimateTotals(p, out decimal total, out decimal remaining))
            return string.Empty;
        return FormattableString.Invariant($"WarScoreBalance={total:G29}/{score:G29} (unused={remaining:G29}) [ClientEstimate]");
    }

    private static readonly (string Name, string Code, string Hint)[] StateFlagSpecs =
    [
        ("BetterPropositionPossible", "4096", "native validator indicates a better proposition is possible"),
        ("WrongOnGoingSurrenderState", "8192", "another surrender step is active"),
        ("WrongForceOtherToSurrenderState", "16384", "forced-surrender state mismatch or pending proposition"),
        ("WrongSurrenderToOtherState", "32768", "voluntary-surrender editor state mismatch")
    ];

    public static string FormatStateFlagHintSuffix(string? failureFlags, bool includeBetterProposition = true)
    {
        if (string.IsNullOrWhiteSpace(failureFlags)) return string.Empty;
        var tokens = failureFlags.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hints = new List<string>(StateFlagSpecs.Length);
        foreach (var (name, code, hint) in StateFlagSpecs)
        {
            if (!includeBetterProposition && name == "BetterPropositionPossible") continue;
            if (tokens.Any(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase) || string.Equals(t, code, StringComparison.Ordinal)))
                hints.Add($"{code}: {hint}");
        }
        return hints.Count == 0 ? string.Empty : $" [{string.Join("; ", hints)}]";
    }

    public static string FormatHeaderBalance(SurrenderPropositionDto? p)
    {
        if (p == null || !SurrenderWarScoreMath.TryComputeClientEstimateTotals(p, out decimal total, out decimal remaining))
            return string.Empty;
        return FormattableString.Invariant($", TotalCost=`{total:G29}`, WarScoreSlack=`{remaining:G29}` [ClientEstimate]");
    }

    private static string FormatEligibleAdditions(EmpireCompleteHumanView v, SurrenderPropositionDto p)
    {
        var additions = new List<string>();
        bool gateExplored = ActionAvailabilityEvaluator.SupportsBridgeVersion(v, 0, 6, 17);
        if (p.ReceivesEdits != false && p.MustIncludeDemands == false && p.DemandTerms != null)
        {
            foreach (var d in p.DemandTerms)
            {
                if (d == null || d.Included || !(d.CurrentValidity ?? d.IsObsolete != true)) continue;
                if (d.DemandGainType == "Territory" && gateExplored && !SocietyVisibility.Explored(v, d.TargetTerritoryIndex)) continue;
                string dLabel = $"Demand#{DemandIdentity.Label(d)}";
                if (d.NumberOfGrievances >= 0)
                {
                    decimal? per = DiplomacyNumbers.Read(d.WarCostPerGrievanceExact, d.WarCostPerGrievance);
                    if (per is decimal unitCost &&
                        (d.NumberOfGrievances == 0 || Math.Abs(unitCost) <= decimal.MaxValue / d.NumberOfGrievances))
                        dLabel += FormattableString.Invariant($" (cost {unitCost * d.NumberOfGrievances:G29})");
                }
                additions.Add(dLabel);
            }
        }
        if (p.TerritoryTerms != null)
        {
            foreach (var t in p.TerritoryTerms)
            {
                if (t == null || t.Included || t.FailureFlags != "None") continue;
                if (gateExplored && !SocietyVisibility.Explored(v, t.TerritoryIndex)) continue;
                additions.Add($"{EnginePanelInspector.FormatSurrenderTerritoryLabel(v, t.TerritoryIndex)} (cost {DiplomacyNumbers.Amount(t.WarCostExact, t.WarCost)})");
            }
        }
        if (!p.SubmissionIncluded && p.SubmissionFailureFlags == "None")
        {
            additions.Add($"vassalize=true (cost {DiplomacyNumbers.Amount(p.SubmissionWarCostExact, p.SubmissionWarCost)})");
        }
        return additions.Count == 0
            ? "No eligible additions listed (Money Reparations is read-only). "
            : "Eligible additions (use submit=false, one per call; Money Reparations is read-only): " + string.Join(", ", additions) + ". ";
    }

    // An available proposal button and flags on an already selected term are
    // separate readings. Neither predicts whether a removal order will succeed.
    public static SurrenderPropositionDto? FlaggedVoluntaryDraft(EmpireCompleteHumanView v,int peer) =>
        ReadFlaggedDraft(v,peer,false);

    // For a rejected removal only. A disabled send control must stay disabled
    // in the panel, menu and preflight even when the draft accepts edits.
    public static SurrenderPropositionDto? FlaggedRemovalWithBlockedSubmit(EmpireCompleteHumanView v,int peer) =>
        ReadFlaggedDraft(v,peer,true);

    private static SurrenderPropositionDto? ReadFlaggedDraft(EmpireCompleteHumanView v,int peer,bool blockedSubmit)
    {
        if(v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0,Turn:>0,
                EmpireIndex:>=0,SandboxFrame:>0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || peer<0 || peer>=m.NumberOfMajorEmpires || peer==m.EmpireIndex ||
            m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || m.KnownFameStandings is not {} known || known.Any(x=>x==null) ||
            known.Where(x=>x.EmpireIndex==peer).Take(2).ToArray() is not [{IsAlive:true,IsSelf:false}] ||
            known.Where(x=>x.EmpireIndex==m.EmpireIndex).Take(2).ToArray() is not [{IsAlive:true,IsSelf:true}] ||
            v.Diplomacy is not {MajorRelations:{} relations,SurrenderPropositions:{} offers} dip ||
            dip.GrievanceViewerEmpireIndex!=m.EmpireIndex || relations.Any(r=>r==null) || offers.Any(d=>d==null) ||
            relations.Where(r=>r.OtherEmpireIndex==peer).Take(2).ToArray() is not
                [{IsAtWar:true,OtherIsAlive:true,IsFullyKnown:true,DiplomaticState:"War",WarScoreStatus:"Direct",
                  AvailableActions:{} buttons,Conflict:{RelationState:"War",EffectiveState:"War",SurrenderSlotsRead:true}} rel] ||
            !DiplomaticViewerRules.ConflictVisible(m,rel) || rel.WarStartingTurn<0 || rel.WarStartingTurn>m.Turn ||
            rel.WarInitiatorEmpireIndex!=peer && rel.WarInitiatorEmpireIndex!=m.EmpireIndex ||
            buttons.Any(x=>x==null) || offers.Where(d=>d.WinnerEmpireIndex==peer || d.LoserEmpireIndex==peer)
                .Take(2).ToArray() is not [{Status:"None",EditorSlot:"CurrentSurrenderToOtherProposition",
                ProposedAtTurn:null,IsForced:null,ReceivesEdits:true,MustIncludeDemands:true,IncludedTermsComplete:true,
                SubmissionIncluded:true,WinnerWarScoreExact:0,IncludedDemandCostExact:0,OverallDemandCostExact:0,
                IncludedTerritoriesCostExact:0,MoneyRetributionIncluded:true,MoneyRetributionCount:0,
                SubmissionWarCostExact:decimal cost,IncludedTerritoryIndices.Count:0,
                TerritoryTerms:{} lands,DemandTerms:{} claims} draft] ||
            draft.WinnerEmpireIndex!=peer || draft.LoserEmpireIndex!=m.EmpireIndex || draft.EmpireToFill!=m.EmpireIndex ||
            !SurrenderBinding.IsPrivateOffer(draft) || offers.Count(x=>x.OfferReference==draft.OfferReference)!=1 ||
            lands.Any(x=>x==null || x.Included) || claims.Any(x=>x==null || x.Included) ||
            draft.SubmissionFailureFlags?.Split(',',StringSplitOptions.TrimEntries) is not
                (["NotAvailable","NotEnoughToFulfillDemands"] or ["NotEnoughToFulfillDemands","NotAvailable"]) ||
            cost<0 || cost>int.MaxValue || !BalanceReading.Consistent(draft.SubmissionWarCost,cost) ||
            !BalanceReading.Consistent(draft.WinnerWarScore,0m) ||
            !SurrenderWarScoreMath.TryComputeClientEstimateTotals(draft,out decimal total,out _) || total!=cost)return null;
        DiplomaticActionOptionDto? Unique(string name)=>buttons.Where(x=>string.Equals(x.Action?.Trim(),name,StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray() is [var button] && button.Action==name ? button:null;
        var send=new SurrenderSelection{Other=peer,Op="propose",Submit=true};
        if(Unique("CancelSurrenderProposition") is not {IsAvailable:true,CanAfford:true,FailureFlags:"None"} ||
            send.Current(v)!=draft)return null;
        var proposal=Unique("ProposeToSurrender");
        if(blockedSubmit)
        {
            // The send control is independent of the native verdict on the removal request.
            bool blocked=(cost==0 && proposal is {IsAvailable:false,CanAfford:false,FailureFlags:"NotEnoughInfluence"}) ||
                (cost>0 && proposal is {IsAvailable:false,CanAfford:true,FailureFlags:"NotEnoughWarScore"});
            return blocked && send.Check(v)!=null ? draft:null;
        }
        return proposal is {IsAvailable:true,CanAfford:true,FailureFlags:"None"} && send.Check(v)==null ? draft:null;
    }

    public static string DraftStatus(EmpireCompleteHumanView v,SurrenderPropositionDto p)
    {
        int me=v.Meta.EmpireIndex;
        if (!SurrenderSelection.IsDraft(p) || p.EmpireToFill!=me ||
            !DiplomaticViewerRules.CanReadSurrender(me,p.WinnerEmpireIndex,p.LoserEmpireIndex,p.EmpireToFill,p.Status))
            return "";
        int peer=SurrenderSelection.ForceSlot(p)?p.LoserEmpireIndex:p.WinnerEmpireIndex;
        var q=new SurrenderSelection{Other=peer,Op=SurrenderSelection.ForceSlot(p)?"force":"propose",Submit=true};
        if (!q.OwnDraft(me,p) || q.Current(v)!=p)return "";
        string name=SurrenderSelection.ForceSlot(p)?"DeclareSurrender":"ProposeToSurrender";
        var action=v.Diplomacy.MajorRelations.FirstOrDefault(r=>r.OtherEmpireIndex==peer)?
            .AvailableActions.FirstOrDefault(a=>a.Action==name);
        bool send=q.Check(v)==null;
        bool cancel=new SurrenderSelection{Other=peer,Op="cancel"}.Check(v)==null;
        var reason=action?.FailureFlags;
        int peerSlotCount = 0;
        if (v.Diplomacy?.SurrenderPropositions != null)
        {
            peerSlotCount = v.Diplomacy.SurrenderPropositions.Count(x => x != null &&
                DiplomaticViewerRules.CanReadSurrender(me, x.WinnerEmpireIndex, x.LoserEmpireIndex, x.EmpireToFill, x.Status) &&
                ((x.WinnerEmpireIndex == me && x.LoserEmpireIndex == peer) ||
                 (x.LoserEmpireIndex == me && x.WinnerEmpireIndex == peer)));
        }
        string peerSlotsTag = peerSlotCount >= 2 ? $"PeerActiveSlots={peerSlotCount}. " : string.Empty;
        bool flagged=send && cancel && p.SubmissionIncluded && FlaggedVoluntaryDraft(v,peer)==p;
        string state=flagged?"Submit button enabled. Cancel available=True. ":
            $"{peerSlotsTag}Submit available={send}, cancel available={cancel}. ";
        decimal? infCost = action == null ? null : DiplomacyNumbers.Read(action.InfluenceCostExact, action.InfluenceCost);
        if (infCost.HasValue)
            state += FormattableString.Invariant($"Submit Influence cost={infCost.Value:G29} (`{name}`). ");
        if (!SurrenderSelection.Confirmed(v,p))
            state+="Some included terms cannot be verified. Review again before signing. ";
        bool hasBal=SurrenderWarScoreMath.TryComputeClientEstimateTotals(p,out decimal totalCost,out decimal remaining);
        if (send)
        {
            string okBal=hasBal && p.WinnerWarScoreExact is decimal scoreExact
                ? FormattableString.Invariant($"WarScore balance {totalCost:G29}/{scoreExact:G29} (unused {remaining:G29}) [ClientEstimate]. ")
                : string.Empty;
            if(flagged)return state+okBal+"Selected vassalization is flagged. "+
                "vassalize=false requests removal of this term. op=cancel requests closing the draft.";
            return state+okBal+$"To send the reviewed draft use op={q.Op}, submit=true with no edits.";
        }
        state+=string.IsNullOrWhiteSpace(reason) || reason=="None" ?
            "No enabled submission control. " : $"Submission blocked ({reason}). ";
        if (!send && reason=="NotEnoughInfluence" && action is {IsAvailable:false,CanAfford:false} &&
            p.Status=="None" && p.ProposedAtTurn==null && p.IsForced==null && p.ReceivesEdits==true &&
            p.EditorSlot=="CurrentSurrenderToOtherProposition" && p.EmpireToFill==me &&
            p.LoserEmpireIndex==me && p.WinnerEmpireIndex==peer)
        {
            if (action.InfluenceCostExact is decimal cost && cost>0 && cost<=int.MaxValue &&
                BalanceReading.Consistent(action.InfluenceCost,cost) &&
                v.Economy?.InfluenceStockExact is decimal stock && stock>=0 && stock<cost &&
                v.Economy.FixedPointScale>0 && BalanceReading.Consistent(v.Economy.InfluenceStock,stock,
                    v.Economy.InfluenceStockRaw,v.Economy.FixedPointScale))
                state+=FormattableString.Invariant($"You have {stock:G29} Influence and need {cost-stock:G29} more for this cost. ");
            string linked=LinkedDraftTerritories(p);
            state+=linked;
            if(linked.Length!=0 && peerSlotCount==1)state+=OwnDraftSelection(v,p);
        }
        bool nativeNotEnough=reason?.Contains("NotEnoughWarScore",StringComparison.Ordinal)==true;
        bool nativeBetter=reason?.Contains("BetterPropositionPossible",StringComparison.Ordinal)==true;
        if (nativeNotEnough)
        {
            state+=$"Current score {DiplomacyNumbers.Amount(p.WinnerWarScoreExact,p.WinnerWarScore,true)}. Included claims {DiplomacyNumbers.Amount(p.IncludedDemandCostExact,p.IncludedDemandCost)}, territories {DiplomacyNumbers.Amount(p.IncludedTerritoriesCostExact,p.IncludedTerritoriesCost)}. ";
            if (hasBal)
                state+=FormattableString.Invariant($"Included cost {totalCost:G29}, unused margin {remaining:G29} [ClientEstimate]. ");
            if (p.SubmissionIncluded)
                state+=$"Vassalization costs {DiplomacyNumbers.Amount(p.SubmissionWarCostExact,p.SubmissionWarCost)}. With submit=false, vassalize=false requests removal. Check the result. ";
            if (p.TerritoryTerms!=null && p.TerritoryTerms.Any(t=>t!=null && t.Included))
                state+="Use excludeTerritories with submit=false to remove listed territory IDs. ";
        }
        else if (nativeBetter)
        {
            string costText=hasBal?totalCost.ToString("G29",CultureInfo.InvariantCulture):"unknown";
            string marginText=hasBal?remaining.ToString("G29",CultureInfo.InvariantCulture):"unknown";
            state+=$"Current score {DiplomacyNumbers.Amount(p.WinnerWarScoreExact,p.WinnerWarScore,true)}, included cost {costText}, unused margin {marginText} [ClientEstimate] (native FailureFlags=BetterPropositionPossible [4096] authoritative). ";
            state+=$"Included claims {DiplomacyNumbers.Amount(p.IncludedDemandCostExact,p.IncludedDemandCost)}, territories {DiplomacyNumbers.Amount(p.IncludedTerritoriesCostExact,p.IncludedTerritoriesCost)}. ";
            state+=FormatEligibleAdditions(v,p);
        }
        string stateFlagHints=FormatStateFlagHintSuffix(reason,includeBetterProposition:false);
        if (stateFlagHints.Length>0)
            state+=$"State flags{stateFlagHints}. ";
        return state+(cancel?$"To cancel use only empireId={peer}, op=cancel.":"Review the current options before sending.");
    }
    // A zero additional territory charge can coexist with compulsory territorial demands.
    private static string LinkedDraftTerritories(SurrenderPropositionDto p)
    {
        if (p.IncludedTermsComplete!=true || p.MustIncludeDemands!=true || p.IncludedTerritoriesCostExact!=0 ||
            p.IncludedTerritoriesCost!=0 || p.IncludedDemandCostExact is not decimal total || total<=0 ||
            !BalanceReading.Consistent(p.IncludedDemandCost,total) ||
            p.DemandTerms==null || p.TerritoryTerms==null || p.IncludedTerritoryIndices==null ||
            p.DemandTerms.Any(x=>x==null) || p.TerritoryTerms.Any(x=>x==null))return "";
        var demands=p.DemandTerms.Where(x=>x.Included && x.DemandGainType=="Territory").ToArray();
        var lands=p.TerritoryTerms.Where(x=>x.Included).ToArray();
        if (demands.Length==0 || demands.Length!=lands.Length || demands.Length!=p.DemandTerms.Count ||
            p.TerritoryTerms.Select(x=>x.TerritoryIndex).Distinct().Count()!=p.TerritoryTerms.Count ||
            demands.Any(x=>x.CurrentStatus!="Valid" || x.IsObsolete==true || x.NumberOfGrievances!=1 ||
                x.WarCostPerGrievanceExact is not (>=0 and <=int.MaxValue) ||
                !BalanceReading.Consistent(x.WarCostPerGrievance,x.WarCostPerGrievanceExact)) ||
            demands.Sum(x=>x.WarCostPerGrievanceExact)!=total ||
            demands.Any(x=>x.CurrentValidity!=true || x.TargetTerritoryIndex<0 || x.DemandIndex<0) ||
            demands.Select(x=>x.DemandIndex).Distinct().Count()!=demands.Length ||
            lands.Any(x=>x.TargetedByDemandCount!=1))return "";
        var ids=demands.Select(x=>x.TargetTerritoryIndex).Order().ToArray();
        if (ids.Distinct().Count()!=ids.Length || !ids.SequenceEqual(lands.Select(x=>x.TerritoryIndex).Order()) ||
            !ids.SequenceEqual(p.IncludedTerritoryIndices.Order()))return "";
        return FormattableString.Invariant($"Territories included through demands={ids.Length}. Additional territory cost=0. Draft only. ");
    }
    // Only the editor's already-published and explored territory rows. No allocator or peer request.
    private static string OwnDraftSelection(EmpireCompleteHumanView view,SurrenderPropositionDto p)
    {
        var meta=view.Meta;
        if(meta==null || !meta.IsAlive || meta.EmpireIndex<0 || meta.WorldSeed.HasValue ||
            meta.EmpireIndex!=p.EmpireToFill || p.LoserEmpireIndex!=meta.EmpireIndex ||
            p.WinnerEmpireIndex==meta.EmpireIndex || p.Status!="None" || p.ProposedAtTurn!=null ||
            p.IsForced!=null || p.EditorSlot!="CurrentSurrenderToOtherProposition" || p.ReceivesEdits!=true ||
            p.IncludedTermsComplete!=true || p.MustIncludeDemands!=true ||
            !SurrenderBinding.IsPrivateOffer(p) || view.UnavailableSections?.Count!=0 ||
            view.Map?.ExploredTerritories is not {} known || p.TerritoryTerms is not {} terms ||
            terms.Any(x=>x==null || x.TerritoryIndex<0 || x.TargetedByDemandCount!=(x.Included?1:0) ||
                known.Count(k=>k!=null && k.TerritoryIndex==x.TerritoryIndex)!=1))return "";
        var ids=terms.Where(x=>x.Included).Select(x=>x.TerritoryIndex).Order().ToArray();
        int listed=terms.Count;
        if(ids.Length==0 || ids.Length>=listed)return "";
        string names=string.Join(", ",ids.Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        return FormattableString.Invariant($"Your draft includes {ids.Length} of {listed} listed territories (IDs {names}). ");
    }

    public static string Explain(SurrenderPropositionDto p,int viewer,float? stock=null,decimal? exact=null)
    {
        if (p==null || !DiplomaticViewerRules.CanReadSurrender(viewer,p.WinnerEmpireIndex,p.LoserEmpireIndex,p.EmpireToFill,p.Status))
            return "";
        var bill=SurrenderLedger.Read(p);
        string repairs=bill.Reparations?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)??"unknown";
        string summary=FormattableString.Invariant($"Money claims {bill.Claims:G29} + separate reparations {repairs}.");
        if (p.IncludedTermsComplete==false)
            summary="Partial agreement. Submission and acceptance unavailable. Listed "+summary;
        if (bill.KnownDebit is decimal total)
        {
            summary+=FormattableString.Invariant($" Listed loser payment {total:G29}.");
            if (viewer==p.LoserEmpireIndex && stock.HasValue && BalanceReading.Consistent(stock.Value,exact) && Math.Abs(stock.Value)<int.MaxValue)
            {
                decimal balance=BalanceReading.Value(stock.Value,exact);
                if (balance>=decimal.MinValue+total)
                    summary+=FormattableString.Invariant($" Your projected balance before other effects {balance-total:G29}.");
            }
        }
        else summary+=" At least one amount or claim is unresolved. Payment total unknown.";
        if (bill.Claims>0)
            summary+=" Reparations are read-only. Included money demands are separate. A claim can pay the original injured party.";
        return summary;
    }
}
