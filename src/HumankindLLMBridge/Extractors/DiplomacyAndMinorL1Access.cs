using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using SimDiplomaticAction = Amplitude.Mercury.Data.Simulation.DiplomaticAction;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Read-only L1 (Amplitude.Mercury.Simulation.*) accessors used by the diplomacy extractor (T2).
    ///
    /// FoW / fairness rules honoured here:
    ///  - Every lookup starts from the VIEWER's own MajorEmpire (Sandbox.MajorEmpires[viewer]) and walks only
    ///    the viewer's own DiplomaticRelation / DiplomaticAmbassy. No other empire's private AI state is read.
    ///  - The interop UI snapshots that are only populated for the local (E0) empire or the mouse cursor
    ///    (DiplomaticSnapshot / DiplomaticCursorSnapshot / InternationalSnapshot / MinorPatronageSnapshot) are
    ///    deliberately NOT used. The values derived here are exactly what those UI paths compute from L1
    ///    (verified by disassembling DiplomaticRelationDetailInfo.Synchronize / DiplomaticEmbassy.Synchronize):
    ///      * WarScore             : DiplomaticRelation.GetWarScoreFor(empireIndex)      (== DiplomaticMoralInfo.WarScore)
    ///      * action war-support    : DiplomaticMoralHelper.GetMoralGainAndLoss(ambassy, action, ...)
    ///      * war-declare threshold : DiplomaticAmbassy.DeclareSurpriseWarMoralThreshold
    ///      * destination state     : BaseDiplomaticState.FindDestinationStateFor(action)
    ///      * PatronageLevelApplied : MinorToMajorRelation.PatronageLevelApplied (same field the human
    ///                                PatronageRelationWithMajor snapshot copies)
    /// All members are internal in the game assembly, hence the cached reflection. Every call is failure
    /// tolerant: on any problem (sandbox not available, type stripped, mid-mutation) it returns false and the
    /// extractor falls back to conservative values instead of fabricating data.
    /// </summary>
    internal static partial class DiplomacyL1Access
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type SimEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type SimMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SimRelationType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
        internal static readonly Type SimAmbassyType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAmbassy");
        internal static readonly Type SimMinorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorEmpire");
        internal static readonly Type SimMinorRelationType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorToMajorRelation");
        private static readonly Type MoralHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticMoralHelper");
        private static readonly Type BaseDiplomaticStateType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BaseDiplomaticState");
        private static readonly Type ArmyActionHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
        private static readonly Type DeptForeignAffairsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");

        private static readonly FieldInfo FiMajorDeptForeignAffairs = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "DepartmentOfForeignAffairs")
            : null;
        private static readonly FieldInfo FiMajorOccupiedCityCount = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "OccupiedCityCount")
            : null;
        private static readonly MethodInfo MiCanLaunchNuclearStrikeAgainst = DeptForeignAffairsType != null
            ? AccessTools.Method(DeptForeignAffairsType, "CanLaunchNuclearStrikeAgainst", new[] { typeof(int) })
            : null;
        private static readonly MethodInfo MiFillRentArmyFailures = FindFillRentArmyFailures();

        private static class ActionPreview
        {
            private static readonly Type Helper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelationHelper");
            internal static readonly MethodInfo Keep=Helper==null || SimAmbassyType==null ? null :
                AccessTools.Method(Helper,"CalculateWarScoreToSaveForNextTime",new[]{typeof(FixedPoint),SimAmbassyType});
            internal static readonly MethodInfo Gain=DeptForeignAffairsType==null ? null :
                AccessTools.Method(DeptForeignAffairsType,"GetDiplomaticActionLeverageGainWith",
                    new[]{typeof(int),typeof(int),typeof(SimDiplomaticAction)});
            internal static readonly FieldInfo Left=SimRelationType==null?null:AccessTools.Field(SimRelationType,"LeftEmpireIndex");
            internal static readonly FieldInfo Right=SimRelationType==null?null:AccessTools.Field(SimRelationType,"RightEmpireIndex");
        }

        // Matches DiplomaticScreen_ActionItem::Refresh / DiplomaticRelationDetailInfo::Synchronize:
        // forward war-score save previews during direct bilateral war and surprise-war leverage gain
        // for met living peers regardless of current action availability flags.
        internal static void ReadActionPreview(HumankindArena.Contracts.DiplomaticActionOptionDto row,
            SimDiplomaticAction action, int viewer, int peer, object relation, object own, bool directWar)
        {
            if (row==null || viewer<0 || peer<0 || viewer==peer || relation==null || own==null) return;
            try
            {
                if (ActionPreview.Left?.GetValue(relation) is not int left ||
                    ActionPreview.Right?.GetValue(relation) is not int right ||
                    !(left==viewer && right==peer || left==peer && right==viewer)) return;
                if (action==SimDiplomaticAction.DeclareSurpriseWar && ActionPreview.Gain?.IsStatic==true &&
                    SnapshotSyncHook.IsOnSandboxSyncThread &&
                    ActionPreview.Gain.Invoke(null,new object[]{viewer,peer,action}) is FixedPoint gain && gain.Raw!=0)
                    row.OtherEmpiresLeverageGain=NativeValue.Exact(gain);
                if (action!=SimDiplomaticAction.ProposeEndWarTreaty || !directWar ||
                    ActionPreview.Keep?.IsStatic!=true || MiGetEmpireEmbassy==null || MiGetWarScoreFor==null ||
                    !(FiRelationCurrentState?.GetValue(relation) is DiplomaticStateType.War)) return;
                object other=MiGetEmpireEmbassy.Invoke(relation,new object[]{peer});
                if (other==null || ReferenceEquals(own,other)) return;
                decimal? Read(int index,object embassy)
                {
                    if (MiGetWarScoreFor.Invoke(relation,new object[]{index}) is not FixedPoint score ||
                        !NativeValue.Present(score)) return null;
                    return ActionPreview.Keep.Invoke(null,new object[]{score,embassy}) is FixedPoint keep
                        ? NativeValue.Exact(keep) : null;
                }
                // Always pair viewer's war score with viewer's embassy and peer's war score with peer's embassy,
                // regardless of whether viewer is LeftEmpireIndex or RightEmpireIndex on the relation.
                var localPreview=Read(viewer,own);
                var otherPreview=Read(peer,other);
                if (!localPreview.HasValue || !otherPreview.HasValue) return;
                row.LocalWarScoreThatWillBeSaved=localPreview;
                row.OtherWarScoreThatWillBeSaved=otherPreview;
            }
            catch { SocietyRead.Unavailable(); }
        }

        // Viewer-side relation plumbing (Simulation.MajorEmpire / Simulation.DiplomaticRelation).
        private static readonly FieldInfo FiMajorRelations = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "DiplomaticRelationByOtherEmpireIndex")
            : null;
        private static readonly MethodInfo MiGetWarScoreFor = SimRelationType != null
            ? AccessTools.Method(SimRelationType, "GetWarScoreFor", new[] { typeof(int) })
            : null;
        private static readonly MethodInfo MiGetEmpireEmbassy = SimRelationType != null
            ? AccessTools.Method(SimRelationType, "GetEmpireEmbassy", new[] { typeof(int) })
            : null;
        private static readonly FieldInfo FiRelationDiplomaticState = SimRelationType != null
            ? AccessTools.Field(SimRelationType, "DiplomaticState")
            : null;
        private static readonly MethodInfo MiFindDestinationStateFor = BaseDiplomaticStateType != null
            ? AccessTools.Method(BaseDiplomaticStateType, "FindDestinationStateFor", new[] { typeof(SimDiplomaticAction) })
            : null;

        // v0.6.5 (P1-2 / DTO-005): live relation state + L1 instant war-support delta. GetWarScoreFor only differs
        // from FixedPoint.Zero when the relation's state OBJECT is DiplomaticState_War (see the method body:
        // `DiplomaticState is DiplomaticState_War`); CurrentState lets a proxy war (VassalToExternal sub-state War)
        // be distinguished from a genuine zero war score instead of silently looking identical.
        private static readonly FieldInfo FiRelationCurrentState = SimRelationType != null
            ? AccessTools.Field(SimRelationType, "CurrentState")
            : null;
        private static readonly FieldInfo FiAmbassyEmpireMoral = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "EmpireMoral")
            : null;
        private static readonly MethodInfo MiMoralInstantDeltaSum = FiAmbassyEmpireMoral != null
            ? AccessTools.Method(FiAmbassyEmpireMoral.FieldType, "GetCurrentTurnInstantDeltaSum")
            : null;

        // v0.6.5 (P1-2 / DTO-007): viewer-safe gift metadata. Gift entities are resolved exactly like the human gift
        // panel does (Sandbox.SimulationEntityRepository lookup + the same Settlement/Army name + GiftFailureFlags
        // helpers); failure flags are computed from the proposal initiator's perspective, mirroring the UI code path.
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type ArmySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type DiplomaticAncillaryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAncillary");
        private static readonly FieldInfo FiSandboxDiplomaticAncillary = SandboxType != null
            ? AccessTools.Field(SandboxType, "DiplomaticAncillary")
            : null;
        private static readonly FieldInfo FiSettlementStatus = SettlementSimType != null
            ? AccessTools.Field(SettlementSimType, "SettlementStatus")
            : null;
        private static readonly FieldInfo FiSettlementEntityName = SettlementSimType != null
            ? AccessTools.Field(SettlementSimType, "EntityName")
            : null;
        private static readonly FieldInfo FiArmyEntityName = ArmySimType != null
            ? AccessTools.Field(ArmySimType, "EntityName")
            : null;
        private static readonly MethodInfo MiEntityNameGetFullName = typeof(EntityNameInfo).GetMethod(
            "GetFullName", BindingFlags.Public | BindingFlags.Instance);
        private static readonly FieldInfo FiGiftAllocator = DiplomaticAncillaryType != null
            ? AccessTools.Field(DiplomaticAncillaryType, "GiftAllocator") : null;
        private static readonly FieldInfo FiDraftGiftIndex = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "CurrentGiftToOtherProposition") : null;

        // GiftSnapshot.FillCurrentProposition and ExecuteAction use the sender's embassy.
        // The relation receives an index only after the gift is submitted and the editor cleared.
        public static bool TryGetOwnGiftDraft(int sender, int recipient, out GiftProposition draft)
        {
            draft = default(GiftProposition);
            if (sender == recipient || FiGiftAllocator == null || FiDraftGiftIndex == null || FiSandboxDiplomaticAncillary == null ||
                !TryGetRelationContext(sender, recipient, out _, out var senderEmbassy) || senderEmbassy == null) return false;
            try
            {
                var ancillary = FiSandboxDiplomaticAncillary.GetValue(null);
                var gifts = (Amplitude.Mercury.PoolAllocator<GiftProposition>)FiGiftAllocator.GetValue(ancillary);
                if (!(FiDraftGiftIndex.GetValue(senderEmbassy) is int index) || index < 0 ||
                    gifts == null || index >= gifts.Capacity) return false;
                var row = gifts[index];
                if (!GiftBinding.OwnDraftSlot(sender, recipient, index, row.PoolAllocationIndex,
                    row.InitiatorEmpireIndex, row.OtherEmpireIndex, row.CurrentPropositionStatus.ToString())) return false;
                draft = row;
                return true;
            }
            catch { SocietyRead.Unavailable(); return false; }
        }

        // UpdateGiftFimsInfo and UpdateGiftInfo invalidate the gift allocator, not
        // the cached AI embassy. Re-read the same button the human panel synchronizes.
        private static readonly MethodInfo GiftPrerequisites = BaseDiplomaticStateType == null ? null :
            AccessTools.Method(BaseDiplomaticStateType, "CheckPrerequisitesFor", new[] { typeof(SimDiplomaticAction), typeof(int) });
        private static readonly FieldInfo SubmittedGiftSlot = SimRelationType == null ? null :
            AccessTools.Field(SimRelationType,"ProposedGiftPoolIndex");
        private static readonly FieldInfo GiftLeft = SimRelationType == null ? null : AccessTools.Field(SimRelationType, "LeftEmpireIndex");
        private static readonly FieldInfo GiftRight = SimRelationType == null ? null : AccessTools.Field(SimRelationType, "RightEmpireIndex");

        internal static bool RefreshGiftButton(object relation, int viewer, int peer, SimDiplomaticAction action,
            ref DiplomaticActionFailureFlags flags)
        {
            if (action != SimDiplomaticAction.StartToFillGiftProposition && action != SimDiplomaticAction.CancelGiftProposition &&
                action != SimDiplomaticAction.ProposeGift && action != SimDiplomaticAction.AcceptGift &&
                action != SimDiplomaticAction.RefuseGift) return true;
            if (relation == null || viewer < 0 || peer < 0 || viewer == peer || GiftPrerequisites == null || !SnapshotSyncHook.IsOnSandboxSyncThread) return false;
            try
            {
                if (!(GiftLeft?.GetValue(relation) is int left) || !(GiftRight?.GetValue(relation) is int right) ||
                    !((viewer == left && peer == right) || (viewer == right && peer == left))) return false;
                var state = FiRelationDiplomaticState?.GetValue(relation);
                if (state == null || !(GiftPrerequisites.Invoke(state, new object[] { action, viewer })
                    is DiplomaticActionFailureFlags current)) return false;
                flags = current;
                return true;
            }
            catch { SocietyRead.Unavailable(); return false; }
        }

        private static readonly MethodInfo MiGetEntityGiftFailures = DiplomaticAncillaryType != null
            ? AccessTools.Method(DiplomaticAncillaryType, "GetEntityFailureFlags",
                new[] { typeof(int), typeof(int), typeof(ulong) })
            : null;

        // Viewer-side ambassy surface.
        private static readonly FieldInfo FiAmbassySurpriseWarThreshold = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "DeclareSurpriseWarMoralThreshold")
            : null;
        private static readonly FieldInfo FiAmbassyLowMoralThreshold = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "LowMoralNotificationThreshold")
            : null;
        private static readonly FieldInfo FiAmbassyWarScoreFromPreviousConflict = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "WarScoreFromPreviousConflict")
            : null;
        private static readonly FieldInfo FiArmyMercenaryDurationInTurn = ArmySimType != null
            ? AccessTools.Field(ArmySimType, "MercenaryDurationInTurn")
            : null;
        private static readonly MethodInfo MiNoDemandsMoralMultiplier = MoralHelperType != null && SimAmbassyType != null
            ? AccessTools.Method(MoralHelperType, "GetMoralDeltaMultiplierForWarWithNoDemandsAgainstOther", new[] { SimAmbassyType })
            : null;
        // B-C3: `Amplitude.Framework.Simulation.Property` and `EditableProperty` are two UNRELATED structs; a
        // PropertyInfo resolved on one must never be invoked on a box of the other (that throws TargetException).
        // Every read therefore resolves the boxed struct's own declared `Value` PROPERTY (never a field, never a
        // hard-coded `Property` accessor on an `EditableProperty` box - MajorEmpire.OccupiedCityCount is the latter).
        private static readonly Type SimPropertyType = typeof(Amplitude.Framework.Simulation.Property);
        private static readonly PropertyInfo PiSimPropertyValue = SimPropertyType != null
            ? AccessTools.Property(SimPropertyType, "Value")
            : null;
        private static readonly Type EditablePropertyType = AccessTools.TypeByName("Amplitude.Framework.Simulation.EditableProperty");
        private static readonly PropertyInfo PiEditablePropertyValue = EditablePropertyType != null
            ? AccessTools.Property(EditablePropertyType, "Value")
            : null;
        private static readonly MethodInfo MiMoralGainAndLoss = FindMoralGainAndLoss();

        // Minor empire patronage level (Simulation.MinorEmpire.RelationsToMajor -> PatronageLevelApplied).
        private static readonly FieldInfo FiSandboxMinorEmpires = SandboxType != null
            ? AccessTools.Field(SandboxType, "MinorEmpires")
            : null;
        private static readonly FieldInfo FiMinorRelationsToMajor = SimMinorEmpireType != null
            ? AccessTools.Field(SimMinorEmpireType, "RelationsToMajor")
            : null;
        private static readonly FieldInfo FiMinorRelationMajorEmpire = SimMinorRelationType != null
            ? AccessTools.Field(SimMinorRelationType, "MajorEmpire")
            : null;
        private static readonly FieldInfo FiMinorRelationPatronageLevelApplied = SimMinorRelationType != null
            ? AccessTools.Field(SimMinorRelationType, "PatronageLevelApplied")
            : null;
        private static readonly FieldInfo FiSimEmpireIndex = SimEmpireType != null
            ? AccessTools.Field(SimEmpireType, "Index")
            : null;
        private static readonly PropertyInfo PiReferenceEntity = FiMinorRelationMajorEmpire != null
            ? FiMinorRelationMajorEmpire.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly PropertyInfo PiReferenceCollectionCount = FiMinorRelationsToMajor != null
            ? FiMinorRelationsToMajor.FieldType.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly PropertyInfo PiReferenceCollectionItem = FiMinorRelationsToMajor != null
            ? FiMinorRelationsToMajor.FieldType.GetProperty("Item", BindingFlags.Public | BindingFlags.Instance)
            : null;

        private static readonly MethodInfo GiveCampQuery=ArmyActionHelperType==null ? null :
            AccessTools.Method(ArmyActionHelperType,"FillGiveCampFailures");

        // Call only for a just-verified visible requesting minor. The viewer owns the camp.
        public static bool TryGiveCampQuote(int viewer,ulong target,out ArmyActionFailureFlags flags)
        {
            flags=ArmyActionFailureFlags.None;
            if (viewer<0 || target==0 || GiveCampQuery==null)return false;
            try
            {
                object me=SandboxAccess.TryGetSimMajorEmpire(viewer);
                object army=SandboxAccess.TryGetSimulationEntity(target);
                if (me==null || army==null)return false;
                object[] args={me,army,ArmyActionFailureFlags.None};
                GiveCampQuery.Invoke(null,args);
                flags=(ArmyActionFailureFlags)args[2];
                return true;
            }
            catch { SocietyRead.Unavailable(); return false;}
        }

        private static MethodInfo FindFillRentArmyFailures()
        {
            if (ArmyActionHelperType == null) return null;
            try
            {
                var methods = ArmyActionHelperType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < methods.Length; i++)
                {
                    if (string.Equals(methods[i].Name, "FillRentArmyFailures", StringComparison.Ordinal) &&
                        methods[i].GetParameters().Length == 4)
                        return methods[i];
                }
            }
            catch { SocietyRead.Unavailable(); }
            return null;
        }

        /// <summary>
        /// Backlog #9: evaluates live rent-mercenary failures and cost directly from L1 ArmyActionHelper.FillRentArmyFailures
        /// initialized with None, bypassing Amplitude's latched AISnapshots.ArmySynchronizer RentArmyFailure bug.
        /// </summary>
        public static bool TryFillRentArmyFailures(
            int viewerEmpireIndex,
            ulong minorArmyGuid,
            out ArmyActionFailureFlags freshFlags,
            out decimal? freshCost)
        {
            freshFlags = ArmyActionFailureFlags.None;
            freshCost = null;
            if (viewerEmpireIndex < 0 || minorArmyGuid == 0UL || MiFillRentArmyFailures == null ||
                !SnapshotSyncHook.IsOnSandboxSyncThread) return false;
            try
            {
                object simMe = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                object simArmy = SandboxAccess.TryGetSimulationEntity(minorArmyGuid);
                if (simMe == null || simArmy == null) return false;
                // Only the quote branch stores through the ref argument. Preserve the snapshot quote on early return.
                object[] args = { simMe, simArmy, ArmyActionFailureFlags.None, FixedPoint.MaxValue };
                MiFillRentArmyFailures.Invoke(null, args);
                freshFlags = (ArmyActionFailureFlags)args[2];
                freshCost = NativeValue.ExactPrice((FixedPoint)args[3]);
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// Viewer-side nuclear strike permission from viewer's DepartmentOfForeignAffairs.CanLaunchNuclearStrikeAgainst(peer).
        /// </summary>
        public static bool? TryCanLaunchNuclearStrikeAgainst(int viewerEmpireIndex, int otherEmpireIndex)
        {
            if (viewerEmpireIndex < 0 || otherEmpireIndex < 0 || viewerEmpireIndex == otherEmpireIndex ||
                FiMajorDeptForeignAffairs == null || MiCanLaunchNuclearStrikeAgainst == null)
                return null;
            try
            {
                object simMe = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (simMe == null) return null;
                object deptFa = FiMajorDeptForeignAffairs.GetValue(simMe);
                if (deptFa == null) return null;
                object raw = MiCanLaunchNuclearStrikeAgainst.Invoke(deptFa, new object[] { otherEmpireIndex });
                return raw is bool allowed ? (bool?)allowed : null;
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        /// <summary>
        /// B-C3: reads a FixedPoint from a raw FixedPoint box or from either boxed engine property struct
        /// (<c>Property</c> / <c>EditableProperty</c>), dispatching on the box's OWN type. This is the only place
        /// that may invoke a `Value` accessor, so a `Property` PropertyInfo can never be run on an
        /// `EditableProperty` box (the old MajorEmpire.OccupiedCityCount bug: silent TargetException -> 0).
        /// </summary>
        internal static bool TryReadFixedPointBox(object boxed, out FixedPoint value)
        {
            value = FixedPoint.Zero;
            if (boxed is FixedPoint raw) { value = raw; return true; }
            if (boxed == null) return false;
            Type boxType = boxed.GetType();
            PropertyInfo valueProperty = null;
            if (EditablePropertyType != null && EditablePropertyType.IsAssignableFrom(boxType)) valueProperty = PiEditablePropertyValue;
            else if (SimPropertyType != null && SimPropertyType.IsAssignableFrom(boxType)) valueProperty = PiSimPropertyValue;
            if (valueProperty == null) return false;
            value = (FixedPoint)valueProperty.GetValue(boxed, null);
            return true;
        }

        /// <summary>Backlog #28 / B-C3: reads viewer's L1 MajorEmpire.OccupiedCityCount (an EditableProperty).</summary>
        public static bool TryGetOccupiedCityCount(int viewerEmpireIndex, out int occupiedCityCount)
        {
            occupiedCityCount = 0;
            if (viewerEmpireIndex < 0 || FiMajorOccupiedCityCount == null) return false;
            try
            {
                object simMe = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (simMe == null) return false;
                object propBox = FiMajorOccupiedCityCount.GetValue(simMe);
                if (!TryReadFixedPointBox(propBox, out FixedPoint raw)) return false;
                var count=NativeValue.ExactPrice(raw);
                if (!count.HasValue || count.Value>int.MaxValue || decimal.Truncate(count.Value)!=count.Value)return false;
                occupiedCityCount=(int)count.Value;
                return true;
            }
            catch (Exception ex)
            {
                // Never silent: a reflection/accessor failure is a real engine-access defect and must be visible.
                Plugin.Log?.LogWarning("[DiplomacyL1] MajorEmpire.OccupiedCityCount read failed: " + ex.Message);
                occupiedCityCount = 0;
                return false;
            }
        }

        private static MethodInfo FindMoralGainAndLoss()
        {
            if (MoralHelperType == null) return null;
            try
            {
                var methods = MoralHelperType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
                for (int i = 0; i < methods.Length; i++)
                {
                    var m = methods[i];
                    if (!string.Equals(m.Name, "GetMoralGainAndLoss", StringComparison.Ordinal)) continue;
                    var ps = m.GetParameters();
                    if (ps.Length != 4) continue;
                    if (!string.Equals(ps[0].ParameterType.Name, "DiplomaticAmbassy", StringComparison.Ordinal)) continue;
                    if (!string.Equals(ps[1].ParameterType.Name, "DiplomaticAction", StringComparison.Ordinal)) continue;
                    return m;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                // Non-fatal: falls back to the (never populated) AI snapshot fields.
            }
            return null;
        }

        /// <summary>
        /// Resolves the viewer's L1 DiplomaticRelation with <paramref name="otherEmpireIndex"/> plus the
        /// viewer-side DiplomaticAmbassy entity. Returns false when the sandbox is not reachable.
        /// </summary>
        public static bool TryGetRelationContext(
            int viewerEmpireIndex,
            int otherEmpireIndex,
            out object simRelation,
            out object viewerAmbassy)
        {
            simRelation = null;
            viewerAmbassy = null;
            if (viewerEmpireIndex < 0 || otherEmpireIndex < 0 || FiMajorRelations == null) return false;
            try
            {
                object simMe = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (simMe == null) return false;
                var relations = FiMajorRelations.GetValue(simMe) as Array;
                if (relations == null || otherEmpireIndex >= relations.Length) return false;
                object relation = relations.GetValue(otherEmpireIndex);
                if (relation == null || viewerEmpireIndex == otherEmpireIndex ||
                    ActionPreview.Left?.GetValue(relation) is not int left ||
                    ActionPreview.Right?.GetValue(relation) is not int right ||
                    !(left == viewerEmpireIndex && right == otherEmpireIndex ||
                      right == viewerEmpireIndex && left == otherEmpireIndex)) return false;
                simRelation = relation;
                if (MiGetEmpireEmbassy != null)
                    viewerAmbassy = MiGetEmpireEmbassy.Invoke(relation, new object[] { viewerEmpireIndex });
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                simRelation = null;
                viewerAmbassy = null;
                return false;
            }
        }

        /// <summary>
        /// Current war score of both sides of the viewer's active war for ONE relation. Mirrors the exact call the
        /// game UI uses (DiplomaticMoralInfo.Synchronize -> DiplomaticRelation.GetWarScoreFor(empireIndex), which
        /// sums the winner's ongoing demands (10 war score each), captured city territories (25 each), the white-peace
        /// bonus and debug bonus, then multiplies by WarScoreGlobalMultiplier). <paramref name="relationInWarState"/>
        /// reports whether the relation's live state object is DiplomaticState_War: the engine hard-returns 0 for every
        /// other state (peace, vassal-to-external proxy war, ...), so callers can label that as "not a bilateral war"
        /// instead of pretending the 0 is a measured score.
        /// </summary>
        public static bool TryGetCurrentWarScores(
            object simRelation,
            int viewerEmpireIndex,
            int otherEmpireIndex,
            out decimal? myWarScore,
            out decimal? theirWarScore,
            out bool relationInWarState)
        {
            myWarScore = null;
            theirWarScore = null;
            relationInWarState = false;
            if (simRelation == null || MiGetWarScoreFor == null) return false;
            try
            {
                if (FiRelationCurrentState != null)
                {
                    object stateBox = FiRelationCurrentState.GetValue(simRelation);
                    relationInWarState = stateBox != null &&
                                         Convert.ToInt32(stateBox) == (int)DiplomaticStateType.War;
                }
                myWarScore = NativeValue.Exact((FixedPoint)MiGetWarScoreFor.Invoke(simRelation, new object[] { viewerEmpireIndex }));
                theirWarScore = NativeValue.Exact((FixedPoint)MiGetWarScoreFor.Invoke(simRelation, new object[] { otherEmpireIndex }));
                return myWarScore.HasValue && theirWarScore.HasValue;
            }
            catch
            {
                SocietyRead.Unavailable();
                myWarScore = null;
                theirWarScore = null;
                relationInWarState = false;
                return false;
            }
        }

        public static bool TryGetSavedWarScoresFromPreviousConflict(
            object simRelation,
            object viewerAmbassy,
            int viewerEmpireIndex,
            int otherEmpireIndex,
            out decimal? mySavedWarScore,
            out decimal? theirSavedWarScore)
        {
            mySavedWarScore = null;
            theirSavedWarScore = null;
            if (simRelation == null || viewerAmbassy == null || viewerEmpireIndex < 0 || otherEmpireIndex < 0 ||
                viewerEmpireIndex == otherEmpireIndex || FiAmbassyWarScoreFromPreviousConflict == null ||
                MiGetEmpireEmbassy == null)
                return false;
            try
            {
                if (ActionPreview.Left?.GetValue(simRelation) is not int left ||
                    ActionPreview.Right?.GetValue(simRelation) is not int right ||
                    !(left == viewerEmpireIndex && right == otherEmpireIndex ||
                      left == otherEmpireIndex && right == viewerEmpireIndex))
                    return false;
                object peerAmbassy = MiGetEmpireEmbassy.Invoke(simRelation, new object[] { otherEmpireIndex });
                if (peerAmbassy == null || ReferenceEquals(viewerAmbassy, peerAmbassy))
                    return false;
                if (FiAmbassyWarScoreFromPreviousConflict.GetValue(viewerAmbassy) is FixedPoint myRaw &&
                    FiAmbassyWarScoreFromPreviousConflict.GetValue(peerAmbassy) is FixedPoint theirRaw)
                {
                    var myVal = NativeValue.Exact(myRaw);
                    var theirVal = NativeValue.Exact(theirRaw);
                    if (!myVal.HasValue || !theirVal.HasValue) return false;
                    mySavedWarScore = myVal;
                    theirSavedWarScore = theirVal;
                    return true;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                mySavedWarScore = null;
                theirSavedWarScore = null;
            }
            return false;
        }

        /// <summary>
        /// v0.6.5 (P1-2 / DTO-005): L1 instant war-support delta of the viewer's own ambassy
        /// (DiplomaticAmbassy.EmpireMoral.GetCurrentTurnInstantDeltaSum(), the engine source the AI embassy snapshot's
        /// MoraleDeltaInstant is copied from in DiplomaticEmbassy.Synchronize). Reading it live avoids reporting a
        /// stale 0 when the AI snapshot has not been re-synchronized yet this frame.
        /// </summary>
        public static bool TryGetInstantMoraleDelta(object simAmbassy, out decimal? instantDelta)
        {
            instantDelta = null;
            if (simAmbassy == null || FiAmbassyEmpireMoral == null || MiMoralInstantDeltaSum == null) return false;
            try
            {
                object moralBox = FiAmbassyEmpireMoral.GetValue(simAmbassy);
                if (moralBox == null) return false;
                object raw = MiMoralInstantDeltaSum.Invoke(moralBox, null);
                if (raw is FixedPoint fp)
                {
                    instantDelta = NativeValue.Exact(fp);
                    return instantDelta.HasValue;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                instantDelta = null;
            }
            return false;
        }

        /// <summary>
        /// v0.6.5 (P1-2 / DTO-007): resolves a gift-proposal entity (settlement/army GUID from
        /// AI.GiftsSnapshot.GiftInfo.Entities) to the same name/type/failure flags the human gift panel shows:
        ///  - name  : Simulation.Settlement/Simulation.Army EntityName (EntityNameInfo.GetFullName);
        ///  - type  : GiftTypes.City (settled city) / GiftTypes.Camp (outpost) / GiftTypes.Army;
        ///  - flags : DiplomaticAncillary.GetEntityFailureFlags(initiator, other, guid).
        /// Returns false when the entity cannot be resolved this frame (caller keeps the GUID and adds a warning).
        /// </summary>
        public static bool TryGetGiftEntityInfo(
            ulong entityGuid,
            int initiatorEmpireIndex,
            int otherEmpireIndex,
            out string entityName,
            out string giftType,
            out string failureFlags)
        {
            entityName = string.Empty;
            giftType = string.Empty;
            failureFlags = string.Empty;
            if (entityGuid == 0UL) return false;
            try
            {
                object entity = SandboxAccess.TryGetRawSimulationEntityObject(entityGuid);
                if (entity == null) return false;
                object rawName = null;
                Type entityType = entity.GetType();
                if (SettlementSimType != null && SettlementSimType.IsAssignableFrom(entityType))
                {
                    if (!(FiSettlementStatus?.GetValue(entity) is SettlementStatuses settlementStatus))return false;
                    // Match native GetSettlementGiftFailureFlags (SettlementStatus >= Camp: Camp=2, Evolving=3, City=4, Relocating=5).
                    if (settlementStatus==SettlementStatuses.City)giftType=GiftTypes.City.ToString();
                    else if (settlementStatus==SettlementStatuses.Camp ||
                             settlementStatus==SettlementStatuses.Evolving ||
                             settlementStatus==SettlementStatuses.Relocating)giftType=GiftTypes.Camp.ToString();
                    else return false;
                    if (FiSettlementEntityName != null)
                        rawName = FiSettlementEntityName.GetValue(entity);
                }
                else if (ArmySimType != null && ArmySimType.IsAssignableFrom(entityType))
                {
                    giftType = GiftTypes.Army.ToString();
                    if (FiArmyEntityName != null)
                        rawName = FiArmyEntityName.GetValue(entity);
                }
                else
                {
                    return false;
                }

                if (rawName != null && MiEntityNameGetFullName != null)
                {
                    try
                    {
                        entityName = MiEntityNameGetFullName.Invoke(rawName, null) as string ?? string.Empty;
                    }
                    catch
                    {
                        SocietyRead.Unavailable();
                        entityName = string.Empty;
                    }
                }

                if (MiGetEntityGiftFailures != null && FiSandboxDiplomaticAncillary != null)
                {
                    object ancillary = FiSandboxDiplomaticAncillary.GetValue(null);
                    if (ancillary != null)
                    {
                        object rawFlags = MiGetEntityGiftFailures.Invoke(
                            ancillary, new object[] { initiatorEmpireIndex, otherEmpireIndex, entityGuid });
                        if (rawFlags != null)
                            failureFlags = rawFlags.ToString();
                    }
                }
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                entityName = string.Empty;
                giftType = string.Empty;
                failureFlags = string.Empty;
                return false;
            }
        }

        /// <summary>
        /// The viewer-side ambassy property backing the "declare surprise war" morale threshold
        /// (DiplomaticRelationSummaryInfo.DeclareSurpriseWarMoralThreshold is only populated in the E0-only
        /// DiplomaticSnapshot; the L1 property is the same value and is viewable by the owner).
        /// </summary>
        public static bool TryGetDeclareSurpriseWarThreshold(object viewerAmbassy, out decimal? threshold)
        {
            threshold = null;
            if (viewerAmbassy == null || FiAmbassySurpriseWarThreshold == null) return false;
            try
            {
                object propertyBox = FiAmbassySurpriseWarThreshold.GetValue(viewerAmbassy);
                if (!TryReadFixedPointBox(propertyBox, out FixedPoint value)) return false;
                threshold = NativeValue.Exact(value);
                return threshold.HasValue;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[DiplomacyL1] DeclareSurpriseWarMoralThreshold read failed: " + ex.Message);
                threshold = null;
                return false;
            }
        }

        /// <summary>
        /// War-support gain/loss of a diplomatic action for both sides, exactly as the human diplomacy
        /// panel computes it (DiplomaticMoralHelper.GetMoralGainAndLoss from the viewer's own ambassy).
        /// </summary>
        public static bool TryGetActionWarSupportGains(
            object viewerAmbassy,
            SimDiplomaticAction action,
            out decimal? myGain,
            out decimal? otherGain)
        {
            myGain = null;
            otherGain = null;
            if (viewerAmbassy == null || MiMoralGainAndLoss == null) return false;
            try
            {
                object[] args = { viewerAmbassy, action, FixedPoint.Zero, FixedPoint.Zero };
                MiMoralGainAndLoss.Invoke(MiMoralGainAndLoss.IsStatic ? null : viewerAmbassy, args);
                myGain = NativeValue.Exact((FixedPoint)args[2]);
                otherGain = NativeValue.Exact((FixedPoint)args[3]);
                return myGain.HasValue && otherGain.HasValue;
            }
            catch
            {
                SocietyRead.Unavailable();
                myGain = null;
                otherGain = null;
                return false;
            }
        }

        public static bool TryGetDestinationStateType(
            object simRelation,
            SimDiplomaticAction action,
            out DiplomaticStateType destinationState)
        {
            destinationState = DiplomaticStateType.Unknown;
            if (simRelation == null || FiRelationDiplomaticState == null || MiFindDestinationStateFor == null) return false;
            try
            {
                object diplomaticState = FiRelationDiplomaticState.GetValue(simRelation);
                if (diplomaticState == null) return false;
                object result = MiFindDestinationStateFor.Invoke(diplomaticState, new object[] { action });
                if (result is DiplomaticStateType typed && Enum.IsDefined(typeof(DiplomaticStateType), typed))
                {
                    destinationState = typed;
                    return true;
                }
                return false;
            }
            catch
            {
                SocietyRead.Unavailable();
                destinationState = DiplomaticStateType.Unknown;
                return false;
            }
        }

        /// <summary>
        /// Destination diplomatic state of an action, resolved by the same engine helper the UI uses
        /// (BaseDiplomaticState.FindDestinationStateFor); the AI embassy snapshot never fills
        /// DiplomaticActionInfo.DestinationStateType, so it would otherwise always read "Unknown".
        /// </summary>
        public static bool TryGetDestinationState(object simRelation, SimDiplomaticAction action, out string destinationState)
        {
            if (TryGetDestinationStateType(simRelation, action, out var typed))
            {
                destinationState = typed.ToString();
                return !string.IsNullOrEmpty(destinationState);
            }
            destinationState = string.Empty;
            return false;
        }

        /// <summary>
        /// Patronage level the viewer has currently applied on a minor empire
        /// (Simulation.MinorToMajorRelation.PatronageLevelApplied). <paramref name="minorEmpireIndex"/> is the GLOBAL
        /// empire index carried by AI.Entities.MinorEmpire.EmpireIndex; the matching Sandbox.MinorEmpires slot is located
        /// by its Simulation.Empire.Index because the AI snapshot's minor array is in AI-entity registration order and
        /// must not be used as a sandbox array index.
        /// </summary>
        public static bool TryGetPatronageLevelApplied(int minorEmpireIndex, int viewerEmpireIndex, out int level)
        {
            level = -1;
            if (minorEmpireIndex < 0 || viewerEmpireIndex < 0 ||
                FiSandboxMinorEmpires == null || FiMinorRelationsToMajor == null ||
                FiMinorRelationMajorEmpire == null || FiMinorRelationPatronageLevelApplied == null ||
                FiSimEmpireIndex == null || PiReferenceEntity == null ||
                PiReferenceCollectionCount == null || PiReferenceCollectionItem == null)
            {
                return false;
            }

            try
            {
                var minors = FiSandboxMinorEmpires.GetValue(null) as Array;
                if (minors == null) return false;

                object simMinor = null;
                for (int m = 0; m < minors.Length; m++)
                {
                    object candidate = minors.GetValue(m);
                    if (candidate == null) continue;
                    int candidateEmpireIndex = (int)FiSimEmpireIndex.GetValue(candidate);
                    if (candidateEmpireIndex != minorEmpireIndex) continue;
                    simMinor = candidate;
                    break;
                }
                if (simMinor == null) return false;

                object relations = FiMinorRelationsToMajor.GetValue(simMinor);
                if (relations == null) return false;

                int count = (int)PiReferenceCollectionCount.GetValue(relations, null);
                for (int i = 0; i < count; i++)
                {
                    object relation = PiReferenceCollectionItem.GetValue(relations, new object[] { i });
                    if (relation == null) continue;

                    object majorReference = FiMinorRelationMajorEmpire.GetValue(relation);
                    if (majorReference == null) continue;
                    object majorEmpire = PiReferenceEntity.GetValue(majorReference, null);
                    if (majorEmpire == null) continue;

                    int majorIndex = (int)FiSimEmpireIndex.GetValue(majorEmpire);
                    if (majorIndex != viewerEmpireIndex) continue;

                    level = (int)FiMinorRelationPatronageLevelApplied.GetValue(relation);
                    return true;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                level = -1;
            }

            return false;
        }

        internal static decimal? ReadFixedPointField(object instance, FieldInfo field)
        {
            if (instance == null || field == null) return null;
            try
            {
                object raw = field.GetValue(instance);
                return TryReadFixedPointBox(raw, out FixedPoint fp) ? NativeValue.Exact(fp) : null;
            }
            catch { SocietyRead.Unavailable(); return null; }
        }

        internal static void ReadViewerMoraleParity(
            object simRelation, object simAmbassy, HumankindArena.Contracts.MajorDiplomaticRelationDto target)
        {
            if (target == null) return;
            try
            {
                if (simRelation != null && FiRelationCurrentState != null &&
                    FiRelationCurrentState.GetValue(simRelation) is DiplomaticStateType state &&
                    Enum.IsDefined(typeof(DiplomaticStateType), state))
                {
                    target.IsDefaultMoralActive = state != DiplomaticStateType.War;
                }
                if (simAmbassy != null && FiAmbassyLowMoralThreshold != null)
                    target.LowMoralNotificationThresholdExact = ReadFixedPointField(simAmbassy, FiAmbassyLowMoralThreshold);
            }
            catch { SocietyRead.Unavailable(); }
        }

        internal static bool TryGetNoDemandsWarSupportMultipliers(
            int viewerEmpireIndex, int otherEmpireIndex, out decimal? myMultiplier, out decimal? theirMultiplier)
        {
            myMultiplier = null;
            theirMultiplier = null;
            if (MiNoDemandsMoralMultiplier == null || MiGetEmpireEmbassy == null ||
                !TryGetRelationContext(viewerEmpireIndex, otherEmpireIndex, out var relation, out var viewerAmbassy) ||
                relation == null || viewerAmbassy == null)
                return false;
            try
            {
                if (ActionPreview.Left?.GetValue(relation) is not int left ||
                    ActionPreview.Right?.GetValue(relation) is not int right ||
                    !(left == viewerEmpireIndex && right == otherEmpireIndex ||
                      left == otherEmpireIndex && right == viewerEmpireIndex))
                    return false;
                object peerAmbassy = MiGetEmpireEmbassy.Invoke(relation, new object[] { otherEmpireIndex });
                if (peerAmbassy == null || ReferenceEquals(viewerAmbassy, peerAmbassy)) return false;
                if (MiNoDemandsMoralMultiplier.Invoke(null, new object[] { viewerAmbassy }) is FixedPoint myFp)
                    myMultiplier = NativeValue.Exact(myFp);
                if (MiNoDemandsMoralMultiplier.Invoke(null, new object[] { peerAmbassy }) is FixedPoint theirFp)
                    theirMultiplier = NativeValue.Exact(theirFp);
                return myMultiplier.HasValue || theirMultiplier.HasValue;
            }
            catch { SocietyRead.Unavailable(); return false; }
        }

        internal static int? TryGetArmyMercenaryDurationInTurns(ulong armyGuid)
        {
            if (armyGuid == 0UL || FiArmyMercenaryDurationInTurn == null) return null;
            try
            {
                object simArmy = SandboxAccess.TryGetSimulationEntity(armyGuid);
                if (simArmy == null || ArmySimType == null || !ArmySimType.IsInstanceOfType(simArmy)) return null;
                return FiArmyMercenaryDurationInTurn.GetValue(simArmy) is int turns ? SocietyRead.Count(turns) : null;
            }
            catch { SocietyRead.Unavailable(); return null; }
        }

        internal static bool TryGetSimMinorAndViewerRelation(
            int minorEmpireIndex, int viewerEmpireIndex, out object simMinor, out object viewerRelation)
        {
            simMinor = null;
            viewerRelation = null;
            if (minorEmpireIndex < 0 || viewerEmpireIndex < 0 ||
                FiSandboxMinorEmpires == null || FiMinorRelationsToMajor == null ||
                FiMinorRelationMajorEmpire == null || FiSimEmpireIndex == null ||
                PiReferenceEntity == null || PiReferenceCollectionCount == null || PiReferenceCollectionItem == null)
                return false;
            try
            {
                if (!(FiSandboxMinorEmpires.GetValue(null) is Array minors)) return false;
                for (int m = 0; m < minors.Length; m++)
                {
                    object candidate = minors.GetValue(m);
                    if (candidate != null && (int)FiSimEmpireIndex.GetValue(candidate) == minorEmpireIndex)
                    { simMinor = candidate; break; }
                }
                if (simMinor == null) return false;
                object relations = FiMinorRelationsToMajor.GetValue(simMinor);
                if (relations == null) return true;
                int count = (int)PiReferenceCollectionCount.GetValue(relations, null);
                for (int i = 0; i < count; i++)
                {
                    object rel = PiReferenceCollectionItem.GetValue(relations, new object[] { i });
                    object majorRef = rel == null ? null : FiMinorRelationMajorEmpire.GetValue(rel);
                    object majorEmp = majorRef == null ? null : PiReferenceEntity.GetValue(majorRef, null);
                    if (majorEmp != null && (int)FiSimEmpireIndex.GetValue(majorEmp) == viewerEmpireIndex)
                    { viewerRelation = rel; break; }
                }
                return true;
            }
            catch { SocietyRead.Unavailable(); simMinor = null; viewerRelation = null; return false; }
        }
    }
}
