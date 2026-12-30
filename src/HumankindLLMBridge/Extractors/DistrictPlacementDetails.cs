using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Amplitude.Mercury.Data.Simulation;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using BaseSimulationEntity = Amplitude.Framework.Simulation.BaseSimulationEntity;
using DistrictTypes = Amplitude.Mercury.Simulation.DistrictTypes;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // A FIMS group must never turn a missing component into a real zero.
        internal static FimsDto MapFimsPublic(FimsInfo f)
        {
            return new FimsDto
            {
                Food = NativeValue.Number(f.Food), Industry = NativeValue.Number(f.Industry),
                Money = NativeValue.Number(f.Money), Science = NativeValue.Number(f.Science),
                Stability = NativeValue.Number(f.PublicOrder), Faith = NativeValue.Number(f.Faith),
                Influence = NativeValue.Number(f.Influence), StealthDetection = NativeValue.Number(f.StealthDetection)
            };
        }

        private static readonly Type DistrictEvaluator=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");
        private static readonly Type DistrictCity=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type DistrictSimType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly Type DeptInteriorSimType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type SimEntityBaseType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly MethodInfo DistrictTime=DistrictEvaluator==null || DistrictCity==null ? null :
            AccessTools.Method(DistrictEvaluator,"GetDistrictBuildTime",new[]{DistrictCity,typeof(ConstructibleDefinition),typeof(int)});
        private static readonly MethodInfo MiSettlementGetDistrictAt=DistrictCity==null ? null :
            AccessTools.Method(DistrictCity,"GetDistrictAt",new[]{typeof(int)});
        private static readonly MethodInfo MiFillExploitationTiles=DeptInteriorSimType==null ? null :
            AccessTools.Method(DeptInteriorSimType,"FillExploitationTileIndicesFor",
                new[]{typeof(ExploitationRuleDefinition),typeof(SimulationEntityGUID),typeof(int),typeof(CustomTileIndexArea)});
        private static readonly FieldInfo FiPlacementDistDefinition=DistrictSimType==null ? null : AccessTools.Field(DistrictSimType,"DistrictDefinition");
        private static readonly FieldInfo FiPlacementDistType=DistrictSimType==null ? null : AccessTools.Field(DistrictSimType,"DistrictType");
        private static readonly FieldInfo PlacementProviders=DistrictSimType==null ? null :
            AccessTools.Field(DistrictSimType,"IsKeptAliveByDistricts");
        private static readonly FieldInfo PlacementPosition=DistrictSimType==null ? null :
            AccessTools.Field(DistrictSimType,"WorldPosition");
        private static readonly FieldInfo FiPlacementDistExploitFims=DistrictSimType==null ? null : AccessTools.Field(DistrictSimType,"ExploitFIMS");
        private static readonly FieldInfo FiPlacementDistSettlement=DistrictSimType==null ? null : AccessTools.Field(DistrictSimType,"Settlement");
        private static readonly FieldInfo FiPlacementSimEntityGuid=SimEntityBaseType==null ? null : AccessTools.Field(SimEntityBaseType,"GUID");

        // The evaluator casts infinite turns to Int32.MinValue, which converts
        // to zero in fixed point. Re-read only an ambiguous zero on this site,
        // strictly on the Sandbox sync thread (fails closed if unavailable).
        private static int? ReadZeroDistrictTime(int viewer,ulong city,int tile,string name)
        {
            try
            {
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread<int?>(() =>
                {
                    var current=SandboxAccess.TryGetSimulationEntity(city);
                    var catalog=AISnapshots.Data?.ConstructibleDataPerName;
                    if (DistrictTime?.IsStatic!=true || !OwnsLiveSettlement(current,SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                        catalog==null || !catalog.TryGetValue(new StaticString(name),out var row) ||
                        row.Definition==null || row.Definition.Name.ToString()!=name)return null;
                    int? value=DistrictTime.Invoke(null,new object[]{current,row.Definition,tile}) as int?;
                    return value==0 ? value : null;
                }, out int? resolved))
                {
                    return null;
                }
                return resolved;
            }
            catch(Exception){CaptureDiagnostics.Unavailable();return null;}
        }

        private static bool IsDistrictBoundToSettlement(object districtObj, object settlementObj)
        {
            if (districtObj == null || settlementObj == null || FiPlacementDistSettlement == null) return false;
            object settRef = FiPlacementDistSettlement.GetValue(districtObj);
            if (settRef == null) return false;
            object ownerSett = AccessTools.Property(settRef.GetType(), "Entity")?.GetValue(settRef, null);
            return ReferenceEquals(ownerSett, settlementObj);
        }

        private static float? ReadDistrictFloatProp(BaseSimulationEntity entity, string propertyName) =>
            entity != null && entity.TryGetPropertyValue(propertyName, out FixedPoint fp) ? NativeValue.Number(fp) : null;

        private static decimal? ReadDistrictExactProp(BaseSimulationEntity entity, string propertyName) =>
            entity != null && entity.TryGetPropertyValue(propertyName, out FixedPoint fp) ? NativeValue.Exact(fp) : null;

        // An active exploitation can have several providers. Forward each visible
        // extension's native rule. The client determines which provider gets replaced.
        private static List<PlacementProviderDto> ReadPlacementProviders(
            object district,object settlement,Func<int,bool> sameCity)
        {
            var sources=PlacementProviders?.GetValue(district);
            if (sources==null)return null;
            var type=sources.GetType();
            var count=AccessTools.Property(type,"Count");
            var item=AccessTools.Property(type,"Item");
            if (item==null || !(count?.GetValue(sources,null) is int n) || n<0)return null;
            var seen=new HashSet<int>();
            var rows=new List<PlacementProviderDto>();
            for(int i=0;i<n;i++)
            {
                var provider=item.GetValue(sources,new object[]{i});
                if (provider==null || !DistrictSimType.IsInstanceOfType(provider) ||
                    !IsDistrictBoundToSettlement(provider,settlement) ||
                    !(PlacementPosition?.GetValue(provider) is WorldPosition pos) || !pos.IsWorldPositionValid())return null;
                int at=pos.ToTileIndex();
                if (!sameCity(at) || !seen.Add(at) ||
                    !ReferenceEquals(MiSettlementGetDistrictAt.Invoke(settlement,new object[]{at}),provider) ||
                    !(FiPlacementDistDefinition?.GetValue(provider) is DistrictDefinition def))return null;
                if (!(def is ExtensionDistrictDefinition ext))continue;
                var rule=ext.ExploitationRuleDefinition;
                if (rule==null)return null;
                var flags=NativeFlags.Read(rule.ExploitedFIMS);
                if (flags==null)return null;
                rows.Add(new PlacementProviderDto { TileIndex=at,ExploitedFims=flags });
            }
            return count.GetValue(sources,null) is int after && after==n ? rows : null;
        }

        // Seat-safe exploitation & overbuild inspection on the Unity main thread under CityRead.Locked.
        // Uses DepartmentOfTheInterior.FillExploitationTileIndicesFor + MapSafeTileFimsPublic (which
        // enforces exploration, ownership and revealed-POI filtering) and Settlement.GetDistrictAt.
        internal static ulong PopulateSeatSafeExploitationAndOverbuild(
            AIEmpire viewer, ulong city, string definition, int tileIndex, DistrictPlacementOptionDto optDto)
        {
            ulong overbuiltGuid = 0UL;
            try
            {
                var game = AISnapshots.Game;
                var world = AISnapshots.World;
                if (viewer == null || viewer.EmpireIndex < 0 || game?.ExplorationMap == null ||
                    world?.Tiles == null || world.TileInfo == null || optDto == null ||
                    tileIndex < 0 || tileIndex >= world.Tiles.Length || tileIndex >= world.TileInfo.Length ||
                    tileIndex >= game.ExplorationMap.Length || !game.IsPositionExploredFor(tileIndex, viewer.EmpireIndex))
                    return 0UL;

                var simCity = SandboxAccess.TryGetSimulationEntity(city);
                if (simCity == null || DistrictCity == null || !DistrictCity.IsInstanceOfType(simCity) ||
                    !OwnsLiveSettlement(simCity, SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex)))
                    return 0UL;

                // 1. Overbuild detection on the placement tile itself via Settlement.GetDistrictAt.
                if (MiSettlementGetDistrictAt != null && DistrictSimType != null)
                {
                    object existing = MiSettlementGetDistrictAt.Invoke(simCity, new object[] { tileIndex });
                    if (existing != null && DistrictSimType.IsInstanceOfType(existing) &&
                        IsDistrictBoundToSettlement(existing, simCity) &&
                        FiPlacementDistType?.GetValue(existing) is DistrictTypes dt &&
                        dt == DistrictTypes.Extension &&
                        FiPlacementDistDefinition?.GetValue(existing) is DistrictDefinition existingDef &&
                        !StaticString.IsNullOrEmpty(existingDef.Name))
                    {
                        optDto.OverbuiltDistrictDefinitionName = existingDef.Name.ToString();
                        if (FiPlacementSimEntityGuid?.GetValue(existing) is SimulationEntityGUID dGuid)
                            overbuiltGuid = (ulong)dGuid;
                        var be = existing as BaseSimulationEntity;
                        if (be != null)
                        {
                            optDto.OverbuiltDistrictLostFims = new FimsDto
                            {
                                Food = ReadDistrictFloatProp(be, "FoodNet"),
                                Industry = ReadDistrictFloatProp(be, "IndustryNet"),
                                Money = ReadDistrictFloatProp(be, "MoneyNet"),
                                Science = ReadDistrictFloatProp(be, "ScienceNet"),
                                Influence = ReadDistrictFloatProp(be, "InfluenceNet"),
                                Faith = ReadDistrictFloatProp(be, "FaithNet"),
                                Stability = ReadDistrictFloatProp(be, "PublicOrderNet"),
                                Pollution = ReadDistrictFloatProp(be, "PollutionNet"),
                                StealthDetection = ReadDistrictFloatProp(be, "StealthDetection")
                            };
                            optDto.OverbuiltDistrictLostFoodNetExact = ReadDistrictExactProp(be, "FoodNet");
                            optDto.OverbuiltDistrictLostIndustryNetExact = ReadDistrictExactProp(be, "IndustryNet");
                            optDto.OverbuiltDistrictLostMoneyNetExact = ReadDistrictExactProp(be, "MoneyNet");
                            optDto.OverbuiltDistrictLostScienceNetExact = ReadDistrictExactProp(be, "ScienceNet");
                            optDto.OverbuiltDistrictLostInfluenceNetExact = ReadDistrictExactProp(be, "InfluenceNet");
                            optDto.OverbuiltDistrictLostFaithNetExact = ReadDistrictExactProp(be, "FaithNet");
                            optDto.OverbuiltDistrictLostPublicOrderNetExact = ReadDistrictExactProp(be, "PublicOrderNet");
                            optDto.OverbuiltDistrictLostPollutionNetExact = ReadDistrictExactProp(be, "PollutionNet");
                            optDto.OverbuiltDistrictLostFortificationBonusExact = ReadDistrictExactProp(be, "FortificationBonus");
                            optDto.OverbuiltDistrictLostStealthDetectionExact = ReadDistrictExactProp(be, "StealthDetection");
                        }
                    }
                }

                // Do not copy ValidTile.ExploitationTiles. The renderer filters that
                // array using unredacted POIs and shared territorial modifiers.
                var catalog=AISnapshots.Data?.ConstructibleDataPerName;
                if (MiFillExploitationTiles?.IsStatic!=true || MiSettlementGetDistrictAt==null ||
                    DistrictSimType==null || catalog==null || string.IsNullOrEmpty(definition) ||
                    !catalog.TryGetValue(new StaticString(definition),out var row) ||
                    !(row.Definition is ExtensionDistrictDefinition extDef) ||
                    extDef.Name.ToString()!=definition || extDef.ExploitationRuleDefinition==null)return overbuiltGuid;

                var rule=extDef.ExploitationRuleDefinition;
                var area=new CustomTileIndexArea();
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    MiFillExploitationTiles.Invoke(null,new object[]{rule,new SimulationEntityGUID(city),tileIndex,area});
                    return true;
                }, out bool filled) || !filled)
                    return overbuiltGuid;
                int count=area.TileIndexesCount;
                if (count<0 || area.TileIndexes==null || count>area.TileIndexes.Length)return overbuiltGuid;
                bool useL1 = TryGetWorldDistrictInfoSources(out var l1World, out var l1Map, out var l1Pool, out int l1FrameBefore);
                Amplitude.Mercury.Interop.GameSnapshot.Data frame = null;
                if (!useL1)
                {
                    frame=Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData;
                    if (frame?.DistrictInfoIndexMap==null || frame.CurrentTurn!=game.Turn ||
                        frame.DistrictInfo.Data==null || frame.DistrictInfo.Length<0 ||
                        frame.DistrictInfo.Length>frame.DistrictInfo.Data.Length)return overbuiltGuid;
                }
                int mapLength = useL1 ? l1Map.Length : frame.DistrictInfoIndexMap.Length;
                bool SameCity(int at)=>IsVisibleCityPlacement(game,world,viewer.EmpireIndex,city,at,out _);
                if (!SameCity(tileIndex))return overbuiltGuid;
                var tiles=new List<PlacementExploitationDto>(count);
                var seen=new HashSet<int>();
                bool complete=true;
                for(int i=0;i<count;i++)
                {
                    int at=area.TileIndexes[i];
                    if (!seen.Add(at) || !SameCity(at) || at<0 || at>=mapLength)
                    { complete=false;continue; }
                    var raw=MapSafeTileFimsPublic(world,at,viewer);
                    if (raw==null){complete=false;continue;}
                    object district=MiSettlementGetDistrictAt.Invoke(simCity,new object[]{at});
                    int slot=useL1 ? l1Map[at] : frame.DistrictInfoIndexMap[at];
                    // GetDistrictAt returns null on a freed reference as well as an
                    // actually empty tile. Require independent evidence of absence.
                    if (district==null)
                    {
                        bool emptyConfirmed = slot == -1;
                        if (!emptyConfirmed && useL1 && slot >= 0 && slot < l1Pool.Capacity)
                        {
                            var emptyCell = l1Pool[slot];
                            emptyConfirmed = emptyCell.PoolAllocationIndex < 0 ||
                                (emptyCell.PoolAllocationIndex == slot && emptyCell.TileIndex == at &&
                                 !emptyCell.IsAllocated && emptyCell.SimulationEntityGUID == 0UL);
                        }
                        if (!emptyConfirmed){complete=false;continue;}
                        tiles.Add(new PlacementExploitationDto{
                            TileIndex=at,HasExploitationDistrict=false,RawTerrain=raw});
                        continue;
                    }
                    bool validSlot = useL1
                        ? (slot >= 0 && slot < l1Pool.Capacity && l1Map[at] == slot)
                        : (slot >= 0 && slot < frame.DistrictInfo.Length && frame.GetDistrictIndexAt(at) == slot);
                    if (!validSlot ||
                        !DistrictSimType.IsInstanceOfType(district) || !IsDistrictBoundToSettlement(district,simCity) ||
                        !(FiPlacementDistType?.GetValue(district) is DistrictTypes kind) ||
                        !(FiPlacementSimEntityGuid?.GetValue(district) is SimulationEntityGUID id) || !id.IsValid)
                    { complete=false;continue; }
                    var cell = useL1 ? l1Pool[slot] : frame.DistrictInfo[slot];
                    if (cell.PoolAllocationIndex!=slot || cell.TileIndex!=at || cell.EmpireIndex!=viewer.EmpireIndex ||
                        cell.SettlementSimulationEntityGUID!=city || cell.SimulationEntityGUID!=(ulong)id)
                    { complete=false;continue; }
                    if (kind!=DistrictTypes.Exploitation)continue;
                    if (!(FiPlacementDistExploitFims?.GetValue(district) is FIMSFlags existing))
                    { complete=false;continue; }
                    var flags=NativeFlags.Read(existing);
                    var providers=ReadPlacementProviders(district,simCity,SameCity);
                    if (flags==null || providers==null){complete=false;continue;}
                    tiles.Add(new PlacementExploitationDto{
                        TileIndex=at,HasExploitationDistrict=kind==DistrictTypes.Exploitation,RawTerrain=raw,
                        CurrentExploitFims=flags,Providers=providers});
                }
                if (!ReferenceEquals(SandboxAccess.TryGetSimulationEntity(city),simCity) ||
                    !OwnsLiveSettlement(simCity,SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex)) ||
                    !SameCity(tileIndex))return overbuiltGuid;
                if (useL1)
                {
                    if (!IsWorldDistrictInfoUnchanged(l1World, l1Map, l1Pool, l1FrameBefore))
                        return overbuiltGuid;
                }
                else
                {
                    if (!ReferenceEquals(frame,Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData) ||
                        frame.CurrentTurn!=game.Turn)
                        return overbuiltGuid;
                }
                optDto.ExploitationTiles=tiles;
                if (complete)optDto.ExploitationRuleFims=NativeFlags.Read(rule.ExploitedFIMS);
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
            }
            return overbuiltGuid;
        }

        // District and wonder previews share the same raw human evaluator. Each caller
        // verifies ownership and the settlement match before passing the current viewer.
        internal static void PopulateDistrictBreakdownFromValidTile(
            DistrictPlacementEvaluation.ValidTile vt,
            DistrictPlacementOptionDto optDto,
            AIEmpire viewer,ulong city,string definition)
        {
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (viewer == null || viewer.EmpireIndex < 0 || game == null ||
                world?.Tiles == null || world.TileInfo == null || optDto == null || vt.TileIndex != optDto.TileIndex) return;

            bool Visible(int index) => index >= 0 && index < world.Tiles.Length && index < world.TileInfo.Length &&
                game.IsPositionExploredFor(index, viewer.EmpireIndex) && game.IsPositionVisibleFor(index, viewer.EmpireIndex);
            if (vt.TileIndex<0 || vt.TileIndex>=world.Tiles.Length ||
                !game.IsPositionExploredFor(vt.TileIndex,viewer.EmpireIndex))return;
            // GetDistrictBuildTime converts an unbounded turn count to int.MinValue.
            // The subsequent fixed-point conversion wraps to zero. This field
            // alone cannot distinguish that overflow from an immediate build.
            if (vt.BuildTime > FixedPoint.Zero)
            {
                optDto.BuildTime = NativeValue.Price(vt.BuildTime);
                optDto.BuildTimeExact = NativeValue.ExactPrice(vt.BuildTime);
            }
            else if(vt.BuildTime==FixedPoint.Zero)
            {
                int? confirmed=ReadZeroDistrictTime(viewer.EmpireIndex,city,vt.TileIndex,definition);
                optDto.BuildTime=confirmed;
                optDto.BuildTimeExact=confirmed;
            }
            if (!StaticString.IsNullOrEmpty(vt.Resource) &&
                PlayerPoiName(viewer,world,vt.TileIndex).Length!=0 &&
                HasResourceAppearedForEmpire(viewer,vt.Resource.ToString()))
                optDto.BonusResource=vt.Resource.ToString();

            // Shared desktop-renderer totals, ranks and unfiltered POI yields are not seat data.
            // Directional district links have their own native operands; exploitation & overbuild
            // are assembled directly from viewer-scoped settlement/terrain reads below.
            if (vt.Synergies != null)
            {
                optDto.Synergies = new List<PlacementSynergyDto>();
                foreach (var link in vt.Synergies)
                {
                    // Same lookup as SimulationEvaluator.AddSynergyToExploitation, including world wrap.
                    int index = WorldPosition.GetTileIndexNeighbour(vt.TileIndex, link.Direction);
                    if (!Visible(index)) continue;
                    optDto.Synergies.Add(new PlacementSynergyDto
                    {
                        TileIndex = index, Direction = link.Direction.ToString(),
                        SynergyState = NativeFlags.Describe(link.SynergyState),
                        NewDistrictGains = MapFimsPublic(link.NewDistrictGains),
                        NeighbourGains = MapFimsPublic(link.NeighbourGains)
                    });
                }
            }

            PopulateSeatSafeExploitationAndOverbuild(viewer, city, definition, vt.TileIndex, optDto);

            // SR-11 (SR09-BF#3 / SR13 IL): expose native ValidTile.OverallFims & PreviousFimsOnTile
            // directly on on-demand placement previews only (never summed in C#, never populating the
            // 10 frozen 0.6.18 Fog fields) once target, exploitation tiles, resources and non-empty
            // synergy neighbours pass viewer-scope visibility checks.
            if (CanExposeNativePreviewNetDelta(vt, viewer, game, world))
            {
                optDto.NativeNetDelta = MapFimsPublic(vt.OverallFims);
                optDto.NativeExistingSiteFims = MapFimsPublic(vt.PreviousFimsOnTile);
            }
        }

        private static bool CanExposeNativePreviewNetDelta(
            DistrictPlacementEvaluation.ValidTile vt,
            AIEmpire viewer,
            Amplitude.Mercury.Interop.AI.GameSnapshot game,
            Amplitude.Mercury.Interop.AI.WorldSnapshot world)
        {
            if (viewer == null || viewer.EmpireIndex < 0 || game == null ||
                world?.Tiles == null || world.TileInfo == null ||
                vt.TileIndex < 0 || vt.TileIndex >= world.Tiles.Length || vt.TileIndex >= world.TileInfo.Length ||
                !game.IsPositionExploredFor(vt.TileIndex, viewer.EmpireIndex) ||
                IsTileUnrevealedResourceDeposit(viewer, world, vt.TileIndex, out _))
                return false;
            if (!StaticString.IsNullOrEmpty(vt.Resource) &&
                (PlayerPoiName(viewer, world, vt.TileIndex).Length == 0 ||
                 !HasResourceAppearedForEmpire(viewer, vt.Resource.ToString())))
                return false;
            if (vt.ExploitationTileCount < 0 ||
                (vt.ExploitationTileCount > 0 && (vt.ExploitationTiles == null || vt.ExploitationTileCount > vt.ExploitationTiles.Length)))
                return false;
            for (int i = 0; i < vt.ExploitationTileCount; i++)
            {
                int expIdx = vt.ExploitationTiles[i].TileIndex;
                if (expIdx < 0 || expIdx >= world.Tiles.Length || expIdx >= world.TileInfo.Length ||
                    !game.IsPositionExploredFor(expIdx, viewer.EmpireIndex) ||
                    IsTileUnrevealedResourceDeposit(viewer, world, expIdx, out _))
                    return false;
            }
            if (vt.Synergies != null)
            {
                foreach (var link in vt.Synergies)
                {
                    bool hasDelta = !link.NewDistrictGains.IsEmpty || !link.NeighbourGains.IsEmpty ||
                                    !string.Equals(NativeFlags.Describe(link.SynergyState), "None", StringComparison.Ordinal);
                    if (!hasDelta) continue;
                    int nIdx = WorldPosition.GetTileIndexNeighbour(vt.TileIndex, link.Direction);
                    if (nIdx < 0 || nIdx >= world.Tiles.Length || nIdx >= world.TileInfo.Length ||
                        !game.IsPositionExploredFor(nIdx, viewer.EmpireIndex) ||
                        !game.IsPositionVisibleFor(nIdx, viewer.EmpireIndex))
                        return false;
                }
            }
            return true;
        }
    }
}
