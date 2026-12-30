#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class FieldIdentity
    {
        public static bool ReportAction(string name) =>
            FormationButtonChecks.Identifier(name) && !char.IsDigit(name[0]) && name!="None" && name!="Invalid" && name!="Count";

        public static bool OwnTradeActor(MilitaryCompleteState military,int viewer,int tile)
        {
            if (viewer<0 || tile<0 || military?.OwnArmies==null)return false;
            var actors=military.OwnArmies.Where(a=>a!=null && a.OwnerEmpireIndex==viewer && a.ArmyGuid!=0 &&
                a.TileIndex==tile && a.State=="StealingTrade").Take(2).ToArray();
            return actors.Length==1 && military.OwnArmies.Count(a=>a?.ArmyGuid==actors[0].ArmyGuid)==1;
        }

        // A result is historical. Do not infer a live opponent, a hidden
        // location or fresh ownership from a completed operation.
        public static bool OwnRansackResult(EmpireCompleteHumanView view,ActiveRansackDto row)
        {
            if (view?.Meta==null || row==null || row.ArmyGuid==0 || row.ArmyEmpireIndex<0 ||
                row.ArmyEmpireIndex!=view.Meta.EmpireIndex || !row.TurnCompleted.HasValue ||
                row.TurnCompleted<0 || row.TurnCompleted>view.Meta.Turn || row.InitialDuration<=0 ||
                row.TargetEmpireIndex>=0 || row.AffectedTradeRoutes!=null || row.AffectedTradeRouteCount.HasValue ||
                row.PopulationRewardEstimated!=null || !ReportAction(row.TargetType))return false;
            var tile=Visible(view,row.TileIndex);
            return tile!=null && row.Column==tile.Column && row.Row==tile.Row;
        }

        public static bool SameCareSelection(IEnumerable<ulong> expected, IEnumerable<ulong> selected)
        {
            if (expected==null || selected==null)return false;
            var remaining=new HashSet<ulong>();
            foreach (ulong id in expected)if (id==0 || !remaining.Add(id))return false;
            if (remaining.Count==0)return false;
            foreach (ulong id in selected)if (!remaining.Remove(id))return false;
            return remaining.Count==0;
        }

        // The UI only presents finalized rows referenced by an active stack.
        // Capacity beyond its published count may contain a previous allocation.
        public static IEnumerable<int> PublishedReportSlots(int stackSlot,int poolIndex,int tile,
            int[] indexes,int count,int infoLength)
        {
            if (stackSlot<0 || stackSlot!=poolIndex || tile<0 || indexes==null || count<0 ||
                count>indexes.Length || count>infoLength)yield break;
            var seen=new HashSet<int>();
            for (int i=0;i<count;i++)
            {
                int index=indexes[i];
                if (index>=0 && index<infoLength && seen.Add(index))yield return index;
            }
        }

        public static bool CurrentAck(EmpireCompleteHumanView view,PendingReportAck q)
        {
            if (q==null || view?.Meta==null || q.Viewer<0 || q.Turn<0 || q.OwnParticipationVerified!=true ||
                q.Viewer!=view.Meta.EmpireIndex || q.Turn!=view.Meta.Turn || q.ReportId==null || q.ReportId.Length!=64 || q.ReportId.Any(c=>!Uri.IsHexDigit(c)) ||
                (q.TileIndex is int tile && FieldIdentity.Visible(view,tile)==null))return false;
            if(q.Action==BattlePin.Action)return BattlePin.Current(view,q);
            if(q.ResultBattleGuid.HasValue)return false;
            switch(q.Action)
            {
                case "ack_bombardment":return ReportAction(q.Phase);
                case "ack_air_strike_start": case "ack_artillery_strike_start":return q.Phase=="Start";
                case "ack_air_strike_result": case "ack_artillery_strike_result":
                    return q.Phase=="ResultAcknowledge";
                default:return false;
            }
        }

        public static bool PublishedForViewer(EmpireCompleteHumanView v,OwnStrikeReport r)
        {
            if (r?.SourceReportId==null || v?.Meta==null || !SafeReport(r,v.Meta.EmpireIndex) ||
                v.Military?.ReportAcknowledgements==null)return false;
            var entries=v.Military.ReportAcknowledgements.Where(a=>a?.ReportId==r.SourceReportId).Take(2).ToArray();
            return entries.Length==1 && entries[0].Action=="ack_bombardment" && entries[0].Phase==r.Action &&
                entries[0].TileIndex==r.TileIndex && CurrentAck(v,entries[0]);
        }

        public static bool SafeReport(OwnStrikeReport r, int seat)
        {
            return r != null && seat >= 0 && r.Viewer == seat && r.TileIndex >= 0 && ReportAction(r.Action) &&
                r.OwnAirLosses>=0 && (r.AsInitiator || r.OwnLandLosses>=0 && r.OwnNavalLosses>=0 && r.OwnDistrictLosses>=0) &&
                r.OwnUnitIds != null && r.OwnUnitIds.All(i=>i!=0) && r.OwnUnitIds.Count == r.OwnUnitIds.Distinct().Count() &&
                (r.AsInitiator || r.OwnFormation == 0 && r.OwnUnitIds.Count == 0) &&
                (r.OwnFormation != 0 || r.OwnUnitIds.Count==0) && (!r.OwnWarSupportGain.HasValue ||
                !float.IsInfinity(r.OwnWarSupportGain.Value) && !float.IsNaN(r.OwnWarSupportGain.Value));
        }

        public static bool Air(string action) => action == "fly_squadron" || action == "merge_squadron" ||
            action == "split_squadron" || action == "toggle_squadron_patrol" || action == "disband_air_units" ||
            action == "air_strike" || action == "missile_strike" || action == "nuclear_strike";

        public static bool Agent(string action) => action == "watch_city" || action == "manipulate_city" ||
            action == "exploit_district" || action == "disrupt_district" || action == "steal_trade" ||
            action == "track_army" || action == "disorganize_army" || action == "create_army_decoy";

        public static bool Covered(string action) => Air(action) || Agent(action) || action == "artillery_strike" || action == "use_airport";

        public static bool TryUnits(string text, out ulong[] ids)
        {
            ids = Array.Empty<ulong>();
            if (string.IsNullOrWhiteSpace(text)) return false;
            var values = new List<ulong>();
            var unique = new HashSet<ulong>();
            foreach (var part in text.Split(','))
            {
                if (!ulong.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong guid) ||
                    guid == 0 || !unique.Add(guid)) return false;
                values.Add(guid);
            }
            ids = values.ToArray();
            return true;
        }

        public static SquadronCompleteState Squadron(EmpireCompleteHumanView view, ulong id)
        {
            if (id == 0 || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnSquadrons == null) return null;
            var found = view.Military.OwnSquadrons.Where(s => s != null && s.SquadronGuid == id).Take(2).ToArray();
            return found.Length == 1 && found[0].OwnerEmpireIndex == view.Meta.EmpireIndex ? found[0] : null;
        }

        public static ArmyCompleteState Army(EmpireCompleteHumanView view, ulong id)
        {
            if (id == 0 || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnArmies == null) return null;
            var found = view.Military.OwnArmies.Where(a => a != null && a.ArmyGuid == id).Take(2).ToArray();
            return found.Length == 1 && found[0].OwnerEmpireIndex == view.Meta.EmpireIndex ? found[0] : null;
        }

        public static HexTileCompleteState Visible(EmpireCompleteHumanView view, int tile)
        {
            if (view?.Map?.HexTilesIncluded != true || tile < 0 || view.Meta.WorldWidth <= 0 ||
                tile >= (long)view.Meta.WorldHeight * view.Meta.WorldWidth) return null;
            var hex = view.Map.ExploredHexTiles.FirstOrDefault(h => h.TileIndex == tile);
            return hex != null && hex.VisibilityState == "LiveVisible" &&
                hex.Column == tile % view.Meta.WorldWidth && hex.Row == tile / view.Meta.WorldWidth ? hex : null;
        }

        // Positive evidence is essential. Empty visible terrain is never a sensor for hidden
        // army locations or a probing endpoint for stealth, fog, private orders or target IDs.
        public static bool RequiresArmyContact(string op) => op == "track_army" || op == "disorganize_army";

        public static ArmyCompleteState VisibleForeignArmy(EmpireCompleteHumanView v,int tile)
        {
            var cell=Visible(v,tile);
            if (cell==null || cell.VisibleArmyGuid==0 || v.Military?.VisibleForeignArmies==null) return null;
            var matches=v.Military.VisibleForeignArmies.Where(a=>a!=null && a.TileIndex==tile &&
                a.OwnerEmpireIndex>=0 && a.OwnerEmpireIndex!=v.Meta.EmpireIndex && a.ArmyGuid==cell.VisibleArmyGuid)
                .Take(2).ToArray();
            return matches.Length==1 ? matches[0] : null;
        }
    }
}
