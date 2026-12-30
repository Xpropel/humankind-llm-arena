using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-33 (F17): Durable per-run Orchestrator sidecar mirroring and monotonically protecting
/// <see cref="NextFactionChoiceDto.FirstObservedPendingTurn"/> across Bridge restarts and
/// save/reload transitions on the same <c>GameId</c>. Scoped strictly to one <c>RunDirectory</c>
/// (never shared across independent matches) and never fabricates <c>PendingSinceTurn</c>.
/// </summary>
internal sealed class CultureChoiceTimelineTracker
{
    internal const string SidecarFileName = "culture_choice_timeline.json";
    private const int CurrentSchemaVersion = 1;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions WriteJson = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadJson = new() { PropertyNameCaseInsensitive = true };

    private sealed class PersistedState
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public List<Entry> Entries { get; set; } = new();
    }

    internal sealed class Entry
    {
        public string GameId { get; set; } = string.Empty;
        public int Seat { get; set; }
        public int Era { get; set; }
        public string PendingFaction { get; set; } = string.Empty;
        public int FirstObservedTurn { get; set; }
        public int LastObservedTurn { get; set; }
        public string LastLoadId { get; set; } = string.Empty;
    }

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<int, Entry> _bySeat = new();

    internal string SidecarPath => _path;

    internal CultureChoiceTimelineTracker(string runDirectory)
    {
        if (string.IsNullOrWhiteSpace(runDirectory))
            throw new ArgumentException("Run directory must be non-empty.", nameof(runDirectory));
        _path = Path.Combine(Path.GetFullPath(runDirectory), SidecarFileName);
        Restore();
    }

    private void Restore()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return;
            string raw = File.ReadAllText(_path, Utf8NoBom);
            PersistedState? state;
            try
            {
                state = JsonSerializer.Deserialize<PersistedState>(raw, ReadJson);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Malformed {SidecarFileName}: {ex.Message}", ex);
            }
            if (state == null || state.SchemaVersion != CurrentSchemaVersion || state.Entries == null)
                throw new InvalidDataException($"Invalid {SidecarFileName} schema header.");
            foreach (var row in state.Entries)
            {
                if (row == null ||
                    string.IsNullOrWhiteSpace(row.GameId) ||
                    row.Seat < 0 ||
                    row.Era < 0 || row.Era == int.MaxValue ||
                    string.IsNullOrWhiteSpace(row.PendingFaction) ||
                    row.FirstObservedTurn < 0 || row.FirstObservedTurn == int.MaxValue ||
                    row.LastObservedTurn < row.FirstObservedTurn || row.LastObservedTurn == int.MaxValue ||
                    _bySeat.ContainsKey(row.Seat))
                {
                    throw new InvalidDataException($"Corrupt or duplicate entry in {SidecarFileName}.");
                }
                _bySeat[row.Seat] = row;
            }
        }
    }

    internal int? GetFirstObservedPendingTurn(int seat)
    {
        lock (_gate)
        {
            return _bySeat.TryGetValue(seat, out var entry) ? entry.FirstObservedTurn : null;
        }
    }

    internal void Apply(EmpireCompleteHumanView? view)
    {
        var meta = view?.Meta;
        var eraState = view?.EraAndCulture;
        var choice = eraState?.NextFactionChoice;
        if (meta == null || eraState == null || choice == null) return;
        if (view!.UnavailableSections?.Contains("Domain2.EraAndCulture") == true) return;
        if (view.DiagnosticsWarnings?.Contains("CultureChoice.FrameSkew") == true) return;

        string gameId = meta.GameId ?? string.Empty;
        int seat = meta.EmpireIndex;
        int turn = meta.Turn;
        int era = eraState.CurrentEraIndex;
        if (string.IsNullOrWhiteSpace(gameId) || seat < 0 ||
            turn < 0 || turn == int.MaxValue ||
            era < 0 || era == int.MaxValue)
        {
            return;
        }

        string faction = choice.NextFactionName ?? string.Empty;
        bool isPending = choice.IsChosen &&
            choice.IsConfirmed == false &&
            !string.IsNullOrWhiteSpace(faction) &&
            string.Equals(faction, eraState.NextFactionName, StringComparison.Ordinal);

        lock (_gate)
        {
            if (!isPending)
            {
                // Clear stored observation only on a positive non-pending state; leave unobserved IsConfirmed=null intact.
                if ((!choice.IsChosen || choice.IsConfirmed == true) && _bySeat.Remove(seat))
                {
                    PersistLocked();
                }
                return;
            }

            int candidateFirst = choice.FirstObservedPendingTurn is int obs && obs >= 0 && obs <= turn
                ? obs
                : turn;
            string loadId = meta.LoadId ?? string.Empty;
            bool dirty = false;

            if (_bySeat.TryGetValue(seat, out var existing) &&
                string.Equals(existing.GameId, gameId, StringComparison.Ordinal) &&
                existing.Era == era &&
                string.Equals(existing.PendingFaction, faction, StringComparison.Ordinal) &&
                turn >= existing.LastObservedTurn)
            {
                int floorTurn = Math.Min(existing.FirstObservedTurn, candidateFirst);
                if (existing.FirstObservedTurn != floorTurn)
                {
                    existing.FirstObservedTurn = floorTurn;
                    dirty = true;
                }
                if (existing.LastObservedTurn != turn)
                {
                    existing.LastObservedTurn = turn;
                    dirty = true;
                }
                if (!string.Equals(existing.LastLoadId, loadId, StringComparison.Ordinal))
                {
                    existing.LastLoadId = loadId;
                    dirty = true;
                }
                choice.FirstObservedPendingTurn = floorTurn;
            }
            else
            {
                _bySeat[seat] = new Entry
                {
                    GameId = gameId,
                    Seat = seat,
                    Era = era,
                    PendingFaction = faction,
                    FirstObservedTurn = candidateFirst,
                    LastObservedTurn = turn,
                    LastLoadId = loadId
                };
                dirty = true;
                choice.FirstObservedPendingTurn = candidateFirst;
            }

            if (dirty) PersistLocked();
        }
    }

    private void PersistLocked()
    {
        string? dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var state = new PersistedState
        {
            SchemaVersion = CurrentSchemaVersion,
            Entries = _bySeat.Values.OrderBy(e => e.Seat).ToList()
        };
        string json = JsonSerializer.Serialize(state, WriteJson);
        string tmpPath = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, json, Utf8NoBom);
            File.Move(tmpPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
    }
}
