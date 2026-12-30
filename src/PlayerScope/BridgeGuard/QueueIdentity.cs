#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Identity only. The caller chooses the edit and its indices. Stock, progress
    // and global simulation frames can change without changing the chosen rows.
    public static class QueueIdentity
    {
        public const string Field = "expectedQueue";

        public static string For(EmpireCompleteHumanView view,ulong? settlement)
        {
            var meta=view?.Meta;
            if (meta==null)return null;
            if (!settlement.HasValue)
            {
                var queue=view.Technology?.Queue;
                if (queue==null || queue.Any(row=>row==null))return null;
                var ordered=queue.OrderBy(q=>q.QueueIndex).ToArray();
                if (ordered.Where((q,i)=>q.QueueIndex!=i).Any())return null;
                var t=view.Technology;
                if (t.QueueSource==ResearchVisibility.Department && (t.QueueViewerEmpireIndex!=meta.EmpireIndex ||
                    t.QueueObserved!=true || t.QueueConstraints==null))return null;
                return Encode(meta.GameId,meta.LoadId,meta.EmpireIndex,meta.Turn,null,
                    ordered.Select(q=>q.DefinitionName).ToArray(),null,null,t.QueueConstraints);
            }
            var cities=view.Settlements?.Where(s=>s!=null && s.SettlementGuid==settlement).Take(2).ToArray();
            if (cities==null || cities.Length!=1 || cities[0].ConstructionQueue==null ||
                cities[0].ConstructionQueue.Any(row=>row==null))return null;
            var rows=cities[0].ConstructionQueue.OrderBy(q=>q.QueueIndex).ToArray();
            if (rows.Where((q,i)=>q.QueueIndex!=i).Any())return null;
            return Encode(meta.GameId,meta.LoadId,meta.EmpireIndex,meta.Turn,settlement,
                rows.Select(q=>q.DefinitionName).ToArray(),rows.Select(q=>q.ConstructionId).ToArray(),
                rows.Select(q=>q.TargetTileIndex).ToArray());
        }

        // Length-prefixed UTF-16 fields keep arbitrary definition names unambiguous.
        // The final separator is part of the format. No parser or fallback selection
        // is needed: compare directly against the same encoding of the native queue.
        internal static string Encode(string game,string load,int seat,int turn,ulong? settlement,
            string[] names,ulong[] ids,int[] sites,IList<ResearchQueueLink> links=null)
        {
            if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || seat<0 || turn<0 ||
                names==null || names.Length==0 || names.Any(string.IsNullOrWhiteSpace))return null;
            if (settlement.HasValue)
            {
                if (settlement==0 || ids==null || sites==null || ids.Length!=names.Length ||
                    sites.Length!=names.Length || ids.Contains(0UL) || ids.Distinct().Count()!=names.Length ||
                    sites.Any(site=>site< -1 || site==int.MaxValue))return null;
            }
            else if (ids!=null || sites!=null || names.Distinct(StringComparer.Ordinal).Count()!=names.Length)return null;
            var text=new StringBuilder(settlement.HasValue?"C|":"R|");
            void Number(long value)=>text.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|');
            void Label(string s)=>text.Append(s.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(s).Append('|');
            void Id(ulong value)=>text.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|');
            Label(game);Label(load);Number(seat);Number(turn);
            if(settlement.HasValue)Id(settlement.Value);
            Number(names.Length);
            for(int i=0;i<names.Length;i++)
            {
                Label(names[i]);
                if(settlement.HasValue){Id(ids[i]);Number(sites[i]);}
            }
            // Moving or removing one technology can affect its linked rows. A
            // different path through the same names is a different selection.
            if (links!=null && links.Count>0)
            {
                if (settlement.HasValue)return null;
                text.Append("Links|");
                Number(links.Count);
                var children=new HashSet<string>(StringComparer.Ordinal);
                foreach (var link in links)
                {
                    if (link==null || !children.Add(link.Child))return null;
                    int parent=Array.IndexOf(names,link.Parent),child=Array.IndexOf(names,link.Child);
                    if (parent<0 || parent>=child)return null;
                    Number(parent);
                    Number(child);
                }
            }
            return text.ToString();
        }
    }
}
