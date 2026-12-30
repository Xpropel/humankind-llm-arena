#nullable disable
using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A transfer can lose its exact own roster between selection and preview. This check only compares
    // two explicitly selected, still visible friendly endpoints. It has no access to any native path result.
    public static class TransferRosterReview
    {
        public const string Source="SourceRoster";
        public const string Receiver="ReceiverRoster";
        public const string Both="BothRosters";
        public const string Conflict="No current visible selection.";

        public static bool Known(string issue)=>issue==Source || issue==Receiver || issue==Both;

        private static bool Endpoint(EmpireCompleteHumanView v,FormationSelection picked,out ulong[] current)
        {
            current=null;
            var m=v.Meta;
            if(picked==null || picked.Air || picked.Viewer!=m.EmpireIndex || picked.GameId!=m.GameId ||
                picked.LoadId!=m.LoadId || picked.Turn!=m.Turn || picked.Formation==0 || picked.Tile<0 ||
                picked.Units==null || picked.Units.Length==0 || picked.Units.Length>256 ||
                picked.Units[0]==0 || !picked.Units.SequenceEqual(picked.Units.Distinct().OrderBy(id=>id)) ||
                !RouteDisclosure.CurrentCell(v,picked.Tile))return false;
            var a=FieldIdentity.Army(v,picked.Formation);
            var h=FieldIdentity.Visible(v,picked.Tile);
            if(a==null || h==null || a.OwnCondition?.OwnRosterVerified!=true || a.TileIndex!=picked.Tile ||
                a.Column!=h.Column || a.Row!=h.Row || h.VisibleArmyGuid!=a.ArmyGuid ||
                a.Units==null || a.UnitsTotalCount!=a.Units.Count || a.Units.Count<1 || a.Units.Count>256 ||
                v.Military.OwnArmies.Count(x=>x!=null && x.TileIndex==picked.Tile)!=1 ||
                v.Map.ExploredHexTiles.Count(t=>t.VisibilityState=="LiveVisible" && t.VisibleArmyGuid==a.ArmyGuid)!=1)
                return false;
            var roster=FormationRoster.Select(v,false,a.ArmyGuid)?.Units;
            if(roster==null || v.Military.OwnArmies.Any(other=>other!=a &&
                other.Units?.Any(u=>u?.UnitGuid is ulong id && roster.Contains(id))==true) ||
                v.Military.OwnSquadrons?.Any(s=>s?.Units?.Any(u=>u?.UnitGuid is ulong id && roster.Contains(id))==true)==true)
                return false;
            current=roster;
            return true;
        }

        private static bool Pair(int viewer,ArmyCursorSelection q,EmpireCompleteHumanView v,out ulong[] a,out ulong[] b)
        {
            a=b=null;
            var m=v?.Meta;
            var src=q?.Source;
            var dst=q?.Receiver;
            if(viewer<0 || m==null || m.EmpireIndex!=viewer || m.NumberOfMajorEmpires>0 && viewer>=m.NumberOfMajorEmpires ||
                !m.IsAlive || m.Turn<=0 || m.SandboxFrame<0 ||
                !m.SeatObservationSequence.HasValue || m.SeatObservationSequence.Value<=0 || m.CapturedAtUtc==default || m.WorldSeed.HasValue ||
                m.WorldWidth<=0 || m.WorldHeight<=0 || (long)m.WorldWidth*m.WorldHeight>1000000 ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                v.UnavailableSections?.Count!=0 || v.Military?.OwnArmies==null || v.Military.OwnArmies.Any(x=>x==null) ||
                src==null || dst==null || src.FromFrame<0 || src.FromFrame!=dst.FromFrame ||
                q.Cursor!="Transfer" || q.Ranged==true || q.Penultimate.HasValue && q.Penultimate!=-1 ||
                q.Target!=dst.Tile || src.Tile==dst.Tile || src.Formation==dst.Formation ||
                !Endpoint(v,src,out a) || !Endpoint(v,dst,out b) || a.Intersect(b).Any() ||
                src.Units.Intersect(dst.Units).Any() || q.SelectedUnits==null || q.SelectedUnits.Length==0 ||
                q.SelectedUnits.Length>src.Units.Length || q.SelectedUnits.Distinct().Count()!=q.SelectedUnits.Length ||
                q.SelectedUnits.Any(id=>!src.Units.Contains(id)))return false;
            return true;
        }

        public static bool AtSelection(ArmyCursorSelection q,EmpireCompleteHumanView v) =>
            v!=null && v.Meta!=null && Pair(v.Meta.EmpireIndex,q,v,out _,out _) && q.Source.FromFrame==v.Meta.SandboxFrame && q.Bound(v);

        // Only use the first player observation, before configuring the native request.
        public static string BeforePath(int viewer,ArmyCursorSelection q,EmpireCompleteHumanView v)
        {
            if(!Pair(viewer,q,v,out var a,out var b) || v.Meta.SandboxFrame<=q.Source.FromFrame)return null;
            bool source=!q.Source.Units.SequenceEqual(a),receiver=!q.Receiver.Units.SequenceEqual(b);
            return source ? (receiver?Both:Source) : receiver?Receiver:null;
        }

        // Correlate a closed set of public review codes with the exact serialized input. No body is echoed.
        public static string Digest(string json,string issue,int frame,long observation)
        {
            var text="transfer-review-v1\n"+issue+"\n"+frame.ToString(CultureInfo.InvariantCulture)+"\n"+
                observation.ToString(CultureInfo.InvariantCulture)+"\n"+json;
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }
    }
}
