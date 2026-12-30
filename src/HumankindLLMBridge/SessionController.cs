using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Runtime;
using Amplitude.Framework.Session;
using Amplitude.Mercury;
using Amplitude.Mercury.Game;
using Amplitude.Mercury.Options;
using Amplitude.Mercury.Runtime;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using UnityEngine;
using IRuntimeService = Amplitude.Framework.Runtime.IRuntimeService;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Programmatic hands-free match lifecycle controller (List Saves, Load Save, Start New Game,
    /// Save Game, Leave Game) so both ZeroRender and PureSandboxHeadless modes can run completely
    /// without mouse/UI clicks.
    /// </summary>
    internal static partial class SessionController
    {
        private static readonly Type GameSerializationServiceType =
            AccessTools.TypeByName("Amplitude.Mercury.Game.IGameSerializationService");
        private static readonly Type RuntimeStateOutGameType =
            AccessTools.TypeByName("Amplitude.Mercury.Runtime.RuntimeState_OutGame");
        private static readonly Type RuntimeStateStagingType =
            AccessTools.TypeByName("Amplitude.Mercury.Runtime.RuntimeState_Staging");
        private static readonly Type RuntimeStateInGameType =
            AccessTools.TypeByName("Amplitude.Mercury.Runtime.RuntimeState_InGame");

        private static readonly MethodInfo MiEnumerateDescriptors =
            GameSerializationServiceType != null ? AccessTools.Method(GameSerializationServiceType, "EnumerateGameSaveDescriptors") : null;
        private static readonly MethodInfo MiGetLatestValid =
            GameSerializationServiceType != null ? AccessTools.Method(GameSerializationServiceType, "GetLatestValidGameSaveDescriptor") : null;
        private static readonly MethodInfo MiRetrieveByTitle =
            GameSerializationServiceType != null ? AccessTools.Method(GameSerializationServiceType, "RetrieveGameSaveDescriptorFromSave", new[] { typeof(string) }) : null;
        private static readonly MethodInfo MiQuickSave =
            GameSerializationServiceType != null ? AccessTools.Method(GameSerializationServiceType, "QuickSave") : null;

        private static readonly object StatusLock = new object();
        private static string _cachedRuntimeState = "Initializing";
        private static bool _cachedLoadingScreenVisible;
        private static string _cachedLoadingScreenTags = string.Empty;
        private static float _lastTickTime = -10f;
        private static string _lastAction = "None";
        private static string _lastError = string.Empty;
        private static string _pendingSaveId = string.Empty;
        private static string _abortedPreparationId = string.Empty;

        public static void TickMainThread()
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastTickTime < 0.25f) return;
            _lastTickTime = now;

            LocalizationResolver.TickMainThreadEnsureLanguage(now);

            string stateName = _cachedRuntimeState;
            bool menuObserved = false;
            try
            {
                var rt = Services.GetService<IRuntimeService>()?.Runtime;
                var cur = rt?.FiniteStateMachine?.CurrentState;
                if (cur != null)
                {
                    stateName = cur.GetType().Name;
                    menuObserved = cur.GetType() == RuntimeStateOutGameType;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }

            bool loadingVis = false;
            string loadingTags = string.Empty;
            try
            {
                loadingVis = LoadingScreen.Visible;
                loadingTags = LoadingScreen.GetJoinedTags() ?? string.Empty;
                if (menuObserved && !loadingVis && !SandboxManager.IsStarted)
                    ObserveDiplomacyContentAtMenu();
            }
            catch { CaptureDiagnostics.Unavailable(); }

            lock (StatusLock)
            {
                _cachedRuntimeState = stateName;
                _cachedLoadingScreenVisible = loadingVis;
                _cachedLoadingScreenTags = loadingTags;
            }
        }

        public static void CheckStartupCommandLineAutoLaunch()
        {
            var args = Environment.GetCommandLineArgs();
            bool autoAllAi = args.Any(a => a.Equals("--arena-all-ai", StringComparison.OrdinalIgnoreCase));
            bool loadLatest = args.Any(a => a.Equals("--arena-load-latest", StringComparison.OrdinalIgnoreCase));
            bool newGame = args.Any(a => a.Equals("--arena-new-game", StringComparison.OrdinalIgnoreCase));

            string loadSaveTitle = null;
            foreach (var a in args)
            {
                if (a.StartsWith("--arena-load-save=", StringComparison.OrdinalIgnoreCase))
                    loadSaveTitle = a.Substring("--arena-load-save=".Length).Trim('"');
            }

            if (autoAllAi && !loadLatest && string.IsNullOrEmpty(loadSaveTitle) && !newGame)
            {
                SpectatorController.ApplyUpdate(new SpectatorConfigUpdateRequest { AllAiAutoPlay = true });
            }

            if (loadLatest || !string.IsNullOrEmpty(loadSaveTitle))
            {
                Plugin.Log?.LogInfo($"[Session] Startup CLI auto-load requested: Latest={loadLatest}, Title='{loadSaveTitle}', AllAI={autoAllAi}");
                RequestLoadSave(new SessionLoadSaveRequest
                {
                    Latest = loadLatest,
                    Title = loadSaveTitle,
                    EnableAllAi = autoAllAi ? (bool?)true : null
                });
            }
            else if (newGame)
            {
                Plugin.Log?.LogInfo($"[Session] Startup CLI auto-new-game requested: AllAI={autoAllAi}");
                RequestNewGame(new SessionNewGameRequest
                {
                    EnableAllAi = autoAllAi ? (bool?)true : null
                });
            }
        }

        public static SessionStatusDto GetStatus()
        {
            lock (StatusLock)
            {
                var status = new SessionStatusDto
                {
                    RuntimeState = _cachedRuntimeState,
                    LoadingScreenVisible = _cachedLoadingScreenVisible,
                    LoadingScreenTags = _cachedLoadingScreenTags,
                    SandboxStarted = SandboxManager.IsStarted,
                    Turn = SnapshotSyncHook.LastTurn,
                    LastSessionAction = _lastAction,
                    AbortedPreparationId = _abortedPreparationId,
                    LastError = _lastError
                };
                ScenarioPreparation.ReadStatus(status);
                return status;
            }
        }

        public static List<SaveDescriptorDto> ListSaves() => ReadSaveCatalog(out _, true);

        private static List<SaveDescriptorDto> ReadSaveCatalog(out bool complete, bool includeDetails)
        {
            complete = false;
            var result = new List<SaveDescriptorDto>();
            try
            {
                var svc = GetSerializationService();
                if (svc == null || MiEnumerateDescriptors == null)
                    return result;

                if (MiEnumerateDescriptors.Invoke(svc, null) is IEnumerable enumerable)
                {
                    bool descriptorsOnly = true;
                    foreach (var item in enumerable)
                    {
                        if (item is GameSaveDescriptor d)
                        {
                            if (!includeDetails)
                            {
                                result.Add(new SaveDescriptorDto { Title=d.Title ?? string.Empty,Turn=d.Turn });
                                continue;
                            }
                            result.Add(new SaveDescriptorDto
                            {
                                Title = d.Title ?? string.Empty,
                                Turn = d.Turn,
                                SavedAt = d.DateTime,
                                PublisherName = d.PublisherName ?? string.Empty,
                                PublisherFame = d.PublisherFame,
                                IsSoloSave = d.IsSoloSave,
                                GameSpeed = d.GameSpeedDefinitionName.ToString()
                            });
                        }
                        else descriptorsOnly = false;
                    }
                    complete = descriptorsOnly;
                }
            }
            catch (Exception ex)
            {
                if (includeDetails)
                {
                    lock (StatusLock)
                    {
                        if (System.Threading.Volatile.Read(ref saving)==0 && _lastAction!="LeaveGameRequested")
                            SetStatus("ListSaves",ex.Message);
                    }
                }
                Plugin.Log?.LogWarning($"[Session] ListSaves error: {ex.Message}");
            }

            result.Sort((a, b) => b.SavedAt.CompareTo(a.SavedAt));
            return result;
        }

        public static SessionActionResponseDto RequestLoadSave(SessionLoadSaveRequest req)
        {
            if (req==null || (req.Latest==true)==!string.IsNullOrWhiteSpace(req.Title) || req.ExpectedTurn<0 ||
                req.Latest==true && req.ExpectedTurn.HasValue)
                return MakeResponse(false,"Choose one save title or Latest=true. A turn check needs a named save.");

            if (!string.IsNullOrEmpty(req.LocalSetupId) && (req.RequireIdleMenu!=true || req.EnableAllAi!=true || req.Latest==true ||
                !ExperimentFiles.ValidId(req.LocalSetupId) || !req.ExpectedTurn.HasValue || !ExperimentFiles.IsSource(req.Title)))
                return MakeResponse(false,"Local setup requires an exact save, turn and idle menu.");
            if (req.RequireIdleMenu==true && !MenuExitPolicy.Allows(GetStatus(),LlmTurnBarrierController.Enabled))
                return MakeResponse(false,"Loading requires an idle menu.");
            SetStatus("LoadSaveRequested", string.Empty);
            Plugin.StartMainThreadCoroutine(GuardSession(DoLoadSaveCoroutine(req), "LoadSaveFailed"));
            return MakeResponse(true, req.Latest==true
                ? "Queued loading latest valid save."
                : $"Queued loading save '{req.Title}'.");
        }

        public static SessionActionResponseDto RequestNewGame(SessionNewGameRequest req)
        {
            if (req==null || req.SlotCount<=0 ||
                new[]{req.GameSpeed,req.WorldSize,req.Difficulty,req.EndGameConditions}.Any(x=>x!=null && string.IsNullOrWhiteSpace(x)))
                return MakeResponse(false,"Invalid lobby options.");
            if (req.ExtraGameOptions!=null && req.ExtraGameOptions.Any(kv=>
                string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value) ||
                !kv.Key.StartsWith("GameOption_",StringComparison.Ordinal) ||
                kv.Key is "GameOption_SlotCount" or "GameOption_WorldSize" or "GameOption_GameSpeed" or
                    "GameOption_GameDifficulty" or "GameOption_EndGameConditions"))
                return MakeResponse(false,"Supply each game option once, by its native name.");
            if (!string.IsNullOrEmpty(req.LocalSetupId) && (req.RequireIdleMenu!=true || req.EnableAllAi!=true || !req.SlotCount.HasValue ||
                !ExperimentFiles.ValidId(req.LocalSetupId) || LlmTurnBarrierController.Enabled))
                return MakeResponse(false,"Local setup needs an idle menu and all-AI mode.");
            if (req.RequireIdleMenu==true)
            {
                var status = GetStatus();
                if (status.SandboxStarted || status.LoadingScreenVisible || status.RuntimeState != "RuntimeState_OutGame")
                    return MakeResponse(false, "Verification requires an idle menu.");
            }
            SetStatus("NewGameRequested", string.Empty);
            Plugin.StartMainThreadCoroutine(GuardSession(DoNewGameCoroutine(req), "NewGameFailed"));
            return MakeResponse(true, "Queued programmatic new-game creation and launch.");
        }

        public static bool RequestQuitFromMenu()
        {
            var state = GetStatus();
            if (!MenuExitPolicy.Responsive(SpectatorHudOverlay.MainThreadAgeMs) ||
                !MenuExitPolicy.Allows(state, LlmTurnBarrierController.Enabled)) return false;
            lock (StatusLock)
            {
                if (_lastAction != state.LastSessionAction) return false;
                _lastAction = "QuitGameRequested";
                _lastError = string.Empty;
            }
            // Only the Unity main thread may quit. Re-check real state after dispatch.
            Plugin.EnqueueMainThread(() =>
            {
                try
                {
                    var fsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
                    if (GetStatus().LastSessionAction != "QuitGameRequested") return;
                    if (RuntimeStateOutGameType == null || fsm?.CurrentState?.GetType() != RuntimeStateOutGameType ||
                        SandboxManager.IsStarted || LoadingScreen.Visible || LlmTurnBarrierController.Enabled)
                    {
                        SetStatus("QuitGameFailed", "Session changed before menu exit.");
                        return;
                    }
                    Plugin.Log?.LogInfo("[Session] Exiting HUMANKIND from idle menu.");
                    UnityEngine.Application.Quit();
                }
                catch (Exception)
                {
                    SetStatus("QuitGameFailed", "Menu exit failed.");
                }
            });
            return true;
        }

        public static SessionActionResponseDto RequestLeaveGame(string setupId=null,string loadId=null)
        {
            var before=GetStatus();
            if (!MenuExitPolicy.Responsive(SpectatorHudOverlay.MainThreadAgeMs) ||
                MenuExitPolicy.LeaveInProgress(before))
                return MakeResponse(false,"Unity is unavailable or a leave request is still pending.");
            bool CanLeave() => setupId==null
                ? !LlmTurnBarrierController.Enabled
                : SnapshotSyncHook.MatchesLoad(loadId) && MenuExitPolicy.CanDiscard(GetStatus(),setupId,
                    SpectatorController.AllAiAutoPlay,LlmTurnBarrierController.Enabled);
            if (!CanLeave()) return MakeResponse(false,"No matching held scenario. No game was closed.");
            bool accepted;
            lock(StatusLock)
            {
                accepted=OperatorSessionWindow.CanClaimLeave(before.LastSessionAction,_lastAction,
                    setupId!=null,System.Threading.Volatile.Read(ref saving)!=0);
                if (accepted) { _lastAction="LeaveGameRequested"; _lastError=string.Empty; }
            }
            if (!accepted)return MakeResponse(false,"Session changed before the request.");
            Plugin.EnqueueMainThread(() =>
            {
                try
                {
                    if (!OperatorSessionWindow.OnHost(MainThreadWork.IsOnMainThread,()=>Plugin.HasMainThreadHost) ||
                        !CanLeave())
                    {
                        SetStatusIfCurrent("LeaveGameRequested","LeaveGameFailed","Session or Unity dispatcher changed.");
                        return;
                    }
                    var fsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
                    if (fsm == null || RuntimeStateOutGameType == null ||
                        (setupId!=null && !OperatorSessionWindow.CanCommitDiscard(
                            RuntimeStateInGameType!=null && fsm.CurrentState?.GetType()==RuntimeStateInGameType,
                            LoadingScreen.Visible,System.Threading.Volatile.Read(ref saving)!=0)))
                    {
                        SetStatusIfCurrent("LeaveGameRequested","LeaveGameFailed","World changed before leaving.");
                        return;
                    }
                    if (!OperatorSessionWindow.StillOwns("LeaveGameRequested",ReadSessionAction()))return;
                    fsm.PostStateChange(RuntimeStateOutGameType, Array.Empty<object>());
                    SetStatusIfCurrent("LeaveGameRequested","LeavingToOutGame",string.Empty);
                    Plugin.Log?.LogInfo("[Session] Posted transition to RuntimeState_OutGame.");
                }
                catch (Exception ex)
                {
                    SetStatusIfCurrent("LeaveGameRequested","LeaveGameFailed",ex.Message);
                }
            });
            return MakeResponse(true, "Queued leave-game transition to OutGame.");
        }

        // Unity advances this iterator after the HTTP request has returned. Record a terminal
        // state even when a validation error first occurs after waiting for the menu.
        private static IEnumerator GuardSession(IEnumerator operation, string failure)
        {
            using (operation as IDisposable)
            {
                while (true)
                {
                    object current;
                    try
                    {
                        if (!operation.MoveNext()) yield break;
                        current = operation.Current;
                    }
                    catch (PlayerInputError error)
                    {
                        SetStatus(failure, error.Message);
                        yield break;
                    }
                    catch (Exception error)
                    {
                        SetStatus(failure, "Session operation failed.");
                        Plugin.Log?.LogError("[Session] " + failure + " " + error.GetType().Name);
                        yield break;
                    }
                    yield return current;
                }
            }
        }

        private static IEnumerator DoLoadSaveCoroutine(SessionLoadSaveRequest req)
        {
            // Wait up to 45s for RuntimeState_OutGame (or already in game -> leave first)
            float deadline = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var fsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
                var curType = fsm?.CurrentState?.GetType();
                if (req.RequireIdleMenu==true && (curType != RuntimeStateOutGameType || SandboxManager.IsStarted ||
                    LoadingScreen.Visible || LlmTurnBarrierController.Enabled))
                {
                    SetStatus("LoadSaveFailed","Menu changed. No game was closed.");
                    yield break;
                }
                if (curType == RuntimeStateOutGameType)
                    break;
                if (curType==RuntimeStateInGameType && req.RequireIdleMenu!=false)
                {
                    SetStatus("MenuRequired","A running game is protected. Return to the menu first.");
                    yield break;
                }
                if (curType == RuntimeStateInGameType)
                {
                    fsm.PostStateChange(RuntimeStateOutGameType, Array.Empty<object>());
                }
                yield return new WaitForSecondsRealtime(0.25f);
            }

            var rtFsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
            if (rtFsm == null || rtFsm.CurrentState?.GetType() != RuntimeStateOutGameType)
            {
                SetStatus("LoadSaveFailed", "Timed out waiting for RuntimeState_OutGame.");
                yield break;
            }

            if (req.EnableAllAi.HasValue)
                SpectatorController.ApplyUpdate(new SpectatorConfigUpdateRequest {AllAiAutoPlay=req.EnableAllAi});

            GameSaveDescriptor descriptor = null;
            try
            {
                var svc = GetSerializationService();
                if (svc == null)
                {
                    SetStatus("LoadSaveFailed", "IGameSerializationService is null.");
                    yield break;
                }

                if (req.Latest==true)
                {
                    descriptor = MiGetLatestValid?.Invoke(svc, null) as GameSaveDescriptor;
                }
                else
                {
                    descriptor = MiRetrieveByTitle?.Invoke(svc, new object[] { req.Title }) as GameSaveDescriptor;
                    if (descriptor == null && MiEnumerateDescriptors?.Invoke(svc, null) is IEnumerable list)
                    {
                        string wanted = req.Title.Replace(".ctr", string.Empty).Trim();
                        foreach (var item in list)
                        {
                            if (item is GameSaveDescriptor d && !string.IsNullOrEmpty(d.Title) &&
                                d.Title.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                            {
                                descriptor = d;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus("LoadSaveFailed", ex.Message);
                Plugin.Log?.LogError($"[Session] LoadSave descriptor error: {ex}");
                yield break;
            }

            if (descriptor == null)
            {
                SetStatus("LoadSaveFailed", $"Save descriptor not found (Latest={req.Latest}, Title='{req.Title}').");
                yield break;
            }

            try
            {
                if (req.ExpectedTurn.HasValue && (descriptor.Turn != req.ExpectedTurn || descriptor.Title != req.Title) ||
                    !ScenarioPreparation.Arm(req.LocalSetupId,descriptor.Title,descriptor.Turn))
                {
                    SetStatus("LoadSaveFailed","Save identity, turn or local preparation did not match.");
                    yield break;
                }
                var param = new RuntimeStateGameSaveDescriptorParameter(descriptor);
                rtFsm.PostStateChange(RuntimeStateStagingType, new object[] { param });
                SetStatus($"LoadingSave:{descriptor.Title}", string.Empty,req.LocalSetupId);
                Plugin.Log?.LogInfo($"[Session] Posted RuntimeState_Staging with save '{descriptor.Title}' (Turn {descriptor.Turn}).");
            }
            catch (Exception ex)
            {
                SetStatus("LoadSaveFailed", ex.Message);
                ScenarioPreparation.Clear("StagingFailed");
                Plugin.Log?.LogError($"[Session] PostStateChange error: {ex}");
            }
        }

        private static IEnumerator DoNewGameCoroutine(SessionNewGameRequest req)
        {
            float deadline = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var fsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
                var curType = fsm?.CurrentState?.GetType();
                if (req.RequireIdleMenu==true && (RuntimeStateOutGameType == null || curType != RuntimeStateOutGameType ||
                    SandboxManager.IsStarted || GetStatus().LoadingScreenVisible))
                {
                    SetStatus("NewGameFailed", "Menu changed before verification. No game was closed.");
                    yield break;
                }
                if (curType == RuntimeStateOutGameType)
                    break;
                if (curType==RuntimeStateInGameType && req.RequireIdleMenu!=false)
                {
                    SetStatus("MenuRequired","A running game is protected. Return to the menu first.");
                    yield break;
                }
                if (curType == RuntimeStateInGameType)
                {
                    fsm.PostStateChange(RuntimeStateOutGameType, Array.Empty<object>());
                }
                yield return new WaitForSecondsRealtime(0.25f);
            }

            var rtFsm = Services.GetService<IRuntimeService>()?.Runtime?.FiniteStateMachine;
            if (rtFsm == null || rtFsm.CurrentState?.GetType() != RuntimeStateOutGameType)
            {
                SetStatus("NewGameFailed", "Timed out waiting for RuntimeState_OutGame.");
                yield break;
            }

            if (req.EnableAllAi.HasValue)
                SpectatorController.ApplyUpdate(new SpectatorConfigUpdateRequest {AllAiAutoPlay=req.EnableAllAi});

            rtFsm.PostStateChange(RuntimeStateStagingType, Array.Empty<object>());
            SetStatus("OpeningNewGameLobby", string.Empty);

            float lobbyDeadline = Time.realtimeSinceStartup + 30f;
            Session session = null;
            while (Time.realtimeSinceStartup < lobbyDeadline)
            {
                session = Services.GetService<ISessionService>()?.Session;
                if (session != null && session.IsOpened)
                    break;
                yield return new WaitForSecondsRealtime(0.25f);
            }

            if (session == null || !session.IsOpened)
            {
                SetStatus("NewGameFailed", "Timed out waiting for staging lobby session to open.");
                yield break;
            }

            try
            {
                var options=Services.GetService<IGameOptionsService>();
                var edits=new Dictionary<string,string>(StringComparer.Ordinal);
                if (req.SlotCount.HasValue)edits.Add("GameOption_SlotCount",req.SlotCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (req.WorldSize!=null)edits.Add("GameOption_WorldSize",req.WorldSize);
                if (req.GameSpeed!=null)edits.Add("GameOption_GameSpeed",req.GameSpeed);
                if (req.Difficulty!=null)edits.Add("GameOption_GameDifficulty",req.Difficulty);
                if (req.EndGameConditions!=null)edits.Add("GameOption_EndGameConditions",req.EndGameConditions);
                if (req.ExtraGameOptions!=null)foreach (var pair in req.ExtraGameOptions)edits.Add(pair.Key,pair.Value);
                foreach (var pair in edits)
                    if (options?.GetOption(new StaticString(pair.Key))==null)
                        throw new InvalidOperationException("No matching lobby option "+pair.Key);
                foreach (var pair in edits)
                {
                    var key=new StaticString(pair.Key);
                    if (options.GetOption(key).CurrentValue!=pair.Value)options.SetOption(key,pair.Value);
                    if (options.GetOption(key).CurrentValue!=pair.Value)
                        throw new InvalidOperationException("Lobby did not accept "+pair.Key+". Match not launched.");
                }
                if (req.SlotCount.HasValue)
                {
                    if (!(session is Amplitude.Mercury.Session.Session mercurySession) || mercurySession.Slots==null)
                        throw new InvalidOperationException("Player slots unavailable.");
                    mercurySession.Slots.SetSlotCount(req.SlotCount.Value);
                }
                foreach (var pair in edits)
                    if (options.GetOption(new StaticString(pair.Key))?.CurrentValue!=pair.Value)
                        throw new InvalidOperationException("Lobby changed "+pair.Key+". Match not launched.");
            }
            catch (Exception optEx)
            {
                SetStatus("NewGameFailed",optEx.Message);
                Plugin.Log?.LogWarning("[Session] "+optEx.Message);
                yield break;
            }
            yield return null;

            try
            {
                if (!string.IsNullOrEmpty(req.LocalSetupId) && (!req.SlotCount.HasValue || !ScenarioPreparation.Arm(req.LocalSetupId,"",-1,req.SlotCount.Value)))
                {
                    SetStatus("NewGameFailed","Local preparation did not match.");
                    yield break;
                }
                session.Metadata.SetMetadata("Ready", true);
                SetStatus("NewGameLaunching", string.Empty);
                Plugin.Log?.LogInfo($"[Session] Staging lobby Ready=true posted (Slots={req.SlotCount}, World={req.WorldSize}, Speed={req.GameSpeed}, Diff={req.Difficulty}, EndGame={req.EndGameConditions ?? "default"}); launching new game.");
            }
            catch (Exception ex)
            {
                ScenarioPreparation.Clear("StagingFailed");
                SetStatus("NewGameFailed", ex.Message);
                Plugin.Log?.LogError($"[Session] SetMetadata Ready failed: {ex}");
            }
        }

        private static object GetSerializationService()
        {
            if (GameSerializationServiceType == null) return null;
            return Services.GetService(GameSerializationServiceType);
        }

        // A failed background game start can restore OutGame without a leave request.
        // Keep in-flight and unrelated transitions protected, even for the same title.
        internal static void NoteAbortedLoad(string id,string title)
        {
            lock (StatusLock)
            {
                if (!ExperimentFiles.ValidId(id) || id!=_pendingSaveId || _lastAction!="LoadingSave:"+title) return;
                _pendingSaveId=string.Empty;
                _abortedPreparationId=id;
                _lastAction="LoadSaveFailed";
                _lastError="The selected sandbox shut down before binding a world.";
            }
        }

        // Check and publish together. Do not call the game or wait for the dispatcher under StatusLock.
        private static string ReadSessionAction()
        {
            lock (StatusLock) return _lastAction;
        }

        private static void SetStatusIfCurrent(string expected,string next,string error)
        {
            lock (StatusLock)
            {
                if (OperatorSessionWindow.StillOwns(expected,_lastAction)) SetStatus(next,error);
            }
        }

        // Called from the named-save coroutine's dispatch path only.
        private static bool? LoadingAtDispatch() => LoadingScreen.Visible;

        private static void SetStatus(string action, string error,string pendingSaveId=null)
        {
            lock (StatusLock)
            {
                _pendingSaveId = pendingSaveId ?? string.Empty;
                _abortedPreparationId = string.Empty;
                _lastAction = action;
                _lastError = error ?? string.Empty;
            }
        }

        private static SessionActionResponseDto MakeResponse(bool accepted, string msg)
        {
            return new SessionActionResponseDto
            {
                Accepted = accepted,
                Message = msg,
                Status = GetStatus()
            };
        }
    }
}
