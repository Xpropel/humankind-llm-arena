#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A secondary table must never identify more than this seat's map and owned roster.
    // Construct once per capture. Never retain this index across a turn, a seat or a load.
    public sealed partial class LateMapVisibility
    {
        private readonly EmpireCompleteHumanView view;
        private readonly Dictionary<int, HexTileCompleteState> tiles = new Dictionary<int, HexTileCompleteState>();
        private readonly Dictionary<int, TerritoryCompleteState> territories = new Dictionary<int, TerritoryCompleteState>();
        private readonly Dictionary<ulong, SettlementCompleteState> owners = new Dictionary<ulong, SettlementCompleteState>();

        public LateMapVisibility(EmpireCompleteHumanView view)
        {
            this.view = view;
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Map?.HexTilesIncluded != true) return;
            if (view.Map.ExploredHexTiles != null)
                foreach (var hex in view.Map.ExploredHexTiles)
                    if (hex != null && hex.TileIndex >= 0)
                        tiles[hex.TileIndex] = tiles.ContainsKey(hex.TileIndex) ? null : hex;
            if (view.Map.ExploredTerritories != null)
                foreach (var area in view.Map.ExploredTerritories)
                    if (area != null && area.TerritoryIndex >= 0)
                        territories[area.TerritoryIndex] = territories.ContainsKey(area.TerritoryIndex) ? null : area;
            if (view.Settlements == null) return;
            foreach (var city in view.Settlements)
            {
                if (city?.Districts == null || city.SettlementGuid == 0) continue;
                foreach (var d in city.Districts)
                    if (d != null && d.DistrictGuid != 0)
                        owners[d.DistrictGuid] = owners.ContainsKey(d.DistrictGuid) ? null : city;
            }
        }

        public bool Matches(int viewer, int turn, int frame) =>
            viewer >= 0 && view?.Meta?.EmpireIndex == viewer && view.Meta.Turn == turn &&
            view.Meta.SandboxFrame == frame && view.Map?.HexTilesIncluded == true;

        private HexTileCompleteState Cell(int tile)
        {
            if (!tiles.TryGetValue(tile, out var hex) || hex == null) return null;
            int width = view.Meta.WorldWidth;
            return width > 0 && tile < (long)width * view.Meta.WorldHeight &&
                hex.Column == tile % width && hex.Row == tile / width ? hex : null;
        }

        private TerritoryCompleteState Area(int index) => territories.TryGetValue(index, out var area) ? area : null;

        private bool Owns(TerritoryCompleteState area) =>
            area?.Claimed == true && area.OwnerEmpireIndex == view.Meta.EmpireIndex && area.SettlementGuid != 0 &&
            view.Settlements?.Exists(s => s != null && s.SettlementGuid == area.SettlementGuid &&
                (s.MainTerritoryIndex == area.TerritoryIndex ||
                 s.AttachedTerritoryIndices?.Contains(area.TerritoryIndex) == true)) == true;

        public bool ExploredTerritory(int index) => Area(index) != null;

        public bool Live(int tile) => Cell(tile)?.VisibilityState == "LiveVisible";

        // Observing a district and observing the settlement it belongs to are separate facts.
        // An attached district and its main settlement can be in different territories.
        public bool District(int tile, ulong guid, bool owned, ulong? suppliedCity, out ulong? publicCity)
        {
            publicCity = null;
            var hex = Cell(tile);
            if (hex == null || guid == 0) return false;
            var area = Area(hex.TerritoryIndex);
            if (owned)
            {
                if (!owners.TryGetValue(guid, out var city) || city == null || !Owns(area) ||
                    area.SettlementGuid != city.SettlementGuid ||
                    !city.Districts.Exists(d => d?.DistrictGuid == guid && d.TileIndex == tile) ||
                    (hex.VisibleDistrictGuid.HasValue && hex.VisibleDistrictGuid != guid)) return false;
                if (suppliedCity == city.SettlementGuid) publicCity = suppliedCity;
                return true;
            }
            if (hex.VisibilityState != "LiveVisible" || hex.VisibleDistrictGuid != guid ||
                owners.ContainsKey(guid)) return false;
            if (!(suppliedCity > 0) || area?.Claimed != true || area.SettlementGuid != suppliedCity ||
                !(area.OwnerEmpireIndex is int owner) || owner == view.Meta.EmpireIndex ||
                !ViewerMapProjection.KnowsOwner(view, owner)) return true;
            var center = Cell(area.SettlementCenterTileIndex);
            if (center?.VisibilityState != "LiveVisible") return true;
            var main = Area(center.TerritoryIndex);
            if (main?.Claimed == true && main.OwnerEmpireIndex == owner &&
                main.SettlementGuid == suppliedCity && main.SettlementCenterTileIndex == center.TileIndex)
                publicCity = suppliedCity;
            return true;
        }

        public bool TransitTile(int tile)
        {
            var cell = Cell(tile);
            return cell != null && (cell.VisibilityState == "LiveVisible" ||
                ((cell.VisibilityState == "ExploredFogged" || cell.VisibilityState == "Detected") &&
                 Owns(Area(cell.TerritoryIndex))));
        }

        public bool LinkedToViewer(int left,int right) =>
            left!=right && (Owns(Area(left)) || Owns(Area(right)));

        public bool DomesticTransit(int left,int right) =>
            left!=right && Owns(Area(left)) && Owns(Area(right));

        public bool Endpoint(string kind, int? territory, int? tile)
        {
            if (!(tile is int index) || !(territory is int id) || !TransitTile(index) ||
                Cell(index).TerritoryIndex != id) return false;
            var area = Area(id);
            if (area?.Claimed != true) return false;
            if (kind == "PrimaryLandTransit")
                return area.AdminCenterTileIndex == index;
            if (kind != "Trainline") return false;
            return view.LateWarTelemetry?.DistrictCombatDetails?.Exists(d => d?.TileIndex == index &&
                d.HasTrainStation == true && d.DistrictGuid is ulong station && d.IsOwnedByViewer is bool own &&
                District(index, station, own, d.SettlementGuid, out _)) == true;
        }

        private HashSet<ulong> BuildOwnPatrollingUnitGuids()
        {
            var result = new HashSet<ulong>();
            var squadrons = view?.Military?.OwnSquadrons;
            if (squadrons == null || view.Meta == null) return result;
            int me = view.Meta.EmpireIndex;
            for (int i = 0; i < squadrons.Count; i++)
            {
                var sq = squadrons[i];
                if (sq == null || sq.OwnerEmpireIndex != me || sq.Units == null) continue;
                bool sqPatrolling = sq.SquadronState == "Patrolling";
                for (int u = 0; u < sq.Units.Count; u++)
                {
                    var unit = sq.Units[u];
                    if (unit == null || !(unit.UnitGuid is ulong uid) || uid == 0UL) continue;
                    bool isPatrolling = unit.IsPatrolling == true ||
                        (unit.IsPatrolling == null && (unit.Operations?.FlightState == "Patrolling" || sqPatrolling));
                    if (isPatrolling) result.Add(uid);
                }
            }
            return result;
        }

        private bool HasForeignPatrolVisibility(int territory, TerritoryCompleteState area)
        {
            if (area != null && CombatPreviewChecks.TerritoryFullyLiveVisible(view, territory))
                return true;

            var foreignSquadrons = view?.Military?.VisibleForeignSquadrons;
            if (foreignSquadrons == null || view.Meta == null) return false;
            int me = view.Meta.EmpireIndex;
            for (int i = 0; i < foreignSquadrons.Count; i++)
            {
                var sq = foreignSquadrons[i];
                if (sq == null || sq.OwnerEmpireIndex == me || sq.TileIndex < 0 || !Live(sq.TileIndex)) continue;
                var cell = Cell(sq.TileIndex);
                if (cell == null || cell.TerritoryIndex != territory) continue;
                if (sq.TerritoryIndex >= 0 && sq.TerritoryIndex != territory) continue;
                if (sq.UnitCount <= 0 && (sq.Units == null || sq.Units.Count == 0)) continue;
                bool mayBePatrolling = string.IsNullOrEmpty(sq.SquadronState) ||
                    sq.SquadronState == "Patrolling" ||
                    (sq.Units != null && sq.Units.Exists(u => u != null && u.IsPatrolling == true));
                if (mayBePatrolling) return true;
            }
            return false;
        }

        private bool ValidAirPatrol(TerritoryAirPatrolDto row, HashSet<ulong> ownPatrolling, HashSet<int> seenTerritories)
        {
            if (row == null || !(row.TerritoryIndex is int territory) || !seenTerritories.Add(territory))
                return false;
            var area = Area(territory);
            if (area == null) return false;

            int ownCount = 0;
            if (row.OwnPatrollingUnitGuids != null)
            {
                var seenUnits = new HashSet<ulong>();
                for (int i = 0; i < row.OwnPatrollingUnitGuids.Count; i++)
                {
                    ulong uid = row.OwnPatrollingUnitGuids[i];
                    if (uid == 0UL || !seenUnits.Add(uid) || !ownPatrolling.Contains(uid))
                        return false;
                }
                ownCount = row.OwnPatrollingUnitGuids.Count;
            }

            if (row.ForeignPatrollingUnitCount < 0 || row.PatrollingUnitCount < 0)
                return false;
            if (row.ForeignPatrollingUnitCount.HasValue && row.PatrollingUnitCount.HasValue &&
                row.PatrollingUnitCount.Value != ownCount + row.ForeignPatrollingUnitCount.Value)
                return false;
            if (!row.ForeignPatrollingUnitCount.HasValue && row.PatrollingUnitCount.HasValue &&
                row.PatrollingUnitCount.Value < ownCount)
                return false;

            bool hasForeignCountField = row.ForeignPatrollingUnitCount.HasValue || row.PatrollingUnitCount.HasValue;
            if (hasForeignCountField && !HasForeignPatrolVisibility(territory, area))
                return false;

            int impliedForeign = row.ForeignPatrollingUnitCount.HasValue
                ? row.ForeignPatrollingUnitCount.Value
                : (row.PatrollingUnitCount.HasValue ? row.PatrollingUnitCount.Value - ownCount : 0);
            if (hasForeignCountField && impliedForeign == 0 &&
                !CombatPreviewChecks.TerritoryFullyLiveVisible(view, territory))
                return false;

            return true;
        }

        // Repeat the policy on received data. Reject the entire invalid observation without
        // disclosing which foreign reference failed, even if the late-war section is absent.
        public static bool Scoped(EmpireCompleteHumanView view)
        {
            var war = view?.LateWarTelemetry;
            var links = view?.LateSocietyEconomy?.ExploredTransitLinks;
            if (war?.OwnSettlementSurveillance?.Exists(s=>s?.OccupiedCityTerritoryCount!=null)==true)return false;
            if (view?.Map?.HexTilesIncluded != true && war?.TerritoryAirPatrols?.Count > 0) return false;
            if (!(war?.DistrictCombatDetails?.Count > 0) && !(war?.OwnArmyStealthDetails?.Count > 0) &&
                !(war?.TerritoryAirPatrols?.Count > 0) && !(links?.Count > 0)) return true;
            var scope = new LateMapVisibility(view);
            if (war?.DistrictCombatDetails != null)
                foreach (var row in war.DistrictCombatDetails)
                    if (!(row?.TileIndex is int tile) || !(row.DistrictGuid is ulong guid) ||
                        !(row.IsOwnedByViewer is bool own) ||
                        !scope.District(tile, guid, own, row.SettlementGuid, out var allowed) ||
                        row.SettlementGuid != allowed || !DistrictShape(view,row)) return false;
            if (war?.OwnArmyStealthDetails != null)
                foreach (var row in war.OwnArmyStealthDetails)
                    if (row == null || (row.QueuedPathTileIndices != null &&
                        (view.Map?.HexTilesIncluded != true || row.QueuedPathTileIndices.Exists(i => !scope.Live(i)))))
                        return false;
            if (war?.TerritoryAirPatrols != null && war.TerritoryAirPatrols.Count > 0)
            {
                var ownPatrolling = scope.BuildOwnPatrollingUnitGuids();
                var seenTerritories = new HashSet<int>();
                foreach (var row in war.TerritoryAirPatrols)
                    if (!scope.ValidAirPatrol(row, ownPatrolling, seenTerritories)) return false;
            }
            if (links != null)
                foreach (var link in links)
                    if (link == null || link.NumberOfTradeRoad.HasValue ||
                        !(link.LeftTerritoryIndex is int left) || !(link.RightTerritoryIndex is int right) ||
                        !scope.LinkedToViewer(left,right) ||
                        (!scope.DomesticTransit(left,right) &&
                         (link.TransitConnexionFlags!=null || link.TurnNumberAtFirstActivation.HasValue)) ||
                        link.TurnNumberAtFirstActivation<0 || link.TurnNumberAtFirstActivation>view.Meta.Turn ||
                        !scope.Endpoint(link.TransitKind, link.LeftTerritoryIndex, link.LeftEndpointTileIndex) ||
                        !scope.Endpoint(link.TransitKind, link.RightTerritoryIndex, link.RightEndpointTileIndex)) return false;
            return true;
        }

        // Never edit the full snapshot in place. A compact response cannot independently
        // prove tile visibility, so leave its geometry-dependent sections unavailable.
        public static LateWarTelemetryDto CompactWar(LateWarTelemetryDto src) => src == null ? null :
            new LateWarTelemetryDto
            {
                ViewerEmpireIndex = src.ViewerEmpireIndex, Turn = src.Turn, SandboxFrame = src.SandboxFrame,
                EmpireOccupiedCityTerritoryCountExact = src.EmpireOccupiedCityTerritoryCountExact,
                OwnArmyStatuses = src.OwnArmyStatuses, OwnAirInfrastructure = src.OwnAirInfrastructure,
                OwnUnitAttritionDetails = src.OwnUnitAttritionDetails,
                OwnArmyStealthDetails = src.OwnArmyStealthDetails?.ConvertAll(a => a == null ? null :
                    new ArmyStealthDetailDto
                    {
                        ArmyGuid = a.ArmyGuid, UncoveredCauseFlags = a.UncoveredCauseFlags,
                        IsWatchingCity = a.IsWatchingCity, IsDecoy = a.IsDecoy,
                        IsTrespassingFatal = a.IsTrespassingFatal, SpyHuntedDamageRatioExact = a.SpyHuntedDamageRatioExact,
                        IsSpyHuntedFatal = a.IsSpyHuntedFatal
                    }),
                OwnSettlementSurveillance = src.OwnSettlementSurveillance,
                OwnStealthIntelSightings = src.OwnStealthIntelSightings,
                OwnAgentCap = src.OwnAgentCap, DiplomaticExhaustionAndLogs = src.DiplomaticExhaustionAndLogs
            };

        public static LateSocietyEconomyTelemetryDto CompactSociety(LateSocietyEconomyTelemetryDto src) =>
            src == null ? null : new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = src.ViewerEmpireIndex, Turn = src.Turn, SandboxFrame = src.SandboxFrame,
                ClimateAndTimeline = src.ClimateAndTimeline, CulturalProximity = src.CulturalProximity,
                OwnSettlementCultureAndTrade = src.OwnSettlementCultureAndTrade, OsmosisCooldowns = src.OsmosisCooldowns,
                RevolutionDetails = src.RevolutionDetails, ReligionBarriersAndTerritories = src.ReligionBarriersAndTerritories,
                NationalProjectLiveBonuses = src.NationalProjectLiveBonuses, ExploredTransitLinks = null
            };
    }
}
