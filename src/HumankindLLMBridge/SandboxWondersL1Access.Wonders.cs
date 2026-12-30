using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Companion partial for <see cref="SandboxWondersL1Access"/>: wonder table reads, claim/unclaim/place
    /// predicates, placement tooltip lookups, EWC container access, and shared reflection helpers.
    /// </summary>
    internal static partial class SandboxWondersL1Access
    {
        // ArtificialWonder struct fields (resolved lazily from the runtime element type).
        private static FieldInfo _fiWonderDefinition, _fiWonderStatus, _fiWonderClaimer, _fiWonderEraClaimed;
        private static FieldInfo _fiWonderCurrentEmpire, _fiWonderSettlementGuid, _fiWonderWorldPosition, _fiWonderEwcIndex;
        private static bool _wonderFieldsResolved;

        /// <summary>One L1 <c>Simulation.ArtificialWonder</c> row copied out of the manager array.</summary>
        internal struct WonderL1View
        {
            public int Index;
            public bool HasDefinition;
            public ArtificialWonderDefinition Definition;
            public string DefinitionName;
            public int StatusRaw;
            public string StatusName;
            public int ClaimerEmpireIndex;
            public int CurrentEmpireIndex;
            public int EraAtWhichItWasClaimed;
            public ulong SettlementGuid;
            public bool HasWorldPosition;
            public int Column;
            public int Row;
            public int TileIndex;
            public int EmpireWideConstructionIndex;
        }

        /// <summary>Null-safe cached field lookup (a missing game version member must degrade, never throw in the cctor).</summary>
        private static FieldInfo SafeField(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            try
            {
                return AccessTools.Field(type, name);
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        private static MethodInfo FindMethod(Type type, string name, Func<ParameterInfo[], bool> predicate)
        {
            if (type == null) return null;
            try
            {
                var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                              BindingFlags.Static | BindingFlags.FlattenHierarchy);
                for (int i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    if (!string.Equals(method.Name, name, StringComparison.Ordinal)) continue;
                    if (predicate == null || predicate(method.GetParameters())) return method;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                // fail-open
            }
            return null;
        }

        private static FieldInfo FindInstanceField(Type type, string name)
        {
            if (type == null) return null;
            try
            {
                return AccessTools.Field(type, name);
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        /// <summary>
        /// L1 <c>Sandbox.Empires[empireIndex]</c> (the same mapping the engine request paths use);
        /// falls back to <c>Sandbox.MajorEmpires[empireIndex]</c>.
        /// </summary>
        internal static object TryGetSimEmpire(int empireIndex)
        {
            if (empireIndex < 0) return null;
            try
            {
                var empires = FiEmpires?.GetValue(null) as Array;
                if (empires != null && empireIndex < empires.Length)
                {
                    var empire = empires.GetValue(empireIndex);
                    if (empire != null) return empire;
                }
                var majors = FiMajorEmpires?.GetValue(null) as Array;
                if (majors != null && empireIndex < majors.Length)
                    return majors.GetValue(empireIndex);
            }
            catch
            {
                SocietyRead.Unavailable();
                // fail-open
            }
            return null;
        }

        // ArtificialWondersWindow.Refresh hides the era-locked card even if other flags are set.
        // Bind names through the manager's own lookup. AI claim flags may be from an earlier frame.
        internal static bool ReadVisibleClaim(int viewer, StaticString name, out bool available, out string flags)
        {
            available=false;
            flags=null;
            try
            {
                var major=SandboxAccess.TryGetSimMajorEmpire(viewer);
                var manager=FiWonderManager?.GetValue(null);
                if (major==null || manager==null || MiCanClaimWonder==null || StaticString.IsNullOrEmpty(name) ||
                    !(FiWonderIndexByName?.GetValue(manager) is Dictionary<StaticString,int> indices) ||
                    !indices.TryGetValue(name,out int index) || index<0)return false;
                object[] args={major,index,ArtificialWonderFailureFlags.None};
                if (!(MiCanClaimWonder.Invoke(manager,args) is bool valid) ||
                    !(args[2] is ArtificialWonderFailureFlags native) ||
                    (native & (ArtificialWonderFailureFlags.ArtificialWonderLockedByEra |
                        ArtificialWonderFailureFlags.Undefined))!=ArtificialWonderFailureFlags.None ||
                    !ReferenceEquals(major,SandboxAccess.TryGetSimMajorEmpire(viewer)))return false;
                available=valid;
                flags=NativeFlags.Describe(native);
                return true;
            }
            catch (Exception) { SocietyRead.Unavailable(); return false; }
        }

        /// <summary>Reads every L1 <c>ArtificialWonder</c> row from the manager's <c>ArtificialWonders</c> array.</summary>
        internal static bool TryGetWonders(out List<WonderL1View> wonders)
        {
            wonders = new List<WonderL1View>();
            try
            {
                var manager = FiWonderManager?.GetValue(null);
                if (manager == null || FiManagerWonders == null) return false;
                var frame = FiManagerWonders.GetValue(manager);
                if (frame == null) return false;
                var dataField = AccessTools.Field(frame.GetType(), "Data");
                if (dataField == null) return false;
                var data = dataField.GetValue(frame) as Array;
                if (data == null || !(AccessTools.Property(frame.GetType(),"Length")?.GetValue(frame,null) is int length) ||
                    length<0 || length>data.Length) return false;

                if (!_wonderFieldsResolved)
                {
                    var elementType = data.GetType().GetElementType();
                    _fiWonderDefinition = FindInstanceField(elementType, "ArtificialWonderDefinition");
                    _fiWonderStatus = FindInstanceField(elementType, "Status");
                    _fiWonderClaimer = FindInstanceField(elementType, "ClaimerEmpireIndex");
                    _fiWonderEraClaimed = FindInstanceField(elementType, "EraAtWhichItWasClaimed");
                    _fiWonderCurrentEmpire = FindInstanceField(elementType, "CurrentEmpireIndex");
                    _fiWonderSettlementGuid = FindInstanceField(elementType, "SettlementGUID");
                    _fiWonderWorldPosition = FindInstanceField(elementType, "WorldPosition");
                    _fiWonderEwcIndex = FindInstanceField(elementType, "EmpireWideConstructionIndex");
                    _wonderFieldsResolved = true;
                }
                if (_fiWonderDefinition == null || _fiWonderStatus == null) return false;

                for (int i = 0; i < length; i++)
                {
                    object boxed;
                    try { boxed = data.GetValue(i); }
                    catch { SocietyRead.Unavailable(); continue; }
                    if (boxed == null) continue;

                    var view = new WonderL1View { Index = i, ClaimerEmpireIndex = -1, CurrentEmpireIndex = -1, EraAtWhichItWasClaimed = -1, EmpireWideConstructionIndex = -1 };
                    try
                    {
                        view.Definition = _fiWonderDefinition.GetValue(boxed) as ArtificialWonderDefinition;
                        view.HasDefinition = view.Definition != null && !StaticString.IsNullOrEmpty(view.Definition.Name);
                        view.DefinitionName = view.HasDefinition ? view.Definition.Name.ToString() : string.Empty;
                        var status = _fiWonderStatus.GetValue(boxed);
                        view.StatusRaw = status != null ? Convert.ToInt32(status) : -1;
                        view.StatusName = status != null ? status.ToString() : string.Empty;
                        view.ClaimerEmpireIndex = ReadInt(_fiWonderClaimer, boxed, -1);
                        view.CurrentEmpireIndex = ReadInt(_fiWonderCurrentEmpire, boxed, -1);
                        view.EraAtWhichItWasClaimed = ReadInt(_fiWonderEraClaimed, boxed, -1);
                        view.EmpireWideConstructionIndex = ReadInt(_fiWonderEwcIndex, boxed, -1);
                        view.SettlementGuid = ReadSimulationEntityGuid(_fiWonderSettlementGuid, boxed);
                        var wpObj = _fiWonderWorldPosition?.GetValue(boxed);
                        if (wpObj is WorldPosition wp && wp.IsWorldPositionValid())
                        {
                            view.HasWorldPosition = true;
                            view.Column = wp.Column;
                            view.Row = wp.Row;
                            view.TileIndex = wp.ToTileIndex();
                        }
                        else
                        {
                            view.Column = -1;
                            view.Row = -1;
                            view.TileIndex = -1;
                        }
                    }
                    catch
                    {
                        SocietyRead.Unavailable();
                        continue;
                    }
                    wonders.Add(view);
                }
                return wonders.Count > 0;
            }
            catch
            {
                SocietyRead.Unavailable();
                wonders = new List<WonderL1View>();
                return false;
            }
        }

        private static int ReadInt(FieldInfo field, object boxed, int defaultValue)
        {
            if (field == null || boxed == null) return defaultValue;
            try
            {
                var value = field.GetValue(boxed);
                return value != null ? Convert.ToInt32(value) : defaultValue;
            }
            catch
            {
                SocietyRead.Unavailable();
                return defaultValue;
            }
        }

        private static ulong ReadSimulationEntityGuid(FieldInfo field, object boxed)
        {
            if (field == null || boxed == null) return 0UL;
            try
            {
                var value = field.GetValue(boxed);
                if (value is SimulationEntityGUID guid) return (ulong)guid;
                return value != null ? Convert.ToUInt64(value) : 0UL;
            }
            catch
            {
                SocietyRead.Unavailable();
                return 0UL;
            }
        }

        /// <summary>
        /// Engine claim predicate (human wonder panel same predicate): returns the failure flags string
        /// (<c>None</c> = claimable). <paramref name="canClaim"/> is the engine boolean.
        /// </summary>
        internal static bool ReadClaimCheck(int seat,string name,bool remove,out bool? valid,out EngineFlags observation)
        {
            valid=null;
            observation=null;
            if (!TryGetWonders(out var choices))return false;
            var matches=choices.FindAll(w=>w.DefinitionName==name && w.Index>=0);
            if (matches.Count!=1 || !ReadVisibleClaim(seat,matches[0].Definition.Name,out _,out _))return false;
            var owner=TryGetSimEmpire(seat);
            var manager=FiWonderManager?.GetValue(null);
            var method=remove ? MiCanUnclaimWonder : MiCanClaimWonder;
            if (manager==null || owner==null || method==null)return false;
            object[] args={owner,matches[0].Index,ArtificialWonderFailureFlags.None};
            valid=method.Invoke(manager,args) as bool?;
            observation=NativeFlags.Read(args[2]);
            return valid.HasValue || observation!=null;
        }

        // DistrictPlacementPrerequisitesTooltipBrick and ArtificialWondersWindow_Selection
        // look up the current card's exact definition. The database contains no site list.
        internal static string ReadPlacementText(DistrictDefinition definition, out string special)
        {
            special=null;
            if (definition==null || StaticString.IsNullOrEmpty(definition.Name))return null;
            try
            {
                var db=Amplitude.Framework.Databases.GetDatabase<Amplitude.Mercury.Interop.DistrictEvaluation>(false);
                if (db==null || !db.TryGetValue(definition.Name,out var row) || row==null ||
                    row.DistrictDefinitionName!=definition.Name)return null;
                if (definition is ArtificialWonderDefinition && !string.IsNullOrWhiteSpace(row.SpecialEffectsTranslationCache))
                    special=row.SpecialEffectsTranslationCache;
                return string.IsNullOrWhiteSpace(row.PlacementTranslationCache) ? null : row.PlacementTranslationCache;
            }
            catch (Exception) { SocietyRead.Unavailable();return null; }
        }

        // A claim is necessary for the normal construction cursor. Read the manager's
        // predicate for this viewer and the one matching live wonder.
        internal static bool OwnWonderPlacement(int viewer, ArtificialWonderDefinition definition)
        {
            if (viewer<0 || definition==null || !ReadVisibleClaim(viewer,definition.Name,out _,out _) ||
                !TryGetWonders(out var choices))return false;
            var name=definition.Name.ToString();
            var matches=choices.FindAll(w=>w.DefinitionName==name && w.Index>=0);
            return matches.Count==1 && matches[0].ClaimerEmpireIndex==viewer &&
                matches[0].StatusRaw==(int)ArtificialWonderStatuses.Claimed &&
                TryCanPlaceWonder(viewer,matches[0].Index,out bool allowed) && allowed;
        }

        internal static bool TryGetClaimFlags(int empireIndex, int wonderIndex, out bool canClaim, out string failureFlags)
            => TryInvokeWonderFlagsPredicate(MiCanClaimWonder, empireIndex, wonderIndex, out canClaim, out failureFlags);

        /// <summary>Engine unclaim predicate (<c>ArtificialWonderNotClaimed/NotClaimedByYou/TooLateToUnclaim</c>).</summary>
        internal static bool TryGetUnclaimFlags(int empireIndex, int wonderIndex, out bool canUnclaim, out string failureFlags)
            => TryInvokeWonderFlagsPredicate(MiCanUnclaimWonder, empireIndex, wonderIndex, out canUnclaim, out failureFlags);

        private static bool TryInvokeWonderFlagsPredicate(MethodInfo method, int empireIndex, int wonderIndex,
            out bool result, out string failureFlags)
        {
            result = false;
            failureFlags = string.Empty;
            if (method == null || wonderIndex < 0) return false;
            try
            {
                var empire = TryGetSimEmpire(empireIndex);
                var manager = FiWonderManager?.GetValue(null);
                if (empire == null || manager == null) return false;
                object[] args = { empire, wonderIndex, ArtificialWonderFailureFlags.None };
                var ret = method.Invoke(manager, args);
                result = ret is bool b && b;
                failureFlags = NativeFlags.Describe(args[2]) ?? string.Empty;
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>Engine global "can claim any wonder" predicate; flags empty/None when claimable.</summary>
        internal static bool TryGetClaimAnyFlags(int empireIndex, out bool canClaimAny, out string failureFlags)
        {
            canClaimAny = false;
            failureFlags = string.Empty;
            if (MiCanClaimAnyWonder == null) return false;
            try
            {
                var empire = TryGetSimEmpire(empireIndex);
                var manager = FiWonderManager?.GetValue(null);
                if (empire == null || manager == null) return false;
                object[] args = { empire, ArtificialWonderFailureFlags.None };
                var ret = MiCanClaimAnyWonder.Invoke(manager, args);
                canClaimAny = ret is bool b && b;
                failureFlags = NativeFlags.Describe(args[1]) ?? string.Empty;
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// L1 <c>CanEmpireBuildArtificialWonder(Empire, int)</c>: true only when the wonder is Claimed by the viewer
        /// (i.e. the viewer still has to place it) - exactly the "can place claimed wonder now" predicate.
        /// </summary>
        internal static bool TryCanPlaceWonder(int empireIndex, int wonderIndex, out bool canPlace)
        {
            canPlace = false;
            if (MiCanBuildWonder == null || wonderIndex < 0) return false;
            try
            {
                var empire = TryGetSimEmpire(empireIndex);
                var manager = FiWonderManager?.GetValue(null);
                if (empire == null || manager == null) return false;
                var ret = MiCanBuildWonder.Invoke(manager, new object[] { empire, wonderIndex });
                canPlace = ret is bool b && b;
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// Viewer influence threshold needed to claim a wonder: L1 <c>MajorEmpire.WonderCulturalThreshold.Value</c>
        /// (the AI snapshot field <c>WonderInfluenceThreshold</c> mirrors the same CurrentValue).
        /// </summary>
        internal static bool TryGetWonderInfluenceThreshold(int empireIndex, out decimal? threshold)
        {
            threshold = null;
            if (FiMajorWonderThreshold == null) return false;
            try
            {
                var empire = TryGetSimEmpire(empireIndex);
                if (empire == null) return false;
                var property = FiMajorWonderThreshold.GetValue(empire);
                if (property == null) return false;
                var propertyType = property.GetType();
                // v0.6.9 (#1): MajorEmpire.WonderCulturalThreshold is Simulation.Property/EditableProperty whose Value
                // is a Property (never a Field). Query Property first so HarmonyX never emits Property.value warnings.
                var valueProperty = AccessTools.Property(propertyType, "Value");
                if (valueProperty == null) return false;
                object value = valueProperty.GetValue(property, null);
                if (value is FixedPoint fixedValue)
                {
                    threshold=NativeValue.ExactPrice(fixedValue);
                    return threshold.HasValue;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                // fail-open
            }
            return false;
        }

        private static bool TryGetEwcContainer(out Array container)
        {
            container = null;
            try
            {
                var world = FiWorld?.GetValue(null);
                if (world == null || FiWorldEwcPool == null) return false;
                var pool = FiWorldEwcPool.GetValue(world);
                if (pool == null) return false;
                var containerField = AccessTools.Field(pool.GetType(), "container");
                if (containerField == null) return false;
                container = containerField.GetValue(pool) as Array;
                return container != null;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// L1 lookup used by <c>MapAndSettlementExtractor</c> participation/queue rows: resolves the viewer's
        /// parent empire-wide construction (by parent definition name or participation definition name) and
        /// returns the engine authoritative total cost / invested amount.
        /// </summary>
        internal static bool TryFindOwnEwcForParticipation(
            int empireIndex,
            string parentDefinitionName,
            string participationDefinitionName,
            out decimal? cost,
            out decimal? invested,
            out int poolAllocationIndex)
        {
            cost = null;
            invested = null;
            poolAllocationIndex = -1;
            if (!TryGetEwcRows(out var rows)) return false;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.EmpireIndex != empireIndex || !row.HasDefinition || row.PoolAllocationIndex < 0 ||
                    (row.StatusRaw != (int)EmpireWideConstructionStatuses.InConstruction &&
                     row.StatusRaw != (int)EmpireWideConstructionStatuses.Freezed)) continue;
                bool matched = (!string.IsNullOrEmpty(parentDefinitionName) &&
                                string.Equals(row.DefinitionName, parentDefinitionName, StringComparison.OrdinalIgnoreCase)) ||
                               (!string.IsNullOrEmpty(participationDefinitionName) &&
                                string.Equals(row.ParticipationDefinitionName, participationDefinitionName, StringComparison.OrdinalIgnoreCase));
                if (!matched) continue;
                if (poolAllocationIndex >= 0) return false; // Multiple live parents cannot identify this participation.
                cost = row.CostExact;
                invested = row.InvestedExact;
                poolAllocationIndex = row.PoolAllocationIndex;
            }
            return poolAllocationIndex >= 0 && cost >= 0 && invested >= 0;
        }

        private static bool EwcDefinitionMatches(EmpireWideConstructionDefinition definition, string parentDefinitionName,
            string participationDefinitionName)
        {
            if (definition == null) return false;
            if (!string.IsNullOrEmpty(parentDefinitionName) &&
                string.Equals(definition.Name.ToString(), parentDefinitionName, StringComparison.OrdinalIgnoreCase))
                return true;
            return !StaticString.IsNullOrEmpty(definition.ParticipationDefinitionName) &&
                   !string.IsNullOrEmpty(participationDefinitionName) &&
                   string.Equals(definition.ParticipationDefinitionName.ToString(), participationDefinitionName,
                       StringComparison.OrdinalIgnoreCase);
        }

    }
}
