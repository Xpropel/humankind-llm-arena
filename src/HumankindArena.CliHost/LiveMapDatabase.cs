namespace HumankindArena.CliHost;

/// <summary>
/// Dual-Tier Live Synchronized Map Database &amp; 5 Map Lens Sub-Tools.
/// Modularized across Map/:
///   - MapArchiveWriter.cs      (God-View &amp; per-empire FoW JSON map archives)
///   - MapAtlasLens.cs          (Compact prompt spatial index &amp; map_atlas)
///   - MapCityLens.cs           (map_city spatial footprint &amp; District EngineNetDelta)
///   - MapHexAndPinsLens.cs     (map_hex, map_pins &amp; era-scoped curiosity filters)
///   - MapRouteLens.cs          (map_route, explored BFS pathing &amp; DeepWater hazards)
///   - MapGeometryAndRules.cs   (Hex math, cliffs, neighbors, wonder checks &amp; FoW helpers)
/// </summary>
public static partial class LiveMapDatabase
{
}
