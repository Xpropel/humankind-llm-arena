using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HumankindArena.Contracts;
using Amplitude.Mercury.Data.Simulation;
using UnitState=Amplitude.Mercury.Simulation.BattleUnitState;

namespace HumankindLLMBridge
{
    internal static partial class BattleReportL1Reader
    {
        // Read the real participant order, never sort by GUID or by the report's
        // iteration order. Only the leading undeployed segment is reorderable.
        internal static void ReadReserveQueues(BattleReportL1Snapshot snapshot,int me)
        {
            var turn=snapshot.ViewerTurn;
            if (turn?.EmpireIndex!=me || me<0 || !snapshot.ReportAvailable || !snapshot.UnitRowsRead ||
                !snapshot.FillReportInfoAvailable || turn.OwnContenderVerified!=true)
                return;
            try
            {
                var candidates=snapshot.Units.Where(u=>u!=null && u.EmpireIndex==me && !u.IsDead &&
                    (u.UnitState=="Reserve" || u.UnitState=="Deploying")).ToArray();
                var roster=candidates.Where(u=>u.BattleUnitGuid!=0 && u.FillOk).GroupBy(u=>u.BattleUnitGuid)
                    .Where(rows=>rows.Count()==1).ToDictionary(rows=>rows.Key,rows=>rows.First());
                bool complete=!snapshot.OwnRowMissing && roster.Count==candidates.Length;
                if (roster.Count==0)
                {
                    turn.OwnReserveQueuesComplete=complete;
                    return;
                }
                turn.OwnReserveQueuesComplete=false;
                var battle=snapshot.LiveBattle;
                var tryOwner=FindMethod(_battleType,"TryGetParticipantFromBattleUnit",2);
                var mayEnter=FindMethod(_battleType,"CanParticipantDeployUnits",2);
                var flags=FindField(_battleUnitType,"ActionDoneInRoundFlags");
                if (tryOwner==null || !(_fiAllUnits.GetValue(battle) is IList units))return;
                var seen=new HashSet<ulong>();
                for (int index=0;index<units.Count;index++)
                {
                    // A failed read must not mark a partial queue as seen or
                    // remove the independently verified queues of other parties.
                    try
                    {
                        var unit=units[index];
                        if (unit==null)continue;
                        ulong id=ReadUlong(unit,BF("GUID"));
                        if (!roster.ContainsKey(id) || seen.Contains(id))continue;
                        object[] args={unit,null};
                        if (!(tryOwner.Invoke(battle,args) is true) || args[1]==null)continue;
                        object party=args[1];Type type=party.GetType();
                        if (!(FindProperty(type,"EmpireIndex")?.GetValue(party,null) is int owner) || owner!=me)continue;
                        int total=ReadInt(party,FindField(type,"UnitsCount"),-1);
                        int active=ReadInt(party,FindField(type,"DeployedUnitCount"),-1);
                        if (active<0 || total<=active || !(ReadRaw(party,FindField(type,"BattleUnits")) is Array group) ||
                            group.Length<total || total-active>roster.Count)continue;
                        var queue=new ReserveQueue();
                        for (int i=0;i<total-active;i++)
                        {
                            object next=group.GetValue(i);
                            ulong actor=next==null ? 0:ReadUlong(next,BF("GUID"));
                            if (!roster.ContainsKey(actor) || seen.Contains(actor) || queue.Units.Contains(actor))break;
                            queue.Units.Add(actor);
                            if (flags?.GetValue(next) is BattleUnitAction[] action && action.Length>0 &&
                                (action[0]&BattleUnitAction.HasEndedRound)==0)queue.Reorderable.Add(actor);
                        }
                        if (queue.Units.Count!=total-active || !queue.Units.Contains(id))continue;
                        if (turn.BattleState=="ContenderRound" && mayEnter!=null)
                        {
                            try { queue.EntryAvailable=mayEnter.Invoke(battle,new object[]{party,UnitState.Deploying}) as bool?; }
                            catch (Exception e) { NoteReportReadFailure("Reserve entry",e); }
                        }
                        turn.OwnReserves.Add(queue);
                        seen.UnionWith(queue.Units);
                    }
                    catch (Exception e) { NoteReportReadFailure("Reserve participant",e); }
                }
                turn.OwnReserveQueuesComplete=complete && seen.Count==roster.Count;
            }
            catch (Exception e)
            {
                turn.OwnReserveQueuesComplete=false;
                NoteReportReadFailure("Reserve queues",e);
            }
        }
    }
}
