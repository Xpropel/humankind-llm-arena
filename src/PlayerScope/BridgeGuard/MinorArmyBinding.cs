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
    public static class MinorArmyBinding
    {
        public static ArmyCompleteState Visible(EmpireCompleteHumanView v,int minor,ulong target)
        {
            if (v?.Meta==null || !v.Meta.IsAlive || minor<v.Meta.NumberOfMajorEmpires || minor==v.Meta.EmpireIndex ||
                target==0 || v.Military.OwnArmies.Any(a=>a.ArmyGuid==target))return null;
            var peers=v.Diplomacy.KnownMinorFactions.FindAll(m=>m.MinorEmpireIndex==minor);
            var armies=v.Military.VisibleForeignArmies.FindAll(a=>a.ArmyGuid==target);
            if (peers.Count!=1 || armies.Count!=1 || armies[0].OwnerEmpireIndex!=minor)return null;
            var h=FieldIdentity.Visible(v,armies[0].TileIndex);
            return h!=null && h.Column==armies[0].Column && h.Row==armies[0].Row ? armies[0] : null;
        }
    }
}
