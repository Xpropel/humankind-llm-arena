using System;

namespace HumankindArena.PlayerScope
{
    public static class SessionOptionVisibility
    {
        // Authenticate the group against the native in-game window before looking up a value.
        public static bool IsGameplayGroup(string group, string difficulty, string pace)
            => !string.IsNullOrEmpty(group) && (group == difficulty || group == pace);

        public static bool IsVisibleSetting(string key, string definition, string seed, bool hasMapper,
            bool shown, bool freeText)
            => !string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(seed) &&
                !string.Equals(key, seed, StringComparison.OrdinalIgnoreCase) && key == definition &&
                hasMapper && shown && !freeText;
    }
}
