using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using HumankindArena.Contracts;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using HarmonyLib;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    // Snapshot only the selected seat's sight in one arena. Do not use an all-player
    // presentation camera, spectator settings or a global visibility override. The
    // discovery and ownership fields in the world map remain entirely unchanged.
    internal sealed class SeatBattleSight
    {
        private static readonly Type Battle=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly FieldInfo Exploration=Battle==null?null:AccessTools.Field(Battle,"ExplorationMap");
        private static readonly FieldInfo Sight=Battle==null?null:AccessTools.Field(Battle,"VisibilityMap");
        private static readonly FieldInfo Detection=Battle==null?null:AccessTools.Field(Battle,"DetectionMap");
        private static readonly Type Vision=Sight?.FieldType;
        private static readonly FieldInfo Count=Vision==null?null:AccessTools.Field(Vision,"Count");
        private static readonly FieldInfo Tiles=Vision==null?null:AccessTools.Field(Vision,"TileIndexes");
        private static readonly FieldInfo Bits=Vision==null?null:AccessTools.Field(Vision,"EmpireBits");

        internal bool VisibilityAvailable { get; private set; }
        internal bool DetectionAvailable { get; private set; }
        internal readonly HashSet<int> Visible=new HashSet<int>();
        private readonly HashSet<int> detected=new HashSet<int>();
        internal bool Sees(BattleReportL1UnitRow row)=>row!=null && row.FillOk &&
            Visible.Contains(row.TileIndex) && (row.IsStealth==false || detected.Contains(row.TileIndex));

        internal static HashSet<int> PublicExploration(object battle,GameSnapshot game,AIEmpire seat)
        {
            if (battle==null || game?.ExplorationMap==null || game.VisibilityMap==null ||
                Count==null || Tiles==null || Bits==null || seat==null)return null;
            var map=Exploration?.GetValue(battle);
            if (map==null || !(Count.GetValue(map) is int count))return null;
            int viewer=seat.EmpireIndex;
            return BattleCellVisibility.ReadPrefix(viewer,seat.EmpireBits,
                System.Math.Min(game.ExplorationMap.Length,game.VisibilityMap.Length),count,
                Tiles.GetValue(map) as int[],Bits.GetValue(map) as int[],
                tile=>game.IsPositionExploredFor(tile,viewer));
        }

        internal static SeatBattleSight Read(BattleReportL1Snapshot live,int viewer)
        {
            var result=new SeatBattleSight();
            var game=AISnapshots.Game;
            var world=AISnapshots.World;
            if (live?.LiveBattle==null || !live.ReportAvailable ||
                !BattleCellVisibility.Matches(live.ViewerTurn,viewer,live.SimulationBattleState,live.CurrentRound) ||
                game?.Empires==null || viewer>=game.Empires.Length ||
                !(game.Empires[viewer] is AIEmpire seat) || seat.EmpireIndex!=viewer ||
                game.ExplorationMap==null || world?.Tiles==null || game.VisibilityMap==null ||
                Count==null || Tiles==null || Bits==null)return result;

            int limit=System.Math.Min(world.Tiles.Length,System.Math.Min(game.ExplorationMap.Length,game.VisibilityMap.Length));
            HashSet<int> Copy(FieldInfo field,Func<int,bool> alreadyExplored=null)
            {
                try
                {
                    object map=field?.GetValue(live.LiveBattle);
                    if (map==null || !(Count.GetValue(map) is int count))return null;
                    return BattleCellVisibility.ReadPrefix(viewer,seat.EmpireBits,limit,count,
                        Tiles.GetValue(map) as int[],Bits.GetValue(map) as int[],alreadyExplored);
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }
            // UpdateVisionBattleReport emits only ExplorationMap entries. In
            // RefreshVisibility, prior exploration can satisfy the exploration
            // gate, but never supplies the tactical visibility/detection bit.
            var explored=Copy(Exploration,tile=>game.IsPositionExploredFor(tile,viewer));
            var visible=Copy(Sight);
            if (explored==null || visible==null)return result;
            visible.IntersectWith(explored);
            result.Visible.UnionWith(visible);
            result.VisibilityAvailable=true;
            var detection=Copy(Detection);
            if (detection!=null)
            {
                detection.IntersectWith(visible);
                result.detected.UnionWith(detection);
                result.DetectionAvailable=true;
            }
            return result;
        }
    }

    internal static partial class BattleReportL1Reader
    {
        // BattleReport.Load writes the two group origins. PresentationBattle uses
        // the same fields for the pin. Do not scan the unit roster for a fallback.
        internal static BattleCompleteState ReadPublicPin(EmpireCompleteHumanView view,GameSnapshot game,AIEmpire seat,
            int nativeSlot,ulong id,string phase,string type)
        {
            try
            {
                if (id==0 || view?.Map?.HexTilesIncluded!=true || seat==null || view.Meta.EmpireIndex!=seat.EmpireIndex ||
                    !PublicBattleMarker.ActivePhase(phase) || !EnsureInit() ||
                    !BattleRoundReader.TryRead(id,seat.EmpireIndex,out var facts) || facts.IsFinished!=false ||
                    facts.BattleState!=phase || facts.LiveBattle==null || ReadUlong(facts.LiveBattle,_fiBattleGuid)!=id)
                    return null;
                var report=ReadRaw(facts.LiveBattle,_fiBattleReport);
                if (report==null || ReadUlong(report,R("BattleGuid"))!=id ||
                    ReadEnumName(report,R("SimulationBattleState"))!=phase ||
                    !(ReadInteger(report,R("AttackerTileIndex")) is int a) ||
                    !(ReadInteger(report,R("DefenderTileIndex")) is int b))return null;
                int me=seat.EmpireIndex;
                var explored=SeatBattleSight.PublicExploration(facts.LiveBattle,game,seat);
                return PublicBattleMarker.Create(view,nativeSlot,phase,type,a,b,explored,
                    tile=>game.IsPositionExploredFor(tile,me) && game.IsPositionVisibleFor(tile,me));
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
