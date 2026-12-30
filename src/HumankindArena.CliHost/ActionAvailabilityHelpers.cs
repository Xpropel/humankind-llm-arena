using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    public static bool IsHumanActionableDiplomaticOption(EmpireCompleteHumanView v, MajorDiplomaticRelationDto rel, DiplomaticActionOptionDto opt)
    {
        if (!opt.IsAvailable || !opt.CanAfford || string.IsNullOrWhiteSpace(opt.Action) ||
            (EnginePanelInspector.IsDemandAction(opt.Action) && !EnginePanelInspector.IsDemandActionReady(rel, opt,v)))
            return false;
        string act = opt.Action ?? string.Empty;
        if (act.Equals("ProposeConsulatAgreement",StringComparison.OrdinalIgnoreCase))return false;
        if (SupportsBridgeVersion(v,0,6,17) && act is "ProposeToSurrender" or "DeclareSurrender" or "AcceptSurrender" or "RefuseSurrender")
        {
            string kind=act switch {"DeclareSurrender"=>"force","ProposeToSurrender"=>"propose","AcceptSurrender"=>"accept",_=>"refuse"};
            var choice=new SurrenderSelection {Other=rel.OtherEmpireIndex,Op=kind,Submit=kind is "propose" or "force"};
            return choice.Check(v)==null;
        }
        if (LiveSocietyReadout.Current(v) && act is "AcceptGift" or "RefuseGift")
            return EnginePanelInspector.GiftReplyOffered(v,rel.OtherEmpireIndex,act);
        if (EnginePanelInspector.IsProposalReply(act))
            return (!SupportsBridgeVersion(v,0,6,16) || BilateralOrderRules.Reply(v.Meta.EmpireIndex,rel,act).Length>0) &&
                EnginePanelInspector.CanAnswerProposal(v.Meta.EmpireIndex, rel, act);
        if (act.StartsWith("StartToFill", StringComparison.OrdinalIgnoreCase) || act.StartsWith("CancelGift", StringComparison.OrdinalIgnoreCase) || act.StartsWith("CancelSurrender", StringComparison.OrdinalIgnoreCase))
            return false;
        if (act.Equals("FirstMeet", StringComparison.OrdinalIgnoreCase) || act.Equals("ForceWhitePeace", StringComparison.OrdinalIgnoreCase) || act.Equals("DeclareForcedWar", StringComparison.OrdinalIgnoreCase) || act.StartsWith("ForceSign", StringComparison.OrdinalIgnoreCase) || act.StartsWith("AllowToForce", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    // Matches PlayerEventSelection.cs: only {3=TechnologyForSale, 5=CivicsShakedown} are actionable player offers
    // (2=ScientificOsmosis is passive). Note: native ValidateOrderDiscardCulturalOsmosisEvent does not gate EventType,
    // unlike ValidateOrderPurchaseCulturalOsmosisEvent; discard of passive ScientificOsmosis is intentionally excluded here.
    public static bool IsActionableOsmosis(CulturalOsmosisDto os, int selfEmpireIndex = -1,bool current=false)
    {
        if (os == null || os.IsChoice==false) return false;
        if (!string.Equals(os.OsmosisType, "TechnologyForSale", StringComparison.Ordinal) &&
            !string.Equals(os.OsmosisType, "CivicsShakedown", StringComparison.Ordinal)) return false;
        if (os.Receiver.HasValue)
            return os.Receiver>=0 && (selfEmpireIndex<0 || os.Receiver==selfEmpireIndex) &&
                os.InfluencerEmpireIndex!=os.Receiver && (os.PoolAllocationIndex>=0 ||
                    !os.PoolAllocationIndex.HasValue && os.IsChoice==true && PlayerEventIdentity.Opaque(os.PlayerEventId)) &&
                !string.IsNullOrEmpty(os.PlayerEventId) && (!string.IsNullOrWhiteSpace(os.ItemName) || !string.IsNullOrWhiteSpace(os.CivicChoiceName));
        if (current || os.InfluencerEmpireIndex < 0 || (selfEmpireIndex >= 0 && os.InfluencerEmpireIndex == selfEmpireIndex)) return false;
        return !string.IsNullOrWhiteSpace(os.Details) && !os.Details.StartsWith("Item=, Choice=,", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Current replies require a sealed bilateral offer. Old recordings use the
    /// allocated index they originally carried. Consumed or dead contacts cannot lock a turn.
    /// </summary>
    public static bool IsActionablePendingGift(EmpireCompleteHumanView? v, GiftPropositionDto? gf)
    {
        if (v == null || gf == null) return false;
        if (!GiftBinding.Posted(v.Meta,gf)) return false;
        if (SupportsBridgeVersion(v, 0, 6, 10) && (!DiplomaticViewerRules.CanReadGift(v.Meta.EmpireIndex,
            gf.InitiatorEmpireIndex, gf.OtherEmpireIndex, gf.Status) ||
            gf.IsInitiator != (gf.InitiatorEmpireIndex == v.Meta.EmpireIndex))) return false;
        if (!string.Equals(gf.Status, "Proposed", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(gf.Status, "Countered", StringComparison.OrdinalIgnoreCase))
            return false;
        int selfIdx = v.Meta.EmpireIndex;
        int otherIdx = gf.InitiatorEmpireIndex == selfIdx ? gf.OtherEmpireIndex : gf.InitiatorEmpireIndex;
        if (otherIdx < 0 || otherIdx == selfIdx) return false;
        var rels = v.Diplomacy?.MajorRelations;
        var rel = rels?.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        if (rel != null)
        {
            if (string.Equals(rel.DiplomaticState, "PartialyEliminated", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rel.DiplomaticState, "Eliminated", StringComparison.OrdinalIgnoreCase))
                return false;
            if (rel.OtherIsAlive == false)
                return false;
        }
        var elim = EndGameViewerProgress.FromView(v).EliminatedEmpireIndices;
        if (elim != null && elim.Contains(otherIdx))
            return false;
        return true;
    }

    public static int ResolveWonderEraIndex(ArtificialWonderDto? w)
    {
        if (w == null)
            return 0;
        if (w.EraIndex > 0)
            return w.EraIndex;
        string def = w.DefinitionName ?? string.Empty;
        int idx = def.IndexOf("_Era", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0 && idx + 4 < def.Length && char.IsDigit(def[idx + 4]))
        {
            return def[idx + 4] - '0';
        }
        return w.EraIndex;
    }

    public static bool IsAllocatedSurrenderProposition(SurrenderPropositionDto? sp) =>
        sp != null &&
        sp.WinnerEmpireIndex != sp.LoserEmpireIndex &&
        !string.IsNullOrWhiteSpace(sp.Status) &&
        !sp.Status.Equals("None", StringComparison.OrdinalIgnoreCase);

    public static bool IsAllocatedNuclearStrike(NuclearStrikeDto? ns) =>
        ns != null && ns.TargetTileIndex >= 0 && ns.Radius > 0 && ns.TurnToTrigger > 0;

    public static bool IsAllocatedRansack(ActiveRansackDto? rk) =>
        rk != null && !rk.TurnCompleted.HasValue && rk.ArmyGuid > 0UL && rk.TileIndex >= 0 && rk.InitialDuration > 0 && rk.RemainingTurns > 0;

    public static bool IsAllocatedInfiltration(ActiveInfiltrationDto? inf) =>
        inf != null && inf.ArmyGuid > 0UL && inf.TileIndex >= 0 &&
        !string.IsNullOrWhiteSpace(inf.InfiltrationType) &&
        !inf.InfiltrationType.Equals("None", StringComparison.OrdinalIgnoreCase);

    public static bool IsAllocatedTradeTheft(ActiveTradeTheftDto? st) =>
        st != null && st.TileIndex >= 0 && st.StealerEmpireIndex >= 0 &&
        (st.TileIndex > 0 || st.AllocationVerified) && (st.IsStealing || st.SetupRemainingTurns > 0);

    public static bool HasActionableMerchantPowerInvestorDeposit(EmpireCompleteHumanView v)
    {
        if (SupportsBridgeVersion(v,0,6,16))return PowerInvestorRules.Scoped(v) &&
            v.EraAndCulture.PowerInvestor.Deposits.Any(row=>PowerInvestorRules.Ready(v,row));
        if (v == null)
            return false;
        var aff = v.EraAndCulture.AffinityStatus;
        float requiredInf = 0f;
        if (aff != null)
        {
            if (aff.TryGetValue("InfluenceCost", out string? icStr) && float.TryParse(icStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float ic) && ic > 0f)
                requiredInf = ic;
            else if (aff.TryGetValue("MoneyCost", out string? mcStr) && float.TryParse(mcStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float mc) && mc > 0f)
                requiredInf = mc;
        }
        decimal? infBal = BalanceReading.Influence(v.Economy);
        decimal? monBal = BalanceReading.Money(v.Economy);
        if (requiredInf > 0f && float.IsFinite(requiredInf))
        {
            if (infBal.HasValue && infBal.Value < BalanceReading.Value(requiredInf))
                return false;
        }
        else if (infBal is <= 0m && monBal is <= 0m)
        {
            return false;
        }

        // Batch 2 (P0-B): authoritative per-deposit diagnostics (own camps/cities) prove an investable
        // deposit before the legacy expanded scan (which also covers foreign/allied deposits).
        bool hasOwnDepositDiagnostics = (v.Settlements ?? new List<SettlementCompleteState>())
            .Any(s=>s.DepositDevelopmentOptions?.Any(d=>PurchaseReady(d,s) ||
                (d.AlreadyExtracted==true && d.ExtractionUnlocked==true))==true);
        if (hasOwnDepositDiagnostics)
            return true;

        var appeared = LiveMapDatabase.BuildAppearedResourceSet(v);
        var unlockedResIds = v.Economy.Resources
            .Where(r => r.IsExtractionUnlocked==true && r.HaveGodAccess!=true)
            .Select(r => OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var eligibleTerrIds = new HashSet<int>();
        var ownSettlementList = v!.Settlements ?? new List<SettlementCompleteState>();
        foreach (var s in ownSettlementList)
        {
            if (!s.Status.Equals("Camp", StringComparison.OrdinalIgnoreCase) &&
                !s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                continue;
            if (s.MainTerritoryIndex >= 0) eligibleTerrIds.Add(s.MainTerritoryIndex);
            foreach (int ati in s.AttachedTerritoryIndices)
                eligibleTerrIds.Add(ati);
        }

        var nonWarMajorOwners = v.Diplomacy.MajorRelations
            .Where(r => !string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.DiplomaticState, "Unknown", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.OtherEmpireIndex)
            .ToHashSet();

        foreach (var mf in v.Diplomacy.KnownMinorFactions)
        {
            if (!string.IsNullOrWhiteSpace(mf.CurrentPermission) &&
                !mf.CurrentPermission.Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                foreach (int mti in mf.TerritoryIndices)
                    eligibleTerrIds.Add(mti);
            }
        }

        foreach (var t in v.Map.ExploredTerritories)
        {
            if (t.ExploredResourceDeposits == null || t.ExploredResourceDeposits.Count == 0)
                continue;
            bool terrEligible = eligibleTerrIds.Contains(t.TerritoryIndex) ||
                                (t.OwnerEmpireIndex == v.Meta.EmpireIndex &&
                                 !string.Equals(t.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase)) ||
                                (t.OwnerEmpireIndex is int owner && owner >= 0 && nonWarMajorOwners.Contains(owner));
            if (!terrEligible)
                continue;

            foreach (var d in t.ExploredResourceDeposits)
            {
                if (d.DepositIndex < 0) continue;
                if (!LiveMapDatabase.IsResourceRevealed(d.ResourceName, appeared))
                    continue;
                if (d.HasExtractor == true)
                    return true;
                string norm = OfficialEnglishLocalization.NormalizeInternalResourceId(d.ResourceName);
                if (v.Economy.Resources.Count == 0 || unlockedResIds.Contains(norm))
                    return true;
            }
        }

        // Also accept any revealed deposit hex that carries an authoritative global ResourceDepositIndex >= 0!
        var terrByIdx = v.Map.ExploredTerritories.ToDictionary(t => t.TerritoryIndex);
        foreach (var hx in v.Map.ExploredHexTiles ?? new List<HexTileCompleteState>())
        {
            if (hx.ResourceDepositIndex < 0) continue;
            if (!LiveMapDatabase.TryGetRevealedHexDeposit(hx, appeared, out string normRes, out _, out _))
                continue;
            bool terrEligible = eligibleTerrIds.Contains(hx.TerritoryIndex) ||
                                (terrByIdx.TryGetValue(hx.TerritoryIndex, out var tInfo) &&
                                 ((tInfo.OwnerEmpireIndex == v.Meta.EmpireIndex &&
                                   !string.Equals(tInfo.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase)) ||
                                  (tInfo.OwnerEmpireIndex is int owner && owner >= 0 && nonWarMajorOwners.Contains(owner))));
            if (!terrEligible) continue;
            if (v.Economy.Resources.Count == 0 || unlockedResIds.Contains(normRes))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Patrol #106 (FB#62): Detects when a Merchant empire has revealed eligible deposit hexes (via
    /// <c>POI_ResourceDeposit*</c>) and sufficient Influence, yet Bridge v0.6.3 omitted the global
    /// <c>DepositIndex</c> (<c>ResourceDepositIndex=-1</c>, <c>ExploredResourceDeposits=[]</c>) required by
    /// <c>OrderResourceDepositInvestmentBuyout</c> — so the tool stays safely unmounted with an honest
    /// Bridge-v0.6.3 reason instead of falsely claiming <c>NoRevealedEligibleDepositForPowerInvestor</c>.
    /// </summary>
    public static bool HasUnaddressableRevealedMerchantDepositsDueToBridgeV063(EmpireCompleteHumanView? v)
    {
        if (v == null || !string.Equals(v.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase))
            return false;
        if (HasActionableMerchantPowerInvestorDeposit(v))
            return false;
        var aff = v.EraAndCulture.AffinityStatus;
        if (aff != null)
        {
            if (aff.TryGetValue("InfluenceCost", out string? icStr) && float.TryParse(icStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float ic) && ic > 0f && float.IsFinite(ic) &&
                BalanceReading.Influence(v.Economy) is decimal infBal2 && infBal2 < BalanceReading.Value(ic))
                return false;
            if (aff.TryGetValue("CooldownTurns", out string? cdStr) && int.TryParse(cdStr, out int cd) && cd > 0)
                return false;
        }
        var appeared = LiveMapDatabase.BuildAppearedResourceSet(v);
        var revealed = LiveMapDatabase.CollectAllRevealedDeposits(v, appeared);
        if (revealed.Count == 0) return false;

        var ownTerrIds = new HashSet<int>();
        foreach (var s in v.Settlements ?? new List<SettlementCompleteState>())
        {
            if (!s.Status.Equals("Camp", StringComparison.OrdinalIgnoreCase) &&
                !s.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
                continue;
            if (s.MainTerritoryIndex >= 0) ownTerrIds.Add(s.MainTerritoryIndex);
            foreach (int ati in s.AttachedTerritoryIndices) ownTerrIds.Add(ati);
        }
        var nonWarMajors = v.Diplomacy.MajorRelations
            .Where(r => !string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.DiplomaticState, "Unknown", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.OtherEmpireIndex)
            .ToHashSet();
        var terrByIdx = v.Map.ExploredTerritories.ToDictionary(t => t.TerritoryIndex);
        foreach (var dep in revealed)
        {
            bool terrOk = ownTerrIds.Contains(dep.TerritoryIndex) ||
                          (terrByIdx.TryGetValue(dep.TerritoryIndex, out var ti) &&
                           ((ti.OwnerEmpireIndex == v.Meta.EmpireIndex && !string.Equals(ti.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase)) ||
                            (ti.OwnerEmpireIndex is int owner && owner >= 0 && nonWarMajors.Contains(owner))));
            if (terrOk) return true;
        }
        return false;
    }

    /// <summary>
    /// Returns all currently enacted dependent child Civics that block repealing the given parent Civic
    /// via HUMANKIND's `OtherCivicDependant` (CivicActionFailureFlag=8) engine check.
    /// </summary>
    public static List<CivicStateDto> GetEnactedDependentChildCivics(
        CivicStateDto? parentCivic,
        IReadOnlyList<CivicStateDto>? allCivics)
    {
        var result = new List<CivicStateDto>();
        if (parentCivic == null || string.IsNullOrWhiteSpace(parentCivic.ActiveChoiceName) || allCivics == null || allCivics.Count == 0)
            return result;

        var legacyChildren = OfficialEnglishLocalization.GetDependentChildCivicDefinitions(parentCivic.ActiveChoiceName);
        foreach (var child in allCivics)
        {
            if (string.IsNullOrWhiteSpace(child.ActiveChoiceName)) continue;
            // Live definitions can require any choice of a parent, or just a specific subset.
            bool requiresParent = string.Equals(child.RequiredCivic, parentCivic.DefinitionName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(child.RequiredCivic)
                && (child.RequiredChoices.Count == 0 || child.RequiredChoices.Contains(parentCivic.ActiveChoiceName, StringComparer.OrdinalIgnoreCase));
            bool legacy = !child.IsReversible.HasValue && string.IsNullOrWhiteSpace(child.RequiredCivic)
                && legacyChildren.Contains(child.DefinitionName, StringComparer.OrdinalIgnoreCase);
            if (requiresParent || legacy) result.Add(child);
        }
        return result;
    }

    /// <summary>
    /// Detects whether this empire's religion / tenet picking is permanently locked by enacting
    /// `Civics_Religion06` (Irreligion -> Secularism or State Atheism) or holding the built-in Atheism state (`EmpireAtheist`).
    /// </summary>
    public static (bool IsLocked, string ChoiceLabel, bool IsStateAtheism) GetIrreligionLockState(EmpireCompleteHumanView? view)
    {
        if (view == null)
            return (false, string.Empty, false);

        if (view.Religion?.IsAtheist == true) return (true, "State Atheism", true);
        if (view.Religion?.IsSecular == true) return (true, "Secularism", false);
        if (view.Religion is { IsAtheist: false, IsSecular: false }) return (false, string.Empty, false);

        if (LiveSocietyReadout.Current(view))return (false,string.Empty,false);
        // Legacy snapshots predate the two viewer-specific EmpireMiscFlags.
        var irrel = view.CultureAndCivics?.Civics?.FirstOrDefault(c =>
            c.DefinitionName.Equals("Civics_Religion06", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.ActiveChoiceName));
        if (irrel != null)
        {
            bool isAtheism = irrel.ActiveChoiceName.Equals("Civics_Religion06_Choice02", StringComparison.OrdinalIgnoreCase);
            string label = isAtheism ? "State Atheism" : "Secularism";
            return (true, label, isAtheism);
        }

        var rel = view.Religion;
        if (rel?.KnownReligions != null)
        {
            if (rel.KnownReligions.Any(r => (r.ConvertFailureFlags ?? string.Empty).Contains("EmpireAtheist", StringComparison.OrdinalIgnoreCase)))
                return (true, "State Atheism", true);
            if (rel.KnownReligions.Any(r => (r.ConvertFailureFlags ?? string.Empty).Contains("EmpireSecular", StringComparison.OrdinalIgnoreCase)))
                return (true, "Secularism", false);

            if (rel.StateReligionIndex >= 0)
            {
                var myRel = rel.KnownReligions.FirstOrDefault(r => r.ReligionIndex == rel.StateReligionIndex);
                if (myRel != null && myRel.Tier < 0 && myRel.LeaderEmpireIndex is not >=0 && myRel.FounderEmpireIndex is not >=0)
                    return (true, "State Atheism", true);
            }
        }

        return (false, string.Empty, false);
    }

    public static string FormatLegalInfluenceSinksSummary(EmpireCompleteHumanView view)
    {
        var open = new List<string>();
        var blocked = new List<string>();
        if (EvaluateToolAvailability("claim_wonder", view).IsAvailable)
            open.Add($"claim_wonder (`{EnginePanelInspector.WonderPrice(EnginePanelInspector.ClaimThreshold(view.WondersAndProjects))}` Inf)");
        else
        {
            var ownUnfin = view.WondersAndProjects.ArtificialWonders.FirstOrDefault(w =>
                w.ClaimedByEmpireIndex == view.Meta.EmpireIndex &&
                !string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase));
            string claimEngineFlags = !string.IsNullOrWhiteSpace(view.WondersAndProjects.ClaimAnyWonderFailures) &&
                                      !view.WondersAndProjects.ClaimAnyWonderFailures.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? $" [EngineFlags={view.WondersAndProjects.ClaimAnyWonderFailures}]"
                : (ownUnfin != null && !string.IsNullOrWhiteSpace(ownUnfin.ClaimFailureFlags) &&
                   !ownUnfin.ClaimFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? $" [EngineFlags={ownUnfin.ClaimFailureFlags}]" : string.Empty);
            blocked.Add(ownUnfin != null
                ? $"claim_wonder (paused while own {OfficialEnglishLocalization.ToPureEnglishName(ownUnfin.LocalizedName, ownUnfin.DefinitionName)} is `{ownUnfin.Status}` — clears once Built){claimEngineFlags}"
                : $"claim_wonder (needs `{EnginePanelInspector.WonderPrice(EnginePanelInspector.ClaimThreshold(view.WondersAndProjects))}` Inf / eligible unclaimed Wonder){claimEngineFlags}");
        }
        if (EvaluateToolAvailability("enact_civic", view).IsAvailable) open.Add($"enact_civic (`{LiveSocietyReadout.Price(view.CultureAndCivics)}` Inf)");
        if (EvaluateToolAvailability("repeal_civic", view).IsAvailable) open.Add($"repeal_civic (`{LiveSocietyReadout.Price(view.CultureAndCivics,true)}` Inf)");
        if (EvaluateToolAvailability("found_outpost", view).IsAvailable) open.Add("found_outpost");
        if (EvaluateToolAvailability("upgrade_outpost", view).IsAvailable) open.Add("upgrade_outpost");
        if (EvaluateToolAvailability("attach_outpost", view).IsAvailable) open.Add("attach_outpost");
        if (EvaluateToolAvailability("minor_action", view).IsAvailable) open.Add("minor_action (Independent People patronage/treaties)");
        if (EvaluateToolAvailability("use_affinity", view).IsAvailable)
        {
            var targets = view.EraAndCulture.AffinityTargets?.Targets;
            var pi = view.EraAndCulture.PowerInvestor;
            bool hasLiveAffinityData = (targets != null && targets.Count > 0) || pi != null;
            bool usesInfluenceAffinity = hasLiveAffinityData
                ? ((targets != null && targets.Any(t => t.InfluenceCost > 0m)) ||
                   (pi != null && (pi.InfluenceCostExact > 0m || pi.InfluenceCost > 0f ||
                                   (pi.Deposits != null && pi.Deposits.Any(d => d.InfluenceCostExact > 0m || d.InfluenceCost > 0f)))))
                : (view.EraAndCulture.AffinityStatus.ContainsKey("InfluenceCost") ||
                   (!SupportsBridgeVersion(view, 0, 6, 17) &&
                    (string.Equals(view.EraAndCulture.AffinityOrientation, "Aesthete", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(view.EraAndCulture.AffinityOrientation, "Farmer", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(view.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase))));
            if (usesInfluenceAffinity) open.Add($"use_affinity ({view.EraAndCulture.AffinityOrientation})");
        }
        string openStr = open.Count > 0 ? string.Join(", ", open) : "None currently unlocked/open this turn";
        string blockStr = blocked.Count > 0 ? $" | Currently Blocked: {string.Join("; ", blocked)}" : string.Empty;
        return $"Available Now: [{openStr}]{blockStr} *(There is no generic Influence-to-Money/Science/Industry converter; check `view_panel(tab=\"rules\")`.)*";
    }

    /// <summary>
    /// Batch 2 (P0-B): one-line engine placement-site gate for a wonder, from the read-only wonder
    /// placement preview DTO (<see cref="ArtificialWonderDto.ValidPlacementSitesKnown"/>).
    /// Never fabricates a count: not pre-evaluated stays explicit (the claim pre-check runs the engine
    /// evaluation before any Influence is spent).
    /// </summary>
    public static string FormatWonderPlacementPreviewTag(ArtificialWonderDto? w, EmpireCompleteHumanView? view = null)
    {
        if (w == null)
            return "PlacementPreCheck=Unknown";
        if (SupportsBridgeVersion(view,0,6,17))
            return w.IsClaimedByViewer && w.CanPlaceNow==true ? "Select a city to inspect placement" :
                "Placement sites require a claimed wonder and a city selection";
        if (w.ValidPlacementSitesKnown!=true || w.ValidPlacementSiteCount is null or <0)
            return "PlacementPreCheck=NotEvaluated (inspect placement separately before spending Influence)";
        if (w.ValidPlacementSiteCount <= 0)
            return "PlacementPreCheck=BLOCKED(ValidPlacementSiteCount=0 — claiming would have no placement site)";
        string cities = w.ValidPlacementCityCount >= 0 ? $", Cities={w.ValidPlacementCityCount}" : string.Empty;
        string cityBreakdown = view != null ? WonderPlacementSiteRegistry.FormatEngineSiteBreakdown(view, w, includeCoords: true) : string.Empty;
        string namedPart = cityBreakdown.Length > 0 ? $"; EligibleOwnCities: {cityBreakdown}" : string.Empty;
        return $"PlacementPreCheck=READY(ValidPlacementSiteCount={w.ValidPlacementSiteCount}{cities}{namedPart})";
    }

    /// <summary>
    /// Batch 2 (P0-B): structured L4 terrain/placement requirement summary for a wonder
    /// (replaces name→terrain heuristics). Falls back to the legacy free-text requirements (old Bridge).
    /// </summary>
    public static string FormatWonderEngineRequirements(ArtificialWonderDto? w)
    {
        if (w == null)
            return string.Empty;
        string original=w.PlacementRequirements?.Trim()??"";
        if (w.PlacementRulesKnown == false || w.PlacementRulesKnown == true && w.Prerequisites == null)
            return original.Length>0 ? original : "Placement requirements unavailable";
        var parts = new List<string>(6);
        if (original.Length>0)parts.Add(original);
        if (w.Prerequisites is {} facts)
        {
            void Constraint(string field,string? rule,string[]? names=null)
            {
                if (string.IsNullOrWhiteSpace(rule) || rule=="None" && !(names?.Length>0))return;
                parts.Add(field+"="+rule+(names is {Length:>0} ? " ["+string.Join(", ",names)+"]":""));
            }
            Constraint("Oceanic",facts.Oceanic);
            Constraint("Terrain",facts.Terrain,facts.TerrainTypes);
            Constraint("Mountain",facts.Mountain);
            Constraint("River",facts.River);
            Constraint("Biome",facts.Biome,facts.BiomeNames);
            Constraint("PointOfInterest",facts.PointOfInterest,facts.PointOfInterestNames);
            Constraint("Cliff",facts.Cliff);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(w.TerrainRequirementSummary))parts.Add(w.TerrainRequirementSummary);
            if (w.RequiresRiver) parts.Add("River");
            if (w.RequiresMountain) parts.Add("Mountain");
            if (w.RequiresCoastalWater == true) parts.Add("CoastalWater/Lake");
            if (w.RequiresLuxuryDeposit) parts.Add("LuxuryDeposit");
        }
        if (w.ExtractResource) parts.Add("ExtractsResource");
        if (w.IsHolySite) parts.Add("HolySite");
        if (!string.IsNullOrWhiteSpace(w.ProvidedResourceName))
            parts.Add($"Provides={OfficialEnglishLocalization.FormatDefinitionLabel(null, w.ProvidedResourceName)}{(w.ProvidedAccessCount >= 0 ? $"+{w.ProvidedAccessCount}" : string.Empty)}");
        if (parts.Count == 0)
            return w.Prerequisites == null ? w.PlacementRequirements ?? string.Empty : "No terrain constraints reported";
        return string.Join(" | ", parts.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>v0.6.7 (C-H3): extracted engine <see cref="TenetTierInfoDto"/> row for one tier; null = unknown.</summary>
    public static TenetTierInfoDto? ResolveTenetTierInfo(ReligionCompleteState? religion, int tierIndex) =>
        (religion?.TenetTiers == null || tierIndex < 0)
            ? null
            : religion.TenetTiers.FirstOrDefault(tier => tier != null && tier.TierIndex == tierIndex);

    /// <summary>@native-sentinel v0.6.7 (C-H3) / v0.6.8 (V67-H8): current state-religion tier (KnownReligions, adopted Tenets, or TenetTiers next-tier inference); -1 = unknown.</summary>
    public static int ResolveCurrentTenetTier(ReligionCompleteState? religion,EmpireCompleteHumanView? view=null)
    {
        if (religion == null || religion.StateReligionIndex < 0) return -1;
        if (religion.CurrentTierIndex is int nativeTier)return nativeTier;
        int current = -1;
        var known = religion.KnownReligions?.FirstOrDefault(r => r != null && r.ReligionIndex == religion.StateReligionIndex);
        if (known != null && known.Tier >= 0) current = known.Tier;
        if (view!=null && LiveSocietyReadout.Current(view))return current;
        if (religion.Tenets != null)
        {
            foreach (var tenet in religion.Tenets)
                if (tenet != null && tenet.TierIndex > current && (tenet.OwnerReligionIndex == religion.StateReligionIndex ||
                    known?.AdoptedTenetNames?.Contains(tenet.DefinitionName, StringComparer.OrdinalIgnoreCase) == true))
                    current = tenet.TierIndex;
        }
        if (religion.TenetTiers != null)
        {
            foreach (var tier in religion.TenetTiers)
            {
                if (tier == null || tier.TierIndex <= 0) continue;
                string f = tier.FailureFlags ?? string.Empty;
                if (f.Contains("NoStateReligion", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains("EmpireAtheist", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains("NotReligiousLeader", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains("TenetTierUnavailable", StringComparison.OrdinalIgnoreCase))
                    continue;
                bool isNextTier = tier.CanChoose == true ||
                    f.Contains("NotEnoughFollowers", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains("NoAvailableTenetInTier", StringComparison.OrdinalIgnoreCase);
                if (isNextTier && tier.TierIndex - 1 > current)
                    current = tier.TierIndex - 1;
            }
        }
        return current;
    }

    /// <summary>@native-sentinel v0.6.7 (C-H3): engine <c>TenetTierInfo.NumberOfRemainingTenets</c> for a tier; -1 = unknown.</summary>
    public static int ResolveTenetTierRemainingTenets(ReligionCompleteState? religion, int tierIndex) =>
        ResolveTenetTierInfo(religion, tierIndex)?.NumberOfRemainingTenets is int rem ? rem : -1;

    public static int? ResolveTenetTierRemainingTenetsExact(ReligionCompleteState? religion, int tierIndex) =>
        ResolveTenetTierInfo(religion, tierIndex)?.NumberOfRemainingTenets;

    // =========================================================================
    // Batch 2 (P0-B): excluded-tool reason → next-step hint + [L2.1] summary line.
    // Moved here from ActionAvailabilityEvaluator.cs to keep that file below the 1,000-line cap.
    // =========================================================================

    /// <summary>
    /// Reason→next-step hint used by <see cref="FormatToolAvailabilitySummary"/>; reason prefixes are
    /// matched before any "(" parameters. Empty = no hint (raw reason is shown).
    /// </summary>
    public static string ResolveAvailabilityReasonHint(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return string.Empty;
        string key = reason.Trim();
        int paren = key.IndexOf('(');
        if (paren > 0)
            key = key[..paren];
        if (AvailabilityReasonHints.TryGetValue(key, out string? hint))
            return hint;
        // Parameterised reason families (e.g. NextTenetTier2Requires25Followers, NotReligionLeader(Leader=E1)).
        foreach (var (prefix, familyHint) in AvailabilityReasonHintPrefixes)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return familyHint;
        }
        return string.Empty;
    }

    // =========================================================================
    // Batch 3 (P1): next-Era culture transition + unit spawn position actionability.
    // Pure DTO projections of the viewer-own Bridge facts (no engine calls, no foreign data),
    // shared by ActionAvailabilityEvaluator gates, the hard-lock HUD and the panels so the
    // vocabulary stays identical everywhere.
    // =========================================================================

    /// <summary>
    /// Batch 3 (P1): true when this empire has a next-Era culture choice that is CHOSEN (reserved,
    /// locking the culture) but NOT yet confirmed. Primary source is the Batch-3
    /// <see cref="NextFactionChoiceDto"/> (<c>IsChosen &amp;&amp; !IsConfirmed</c>); the legacy
    /// <c>HasChosenNextFaction &amp;&amp; !IsNextFactionConfirmed</c> pair is kept as a fallback so
    /// older snapshots / fixtures and the same-turn wake-up path share one truth table (the two
    /// sources can briefly disagree right after a mutation because the AI snapshot and the
    /// GameSnapshot refresh on different frames — recon B1.6).
    /// </summary>
    public static bool HasPendingUnconfirmedCultureChoice(EmpireCompleteHumanView? v)
    {
        var ec = v?.EraAndCulture;
        if (ec == null)
            return false;
        return ec.HasReservation() && !ec.MissingChoiceDetails() && ec.Confirmation() == false;
    }

    /// <summary>
    /// Batch 3 (P1): reserved next-Era culture DefinitionName from the consolidated DTO with the
    /// legacy <c>NextFactionName</c> fallback; empty when nothing is chosen / unknown.
    /// </summary>
    public static string ResolvePendingCultureChoiceName(EmpireCompleteHumanView? v)
    {
        var ec = v?.EraAndCulture;
        if (ec == null)
            return string.Empty;
        var choice = ec.NextFactionChoice;
        if (choice != null && !string.IsNullOrWhiteSpace(choice.NextFactionName))
            return choice.NextFactionName.Trim();
        return ec.NextFactionName?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Batch 3 (P1): compact <c>, Culture=X</c> suffix for availability reasons (empty when unknown),
    /// so exclusion telemetry names the reserved culture without leaking anything foreign.
    /// </summary>
    public static string FormatCultureChoiceNameSuffix(EmpireCompleteHumanView? v)
    {
        string name = ResolvePendingCultureChoiceName(v);
        return string.IsNullOrEmpty(name) ? string.Empty : $", Culture={name}";
    }

    /// <summary>
    /// Batch 3 (P1): dynamic availability of the new Zone B <c>culture_transition</c> tool
    /// (confirm / cancel a pending next-Era culture choice). Mounted only while a choice is
    /// chosen-but-unconfirmed — the same window in which the human NextFactionChoice panel shows its
    /// confirm/cancel buttons. The op hint comes from <see cref="NextFactionChoiceDto.CanConfirm"/> /
    /// <see cref="NextFactionChoiceDto.CanCancel"/>; the engine validator truth table for a pending
    /// choice is `nextFactionName non-empty &amp;&amp; !isNextFactionConfirmed` for BOTH confirm and
    /// cancel. Only advertise buttons the corresponding native validator reports available.
    /// </summary>
    public static (bool IsAvailable, string Reason) EvaluateCultureTransitionAvailability(EmpireCompleteHumanView? v)
    {
        if (!SupportsV063(v))
            return (false, "RequiresBridgeV063");

        var ec = v!.EraAndCulture;
        var choice = ec.NextFactionChoice;
        if (ec.MissingChoiceDetails())
            return (false, "PendingChoiceDetailsUnavailable");
        if (!HasPendingUnconfirmedCultureChoice(v))
        {
            bool confirmedNow = ec.HasReservation() && ec.Confirmation()==true;
            return confirmedNow
                ? (false, "NextEraAlreadyConfirmed(CultureAlreadyConfirmed: no pending culture_transition; the choice is confirmed and applies at turn end)")
                : (false, "NoPendingUnconfirmedCulture");
        }

        var ops = new List<string>(2);
        if (choice?.CanConfirm == true) ops.Add("confirm");
        if (choice?.CanCancel == true) ops.Add("cancel");
        if (ops.Count == 0)
            return (false, choice?.CanCancel==false && choice.CanConfirm==false ?
                "CultureButtonsUnavailable" : "CultureButtonsUnknown");

        var details = new List<string>(3) { $"ops={string.Join("|", ops)}" };
        string name = ResolvePendingCultureChoiceName(v);
        if (name.Length > 0)
            details.Add($"Culture={name}");
        if (LiveSocietyReadout.ObservedCultureTurn(v) is int first)
            details.Add($"FirstObservedPendingTurn={first}");
        else if (!LiveSocietyReadout.Current(v) && choice?.PendingSinceTurn > 0)
            details.Add($"PendingSinceTurn={choice.PendingSinceTurn}");
        string flags = LiveSocietyReadout.Current(v) ? string.Empty : choice?.FailureFlags?.Trim() ?? string.Empty;
        if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
            details.Add($"Flags={flags}");
        return (true, $"PendingCultureConfirmation({string.Join(", ", details)})");
    }

    /// <summary>
    /// Batch 3 (P1): dynamic availability of the new Zone B <c>change_unit_spawn_position</c> tool.
    /// Human-UI parity gate (recon `3.6): a spawn pin is clickable ONLY when its engine
    /// <c>ConstructionFailureFlags == None</c> (DTO <see cref="AvailableSpawnDto.CanSelectNow"/>), and the
    /// order is legal only for own settlements with <c>SettlementStatus == City</c> (Camps / being-settled
    /// outposts cannot re-point spawn). The action is useful only when a READY alternative pin exists that
    /// is NOT the currently selected one (moving a pin onto itself is a no-op order). Fail-closed on old
    /// Bridge snapshots: no UnitSpawnSlots / CanSelectNow flags → hidden with a version or data reason.
    /// </summary>
    public static (bool IsAvailable, string Reason) EvaluateChangeUnitSpawnPositionAvailability(EmpireCompleteHumanView? v)
    {
        if (!SupportsV063(v))
            return (false, "RequiresBridgeV063");

        var cities = (v?.Settlements ?? new List<SettlementCompleteState>())
            .Where(s => s != null && string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (cities.Count == 0)
            return (false, "NoSpawnSlotAvailable(NoCityWithSpawnDistricts: no own settlement with Status=City)");

        bool anyCityWithSlots = false;
        bool anyCityWithReadySlot = false;
        bool anyUnselectedReadyCandidate = false;
        string firstCityEvidence = string.Empty;

        foreach (var city in cities)
        {
            var slots = city.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>();
            var candidates = city.AvailableSpawns ?? new List<AvailableSpawnDto>();
            if (slots.Count > 0)
            {
                anyCityWithSlots = true;
                if (firstCityEvidence.Length == 0)
                    firstCityEvidence = $"cityId={city.SettlementGuid}, slots={slots.Count}, READY={SummarizeReadySpawnSlotTypes(city)}";
            }

            bool readySlot = slots.Any(s => s != null && s.CanSelectNow);
            bool readyAlternative = candidates.Any(sp => sp != null && sp.CanSelectNow && !sp.IsSelected);
            anyCityWithReadySlot |= readySlot;
            anyUnselectedReadyCandidate |= readyAlternative;
            if (readySlot && readyAlternative)
                return (true, $"HasAlternativeReadySpawnPoint(cityId={city.SettlementGuid}, READY={SummarizeReadySpawnSlotTypes(city)})");
        }

        if (!anyCityWithSlots)
            return (false, "NoSpawnSlotAvailable(BridgeLacksSpawnFacts: own-City spawn slots/pins are extracted by Bridge v0.6.3+)");
        if (!anyCityWithReadySlot && anyUnselectedReadyCandidate)
            return (false, "NoSpawnSlotAvailable(SpawnSlotFactsIncomplete: selectable pin exists but no spawn slot reports CanSelectNow)");
        if (!anyCityWithReadySlot)
            return (false, "NoSpawnSlotAvailable(AllSpawnPinsBlocked: every spawn pin carries engine failure flags)");
        if (!anyUnselectedReadyCandidate)
            return (false, "NoAlternativeSelectableSpawnPoint(the current spawn pin is already the only READY pin)");
        return (false, $"NoSpawnSlotAvailable(SpawnSlotFactsIncomplete: {firstCityEvidence})");
    }

    /// <summary>
    /// Comma-joined spawn types of this settlement's slots that currently have a selectable candidate
    /// (e.g. <c>"Land|Maritime"</c>); <c>"none"</c> when nothing is ready. Panel/telemetry helper only.
    /// </summary>
    public static string SummarizeReadySpawnSlotTypes(SettlementCompleteState? city)
    {
        if (city?.UnitSpawnSlots == null || city.UnitSpawnSlots.Count == 0)
            return "none";
        var types = city.UnitSpawnSlots
            .Where(s => s != null && s.CanSelectNow && !string.IsNullOrWhiteSpace(s.UnitSpawnType))
            .Select(s => s.UnitSpawnType.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return types.Count > 0 ? string.Join("|", types) : "none";
    }

    private static readonly (string Prefix, string Hint)[] AvailabilityReasonHintPrefixes =
    {
        ("NextTenetTier", "increase state-religion followers to unlock the next tenet tier"),
        ("NotReligionLeader", "you must lead the state religion to pick tenets"),
        ("ReligionLockedByIrreligion", "religion is locked by an enacted Irreligion civic"),
        ("AffinityOnCooldown", "affinity ability is on cooldown; wait for it to expire"),
        ("AffinityModeActiveLocked", "affinity mode is active; toggle it off on the earliest legal turn"),
        ("AffinityBlocked", "affinity action is blocked; check its failure flags in [L2.3]"),
        ("NoEligibleAffinityCityTarget", "no eligible city target for the affinity action right now"),
        ("PendingCultureConfirmation", "use culture_transition with the exact pending target and an available op this turn"),
    };

    private static readonly Dictionary<string, string> AvailabilityReasonHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NoProducingCities"] = "found/upgrade an outpost or wait for a settlement to complete",
        ["NoAffordableQueuedOrAvailableCityBuyout"] = "queue then buy out with Money/Population, or wait for queue progress",
        ["NoUnlockedArmy"] = "no unlocked army; finish its current action/battle first",
        ["NoUnlockedArmies"] = "no unlocked army; finish its current action/battle first",
        ["NoUnlockedArmyWithMovementPoints"] = "wait for MP to regenerate or use an army that still has MP",
        ["NoUnlockedArmyOrActionableHealUpgrade"] = "armies are locked and no unit can heal/upgrade now",
        ["NoVisibleHostileTargetOrActiveWar"] = "no visible hostile target and no active war; scout or declare war",
        ["NoActiveBattle"] = "no active battle to command",
        ["NoActiveSiege"] = "no own/visible siege to command",
        ["NoCityAdminActionAvailable"] = "wait for cooldown/unlock; inspect view_panel(tab='cities')",
        ["NoCompletedCampOutposts"] = "complete an outpost (Camp) first, then buy its extractor with Influence",
        ["InsufficientInfluence"] = "bank more Influence or pick an affordable target",
        ["ZeroInfluence"] = "wait for Influence income",
        ["ZeroMoney"] = "wait for Money income",
        ["NoResearchableTechnologyNow"] = "queue is empty and every remaining tech is locked; wait for prerequisites/era",
        ["NoClaimableWonderNow"] = "no wonder is claimable now; see wonder thresholds/flags in [L2.8]",
        ["NoClaimableWonderWithValidPlacementSite"] = "claimable wonder has 0 engine-valid placement sites; choose another wonder",
        ["NoEnactableCivic"] = "no enactable civic yet; wait for unlock/affordability",
        ["NoRepealableEnactedCivicOrCannotAffordRepeal"] = "civic is irreversible or blocked by an enacted child civic",
        ["NoDevelopableDepositDiagnostics"] = "per-deposit READY/LOCKED rows are in [L2.4] / view_panel(tab='cities')",
        ["NoInvestableDepositDiagnostics"] = "no investable deposit for the Merchant affinity right now",
        ["NoAffordableUnextractedUnlockedDepositInCompletedCamps"] = "needs an unlocked+revealed deposit in a completed Camp plus Influence",
        ["MerchantPowerInvestorDepositReady"] = string.Empty,
        ["NoRevealedEligibleDepositForPowerInvestor"] = "reveal an eligible deposit (scout fogged tiles) first",
        ["NextEraLocked"] = "earn more Era Stars before advancing",
        ["NextEraAlreadyConfirmed"] = "next-era culture is already confirmed; it applies at Turn End and cannot be cancelled",
        ["NoPendingUnconfirmedCulture"] = "no unconfirmed culture choice is pending; use advance_era to adopt a next-Era culture",
        ["NoSpawnSlotAvailable"] = "no own City has a READY spawn pin; build the matching spawn district or clear the pin's failure flags first",
        ["NoAlternativeSelectableSpawnPoint"] = "the current spawn pin is already the only READY candidate; nothing to move",
        ["HasAlternativeReadySpawnPoint"] = string.Empty,
        ["NoPendingEvents"] = "no pending narrative choice",
        ["NoTier0TenetOpen"] = "no open Tier-0 tenet for a new religion",
        ["NoAvailableUnclaimedTenets"] = "no unclaimed tenet is open in the current tier",
        ["FirstReligionUnavailable"] = "your empire has not unlocked religion founding yet",
        ["MaxTenetTierReached"] = "no higher tenet tier exists in this game",
        ["StateReligionHasNoLeader"] = "the state religion has no leader yet; found/lead a religion first",
        ["NoExploredUnclaimedLandTerritory"] = "explore fog for an unclaimed territory, or wait for a claimable one",
        ["NoBuyableForeignResources"] = "no buyable foreign resource access now; check trade offers/embargoes",
        ["NoMetEmpires"] = "not met any major empire yet; scout to make contact",
        ["NoMetMajorEmpires"] = "not met any major empire yet; scout to make contact",
        ["NoKnownMinorFactions"] = "no Independent People known yet; explore to meet them",
        ["NeolithicNoTechTree"] = "research unlocks in Era 1; advance era first",
        ["NeolithicNoReligion"] = "religion unlocks in Era 1; advance era first",
        ["NeolithicNoActiveAffinity"] = "affinity unlocks in Era 1+; advance era first",
        ["RequiresBothCityAndCompletedOutpost"] = "needs at least one City settlement and one completed Camp",
        ["AttachCampsNotUnlocked"] = "unlock Camp attachment via tech/civic first",
    };

    /// <summary>
    /// Batch 2 (P0-B): one-line "why tools are hidden this turn" summary for <c>[L2.1]</c> prompts
    /// (consumed by Prompts/TurnPromptAssembler as a thin delegate). Filters out fixed tools,
    /// bridge-version reasons and domain rows that are already explained ([L2.3] affinity /
    /// [L2.9] 0-MP attack), maps each reason to a concrete next-step hint, caps at 6 entries /
    /// 600 chars (then "+N more"). Returns empty string when nothing useful remains.
    /// Pure function: identical for all four empires (no foreign/private data).
    /// </summary>
    public static string FormatToolAvailabilitySummary(
        IReadOnlyDictionary<string, string>? excludedTools,
        EmpireCompleteHumanView? view = null,
        int maxEntries = 6,
        int maxChars = 600)
    {
        if (excludedTools == null || excludedTools.Count == 0)
            return string.Empty;

        // Domain rows that the prompt already explains elsewhere: repeating them wastes tokens.
        // v0.6.5 (RND-020): battle_command is deliberately NOT filtered any more — when a battle exists but
        // the palette dropped the tool (mid-turn refresh race), the model must see exactly why.
        var alreadyExplained = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "use_affinity", "attack", "resolve_event", "end_turn"
        };

        // Patrol #116 (FB#109) + v0.6.5 (RND-020): prioritize action-blocking tools ahead of late-game Era 5-6 /
        // niche tools so claim_wonder / battle_command / siege_command / advance_era / outpost reasons are never
        // buried inside `(+N more)`. The cap (6 entries / 600 chars) is unchanged.
        var highPriorityHiddenTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "claim_wonder", "battle_command", "siege_command",
            "found_outpost", "upgrade_outpost", "attach_outpost",
            "advance_era", "enact_civic", "pick_tenet", "trade_buy"
        };
        var rows = new List<string>();
        int omitted = 0;
        foreach (var kv in excludedTools
            .OrderBy(k => highPriorityHiddenTools.Contains(k.Key) ? 0 : 1)
            .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (alreadyExplained.Contains(kv.Key))
                continue;
            string reason = kv.Value ?? string.Empty;
            if (reason.Length == 0 ||
                reason.StartsWith("FixedTool", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("ConsumedOnceThisTurn", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("RequiresBridgeV050", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("RequiresBridgeV063", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("OutpostInfluenceBuyoutRequiresBridgeV0", StringComparison.OrdinalIgnoreCase) ||
                reason.StartsWith("InMemoryBridgeV0", StringComparison.OrdinalIgnoreCase))
                continue;

            if (rows.Count >= Math.Max(1, maxEntries))
            {
                omitted++;
                continue;
            }
            int maxReasonChars = maxChars > 600 ? Math.Min(240, Math.Max(72, maxChars / 8)) : 72;
            string hint = ResolveAvailabilityReasonHint(reason);
            rows.Add($"`{kv.Key}`={ShortenAvailabilityText(reason, maxReasonChars)}{(hint.Length > 0 ? $" → {hint}" : string.Empty)}");
        }
        if (rows.Count == 0)
            return string.Empty;

        int effectiveMaxChars = Math.Max(120, maxChars);
        string Build()
        {
            string body = string.Join("; ", rows);
            if (omitted > 0)
                body += $"; (+{omitted} more)";
            return $"- **Unavailable Actions This Turn (`tool` hidden)**: {body}";
        }
        string text = Build();
        while (rows.Count > 1 && text.Length > effectiveMaxChars)
        {
            rows.RemoveAt(rows.Count - 1);
            omitted++;
            text = Build();
        }
        return text.Length > effectiveMaxChars ? string.Empty : text;
    }

    public static bool IsGrievanceActionableNow(EmpireCompleteHumanView? view, GrievanceDto? g, out string blockCode, out string blockDetail, string? requestedAction = null)
    {
        blockCode = string.Empty;
        blockDetail = string.Empty;
        if (view?.Diplomacy == null || g == null) { blockCode = "GrievanceNotFound"; blockDetail = "Grievance not present in live diplomacy snapshot."; return false; }
        if (g.AggrievedEmpireIndex != view.Meta.EmpireIndex) { blockCode = "NotGrievanceHolder"; blockDetail = $"Only the aggrieved empire (E{g.AggrievedEmpireIndex}) can demand or renounce this grievance."; return false; }
        if (g.LinkedDemandIndex >= 0) { blockCode = "GrievanceAlreadyDemanded"; blockDetail = $"Already linked to outgoing Demand #{g.LinkedDemandIndex} (Status=`{g.Status}`; manage via `demand` / `withdraw_demand`, cannot demand or renounce again)."; return false; }
        if (g.Renounced == true) { blockCode = "GrievanceRenounced"; blockDetail = $"Grievance was already renounced (Status=`{g.Status}`)."; return false; }
        if (g.OverridedByDemand == true) { blockCode = "GrievanceOverriddenByDemand"; blockDetail = $"Grievance is overridden by an active Demand (Status=`{g.Status}`)."; return false; }
        if (!string.Equals(g.Status, "Active", StringComparison.OrdinalIgnoreCase)) { blockCode = "GrievanceNotActive"; blockDetail = $"Grievance status is `{g.Status}` (must be `Active`; already renounced, demanded, or superseded)."; return false; }
        if (view.EraAndCulture.CurrentEraIndex == 0 && !LiveSocietyReadout.Current(view)) { blockCode = "InPrehistory"; blockDetail = "Grievance demand/renounce actions are locked in Neolithic Era 0 (`InPrehistory`)."; return false; }
        var relations = view.Diplomacy.MajorRelations ?? new List<MajorDiplomaticRelationDto>();
        var rel = relations.FirstOrDefault(r => r.OtherEmpireIndex == g.OffenderEmpireIndex);
        if (rel == null || !DiplomaticViewerRules.CanReadGrievance(view, g)) { blockCode = "EmpireNotFormallyMet"; blockDetail = "The current grievance or its diplomatic contact is unavailable."; return false; }
        if (rel.IsAtWar==true || string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase)) { blockCode = "GrievanceLockedAtWar"; blockDetail = $"HUMANKIND locks all Grievance demand/renounce actions while AT WAR with Empire #{g.OffenderEmpireIndex} (`DiplomaticState_War` returns `WrongDiplomaticAction`; grievances pause until Peace/Surrender)."; return false; }
        if (LiveSocietyReadout.Current(view) || view.Diplomacy.GrievanceViewerEmpireIndex >= 0 || rel.GrievanceOpportunities?.Count > 0)
            return CheckGrievanceRows(view, rel, g, requestedAction, out blockCode, out blockDetail);
        if (!string.IsNullOrWhiteSpace(rel.DiplomaticState) && !rel.DiplomaticState.Equals("Peace", StringComparison.OrdinalIgnoreCase) && !rel.DiplomaticState.Equals("Alliance", StringComparison.OrdinalIgnoreCase) && !rel.DiplomaticState.Equals("VassalToLiege", StringComparison.OrdinalIgnoreCase))
        { blockCode = "GrievanceLockedInState"; blockDetail = $"Diplomatic state with Empire #{g.OffenderEmpireIndex} is `{rel.DiplomaticState}` (grievance actions require `Peace`, `Alliance`, or `VassalToLiege`)."; return false; }
        if (rel.OtherEraIndex == 0 && view.Meta.Turn > 1) { blockCode = "InPrehistory"; blockDetail = $"Empire #{g.OffenderEmpireIndex} is still in Neolithic Era 0 (`InPrehistory`)."; return false; }
        if (rel.PendingTreatyPropositions != null && rel.PendingTreatyPropositions.Any(tp => EnginePanelInspector.IsActivePendingAgreementStatus(tp.PropositionStatus)))
        { blockCode = "OnGoingProposition"; blockDetail = $"An active pending Treaty proposition with Empire #{g.OffenderEmpireIndex} locks grievance actions (`OnGoingProposition`)."; return false; }
        if (view.Diplomacy.SurrenderPropositions != null && view.Diplomacy.SurrenderPropositions.Any(sp => IsAllocatedSurrenderProposition(sp) && (sp.WinnerEmpireIndex == g.OffenderEmpireIndex || sp.LoserEmpireIndex == g.OffenderEmpireIndex)))
        { blockCode = "OnGoingSurrenderProposition"; blockDetail = $"An active Surrender proposition with Empire #{g.OffenderEmpireIndex} locks grievance actions (`OnGoingSurrenderProposition`)."; return false; }
        return true;
    }
}
