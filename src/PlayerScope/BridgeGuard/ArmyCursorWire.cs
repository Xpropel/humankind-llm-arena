#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Recreate exactly the order's formation identity. Do not infer a changed selection
    // from the newest roster, look up a recipient by proximity or accept a spare key.
    internal static class ArmyCursorWire
    {
        internal static ArmyCursorSelection Read(IDictionary<string,string> input,int viewer,string game,string load,
            int turn,out string accepted)
        {
            // MR-06b: permit omitted or null optional penultimate/ranged without weakening StrictInput for other keys.
            var sanitized=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var nullOptionalKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(input!=null)
            {
                foreach(var pair in input)
                {
                    if(string.IsNullOrWhiteSpace(pair.Key) || pair.Key!=pair.Key.Trim() ||
                        sanitized.ContainsKey(pair.Key) || nullOptionalKeys.Contains(pair.Key))
                        throw new PlayerInputError("Empty, duplicate or null order parameter.");
                    if(pair.Value==null &&
                        (string.Equals(pair.Key,"penultimate",StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(pair.Key,"ranged",StringComparison.OrdinalIgnoreCase)))
                    {
                        nullOptionalKeys.Add(pair.Key);
                        continue;
                    }
                    sanitized.Add(pair.Key,pair.Value);
                }
            }
            var p=StrictInput.Parameters(sanitized);
            bool transfer=p.ContainsKey("targetArmyGuid");
            var required=new HashSet<string>(new[]{"armyGuid","expectedOrigin","fromFrame","observedRoster","unitGuids",
                "cursor","tileIndex","acceptConditions"},StringComparer.OrdinalIgnoreCase);
            if(transfer) {required.Add("targetArmyGuid");required.Add("targetRoster");}
            var allowed=new HashSet<string>(required,StringComparer.OrdinalIgnoreCase);
            allowed.Add("penultimate");
            allowed.Add("ranged");
            if(!required.IsSubsetOf(p.Keys) || !allowed.IsSupersetOf(p.Keys))
                throw new PlayerInputError("Supply precisely the bound army cursor selection.");
            var seen=StrictInput.NonNegative(p,"fromFrame");
            var target=StrictInput.NonNegative(p,"tileIndex");
            FormationSelection Roster(string id,int tile,string ids) => new FormationSelection {
                GameId=game,LoadId=load,Turn=turn,Viewer=viewer,FromFrame=seen,Tile=tile,
                Formation=StrictInput.Guid(p[id],id),Units=StrictInput.Identifiers(p[ids],ids)
            };
            accepted=StrictInput.Text(p,"acceptConditions");
            if(!accepted.Split('|').All(FormationButtonChecks.Identifier))
                throw new PlayerInputError("Specify the exact cursor conditions.");
            int? penultimate=p.ContainsKey("penultimate") ? StrictInput.Integer(p,"penultimate") : (int?)null;
            bool? ranged=p.ContainsKey("ranged") ? StrictInput.Flag(p,"ranged") : (bool?)null;
            if(penultimate.HasValue && (penultimate.Value<-1 || penultimate.Value==target))
                throw new PlayerInputError("Choose penultimate omitted/null, -1 (auto), or a distinct non-negative tile index.");
            if(ranged.HasValue && ranged.Value)
                throw new PlayerInputError("This movement cursor needs ranged omitted/null or false.");
            return new ArmyCursorSelection {
                Source=Roster("armyGuid",StrictInput.NonNegative(p,"expectedOrigin"),"observedRoster"),
                Receiver=transfer ? Roster("targetArmyGuid",target,"targetRoster") : null,
                SelectedUnits=StrictInput.Identifiers(p["unitGuids"],"unitGuids"),
                Cursor=StrictInput.Text(p,"cursor"),Target=target,
                Penultimate=penultimate,Ranged=ranged
            };
        }
    }
}
