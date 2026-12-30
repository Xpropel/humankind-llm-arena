#nullable disable
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // An explored site can be selected for a genuine move-and-found command.
    // It does not expose a preview, hidden movement options or site evidence.
    public static class SettlementCursorBinding
    {
        public const string Evidence="siteSight";
        private static readonly string[] Keys={Evidence,"armyGuid","tileIndex","maxTurns","convertIntoCity",
            "fromFrame","expectedOrigin","observedRoster"};

        public static bool IsRemembered(EmpireCompleteHumanView view,int tile)
        {
            var map=view?.Map;
            var m=view?.Meta;
            if(m==null || tile<0 || m.WorldWidth<=0 || m.WorldHeight<=0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
                map?.HexTilesIncluded!=true || map.ExploredHexTiles==null ||
                map.ExploredHexTiles.Any(h=>h==null))return false;
            var hits=map.ExploredHexTiles.Where(h=>h.TileIndex==tile).Take(2).ToArray();
            return hits.Length==1 && hits[0].VisibilityState=="ExploredFogged" &&
                hits[0].Column==tile%m.WorldWidth && hits[0].Row==tile/m.WorldWidth;
        }

        public static FormationSelection Actor(EmpireCompleteHumanView v,ulong army,int tile)
        {
            if(!IsRemembered(v,tile) || v.UnavailableSections?.Count!=0 || v.Meta.WorldSeed.HasValue ||
                FieldIdentity.Army(v,army)?.OwnCondition?.OwnRosterVerified!=true)return null;
            var owner=FormationRoster.Select(v,false,army);
            if(owner==null || owner.Tile==tile || !SettlementSiteScope.Visible(v,owner.Tile) ||
                v.Military.OwnArmies.Any(a=>a==null || a.ArmyGuid!=army &&
                    a.Units?.Any(u=>u?.UnitGuid is ulong member && owner.Units.Contains(member))==true))return null;
            return owner;
        }

        public static FormationSelection Read(Dictionary<string,string> p,int viewer,string game,string load,int turn)
        {
            if(p==null || p.Count!=Keys.Length || !Keys.All(p.ContainsKey) || p[Evidence]!="ExploredFogged" ||
                viewer<0 || turn<0 || string.IsNullOrEmpty(game) || string.IsNullOrEmpty(load))return null;
            try
            {
                StrictInput.NonNegative(p,"tileIndex");
                StrictInput.Positive(p,"maxTurns");
                StrictInput.Flag(p,"convertIntoCity");
                var ids=StrictInput.Identifiers(p["observedRoster"],"observedRoster");
                if(ids.Length==0 || ids.Any(x=>x==0) || !ids.SequenceEqual(ids.Distinct().OrderBy(k=>k)))return null;
                return new FormationSelection {Viewer=viewer,GameId=game,LoadId=load,Turn=turn,
                    FromFrame=StrictInput.NonNegative(p,"fromFrame"),Tile=StrictInput.NonNegative(p,"expectedOrigin"),
                    Formation=StrictInput.Guid(p["armyGuid"],"armyGuid"),Units=ids};
            }
            catch (PlayerInputError ex)
            {
                System.Diagnostics.Trace.TraceWarning("SettlementCursorBinding.Read rejected input: " + ex.GetType().Name);
                return null;
            }
        }
        public static bool Bound(EmpireCompleteHumanView v,Dictionary<string,string> p)
        {
            var m=v?.Meta;
            if(m==null)return false;
            var origin=Read(p,m.EmpireIndex,m.GameId,m.LoadId,m.Turn);
            return origin!=null && int.TryParse(p["tileIndex"],NumberStyles.None,CultureInfo.InvariantCulture,out int site) &&
                origin.SameRoster(Actor(v,origin.Formation,site));
        }
    }
}
