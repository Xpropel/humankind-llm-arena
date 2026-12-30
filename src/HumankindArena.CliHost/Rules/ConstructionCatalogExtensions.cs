#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    public static class AvailableConstructionDtoExtensions
    {
        /// <summary>Shallow copy for a single player inspection. The frame shared by parallel readers stays unchanged.</summary>
        public static AvailableConstructionDto CopyForPlacement(this AvailableConstructionDto source)
        {
            var row=source.ShallowCopy();
            row.ValidPlacementTiles=new List<DistrictPlacementOptionDto>(source.ValidPlacementTiles);
            return row;
        }

        public static AvailableConstructionDto WithInspectedEffects(this AvailableConstructionDto source, List<string> effects)
        {
            var row = source.ShallowCopy();
            row.EffectLines = effects;
            return row;
        }
    }
}
