using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static class NativeEntityNames
    {
        private static readonly Type Named = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ISimulationEntityWithNameInfo");
        private static readonly MethodInfo Allowed = Named == null ? null : AccessTools.Method(Named,"CanBeRenamedBy");
        private static readonly Type Interior = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly MethodInfo Validate = Interior == null ? null :
            AccessTools.Method(Interior,"ValidateOrderRenameSimulationEntity",new[]{typeof(OrderRenameSimulationEntity)});
        private static readonly Type Religion = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Religion");
        private static readonly MethodInfo CheckReligion = Religion == null ? null :
            AccessTools.Method(Religion,"CheckUserDefinedName",new[]{typeof(string)});
        private static readonly FieldInfo Manager = AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),"ReligionManager");
        private static readonly FieldInfo FaithRows = Manager == null ? null : AccessTools.Field(Manager.FieldType,"ReligionInfo");

        private static string NativeKind(string kind)
        {
            switch (kind)
            {
                case "city": return "Settlement";
                case "army": return "Army";
                case "unit": return "Unit";
                case "squadron": return "Squadron";
                case "religion": return "Religion";
                default: return null;
            }
        }

        // ReligionInfo is stored by ReligionManager, not the Religion entity.
        // Bind the living state religion by index AND by the GUID used in its banner.
        private static bool StateReligion(AIEmpire me, out ReligionInfo row)
        {
            row = default;
            int index = me.ReligionIndex;
            var manager = Manager?.GetValue(null);
            if (index < 0 || manager == null || FaithRows?.GetValue(manager) == null) return false;
            object entries = FaithRows.GetValue(manager);
            if (!(AccessTools.Property(entries.GetType(),"Length")?.GetValue(entries,null) is int length) ||
                index >= length || !(AccessTools.Field(entries.GetType(),"Data")?.GetValue(entries) is ReligionInfo[] data) ||
                index >= data.Length) return false;
            row = data[index];
            var presentation = AISnapshots.Religion;
            if (presentation == null || presentation.ReligionInfo.Data == null || index >= presentation.ReligionInfo.Length ||
                index >= presentation.ReligionInfo.Data.Length || row.LeaderEmpireIndex != me.EmpireIndex) return false;
            var actual = presentation.ReligionInfo[index];
            return (ulong)row.SimulationEntityGUID != 0 && (ulong)actual.SimulationEntityGUID == (ulong)row.SimulationEntityGUID &&
                actual.LeaderEmpireIndex == me.EmpireIndex;
        }

        private static EntityRenameChoiceDto Read(AIEmpire me, string kind, ulong id)
        {
            if (me == null || Allowed == null || id == 0 || NativeKind(kind) == null) return null;
            var viewer = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
            var target = SandboxAccess.TryGetRawSimulationEntityObject(id);
            if (viewer == null || target == null ||
                target.GetType().FullName != "Amplitude.Mercury.Simulation." + NativeKind(kind) ||
                !Named.IsInstanceOfType(target) ||
                !(Allowed.Invoke(target,new[]{viewer}) is bool ok) || !ok) return null;
            EntityNameInfo info;
            int? religion = null;
            if (kind == "religion")
            {
                if (!StateReligion(me,out var row) || (ulong)row.SimulationEntityGUID != id) return null;
                religion = me.ReligionIndex;
                info = row.Name;
            }
            else
            {
                if (!(AccessTools.Field(target.GetType(),"EntityName")?.GetValue(target) is EntityNameInfo live)) return null;
                info = live;
            }
            if (!ReferenceEquals(viewer,SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex)) ||
                !ReferenceEquals(target,SandboxAccess.TryGetRawSimulationEntityObject(id))) return null;
            return new EntityRenameChoiceDto
            {
                Kind = kind, EntityGuid = id, OwnerEmpireIndex = me.EmpireIndex, ReligionIndex = religion,
                UserNameHash = EntityRename.Hash(info.UserDefinedName),
                EffectiveNameHash = EntityRename.Hash(info.GetValidUserDefinedNameOrNull())
            };
        }

        private static string ReadOwnUnitCustomName(ulong id)
        {
            if (id == 0) return null;
            try
            {
                var target = SandboxAccess.TryGetRawSimulationEntityObject(id);
                if (target == null || target.GetType().FullName != "Amplitude.Mercury.Simulation.Unit") return null;
                if (!(AccessTools.Field(target.GetType(),"EntityName")?.GetValue(target) is EntityNameInfo live)) return null;
                var custom = live.GetValidUserDefinedNameOrNull();
                return string.IsNullOrWhiteSpace(custom) ? null : custom;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static void Capture(EmpireCompleteHumanView view, AIEmpire me)
        {
            if (me == null || view.Meta.EmpireIndex != me.EmpireIndex) return;
            var used = new HashSet<ulong>();
            void Offer(string kind,ulong id)
            {
                if (id == 0 || !used.Add(id)) return;
                try
                {
                    var row = Read(me,kind,id);
                    if (row != null && EntityRename.Owned(view,row)) view.RenameChoices.Add(row);
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }
            foreach (var city in view.Settlements)
                if (city.Status == "City") Offer("city",city.SettlementGuid);
            foreach (var army in view.Military.OwnArmies)
            {
                if (army.OwnerEmpireIndex != me.EmpireIndex) continue;
                Offer("army",army.ArmyGuid);
                foreach (var unit in army.Units) if (unit.UnitGuid.HasValue)
                {
                    unit.CustomName = ReadOwnUnitCustomName(unit.UnitGuid.Value);
                    Offer("unit",unit.UnitGuid.Value);
                }
            }
            foreach (var squad in view.Military.OwnSquadrons)
            {
                if (squad.OwnerEmpireIndex != me.EmpireIndex) continue;
                Offer("squadron",squad.SquadronGuid);
                if (squad.OwnRosterVerified == true)
                    foreach (var unit in squad.Units) if (unit.UnitGuid.HasValue)
                    {
                        unit.CustomName = ReadOwnUnitCustomName(unit.UnitGuid.Value);
                        Offer("unit",unit.UnitGuid.Value);
                    }
            }
            try
            {
                if (StateReligion(me,out var row)) Offer("religion",row.SimulationEntityGUID);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        internal static bool Check(AIEmpire me, int seat, string kind, ulong id, string expected, OrderRenameSimulationEntity order)
        {
            try
            {
                if (me == null || me.EmpireIndex != seat || Validate == null ||
                    EntityRename.Identity(Read(me,kind,id)) != expected) return false;
                var viewer = SandboxAccess.TryGetSimMajorEmpire(seat);
                if (viewer == null) return false;
                var interior = AccessTools.Field(viewer.GetType(),"DepartmentOfTheInterior")?.GetValue(viewer);
                if (interior == null || !(Validate.Invoke(interior,new object[]{order}) is bool valid) || !valid) return false;
                if (kind != "religion") return true;
                // Mirror the banner's equality check against the other displayed
                // religions. The native name check also rejects reserved affinity
                // titles and duplicate user names. Never expose the comparison set.
                var snapshot = AISnapshots.Religion;
                if (snapshot == null || snapshot.ReligionInfo.Data == null || snapshot.ReligionInfo.Length > snapshot.ReligionInfo.Data.Length)
                    return false;
                for (int i=0; i<snapshot.ReligionInfo.Length; i++)
                    if (i != me.ReligionIndex && snapshot.ReligionInfo[i].Name.ToString() == order.Name) return false;
                var target = SandboxAccess.TryGetRawSimulationEntityObject(id);
                return target != null && CheckReligion != null &&
                    CheckReligion.Invoke(target,new object[]{order.Name}) is bool acceptable && acceptable;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
