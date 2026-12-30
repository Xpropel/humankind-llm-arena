using Amplitude;
using HarmonyLib;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;
using MinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using ViewerRelation = Amplitude.Mercury.Interop.AI.Data.MinorToMajorRelation;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        private static class SpeedAccess
        {
            internal static readonly FieldInfo SpeedController = SandboxType == null ? null :
                AccessTools.Field(SandboxType, "GameSpeedController");
            internal static readonly FieldInfo SpeedDefinition = SpeedController == null ? null :
                AccessTools.Field(SpeedController.FieldType, "CurrentGameSpeedDefinition");
        }

        internal static GameSpeedDefinition ReadMinorGameSpeed()
        {
            // Cache only the field descriptors. The controller and definition can change on load.
            try
            {
                object controller = SpeedAccess.SpeedController?.GetValue(null);
                return controller == null ? null : SpeedAccess.SpeedDefinition?.GetValue(controller) as GameSpeedDefinition;
            }
            catch (System.Exception) { SocietyRead.Unavailable(); return null; }
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        // Called on the main thread immediately before the ticket. Only the
        // selected minor's relationship with this viewer can affect the review.
        internal static bool SameTreatyReplacement(int viewer,MinorFactionRelationDto shown,
            MinorTreaty treaty,string replacement)
        {
            var minors=Amplitude.Mercury.Interop.AI.Snapshots.Game?.MinorEmpires;
            if (minors==null || shown==null || viewer<0)return false;
            MinorEmpire minor=null;
            foreach (var row in minors)
            {
                if (row==null || row.EmpireIndex!=shown.MinorEmpireIndex)continue;
                if (minor!=null || !row.IsAlive)return false;
                minor=row;
            }
            if (minor?.RelationPerMajorEmpire==null || viewer>=minor.RelationPerMajorEmpire.Length)return false;
            var live=new MinorFactionRelationDto {MinorEmpireIndex=minor.EmpireIndex};
            ReadTreatyMembership(live,minor.RelationPerMajorEmpire[viewer]);
            var groups=minor.PatronageDefinition?.OrderedPatronageGroups;
            if (groups!=null)
                for (int i=0;i<groups.Length;i++)
                    live.PatronageGroups.Add(new MinorPatronageGroupDto{Level=i});
            ReadTreatyGroups(live,minor.PatronageDefinition);
            return shown.SameReplacement(live,treaty.ToString(),replacement);
        }

        private static void ReadMinorTreatyRules(MinorFactionRelationDto output, MinorEmpire minor, ViewerRelation relation)
        {
            ReadTreatyMembership(output,relation);
            // CanSetMinorFactionInDecline uses a strict comparison with this speed-scaled threshold.
            // Other empires' FreezeLifeCycle permissions are private. Never inspect or infer them.
            var speed = DiplomacyL1Access.ReadMinorGameSpeed();
            if (minor.SpawnerDefinition != null && speed != null &&
                NativeValue.ExactPrice(speed.DefaultGameSpeedMultiplier) is decimal multiplier && multiplier>0 &&
                minor.SpawnerDefinition.DeclineLifeTimeThreshold>=0)
            {
                decimal turns=decimal.Ceiling(minor.SpawnerDefinition.DeclineLifeTimeThreshold*multiplier);
                if (turns<=int.MaxValue) output.DeclineThresholdTurns=(int)turns;
            }

            var definition = minor.PatronageDefinition;
            var groups = definition?.OrderedPatronageGroups;
            if (groups == null || groups.Length == 0) return;
            if (NativeValue.Present(relation.PatronageStock) && NativeValue.Present(relation.PatronageShare))
                output.PatronageLevelForScore = SocietyRead.Count(definition.GetPatronageGroupIndexForScore(relation.PatronageStock, relation.PatronageShare));
            for (int level = 0; level < groups.Length; level++)
                output.PatronageGroups.Add(new MinorPatronageGroupDto
                {
                    Level = level, RequiredStock = SocietyRead.Count(groups[level].SwayBulkCap),
                    RequiredShare = NativeValue.Number(groups[level].SwayShareCap),
                    RequiredShareExact = NativeValue.Exact(groups[level].SwayShareCap)
                });
            ReadTreatyGroups(output,definition);
        }

        private static void ReadTreatyMembership(MinorFactionRelationDto output,ViewerRelation relation)
        {
            output.EnactedTreatiesCount=SocietyRead.Count(relation.NumberOfEnactedTreaties);
            // IsEnacted and NumberOfEnactedTreaties both consult this viewer's TreatyEnacted bits.
            for (int i = 0; i < (int)MinorTreaty.Count; i++)
                if (relation.IsEnacted((MinorTreaty)i))
                    output.EnactedTreaties.Add(((MinorTreaty)i).ToString());
            output.EnactedTreatiesKnown = output.EnactedTreaties.Count == output.EnactedTreatiesCount;
            if (!output.EnactedTreatiesKnown) output.EnactedTreaties.Clear();
        }

        private static void ReadTreatyGroups(MinorFactionRelationDto output,PatronageDefinition definition)
        {
            var groups=definition?.OrderedPatronageGroups;
            if (groups==null || definition.Treaties==null || output.PatronageGroups.Count!=groups.Length)return;
            for (int i = 0; i < (int)MinorTreaty.Count; i++)
            {
                var type = (MinorTreaty)i;
                var treaty = definition.GetTreatyDefinition(type);
                if (treaty != null && treaty.Treaty == type && treaty.GroupIndex < groups.Length)
                    output.PatronageGroups[(int)treaty.GroupIndex].Treaties.Add(type.ToString());
            }
        }
    }
}
