using System;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOperatorSessionWiringCases(Action<string,Action> register)
    {
        const string root="src/HumankindLLMBridge/";
        static bool Ordered(string body,params string[] tokens)
        {
            int pos=0;
            foreach(string token in tokens)
            {
                int next=body.IndexOf(token,pos,StringComparison.Ordinal);
                if(next<0)return false;
                pos=next+token.Length;
            }
            return true;
        }

        register("R280 local F9 checks preparing and held without attaching a gate to the other hotkeys",()=>
        {
            string spectator=V065Code(root+"SpectatorController.cs");
            string setup=V065Code(root+"ScenarioPreparation.cs");
            Assert(Ordered(spectator,"public static void ToggleAllAi()",
                "OperatorSessionWindow.AllowF9(ScenarioPreparation.HasPendingSetup, LlmTurnBarrierController.Enabled)",
                "ApplyUpdate(new SpectatorConfigUpdateRequest { AllAiAutoPlay = enable })",
                "catch (PlayerInputError) when (!enable && LlmTurnBarrierController.Enabled)") &&
                Ordered(setup,"bool HasPendingSetup","lock (Gate) return pending != null;") &&
                Ordered(V065Code(root+"SpectatorHudOverlay.cs"),"KeyCode.F8","ToggleZeroRenderLive()",
                    "KeyCode.F9","ToggleAllAi()","KeyCode.F10","CycleVisionMode()","KeyCode.F11","HudVisible"),
                "Lost the local hotkey guard or changed other controls.");
        });
        register("R280 operator exit checks identity, host, live loading and ownership before FSM commit",()=>
        {
            string session=V065Code(root+"SessionController.cs");
            Assert(Ordered(session,"RequestLeaveGame(","SnapshotSyncHook.MatchesLoad(loadId)",
                "MenuExitPolicy.CanDiscard(","CanClaimLeave(","Plugin.EnqueueMainThread(",
                "OperatorSessionWindow.OnHost(MainThreadWork.IsOnMainThread","!CanLeave()",
                "Services.GetService<IRuntimeService>","setupId!=null && !OperatorSessionWindow.CanCommitDiscard(",
                "RuntimeStateInGameType!=null","LoadingScreen.Visible","Volatile.Read(ref saving)",
                "OperatorSessionWindow.StillOwns(","fsm.PostStateChange(RuntimeStateOutGameType"),
                "Discard could use the cached loading flag, stale status owner or a non-Unity dispatcher.");
        });
        register("R280 save catalog has a completion bit and partial reads cannot end a session action",()=>
        {
            string session=V065Code(root+"SessionController.cs");
            Assert(Ordered(session,"ListSaves() => ReadSaveCatalog(out _, true)","complete = false;",
                "MiEnumerateDescriptors.Invoke(","foreach (var item in enumerable)","if (!includeDetails)",
                "else descriptorsOnly = false;","complete = descriptorsOnly;","if (includeDetails)",
                "Volatile.Read(ref saving)==0") &&
                Ordered(session,"void SetStatusIfCurrent(","lock (StatusLock)","StillOwns(expected,_lastAction)","SetStatus(next,error)"),
                "Unverified catalogue or stale status update.");
        });
        register("R280 named save is dispatched only once and publishes against its own late descriptor",()=>
        {
            string save=V065Code(root+"NamedSaves.cs");
            Assert(Ordered(save,"CanClaimNamed(","Interlocked.CompareExchange(ref saving,1,0)",
                "Plugin.StartMainThreadCoroutine(SaveOnMainThread(req,key))","ReadSaveCatalog(out complete,false)",
                "private static IEnumerator SaveOnMainThread(","OperatorSessionWindow.OnHost(",
                "MiQuickSave?.Invoke(","SaveExists","if (occupied)","ReadNamedCatalog(req)",
                "NamedCatalogRead.Vacant","bool sameWorld=SameNamedWorld(req,key);",
                "!sameWorld || !OperatorSessionWindow.CanSendNamed(req,sameWorld,AISnapshots.Game?.Turn,",
                "LoadingAtDispatch(),ReadSessionAction(),catalog","save.Invoke(svc,",
                "Time.realtimeSinceStartup + 90","if (req.QuickSave==true) yield break;",
                "i < 24","if (!SameNamedWorld(req,key))break;","ReadNamedCatalog(req)",
                "CanPublishNamed(SameNamedWorld(req,key),ReadSessionAction(),catalog)",
                "SetStatusIfCurrent(","SavingNamedGame","SavedGame:","+req.Title","WaitForSecondsRealtime(.25f)",
                "finally { Interlocked.Exchange(ref saving,0); }") &&
                save.Split("save.Invoke(svc,",StringSplitOptions.None).Length==2 &&
                save.Split("MiQuickSave?.Invoke(",StringSplitOptions.None).Length==2,
                "Wrong save invocation count, timing or success owner.");
        });
    }
}
