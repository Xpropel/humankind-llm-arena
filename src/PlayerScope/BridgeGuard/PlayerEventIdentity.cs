#nullable disable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Popup identity is scoped to the receiver and turn. Its position in an array
    // changes when the player closes another dialog. The engine pool is not a player ID.
    public static class PlayerEventIdentity
    {
        // The native index and an unmet proposer are low-cardinality data. Do
        // not expose them as a player ID or use an unkeyed public hash.
        private static readonly byte[] PopupScope=Secret();
        private static byte[] Secret()
        {
            var key=new byte[32];
            using (var source=RandomNumberGenerator.Create()) source.GetBytes(key);
            return key;
        }

        public static string Offer(int receiver,int turn,int pool,int proposer,ulong city,
            string kind,string item,string choice,string session=null,string terms=null)
        {
            if (receiver<0 || turn<0 || pool<0 || proposer<0 || receiver==proposer ||
                string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(item) && string.IsNullOrEmpty(choice))return "";
            var key=new StringBuilder(FormattableString.Invariant($"{receiver}|{turn}|{pool}|{proposer}|{city}|"));
            foreach (var value in new[]{session,kind,item,choice,terms})
                key.Append((value?.Length??-1).ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
            using(var mac=new HMACSHA256(PopupScope))
            {
                var bytes=mac.ComputeHash(Encoding.UTF8.GetBytes(key.ToString()));
                return "osmosis:"+BitConverter.ToString(bytes,0,16).Replace("-","").ToLowerInvariant();
            }
        }

        public static bool Opaque(string token)
        {
            if (token==null || !token.StartsWith("osmosis:",StringComparison.Ordinal) || token.Length!=40)return false;
            for (int i=8;i<token.Length;i++)
                if (!(token[i]>='0' && token[i]<='9') && !(token[i]>='a' && token[i]<='f'))return false;
            return true;
        }

        public static bool Scoped(EmpireCompleteHumanView view)
        {
            if (view?.Meta==null || view.CultureAndCivics?.ActiveOsmosisEvents==null)return false;
            int seat=view.Meta.EmpireIndex;
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in view.CultureAndCivics.ActiveOsmosisEvents)
            {
                if (row==null || row.PoolAllocationIndex.HasValue || row.Receiver!=seat ||
                    row.InfluencerEmpireIndex==seat || row.InfluencerEmpireIndex>=0 &&
                    !DiplomaticViewerRules.KnowsMajor(view.Meta,row.InfluencerEmpireIndex) ||
                    !Opaque(row.PlayerEventId) || !ids.Add(row.PlayerEventId))return false;
                if (row.PurchaseOrderValid.HasValue || row.DiscardOrderValid.HasValue)
                {
                    if (row.IsChoice!=true || row.SettlementGuid==0 || view.Settlements==null ||
                        view.Settlements.FindAll(s=>s!=null && s.SettlementGuid==row.SettlementGuid).Count!=1)return false;
                }
            }
            return true;
        }

        public static string Label(CulturalOsmosisDto row,int legacyIndex)=>
            string.IsNullOrEmpty(row?.PlayerEventId)?"osmosis:"+legacyIndex.ToString(CultureInfo.InvariantCulture):row.PlayerEventId;
    }
}
