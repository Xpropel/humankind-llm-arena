#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class NotificationGuard
    {
        // Invoked only for a data type verified by the native notification wrapper.
        // Only this named, public, scalar member can be read from static metadata.
        public static int? ReminderPeriod(Type type)
        {
            if (type==null || !type.IsValueType)return null;
            var field=type.GetField("ReminderPeriod",BindingFlags.Public|BindingFlags.Static);
            return field?.FieldType==typeof(int) && field.GetValue(null) is int n?n:(int?)null;
        }

        public static bool Fieldless(Type type)=>type!=null && type.IsValueType &&
            type.GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static).Length==0;

        // Approved types are generated from the exact UI implementation and rechecked on this build.
        public static bool StaticDescriptionSource(TurnNotificationDto n) =>
            n!=null && (n.Status=="None" || n.Status=="Read") && !string.IsNullOrEmpty(n.Flags) &&
            n.Flags.IndexOf("Obsolete",StringComparison.Ordinal)<0 &&
            n.DataType==n.Category+"NotificationData" && NoticeDescriptionProof.Supports(n.DataType);

        public static bool PlainDescription(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith("%",StringComparison.Ordinal) ||
                text.IndexOfAny(new[]{'{','}','[',']','<','>'})>=0)return false;
            foreach (char c in text)
                if (char.IsControl(c) && c!='\n' && c!='\r' && c!='\t')return false;
            return true;
        }

        public static bool ValidDescription(TurnNotificationDto n) =>
            n!=null && (n.StaticDescription==null || StaticDescriptionSource(n) &&
                n.PayloadComplete==true && n.Fields?.Count==0 && n.Payload?.Count==0 &&
                n.Turn==null && n.TurnSource==null && PlainDescription(n.StaticDescription));

        public static HashSet<ulong> Assets(EmpireCompleteHumanView view,int me)
        {
            var assets=new HashSet<ulong>();
            if (me<0 || view?.Meta?.EmpireIndex!=me)return assets;
            assets.Add(view.Meta.EmpireGuid);
            if (view.Settlements!=null)
                foreach (var city in view.Settlements)if (city!=null)
                {
                    assets.Add(city.SettlementGuid);
                    if (city.Districts!=null)foreach (var district in city.Districts)
                        if (district!=null)assets.Add(district.DistrictGuid);
                }
            if (view.Military?.OwnArmies!=null)
                foreach(var army in view.Military.OwnArmies)if (army?.OwnerEmpireIndex==me)
                {
                    assets.Add(army.ArmyGuid);
                    if (army.Units!=null)foreach(var unit in army.Units)
                        if (unit?.UnitGuid is ulong id)assets.Add(id);
                }
            if (view.Military?.OwnSquadrons!=null)
                foreach (var squadron in view.Military.OwnSquadrons)if (squadron?.OwnerEmpireIndex==me)
                {
                    assets.Add(squadron.SquadronGuid);
                    if (squadron.Units!=null)foreach (var unit in squadron.Units)
                        if (unit?.UnitGuid is ulong id)assets.Add(id);
                }
            assets.Remove(0);
            return assets;
        }
    }
}
