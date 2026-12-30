using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Binding a unit to the correct parent is stronger than checking that both are owned.
        // Reject an unavailable roster uniformly. Never look up a foreign unit by a guessed id.
        internal static bool HasCurrentFieldSelection(EmpireCompleteHumanView v, string key, Dictionary<string,string> p)
        {
            int viewer = v.Meta.EmpireIndex;
            var game = AISnapshots.Game;
            if (game == null || !SnapshotSyncHook.MatchesLoad(v.Meta.LoadId) || game.Turn != v.Meta.Turn) return false;
            bool air = FieldIdentity.Air(key);
            ulong id=RequireUlong(p,air?"squadronGuid":"armyGuid");
            var squad = air ? FieldIdentity.Squadron(v,id) : null;
            var ground = air ? null : FieldIdentity.Army(v,id);
            var units = squad?.Units ?? ground?.Units;
            int? sourceOpt = squad != null ? (int?)squad.TileIndex : (ground != null ? (int?)ground.TileIndex : null);
            if (units == null || !(sourceOpt is int source) || !CompleteHumanStateExtractor.TryOwnCollection(viewer, id, source, air, out var roster) ||
                units.Count != roster.Count || !units.All(u => u?.UnitGuid!=null && roster.ContainsKey(u.UnitGuid.Value)) ||
                units.Select(u=>u.UnitGuid.Value).Distinct().Count()!=roster.Count) return false;
            if (p.TryGetValue("unitGuid",out string single) && (!FieldIdentity.TryUnits(single,out var one) ||
                one.Length!=1 || !roster.ContainsKey(one[0])))return false;
            if (p.TryGetValue("unitGuids",out string list) && (!FieldIdentity.TryUnits(list,out var many) ||
                many.Any(unit=>!roster.ContainsKey(unit))))return false;
            int? site=p.ContainsKey("tileIndex")?RequireInt(p,"tileIndex"):(int?)null;
            bool cancel=p.ContainsKey("stop") && RequireBool(p,"stop");
            if (site is int tile)
            {
                var tiles=AISnapshots.World?.Tiles;
                if (tiles==null || tile<0 || tile>=tiles.Length || !game.IsPositionExploredFor(tile,viewer))return false;
                if (!cancel && (FieldIdentity.Visible(v,tile)==null || !game.IsPositionVisibleFor(tile, viewer)))
                {
                    if (key!="use_airport" && key!="fly_squadron" && key!="merge_squadron" && key!="split_squadron")return false;
                    if (!OwnDestination(v,tile))return false;
                }
            }
            if (FieldIdentity.RequiresArmyContact(key))
            {
                if (!site.HasValue)return false;
                var world=AISnapshots.World;
                if (world?.Tiles==null || site.Value<0 || site.Value>=world.Tiles.Length)return false;
                var observed=FieldIdentity.VisibleForeignArmy(v,site.Value);
                var contact=world.Tiles[site.Value].Army;
                if (observed==null || RequireUlong(p,"targetGuid")!=observed.ArmyGuid ||
                    RequireInt(p,"observedOwner")!=observed.OwnerEmpireIndex || contact==null || contact.TileIndex!=site.Value ||
                    contact.EmpireIndex!=observed.OwnerEmpireIndex || contact.SimulationEntityGUID!=observed.ArmyGuid ||
                    CompleteHumanStateExtractor.IsArmyInvisibleToViewer(contact,viewer))return false;
            }
            if (key == "merge_squadron")
            {
                ulong other=RequireUlong(p,"targetSquadronGuid");
                if (!site.HasValue || !CompleteHumanStateExtractor.TryOwnCollection(viewer, other, site.Value, true, out _)) return false;
            }
            return true;
        }

        private static bool OwnDestination(EmpireCompleteHumanView v,int tile)
        {
            var hex=v.Map.ExploredHexTiles.FirstOrDefault(h=>h.TileIndex==tile);
            if (hex==null)return false;
            return v.Military.OwnSquadrons.Any(s=>s.OwnerEmpireIndex==v.Meta.EmpireIndex && s.TileIndex==tile &&
                    CompleteHumanStateExtractor.TryOwnCollection(v.Meta.EmpireIndex,s.SquadronGuid,tile,true,out _)) ||
                v.Settlements.Any(city=>city.Districts.Any(d=>d.TileIndex==tile && d.DistrictGuid!=0 &&
                    CompleteHumanStateExtractor.OwnDestinationMatches(v.Meta.EmpireIndex,city.SettlementGuid,d.DistrictGuid,tile)));
        }

        private static GameActionResultDto SendFieldOrder(int viewer, int turn, string actionId, string key,
            Dictionary<string,string> p, Order order)
        {
            bool noTile=key=="toggle_squadron_patrol";
            int? tile=ResolveOptionalTileIndex(p);
            bool canStop=key=="watch_city" || key=="manipulate_city" || key=="disrupt_district" ||
                key=="exploit_district" || key=="steal_trade";
            if (noTile!=(!tile.HasValue) || canStop!=p.ContainsKey("stop"))
                throw new PlayerInputError("Unexpected operation parameters.");
            p=new Dictionary<string,string>(p,p.Comparer);
            if (tile.HasValue)p["tileIndex"]=tile.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (FieldIdentity.RequiresArmyContact(key))
            {
                RequireUlong(p,"targetGuid");
                RequireInt(p,"observedOwner");
            }
            var v = SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (v?.Meta==null || v.Meta.Turn != turn || v.Meta.EmpireIndex != viewer ||
                FormationRoster.Select(v,FieldIdentity.Air(key),RequireUlong(p,FieldIdentity.Air(key)?"squadronGuid":"armyGuid"))==null)
                return Fail(actionId,key,"No matching own formation.");
            var res = PostAndWaitOrder(viewer,actionId,key,order,
                stillCurrent: () => HasCurrentFieldSelection(v,key,p));
            return res;
        }
    }
}
