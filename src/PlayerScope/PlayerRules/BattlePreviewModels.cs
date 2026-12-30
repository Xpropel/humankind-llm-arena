#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static class BattleOrderRules
    {
        public const string RangeNote =
            "Unit AttackRange describes tactical combat. It does not extend the world-map battle preview or initiate a siege from a distance.";

        public const string UnavailableTarget =
            "No currently visible target matches this ID. Refresh map_hex or view_panel(tab=\"military\") and use a visible target.";
    }
}
