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
    public static class DemandBinding
    {
        public static bool IsResponse(string a)=>a=="AcceptDemands" || a=="RefuseDemands" || a=="StallForTime" || a=="WithdrawDemands";

        public static string Review(TurnMetaAndVictoryState meta,IEnumerable<DemandDto> source,int peer,string action)
        {
            if (!IsResponse(action))return "";
            if (meta==null || peer==meta.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(meta,peer) || source==null)return "";
            // Hash every visible term on the selected side, including new native statuses.
            int from=action=="WithdrawDemands" ? meta.EmpireIndex : peer;
            int to=from==peer ? meta.EmpireIndex : peer;
            // ExecuteAction also dismisses the accepting seat's own demands against this
            // same partner. The two initiators have independent pools and can reuse an index.
            bool Primary(DemandDto t)=>t.InitiatorEmpireIndex==from && t.TargetEmpireIndex==to;
            bool CurrentClaimInvalid(DemandDto row)=>DemandIdentity.Current(meta) && !DemandIdentity.Valid(meta,row);
            var rows=source.Where(t=>t!=null && (Primary(t) || action=="AcceptDemands" &&
                t.InitiatorEmpireIndex==to && t.TargetEmpireIndex==from))
                .OrderBy(r=>r.InitiatorEmpireIndex).ThenBy(r=>r.Index).ToArray();
            if (!rows.Any(Primary) || rows.Any(t=>CurrentClaimInvalid(t) || t.TurnCreated<0 || t.TurnCreated>meta.Turn || t.Index<0) ||
                rows.GroupBy(x=>(x.InitiatorEmpireIndex,x.Index)).Any(g=>g.Count()!=1))return "";
            if (action=="AcceptDemands" && rows.Any(d=>d.TargetGainType=="Territory" && d.TargetTerritoryIndex<0 ||
                Primary(d) && d.TargetGainType=="Money" && d.Status=="Valid" &&
                (!ReviewNumber.Charge(d.MoneyValueExact,d.MoneyValue).HasValue || d.GrievanceCount<1)))return "";
            var key=new StringBuilder($"{meta.EmpireIndex}|{peer}|{action}|{meta.Turn}");
            foreach (var x in rows)
            {
                string row=FormattableString.Invariant(
                    $"{x.InitiatorEmpireIndex}/{x.TargetEmpireIndex}/{x.Index}/{x.TurnCreated}/{x.Status}/{ReviewNumber.Price(x.ConversionGainExact)}/{ReviewNumber.Bits(x.ConversionGain)}/{x.GrievanceType}/{x.GrievanceCount}/{x.TargetGainType}/{x.TargetTerritoryIndex}/{ReviewNumber.Bits(x.MoneyValue)}/{ReviewNumber.Price(x.MoneyValueExact)}/{x.TargetGainParamName}");
                key.Append('|').Append(row.Length).Append('|').Append(row);
                if (x.IncomingReference!=null)key.Append('|').Append(x.IncomingReference);
            }
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key.ToString()))).Replace("-","");
        }
    }
}
