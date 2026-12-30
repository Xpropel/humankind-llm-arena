using System;
using Amplitude;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // AdministrativeCenterSnapshot.FillTerritoryInfo requests OwnerBeliefIndex,
        // even if the dominant religion or culture belongs to another player.
        // The indexed getter supplies local production, not normalized influence.
        private static void ReadOwnBeliefStrengths(EmpireCompleteHumanView view,
            Amplitude.Mercury.Interop.AI.WorldSnapshot world,bool faith)
        {
            try
            {
                var rows=faith?view.Religion?.TerritoryReligiousSpheres:view.CultureAndCivics?.TerritoryCulturalSpheres;
                if (rows==null || rows.Count==0 || world==null || AISnapshots.Game?.Turn!=view.Meta.Turn)return;
                var sandbox=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
                var manager=sandbox==null?null:AccessTools.Field(sandbox,faith?"ReligionManager":"CultureManager")?.GetValue(null);
                if (manager==null)return;
                Type type=manager.GetType();
                if (!(AccessTools.Field(type,"BeliefInfoPerTerritory")?.GetValue(manager) is ArrayWithFrame<TerritoryBeliefInfo> native) ||
                    native.Data==null || !(AccessTools.Property(type,"BeliefCount")?.GetValue(manager,null) is int count) || count<=0)
                    return;
                var getter=AccessTools.Method(type,"GetTerritoryBeliefStrengthFor",new[]{typeof(int),typeof(int)});
                if (getter==null || getter.ReturnType!=typeof(FixedPoint))return;
                var frame=faith?AISnapshots.Religion?.ReligionBeliefInfo:AISnapshots.Culture?.CulturalBeliefInfo;
                if (!frame.HasValue || frame.Value.Data==null)return;
                var observed=frame.Value;
                foreach (var row in rows)
                {
                    int id=row.TerritoryIndex;
                    if (!SocietyVisibility.Controls(view,id) || id>=observed.Length || id>=observed.Data.Length ||
                        id>=native.Length || id>=native.Data.Length)continue;
                    var claim=observed[id];
                    var now=native[id];
                    int owner=claim.OwnerBeliefIndex;
                    if (owner<0 || owner>=count || owner!=now.OwnerBeliefIndex ||
                        claim.InfluencerBeliefIndex!=now.InfluencerBeliefIndex)continue;
                    if (faith ? owner!=view.Religion.StateReligionIndex :
                        ResolveCultureEmpireFromBelief(world,owner)!=view.Meta.EmpireIndex)continue;
                    if (!(getter.Invoke(manager,new object[]{id,owner}) is FixedPoint strength) ||
                        !NativeValue.Exact(strength).HasValue)continue;
                    row.OwnerStrengthExact=NativeValue.Exact(strength);
                    if (owner!=claim.InfluencerBeliefIndex || owner!=row.DominantIndex ||
                        !SocietyVisibility.OwnerDominates(view,row,faith))continue;
                    row.DominantStrengthExact=row.OwnerStrengthExact;
                    row.DominantStrength=(float)row.DominantStrengthExact.Value;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Transition or unavailable manager. An unknown reading stays null.
            }
        }
    }
}
