using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveFormationPanel
{
    // The menu check runs from the army's current territory. No target
    // tile was supplied. Adjacent land must be checked separately.
    internal static string CampButtonScope(EmpireCompleteHumanView view,ArmyCompleteState army,FormationButton row,int frame)
    {
        const string reason="NoValidAdjacentTerritoryToClaim";
        if(row is not {Name:"CreateCamp",Ready:false,OwnRestrictions:[reason],
            FailureFlags:[{EnumType:"ArmyActionFailureFlags_Part1",Names:{Length:0}},
                {EnumType:"ArmyActionFailureFlags_Part2",Names:[reason]} second]} ||
            second.MaskHex is not {Length:>=3 and <=18} mask || !mask.StartsWith("0x",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(mask.AsSpan(2),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var flag) || flag!=32 ||
            view?.Meta is not {Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0,WorldSeed:null,IsAlive:true,EmpireIndex:>=0} m ||
            frame!=m.SandboxFrame || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || view.UnavailableSections is not {Count:0} ||
            army?.ArmyGuid is not >0 || army.OwnerEmpireIndex!=m.EmpireIndex || army.OwnCondition?.OwnRosterVerified!=true ||
            !ReferenceEquals(army,FieldOperationRules.Army(view,army.ArmyGuid)) ||
            army.Column<0 || army.Column>=m.WorldWidth || army.Row<0 || army.Row>=m.WorldHeight ||
            army.TileIndex!=(long)army.Row*m.WorldWidth+army.Column || army.TerritoryIndex<0 ||
            view.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} lands} ||
            cells.Where(x=>x?.TileIndex==army.TileIndex).Take(2).ToArray() is not [{VisibilityState:"LiveVisible"} here] ||
            here.Column!=army.Column || here.Row!=army.Row || here.TerritoryIndex!=army.TerritoryIndex ||
            lands.Where(x=>x?.TerritoryIndex==army.TerritoryIndex).Take(2).ToArray() is not [{Claimed:true}])return "";
        return $" | Check from claimed Terr#{army.TerritoryIndex} at ({army.Column},{army.Row}). "+
            "This flag can appear even with an unclaimed neighbor. No other site was tested. "+
            "Review map_atlas(scope=\"frontiers\") and map_hex. Use mode=move with maxTurns only to order movement and founding.";
    }

    internal static string SitePrice(CampPlacementPriceDto price)
    {
        var parts=new List<string>();
        if (price.InstantMoneyCostExact is decimal money)parts.Add(FormattableString.Invariant($"Money={money:G29}"));
        if (price.InstantInfluenceCostExact is decimal influence)parts.Add(FormattableString.Invariant($"Influence={influence:G29}"));
        if (price.InstantUnitCostExact is decimal units)parts.Add(FormattableString.Invariant($"UnitCost={units:G29}"));
        return "Camp site quote "+string.Join(" | ",parts);
    }

    private static string FormatCampShortfallHint(
        EmpireCompleteHumanView view, ArmyCompleteState roster, List<EngineFlags> createCampMasks, FormationMenu menu)
    {
        bool HasFlag(string name) => createCampMasks.Any(p => p?.Names != null && p.Names.Contains(name));
        bool SingleButtonFlag(FormationButton b, string name) =>
            b.FailureFlags != null && SettlementSiteScope.Disclosable(b.FailureFlags, true) &&
            b.FailureFlags.Sum(f => f.Names.Length) == 1 && b.FailureFlags.Any(f => f.Names.Contains(name));
        var campBtns = menu.Buttons?.Where(b => b != null && b.Name == "CreateCamp").Take(2).ToArray();
        var site=menu.CurrentSettlementSite;
        bool sameClock=site?.Frame==menu.Frame && menu.Frame==view.Meta.SandboxFrame && menu.Frame>=0;
        bool multiple=createCampMasks.Sum(p=>p.Names.Length)>1;
        var campBtn = sameClock && campBtns is { Length: 1 } ? campBtns[0] : null;
        var parts = new List<string>(5);
        if(!sameClock){
            if(createCampMasks.Any(p=>p.Names.Length>0))parts.Add("The site and wallet were read at different frames. Refresh the army actions before comparing prices.");
            return parts.Count==0?string.Empty:$" ({parts[0]})";
        }
        if (HasFlag("NotEnoughInfluence"))
        {
            parts.Add("NotEnoughInfluence");
            decimal? infStock = BalanceReading.Influence(view.Economy);
            if(!multiple && campBtn!=null && SingleButtonFlag(campBtn,"NotEnoughMinimumInfluence")){
                string verified=CampAffordability.ButtonMinimum(campBtn,view.Economy.InfluenceStockExact,
                    view.Economy.InfluenceStock,view.Meta.SandboxFrame,menu.Frame,true);
                parts.Add(CampAffordability.Explain(roster.IsNomadic,verified.Length>0?infStock:null,
                    campBtn,menu.Frame,site?.Frame,true,true));
            }
            if (infStock is decimal stock) parts.Add(FormattableString.Invariant($"InfluenceStock={stock:G29}"));
            if (campBtn != null && SingleButtonFlag(campBtn, "NotEnoughInfluence") &&
                campBtn.InfluenceExact is decimal btnInf && btnInf > 0m)
            {
                parts.Add(FormattableString.Invariant($"general button Influence={btnInf:G29}"));
                if (infStock is decimal s && btnInf > s)
                    parts.Add(FormattableString.Invariant($"shortfall={btnInf - s:G29}"));
            }
            parts.Add("site-specific quote unavailable");
            if(!multiple)parts.Add("Recheck the site once the general button is available.");
        }
        else if (HasFlag("NotEnoughMoney"))
        {
            parts.Add("NotEnoughMoney");
            decimal? moneyStock = BalanceReading.Money(view.Economy);
            if (moneyStock is decimal stock) parts.Add(FormattableString.Invariant($"MoneyStock={stock:G29}"));
            if (campBtn != null && SingleButtonFlag(campBtn, "NotEnoughMoney") &&
                campBtn.MoneyExact is decimal btnMoney && btnMoney > 0m)
            {
                parts.Add(FormattableString.Invariant($"general button Money={btnMoney:G29}"));
                if (moneyStock is decimal s && btnMoney > s)
                    parts.Add(FormattableString.Invariant($"shortfall={btnMoney - s:G29}"));
            }
            parts.Add("site-specific quote unavailable");
            if(!multiple)parts.Add("Recheck the site once the general button is available.");
        }
        else if (HasFlag("NotEnoughUnits"))
        {
            parts.Add("NotEnoughUnits");
            bool hasUnits = roster.UnitsTotalCount >= 0 || roster.Units != null;
            int unitCount = hasUnits ? (roster.UnitsTotalCount >= 0 ? roster.UnitsTotalCount : roster.Units!.Count) : 0;
            if (hasUnits) parts.Add(FormattableString.Invariant($"army units={unitCount}"));
            if (campBtn != null && SingleButtonFlag(campBtn, "NotEnoughUnits") &&
                campBtn.UnitCostExact is decimal btnUnits && btnUnits > 0m)
            {
                parts.Add(FormattableString.Invariant($"general button UnitCost={btnUnits:G29}"));
                if (hasUnits && btnUnits > unitCount)
                    parts.Add(FormattableString.Invariant($"shortfall={btnUnits - unitCount:G29}"));
                parts.Add("site-specific quote unavailable");
            }
            else
            {
                parts.Add("UnitCost unavailable (check view_panel(tab=\"rules\", targetId=\"stability_revolution\") for match rule ArmySettleCampInstantUnitCost)");
            }
        }
        if(HasFlag("NoPOIAllowed") && site?.Tile==roster.TileIndex && SettlementSiteScope.Deposit(view,roster.TileIndex))
            parts.Add("A visible resource deposit blocks this site. More funds alone cannot clear that restriction.");
        else if(multiple && !HasFlag("TerritoryAlreadyClaimed"))
            parts.Add("Multiple placement checks failed. Recheck all restrictions before trying this tile.");
        if (HasFlag("TerritoryAlreadyClaimed"))
            parts.Add(FormatTerritoryClaimedHint(view, roster));
        return parts.Count == 0 ? string.Empty : $" ({string.Join("; ", parts)})";
    }

    private static string FormatTerritoryClaimedHint(EmpireCompleteHumanView view, ArmyCompleteState roster)
    {
        var terr = roster.TerritoryIndex >= 0
            ? view.Map?.ExploredTerritories?.FirstOrDefault(t => t != null && t.TerritoryIndex == roster.TerritoryIndex)
            : null;
        if (terr != null && terr.OwnerEmpireIndex >= 0)
            return $"TerritoryAlreadyClaimed (viewer map Terr#{terr.TerritoryIndex} Owner=E{terr.OwnerEmpireIndex}, Status={MapIdentity.Status(terr)}; do not retry found_outpost here)";
        string terrTag = terr != null ? $"Terr#{terr.TerritoryIndex}" : (roster.TerritoryIndex >= 0 ? $"Terr#{roster.TerritoryIndex}" : "current territory");
        if (terr?.Claimed == true)
            return $"TerritoryAlreadyClaimed (viewer map {terrTag} Claimed, owner unknown; do not retry found_outpost here)";
        return $"TerritoryAlreadyClaimed vs map_hex Unclaimed: {terrTag} border state can appear Unclaimed while an active/BeingSettled claim is not yet visible or synced in viewer territory state; do not retry found_outpost here";
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view,int seat,int turn,
        string target,string? page,Func<FormationSelection,CancellationToken,Task<FormationMenu?>>? inspect,CancellationToken ct,bool replyOnly=false)
    {
        const string key="military";
        ToolProcessOutcome Reject()=>new(false,
            "ERROR [ActionMenuUnavailable]: Select a current own formation with actions:army:<armyId> or actions:squadron:<squadronId>. No order sent.",
            new(),view,"ActionMenuUnavailable",key);
        var parts=target.Trim().ToLowerInvariant().Split(':',StringSplitOptions.TrimEntries);
        if (inspect==null || view.Meta.EmpireIndex!=seat || view.Meta.Turn!=turn || parts.Length!=3 ||
            parts[0]!="actions" || parts[1] is not ("army" or "squadron") ||
            !ulong.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id))return Reject();
        var q=FormationRoster.Select(view,parts[1]=="squadron",id);
        if (q==null)return Reject();
        ct.ThrowIfCancellationRequested();
        var response=await inspect(q,ct);
        ct.ThrowIfCancellationRequested();
        if (response?.Safe(q)!=true || !q.Matches(view) || !response.InView(view))return Reject();
        string obsTag = view.Meta.SeatObservationSequence is long seatObsSeq ? $" | SeatObsSeq={seatObsSeq}" : string.Empty;
        var sb=new StringBuilder($"## E{seat} T{turn} | Own {parts[1]} {id} | Player action menu | MenuFrame=F{response.Frame} | ViewFrame=F{view.Meta.SandboxFrame}{obsTag}\n");
        sb.AppendLine("Current whole-formation checks. A unit subset can have different costs. Targeted actions still require a visible and legal selection.");
        sb.AppendLine("Zero is a reported cost. An unavailable cost is left blank. Only currently visible targets are included.");
        var roster=q.Air?null:FieldOperationRules.Army(view,id);
        if (roster!=null)
        {
            AppendPlacementChecks(sb,view,roster,response);
            string treasury=ViewerUnitFacts.Measure(view.Economy.MoneyStockExact,view.Economy.MoneyStock);
            sb.AppendLine($"Treasury {treasury} Money. Individual prices use the same opening balance. Use `units` to select a subset.");
            foreach (bool upgrade in new[]{false,true})
            {
                var quote=EnginePanelInspector.VerifiedCareQuote(roster,view,upgrade);
                if (quote.Length!=0)sb.AppendLine((upgrade?"Upgrade · ":"Heal · ")+quote);
            }
            foreach (var u in roster.Units)
            {
                string heal=u.HealthRatio==1?"full HP":u.HealthRatio is >0 and <1?
                    (u.CanHealNow==true?"eligible":!string.IsNullOrEmpty(u.HealFailureFlags)?u.HealFailureFlags:"unknown"):"unknown";
                if (u.HealCostKnown==true && (u.HealCostExact>=0 || u.HealCost>=0))
                    heal+=" · "+EnginePanelInspector.UnitCarePrice(u,false)+" Money";
                string next=u.HasUpgrade==true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)?
                    u.UpgradeDefinitionName+" · "+(u.CanUpgradeNow==true?"eligible":!string.IsNullOrWhiteSpace(u.UpgradeFailureFlags)?
                        u.UpgradeFailureFlags:"unknown"):"none quoted";
                if (u.HasUpgrade==true && (u.UpgradeCostExact>=0 || u.UpgradeCost>=0))
                    next+=" · "+EnginePanelInspector.UnitCarePrice(u,true)+" Money";
                if (u.HasUpgrade==true && u.HasUpgradeRightHere.HasValue)next+=$" · position right {u.HasUpgradeRightHere}";
                var hp=u.HealthRatio is >=0 and <=1?$"{u.HealthRatio*100:0.###}%":"unknown";
                sb.AppendLine($"- unitId={u.UnitGuid} {u.DefinitionName} HP={hp} | Heal {heal} | Upgrade {next}");
            }
        }
        foreach(var row in response.Buttons)
        {
            string state=row.Ready==true ? "passed" : row.Ready==false ? "failed" : "unknown";
            bool placement=row.Name is "CreateCamp" or "FoundCity";
            // A general button cannot establish a tile-specific failure or a known deposit.
            // Keep the separate, fully bound settlement site reading above.
            if (placement && row.FailureFlags is {} general && !SettlementSiteScope.Disclosable(general,false))
            {
                sb.AppendLine($"- {row.Name} | general check unknown (no tile selected)");
                continue;
            }
            sb.Append(placement ? $"- {row.Name} | general check {state} (no tile selected)" : $"- {row.Name} | {state}");
            if (row.OwnRestrictions.Length>0)sb.Append(" | "+string.Join(", ",row.OwnRestrictions));
            if ((!placement || row.Ready==true) && row.MoneyExact.HasValue)sb.Append($" | {(placement?"General":"")}Money={row.MoneyExact:G29}");
            if ((!placement || row.Ready==true) && row.InfluenceExact.HasValue)sb.Append($" | {(placement?"General":"")}Influence={row.InfluenceExact:G29}");
            if ((!placement || row.Ready==true) && row.UnitCostExact.HasValue)sb.Append($" | {(placement?"General":"")}UnitCost={row.UnitCostExact:G29}");
            if(row.Name=="CreateCamp" && roster!=null && response.Buttons.Count(b=>b.Name=="CreateCamp")==1){
                var checks=response.CurrentSettlementSite?.CreateCamp;
                // Both readings have passed their own disclosure checks. Keep the scope
                // with the menu row even when the site and button fall on different pages.
                if (row.Ready==false && row.OwnRestrictions.Length>0 &&
                    response.CurrentSettlementSite is {CreateCamp:{} masks} site && masks.Any(f=>f.Names.Length>0))
                {
                    string context=site.Frame==response.Frame && response.Frame==view.Meta.SandboxFrame
                        ? "Same displayed frame, different inputs." : "Separate inputs.";
                    sb.Append($" | {context} This failure concerns the army menu. The site flags cover mode=direct at ({roster.Column},{roster.Row}) F{site.Frame}.");
                }
                sb.Append(CampButtonScope(view,roster,row,response.Frame));
                bool inSite=checks!=null && checks.Sum(x=>x.Names.Length)==1 &&
                    checks.Any(x=>x.Names.Contains("NotEnoughInfluence")) && response.CurrentSettlementSite?.Frame==response.Frame;
                if(!inSite)sb.Append(CampAffordability.ButtonMinimum(row,view.Economy.InfluenceStockExact,
                    view.Economy.InfluenceStock,view.Meta.SandboxFrame,response.Frame,true));
                sb.Append(CampAffordability.ButtonMinimum(row,view.Economy.MoneyStockExact,
                    view.Economy.MoneyStock,view.Meta.SandboxFrame,response.Frame,false));
            }
            if (placement && roster!=null)sb.Append(" | Direct success leaves surviving units at 0 MP");
            if (row.Duration.HasValue)sb.Append($" | EffectDuration={row.Duration}");
            if (row.NeedUnlock==true)sb.Append($" | Unlock={row.UnlockType} {row.UnlockName} {row.UnlockSubElement}");
            if (row.AvailableUnits!=null)sb.Append($" | availableUnits=[{string.Join(",",row.AvailableUnits)}]");
            if (row.Targets!=null)
            {
                foreach (var candidate in row.Targets)
                {
                    if (placement && candidate.FailureFlags is {} targetFlags &&
                        !SettlementSiteScope.Disclosable(targetFlags,false))continue;
                    string flags=candidate.FailureFlags==null ? "unknown" :
                        string.Join("|",candidate.FailureFlags.SelectMany(part=>part.Names));
                    string coordTag = string.Empty;
                    if (view.Meta.WorldWidth > 0 && view.Meta.WorldHeight > 0 &&
                        candidate.Tile >= 0 && (long)candidate.Tile < (long)view.Meta.WorldWidth * view.Meta.WorldHeight)
                    {
                        int tc = candidate.Tile % view.Meta.WorldWidth;
                        int tr = candidate.Tile / view.Meta.WorldWidth;
                        string distTag = string.Empty;
                        if (roster != null && roster.Column >= 0 && roster.Row >= 0)
                        {
                            int dist = LiveMapDatabase.EstimateWrappedHexDistance(
                                roster.Column, roster.Row, tc, tr, view.Meta.WorldWidth, view.Meta.WorldWrap);
                            distTag = dist > 1 ? $",dist={dist},mode=move" : $",dist={dist}";
                        }
                        coordTag = $" ({tc},{tr}{distTag})";
                    }
                    sb.Append($" | tile={candidate.Tile}{coordTag}");
                    if (candidate.Entity.HasValue)sb.Append($" id={candidate.Entity.Value}");
                    if (flags.Length!=0)sb.Append($" flags={flags}");
                }
            }
            if (row.Name=="StealTerritory" && row.Ready==true && !q.Air)
                sb.Append(" | Menu check only. "+TerritoryActionAdvice.ForRead(view,q.Formation,response.Frame,replyOnly));
            else if (row.Name == "AttackArmy" && row.Ready == true)
                sb.Append(" | Menu check only. No path or attack order verified. With maxTurns, use the same route options in map_route and battle_preview. "+
                    "Omission uses the game cursor. Choose acceptHostileAtDestination=true only to allow a foreign army at the endpoint, including an ally.");
            else if (row.Name == "AttackArmy" && row.Ready == false && row.OwnRestrictions.Contains("NoTargetAround"))
                sb.Append(FormatNoTargetAroundNote(view, roster, response.Frame));
            else if (row.Name == "Siege" && row.Ready == false && row.OwnRestrictions.Contains("NotImplemented"))
                sb.Append(" [Note: native RequestArmyAction reports NotImplemented for standalone ArmyActionType.Siege even when per-unit army_actions lists Siege Ready; there is no separate start-siege bridge order — verify target eligibility with battle_preview before attack.]");
            sb.AppendLine();
        }
        sb.AppendLine("These are engine labels. Issue actions only through currently offered player tools. No order sent.");
        if (!PanelPages.ReadSelection(sb.ToString(),page,out string output,false))return new(false,output,new(),view,"InvalidPage",key);
        return new(true,output,new(),view,TargetKey:key);
    }

    // SR-24 (SR23r2-A FB#2): RequestArmyAction evaluates AttackArmy independently from ValidateBattleCreation
    // and can report NoTargetAround right after a diplomatic change (e.g., DeclareSurpriseWar). Disclose exact
    // frame and only cite foreign armies already present in viewer.VisibleForeignArmies (0-bit FoW leak).
    private static string FormatNoTargetAroundNote(EmpireCompleteHumanView view, ArmyCompleteState? roster, int menuFrame)
    {
        string adjHint = string.Empty;
        if (roster != null && view.Meta.WorldWidth > 0 && view.Military?.VisibleForeignArmies != null)
        {
            var adjVisible = view.Military.VisibleForeignArmies
                .Where(fa => fa != null && fa.ArmyGuid > 0UL && fa.OwnerEmpireIndex != view.Meta.EmpireIndex &&
                    LiveMapDatabase.EstimateWrappedHexDistance(roster.Column, roster.Row, fa.Column, fa.Row,
                        view.Meta.WorldWidth, view.Meta.WorldWrap) == 1)
                .OrderBy(fa => fa.ArmyGuid)
                .ToList();
            if (adjVisible.Count > 0)
            {
                string warTag = adjVisible[0].IsAtWarWithViewer == true ? ", IsAtWar=True" : string.Empty;
                adjHint = $" {adjVisible.Count} visible foreign army(s) at distance 1 (e.g. targetArmyId={adjVisible[0].ArmyGuid}{warTag});";
            }
        }
        return $" [Note: RequestArmyAction button check at F{menuFrame} may lag diplomatic changes (e.g. DeclareSurpriseWar) or differ from ValidateBattleCreation and RequestBattlePreview (Previewable=true does not guarantee DirectOrderValid=true);{adjHint} verify visible targets with battle_preview(armyId, targetArmyId).]";
    }
}
