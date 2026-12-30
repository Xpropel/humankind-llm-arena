#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleImpactChecks
    {
        // Same seat mask and exploration policy as the native tactical layer.
        // The report is historical and never grants a cell for a new action.
        public static bool EventSight(int viewer,int bit,bool previouslyExplored,int explored,
            int visible,int detected,bool stealth) =>
            viewer>=0 && viewer<sizeof(int)*8 && unchecked((uint)bit)==(1u<<viewer) &&
            (previouslyExplored || (explored&bit)!=0) && (visible&bit)!=0 && (!stealth || (detected&bit)!=0);

        // Reject area, wall or ambiguous events. A matching template alone is
        // not an identity. The two full contact GUIDs stay inside the bridge.
        public static bool NativeMatch(BattleCellRequest q,int origin,ulong selectedUnit,ulong selectedContact,int contactOwner,
            int actionSeat,ulong actionActor,int actorSeat,ulong actor,ulong actorUnit,int actorTile,
            int targetSeat,ulong target,int targetTile,bool dead,bool undeployed,bool visible,
            int children,bool district,decimal? health,decimal? damage) =>
            !dead && !undeployed && visible && children==0 && !district && health>0 && damage>=0 &&
            BattleDeathChecks.SameContact(q,origin,selectedUnit,selectedContact,contactOwner,actionSeat,actionActor,
                actorSeat,actor,actorUnit,actorTile,targetSeat,target,targetTile);

        public static bool Bound(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto ticket)
        {
            var r=ticket?.ObservedTargetImpact;
            var q=r?.Selection;
            var p=sent?.Parameters;
            if (viewer<0 || turn<0 || q==null || q.Viewer!=viewer || q.Turn!=turn || q.Phase!="ContenderRound" ||
                q.BattleGuid==0 || q.BattleTurn<0 || q.Round<0 || q.Unit==0 || q.From<0 || q.To<0 || q.From==q.To ||
                q.ReservePosition!=0 || q.Target?.StartsWith("visible:",StringComparison.Ordinal)!=true ||
                string.IsNullOrWhiteSpace(q.GameId) || string.IsNullOrWhiteSpace(q.LoadId) ||
                r.OwnUnitGuid==0 || r.SelectionFrame is not >=0 || r.ObservedAtFrame is not >=0 ||
                r.ObservedAtFrame<r.SelectionFrame || r.PriorAttackCount is not >=0 || r.PriorMoveAttackCount is not >=0 ||
                r.PrimaryAttackDamage is not >=0 || r.AttackOrigin is not >=0 || r.AttackOrigin==q.To ||
                q.PenultimateTileIndex.HasValue && q.PenultimateTileIndex!=r.AttackOrigin ||
                !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" ||
                ticket.ObservedEndRound!=null || ticket.ObservedBuyout!=null || ticket.ObservedDisband!=null ||
                ticket.ObservedTargetDeath!=null || ticket.ObservedBattleMove!=null || ticket.ObservedWallBreach!=null ||
                ticket.ObservedAirReport!=null || ticket.EngagementReceipt!=null ||
                string.IsNullOrWhiteSpace(sent?.ActionId) || sent.ActionId!=r.ActionId || ticket.ActionId!=r.ActionId ||
                ticket.ActionType!="battle_tactical" || sent.ActionType!=ticket.ActionType || r.OrderType!=ticket.OrderType ||
                p==null || !p.TryGetValue("operation",out var op))return false;
            if (op==TacticalGuard.Attack)
            {
                if (ticket.OrderType!="OrderBattleAttack" || r.AttackOrigin!=q.From || q.PenultimateTileIndex.HasValue)return false;
            }
            else if (op!=TacticalGuard.MoveAttack || ticket.OrderType!="OrderBattleMoveAndAttack" || r.AttackOrigin==q.From)
                return false;
            var expected=TacticalGuard.Bind(q,op);
            return p.Count==expected.Count && expected.All(kv=>p.TryGetValue(kv.Key,out var actual) && actual==kv.Value);
        }

        // Called only after a separate, same-seat before/after comparison
        // establishes exactly one new own attack and preserves the other counter.
        public static bool MatchesActor(EmpireCompleteHumanView before,GameActionCommandDto sent,GameActionResultDto ticket,
            BattleCellRequest q,BattleReportUnitDto actor,int afterFrame)
        {
            var m=before?.Meta;
            if (m==null || q==null || before.UnavailableSections?.Count!=0 || m.WorldSeed.HasValue ||
                afterFrame<=m.SandboxFrame || !Bound(m.EmpireIndex,m.Turn,sent,ticket))return false;
            var proof=ticket.ObservedTargetImpact;
            if (!TacticalGuard.Same(q,proof.Selection) || !TacticalGuard.Same(q,TacticalGuard.Resolve(before,sent.Parameters)) ||
                proof.SelectionFrame<m.SandboxFrame || proof.ObservedAtFrame>afterFrame ||
                !TacticalGuard.VisibleAttackTarget(before,q))return false;
            var b=TacticalGuard.Find(before,q.BattleGuid);
            var contact=TacticalGuard.UnitAt(b,q.To);
            var prior=TacticalGuard.UnitAt(b,q.From);
            return b?.ViewerTurn?.OwnContenderVerified==true && b.ViewerTurn.ForceAIControl==false &&
                b.ViewerTurn.PlayerControlEnabled && actor?.EmpireIndex==m.EmpireIndex && actor.IsVisibleToViewer &&
                actor.UnitGuid==proof.OwnUnitGuid && actor.BattleUnitGuid==q.Unit && actor.TileIndex==proof.AttackOrigin &&
                prior?.EmpireIndex==m.EmpireIndex && prior.UnitGuid==proof.OwnUnitGuid && prior.BattleUnitGuid==q.Unit &&
                prior.ViewerTurn?.AttackCount==proof.PriorAttackCount && prior.ViewerTurn.MoveAttackCount==proof.PriorMoveAttackCount &&
                contact?.IsVisibleToViewer==true && contact.EmpireIndex!=m.EmpireIndex && contact.HealthRatio>0 &&
                !float.IsInfinity(contact.HealthRatio.Value) && (float)proof.PrimaryAttackDamage.Value<contact.HealthRatio.Value &&
                (proof.AttackOrigin==q.From || TacticalGuard.LiveCell(before,b,proof.AttackOrigin.Value));
        }

        // Closing-blow retaliation self-kill: attacker fell to enemy counterattack and
        // closed the battle before the post-order snapshot, so no surviving `actor` row exists.
        public static bool ConfirmedSelfKill(EmpireCompleteHumanView before,GameActionCommandDto sent,
            GameActionResultDto ticket,BattleCellRequest q,int afterFrame)
        {
            var m=before?.Meta;
            if (m==null || q==null || before.UnavailableSections?.Count!=0 || m.WorldSeed.HasValue ||
                afterFrame<=m.SandboxFrame || !Bound(m.EmpireIndex,m.Turn,sent,ticket))return false;
            var proof=ticket.ObservedTargetImpact;
            if (proof.OwnIsDead!=true || !TacticalGuard.Same(q,proof.Selection) ||
                !TacticalGuard.Same(q,TacticalGuard.Resolve(before,sent.Parameters)) ||
                proof.SelectionFrame<m.SandboxFrame || proof.ObservedAtFrame>afterFrame ||
                !TacticalGuard.VisibleAttackTarget(before,q))return false;
            var b=TacticalGuard.Find(before,q.BattleGuid);
            var contact=TacticalGuard.UnitAt(b,q.To);
            var prior=TacticalGuard.UnitAt(b,q.From);
            return b?.ViewerTurn?.OwnContenderVerified==true && b.ViewerTurn.ForceAIControl==false &&
                b.ViewerTurn.PlayerControlEnabled && prior?.EmpireIndex==m.EmpireIndex &&
                prior.UnitGuid==proof.OwnUnitGuid && prior.BattleUnitGuid==q.Unit &&
                prior.IsVisibleToViewer && !prior.IsDead &&
                prior.ViewerTurn?.AttackCount==proof.PriorAttackCount &&
                prior.ViewerTurn.MoveAttackCount==proof.PriorMoveAttackCount &&
                contact?.IsVisibleToViewer==true && contact.EmpireIndex!=m.EmpireIndex &&
                contact.HealthRatio>0 && !float.IsInfinity(contact.HealthRatio.Value) &&
                (float)proof.PrimaryAttackDamage.Value<contact.HealthRatio.Value &&
                (proof.AttackOrigin==q.From || TacticalGuard.LiveCell(before,b,proof.AttackOrigin.Value));
        }
    }
}
