using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;
using HarmonyLib;
using Amplitude.Mercury.Data.Simulation.Prerequisites;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Method identity is stable for the lifetime of the loaded assembly. The answer
        // depends on the current rules and DLC, so evaluate the prerequisite on every read.
        private static class ContentBinding
        {
            internal static readonly System.Reflection.MethodInfo Check = Resolve();

            private static System.Reflection.MethodInfo Resolve()
            {
                try
                {
                    var helper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DownloadableContentHelper");
                    return helper==null ? null : AccessTools.Method(helper,"IsValid",
                        new[]{typeof(DownloadableContentPrerequisite).MakeByRefType()});
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }
        }

        private static bool ActiveContent(DownloadableContentPrerequisite requirement)
        {
            try
            {
                return ContentBinding.Check?.Invoke(null,new object[]{requirement}) is bool active && active;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        // Ask the same rule evaluator the game uses to place an integer value on its ruler.
        // SectionIndex restarts in each orientation. It is not a distance from the centre.
        private static List<IdeologySectionDto> ReadIdeologySections(StaticString axis)
        {
            var rows = new List<IdeologySectionDto>();
            try
            {
                var db = Databases.GetDatabase<IdeologicalAxisDefinition>(false);
                if (db == null || !db.TryGetValue(axis, out var rule) || rule?.Orientations == null ||
                    rule.MinValue > rule.MaxValue || FixedPoint.One.Raw <= 0 ||
                    (long)rule.MinValue * FixedPoint.One.Raw <= int.MinValue ||
                    (long)rule.MaxValue * FixedPoint.One.Raw >= int.MaxValue) return rows;
                IdeologySectionDto previous = null;
                for (long n = rule.MinValue; n <= rule.MaxValue; n++)
                {
                    int value = (int)n;
                    if (!rule.TryGetIdeologicalOrientationAndSectionFor((FixedPoint)value, out int o, out int s) ||
                        o < 0 || o >= rule.Orientations.Length || rule.Orientations[o]?.Sections == null ||
                        s < 0 || s >= rule.Orientations[o].Sections.Length) { rows.Clear(); break; }
                    var orientation = rule.Orientations[o];
                    string name = orientation.Name.ToString();
                    if (previous != null && previous.Orientation == name && previous.SectionIndex == s)
                    {
                        previous.Maximum = value;
                        continue;
                    }
                    previous = new IdeologySectionDto { Orientation = name, SectionIndex = s, Minimum = value, Maximum = value };
                    var effects = orientation.Sections[s].Effects;
                    if (effects != null)
                    {
                        foreach (var effect in effects)
                            if (effect is SimulationEventEffect_ApplyDescriptor descriptor && !effect.Hidden &&
                                ActiveContent(effect.DlcPrerequisite) && !StaticString.IsNullOrEmpty(descriptor.Descriptor.ElementName))
                                previous.PublicDescriptors.Add(descriptor.Descriptor.ElementName.ToString());
                        NativeDescriptorEffectFormatter.PopulateIdeologySectionEffects(previous, effects, ActiveContent);
                    }
                    rows.Add(previous);
                }
            }
            catch (Exception) { rows.Clear(); }
            return rows;
        }
    }
}
