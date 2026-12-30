using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Only the current, already acquired EmpireScreen legacy tooltip. The
    // desktop CivilizationSnapshot is viewer-specific and is never used here.
    internal static class CurrentLegacySource
    {
        // SimulationEvaluator.Evaluate(..., effect, ...) IL_0024..0074.
        // These three native branches read definition descriptors / cost
        // modifiers with no source, target, RPN evaluation or variable provider.
        // Reject the entire group on any override or unverified branch.
        private static bool StaticEffects(FactionTrait trait)
        {
            if (trait.SimulationEventEffects==null)return false;
            foreach (var effect in trait.SimulationEventEffects)
            {
                if (effect==null || effect.Hidden ||
                    !string.IsNullOrEmpty(effect.SimulationEffectDescriptionOverride))return false;
                var kind=effect.GetType();
                if (kind!=typeof(SimulationEventEffect_ApplyDescriptor) &&
                    kind!=typeof(SimulationEventEffect_ApplyDiplomaticDescriptor) &&
                    kind!=typeof(SimulationEventEffect_ApplyCostModifier))return false;
            }
            return true;
        }

        internal static List<string> Observe(EmpireCompleteHumanView view,AIEmpire me)
        {
            try
            {
                var rows=Rows(view,me);
                return rows?.ConvertAll(trait=>trait.Name.ToString());
            }
            catch (Exception) {SocietyRead.Unavailable();return null;}
        }

        internal static List<FactionTrait> Rows(EmpireCompleteHumanView view,AIEmpire me)
        {
            var meta=view?.Meta;
            var era=view?.EraAndCulture;
            var game=AISnapshots.Game;
            if (meta==null || era==null || game==null || me?.LegacyTraits==null ||
                meta.EmpireIndex<0 || meta.EmpireIndex>=meta.NumberOfMajorEmpires || !meta.IsAlive ||
                meta.EmpireIndex!=me.EmpireIndex || !me.IsAlive || meta.EmpireGuid==0 ||
                meta.EmpireGuid!=(ulong)me.SimulationEntityGUID ||
                game.Turn!=meta.Turn || game.SandboxFrame<meta.SandboxFrame)
                return null;
            int current=me.EraDefinitionIndex;
            if (current!=era.CurrentEraIndex || current<0 ||
                StaticString.IsNullOrEmpty(me.FactionName) ||
                me.FactionName.ToString()!=era.CurrentFactionName)return null;
            if (!MetaEraL1Facts.TryReadLegacyGate(meta.EmpireIndex,meta.Turn,meta.EmpireGuid,current,me.FactionName,out var gate))
                return null;
            // MajorEmpire/Synchronizer copies the owning department's current
            // era and CivilizationInfo. The flat LegacyTraits list by itself
            // cannot prove that two visible traits belong to the same era.
            var history=me.CivilizationInfo;
            var summaries=history.EraSummariesByEraIndex;
            if (summaries==null || history.EraSummariesLength>summaries.Length ||
                current>=history.EraSummariesLength)return null;
            var entry=summaries[current];
            var names=entry.LegacyTraitsName;
            if (entry.FactionDefinitionName!=me.FactionName ||
                entry.EraStartType==EraSummaryInfo.StartType.None ||
                !Enum.IsDefined(typeof(EraSummaryInfo.StartType),entry.EraStartType) ||
                entry.StartingTurn<0 || entry.StartingTurn>meta.Turn ||
                names==null || names.Length<2 || names.Length>me.LegacyTraits.Count)return null;
            int offset=me.LegacyTraits.Count-names.Length;
            var rows=new List<FactionTrait>();
            for (int i=0;i<names.Length;i++)
            {
                var trait=me.LegacyTraits[offset+i];
                if (trait==null || StaticString.IsNullOrEmpty(names[i]) || trait.Name!=names[i])return null;
                // FindValidLegacyTraits skips hidden traits before counting.
                if (!DefinitionDatabaseResolver.VisibleFactionTrait(trait))continue;
                if (!StaticEffects(trait))return null;
                rows.Add(trait);
            }
            if (rows.Count<2 || era.LegacyTraitNames==null || rows.Count>era.LegacyTraitNames.Count)return null;
            int visible=era.LegacyTraitNames.Count-rows.Count;
            for (int i=0;i<rows.Count;i++)
                if (era.LegacyTraitNames[visible+i]!=rows[i].Name.ToString())return null;
            return ReferenceEquals(game,AISnapshots.Game) &&
                game.Turn==meta.Turn && history.Frame==me.CivilizationInfo.Frame &&
                ReferenceEquals(summaries,me.CivilizationInfo.EraSummariesByEraIndex) &&
                MetaEraL1Facts.VerifyLegacyGate(meta.EmpireIndex,meta.Turn,meta.EmpireGuid,current,me.FactionName,ref gate)
                ? rows : null;
        }
    }
}
