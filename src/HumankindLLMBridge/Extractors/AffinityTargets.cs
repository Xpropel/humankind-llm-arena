using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void AttachAffinityChoices(EmpireCompleteHumanView v,AIEmpire me)
        {
            int seat=me.EmpireIndex;
            var a=v.EraAndCulture;
            string key=AffinityGuard.Current(a.AffinityOrientation);
            if(key=="" || seat!=v.Meta.EmpireIndex || !v.Map.HexTilesIncluded)return;
            var set=new AffinityChoiceSet {ViewerEmpireIndex=seat,Turn=v.Meta.Turn,SandboxFrame=v.Meta.SandboxFrame,Ability=key};
            int? Timer(int value)=>NativeValue.FiniteTurns(value);
            if(key==AffinityGuard.Cultural)
            {
                foreach(var t in v.Map.ExploredTerritories.Where(t=>t.OwnerEmpireIndex==seat && t.TerritoryIndex>=0))
                {
                    var q=new AffinityChoice{TargetId=(ulong)t.TerritoryIndex};
                    if(SandboxAccess.TryGetCulturalAffinityDiagnostics(seat,t.TerritoryIndex,out var flags,out var cd,out var price,v,out var gain))
                    {
                        q.FailureFlags=flags;
                        q.CooldownTurns=cd;
                        q.MoneyCost=price;
                        q.CulturalPreview=gain;
                    }
                    set.Targets.Add(q);
                }
            }
            else if(key==AffinityGuard.Expansionist)
            {
                foreach(var army in v.Military.OwnArmies.Where(x=>x.OwnerEmpireIndex==seat && x.ArmyGuid!=0))
                {
                    var tile=v.Map.ExploredHexTiles.FirstOrDefault(x=>x.TileIndex==army.TileIndex &&
                        x.VisibilityState=="LiveVisible" && x.Column==army.Column && x.Row==army.Row);
                    if(tile==null || !SandboxAccess.SameAnnexArmy(seat,army.ArmyGuid,tile.TileIndex,army.State))continue;
                    var q=new AffinityChoice{TargetId=army.ArmyGuid};
                    var t=v.Map.ExploredTerritories.FirstOrDefault(x=>x.TerritoryIndex==tile.TerritoryIndex);
                    // The army-only menu does not test its current cell. OrderToggle
                    // performs the extra position test for starts, never for cancellation.
                    q.Annexing=army.State=="StealingTerritory";
                    if(SandboxAccess.TryGetExpansionistAnnexDiagnostics(seat,army.ArmyGuid,out var flags,out var cd))
                    {
                        q.CooldownTurns=cd;
                        if(flags!="None" || q.Annexing==true)q.FailureFlags=flags;
                        else if(AffinityGuard.VisibleContact(v,t,tile) && SandboxAccess.CurrentAnnexPosition(seat,army.ArmyGuid,tile.TileIndex,out var at,out int? duration))
                        {
                            q.FailureFlags=at;
                            q.TerritoryActionTurns=duration;
                        }
                        // TerritoryActionTurns describes a prospective position only.
                        // Active annexations carry their raw pin inputs on the own army.
                    }
                    set.Targets.Add(q);
                }
            }
            else
            {
                foreach(var city in v.Settlements.Where(x=>x.Status=="City" && x.SettlementGuid!=0))
                {
                    var native=me.Settlements?.FirstOrDefault(s=>s?.Empire?.EmpireIndex==seat &&
                        (ulong)s.SimulationEntityGUID==city.SettlementGuid && s.SettlementStatus.ToString()=="City");
                    var q=new AffinityChoice{TargetId=city.SettlementGuid};
                    set.Targets.Add(q);
                    if(native==null || native.TileIndex!=city.TileIndex)continue;
                    q.CityOrderValid=ReadCityAbilityOrder(v,city,key);
                    if(key==AffinityGuard.Farmer)
                    {
                        if(SandboxAccess.TryGetFarmerStealPopDiagnostics(seat,city.SettlementGuid,out var flags,out var cd,out var cost))
                        {
                            q.FailureFlags=flags;
                            q.CooldownTurns=cd;
                            q.InfluenceCost=cost;
                            q.PopulationGain=ReadFarmerGain(v,city,q);
                        }
                    }
                    else if(key==AffinityGuard.Militarist)
                    {
                        if(SandboxAccess.TryGetMilitaristRaiseMilitiaDiagnostics(seat,city.SettlementGuid,out var flags,out var cd))
                        {
                            q.FailureFlags=flags;
                            q.CooldownTurns=cd;
                        }
                        q.PopulationCost=AffinitySource.ReservistPrice(me.MilitaristAffinityInfo);
                    }
                    else if(key==AffinityGuard.Builder)
                    {
                        var m=native.BuilderAffinityInfo;
                        q.ToggledOn=m.IsToggledOn;
                        q.CooldownTurns=Timer(m.RemainingCooldownDuration);
                        q.CooldownDuration=Timer(m.CooldownDuration);
                        q.ActiveDurationMaximum=Timer(m.ActiveDurationMaximum);
                        q.ActiveDurationMinimum=Timer(m.ActiveDurationMinimum);
                        q.ActiveTurnsRemaining=m.IsToggledOn?Timer(m.RemainingActiveDuration):null;
                        q.MinActiveLockTurns=m.IsToggledOn?Timer(m.RemainingMinimumActiveDuration):null;
                        q.FailureFlags=m.IndustryMode.FailureFlags.ToString();
                    }
                    else if(key==AffinityGuard.Scientist)
                    {
                        var m=native.ScientistAffinityInfo;
                        q.ToggledOn=m.IsToggledOn;
                        q.CooldownTurns=Timer(m.RemainingCooldownDuration);
                        q.CooldownDuration=Timer(m.CooldownDuration);
                        q.ActiveDurationMaximum=Timer(m.ActiveDurationMaximum);
                        q.ActiveDurationMinimum=Timer(m.ActiveDurationMinimum);
                        q.ActiveTurnsRemaining=m.IsToggledOn?Timer(m.RemainingActiveDuration):null;
                        q.MinActiveLockTurns=m.IsToggledOn?Timer(m.RemainingMinimumActiveDuration):null;
                        q.FailureFlags=m.ScienceMode.FailureFlags.ToString();
                    }
                }
            }
            a.AffinityTargets=set;
        }
    }
}
