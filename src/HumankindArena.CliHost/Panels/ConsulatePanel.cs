using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static bool ConsulateRecordVisible(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r)
    {
        var p=r.PendingConsulateProposition;
        return p!=null && !DiplomaticViewerRules.PartialContact(r) &&
            DiplomaticViewerRules.IsBilateralProposal(v.Meta.EmpireIndex,r.OtherEmpireIndex,p.InitiatorEmpireIndex,p.SignerEmpireIndex) &&
            (!LiveSocietyReadout.Current(v) || ConsulateChoice.ScopedAgreements(v.Meta,r,v.Diplomacy.ExpansionActive));
    }

    public static bool IncomingConsulate(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r) =>
        v.Diplomacy.ExpansionActive!=false && ConsulateRecordVisible(v,r) && ConsulateBinding.Incoming(v.Meta,r);

    public static string ConsulateProposalLine(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r,
        bool includeHistory=false)
    {
        if (!ConsulateRecordVisible(v,r))return "";
        var p=r.PendingConsulateProposition!;
        if (!includeHistory && p.Status is not ("Proposed" or "Countered"))return "";
        string turn=p.TurnProposed>=0?$"T{p.TurnProposed}":"turn unknown";
        string record=$"E{r.OtherEmpireIndex} · {p.AgreementType} ({p.Status}, {turn}, initiator E{p.InitiatorEmpireIndex}, "+
            $"signer E{p.SignerEmpireIndex}, reported Bribe={DiplomacyNumbers.Amount(p.BribeExact,p.Bribe)}).";
        if (IncomingConsulate(v,r))
        {
            var choices=v.Diplomacy.ExpansionActive==true
                ? r.ConsulateOptions.Where(x=>ConsulateChoice.Offered(v.Meta,r,x))
                    .Select(x=>x.Action).Distinct().ToArray() : [];
            string reply=choices.Length==0 ? "No enabled reply confirmed. Recheck diplomacy." :
                $"Use `consulate_action(op=\"agreement\", empireId={r.OtherEmpireIndex}, agreement=\"{p.AgreementType}\", "+
                $"action={string.Join(" | ",choices.Select(n=>$"\"{n}\""))})`.";
            return "**[Incoming Consulate Proposal]** "+record+" "+reply;
        }
        if (p.Status=="Proposed" && p.InitiatorEmpireIndex==v.Meta.EmpireIndex && p.SignerEmpireIndex==r.OtherEmpireIndex)
            return "**[Outbound Consulate Proposal]** "+record+" Awaiting the other empire.";
        return "**[Consulate record]** "+record+" Read-only. No reply button.";
    }

    public static bool GiftReplyOffered(EmpireCompleteHumanView v,int peer,string action)
    {
        if (action is not ("AcceptGift" or "RefuseGift") || !DiplomaticViewerRules.KnowsMajor(v.Meta,peer))return false;
        var incoming=BilateralOrderRules.Incoming(v,peer);
        if (incoming==null || (action=="AcceptGift" && !GiftBinding.HasContents(incoming)))return false;
        var r=v.Diplomacy.MajorRelations.FirstOrDefault(x=>x.OtherEmpireIndex==peer);
        return r?.AvailableActions.Any(x=>x.Action==action && x.IsAvailable && x.CanAfford &&
            (string.IsNullOrEmpty(x.FailureFlags) || x.FailureFlags=="None"))==true;
    }

    internal static string GiftReplies(EmpireCompleteHumanView v,int peer)
    {
        var choices=new[]{"AcceptGift","RefuseGift"}.Where(n=>GiftReplyOffered(v,peer,n)).Select(n=>$"\"{n}\"").ToArray();
        return choices.Length>0 ? $"Use `diplomacy(empireId={peer}, action={string.Join(" | ",choices)})`." :
            "No enabled gift reply confirmed. Recheck the diplomacy panel.";
    }

    internal static string CurrentConsulate(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r)
    {
        if (v.Diplomacy.ExpansionActive!=true || r.OtherIsAlive!=true ||
            !DiplomaticViewerRules.KnowsMajor(v.Meta,r.OtherEmpireIndex))return "";
        var cells=ConsulateChoice.ScopedAgreements(v.Meta,r,v.Diplomacy.ExpansionActive)
            ? r.ConsulateOptions.Where(x=>ConsulateBinding.PanelButton(v.Meta,r,x)).ToList() : [];
        var rows=cells.Where(x=>ConsulateChoice.Offered(v.Meta,r,x))
            .GroupBy(x=>x.Agreement).Select(x=>x.Key+" ["+string.Join(", ",x.Select(a=>a.Action))+"]").ToList();
        var visibleLeverage=r.LeverageActions.Where(ConsulateChoice.VisibleItem).ToList();
        var leverage=visibleLeverage.Where(x=>v.Diplomacy.HasConsulate && ConsulateChoice.AvailableFor(r,x)).Select(x=>
            $"{x.Name} ({ConsulateChoice.Cost(x)} LP, effect {ConsulateChoice.Effect(x)?.ToString("+0.############################;-0.############################;0") ?? "unknown"}"+
            (x.DurationTurns>=0?$", duration {x.DurationTurns}t":"")+")").ToList();
        var text=new List<string>();
        if (rows.Count>0)text.Add($"- consulate_action · op=agreement, empireId={r.OtherEmpireIndex}, agreement and actions · "+
            string.Join(", ",rows));
        if (cells.Any(x=>x.Action=="Propose") ||
            (r.ConsulatePanelProposeInfluence.HasValue || r.ConsulateOrderProposeInfluence.HasValue) &&
            ConsulateChoice.ScopedAgreements(v.Meta,r,v.Diplomacy.ExpansionActive))
            text.Add("- Propose influence · panel quote "+DiplomacyNumbers.Amount(r.ConsulatePanelProposeInfluence,null)+
                ", order quote "+DiplomacyNumbers.Amount(r.ConsulateOrderProposeInfluence,null)+".");
        var disabled=cells.Where(x=>x.Flags!="None").GroupBy(x=>new{x.Action,x.Flags})
            .Select(g=>$"{g.Key.Action} [{string.Join(", ",g.Select(x=>x.Agreement))}] · {g.Key.Flags}").ToArray();
        if (disabled.Length!=0)text.Add("- Disabled consulate controls · "+string.Join(" / ",disabled));
        if (leverage.Count>0)text.Add($"- op=leverage, empireId={r.OtherEmpireIndex}, available action · "+string.Join(", ",leverage));
        if (r.LeverageUsedThisTurn is bool usedNow)
            text.Add($"- Leverage used at this embassy in T{v.Meta.Turn} · {usedNow}.");
        if (visibleLeverage.Any(x=>x.FailureFlags?.Contains("ActionNotReady",StringComparison.Ordinal)==true))
            text.Add("- ActionNotReady. Recheck the current engine flags before using leverage.");
        var used=visibleLeverage.Where(x=>x.LastUsedTurn>0 && x.LastUsedTurn<=v.Meta.Turn)
            .Select(x=>$"{x.Name} T{x.LastUsedTurn}").ToArray();
        if (used.Length>0)text.Add("- Last use with this partner · "+string.Join(", ",used));
        if (r.IsFullyKnown==true && !DiplomaticViewerRules.PartialContact(r))
            AppendConsulateLiveEconomy(text, v, r);
        return string.Join("\n",text);
    }

    private static void AppendConsulateLiveEconomy(List<string> text, EmpireCompleteHumanView v, MajorDiplomaticRelationDto r)
    {
        static string Exact(decimal n) => n.ToString("G29", CultureInfo.InvariantCulture);
        static string Signed(decimal n) => n.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture);

        var economyParts = new List<string>();
        if (r.LeverageActionPointNetExact is decimal net)
            economyParts.Add($"LeverageNet={Signed(net)} LP/t");
        if (r.LeverageBonusFromExploitedConsulateExact is decimal exploited && exploited != 0m)
            economyParts.Add($"ExploitedConsulateBonus={Signed(exploited)} LP/t");
        if (r.MarkArmiesUnwelcomedDurationExact is decimal unwelcomedDur && unwelcomedDur > 0m)
            economyParts.Add($"ExpelArmyDuration={Exact(unwelcomedDur)}t");
        if (economyParts.Count > 0)
            text.Add("- Consulate leverage economy · " + string.Join(", ", economyParts) + ".");

        var bonusParts = new List<string>();
        if (r.SharedTechnologyCostReductionFactorExact is decimal techRed && techRed != 0m)
            bonusParts.Add($"SharedTechCostReductionFactor={Exact(techRed)}");
        if (r.SharedDiplomatLeverageFactorExact is decimal sharedDip && sharedDip != 0m)
            bonusParts.Add($"SharedDiplomatLeverageFactor={Exact(sharedDip)}");
        if (r.SphereAgreementFoodBonusExact is decimal sphereFood && sphereFood != 0m)
            bonusParts.Add($"SphereFoodForOtherBonus={Signed(sphereFood)}");
        if (r.SphereAgreementProductionBonusExact is decimal sphereProd && sphereProd != 0m)
            bonusParts.Add($"SphereProdForOtherBonus={Signed(sphereProd)}");
        if (r.DestroyConsulateMoneyPenaltyExact is decimal destroyPen && destroyPen != 0m)
            bonusParts.Add($"DestroyConsulateMoneyPenalty={Exact(destroyPen)}");
        if (bonusParts.Count > 0)
            text.Add("- Active Consulate agreement bonuses · " + string.Join(", ", bonusParts) + ".");

        if (r.LastTurnInExpelArmyLeverageAction is int expelTurn && expelTurn >= 0)
        {
            text.Add(expelTurn > v.Meta.Turn
                ? $"- Expel-Army leverage effect active until T{expelTurn}."
                : $"- Last Expel-Army leverage effect ended T{expelTurn}.");
        }
        var sharedReq = new DiplomaticDetailRequest
        {
            Viewer = v.Meta.EmpireIndex,
            Partner = r.OtherEmpireIndex,
            GameId = v.Meta.GameId ?? string.Empty,
            LoadId = v.Meta.LoadId ?? string.Empty,
            Turn = v.Meta.Turn,
            Kind = WarDiplomacyDetailChecks.SharedUnitsKind
        };
        if (WarDiplomacyDetailChecks.CanQuerySharedUnits(v, sharedReq, out _))
            text.Add($"- Shared Units preview · `view_panel(tab=\"diplomacy\", targetId=\"{r.OtherEmpireIndex}:shared_units\")`.");
    }

    internal static string DiplomaticZones(EmpireCompleteHumanView v)
    {
        if (v.Diplomacy.ExpansionActive==false)
            return "- **Diplomacy Expansion (*Together We Rule*) DISABLED in this match**: Consulates, Agents, Leverage actions, and International Congress are permanently inactive (base-game diplomacy, grievances, demands, treaties, and wars remain active).";
        var state=v.Diplomacy.Demilitarization;
        if (state==null || !ConsulateChoice.Scoped(v))return "";
        var who=state.ActiveTerritory.HasValue?$" Active in territory {state.ActiveTerritory.Value}.":"";
        string when=state.Duration>=0?$" Duration {state.Duration} turns.":"";
        string next=state.Eligible.Count==0?"No eligible territory listed.":
            "consulate_action(op=\"demilitarize\",territoryId=...) accepts one listed territory · "+string.Join(", ",state.Eligible);
        var reasons=state.TerritoryFlags.Where(x=>x.Value!="None").OrderBy(x=>x.Key)
            .Select(x=>$"{x.Key}={x.Value}").ToList();
        if (reasons.Count>0)next+=" Territory flags · "+string.Join(", ",reasons);
        return $"- Diplomat affinity (`DemilitarizeTerritoryCooldown`, ticks in `BeginTurnPass_DemilitarizedTerritoryUpdate`, NOT end-of-turn `TurnEnd_CollectAffinityGauges`) · cooldown {state.Cooldown?.ToString() ?? "unknown"}, {state.Flags}.{who}{when} {next}";
    }

    private static bool IsFreeGrievanceAction(string? action) =>
        string.Equals(action, "CreateDemand", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(action, "RenounceGrievance", StringComparison.OrdinalIgnoreCase);

    internal static void AppendGrievanceCostAndLeverage(
        List<string> parts,
        GrievanceOpportunityDto opportunity,
        string action,
        bool verbose,
        bool live,
        EmpireCompleteHumanView? view)
    {
        if (!live && opportunity.Cost is float cost && cost >= 0f && !V065RenderFacts.IsEngineSentinel(cost))
            parts.Add($"Cost={V065RenderFacts.FormatEngineNumber(cost, "0.#")}");
        else if (verbose)
            parts.Add(IsFreeGrievanceAction(action) ? "Cost=0 (free)" : "Cost=unknown");

        if (view?.Diplomacy?.ExpansionActive == false)
            return;

        bool isCreateDemand = string.Equals(action, "CreateDemand", StringComparison.OrdinalIgnoreCase);
        if (opportunity.LeveragePointGainExact is decimal gain)
        {
            if (!isCreateDemand || gain != 0m)
                parts.Add($"LP gain={gain:G29}");
        }
        else if (opportunity.LeveragePointGain is float points && points >= 0f && !V065RenderFacts.IsEngineSentinel(points))
        {
            if (!isCreateDemand || points != 0f)
                parts.Add($"LP gain={opportunity.LeveragePointGain:R}");
        }
    }

    internal static void AppendEmbassyLeverageScalars(
        List<string> parts,
        MajorDiplomaticRelationDto relation,
        EmpireCompleteHumanView? view)
    {
        if (view?.Diplomacy?.ExpansionActive == false)
            return;

        if (relation.InstantMoraleGainByLeverageActionReduceWar is float morale && float.IsFinite(morale))
            parts.Add($"ReduceWarMorale={morale.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)}");
        if (relation.RenounceGrievanceLeveragePointExact is decimal gain)
            parts.Add($"RenounceGrievanceLP=+{gain:G29}");
        else if (relation.RenounceGrievanceLeveragePoint is float points && points >= 0f && !V065RenderFacts.IsEngineSentinel(points))
            parts.Add($"RenounceGrievanceLP=+{relation.RenounceGrievanceLeveragePoint:R}");
    }
}
