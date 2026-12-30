using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using UIMapper = Amplitude.UI.UIMapper;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using UIGameData = Amplitude.Mercury.Interop.GameSnapshot.Data;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Viewer-scoped, seat-isolated extractor for mid/late-game war, air patrol, district combat,
    /// air infrastructure, unit attrition, army stealth/paths, settlement surveillance/crisis,
    /// stealth intel sightings, agent caps, and bilateral diplomatic exhaustion/logs.
    /// </summary>
    internal static partial class LateWarTelemetryExtractor
    {
        private static Type SimType(string name) => AccessTools.TypeByName("Amplitude.Mercury.Simulation." + name);
        private static FieldInfo Field(Type t, string name) => t != null ? AccessTools.Field(t, name) : null;

        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type WorldSimType = SimType("World"), TerritorySimType = SimType("Territory"),
            SimEntityType = SimType("SimulationEntity"), EmpireSimType = SimType("Empire"),
            DistrictSimType = SimType("District"), UnitCollectionSimType = SimType("UnitCollection"),
            ArmySimType = SimType("Army"), SquadronSimType = SimType("Squadron"), UnitSimType = SimType("Unit"),
            DeptDefenseType = SimType("DepartmentOfDefense"), DeptIndustryType = SimType("DepartmentOfIndustry"),
            SimEntityRepoType = SimType("SimulationEntityRepository"), StealthAncillaryType = SimType("StealthAncillary"),
            MajorEmpType = SimType("MajorEmpire");

        private static readonly FieldInfo FiSandboxWorld = Field(SandboxType, "World"),
            FiSandboxSimEntityRepo = Field(SandboxType, "SimulationEntityRepository"),
            FiRepoEntitiesByGuid = Field(SimEntityRepoType, "simulationEntitiesByGuid"),
            FiWorldTerritories = Field(WorldSimType, "Territories"),
            FiTerritoryIndex = Field(TerritorySimType, "Index"),
            FiTerritoryPatrollingUnits = Field(TerritorySimType, "PatrollingUnits"),
            FiSimEntityGuid = Field(SimEntityType, "GUID"),
            FiSimEntityStatusColIndex = Field(SimEntityType, "StatusCollectionIndex"),
            FiEmpireIndex = Field(EmpireSimType, "Index"),
            FiEmpireOccupiedCityTerritoryCount = Field(EmpireSimType, "OccupiedCityTerritoryCount"),
            FiDistrictPoolIndex = Field(DistrictSimType, "PoolAllocationIndex"),
            FiDistrictWorldPos = Field(DistrictSimType, "WorldPosition"),
            FiDistrictFortHealthRatio = Field(DistrictSimType, "FortificationHealthRatio"),
            FiDistrictFortBonus = Field(DistrictSimType, "FortificationBonus"),
            FiDistrictAntiAir = Field(DistrictSimType, "AntiAirCombatStrength"),
            FiDistrictBombardMult = Field(DistrictSimType, "BombardmentDamageMultiplier"),
            FiDistrictIsHolySite = Field(DistrictSimType, "IsHolySite"),
            FiDistrictStatus = Field(DistrictSimType, "DistrictStatus"),
            FiDistrictInactiveFlags = Field(DistrictSimType, "InactiveFlags"),
            FiUnitColPoolIndex = Field(UnitCollectionSimType, "PoolAllocationIndex"),
            FiUnitColWorldPos = Field(UnitCollectionSimType, "WorldPosition"),
            FiUnitColUnits = Field(UnitCollectionSimType, "Units"),
            FiUnitColEmpireRef = Field(UnitCollectionSimType, "Empire"),
            FiUnitCollectionRef = Field(UnitSimType, "UnitCollection"),
            FiUnitDefinition = Field(UnitSimType, "UnitDefinition"),
            FiUnitHitPoints = Field(UnitSimType, "HitPoints"),
            FiUnitTrespassingDamageRatio = Field(UnitSimType, "TrespassingDamageRatio"),
            FiUnitLostAtSeaDamageRatio = Field(UnitSimType, "LostAtSeaDamageRatio"),
            FiUnitSpyHuntDamageRatio = Field(UnitSimType, "SpyHuntDamageRatio"),
            FiUnitMoneyGainFromDisband = Field(UnitSimType, "MoneyGainFromDisband"),
            FiUnitTagAsAbilities = Field(UnitSimType, "TagAsAbilities"),
            FiDodTrespassingStatus = Field(DeptDefenseType, "TrespassingStatus"),
            FiDodLostAtSeaStatus = Field(DeptDefenseType, "LostAtSeaStatus"), FiDodPatrollingStatus = Field(DeptDefenseType, "PatrollingStatus");

        private static readonly PropertyInfo PiDistrictEmpire = DistrictSimType != null ? AccessTools.Property(DistrictSimType, "Empire") : null,
            PiUnitColEmpireEntity = FiUnitColEmpireRef != null ? FiUnitColEmpireRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance) : null,
            PiArmyEmpireIndex = ArmySimType != null ? AccessTools.Property(ArmySimType, "EmpireIndex") : null,
            PiSquadronEmpireIndex = SquadronSimType != null ? AccessTools.Property(SquadronSimType, "EmpireIndex") : null,
            PiUnitCollectionEntity = FiUnitCollectionRef != null ? FiUnitCollectionRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance) : null;

        private static readonly MethodInfo MiSimEntityHasStatus = SimEntityType != null ? AccessTools.Method(SimEntityType, "HasStatus", new[] { typeof(StaticString) }) : null,
            MiDodIsTakingSpyHuntDamage = (DeptDefenseType != null && UnitSimType != null) ? AccessTools.Method(DeptDefenseType, "IsUnitTakingDamageFromSpyHunt", new[] { UnitSimType }) : null,
            MiIsCollectionInvisible = (StealthAncillaryType != null && UnitCollectionSimType != null && MajorEmpType != null)
                ? AccessTools.Method(StealthAncillaryType, "IsCollectionInvisible", new[] { UnitCollectionSimType, MajorEmpType })
                : null,
            MiDeptIndFillResourceAccessInfo = (DeptIndustryType != null && MajorEmpType != null)
                ? AccessTools.Method(DeptIndustryType, "FillResourceAccessInfoFor", new[] { typeof(ConstructibleDefinition), MajorEmpType, typeof(ResourceAccessInfo[]).MakeByRefType() })
                : null;

        private static readonly Func<object, SimulationEntityGUID> FastReadSimEntityGuid = CompileFieldGetter<SimulationEntityGUID>(FiSimEntityGuid);
        private static readonly Func<object, int> FastReadSimEntityStatusColIndex = CompileFieldGetter<int>(FiSimEntityStatusColIndex),
            FastReadEmpireIndex = CompileFieldGetter<int>(FiEmpireIndex),
            FastReadDistrictPoolIndex = CompileFieldGetter<int>(FiDistrictPoolIndex),
            FastReadUnitColPoolIndex = CompileFieldGetter<int>(FiUnitColPoolIndex);
        private static readonly Func<object, WorldPosition> FastReadDistrictWorldPos = CompileFieldGetter<WorldPosition>(FiDistrictWorldPos);
        private static readonly Func<object, bool> FastReadDistrictIsHolySite = CompileFieldGetter<bool>(FiDistrictIsHolySite);
        private static readonly Func<object, DistrictStatus> FastReadDistrictStatus = CompileFieldGetter<DistrictStatus>(FiDistrictStatus);
        private static readonly Func<object, DistrictInactiveFlags> FastReadDistrictInactiveFlags = CompileFieldGetter<DistrictInactiveFlags>(FiDistrictInactiveFlags);
        private static readonly Func<object, FixedPoint> FastReadDistrictFortHealth = CompileFixedPointGetter(FiDistrictFortHealthRatio),
            FastReadDistrictFortBonus = CompileFixedPointGetter(FiDistrictFortBonus),
            FastReadDistrictAntiAir = CompileFixedPointGetter(FiDistrictAntiAir),
            FastReadDistrictBombardMult = CompileFixedPointGetter(FiDistrictBombardMult),
            FastReadUnitHitPoints = CompileFixedPointGetter(FiUnitHitPoints),
            FastReadUnitTrespassDmg = CompileFixedPointGetter(FiUnitTrespassingDamageRatio),
            FastReadUnitLostAtSeaDmg = CompileFixedPointGetter(FiUnitLostAtSeaDamageRatio),
            FastReadUnitSpyHuntDmg = CompileFixedPointGetter(FiUnitSpyHuntDamageRatio),
            FastReadUnitDisbandMoney = CompileFixedPointGetter(FiUnitMoneyGainFromDisband);

        internal static LateWarTelemetryDto Extract(int viewerIndex)
        {
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;
            if (gameSnap?.MajorEmpires == null || worldSnap == null) return null;

            AIEmpire me = null;
            for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
            {
                var candidate = gameSnap.MajorEmpires[i];
                if (candidate != null && candidate.EmpireIndex == viewerIndex) { me = candidate; break; }
            }
            return Extract(viewerIndex, me, gameSnap, worldSnap, UISnapshots.GameSnapshot?.PresentationData);
        }

        internal static LateWarTelemetryDto Extract(
            int viewerIndex,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap,
            UIGameData uiGameData, LateMapVisibility scope = null, HashSet<ulong> ownActivePatrols = null)
        {
            if (viewerIndex < 0 || viewerIndex >= sizeof(int) * 8 ||
                me == null || gameSnap == null || worldSnap == null ||
                me.EmpireIndex != viewerIndex ||
                gameSnap.Empires == null || viewerIndex >= gameSnap.Empires.Length ||
                !(gameSnap.Empires[viewerIndex] is AIEmpire seat) ||
                seat.EmpireIndex != viewerIndex ||
                seat.EmpireBits != me.EmpireBits ||
                unchecked((uint)seat.EmpireBits) != (1u << viewerIndex))
            {
                return null;
            }

            object simMe = SandboxAccess.TryGetSimMajorEmpire(viewerIndex);
            if (simMe != null && ReadEmpireIndex(simMe) != viewerIndex)
                simMe = null;

            int worldSize = worldSnap.Tiles != null ? worldSnap.Tiles.Length : 0;
            HashSet<int> knownOtherMajors = BuildKnownOtherMajors(viewerIndex, me);
            EntityMaps maps = GetOrBuildLiveEntityMaps(gameSnap.SandboxFrame, SnapshotSyncHook.CurrentRulesLoadId);

            var dto = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = viewerIndex,
                Turn = gameSnap.Turn >= 0 ? (int?)gameSnap.Turn : null,
                SandboxFrame = gameSnap.SandboxFrame >= 0 ? (int?)gameSnap.SandboxFrame : null
            };

            dto.EmpireOccupiedCityTerritoryCountExact = RunSafe(() => ReadFieldExact(simMe, FiEmpireOccupiedCityTerritoryCount));
            dto.OwnArmyStatuses = RunSafe(() => ExtractOwnEntityStatuses(viewerIndex, me, uiGameData, maps));
            dto.TerritoryAirPatrols = RunSafe(() => ExtractTerritoryAirPatrols(viewerIndex, simMe, gameSnap, worldSnap, uiGameData, worldSize, scope, ownActivePatrols));
            dto.DistrictCombatDetails = RunSafe(() => ExtractDistrictCombatDetails(viewerIndex, gameSnap, uiGameData, worldSize, maps, scope));
            dto.OwnAirInfrastructure = RunSafe(() => ExtractOwnAirInfrastructure(viewerIndex, me, simMe, uiGameData));
            dto.OwnUnitAttritionDetails = RunSafe(() => ExtractOwnUnitAttritionDetails(viewerIndex, me, simMe, uiGameData, maps));
            dto.OwnArmyStealthDetails = RunSafe(() => ExtractOwnArmyStealthDetails(viewerIndex, uiGameData, worldSize, gameSnap, maps, scope));
            dto.OwnSettlementSurveillance = RunSafe(() => ExtractOwnSettlementSurveillance(viewerIndex, me, gameSnap, uiGameData, maps));
            dto.OwnStealthIntelSightings = RunSafe(() => ExtractOwnStealthIntelSightings(me, worldSnap, worldSize, knownOtherMajors));
            dto.OwnAgentCap = RunSafe(() => ExtractOwnAgentCap(simMe));
            dto.DiplomaticExhaustionAndLogs = RunSafe(() => ExtractDiplomaticExhaustionAndLogs(viewerIndex, me, gameSnap, knownOtherMajors));

            return dto;
        }

        private struct EntityMaps
        {
            public bool Ready;
            public Dictionary<ulong, object> Districts;
            public Dictionary<ulong, object> Units;
            public Dictionary<ulong, object> Armies;
            public Dictionary<ulong, object> Squadrons;
            public Dictionary<ulong, object> Settlements;
        }

        private static EntityMaps BuildLiveEntityMaps()
        {
            var maps = new EntityMaps
            {
                Districts = new Dictionary<ulong, object>(256),
                Units = new Dictionary<ulong, object>(128),
                Armies = new Dictionary<ulong, object>(64),
                Squadrons = new Dictionary<ulong, object>(32),
                Settlements = new Dictionary<ulong, object>(64)
            };
            if (FiSandboxSimEntityRepo == null || FiRepoEntitiesByGuid == null) return maps;
            try
            {
                object repo = FiSandboxSimEntityRepo.GetValue(null);
                if (repo == null || !(FiRepoEntitiesByGuid.GetValue(repo) is IDictionary dict) || dict.Count == 0)
                    return maps;

                foreach (DictionaryEntry entry in dict)
                {
                    object entity = entry.Value;
                    if (entity == null || !(entry.Key is SimulationEntityGUID rawGuid)) continue;
                    ulong guid = (ulong)rawGuid;
                    if (guid == 0UL) continue;

                    Type et = entity.GetType();
                    if (et == DistrictSimType) maps.Districts[guid] = entity;
                    else if (et == UnitSimType) maps.Units[guid] = entity;
                    else if (et == ArmySimType) maps.Armies[guid] = entity;
                    else if (et == SquadronSimType) maps.Squadrons[guid] = entity;
                    else if (et == SettlementSimType) maps.Settlements[guid] = entity;
                }
                maps.Ready = true;
            }
            catch { maps.Ready = false; }
            return maps;
        }

        private static object LookupEntity(Dictionary<ulong, object> map, bool ready, ulong guid)
        {
            if (guid == 0UL) return null;
            return ready ? (map.TryGetValue(guid, out object found) ? found : null) : SandboxAccess.TryGetRawSimulationEntityObject(guid);
        }

        private static T RunSafe<T>(Func<T> reader)
        {
            try { return reader(); }
            catch { return default(T); }
        }

        private static HashSet<int> BuildKnownOtherMajors(int viewerIndex, AIEmpire me)
        {
            var known = new HashSet<int>();
            if (me?.EmbassiesByEmpireIndex == null) return known;
            for (int i = 0; i < me.EmbassiesByEmpireIndex.Length; i++)
            {
                var emb = me.EmbassiesByEmpireIndex[i];
                if (emb != null && DiplomaticViewerRules.BoundContact(
                    viewerIndex, i, emb.OwnerEmpireIndex, emb.OtherEmpireIndex, emb.IsKnown))
                    known.Add(i);
            }
            return known;
        }

        private static List<EntityActiveStatusesDto> ExtractOwnEntityStatuses(int viewerIndex, AIEmpire me, UIGameData uiGameData, EntityMaps maps)
        {
            var results = new List<EntityActiveStatusesDto>();
            var seen = new HashSet<ulong>();
            var statusTitleCache = new Dictionary<string, string>(StringComparer.Ordinal);
            IDatabase<StatusDefinition> statusDb = null;
            IDatabase<UIMapper> uiMapperDb = null;
            try { statusDb = Databases.GetDatabase<StatusDefinition>(false); } catch { CaptureDiagnostics.Unavailable(); }
            try { uiMapperDb = Databases.GetDatabase<UIMapper>(false); } catch { CaptureDiagnostics.Unavailable(); }

            void TryAddEntityStatuses(ulong guid, object simEntity, string kind)
            {
                if (guid == 0UL || !seen.Add(guid)) return;
                int? statusColIdx = ReadFastInt(simEntity, FastReadSimEntityStatusColIndex, FiSimEntityStatusColIndex);
                if (statusColIdx.HasValue && statusColIdx.Value < 0) return;

                var statuses = SandboxAccess.ExtractActiveStatuses(guid);
                if (statuses != null && statuses.Count > 0)
                {
                    NormalizeActiveStatusNames(statuses, statusTitleCache, statusDb, uiMapperDb);
                    results.Add(new EntityActiveStatusesDto { EntityGuid = guid, EntityKind = kind, Statuses = statuses });
                }
            }

            if (me.Armies != null)
            {
                for (int i = 0; i < me.Armies.Length; i++)
                {
                    var army = me.Armies[i];
                    if (army == null || army.EmpireIndex != viewerIndex) continue;
                    ulong armyGuid = (ulong)army.SimulationEntityGUID;
                    if (armyGuid == 0UL) continue;

                    object simArmy = LookupEntity(maps.Armies, maps.Ready, armyGuid);
                    if (!VerifyOwnCollection(simArmy, armyGuid, viewerIndex, isSquadron: false)) continue;

                    TryAddEntityStatuses(armyGuid, simArmy, "Army");
                    foreach (var unit in ReadCollectionUnits(simArmy))
                    {
                        ulong unitGuid = ReadEntityGuid(unit);
                        if (unitGuid != 0UL) TryAddEntityStatuses(unitGuid, unit, "Unit");
                    }
                }
            }

            bool hasL1Sq = LateWarL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap);
            var uiSqPool = !hasL1Sq && uiGameData != null ? uiGameData.SquadronInfo : default(ArrayWithFrame<SquadronInfo>);
            int sqCount = hasL1Sq ? l1SqCap : (uiSqPool.Data != null ? Math.Min(uiSqPool.Length, uiSqPool.Data.Length) : 0);
            for (int i = 0; i < sqCount; i++)
            {
                var sq = hasL1Sq ? l1SqPool[i] : uiSqPool[i];
                if (sq.PoolAllocationIndex != i || sq.SimulationEntityGUID == 0UL ||
                    sq.EmpireIndex != viewerIndex || sq.NumberOfUnits <= 0) continue;
                ulong sqGuid = sq.SimulationEntityGUID;
                object simSq = LookupEntity(maps.Squadrons, maps.Ready, sqGuid);
                if (!VerifyOwnCollection(simSq, sqGuid, viewerIndex, isSquadron: true)) continue;
                TryAddEntityStatuses(sqGuid, simSq, "Squadron");
                foreach (var unit in ReadCollectionUnits(simSq))
                {
                    ulong unitGuid = ReadEntityGuid(unit);
                    if (unitGuid != 0UL) TryAddEntityStatuses(unitGuid, unit, "Unit");
                }
            }

            bool hasL1Dist = LateWarL1Pools.TryGetDistrictInfoPool(out var l1DistPool, out int l1DistCap);
            var uiDistPool = !hasL1Dist && uiGameData != null ? uiGameData.DistrictInfo : default(ArrayWithFrame<DistrictInfo>);
            int distCount = hasL1Dist ? l1DistCap : (uiDistPool.Data != null ? Math.Min(uiDistPool.Length, uiDistPool.Data.Length) : 0);
            for (int i = 0; i < distCount; i++)
            {
                var di = hasL1Dist ? l1DistPool[i] : uiDistPool[i];
                if (di.PoolAllocationIndex != i || di.SimulationEntityGUID == 0UL || di.EmpireIndex != viewerIndex) continue;
                object simDist = LookupEntity(maps.Districts, maps.Ready, di.SimulationEntityGUID);
                if (!VerifyDistrictSlot(simDist, di.SimulationEntityGUID, i, di.TileIndex, viewerIndex)) continue;
                TryAddEntityStatuses(di.SimulationEntityGUID, simDist, "District");
            }

            return results;
        }

        private static void NormalizeActiveStatusNames(
            List<ActiveStatusDto> statuses,
            Dictionary<string, string> cache,
            IDatabase<StatusDefinition> statusDb,
            IDatabase<UIMapper> uiMapperDb)
        {
            for (int i = 0; i < statuses.Count; i++)
            {
                var st = statuses[i];
                if (st == null || string.IsNullOrWhiteSpace(st.DefinitionName)) continue;
                st.DefinitionName = st.DefinitionName.Trim();
                if (!string.IsNullOrWhiteSpace(st.State)) st.State = st.State.Trim();
                StatusDefinition statusDef = null;
                if (statusDb != null) statusDb.TryGetValue(new StaticString(st.DefinitionName), out statusDef);
                if (string.IsNullOrWhiteSpace(st.CategoryName) && statusDef != null && !StaticString.IsNullOrEmpty(statusDef.Category.ElementName))
                    st.CategoryName = statusDef.Category.ElementName.ToString();
                bool needsResolve = string.IsNullOrWhiteSpace(st.LocalizedName) ||
                                    string.Equals(st.LocalizedName, st.DefinitionName, StringComparison.Ordinal) ||
                                    st.LocalizedName.StartsWith("%", StringComparison.Ordinal);
                if (!needsResolve) continue;

                string cacheKey = string.IsNullOrEmpty(st.CategoryName) ? st.DefinitionName : (st.DefinitionName + "|" + st.CategoryName);
                if (!cache.TryGetValue(cacheKey, out string resolved))
                {
                    // Native StatusTooltipTarget::Refresh / StatusItem key UIMapper by StatusDefinition.Category.ElementName.
                    if (statusDef != null && !StaticString.IsNullOrEmpty(statusDef.Category.ElementName))
                        resolved = TryResolveStatusUiTitle(uiMapperDb, statusDef.Category.ElementName, st.DefinitionName);
                    if (resolved == null && !string.IsNullOrWhiteSpace(st.CategoryName))
                        resolved = TryResolveStatusUiTitle(uiMapperDb, new StaticString(st.CategoryName), st.DefinitionName);
                    if (resolved == null)
                        resolved = TryResolveStatusUiTitle(uiMapperDb, new StaticString(st.DefinitionName), st.DefinitionName);
                    if (resolved == null && statusDef != null && !StaticString.IsNullOrEmpty(statusDef.Descriptor.ElementName))
                        resolved = TryResolveStatusUiTitle(uiMapperDb, statusDef.Descriptor.ElementName, st.DefinitionName);
                    resolved = resolved ?? st.DefinitionName;
                    cache[cacheKey] = resolved;
                }
                st.LocalizedName = resolved;
            }
        }

        private static string TryResolveStatusUiTitle(IDatabase<UIMapper> uiMapperDb, StaticString key, string defName)
        {
            if (StaticString.IsNullOrEmpty(key)) return null;
            string keyStr = key.ToString();
            if (uiMapperDb != null && uiMapperDb.TryGetValue(key, out UIMapper mapper) &&
                mapper != null && !string.IsNullOrWhiteSpace(mapper.Title))
            {
                string title = LocalizationResolver.LocalizeKey(mapper.Title, string.Empty);
                if (!string.IsNullOrWhiteSpace(title) && !title.StartsWith("%", StringComparison.Ordinal)) return title.Trim();
            }
            string loc = LocalizationResolver.Localize(key);
            if (!string.IsNullOrWhiteSpace(loc) && !loc.StartsWith("%", StringComparison.Ordinal) &&
                !string.Equals(loc, keyStr, StringComparison.Ordinal) && !string.Equals(loc, defName, StringComparison.Ordinal))
                return loc.Trim();
            string titleKey = LocalizationResolver.LocalizeKey("%" + keyStr + "Title", string.Empty);
            return !string.IsNullOrWhiteSpace(titleKey) && !titleKey.StartsWith("%", StringComparison.Ordinal) ? titleKey.Trim() : null;
        }

        private static List<TerritoryAirPatrolDto> ExtractTerritoryAirPatrols(int viewerIndex, object simMe, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, UIGameData uiGameData, int worldSize, LateMapVisibility scope, HashSet<ulong> ownActivePatrols = null)
        {
            if (FiSandboxWorld == null || FiWorldTerritories == null || FiTerritoryPatrollingUnits == null) return null;
            object simWorld = FiSandboxWorld.GetValue(null);
            Array territories = simWorld != null ? FiWorldTerritories.GetValue(simWorld) as Array : null;
            if (territories == null) return null;

            bool scopeMatched = scope != null && scope.Matches(viewerIndex, gameSnap.Turn, gameSnap.SandboxFrame);
            HashSet<int> fullyLiveTerritories = BuildFullyLiveVisibleTerritories(viewerIndex, gameSnap, worldSnap, worldSize, scopeMatched ? scope : null);
            Dictionary<ulong, bool> livePatrol = BuildLiveUnitPatrolMap(uiGameData);
            StaticString patrolStatus = default(StaticString);
            if (FiDodPatrollingStatus != null) { try { if (FiDodPatrollingStatus.GetValue(null) is StaticString ps) patrolStatus = ps; } catch { CaptureDiagnostics.Unavailable(); } }
            var results = new List<TerritoryAirPatrolDto>();
            for (int t = 0; t < territories.Length; t++)
            {
                object terr = territories.GetValue(t);
                if (terr == null || (FiTerritoryIndex != null && (!(FiTerritoryIndex.GetValue(terr) is int terrIdx) || terrIdx != t))) continue;
                if (scopeMatched && !scope.ExploredTerritory(t)) continue;
                var patrollingUnits = SandboxAccess.ReadReferenceCollection(FiTerritoryPatrollingUnits.GetValue(terr));
                if (patrollingUnits.Count == 0) continue;

                // Strictly gate foreign patrol visibility to fully live-visible territories OR patrollers
                // whose actual WorldPosition tile is live-visible (never merely AdminCenterTileIndex).
                bool territoryFullyLive = fullyLiveTerritories.Contains(t);

                var ownGuids = new List<ulong>();
                var seenUnits = new HashSet<ulong>();
                int visibleForeignCount = 0;
                for (int u = 0; u < patrollingUnits.Count; u++)
                {
                    object unit = patrollingUnits[u];
                    if (unit == null) continue;
                    ulong unitGuid = ReadEntityGuid(unit);
                    if (unitGuid == 0UL || !seenUnits.Add(unitGuid)) continue;
                    object col = ReadUnitCollection(unit);
                    int? ownerEmpire = ReadCollectionOwnerEmpireIndex(col);
                    if (ownerEmpire == viewerIndex) { if ((ownActivePatrols == null || ownActivePatrols.Contains(unitGuid)) && IsUnitActivePatrol(unit, unitGuid, livePatrol, patrolStatus)) ownGuids.Add(unitGuid); }
                    else if (ownerEmpire.HasValue)
                    {
                        bool canObservePatroller = territoryFullyLive ||
                            IsForeignPatrolCollectionTileVisible(col, t, worldSnap, worldSize, gameSnap, viewerIndex, scopeMatched ? scope : null);
                        if (CombatPreviewChecks.ShouldCountForeignAirPatroller(canObservePatroller, ReadForeignCollectionInvisible(col, simMe)) && IsUnitActivePatrol(unit, unitGuid, livePatrol, patrolStatus))
                            visibleForeignCount++;
                    }
                }

                bool exposeForeignCount = territoryFullyLive || visibleForeignCount > 0;
                if (ownGuids.Count == 0 && visibleForeignCount == 0) continue;
                if (ownGuids.Count > 1) ownGuids.Sort();
                results.Add(new TerritoryAirPatrolDto { TerritoryIndex = t, OwnPatrollingUnitGuids = ownGuids, ForeignPatrollingUnitCount = exposeForeignCount ? (int?)visibleForeignCount : null, PatrollingUnitCount = exposeForeignCount ? (int?)(ownGuids.Count + visibleForeignCount) : null });
            }
            return results;
        }
        private static Dictionary<ulong, bool> BuildLiveUnitPatrolMap(UIGameData uiGameData)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool hasL1 = MilitaryL1Pools.TryGetSquadronUnitInfoPool(out var l1Pool, out int l1Cap);
                int frame = hasL1 ? l1Pool.Frame : -1;
                var uiPool = !hasL1 && uiGameData != null ? uiGameData.SquadronUnitInfo : default(ArrayWithFrame<SquadronUnitInfo>);
                int count = hasL1 ? l1Cap : (uiPool.Data != null ? Math.Min(uiPool.Length, uiPool.Data.Length) : 0);
                var map = new Dictionary<ulong, bool>();
                for (int i = 0; i < count; i++) { var su = hasL1 ? l1Pool[i] : uiPool[i]; ulong uid = (ulong)su.UnitGUID; if (su.PoolAllocationIndex == i && !su.DuplicateInfo && uid != 0UL && (ulong)su.UnitInfo.SimulationEntityGUID == uid) { bool active = su.UnitState == SquadronState.Patrolling; map[uid] = map.TryGetValue(uid, out bool prev) ? (prev && active) : active; } }
                if (!hasL1 || l1Pool.Frame == frame) return map;
            }
            return null;
        }
        private static bool IsUnitActivePatrol(object unit, ulong guid, Dictionary<ulong, bool> livePatrol, StaticString patrolStatus)
        {
            if (livePatrol == null || (livePatrol.TryGetValue(guid, out bool live) && !live)) return false;
            if (MiSimEntityHasStatus == null || StaticString.IsNullOrEmpty(patrolStatus)) return true;
            try { return !(MiSimEntityHasStatus.Invoke(unit, new object[] { patrolStatus }) is bool has) || has; } catch { CaptureDiagnostics.Unavailable(); return livePatrol.TryGetValue(guid, out bool known) && known; }
        }

        private static bool IsForeignPatrolCollectionTileVisible(object col, int territoryIndex, AIWorldSnapshot worldSnap, int worldSize, AIGameSnapshot gameSnap, int viewerIndex, LateMapVisibility scope)
        {
            if (col == null || FiUnitColWorldPos == null || gameSnap == null) return false;
            try
            {
                if (!(FiUnitColWorldPos.GetValue(col) is WorldPosition pos) || !pos.IsWorldPositionValid()) return false;
                int tile = pos.ToTileIndex();
                if (tile < 0 || tile >= worldSize || !gameSnap.IsPositionExploredFor(tile, viewerIndex) || !gameSnap.IsPositionVisibleFor(tile, viewerIndex)) return false;
                if (worldSnap?.TileInfo != null && tile < worldSnap.TileInfo.Length && worldSnap.TileInfo[tile].TerritoryIndex != territoryIndex) return false;
                return scope == null || scope.Live(tile);
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static object ReadUnitCollection(object simUnit)
        {
            if (simUnit == null || FiUnitCollectionRef == null || PiUnitCollectionEntity == null) return null;
            try { object r = FiUnitCollectionRef.GetValue(simUnit); return r != null ? PiUnitCollectionEntity.GetValue(r, null) : null; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static int? ReadCollectionOwnerEmpireIndex(object col)
        {
            if (col == null || FiUnitColEmpireRef == null || PiUnitColEmpireEntity == null) return null;
            try { object r = FiUnitColEmpireRef.GetValue(col); return r != null ? ReadEmpireIndex(PiUnitColEmpireEntity.GetValue(r, null)) : null; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? ReadForeignCollectionInvisible(object col, object simMe)
        {
            if (col == null || simMe == null || UnitCollectionSimType == null ||
                !UnitCollectionSimType.IsInstanceOfType(col) || MiIsCollectionInvisible == null)
                return null;
            try
            {
                return MiIsCollectionInvisible.Invoke(null, new[] { col, simMe }) as bool?;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static List<DistrictCombatDetailDto> ExtractDistrictCombatDetails(int viewerIndex, AIGameSnapshot gameSnap, UIGameData uiGameData, int worldSize, EntityMaps maps, LateMapVisibility scope)
        {
            if (scope?.Matches(viewerIndex, gameSnap.Turn, gameSnap.SandboxFrame) != true) return null;
            bool hasL1Dist = LateWarL1Pools.TryGetDistrictInfoMapAndPool(out int[] l1DistMap, out var l1DistPool, out int l1DistCap);
            var uiDistPool = !hasL1Dist && uiGameData != null ? uiGameData.DistrictInfo : default(ArrayWithFrame<DistrictInfo>);
            if (!hasL1Dist && uiDistPool.Data == null) return null;
            var results = new List<DistrictCombatDetailDto>();
            int count = hasL1Dist ? l1DistCap : Math.Min(uiDistPool.Length, uiDistPool.Data.Length);

            for (int i = 0; i < count; i++)
            {
                var di = hasL1Dist ? l1DistPool[i] : uiDistPool[i];
                if (di.PoolAllocationIndex != i || di.SimulationEntityGUID == 0UL || di.TileIndex < 0 || di.TileIndex >= worldSize) continue;
                bool isOwn = di.EmpireIndex == viewerIndex;
                if (!isOwn && (!gameSnap.IsPositionExploredFor(di.TileIndex, viewerIndex) || !gameSnap.IsPositionVisibleFor(di.TileIndex, viewerIndex)))
                    continue;
                if (!scope.District(di.TileIndex, di.SimulationEntityGUID, isOwn, di.SettlementSimulationEntityGUID, out var city)) continue;
                if (!isOwn)
                {
                    var shown = ForeignDistrictCard(hasL1Dist, l1DistMap, l1DistPool, l1DistCap, uiGameData, di, scope, city);
                    if (shown != null) results.Add(shown);
                    continue;
                }
                object simDist = LookupEntity(maps.Districts, maps.Ready, di.SimulationEntityGUID);
                bool verifiedSim = VerifyDistrictSlot(simDist, di.SimulationEntityGUID, i, di.TileIndex, di.EmpireIndex);

                decimal? fortHealthExact = verifiedSim ? ReadFastExact(simDist, FastReadDistrictFortHealth, FiDistrictFortHealthRatio) : null;
                decimal? fortBonusExact = verifiedSim ? ReadFastExact(simDist, FastReadDistrictFortBonus, FiDistrictFortBonus) : null;
                if (!fortBonusExact.HasValue) fortBonusExact = NativeValue.Exact(di.FortificationBonus);
                decimal? antiAirExact = verifiedSim ? ReadFastExact(simDist, FastReadDistrictAntiAir, FiDistrictAntiAir) : null;
                decimal? bombardMultExact = verifiedSim ? ReadFastExact(simDist, FastReadDistrictBombardMult, FiDistrictBombardMult) : null;
                bool? isHolySite = verifiedSim ? ReadFastBool(simDist, FastReadDistrictIsHolySite, FiDistrictIsHolySite) : null;
                bool? hasAirport = ReadDistrictHasAirport(verifiedSim ? simDist : null, di.DistrictDefinitionName);
                DistrictStatus distStatus = di.DistrictStatus;
                DistrictInactiveFlags inactiveFlags = di.InactiveFlags;
                if (verifiedSim)
                {
                    try { if (FastReadDistrictStatus != null) distStatus = FastReadDistrictStatus(simDist); else if (FiDistrictStatus?.GetValue(simDist) is DistrictStatus st) distStatus = st; } catch { CaptureDiagnostics.Unavailable(); }
                    try { if (FastReadDistrictInactiveFlags != null) inactiveFlags = FastReadDistrictInactiveFlags(simDist); else if (FiDistrictInactiveFlags?.GetValue(simDist) is DistrictInactiveFlags inf) inactiveFlags = inf; } catch { CaptureDiagnostics.Unavailable(); }
                }
                bool isDisruptedOrDamaged = di.DistrictType == DistrictTypes.Extension && (distStatus != DistrictStatus.None || inactiveFlags != DistrictInactiveFlags.None);

                bool isRelevant =
                    (fortBonusExact.HasValue && fortBonusExact.Value > 0m) ||
                    (fortHealthExact.HasValue && fortHealthExact.Value > 0m && fortHealthExact.Value < 1m) ||
                    (antiAirExact.HasValue && antiAirExact.Value > 0m) ||
                    di.TrainStation || di.AllowShipping || hasAirport == true || isHolySite == true || isDisruptedOrDamaged;
                if (!isRelevant) continue;

                results.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = city,
                    DistrictGuid = di.SimulationEntityGUID,
                    TileIndex = di.TileIndex,
                    FortificationHealthRatioExact = fortHealthExact,
                    FortificationBonusExact = fortBonusExact,
                    AntiAirCombatStrengthExact = antiAirExact,
                    BombardmentDamageMultiplierExact = bombardMultExact,
                    HasTrainStation = di.TrainStation,
                    AllowsShipping = di.AllowShipping,
                    HasAirport = hasAirport,
                    IsHolySite = isHolySite,
                    IsOwnedByViewer = isOwn,
                    DistrictStatus = NativeFlags.Describe(distStatus),
                    InactiveFlags = NativeFlags.Describe(inactiveFlags)
                });
            }
            return results;
        }

        private static OwnAirInfrastructureDto ExtractOwnAirInfrastructure(int viewerIndex, AIEmpire me, object simMe, UIGameData uiGameData)
        {
            bool hasL1Airport = LateWarL1Pools.TryReadUseAirportResourceAccess(simMe, viewerIndex, out ResourceAccessInfo[] airportAccess);
            if (!hasL1Airport)
            {
                EmpireInfo? empInfo = CompleteHumanStateExtractor.TryGetEmpireInfo(uiGameData, viewerIndex);
                airportAccess = empInfo.HasValue ? empInfo.Value.UseAirportResourceAccess : null;
            }
            return new OwnAirInfrastructureDto
            {
                AirFieldsInProgressCount = me.AirFieldsInProgress != null ? (int?)me.AirFieldsInProgress.Count : null,
                AirFieldsInProgressTileIndices = me.AirFieldsInProgress != null ? new List<int>(me.AirFieldsInProgress) : null,
                UseAirportResourceAccess = MapResourceAccessArray(airportAccess)
            };
        }

        private static List<UnitAttritionDetailDto> ExtractOwnUnitAttritionDetails(int viewerIndex, AIEmpire me, object simMe, UIGameData uiGameData, EntityMaps maps)
        {
            var results = new List<UnitAttritionDetailDto>();
            var seenUnits = new HashSet<ulong>();
            var healAccessCache = new Dictionary<object, List<ResourceAccessDetailDto>>();

            void CollectUnitsFromCollection(ulong collectionGuid, object simCollection)
            {
                foreach (var unit in ReadCollectionUnits(simCollection))
                {
                    ulong unitGuid = ReadEntityGuid(unit);
                    if (unitGuid == 0UL || !seenUnits.Add(unitGuid)) continue;
                    results.Add(BuildUnitAttritionDetail(unit, unitGuid, collectionGuid, simMe, healAccessCache));
                }
            }

            if (me.Armies != null)
            {
                for (int i = 0; i < me.Armies.Length; i++)
                {
                    var army = me.Armies[i];
                    if (army == null || army.EmpireIndex != viewerIndex) continue;
                    ulong armyGuid = (ulong)army.SimulationEntityGUID;
                    if (armyGuid == 0UL) continue;

                    object simArmy = LookupEntity(maps.Armies, maps.Ready, armyGuid);
                    if (!VerifyOwnCollection(simArmy, armyGuid, viewerIndex, isSquadron: false)) continue;
                    CollectUnitsFromCollection(armyGuid, simArmy);
                }
            }

            bool hasL1Sq = LateWarL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap);
            var uiSqPool = !hasL1Sq && uiGameData != null ? uiGameData.SquadronInfo : default(ArrayWithFrame<SquadronInfo>);
            int sqCount = hasL1Sq ? l1SqCap : (uiSqPool.Data != null ? Math.Min(uiSqPool.Length, uiSqPool.Data.Length) : 0);
            for (int i = 0; i < sqCount; i++)
            {
                var sq = hasL1Sq ? l1SqPool[i] : uiSqPool[i];
                if (sq.PoolAllocationIndex != i || sq.SimulationEntityGUID == 0UL ||
                    sq.EmpireIndex != viewerIndex || sq.NumberOfUnits <= 0) continue;
                object simSq = LookupEntity(maps.Squadrons, maps.Ready, sq.SimulationEntityGUID);
                if (!VerifyOwnCollection(simSq, sq.SimulationEntityGUID, viewerIndex, isSquadron: true)) continue;
                CollectUnitsFromCollection(sq.SimulationEntityGUID, simSq);
            }

            return results;
        }

        private static UnitAttritionDetailDto BuildUnitAttritionDetail(
            object simUnit,
            ulong unitGuid,
            ulong ownerCollectionGuid,
            object simMe,
            Dictionary<object, List<ResourceAccessDetailDto>> healAccessCache)
        {
            int? statusColIdx = ReadFastInt(simUnit, FastReadSimEntityStatusColIndex, FiSimEntityStatusColIndex);
            bool hasNoStatuses = statusColIdx.HasValue && statusColIdx.Value < 0;

            bool? hasTrespassing = hasNoStatuses
                ? (FiDodTrespassingStatus != null && MiSimEntityHasStatus != null ? (bool?)false : null)
                : ReadUnitHasStatus(simUnit, FiDodTrespassingStatus);
            bool? hasLostAtSea = hasNoStatuses
                ? (FiDodLostAtSeaStatus != null && MiSimEntityHasStatus != null ? (bool?)false : null)
                : ReadUnitHasStatus(simUnit, FiDodLostAtSeaStatus);
            bool? takingSpyHunt = hasNoStatuses
                ? (MiDodIsTakingSpyHuntDamage != null ? (bool?)false : null)
                : ReadIsTakingSpyHuntDamage(simUnit);

            decimal? trespassingDamage = hasTrespassing == true
                ? ReadFastExact(simUnit, FastReadUnitTrespassDmg, FiUnitTrespassingDamageRatio)
                : (hasTrespassing == false ? (decimal?)0m : null);
            decimal? lostAtSeaDamage = hasLostAtSea == true
                ? ReadFastExact(simUnit, FastReadUnitLostAtSeaDmg, FiUnitLostAtSeaDamageRatio)
                : (hasLostAtSea == false ? (decimal?)0m : null);
            decimal? spyHuntDamage = takingSpyHunt == true
                ? ReadFastExact(simUnit, FastReadUnitSpyHuntDmg, FiUnitSpyHuntDamageRatio)
                : (takingSpyHunt == false ? (decimal?)0m : null);

            bool? isStealthForBattle = null;
            try
            {
                if (FiUnitTagAsAbilities?.GetValue(simUnit) is bool[] tags)
                    isStealthForBattle = CombatPreviewChecks.UnitIsStealthForBattle(tags);
            }
            catch { isStealthForBattle = null; }

            List<ResourceAccessDetailDto> healAccess = null;
            if (simMe != null && MiDeptIndFillResourceAccessInfo != null)
            {
                try
                {
                    var unitDef = FiUnitDefinition != null ? FiUnitDefinition.GetValue(simUnit) as ConstructibleDefinition : null;
                    if (unitDef != null && healAccessCache.TryGetValue(unitDef, out var cachedAccess))
                        healAccess = cachedAccess != null ? new List<ResourceAccessDetailDto>(cachedAccess) : null;
                    else if (unitDef != null)
                    {
                        // Strictly read-only: avoids UnitHelper.FillHealUnitCost -> DepartmentOfTheTreasury.GetHealCost
                        // static healCostRpnVariables mutation on off-sync threads.
                        object[] args = { unitDef, simMe, null };
                        MiDeptIndFillResourceAccessInfo.Invoke(null, args);
                        healAccess = MapResourceAccessArray(args[2] as ResourceAccessInfo[]);
                        healAccessCache[unitDef] = healAccess != null ? new List<ResourceAccessDetailDto>(healAccess) : null;
                    }
                }
                catch { healAccess = null; }
            }

            return new UnitAttritionDetailDto
            {
                UnitGuid = unitGuid,
                OwnerCollectionGuid = ownerCollectionGuid,
                HitpointsExact = ReadFastExact(simUnit, FastReadUnitHitPoints, FiUnitHitPoints),
                TrespassingDamageExact = trespassingDamage,
                LostAtSeaDamageExact = lostAtSeaDamage,
                SpyHuntDamageExact = spyHuntDamage,
                MoneyOnDisbandExact = ReadFastExact(simUnit, FastReadUnitDisbandMoney, FiUnitMoneyGainFromDisband),
                IsStealthForBattle = isStealthForBattle,
                HealResourceAccess = healAccess
            };
        }

        private static List<ArmyStealthDetailDto> ExtractOwnArmyStealthDetails(int viewerIndex, UIGameData uiGameData, int worldSize, AIGameSnapshot gameSnap, EntityMaps maps, LateMapVisibility scope)
        {
            bool hasL1Army = LateWarL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap);
            var uiArmyPool = !hasL1Army && uiGameData != null ? uiGameData.ArmyInfo : default(ArrayWithFrame<ArmyInfo>);
            if (!hasL1Army && uiArmyPool.Data == null) return null;

            bool hasL1Path = LateWarL1Pools.TryGetArmyPathNodesPool(out var l1PathPool, out int l1PathCap);
            var uiPathPool = !hasL1Path && uiGameData != null ? uiGameData.ArmyPathNode : default(ArrayWithFrame<ArmyPathNode>);
            int pathLen = hasL1Path ? l1PathCap : (uiPathPool.Data != null ? Math.Min(uiPathPool.Length, uiPathPool.Data.Length) : 0);

            var results = new List<ArmyStealthDetailDto>();
            int count = hasL1Army ? l1ArmyCap : Math.Min(uiArmyPool.Length, uiArmyPool.Data.Length);

            for (int i = 0; i < count; i++)
            {
                var ai = hasL1Army ? l1ArmyPool[i] : uiArmyPool[i];
                if (ai.PoolAllocationIndex != i || ai.SimulationEntityGUID == 0UL || ai.EmpireIndex != viewerIndex)
                    continue;

                object simArmy = LookupEntity(maps.Armies, maps.Ready, ai.SimulationEntityGUID);
                if (!VerifyOwnCollection(simArmy, ai.SimulationEntityGUID, viewerIndex, isSquadron: false, expectedSlot: i))
                    continue;

                results.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = ai.SimulationEntityGUID,
                    UncoveredCauseFlags = NativeFlags.Describe(ai.StealthUnitCollectionUncoveredCauseFailureFlags),
                    IsWatchingCity = ai.IsWatchingCity,
                    IsDecoy = ai.IsDecoy,
                    IsTrespassingFatal = ai.IsTrespassingFatal,
                    SpyHuntedDamageRatioExact = NativeValue.Exact(ai.SpyHuntedDamageRatio),
                    IsSpyHuntedFatal = ai.IsSpyHuntedFatal,
                    // ArmyPin also tests only the viewer bit, never the identities of trackers.
                    QueuedPathTileIndices = ReadArmyQueuedPathTiles(ai, hasL1Path, l1PathPool, uiPathPool, pathLen, worldSize, gameSnap, viewerIndex, scope)
                });
            }

            return results;
        }

        private static List<int> ReadArmyQueuedPathTiles(ArmyInfo ai, bool hasL1Path, PoolAllocator<ArmyPathNode> l1PathPool, ArrayWithFrame<ArmyPathNode> uiPathPool, int pathLen, int worldSize, AIGameSnapshot gameSnap, int viewerIndex, LateMapVisibility scope)
        {
            if (scope?.Matches(viewerIndex, gameSnap.Turn, gameSnap.SandboxFrame) != true || (!hasL1Path && uiPathPool.Data == null) || pathLen <= 0) return null;
            var tiles = new List<int>();
            int nodeIdx = ai.ArmyPathNodeCurrentIndex;
            if (nodeIdx < 0) return tiles;

            var visited = new HashSet<int>();
            while (nodeIdx >= 0)
            {
                // Never join two visible route segments across fog or a stale pool slot.
                if (nodeIdx >= pathLen || !visited.Add(nodeIdx)) return null;
                var node = hasL1Path ? l1PathPool[nodeIdx] : uiPathPool[nodeIdx];
                if (node.PoolAllocationIndex != nodeIdx || (ulong)node.ArmyGUID != ai.SimulationEntityGUID) return null;
                if (node.ArmyPathNodeStatus == ArmyPathNodeStatus.Active)
                {
                    int tile=node.TileIndex;
                    if (!scope.Live(tile) || tile<0 || tile>=worldSize || gameSnap.VisibilityMap==null || gameSnap.ExplorationMap==null ||
                        tile>=gameSnap.VisibilityMap.Length || tile>=gameSnap.ExplorationMap.Length ||
                        !gameSnap.IsPositionExploredFor(tile,viewerIndex) || !gameSnap.IsPositionVisibleFor(tile,viewerIndex)) return null;
                    tiles.Add(tile);
                }
                nodeIdx = node.NextPathNodeIndex;
            }
            return tiles;
        }

        private static bool VerifyOwnCollection(object simObj, ulong expectedGuid, int viewerIndex, bool isSquadron, int? expectedSlot = null)
        {
            if (simObj == null || ReadEntityGuid(simObj) != expectedGuid) return false;
            Type expectedType = isSquadron ? SquadronSimType : ArmySimType;
            if (expectedType == null || !expectedType.IsInstanceOfType(simObj)) return false;
            int? slot = ReadFastInt(simObj, FastReadUnitColPoolIndex, FiUnitColPoolIndex);
            if (!slot.HasValue || slot.Value < 0 || (expectedSlot.HasValue && slot.Value != expectedSlot.Value)) return false;
            PropertyInfo piOwner = isSquadron ? PiSquadronEmpireIndex : PiArmyEmpireIndex;
            return piOwner != null && piOwner.GetValue(simObj, null) is int owner && owner == viewerIndex;
        }

        private static bool VerifyDistrictSlot(object simDist, ulong expectedGuid, int expectedSlot, int expectedTile, int expectedEmpire)
        {
            if (simDist == null || DistrictSimType == null || !DistrictSimType.IsInstanceOfType(simDist)) return false;
            if (ReadEntityGuid(simDist) != expectedGuid) return false;
            int? slot = ReadFastInt(simDist, FastReadDistrictPoolIndex, FiDistrictPoolIndex);
            if (!slot.HasValue || slot.Value != expectedSlot) return false;
            WorldPosition wp;
            if (FastReadDistrictWorldPos != null) { try { wp = FastReadDistrictWorldPos(simDist); } catch { CaptureDiagnostics.Unavailable(); return false; } }
            else if (FiDistrictWorldPos != null && FiDistrictWorldPos.GetValue(simDist) is WorldPosition boxedWp) wp = boxedWp;
            else return false;
            if (!wp.IsWorldPositionValid() || wp.ToTileIndex() != expectedTile) return false;
            object ownerEmp = PiDistrictEmpire != null ? PiDistrictEmpire.GetValue(simDist, null) : null;
            return ReadEmpireIndex(ownerEmp) == expectedEmpire;
        }
    }
}
