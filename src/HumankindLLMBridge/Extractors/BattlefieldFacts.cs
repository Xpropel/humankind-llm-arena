using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static readonly FieldInfo CapturePointList = HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle")
            ?.GetField("CapturePoints", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static void ReadVisibleBattlefield(EmpireCompleteHumanView view, BattleCompleteState battle,
            BattleReportL1Snapshot live,GameSnapshot game,SeatBattleSight sight)
        {
            object simulationBattle=live.LiveBattle;
            var turn = battle.ViewerTurn;
            int viewer = view.Meta.EmpireIndex;
            var world = AISnapshots.World;
            if (turn == null || turn.EmpireIndex != viewer || turn.BattleState != battle.BattleState ||
                world?.Tiles == null || game?.ExplorationMap == null || game.VisibilityMap == null ||
                !BattleRoundReader.TryRead(battle.BattleGuid, viewer, out var facts) ||
                !object.ReferenceEquals(facts.LiveBattle,simulationBattle) ||
                !BattlePhase.MatchesRound(battle.BattleState, live.CurrentRound, battle.CurrentRound) ||
                battle.IsFinished || facts.IsFinished==true ||
                facts.BattleState != battle.BattleState || facts.CurrentRound != battle.CurrentRound || facts.ArenaTileIndices == null) return;

            bool Visible(int tile) => tile >= 0 && tile < game.ExplorationMap.Length && tile < game.VisibilityMap.Length &&
                game.IsPositionExploredFor(tile, viewer) && game.IsPositionVisibleFor(tile, viewer);
            turn.VisibleArenaTiles = BattleViewerProjection.VisibleDeploymentArea(facts.ArenaTileIndices,
                facts.ArenaTileIndices.Length, world.Tiles.Length, Visible);
            if (turn.VisibleArenaTiles == null) return;
            ParticipantWalls.FillVisible(simulationBattle,view,battle,sight);
            bool overlay=sight.VisibilityAvailable && battle.ArenaSize>0 &&
                BattleCellVisibility.Matches(turn,viewer,battle.BattleState,battle.CurrentRound);
            if (overlay)
            {
                var added=new HashSet<int>();
                foreach(int tile in facts.ArenaTileIndices)
                    if (tile>=0 && tile<world.Tiles.Length && sight.Visible.Contains(tile) &&
                        !turn.VisibleArenaTiles.Contains(tile) && added.Add(tile)) turn.BattleSightOnly.Add(tile);
            }
            if (turn.BattleState==BattlePhase.StateDeployment)
                turn.ViewerDeploymentTiles=BattleReportL1Reader.ReadVisibleDeploymentTiles(simulationBattle,turn,world.Tiles.Length);
            try
            {
                if (!(CapturePointList?.GetValue(simulationBattle) is ListOfStruct<BattleCapturePoint> points) ||
                    points.Length<0 || points.Length>0 && (points.Data==null || points.Length>points.Data.Length)) return;
                var extra=overlay ? new List<BattleCapturePointDto>() : null;
                var seen=new HashSet<int>();
                for (int i=0;i<points.Length;i++)
                {
                    var cp=points.Data[i];
                    if (!cp.Position.IsWorldPositionValid())continue;
                    int tile=cp.Position.ToTileIndex();
                    bool onMap=turn.VisibleArenaTiles.Contains(tile);
                    if (!onMap && (extra==null || !turn.BattleSightOnly.Contains(tile)))continue;
                    if (view.Meta.WorldWidth<=0 || tile<0 || tile>=(long)view.Meta.WorldWidth*view.Meta.WorldHeight ||
                        tile%view.Meta.WorldWidth!=cp.Position.Column || tile/view.Meta.WorldWidth!=cp.Position.Row)continue;
                    var target=onMap ? turn.VisibleCapturePoints : extra;
                    if (!seen.Add(tile))
                    {
                        target.RemoveAll(p=>p.TileIndex==tile);
                        continue;
                    }
                    int owner=cp.OwnerEmpireIndex;
                    bool known=owner>=0 && (owner==viewer || owner<view.Meta.NumberOfMajorEmpires &&
                        DiplomaticViewerRules.KnowsMajor(view.Meta,owner) ||
                        owner>=view.Meta.NumberOfMajorEmpires && game.MinorEmpires!=null && viewer>=0 && viewer<sizeof(int)*8 &&
                        Array.Exists(game.MinorEmpires,m=>m!=null && m.EmpireIndex==owner &&
                            (unchecked((uint)m.MajorEmpireMet)&(1u<<viewer))!=0));
                    // The capture pin displays the native owner group and empire.
                    // No originator, district, world terrain or additional unit data.
                    target.Add(new BattleCapturePointDto
                    {
                        TileIndex=tile,Column=cp.Position.Column,Row=cp.Position.Row,
                        OwnerEmpireIndex=known ? owner : -1,
                        OwnerGroup=known || owner<0 ? cp.OwnerGroup.ToString() : null,
                        IsVisibleToViewer=true
                    });
                }
                turn.BattleSightCapturePoints=extra;
            }
            catch
            {
                turn.VisibleCapturePoints.Clear();
                turn.BattleSightCapturePoints=null;
            }
        }
    }
}
