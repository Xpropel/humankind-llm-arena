namespace HumankindArena.Contracts
{
    // One append to the selected manual order's native report. No enemy
    // identifier, current health, other targets, vision mask, or event log.
    public sealed class ObservedBattleImpact
    {
        public string ActionId {get;set;}
        public string OrderType {get;set;}
        public BattleCellRequest Selection {get;set;}
        public int? SelectionFrame {get;set;}
        public int? ObservedAtFrame {get;set;}
        public ulong OwnUnitGuid {get;set;}
        public int? AttackOrigin {get;set;}
        public int? PriorAttackCount {get;set;}
        public int? PriorMoveAttackCount {get;set;}
        // UnitAttack.BattleUnitInfo[1].AttackDamage, including a real zero.
        public decimal? PrimaryAttackDamage {get;set;}
        // UnitAttack.BattleUnitInfo[0].IsDead (retaliation self-kill on closing blow).
        public bool? OwnIsDead {get;set;}
    }

    // Only a single live deployment UnitTeleport may produce this stamp.
    public sealed class DeploymentMoveStamp
    {
        public string EventType {get;set;}
        public int? EmpireIndex {get;set;}
        public string OwnGroupRole {get;set;}
        public long? SelectionObservation {get;set;}
        public System.DateTimeOffset? SelectionCapturedAtUtc {get;set;}
    }

    // A normal round observes UnitMove. Deployment also requires a separate stamp.
    public sealed class ObservedBattleMove
    {
        public string ActionId {get;set;}
        public string OrderType {get;set;}
        public BattleCellRequest Selection {get;set;}
        public int? SelectionFrame {get;set;}
        public int? ObservedAtFrame {get;set;}
        public ulong OwnUnitGuid {get;set;}
        public int? DestinationTile {get;set;}
        public DeploymentMoveStamp Deployment {get;set;}
    }

    // One newly appended wall-breach UnitAttack under this seat's own fort:* order.
    public sealed class ObservedWallBreach
    {
        public string ActionId {get;set;}
        public string OrderType {get;set;}
        public BattleCellRequest Selection {get;set;}
        public int? SelectionFrame {get;set;}
        public int? ObservedAtFrame {get;set;}
        public ulong OwnUnitGuid {get;set;}
        public int? AttackOrigin {get;set;}
        public int? TargetTile {get;set;}
        public decimal? FortificationDamage {get;set;}
        public float? FortificationHealthAfter {get;set;}
        public bool? OwnIsDead {get;set;}
    }
}
