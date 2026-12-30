#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Shared by the bridge and the offline CLI tests. No engine calls, session state or writes.
    public enum NamedCatalogRead { Unknown, Vacant, Exact, Conflict }

    public static class OperatorSessionWindow
    {
        public static bool AllowF9(bool preparing, bool barrierEnabled) =>
            !preparing && !barrierEnabled;

        public static bool OnHost(bool mainThread, Func<bool> hasHost) =>
            mainThread && hasHost != null && hasHost();

        public static bool CanClaimLeave(string prior, string current, bool bound, bool saving) =>
            StillOwns(prior, current) && (!bound || !saving);

        // This is an extra check after MenuExitPolicy.CanDiscard and identity validation.
        public static bool CanCommitDiscard(bool inGame, bool? loading, bool saving) =>
            inGame && loading == false && !saving;

        public static bool CanClaimNamed(string action) =>
            !string.IsNullOrWhiteSpace(action) && action != "LeaveGameRequested" &&
            action != "LeavingToOutGame" && action != "QuitGameRequested";

        public static bool StillOwns(string expected, string action) =>
            !string.IsNullOrWhiteSpace(expected) && expected == action;

        public static bool SameNamedWorld(SessionSaveGameRequest r, string key, string currentKey,
            bool loadMatches, bool started) =>
            r != null && r.QuickSave == false && r.ExpectedTurn >= 0 &&
            !string.IsNullOrWhiteSpace(r.ExpectedLoadId) && loadMatches && started &&
            !string.IsNullOrWhiteSpace(key) && key == currentKey;

        // The caller passes the same list operation's completeness flag, never a cached selection.
        public static NamedCatalogRead Catalog(SessionSaveGameRequest r, IEnumerable<SaveDescriptorDto> rows, bool complete)
        {
            if (!complete || rows == null || r == null || r.QuickSave != false ||
                !r.ExpectedTurn.HasValue || r.ExpectedTurn.Value < 0 || !ExperimentFiles.IsNewSaveTitle(r.Title))
                return NamedCatalogRead.Unknown;
            bool found = false;
            foreach (var row in rows)
            {
                if (row == null) return NamedCatalogRead.Unknown;
                if (!string.Equals(row.Title, r.Title, StringComparison.OrdinalIgnoreCase)) continue;
                if (found || row.Title != r.Title || row.Turn != r.ExpectedTurn.Value)
                    return NamedCatalogRead.Conflict;
                found = true;
            }
            return found ? NamedCatalogRead.Exact : NamedCatalogRead.Vacant;
        }

        // The live turn binds the request immediately before SaveGame, not the later catalogue poll.
        public static bool CanSendNamed(SessionSaveGameRequest r, bool sameWorld, int? turn,
            bool? loading, string action, NamedCatalogRead catalog) =>
            sameWorld && r != null && r.QuickSave == false && r.ExpectedTurn >= 0 &&
            turn == r.ExpectedTurn && loading == false && StillOwns("SaveGameRequested", action) &&
            catalog == NamedCatalogRead.Vacant;

        public static bool CanPublishNamed(bool sameWorld, string action, NamedCatalogRead catalog) =>
            sameWorld && StillOwns("SavingNamedGame", action) && catalog == NamedCatalogRead.Exact;
    }
}
