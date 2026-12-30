#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>First observation of one continuous reservation, never the inferred engine order turn.</summary>
    public sealed class ViewerCultureChoiceTimeline
    {
        private sealed class Observation
        {
            internal string GameId;
            internal string Faction;
            internal int Era, First, Last;
        }

        private readonly Dictionary<int, Observation> _byEmpire = new Dictionary<int, Observation>();

        // CopyMajorEmpire uses department.NextFactionName != StaticString.Empty.
        // An unobserved name (null) and a positively empty reservation are different.
        public static bool Matches(bool chosen,string name,bool? confirmed) =>
            name!=null && confirmed.HasValue && (chosen
                ? !string.IsNullOrWhiteSpace(name)
                : name.Length==0 && !confirmed.Value);

        /// <summary>@native-sentinel Returns -1 when no pending culture reservation is active (verified by SocietyLiveStateTests).</summary>
        [NativeSentinel("Returns -1 when no pending culture reservation is active; contract verified by SocietyLiveStateTests.")]
        public int Observe(string gameId, int empire, int era, string pendingFaction, int turn)
        {
            lock (_byEmpire)
            {
                if (string.IsNullOrEmpty(gameId) || empire < 0 || era < 0 || era == int.MaxValue || turn < 0 || turn == int.MaxValue || string.IsNullOrWhiteSpace(pendingFaction))
                {
                    _byEmpire.Remove(empire);
                    return -1;
                }
                if (!_byEmpire.TryGetValue(empire, out var entry) || entry.GameId != gameId ||
                    entry.Era != era || entry.Faction != pendingFaction || turn < entry.Last)
                {
                    entry = new Observation { GameId = gameId, Era = era, Faction = pendingFaction, First = turn };
                    _byEmpire[empire] = entry;
                }
                entry.Last = turn;
                return entry.First;
            }
        }
    }
}
