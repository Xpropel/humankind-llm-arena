#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace HumankindArena.PlayerScope
{
    // Validates wire types only. No value, entity or game option is chosen here.
    internal sealed class PlayerInputError : Exception
    {
        internal PlayerInputError(string message) : base(message) { }
    }

    internal static class StrictInput
    {
        internal static Dictionary<string,string> Parameters(IDictionary<string,string> source)
        {
            var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if (source == null) return result;
            foreach (var pair in source)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key != pair.Key.Trim() || pair.Value == null ||
                    result.ContainsKey(pair.Key))
                    throw new PlayerInputError("Empty, duplicate or null order parameter.");
                result.Add(pair.Key, pair.Value);
            }
            return result;
        }

        internal static string Text(IDictionary<string,string> p,string key)
        {
            if (!p.TryGetValue(key,out var s) || string.IsNullOrWhiteSpace(s))
                throw new PlayerInputError($"Missing '{key}'.");
            return s.Trim();
        }

        internal static bool Flag(IDictionary<string,string> p,string key)
        {
            var raw=Text(p,key);
            if (string.Equals(raw,"true",StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(raw,"false",StringComparison.OrdinalIgnoreCase)) return false;
            throw new PlayerInputError($"Use true or false for '{key}'.");
        }

        internal static int Integer(IDictionary<string,string> p,string key)
        {
            if (int.TryParse(Text(p,key),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var value))return value;
            throw new PlayerInputError($"Use an in-range integer for '{key}'.");
        }

        internal static int NonNegative(IDictionary<string,string> p,string key)
        {
            int n=Integer(p,key);
            if (n<0) throw new PlayerInputError($"'{key}' cannot be negative.");
            return n;
        }

        internal static int Positive(IDictionary<string,string> p,string key)
        {
            int n=Integer(p,key);
            if (n<=0) throw new PlayerInputError($"'{key}' must be positive.");
            return n;
        }

        internal static ulong Guid(string raw,string key)
        {
            if (ulong.TryParse(raw?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out var n) && n!=0) return n;
            throw new PlayerInputError($"Use a positive decimal GUID for '{key}'.");
        }

        internal static ulong[] Identifiers(string csv,string key)
        {
            if (string.IsNullOrWhiteSpace(csv)) throw new PlayerInputError($"Missing '{key}'.");
            var parts=csv.Split(',');
            var ids=new ulong[parts.Length];
            var seen=new HashSet<ulong>();
            for (int i=0;i<parts.Length;i++)
            {
                ids[i]=Guid(parts[i],key);
                if (!seen.Add(ids[i])) throw new PlayerInputError($"Duplicate GUID in '{key}'.");
            }
            return ids;
        }

        internal static T Named<T>(string raw) where T:struct,Enum
        {
            var trimmed=raw?.Trim();
            foreach (string name in Enum.GetNames(typeof(T)))
                if (string.Equals(name,trimmed,StringComparison.OrdinalIgnoreCase))
                    return (T)Enum.Parse(typeof(T),name,false);
            throw new PlayerInputError($"Use one declared {typeof(T).Name} name.");
        }

        internal static void Only(IDictionary<string,string> p,params string[] keys)
        {
            var allowed=new HashSet<string>(keys,StringComparer.OrdinalIgnoreCase);
            foreach (var key in p.Keys) if (!allowed.Contains(key))
                throw new PlayerInputError("Unexpected order parameter. Check the selected operation.");
        }

        internal static void Forbid(IDictionary<string,string> p,params string[] keys)
        {
            foreach (var key in keys) if (p.ContainsKey(key))
                throw new PlayerInputError($"'{key}' does not apply to the selected order.");
        }

        // The caller has already required targetGuid. Older selections can also
        // name that defender or pin its tile. Neither field can redirect an attack.
        internal static int? AttackTile(IDictionary<string,string> p,ulong targetGuid,int? selected)
        {
            if (p.TryGetValue("targetArmyGuid",out var other) && Guid(other,"targetArmyGuid")!=targetGuid)
                throw new PlayerInputError("Conflicting defender IDs. No order sent.");
            if (!p.ContainsKey("targetTileIndex"))return selected;
            int tile=NonNegative(p,"targetTileIndex");
            if (selected.HasValue && selected.Value!=tile)
                throw new PlayerInputError("Conflicting target tiles. No order sent.");
            return tile;
        }

        // Explicit false is also a path choice. A stationary order never queries a path.
        internal static void ForbidRoute(IDictionary<string,string> p) =>
            Forbid(p,"maxTurns","forcedPenultimateTile","acceptFriendlyAtDestination","acceptHostileAtDestination",
                "oneStepBeforeDestinationMustBeStoppable","lastTransitionShouldNotEmbarkOrDisembark","acceptDirectTransition");
    }
}
