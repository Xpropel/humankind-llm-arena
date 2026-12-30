#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The native end-deployment validator only checks that the battle exists
    // and has reached deployment. It does not check the selected contender.
    public static class DeploymentEndChecks
    {
        public static bool OwnParticipant(BattleCompleteState battle,int viewer)
        {
            var t=battle?.ViewerTurn;
            if (viewer<0 || t==null || t.EmpireIndex!=viewer || t.BattleState!=battle.BattleState ||
                battle.BattleGuid==0 || battle.AttackerEmpireIndex==viewer && battle.DefenderEmpireIndex==viewer ||
                t.OwnContenderVerified!=true || t.ForceAIControl!=false || !t.PlayerControlEnabled ||
                (t.OwnGroupRole!="Attacker" && t.OwnGroupRole!="Defender"))return false;
            // Sorties can reverse the tactical side. Only compare the two
            // observed group names to each other, never derive one from the other.
            if (battle.AttackerEmpireIndex==viewer)return t.ViewerRole=="Attacker";
            if (battle.DefenderEmpireIndex==viewer)return t.ViewerRole=="Defender";
            return TacticalGuard.VerifiedReinforcement(battle,viewer);
        }

        public static bool Bound(int viewer,int turn,GameActionCommandDto sent,GameActionResultDto result)
        {
            var r=result?.ObservedEndDeployment;
            var q=r?.Selection;
            var p=sent?.Parameters;
            if (viewer<0 || turn<0 || q==null || q.Viewer!=viewer || q.Turn!=turn ||
                q.Phase!=BattlePhase.StateDeployment || q.BattleGuid==0 || q.BattleTurn<0 ||
                q.Round< -1 || q.Unit!=0 || q.From!=-1 || q.To!=-1 || q.ReservePosition!=0 ||
                q.Target!=string.Empty || q.PenultimateTileIndex.HasValue ||
                string.IsNullOrWhiteSpace(q.GameId) || string.IsNullOrWhiteSpace(q.LoadId) ||
                r.SelectionFrame is not >=0 || r.ObservedAtFrame is not >=0 || r.ObservedAtFrame<r.SelectionFrame ||
                r.EmpireIndex!=viewer || r.EventType!="EndDeployment" || r.DeploymentReady!=true ||
                (r.OwnGroupRole!="Attacker" && r.OwnGroupRole!="Defender") || p==null ||
                string.IsNullOrWhiteSpace(sent.ActionId) || sent.ActionId!=r.ActionId || result.ActionId!=r.ActionId ||
                sent.ActionType!="battle_tactical" || result.ActionType!=sent.ActionType || !result.Succeeded ||
                result.IsTimeout || result.OrderType!="OrderBattleEndDeployment" || result.OrderResponse!="Valid" ||
                result.PostOrderResponse!="Valid" || result.PostOrderResponseValue!=1 ||
                result.ObservedEndRound!=null || result.ObservedTargetDeath!=null || result.ObservedTargetImpact!=null ||
                result.ObservedBattleMove!=null || result.ObservedWallBreach!=null ||
                result.ObservedBuyout!=null || result.ObservedAirReport!=null || result.ObservedDisband!=null ||
                result.ObservedLicenseChange!=null || result.ObservedPingAcknowledgement!=null ||
                result.EngagementReceipt!=null)return false;
            var expected=TacticalGuard.Bind(q,TacticalGuard.EndPlacement);
            return p.Count==expected.Count && expected.All(k=>p.TryGetValue(k.Key,out string value) && value==k.Value);
        }

        public static bool Recorded(EmpireCompleteHumanView before,GameActionCommandDto sent,
            GameActionResultDto result,int afterFrame)
        {
            var m=before?.Meta;
            if (m==null || !m.IsAlive || m.WorldSeed.HasValue || before.UnavailableSections?.Count!=0 ||
                afterFrame<=m.SandboxFrame || !Bound(m.EmpireIndex,m.Turn,sent,result))return false;
            var evidence=result.ObservedEndDeployment;
            var q=TacticalGuard.Resolve(before,sent.Parameters);
            if (!TacticalGuard.Same(q,evidence.Selection) || evidence.SelectionFrame<m.SandboxFrame ||
                evidence.ObservedAtFrame>afterFrame)return false;
            var old=TacticalGuard.Find(before,q.BattleGuid);
            return OwnParticipant(old,m.EmpireIndex) && old.ViewerTurn.OwnGroupRole==evidence.OwnGroupRole &&
                old.ViewerTurn.DeploymentReady==false;
        }
    }
}
