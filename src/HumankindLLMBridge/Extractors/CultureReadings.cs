using System;
using System.Reflection;
using System.Collections.Generic;
using HumankindArena.Contracts;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    // DepartmentOfDevelopment.RefreshNextFactionInfos sets its latch on the
    // first unlocked option. Current selectable records can subsequently change.
    internal sealed class CultureReadings
    {
        private static readonly Type Major = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo CivManagerField = SandboxType == null ? null : AccessTools.Field(SandboxType, "CivilizationsManager");
        private static readonly Type CivManagerType = CivManagerField?.FieldType ?? AccessTools.TypeByName("Amplitude.Mercury.Simulation.CivilizationsManager");
        private static readonly FieldInfo LockedFactionsField = CivManagerType == null ? null : AccessTools.Field(CivManagerType, "lockedFactionByLockingEmpireIndex");
        private static readonly FieldInfo Department = Major == null ? null : AccessTools.Field(Major,"DepartmentOfDevelopment");
        private static readonly Type Source = Department?.FieldType;
        private static readonly FieldInfo Owner = Field("Empire");
        private static readonly FieldInfo CivicOwner = Field("majorEmpire");
        private static readonly FieldInfo Civics = Field("Civics");
        private static readonly MethodInfo CivicIndex = Method("GetCivicIndex",typeof(StaticString));
        private static readonly MethodInfo CancelFlags = Method("FillCivicCancelFailureFlags",typeof(int),
            typeof(CivicActionFailureFlag).MakeByRefType());
        private static readonly FieldInfo Factions = Field("NextFactionInfos");
        private static readonly FieldInfo Stars = Field("EraStarInfoPool");
        private static readonly FieldInfo Era = Field("CurrentEraIndex");
        private static readonly FieldInfo Unlocked = Field("isNextEraUnlocked");
        private static readonly FieldInfo Choice = Field("nextFactionName");
        private static readonly FieldInfo Confirmed = Field("isNextFactionConfirmed");
        private static readonly MethodInfo Count = Method("GetNumberOfUnlockedFactionInfos",Type.EmptyTypes);
        private static readonly MethodInfo Confirm = Method("ValidateOrderConfirmChangeFaction",typeof(OrderConfirmChangeFaction));
        private static readonly MethodInfo Cancel = Method("ValidateOrderCancelChangeFaction",typeof(OrderCancelChangeFaction));
        private static FieldInfo Field(string name) => Source == null ? null : AccessTools.Field(Source,name);
        private static MethodInfo Method(string name,params Type[] args) =>
            Source == null ? null : AccessTools.Method(Source,name,args);

        internal bool? EraUnlocked, IsConfirmed, CanConfirm, CanCancel;
        internal int? UnlockedCount;
        internal StaticString? NextName;

        // Both native ValidateOrder methods read only nextFactionName and
        // isNextFactionConfirmed. They neither post an order nor change a field.
        private static bool? Button(object department,MethodInfo validate,object order)
        {
            try {return validate?.Invoke(department,new[]{order}) as bool?;}
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // CivicSnapshot.Synchronize calls this same method for the local player.
        // Bind the viewer, active choice and current civic before reading its cancellation flags.
        internal static string ReadCancelFlags(int viewer,StaticString name,StaticString choice,string status)
        {
            if (viewer<0 || StaticString.IsNullOrEmpty(name) || StaticString.IsNullOrEmpty(choice) ||
                (status!="Enacted" && status!="Frozen") || CancelFlags==null) return null;
            try
            {
                var actor=SandboxAccess.TryGetSimMajorEmpire(viewer);
                var department=actor==null?null:Department?.GetValue(actor);
                if (department==null || !ReferenceEquals(Owner?.GetValue(department),actor) ||
                    !ReferenceEquals(CivicOwner?.GetValue(department),actor) ||
                    !(CivicIndex?.Invoke(department,new object[]{name}) is int index) || index<0) return null;
                var list=Civics?.GetValue(department);
                var data=list?.GetType().GetField("Data");
                var frame=list?.GetType().GetField("Frame");
                if (!(frame?.GetValue(list) is int before) || !(data?.GetValue(list) is Array rows) ||
                    index>=rows.Length) return null;
                var row=rows.GetValue(index);
                var type=row.GetType();
                if (!(type.GetField("CivicDefinition")?.GetValue(row) is Amplitude.Mercury.Data.Simulation.CivicDefinition def) ||
                    def.Name!=name || def.GetChoiceIndex(choice)<0 ||
                    !(type.GetField("ActiveChoiceName")?.GetValue(row) is StaticString active) || active!=choice ||
                    type.GetField("CivicStatus")?.GetValue(row)?.ToString()!=status) return null;
                var args=new object[]{index,CivicActionFailureFlag.None};
                CancelFlags.Invoke(department,args);
                var after=Civics.GetValue(department);
                if (!Equals(frame.GetValue(after),before) || !ReferenceEquals(data.GetValue(after),rows)) return null;
                return NativeFlags.Describe(args[1]);
            }
            catch (Exception) { SocietyRead.Unavailable(); return null; }
        }

        // Pure read-only B5 orphaned-lock detector helper: filters strictly to viewerEmpireIndex (zero mutation, zero foreign leak).
        // Excludes CurrentFactionName, NextFactionName, AND HistoricalFactionNames because HUMANKIND permanently locks
        // an empire's prior Era 1..N-1 cultures inside lockedFactionByLockingEmpireIndex.
        internal static List<string> FindOwnOrphanedCultureLocks(
            IEnumerable<KeyValuePair<string, int>> locks,
            int viewerEmpireIndex,
            string currentFactionName,
            string nextFactionName,
            IEnumerable<string> historicalFactionNames = null)
        {
            var warnings = new List<string>();
            if (locks == null || viewerEmpireIndex < 0)
                return warnings;
            HashSet<string> historical = null;
            if (historicalFactionNames != null)
            {
                historical = new HashSet<string>(StringComparer.Ordinal);
                foreach (string h in historicalFactionNames)
                {
                    if (!string.IsNullOrEmpty(h))
                        historical.Add(h);
                }
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in locks)
            {
                if (kv.Value != viewerEmpireIndex) continue;
                string cultureName = kv.Key;
                if (string.IsNullOrEmpty(cultureName)) continue;
                if (string.Equals(cultureName, currentFactionName, StringComparison.Ordinal) ||
                    string.Equals(cultureName, nextFactionName, StringComparison.Ordinal) ||
                    (historical != null && historical.Contains(cultureName)))
                    continue;
                if (seen.Add(cultureName))
                    warnings.Add("CultureLockLeak:" + cultureName);
            }
            return warnings;
        }

        // Read-only B5 orphaned-lock scan over CivilizationsManager.lockedFactionByLockingEmpireIndex for viewer only.
        // Fail-closed when manager/field is unavailable (no mutation, never materializes foreign lock entries).
        internal static void ReadOwnOrphanedCultureLocks(EmpireCompleteHumanView view)
        {
            if (view?.Meta == null || view.EraAndCulture == null || view.Meta.EmpireIndex < 0) return;
            if (CivManagerField == null || !CivManagerField.IsStatic || LockedFactionsField == null)
            {
                view.DiagnosticsWarnings.Add("CultureLocks.ManagerUnavailable");
                return;
            }
            try
            {
                object manager = CivManagerField.GetValue(null);
                if (manager == null)
                {
                    view.DiagnosticsWarnings.Add("CultureLocks.ManagerUnavailable");
                    return;
                }
                if (!(LockedFactionsField.GetValue(manager) is Dictionary<StaticString, int> dict) || dict.Count == 0)
                    return;
                int viewer = view.Meta.EmpireIndex;
                var ownEntries = new List<KeyValuePair<string, int>>();
                foreach (var kv in dict)
                {
                    if (kv.Value != viewer) continue;
                    if (!StaticString.IsNullOrEmpty(kv.Key))
                        ownEntries.Add(new KeyValuePair<string, int>(kv.Key.ToString(), kv.Value));
                }
                List<string> leaks = FindOwnOrphanedCultureLocks(
                    ownEntries,
                    viewer,
                    view.EraAndCulture.CurrentFactionName,
                    view.EraAndCulture.NextFactionName,
                    view.EraAndCulture.HistoricalFactionNames);
                if (leaks.Count == 0) return;
                if (view.EraAndCulture.CultureLockLeakWarnings == null)
                    view.EraAndCulture.CultureLockLeakWarnings = new List<string>();
                for (int i = 0; i < leaks.Count; i++)
                {
                    if (!view.EraAndCulture.CultureLockLeakWarnings.Contains(leaks[i]))
                        view.EraAndCulture.CultureLockLeakWarnings.Add(leaks[i]);
                }
            }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        // The AI projection drops LockingEmpireIndex. Check the same ordered pool of allocated rows.
        internal static void ReadCultureLocks(EmpireCompleteHumanView view)
        {
            ReadOwnOrphanedCultureLocks(view);
            var options=view.EraAndCulture.NextEraCultureOptions;
            if (options.Count==0) return;
            try
            {
                var actor=SandboxAccess.TryGetSimMajorEmpire(view.Meta.EmpireIndex);
                var department=actor==null?null:Department?.GetValue(actor);
                if (department==null || !ReferenceEquals(Owner?.GetValue(department),actor) ||
                    Era?.GetValue(department) as int? != view.EraAndCulture.CurrentEraIndex ||
                    !(Factions?.GetValue(department) is Amplitude.Mercury.PoolAllocator<NextFactionInfo> pool)) return;
                int frame=pool.Frame, n=0;
                var locks=new int?[options.Count];
                var keys=new HashSet<string>(StringComparer.Ordinal);
                for (int i=0;i<pool.Capacity;i++)
                {
                    var row=pool[i];
                    if (row.PoolAllocationIndex<0) continue;
                    if (row.PoolAllocationIndex!=i || n>=options.Count) { view.DiagnosticsWarnings.Add("CultureLocks.PoolMismatch"); return; }
                    var option=options[n];
                    if (option.FactionName!=row.FactionDefinitionName.ToString() ||
                        option.Status!=row.Status.ToString() || !keys.Add(option.FactionName)) { view.DiagnosticsWarnings.Add("CultureLocks.PoolMismatch"); return; }
                    if ((row.Status & FactionStatus.LockedByOthers)!=0 &&
                        SocietyVisibility.VisibleCultureLock(view.Meta,option,row.LockingEmpireIndex))
                        locks[n]=row.LockingEmpireIndex;
                    n++;
                }
                if (n!=options.Count || frame!=pool.Frame || !ReferenceEquals(Factions.GetValue(department),pool)) { view.DiagnosticsWarnings.Add("CultureLocks.PoolMismatch"); return; }
                for (int i=0;i<n;i++) options[i].LockingEmpireIndex=locks[i];
            }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        // Same owner and allocation table as the current EmpireInfo copy.
        // Transfer only allocated rows and clone the three mutable buffers
        // before the second identity/frame check. Never refresh game state.
        internal static EraStarInfo[] StarDetails(int viewer,int expectedEra)
        {
            try
            {
                var owner=SandboxAccess.TryGetSimMajorEmpire(viewer);
                var department=owner==null?null:Department?.GetValue(owner);
                bool Bound()=>department!=null && ReferenceEquals(Owner?.GetValue(department),owner) &&
                    ReferenceEquals(CivicOwner?.GetValue(department),owner) &&
                    Era?.GetValue(department) as int? == expectedEra;
                if (!Bound() || !(Stars?.GetValue(department) is Amplitude.Mercury.PoolAllocator<EraStarInfo> pool))
                    return null;
                int frame=pool.Frame;
                var result=new EraStarInfo[pool.Capacity];
                for (int i=0;i<result.Length;i++)
                {
                    var row=pool[i];
                    if (row.PoolAllocationIndex<0) { result[i].PoolAllocationIndex=row.PoolAllocationIndex; continue; }
                    if (row.PoolAllocationIndex!=i)return null;
                    row.Thresholds=(FixedPoint[])row.Thresholds?.Clone();
                    row.UnlockedRewards=(FixedPoint[])row.UnlockedRewards?.Clone();
                    row.UnlockTurn=(int[])row.UnlockTurn?.Clone();
                    result[i]=row;
                }
                if (!Bound() || !ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !ReferenceEquals(department,Department.GetValue(owner)) || !ReferenceEquals(pool,Stars.GetValue(department)) ||
                    frame!=pool.Frame || result.Length!=pool.Capacity) return null;
                return result;
            }
            catch (Exception) { SocietyRead.Unavailable(); return null; }
        }

        internal static CultureReadings Read(int viewer,int? expectedEra=null)
        {
            var facts=new CultureReadings();
            try
            {
                var empire=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (empire==null) return facts;
                var department=Department?.GetValue(empire);
                bool Bound() => department!=null && ReferenceEquals(Owner?.GetValue(department),empire) &&
                    ReferenceEquals(CivicOwner?.GetValue(department),empire) &&
                    ReferenceEquals(Department?.GetValue(empire),department) &&
                    (!expectedEra.HasValue || Era?.GetValue(department) as int? == expectedEra);
                if (!Bound())return facts;
                facts.EraUnlocked=Unlocked?.GetValue(department) as bool?;
                var name=Choice?.GetValue(department) as StaticString?;
                var confirmed=Confirmed?.GetValue(department) as bool?;
                bool? canConfirm=Button(department,Confirm,new OrderConfirmChangeFaction());
                bool? canCancel=Button(department,Cancel,new OrderCancelChangeFaction());
                int? unlockedCount=Count?.Invoke(department,null) is int u && u>=0 ? (int?)u : null;
                if (!Bound() || !ReferenceEquals(empire,SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    return new CultureReadings();
                if (name.HasValue && confirmed.HasValue && name.Equals(Choice.GetValue(department)) &&
                    confirmed.Equals(Confirmed.GetValue(department)))
                {
                    facts.NextName=name;
                    facts.IsConfirmed=confirmed;
                    facts.CanConfirm=canConfirm;
                    facts.CanCancel=canCancel;
                }
                if (unlockedCount == int.MaxValue) unlockedCount = null;
                facts.UnlockedCount=unlockedCount;
            }
            catch (Exception) { SocietyRead.Unavailable(); }
            return facts;
        }
    }
}
