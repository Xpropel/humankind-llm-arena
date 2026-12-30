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
    public static class PlayerPingScope
    {
        private static readonly byte[] Key=Generate();
        private static byte[] Generate()
        {
            byte[] key=new byte[32];
            using (var source=RandomNumberGenerator.Create()) source.GetBytes(key);
            return key;
        }

        // Native IsPingVisibleBy checks one recipient bit and one acknowledge
        // bit. A source sees its own pin independently. Do not export masks.
        public static bool Inbox(int viewer,int source,int majorCount,bool known,int targetBits,int acknowledgedBits)
        {
            if (majorCount<1 || majorCount>sizeof(int)*8 || viewer<0 || viewer>=majorCount ||
                source<0 || source>=majorCount)return false;
            if (viewer==source)return true;
            uint me=1u<<viewer;
            return known && (unchecked((uint)targetBits)&me)!=0 && (unchecked((uint)acknowledgedBits)&me)==0;
        }

        // Do not include other recipients, their acknowledgements or the global
        // pool frame. Those changes must not affect this reader's reference.
        public static string Reference(string game,string load,int turn,int viewer,int index,int source,
            int tile,string content,string incarnation)
        {
            if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || turn<0 ||
                viewer<0 || source<0 || tile<0 || index<0 || !Label(content) ||
                string.IsNullOrWhiteSpace(incarnation))return null;
            string Part(string x)=>x.Length.ToString(CultureInfo.InvariantCulture)+":"+x;
            string raw=Part(game)+Part(load)+Part(content)+Part(incarnation)+
                FormattableString.Invariant($"{turn}/{viewer}/{index}/{source}/{tile}");
            using (var mac=new HMACSHA256(Key))
                return "ping:"+BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(raw)),0,16)
                    .Replace("-","").ToLowerInvariant();
        }

        public static bool Opaque(string reference)=>reference!=null && reference.Length==37 &&
            reference.StartsWith("ping:",StringComparison.Ordinal) &&
            reference.Skip(5).All(c=>c>='0' && c<='9' || c>='a' && c<='f');

        private static bool Label(string value)=>FormationButtonChecks.Identifier(value) && value!="Count";
        private static bool Labels(List<string> values)=>values!=null && values.Count>0 &&
            values.All(Label) && values.Distinct(StringComparer.Ordinal).Count()==values.Count;

        public static bool Known(EmpireCompleteHumanView view,int other)
        {
            var m=view?.Meta;
            return m!=null && other>=0 && other<m.NumberOfMajorEmpires && other!=m.EmpireIndex &&
                DiplomaticViewerRules.KnowsMajor(m,other) &&
                view.Diplomacy?.MajorRelations?.Count(r=>r!=null && r.OtherEmpireIndex==other)==1;
        }

        public static bool Explored(EmpireCompleteHumanView view,int tile)
        {
            var m=view?.Meta;
            if(m==null || m.WorldWidth<=0 || m.WorldHeight<=0 || tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
                view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null)return false;
            var cells=view.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray();
            return cells.Length==1 && cells[0].Column==tile%m.WorldWidth && cells[0].Row==tile/m.WorldWidth &&
                (cells[0].VisibilityState=="LiveVisible" || cells[0].VisibilityState=="Detected" ||
                 cells[0].VisibilityState=="ExploredFogged");
        }

        public static bool Scoped(EmpireCompleteHumanView view)
        {
            var board=view?.Map?.MapPings;
            if(board==null)return true;
            var m=view.Meta;
            if(m==null || m.NumberOfMajorEmpires<=0 || m.NumberOfMajorEmpires>sizeof(int)*8 ||
                m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
                string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                board.GameId!=m.GameId || board.LoadId!=m.LoadId || board.ViewerEmpireIndex!=m.EmpireIndex ||
                board.Turn!=m.Turn || board.Frame!=m.SandboxFrame || m.Turn<0 || m.SandboxFrame<0 ||
                m.WorldWidth<1 || m.WorldHeight<1 || !Labels(board.Contents) || !Labels(board.TargetFilters) ||
                board.Items==null || view.Map.HexTilesIncluded!=true || view.Diplomacy?.MajorRelations==null ||
                !view.Diplomacy.MajorRelations.Any(r=>r!=null && Known(view,r.OtherEmpireIndex)))return false;
            var references=new HashSet<string>(StringComparer.Ordinal);
            var keys=new HashSet<(int,string)>();
            foreach(var row in board.Items)
            {
                if(row==null || !Opaque(row.Reference) || !references.Add(row.Reference) ||
                    !board.Contents.Contains(row.Content) || !(row.SourceEmpireIndex is int owner) ||
                    owner!=m.EmpireIndex && !Known(view,owner) || !keys.Add((owner,row.Content)) ||
                    !(row.TileIndex is int tile) || tile<0 || tile>=(long)m.WorldWidth*m.WorldHeight ||
                    !Explored(view,tile))return false;
            }
            return true;
        }
    }
}
