#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // During a sortie the defending formation may be on a different hex from
    // the settlement named in the outcome banner. Remember only siege cells
    // previously shown to this participant, never a world settlement lookup.
    public sealed class ParticipantSites
    {
        private readonly object gate=new object();
        private string current;
        private readonly Dictionary<(int,ulong), (int Attacker,int Defender,int Tile,int Width,int Prior)> seen =
            new Dictionary<(int,ulong),(int,int,int,int,int)>();

        public void Observe(string load,EmpireCompleteHumanView v)
        {
            if (string.IsNullOrEmpty(load) || v?.Meta==null || v.Meta.EmpireIndex<0 || v.Military==null ||
                v.Military.ActiveSieges.Count==0 || v.EventsAndNotifications?.RecentNotifications==null ||
                v.UnavailableSections.Count!=0) return;
            int me=v.Meta.EmpireIndex, width=v.Meta.WorldWidth;
            if (width<=0 || v.Meta.WorldHeight<=0) return;
            lock(gate)
            {
                if (current!=load)
                {
                    seen.Clear();
                    current=load;
                }
                foreach (var s in v.Military.ActiveSieges)
                {
                    if (s.SiegeGuid==0 || s.BattleGuid==0 || s.TileIndex<0 || s.TileIndex>=(long)width*v.Meta.WorldHeight ||
                        s.BesiegerEmpireIndex==s.DefenderEmpireIndex ||
                        me!=s.BesiegerEmpireIndex && me!=s.DefenderEmpireIndex ||
                        s.Column!=s.TileIndex%width || s.Row!=s.TileIndex/width ||
                        v.Military.ActiveBattles.Count(b=>b.BattleGuid==s.BattleGuid && b.ViewerTurn?.EmpireIndex==me)!=1)
                        continue;
                    var key=(me,s.BattleGuid);
                    if (!seen.TryGetValue(key,out var old))
                    {
                        int prior=v.EventsAndNotifications.RecentNotifications.Select(n=>n.NotificationId).DefaultIfEmpty(-1).Max();
                        seen[key]=(s.BesiegerEmpireIndex,s.DefenderEmpireIndex,s.TileIndex,width,prior);
                    }
                    else if (old.Attacker!=s.BesiegerEmpireIndex || old.Defender!=s.DefenderEmpireIndex ||
                             old.Tile!=s.TileIndex || old.Width!=width)
                        seen[key]=(-1,-1,-1,0,-1);
                }
            }
        }

        public (string Position,int Prior) Siege(string load,int me,ulong battle,int attacker,int defender)
        {
            lock(gate)
            {
                if (current!=load || !seen.TryGetValue((me,battle),out var s) || s.Tile<0 ||
                    s.Attacker!=attacker || s.Defender!=defender) return default;
                return ($"({s.Tile%s.Width},{s.Tile/s.Width}#{s.Tile})",s.Prior);
            }
        }
    }
}
