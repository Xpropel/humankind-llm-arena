using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static class CongressPanel
{
    public static void Append(StringBuilder sb,EmpireCompleteHumanView view,bool brief,bool overviewCompact=false)
    {
        var x=view.Diplomacy.InternationalCongress;
        bool live=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16);
        if (x==null || live && !CongressRules.Scoped(view.Meta,x))
        {
            if (!brief && live)sb.AppendLine("- International Congress data unavailable.");
            return;
        }
        if (!x.IsCivicVoteUnlocked && !x.IsCrisisVoteUnlocked && !x.IsIdeologicalConsensusUnlocked)return;
        bool Can(CongressOptionDto a)=>CongressRules.Available(view.Meta,x,a);
        int n=live?x.Options.Count(Can):0;
        if (brief && n==0 && x.ActiveCivicVote==null && x.ActiveCrisisVotes.Count==0)return;
        static string Who(int i)=>i<0?"unknown":$"E{i}";
        static string Exact(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        bool Known(int i)=>i==view.Meta.EmpireIndex || DiplomaticViewerRules.KnowsMajor(view.Meta,i);
        string FormatTally(CongressBallotTallyDto t,string label)
        {
            string sway=t.TotalSwayExact.HasValue ? Exact(t.TotalSwayExact.Value) : "unknown";
            var knownVoters=(t.KnownVoterEmpireIndices ?? new List<int>()).Where(e=>e>=0 && Known(e)).Distinct().ToList();
            int unmet=Math.Max(0,t.VoterCount-knownVoters.Count);
            string voters;
            if (t.VoterCount<=0 && knownVoters.Count==0) voters="0 voters";
            else
            {
                var parts=knownVoters.Select(e=>$"E{e}").ToList();
                if (unmet>0) parts.Add(parts.Count>0 ? $"+{unmet} unmet" : $"{unmet} unmet");
                voters=$"{t.VoterCount} voter(s): {string.Join(", ",parts)}";
            }
            return $"{label}={sway} sway ({voters})";
        }
        string FormatKnownBallots(List<CongressKnownBallotDto>? ballots,Func<int,string> choiceLabel)
        {
            if (ballots==null || ballots.Count==0)return "";
            var items=ballots.Where(b=>b!=null && b.EmpireIndex>=0 && Known(b.EmpireIndex))
                .Select(b=>$"E{b.EmpireIndex}->{choiceLabel(b.ChoiceIndex)}"+(b.SwayContributionExact.HasValue?$" ({Exact(b.SwayContributionExact.Value)} sway)":""))
                .ToList();
            return string.Join(", ",items);
        }
        var leader=x.NextSessionLeaderEmpireIndex<0?"":x.NextSessionTurnBegin>=0?$" · Next leader {Who(x.NextSessionLeaderEmpireIndex)} on T{x.NextSessionTurnBegin}":$" · Next leader {Who(x.NextSessionLeaderEmpireIndex)}";
        if (overviewCompact && !brief && x.ActiveCivicVote==null && x.ActiveCrisisVotes.Count==0)
        {
            sb.AppendLine($"### International Congress{leader} · No active votes · Unlocked(Civic={x.IsCivicVoteUnlocked}, Crisis={x.IsCrisisVoteUnlocked}, Consensus={x.IsIdeologicalConsensusUnlocked}), Consensuses={x.IdeologicalConsensuses.Count}, AvailableOptions={n} — full details: `view_panel(tab=\"diplomacy\", targetId=\"congress\")`");
            return;
        }
        var hint=n>0?$" · {n} `congress_action` options in `view_panel(tab=\"diplomacy\", targetId=\"congress\")`":"";
        sb.AppendLine($"### International Congress{leader}{hint}");
        if (x.CivicVoteDataComplete==false)sb.AppendLine("- Civic ballot data unavailable. Other Congress controls remain independent.");
        if (x.CrisisDataComplete==false || x.ConsensusDataComplete==false)sb.AppendLine("- Some Congress rows are unavailable.");
        if (x.ActiveCivicVote is { } v)
        {
            string choice=live && !v.MyBallotKnown?"unknown":v.MyChoiceIndex<0?"uncommitted":v.MyChoiceIndex.ToString();
            string eq=v.TotalSwayEquilibriumExact is decimal eqVal ? $" · Equilibrium={Exact(eqVal)}" : "";
            sb.AppendLine($"- **Active Civic Vote** `{v.CivicName}` on T{v.TurnBegin}–{v.TurnEnd} · Leader {Who(v.SessionLeaderEmpireIndex)} · MyChoice={choice}{eq}");
            if (!brief && v.ChoiceTallies is { Count: > 0 })
            {
                var tallies=v.ChoiceTallies.Where(t=>t!=null).Select(t=>FormatTally(t,$"Choice {t.ChoiceIndex}")).ToList();
                if (tallies.Count>0) sb.AppendLine("  - Tallies: "+string.Join(" | ",tallies));
            }
            if (!brief)
            {
                string ballotsText=FormatKnownBallots(v.KnownBallots,c=>$"Choice {c}");
                if (ballotsText.Length>0) sb.AppendLine("  - Known ballots: "+ballotsText);
            }
        }
        foreach (var cr in x.ActiveCrisisVotes)
        {
            string side=live && !cr.MyBallotKnown?"unknown":cr.MySidedEmpireIndex<0?"uncommitted":Who(cr.MySidedEmpireIndex);
            string mySway=cr.MyBallotKnown && cr.MySidedEmpireIndex>=0 && cr.MySwayContributionExact is decimal sway
                ? $" · MySway={Exact(sway)}" : "";
            string eq=cr.TotalSwayEquilibriumExact is decimal ceq ? $" · Equilibrium={Exact(ceq)}" : "";
            bool waiting=cr.State!="Active" && cr.IsWaitingForResult==true;
            if (waiting)
            {
                string result=cr.WinnerEmpireIndex.HasValue || cr.LoserEmpireIndex.HasValue
                    ? $" · Winner={(cr.WinnerEmpireIndex.HasValue ? Who(cr.WinnerEmpireIndex.Value) : "unknown")}, Loser={(cr.LoserEmpireIndex.HasValue ? Who(cr.LoserEmpireIndex.Value) : "unknown")}" : "";
                string loserAct=!string.IsNullOrEmpty(cr.LoserActionChosen) ? $" · LoserAction={cr.LoserActionChosen}" : "";
                string viewerWait=cr.IsWaitingForResultFromViewer==true ? " · **WaitingForResultFromViewer=True (Action Required)**" : "";
                sb.AppendLine($"- **Crisis Vote (WaitingForResult: `{cr.State}`) `crisisId={VoteBinding.Selector(view.Meta,cr)}`** E{cr.DeclaratorEmpireIndex} vs E{cr.TargetedEmpireIndex} on T{cr.TurnBegin}–{cr.TurnEnd} · MySide={side}{mySway}{eq}{result}{loserAct}{viewerWait}");
            }
            else
            {
                sb.AppendLine($"- **Active Crisis Vote `crisisId={VoteBinding.Selector(view.Meta,cr)}`** E{cr.DeclaratorEmpireIndex} vs E{cr.TargetedEmpireIndex} on T{cr.TurnBegin}–{cr.TurnEnd} · MySide={side}{mySway}{eq}");
            }
            if (brief) continue;
            if (cr.DeclaratorMoralExact.HasValue || cr.TargetedMoralExact.HasValue)
            {
                string dm=cr.DeclaratorMoralExact.HasValue ? Exact(cr.DeclaratorMoralExact.Value) : "unknown";
                string tm=cr.TargetedMoralExact.HasValue ? Exact(cr.TargetedMoralExact.Value) : "unknown";
                sb.AppendLine($"  - War Support: E{cr.DeclaratorEmpireIndex}={dm}, E{cr.TargetedEmpireIndex}={tm}");
            }
            if (cr.SideTallies is { Count: > 0 })
            {
                string SideLabel(int id)=>id==cr.DeclaratorEmpireIndex ? $"E{id} (Declarator)"
                    : id==cr.TargetedEmpireIndex ? $"E{id} (Targeted)" : $"Side {id}";
                var sideTallies=cr.SideTallies.Where(t=>t!=null).Select(t=>FormatTally(t,SideLabel(t.ChoiceIndex))).ToList();
                if (sideTallies.Count>0) sb.AppendLine("  - Side tallies: "+string.Join(" | ",sideTallies));
            }
            string crisisBallots=FormatKnownBallots(cr.KnownBallots,id=>Who(id));
            if (crisisBallots.Length>0) sb.AppendLine("  - Known ballots: "+crisisBallots);
            if (cr.DemandSummaries is { Count: > 0 })
            {
                var demands=cr.DemandSummaries.Where(s=>!string.IsNullOrWhiteSpace(s)).ToList();
                if (demands.Count>0) sb.AppendLine("  - Demands: "+string.Join("; ",demands));
            }
        }
        if (brief)return;
        sb.AppendLine($"- Unlocked · Civic={x.IsCivicVoteUnlocked}, Crisis={x.IsCrisisVoteUnlocked}, Consensus={x.IsIdeologicalConsensusUnlocked}");
        sb.AppendLine("- **Crisis Vote Routing**: Start crises via `diplomacy(action=\"DeclareInternationalCrisis\")` — never `congress_action(start_crisis_vote)` (debug-overlay-only in native game).");
        foreach (var cs in x.IdeologicalConsensuses)
        {
            string activeGlobal=cs.ActiveGlobalConsensusExact is decimal agc ? $" · ActiveGlobal={Exact(agc)}" : "";
            string section=cs.ActiveSectionIndex is int sec ? $" · Section={sec}" : "";
            string unlocked=cs.UnlockTurn is int ut ? $" · Unlocked=T{ut}" : "";
            sb.AppendLine($"- **Ideological Consensus `index={cs.ConsensusIndex}`** `{cs.DefinitionName}` · {DiplomacyNumbers.Amount(cs.ContributionCountExact,cs.ContributionCount,true)}/{DiplomacyNumbers.Amount(cs.ContributionRequiredExact,cs.ContributionRequired,true)} · Mine={cs.MyContributionCount?.ToString()??"unknown"} · Global={DiplomacyNumbers.Amount(cs.GlobalConsensusExact,cs.GlobalConsensus,true)} · Active={cs.ActiveOrientationName}{activeGlobal}{section}{unlocked}");
        }
        int hiddenUnavailable = 0;
        foreach (var a in x.Options)
        {
            string option=a.Action switch {
                "VoteForCivicChoiceIndex"=>$"vote_civic choice={a.Choice} ({a.ChoiceName})",
                "BribeForCivicVote"=>$"bribe_civic empireId={a.EmpireIndex}",
                "BribeForCrisisVote"=>$"bribe_crisis crisisId={VoteBinding.Selector(view.Meta,a)} empireId={a.EmpireIndex}",
                "SideWithCrisisDeclarator"=>$"vote_crisis crisisId={VoteBinding.Selector(view.Meta,a)} side=declarator",
                "SideWithCrisisTargeted"=>$"vote_crisis crisisId={VoteBinding.Selector(view.Meta,a)} side=targeted",
                "ContributeToIdeologicalConsensus"=>$"contribute_consensus choice={a.Choice}",
                "start_civic_vote"=>$"start_civic_vote civic={a.Definition}",
                _=>""
            };
            if (option.Length==0)continue;
            if (overviewCompact && !Can(a))
            {
                hiddenUnavailable++;
                continue;
            }
            string cost=a.Influence.HasValue?$" · {DiplomacyNumbers.Amount(a.InfluenceExact,a.Influence)} Influence":a.Action is "BribeForCivicVote" or "BribeForCrisisVote"?
                $" · {DiplomacyNumbers.Amount(a.LeveragePerActionExact,a.LeveragePerAction)} Leverage each · Purchased={a.Purchased?.ToString()??"unknown"} · Sway gained={DiplomacyNumbers.Amount(a.PurchasedSwayExact,a.PurchasedSway,true)} · CanBuy={a.CanBuy?.ToString()??"unknown"} · specify bribeCount before voting":"";
            sb.AppendLine($"- [{(Can(a)?"available":a.Flags=="None"?"unavailable":a.Flags??"unknown")}] `op={option}`{cost}");
        }
        if (hiddenUnavailable > 0)
            sb.AppendLine($"- *({hiddenUnavailable} unavailable Congress option(s) omitted — inspect `view_panel(tab=\"diplomacy\", targetId=\"congress\")`)*");
    }
}
