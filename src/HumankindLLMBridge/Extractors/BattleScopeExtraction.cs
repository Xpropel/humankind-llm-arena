using System;
using System.Collections.Generic;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using HumankindArena.Contracts;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using WorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Single-seat tactical micro-extraction for read-only battle cursor, forecast, and highlight
    /// previews. Extracts ONLY the viewer's minimal meta/contact stubs, arena (+1-ring) explored hexes
    /// and territories, and viewer-participating active battles (preserving 100% of FoW, stealth,
    /// contact, wall, and BattleObservation invariants while skipping overview, GodView, other seats,
    /// strategic domains, and non-arena tiles).
    /// </summary>
    internal static class BattleScopeExtraction
    {
        internal static EmpireCompleteHumanView ExtractPlayerBattleView(
            int viewer,
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap)
        {
            return CompleteHumanStateExtractor.ExtractBattleScopePlayerView(viewer, gameSnap, worldSnap);
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        internal static EmpireCompleteHumanView ExtractBattleScopePlayerView(
            int viewer,
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap)
        {
            var view = new EmpireCompleteHumanView();
            if (gameSnap == null || worldSnap == null || gameSnap.MajorEmpires == null ||
                worldSnap.Tiles == null || gameSnap.ExplorationMap == null || gameSnap.VisibilityMap == null)
            {
                view.UnavailableSections.Add("Domain1.Meta");
                view.UnavailableSections.Add("Domain8.Map");
                return view;
            }

            AIEmpire me = null;
            for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
            {
                if (gameSnap.MajorEmpires[i] != null && gameSnap.MajorEmpires[i].EmpireIndex == viewer)
                {
                    me = gameSnap.MajorEmpires[i];
                    break;
                }
            }

            // Mirror StateExtractorCore viewer-slot verification (fail-closed on mismatch).
            if (me == null || viewer < 0 || viewer >= sizeof(int) * 8 ||
                gameSnap.Empires == null || viewer >= gameSnap.Empires.Length ||
                !(gameSnap.Empires[viewer] is AIEmpire seat) || seat.EmpireIndex != viewer ||
                seat.EmpireBits != me.EmpireBits || unchecked((uint)seat.EmpireBits) != (1u << viewer))
            {
                view.UnavailableSections.Add("Map.ViewerIdentity");
                return view;
            }

            try
            {
                int? majorCount = SandboxAccess.NumberOfMajorEmpires ??
                    (gameSnap.MajorEmpires != null ? (int?)gameSnap.MajorEmpires.Length : null);
                if (!majorCount.HasValue || majorCount.Value <= 0)
                {
                    view.UnavailableSections.Add("Domain1.Meta");
                    return view;
                }

                var m = view.Meta;
                m.EmpireIndex = me.EmpireIndex;
                m.IsAlive = me.IsAlive;
                m.GameId = SandboxAccess.GameId;
                m.Turn = gameSnap.Turn;
                m.SandboxFrame = gameSnap.SandboxFrame;
                m.BridgeVersion = Plugin.PluginVersion;
                m.WorldWidth = worldSnap.WorldWidth;
                m.WorldHeight = worldSnap.WorldHeight;
                m.WorldWrap = worldSnap.WorldWrap;
                m.NumberOfMajorEmpires = majorCount.Value;
                m.CapturedAtUtc = SnapshotSyncHook.NextCapturedAtUtc();

                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var other = gameSnap.MajorEmpires[i];
                    if (other == null || other.EmpireIndex != i) continue;
                    bool isSelf = other.EmpireIndex == me.EmpireIndex;
                    bool known = isSelf || (IsEmpireKnownTo(me, other.EmpireIndex) &&
                        me.EmbassiesByEmpireIndex[other.EmpireIndex].OtherEmpireIndex == other.EmpireIndex);
                    if (!known) continue;
                    m.KnownFameStandings.Add(new FameStandingDto
                    {
                        EmpireIndex = other.EmpireIndex,
                        IsSelf = isSelf
                    });
                }

                if (gameSnap.MinorEmpires != null)
                {
                    for (int i = 0; i < gameSnap.MinorEmpires.Length; i++)
                    {
                        var minor = gameSnap.MinorEmpires[i];
                        if (minor == null || !minor.IsAlive) continue;
                        bool met = (minor.MajorEmpireMet & me.EmpireBits) != 0;
                        if (!met || minor.RelationPerMajorEmpire == null || me.EmpireIndex < 0 ||
                            me.EmpireIndex >= minor.RelationPerMajorEmpire.Length) continue;
                        view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
                        {
                            MinorEmpireIndex = minor.EmpireIndex
                        });
                    }
                }
            }
            catch
            {
                view.UnavailableSections.Add("Domain1.Meta");
                return view;
            }

            if (!me.IsAlive)
                return view;

            // Domain 8 Map MUST be extracted BEFORE ActiveBattles so ParticipantWalls.FillVisible
            // can resolve visible fortified districts from view.Map.ExploredHexTiles.
            try
            {
                ExtractBattleScopeMap(view, me, gameSnap, worldSnap);
            }
            catch
            {
                view.Map.HexTilesIncluded = false;
                if (!view.UnavailableSections.Contains("Domain8.Map"))
                    view.UnavailableSections.Add("Domain8.Map");
                return view;
            }

            try
            {
                ExtractActiveBattlesForViewer(view, me, gameSnap, worldSnap, battleScopeOnly: true);
                EnrichViewerBattleFacts(view, me, gameSnap, battleScopeOnly: true);
                BattlefieldVisibility.Project(view);
            }
            catch
            {
                if (!view.UnavailableSections.Contains("Domain9.Military"))
                    view.UnavailableSections.Add("Domain9.Military");
                return view;
            }

            return view;
        }

        private static void ExtractBattleScopeMap(
            EmpireCompleteHumanView view,
            AIEmpire me,
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap)
        {
            var map = view.Map;
            var tiles = worldSnap.Tiles;
            var tileInfos = worldSnap.TileInfo;
            int totalTiles = tiles.Length;
            int empireIdx = me.EmpireIndex;

            map.TotalWorldTiles = totalTiles;
            map.HexTilesIncluded = true;

            var arenaTiles = new HashSet<int>();
            var scopeTiles = new HashSet<int>();
            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles == null)
            {
                view.UnavailableSections.Add("Domain9.Military");
                return;
            }

            int battleCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
            for (int i = 0; i < battleCount; i++)
            {
                var battle = battleSnap.Battles[i];
                if (battle.IsFinished) continue;
                if (!battle.Participates(empireIdx) && !IsBattleContender(battle.SimulationEntityGUID, empireIdx))
                    continue;
                if (!BattleRoundReader.TryRead(battle.SimulationEntityGUID, empireIdx, out var facts) ||
                    facts.IsFinished == true)
                    continue;
                if (facts.ViewerParticipantTileIndex >= 0 && facts.ViewerParticipantTileIndex < totalTiles)
                    scopeTiles.Add(facts.ViewerParticipantTileIndex);
                if (facts.ArenaTileIndices == null) continue;
                for (int k = 0; k < facts.ArenaTileIndices.Length; k++)
                {
                    int tileIdx = facts.ArenaTileIndices[k];
                    if (tileIdx >= 0 && tileIdx < totalTiles)
                    {
                        arenaTiles.Add(tileIdx);
                        scopeTiles.Add(tileIdx);
                    }
                }
            }

            // Include 1-ring neighbours around arena tiles so TacticalGuard.VisibleNeighbour
            // and neighbour edge checks observe the same adjacency set as the full map.
            foreach (int t in arenaTiles)
            {
                var adjacent = tiles[t].AdjacentTiles;
                if (adjacent == null) continue;
                for (int d = 0; d < adjacent.Length; d++)
                {
                    int nIdx = adjacent[d].TileIndex;
                    if (nIdx >= 0 && nIdx < totalTiles)
                        scopeTiles.Add(nIdx);
                }
            }

            var exploredScopeTiles = new List<int>(scopeTiles.Count);
            var referencedTerritories = new HashSet<int>();
            int exploreLen = gameSnap.ExplorationMap.Length;
            foreach (int t in scopeTiles)
            {
                if (t < 0 || t >= exploreLen || !gameSnap.IsPositionExploredFor(t, empireIdx))
                    continue;
                if (tileInfos == null || t >= tileInfos.Length)
                {
                    map.HexTilesIncluded = false;
                    if (!view.UnavailableSections.Contains("Domain8.Map"))
                        view.UnavailableSections.Add("Domain8.Map");
                    return;
                }
                exploredScopeTiles.Add(t);
                referencedTerritories.Add(tileInfos[t].TerritoryIndex);
            }
            exploredScopeTiles.Sort();

            var knownOwners = CollectKnownTerritoryOwners(view, me, gameSnap);
            var ownedTerritories = new HashSet<int>();
            if (worldSnap.Territories != null && referencedTerritories.Count > 0)
            {
                for (int i = 0; i < worldSnap.Territories.Length; i++)
                {
                    var terr = worldSnap.Territories[i];
                    if (terr == null) continue;
                    int terrIdx = (int)terr.TerritoryIndex;
                    if (!referencedTerritories.Contains(terrIdx)) continue;
                    float ratio = gameSnap.ComputeTerritoryExploredPercentage(terr, me.EmpireBits);
                    if (!(ratio > 0f && ratio <= 1f)) continue;

                    int nativeOwner = terr.Info.EmpireIndex;
                    int? ownerIdx = ViewerMapProjection.ObservedOwner(
                        terr.Info.Claimed,
                        nativeOwner,
                        knownOwners.Contains(nativeOwner));
                    var observed = new TerritoryCompleteState
                    {
                        TerritoryIndex = terrIdx,
                        OwnerEmpireIndex = ownerIdx
                    };
                    ViewerMapProjection.RestrictTerritoryContacts(view.Meta, observed);
                    map.ExploredTerritories.Add(observed);
                    if (observed.OwnerEmpireIndex == empireIdx)
                        ownedTerritories.Add(terrIdx);
                }
            }

            var terrainDefs = worldSnap.TerrainTypeDefinitions;
            var extensionDistrictNameByTile = BuildExtensionDistrictNameByTile(worldSnap);
            int visLen = gameSnap.VisibilityMap.Length;
            int visibleCount = 0;

            for (int i = 0; i < exploredScopeTiles.Count; i++)
            {
                int t = exploredScopeTiles[i];
                bool visible = t < visLen && gameSnap.IsPositionVisibleFor(t, empireIdx);
                if (visible) visibleCount++;

                var tile = tiles[t];
                var ti = tileInfos[t];
                string terrainName = string.Empty;
                if (terrainDefs != null && ti.TerrainType < terrainDefs.Length && terrainDefs[ti.TerrainType] != null)
                    terrainName = terrainDefs[ti.TerrainType].Name.ToString();

                bool ownTile = ownedTerritories.Contains(ti.TerritoryIndex);
                bool knowStructures = ViewerMapProjection.CanSeeImprovements(empireIdx, ownTile ? empireIdx : -1, visible);
                string districtName = !knowStructures
                    ? string.Empty
                    : !string.IsNullOrEmpty(tile.DistrictName)
                        ? tile.DistrictName
                        : (extensionDistrictNameByTile.TryGetValue(t, out string extDistName) ? extDistName : string.Empty);

                var hexDto = new HexTileCompleteState
                {
                    TileIndex = t,
                    Column = tile.WorldPosition.Column,
                    Row = tile.WorldPosition.Row,
                    TerritoryIndex = ti.TerritoryIndex,
                    VisibilityState = visible ? "LiveVisible" : "ExploredFogged",
                    TerrainType = terrainName,
                    HasRiver = ti.HasRiver(),
                    DistrictName = districtName,
                    BattleUnitIndex = null
                };
                if (!knowStructures)
                    ViewerMapProjection.HideUnobservedImprovements(hexDto, string.Empty);
                PopulateHexNeighbors(hexDto, tile, t, ti.HasRidge, tiles, tileInfos, gameSnap, empireIdx, godView: false);
                map.ExploredHexTiles.Add(hexDto);
            }

            map.ExploredTileCount = exploredScopeTiles.Count;
            map.VisibleTileCount = visibleCount;
        }

        private static void ExtractBattleScopeActiveBattles(
            EmpireCompleteHumanView view,
            AIEmpire me,
            GameSnapshot gameSnap,
            WorldSnapshot worldSnap)
        {
            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles == null || me == null || gameSnap == null || worldSnap?.Tiles == null)
            {
                if (!view.UnavailableSections.Contains("Domain9.Military"))
                    view.UnavailableSections.Add("Domain9.Military");
                return;
            }

            int battleCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
            if (battleCount <= 0) return;

            if (!BattleRoundReader.ReflectionAvailable)
            {
                if (!view.UnavailableSections.Contains("Domain9.Military"))
                    view.UnavailableSections.Add("Domain9.Military");
                return;
            }

            int unitCount = battleSnap.BattleUnits == null
                ? 0
                : Math.Min(battleSnap.BattleUnitsCount, battleSnap.BattleUnits.Length);
            Dictionary<int, HashSet<int>> invisibleEmpiresByBattle = null;

            for (int i = 0; i < battleCount; i++)
            {
                var battle = battleSnap.Battles[i];
                if (battle.IsFinished) continue;

                bool involved = battle.Participates(me.EmpireIndex) ||
                    IsBattleContender(battle.SimulationEntityGUID, me.EmpireIndex);
                if (!involved) continue;

                string battleState = battle.State.ToString();
                bool tactical = BattlePhase.IsRoundObservation(battleState);
                List<int> visibleUnitIndices = null;
                int firstVisibleUnitTile = -1;

                for (int u = 0; u < unitCount; u++)
                {
                    var unit = battleSnap.BattleUnits[u];
                    if (unit.BattleIndex != i) continue;
                    if (!IsBattleUnitOnField(unit.State)) continue;

                    int tileIndex = unit.TileIndex;
                    if (tileIndex < 0 || tileIndex >= worldSnap.Tiles.Length) continue;
                    if (tileIndex == 0 && worldSnap.Tiles[0].BattleUnitIndex != u) continue;
                    if (!gameSnap.IsPositionExploredFor(tileIndex, me.EmpireIndex) ||
                        !gameSnap.IsPositionVisibleFor(tileIndex, me.EmpireIndex)) continue;

                    if (unit.EmpireIndex != me.EmpireIndex)
                    {
                        if (tactical || battleState == "Deployment" || battleState == "DeploymentAcknowledge")
                            continue;
                        if (invisibleEmpiresByBattle == null)
                            invisibleEmpiresByBattle = CollectInvisibleEmpiresInBattle(gameSnap, me, battleCount);
                        if (invisibleEmpiresByBattle.TryGetValue(i, out var hiddenEmpires) &&
                            hiddenEmpires.Contains(unit.EmpireIndex))
                            continue;
                    }

                    if (visibleUnitIndices == null) visibleUnitIndices = new List<int>();
                    visibleUnitIndices.Add(u);
                    if (firstVisibleUnitTile < 0) firstVisibleUnitTile = tileIndex;
                }

                view.Military.ActiveBattles.Add(BuildViewerBattleDto(
                    battleSnap, i, worldSnap, gameSnap, me, visibleUnitIndices, firstVisibleUnitTile));
            }
        }

        private static void EnrichBattleScopeViewerFacts(
            EmpireCompleteHumanView view,
            AIEmpire me,
            GameSnapshot gameSnap)
        {
            if (view == null || me == null || gameSnap == null) return;
            var military = view.Military;
            if (military?.ActiveBattles == null || military.ActiveBattles.Count == 0) return;

            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles == null || !BattleReportL1Reader.ReflectionAvailable)
            {
                if (!view.UnavailableSections.Contains("Domain9.Military"))
                    view.UnavailableSections.Add("Domain9.Military");
                return;
            }

            int battleCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
            Dictionary<ulong, AIArmy> armiesByGuid = null;
            Dictionary<int, HashSet<int>> invisibleEmpiresByBattle = null;

            for (int i = 0; i < military.ActiveBattles.Count; i++)
            {
                var battleDto = military.ActiveBattles[i];
                if (battleDto == null || !(battleDto.NativeBattleIndex is int battleIndex)) continue;
                if (battleIndex < 0 || battleIndex >= battleCount) continue;
                if (me.EmpireIndex < 0 || view.Meta.EmpireIndex != me.EmpireIndex ||
                    battleSnap.Battles[battleIndex].SimulationEntityGUID != battleDto.BattleGuid ||
                    (!battleSnap.Battles[battleIndex].Participates(me.EmpireIndex) &&
                     !IsBattleContender(battleDto.BattleGuid, me.EmpireIndex))) continue;

                BattleReportL1Snapshot l1Snapshot;
                if (!BattleReportL1Reader.TryRead(battleDto.BattleGuid, me.EmpireIndex, out l1Snapshot) || l1Snapshot == null)
                    continue;

                if (l1Snapshot.ViewerTurn?.EmpireIndex != me.EmpireIndex ||
                    l1Snapshot.ViewerTurn.BattleState != battleDto.BattleState) continue;

                battleDto.ViewerTurn = l1Snapshot.ViewerTurn;
                if (battleDto.ViewerTurn != null && battleDto.ViewerTurn.EmpireIndex == me.EmpireIndex)
                    battleDto.ViewerTurn.ViewerRole = battleDto.AttackerEmpireIndex == me.EmpireIndex ? "Attacker"
                        : battleDto.DefenderEmpireIndex == me.EmpireIndex ? "Defender" : "Reinforcement";
                BattleReportL1Reader.BindWithdrawal(battleDto, l1Snapshot.LiveBattle, me.EmpireIndex);

                var sight = SeatBattleSight.Read(l1Snapshot, me.EmpireIndex);
                ReadVisibleBattlefield(view, battleDto, l1Snapshot, gameSnap, sight);

                if (l1Snapshot.ReportAvailable)
                {
                    battleDto.Report = BuildBattleReportDto(l1Snapshot, me);
                    if (battleDto.Report != null)
                    {
                        if (armiesByGuid == null) armiesByGuid = BuildBattleArmyLookup(gameSnap);
                        var hiddenArmies = CollectInvisibleForeignArmyGuids(armiesByGuid, me.EmpireIndex, l1Snapshot.Units);
                        if (invisibleEmpiresByBattle == null)
                            invisibleEmpiresByBattle = CollectInvisibleEmpiresInBattle(gameSnap, me, battleCount);
                        invisibleEmpiresByBattle.TryGetValue(battleIndex, out var hiddenEmpires);
                        FillBattleReportUnits(battleDto.Report, l1Snapshot, me, hiddenArmies, hiddenEmpires, gameSnap, battleDto, sight);
                        BattleReportL1Reader.ReadOwnEnds(battleDto.Report, l1Snapshot.LiveBattle, me.EmpireIndex);
                        // External supports & reinforcements remain intentionally omitted on tactical
                        // fast-captures (no OwnArmies/OwnSquadrons roster extracted; TacticalFastCapture20Tests).
                    }
                }

                if (battleDto.Report == null && BattlePhase.IsRoundObservation(battleDto.BattleState))
                    battleDto.BattleUnits.RemoveAll(u => u.EmpireIndex != me.EmpireIndex);
            }
        }
    }
}
