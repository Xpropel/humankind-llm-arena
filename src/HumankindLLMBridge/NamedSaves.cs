using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Game;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using UnityEngine;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SessionController
    {
        private static int saving;

        public static SessionActionResponseDto RequestSaveGame(SessionSaveGameRequest req)
        {
            if (req?.QuickSave==null)return MakeResponse(false,"Specify QuickSave or explicitly choose a named save.");
            string key=SandboxManager.IsStarted ? SnapshotSyncHook.CacheKey : null;
            if (string.IsNullOrEmpty(key))
                return MakeResponse(false,"No current game.");
            if (req.QuickSave.Value && !string.IsNullOrEmpty(req.Title))
                return MakeResponse(false,"Use QuickSave=false and an unused title for a separate save.");
            if (!req.QuickSave.Value && (!ExperimentFiles.IsNewSaveTitle(req.Title) || !req.ExpectedTurn.HasValue ||
                req.ExpectedTurn < 0 || !SnapshotSyncHook.MatchesLoad(req.ExpectedLoadId)))
                return MakeResponse(false,"Named saves need a new title, the current load and expected turn.");
            if (!Plugin.HasMainThreadHost)return MakeResponse(false,"Save dispatcher unavailable.");
            bool accepted;
            lock (StatusLock)
            {
                accepted=(req.QuickSave.Value || OperatorSessionWindow.CanClaimNamed(_lastAction)) &&
                    Interlocked.CompareExchange(ref saving,1,0)==0;
                if (accepted) SetStatus("SaveGameRequested","");
            }
            if (!accepted)return MakeResponse(false,"Save or session transition in progress.");
            try
            {
                Plugin.StartMainThreadCoroutine(SaveOnMainThread(req,key));
                return MakeResponse(true,req.QuickSave.Value ? "Queued quick-save." : "Queued named save.");
            }
            catch
            {
                SetStatusIfCurrent("SaveGameRequested","SaveGameFailed","Unable to start saving.");
                Interlocked.Exchange(ref saving,0);
                return MakeResponse(false,"Unable to start saving.");
            }
        }

        private static NamedCatalogRead ReadNamedCatalog(SessionSaveGameRequest req)
        {
            bool complete;
            var rows=ReadSaveCatalog(out complete,false);
            return OperatorSessionWindow.Catalog(req,rows,complete);
        }

        private static bool SameNamedWorld(SessionSaveGameRequest req,string key)
        {
            try
            {
                return OperatorSessionWindow.OnHost(MainThreadWork.IsOnMainThread,()=>Plugin.HasMainThreadHost) &&
                    OperatorSessionWindow.SameNamedWorld(req,key,SnapshotSyncHook.CacheKey,
                        SnapshotSyncHook.MatchesLoad(req.ExpectedLoadId),SandboxManager.IsStarted);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static IEnumerator SaveOnMainThread(SessionSaveGameRequest req, string key)
        {
            try
            {
                object svc = null;
                Amplitude.AsyncOperation operation = null;
                try
                {
                    if (!OperatorSessionWindow.OnHost(MainThreadWork.IsOnMainThread,()=>Plugin.HasMainThreadHost) ||
                        string.IsNullOrWhiteSpace(key) || key != SnapshotSyncHook.CacheKey || !SandboxManager.IsStarted ||
                        req.ExpectedTurn.HasValue && AISnapshots.Game?.Turn != req.ExpectedTurn ||
                        req.ExpectedLoadId!=null && !SnapshotSyncHook.MatchesLoad(req.ExpectedLoadId))
                        throw new InvalidOperationException("Game changed before save.");
                    svc = GetSerializationService();
                    if (svc == null) throw new InvalidOperationException("Save service unavailable.");
                    if (req.QuickSave==true) operation = MiQuickSave?.Invoke(svc,null) as Amplitude.AsyncOperation;
                    else
                    {
                        // A field in another partial file can run before GameSerializationServiceType is initialized.
                        // Resolve from the interface only after a live service has been obtained.
                        var exists = AccessTools.Method(GameSerializationServiceType,"SaveExists",new[]{typeof(string)});
                        var save = AccessTools.Method(GameSerializationServiceType,"SaveGame");
                        if (save==null || save.GetParameters().Length!=2 ||
                            !(exists?.Invoke(svc,new object[]{req.Title}) is bool occupied))
                            throw new InvalidOperationException("The engine cannot check this named save.");
                        if (occupied)throw new InvalidOperationException("A save with this title already exists.");
                        var catalog=ReadNamedCatalog(req);
                        if (catalog==NamedCatalogRead.Unknown)
                            throw new InvalidOperationException("Cannot verify the named save catalogue.");
                        if (catalog!=NamedCatalogRead.Vacant)
                            throw new InvalidOperationException("A save with this title already exists.");
                        object normal = Enum.Parse(save.GetParameters()[1].ParameterType,"None");
                        bool sameWorld=SameNamedWorld(req,key);
                        if (!sameWorld || !OperatorSessionWindow.CanSendNamed(req,sameWorld,AISnapshots.Game?.Turn,
                            LoadingAtDispatch(),ReadSessionAction(),catalog))
                            throw new InvalidOperationException("Session changed before named save.");
                        operation = save.Invoke(svc,new[]{(object)req.Title,normal}) as Amplitude.AsyncOperation;
                    }
                    if (operation == null) throw new InvalidOperationException("No save operation returned.");
                    SetStatusIfCurrent("SaveGameRequested",req.QuickSave.Value ? "QuickSaveTriggered" : "SavingNamedGame", "");
                }
                catch (Exception ex)
                {
                    SetStatusIfCurrent("SaveGameRequested","SaveGameFailed",ex.GetBaseException().Message);
                    yield break;
                }

                float deadline = Time.realtimeSinceStartup + 90;
                while (!operation.IsDone && Time.realtimeSinceStartup < deadline) yield return null;
                if (!operation.IsDone || operation.LastException != null || SnapshotSyncHook.CacheKey != key)
                {
                    SetStatusIfCurrent(req.QuickSave.Value ? "QuickSaveTriggered" : "SavingNamedGame",
                        "SaveGameFailed","Game changed, timed out, or the engine could not finish the save.");
                    yield break;
                }
                if (req.QuickSave==true) yield break;
                for (int i = 0; i < 24; ++i)
                {
                    if (!OperatorSessionWindow.StillOwns("SavingNamedGame",ReadSessionAction()))yield break;
                    if (!SameNamedWorld(req,key))break;
                    var catalog=ReadNamedCatalog(req);
                    if (catalog==NamedCatalogRead.Exact &&
                        OperatorSessionWindow.CanPublishNamed(SameNamedWorld(req,key),ReadSessionAction(),catalog))
                    {
                        SetStatusIfCurrent("SavingNamedGame","SavedGame:"+req.Title,"");
                        yield break;
                    }
                    yield return new WaitForSecondsRealtime(.25f);
                }
                SetStatusIfCurrent("SavingNamedGame","SaveGameFailed","The original session or saved title and turn could not be confirmed.");
            }
            finally { Interlocked.Exchange(ref saving,0); }
        }
    }
}
