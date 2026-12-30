using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    /// <summary>FoW-safe territory/city label for surrender terms using only viewer-explored territories.</summary>
    public static string FormatSurrenderTerritoryLabel(EmpireCompleteHumanView view, int territoryIndex)
    {
        if (territoryIndex < 0) return $"Terr#{territoryIndex}";
        var explored = view?.Map?.ExploredTerritories?.Find(t => t != null && t.TerritoryIndex == territoryIndex);
        if (explored == null) return $"Terr#{territoryIndex}";

        string? terrName = !string.IsNullOrWhiteSpace(explored.Name) ? MapIdentity.Name(explored.Name) : null;
        string? cityName = !string.IsNullOrWhiteSpace(explored.SettlementName) ? MapIdentity.Name(explored.SettlementName) : null;
        if (cityName == null && view?.Settlements != null)
        {
            var ownHeld = view.Settlements.Find(s => s != null && s.MainTerritoryIndex == territoryIndex && !string.IsNullOrWhiteSpace(s.Name));
            if (ownHeld != null)
                cityName = MapIdentity.Name(ownHeld.Name);
        }

        if (terrName != null && cityName != null && !string.Equals(terrName, cityName, StringComparison.OrdinalIgnoreCase))
            return $"Terr#{territoryIndex} {terrName} [City: {cityName}]";
        if (cityName != null)
            return $"Terr#{territoryIndex} {cityName}";
        if (terrName != null)
            return $"Terr#{territoryIndex} {terrName}";
        return $"Terr#{territoryIndex}";
    }

    private static void AppendSurrenderTerms(StringBuilder sb,EmpireCompleteHumanView view,string? targetId)
    {
        var dip=view.Diplomacy;
        var activeSurrenders = dip.SurrenderPropositions.Where(sp => sp != null &&
            DiplomaticViewerRules.CanReadSurrender(view.Meta.EmpireIndex, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status) &&
            (!int.TryParse(targetId, out int partnerId) ||
             (sp.WinnerEmpireIndex == view.Meta.EmpireIndex ? sp.LoserEmpireIndex : sp.WinnerEmpireIndex) == partnerId)).ToList();
        if (activeSurrenders.Count > 0)
        {
            string multiBanner = activeSurrenders.Count > 1
                ? $" ({activeSurrenders.Count} separate slots — distinct bilateral wars/drafts; do not merge totals)"
                : string.Empty;
            sb.AppendLine($"### Active War Surrender / Peace Terms (`surrender_terms`){multiBanner}");
            for (int si = 0; si < activeSurrenders.Count; si++)
            {
                var sp = activeSurrenders[si];
                int spPeer = sp.WinnerEmpireIndex == view.Meta.EmpireIndex ? sp.LoserEmpireIndex : sp.WinnerEmpireIndex;
                string slotTag = activeSurrenders.Count > 1
                    ? $"[Slot {si + 1}/{activeSurrenders.Count} vs E{spPeer}{(sp.EditorSlot != null ? $", EditorSlot={sp.EditorSlot}, ReceivesEdits={sp.ReceivesEdits?.ToString() ?? "unknown"}" : ", submitted")}] "
                    : string.Empty;
                sb.AppendLine($"- **Surrender terms** {slotTag}({SurrenderIdentity(sp)}, WinnerWarScore=`{DiplomacyNumbers.Amount(sp.WinnerWarScoreExact,sp.WinnerWarScore,true)}`, DemandCost=`{DiplomacyNumbers.Amount(sp.OverallDemandCostExact,sp.OverallDemandCost)}`, TerritoriesCost=`{DiplomacyNumbers.Amount(sp.IncludedTerritoriesCostExact,sp.IncludedTerritoriesCost)}`{SurrenderBalance.FormatHeaderBalance(sp)})");
                if (SurrenderSelection.IsDraft(sp) && sp.EmpireToFill==view.Meta.EmpireIndex)
                {
                    string operation=SurrenderSelection.ForceSlot(sp)?"force":"propose";
                    int peer=SurrenderSelection.ForceSlot(sp)?sp.LoserEmpireIndex:sp.WinnerEmpireIndex;
                    if (sp.ReceivesEdits==false)
                    {
                        var activePeerDraft = activeSurrenders.FirstOrDefault(other => other != sp &&
                            SurrenderSelection.IsDraft(other) && other.EmpireToFill == view.Meta.EmpireIndex &&
                            other.ReceivesEdits == true &&
                            (other.WinnerEmpireIndex == view.Meta.EmpireIndex ? other.LoserEmpireIndex : other.WinnerEmpireIndex) == peer);
                        string activeHint = activePeerDraft?.EditorSlot != null ? $" (`{activePeerDraft.EditorSlot}`)" : string.Empty;
                        sb.AppendLine($"  - Private draft. Read only while another slot{activeHint} is active.");
                    }
                    else sb.AppendLine($"  - Private draft. Edit listed terms via `surrender_terms(empireId={peer},op=\"{operation}\",submit=false)`. "+
                        "Change one eligible term per call. "+SurrenderBalance.DraftStatus(view,sp));
                }
                else if (SurrenderSelection.ReplyEmpire(sp) is int actor)
                {
                    int sender=actor==sp.LoserEmpireIndex ? sp.WinnerEmpireIndex : sp.LoserEmpireIndex;
                    string when=sp.ProposedAtTurn is int turn && turn>=0 && turn<=view.Meta.Turn ? $" at T{turn}":"";
                    sb.AppendLine(actor==view.Meta.EmpireIndex
                        ? $"  - Received from E{sender}{when}. "+SurrenderBalance.Reply(view,sp,sender)
                        : $"  - Sent to E{actor}{when}. Await their response. The war has not yet ended.");
                }
                else sb.AppendLine("  - The current record does not identify a recipient for a reply.");
                bool editing=SurrenderSelection.IsDraft(sp) && sp.EmpireToFill==view.Meta.EmpireIndex;
                string Territory(SurrenderTerritoryTermDto t)=>$"{FormatSurrenderTerritoryLabel(view,t.TerritoryIndex)} ({t.Connectivity}, cost {DiplomacyNumbers.Amount(t.WarCostExact,t.WarCost)}"+
                    (t.TargetedByDemandCount>0?$", linked demands {t.TargetedByDemandCount}":"")+")";
                var visibleTerms=sp.TerritoryTerms.Where(t=>!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ||
                    SocietyVisibility.Explored(view,t.TerritoryIndex));
                var selected=visibleTerms.Where(t=>t.Included).Select(Territory).ToList();
                sb.AppendLine("  - Included territories "+(selected.Count==0?"none listed":string.Join(", ",selected)));
                if (!editing && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
                    sb.AppendLine("  - Previously listed options "+string.Join(", ",visibleTerms.Where(t=>!t.Included).Select(Territory)));
                if (editing)
                {
                    var choices=visibleTerms.Where(t=>!t.Included && t.FailureFlags=="None").Select(Territory).ToList();
                    sb.AppendLine("  - Eligible additions "+(choices.Count==0?"none listed":string.Join(", ",choices)));
                    foreach(var group in visibleTerms.Where(t=>!t.Included && t.FailureFlags!="None").GroupBy(t=>t.FailureFlags))
                        sb.AppendLine($"  - Unavailable ({(string.IsNullOrEmpty(group.Key)?"reason unknown":group.Key)}{SurrenderBalance.FormatStateFlagHintSuffix(group.Key)}) "+
                            string.Join(", ",group.Select(t=>FormatSurrenderTerritoryLabel(view,t.TerritoryIndex))));
                }
                if (editing && sp.DemandTerms.Count!=0 && sp.ReceivesEdits==true)
                    sb.AppendLine("  - MustIncludeDemands="+(sp.MustIncludeDemands?.ToString()??"unknown")+
                        (sp.MustIncludeDemands==true ? ". The game locks all individual demand switches." : ""));
                foreach(var term in sp.DemandTerms.Where(t=>editing || t.Included))
                {
                    string state=term.Included?"included":"excluded";
                    string status=term.CurrentValidity==null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16)?
                        term.CurrentStatus ?? "current demand unconfirmed":!(term.CurrentValidity ?? term.IsObsolete!=true)?"obsolete":
                        !editing?"submitted":sp.ReceivesEdits==false?"read only":
                        sp.MustIncludeDemands==true?"required":sp.MustIncludeDemands==false && sp.ReceivesEdits==true ?
                            "editable":"switch unconfirmed";
                    sb.AppendLine($"  - Demand#{DemandIdentity.Label(term)} {state} ({status}), {term.GrievanceType} {term.DemandGainType}, "+
                        $"cost per grievance {DiplomacyNumbers.Amount(term.WarCostPerGrievanceExact,term.WarCostPerGrievance)}, grievances "+
                        (term.NumberOfGrievances>=0?term.NumberOfGrievances.ToString():"unknown")+
                        (SocietyVisibility.Explored(view,term.TargetTerritoryIndex)?$", {FormatSurrenderTerritoryLabel(view,term.TargetTerritoryIndex)}":"")+
                        (!string.IsNullOrEmpty(term.TargetGainParamName) && term.DemandGainType!="Territory"?$", terms {term.TargetGainParamName}":"")+
                        (SurrenderLedger.Amount(term) is decimal total?$", Money total {total:0.###}":"")+
                        (term.CurrentValidity==false?$", replacement quote {DiplomacyNumbers.Amount(term.ConversionGainExact,term.ConversionGain,true)}":""));
                }
                string subFlags = string.IsNullOrWhiteSpace(sp.SubmissionFailureFlags) ? "unknown" : sp.SubmissionFailureFlags;
                string subHint = SurrenderBalance.FormatStateFlagHintSuffix(subFlags);
                sb.AppendLine($"  - Money Reparations: Included=`{sp.MoneyRetributionIncluded}` (`{sp.MoneyRetributionCount?.ToString() ?? "unknown"}`x `{DiplomacyNumbers.Amount(sp.MoneyRetributionGainPerExact,sp.MoneyRetributionGainPer)}` Money, Cost=`{DiplomacyNumbers.Amount(sp.MoneyRetributionWarCostPerExact,sp.MoneyRetributionWarCostPer)}`/ea, read-only) | Vassalization: Included=`{sp.SubmissionIncluded}` (WarCost=`{DiplomacyNumbers.Amount(sp.SubmissionWarCostExact,sp.SubmissionWarCost)}`, Flags=`{subFlags}`{subHint})");
                if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
                    sb.AppendLine("  - "+SurrenderBalance.Explain(sp,view.Meta.EmpireIndex,view.Economy?.MoneyStock,view.Economy?.MoneyStockExact));
            }
        }
    }
}
