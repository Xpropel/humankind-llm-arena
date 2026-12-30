#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class MovementSearch
    {

        public static MovementSelection Select(EmpireCompleteHumanView v,ulong army,int? maxTurns=null)
        {
            return TrySelect(v,army,maxTurns,out _);
        }

        public static MovementSelection TrySelect(EmpireCompleteHumanView v,ulong army,int? maxTurns,out string issue)
        {
            issue=null;
            if (maxTurns is not >0 || army==0) { issue="InvalidSelection";return null; }
            if (v?.Meta==null || v.Meta.EmpireIndex<0 || v.Meta.Turn<0 || string.IsNullOrWhiteSpace(v.Meta.GameId) ||
                string.IsNullOrWhiteSpace(v.Meta.LoadId) || v.Meta.SandboxFrame<0)
            { issue="SnapshotUnavailable";return null; }
            // An unrelated unavailable section, e.g. religion, does not make
            // a verified military roster or the player's sight data invalid.
            if (v.UnavailableSections==null || v.UnavailableSections.Any(s=>s=="Domain1.Meta" ||
                s=="Map.ViewerIdentity" || s=="Domain8.Map" || s=="Domain9.Military"))
            { issue="SnapshotUnavailable";return null; }
            var own=FieldIdentity.Army(v,army);
            if (own==null) { issue="FormationUnavailable";return null; }
            if (own.Units==null || own.Units.Count==0 || own.UnitsTotalCount>=0 && own.UnitsTotalCount!=own.Units.Count ||
                own.Units.Any(u=>u==null || !u.UnitGuid.HasValue || u.UnitGuid==0) ||
                own.Units.Select(u=>u.UnitGuid).Distinct().Count()!=own.Units.Count)
            { issue="RosterUnavailable";return null; }
            if (v.Map?.ExploredHexTiles==null || FieldIdentity.Visible(v,own.TileIndex)==null)
            { issue="OriginUnavailable";return null; }
            var sb=new StringBuilder();
            sb.Append(ReviewNumber.Bits(own.MovementSpeed)).Append('|').Append(own.State).Append('|').Append(own.IsOnWater)
                .Append('|').Append(own.IsLocked).Append('|').Append(own.IsAutoExplore);
            foreach (var u in own.Units.OrderBy(u=>u.UnitGuid))
                sb.Append('|').Append(u.UnitGuid.Value.ToString(CultureInfo.InvariantCulture)).Append('/').Append(ReviewNumber.Bits(u.MovementRatio))
                    .Append('/').Append(ReviewNumber.Price(u.MovementRatioExact));
            using (var h=SHA256.Create())
                return new MovementSelection{Viewer=v.Meta.EmpireIndex,Turn=v.Meta.Turn,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                    Origin=own.TileIndex,Army=army,MaxTurns=maxTurns,Roster=Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())))};
        }

        public static bool Matches(this MovementSelection source, MovementSelection other) => other!=null && source.MaxTurns==other.MaxTurns && source.Army!=0 && source.Army==other.Army &&
            source.Viewer>=0 && source.Viewer==other.Viewer && !string.IsNullOrWhiteSpace(source.GameId) && other.GameId==source.GameId &&
            !string.IsNullOrWhiteSpace(source.LoadId) && other.LoadId==source.LoadId && source.Turn>=0 && other.Turn==source.Turn &&
            source.Origin>=0 && source.Origin==other.Origin && !string.IsNullOrWhiteSpace(source.Roster) && source.Roster==other.Roster;

        public static bool Current(this MovementSelection source, EmpireCompleteHumanView v)=>source.Matches(Select(v,source.Army,source.MaxTurns));

        public static HashSet<int> VisibleArea(EmpireCompleteHumanView v)
        {
            var set=new HashSet<int>();
            var m=v?.Meta;
            if (m==null || m.WorldWidth<=0 || m.WorldHeight<=0 || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null)return set;
            foreach (var h in v.Map.ExploredHexTiles)
                if (h.VisibilityState=="LiveVisible" && h.TileIndex>=0 && h.TileIndex<(long)m.WorldWidth*m.WorldHeight &&
                    h.Column==h.TileIndex%m.WorldWidth && h.Row==h.TileIndex/m.WorldWidth && !set.Add(h.TileIndex))
                    return new HashSet<int>();
            return set;
        }

        // Keep a friendly formation's tile if the player's engine query offers it.
        // External stacks remain separate visible targets, never an implicit attack.
        public static HashSet<int> Destinations(EmpireCompleteHumanView v)
        {
            var cells=VisibleArea(v);
            if (cells.Count==0 || v.Military==null)return new HashSet<int>();
            foreach (var a in v.Military.VisibleForeignArmies)cells.Remove(a.TileIndex);
            foreach (var h in v.Map.ExploredHexTiles)
                if (h.VisibleArmyGuid!=0 && !v.Military.OwnArmies.Any(a=>a.OwnerEmpireIndex==v.Meta.EmpireIndex &&
                    a.TileIndex==h.TileIndex && a.ArmyGuid==h.VisibleArmyGuid))cells.Remove(h.TileIndex);
            return cells;
        }
    }

    public static class MovementRangeExtensions
    {

        public static bool Safe(this MovementRange source, EmpireCompleteHumanView v,MovementSelection expected)
        {
            if (source==null || expected==null || !expected.Matches(source.Selection) || !expected.Current(v) ||
                source.SandboxFrame<v.Meta.SandboxFrame || source.VisibleStops==null || source.VisibleStops.Count>v.Map.ExploredHexTiles.Count)return false;
            if (source.RequestStatus!=null && source.RequestStatus!="Completed")
                return source.VisibleStops.Count==0 && source.PathResultStatus==null && !source.NoReachableTiles.HasValue;
            if (source.ObservationIssue!=null || source.PathResultStatus!=null &&
                !FormationButtonChecks.Identifier(source.PathResultStatus))return false;
            if (source.NoReachableTiles.HasValue)
                return source.NoReachableTiles==true && source.RequestStatus=="Completed" &&
                    source.PathResultStatus=="Fail" && source.VisibleStops.Count==0;
            if (source.PathResultStatus!="Success")return source.VisibleStops.Count==0;
            var cells=MovementSearch.Destinations(v);
            return source.VisibleStops.All(t=>t!=expected.Origin && cells.Remove(t));
        }
    }
}
