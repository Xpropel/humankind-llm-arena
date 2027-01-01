using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveStrikePanel
{
    // These are known attributes of visible units, never interception sources.
    // Do not add across units or infer a missing contribution from an aggregate.
    private static string[] KnownAirDefense(EmpireCompleteHumanView v,StrikeSelection q,BombardResultDto row,out bool partial)
    {
        partial=false;
        if (!FieldOperationRules.Air(q.Operation) || !StrikePreviewRules.MatchesTarget(v,q,row))return [];
        List<string> entries=[];
        void Add(int index,float? n,decimal? exact=null)
        {
            if (exact is >=0 || n is float value && float.IsFinite(value) && value>=0)
                entries.Add($"#{index+1} {HumankindArena.CliHost.ViewerUnitFacts.Measure(exact,n)}");
        }
        if (row.TargetEntityType=="Army")
        {
            var roster=row.EmpireIndex==q.Viewer?v.Military.OwnArmies:v.Military.VisibleForeignArmies;
            var army=roster.Find(a=>a.ArmyGuid==row.EntityGuid && a.OwnerEmpireIndex==row.EmpireIndex &&
                a.TileIndex==row.TileIndex);
            if (army?.Units!=null)
            {
                int observed=0;
                for(int i=0;i<army.Units.Count;i++)
                {
                    if (army.Units[i]!=null)observed++;
                    Add(i,army.Units[i]?.AntiAirCombatStrength,army.Units[i]?.AntiAirCombatStrengthExact);
                }
                if (row.EmpireIndex!=q.Viewer && army.UnitsTotalCount>observed)partial=true;
            }
        }
        else if(row.TargetEntityType=="Unit" && StrikePreviewRules.ObservedUnit(v,q,row)!=null)
        {
            var known=v.Military.ActiveBattles.Where(b=>b.ViewerTurn?.EmpireIndex==q.Viewer && !b.IsFinished &&
                b.ViewerTurn.VisibleArenaTiles?.Contains(q.Tile)==true).SelectMany(b=>b.BattleUnits)
                .Where(u=>u.EmpireIndex==row.EmpireIndex && u.TileIndex==row.TileIndex && u.State=="Deployed" &&
                    u.DefinitionName==row.ConstructibleDefinitionName && u.IsVisibleToViewer && !u.IsDead && !u.BattleSightOnly)
                .Take(2).ToArray();
            if(known.Length==1)Add(0,known[0].AntiAirCombatStrength);
        }
        return entries.ToArray();
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view, int seat, int turn,
        string selector, string? page, Func<StrikeSelection,CancellationToken,Task<StrikeAnswer?>>? inspect, CancellationToken ct)
    {
        const string key="military";
        ToolProcessOutcome Unavailable() => new(false,
            "ERROR [PreviewUnavailable]: Bombard preview unavailable for this seat/frame. Refresh the military panel. No order sent.",
            new(), view, "PreviewUnavailable", key);
        ToolProcessOutcome SyntaxError(string detail = "") => new(false,
            $"ERROR [InvalidBombardSelector]: {(string.IsNullOrEmpty(detail) ? "" : detail + " ")}Expected bombard:<op>:<sourceId>:<unitIds>:<x>:<y> or :<x>,<y>. No order sent.",
            new(), view, "InvalidBombardSelector", key);
        if (inspect == null)
            return new(false, NativeCombatPreviewPanels.FormatOfflineBombardPreviewUnavailable(),
                new(), view, "PreviewUnavailable", key);
        if (seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn)
            return Unavailable();
        string[] parts = selector.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length is not (5 or 6) || !parts[0].Equals("bombard", StringComparison.OrdinalIgnoreCase))
            return SyntaxError();
        string xPart, yPart;
        if (parts.Length == 6)
        {
            xPart = parts[4];
            yPart = parts[5];
        }
        else
        {
            string[] xy = parts[4].Split(',', StringSplitOptions.TrimEntries);
            if (xy.Length != 2) return SyntaxError();
            xPart = xy[0];
            yPart = xy[1];
        }
        string op = parts[1].ToLowerInvariant();
        ToolProcessOutcome Explain(string code, string message) => new(false,
            $"ERROR [{code}] {message} No order sent.", new(), view, code, key);
        if (StrikePreviewRules.DamageType(op) == null)
            return SyntaxError($"Unknown bombard op `{parts[1]}`.");
        if (!ulong.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out ulong source) || source == 0)
            return SyntaxError($"Invalid sourceId `{parts[2]}`.");
        if (!FieldOperationRules.TryUnits(parts[3], out var units))
            return SyntaxError($"Invalid or duplicate unitIds `{parts[3]}`.");
        if (!int.TryParse(xPart, NumberStyles.None, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(yPart, NumberStyles.None, CultureInfo.InvariantCulture, out int y) ||
            x < 0 || x >= view.Meta.WorldWidth || y < 0 || y >= view.Meta.WorldHeight ||
            (long)y * view.Meta.WorldWidth + x > int.MaxValue)
            return SyntaxError($"Coordinates ({xPart},{yPart}) are invalid or outside map bounds.");
        if(op!="air_strike" && units.Length!=1)
            return Explain("SelectUnit",$"{op} takes exactly one unit ID. Received {units.Length}. "+
                "Only air_strike accepts a comma-separated list. Inspect your current roster and choose one unit explicitly.");
        if (FieldOperationRules.Air(op) && FieldOperationRules.Squadron(view,source) is {} own)
        {
            if (own.OwnRosterVerified==true && own.Units!=null && own.UnitCount==own.Units.Count)
            {
                var roster=own.Units.Where(u=>u.UnitGuid>0).Select(u=>u.UnitGuid!.Value).Distinct().Order().ToArray();
                if (op!="air_strike" && units.Length!=1 || units.Any(i=>!roster.Contains(i)))
                    return new(false,$"ERROR [SelectUnit] Choose exact unit IDs from squadron {source} [{string.Join(", ",roster)}].",
                        new(),view,"SelectUnit",key);
            }
            else if (own.OwnRosterVerified==false || (own.Units!=null && own.UnitCount>own.Units.Count))
            {
                int obs=own.Units!=null?own.Units.Count(u=>u!=null):0;
                int decl=own.UnitCount>0?own.UnitCount:obs;
                return Explain("RosterIncomplete",$"Squadron {source} roster is incomplete ({obs}/{decl} observed, OwnRosterVerified={own.OwnRosterVerified?.ToString()??"unknown"}). Refresh military panel before previewing this strike.");
            }
        }
        int destination=y*view.Meta.WorldWidth+x;
        if(op=="artillery_strike")
        {
            var army=FieldOperationRules.Army(view,source);
            if(army?.Units==null || army.Units.Count(u=>u.UnitGuid==units[0])!=1)
                return Explain("SelectUnit","Choose a single unit from this seat's current army roster. Inspect military targetId=operations.");
        }
        if(FieldOperationRules.Visible(view,destination)==null)
            return Explain("PreviewPositionUnavailable","The chosen coordinates are outside your current live map information.");
        var request=StrikePreviewRules.Select(view,op,source,units,destination);
        if (request==null)
            return Explain("PreviewTargetUnconfirmed","The visible position does not bind a current primary target for this selection. "+
                "Inspect the selected hex and your own roster. Visibility of a tile alone cannot confirm a target.");
        ct.ThrowIfCancellationRequested();
        var reply=await inspect(request,ct);
        ct.ThrowIfCancellationRequested();
        if (reply==null || !StrikePreviewRules.Safe(view,request,reply))
        {
            // Only describe facts in this player's original view. A missing
            // answer never reveals why the game did not return a preview.
            string details="";
            if(op=="artillery_strike" && FieldOperationRules.Army(view,source) is {} ownArmy &&
                ownArmy.OwnCondition?.IsLockedByBattle==true)
                details+=" Your selected army reports IsLockedByBattle=true.";
            var contact=FieldOperationRules.VisibleForeignArmy(view,destination);
            if(contact!=null && EnginePanelInspector.ForeignBattleLink(view,contact) is {Length:>0} link)
                details+=" Your visible target"+link+".";
            string body = string.IsNullOrEmpty(details)
                ? "No verifiable preview returned for this selection. Reason unknown. Recheck the selected hex or the current battle before another preview."
                : "No verifiable preview returned for this selection." + details +
                  " Exact engine rejection flags were not returned on this missing preview. Recheck the selected hex or the current battle before another preview.";
            return Explain("PreviewUnavailable", body);
        }
        var p=reply.Preview;
        var sb=new StringBuilder($"## {p.DamageActionType} preview | E{seat} T{turn} | ({x},{y})\n");
        static string Show(decimal? n)=>n?.ToString("G29",CultureInfo.InvariantCulture)??"unknown";
        sb.AppendLine($"Own formation {source}, units [{string.Join(",",units)}]. Accepted by preview validator = {p.IsValid}.");
        if (p.FailureMasks!=null)sb.AppendLine($"Native flags {p.FailureFlags} ({string.Join(", ",p.FailureMasks.Select(m=>m.MaskHex))}).");
        if (p.AttackerInvolvedUnitCount is int count)
            sb.AppendLine($"Units contributing to this preview {count} of {units.Length} selected.");
        if (p.IsValid)sb.AppendLine($"Strength {Show(p.AttackerCombatStrength)} · minimum range {Show(p.AttackerMinimumAttackRange)}.");
        if (p.Results.Any(r => r != null && r.EmpireIndex == seat))
            sb.AppendLine("**WARNING [FRIENDLY FIRE / COLLATERAL]**: This bombardment affects your own army/district(s) listed as OWN below.");
        foreach (var r in p.Results)
        {
            if (r==null)continue;
            string fort=r.HasFortification==true?$", fortification damage {Show(r.FortificationDamageMinimum)}–{Show(r.FortificationDamageMaximum)}":"";
            string who=r.EmpireIndex==seat?"OWN":r.EmpireIndex<0 ? "unattributed" : $"E{r.EmpireIndex}";
            string? siteKind=r.TargetEntityType=="None"?StrikePreviewRules.ObservedSite(view,r.TileIndex)?.Kind:null;
            string label=r.TargetEntityType=="None"?(string.IsNullOrWhiteSpace(siteKind)?"":" ["+siteKind+"]"):
                string.IsNullOrWhiteSpace(r.EntityName)?"":" ["+r.EntityName+"]";
            string coord=view.Meta.WorldWidth>0 && r.TileIndex>=0?$"({r.TileIndex%view.Meta.WorldWidth},{r.TileIndex/view.Meta.WorldWidth})":$"tile={r.TileIndex}";
            sb.AppendLine($"- {who} {r.TargetEntityType}{label} {coord} | HP damage {Show(r.HealthDamageMinimum)}–{Show(r.HealthDamageMaximum)}{fort}");
            var known=KnownAirDefense(view,request,r,out bool partialAa);
            if (known.Length>0)
            {
                string srcScope=r.EmpireIndex==seat?"roster":(partialAa?"visible view (partial visible roster)":"visible view");
                sb.AppendLine($"  Visible unit anti-air attributes in your F{view.Meta.SandboxFrame} {srcScope}: {string.Join(", ",known)}. Interception unknown.");
            }
        }
        if (op == "nuclear_strike" && p.IsValid)
        {
            var liveHex = view.Map?.ExploredHexTiles?.FirstOrDefault(h => h != null && h.TileIndex == destination && h.VisibilityState == "LiveVisible");
            string distObs = string.IsNullOrWhiteSpace(liveHex?.DistrictName)
                ? "no visible district observed on target hex"
                : $"visible DistrictName={liveHex.DistrictName}";
            sb.AppendLine($"Nuclear launch eligibility note: bombard:nuclear_strike previews splash/collateral effects only; verify CanStrikeTarget=true via view_panel(tab=\"military\", targetId=\"nuclear:{source}:{x},{y}\") before air_command(op=\"nuclear_strike\") ({distObs}).");
        }
        sb.AppendLine("Only independently visible effects are listed. Missing rows give no information about other cells or interceptors. No order sent.");
        if (!PanelPages.ReadSelection(sb.ToString(),page,out string output,false)) return new(false,output,new(),view,"InvalidPage",key);
        return new(true,output,new(),view,TargetKey:key);
    }
}
