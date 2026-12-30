using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class ScienceGauge
        {
            // The one-item overload writes a caller-supplied value. No global UI target
            // or player focus changes. Never pass the live snapshot's UnlockInfo buffers.
            internal static readonly MethodInfo Sync=SimMajorEmpireFactsType==null?null:
                typeof(TechnologyInfo).GetMethod("Synchronize",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,
                    null,new[]{SimMajorEmpireFactsType,typeof(int),typeof(TechnologyInfo).MakeByRefType()},null);
        }

        // TechnologyWindow_TechnologyItem.RefreshProgress consumes the two native ratios
        // for queued items and unqueued investments above the engine's display threshold.
        // Never forward the temporary struct or any of its names, masks or unlock arrays.
        private static void ReadTechnologyGauges(EmpireCompleteHumanView view,object owner,object science,
            Array techs,Dictionary<string,int> names,TechnologyNodeDto[] unique,Func<bool> bound)
        {
            try
            {
                var game=AISnapshots.Game;
                var meta=view.Meta;
                var t=view.Technology;
                bool Current()=>game!=null && ReferenceEquals(game,AISnapshots.Game) &&
                    game.Turn==meta.Turn && game.SandboxFrame==meta.SandboxFrame && bound() &&
                    ResearchFields.RateValue?.GetValue(ResearchFields.Rate?.GetValue(owner),null) is FixedPoint rate &&
                    t.ResearchNetExact.HasValue && NativeValue.Exact(rate)==t.ResearchNetExact;
                if(ScienceGauge.Sync==null || !meta.IsAlive || t.QueueObserved!=true ||
                    t.QueueViewerEmpireIndex!=meta.EmpireIndex || t.QueueSource!=ResearchVisibility.Department ||
                    t.QueueConstraints==null || !Current() ||
                    !(ScienceCensus.Length?.GetValue(ScienceAccess.Technologies.GetValue(science),null) is int count) ||
                    count<=0 || count>techs.Length)return;
                var pending=new Dictionary<TechnologyNodeDto,TechnologyGaugeDto>();
                foreach(var n in unique)
                {
                    if(n.State=="Completed" || !n.IsInQueue.HasValue || !n.CostExact.HasValue ||
                        !n.InvestedScienceExact.HasValue || string.IsNullOrEmpty(n.DefinitionName) ||
                        (!n.IsInQueue.Value && !(n.InvestedScienceExact>0)) ||
                        !names.TryGetValue(n.DefinitionName,out int i) || i<0 || i>=count)continue;
                    var row=techs.GetValue(i);
                    if(!(ScienceAccess.Definition.GetValue(row) is TechnologyDefinition definition) ||
                        (definition.Visibility & TechnologyDefinition.VisibilityFlags.TechnologyScreen)==0 ||
                        definition.Name.ToString()!=n.DefinitionName ||
                        !(ResearchFields.Invested?.GetValue(row) is FixedPoint invested) ||
                        NativeValue.ExactPrice(invested)!=n.InvestedScienceExact ||
                        !(ScienceAccess.Enqueued.GetValue(row) is bool queued) || queued!=n.IsInQueue ||
                        !Current())continue;

                    var args=new object[]{owner,i,default(TechnologyInfo)};
                    ScienceGauge.Sync.Invoke(null,args);
                    if(!(args[2] is TechnologyInfo ui) || !Current() || !row.Equals(techs.GetValue(i)) ||
                        ui.TechnologyDefinitionName.ToString()!=n.DefinitionName || ui.TechnologyEraIndex!=n.EraIndex ||
                        ui.TechnologyState.ToString()!=n.State || NativeValue.ExactPrice(ui.ResearchCost)!=n.CostExact ||
                        (queued ? ui.IndexInQueue<0 : ui.IndexInQueue!=-1 || !(ui.ResearchInvestedInPercent>FixedPoint.Epsilon)))
                        continue;
                    var dto=new TechnologyGaugeDto{
                        ViewerEmpireIndex=meta.EmpireIndex,Turn=meta.Turn,SandboxFrame=meta.SandboxFrame,
                        TechnologyDefinitionName=n.DefinitionName,IndexInQueue=queued?(int?)ui.IndexInQueue:null,
                        ResearchInvestedInPercentExact=NativeValue.ExactPrice(ui.ResearchInvestedInPercent),
                        ResearchGainInPercentExact=NativeValue.Exact(ui.ResearchGainInPercent)};
                    if(ResearchVisibility.GaugeMatches(view,n,dto))pending.Add(n,dto);
                }
                if(Current())foreach(var pair in pending)pair.Key.Gauge=pair.Value;
            }
            catch(Exception) { SocietyRead.Unavailable(); }
        }
    }
}
