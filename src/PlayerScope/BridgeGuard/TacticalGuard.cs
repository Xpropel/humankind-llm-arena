#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleExchangeForecastExtensions
    {

        public static bool Matches(this BattleExchangeForecast source, EmpireCompleteHumanView v,BattleCellRequest q,string action)
        {
            if (q==null || q.Phase!="ContenderRound" || q.Unit==0 || q.Unit!=source.OwnBattleUnit || q.To<0 || source.ContactTile!=q.To ||
                !TacticalGuard.AttackAction(action) || source.TargetIsFortification != TacticalGuard.WallAction(action) ||
                !TacticalGuard.Same(q,TacticalGuard.Select(v,q.BattleGuid,q.Unit,q.To,action,0,q.PenultimateTileIndex)) ||
                !TacticalGuard.VisibleAttackTarget(v,q) || !source.AttackerTileIndex.HasValue ||
                !TacticalGuard.LiveCell(v,TacticalGuard.Find(v,q.BattleGuid),source.AttackerTileIndex.Value))return false;
            bool Lines(List<BattleStrengthLine> lines, bool own) => lines == null || lines.All(line => line != null &&
                !string.IsNullOrWhiteSpace(line.BaseValue) && line.BaseValue.All(c=>char.IsLetterOrDigit(c) || c=='_' || c=='-') &&
                (line.OwnLabel == null || own && !line.OwnLabel.Any(char.IsControl)));
            if (!Lines(source.OwnCombatStrengthBreakdown, true) || !Lines(source.ContactCombatStrengthBreakdown, false) ||
                source.OwnCombatStrengthBreakdown != null && !source.OwnStrength.HasValue ||
                source.ContactCombatStrengthBreakdown != null && !source.ContactStrength.HasValue ||
                source.TargetIsFortification && (source.ResponseMin.HasValue || source.ResponseMax.HasValue)) return false;
            bool Valid(float? value)=>!value.HasValue || value>=0 && !float.IsInfinity(value.Value);
            bool Pair(float? a,float? b)=>a.HasValue==b.HasValue && (!a.HasValue || Valid(a)&&Valid(b)&&a<=b);
            return Valid(source.OwnStrength) && Valid(source.ContactStrength) && Pair(source.DamageMin,source.DamageMax) &&
                Pair(source.ResponseMin,source.ResponseMax) && source.DamageMin.HasValue;
        }
    }

    public static class TacticalGuard
    {
        public const string Move = "move_unit", Attack = "attack_unit", MoveAttack = "move_attack",
            Breach="attack_district", MoveBreach="move_attack_district",
            Reorder="reorder_reserve", Swap = "swap_units", EndUnit = "end_unit", Deploy = "deploy_reserve",
            EndPlacement = "end_deployment", EndRound = "end_round";

        public static bool WallAction(string action) => action == Breach || action == MoveBreach;
        public static bool AttackAction(string action) => action == Attack || action == MoveAttack || WallAction(action);
        public static bool MovingAttack(string action) => action == MoveAttack || action == MoveBreach;
        public static bool IsCellAction(string action) =>
            action == Move || action == Attack || action == MoveAttack || action == Swap || action==Breach || action==MoveBreach;
        public static bool IsUnitAction(string action) => IsCellAction(action) || action == EndUnit || action == Deploy || action==Reorder;
        public static bool IsTactical(string action) => IsUnitAction(action) || action == EndPlacement || action == EndRound;

        public const string ViewerRoleAllyReinforcementCandidate = "AllyReinforcementCandidate";

        public static bool VerifiedReinforcement(BattleCompleteState b,int me)
        {
            var t=b?.ViewerTurn;
            return me>=0 && t!=null && b.BattleGuid!=0 && t.EmpireIndex==me &&
                b.AttackerEmpireIndex!=me && b.DefenderEmpireIndex!=me && t.ViewerRole=="Reinforcement" &&
                t.BattleState==b.BattleState && t.OwnContenderVerified==true &&
                (t.OwnGroupRole=="Attacker" || t.OwnGroupRole=="Defender");
        }

        public static bool AllyReinforcementCandidate(BattleCompleteState b,int me)
        {
            var t=b?.ViewerTurn;
            return me>=0 && b!=null && b.BattleGuid!=0 && !b.IsFinished &&
                PublicBattleMarker.ActivePhase(b.BattleState) &&
                (b.BattleType==null || b.BattleType=="Siege") && b.ArenaSize==-1 &&
                b.AttackerEmpireIndex==-1 && b.DefenderEmpireIndex==-1 && b.EmpirePlayingIndex==-1 &&
                !b.AttackerIsWildlife.HasValue && !b.DefenderIsWildlife.HasValue &&
                b.AttackerMainArmyGuid==0 && b.DefenderMainArmyGuid==0 && b.OwnEngagementReceipt==null &&
                !b.CurrentRound.HasValue && !b.MaximumRoundCount.HasValue && !b.IsAmbush.HasValue &&
                !b.IsNavalBattle.HasValue && !b.CanHumanInstantResolve.HasValue &&
                !b.AttackerConfirmationReady.HasValue && !b.DefenderConfirmationReady.HasValue &&
                string.IsNullOrEmpty(b.AttackerRetreatFailures) && string.IsNullOrEmpty(b.DefenderRetreatFailures) &&
                b.Report==null && b.BombardPreview==null && b.BattleUnits?.Count==0 &&
                t!=null && t.EmpireIndex==me && t.BattleState==b.BattleState &&
                t.ViewerRole==ViewerRoleAllyReinforcementCandidate && t.OwnContenderVerified==false &&
                (t.OwnGroupRole=="Attacker" || t.OwnGroupRole=="Defender") &&
                !t.PlayerControlEnabled && t.CurrentTurn<0 &&
                !t.OwnConfirmationReady.HasValue && !t.DeploymentReady.HasValue && !t.UnstackReady.HasValue &&
                t.BattleSightOnly?.Count==0 && t.BattleSightCapturePoints==null && t.ViewerDeploymentTiles==null &&
                t.VisibleFortifications?.Count==0 && t.VisibleCapturePoints?.Count==0;
        }

        public static bool Participant(BattleCompleteState b,int me) =>
            b!=null && me>=0 && (me==b.AttackerEmpireIndex || me==b.DefenderEmpireIndex || VerifiedReinforcement(b,me));

        public static bool? Confirmation(BattleCompleteState b,int me)
        {
            if (!Participant(b,me))return null;
            var t=b.ViewerTurn;
            if (t?.EmpireIndex==me && t.BattleState==b.BattleState && t.OwnContenderVerified==true &&
                t.OwnConfirmationReady.HasValue)return t.OwnConfirmationReady;
            return me==b.AttackerEmpireIndex ? b.AttackerConfirmationReady :
                me==b.DefenderEmpireIndex ? b.DefenderConfirmationReady : null;
        }

        // Only the participant who owns this turn can query a cursor. Unit actions
        // and their costs are evaluated by the native request on that seat.
        public static bool InputBound(BattleCompleteState b,int me)
        {
            var t=b?.ViewerTurn;
            return Participant(b,me) && t!=null && t.EmpireIndex==me && t.BattleState==b.BattleState &&
                t.CurrentTurn>=0 && b.CurrentRound.HasValue && b.BattleGuid!=0 && !b.IsFinished &&
                t.PlayerControlEnabled && t.ForceAIControl==false && t.OwnContenderVerified!=false &&
                (t.BattleState==BattlePhase.StateDeployment
                    ? b.CurrentRound>=-1 && t.DeploymentReady==false
                    : t.BattleState==BattlePhase.StateContenderRound && b.CurrentRound>=0 && b.EmpirePlayingIndex==me);
        }

        // Siege ownership is separate from participation in tactical rounds.
        // Reinforcing contenders can inspect their own inputs but cannot bind a leader's order.
        public static string SiegeRole(SiegeSummaryDto siege, BattleCompleteState battle, int viewer)
        {
            if (viewer < 0 || siege == null || siege.SiegeDataStale || siege.BattleGuid == 0 ||
                siege.BesiegerEmpireIndex == siege.DefenderEmpireIndex || battle == null ||
                battle.BattleGuid != siege.BattleGuid || battle.BattleState != BattlePhase.StateSiege ||
                battle.IsFinished || battle.AttackerEmpireIndex != siege.BesiegerEmpireIndex ||
                battle.DefenderEmpireIndex != siege.DefenderEmpireIndex || battle.ViewerTurn?.EmpireIndex != viewer ||
                battle.ViewerTurn.BattleState != battle.BattleState) return null;
            if (siege.ViewerRole == BattlePhase.ViewerRoleBesieger && siege.BesiegerEmpireIndex == viewer ||
                siege.ViewerRole == BattlePhase.ViewerRoleDefender && siege.DefenderEmpireIndex == viewer)
                return siege.ViewerRole;
            return null;
        }

        // Continue / Endure switches the native cursor back to the map. Only
        // Unbind while waiting for the besieger posts OrderBattleContinueSiege.
        // Outside that window, leaving the siege alone requires no order.
        public static bool ContinueWindow(string phase,string siegeRole,string battleRole,string ownGroup,
            bool? participant,bool? waiting,bool? eligible,bool? alreadySubmitted) =>
            phase==BattlePhase.StateSiege && participant==true && waiting==true &&
            eligible==true && alreadySubmitted==false && battleRole==ownGroup &&
            (siegeRole==BattlePhase.ViewerRoleBesieger && ownGroup=="Attacker" ||
             siegeRole==BattlePhase.ViewerRoleDefender && ownGroup=="Defender");

        public static bool CanSubmitContinuation(SiegeSummaryDto s,BattleCompleteState b,int seat)
        {
            var role=SiegeRole(s,b,seat);
            if (role==null || s.SiegeGuid==0 || b.ViewerTurn.CurrentTurn<0)return false;
            var t=b.ViewerTurn;
            return ContinueWindow(b.BattleState,role,t.ViewerRole,t.OwnGroupRole,t.OwnContenderVerified,
                s.WaitingForBesiegerFirstAction,t.CanContinueSiegeNow,t.WantsToContinueSiege);
        }

        // The live contender comes from simulation and has no presentation
        // ViewerRole yet. Keep the selected role and verify the live group.
        public static bool CurrentContinuation(SiegeSummaryDto s,BattleCompleteState b,int seat,
            BattleViewerTurnDto live,bool? waiting) =>
            CanSubmitContinuation(s,b,seat) && live!=null && live.EmpireIndex==seat && live.CurrentTurn>=0 &&
            live.CurrentTurn==b.ViewerTurn.CurrentTurn && live.OwnGroupRole==b.ViewerTurn.OwnGroupRole &&
            ContinueWindow(live.BattleState,s.ViewerRole,b.ViewerTurn.ViewerRole,live.OwnGroupRole,
                live.OwnContenderVerified,waiting,live.CanContinueSiegeNow,live.WantsToContinueSiege);

        public static BattleCompleteState Find(EmpireCompleteHumanView v, ulong id)
        {
            if (id == 0 || v?.Military?.ActiveBattles == null) return null;
            var matches = v.Military.ActiveBattles.Where(b => b != null && b.BattleGuid == id).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        public static BattleReportUnitDto UnitAt(BattleCompleteState battle, int tile)
        {
            if (tile < 0 || battle?.Report?.Units == null) return null;
            var matches = battle.Report.Units.Where(u => u != null && u.IsVisibleToViewer &&
                !u.IsDead && !u.IsUndeployed && u.TileIndex == tile).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }

        public static bool LiveCell(EmpireCompleteHumanView v, BattleCompleteState b, int tile)
        {
            if (v?.Map?.HexTilesIncluded != true || tile < 0 || v.Meta.WorldWidth <= 0 ||
                tile>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight || b?.ViewerTurn?.EmpireIndex!=v.Meta.EmpireIndex ||
                b.ViewerTurn.VisibleArenaTiles==null) return false;
            if ((b.BattleState=="Deployment" || b.BattleState=="ContenderRound") &&
                b.ViewerTurn.BattleSightOnly?.Contains(tile)==true && BattleCellVisibility.Current(b,v.Meta.EmpireIndex)) return true;
            if (!b.ViewerTurn.VisibleArenaTiles.Contains(tile)) return false;
            return v.Map.ExploredHexTiles.Exists(h => h.TileIndex == tile && h.VisibilityState == "LiveVisible" &&
                h.Column == tile % v.Meta.WorldWidth && h.Row == tile / v.Meta.WorldWidth);
        }

        // Sorties reverse the current attack/defence roles. BattleReport stores the
        // original groups, so compare group membership in that frame exclusively.
        // When a report names the leaders, both must match this battle's pair.
        private static bool GroupPair(BattleCompleteState b,out int attacking,out int defending)
        {
            attacking=-1;
            defending=-1;
            if (b==null) return false;
            var report=b.Report;
            if (report==null || (report.Attacker==null && report.Defender==null))
            {
                // Historical player recordings omit both group rows. Do not use a
                // partial or contradictory group report as a leader mapping.
                attacking=b.AttackerEmpireIndex;
                defending=b.DefenderEmpireIndex;
            }
            else if (report.Attacker!=null && report.Defender!=null)
            {
                attacking=report.Attacker.LeaderEmpireIndex;
                defending=report.Defender.LeaderEmpireIndex;
            }
            return attacking>=0 && defending>=0 && attacking!=defending &&
                (attacking==b.AttackerEmpireIndex && defending==b.DefenderEmpireIndex ||
                 attacking==b.DefenderEmpireIndex && defending==b.AttackerEmpireIndex);
        }

        private static int? OpposingLeader(BattleCompleteState b, int me)
        {
            var t=b!=null ? b.ViewerTurn : null;
            if (t==null || me<0 || t.EmpireIndex!=me || t.BattleState!=b.BattleState ||
                !GroupPair(b,out int attacking,out int defending))return null;
            if (me==attacking) return t.OwnGroupRole==null || t.OwnGroupRole=="Attacker" ? (int?)defending : null;
            if (me==defending) return t.OwnGroupRole==null || t.OwnGroupRole=="Defender" ? (int?)attacking : null;
            if (t.ViewerRole!="Reinforcement" || t.OwnContenderVerified!=true)return null;
            if (t.OwnGroupRole=="Attacker") return defending;
            if (t.OwnGroupRole=="Defender") return attacking;
            return null;
        }

        public static string ContactTag(int owner,string definition) =>
            "visible:" + owner.ToString(CultureInfo.InvariantCulture) + ":" + definition;

        public static string WallTag(int owner) => "fort:" + owner.ToString(CultureInfo.InvariantCulture);

        private static bool OpposingContact(BattleCompleteState b,int me,BattleReportUnitDto row)
        {
            if (row==null || row.EmpireIndex<0 || row.EmpireIndex==me || me<0 || b?.ViewerTurn==null ||
                b.ViewerTurn.EmpireIndex!=me || b.ViewerTurn.BattleState!=b.BattleState)return false;
            var t=b.ViewerTurn;
            int? opponent=OpposingLeader(b,me);
            if (!opponent.HasValue || !GroupPair(b,out int attacking,out int defending))return false;
            string other=opponent.Value==attacking ? "Attacker" : "Defender";
            if (row.EmpireIndex==attacking || row.EmpireIndex==defending)
                return row.EmpireIndex==opponent.Value &&
                    (row.VisibleGroupRole==null || row.VisibleGroupRole==other);
            // No diplomatic or tag inference. Additional factions need an explicit
            // group match on the individual observed combatant in this round.
            return t.OwnContenderVerified==true && row.VisibleGroupRole==other;
        }

        public static IEnumerable<BattleReportUnitDto> VisibleOpponents(EmpireCompleteHumanView v,BattleCompleteState b)
        {
            if (v?.Meta==null || b?.ViewerTurn==null || b.ViewerTurn.EmpireIndex!=v.Meta.EmpireIndex ||
                b.BattleState!="ContenderRound" || b.ViewerTurn.BattleState!=b.BattleState ||
                b.Report?.Available!=true || !(b.Report.RoundCount>=0) || b.Report.RoundCount!=b.CurrentRound || b.Report.Units==null)yield break;
            int me=v.Meta.EmpireIndex;
            foreach (var row in b.Report.Units)
            {
                if (!OpposingContact(b,me,row) || !row.IsVisibleToViewer || row.IsDead || row.IsUndeployed ||
                    row.BattleUnitState!="Deployed" || !LiveCell(v,b,row.TileIndex) ||
                    row.Column!=row.TileIndex%v.Meta.WorldWidth || row.Row!=row.TileIndex/v.Meta.WorldWidth ||
                    UnitAt(b,row.TileIndex)!=row || !b.BattleUnits.Exists(u=>u.TileIndex==row.TileIndex &&
                        u.IsVisibleToViewer && !u.IsDead && u.EmpireIndex==row.EmpireIndex))continue;
                yield return row;
            }
        }

        public static BattleCellRequest Select(EmpireCompleteHumanView view, ulong battleId,
            ulong unit, int target, string action,int reservePosition=0, int? penultimateTileIndex=null)
        {
            if (action!=Reorder && reservePosition!=0)return null;
            if (penultimateTileIndex.HasValue && (target < 0 || action != "inspect" && !MovingAttack(action))) return null;
            var meta = view?.Meta;
            var b = Find(view, battleId);
            if (meta == null || string.IsNullOrWhiteSpace(meta.GameId) || string.IsNullOrWhiteSpace(meta.LoadId) ||
                !InputBound(b, meta.EmpireIndex) || !b.CurrentRound.HasValue || target < -1 || (action != "inspect" && !IsTactical(action))) return null;
            // A deployment cursor is for placement. In particular, end_unit has no cell check below.
            if (b.BattleState==BattlePhase.StateDeployment && (action==EndUnit || AttackAction(action)))return null;
            int me = meta.EmpireIndex;
            var q = new BattleCellRequest
            {
                Viewer = me, GameId = meta.GameId, LoadId = meta.LoadId, Turn = meta.Turn,
                BattleGuid = battleId, Phase = b.BattleState, Round = b.CurrentRound.Value,
                BattleTurn = b.ViewerTurn.CurrentTurn, Unit = unit, To = target
            };
            if (action == EndPlacement || action == EndRound)
                return unit == 0 && target == -1 &&
                    (action == EndPlacement) == (b.BattleState == BattlePhase.StateDeployment) ? q : null;

            if (b.Report?.Available != true || b.Report.Units == null || b.Report.RoundCount != b.CurrentRound) return null;
            var rows = b.Report.Units.Where(u => u != null && u.BattleUnitGuid == unit).Take(2).ToArray();
            if (unit==0 || rows.Length!=1 || rows[0].EmpireIndex!=me || !rows[0].IsVisibleToViewer ||
                rows[0].IsDead || rows[0].ViewerTurn==null)return null;
            var actor = rows[0];
            q.From = actor.TileIndex;
            if (action==Deploy || action==Reorder)
            {
                var queue=ReserveQueueChecks.Find(b,me,unit);
                if (target!=-1 || queue==null || action==Reorder && (reservePosition<1 || reservePosition>queue.Units.Count))return null;
                q.Target=queue.ReceiptKey();
                q.ReservePosition=reservePosition;
                return ReserveQueueChecks.Current(b.ViewerTurn,q) ? q : null;
            }
            if (actor.TileIndex<0 || actor.IsUndeployed)return null;
            // Only end_unit bypasses the native cell cursor. Keep all cell
            // requests available even when their transient playability flags lag.
            if (action==EndUnit && actor.UnitGuid!=0 && actor.BattleUnitState=="Deployed" &&
                actor.ViewerTurn.IsTurnFinished==true && actor.ViewerTurn.IsDeployedAndIdle==false &&
                BattleCellVisibility.Current(b,me))return null;
            // A player's own deployed unit is a valid origin even while the world map lags.
            // Its reported position never authorizes a destination or reveals another unit.
            if (!LiveCell(view,b,actor.TileIndex) && (actor.UnitGuid==0 || actor.EmpireIndex!=me ||
                meta.WorldWidth<=0 || actor.TileIndex>=(long)meta.WorldWidth*meta.WorldHeight ||
                actor.Column!=actor.TileIndex%meta.WorldWidth || actor.Row!=actor.TileIndex/meta.WorldWidth))return null;
            if (target < 0) return action == EndUnit || action == "inspect" ? q : null;
            if (action == EndUnit || target == actor.TileIndex || !LiveCell(view, b, target)) return null;

            // Never ask the engine to identify a hidden entity. Target identities are derived
            // from the same player's current report, including ordinary reserve swaps.
            var other = UnitAt(b, target);
            bool occupied = b.BattleUnits.Exists(u => u.IsVisibleToViewer && !u.IsDead && u.TileIndex == target);
            if (occupied && other == null) return null;
            bool friendly = other?.EmpireIndex == me && other.BattleUnitGuid != 0;
            int? opponent = OpposingLeader(b, me);
            bool hostile = other != null && occupied && VisibleOpponents(view,b).Any(row=>row==other);
            if (other != null && !friendly && !hostile) return null;
            // HasValidAttackableTargetAt skips a garrison only when the acting
            // unit carries the native CannotAttack ability. CanAttack is a
            // transient per-turn status and cannot identify this target.
            bool ignoresUnits=actor.ViewerTurn.CannotAttackUnits==true;
            var walls=b.ViewerTurn.VisibleFortifications?.FindAll(w=>w!=null && w.TileIndex==target &&
                w.HealthRatio>0 && w.Visible(view,b) && OpposingWall(b,me,w));
            bool wall=(other==null || hostile && ignoresUnits) && opponent.HasValue && walls?.Count==1;
            if (WallAction(action) && !wall || wall && (action==Attack || action==MoveAttack))return null;
            if (action == Swap && !friendly || action == Move && other != null ||
                (action == Attack || action == MoveAttack) && !hostile) return null;
            if (penultimateTileIndex is int via)
            {
                if ((!hostile && !wall) || b.BattleState != BattlePhase.StateContenderRound ||
                    via == actor.TileIndex || via == target || !LiveCell(view, b, via)) return null;
                q.PenultimateTileIndex = via;
            }
            q.Target = friendly ? "own:" + other.BattleUnitGuid.ToString(CultureInfo.InvariantCulture) :
                wall ? WallTag(walls[0].EmpireIndex) : hostile ? ContactTag(other.EmpireIndex,other.DefinitionName) : "open";
            return q;
        }

        public static Dictionary<string,string> Bind(BattleCellRequest q, string action)
        {
            var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
            {
                ["battleGuid"] = q.BattleGuid.ToString(CultureInfo.InvariantCulture),
                ["operation"] = action,
                ["battleUnitGuid"] = q.Unit.ToString(CultureInfo.InvariantCulture),
                ["battleTurn"] = q.BattleTurn.ToString(CultureInfo.InvariantCulture),
                ["round"] = q.Round.ToString(CultureInfo.InvariantCulture),
                ["phase"] = q.Phase,
                ["from"] = q.From.ToString(CultureInfo.InvariantCulture),
                ["tileIndex"] = q.To.ToString(CultureInfo.InvariantCulture),
                ["target"] = q.Target
            };
            if (q.PenultimateTileIndex.HasValue)
                fields["penultimateTileIndex"] = q.PenultimateTileIndex.Value.ToString(CultureInfo.InvariantCulture);
            if (action==Reorder)fields["reservePosition"]=q.ReservePosition.ToString(CultureInfo.InvariantCulture);
            return fields;
        }

        public static BattleCellRequest Resolve(EmpireCompleteHumanView view, IDictionary<string,string> args)
        {
            if (args == null || !args.TryGetValue("battleGuid", out var id) || !ulong.TryParse(id, out ulong fight) ||
                !args.TryGetValue("operation", out var action) || !IsTactical(action) ||
                !args.TryGetValue("battleUnitGuid", out var uid) || !ulong.TryParse(uid, out ulong unit) ||
                !args.TryGetValue("tileIndex", out var dest) || !int.TryParse(dest, out int tile)) return null;
            int position=0;
            if (args.TryGetValue("reservePosition",out string raw) &&
                (action!=Reorder || !int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out position)))return null;
            int? penultimate = null;
            if (args.TryGetValue("penultimateTileIndex", out string via))
            {
                if (!MovingAttack(action) || !int.TryParse(via, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                    return null;
                penultimate = index;
            }
            var q = Select(view, fight, unit, tile, action, position, penultimate);
            if (q == null) return null;
            var expected = Bind(q, action);
            if (expected.Count != args.Count) return null;
            foreach (var item in expected)
                if (!args.TryGetValue(item.Key, out var value) || value != item.Value) return null;
            return q;
        }

        public static bool Same(BattleCellRequest a, BattleCellRequest b)
        {
            return a != null && b != null && a.Viewer == b.Viewer && a.GameId == b.GameId &&
                a.LoadId == b.LoadId && a.Turn == b.Turn && a.BattleGuid == b.BattleGuid && a.Phase == b.Phase &&
                a.BattleTurn == b.BattleTurn && a.Round == b.Round && a.Unit == b.Unit && a.From == b.From &&
                a.To == b.To && a.Target == b.Target && a.ReservePosition==b.ReservePosition &&
                a.PenultimateTileIndex == b.PenultimateTileIndex;
        }

        private static bool OpposingWall(BattleCompleteState b,int me,VisibleFortification wall)
        {
            int? leader=OpposingLeader(b,me);
            if (!leader.HasValue || wall==null || wall.EmpireIndex==me || !GroupPair(b,out int attacking,out int defending))return false;
            if (wall.VisibleGroupRole==null)return wall.EmpireIndex==leader.Value;
            return b.ViewerTurn.OwnContenderVerified==true &&
                wall.VisibleGroupRole==(leader.Value==attacking ? "Attacker" : "Defender") &&
                (wall.EmpireIndex==leader.Value || wall.EmpireIndex!=attacking && wall.EmpireIndex!=defending);
        }

        public static bool VisibleAttackTarget(EmpireCompleteHumanView v, BattleCellRequest q)
        {
            var b = Find(v, q.BattleGuid);
            if (b == null || !LiveCell(v,b,q.To) || string.IsNullOrEmpty(q.Target)) return false;
            if (q.Target.StartsWith("fort:", StringComparison.Ordinal))
                return b.ViewerTurn.VisibleFortifications?.Count(w => w != null && w.TileIndex == q.To &&
                    OpposingWall(b,q.Viewer,w) && w.HealthRatio > 0 && w.Visible(v, b) &&
                    q.Target == WallTag(w.EmpireIndex)) == 1;
            return VisibleOpponents(v,b).Any(t => t.TileIndex == q.To && q.Target ==
                ContactTag(t.EmpireIndex,t.DefinitionName));
        }

        // LineOfSightHelper tests exposed terrain, then only detected and
        // visible units. Never infer or publish the type of the obstruction.
        public static bool KnownObstruction(EmpireCompleteHumanView v, BattleCellRequest q, int tile)
        {
            if (q == null || tile < 0 || tile == q.From || tile == q.To || !VisibleAttackTarget(v,q)) return false;
            var b = Find(v, q.BattleGuid);
            if (!LiveCell(v,b,tile)) return false;
            var occupant = UnitAt(b, tile);
            if (occupant != null && occupant.BattleUnitState == "Deployed" && occupant.IsVisibleToViewer &&
                (occupant.EmpireIndex == q.Viewer || VisibleOpponents(v,b).Any(u => u.TileIndex == tile))) return true;
            return b.ViewerTurn.VisibleFortifications?.Count(w => w != null && w.TileIndex == tile &&
                w.HealthRatio > 0 && w.Visible(v,b)) == 1;
        }

        public static bool VisibleTerrain(EmpireCompleteHumanView v,BattleCellRequest q,int tile)
        {
            if (q==null || tile==q.From || tile==q.To || !VisibleAttackTarget(v,q) ||
                !LiveCell(v,Find(v,q.BattleGuid),tile))return false;
            return v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile && h.VisibilityState=="LiveVisible" &&
                !string.IsNullOrWhiteSpace(h.TerrainType))==1;
        }

        public static bool VisibleNeighbour(EmpireCompleteHumanView v,BattleCellRequest q)
        {
            if (q==null || q.PenultimateTileIndex.HasValue || !VisibleAttackTarget(v,q))return false;
            var b=Find(v,q.BattleGuid);
            var cell=v.Map.ExploredHexTiles.Find(h=>h.TileIndex==q.From && h.VisibilityState=="LiveVisible");
            return cell?.Neighbors!=null && VisibleOpponents(v,b).Any(u=>cell.Neighbors.Exists(n=>n.TileIndex==u.TileIndex));
        }

        public static bool SafeFailure(EmpireCompleteHumanView v,BattleCellRequest q,BattleCellResult reply)
        {
            var mask=reply?.ActionFailureMask;
            if (v?.Meta==null || q==null || mask?.EnumType!="BattleAttackFailureFlags" || mask.Names==null ||
                mask.Names.Length==0 || mask.Names.Distinct().Count()!=mask.Names.Length ||
                mask.MaskHex==null || !mask.MaskHex.StartsWith("0x",StringComparison.Ordinal) ||
                !ulong.TryParse(mask.MaskHex.Substring(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits) || bits==0 ||
                mask.Names.Any(n=>string.IsNullOrEmpty(n) || n.Any(c=>!char.IsLetterOrDigit(c) && c!='_')) ||
                reply.ActorRestriction!=string.Join(", ",mask.Names) || reply.Succeeded || !Same(q,reply.Selection) ||
                reply.SandboxFrame<v.Meta.SandboxFrame || q.To<0 || reply.Action!="" || reply.Path?.Count!=0 ||
                reply.Reachable?.Count!=0 || reply.Ranged || reply.Forecast!=null || reply.PenultimateTileIndex.HasValue ||
                !Same(q,Select(v,q.BattleGuid,q.Unit,q.To,"inspect",0,q.PenultimateTileIndex)))return false;
            bool contact=VisibleAttackTarget(v,q);
            if (mask.Names.Contains("EnemyUnitAtDestination") && (!contact || !q.Target.StartsWith("visible:",StringComparison.Ordinal)) ||
                mask.Names.Contains("BlockedByNeighbour") && !VisibleNeighbour(v,q) ||
                !contact && (mask.Names.Contains("NoEnemyTarget") || mask.Names.Contains("AlreadyDestroyed")))return false;
            if (!mask.Names.Contains("OutOfSight"))return !reply.OutOfSight.HasValue && !reply.LineOfSightObstructionTileIndex.HasValue;
            return contact && reply.OutOfSight==true && !q.PenultimateTileIndex.HasValue &&
                (!(reply.LineOfSightObstructionTileIndex is int tile) || KnownObstruction(v,q,tile) || VisibleTerrain(v,q,tile));
        }

        public static int? AttackOrigin(BattleCellRequest q, BattleCellResult answer)
        {
            if (q == null || answer == null || !AttackAction(answer.Action)) return null;
            if (!MovingAttack(answer.Action)) return q.From;
            var path = answer.Path;
            if (path == null || path.Count == 0) return null;
            int index = path.Count - 1;
            if (path[index] == q.To) index--;
            return index >= 0 ? (int?)path[index] : null;
        }

        public static bool SafeAnswer(EmpireCompleteHumanView v, BattleCellRequest request, BattleCellResult answer)
        {
            if (v?.Meta == null || request == null || answer == null || !answer.Succeeded || answer.ActionFailureMask!=null || !string.IsNullOrEmpty(answer.ActorRestriction) || answer.SandboxFrame < v.Meta.SandboxFrame ||
                !Same(request, answer.Selection) || answer.Reachable == null || answer.Path == null ||
                answer.LineOfSightObstructionTileIndex.HasValue || answer.OutOfSight == true ||
                answer.OutOfSight.HasValue && (!answer.Ranged || !AttackAction(answer.Action)) ||
                answer.Ranged && !AttackAction(answer.Action) ||
                request.To >= 0 && answer.Reachable.Count > 0 ||
                answer.Reachable.Count != answer.Reachable.Distinct().Count() || answer.Reachable.Contains(request.From))
                return false;
            var b = Find(v, request.BattleGuid);
            if (request.To < 0)
            {
                if (answer.Action != "" || answer.Path.Count != 0 || answer.Ranged) return false;
            }
            else if (!IsCellAction(answer.Action) ||
                !Same(request, Select(v, request.BattleGuid, request.Unit, request.To, answer.Action, 0, request.PenultimateTileIndex))) return false;
            if (answer.Action == Move && (answer.Path.Count == 0 || answer.Path.Last() != request.To)) return false;
            if ((answer.Action == Attack || answer.Action==Breach) && answer.Path.Count > 0) return false;
            if ((answer.Action==MoveBreach || answer.Action==MoveAttack) && answer.Path.Count==0)return false;
            if (!Same(request, Select(v, request.BattleGuid, request.Unit, request.To, "inspect", 0, request.PenultimateTileIndex))) return false;
            var origin = AttackOrigin(request, answer);
            if (answer.PenultimateTileIndex.HasValue && (!MovingAttack(answer.Action) ||
                answer.PenultimateTileIndex != origin || answer.Ranged)) return false;
            if (request.PenultimateTileIndex.HasValue && answer.PenultimateTileIndex != request.PenultimateTileIndex) return false;
            if (answer.Forecast!=null && (answer.Forecast.AttackerTileIndex != origin ||
                !answer.Forecast.Matches(v,request,answer.Action)))return false;
            foreach (int tile in answer.Path.Concat(answer.Reachable))
                if (!LiveCell(v, b, tile) || b.BattleState == BattlePhase.StateDeployment &&
                    b.ViewerTurn.ViewerDeploymentTiles?.Contains(tile) != true) return false;
            return true;
        }
    }
}
