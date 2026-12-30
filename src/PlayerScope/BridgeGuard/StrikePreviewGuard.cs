#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static partial class StrikePreviewRules
    {
        // DamageActionType and UnitTagAsAbility are distinct native enums.
        public static string DamageType(string operation)
        {
            switch(operation)
            {
                case "artillery_strike":return "ArtilleryStrike";
                case "air_strike":return "AirStrike";
                case "missile_strike":return "MissileStrike";
                case "nuclear_strike":return "NuclearStrike";
                default:return null;
            }
        }

        public static Dictionary<string,string> Parameters(string op, ulong parent, ulong[] units, int tile)
        {
            var invariant=CultureInfo.InvariantCulture;
            return new Dictionary<string,string>
            {
                [FieldIdentity.Air(op)?"squadronGuid":"armyGuid"]=parent.ToString(invariant),
                [op=="air_strike"?"unitGuids":"unitGuid"]=string.Join(",",units.Select(i=>i.ToString(invariant))),
                ["tileIndex"]=tile.ToString(invariant)
            };
        }

        private static StrikeSelection BindSelection(EmpireCompleteHumanView v,string op,ulong parent,ulong[] units,int tile)
        {
            if (DamageType(op)==null || v?.Meta==null || string.IsNullOrWhiteSpace(v.Meta.GameId) ||
                string.IsNullOrWhiteSpace(v.Meta.LoadId) || v.Meta.Turn<0 || units==null || units.Length==0 ||
                units.Any(id=>id==0) || units.Distinct().Count()!=units.Length || op!="air_strike" && units.Length!=1)return null;
            var squad=FieldIdentity.Air(op) ? FieldIdentity.Squadron(v,parent) : null;
            var roster=FieldIdentity.Air(op) ? squad?.Units : FieldIdentity.Army(v,parent)?.Units;
            if (roster==null || squad!=null && (squad.OwnRosterVerified!=true || squad.UnitCount!=roster.Count) ||
                units.Any(id=>roster.Count(u=>u!=null && u.UnitGuid==id)!=1))return null;
            var hex=FieldIdentity.Visible(v,tile);
            var from=FieldIdentity.Air(op) ? FieldIdentity.Squadron(v,parent)?.TileIndex :
                FieldIdentity.Army(v,parent)?.TileIndex;
            if (hex==null || from==null || from<0) return null;
            // GetMainDamageableTargetAt checks the world army map before anything
            // else. A visible but otherwise empty tile is not evidence of a target.
            // Previews must not distinguish it from one with a concealed army.
            // Actual orders are checked separately and can still aim at a position.
            var targets=new List<string>();
            var m=v.Military;
            foreach(var own in m.OwnArmies.Where(a=>a?.TileIndex==tile && a.OwnerEmpireIndex==v.Meta.EmpireIndex))
                if(own.ArmyGuid!=0 && FieldIdentity.Army(v,own.ArmyGuid)==own)
                    targets.Add("OwnA"+own.ArmyGuid);
            var army=FieldIdentity.VisibleForeignArmy(v,tile);
            if(army!=null && KnownOwner(v,army.OwnerEmpireIndex) && army.IsInvisible!=true)
                targets.Add("A"+army.OwnerEmpireIndex+"/"+army.ArmyGuid);
            foreach(var b in m.ActiveBattles)
            {
                if(!OwnArena(v,b,tile))continue;
                targets.Add("B"+b.BattleGuid+"/"+b.CurrentRound+"/"+b.BattleState);
                foreach(var u in b.Report.Units.Where(u=>u!=null && u.TileIndex==tile && u.IsVisibleToViewer &&
                    !u.IsDead && !u.IsUndeployed && KnownOwner(v,u.EmpireIndex)))
                    targets.Add("U"+b.BattleGuid+"/"+b.CurrentRound+"/"+u.EmpireIndex+"/"+u.DefinitionName);
            }
            var structure=ObservedSite(v,tile);
            if (structure!=null)targets.Add(structure.Kind+"/"+structure.MinorEmpireIndex);
            int? owner=DistrictOwner(v,hex);
            if(owner.HasValue && KnownOwner(v,owner.Value) && !string.IsNullOrWhiteSpace(hex.DistrictName))targets.Add("D"+owner.Value+"/"+hex.DistrictName);
            // Squadrons can be affected, but do not independently authorize a
            // center. GetMainDamageableTargetAt resolves an army or a ransackable
            // object. Keep air contacts only in the selection's freshness key.
            if(targets.Count==0)return null;
            foreach(var own in m.OwnSquadrons.Where(a=>a?.TileIndex==tile && a.OwnerEmpireIndex==v.Meta.EmpireIndex))
                if(own.SquadronGuid!=0 && FieldIdentity.Squadron(v,own.SquadronGuid)==own)
                    targets.Add("OwnS"+own.SquadronGuid);
            if(hex.VisibleSquadronGuid!=0)
            {
                var air=m.VisibleForeignSquadrons.Where(a=>a?.TileIndex==tile &&
                    a.SquadronGuid==hex.VisibleSquadronGuid && a.OwnerEmpireIndex!=v.Meta.EmpireIndex &&
                    a.IsInvisible!=true && KnownOwner(v,a.OwnerEmpireIndex)).Take(2).ToArray();
                if(air.Length==1)targets.Add("S"+air[0].OwnerEmpireIndex+"/"+air[0].SquadronGuid);
            }
            return new StrikeSelection { GameId=v.Meta.GameId, LoadId=v.Meta.LoadId, Viewer=v.Meta.EmpireIndex, Turn=v.Meta.Turn,
                Operation=op, Parent=parent, Units=units.ToArray(), From=from.Value, Tile=tile,
                VisibleTarget=string.Join("|",targets.OrderBy(t=>t,StringComparer.Ordinal)) };
        }

        private static bool KnownOwner(EmpireCompleteHumanView v,int owner) =>
            owner>=0 && v.Meta.NumberOfMajorEmpires>0 && (owner==v.Meta.EmpireIndex || owner>=v.Meta.NumberOfMajorEmpires ||
                DiplomaticViewerRules.KnowsMajor(v.Meta,owner));

        private static bool OwnArena(EmpireCompleteHumanView v,BattleCompleteState b,int tile)
        {
            int me=v.Meta.EmpireIndex;
            var actor=b?.ViewerTurn;
            return actor?.EmpireIndex==me && b.BattleGuid!=0 && !b.IsFinished &&
                actor.BattleState==b.BattleState && BattlePhase.IsRoundObservation(b.BattleState) &&
                b.CurrentRound>=0 && b.Report?.Available==true && b.Report.RoundCount==b.CurrentRound && b.Report.Units!=null &&
                (string.IsNullOrEmpty(b.Report.SimulationBattleState) || b.Report.SimulationBattleState==b.BattleState) &&
                actor.VisibleArenaTiles?.Contains(tile)==true && TacticalGuard.Participant(b,me);
        }

        public static bool ObservedArena(EmpireCompleteHumanView v,int tile) =>
            v?.Meta!=null && v.Military?.ActiveBattles?.Count(b=>OwnArena(v,b,tile))==1;

        // A tactical row must belong to this participant's current battle. Staging
        // stacks can share a cell and definition. Do not guess which unit took damage.
        public static BattleReportUnitDto ObservedUnit(EmpireCompleteHumanView v,StrikeSelection q,BombardResultDto row)
        {
            if(v?.Meta==null || q==null || q.Viewer!=v.Meta.EmpireIndex || row==null ||
                row.TargetEntityType!="Unit" || row.EntityGuid!=null || string.IsNullOrEmpty(row.ConstructibleDefinitionName) ||
                FieldIdentity.Visible(v,row.TileIndex)==null || !KnownOwner(v,row.EmpireIndex))return null;
            var sites=v.Military.ActiveBattles.Where(b=>OwnArena(v,b,q.Tile) && OwnArena(v,b,row.TileIndex)).Take(2).ToArray();
            if(sites.Length!=1)return null;
            var current=sites[0];
            var units=current.Report.Units.Where(u=>u!=null && u.EmpireIndex==row.EmpireIndex &&
                u.TileIndex==row.TileIndex && u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed &&
                u.BattleUnitState=="Deployed" && u.DefinitionName==row.ConstructibleDefinitionName).Take(2).ToArray();
            if(units.Length!=1 || current.BattleUnits?.Count(u=>u!=null && u.EmpireIndex==row.EmpireIndex &&
                u.TileIndex==row.TileIndex && u.IsVisibleToViewer && !u.IsDead && !u.BattleSightOnly &&
                u.State=="Deployed" && u.DefinitionName==row.ConstructibleDefinitionName)!=1)return null;
            var unit=units[0];
            if(unit.EmpireIndex==q.Viewer)return unit.BattleUnitGuid!=0 ? unit:null;
            return unit.BattleUnitGuid==0 && unit.UnitGuid==0 && unit.ArmyGuid==0 ? unit:null;
        }

        public static VisibleStrikeSite ObservedSite(EmpireCompleteHumanView v,int tile)
        {
            if (v?.Military?.VisibleStrikeSites==null || !(FieldIdentity.Visible(v,tile) is HexTileCompleteState h))return null;
            var rows=v.Military.VisibleStrikeSites.Where(s=>s!=null && s.TileIndex==tile).Take(2).ToArray();
            if (rows.Length!=1)return null;
            var row=rows[0];
            if (row.Kind=="Roundhouse" && !row.MinorEmpireIndex.HasValue &&
                v.Map.ExploredTerritories.Count(t=>t.TerritoryIndex==h.TerritoryIndex && t.RoundHouseIndex>=0)==1)return row;
            return row.Kind=="MinorSpawnPoint" && row.MinorEmpireIndex is int minor && minor>=v.Meta.NumberOfMajorEmpires &&
                v.Diplomacy?.KnownMinorFactions?.Count(m=>m.MinorEmpireIndex==minor)==1 ? row : null;
        }

        private static int? DistrictOwner(EmpireCompleteHumanView v, HexTileCompleteState h)
        {
            if (h == null || h.TerritoryIndex < 0) return null;
            var rows=v.Map.ExploredTerritories.Where(x=>x.TerritoryIndex==h.TerritoryIndex).Take(2).ToArray();
            return rows.Length==1 ? rows[0].OwnerEmpireIndex : null;
        }

        public static bool Same(StrikeSelection a, StrikeSelection b) => a!=null && b!=null && a.Viewer==b.Viewer &&
            a.GameId==b.GameId && a.LoadId==b.LoadId && a.Turn==b.Turn && a.Parent==b.Parent && a.Operation==b.Operation &&
            a.Tile==b.Tile && a.From==b.From && a.Units!=null && b.Units!=null && a.Units.SequenceEqual(b.Units) &&
            a.VisibleTarget==b.VisibleTarget;

        public static bool Current(EmpireCompleteHumanView v, StrikeSelection q) =>
            q!=null && Same(q,BindSelection(v,q.Operation,q.Parent,q.Units,q.Tile));

        // Each row, including friendly and off-center effects, needs its own independent sight evidence.
        public static bool MatchesTarget(EmpireCompleteHumanView v,StrikeSelection q,BombardResultDto row)
        {
            if (v?.Meta==null || q==null || row==null || q.Viewer!=v.Meta.EmpireIndex)return false;
            var h=FieldIdentity.Visible(v,row.TileIndex);
            if (h==null)return false;
            int owner=row.EmpireIndex;
            bool own=owner==q.Viewer;
            if (row.TargetEntityType=="Roundhouse" || row.TargetEntityType=="None")
            {
                if (row.EntityGuid.HasValue || !string.IsNullOrEmpty(row.ConstructibleDefinitionName) ||
                    !string.IsNullOrEmpty(row.EntityName))return false;
                var site=ObservedSite(v,row.TileIndex);
                if (row.TargetEntityType=="Roundhouse")
                    return site?.Kind=="Roundhouse" && (owner==-1 || KnownOwner(v,owner));
                // The engine enum has no MinorSpawnPoint member. Preserve its
                // raw None only for an independently observed, bound camp.
                return site?.Kind=="MinorSpawnPoint" && site.MinorEmpireIndex==owner;
            }
            if (!KnownOwner(v,owner))return false;
            var mil=v.Military;
            switch(row.TargetEntityType)
            {
                case "Army":
                    return row.EntityGuid>0 && (own || h.VisibleArmyGuid==row.EntityGuid) &&
                        (own ? mil.OwnArmies : mil.VisibleForeignArmies).Count(a=>a.OwnerEmpireIndex==owner &&
                            a.ArmyGuid==row.EntityGuid && a.TileIndex==row.TileIndex && (own || a.IsInvisible!=true))==1;
                case "Squadron":
                    return row.EntityGuid>0 && (own || h.VisibleSquadronGuid==row.EntityGuid) &&
                        (own ? mil.OwnSquadrons : mil.VisibleForeignSquadrons).Count(s=>s.OwnerEmpireIndex==owner &&
                            s.SquadronGuid==row.EntityGuid && s.TileIndex==row.TileIndex && (own || s.IsInvisible!=true))==1;
                case "District":
                    return row.EntityGuid==null && !string.IsNullOrEmpty(h.DistrictName) &&
                        h.DistrictName==row.ConstructibleDefinitionName && DistrictOwner(v,h)==owner;
                case "Unit":
                    return ObservedUnit(v,q,row)!=null;
                default:return false;
            }
        }

        // EntityNameInfo is read by the formation extractor. Reuse only the label
        // already visible for that exact GUID, owner and location in this observation.
        public static string ObservedName(EmpireCompleteHumanView v,StrikeSelection q,BombardResultDto row)
        {
            if(row==null || !row.EntityGuid.HasValue || !MatchesTarget(v,q,row))return null;
            bool own=row.EmpireIndex==q.Viewer;
            string label=null;
            if(row.TargetEntityType=="Army")
                label=(own?v.Military.OwnArmies:v.Military.VisibleForeignArmies)
                    .Find(a=>a.ArmyGuid==row.EntityGuid && a.TileIndex==row.TileIndex && a.OwnerEmpireIndex==row.EmpireIndex)?.Name;
            else if(row.TargetEntityType=="Squadron")
                label=(own?v.Military.OwnSquadrons:v.Military.VisibleForeignSquadrons)
                    .Find(s=>s.SquadronGuid==row.EntityGuid && s.TileIndex==row.TileIndex && s.OwnerEmpireIndex==row.EmpireIndex)?.Name;
            if(string.IsNullOrWhiteSpace(label) || label.Any(char.IsControl))return null;
            return label;
        }

        private static bool Interval(decimal? lo,decimal? hi) =>
            !lo.HasValue && !hi.HasValue || lo>=0 && lo<=hi;

        public static bool Safe(EmpireCompleteHumanView v, StrikeSelection q, StrikeAnswer a)
        {
            if (!Current(v,q) || a?.Preview==null || !Same(a.Selection,q) || a.SandboxFrame<v.Meta.SandboxFrame)return false;
            var p=a.Preview;
            if (!p.Available || p.CenterTileIndex!=q.Tile || p.DamageActionType!=DamageType(q.Operation) ||
                p.AntiAirDefenderCombatStrength!=null || p.AntiAirSources==null || p.AntiAirSources.Count!=0 ||
                p.Warnings==null || p.Warnings.Count!=0 || p.Results==null ||
                p.AttackerEmpireIndex.HasValue && p.AttackerEmpireIndex!=q.Viewer ||
                p.AttackerInvolvedUnitCount is int count && (!p.IsValid || count<0 || count>q.Units.Length) ||
                p.DefenderEmpireIndex.HasValue && !p.Results.Exists(r=>r!=null && r.TileIndex==q.Tile && r.EmpireIndex==p.DefenderEmpireIndex) ||
                p.TargetingABattle.HasValue && (p.TargetingABattle!=true || !ObservedArena(v,q.Tile)) ||
                !FormationButtonChecks.SafeFlags(p.FailureMasks))return false;
            if (p.FailureMasks==null)
            {
                if (!p.IsValid || !string.IsNullOrEmpty(p.FailureFlags))return false;
            }
            else
            {
                if (p.FailureMasks.Count!=2 || p.FailureMasks[0].EnumType!="ArmyActionFailureFlags_Part1" ||
                    p.FailureMasks[1].EnumType!="ArmyActionFailureFlags_Part2")return false;
                var names=p.FailureMasks.SelectMany(m=>m.Names).ToArray();
                if (p.IsValid!=(names.Length==0) || p.FailureFlags!=(names.Length==0 ? "None" : string.Join("|",names)))return false;
            }
            if (!p.IsValid)return p.Results.Count==0 && p.AttackerEmpireIndex==null && p.AttackerCombatStrength==null &&
                p.AttackerMinimumAttackRange==null && !p.TargetingABattle.HasValue;
            if (p.AttackerEmpireIndex!=q.Viewer)return false;
            foreach (var r in p.Results)
            {
                if (!MatchesTarget(v,q,r) || !string.IsNullOrEmpty(r.EntityName) && ObservedName(v,q,r)!=r.EntityName ||
                    (r.TargetEntityType=="Army" || r.TargetEntityType=="Squadron") &&
                    !string.IsNullOrEmpty(r.ConstructibleDefinitionName))return false;
                if (r.EmpireIndex!=q.Viewer && (r.CombatStrength.HasValue || r.HealthRatio.HasValue ||
                    r.FortificationRatio.HasValue || r.HealthHitpoints.HasValue || r.FortificationHitpoints.HasValue ||
                    r.TotalHitPoints.HasValue))return false;
                if (!Interval(r.HealthDamageMinimum,r.HealthDamageMaximum) ||
                    !Interval(r.FortificationDamageMinimum,r.FortificationDamageMaximum) ||
                    r.HasFortification!=true && (r.FortificationDamageMinimum.HasValue || r.FortificationDamageMaximum.HasValue ||
                        r.FortificationHitpoints.HasValue || r.FortificationRatio.HasValue))
                    return false;
            }
            return true;
        }
    }
}
