#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleStrengthChecks
    {
        // Native BreakdownSources.BaseValues. Enemy lines have no free-form source label.
        public static bool KnownBase(string kind) => kind == "None" || kind == "Standard" ||
            kind == "Surplus" || kind == "Deficit";
    }

    public static class TacticalRules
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
        // The phase exposed to a player must have the exact same seat and
        // round binding required by the selector used to submit end_round.
        public static bool IsOurPhase(BattleCompleteState battle, int me) =>
            TacticalGuard.InputBound(battle,me);

        public static bool CanSelect(BattleCompleteState battle, BattleReportUnitDto u, int me, string action)
        {
            if (!IsOurPhase(battle, me) || u == null || u.EmpireIndex != me || u.BattleUnitGuid == 0 ||
                !u.IsVisibleToViewer || u.IsDead || u.ViewerTurn == null) return false;
            bool placement = battle.BattleState == BattlePhase.StateDeployment;
            if (action==Deploy || action==Reorder)
            {
                if (u.BattleUnitState!="Reserve" && u.BattleUnitState!="Deploying")return false;
                var queue=ReserveQueueChecks.Find(battle,me,u.BattleUnitGuid);
                if (queue==null)return false;
                return action==Reorder ? queue.Units.Count>1 && queue.Reorderable.Contains(u.BattleUnitGuid)
                    : !placement && queue.EntryAvailable==true;
            }
            if (u.IsUndeployed || u.TileIndex < 0 || battle.ViewerTurn.VisibleArenaTiles==null ||
                (u.BattleUnitState != "Deployed" && u.BattleUnitState != "Deploying")) return false;
            if (placement) return action == Move || action == Swap || action == "inspect";
            if (u.ViewerTurn.IsTurnFinished != false || u.ViewerTurn.IsDeployedAndIdle != true) return false;
            switch (action)
            {
                case Move:
                case Swap: return u.CanMove==true;
                case Breach:
                case MoveBreach:
                    return (action==Breach || u.CanMove==true) && u.ViewerTurn.IsBreachUnit==true &&
                        battle.ViewerTurn.VisibleFortifications.Exists(w=>w.EmpireIndex!=me && w.HealthRatio>0);
                case Attack: return u.CanAttack==true && u.ViewerTurn.CannotAttackUnits!=true;
                case MoveAttack: return u.CanMove==true && u.CanAttack==true && u.ViewerTurn.CannotAttackUnits!=true;
                case EndUnit:
                case "inspect": return true;
                default: return false;
            }
        }

        // Only own actionable changes participate in a wake-up signature. Do not include
        // animation frames, hidden opponents, wall clock or decreasing confirmation timers.
        public static string Progress(BattleCompleteState battle, int me)
        {
            var t = battle?.ViewerTurn;
            if (t == null || t.EmpireIndex != me || !TacticalGuard.Participant(battle,me) ||
                t.BattleState!=battle.BattleState || t.OwnContenderVerified==false || battle.BattleGuid==0)return "";
            // A multi-action unit can remain on the same tile with attack still
            // enabled. Use its observed counters and movement, never enemy rows,
            // frame numbers, elapsed timers or private report payloads.
            string Unit(BattleReportUnitDto u) => FormattableString.Invariant(
                $"{u.BattleUnitGuid}/{u.BattleUnitState}/{u.TileIndex}/{u.HealthRatio:R}/{u.CanMove}/{u.CanAttack}/{u.IsDead}/{u.ViewerTurn?.IsTurnFinished}/{u.ViewerTurn?.MovementRatio:R}/{u.ViewerTurn?.AttackCount}/{u.ViewerTurn?.MoveAttackCount}/{u.ViewerTurn?.EndUnitOrderCount}/{u.ViewerTurn?.OwnRoundActions?.MaskHex}/{u.ViewerTurn?.IsDeployedAndIdle}");
            var units=battle.Report?.Units?.Where(u=>u!=null && u.EmpireIndex==me && u.IsVisibleToViewer && u.BattleUnitGuid!=0)
                .OrderBy(u=>u.BattleUnitGuid).Select(Unit) ?? Enumerable.Empty<string>();
            string reserves=string.Join("|",(t.OwnReserves ?? new List<ReserveQueue>()).Where(q=>q!=null)
                .Select(q=>q.ReceiptKey()+"/"+q.EntryAvailable).OrderBy(key=>key,StringComparer.Ordinal));
            return $"{reserves}:{battle.BattleGuid}:{t.CurrentTurn}:{battle.CurrentRound}:{battle.BattleState}:{battle.EmpirePlayingIndex}:" +
                $"{t.DeploymentReady}:{t.HasAcknowledgedPhase}:{t.ForceAIControl}:{t.DeployedUnitThisRound}:" +
                $"{t.OwnConfirmationReady}:{t.AutoDeploy}:{t.CanRetreatNow}:{t.OwnRetreatInProgress}:" +
                $"{t.CanConfirmNow}:{t.CanAcknowledgeResultNow}:{t.OwnReserveQueuesComplete}:"+string.Join(",",units);
        }

        public static List<string> Options(BattleCompleteState battle, int me)
        {
            var result = new List<string>();
            if (!IsOurPhase(battle, me)) return result;
            var report = battle.Report;
            if (report?.Available == true && report.Units != null && report.RoundCount.HasValue && report.RoundCount == battle.CurrentRound)
            {
                foreach (var action in new[] { Move, Attack, MoveAttack, Breach, MoveBreach, Swap, EndUnit, Deploy, Reorder })
                    if (report.Units.Exists(u => CanSelect(battle, u, me, action))) result.Add(action);
            }
            result.Add(battle.BattleState == BattlePhase.StateDeployment ? EndPlacement : EndRound);
            return result;
        }

        public static BattleCompleteState Find(EmpireCompleteHumanView v,ulong id)=>TacticalGuard.Find(v,id);
        public static BattleReportUnitDto UnitAt(BattleCompleteState b,int tile)=>TacticalGuard.UnitAt(b,tile);
        public static bool LiveCell(EmpireCompleteHumanView v,BattleCompleteState b,int tile)=>TacticalGuard.LiveCell(v,b,tile);

        // Describe the two observations independently. Never use map sight
        // to authorize a battlefield cell or tactical sight to reveal a map tile.
        public static string SightScope(EmpireCompleteHumanView v,BattleCompleteState b,int tile)
        {
            var m=v?.Meta;
            if(m==null || m.EmpireIndex<0 || m.SandboxFrame<0 || m.WorldWidth<=0 || m.WorldHeight<=0 ||
                tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null || v.UnavailableSections?.Count!=0 ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                !BattleCellVisibility.Current(b,m.EmpireIndex) || b.ViewerTurn.VisibleArenaTiles==null ||
                b.BattleState!="Deployment" && b.BattleState!="ContenderRound")return "";
            var rows=v.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray();
            if(rows.Length>1 || rows.Length==1 &&
                (rows[0].Column!=tile%m.WorldWidth || rows[0].Row!=tile/m.WorldWidth))return "";
            bool strategic=rows.Length==1 && rows[0].VisibilityState=="LiveVisible";
            bool tactical=LiveCell(v,b,tile);
            if(strategic && !tactical)
                return $"Strategic map F{m.SandboxFrame} is LiveVisible here. Current battlefield sight is unconfirmed.";
            if(!strategic && tactical && b.ViewerTurn.BattleSightOnly?.Contains(tile)==true)
                return $"Battle-only sight at F{m.SandboxFrame}. This grants no strategic map visibility.";
            return "";
        }
        public static string ContactTag(int owner,string definition)=>TacticalGuard.ContactTag(owner,definition);
        public static string WallTag(int owner)=>TacticalGuard.WallTag(owner);
        public static IEnumerable<BattleReportUnitDto> VisibleOpponents(EmpireCompleteHumanView v,BattleCompleteState b)=>
            TacticalGuard.VisibleOpponents(v,b);

        // Explanations are derived exclusively from this player's filtered panel. No call
        // to the simulation is made to distinguish a concealed unit from an empty cell.
        public static string SelectionProblem(EmpireCompleteHumanView v,ulong id,ulong actor,int dest,string op)
        {
            const string refresh="Refresh your participant battle and select a current own unit. No order sent.";
            var b=Find(v,id);
            string stamp = v?.Meta == null
                ? string.Empty
                : (v.Meta.SeatObservationSequence is long seatObs
                    ? $" [SeatObsSeq={seatObs}, Frame=F{v.Meta.SandboxFrame}]"
                    : $" [Frame=F{v.Meta.SandboxFrame}]");
            if (b?.ViewerTurn==null || v.Meta.EmpireIndex<0 || b.ViewerTurn.EmpireIndex!=v.Meta.EmpireIndex ||
                b.ViewerTurn.BattleState!=b.BattleState)return refresh+stamp;
            int me=v.Meta.EmpireIndex;
            if (!IsOurPhase(b,me))return $"No unit input for your side in this phase ({b.BattleState}). Refresh battle:{id}.{stamp}";
            if (actor==0 || b.Report?.Units==null)return refresh+stamp;
            var self=b.Report.Units.Where(u=>u.EmpireIndex==me && u.BattleUnitGuid==actor && u.IsVisibleToViewer).Take(2).ToArray();
            if (self.Length!=1)return $"Choose an own battleUnitId from battle:{id}:roster. Army and world unit IDs do not select a battle actor.{stamp}";
            var u=self[0];
            if (u.IsDead || u.ViewerTurn?.IsTurnFinished==true && b.BattleState=="ContenderRound")
                return $"Your unit {actor} is {(u.IsDead?"lost":"finished for this round")}. Select another actor or end_round.{stamp}";
            if (b.BattleState=="Deployment" && (AttackAction(op) || op==EndUnit))
                return $"Attacks and end_unit require your combat round. Check placement, swapping or end_deployment.{stamp} No order sent.";
            if (op==Reorder)return $"Check your reserve queue in battle:{id}:roster. Choose a different position within the same queue.{stamp}";
            if (op==Deploy)return $"Only a current reserve or deploying unit can enter. See battle:{id}:roster.{stamp}";
            if (dest>=0)
            {
                if (!LiveCell(v,b,dest))
                {
                    string scope=SightScope(v,b,dest);
                    if(scope.Length>0)scope+=" ";
                    return $"{scope}Choose a visible cell on this battlefield (OutOfSight), never substitute another target automatically.{stamp} No order sent.";
                }
                if (b.BattleState=="Deployment" && b.ViewerTurn.ViewerDeploymentTiles?.Contains(dest)!=true)
                    return $"Choose a cell in your current deployment area.{stamp}";
                var there=UnitAt(b,dest);
                string cell=$"({dest%v.Meta.WorldWidth},{dest/v.Meta.WorldWidth})";
                if (there?.EmpireIndex==me)
                {
                    if (dest==u.TileIndex)return $"Your selected unit already occupies {cell}.{stamp}";
                    if (op==Attack || op==MoveAttack || op==Move)
                        return $"{cell} is occupied by your side. It is not an attack target. Inspect a swap or check battle:{id}:targets.{stamp}";
                }
                if ((op==Attack || op==MoveAttack) && !VisibleOpponents(v,b).Any(t=>t.TileIndex==dest))
                    return $"No confirmed visible opposing unit at {cell} (never substitute another target automatically).{stamp} Check battle:{id}:targets. No order sent.";
                if (op==Swap && there?.EmpireIndex!=me)return $"Swapping requires a different deployed unit belonging to your side.{stamp}";
                if ((op==Attack || op==MoveAttack) && u.CanAttack==false)return $"Your unit {actor} cannot attack again now.{stamp}";
                if ((op==Move || op==MoveAttack || op==Swap) && u.CanMove==false)return $"Your unit {actor} cannot move now.{stamp}";
            }
            return $"No matching action for unit {actor}. Inspect battle:{id}:unit:{actor} before another selection.{stamp}";
        }

        public static BattleCellRequest Select(EmpireCompleteHumanView view, ulong battleId,
            ulong unit, int target, string action,int reservePosition=0, int? penultimateTileIndex=null)
        {
            var q=TacticalGuard.Select(view,battleId,unit,target,action,reservePosition,penultimateTileIndex);
            if (q==null)return null;
            var b=Find(view,battleId);
            if (!IsOurPhase(b,view.Meta.EmpireIndex))return null;
            if (action!="inspect" && target>=0 && b.BattleState==BattlePhase.StateDeployment &&
                b.ViewerTurn.ViewerDeploymentTiles?.Contains(target)!=true)return null;
            if (action==Deploy || action==Reorder)
            {
                var row=b.Report.Units.First(u=>u.BattleUnitGuid==unit);
                if (!CanSelect(b,row,q.Viewer,action) || action==Reorder &&
                    !ReserveQueueChecks.Find(b,q.Viewer,unit).CanMove(unit,reservePosition))return null;
            }
            if (WallAction(action) && b.Report.Units.First(u=>u.BattleUnitGuid==unit).ViewerTurn.IsBreachUnit==false)return null;
            return q;
        }

        public static Dictionary<string,string> Bind(BattleCellRequest q,string action)=>TacticalGuard.Bind(q,action);

        public static BattleCellRequest Resolve(EmpireCompleteHumanView view,IDictionary<string,string> args)
        {
            var q=TacticalGuard.Resolve(view,args);
            return q==null ? null : Select(view,q.BattleGuid,q.Unit,q.To,args["operation"],q.ReservePosition,q.PenultimateTileIndex);
        }

        public static bool Same(BattleCellRequest a,BattleCellRequest b)=>TacticalGuard.Same(a,b);
        public static bool VisibleAttackTarget(EmpireCompleteHumanView v,BattleCellRequest q)=>TacticalGuard.VisibleAttackTarget(v,q);
        public static bool KnownObstruction(EmpireCompleteHumanView v,BattleCellRequest q,int tile)=>TacticalGuard.KnownObstruction(v,q,tile);
        public static int? AttackOrigin(BattleCellRequest q,BattleCellResult a)=>TacticalGuard.AttackOrigin(q,a);

        // Only a known enemy cell can return a range, actor or domain restriction.
        // Do not publish candidate counts, neighbour checks, invisible blockers or raw flags.
        public static string ExplainRestriction(EmpireCompleteHumanView v,BattleCellRequest q,BattleCellResult reply)
        {
            if (reply?.ActionFailureMask!=null)
            {
                if (!BattleRestrictionFlags.Match(reply.ActionFailureMask) || !TacticalGuard.SafeFailure(v,q,reply))return "";
                string location=reply.LineOfSightObstructionTileIndex is int cell
                    ? $" Line of sight is blocked at ({cell % v.Meta.WorldWidth},{cell / v.Meta.WorldWidth})." : "";
                var labels=reply.ActionFailureMask.Names.Select(ActorExplanation).Where(text=>text.Length>0).Distinct();
                var header=(reply.ActorRestriction ?? "")+location;
                return header.Length==0 ? string.Join(" ",labels) : string.Join(" ",new[]{header}.Concat(labels));
            }
            if (v?.Meta==null || q==null || reply==null || reply.Succeeded || !Same(q,reply.Selection) ||
                reply.SandboxFrame<v.Meta.SandboxFrame || q.To<0 || q.Phase!="ContenderRound" ||
                reply.Action!="" || reply.Path?.Count!=0 || reply.Reachable?.Count!=0 || reply.Ranged || reply.Forecast!=null ||
                !Same(q,Select(v,q.BattleGuid,q.Unit,q.To,"inspect",0,q.PenultimateTileIndex)) ||
                !VisibleAttackTarget(v,q) || reply.PenultimateTileIndex.HasValue) return "";
            if (string.IsNullOrWhiteSpace(reply.ActorRestriction))return "";
            var flags=reply.ActorRestriction.Split(',').Select(x=>x.Trim()).ToArray();
            if (flags.Distinct().Count()!=flags.Length)return "";
            bool sight=flags.Contains("OutOfSight");
            if (!sight && (reply.OutOfSight.HasValue || reply.LineOfSightObstructionTileIndex.HasValue))return "";
            if (flags.Length>1 && flags.Contains("NoDirectChoice"))return "";
            var descriptions=new List<string>();
            foreach (string flag in flags)
            {
                string part;
                if (flag=="OutOfSight")
                {
                    if (reply.OutOfSight!=true || q.PenultimateTileIndex.HasValue)return "";
                    if (reply.LineOfSightObstructionTileIndex is int tile)
                    {
                        if (!KnownObstruction(v,q,tile))return "";
                        part=$"OutOfSight. Line of sight is blocked at ({tile % v.Meta.WorldWidth},{tile / v.Meta.WorldWidth}).";
                    }
                    else part="OutOfSight. The engine reports no line of sight to this visible target.";
                }
                else part=ActorExplanation(flag);
                if (part=="")return "";
                descriptions.Add(part);
            }
            var message=string.Join(" ",descriptions.Distinct());
            return flags.Length==1?message:"["+string.Join(", ",flags)+"] "+message;
        }

        // Cross the player boundary with actor-local or already verified facts only.
        // A hidden path or neighbour must not become an extra cursor sensor.
        public static string ActorFlags(string source,bool confirmedSight)
        {
            if (string.IsNullOrEmpty(source))return null;
            var flags=source.Split(',').Select(x=>x.Trim())
                .Where(x=>x=="OutOfSight" ? confirmedSight : x!="NoDirectChoice" && ActorExplanation(x)!="")
                .Distinct().ToArray();
            return flags.Length==0?null:string.Join(", ",flags);
        }

        private static string ActorExplanation(string reason)
        {
            switch(reason)
            {
                case "NoDirectChoice": return "No attack is offered at this visible cell now.";
                case "TooFar": case "OutOfRangeNoMove": return "The visible target is out of range for this action.";
                case "NeedToMoveFirst": return "The engine requires a separate movement first.";
                case "AlreadyPlayed": case "NoAttackPlayability": return "This unit cannot attack again in the current phase.";
                case "NoMovePlayability": case "CannotMoveImmobile": return "This unit cannot move now.";
                case "OutOfRoundMovement":
                    return "Not enough remaining tactical movement this round to reach or enter this cell (path cost and terrain breakdown are not exposed by this flag).";
                case "InvalidPath":
                    return "No valid tactical path exists from this unit to the target cell this round (path cost and blocking obstacle are not exposed by this flag).";
                case "SeaLandIncompatible":
                    return "Attacker is on water and cannot execute this melee attack onto a land target; disembark onto land first or use a ranged attack able to target ashore.";
                case "LandSeaIncompatible":
                    return "Attacker is on land and cannot execute this melee attack onto a water target; embark onto coastal water first (requires embark/seafaring capability) or use a ranged attack.";
                case "LandSeafaringIncompatible":
                    return "This land unit lacks required seafaring/embark capability for this water or coastline action; unlock embark/seafaring technology for water transport or route via land.";
                case "CannotAttackTargetType": case "CannotMeleeAttackHover":return "The selected unit cannot attack this target type.";
                case "CannotAttack": return "This unit cannot currently attack.";
                case "InvalidAttackTransition":return "The engine disallows this attack transition.";
                default:return "";
            }
        }

        public static bool SafeAnswer(EmpireCompleteHumanView v,BattleCellRequest request,BattleCellResult answer)
        {
            if (!TacticalGuard.SafeAnswer(v,request,answer))return false;
            // Archived projections predate native enum codes and carried only
            // four base kinds. Preserve their protection against free text.
            bool Typed(List<BattleStrengthLine> lines)=>lines==null || lines.All(line=>
                line.BaseValueCode.HasValue || BattleStrengthChecks.KnownBase(line.BaseValue));
            return Typed(answer.Forecast?.ContactCombatStrengthBreakdown) && Typed(answer.Forecast?.OwnCombatStrengthBreakdown);
        }
    }
}
