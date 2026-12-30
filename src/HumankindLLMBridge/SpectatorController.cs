using System;
using System.Reflection;
using System.Linq;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using Amplitude.Mercury.AI;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Presentation;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Manages All-AI Spectator control using the game-selected local seat and pure presentation-layer
    /// Fog-of-War overrides so human spectators can toggle Omni-Vision or inspect any
    /// specific empire's authentic Fog of War WITHOUT modifying Sandbox.VisibilityController.
    /// </summary>
    internal static class SpectatorController
    {
        private static readonly object ConfigLock = new object();

        private static volatile bool _allAiAutoPlay;
        private static volatile int _visionMode = (int)SpectatorVisionMode.Default;
        private static volatile int _visionEmpireIndex=-1;
        private static volatile bool _hudVisible = true;

        private static readonly MethodInfo MiRefreshVisibility =
            AccessTools.Method(typeof(PresentationVisibilityController), "RefreshVisibility");

        private static readonly FieldInfo FiVisibilityFrame =
            AccessTools.Field(typeof(PresentationVisibilityController), "visibilityFrame");

        public static bool AllAiAutoPlay => _allAiAutoPlay;
        public static SpectatorVisionMode VisionMode => (SpectatorVisionMode)_visionMode;
        public static int VisionEmpireIndex => _visionEmpireIndex;
        public static bool HudVisible
        {
            get => _hudVisible;
            set => _hudVisible = value;
        }

        public static SpectatorConfigDto GetConfig()
        {
            lock (ConfigLock)
            {
                return new SpectatorConfigDto
                {
                    AllAiAutoPlay = _allAiAutoPlay,
                    VisionMode = ((SpectatorVisionMode)_visionMode).ToString(),
                    VisionEmpireIndex = VisionMode==SpectatorVisionMode.Empire ? _visionEmpireIndex : (int?)null,
                    HudVisible = _hudVisible
                };
            }
        }

        public static SpectatorConfigDto ApplyUpdate(SpectatorConfigUpdateRequest request)
        {
            if (request==null)throw new PlayerInputError("Supply spectator settings.");
            var mode=request.VisionMode==null ? VisionMode : StrictInput.Named<SpectatorVisionMode>(request.VisionMode);
            if (request.VisionEmpireIndex.HasValue && (mode!=SpectatorVisionMode.Empire ||
                    !SeatList().Contains(request.VisionEmpireIndex.Value)) ||
                request.VisionMode!=null && mode==SpectatorVisionMode.Empire && !request.VisionEmpireIndex.HasValue)
                throw new PlayerInputError("Choose a current empire for Empire vision.");
            if (request.AllAiAutoPlay==false && LlmTurnBarrierController.Enabled)
                throw new PlayerInputError("Release the active player barrier before returning control.");
            bool changedAi = false;
            bool changedVision = false;

            lock (ConfigLock)
            {
                if (request != null)
                {
                    if (request.AllAiAutoPlay.HasValue && request.AllAiAutoPlay.Value != _allAiAutoPlay)
                    {
                        _allAiAutoPlay = request.AllAiAutoPlay.Value;
                        changedAi = true;
                    }

                    if (request.VisionMode!=null && (int)mode!=_visionMode)
                    {
                        _visionMode=(int)mode;
                        changedVision=true;
                    }

                    if (request.VisionEmpireIndex.HasValue && SeatList().Contains(request.VisionEmpireIndex.Value))
                    {
                        if (request.VisionEmpireIndex.Value != _visionEmpireIndex)
                        {
                            _visionEmpireIndex = request.VisionEmpireIndex.Value;
                            changedVision = true;
                        }
                    }

                    if (request.HudVisible.HasValue)
                    {
                        _hudVisible = request.HudVisible.Value;
                    }
                }
            }

            if (changedAi)
            {
                Plugin.EnqueueMainThread(() => ApplyAllAiModeInternal(_allAiAutoPlay));
            }

            if (changedVision)
            {
                Plugin.EnqueueMainThread(ForceRefreshPresentationVisibility);
            }

            return GetConfig();
        }

        public static void ToggleAllAi()
        {
            // Only the local F9 toggle. Leave explicit API updates and all vision controls unchanged.
            if (!OperatorSessionWindow.AllowF9(ScenarioPreparation.HasPendingSetup, LlmTurnBarrierController.Enabled))
                return;
            bool enable = !_allAiAutoPlay;
            try { ApplyUpdate(new SpectatorConfigUpdateRequest { AllAiAutoPlay = enable }); }
            catch (PlayerInputError) when (!enable && LlmTurnBarrierController.Enabled)
            {
                Plugin.Log?.LogInfo("[Spectator] Ignored F9 because the turn barrier took control during the key press.");
                return;
            }
        }

        internal static int[] SeatList()
        {
            var majors=AISnapshots.Game?.MajorEmpires;
            if (majors==null)return Array.Empty<int>();
            return majors.Where(seat=>seat!=null && seat.EmpireIndex>=0)
                .Select(seat=>seat.EmpireIndex).Distinct().OrderBy(i=>i).ToArray();
        }

        internal static int? LocalSeat()
        {
            if (!SandboxManager.IsStarted)return null;
            var seats=SeatList();
            var sandbox=AccessTools.Field(typeof(SandboxManager),"Sandbox")?.GetValue(null);
            if (sandbox!=null && AccessTools.Property(sandbox.GetType(),"LocalEmpireIndex")?.GetValue(sandbox,null) is int seat &&
                seats.Contains(seat))return seat;
            var data=Snapshots.GameSnapshot?.PresentationData;
            if (data==null || data.EmpireInfo==null)return null;
            int idx=data.LocalEmpireInfo.EmpireIndex;
            return seats.Contains(idx) && idx<data.EmpireInfo.Length && data.EmpireInfo[idx].EmpireIndex==idx ? (int?)idx : null;
        }

        public static void CycleVisionMode()
        {
            var seats=SeatList();
            var mode=VisionMode;
            int next=mode==SpectatorVisionMode.Empire ? Array.IndexOf(seats,VisionEmpireIndex)+1 : 0;
            if (mode==SpectatorVisionMode.Default)
                ApplyUpdate(new SpectatorConfigUpdateRequest{VisionMode=nameof(SpectatorVisionMode.OmniVision)});
            else if (next<seats.Length)
                ApplyUpdate(new SpectatorConfigUpdateRequest{VisionMode=nameof(SpectatorVisionMode.Empire),VisionEmpireIndex=seats[next]});
            else ApplyUpdate(new SpectatorConfigUpdateRequest{VisionMode=nameof(SpectatorVisionMode.Default)});
        }

        public static void ApplyAllAiModeInternal(bool enabled)
        {
            try
            {
                if (enabled)
                {
                    Preferences.ControlledByHumanBindingAfterStartup = ControlledByHumanBinding.ActivateAIOnAllEmpires;
                    Preferences.EmpireReadyOrderPolicy = EmpireReadyOrderPolicy.AlwaysSendEmpireReadyOrder;

                    SandboxAccess.SetControlledByHumanStateBinding(ControlledByHumanBinding.ActivateAIOnAllEmpires);
                    foreach (int index in SeatList())SandboxAccess.SetControlledByHuman(index,false);
                    Plugin.Log?.LogInfo("[Spectator] All-AI enabled for the current lobby.");
                }
                else
                {
                    Preferences.ControlledByHumanBindingAfterStartup = ControlledByHumanBinding.SameAsGameplayState;
                    Preferences.EmpireReadyOrderPolicy = EmpireReadyOrderPolicy.SendEmpireReadyOrderForEmpiresControlledByAI;

                    SandboxAccess.SetControlledByHumanStateBinding(ControlledByHumanBinding.SameAsGameplayState);
                    int? seat=LocalSeat();
                    if (seat.HasValue && !LlmTurnBarrierController.IsLlmControlled(seat.Value))
                        SandboxAccess.SetControlledByHuman(seat.Value,true);
                    Plugin.Log?.LogInfo("[Spectator] Restored game control binding.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Spectator] ApplyAllAiModeInternal warning: {ex.Message}");
            }
        }

        public static void ForceRefreshPresentationVisibility()
        {
            try
            {
                var pvc = Presentation.PresentationVisibilityController;
                if (pvc == null)
                    return;

                FiVisibilityFrame?.SetValue(pvc, -1);
                MiRefreshVisibility?.Invoke(pvc, null);
                Plugin.Log?.LogInfo($"[Spectator] Presentation visibility refreshed -> Mode={VisionMode}, Empire={VisionEmpireIndex}");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Spectator] ForceRefreshPresentationVisibility warning: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(PresentationVisibilityController), "RefreshDebugVisibility")]
        internal static class Patch_RefreshDebugVisibility
        {
            static void Prefix(
                ref bool ___isFogOfWarEnabled,
                ref int ___currentEmpireExplorationBits,
                ref int ___currentEmpireVisibilityBits,
                ref int ___currentEmpireDetectionBits)
            {
                var mode = VisionMode;
                if (mode == SpectatorVisionMode.OmniVision)
                {
                    ___isFogOfWarEnabled = false;
                    ___currentEmpireExplorationBits = -1;
                    ___currentEmpireVisibilityBits = -1;
                    ___currentEmpireDetectionBits = -1;
                }
                else if (mode == SpectatorVisionMode.Empire)
                {
                    try
                    {
                        var gs = Snapshots.GameSnapshot;
                        var data = gs?.PresentationData;
                        var infos = data?.EmpireInfo;
                        int idx = VisionEmpireIndex;
                        if (infos!=null && idx>=0 && idx<infos.Length && infos[idx].EmpireIndex==idx)
                        {
                            ___isFogOfWarEnabled = true;
                            ___currentEmpireExplorationBits = infos[idx].ExplorationBits;
                            ___currentEmpireVisibilityBits = infos[idx].VisibilityBits;
                            ___currentEmpireDetectionBits = infos[idx].DetectionBits;
                        }
                    }
                    catch
                    {
                        CaptureDiagnostics.Unavailable();
                        // Keep default bits safely
                    }
                }
            }
        }

        [HarmonyPatch(typeof(PresentationVisibilityController), "IsTileVisible", new[] { typeof(int) })]
        internal static class Patch_IsTileVisible
        {
            static bool Prefix(ref bool __result)
            {
                if (VisionMode == SpectatorVisionMode.OmniVision)
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(PresentationVisibilityController), "IsTileExplored", new[] { typeof(int) })]
        internal static class Patch_IsTileExplored
        {
            static bool Prefix(ref bool __result)
            {
                if (VisionMode == SpectatorVisionMode.OmniVision)
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(PresentationVisibilityController), "IsTileDetected", new[] { typeof(int) })]
        internal static class Patch_IsTileDetected
        {
            static bool Prefix(ref bool __result)
            {
                if (VisionMode == SpectatorVisionMode.OmniVision)
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }
    }
}
