#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class FieldOperationRules
    {
        public static bool ReportAction(string name) =>
            FieldIdentity.ReportAction(name);

        public static bool CurrentAck(EmpireCompleteHumanView view,PendingReportAck q) =>
            FieldIdentity.CurrentAck(view, q);

        public static bool SafeReport(OwnStrikeReport r, int seat) =>
            FieldIdentity.SafeReport(r, seat);

        public static bool Air(string action) =>
            FieldIdentity.Air(action);

        public static bool Agent(string action) =>
            FieldIdentity.Agent(action);

        public static bool Covered(string action) =>
            FieldIdentity.Covered(action);

        public static string Tag(string action)
        {
            switch (action)
            {
                case "artillery_strike": return "Artillery";
                case "air_strike": return "AirStrike";
                case "missile_strike": return "MissileStrike";
                case "nuclear_strike": return "NuclearStrike";
                case "track_army": return "TrackArmy";
                case "disorganize_army": return "DisorganizeArmy";
                case "create_army_decoy": return "ArmyDecoy";
                case "watch_city": return "WatchCity";
                case "manipulate_city": return "ManipulateCity";
                case "exploit_district": return "ExploitDistrict";
                case "disrupt_district": return "DisruptDistrict";
                default: return "";
            }
        }

        public static bool TryUnits(string text, out ulong[] ids) =>
            FieldIdentity.TryUnits(text, out ids);

        public static SquadronCompleteState Squadron(EmpireCompleteHumanView view, ulong id) =>
            FieldIdentity.Squadron(view, id);

        public static ArmyCompleteState Army(EmpireCompleteHumanView view, ulong id) =>
            FieldIdentity.Army(view, id);

        public static HexTileCompleteState Visible(EmpireCompleteHumanView view, int tile) =>
            FieldIdentity.Visible(view, tile);

        public static bool RequiresArmyContact(string op) =>
            FieldIdentity.RequiresArmyContact(op);

        public static ArmyCompleteState VisibleForeignArmy(EmpireCompleteHumanView v,int tile) =>
            FieldIdentity.VisibleForeignArmy(v, tile);

        public static bool VisibleForeignEntity(EmpireCompleteHumanView v, int tile)
        {
            var h = Visible(v, tile);
            if (h == null) return false;
            int seat = v.Meta.EmpireIndex;
            if (v.Military.VisibleForeignArmies.Exists(a => a.TileIndex == tile && a.OwnerEmpireIndex != seat &&
                a.ArmyGuid != 0 && a.ArmyGuid == h.VisibleArmyGuid) ||
                v.Military.VisibleForeignSquadrons.Exists(a => a.TileIndex == tile && a.OwnerEmpireIndex != seat &&
                a.SquadronGuid != 0 && a.SquadronGuid == h.VisibleSquadronGuid)) return true;
            if (v.Military.ActiveBattles.Exists(b => b.ViewerTurn?.EmpireIndex == seat && b.Report?.Units != null &&
                b.Report.Units.Exists(u => u.TileIndex == tile && u.EmpireIndex >= 0 && u.EmpireIndex != seat &&
                    u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed))) return true;
            return !string.IsNullOrWhiteSpace(h.DistrictName) && v.Map.ExploredTerritories.Exists(t =>
                t.TerritoryIndex == h.TerritoryIndex && t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != seat);
        }

        public static bool TagMatches(UnitCompleteState u, string action) =>
            u != null && !string.IsNullOrWhiteSpace(Tag(action)) && u.OwnAbilityTags?.Contains(Tag(action)) == true;

        public static bool HasAgent(ArmyCompleteState a) => a != null && a.IsLocked==false &&
            (a.IsIntelGatherer==true || a.IsDiplomat || a.HasDiplomat ||
            (a.Units != null && a.Units.Exists(u => u != null && u.OwnAbilityTags != null && u.OwnAbilityTags.Any(t =>
                t == "Agent" || t == "WatchCity" || t == "TrackArmy" || t == "ExploitDistrict" ||
                t == "ManipulateCity" || t == "DisorganizeArmy" || t == "ArmyDecoy" || t == "DisruptDistrict"))));

        public static bool CanStealTrade(ArmyCompleteState a) => a != null && a.IsLocked == false &&
            !a.IsDiplomat && !a.HasDiplomat &&
            ((a.StealthMax.HasValue && a.StealthMax.Value > 0f &&
              a.OwnCondition != null && a.OwnCondition.StealTradePower.HasValue && a.OwnCondition.StealTradePower.Value > 0f) ||
             (a.Units != null && a.Units.Exists(u => u != null && u.OwnCondition != null &&
                 u.OwnCondition.StealthMax.HasValue && u.OwnCondition.StealthMax.Value > 0f &&
                 u.OwnCondition.StealTradePower.HasValue && u.OwnCondition.StealTradePower.Value > 0f)));

        public static bool Active(EmpireCompleteHumanView v, string action, ulong id, int tile)
        {
            if (action == "steal_trade")
                return Army(v,id)?.TileIndex == tile && v.Military.ActiveTradeThefts.Exists(t =>
                    t.StealerEmpireIndex == v.Meta.EmpireIndex && t.TileIndex == tile && t.AllocationVerified &&
                    (t.IsStealing || t.SetupRemainingTurns > 0));
            return v.Military.ActiveInfiltrations.Exists(i => i.ArmyEmpireIndex == v.Meta.EmpireIndex && i.ArmyGuid == id &&
                i.TileIndex == tile && !i.IsFinished && i.InfiltrationType == Tag(action));
        }

        // These checks establish the authority and data the player can rely on. The engine
        // remains the final arbiter for movement rights, prerequisites and current activity.
        public static string Check(EmpireCompleteHumanView v, string action, IDictionary<string,string> p)
        {
            if (!Covered(action)) return null;
            const string roster = "Select an available own formation and its exact current units.";
            const string target = "Choose a currently visible destination or a visible target from your own map.";
            if (v?.Meta == null || v.Meta.EmpireIndex < 0 || v.Military == null || p == null) return roster;
            string Read(string k) => p.TryGetValue(k, out string value) ? value : "";
            bool air = Air(action);
            if (!ulong.TryParse(Read(air ? "squadronGuid" : "armyGuid"), out ulong id)) return roster;
            if (action=="disband_air_units")
            {
                var source=FormationRoster.AirDisbandSource(v,id);
                return p.Count==2 && source!=null && TryUnits(Read("unitGuids"),out var selected) &&
                    selected.All(u=>source.Units.Contains(u)) ? null : roster;
            }
            bool noCell = action == "toggle_squadron_patrol";
            int tile = -1;
            if (noCell ? p.ContainsKey("tileIndex") : !int.TryParse(Read("tileIndex"), out tile) || tile < 0)
                return target;
            bool stop = false;
            bool acceptsStop=action=="watch_city" || action=="manipulate_city" || action=="steal_trade" ||
                action=="exploit_district" || action=="disrupt_district";
            if (acceptsStop!=p.ContainsKey("stop") || acceptsStop && !bool.TryParse(Read("stop"),out stop))
                return "Choose stop=true or false for a running field operation only.";
            bool single = action == "missile_strike" || action == "nuclear_strike" || action == "artillery_strike" ||
                action == "track_army" || action == "disorganize_army" || action == "create_army_decoy";
            bool many = action == "toggle_squadron_patrol" || action == "air_strike" ||
                action == "merge_squadron" || action == "split_squadron";
            if (single != p.ContainsKey("unitGuid") || many != p.ContainsKey("unitGuids") ||
                (action == "merge_squadron") != p.ContainsKey("targetSquadronGuid") ||
                (action == "toggle_squadron_patrol") != p.ContainsKey("enabled")) return roster;
            ulong[] ids = Array.Empty<ulong>();
            if ((single || many) && (!TryUnits(Read(single ? "unitGuid" : "unitGuids"),out ids) || single && ids.Length != 1))
                return "Use unique numeric unit IDs from the selected formation. Single-unit operations take exactly one ID.";

            List<UnitCompleteState> units;
            if (air)
            {
                var squad = Squadron(v,id);
                if (squad == null)return roster;
                if (squad.OwnRosterVerified != true || squad.UnitCount <= 0 || squad.Units.Count != squad.UnitCount)
                    return "The current squadron roster is incomplete. Refresh the air panel before another selection.";
                units = squad.Units;
                if (action == "merge_squadron")
                {
                    if (!ulong.TryParse(Read("targetSquadronGuid"),out ulong other) || other == id) return roster;
                    var to = Squadron(v,other);
                    if (to == null || to.TileIndex != tile ||
                        to.OwnRosterVerified != true) return roster;
                }
                if (action == "toggle_squadron_patrol" && !bool.TryParse(Read("enabled"),out _))
                    return "Specify enabled=true or enabled=false.";
            }
            else
            {
                var army = Army(v,id);
                if (army == null) return roster;
                if (stop) return v.Map?.HexTilesIncluded==true && v.Map.ExploredHexTiles.Any(h=>h.TileIndex==tile) ? null : target;
                units = army.Units;
            }
            if (!noCell && Visible(v,tile)==null)
            {
                if (action!="use_airport" && action!="fly_squadron" && action!="merge_squadron" && action!="split_squadron")return target;
                if (v.Map?.HexTilesIncluded!=true || !v.Map.ExploredHexTiles.Any(h=>h.TileIndex==tile) ||
                    !(v.Military.OwnSquadrons.Any(s=>s.OwnerEmpireIndex==v.Meta.EmpireIndex && s.TileIndex==tile) ||
                    v.Settlements.Any(city=>city.Districts.Any(d=>d.TileIndex==tile && d.DistrictGuid!=0))))return target;
            }
            // A visible position is a valid input to the player's request. The engine decides whether
            // the ability, movement, range, unit type and target work. A response is filtered separately.
            if (RequiresArmyContact(action))
            {
                var observed=VisibleForeignArmy(v,tile);
                if (observed==null || !ulong.TryParse(Read("targetGuid"),NumberStyles.None,CultureInfo.InvariantCulture,
                        out ulong expected) || expected!=observed.ArmyGuid ||
                    !int.TryParse(Read("observedOwner"),NumberStyles.None,CultureInfo.InvariantCulture,
                        out int owner) || owner!=observed.OwnerEmpireIndex) return target;
            }
            if (units==null || units.Any(u=>u==null || !u.UnitGuid.HasValue || u.UnitGuid==0) ||
                units.Select(u=>u.UnitGuid).Distinct().Count()!=units.Count)return roster;
            foreach (var guid in ids)if (units.Count(u=>u.UnitGuid==guid)!=1)return roster;
            return null;
        }
    }
}
