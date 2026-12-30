#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleMoveChecks
    {
        // A target tag describes what was visible on the selected cell. Only an
        // exact OrderBattleMove and a unique native UnitMove can prove movement.
        private static bool FortTag(BattleCellRequest q) =>
            q!=null && q.Viewer>=0 && q.Target!=null && q.Target.StartsWith("fort:",StringComparison.Ordinal) &&
            int.TryParse(q.Target.Substring(5),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out int owner) &&
            owner>=0 && owner!=q.Viewer && q.Target==TacticalGuard.WallTag(owner);

        public static bool FortSelection(EmpireCompleteHumanView view,BattleCellRequest q)
        {
            if (!FortTag(q) || q.Phase!=BattlePhase.StateContenderRound || q.ReservePosition!=0 ||
                q.PenultimateTileIndex.HasValue || view?.Meta?.EmpireIndex!=q.Viewer || view.Meta.WorldSeed.HasValue ||
                !view.Meta.IsAlive || view.Meta.SandboxFrame<0 || !(view.Meta.SeatObservationSequence>0) ||
                view.UnavailableSections?.Count!=0 || view.Map?.ExploredHexTiles==null ||
                view.Map.ExploredHexTiles.Any(h=>h==null))return false;
            var b=TacticalGuard.Find(view,q.BattleGuid);
            var t=b?.ViewerTurn;
            if (t?.OwnContenderVerified!=true || t.AutoDeploy!=false || t.VisibleFortifications==null ||
                t.VisibleFortifications.Any(w=>w==null) || t.VisibleFortifications.Count(w=>w.TileIndex==q.To)!=1 ||
                t.VisibleArenaTiles?.Count(i=>i==q.To)!=1 || t.BattleSightOnly?.Contains(q.To)==true ||
                b.BattleUnits==null || b.BattleUnits.Any(u=>u==null || u.IsVisibleToViewer && !u.IsDead && u.TileIndex==q.To) ||
                b.Report?.Units==null || b.Report.Units.Any(u=>u==null ||
                    u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed && u.TileIndex==q.To))return false;
            return TacticalGuard.Same(q,TacticalGuard.Select(view,q.BattleGuid,q.Unit,q.To,TacticalGuard.Move));
        }

        public static bool NativeMatch(BattleCellRequest q,ulong selectedUnit,int actionSeat,ulong actionActor,
            int actorSeat,ulong actor,ulong actorUnit,int actorTile,string selectedFort=null)
        {
            return q!=null && q.Viewer>=0 && q.Phase==BattlePhase.StateContenderRound && q.Unit!=0 &&
                q.From>=0 && q.To>=0 && q.From!=q.To && !q.PenultimateTileIndex.HasValue &&
                (selectedFort==null ? q.Target=="open" : FortTag(q) && q.Target==selectedFort) &&
                actionSeat==q.Viewer && actorSeat==q.Viewer && actionActor==q.Unit && actor==q.Unit &&
                selectedUnit!=0 && actorUnit==selectedUnit && actorTile==q.To;
        }

        public static bool Bound(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto ticket)
        {
            var r=ticket?.ObservedBattleMove;
            var q=r?.Selection;
            var p=sent?.Parameters;
            if (viewer<0 || turn<0 || q==null || q.Viewer!=viewer || q.Turn!=turn ||
                (q.Phase==BattlePhase.StateDeployment ? !DeploymentMoveChecks.Stamped(r) :
                    q.Phase!=BattlePhase.StateContenderRound || q.Round<0 || r.Deployment!=null) ||
                q.BattleGuid==0 || q.BattleTurn<0 ||
                q.Unit==0 || q.From<0 || q.To<0 || q.From==q.To || q.ReservePosition!=0 ||
                (q.Target!="open" && !FortTag(q)) || q.PenultimateTileIndex.HasValue ||
                string.IsNullOrWhiteSpace(q.GameId) || string.IsNullOrWhiteSpace(q.LoadId) ||
                r.OwnUnitGuid==0 || r.SelectionFrame==null || r.SelectionFrame.Value<0 ||
                r.ObservedAtFrame==null || r.ObservedAtFrame.Value<r.SelectionFrame.Value ||
                r.DestinationTile!=q.To ||
                !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
                ticket.OrderType!="OrderBattleMove" || r.OrderType!="OrderBattleMove" ||
                ticket.ObservedEndRound!=null || ticket.ObservedEndDeployment!=null ||
                ticket.ObservedTargetDeath!=null || ticket.ObservedTargetImpact!=null ||
                ticket.ObservedWallBreach!=null || ticket.ObservedBuyout!=null ||
                ticket.ObservedDisband!=null || ticket.ObservedAirReport!=null ||
                ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
                ticket.EngagementReceipt!=null ||
                string.IsNullOrWhiteSpace(sent?.ActionId) || sent.ActionId!=r.ActionId ||
                ticket.ActionId!=r.ActionId || sent.ActionType!="battle_tactical" ||
                ticket.ActionType!=sent.ActionType || p==null ||
                !p.TryGetValue("operation",out var op) || op!=TacticalGuard.Move)return false;
            var expected=TacticalGuard.Bind(q,TacticalGuard.Move);
            return p.Count==expected.Count && expected.All(kv=>p.TryGetValue(kv.Key,out var actual) && actual==kv.Value);
        }

        public static bool Confirmed(EmpireCompleteHumanView before,GameActionCommandDto sent,
            GameActionResultDto ticket,BattleCellRequest q,int afterFrame)
        {
            var m=before?.Meta;
            if (m==null || q==null || q.Phase!=BattlePhase.StateContenderRound || before.UnavailableSections?.Count!=0 || m.WorldSeed.HasValue ||
                afterFrame<=m.SandboxFrame || !Bound(m.EmpireIndex,m.Turn,sent,ticket))return false;
            var proof=ticket.ObservedBattleMove;
            if (q.Target!="open" && !FortSelection(before,q) || !TacticalGuard.Same(q,proof.Selection) ||
                !TacticalGuard.Same(q,TacticalGuard.Resolve(before,sent.Parameters)) ||
                proof.SelectionFrame<m.SandboxFrame || proof.ObservedAtFrame>afterFrame)return false;
            var b=TacticalGuard.Find(before,q.BattleGuid);
            var prior=TacticalGuard.UnitAt(b,q.From);
            return b?.ViewerTurn?.OwnContenderVerified==true && b.ViewerTurn.ForceAIControl==false &&
                b.ViewerTurn.PlayerControlEnabled && prior!=null && prior.EmpireIndex==m.EmpireIndex &&
                prior.BattleUnitGuid==q.Unit && prior.UnitGuid==proof.OwnUnitGuid &&
                prior.IsVisibleToViewer && !prior.IsDead && TacticalGuard.LiveCell(before,b,q.To);
        }
    }

    // The tactical sight exception only authorizes this seat's battle cells. No strategic read.
    public static class DeploymentMoveChecks
    {
        public static bool Shape(BattleCellRequest q) =>
            q!=null && q.Phase==BattlePhase.StateDeployment && q.Target=="open" &&
            q.Viewer>=0 && q.Turn>0 && q.BattleGuid!=0 && q.BattleTurn>=0 && q.Round>=-1 &&
            q.Unit!=0 && q.From>=0 && q.To>=0 && q.From!=q.To &&
            q.ReservePosition==0 && !q.PenultimateTileIndex.HasValue &&
            !string.IsNullOrWhiteSpace(q.GameId) && !string.IsNullOrWhiteSpace(q.LoadId);

        public static bool Stamped(ObservedBattleMove movement)
        {
            var q=movement?.Selection;
            var d=movement?.Deployment;
            return Shape(q) && d!=null && d.EventType=="UnitTeleport" && d.EmpireIndex==q.Viewer &&
                (d.OwnGroupRole=="Attacker" || d.OwnGroupRole=="Defender") && d.SelectionObservation>0 &&
                d.SelectionCapturedAtUtc.HasValue && d.SelectionCapturedAtUtc.Value!=default &&
                d.SelectionCapturedAtUtc.Value.Offset==TimeSpan.Zero;
        }

        private static BattleReportUnitDto Endpoint(EmpireCompleteHumanView v,BattleCellRequest q,bool after)
        {
            var m=v?.Meta;
            if (!Shape(q) || m==null || m.GameId!=q.GameId || m.LoadId!=q.LoadId || m.Turn!=q.Turn ||
                m.EmpireIndex!=q.Viewer || !m.IsAlive || m.WorldSeed.HasValue || m.SandboxFrame<0 ||
                !(m.SeatObservationSequence>0) || m.CapturedAtUtc==default || v.UnavailableSections?.Count!=0 ||
                v.Map?.HexTilesIncluded!=true || v.Map.ExploredHexTiles==null ||
                v.Map.ExploredHexTiles.Any(x=>x==null))return null;
            var b=TacticalGuard.Find(v,q.BattleGuid);
            var t=b?.ViewerTurn;
            if (!DeploymentEndChecks.OwnParticipant(b,q.Viewer) || !BattleCellVisibility.Current(b,q.Viewer) ||
                !TacticalGuard.InputBound(b,q.Viewer) || b.BattleState!=q.Phase || b.CurrentRound!=q.Round ||
                t.CurrentTurn!=q.BattleTurn || t.DeploymentReady!=false || t.AutoDeploy!=false ||
                b.Report.Units==null || b.Report.Units.Any(u=>u==null) ||
                b.BattleUnits==null || b.BattleUnits.Any(u=>u==null) ||
                t.VisibleFortifications?.Any(w=>w==null)==true)return null;
            foreach(var tile in new[]{q.From,q.To})
            {
                if (t.ViewerDeploymentTiles?.Count(x=>x==tile)!=1 || !TacticalGuard.LiveCell(v,b,tile))return null;
                bool tactical=t.BattleSightOnly?.Contains(tile)==true;
                if (tactical ? t.BattleSightOnly.Count(x=>x==tile)!=1 || t.VisibleArenaTiles.Contains(tile)
                    : t.VisibleArenaTiles.Count(x=>x==tile)!=1 || v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)!=1)
                    return null;
                var living=b.Report.Units.Where(u=>u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed && u.TileIndex==tile).Take(2).ToArray();
                var active=b.BattleUnits.Where(u=>u.IsVisibleToViewer && !u.IsDead && u.TileIndex==tile).Take(2).ToArray();
                bool own=tile==(after?q.To:q.From);
                if (living.Length!=(own?1:0) || !own && active.Length>0 || own && !tactical && active.Length!=1 ||
                    active.Length>1 || active.Any(u=>u.EmpireIndex!=q.Viewer))return null;
            }
            var actor=TacticalGuard.UnitAt(b,after?q.To:q.From);
            if (actor==null || actor.BattleUnitGuid!=q.Unit || actor.UnitGuid==0 || actor.EmpireIndex!=q.Viewer ||
                actor.ViewerTurn==null || actor.BattleUnitState!="Deployed" ||
                actor.Column!=actor.TileIndex%m.WorldWidth || actor.Row!=actor.TileIndex/m.WorldWidth ||
                b.Report.Units.Count(u=>u.BattleUnitGuid==q.Unit || u.UnitGuid==actor.UnitGuid)!=1)return null;
            return actor;
        }

        public static bool Selected(EmpireCompleteHumanView v,BattleCellRequest q) =>
            Endpoint(v,q,false)!=null && TacticalGuard.Same(q,TacticalGuard.Select(v,q.BattleGuid,q.Unit,q.To,TacticalGuard.Move));

        public static bool Confirmed(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            GameActionCommandDto sent,GameActionResultDto ticket,BattleCellRequest q)
        {
            var a=before?.Meta;var z=after?.Meta;
            if (a==null || z==null || !Shape(q) || !BattleMoveChecks.Bound(a.EmpireIndex,a.Turn,sent,ticket) ||
                !TacticalGuard.Same(q,ticket.ObservedBattleMove.Selection) || !Selected(before,q) ||
                a.WorldWidth!=z.WorldWidth || a.WorldHeight!=z.WorldHeight || a.WorldWrap!=z.WorldWrap ||
                a.EmpireGuid!=z.EmpireGuid || a.BridgeVersion!=z.BridgeVersion || a.SandboxFrame>=z.SandboxFrame)return false;
            var own=Endpoint(before,q,false);var last=Endpoint(after,q,true);
            var proof=ticket.ObservedBattleMove;var d=proof.Deployment;
            if (own==null || last==null || own.TileIndex==last.TileIndex || own.UnitGuid!=proof.OwnUnitGuid ||
                own.UnitGuid!=last.UnitGuid || own.ArmyGuid!=last.ArmyGuid || own.DefinitionName!=last.DefinitionName ||
                proof.SelectionFrame<a.SandboxFrame || proof.SelectionFrame>=z.SandboxFrame || proof.ObservedAtFrame>z.SandboxFrame ||
                d.SelectionObservation<a.SeatObservationSequence || d.SelectionObservation>=z.SeatObservationSequence ||
                d.SelectionCapturedAtUtc<a.CapturedAtUtc || d.SelectionCapturedAtUtc>=z.CapturedAtUtc ||
                (d.SelectionObservation==a.SeatObservationSequence ?
                    d.SelectionCapturedAtUtc!=a.CapturedAtUtc || proof.SelectionFrame!=a.SandboxFrame :
                    d.SelectionCapturedAtUtc<=a.CapturedAtUtc))return false;
            var pre=TacticalGuard.Find(before,q.BattleGuid);var post=TacticalGuard.Find(after,q.BattleGuid);
            return pre.AttackerEmpireIndex==post.AttackerEmpireIndex && pre.DefenderEmpireIndex==post.DefenderEmpireIndex &&
                pre.ViewerTurn.OwnGroupRole==d.OwnGroupRole && post.ViewerTurn.OwnGroupRole==d.OwnGroupRole &&
                pre.ViewerTurn.ViewerRole==post.ViewerTurn.ViewerRole;
        }
    }

    public static class WallBreachChecks
    {
        public static bool NativeMatch(BattleCellRequest q,int origin,ulong selectedUnit,ulong selectedDistrict,
            int actionSeat,ulong actionActor,int actorSeat,ulong actor,ulong actorUnit,int actorTile,
            int additionalData,ulong districtGuid,int districtTile,decimal? damage,float? healthAfter)
        {
            return q!=null && q.Viewer>=0 && q.Phase==BattlePhase.StateContenderRound && q.Unit!=0 &&
                q.From>=0 && q.To>=0 && q.From!=q.To &&
                q.Target!=null && q.Target.StartsWith("fort:",StringComparison.Ordinal) &&
                actionSeat==q.Viewer && actorSeat==q.Viewer && actionActor==q.Unit && actor==q.Unit &&
                selectedUnit!=0 && actorUnit==selectedUnit && origin>=0 && actorTile==origin && origin!=q.To &&
                (!q.PenultimateTileIndex.HasValue || q.PenultimateTileIndex.Value==origin) &&
                selectedDistrict!=0 && districtGuid==selectedDistrict &&
                additionalData==unchecked((int)selectedDistrict) && districtTile==q.To &&
                damage.HasValue && damage.Value>0m &&
                healthAfter.HasValue && !float.IsNaN(healthAfter.Value) &&
                !float.IsInfinity(healthAfter.Value) && healthAfter.Value>=0f;
        }

        public static bool Bound(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto ticket)
        {
            var r=ticket?.ObservedWallBreach;
            var q=r?.Selection;
            var p=sent?.Parameters;
            if (viewer<0 || turn<0 || q==null || q.Viewer!=viewer || q.Turn!=turn ||
                q.Phase!=BattlePhase.StateContenderRound || q.BattleGuid==0 || q.BattleTurn<0 || q.Round<0 ||
                q.Unit==0 || q.From<0 || q.To<0 || q.From==q.To || q.ReservePosition!=0 ||
                q.Target==null || !q.Target.StartsWith("fort:",StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(q.GameId) || string.IsNullOrWhiteSpace(q.LoadId) ||
                r.OwnUnitGuid==0 || r.SelectionFrame==null || r.SelectionFrame.Value<0 ||
                r.ObservedAtFrame==null || r.ObservedAtFrame.Value<r.SelectionFrame.Value ||
                r.AttackOrigin==null || r.AttackOrigin.Value<0 || r.AttackOrigin.Value==q.To ||
                (q.PenultimateTileIndex.HasValue && q.PenultimateTileIndex.Value!=r.AttackOrigin.Value) ||
                r.TargetTile!=q.To || !r.FortificationDamage.HasValue || r.FortificationDamage.Value<=0m ||
                !r.FortificationHealthAfter.HasValue || float.IsNaN(r.FortificationHealthAfter.Value) ||
                float.IsInfinity(r.FortificationHealthAfter.Value) || r.FortificationHealthAfter.Value<0f ||
                !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid" ||
                ticket.ObservedEndRound!=null || ticket.ObservedEndDeployment!=null ||
                ticket.ObservedTargetDeath!=null || ticket.ObservedTargetImpact!=null ||
                ticket.ObservedBattleMove!=null || ticket.ObservedBuyout!=null ||
                ticket.ObservedDisband!=null || ticket.ObservedAirReport!=null ||
                ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
                ticket.EngagementReceipt!=null ||
                string.IsNullOrWhiteSpace(sent?.ActionId) || sent.ActionId!=r.ActionId ||
                ticket.ActionId!=r.ActionId || sent.ActionType!="battle_tactical" ||
                ticket.ActionType!=sent.ActionType || r.OrderType!=ticket.OrderType ||
                p==null || !p.TryGetValue("operation",out var op))return false;
            if (op==TacticalGuard.Breach)
            {
                if (ticket.OrderType!="OrderBattleAttack" || r.AttackOrigin.Value!=q.From || q.PenultimateTileIndex.HasValue)
                    return false;
            }
            else if (op!=TacticalGuard.MoveBreach || ticket.OrderType!="OrderBattleMoveAndAttack" ||
                     r.AttackOrigin.Value==q.From)
                return false;
            var expected=TacticalGuard.Bind(q,op);
            return p.Count==expected.Count && expected.All(kv=>p.TryGetValue(kv.Key,out var actual) && actual==kv.Value);
        }

        public static bool Confirmed(EmpireCompleteHumanView before,GameActionCommandDto sent,
            GameActionResultDto ticket,BattleCellRequest q,int afterFrame)
        {
            var m=before?.Meta;
            if (m==null || q==null || before.UnavailableSections?.Count!=0 || m.WorldSeed.HasValue ||
                afterFrame<=m.SandboxFrame || !Bound(m.EmpireIndex,m.Turn,sent,ticket))return false;
            var proof=ticket.ObservedWallBreach;
            if (!TacticalGuard.Same(q,proof.Selection) ||
                !TacticalGuard.Same(q,TacticalGuard.Resolve(before,sent.Parameters)) ||
                proof.SelectionFrame<m.SandboxFrame || proof.ObservedAtFrame>afterFrame)return false;
            var b=TacticalGuard.Find(before,q.BattleGuid);
            var prior=TacticalGuard.UnitAt(b,q.From);
            var walls=b?.ViewerTurn?.VisibleFortifications?.Where(w=>w!=null && w.TileIndex==q.To).Take(2).ToArray();
            if (b?.ViewerTurn?.OwnContenderVerified!=true || b.ViewerTurn.ForceAIControl!=false ||
                !b.ViewerTurn.PlayerControlEnabled || prior==null || prior.EmpireIndex!=m.EmpireIndex ||
                prior.BattleUnitGuid!=q.Unit || prior.UnitGuid!=proof.OwnUnitGuid ||
                !prior.IsVisibleToViewer || prior.IsDead || walls==null || walls.Length!=1)return false;
            var wall=walls[0];
            return wall.EmpireIndex!=m.EmpireIndex && wall.HealthRatio>0f && wall.Visible(before,b) &&
                q.Target==TacticalGuard.WallTag(wall.EmpireIndex) &&
                (proof.AttackOrigin.Value==q.From || TacticalGuard.LiveCell(before,b,proof.AttackOrigin.Value));
        }
    }
}
