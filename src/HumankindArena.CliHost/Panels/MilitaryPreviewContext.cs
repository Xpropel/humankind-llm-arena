using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // These are independent player observations. A generic lock or a nearby
    // battle is never sufficient to associate an army with a specific fight.
    private static bool ExactFlag(string? names,string flag) =>
        names?.Split(new[]{',','|',' '},StringSplitOptions.RemoveEmptyEntries)
            .Contains(flag,StringComparer.Ordinal)==true;

    public static string OwnBattleLock(EmpireCompleteHumanView view,ArmyCompleteState army)
    {
        if (army.OwnerEmpireIndex!=view.Meta.EmpireIndex || army.ArmyGuid==0 ||
            !view.Military.OwnArmies.Contains(army))return "";
        var fields=new List<string>();
        if (army.OwnCondition?.IsLockedByBattle is bool battle)fields.Add($"IsLockedByBattle={battle}");
        if (ExactFlag(army.UpgradeFailureFlags,"ArmyLockedByBattle"))fields.Add("upgrade flag ArmyLockedByBattle");
        if (ExactFlag(army.HealFailureFlags,"ArmyLockedByBattle"))fields.Add("heal flag ArmyLockedByBattle");
        return fields.Count==0?"":", "+string.Join(", ",fields);
    }

    public static string QueueBattleLocks(EmpireCompleteHumanView view,int? tile=null)
    {
        var ids=view.Settlements.Where(c=>c.SettlementGuid!=0 && (!tile.HasValue || c.TileIndex==tile) &&
            c.ConstructionQueue?.Any(q=>q!=null && ExactFlag(q.FailureFlags,"ConstructionInsideBattle"))==true)
            .Select(c=>c.SettlementGuid).Distinct().ToArray();
        return ids.Length==0?"":$"Your construction queues report ConstructionInsideBattle for settlementId={string.Join(", ",ids)}.";
    }

    public static bool ObservedThirdPartyBattle(EmpireCompleteHumanView view,BattleCompleteState b) =>
        PublicBattleMarker.IsCurrent(view,b);

    public static string ForeignBattleLink(EmpireCompleteHumanView view,ArmyCompleteState target)
    {
        if (target.ArmyGuid==0 || target.OwnerEmpireIndex<0 || target.OwnerEmpireIndex==view.Meta.EmpireIndex ||
            target.NativeBattleIndex.HasValue || target.ViewerBattleSlot is not int slot || slot<0 ||
            slot>=view.Military.ActiveBattles.Count || !view.Military.VisibleForeignArmies.Contains(target) ||
            view.Military.VisibleForeignArmies.Count(a=>a.ArmyGuid==target.ArmyGuid)!=1 ||
            FieldIdentity.Visible(view,target.TileIndex) is not { } hex ||
            hex.Column!=target.Column || hex.Row!=target.Row)return "";
        var b=view.Military.ActiveBattles[slot];
        if (b!=null && ObservedThirdPartyBattle(view,b))
            return $", visible battle slot {slot} (third-party observer only)";
        if (b==null || b.BattleGuid==0 || b.IsFinished || b.ViewerBattleSlot!=slot || b.NativeBattleIndex.HasValue ||
            TacticalRules.Find(view,b.BattleGuid)!=b)return "";
        return TacticalGuard.Participant(b,view.Meta.EmpireIndex) && b.ViewerTurn?.EmpireIndex==view.Meta.EmpireIndex &&
            b.ViewerTurn.BattleState==b.BattleState && b.ViewerTurn.OwnContenderVerified!=false
            ? $", visible battleId={b.BattleGuid} (participant)" : "";
    }

    // An input may disappear between battle phases while the player remains a
    // principal. Count known fights separately from actionable deployment and unit phases.
    public static string MilitaryRosterReading(EmpireCompleteHumanView view) => MilitaryRosterReading(view,false);

    private static string MilitaryRosterReading(EmpireCompleteHumanView view,bool replyOnly)
    {
        int seat=view.Meta.EmpireIndex;
        var mil=view.Military;
        if (seat<0 || mil==null || view.UnavailableSections?.Contains("Domain9.Military")==true ||
            mil.OwnArmies==null || mil.ActiveBattles==null)
            return "Military roster unavailable.";
        var own=mil.OwnArmies;
        bool complete=!own.Any(a=>a==null || a.ArmyGuid==0 || a.OwnerEmpireIndex!=seat) &&
            own.Select(a=>a.ArmyGuid).Distinct().Count()==own.Count &&
            (mil.OwnArmiesTotalCount<0 || mil.OwnArmiesTotalCount==own.Count);
        string count=complete ? own.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unconfirmed";
        var active=mil.ActiveBattles.Where(b=>b!=null && !b.IsFinished && b.BattleGuid!=0 &&
            TacticalGuard.Participant(b,seat)).ToList();
        if (active.Select(b=>b.BattleGuid).Distinct().Count()!=active.Count ||
            mil.ActiveBattles.Any(b=>b==null || b.ViewerTurn!=null && b.ViewerTurn.EmpireIndex!=seat))
            return $"Own armies (air squadrons excluded)={count} | Active participation unconfirmed.";
        int available=active.Count(b=>TacticalRules.IsOurPhase(b,seat));
        int waiting=active.Count(b=>b.ViewerTurn==null);
        bool lockedWithoutParticipation = active.Count == 0 &&
            own.Any(a => a?.OwnerEmpireIndex == seat && a.OwnCondition?.IsLockedByBattle == true);
        string inlineLockTag = lockedWithoutParticipation
            ? " (confirmed/tracked only; unconfirmed LockedByBattle present)"
            : "";
        // In a reply the adjacent control summary supplies the lock notice once.
        string lockNote = lockedWithoutParticipation && !replyOnly
            ? " | Note: own army reports IsLockedByBattle=true (may be pinned in a third-party arena or unconfirmed Confirmation battle; check `army_upkeep(op=\"reinforce\"/\"move_reinforce\")` — not a participant battleId)"
            : "";
        return $"Own armies (air squadrons excluded)={count} | Active battles involving you={active.Count}{inlineLockTag} | "+
            $"Deployment or unit input phases for you={available}"+
            (waiting>0 ? $" | Awaiting battle control data={waiting}" : "")+lockNote;
    }

    public static string BattleControlSummary(EmpireCompleteHumanView view) => BattleControlSummary(view,false);

    public static string BattleControlSummary(EmpireCompleteHumanView view,bool replyOnly)
    {
        int me=view.Meta.EmpireIndex;
        var battles=view.Military.ActiveBattles;
        var observed=battles.Where(b=>b!=null && ObservedThirdPartyBattle(view,b)).Select(b=>b.ViewerBattleSlot).ToArray();
        bool participating=battles.Any(b=>b!=null && !b.IsFinished && TacticalGuard.Participant(b,me));
        bool hasOwnBattleLock = view.Military.OwnArmies.Any(a => a?.OwnerEmpireIndex == me && a.OwnCondition?.IsLockedByBattle == true);
        string lockHint = !participating && hasOwnBattleLock
            ? (replyOnly
                ? " An own army reports IsLockedByBattle=true. Reinforcement orders are unavailable in this reply."
                : " An own army reports LockedByBattle — it may be pinned in a third-party arena (e.g. Confirmation) or eligible only via `army_upkeep(op=\"reinforce\"/\"move_reinforce\")`, not `battle_command` / `siege_command`.")
            : "";
        if (observed.Length==0)
            return !participating && hasOwnBattleLock
                ? "A battle lock is visible. No active battle under your control is confirmed."+lockHint : "";
        return $"Third-party battles in view (local slots {string.Join(", ",observed)}). Observer only."+
            (participating?"":" No active battle under your control is confirmed."+lockHint);
    }
}
