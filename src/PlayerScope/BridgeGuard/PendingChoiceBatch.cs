#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The entire batch must select each event only once. Two alternative
    // answers cannot be disambiguated by whichever happens to execute first.
    public static class PendingChoiceBatch
    {
        public static bool Add(HashSet<string> seen,string raw)
        {
            string id=raw?.Trim();
            if (seen==null || string.IsNullOrEmpty(id))return false;
            if (ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out ulong value) && value>0)
                return seen.Add(value.ToString(CultureInfo.InvariantCulture));
            return PlayerEventIdentity.Opaque(id) && seen.Add(id);
        }

        public static bool Distinct(IList<GameActionCommandDto> commands)
        {
            if (commands==null)return false;
            HashSet<string> seen=null;
            foreach (var cmd in commands)
            {
                string op=cmd?.ActionType?.Trim();
                bool story=string.Equals(op,"choose_narrative_event",StringComparison.OrdinalIgnoreCase);
                if (!story && !string.Equals(op,"resolve_osmosis_event",StringComparison.OrdinalIgnoreCase))continue;
                if (cmd.Parameters==null)return false;
                string key=story?"eventGuid":"playerEventId";
                string id=null;
                foreach (var item in cmd.Parameters)
                {
                    if (!string.Equals(item.Key,key,StringComparison.OrdinalIgnoreCase))continue;
                    if (id!=null || item.Value==null)return false;
                    id=item.Value.Trim();
                }
                if (id==null || PlayerEventIdentity.Opaque(id)==story || !Add(seen??=new HashSet<string>(StringComparer.Ordinal),id))
                    return false;
            }
            return true;
        }
    }
}
