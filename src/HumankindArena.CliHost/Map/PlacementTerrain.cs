using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Only named dimensions with a DTO operand can contribute. Numeric flags are never inferred.
    private static float? TerrainOperand(FimsDto f,string name) => name switch
    {
        "Food"=>f.Food,"Industry"=>f.Industry,"Money"=>f.Money,"Science"=>f.Science,
        "PublicOrder"=>f.Stability,"Faith"=>f.Faith,"Influence"=>f.Influence,
        "StealthDetection"=>f.StealthDetection,_=>null
    };

    private static HashSet<string>? TerrainMask(EngineFlags? mask)
    {
        if (mask?.EnumType!="FIMSFlags" || !FormationButtonChecks.SafeFlags([mask]))return null;
        var names=mask.Names.ToHashSet(StringComparer.Ordinal);
        return names.Count==mask.Names.Length ? names : null;
    }

    /// <summary>
    /// Visible raw terrain only. Never replaces the UI's net city or empire output.
    /// Removing the original provider can lose yields even when the terrain does not change.
    /// </summary>
    public static string? PlacementTerrainEstimate(DistrictPlacementOptionDto? row)
    {
        if (row?.TileIndex is not >=0 || row.ExploitationTiles is not {Count:>0} cells ||
            row.ExploitationGain!=null || TerrainMask(row.ExploitationRuleFims) is not { } rule)return null;
        var seen=new HashSet<int>();
        var deltas=new SortedDictionary<string,decimal>(StringComparer.Ordinal);
        try
        {
            foreach (var c in cells)
            {
                if(c==null || c.TileIndex<0 || !seen.Add(c.TileIndex) || c.RawTerrain==null ||
                    c.TerrainGains!=null || c.PreviousTerrainGains!=null)return null;
                var before=new HashSet<string>(StringComparer.Ordinal);
                var after=new HashSet<string>(rule,StringComparer.Ordinal);
                if(c.HasExploitationDistrict)
                {
                    var providers=new HashSet<int>();
                    if(c.Providers==null || TerrainMask(c.CurrentExploitFims) is not { } current)return null;
                    foreach(var source in c.Providers)
                    {
                        if(source?.TileIndex is not int at || at<0 || !providers.Add(at) ||
                            TerrainMask(source.ExploitedFims) is not { } mask)return null;
                        before.UnionWith(mask);
                        if(at!=row.TileIndex)after.UnionWith(mask);
                    }
                    // Do not guess the effect of a missing source or another ruleset.
                    if(!before.SetEquals(current))return null;
                }
                else if(c.CurrentExploitFims!=null || c.Providers!=null)return null;
                foreach(string name in before.Union(after))
                {
                    if(TerrainOperand(c.RawTerrain,name) is not float raw || !float.IsFinite(raw))return null;
                    decimal value=(decimal)raw;
                    if(value==0m && raw!=0f)return null;
                    decimal delta=before.Contains(name)==after.Contains(name)?0m:after.Contains(name)?value:-value;
                    deltas[name]=deltas.GetValueOrDefault(name)+delta;
                }
            }
        }
        catch (OverflowException ex)
        {
            EnginePanelInspector.RecordPanelDiagnostic("placementTerrain", ex);
            return null;
        }
        return deltas.Count==0?null:string.Join(", ",deltas.Select(kv=>kv.Key+"="+
            (kv.Value>0?"+":"")+kv.Value.ToString("G29",CultureInfo.InvariantCulture)));
    }
}
