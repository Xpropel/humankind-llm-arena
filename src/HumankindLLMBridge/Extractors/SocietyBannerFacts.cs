using System;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Scenario;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AIGame=Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Both the society tooltip and InGameOverlaysGroup.CanShowPopup use
        // ControlBanner.CanShowSocietyButton. Its scenario getters are global.
        // Synchronous L1 reads Sandbox.ScenarioController.ScenarioDefinition first
        // (avoiding ScenarioSnapshot PresentationData lag in ZeroRender), with
        // ScenarioUtils as guarded fallback.
        private static class SocietyScenario
        {
            private static readonly Type SandboxType=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
            private static readonly FieldInfo ScenarioCtrl=SandboxType==null ? null : AccessTools.Field(SandboxType,"ScenarioController");
            private static readonly FieldInfo ScenarioDef=ScenarioCtrl==null ? null : AccessTools.Field(ScenarioCtrl.FieldType,"ScenarioDefinition");
            private static readonly Type Scenario=AccessTools.TypeByName("Amplitude.Mercury.UI.Helpers.ScenarioUtils");
            private static PropertyInfo Get(string name) => Scenario==null ? null : AccessTools.Property(Scenario,name);
            private static readonly PropertyInfo Culture=Get("IsCulturePropagationEnabled");
            private static readonly PropertyInfo Ideologies=Get("AreIdeologiesEnabled");
            private static readonly PropertyInfo Civics=Get("AreCivicsEnabled");

            internal static bool Enabled()
            {
                if (SandboxManager.IsStarted && ScenarioCtrl!=null && ScenarioDef!=null)
                {
                    object ctrl=ScenarioCtrl.GetValue(null);
                    if (ctrl!=null)
                    {
                        var def=ScenarioDef.GetValue(ctrl) as GameScenarioDefinition;
                        return def==null || def.CultureSettings.EnableCulturePropagation ||
                            def.IdeologySettings.EnableIdeologicalAxes ||
                            (def.IdeologySettings.EnableIdeologicalAxes && def.CivicsSettings.EnableCivics);
                    }
                }
                return Culture?.GetValue(null,null) is true ||
                    Ideologies?.GetValue(null,null) is true || Civics?.GetValue(null,null) is true;
            }
        }

        private static class SocietyL1Access
        {
            private static FieldInfo Field(Type t,string name) => t==null ? null : AccessTools.Field(t,name);
            internal static readonly Type SimMajorType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            private static readonly Type SimEntityType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
            private static readonly Type SimEmpireType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            private static readonly Type SimAgencyType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
            private static readonly Type DeptDevType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
            internal static readonly FieldInfo Guid=Field(SimEntityType,"GUID");
            internal static readonly FieldInfo Index=Field(SimEmpireType,"Index");
            internal static readonly FieldInfo IsAlive=Field(SimEmpireType,"IsAlive");
            internal static readonly FieldInfo StabilityDef=Field(SimMajorType,"EmpireStabilityDefinition");
            internal static readonly FieldInfo MiscFlags=Field(SimMajorType,"MiscFlags");
            internal static readonly FieldInfo DeptDev=Field(SimMajorType,"DepartmentOfDevelopment");
            internal static readonly FieldInfo CulturallyControlled=Field(SimMajorType,"NumberOfCulturallyControlledTerritory");
            internal static readonly FieldInfo AgencyEmpire=Field(SimAgencyType,"Empire");
            internal static readonly FieldInfo AgencyDisposed=Field(SimAgencyType,"disposed");
            internal static readonly FieldInfo DeptDevMajor=Field(DeptDevType,"majorEmpire");
            internal static readonly FieldInfo AxesUnlocked=Field(DeptDevType,"areIdeologicalAxesUnlocked");
        }

        private static bool TryReadL1CulturalInfluenceCount(
            TurnMetaAndVictoryState meta,AIGame game,out int? count,out bool l1Ready)
        {
            count=null;
            l1Ready=false;
            if (!SandboxManager.IsStarted || SocietyL1Access.SimMajorType==null || SocietyL1Access.Guid==null ||
                SocietyL1Access.Index==null || SocietyL1Access.IsAlive==null || SocietyL1Access.StabilityDef==null ||
                SocietyL1Access.MiscFlags==null || SocietyL1Access.DeptDev==null ||
                SocietyL1Access.CulturallyControlled==null || SocietyL1Access.AgencyEmpire==null ||
                SocietyL1Access.DeptDevMajor==null || SocietyL1Access.AxesUnlocked==null)
                return false;

            object simMajor=SandboxAccess.TryGetSimMajorEmpire(meta.EmpireIndex);
            if (simMajor==null || !SocietyL1Access.SimMajorType.IsInstanceOfType(simMajor) ||
                !(SocietyL1Access.IsAlive.GetValue(simMajor) is true) ||
                !(SocietyL1Access.Index.GetValue(simMajor) is int simIndex) || simIndex!=meta.EmpireIndex ||
                !(SocietyL1Access.Guid.GetValue(simMajor) is SimulationEntityGUID simGuid) ||
                (ulong)simGuid!=meta.EmpireGuid)
                return false;

            object deptDev=SocietyL1Access.DeptDev.GetValue(simMajor);
            if (deptDev==null || SocietyL1Access.AgencyDisposed?.GetValue(deptDev) is true ||
                !ReferenceEquals(SocietyL1Access.AgencyEmpire.GetValue(deptDev),simMajor) ||
                !ReferenceEquals(SocietyL1Access.DeptDevMajor.GetValue(deptDev),simMajor) ||
                !(SocietyL1Access.MiscFlags.GetValue(simMajor) is EmpireMiscFlags simFlags) ||
                !(SocietyL1Access.AxesUnlocked.GetValue(deptDev) is bool axesUnlocked) ||
                !(SocietyL1Access.CulturallyControlled.GetValue(simMajor) is EditableProperty cultProp))
                return false;

            l1Ready=true;
            var stabDef=SocietyL1Access.StabilityDef.GetValue(simMajor) as EmpireStabilityDefinition;
            if (stabDef==null || StaticString.IsNullOrEmpty(stabDef.Name)) return false;

            const EmpireMiscFlags visible=EmpireMiscFlags.HasUnlockFirstCivic|EmpireMiscFlags.HasConvertedFirstTerritory;
            bool unlocked=(simFlags&visible)!=0 || axesUnlocked;
            if (!unlocked || !SocietyScenario.Enabled()) return false;

            FixedPoint fp=cultProp.Value;
            if (!NativeValue.Present(fp)) return false;
            int? value=SocietyRead.Count((int)fp);
            if (!ReferenceEquals(simMajor,SandboxAccess.TryGetSimMajorEmpire(meta.EmpireIndex)) ||
                !ReferenceEquals(deptDev,SocietyL1Access.DeptDev.GetValue(simMajor)) ||
                !ReferenceEquals(game,AISnapshots.Game) ||
                game.Turn!=meta.Turn || game.SandboxFrame!=meta.SandboxFrame)
                return false;
            count=value;
            return value.HasValue;
        }

        // CultureManager.AssertTerritoryInfluencedCount compares this native
        // property to the same InfluencerBeliefIndex total shown by the popup.
        // Never enumerate world territories or construct an observer request.
        private static int? OwnCulturalInfluenceCount(TurnMetaAndVictoryState meta,AIEmpire me,AIGame game)
        {
            try
            {
                if (meta==null || me==null || game==null || !meta.IsAlive || !me.IsAlive ||
                    meta.EmpireIndex<0 || meta.EmpireIndex>=meta.NumberOfMajorEmpires ||
                    meta.EmpireIndex!=me.EmpireIndex || meta.EmpireGuid==0 ||
                    meta.EmpireGuid!=(ulong)me.SimulationEntityGUID || meta.Turn!=game.Turn ||
                    meta.SandboxFrame!=game.SandboxFrame || !ReferenceEquals(game,AISnapshots.Game))return null;

                TryReadL1CulturalInfluenceCount(meta,game,out int? l1Count,out bool l1Ready);
                if (l1Ready) return l1Count;

                var data=Snapshots.GameSnapshot?.PresentationData;
                var row=TryGetEmpireInfo(data,meta.EmpireIndex);
                if (!row.HasValue || data.CurrentTurn!=meta.Turn)return null;
                var actor=row.Value;
                if (!actor.IsAlive || actor.EmpireIndex!=meta.EmpireIndex ||
                    (ulong)actor.SimulationEntityGuid!=meta.EmpireGuid ||
                    StaticString.IsNullOrEmpty(actor.EmpireStabilityDefinitionName))return null;
                const EmpireMiscFlags visible=EmpireMiscFlags.HasUnlockFirstCivic|EmpireMiscFlags.HasConvertedFirstTerritory;
                bool unlocked=(actor.MiscFlags&visible)!=0 || actor.IdeologyInfo.AreAxesUnlocked;
                if (!unlocked || (me.MiscFlags&visible)==0 && !me.IdeologyInfo.AreAxesUnlocked ||
                    !SocietyScenario.Enabled())return null;
                int? count=SocietyRead.Count(me.NumberOfCulturallyControlledTerritory);
                return ReferenceEquals(data,Snapshots.GameSnapshot?.PresentationData) &&
                    ReferenceEquals(game,AISnapshots.Game) && data.CurrentTurn==meta.Turn &&
                    game.Turn==meta.Turn && game.SandboxFrame==meta.SandboxFrame ? count : null;
            }
            catch (Exception) { SocietyRead.Unavailable();return null; }
        }
    }
}
