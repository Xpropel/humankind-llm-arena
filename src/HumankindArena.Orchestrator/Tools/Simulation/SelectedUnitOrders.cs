using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool SelectedFromUnits(List<UnitCompleteState>? rosterUnits,Dictionary<string,string> p,out List<UnitCompleteState> units)
    {
        units=new();
        if (rosterUnits==null || !FieldOperationRules.TryUnits(p.GetValueOrDefault("unitGuids"),out var ids))return false;
        foreach (var id in ids)
        {
            var rows=rosterUnits.Where(u=>u?.UnitGuid==id).Take(2).ToArray();
            if (rows.Length!=1)return false;
            units.Add(rows[0]);
        }
        return true;
    }

    private static bool Selected(ArmyCompleteState army,Dictionary<string,string> p,out List<UnitCompleteState> units) =>
        SelectedFromUnits(army?.Units,p,out units);

    private static bool TryLocateOwnSquadronUnit(EmpireCompleteHumanView v,ulong unitId,
        out SquadronCompleteState? owner,out UnitCompleteState? row)
    {
        owner=null;
        row=null;
        if (v?.Meta==null || v.Military==null || unitId==0UL)return false;
        int me=v.Meta.EmpireIndex;
        if (v.Military.OwnArmies!=null &&
            v.Military.OwnArmies.Any(a=>a!=null && a.OwnerEmpireIndex==me && a.Units!=null &&
                a.Units.Any(u=>u!=null && u.UnitGuid==unitId)))
            return false;
        if (v.Military.OwnSquadrons==null)return false;
        int hits=0;
        for (int i=0;i<v.Military.OwnSquadrons.Count;i++)
        {
            var sq=v.Military.OwnSquadrons[i];
            if (sq==null || sq.OwnerEmpireIndex!=me || sq.Units==null)continue;
            for (int u=0;u<sq.Units.Count;u++)
            {
                var unit=sq.Units[u];
                if (unit==null || unit.UnitGuid!=unitId)continue;
                hits++;
                owner=sq;
                row=unit;
            }
        }
        if (hits==1)return true;
        owner=null;
        row=null;
        return false;
    }

    private static string? CheckSquadronUnitSelection(EmpireCompleteHumanView v,SquadronCompleteState sq,
        Dictionary<string,string> p,string act)
    {
        bool upgrade=act=="upgrade_units", heal=act=="heal_units";
        if (!upgrade && !heal)
            return "ERROR [InvalidAction] Only heal and upgrade support squadrons via this upkeep action.";
        if (!ulong.TryParse(p.GetValueOrDefault("entityGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var target) ||
            sq.SquadronGuid!=target || p.ContainsKey("armyGuid") || FieldOperationRules.Squadron(v,target)!=sq ||
            sq.Units==null || (sq.UnitCount>=0 && sq.Units.Count!=sq.UnitCount) ||
            sq.Units.Any(u=>u?.UnitGuid is null or 0) ||
            sq.Units.Select(u=>u.UnitGuid).Distinct().Count()!=sq.Units.Count)
            return "ERROR [SquadronRosterChanged] Refresh the current squadron roster before selecting units.";
        if (sq.IsLockedByBattle==true)
            return $"ERROR [SquadronLocked] Squadron {sq.SquadronGuid} is locked by battle and cannot perform this action right now.";
        if (!SelectedFromUnits(sq.Units,p,out var units))
            return "ERROR [InvalidUnitIds] Enter distinct selected unit IDs from this squadron, separated by commas.";
        string[]? names=p.GetValueOrDefault("upgradeNames")?.Split(',',StringSplitOptions.TrimEntries);
        if (upgrade ? names?.Length!=units.Count : names!=null)
            return "ERROR [UpgradeSelection] Only upgrades take one target definition per selected unit.";
        for (int i=0;i<units.Count;i++)
        {
            var u=units[i];
            if (u.UnitGuid is not ulong id || !TryLocateOwnSquadronUnit(v,id,out var owner,out var row) ||
                owner!=sq || row!=u)
                return "ERROR [SquadronRosterChanged] Unit membership is ambiguous. Refresh the roster.";
            if (u.HealthRatio is not (>0 and <=1))
                return $"ERROR [UnitHealthUnavailable] No living unit confirmed for unit {id}. Refresh the roster.";
            if (heal && u.HealthRatio==1f)
                return $"ERROR [FullLifeUnitCantBeHealed] Unit {id} already has full HP. Choose damaged units only.";
            if (upgrade && (u.HasUpgrade!=true || string.IsNullOrWhiteSpace(names![i]) ||
                names[i]!=u.UpgradeDefinitionName || u.DefinitionName==names[i]))
                return $"ERROR [UpgradeTargetUnavailable] Refresh unit {id} and check the requested target definition.";
            bool? resources=heal?u.HealResourcesMet:u.UpgradeResourcesMet;
            bool? allowed=heal?u.CanHealNow:u.CanUpgradeNow;
            if (allowed==false || resources==false)
            {
                string status=EnginePanelInspector.UnitCareStatus(u,upgrade);
                string cost=EnginePanelInspector.UnitCarePrice(u,upgrade);
                string action=heal?"Heal":"Upgrade";
                return $"ERROR [{action}Unavailable] Unit {id} · {status} · cost {cost} Money. No units submitted.";
            }
        }
        return null;
    }

    // Army-wide failure flags do not decide a player's subset. Only bind the requested IDs,
    // in order, to their current own stack and native per-unit observations. Never trim a
    // selection to fit the budget. The engine evaluates its combined price in one order.
    private static string? CheckUnitSelection(EmpireCompleteHumanView v, ArmyCompleteState army,
        Dictionary<string,string> p, string act)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("entityGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var target) ||
            army.ArmyGuid!=target || p.ContainsKey("armyGuid") || FieldOperationRules.Army(v,target)!=army || army.Units == null ||
            army.UnitsTotalCount >= 0 && army.Units.Count != army.UnitsTotalCount ||
            army.Units.Any(u=>u?.UnitGuid is null or 0) ||
            army.Units.Select(u=>u.UnitGuid).Distinct().Count()!=army.Units.Count)
            return "ERROR [ArmyRosterChanged] Refresh the current army roster before selecting units.";
        if (!Selected(army,p,out var units))
            return "ERROR [InvalidUnitIds] Enter distinct selected unit IDs from this army, separated by commas.";
        bool upgrade=act=="upgrade_units", heal=act=="heal_units";
        string[]? names=p.GetValueOrDefault("upgradeNames")?.Split(',',StringSplitOptions.TrimEntries);
        if (upgrade ? names?.Length!=units.Count : names!=null)
            return "ERROR [UpgradeSelection] Only upgrades take one target definition per selected unit.";
        for (int i=0;i<units.Count;i++)
        {
            var u=units[i];
            if (u.UnitGuid is not ulong id || !ViewerUnitFacts.TryLocate(v,id,out var owner,out var row) ||
                owner!=army || row!=u)
                return "ERROR [ArmyRosterChanged] Unit membership is ambiguous. Refresh the roster.";
            if (u.HealthRatio is not (>0 and <=1))
                return $"ERROR [UnitHealthUnavailable] No living unit confirmed for unit {id}. Refresh the roster.";
            if (heal && u.HealthRatio==1f)
                return $"ERROR [FullLifeUnitCantBeHealed] Unit {id} already has full HP. Choose damaged units only.";
            if (upgrade && (u.HasUpgrade != true || string.IsNullOrWhiteSpace(names![i]) ||
                names[i] != u.UpgradeDefinitionName || u.DefinitionName==names[i]))
                return $"ERROR [UpgradeTargetUnavailable] Refresh unit {id} and check the requested target definition.";
            if (!heal && !upgrade)continue;
            // ValidateOrderHealUnits may skip individual members lacking a resource
            // and accept the rest. A known omission must not become a partial order.
            bool? resources=heal?u.HealResourcesMet:u.UpgradeResourcesMet;
            bool? allowed=heal?u.CanHealNow:u.CanUpgradeNow;
            if (allowed==false || resources==false)
            {
                string status=EnginePanelInspector.UnitCareStatus(u,upgrade);
                string cost=EnginePanelInspector.UnitCarePrice(u,upgrade);
                string action=heal?"Heal":"Upgrade";
                return $"ERROR [{action}Unavailable] Unit {id} · {status} · cost {cost} Money. No units submitted.";
            }
        }
        // A carrier link or a shared tile is not a second unit roster.
        // Unknown membership alone does not invalidate an existing selection.
        if (act=="disband_units" && ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) &&
            (army.OwnCondition?.OwnRosterVerified==false ||
             v.Military.OwnSquadrons?.Any(s=>s is {SquadronGuid:>0} && s.OwnerEmpireIndex==v.Meta.EmpireIndex &&
                 (s.SquadronGuid==target || s.OwnRosterVerified==true &&
                  FormationRoster.Select(v,true,s.SquadronGuid) is {} squad &&
                  units.Any(u=>u.UnitGuid is ulong uid && squad.Units.Contains(uid))))==true))
            return "ERROR [ArmyRosterChanged] Conflicting own rosters. No order sent. Refresh view_panel(tab=\"military\") and reselect current unit IDs.";
        return null;
    }

    private static (OrderOutcomeKind,string) MaintenanceEvidence(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        bool heal=cmd.ActionType=="heal_units";
        var p=cmd.Parameters;
        var wait=(OrderOutcomeKind.PendingOrUnverified,"The selected units have not all shown the requested change. Inspect the formation before retrying.");
        if (IsTimeoutResult(ticket))return wait;
        if (!ticket.Succeeded)return (OrderOutcomeKind.Failed,FormatHardFailure(cmd,ticket));
        if (cmd.ActionType=="upgrade_units" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            (!BoundNativeChange(cmd,ticket,"OrderUpgradeUnits",before,after) || !ConsistentNativeResult(ticket) ||
             !IdentifiedObservation(before)))return wait;
        if (ticket.OrderType!=(heal?"OrderHealUnits":"OrderUpgradeUnits") ||
            before.Meta.EmpireIndex!=after.Meta.EmpireIndex || before.Meta.GameId!=after.Meta.GameId ||
            before.Meta.LoadId!=after.Meta.LoadId || before.Meta.Turn!=after.Meta.Turn ||
            !ulong.TryParse(p.GetValueOrDefault("entityGuid"),out ulong id) ||
            before.UnavailableSections.Count+after.UnavailableSections.Count!=0 ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame)return wait;
        var army=FieldOperationRules.Army(before,id);
        var now=FieldOperationRules.Army(after,id);
        SquadronCompleteState? sqBefore=null, sqAfter=null;
        bool isSquadron=false;
        List<UnitCompleteState> selected, current;
        if (army!=null && now!=null)
        {
            if (army.TileIndex!=now.TileIndex || army.UnitsTotalCount>=0 && army.Units.Count!=army.UnitsTotalCount ||
                now.UnitsTotalCount>=0 && now.Units.Count!=now.UnitsTotalCount || !Selected(army,p,out selected) ||
                !Selected(now,p,out current))return wait;
        }
        else if (army==null && now==null &&
            FieldOperationRules.Squadron(before,id) is {} bSq && FieldOperationRules.Squadron(after,id) is {} aSq)
        {
            isSquadron=true;
            sqBefore=bSq;
            sqAfter=aSq;
            if (bSq.TileIndex!=aSq.TileIndex || (bSq.UnitCount>=0 && bSq.Units.Count!=bSq.UnitCount) ||
                (aSq.UnitCount>=0 && aSq.Units.Count!=aSq.UnitCount) ||
                !SelectedFromUnits(bSq.Units,p,out selected) || !SelectedFromUnits(aSq.Units,p,out current))return wait;
        }
        else return wait;
        var upgrades=(p.GetValueOrDefault("upgradeNames")??"").Split(',',StringSplitOptions.TrimEntries);
        if (!heal && upgrades.Length!=selected.Count)return wait;
        var changes=new List<string>();
        var missing=new List<ulong>();
        for(int i=0;i<selected.Count;i++)
        {
            var a=selected[i];var z=current[i];
            if (a.UnitGuid is not ulong unitId || z.UnitGuid!=unitId)return wait;
            if (isSquadron)
            {
                if (!TryLocateOwnSquadronUnit(before,unitId,out var srcSq,out _) || srcSq!=sqBefore ||
                    !TryLocateOwnSquadronUnit(after,unitId,out var dstSq,out _) || dstSq!=sqAfter)return wait;
            }
            else
            {
                if (!ViewerUnitFacts.TryLocate(before,unitId,out var source,out _) || source!=army ||
                    !ViewerUnitFacts.TryLocate(after,unitId,out var destination,out _) || destination!=now)return wait;
            }
            if (heal)
            {
                if (string.IsNullOrWhiteSpace(a.DefinitionName) || a.DefinitionName!=z.DefinitionName ||
                    !(a.HealthRatio is >0 and <1 && z.HealthRatio==1f)) missing.Add(unitId);
                else changes.Add(FormattableString.Invariant($"{unitId} HP {a.HealthRatio*100:0.###}% → {z.HealthRatio*100:0.###}%"));
            }
            else
            {
                if (string.IsNullOrEmpty(upgrades[i]) || a.UpgradeDefinitionName!=upgrades[i] ||
                    string.IsNullOrWhiteSpace(a.DefinitionName) || z.DefinitionName!=upgrades[i] ||
                    a.DefinitionName==z.DefinitionName) missing.Add(unitId);
                else changes.Add($"{unitId} {a.DefinitionName} → {z.DefinitionName}");
            }
        }
        string label=isSquadron?"Squadron":"Army";
        if (missing.Count>0)
        {
            string observed = changes.Count>0 ? "Observed "+string.Join(", ",changes)+". " : "";
            return (OrderOutcomeKind.PendingOrUnverified,$"{label} {id}. {observed}Unconfirmed unit IDs {string.Join(", ",missing)}. "+
                "Inspect these units before retrying. The full order is unverified.");
        }
        string text=$"{label} {id}. Verified "+string.Join(", ",changes)+
            FormattableString.Invariant($". Treasury {BalanceReading.Money(before.Economy):0.###} -> {BalanceReading.Money(after.Economy):0.###}.");
        return (OrderOutcomeKind.Applied,text);
    }
}
