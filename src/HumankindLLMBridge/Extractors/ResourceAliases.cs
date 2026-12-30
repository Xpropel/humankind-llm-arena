using System;
using System.Collections.Generic;
using Amplitude.Mercury.Data.Simulation;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    // Only names of definitions go in this lookup. No stock, player, deposit or
    // visibility data. Rebuild at capture so a DLC or a different ruleset cannot
    // inherit the previous mapping. Ambiguous definitions stay unbound.
    internal static class ResourceAliases
    {
        [ThreadStatic] private static Table current;
        private sealed class Table
        {
            internal object Source;
            internal object Constructibles;
            internal readonly Dictionary<string,string> WondrousByType=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,string> TypeByWondrous=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,string> Map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,string> Ledger=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        }

        private static void Bind(Dictionary<string,string> names,string key,string value)
        {
            if (!names.TryGetValue(key,out var old))names.Add(key,value);
            else if (!string.Equals(old,value,StringComparison.OrdinalIgnoreCase))names[key]="";
        }

        internal static void Refresh()
        {
            current=null;
            var rows=AISnapshots.Data?.Resources;
            if (rows==null)return;
            var next=new Table{Source=rows,Constructibles=AISnapshots.Data?.Constructibles};
            foreach (var row in rows)
            {
                var def=row.Definition;
                if (def==null)continue;
                string name=def.Name.ToString(),raw=def.ResourceType.ToString();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(raw))continue;
                Bind(next.Map,name,raw);
                Bind(next.Ledger,raw,name);
            }
            // The ledger label and map enum need not share a numeric suffix with
            // this district. Only native extension references establish the link.
            var catalog=AISnapshots.Data?.Constructibles;
            if(catalog!=null)
            {
                foreach(var row in catalog)
                {
                    if(!(row.Definition is ExtensionDistrictDefinition def) || !def.IsWondrous)continue;
                    string name=def.Name.ToString(),raw=def.WondrousResourceType.ToString();
                    if(string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(raw))continue;
                    Bind(next.WondrousByType,raw,name);
                    Bind(next.TypeByWondrous,name,raw);
                }
            }
            current=next;
        }

        private static Table Definitions()
        {
            if (current==null || !ReferenceEquals(current.Source,AISnapshots.Data?.Resources) ||
                !ReferenceEquals(current.Constructibles,AISnapshots.Data?.Constructibles))Refresh();
            return current;
        }

        internal static string MapName(string ledger)
        {
            var table=Definitions();
            return table!=null && !string.IsNullOrWhiteSpace(ledger) && table.Map.TryGetValue(ledger,out var raw) &&
                table.Ledger.TryGetValue(raw,out var name) && ledger.Equals(name,StringComparison.OrdinalIgnoreCase)?raw:"";
        }

        internal static string WondrousName(string ledger)
        {
            string raw=MapName(ledger);
            var table=current;
            return table!=null && raw.Length>0 && table.WondrousByType.TryGetValue(raw,out var name) &&
                table.TypeByWondrous.TryGetValue(name,out var owner) && raw.Equals(owner,StringComparison.OrdinalIgnoreCase)
                ? name : "";
        }

        internal static string LedgerName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))return "";
            string key=raw.Trim();
            if (key.StartsWith("POI_ResourceDeposit",StringComparison.OrdinalIgnoreCase))
                key="Resource"+key.Substring("POI_ResourceDeposit".Length);
            if (!key.StartsWith("Resource",StringComparison.OrdinalIgnoreCase))return key;
            var table=Definitions();
            return table!=null && table.Ledger.TryGetValue(key,out var name) &&
                table.Map.TryGetValue(name,out var code) && key.Equals(code,StringComparison.OrdinalIgnoreCase)?name:"";
        }
    }
}
