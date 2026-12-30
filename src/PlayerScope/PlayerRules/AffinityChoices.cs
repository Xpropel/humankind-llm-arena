#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static class AffinityChoices
    {
        public const string Builder=AffinityGuard.Builder;
        public const string Scientist=AffinityGuard.Scientist;
        public const string Farmer=AffinityGuard.Farmer;
        public const string Militarist=AffinityGuard.Militarist;
        public const string Cultural=AffinityGuard.Cultural;
        public const string Expansionist=AffinityGuard.Expansionist;
        public static string Current(string orientation)=>AffinityGuard.Current(orientation);
        public static string Field(string ability)=>AffinityGuard.Field(ability);
        public static string Param(string ability)=>ability==Cultural?"territoryId":
            ability==Expansionist?"armyId":"cityId";

        public static bool Ready(AffinityChoice q)
        {
            if (q?.FailureFlags!="None" || q.CityOrderValid==false)return false;
            if (q.Annexing==true)return true;
            // The native army check tests StealTerritoryActionCooldown > 0.
            // A timed positive position check can coexist with no finite clock.
            if (q.Annexing==false && !q.CooldownTurns.HasValue)return q.TerritoryActionTurns>=0 && q.TerritoryActionTurns<int.MaxValue;
            // Migration and levy reject positive cooldowns only. A blank
            // clock is not a zero: require an explicit native order result.
            int? timer=q.ToggledOn==true?q.MinActiveLockTurns:q.CooldownTurns;
            return timer.HasValue?timer.Value==0:q.CityOrderValid==true;
        }

        public static bool KnownOwner(EmpireCompleteHumanView v,TerritoryCompleteState t)=>AffinityGuard.KnownOwner(v,t);

        // For planning only. The native action is checked separately while standing on the tile.
        public static bool VisibleCenter(EmpireCompleteHumanView v,TerritoryCompleteState t,HexTileCompleteState h)=>
            h!=null && h.VisibilityState=="LiveVisible" && h.TileIndex>=0 && KnownOwner(v,t) &&
            t.TerritoryIndex==h.TerritoryIndex && !string.IsNullOrWhiteSpace(h.DistrictName) &&
            (t.AdminCenterTileIndex==h.TileIndex || (t.SettlementStatus=="Camp" && t.SettlementCenterTileIndex==h.TileIndex)) &&
            !(t.SettlementStatus=="City" && t.SettlementCenterTileIndex==h.TileIndex);

        public static bool Scoped(EmpireCompleteHumanView v)
        {
            var set=v?.EraAndCulture?.AffinityTargets;
            if(set?.Targets==null || v.Meta==null || v.Meta.EmpireIndex<0 ||
                set.ViewerEmpireIndex!=v.Meta.EmpireIndex || set.Turn!=v.Meta.Turn ||
                set.SandboxFrame!=v.Meta.SandboxFrame || set.Turn<0 || set.SandboxFrame<0 ||
                string.IsNullOrWhiteSpace(set.Ability) || set.Ability!=Current(v.EraAndCulture.AffinityOrientation))
                return false;
            var ids=new HashSet<ulong>();
            foreach(var q in set.Targets)
            {
                if(q==null || !ids.Add(q.TargetId) ||
                    q.CooldownTurns<0 || q.CooldownTurns==int.MaxValue ||
                    q.CooldownDuration<0 || q.CooldownDuration==int.MaxValue ||
                    q.ActiveDurationMinimum<0 || q.ActiveDurationMinimum==int.MaxValue ||
                    q.ActiveDurationMaximum<0 || q.ActiveDurationMaximum==int.MaxValue ||
                    q.MinActiveLockTurns<0 || q.MinActiveLockTurns==int.MaxValue ||
                    q.ActiveTurnsRemaining<0 || q.ActiveTurnsRemaining==int.MaxValue ||
                    q.TerritoryActionTurns<0 || q.TerritoryActionTurns==int.MaxValue ||
                    q.PopulationCost<0 || q.InfluenceCost<0 || q.MoneyCost<0)return false;
                if(q.CityOrderValid.HasValue && (set.Ability==Cultural || set.Ability==Expansionist))return false;
                if(q.PopulationGain.HasValue && (set.Ability!=Farmer || !AffinityGuard.HasMigrationTooltip(q) ||
                    q.PopulationGain<0 || q.PopulationGain==int.MaxValue))return false;
                if(set.Ability==Cultural)
                {
                    if(q.TargetId>int.MaxValue || !AffinityGuard.Controls(v,v.Meta.EmpireIndex,(int)q.TargetId))return false;
                }
                else if(set.Ability==Expansionist)
                {
                    if(q.TargetId==0 || v.Military?.OwnArmies?.Count(a=>a!=null && a.ArmyGuid==q.TargetId &&
                        a.OwnerEmpireIndex==v.Meta.EmpireIndex)!=1)return false;
                    if(v.Map?.HexTilesIncluded==true)
                    {
                        var army=v.Military.OwnArmies.First(a=>a.ArmyGuid==q.TargetId);
                        var tile=v.Map.ExploredHexTiles.FirstOrDefault(t=>t.TileIndex==army.TileIndex &&
                            t.VisibilityState=="LiveVisible" && t.Column==army.Column && t.Row==army.Row);
                        if(tile==null || q.Annexing!=(army.State=="StealingTerritory"))return false;
                        if(q.Annexing!=true && (q.TerritoryActionTurns.HasValue || Ready(q)) &&
                            !AffinityGuard.VisibleContact(v,v.Map.ExploredTerritories.Find(t=>t.TerritoryIndex==tile.TerritoryIndex),tile))
                            return false;
                    }
                }
                else if(q.TargetId==0 || v.Settlements?.Count(s=>s!=null && s.SettlementGuid==q.TargetId && s.Status=="City")!=1)
                    return false;
            }
            return true;
        }

        public static AffinityChoice Selected(EmpireCompleteHumanView view,string ability,IDictionary<string,string> args)
        {
            if(!Scoped(view) || view.EraAndCulture.AffinityTargets.Ability!=ability ||
                args==null || !args.TryGetValue(Field(ability),out string raw) ||
                !ulong.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out ulong id))return null;
            return view.EraAndCulture.AffinityTargets.Targets.Find(x=>x.TargetId==id);
        }
    }
}
