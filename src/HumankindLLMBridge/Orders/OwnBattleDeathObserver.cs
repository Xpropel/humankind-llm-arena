using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Capture only the newly appended UnitAttack under the very object this seat
    // submitted. A battle may disappear before the first post-order snapshot.
    internal static class OwnBattleDeathObserver
    {
        private static readonly object TableLock = new object();
        private static readonly ConditionalWeakTable<Order,Watch> Pending=new ConditionalWeakTable<Order,Watch>();
        private static readonly FieldInfo Frame=AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),"Frame");

        internal sealed class Watch : IDisposable
        {
            internal Order Order;
            internal BattleCellRequest Cell;
            internal string Action;
            internal MatchSnapshotLifetime Scope;
            internal ulong Actor,Contact;
            internal int Origin,ContactOwner,SelectionFrame,Calls,Start;
            internal BattleReport Report;
            internal volatile ObservedBattleDeath Proof;
            internal volatile ObservedBattleImpact Impact;
            internal volatile ObservedWallBreach WallBreach;
            internal bool Explored;
            internal bool IsWallBreach;
            internal int? Direct,Moving;
            internal float? SelectedHealth;

            // Local milestones only. Never log actor, target, event shape, sight or combat values.
            internal volatile bool Started, Bound, Returned;
            private static int directLogUnavailable;

            private void NoteDirectGap(GameActionResultDto ticket,bool returned)
            {
                try
                {
                    if (Volatile.Read(ref directLogUnavailable)!=0 || IsWallBreach || !(Order is OrderBattleAttack) || ticket==null ||
                        ticket.ActionId!=Action || ticket.ActionType!="battle_tactical" ||
                        ticket.OrderType!="OrderBattleAttack" || !ticket.Succeeded || ticket.IsTimeout ||
                        ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
                        ticket.PostOrderResponseValue!=1 || ticket.ObservedTargetDeath!=null ||
                        ticket.ObservedTargetImpact!=null || ticket.ObservedWallBreach!=null ||
                        SnapshotSyncHook.Closing || Scope!=SnapshotSyncHook.ObservedBattleScope ||
                        !Scope.Matches(Cell.GameId) || Scope.LoadId!=Cell.LoadId)return;
                    int calls=Volatile.Read(ref Calls);
                    // Milestone at the ticket read, never a reason for the target outcome.
                    string stage=calls==0?"OwnDirect.NoEntry":calls!=1?"OwnDirect.RepeatedEntry":
                        !Started?"OwnDirect.NoReportStart":!returned?"OwnDirect.NoReturn":
                        !Bound?"OwnDirect.NoReportPair":"OwnDirect.NoReceipt";
                    CaptureDiagnostics.Unavailable(stage);
                }
                catch (Exception)
                {
                    // A broken diagnostic sink must not keep failing on the live order path.
                    Interlocked.Exchange(ref directLogUnavailable,1);
                }
            }

            internal void Complete(GameActionResultDto ticket)
            {
                bool returned=Returned; // Read before the receipts. A late callback is not a paired result.
                var proof=Proof;
                var impact=Impact;
                var breach=WallBreach;
                int count=(proof!=null?1:0)+(impact!=null?1:0)+(breach!=null?1:0);
                if (count==0) { NoteDirectGap(ticket,returned); return; }
                if (count!=1 || Volatile.Read(ref Calls)!=1 || ticket?.ActionId!=Action ||
                    ticket.ActionType!="battle_tactical" || !ticket.Succeeded || ticket.IsTimeout ||
                    ticket.PostOrderResponse!="Valid" || ticket.OrderResponse!="Valid" ||
                    ticket.OrderType!=(proof?.OrderType??impact?.OrderType??breach.OrderType) ||
                    Scope!=SnapshotSyncHook.ObservedBattleScope ||
                    !Scope.Matches(SandboxAccess.GameId) || Scope.LoadId!=Cell.LoadId)return;
                ticket.ObservedTargetDeath=proof;
                ticket.ObservedTargetImpact=impact;
                ticket.ObservedWallBreach=breach;
            }

            public void Dispose() { lock (TableLock) Pending.Remove(Order); }
        }

        internal static Watch Observe(Order order,PlayerObservation observation,BattleCellRequest q,string action,
            ulong target,int? origin)
        {
            if (!(order is OrderBattleAttack || order is OrderBattleMoveAndAttack) ||
                q?.Phase!="ContenderRound" || string.IsNullOrWhiteSpace(action) || q.Unit==0 || target==0 ||
                !origin.HasValue || origin.Value<0)return null;
            bool isWall=q.Target!=null && q.Target.StartsWith("fort:",StringComparison.Ordinal);
            bool isUnit=q.Target!=null && q.Target.StartsWith("visible:",StringComparison.Ordinal);
            if (!isWall && !isUnit)return null;
            var scope=SnapshotSyncHook.ObservedBattleScope;
            var view=observation?.View;
            if (scope==null || !scope.Matches(q.GameId) || scope.LoadId!=q.LoadId ||
                !BattleObservation.Matches(observation,q,target))return null;
            var battle=TacticalGuard.Find(view,q.BattleGuid);
            var actor=TacticalGuard.UnitAt(battle,q.From);
            if (battle==null || actor==null || actor.BattleUnitGuid!=q.Unit || actor.UnitGuid==0 ||
                actor.EmpireIndex!=q.Viewer ||
                (origin.Value!=q.From && !TacticalGuard.LiveCell(view,battle,origin.Value)))return null;
            if (isWall)
            {
                VisibleFortification matchedWall=null;
                var walls=battle.ViewerTurn?.VisibleFortifications;
                if (walls!=null)
                {
                    int hits=0;
                    for (int i=0;i<walls.Count;i++)
                    {
                        var wRow=walls[i];
                        if (wRow==null || wRow.TileIndex!=q.To)continue;
                        matchedWall=wRow;
                        hits++;
                    }
                    if (hits!=1)matchedWall=null;
                }
                if (matchedWall==null || matchedWall.EmpireIndex==q.Viewer || !(matchedWall.HealthRatio>0f) ||
                    !matchedWall.Visible(view,battle) || q.Target!=TacticalGuard.WallTag(matchedWall.EmpireIndex))
                    return null;
                var wallWatch=new Watch {Order=order,Scope=scope,Action=action,Cell=q,Origin=origin.Value,
                    Contact=target,ContactOwner=matchedWall.EmpireIndex,Actor=actor.UnitGuid,
                    SelectionFrame=view.Meta.SandboxFrame,IsWallBreach=true};
                lock (TableLock) Pending.Add(order,wallWatch);
                return wallWatch;
            }
            if (!TacticalGuard.VisibleAttackTarget(view,q))return null;
            var contact=TacticalGuard.UnitAt(battle,q.To);
            if (actor.ViewerTurn?.CannotAttackUnits==true ||
                contact==null || contact.EmpireIndex<0 || contact.EmpireIndex==q.Viewer || !(contact.HealthRatio>0))return null;
            var watch=new Watch {Order=order,Scope=scope,Action=action,Cell=q,Origin=origin.Value,
                Contact=target,ContactOwner=contact.EmpireIndex,Actor=actor.UnitGuid,SelectionFrame=view.Meta.SandboxFrame,
                Direct=actor.ViewerTurn?.AttackCount,Moving=actor.ViewerTurn?.MoveAttackCount,
                SelectedHealth=contact.HealthRatio,Explored=view.Map?.ExploredHexTiles?.Exists(h=>h!=null &&
                    h.TileIndex==q.To && (h.VisibilityState=="LiveVisible" || h.VisibilityState=="ExploredFogged" ||
                    h.VisibilityState=="Detected"))==true};
            lock (TableLock) Pending.Add(order,watch);
            return watch;
        }

        private static bool OrderMatches(Order order,BattleCellRequest q)
        {
            if (order is OrderBattleAttack a)
                return !a.ForceAttack && (ulong)a.BattleGUID==q.BattleGuid && (ulong)a.AttackerGUID==q.Unit &&
                    a.TargetPosition==q.To && !q.PenultimateTileIndex.HasValue;
            return order is OrderBattleMoveAndAttack m && !m.ForceAttack && !m.IgnoreFoW &&
                m.BattleGUID==q.BattleGuid && (ulong)m.AttackerGUID==q.Unit && m.TargetTileIndex==q.To;
        }

        private static Watch Before(object battle,Order order)
        {
            try
            {
                if (order==null)return null;
                Watch w;
                bool found;
                lock (TableLock) found=Pending.TryGetValue(order,out w);
                if (!found || !ReferenceEquals(order,w.Order) ||
                    Interlocked.Increment(ref w.Calls)!=1 || w.Scope!=SnapshotSyncHook.ObservedBattleScope ||
                    !w.Scope.Matches(SandboxAccess.GameId) || AISnapshots.Game?.Turn!=w.Cell.Turn ||
                    !OrderMatches(order,w.Cell))return null;
                var report=BattleReportL1Reader.OwnEndReport(battle,w.Cell);
                if (report==null || report.BattleActionCount<0 ||
                    (report.BattleActions==null ? report.BattleActionCount!=0 : report.BattleActionCount>report.BattleActions.Length))return null;
                w.Report=report;
                w.Start=report.BattleActionCount;
                w.Started=true;
                return w;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // UnitAttack contains the event's own visibility before presentation
        // advances to acknowledgement. Never inspect subsequent occupants.
        private static bool PrimaryVisible(BattleReportAction attack,Watch w,bool stealth)
        {
            var viewer=w.Cell.Viewer;
            var game=AISnapshots.Game;
            if (game?.Turn!=w.Cell.Turn || game.Empires==null || viewer<0 || viewer>=game.Empires.Length ||
                !(game.Empires[viewer] is Amplitude.Mercury.Interop.AI.Entities.MajorEmpire seat) ||
                seat.EmpireIndex!=viewer || attack.BattleVisibility==null)return false;
            bool seen=false;
            foreach (var v in attack.BattleVisibility)
            {
                if (v.TileIndex!=w.Cell.To)continue;
                if (seen || !BattleImpactChecks.EventSight(viewer,seat.EmpireBits,w.Explored,
                    v.ExplorationBits,v.VisibilityBits,v.DetectionBits,stealth))return false;
                seen=true;
            }
            return seen;
        }

        internal static bool IsCombatReportAction(BattleReportActionTypes type)
        {
            return type==BattleReportActionTypes.UnitAttack ||
                   type==BattleReportActionTypes.UnitMoveAndAttack ||
                   type==BattleReportActionTypes.ArtilleryStrike ||
                   type==BattleReportActionTypes.AirStrike ||
                   type==BattleReportActionTypes.MissileStrike ||
                   type==BattleReportActionTypes.NuclearStrike;
        }

        internal static bool ContainsCombatAction(BattleReportAction node)
        {
            return ContainsCombatAction(node,0);
        }

        private static bool ContainsCombatAction(BattleReportAction node,int depth)
        {
            if (IsCombatReportAction(node.Type))return true;
            if (node.ChildrenCount==0)return false;
            if (depth>=8 || node.ChildrenCount<0 || node.Children==null || node.ChildrenCount>node.Children.Length)
                return true;
            for (int i=0;i<node.ChildrenCount;i++)
            {
                if (ContainsCombatAction(node.Children[i],depth+1))return true;
            }
            return false;
        }

        internal static int CountUnexpectedAttackChildren(BattleReportAction attack)
        {
            if (attack.ChildrenCount==0)return 0;
            if (attack.ChildrenCount<0 || attack.Children==null || attack.ChildrenCount>attack.Children.Length)
                return 1;
            int unexpected=0;
            for (int i=0;i<attack.ChildrenCount;i++)
            {
                var child=attack.Children[i];
                bool allowed=child.Type==BattleReportActionTypes.UpdateBattleDistricts ||
                             child.Type==BattleReportActionTypes.UpdateBattleUnits ||
                             child.Type==BattleReportActionTypes.UnitJoined;
                if (!allowed || ContainsCombatAction(child))
                    unexpected++;
            }
            return unexpected;
        }

        private static ObservedBattleImpact ReadImpact(BattleReportAction attack,Watch w,int frame)
        {
            var own=attack.BattleUnitInfo[0];
            var target=attack.BattleUnitInfo[1];
            var visible=PrimaryVisible(attack,w,target.IsStealth);
            if (!w.Direct.HasValue || w.Direct.Value<0 || !w.Moving.HasValue || w.Moving.Value<0 ||
                !w.SelectedHealth.HasValue || !(w.SelectedHealth.Value>0f) || !visible)return null;
            int expectedTargetData=unchecked((int)w.Contact);
            // Battle.Attack stores unchecked((int)(ulong)targetUnit.GUID) only when Attack_UnitPart executed,
            // vs unchecked((int)(ulong)district.GUID) for wall-only Attack_DistrictPart.
            if (attack.AdditionalData!=expectedTargetData)return null;
            int unexpectedChildren=CountUnexpectedAttackChildren(attack);
            var damage=NativeValue.Exact(target.AttackDamage);
            if (!BattleImpactChecks.NativeMatch(w.Cell,w.Origin,w.Actor,w.Contact,w.ContactOwner,attack.EmpireIndex,
                    attack.EntityGUID,own.EmpireIndex,own.BattleUnitGuid,own.UnitGuid,own.WorldPosition.ToTileIndex(),
                    target.EmpireIndex,target.BattleUnitGuid,target.WorldPosition.ToTileIndex(),target.IsDead,
                    target.IsUndeployed,visible,unexpectedChildren,false,
                    NativeValue.Exact(target.HealthRatio),damage) ||
                !NativeValue.TryTotal(target.HealthRatio,target.AttackDamage,out var pre) ||
                NativeValue.Number(pre)!=w.SelectedHealth)return null;
            return new ObservedBattleImpact {
                ActionId=w.Action,OrderType=w.Order.GetType().Name,Selection=w.Cell,
                SelectionFrame=w.SelectionFrame,ObservedAtFrame=frame,OwnUnitGuid=own.UnitGuid,
                AttackOrigin=own.WorldPosition.ToTileIndex(),PriorAttackCount=w.Direct,
                PriorMoveAttackCount=w.Moving,PrimaryAttackDamage=damage,OwnIsDead=own.IsDead
            };
        }

        private static void After(object battle,Watch w)
        {
            if (w==null)return;
            try
            {
                var q=w.Cell;
                if (w.Scope!=SnapshotSyncHook.ObservedBattleScope || !OrderMatches(w.Order,q) ||
                    !BattleReportL1Reader.SameEndReport(battle,q,w.Report))return;
                w.Bound=true;
                int stop=w.Report.BattleActionCount;
                var rows=w.Report.BattleActions;
                if (rows==null || w.Start<0 || stop<=w.Start || stop>rows.Length)return;
                bool moving=w.Order is OrderBattleMoveAndAttack;
                int attacks=0;
                bool ambiguous=false;
                BattleReportAction attack=default;
                for (int i=w.Start;i<stop;i++)
                {
                    var e=rows[i];
                    if (e.Type!=BattleReportActionTypes.UnitAttack && e.Type!=BattleReportActionTypes.UnitMoveAndAttack)
                    {
                        if (IsCombatReportAction(e.Type) || ContainsCombatAction(e))ambiguous=true;
                        continue;
                    }
                    if (++attacks!=1 || moving!=(e.Type==BattleReportActionTypes.UnitMoveAndAttack) ||
                        e.EmpireIndex!=q.Viewer || (ulong)e.EntityGUID!=q.Unit)return;
                    // ExecuteMoveAndAttack adds the wrapper even if movement failed.
                    // Only the second child can carry the attack report; extra children must be reserve UnitJoined.
                    if (moving)
                    {
                        if (e.Children==null || e.ChildrenCount<2 || e.ChildrenCount>e.Children.Length ||
                            e.Children[0].Type!=BattleReportActionTypes.UnitMove || ContainsCombatAction(e.Children[0]) ||
                            e.Children[1].Type!=BattleReportActionTypes.UnitAttack)return;
                        for (int c=2;c<e.ChildrenCount;c++)
                        {
                            var extra=e.Children[c];
                            if (extra.Type!=BattleReportActionTypes.UnitJoined || ContainsCombatAction(extra))
                                ambiguous=true;
                        }
                        attack=e.Children[1];
                    }
                    else
                    {
                        attack=e;
                    }
                }
                if (attacks!=1 || attack.Type!=BattleReportActionTypes.UnitAttack ||
                    attack.BattleUnitInfo==null || attack.BattleUnitInfo.Length!=2 ||
                    attack.EmpireIndex!=q.Viewer || (ulong)attack.EntityGUID!=q.Unit)return;
                var own=attack.BattleUnitInfo[0];
                if (w.IsWallBreach)
                {
                    if (ambiguous || attack.DistrictInfo==null || attack.DistrictInfo.Length!=1 ||
                        CountUnexpectedAttackChildren(attack)!=0 || !own.WorldPosition.IsWorldPositionValid())return;
                    var dist=attack.DistrictInfo[0];
                    if (!dist.WorldPosition.IsWorldPositionValid())return;
                    var damage=NativeValue.Exact(dist.AttackDamage);
                    float? healthAfter=!float.IsNaN(dist.FortificationHealth) && !float.IsInfinity(dist.FortificationHealth)
                        ? (float?)dist.FortificationHealth : null;
                    int actorTile=own.WorldPosition.ToTileIndex();
                    int distTile=dist.WorldPosition.ToTileIndex();
                    if (!WallBreachChecks.NativeMatch(q,w.Origin,w.Actor,w.Contact,attack.EmpireIndex,attack.EntityGUID,
                            own.EmpireIndex,own.BattleUnitGuid,own.UnitGuid,actorTile,attack.AdditionalData,
                            (ulong)dist.SimulationEntityGUID,distTile,damage,healthAfter) ||
                        w.Report.BattleActionCount!=stop || !ReferenceEquals(rows,w.Report.BattleActions) ||
                        !BattleReportL1Reader.SameEndReport(battle,q,w.Report) ||
                        !(Frame?.GetValue(null) is int wallFrame) || wallFrame<w.SelectionFrame)return;
                    w.WallBreach=new ObservedWallBreach {
                        ActionId=w.Action,OrderType=w.Order.GetType().Name,Selection=q,
                        SelectionFrame=w.SelectionFrame,ObservedAtFrame=wallFrame,OwnUnitGuid=own.UnitGuid,
                        AttackOrigin=actorTile,TargetTile=distTile,FortificationDamage=damage,
                        FortificationHealthAfter=healthAfter,OwnIsDead=own.IsDead
                    };
                    return;
                }
                // Attack fills [1] with the primary target. Never inspect splash damage,
                // other units' positions or a report outside this order's append range.
                var contact=attack.BattleUnitInfo[1];
                if ((ulong)contact.BattleUnitGuid!=w.Contact ||
                    !own.WorldPosition.IsWorldPositionValid() || !contact.WorldPosition.IsWorldPositionValid())return;
                if (!contact.IsDead)
                {
                    if (ambiguous || !(Frame?.GetValue(null) is int at) || at<w.SelectionFrame)return;
                    var impact=ReadImpact(attack,w,at);
                    if (impact!=null && w.Report.BattleActionCount==stop && ReferenceEquals(rows,w.Report.BattleActions) &&
                        BattleReportL1Reader.SameEndReport(battle,q,w.Report))w.Impact=impact;
                    return;
                }
                if (ambiguous || CountUnexpectedAttackChildren(attack)!=0 ||
                    attack.AdditionalData!=unchecked((int)w.Contact))return;
                if (!BattleDeathChecks.NativeMatch(q,w.Origin,w.Actor,w.Contact,w.ContactOwner,attack.EmpireIndex,
                        attack.EntityGUID,own.EmpireIndex,own.BattleUnitGuid,own.UnitGuid,own.WorldPosition.ToTileIndex(),
                        contact.EmpireIndex,contact.BattleUnitGuid,contact.WorldPosition.ToTileIndex(),contact.IsDead,
                        NativeValue.Exact(contact.HealthRatio)) || w.Report.BattleActionCount!=stop ||
                    !ReferenceEquals(rows,w.Report.BattleActions) || !BattleReportL1Reader.SameEndReport(battle,q,w.Report) ||
                    !(Frame?.GetValue(null) is int frame) || frame<w.SelectionFrame)return;
                w.Proof=new ObservedBattleDeath {ActionId=w.Action,OrderType=w.Order.GetType().Name,Selection=q,
                    OwnUnitGuid=own.UnitGuid,AttackOrigin=own.WorldPosition.ToTileIndex(),ObservedAtFrame=frame,IsDead=contact.IsDead};
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* A missing native receipt leaves the existing outcome unconfirmed. */ }
            finally { w.Returned=true; }
        }

        [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass",
            "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleAttack")]
        internal static class Direct
        {
            private static void Prefix(object __instance,OrderBattleAttack __0,out Watch __state) =>
                __state=Before(__instance,__0);
            private static void Postfix(object __instance,Watch __state) => After(__instance,__state);
        }

        [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass",
            "Amplitude.Mercury.Simulation.IBattleOrderProcessor.ProcessOrderBattleMoveAndAttack")]
        internal static class Moving
        {
            private static void Prefix(object __instance,OrderBattleMoveAndAttack __0,out Watch __state) =>
                __state=Before(__instance,__0);
            private static void Postfix(object __instance,Watch __state) => After(__instance,__state);
        }
    }
}
