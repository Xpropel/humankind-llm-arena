#nullable disable
using System;
using System.Linq;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class FormationRoster
    {

        public static bool? CompareOwnRoster(int viewer,ArmyCompleteState army,IEnumerable<ulong> live)
        {
            if (viewer<0 || army?.OwnerEmpireIndex!=viewer || army.ArmyGuid==0 || army.TileIndex<0 ||
                live==null || army.Units==null || army.UnitsTotalCount<0 || army.Units.Count!=army.UnitsTotalCount ||
                army.Units.Any(u=>u?.UnitGuid is null or 0))return null;
            return FieldIdentity.SameCareSelection(army.Units.Select(u=>u.UnitGuid.Value),live);
        }

        public static FormationSelection Select(EmpireCompleteHumanView v,bool air,ulong id)
        {
            var m=v?.Meta;
            if (m==null || m.EmpireIndex<0 || m.Turn<0 || m.SandboxFrame<0 || id==0 ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId))return null;
            var army=air ? null : FieldIdentity.Army(v,id);
            if (army?.OwnCondition?.OwnRosterVerified==false)return null;
            var squad=air ? FieldIdentity.Squadron(v,id) : null;
            var units=army?.Units ?? squad?.Units;
            if (units==null || units.Count<1 || units.Exists(u=>u==null || !u.UnitGuid.HasValue || u.UnitGuid==0) ||
                air && (squad.OwnRosterVerified!=true || squad.UnitCount!=units.Count))return null;
            var roster=units.Select(u=>u.UnitGuid.Value).OrderBy(g=>g).ToArray();
            int? maybeTile = army != null ? (int?)army.TileIndex : (squad != null ? (int?)squad.TileIndex : null);
            if (!maybeTile.HasValue) return null;
            int tile = maybeTile.Value;
            if (tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight || roster.Distinct().Count()!=roster.Length) return null;
            return new FormationSelection{GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,Viewer=m.EmpireIndex,
                FromFrame=m.SandboxFrame,Air=air,Formation=id,Tile=tile,Units=roster};
        }

        // The air panel and command share exactly the same source. A member
        // also listed under another formation cannot establish its parent.
        public static FormationSelection AirDisbandSource(EmpireCompleteHumanView v,ulong id)
        {
            var source=Select(v,true,id);
            if (source==null || !v.Meta.IsAlive || v.Military.OwnArmies==null ||
                v.UnavailableSections==null || v.UnavailableSections.Contains("Domain9.Military"))return null;
            var squad=FieldIdentity.Squadron(v,id);
            if (squad.IsLockedByBattle!=false || string.IsNullOrEmpty(squad.SquadronState) ||
                squad.SquadronState=="OnMission")return null;
            bool Alias(UnitCompleteState u)=>u?.UnitGuid is ulong member && source.Units.Contains(member);
            return v.Military.OwnSquadrons.Any(s=>s!=squad && s?.Units?.Any(Alias)==true) ||
                v.Military.OwnArmies.Any(a=>a?.ArmyGuid==id || a?.Units?.Any(Alias)==true) ? null : source;
        }

        public static bool SameRoster(this FormationSelection source, FormationSelection other) =>
            other!=null && source.Formation==other.Formation && source.Air==other.Air && source.Tile==other.Tile &&
            source.Viewer==other.Viewer && source.GameId==other.GameId && source.LoadId==other.LoadId && source.Turn==other.Turn &&
            source.FromFrame>=0 && other.FromFrame>=source.FromFrame && source.Units!=null && other.Units!=null && source.Units.SequenceEqual(other.Units);

        public static bool Matches(this FormationSelection source, EmpireCompleteHumanView v) => source.SameRoster(Select(v,source.Air,source.Formation));
    }

    public static class FormationButtonChecks
    {
        public static bool Identifier(string token)=>token!=null && token.Length>0 &&
            token.All(c=>c=='_' || c>='0' && c<='9' || c>='A' && c<='Z' || c>='a' && c<='z');

        private static bool Cost(float? n)=> !n.HasValue || n.Value>=0 && !float.IsInfinity(n.Value);

        private static readonly HashSet<string> SensitiveFlagNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "TargetIsADecoy",
            "CannotBombardAnAmbush",
            "InvisibleArmy",
            "HiddenArmy",
            "IsDecoy",
            "IsAmbush",
            "CannotJoinAmbushBattle",
            "InvisibleForBattle",
            "InvisibleForWorld"
        };

        public static bool IsSensitiveFlagName(string name) =>
            !string.IsNullOrEmpty(name) && SensitiveFlagNames.Contains(name);

        public static bool SafeFlags(List<EngineFlags> parts) => parts==null || parts.All(part=>
            part!=null && Identifier(part.EnumType) && part.MaskHex!=null && part.MaskHex.StartsWith("0x",StringComparison.Ordinal) &&
            ulong.TryParse(part.MaskHex.Substring(2), System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture,out var mask) && part.Names!=null &&
            (mask==0)==(part.Names.Length==0) && part.Names.All(n=>Identifier(n) && !IsSensitiveFlagName(n)));

        public static bool Safe(this FormationButton source, bool air) => Identifier(source.Name) && source.OwnRestrictions!=null && source.OwnRestrictions.All(Identifier) &&
            source.OwnRestrictions.Distinct().Count()==source.OwnRestrictions.Length && Cost(source.Money) && Cost(source.Influence) && Cost(source.UnitCost) &&
            SafeFlags(source.FailureFlags) && (source.FailureFlags==null ? source.OwnRestrictions.Length==0 :
                source.OwnRestrictions.SequenceEqual(source.FailureFlags.SelectMany(p=>p.Names).Distinct())) &&
            (source.AvailableUnits==null || source.AvailableUnits.All(u=>u!=0) && source.AvailableUnits.Distinct().Count()==source.AvailableUnits.Length) &&
            (source.Targets==null || source.Targets.All(t=>t!=null && t.Tile>=0 && t.Entity!=0 && SafeFlags(t.FailureFlags)));
    }

    public static class FormationMenuChecks
    {
        public static bool Safe(this FormationMenu source, FormationSelection q)=>q!=null && q.SameRoster(source.Selection) && q.FromFrame==source.Selection.FromFrame &&
            source.Frame>=q.FromFrame && SettlementSiteScope.Safe(source,q) && source.Buttons!=null && source.Buttons.All(b=>b!=null && b.Safe(q.Air) &&
                (b.AvailableUnits==null || b.AvailableUnits.All(q.Units.Contains))) &&
            source.Buttons.Select(b=>b.Name).Distinct().Count()==source.Buttons.Count;

        // Target IDs are allowed only when the same cell and entity already occur in the player's own view.
        public static bool Visible(EmpireCompleteHumanView view,FormationTarget target)
        {
            var h=target==null ? null : FieldIdentity.Visible(view,target.Tile);
            if (h==null)return false;
            if (!target.Entity.HasValue)return true;
            ulong id=target.Entity.Value;
            if (id==0)return false;
            if (h.VisibleArmyGuid==id || h.VisibleSquadronGuid==id)return true;
            if (h.VisibleDistrictGuid==id && !string.IsNullOrEmpty(h.DistrictName))return true;
            if (view.Military?.ActiveBattles != null && view.Military.ActiveBattles.Any(b => b != null &&
                b.BattleGuid == id && !b.IsFinished &&
                (b.BattleTileIndex == h.TileIndex ||
                 b.ViewerTurn?.VisibleArenaTiles != null && b.ViewerTurn.VisibleArenaTiles.Contains(h.TileIndex) ||
                 b.BattleUnits != null && b.BattleUnits.Exists(u => u != null && u.IsVisibleToViewer && u.TileIndex == h.TileIndex) ||
                 b.Report?.Units != null && b.Report.Units.Exists(u => u != null && u.IsVisibleToViewer && u.TileIndex == h.TileIndex))))
                return true;
            if (view.Military?.OwnArmies != null && view.Military.OwnArmies.Exists(a=>a!=null && a.ArmyGuid==id && a.TileIndex==h.TileIndex &&
                a.OwnerEmpireIndex==view.Meta.EmpireIndex) ||
                view.Military?.OwnSquadrons != null && view.Military.OwnSquadrons.Exists(s=>s!=null &&
                s.SquadronGuid==id && s.TileIndex==h.TileIndex && s.OwnerEmpireIndex==view.Meta.EmpireIndex))return true;
            return view.Map?.ExploredTerritories != null && view.Map.ExploredTerritories.Exists(t=>t!=null &&
                t.TerritoryIndex==h.TerritoryIndex && t.SettlementGuid==id);
        }

        public static bool HasVisibleForeignArmy(EmpireCompleteHumanView v)
        {
            if (v?.Meta == null || v.Meta.EmpireIndex < 0 || v.Military?.VisibleForeignArmies == null)
                return false;
            int viewer = v.Meta.EmpireIndex;
            for (int i = 0; i < v.Military.VisibleForeignArmies.Count; i++)
            {
                var army = v.Military.VisibleForeignArmies[i];
                if (army != null && army.OwnerEmpireIndex >= 0 && army.OwnerEmpireIndex != viewer)
                    return true;
            }
            return false;
        }

        private static bool IsForeignMajorEmpire(TurnMetaAndVictoryState meta, int ownerEmpireIndex)
        {
            return meta != null &&
                   meta.EmpireIndex >= 0 &&
                   meta.NumberOfMajorEmpires > 0 &&
                   ownerEmpireIndex >= 0 &&
                   ownerEmpireIndex != meta.EmpireIndex &&
                   ownerEmpireIndex < meta.NumberOfMajorEmpires;
        }

        public static bool BlocksInfiltrationActions(EmpireCompleteHumanView v, int ownerEmpireIndex)
        {
            var rels = v?.Diplomacy?.MajorRelations;
            if (rels == null)
                return false;
            for (int i = 0; i < rels.Count; i++)
            {
                var rel = rels[i];
                if (rel == null || rel.OtherEmpireIndex != ownerEmpireIndex)
                    continue;
                string state = rel.DiplomaticState;
                if (string.Equals(state, "Alliance", StringComparison.Ordinal) ||
                    string.Equals(state, "Allied", StringComparison.Ordinal) ||
                    string.Equals(state, "Vassal", StringComparison.Ordinal) ||
                    string.Equals(state, "Liege", StringComparison.Ordinal))
                    return true;
                if (CombatPreviewChecks.HasFlagToken(rel.ViewerAccess?.CurrentAbilities, "StopAgentAction"))
                    return true;
            }
            return false;
        }

        public static bool TryComputeInfiltrationReach(EmpireCompleteHumanView v, FormationSelection q, out int maxReach)
        {
            maxReach = -1;
            if (v?.Meta == null || q == null || q.Air || q.Tile < 0 ||
                v.Meta.WorldWidth <= 0 || v.Meta.WorldHeight <= 0)
                return false;
            long worldSize = (long)v.Meta.WorldWidth * v.Meta.WorldHeight;
            if (q.Tile >= worldSize)
                return false;
            var ownArmy = FieldIdentity.Army(v, q.Formation);
            if (ownArmy == null || ownArmy.TileIndex != q.Tile)
                return false;
            if (ownArmy.MovementSpeed.HasValue)
            {
                float speed = ownArmy.MovementSpeed.Value;
                if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0f)
                    return false;
                double reach = Math.Ceiling(speed) + 1.0;
                maxReach = reach > 256.0 ? 256 : (int)reach;
                return true;
            }
            // Unknown movement speed cannot prove any reachable enemy tile. Keep the route unavailable.
            maxReach = -1;
            return false;
        }

        public static bool HasVisibleForeignMajorArmyInReach(EmpireCompleteHumanView v, FormationSelection q)
        {
            if (!TryComputeInfiltrationReach(v, q, out int maxReach))
                return false;
            if (v.Military?.VisibleForeignArmies == null || v.Map?.HexTilesIncluded != true ||
                v.Map.ExploredHexTiles == null)
                return false;
            int width = v.Meta.WorldWidth;
            bool wrap = v.Meta.WorldWrap;
            for (int i = 0; i < v.Military.VisibleForeignArmies.Count; i++)
            {
                var army = v.Military.VisibleForeignArmies[i];
                if (army == null || army.ArmyGuid == 0UL || army.TileIndex < 0)
                    continue;
                if (!IsForeignMajorEmpire(v.Meta, army.OwnerEmpireIndex))
                    continue;
                if (BlocksInfiltrationActions(v, army.OwnerEmpireIndex))
                    continue;
                if (army.IsInvisible == true)
                    continue;
                var hex = FieldIdentity.Visible(v, army.TileIndex);
                if (hex == null)
                    continue;
                if (hex.VisibleArmyGuid != 0UL && hex.VisibleArmyGuid != army.ArmyGuid)
                    continue;
                int dist = EmpirePreviewChecks.HexTileDistance(q.Tile, army.TileIndex, width, wrap);
                if (dist <= maxReach)
                    return true;
            }
            return false;
        }

        public static bool HasVisibleForeignMajorDistrictInReach(EmpireCompleteHumanView v, FormationSelection q)
        {
            if (!TryComputeInfiltrationReach(v, q, out int maxReach))
                return false;
            if (v.Map?.HexTilesIncluded != true || v.Map.ExploredHexTiles == null ||
                v.Map.ExploredTerritories == null)
                return false;
            var foreignMajorTerritories = new HashSet<int>();
            for (int i = 0; i < v.Map.ExploredTerritories.Count; i++)
            {
                var t = v.Map.ExploredTerritories[i];
                if (t != null && t.TerritoryIndex >= 0 && t.OwnerEmpireIndex.HasValue &&
                    IsForeignMajorEmpire(v.Meta, t.OwnerEmpireIndex.Value) &&
                    !BlocksInfiltrationActions(v, t.OwnerEmpireIndex.Value))
                {
                    foreignMajorTerritories.Add(t.TerritoryIndex);
                }
            }
            if (foreignMajorTerritories.Count == 0)
                return false;
            int width = v.Meta.WorldWidth;
            long worldSize = (long)width * v.Meta.WorldHeight;
            bool wrap = v.Meta.WorldWrap;
            for (int i = 0; i < v.Map.ExploredHexTiles.Count; i++)
            {
                var h = v.Map.ExploredHexTiles[i];
                if (h == null || h.VisibilityState != "LiveVisible")
                    continue;
                if (!foreignMajorTerritories.Contains(h.TerritoryIndex))
                    continue;
                bool hasDistrict = !string.IsNullOrEmpty(h.DistrictName) ||
                                   (h.VisibleDistrictGuid.HasValue && h.VisibleDistrictGuid.Value != 0UL);
                if (!hasDistrict)
                    continue;
                if (h.TileIndex < 0 || h.TileIndex >= worldSize ||
                    h.Column != h.TileIndex % width || h.Row != h.TileIndex / width)
                    continue;
                int dist = EmpirePreviewChecks.HexTileDistance(q.Tile, h.TileIndex, width, wrap);
                if (dist <= maxReach)
                    return true;
            }
            return false;
        }

        public static bool IsForeignArmySensorButton(string buttonName)
        {
            return string.Equals(buttonName, "TrackArmy", StringComparison.Ordinal) ||
                   string.Equals(buttonName, "DisorganizeArmy", StringComparison.Ordinal);
        }

        public static bool IsDistrictInfiltrationSensorButton(string buttonName)
        {
            return string.Equals(buttonName, "WatchCity", StringComparison.Ordinal) ||
                   string.Equals(buttonName, "ManipulateCity", StringComparison.Ordinal) ||
                   string.Equals(buttonName, "ExploitDistrict", StringComparison.Ordinal) ||
                   string.Equals(buttonName, "DisruptDistrict", StringComparison.Ordinal);
        }

        private static bool IsWithheldInfiltrationButton(FormationButton row)
        {
            return !row.Ready.HasValue && row.FailureFlags == null &&
                   (row.OwnRestrictions == null || row.OwnRestrictions.Length == 0);
        }

        public static bool SafeInfiltrationButtonInView(FormationButton row, EmpireCompleteHumanView v)
        {
            return SafeInfiltrationButtonInView(row, v, null);
        }

        public static bool HasValidVisibleTarget(List<FormationTarget> targets)
        {
            if (targets == null || targets.Count == 0)
                return false;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (t == null || t.FailureFlags == null)
                    continue;
                bool anyFailure = false;
                for (int f = 0; f < t.FailureFlags.Count; f++)
                {
                    var part = t.FailureFlags[f];
                    if (part != null && part.Names != null && part.Names.Length > 0)
                    {
                        anyFailure = true;
                        break;
                    }
                }
                if (!anyFailure)
                    return true;
            }
            return false;
        }

        public static bool SafeInfiltrationButtonInView(FormationButton row, EmpireCompleteHumanView v, FormationSelection q)
        {
            if (row == null)
                return true;
            if (IsForeignArmySensorButton(row.Name))
            {
                if (!HasVisibleForeignMajorArmyInReach(v, q))
                    return IsWithheldInfiltrationButton(row);
                if (row.Targets != null && row.Targets.Count > 0 && row.Ready == true && !HasValidVisibleTarget(row.Targets))
                    return false;
                return true;
            }
            if (IsDistrictInfiltrationSensorButton(row.Name))
            {
                if (!HasVisibleForeignMajorDistrictInReach(v, q))
                    return IsWithheldInfiltrationButton(row);
                if (row.Targets != null && row.Targets.Count > 0 && row.Ready == true && !HasValidVisibleTarget(row.Targets))
                    return false;
                return true;
            }
            return true;
        }

        public static bool InView(this FormationMenu source, EmpireCompleteHumanView v) =>
            source.Selection?.Matches(v) == true &&
            SettlementSiteScope.Bound(source, v) &&
            source.Buttons != null &&
            source.Buttons.All(row =>
                row != null &&
                SafeInfiltrationButtonInView(row, v, source.Selection) &&
                (row.Targets == null || row.Targets.All(target => Visible(v, target))));
    }
}
