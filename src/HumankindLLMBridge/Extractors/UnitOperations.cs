using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static readonly Type AirCollectionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly PropertyInfo AirOwner = AirCollectionType == null ? null : AccessTools.Property(AirCollectionType, "EmpireIndex");
        private static readonly FieldInfo UnitExperience = AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit"), "Experience");
        private static readonly FieldInfo AbilityBits = AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit"), "TagAsAbilities");
        private static readonly FieldInfo DefAbilityBits = AccessTools.Field(typeof(UnitDefinition), "TagAsAbilities");

        internal static bool TryOwnCollection(int viewer, ulong id, int tile, bool squadron, out Dictionary<ulong,object> roster)
        {
            roster = null;
            if (viewer < 0 || id == 0 || tile < 0) return false;
            try
            {
                var source = SandboxAccess.TryGetSimulationEntity(id);
                if (source == null || TryGetUnitGuid(source)!=id ||
                    !(squadron ? AirCollectionType?.IsInstanceOfType(source) == true : ArmySimType?.IsInstanceOfType(source)==true) ||
                    !(ArmySightMembers.Slot?.GetValue(source) is int slot) || slot<0 ||
                    !((squadron ? AirOwner : PiArmyEmpireIndex)?.GetValue(source, null) is int owner) || owner != viewer ||
                    !(FiUnitCollectionWorldPos?.GetValue(source) is WorldPosition position) ||
                    !position.IsWorldPositionValid() || position.ToTileIndex() != tile) return false;
                var live = new Dictionary<ulong,object>();
                foreach (var unit in SandboxAccess.ReadReferenceCollection(FiUnitCollectionUnits?.GetValue(source)))
                {
                    ulong key = TryGetUnitGuid(unit);
                    if (key == 0 || live.ContainsKey(key)) return false;
                    live.Add(key, unit);
                }
                roster = live;
                return live.Count != 0;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool HasAbilityBit(bool[] flags, UnitTagAsAbility tag)
        {
            int idx = (int)tag;
            return flags != null && idx > 0 && idx < flags.Length && flags[idx];
        }

        private static void ReadUnitOperations(int seat, ulong id, int tile, bool air, List<UnitCompleteState> units,
            Dictionary<ulong,object> live=null)
        {
            if (units == null || units.Count == 0 ||
                live==null && !TryOwnCollection(seat,id,tile,air,out live))return;
            foreach (var u in units)
            {
                if (!(u.UnitGuid is ulong guid) || !live.TryGetValue(guid, out var entity)) continue;
                var definition = FiUnitUnitDefinition?.GetValue(entity) as UnitDefinition;
                if (definition == null || definition.Name.ToString() != u.DefinitionName) continue;
                try
                {
                    // Prefer live Unit.TagAsAbilities (includes promotion/status changes),
                    // falling back to UnitDefinition.TagAsAbilities if the runtime array is unavailable.
                    bool[] flags = AbilityBits?.GetValue(entity) as bool[];
                    if (flags == null || flags.Length < (int)UnitTagAsAbility.Count)
                        flags = DefAbilityBits?.GetValue(definition) as bool[];
                    if (flags != null && flags.Length >= (int)UnitTagAsAbility.Count)
                    {
                        var tags = new List<string>();
                        for (int i = 1; i < (int)UnitTagAsAbility.Count; i++)
                            if (flags[i]) tags.Add(((UnitTagAsAbility)i).ToString());
                        u.OwnAbilityTags = tags;
                    }
                    if (!(entity is BaseSimulationEntity sim)) continue;
                    float? Read(string key)
                    {
                        try
                        {
                            if (sim.TryGetPropertyValue(key, out FixedPoint fp)) return NativeValue.Number(fp);
                        }
                        catch { CaptureDiagnostics.Unavailable(); }
                        return null;
                    }
                    if (air)
                    {
                        if (sim.TryGetPropertyValue("AntiAirCombatStrength", out FixedPoint defense))
                        {
                            u.AntiAirCombatStrength=NativeValue.Number(defense);
                            u.AntiAirCombatStrengthExact=NativeValue.Exact(defense);
                        }
                        u.Experience=UnitExperience?.GetValue(entity) is FixedPoint xp ? NativeValue.Number(xp):null;
                        PopulateOwnUnitVeterancyXpProgress(entity, u);
                    }

                    // IL-verified semantics (Amplitude.Mercury.Firstpass.dll):
                    // - StrikeRadius is nuclear blast radius (DepartmentOfDefense.ProcessOrderNuclearStrike); 0 on artillery/regular units.
                    // - NumberOfBombardPerTurn has base descriptor value 1 on ALL units (including Riflemen/Main Battle Tanks),
                    //   while ArmyActionHelper.FillBombardFailuresPerUnit / ValidateOrderArtilleryStrike strictly gate on UnitTagAsAbility.Artillery (16),
                    //   SquadronActionHelper.FillAirStrikeFailuresPerUnit on AirStrike (1) || Interceptor (19),
                    //   SquadronActionHelper.FillMissileStrikeFailuresPerUnit on MissileStrike (18), and ValidateOrderNuclearStrike on NuclearStrike (17).
                    //   Gate BombardPerTurn strictly on actual bombard/air/missile/nuclear capability.
                    // - HackingRadius is used ONLY by AgentAncillary.GetInfiltrationActionRangeFor(TrackArmy|DisorganizeArmy),
                    //   while baseline Unit descriptor gives regular Riflemen/Tanks HackingRadius=1. Only expose for TrackArmy/DisorganizeArmy/Agent units.
                    bool hasNuclear = HasAbilityBit(flags, UnitTagAsAbility.NuclearStrike);
                    bool hasBombardCap = air ||
                        HasAbilityBit(flags, UnitTagAsAbility.Artillery) ||
                        HasAbilityBit(flags, UnitTagAsAbility.MultiBombard) ||
                        HasAbilityBit(flags, UnitTagAsAbility.AirStrike) ||
                        HasAbilityBit(flags, UnitTagAsAbility.Interceptor) ||
                        HasAbilityBit(flags, UnitTagAsAbility.MissileStrike) ||
                        hasNuclear;
                    bool hasHackCap =
                        HasAbilityBit(flags, UnitTagAsAbility.TrackArmy) ||
                        HasAbilityBit(flags, UnitTagAsAbility.DisorganizeArmy) ||
                        HasAbilityBit(flags, UnitTagAsAbility.Agent);

                    var rawStrike = Read("StrikeRadius");
                    var rawBombard = hasBombardCap ? Read("NumberOfBombardPerTurn") : null;
                    var rawHacking = hasHackCap ? Read("HackingRadius") : null;

                    float? strike = rawStrike.HasValue && (rawStrike.Value > 0f || hasNuclear) ? rawStrike : null;
                    float? bombard = hasBombardCap ? rawBombard : null;
                    float? hacking = hasHackCap ? rawHacking : null;

                    if (u.Operations != null)
                    {
                        // Strip baseline 0 StrikeRadius pre-filled from UnitInfo on non-nuclear units.
                        if (!hasNuclear && u.Operations.StrikeRadius == 0f && !(strike > 0f))
                            u.Operations.StrikeRadius = null;
                        // Strip baseline NumberOfBombardPerTurn pre-filled on non-bombarding units.
                        if (!hasBombardCap)
                            u.Operations.BombardPerTurn = null;
                        if (strike.HasValue) u.Operations.StrikeRadius = strike;
                        if (bombard.HasValue) u.Operations.BombardPerTurn = bombard;
                        if (hacking.HasValue) u.Operations.HackingRadius = hacking;
                    }
                    else if (strike.HasValue || bombard.HasValue || hacking.HasValue)
                    {
                        u.Operations = new UnitOperationsDto
                        {
                            StrikeRadius = strike,
                            BombardPerTurn = bombard,
                            HackingRadius = hacking
                        };
                    }
                }
                catch { CaptureDiagnostics.Unavailable(); /* The current roster is still valid. Missing measurements remain unknown. */ }
            }
        }
    }
}
