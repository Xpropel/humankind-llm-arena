#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleDeathChecks
    {
        // Matching opaque handles is confined to the game process. No opponent
        // identifier, final position, reserves or other report rows go on the wire.
        public static bool NativeMatch(BattleCellRequest q,int origin,ulong selectedUnit,ulong selectedContact,int contactOwner,
            int actionSeat,ulong actionActor,int actorSeat,ulong actor,ulong actorUnit,int actorTile,
            int targetSeat,ulong target,int targetTile,bool isDead,decimal? health) =>
            isDead && health<=0 && SameContact(q,origin,selectedUnit,selectedContact,contactOwner,actionSeat,
                actionActor,actorSeat,actor,actorUnit,actorTile,targetSeat,target,targetTile);

        internal static bool SameContact(BattleCellRequest q,int origin,ulong selectedUnit,ulong selectedContact,int contactOwner,
            int actionSeat,ulong actionActor,int actorSeat,ulong actor,ulong actorUnit,int actorTile,
            int targetSeat,ulong target,int targetTile)
        {
            return q!=null && q.Viewer>=0 && q.Phase=="ContenderRound" && q.Unit!=0 && q.To>=0 && q.From>=0 &&
                q.Target?.StartsWith("visible:",StringComparison.Ordinal)==true && q.From!=q.To &&
                actionSeat==q.Viewer && actorSeat==q.Viewer && actionActor==q.Unit && actor==q.Unit &&
                selectedUnit!=0 && actorUnit==selectedUnit && origin>=0 && actorTile==origin && origin!=q.To &&
                (!q.PenultimateTileIndex.HasValue || q.PenultimateTileIndex==origin) &&
                contactOwner>=0 && contactOwner!=q.Viewer && targetSeat==contactOwner && selectedContact!=0 &&
                selectedContact!=q.Unit && target==selectedContact && targetTile==q.To;
        }

        public static bool Bound(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto ticket)
        {
            var p=sent?.Parameters;
            var r=ticket?.ObservedTargetDeath;
            var q=r?.Selection;
            if (viewer<0 || turn<0 || q==null || q.Viewer!=viewer || q.Turn!=turn || q.Phase!="ContenderRound" ||
                q.Round<0 || q.BattleTurn<0 || q.Unit==0 || q.BattleGuid==0 || q.From<0 || q.To<0 || q.From==q.To ||
                q.ReservePosition!=0 || q.Target?.StartsWith("visible:",StringComparison.Ordinal)!=true ||
                string.IsNullOrWhiteSpace(q.LoadId) || string.IsNullOrWhiteSpace(q.GameId) ||
                r.OwnUnitGuid==0 || r.ObservedAtFrame is not >=0 || r.IsDead!=true || r.AttackOrigin is not >=0 ||
                r.AttackOrigin==q.To || q.PenultimateTileIndex.HasValue && q.PenultimateTileIndex!=r.AttackOrigin ||
                !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
                ticket.ObservedBuyout!=null || ticket.ObservedDisband!=null || ticket.ObservedEndRound!=null ||
                ticket.ObservedTargetImpact!=null || ticket.ObservedBattleMove!=null || ticket.ObservedWallBreach!=null ||
                string.IsNullOrWhiteSpace(sent?.ActionId) || sent.ActionId!=ticket.ActionId || r.ActionId!=sent.ActionId ||
                ticket.ActionType!="battle_tactical" || sent.ActionType!=ticket.ActionType || r.OrderType!=ticket.OrderType ||
                p==null || !p.TryGetValue("operation",out var op))return false;
            if (op==TacticalGuard.Attack)
            {
                if (ticket.OrderType!="OrderBattleAttack" || r.AttackOrigin!=q.From || q.PenultimateTileIndex.HasValue)return false;
            }
            else if (op!=TacticalGuard.MoveAttack || ticket.OrderType!="OrderBattleMoveAndAttack" || r.AttackOrigin==q.From)
                return false;
            var expected=TacticalGuard.Bind(q,op);
            return expected.Count==p.Count && expected.All(kv=>p.TryGetValue(kv.Key,out var value) && value==kv.Value);
        }

        public static bool Confirmed(EmpireCompleteHumanView before,GameActionCommandDto sent,GameActionResultDto ticket,
            BattleCellRequest q,int afterFrame)
        {
            var meta=before?.Meta;
            if (meta==null || q==null || before.UnavailableSections?.Count!=0 || afterFrame<=meta.SandboxFrame ||
                !Bound(meta.EmpireIndex,meta.Turn,sent,ticket))return false;
            var proof=ticket.ObservedTargetDeath;
            if (!TacticalGuard.Same(q,proof.Selection) || !TacticalGuard.Same(q,TacticalGuard.Resolve(before,sent.Parameters)) ||
                proof.ObservedAtFrame<meta.SandboxFrame || proof.ObservedAtFrame>afterFrame ||
                !TacticalGuard.VisibleAttackTarget(before,q))return false;
            var b=TacticalGuard.Find(before,q.BattleGuid);
            var selected=TacticalGuard.UnitAt(b,q.To);
            return selected!=null && selected.IsVisibleToViewer && !selected.IsDead && selected.HealthRatio>0 &&
                b.Report?.Units?.Count(u=>u?.EmpireIndex==meta.EmpireIndex && u.BattleUnitGuid==q.Unit &&
                    u.UnitGuid==proof.OwnUnitGuid && u.TileIndex==q.From && u.IsVisibleToViewer && !u.IsDead)==1 &&
                (proof.AttackOrigin==q.From || TacticalGuard.LiveCell(before,b,proof.AttackOrigin.Value));
        }
    }
}
