#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class UnitCompleteStateExtensions
    {
        public static bool HasMovementReading(this UnitCompleteState source) => source.MovementRatio is >=0f and <=1f;
    }
}
