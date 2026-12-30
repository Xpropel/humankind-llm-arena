#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class EntityRename
    {
        public const string Action = "rename_simulation_entity";
        public const string Field = "expectedName";
        public static string Id(ulong guid) => guid.ToString(CultureInfo.InvariantCulture);

        // The standard text field rejects empty text, single-line controls, formatting
        // overrides and '%'. The game trims the submitted text.
        public static string Input(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.IndexOf('%') >= 0) return null;
            var clean = raw.Trim();
            if (clean.Length == 0 || clean.Length > 64) return null;
            for (int i = 0; i < clean.Length; i++)
            {
                char c = clean[i];
                if (char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format)
                    return null;
            }
            return clean;
        }

        public static string Hash(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(new UTF8Encoding(false,true).GetBytes(text)));
        }

        public static string Identity(EntityRenameChoiceDto row)
        {
            if (row == null) return null;
            return row.Kind + "/" + Id(row.EntityGuid) + "/" + (row.UserNameHash ?? "-") + "/" + (row.EffectiveNameHash ?? "-");
        }

        private static bool Digest(string value)
        {
            if (value == null) return true;
            if (value.Length != 44 || value[43] != '=') return false;
            for (int i = 0; i < 43; i++)
            {
                char c = value[i];
                bool valid = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                             (c >= '0' && c <= '9') || c == '+' || c == '/';
                if (!valid) return false;
            }
            var bytes = Convert.FromBase64String(value);
            return bytes.Length == 32 && Convert.ToBase64String(bytes) == value;
        }

        // Restrict all targets to actual IDs in this seat's own existing rosters.
        // Names, localized aliases and indices cannot stand in for entity IDs.
        public static bool Owned(EmpireCompleteHumanView v, EntityRenameChoiceDto row)
        {
            if (v?.Meta == null || row == null || row.EntityGuid == 0 || row.OwnerEmpireIndex != v.Meta.EmpireIndex ||
                row.OwnerEmpireIndex < 0 || !Digest(row.UserNameHash) || !Digest(row.EffectiveNameHash) ||
                (row.Kind == "religion") != row.ReligionIndex.HasValue) return false;
            var id = row.EntityGuid;
            switch (row.Kind)
            {
                case "city":
                    return v.Settlements?.Count(c=>c != null && c.SettlementGuid == id && c.Status == "City") == 1;
                case "army": return FieldIdentity.Army(v,id) != null;
                case "squadron": return FieldIdentity.Squadron(v,id) != null;
                case "unit":
                    if (v.Military?.OwnArmies == null || v.Military.OwnSquadrons == null) return false;
                    return v.Military.OwnArmies.Where(a=>a != null && a.OwnerEmpireIndex == row.OwnerEmpireIndex && a.Units != null)
                        .SelectMany(a=>a.Units).Concat(v.Military.OwnSquadrons.Where(s=>s != null && s.OwnerEmpireIndex ==
                            row.OwnerEmpireIndex && s.OwnRosterVerified == true && s.Units != null).SelectMany(s=>s.Units))
                        .Count(u=>u != null && u.UnitGuid == id) == 1;
                case "religion":
                    return row.ReligionIndex >= 0 && v.Religion?.StateReligionIndex == row.ReligionIndex &&
                        v.Religion.KnownReligions?.Count(r=>r != null && r.ReligionIndex == row.ReligionIndex &&
                            r.LeaderEmpireIndex == row.OwnerEmpireIndex) == 1;
                default: return false;
            }
        }

        public static bool Scoped(EmpireCompleteHumanView view)
        {
            var rows = view?.RenameChoices;
            return rows != null && rows.All(row=>Owned(view,row)) &&
                rows.Select(row=>row.EntityGuid).Distinct().Count() == rows.Count &&
                rows.Count(row=>row.Kind == "religion") <= 1;
        }

        public static bool CanRenameKind(EmpireCompleteHumanView view, string kind)
        {
            if (view == null || string.IsNullOrEmpty(kind)) return false;
            var unavailable = view.UnavailableSections;
            if (unavailable == null || unavailable.Count == 0) return true;
            if (unavailable.Contains("Domain1.Meta") || unavailable.Contains("Map.ViewerIdentity"))
                return false;
            switch (kind)
            {
                case "city": return !unavailable.Contains("Domain4.Settlements");
                case "army":
                case "squadron":
                case "unit": return !unavailable.Contains("Domain9.Military");
                case "religion": return !unavailable.Contains("Domain7.Religion");
                default: return false;
            }
        }

        public static EntityRenameChoiceDto Find(EmpireCompleteHumanView view, string kind, string id)
        {
            if (view == null || !CanRenameKind(view, kind) || !Scoped(view)) return null;
            return view.RenameChoices.SingleOrDefault(c=>c.Kind == kind && Id(c.EntityGuid) == id);
        }

        public static bool Bound(EmpireCompleteHumanView view, IDictionary<string,string> p)
        {
            return p != null && p.Count == 5 && p.TryGetValue("kind",out var kind) &&
                p.TryGetValue("entityGuid",out var id) && p.TryGetValue("name",out var text) &&
                text != null && Input(text) == text && p.TryGetValue("confirm",out var confirm) && confirm == "true" &&
                p.TryGetValue(Field,out var expected) && !string.IsNullOrEmpty(expected) &&
                Identity(Find(view,kind,id)) == expected;
        }
    }
}
