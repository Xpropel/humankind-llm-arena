using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        // The relation snapshot may retain yesterday's Influence lock until the next
        // change to the minor. Read the same viewer-relative checks used by the UI.
        private static readonly MethodInfo MinorActionFailures=AccessTools.Method(
            "Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs:FillEnactMinorEmpireTreatyFailures");
        private static readonly MethodInfo MinorStreamFailures=AccessTools.Method(
            "Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs:FillPatronizeMinorEmpireFailures");
        private static readonly MethodInfo MinorActionPrice=AccessTools.Method(
            "Amplitude.Mercury.Simulation.DepartmentOfTheTreasury:GetMinorTreatyCost");

        internal static bool TryContact(int viewer,int minor,out object patron,out object partner)
        {
            patron=null;partner=null;
            try
            {
                var game=AISnapshots.Game;
                if (viewer<0 || minor<0 || game?.MinorEmpires==null || game.MajorEmpires==null)return false;
                var me=Array.Find(game.MajorEmpires,x=>x!=null && x.EmpireIndex==viewer && x.IsAlive);
                var peer=Array.Find(game.MinorEmpires,x=>x!=null && x.EmpireIndex==minor && x.IsAlive);
                if (me==null || peer==null || (peer.MajorEmpireMet & me.EmpireBits)==0 ||
                    peer.RelationPerMajorEmpire==null || viewer>=peer.RelationPerMajorEmpire.Length)return false;
                patron=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (patron==null || (int)FiSimEmpireIndex.GetValue(patron)!=viewer ||
                    !(FiSandboxMinorEmpires?.GetValue(null) is Array minors))return false;
                foreach (var m in minors)
                    if (m!=null && (int)FiSimEmpireIndex.GetValue(m)==minor){partner=m;return true;}
            }
            catch { SocietyRead.Unavailable(); }
            return false;
        }

        internal static bool TreatyQuote(object patron,object partner,MinorTreaty treaty,out string flags,out decimal? price) =>
            TreatyQuote(patron,partner,treaty,out flags,out price,out _);

        private static bool EvalTreatyQuoteOnSyncThread(
            object patron, object partner, int patronIdx, int partnerIdx, MinorTreaty treaty,
            out string flags, out decimal? price, out decimal? costWithoutCulturalProximity)
        {
            flags=null;price=null;costWithoutCulturalProximity=null;
            object[] f={patron,partner,treaty,default(SimFailureFlags)};
            MinorActionFailures.Invoke(null,f);
            flags=f[3].ToString();

            object[] c={partner,patron,treaty,FixedPoint.Zero};
            var amount=(FixedPoint)MinorActionPrice.Invoke(null,c);
            price=NativeValue.ExactPrice(amount);
            if (c[3] is FixedPoint baseFp)
                costWithoutCulturalProximity=NativeValue.ExactPrice(baseFp);
            if (price.HasValue && patronIdx >= 0 && partnerIdx >= 0)
                SandboxCostCache.StoreMinorTreatyCost(patronIdx, partnerIdx, (int)treaty, price.Value, costWithoutCulturalProximity, flags);
            return price.HasValue;
        }

        internal static bool TreatyQuote(object patron,object partner,MinorTreaty treaty,out string flags,out decimal? price,
            out decimal? costWithoutCulturalProximity)
        {
            flags=null;price=null;costWithoutCulturalProximity=null;
            if ((int)treaty<0 || (int)treaty>=(int)MinorTreaty.Count || MinorActionPrice==null || MinorActionFailures==null)
                return false;
            try
            {
                int patronIdx = (patron != null && FiSimEmpireIndex != null && FiSimEmpireIndex.GetValue(patron) is int pi) ? pi : -1;
                int partnerIdx = (partner != null && FiSimEmpireIndex != null && FiSimEmpireIndex.GetValue(partner) is int mi) ? mi : -1;

                // Both FillEnactMinorEmpireTreatyFailures (IL_01D7 -> GetMinorTreatyCost) and
                // GetMinorTreatyCost mutate static patronageCostRpnVariables / assimilationCostRpnVariables;
                // invoke strictly on the Sandbox sync thread only.
                if (MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
                    return EvalTreatyQuoteOnSyncThread(patron, partner, patronIdx, partnerIdx, treaty, out flags, out price, out costWithoutCulturalProximity);
                if (patronIdx >= 0 && partnerIdx >= 0 &&
                    SandboxCostCache.TryGetMinorTreatyCost(patronIdx, partnerIdx, (int)treaty, out decimal cachedPrice, out decimal? cachedBase, out string cachedFlags))
                {
                    flags = cachedFlags;
                    price = cachedPrice;
                    costWithoutCulturalProximity = cachedBase;
                    return true;
                }
                if (patronIdx < 0 || partnerIdx < 0)
                    return false;
                if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    object freshPatron;
                    object freshPartner;
                    if (!TryContact(patronIdx, partnerIdx, out freshPatron, out freshPartner))
                        return (false, (string)null, (decimal?)null, (decimal?)null);
                    bool ok = EvalTreatyQuoteOnSyncThread(freshPatron, freshPartner, patronIdx, partnerIdx, treaty, out string sf, out decimal? sp, out decimal? sb);
                    return (ok, sf, sp, sb);
                }, out var syncRes) && syncRes.Item1)
                {
                    flags = syncRes.Item2;
                    price = syncRes.Item3;
                    costWithoutCulturalProximity = syncRes.Item4;
                    return true;
                }
                return false;
            }
            catch { SocietyRead.Unavailable(); return false;}
        }

        internal static bool PatronageQuote(object patron,object partner,out string flags)
        {
            flags=null;
            if (MinorStreamFailures==null || patron==null || partner==null)return false;
            try
            {
                if (MetaEraL1Facts.IsOnSandboxSyncThreadSafe() || SnapshotSyncHook.IsOnSandboxSyncThread)
                {
                    object[] f={patron,partner,default(SimFailureFlags)};
                    MinorStreamFailures.Invoke(null,f);
                    flags=f[2].ToString();
                    return true;
                }
                int patronIdx=(FiSimEmpireIndex!=null && FiSimEmpireIndex.GetValue(patron) is int pi) ? pi : -1;
                int partnerIdx=(FiSimEmpireIndex!=null && FiSimEmpireIndex.GetValue(partner) is int mi) ? mi : -1;
                if (patronIdx<0 || partnerIdx<0)return false;
                if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    object freshPatron;
                    object freshPartner;
                    if (!TryContact(patronIdx,partnerIdx,out freshPatron,out freshPartner))
                        return (false,(string)null);
                    object[] f={freshPatron,freshPartner,default(SimFailureFlags)};
                    MinorStreamFailures.Invoke(null,f);
                    return (true,f[2].ToString());
                },out var syncRes) && syncRes.Item1)
                {
                    flags=syncRes.Item2;
                    return true;
                }
                return false;
            }
            catch { SocietyRead.Unavailable(); return false;}
        }

        internal static void RefreshTreaties(MinorFactionRelationDto output,int viewer)
        {
            bool contact=TryContact(viewer,output.MinorEmpireIndex,out var patron,out var partner);
            output.LiveTreatyQuotes=contact;
            if (contact && PatronageQuote(patron,partner,out var stream))
                output.PatronizeFailures=stream;
            else output.PatronizeFailures=null;
            for (int i=0;i<(int)MinorTreaty.Count;i++)
            {
                var name=(MinorTreaty)i;
                decimal? price=null;
                decimal? baseWithoutProx=null;
                string flags=null;
                if (!contact || !TreatyQuote(patron,partner,name,out flags,out price,out baseWithoutProx))
                    output.LiveTreatyQuotes=false;
                output.EnactTreatyCosts.Add((float?)price);
                output.EnactTreatyCostsExact.Add(price);
                output.EnactTreatyFailures.Add($"{name}={flags}");
                if (baseWithoutProx.HasValue)
                {
                    if (output.EnactTreatyBaseCostsWithoutProximity==null)
                        output.EnactTreatyBaseCostsWithoutProximity=new Dictionary<string,decimal>();
                    output.EnactTreatyBaseCostsWithoutProximity[name.ToString()]=baseWithoutProx.Value;
                }
            }
        }
    }
}
