using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class BattleReportL1Reader
    {
        private static MethodInfo _hasEmpireAcknowledged, _groupContender;
        private static FieldInfo _attackingSide, _defendingSide, _sideLeader, _sideModifiers, _deploymentZone;
        private static FieldInfo _phaseTimer, _confirmationTime, _waitingForReinforcement;
        private static PropertyInfo _elapsedSeconds;

        private static void BindViewerPhaseFields()
        {
            _hasEmpireAcknowledged = FindMethod(_battleType, "HasEmpireAcknowledge", 1);
            _attackingSide = FindField(_battleType, "AttackerGroup");
            _defendingSide = FindField(_battleType, "DefenderGroup");
            var group = _attackingSide?.FieldType;
            _sideLeader = FindField(group, "LeaderEmpireIndex");
            _groupContender = FindMethod(group, "TryGetContender", 2);
            _sideModifiers = FindField(group, "Modifiers");
            _deploymentZone = FindField(group, "DeploymentZone");
            _phaseTimer = FindField(_battleType, "Timer");
            _elapsedSeconds = FindProperty(_phaseTimer?.FieldType, "ElapsedSeconds");
            _confirmationTime = FindField(_battleType, "ConfirmationTime");
            _waitingForReinforcement = FindField(_battleType, "WaitingForThirdPartyReinforcement");
        }

        internal static string ObservedGroup(object battle,int viewer)
        {
            bool Participating(object side)
            {
                if (side == null || viewer < 0) return false;
                if (ReadInt(side, _sideLeader, -1) == viewer) return true;
                try
                {
                    object[] args = { viewer, null };
                    return _groupContender?.Invoke(side, args) is bool found && found &&
                           ReadInt(args[1], _contenderEmpire, -1) == viewer;
                }
                catch (System.Exception e) { NoteReportReadFailure("Battle group",e);return false; }
            }
            object attacker = ReadRaw(battle, _attackingSide), defender = ReadRaw(battle, _defendingSide);
            bool attacking = Participating(attacker), defending = Participating(defender);
            return attacking==defending ? null : attacking ? "Attacker" : "Defender";
        }

        private static void ReadViewerPhase(object battle, BattleViewerTurnDto turn)
        {
            int viewer = turn.EmpireIndex;
            turn.OwnGroupRole = ObservedGroup(battle,viewer);
            if (turn.OwnGroupRole == null) return;
            object group = ReadRaw(battle,turn.OwnGroupRole=="Attacker" ? _attackingSide : _defendingSide);
            turn.OwnGroupModifiers = ReadEnumName(group, _sideModifiers);

            if (turn.BattleState.EndsWith("Acknowledge", System.StringComparison.Ordinal) ||
                turn.BattleState == BattlePhase.StateResult)
            {
                try { turn.HasAcknowledgedPhase = _hasEmpireAcknowledged?.Invoke(battle, new object[] { viewer }) as bool?; }
                catch (System.Exception e) { NoteReportReadFailure("Phase acknowledgement",e); }
            }

            // The deployment and contender clocks include bonuses for every living unit on
            // both sides. Only the regular confirmation clock is independent of hidden units.
            if (turn.BattleState != BattlePhase.StateConfirmation ||
                !(ReadRaw(battle, _waitingForReinforcement) is bool waiting) || waiting) return;
            turn.ConfirmationTimeLimitSeconds = ReadCount(battle, _confirmationTime);
            if (!(turn.ConfirmationTimeLimitSeconds > 0)) return;
            try
            {
                var timer = ReadRaw(battle, _phaseTimer);
                if (timer != null && _elapsedSeconds?.GetValue(timer, null) is int elapsed && elapsed >= 0)
                    turn.ConfirmationElapsedSeconds = elapsed;
            }
            catch (System.Exception e) { NoteReportReadFailure("Confirmation timer",e); }
        }

        // The seat, active round and actual arena must be verified first.
        internal static List<int> ReadVisibleDeploymentTiles(object battle,BattleViewerTurnDto turn,int worldSize)
        {
            if (turn?.BattleState!=BattlePhase.StateDeployment || turn.OwnContenderVerified!=true ||
                (turn.OwnGroupRole!="Attacker" && turn.OwnGroupRole!="Defender") || turn.VisibleArenaTiles==null)return null;
            try
            {
                object group=ReadRaw(battle,turn.OwnGroupRole=="Attacker" ? _attackingSide : _defendingSide);
                if (!(ReadRaw(group,_deploymentZone) is List<WorldPosition> zone))return null;
                var tiles = new List<int>(zone.Count);
                foreach (var position in zone)
                    if (position.IsWorldPositionValid()) tiles.Add(position.ToTileIndex());
                return BattleViewerProjection.VisibleDeploymentArea(tiles,tiles.Count,worldSize,
                    tile=>turn.VisibleArenaTiles.Contains(tile) || turn.BattleSightOnly.Contains(tile));
            }
            catch (System.Exception e) { NoteReportReadFailure("Deployment zone",e);return null; }
        }
    }
}
