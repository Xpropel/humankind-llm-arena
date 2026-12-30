#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A viewing seat has a pin, never a command handle. The world-space HUD pin
    // is a two-endpoint projection and has no unique hex. Only a currently seen
    // origin may anchor it. Sorting the visible pair avoids labelling either side.
    public static class PublicBattleMarker
    {
        public static bool ActivePhase(string phase) =>
            phase==BattlePhase.StateSiege || phase==BattlePhase.StateConfirmation ||
            phase==BattlePhase.StateUnstack || phase==BattlePhase.StateUnstackAcknowledge ||
            phase==BattlePhase.StateDeployment || phase==BattlePhase.StateDeploymentAcknowledge ||
            BattlePhase.IsRoundObservation(phase) || phase==BattlePhase.StateWaitingSandboxTurnBegin ||
            phase==BattlePhase.StateWaitingStrike;

        public static BattleCompleteState Create(EmpireCompleteHumanView view,int nativeSlot,string phase,
            string type,int originA,int originB,HashSet<int> explored,Func<int,bool> visible)
        {
            if (nativeSlot<0 || !ActivePhase(phase) || view?.Map?.HexTilesIncluded!=true ||
                explored==null || visible==null || view.Meta.EmpireIndex<0 || view.Meta.WorldWidth<=0)return null;
            long limit=(long)view.Meta.WorldWidth*view.Meta.WorldHeight;
            if (originA<0 || originB<0 || originA>=limit || originB>=limit)return null;
            bool Public(int i)=>explored.Contains(i) && visible(i) && FieldIdentity.Visible(view,i)!=null;
            int first=Math.Min(originA,originB), second=Math.Max(originA,originB);
            int tile=Public(first)?first:Public(second)?second:-1;
            if (tile<0)return null;
            return new BattleCompleteState {
                NativeBattleIndex=nativeSlot, BattleState=phase, BattleType=type=="Siege"?type:null,
                BattleTileIndex=tile, BattleColumn=tile%view.Meta.WorldWidth, BattleRow=tile/view.Meta.WorldWidth,
                ArenaSize=-1
            };
        }

        private static bool OnlyPin(BattleCompleteState b) =>
            b!=null && b.BattleGuid==0 && !b.IsFinished && ActivePhase(b.BattleState) &&
            (b.BattleType==null || b.BattleType=="Siege") && b.ArenaSize==-1 &&
            b.AttackerEmpireIndex==-1 && b.DefenderEmpireIndex==-1 && b.EmpirePlayingIndex==-1 &&
            !b.AttackerIsWildlife.HasValue && !b.DefenderIsWildlife.HasValue &&
            b.AttackerMainArmyGuid==0 && b.DefenderMainArmyGuid==0 && b.OwnEngagementReceipt==null &&
            !b.CurrentRound.HasValue && !b.MaximumRoundCount.HasValue && !b.IsAmbush.HasValue &&
            !b.IsNavalBattle.HasValue &&
            !b.CanHumanInstantResolve.HasValue && !b.AttackerConfirmationReady.HasValue &&
            !b.DefenderConfirmationReady.HasValue && string.IsNullOrEmpty(b.AttackerRetreatFailures) &&
            string.IsNullOrEmpty(b.DefenderRetreatFailures) && b.ViewerTurn==null && b.Report==null &&
            b.BombardPreview==null && b.BattleUnits?.Count==0 && b.Reinforcements?.Count==0;

        internal static bool Visible(EmpireCompleteHumanView v,BattleCompleteState b) =>
            OnlyPin(b) && FieldIdentity.Visible(v,b.BattleTileIndex) is HexTileCompleteState h &&
            h.Column==b.BattleColumn && h.Row==b.BattleRow;

        public static bool IsCurrent(EmpireCompleteHumanView v,BattleCompleteState b)
        {
            if (v?.Meta==null || v.Meta.EmpireIndex<0 || b==null || b.NativeBattleIndex.HasValue ||
                !(b.ViewerBattleSlot is int slot) || slot<0 || v.Military?.ActiveBattles==null ||
                slot>=v.Military.ActiveBattles.Count || v.Military.ActiveBattles[slot]!=b ||
                v.Military.ActiveBattles.Count(x=>x?.ViewerBattleSlot==slot)!=1)return false;
            return Visible(v,b);
        }

        public static bool CompactSafe(EmpireCompleteHumanView v)
        {
            if (v?.Map?.HexTilesIncluded!=false || v.Military?.ActiveBattles==null)return false;
            int me=v.Meta.EmpireIndex;
            for(int i=0;i<v.Military.ActiveBattles.Count;i++)
            {
                var b=v.Military.ActiveBattles[i];
                if (b==null || b.NativeBattleIndex.HasValue || b.ViewerBattleSlot!=i)return false;
                if (b.BattleGuid==0)
                {
                    if (!OnlyPin(b) || b.BattleTileIndex!=-1 || b.BattleColumn!=-1 || b.BattleRow!=-1)return false;
                }
                else if (b.AttackerEmpireIndex!=me && b.DefenderEmpireIndex!=me &&
                    !TacticalGuard.AllyReinforcementCandidate(b,me) &&
                    !(b.ViewerTurn?.EmpireIndex==me && b.ViewerTurn.ViewerRole=="Reinforcement" &&
                    b.ViewerTurn.BattleState==b.BattleState && (b.ViewerTurn.OwnContenderVerified==true ||
                    b.Report?.Units?.Exists(u=>u.EmpireIndex==me && u.IsVisibleToViewer)==true)))return false;
            }
            return true;
        }

        // Clone only the changed branches. The host-only probe must not mutate a
        // cached full observation or shift participants' viewer-local indices.
        public static MilitaryCompleteState WithoutPinLocations(MilitaryCompleteState src)
        {
            if (src?.ActiveBattles==null || !src.ActiveBattles.Exists(b=>b.BattleGuid==0))return src;
            return new MilitaryCompleteState {
                TotalCombatStrength=src.TotalCombatStrength,
                GroundCombatStrength=src.GroundCombatStrength,
                NavalCombatStrength=src.NavalCombatStrength,
                AerialCombatStrength=src.AerialCombatStrength,
                ArmyMaximumSize=src.ArmyMaximumSize,
                ArmyReinforcementCap=src.ArmyReinforcementCap,
                OwnArmyCount=src.OwnArmyCount,
                VisibleForeignArmyCount=src.VisibleForeignArmyCount,
                OwnArmiesTotalCount=src.OwnArmiesTotalCount,
                VisibleForeignArmiesTotalCount=src.VisibleForeignArmiesTotalCount,
                ForeignArmyUnitsTotalCount=src.ForeignArmyUnitsTotalCount,
                OwnArmies=src.OwnArmies,
                VisibleForeignArmies=src.VisibleForeignArmies,
                ActiveSieges=src.ActiveSieges,
                OwnSquadrons=src.OwnSquadrons,
                VisibleForeignSquadrons=src.VisibleForeignSquadrons,
                AirportTileIndices=src.AirportTileIndices,
                MissileSiloTileIndices=src.MissileSiloTileIndices,
                TrainStationTileIndices=src.TrainStationTileIndices,
                AirportUseOilPrerequisite=src.AirportUseOilPrerequisite,
                VisibleStrikeSites=src.VisibleStrikeSites,
                ReportAcknowledgements=src.ReportAcknowledgements,
                OwnStrikeReports=src.OwnStrikeReports,
                ActiveNuclearStrikes=src.ActiveNuclearStrikes,
                ActiveRansacks=src.ActiveRansacks,
                ActiveInfiltrations=src.ActiveInfiltrations,
                ActiveTradeThefts=src.ActiveTradeThefts,
                ActiveBattles=src.ActiveBattles.Select(b=>b.BattleGuid!=0?b:new BattleCompleteState {
                    ViewerBattleSlot=b.ViewerBattleSlot,BattleState=b.BattleState,BattleType=b.BattleType,ArenaSize=-1
                }).ToList()
            };
        }
    }
}
