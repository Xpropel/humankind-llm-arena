using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using UIMapper = Amplitude.UI.UIMapper;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Viewer-scoped extraction of late-game climate/timeline, cultural proximity, settlement
    /// culture/trade/pollution metrics, osmosis cooldowns, revolution/reformation details,
    /// religion propagation barriers, territory faith/pollution telemetry, national project
    /// live bonuses, and explored transit links.
    /// Zero implicit local-seat reads; all pool scans enforce PoolAllocationIndex == slot;
    /// all peer/territory/transit rows enforce KnowsMajor and viewer FoW guards.
    /// </summary>
    internal static partial class LateSocietyEconomyExtractor
    {
        private struct FastFp { public FieldInfo Fi; public Func<object, FixedPoint> Fn; }
        private struct FastInt { public FieldInfo Fi; public Func<object, int> Fn; }
        private struct RawTransitRow
        {
            public int LeftTerr, RightTerr, LeftTile, RightTile, ConnexionRaw;
            public AStarResults Path;
            public bool HasPath;
        }
        private delegate bool TryReadTransitRowDelegate(Array arr, int index, out RawTransitRow row);
        private struct TransitFields
        {
            public FieldInfo LeftTerr, RightTerr, LeftTile, RightTile, Connexion, Path;
            public TryReadTransitRowDelegate TryReadFast;
        }

        private static Type SimType(string name) => AccessTools.TypeByName("Amplitude.Mercury.Simulation." + name);
        private static FieldInfo Field(Type t, string name) => t != null ? AccessTools.Field(t, name) : null;
        private static MethodInfo Method(Type t, string name, Type[] args) => t != null ? AccessTools.Method(t, name, args) : null;
        private static FastFp Fp(Type t, string name) { var fi = Field(t, name); return new FastFp { Fi = fi, Fn = LateWarTelemetryExtractor.CompileFixedPointGetter(fi) }; }
        private static FastInt FInt(Type t, string name) { var fi = Field(t, name); return new FastInt { Fi = fi, Fn = LateWarTelemetryExtractor.CompileFieldGetter<int>(fi) }; }

        private static readonly Type
            TSandbox = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),
            TTimeline = SimType("Timeline"), TPollutionManager = SimType("PollutionManager"),
            TWorldAtmosphere = SimType("WorldAtmosphere"), TCultureManager = SimType("CultureManager"),
            TCooldownInfo = SimType("CooldownInfo"), TOsmosisCooldown = SimType("CulturalOsmosisCooldown"),
            TReligionManager = SimType("ReligionManager"), TTransitController = SimType("TransitController"),
            TTrainline = SimType("Trainline"), TPrimaryLandTransit = SimType("PrimaryLandTransit"),
            TEmpire = SimType("Empire"), TMajorEmpire = SimType("MajorEmpire"),
            TDeptDevelopment = SimType("DepartmentOfDevelopment"), TDeptReligion = SimType("DepartmentOfReligion"),
            TDeptInterior = SimType("DepartmentOfTheInterior"),
            TSettlement = SimType("Settlement"), TTerritory = SimType("Territory"), TWorld = SimType("World"),
            TNationalProject = SimType("NationalProject"), TSimEntity = SimType("SimulationEntity");

        private static readonly FieldInfo
            FiSandboxTimeline = Field(TSandbox, "Timeline"), FiSandboxPollutionManager = Field(TSandbox, "PollutionManager"),
            FiSandboxCultureManager = Field(TSandbox, "CultureManager"), FiSandboxReligionManager = Field(TSandbox, "ReligionManager"),
            FiSandboxTransitController = Field(TSandbox, "TransitController"),
            FiSandboxWorld = Field(TSandbox, "World"),
            FiTimelineDefName = Field(TTimeline, "TimelineDefinitionName"), FiTimelineStartEra = Field(TTimeline, "StartingEraIndex"),
            FiTimelineEndEra = Field(TTimeline, "EndingEraIndex"),
            FiPmDisabled = Field(TPollutionManager, "IsPollutionDisabled"), FiPmStarted = Field(TPollutionManager, "HasWorldPollutionStarted"),
            FiPmDef = Field(TPollutionManager, "PollutionDefinition"), FiPmAtmosphere = Field(TPollutionManager, "WorldAtmosphere"),
            FiAtmLastLevel = Field(TWorldAtmosphere, "LastPollutionLevelApplied"), FiAtmHighestLevel = Field(TWorldAtmosphere, "HighestPollutionLevelApplied"),
            FiEmpireSettlements = Field(TEmpire, "Settlements"), FiEmpireDeptInterior = Field(TEmpire, "DepartmentOfTheInterior"),
            FiDeptIntNpInConstruction = Field(TDeptInterior, "NationalProjectInConstruction"),
            FiMajorPonctualPollution = Field(TMajorEmpire, "PonctualPollution"),
            FiMajorDeptDev = Field(TMajorEmpire, "DepartmentOfDevelopment"), FiMajorDeptRel = Field(TMajorEmpire, "DepartmentOfReligion"),
            FiMajorRevDef = Field(TMajorEmpire, "RevolutionDefinition"), FiMajorNatProjects = Field(TMajorEmpire, "NationalProjects"),
            FiDeptDevProximity = Field(TDeptDevelopment, "CulturalProximityPerEmpire"),
            FiCmCooldownsPerEmpire = Field(TCultureManager, "cooldownInfosPerEmpire"), FiCdTechList = Field(TCooldownInfo, "TechnologyCooldowns"),
            FiCdCivicList = Field(TCooldownInfo, "CivicCooldowns"), FiOsmCdName = Field(TOsmosisCooldown, "Name"),
            FiOsmCdRemaining = Field(TOsmosisCooldown, "RemainingTurns"), FiWorldTerritories = Field(TWorld, "Territories"),
            FiSimEntityGuid = Field(TSimEntity, "GUID"), FiNpFamily = Field(TNationalProject, "NationalProjectFamily"),
            FiNpMajorEmpire = Field(TNationalProject, "MajorEmpire"),
            FiTcTrainlines = Field(TTransitController, "Trainlines"), FiTcPrimaryLand = Field(TTransitController, "PrimaryLandTransits");

        // Verified via Cecil IL (BaseTradeRelationRoadFlags): Settlement.LandTradeRoadsCount and NavalTradeRoadsCount are
        // distinct native Settlement properties driven by non-exclusive tags (AtLeastLand vs AtLeastCoastalOrOcean).
        private static readonly FastFp
            FpAtmWorldSizeFactor = Fp(TWorldAtmosphere, "WorldSizeFactor"), FpAtmPollutionStock = Fp(TWorldAtmosphere, "PollutionStock"),
            FpAtmPollutionNet = Fp(TWorldAtmosphere, "PollutionNet"),
            FpMajorRevStock = Fp(TMajorEmpire, "RevolutionPointStock"), FpMajorRevNet = Fp(TMajorEmpire, "RevolutionPointNet"),
            FpMajorRevTimer = Fp(TMajorEmpire, "RevolutionTimer"), FpMajorReformPct = Fp(TMajorEmpire, "ReformationFollowerPercent"),
            FpSettOsmosisScore = Fp(TSettlement, "CulturalOsmosisScore"), FpSettOsmosisMult = Fp(TSettlement, "OsmosisPerTurnMultiplier"),
            FpSettOwnerRatio = Fp(TSettlement, "OwnerCulturalInfluenceRatio"), FpSettForeignRatio = Fp(TSettlement, "ForeignCulturalInfluenceRatio"),
            FpSettCultConvMod = Fp(TSettlement, "CultureConversionModifier"), FpSettRelConvMod = Fp(TSettlement, "ReligionConversionModifier"),
            FpSettMoneyPerRoad = Fp(TSettlement, "MoneyGainPerTradeRoad"), FpSettLandRoads = Fp(TSettlement, "LandTradeRoadsCount"),
            FpSettNavalRoads = Fp(TSettlement, "NavalTradeRoadsCount"), FpSettPollForest = Fp(TSettlement, "PollutionFromForestCut"),
            FpSettPollPerForest = Fp(TSettlement, "PollutionPerForestCut"), FpSettEwcBoost = Fp(TSettlement, "EmpireWideConstructionProductionBoost"),
            FpTerrFaithDef = Fp(TTerritory, "FaithDefence"), FpTerrCultExtra = Fp(TTerritory, "CultureConversionExtraTurns"),
            FpTerrRelExtra = Fp(TTerritory, "ReligionConversionExtraTurns"), FpTerrCultPoll = Fp(TTerritory, "CultureProducedByPollution"),
            FpTerrFaithPoll = Fp(TTerritory, "FaithProducedByPollution"),
            FpNpSuccessIter = Fp(TNationalProject, "SuccessfullIteration"),
            FpNpBonusMoney = Fp(TNationalProject, "BonusMoneyNet"), FpNpBonusScience = Fp(TNationalProject, "BonusScienceNet");

        private static readonly FastInt
            FiIntEmpireIndex = FInt(TEmpire, "Index"), FiIntTerrIndex = FInt(TTerritory, "Index"),
            FiIntTerrLastPoll = FInt(TTerritory, "LastPollutionLevelApplied"), FiIntNpEwcSlot = FInt(TNationalProject, "EmpireWideConstructionPoolAllocationIndex"),
            FiLastProjectSite = FInt(TNationalProject,"LastCompletionTileIndex");

        private static readonly Func<object, SimulationEntityGUID> FastSimEntityGuid = LateWarTelemetryExtractor.CompileFieldGetter<SimulationEntityGUID>(FiSimEntityGuid);

        private static readonly PropertyInfo
            PiNpRefEmp = FiNpMajorEmpire != null ? AccessTools.Property(FiNpMajorEmpire.FieldType, "Entity") : null,
            PiNpColCount = FiMajorNatProjects != null ? AccessTools.Property(FiMajorNatProjects.FieldType, "Count") : null,
            PiNpColItem = FiMajorNatProjects != null ? AccessTools.Property(FiMajorNatProjects.FieldType, "Item") : null;

        private static readonly MethodInfo
            MiTimelineGlobalEra = Method(TTimeline, "GetGlobalEraIndex", Type.EmptyTypes),
            MiPmEndGameThreshold = Method(TPollutionManager, "GetEndGamePollutionThreshold", Type.EmptyTypes),
            MiDeptRelReformTurns = Method(TDeptReligion, "GetReformationRemainingTurns", Type.EmptyTypes),
            MiRmPreventBits = (TReligionManager != null && TEmpire != null)
                ? Method(TReligionManager, "GetEmpireBitsWhoPreventMyBeliefsPropagation", new[] { TEmpire }) : null;

        private static TransitFields BuildTransitFields(Type elemType, string leftTile, string rightTile, string pathField)
        {
            var tf = new TransitFields
            {
                LeftTerr = Field(elemType, "LeftTerritoryIndex"),
                RightTerr = Field(elemType, "RightTerritoryIndex"), LeftTile = Field(elemType, leftTile),
                RightTile = Field(elemType, rightTile),
                Connexion = Field(elemType, "TransitConnexion"), Path = Field(elemType, pathField)
            };
            tf.TryReadFast = CompileTransitRowReader(elemType, tf);
            return tf;
        }

        private static readonly TransitFields
            TrainlineFields = BuildTransitFields(TTrainline, "LeftTrainStationTileIndex", "RightTrainStationTileIndex", "LastPathResults"),
            PrimaryLandFields = BuildTransitFields(TPrimaryLandTransit, "LeftAdminCenterTileIndex", "RightAdminCenterTileIndex", "LastPathResult");

        public static LateSocietyEconomyTelemetryDto Extract(int viewerIndex)
        {
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;
            if (!SandboxManager.IsStarted || gameSnap == null || worldSnap == null || viewerIndex < 0) return null;
            AIEmpire me = FindMajorEmpire(gameSnap, viewerIndex);
            return (me == null || me.EmpireIndex != viewerIndex) ? null : Extract(viewerIndex, me, gameSnap, worldSnap, TryReadViewerEmpireInfo(viewerIndex));
        }

        public static LateSocietyEconomyTelemetryDto Extract(
            int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, EmpireInfo? uiInfo, LateMapVisibility scope = null)
        {
            if (viewerIndex < 0 || me == null || me.EmpireIndex != viewerIndex || gameSnap == null || worldSnap == null) return null;
            var dto = new LateSocietyEconomyTelemetryDto { ViewerEmpireIndex = viewerIndex, Turn = gameSnap.Turn, SandboxFrame = gameSnap.SandboxFrame };
            object simViewer = GetVerifiedSimMajorEmpire(viewerIndex);
            BuildViewerTerritoryMaps(viewerIndex, me, gameSnap, worldSnap, out bool[] owned, out bool[] explored, out bool[] visible);

            dto.ClimateAndTimeline = ExtractClimateAndTimeline(viewerIndex, simViewer, gameSnap);
            ExtractCulturalProximity(viewerIndex, me, gameSnap, simViewer, dto.CulturalProximity);
            ExtractOwnSettlementCultureAndTrade(viewerIndex, me, simViewer, dto.OwnSettlementCultureAndTrade);
            dto.OsmosisCooldowns = ExtractOsmosisCooldowns(viewerIndex);
            dto.RevolutionDetails = ExtractRevolutionDetails(viewerIndex, simViewer, uiInfo);
            dto.ReligionBarriersAndTerritories = ExtractReligionBarriersAndTerritories(viewerIndex, me, gameSnap, worldSnap, simViewer, owned, explored, visible);
            ExtractNationalProjectLiveBonuses(me,gameSnap,worldSnap,simViewer,dto.NationalProjectLiveBonuses);
            if (scope?.Matches(viewerIndex, gameSnap.Turn, gameSnap.SandboxFrame) == true)
                ExtractExploredTransitLinks(viewerIndex, me, gameSnap, worldSnap, explored, dto.ExploredTransitLinks, scope);
            else dto.ExploredTransitLinks = null;
            return dto;
        }

        private static ClimateAndTimelineDto ExtractClimateAndTimeline(int viewerIndex, object simViewer, AIGameSnapshot gameSnap)
        {
            var c = new ClimateAndTimelineDto();
            bool any = false;
            try
            {
                object timeline = FiSandboxTimeline?.GetValue(null);
                if (timeline != null)
                {
                    if (FiTimelineDefName?.GetValue(timeline) is StaticString tl && !StaticString.IsNullOrEmpty(tl)) { c.TimelineDefinitionName = tl.ToString(); any = true; }
                    if (FiTimelineStartEra?.GetValue(timeline) is int sEra) { c.StartingEraIndex = sEra; any = true; }
                    if (FiTimelineEndEra?.GetValue(timeline) is int eEra) { c.EndingEraIndex = eEra; any = true; }
                    if (MiTimelineGlobalEra?.Invoke(timeline, null) is int gEra) { c.GlobalEraIndex = gEra; any = true; }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            try
            {
                var uiGame = UISnapshots.GameSnapshot?.PresentationData;
                if (uiGame != null)
                {
                    if (c.TimelineDefinitionName == null && !StaticString.IsNullOrEmpty(uiGame.TimelineDefinitionName)) { c.TimelineDefinitionName = uiGame.TimelineDefinitionName.ToString(); any = true; }
                    if (!c.StartingEraIndex.HasValue) { c.StartingEraIndex = uiGame.StartingEraIndex; any = true; }
                    if (!c.EndingEraIndex.HasValue) { c.EndingEraIndex = uiGame.EndingEraIndex; any = true; }
                    if (!c.GlobalEraIndex.HasValue) { c.GlobalEraIndex = uiGame.GlobalEraIndex; any = true; }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            try
            {
                object pm = FiSandboxPollutionManager?.GetValue(null);
                if (pm != null)
                {
                    if (FiPmDisabled?.GetValue(pm) is bool disabled) { c.IsPollutionDisabled = disabled; any = true; }
                    if (FiPmStarted?.GetValue(pm) is bool started) { c.HasWorldPollutionStarted = started; any = true; }
                    PollutionDefinition pDef = FiPmDef?.GetValue(pm) as PollutionDefinition;
                    if (pDef != null && !StaticString.IsNullOrEmpty(pDef.AtmospherePollutionStatusCategory.ElementName))
                    { c.AtmosphericPollutionStatusCategoryName = ResolveStatusCategoryTitle(pDef.AtmospherePollutionStatusCategory.ElementName); any = true; }
                    if (MiPmEndGameThreshold?.Invoke(pm, null) is FixedPoint endThr)
                    { c.EndGamePollutionThresholdExact = NativeValue.Exact(endThr); if (c.EndGamePollutionThresholdExact.HasValue) any = true; }
                    object atm = FiPmAtmosphere?.GetValue(pm);
                    if (atm != null)
                    {
                        if (FiAtmLastLevel?.GetValue(atm) is int lvl) { c.AtmospherePollutionLevel = lvl; any = true; }
                        if (FiAtmHighestLevel?.GetValue(atm) is int hi) { c.HighestAtmospherePollutionLevelApplied = hi; any = true; }
                        bool hasWorldSize = TryReadFpRaw(atm, FpAtmWorldSizeFactor, out FixedPoint worldSizeFp);
                        bool hasStock = TryReadFpRaw(atm, FpAtmPollutionStock, out FixedPoint stockFp);
                        bool hasNet = TryReadFpRaw(atm, FpAtmPollutionNet, out FixedPoint netFp);
                        if (hasNet && LateWarL1Pools.TryReadWorldPonctualPollutionSum(out FixedPoint punctualSum))
                            netFp = netFp + punctualSum;
                        c.AtmosphereWorldSizeFactorExact = hasWorldSize ? NativeValue.Exact(worldSizeFp) : null;
                        c.WorldAtmospherePollutionStockExact = hasStock ? NativeValue.Exact(stockFp) : null;
                        c.WorldAtmospherePollutionNetExact = hasNet ? NativeValue.Exact(netFp) : null;
                        if (c.AtmosphereWorldSizeFactorExact.HasValue || c.WorldAtmospherePollutionStockExact.HasValue || c.WorldAtmospherePollutionNetExact.HasValue) any = true;
                        PopulateAtmosphereLadderAndEta(c, pDef, hasWorldSize, worldSizeFp, hasStock, stockFp, hasNet, netFp, ref any);
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            try
            {
                // PollutionSnapshot.Synchronize copies the live per-source array, including true zeroes.
                // The global tooltip exposes totals, not an opponent's event sources. Keep only our own
                // slots. A missing array, a sentinel slot, and a measured zero are distinct cases.
                if (simViewer != null && MatchesEmpireIndex(simViewer, viewerIndex) &&
                    FiMajorPonctualPollution?.GetValue(simViewer) is FixedPoint[] arr)
                {
                    for (int index = 0; index < arr.Length; index++)
                    {
                        var kind = (PonctualPollutionType)index;
                        if (kind == PonctualPollutionType.Count || !Enum.IsDefined(typeof(PonctualPollutionType), kind)) continue;
                        var amount=NativeValue.Exact(arr[index]);
                        if (!amount.HasValue) continue;
                        c.MetEmpirePonctualPollutions.Add(new EmpirePonctualPollutionDto
                        {
                            EmpireIndex = viewerIndex, Turn = gameSnap.Turn, PollutionAmountExact = amount, SourceName = kind.ToString()
                        });
                        any = true;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            return any ? c : null;
        }

        private static void ExtractCulturalProximity(int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap, object simViewer, List<CulturalProximityDto> target)
        {
            if (simViewer == null || FiMajorDeptDev == null || FiDeptDevProximity == null) return;
            try
            {
                object deptDev = FiMajorDeptDev.GetValue(simViewer);
                if (deptDev == null || !(FiDeptDevProximity.GetValue(deptDev) is ArrayWithFrame<CulturalProximityInfo> prox) || prox.Data == null) return;
                int limit = Math.Min(prox.Length, prox.Data.Length);
                if (gameSnap.MajorEmpires != null) limit = Math.Min(limit, gameSnap.MajorEmpires.Length);
                for (int other = 0; other < limit; other++)
                {
                    if (other == viewerIndex || !FullyKnowsMajor(me, gameSnap, viewerIndex, other)) continue;
                    CulturalProximityInfo info = prox.Data[other];
                    string defName = StaticStringOrNull(info.CulturalProximityDefinitionName);
                    decimal? val = NativeValue.Exact(info.Value);
                    if (defName != null || val.HasValue)
                        target.Add(new CulturalProximityDto { OtherEmpireIndex = other, ProximityDefinitionName = defName, ProximityValueExact = val });
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        private static void ExtractOwnSettlementCultureAndTrade(int viewerIndex, AIEmpire me, object simViewer, List<SettlementCultureTradeDto> target)
        {
            if (me?.Settlements == null || simViewer == null) return;
            Dictionary<ulong, object> ownLive = BuildOwnSettlementMap(simViewer);
            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var aiSett = me.Settlements[i];
                if (aiSett == null || aiSett.Empire == null || aiSett.Empire.EmpireIndex != viewerIndex) continue;
                ulong guid = (ulong)aiSett.SimulationEntityGUID;
                if (guid == 0UL) continue;
                try
                {
                    object simObj = ownLive != null
                        ? (ownLive.TryGetValue(guid, out object cached) ? cached : null)
                        : SandboxAccess.TryGetRawSimulationEntityObject(guid);
                    if (simObj == null || TSettlement == null || !TSettlement.IsInstanceOfType(simObj) ||
                        !CompleteHumanStateExtractor.OwnsLiveSettlement(simObj as BaseSimulationEntity, simViewer)) continue;
                    decimal? landRoads = ReadFp(simObj, FpSettLandRoads), navalRoads = ReadFp(simObj, FpSettNavalRoads);
                    target.Add(new SettlementCultureTradeDto
                    {
                        SettlementGuid = guid,
                        CulturalOsmosisScoreExact = ReadFp(simObj, FpSettOsmosisScore), OsmosisPerTurnMultiplierExact = ReadFp(simObj, FpSettOsmosisMult),
                        OwnerCulturalInfluenceRatioExact = ReadFp(simObj, FpSettOwnerRatio), ForeignCulturalInfluenceRatioExact = ReadFp(simObj, FpSettForeignRatio),
                        CultureConversionModifierExact = ReadFp(simObj, FpSettCultConvMod), ReligionConversionModifierExact = ReadFp(simObj, FpSettRelConvMod),
                        MoneyGainPerTradeRoadExact = ReadFp(simObj, FpSettMoneyPerRoad),
                        LandTradeRoadsCountExact = landRoads, LandTradeRoadsCount = ExactWholeInt(landRoads),
                        NavalTradeRoadsCountExact = navalRoads, NavalTradeRoadsCount = ExactWholeInt(navalRoads),
                        PollutionFromForestCutExact = ReadFp(simObj, FpSettPollForest), PollutionPerForestCutExact = ReadFp(simObj, FpSettPollPerForest),
                        EmpireWideConstructionProductionBoostExact = ReadFp(simObj, FpSettEwcBoost)
                    });
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }
        }

        private static Dictionary<ulong, object> BuildOwnSettlementMap(object simViewer)
        {
            if (simViewer == null || FiEmpireSettlements == null) return null;
            try
            {
                var list = SandboxAccess.ReadReferenceCollection(FiEmpireSettlements.GetValue(simViewer));
                var map = new Dictionary<ulong, object>(list.Count);
                for (int i = 0; i < list.Count; i++) { ulong g = ReadSimEntityGuid(list[i]); if (g != 0UL) map[g] = list[i]; }
                return map;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static OsmosisCooldownsDto ExtractOsmosisCooldowns(int viewerIndex)
        {
            if (FiSandboxCultureManager == null || FiCmCooldownsPerEmpire == null) return null;
            try
            {
                object cm = FiSandboxCultureManager.GetValue(null);
                if (cm == null || !(FiCmCooldownsPerEmpire.GetValue(cm) is Array perEmpire) || viewerIndex < 0 || viewerIndex >= perEmpire.Length) return null;
                object cdInfo = perEmpire.GetValue(viewerIndex);
                if (cdInfo == null) return null;
                var dto = new OsmosisCooldownsDto();
                CopyCooldownList(FiCdTechList?.GetValue(cdInfo) as IList, dto.TechnologyCooldowns);
                CopyCooldownList(FiCdCivicList?.GetValue(cdInfo) as IList, dto.CivicCooldowns);
                return dto;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static void CopyCooldownList(IList rawList, List<OsmosisCooldownEntryDto> dest)
        {
            if (rawList == null || FiOsmCdName == null || FiOsmCdRemaining == null) return;
            for (int i = 0; i < rawList.Count; i++)
            {
                object item = rawList[i];
                if (item == null) continue;
                string name = FiOsmCdName.GetValue(item) is StaticString ss ? StaticStringOrNull(ss) : null;
                int? remaining = FiOsmCdRemaining.GetValue(item) is int turns ? NativeValue.FiniteTurns(turns) : null;
                if (name != null || remaining.HasValue) dest.Add(new OsmosisCooldownEntryDto { ItemName = name, RemainingTurns = remaining });
            }
        }

        private static EmpireRevolutionDetailDto ExtractRevolutionDetails(int viewerIndex, object simViewer, EmpireInfo? uiInfo)
        {
            var dto = new EmpireRevolutionDetailDto();
            bool any = false;
            try
            {
                if (simViewer != null)
                {
                    if (FiMajorRevDef?.GetValue(simViewer) is RevolutionDefinition revDef && !StaticString.IsNullOrEmpty(revDef.Name))
                    { dto.EmpireRevolutionDefinitionName = revDef.Name.ToString(); any = true; }
                    dto.RevolutionPointStockExact = ReadFp(simViewer, FpMajorRevStock);
                    dto.RevolutionPointNetExact = ReadFp(simViewer, FpMajorRevNet);
                    if (TryReadFpRaw(simViewer, FpMajorRevTimer, out FixedPoint timerFp))
                    { dto.IsInRevolution = timerFp != FixedPoint.MaxValue; dto.RevolutionTimer = NativeValue.Exact(timerFp); any = true; }
                    dto.ReformationFollowerPercentExact = ReadFp(simViewer, FpMajorReformPct);
                    if (dto.RevolutionPointStockExact.HasValue || dto.RevolutionPointNetExact.HasValue || dto.ReformationFollowerPercentExact.HasValue) any = true;
                    object deptRel = FiMajorDeptRel?.GetValue(simViewer);
                    if (deptRel != null && MiDeptRelReformTurns?.Invoke(deptRel, null) is int remTurns)
                    { dto.ReformationRemainingTurns = NativeValue.FiniteTurns(remTurns); if (dto.ReformationRemainingTurns.HasValue) any = true; }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex == viewerIndex)
            {
                var ui = uiInfo.Value;
                if (dto.EmpireRevolutionDefinitionName == null && !StaticString.IsNullOrEmpty(ui.EmpireRevolutionDefinitionName)) { dto.EmpireRevolutionDefinitionName = ui.EmpireRevolutionDefinitionName.ToString(); any = true; }
                if (!dto.IsInRevolution.HasValue) { dto.IsInRevolution = ui.IsInRevolution; any = true; }
                if (!dto.RevolutionPointStockExact.HasValue) { dto.RevolutionPointStockExact = NativeValue.Exact(ui.RevolutionPointStock); if (dto.RevolutionPointStockExact.HasValue) any = true; }
                if (!dto.RevolutionPointNetExact.HasValue) { dto.RevolutionPointNetExact = NativeValue.Exact(ui.RevolutionPointNet); if (dto.RevolutionPointNetExact.HasValue) any = true; }
                if (!dto.RevolutionTimer.HasValue) { dto.RevolutionTimer = NativeValue.Exact(ui.RevolutionTimer); if (dto.RevolutionTimer.HasValue) any = true; }
                if (!dto.ReformationRemainingTurns.HasValue) { dto.ReformationRemainingTurns = NativeValue.FiniteTurns(ui.ReformationRemainingTurns); if (dto.ReformationRemainingTurns.HasValue) any = true; }
            }
            return any ? dto : null;
        }

        private static ReligionBarriersAndTerritoriesDto ExtractReligionBarriersAndTerritories(
            int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap, object simViewer,
            bool[] ownedTerritories, bool[] exploredTerritories, bool[] visibleTerritories)
        {
            var dto = new ReligionBarriersAndTerritoriesDto();
            bool any = false;
            try
            {
                object rm = FiSandboxReligionManager?.GetValue(null);
                if (rm != null && simViewer != null && MiRmPreventBits?.Invoke(rm, new[] { simViewer }) is int blockingBits)
                {
                    any = true;
                    int majorCount = gameSnap.MajorEmpires != null ? gameSnap.MajorEmpires.Length : 0;
                    for (int other = 0; other < majorCount && other < 31; other++)
                        if (other != viewerIndex && (blockingBits & (1 << other)) != 0 && KnowsMajor(me, gameSnap, viewerIndex, other))
                            dto.KnownBlockingEmpireIndices.Add(other);
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            try
            {
                object world = FiSandboxWorld?.GetValue(null);
                Dictionary<int, OwnTerritoryLivePollution> ownLivePollMap = BuildOwnTerritoryLivePollutionMap(viewerIndex, me, simViewer);
                if (world != null && FiWorldTerritories?.GetValue(world) is Array simTerrs && worldSnap.Territories != null)
                {
                    int limit = Math.Min(Math.Min(simTerrs.Length, worldSnap.Territories.Length), exploredTerritories.Length);
                    for (int tIdx = 0; tIdx < limit; tIdx++)
                    {
                        bool isOwn = ownedTerritories[tIdx];
                        if (!isOwn && !(exploredTerritories[tIdx] && visibleTerritories[tIdx])) continue;
                        object simTerr = simTerrs.GetValue(tIdx);
                        int? realIdx = ReadInt(simTerr, FiIntTerrIndex);
                        if (simTerr == null || !realIdx.HasValue || realIdx.Value != tIdx) continue;
                        var entry = new TerritoryFaithDetailDto
                        {
                            TerritoryIndex = tIdx,
                            FaithDefenceExact = ReadFp(simTerr, FpTerrFaithDef)
                        };
                        if (isOwn)
                        {
                            decimal? cultExtra = ReadFp(simTerr, FpTerrCultExtra), relExtra = ReadFp(simTerr, FpTerrRelExtra);
                            entry.CultureConversionExtraTurnsExact = cultExtra;
                            entry.CultureConversionExtraTurns = ExactWholeInt(cultExtra);
                            entry.ReligionConversionExtraTurnsExact = relExtra;
                            entry.ReligionConversionExtraTurns = ExactWholeInt(relExtra);
                            entry.LastPollutionLevelApplied = ReadInt(simTerr, FiIntTerrLastPoll);
                            entry.CultureProducedByPollutionExact = ReadFp(simTerr, FpTerrCultPoll);
                            entry.FaithProducedByPollutionExact = ReadFp(simTerr, FpTerrFaithPoll);
                            if (ownLivePollMap != null && ownLivePollMap.TryGetValue(tIdx, out OwnTerritoryLivePollution livePoll))
                            {
                                entry.LivePollutionNetExact = livePoll.LivePollutionNetExact;
                                entry.LivePollutionLevel = livePoll.LivePollutionLevel;
                                entry.LivePollutionStatus = livePoll.LivePollutionStatus;
                                entry.NextTerritoryPollutionThresholdExact = livePoll.NextTerritoryPollutionThresholdExact;
                            }
                        }
                        dto.TerritoryFaithDetails.Add(entry);
                        any = true;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            return any ? dto : null;
        }

        private static void ExtractNationalProjectLiveBonuses(AIEmpire viewer,AIGameSnapshot game,AIWorldSnapshot worldSnap,
            object simViewer,List<NationalProjectBonusDto> target)
        {
            if (simViewer == null || FiMajorNatProjects == null || PiNpColCount == null || PiNpColItem == null) return;
            try
            {
                object refCol = FiMajorNatProjects.GetValue(simViewer);
                if (refCol == null || !(PiNpColCount.GetValue(refCol, null) is int count) || count <= 0) return;

                int viewerIndex=viewer.EmpireIndex;
                object deptInt = FiEmpireDeptInterior?.GetValue(simViewer);
                NationalProjectDefinition inConstructionDef = deptInt != null ? FiDeptIntNpInConstruction?.GetValue(deptInt) as NationalProjectDefinition : null;

                for (int i = 0; i < count; i++)
                {
                    object np = PiNpColItem.GetValue(refCol, new object[] { i });
                    if (np == null) continue;
                    object ownerRef=FiNpMajorEmpire?.GetValue(np);
                    if (ownerRef==null || !ReferenceEquals(PiNpRefEmp?.GetValue(ownerRef,null),simViewer) ||
                        !MatchesEmpireIndex(simViewer,viewerIndex))continue;
                    ulong guid = ReadSimEntityGuid(np);
                    if (guid == 0UL) continue;

                    StaticString rawFam = FiNpFamily?.GetValue(np) is StaticString famSs ? famSs : StaticString.Empty;
                    string family=StaticStringOrNull(rawFam);
                    decimal? succIter=ReadFp(np,FpNpSuccessIter);
                    string defName=ResolveNationalProjectDefinitionName(viewer,game,worldSnap,np,guid,rawFam,inConstructionDef);
                    target.Add(new NationalProjectBonusDto
                    {
                        ProjectGuid = guid, DefinitionName = defName, NationalProjectFamily = family,
                        SuccessfulIterationsExact = succIter, SuccessfulIterations = ExactWholeInt(succIter),
                        BonusMoneyNetExact = ReadFp(np, FpNpBonusMoney), BonusScienceNetExact = ReadFp(np, FpNpBonusScience)
                    });
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        // Completion removes the active district reference. Some stages leave
        // an actual district at the recorded site, others remove it. Counters do
        // not identify a definition, including repeatable or branched projects.
        private static string ResolveNationalProjectDefinitionName(AIEmpire viewer,AIGameSnapshot game,AIWorldSnapshot world,
            object project,ulong guid,StaticString family,NationalProjectDefinition inProgress)
        {
            try
            {
                if(StaticString.IsNullOrEmpty(family) || viewer.Settlements==null)return null;
                var history=viewer.NationalProjectsInfo;
                if(history.Data==null || history.Length>history.Data.Length)return null;
                Amplitude.Mercury.Interop.AI.Data.NationalProjectInfo? observed=null;
                for(int i=0;i<history.Length;i++)
                {
                    var p=history.Data[i];
                    if(p.SimulationEntityGUID!=guid)continue;
                    if(observed.HasValue || p.EmpireIndex!=viewer.EmpireIndex || p.Family!=family)return null;
                    observed=p;
                }
                int? slot=ReadInt(project,FiIntNpEwcSlot);
                if(!observed.HasValue || !slot.HasValue || observed.Value.IsDistrictPlacedOnTerrain!=(slot>=0))return null;
                var row=observed.Value;
                int? tile=row.IsDistrictPlacedOnTerrain ? (int?)row.TileIndex : ReadInt(project,FiLastProjectSite);
                if(!tile.HasValue || tile.Value<0)return null;
                string activeName=inProgress!=null && inProgress.Family==family ? StaticStringOrNull(inProgress.Name) : null;
                if(row.IsDistrictPlacedOnTerrain)
                {
                    var pool=world.EmpireWideConstructions;
                    if(pool.Data==null || slot.Value>=pool.Length || slot.Value>=pool.Data.Length)return null;
                    var work=pool.Data[slot.Value];
                    if(work.PoolAllocationIndex != slot.Value || work.EmpireIndex!=viewer.EmpireIndex ||
                        work.TileIndex!=tile.Value || !(work.Definition is NationalProjectDefinition projectStage) ||
                        projectStage.Family!=family || StaticString.IsNullOrEmpty(projectStage.Name) ||
                        activeName!=null && activeName!=projectStage.Name.ToString())return null;
                    activeName=projectStage.Name.ToString();
                }
                string name=null;
                foreach(var city in viewer.Settlements)
                {
                    if(city?.Empire?.EmpireIndex!=viewer.EmpireIndex || city.Districts==null)continue;
                    foreach(var district in city.Districts)
                    {
                        if(district.TileIndex!=tile.Value)continue;
                        if(name!=null || !(district.ConstructibleDefinition is NationalProjectDefinition stage) ||
                            !CompleteHumanStateExtractor.IsVisibleCityPlacement(game,world,viewer.EmpireIndex,
                                city.SimulationEntityGUID,tile.Value,out _))return null;
                        name=ProjectViewerRules.ObservedStage(family.ToString(),row.IsDistrictPlacedOnTerrain,
                            row.DistrictGUID,activeName,district.SimulationEntityGUID,stage.Family.ToString(),StaticStringOrNull(stage.Name));
                        if(name==null)return null;
                    }
                }
                return name;
            }
            catch(Exception){SocietyRead.Unavailable();return null;}
        }

        private static void ExtractExploredTransitLinks(
            int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            bool[] exploredTerritories, List<TransitLineDto> target, LateMapVisibility scope)
        {
            if (FiSandboxTransitController == null || worldSnap?.Tiles == null || gameSnap?.ExplorationMap == null) return;
            try
            {
                object tc = FiSandboxTransitController.GetValue(null);
                if (tc == null) return;
                int tileCount = Math.Min(worldSnap.Tiles.Length, gameSnap.ExplorationMap.Length), terrCount = exploredTerritories.Length;
                var connCache = new Dictionary<int, string>();
                var pathCache = new Dictionary<int, string>();
                ExtractTransitArray(FiTcTrainlines?.GetValue(tc) as Array, "Trainline", TrainlineFields,
                    viewerIndex, me.EmpireBits, gameSnap, tileCount, terrCount, exploredTerritories, connCache, pathCache, target, scope);
                ExtractTransitArray(FiTcPrimaryLand?.GetValue(tc) as Array, "PrimaryLandTransit", PrimaryLandFields,
                    viewerIndex, me.EmpireBits, gameSnap, tileCount, terrCount, exploredTerritories, connCache, pathCache, target, scope);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        private static void ExtractTransitArray(
            Array arr, string kind, TransitFields tf, int viewerIndex, int empireBits, AIGameSnapshot gameSnap,
            int tileCount, int terrCount, bool[] exploredTerritories,
            Dictionary<int, string> connCache, Dictionary<int, string> pathCache, List<TransitLineDto> target, LateMapVisibility scope)
        {
            if (arr == null || tf.LeftTerr == null || tf.RightTerr == null || tf.LeftTile == null || tf.RightTile == null || tf.Connexion == null) return;
            int[] explMap = gameSnap.ExplorationMap;
            for (int i = 0, len = arr.Length; i < len; i++)
            {
                RawTransitRow row;
                bool active = tf.TryReadFast != null ? tf.TryReadFast(arr, i, out row) : TryReadTransitRowFallback(arr, i, tf, out row);
                if (!active) continue;
                int leftTerr = row.LeftTerr, rightTerr = row.RightTerr, leftTile = row.LeftTile, rightTile = row.RightTile;
                if (leftTerr < 0 || leftTerr >= terrCount || rightTerr < 0 || rightTerr >= terrCount ||
                    !exploredTerritories[leftTerr] || !exploredTerritories[rightTerr] ||
                    leftTile < 0 || leftTile >= tileCount || rightTile < 0 || rightTile >= tileCount ||
                    !gameSnap.IsPositionExploredFor(leftTile, viewerIndex) || !gameSnap.IsPositionExploredFor(rightTile, viewerIndex) ||
                    !scope.Endpoint(kind, leftTerr, leftTile) || !scope.Endpoint(kind, rightTerr, rightTile) ||
                    !scope.LinkedToViewer(leftTerr,rightTerr)) continue;
                if (!connCache.TryGetValue(row.ConnexionRaw, out string connFlags))
                    connCache[row.ConnexionRaw] = connFlags = NativeFlags.Describe(Enum.ToObject(tf.Connexion.FieldType, row.ConnexionRaw));
                var link = new TransitLineDto
                {
                    TransitKind = kind, LeftTerritoryIndex = leftTerr, RightTerritoryIndex = rightTerr,
                    LeftEndpointTileIndex = leftTile, RightEndpointTileIndex = rightTile
                };
                target.Add(link);
                // Two current endpoints do not prove a route through fog. Keep their identity
                // while withholding the path, connection flags and age.
                if (!row.HasPath) continue;
                var path = row.Path;
                if (path.ResultStatus != PathResultStatus.Fail || path.StepCount > 0)
                {
                    if (path.StepCount < 0 || path.Steps == null || path.StepCount > path.Steps.Length) continue;
                    bool readable = true;
                    for (int s = 0; s < path.StepCount; s++)
                    {
                        int tile = path.Steps[s].TileIndex;
                        if (tile < 0 || tile >= tileCount || (explMap[tile] & empireBits) != empireBits ||
                            !scope.TransitTile(tile)) { readable = false; break; }
                    }
                    if (!readable) continue;
                    link.PathStepCount = path.StepCount;
                }
                int sk = (int)path.ResultStatus;
                if (!pathCache.TryGetValue(sk, out string result)) pathCache[sk] = result = NativeFlags.Describe(path.ResultStatus);
                link.PathResultStatus = result;
                // OnTradeRoadChanged updates one worldwide relation counter.
                // The native renderer never publishes its value. Even a fully
                // visible line does not disclose how many other parties use it.
                // TurnNumberAtFirstActivation is initialized to -1 in TransitController.InitializeTransitData
                // and never written elsewhere in native IL; leave link.TurnNumberAtFirstActivation null.
                if (scope.DomesticTransit(leftTerr,rightTerr))
                    link.TransitConnexionFlags = connFlags;
            }
        }

        private static bool TryReadTransitRowFallback(Array arr, int i, TransitFields tf, out RawTransitRow row)
        {
            row = default(RawTransitRow);
            object boxed = arr.GetValue(i), connObj = boxed != null ? tf.Connexion.GetValue(boxed) : null;
            if (connObj == null) return false;
            ulong bits = NativeFlags.Bits(connObj);
            if (bits == 0UL || !(tf.LeftTerr.GetValue(boxed) is int lt) || !(tf.RightTerr.GetValue(boxed) is int rt) ||
                !(tf.LeftTile.GetValue(boxed) is int lTile) || !(tf.RightTile.GetValue(boxed) is int rTile)) return false;
            row.ConnexionRaw = unchecked((int)bits);
            row.LeftTerr = lt; row.RightTerr = rt; row.LeftTile = lTile; row.RightTile = rTile;
            if (tf.Path != null && tf.Path.GetValue(boxed) is AStarResults p) { row.Path = p; row.HasPath = true; }
            return true;
        }

        private static TryReadTransitRowDelegate CompileTransitRowReader(Type elemType, TransitFields tf)
        {
            if (elemType == null || tf.LeftTerr == null || tf.RightTerr == null || tf.LeftTile == null || tf.RightTile == null || tf.Connexion == null) return null;
            try
            {
                Type rt = typeof(RawTransitRow);
                var dm = new DynamicMethod("LseRow_" + elemType.Name, typeof(bool),
                    new[] { typeof(Array), typeof(int), rt.MakeByRefType() }, typeof(LateSocietyEconomyExtractor).Module, true);
                var il = dm.GetILGenerator();
                var ptrLoc = il.DeclareLocal(elemType.MakeByRefType());
                var connLoc = il.DeclareLocal(typeof(int));
                var skipLabel = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, elemType.MakeArrayType()); il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldelema, elemType); il.Emit(OpCodes.Stloc_S, ptrLoc);
                il.Emit(OpCodes.Ldloc_S, ptrLoc); il.Emit(OpCodes.Ldfld, tf.Connexion); il.Emit(OpCodes.Stloc_S, connLoc);
                il.Emit(OpCodes.Ldloc_S, connLoc); il.Emit(OpCodes.Brfalse, skipLabel);

                il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Initobj, rt);
                void CopyOrNeg(FieldInfo src, string dst)
                {
                    il.Emit(OpCodes.Ldarg_2);
                    if (src != null) { il.Emit(OpCodes.Ldloc_S, ptrLoc); il.Emit(OpCodes.Ldfld, src); } else il.Emit(OpCodes.Ldc_I4_M1);
                    il.Emit(OpCodes.Stfld, rt.GetField(dst));
                }
                CopyOrNeg(tf.LeftTerr, nameof(RawTransitRow.LeftTerr));
                CopyOrNeg(tf.RightTerr, nameof(RawTransitRow.RightTerr)); CopyOrNeg(tf.LeftTile, nameof(RawTransitRow.LeftTile));
                CopyOrNeg(tf.RightTile, nameof(RawTransitRow.RightTile));
                il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldloc_S, connLoc); il.Emit(OpCodes.Stfld, rt.GetField(nameof(RawTransitRow.ConnexionRaw)));
                if (tf.Path != null)
                {
                    il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldloc_S, ptrLoc); il.Emit(OpCodes.Ldfld, tf.Path); il.Emit(OpCodes.Stfld, rt.GetField(nameof(RawTransitRow.Path)));
                    il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stfld, rt.GetField(nameof(RawTransitRow.HasPath)));
                }
                il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret);
                il.MarkLabel(skipLabel);
                il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Initobj, rt); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret);
                return (TryReadTransitRowDelegate)dm.CreateDelegate(typeof(TryReadTransitRowDelegate));
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static void BuildViewerTerritoryMaps(
            int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap, AIWorldSnapshot worldSnap,
            out bool[] owned, out bool[] explored, out bool[] visible)
        {
            int terrCount = Math.Max(worldSnap.Territories != null ? worldSnap.Territories.Length : 0,
                worldSnap.TerritoryInfo != null ? worldSnap.TerritoryInfo.Length : 0);
            owned = new bool[terrCount]; explored = new bool[terrCount]; visible = new bool[terrCount];
            if (me.Territories != null && worldSnap.TerritoryInfo != null)
                for (int i = 0; i < me.Territories.Length; i++)
                {
                    var t = me.Territories[i];
                    if (t == null) continue;
                    int idx = (int)t.TerritoryIndex;
                    if (idx >= 0 && idx < terrCount && idx < worldSnap.TerritoryInfo.Length && worldSnap.TerritoryInfo[idx].EmpireIndex == viewerIndex) owned[idx] = true;
                }
            if (worldSnap.TileInfo != null && gameSnap.ExplorationMap != null && terrCount > 0)
            {
                var tileData = worldSnap.TileInfo;
                int[] explMap = gameSnap.ExplorationMap;
                int empireBits = me.EmpireBits, tileLimit = Math.Min(tileData.Length, explMap.Length);
                for (int tile = 0; tile < tileLimit; tile++)
                {
                    if ((explMap[tile] & empireBits) != empireBits) continue;
                    int terrIdx = tileData[tile].TerritoryIndex;
                    if (terrIdx < 0 || terrIdx >= terrCount) continue;
                    bool needExpl = !explored[terrIdx], needVis = !visible[terrIdx];
                    if (!needExpl && !needVis) continue;
                    if (needExpl && gameSnap.IsPositionExploredFor(tile, viewerIndex)) explored[terrIdx] = true;
                    if (needVis && gameSnap.IsPositionVisibleFor(tile, viewerIndex)) visible[terrIdx] = true;
                }
            }
        }

        private static AIEmpire FindMajorEmpire(AIGameSnapshot gameSnap, int viewerIndex)
        {
            if (gameSnap?.MajorEmpires == null || viewerIndex < 0) return null;
            for (int i = 0; i < gameSnap.MajorEmpires.Length; i++) if (gameSnap.MajorEmpires[i]?.EmpireIndex == viewerIndex) return gameSnap.MajorEmpires[i];
            return null;
        }

        private static EmpireInfo? TryReadViewerEmpireInfo(int viewerIndex)
        {
            try
            {
                var uiGame = UISnapshots.GameSnapshot?.PresentationData;
                if (uiGame?.EmpireInfo == null || viewerIndex < 0 || viewerIndex >= uiGame.EmpireInfo.Length) return null;
                EmpireInfo row = uiGame.EmpireInfo[viewerIndex];
                return row.EmpireIndex == viewerIndex ? (EmpireInfo?)row : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static object GetVerifiedSimMajorEmpire(int viewerIndex) { object sim = SandboxAccess.TryGetSimMajorEmpire(viewerIndex); return sim != null && MatchesEmpireIndex(sim, viewerIndex) ? sim : null; }
        private static bool MatchesEmpireIndex(object simEmpire, int expectedIndex) { int? idx = ReadInt(simEmpire, FiIntEmpireIndex); return idx.HasValue && idx.Value == expectedIndex; }
        private static ulong ReadSimEntityGuid(object simEntity)
        {
            if (simEntity == null) return 0UL;
            if (FastSimEntityGuid != null) { try { return (ulong)FastSimEntityGuid(simEntity); } catch { return 0UL; } }
            return FiSimEntityGuid?.GetValue(simEntity) is SimulationEntityGUID g ? (ulong)g : 0UL;
        }

        private static bool KnowsMajor(AIEmpire me, AIGameSnapshot gameSnap, int viewerIndex, int otherIndex)
        {
            if (me == null || otherIndex < 0 || otherIndex == viewerIndex || gameSnap?.MajorEmpires == null || otherIndex >= gameSnap.MajorEmpires.Length) return false;
            var other = gameSnap.MajorEmpires[otherIndex];
            if (other == null || other.EmpireIndex != otherIndex || me.EmbassiesByEmpireIndex == null || otherIndex >= me.EmbassiesByEmpireIndex.Length) return false;
            var emb = me.EmbassiesByEmpireIndex[otherIndex];
            return emb != null && DiplomaticViewerRules.BoundContact(viewerIndex, otherIndex, emb.OwnerEmpireIndex, emb.OtherEmpireIndex, emb.IsKnown);
        }

        private static bool FullyKnowsMajor(AIEmpire me, AIGameSnapshot gameSnap, int viewerIndex, int otherIndex)
        {
            if (!KnowsMajor(me, gameSnap, viewerIndex, otherIndex)) return false;
            var emb = me.EmbassiesByEmpireIndex[otherIndex];
            return DiplomacyRelationFacts.FullyKnown(emb) == true;
        }

        private static bool TryReadFpRaw(object target, FastFp f, out FixedPoint fp)
        {
            fp = default(FixedPoint);
            if (target == null) return false;
            if (f.Fn != null) { try { fp = f.Fn(target); return true; } catch { CaptureDiagnostics.Unavailable(); return false; } }
            object raw = f.Fi?.GetValue(target);
            if (raw is Property p) { fp = p.Value; return true; }
            if (raw is EditableProperty ep) { fp = ep.Value; return true; }
            if (raw is FixedPoint direct) { fp = direct; return true; }
            return false;
        }

        private static string ResolveStatusCategoryTitle(StaticString key)
        {
            string raw = key.ToString();
            try
            {
                var db = Databases.GetDatabase<UIMapper>(false);
                if (db != null && db.TryGetValue(key, out UIMapper m) && m != null && !string.IsNullOrWhiteSpace(m.Title))
                {
                    string t = LocalizationResolver.LocalizeKey(m.Title, string.Empty);
                    if (!string.IsNullOrWhiteSpace(t) && !t.StartsWith("%", StringComparison.Ordinal)) return t.Trim();
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return raw;
        }

        private static decimal? ReadFp(object target, FastFp f) => LateWarTelemetryExtractor.ReadFastExact(target, f.Fn, f.Fi);
        private static int? ReadInt(object target, FastInt f) => LateWarTelemetryExtractor.ReadFastInt(target, f.Fn, f.Fi);
        private static int? ExactWholeInt(decimal? value) =>
            value.HasValue && value.Value >= int.MinValue && value.Value <= int.MaxValue && decimal.Truncate(value.Value) == value.Value ? (int?)((int)value.Value) : null;
        private static string StaticStringOrNull(StaticString value) => StaticString.IsNullOrEmpty(value) ? null : value.ToString();
    }
}
