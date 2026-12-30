#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // BattleReportVision is indexed by the active prefix of the exploration map.
    // These methods never authorize a strategic lookup, even for an explored cell.
    public static class BattleCellVisibility
    {
        public static bool Matches(BattleViewerTurnDto t, int viewer, string phase, int? round) =>
            viewer>=0 && viewer<sizeof(int)*8 && t!=null && t.EmpireIndex==viewer && t.CurrentTurn>=0 &&
            t.OwnContenderVerified==true && (t.OwnGroupRole=="Attacker" || t.OwnGroupRole=="Defender") &&
            t.BattleState==phase && (phase==BattlePhase.StateDeployment ? round>=-1 :
                BattlePhase.IsRoundObservation(phase) && round>=0);

        public static bool Current(BattleCompleteState b,int viewer) =>
            b?.Report?.Available==true && b.BattleGuid!=0 && !b.IsFinished && b.ArenaSize>0 &&
            TacticalGuard.Participant(b,viewer) && b.BattleState==b.Report.SimulationBattleState &&
            b.CurrentRound==b.Report.RoundCount && Matches(b.ViewerTurn,viewer,b.BattleState,b.CurrentRound) &&
            b.ViewerTurn.ViewerRole==(viewer==b.AttackerEmpireIndex ? "Attacker" :
                viewer==b.DefenderEmpireIndex ? "Defender" : "Reinforcement");

        // The tactical map has already distributed sight. Only accept a validated
        // single seat bit. A sharing mask or a spectator mask is not that identity.
        public static HashSet<int> ReadPrefix(int viewer,int seatBit,int worldSize,int count,
            int[] tiles,int[] bits,Func<int,bool> alreadyExplored=null)
        {
            if (viewer<0 || viewer>=sizeof(int)*8 || unchecked((uint)seatBit)!=(1u<<viewer) ||
                worldSize<=0 || count<0 || count>0 && (tiles==null || bits==null ||
                count>tiles.Length || count>bits.Length))return null;
            var result=new HashSet<int>();
            var seen=new HashSet<int>();
            for (int i=0;i<count;i++)
            {
                int tile=tiles[i];
                if (tile<0 || tile>=worldSize)continue;
                // Visibility and detection use GetEmpireBitsAt (the first match).
                // The report iterates exploration entries directly. Withhold any
                // ambiguous duplicate exploration record, even if one bit is set.
                if (!seen.Add(tile))
                {
                    if (alreadyExplored!=null)result.Remove(tile);
                    continue;
                }
                if ((bits[i]&seatBit)!=0 || alreadyExplored?.Invoke(tile)==true)result.Add(tile);
            }
            return result;
        }

        public static bool SafePoint(EmpireCompleteHumanView view,BattleCapturePointDto p)
        {
            var m=view?.Meta;
            return m!=null && p!=null && p.IsVisibleToViewer && !p.OriginatorGuid.HasValue &&
                !p.OriginatorEmpireIndex.HasValue && m.WorldWidth>0 && p.TileIndex>=0 &&
                p.TileIndex<(long)m.WorldWidth*m.WorldHeight && p.Column==p.TileIndex%m.WorldWidth &&
                p.Row==p.TileIndex/m.WorldWidth && (p.OwnerEmpireIndex==-1 ||
                PreviewVisibility.KnownCaptureOwner(view,p.OwnerEmpireIndex));
        }

        public static bool BattlePoint(EmpireCompleteHumanView view,BattleCompleteState b,BattleCapturePointDto p)
        {
            if (!SafePoint(view,p) || !Current(b,view.Meta.EmpireIndex) ||
                view.Map?.ExploredHexTiles==null || b.ViewerTurn.VisibleArenaTiles==null ||
                b.ViewerTurn.VisibleArenaTiles.Contains(p.TileIndex) ||
                b.ViewerTurn.BattleSightOnly?.Contains(p.TileIndex)!=true)return false;
            return !view.Map.ExploredHexTiles.Exists(h=>h!=null && h.TileIndex==p.TileIndex &&
                h.VisibilityState=="LiveVisible");
        }
    }
}
