#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The plugin gives each MatchSnapshotLifetime its own instance. The final notification
    // for one seat may be removed between two snapshots. Keep the seat's own copy for one
    // turn transition only. No mutable engine data or other seats' unit references survive.
    public sealed class BattleResultHistory
    {
        private readonly Dictionary<int,(int Turn,List<RetainedBattleResult> Rows)> seats =
            new Dictionary<int,(int,List<RetainedBattleResult>)>();

        private static bool Valid(RetainedBattleResult r,string game,string load,int viewer,int turn,int frame)
        {
            if (r==null || viewer<0 || turn<0 || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
                r.GameId!=game || r.LoadId!=load || r.ViewerEmpireIndex!=viewer || r.NotificationId is not >=0 ||
                r.BattleGuid==0 || r.ObservedAtTurn!=turn || r.ObservedAtFrame is not >=0 || r.ObservedAtFrame>frame ||
                r.OwnGroupRole is not ("Attacker" or "Defender") || r.WasSiege==null || r.WasAmbush==null ||
                r.NumberOfRounds is not >=0 || r.NumberOfOwnUnits is not >=0 || !Name(r.GroupResult) ||
                !Name(r.VictoryType))return false;
            var units=r.OwnUnits;
            return units==null || units.Count==r.NumberOfOwnUnits && units.All(u=>u!=null && u.EmpireIndex==viewer &&
                u.UnitGuid!=0 && u.IsDead.HasValue && u.HealthRatioAfter.HasValue && u.IsDead==(u.HealthRatioAfter<=0)) &&
                units.Select(u=>u.UnitGuid).Distinct().Count()==units.Count;
        }

        private static bool Name(string name)=>!string.IsNullOrEmpty(name) && char.IsLetter(name[0]) &&
            name.All(c=>char.IsLetterOrDigit(c) || c=='_');

        private static RetainedBattleResult Copy(RetainedBattleResult r) => new RetainedBattleResult {
            GameId=r.GameId,LoadId=r.LoadId,ViewerEmpireIndex=r.ViewerEmpireIndex,NotificationId=r.NotificationId,
            ObservedAtTurn=r.ObservedAtTurn,ObservedAtFrame=r.ObservedAtFrame,BattleGuid=r.BattleGuid,
            OwnGroupRole=r.OwnGroupRole,GroupResult=r.GroupResult,VictoryType=r.VictoryType,
            WasSiege=r.WasSiege,WasAmbush=r.WasAmbush,NumberOfRounds=r.NumberOfRounds,NumberOfOwnUnits=r.NumberOfOwnUnits,
            OwnUnits=r.OwnUnits?.Select(u=>new OwnBattleUnitResult {EmpireIndex=u.EmpireIndex,UnitGuid=u.UnitGuid,
                HealthRatioBefore=u.HealthRatioBefore,HealthRatioAfter=u.HealthRatioAfter,IsDead=u.IsDead}).ToList()
        };

        public void Observe(string game,string load,int seat,int turn,int frame,List<RetainedBattleResult> rows)
        {
            if (rows==null || seat<0 || turn<0 || frame<0 || string.IsNullOrEmpty(game) || string.IsNullOrEmpty(load))return;
            var safe=rows.Where(r=>Valid(r,game,load,seat,turn,frame) && r.ObservedAtFrame==frame &&
                rows.Count(x=>x?.NotificationId==r.NotificationId)==1 && rows.Count(x=>x?.BattleGuid==r.BattleGuid)==1)
                .Select(Copy).ToList();
            lock (seats)
            {
                if (seats.TryGetValue(seat,out var prior) && prior.Turn>=turn)return;
                seats[seat]=(turn,safe);
            }
        }

        public List<RetainedBattleResult> Read(TurnMetaAndVictoryState m,string load)
        {
            lock (seats)
            {
                if (m==null || m.Turn<=0 || !seats.TryGetValue(m.EmpireIndex,out var saved) || saved.Turn!=m.Turn-1 ||
                    !string.IsNullOrEmpty(m.LoadId) && m.LoadId!=load)return new List<RetainedBattleResult>();
                return saved.Rows.Where(r=>Valid(r,m.GameId,load,m.EmpireIndex,saved.Turn,m.SandboxFrame))
                    .Select(Copy).ToList();
            }
        }

        public static bool Safe(EmpireCompleteHumanView view)
        {
            var m=view?.Meta;
            var rows=view?.Military?.RetainedBattleResults;
            return m!=null && rows!=null && rows.All(r=>m.Turn>0 && Valid(r,m.GameId,m.LoadId,m.EmpireIndex,m.Turn-1,m.SandboxFrame) &&
                view.Military.ActiveBattles?.Any(b=>b?.BattleGuid==r.BattleGuid)==false) &&
                rows.Select(r=>r.BattleGuid).Distinct().Count()==rows.Count &&
                rows.Select(r=>r.NotificationId).Distinct().Count()==rows.Count;
        }
    }
}
