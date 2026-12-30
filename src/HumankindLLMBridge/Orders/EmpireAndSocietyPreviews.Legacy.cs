using System;
using HarmonyLib;
using DataUtils=Amplitude.Mercury.UI.Helpers.DataUtils;
using System.Collections.Generic;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static NativeEmpireQueryResponse InspectCurrentLegacyTooltip(int viewer,
            EmpireCompleteHumanView before,NativeEmpireQueryRequest q)
        {
            var native=new RequestSimulationEventEffectsMultipleEvaluations();
            var names=new List<string>(before.EraAndCulture.CurrentEraLegacyTooltipTraits);
            var originals=new FactionTrait[names.Count];

            var titles=new string[names.Count];

            // Main thread under the snapshot lock. Keep both row order and the
            // exact effect object order copied by AddEvaluationRequest.
            bool Bound(EmpireCompleteHumanView view,bool configure)
            {
                if (viewer!=q.Viewer || q.GameId!=SandboxAccess.GameId ||
                    !EmpirePreviewChecks.CanQuery(view,q) || view.Meta.EmpireGuid!=before.Meta.EmpireGuid ||
                    view.EraAndCulture.CurrentEraIndex!=before.EraAndCulture.CurrentEraIndex ||
                    view.EraAndCulture.CurrentFactionName!=before.EraAndCulture.CurrentFactionName ||
                    !LiveInScope(viewer,q.Turn,q.LoadId,out var me))return false;
                var traits=CurrentLegacySource.Rows(view,me);
                var shown=view.EraAndCulture.CurrentEraLegacyTooltipTraits;
                if (traits==null || traits.Count!=names.Count || names.Count!=shown.Count)return false;
                var db=Databases.GetDatabase<FactionTrait>(false);
                var data=AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.UI.Utils"),"DataUtils")
                    ?.GetValue(null) as DataUtils;
                if (db==null || data==null)return false;
                if (configure)
                {
                    native.ClearInput();
                    native.ClearOutput();
                    native.SimulationEventEffectsPerEvaluation.Reserve(names.Count);
                }
                for (int i=0;i<names.Count;i++)
                {
                    var trait=traits[i];
                    if (shown[i]!=names[i] || trait.Name.ToString()!=names[i] ||
                        !db.TryGetValue(trait.Name,out var definition) || !ReferenceEquals(trait,definition))return false;
                    // The same title lookup as the UI, localized by its text service.
                    if (!data.TryGetLocalizedTitle(trait.Name,out var title) || string.IsNullOrWhiteSpace(title) ||
                        title.StartsWith("%",StringComparison.Ordinal))return false;
                    if (configure)
                    {
                        originals[i]=trait;
                        titles[i]=title;
                        native.AddEvaluationRequest(trait.SimulationEventEffects);
                    }
                    else if (!ReferenceEquals(originals[i],trait) || titles[i]!=title)return false;
                }
                var input=native.SimulationEventEffectsPerEvaluation;
                if (input.Count!=traits.Count || input.Data==null || input.Count>input.Data.Length)return false;
                for (int i=0;i<traits.Count;i++)
                {
                    var expected=traits[i].SimulationEventEffects;
                    var sent=input.Data[i];
                    if (sent==null || expected==null || sent.Length!=expected.Length)return false;
                    for (int j=0;j<sent.Length;j++)
                        if (!ReferenceEquals(sent[j],expected[j]))return false;
                }
                return true;
            }

            bool Current() => CityRead.Locked(()=>Bound(before,true));
            if (!ReadWithTransientRetry(native,q.Turn,q.LoadId,Current,out string status))
                return FailEmpirePreview(q,status);
            var after=SnapshotSyncHook.GetEmpireHumanView(viewer,includeHexes:false,fresh:true);
            if (status!="Completed" || after?.Meta==null ||
                after.Meta.SandboxFrame<before.Meta.SandboxFrame ||
                !PreviewLockRetry.TryMainThreadLocked(()=>Bound(after,false),out _,out _,q.LoadId))
                return FailEmpirePreview(q,"Stale");

            var output=native.EffectsPerEvaluation;
            if (output.Count!=names.Count || output.Data==null || output.Count>output.Data.Length)
                return FailEmpirePreview(q,"Unavailable");
            var rows=new List<NativeLegacyEffectRow>();
            for (int i=0;i<names.Count;i++)
            {
                if (output.Data[i]==null)return FailEmpirePreview(q,"Unavailable");
                rows.Add(new NativeLegacyEffectRow {TraitName=names[i],Title=titles[i],Effects=output.Data[i]});
            }
            var response=new NativeEmpireQueryResponse
            {
                Selection=q, SandboxFrame=after.Meta.SandboxFrame, Succeeded=true, RequestStatus=status,
                CurrentLegacyTooltip=new NativeLegacyTooltip
                {
                    ViewerEmpireGuid=after.Meta.EmpireGuid,
                    CurrentEraIndex=after.EraAndCulture.CurrentEraIndex,
                    CurrentFactionName=after.EraAndCulture.CurrentFactionName,
                    Rows=rows
                }
            };
            return EmpirePreviewChecks.SafeResponse(before,after,q,response) ? response : FailEmpirePreview(q,"Stale");
        }
    }
}
