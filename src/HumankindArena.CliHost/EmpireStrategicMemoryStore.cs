using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public sealed class EmpireStrategicNotebookDto
{
    public int EmpireIndex { get; set; } = -1;
    public string GameId { get; set; } = string.Empty;
    public string LoadId { get; set; } = string.Empty;
    public int LastUpdatedTurn { get; set; }
    public List<FinalToolObservation>? FinalBatch { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? FinalBatchBinding { get; set; }
    public int? ShortenedPinTurn { get; set; }
    public int? ShortenedChronicleTurn { get; set; }
    public string GrandStrategyAndEraPlan { get; set; } = string.Empty;
    public string CityAndEconomyPlan { get; set; } = string.Empty;
    public string ResearchSocietyAndReligionPlan { get; set; } = string.Empty;
    public string DiplomacyAndMilitaryLedger { get; set; } = string.Empty;
    public List<string> PinnedMilestones { get; set; } = new();
    public List<string> TurnChronicle { get; set; } = new();
    // Preserve note boundaries for the turn still being edited. Older entries can contain
    // punctuation identical to the display separators. Never split the player's prose.
    public int? FragmentTurn { get; set; }
    public List<string> CurrentTurnFragments { get; set; } = new();
}

/// <summary>
/// Persists a rich, soft-capped (~2,000 chars/section), multi-section cross-turn strategic memory
/// notebook on local disk for each LLM empire (runs/&lt;run_id&gt;/memory/empire_{i}_memory.json &amp; .md).
/// Supports partial section updates (omitted sections are never overwritten), permanent pinned
/// milestones, soft-limit condensation hints so L4 stays bounded over 200 turns, and intelligent
/// same-turn deduplication/merging between save_notes.note and end_turn.summary.
/// </summary>
public static class EmpireStrategicMemoryStore
{
    public const int SoftSectionCharLimit = 2000;
    public const int HardSectionCharCeiling = 3200;
    public const int HardChronicleEntryCharCeiling = 2400;
    public const int MaxChronicleEntriesInPrompt = 25;
    public const int MaxChronicleEntriesStored = 250;
    public const int MaxPinnedMilestones = 40;
    public const int MaxPinEntryChars = 280;

    private static readonly object FileLock = new();
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadJson = new() { PropertyNameCaseInsensitive = true };

    // The pause observes only the closing receipt fields. Authored notes, settings
    // and provider data are outside this digest. Never seed or rewrite a notebook.
    private sealed record PendingBatch(int EmpireIndex,string? GameId,string? LoadId,int LastUpdatedTurn,
        List<FinalToolObservation>? FinalBatch,string? FinalBatchBinding);

    public static string FinalBatchCheckpoint(string directory,string game,string load,int turn,int frame,IEnumerable<int> seats)
    {
        if(string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
           turn<=0 || frame<0)throw new InvalidDataException("Unbound checkpoint.");
        var roster=seats.Order().ToArray();
        if(roster.Length==0 || roster[0]<0 || roster.Distinct().Count()!=roster.Length)
            throw new InvalidDataException("Ambiguous checkpoint seats.");
        lock(FileLock){
            string dir=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string? Read(int seat){
                string path=GetJsonPath(dir,seat);
                PendingBatch? pending;
                try{
                    string folder=Path.Combine(dir,"memory");
                    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                        throw new InvalidDataException("Redirected run directory.");
                    // Only an absent directory entry means no notebook. A failed
                    // enumeration or an entry lost while reading invalidates the pause.
                    if(!Directory.EnumerateFileSystemEntries(dir,"memory",SearchOption.TopDirectoryOnly).Any())return null;
                    if((File.GetAttributes(folder)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                        throw new InvalidDataException("Invalid notebook directory.");
                    if(!Directory.EnumerateFileSystemEntries(folder,Path.GetFileName(path),SearchOption.TopDirectoryOnly).Any())return null;
                    if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                        throw new InvalidDataException("Invalid checkpoint entry.");
                    using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    long size=input.Length;
                    pending=JsonSerializer.Deserialize<PendingBatch>(input,ReadJson);
                    if(size!=input.Length || input.Position!=size || pending==null)
                        throw new InvalidDataException("Incomplete checkpoint.");
                }
                catch(JsonException){throw new InvalidDataException("Invalid checkpoint receipt.");}
                catch(FileNotFoundException){throw new InvalidDataException("Checkpoint entry disappeared.");}
                catch(DirectoryNotFoundException){throw new InvalidDataException("Checkpoint directory disappeared.");}
                if(pending.FinalBatch is not {Count:>0} || pending.LastUpdatedTurn<turn-1)return null;
                var local=new EmpireStrategicNotebookDto{EmpireIndex=pending.EmpireIndex,GameId=pending.GameId??"",
                    LoadId=pending.LoadId??"",LastUpdatedTurn=pending.LastUpdatedTurn,FinalBatch=pending.FinalBatch,
                    FinalBatchBinding=pending.FinalBatchBinding};
                FinalBatchScope.Check(local,dir,new TurnMetaAndVictoryState{GameId=game,LoadId=load,
                    EmpireIndex=seat,Turn=turn,SandboxFrame=frame},forDisplay:true);
                if(local.FinalBatch==null || local.FinalBatchBinding==null)
                    throw new InvalidDataException("Closing receipt scope mismatch.");
                return local.FinalBatchBinding;
            }
            var seals=roster.Select(seat=>new{Seat=seat,Binding=Read(seat)}).ToArray();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(seals)));
        }
    }

    public static EmpireStrategicNotebookDto LoadOrSeed(string? runDirectory, EmpireCompleteHumanView view)
    {
        lock (FileLock)
        {
            return LoadOrSeedUnlocked(runDirectory, view, persistSeed: true);
        }
    }

    public static EmpireStrategicNotebookDto UpdateNotebook(
        string? runDirectory,
        EmpireCompleteHumanView view,
        int turn,
        string? grandStrategy = null,
        string? cityAndEconomyPlan = null,
        string? researchSocietyAndReligionPlan = null,
        string? diplomacyAndMilitaryLedger = null,
        string? pinMilestone = null,
        string? turnNote = null,
        bool isEndTurnSummary = false)
        => UpdateNotebookWithDiagnostics(
            runDirectory, view, turn, grandStrategy, cityAndEconomyPlan,
            researchSocietyAndReligionPlan, diplomacyAndMilitaryLedger,
            pinMilestone, turnNote, isEndTurnSummary).Notebook;

    public static (EmpireStrategicNotebookDto Notebook, List<string> SoftLimitWarnings) UpdateNotebookWithDiagnostics(
        string? runDirectory,
        EmpireCompleteHumanView view,
        int turn,
        string? grandStrategy = null,
        string? cityAndEconomyPlan = null,
        string? researchSocietyAndReligionPlan = null,
        string? diplomacyAndMilitaryLedger = null,
        string? pinMilestone = null,
        string? turnNote = null,
        bool isEndTurnSummary = false,
        IReadOnlyList<FinalToolObservation>? finalBatch = null)
    {
        var warnings = new List<string>();
        lock (FileLock)
        {
            var nb = LoadOrSeedUnlocked(runDirectory, view);
            FinalBatchScope.Record(nb,runDirectory,view.Meta,turn,isEndTurnSummary,finalBatch);

            if (!string.IsNullOrWhiteSpace(grandStrategy))
                nb.GrandStrategyAndEraPlan = ApplySoftAndHardLimit("strategy", grandStrategy, warnings);

            if (!string.IsNullOrWhiteSpace(cityAndEconomyPlan))
                nb.CityAndEconomyPlan = ApplySoftAndHardLimit("cityPlan", cityAndEconomyPlan, warnings);

            if (!string.IsNullOrWhiteSpace(researchSocietyAndReligionPlan))
                nb.ResearchSocietyAndReligionPlan = ApplySoftAndHardLimit("techAndSociety", researchSocietyAndReligionPlan, warnings);

            if (!string.IsNullOrWhiteSpace(diplomacyAndMilitaryLedger))
                nb.DiplomacyAndMilitaryLedger = ApplySoftAndHardLimit("diplomacy", diplomacyAndMilitaryLedger, warnings);

            if (!string.IsNullOrWhiteSpace(pinMilestone))
            {
                string normalizedPin = NormalizeSingleLineEntry(pinMilestone);
                if (normalizedPin.Length > 0)
                {
                    string cleanPin = $"[T{turn}] {TruncateWithEllipsis(normalizedPin, MaxPinEntryChars)}";
                    if (normalizedPin.Length > MaxPinEntryChars)
                    {
                        nb.ShortenedPinTurn=turn;
                        warnings.Add($"The pinned milestone was shortened to {MaxPinEntryChars} characters.");
                    }
                    if (!nb.PinnedMilestones.Any(p => string.Equals(p, cleanPin, StringComparison.Ordinal)))
                    {
                        nb.PinnedMilestones.Add(cleanPin);
                        if (nb.PinnedMilestones.Count > MaxPinnedMilestones)
                            nb.PinnedMilestones.RemoveRange(0, nb.PinnedMilestones.Count - MaxPinnedMilestones);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(turnNote))
            {
                UpsertDeduplicatedTurnChronicle(nb, turn, turnNote.Trim(), isEndTurnSummary);
            }

            if (!string.IsNullOrWhiteSpace(runDirectory))
            {
                SaveInternalLocked(runDirectory, nb);
            }

            return (nb, warnings);
        }
    }

    public static string RenderForPrompt(EmpireStrategicNotebookDto nb, PromptBudgetPolicy? policy) =>
        policy?.IsHighCapacity == true
            ? StrategicNotebookPromptRenderer.RenderForPrompt(nb, PromptVerbosity.Full, policy)
            : RenderForPrompt(nb);

    public static string RenderForPrompt(EmpireStrategicNotebookDto nb)
    {
        var sb = new StringBuilder(6144);
        sb.AppendLine("<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->");
        sb.AppendLine($"## [L4] Persistent Cross-Turn Strategic Memory Notebook (`save_notes` — Last Updated Turn `{nb.LastUpdatedTurn}`)");
        sb.AppendLine($"- _Soft target: `~{SoftSectionCharLimit}` chars per section (omitted fields stay intact). Same-turn `save_notes.note` and `end_turn.summary` automatically merge into a single deduplicated `[T{{turn}}]` chronicle entry._");
        sb.AppendLine();

        AppendSection(sb, "[L4.1] Grand Strategy, Fame Roadmap & Era Transition Plan (`strategy`)",
            nb.GrandStrategyAndEraPlan,
            "*(Empty — call `save_notes(strategy=...)` to record your multi-era Fame & Culture roadmap.)*");

        AppendSection(sb, "[L4.2] City Specialization, Expansion, Queue & Economy Plan (`cityPlan`)",
            nb.CityAndEconomyPlan,
            "*(Empty — call `save_notes(cityPlan=...)` to track per-city roles, planned Outposts/City upgrades/territory attachments, and multi-turn builds.)*");

        AppendSection(sb, "[L4.3] Research, Civics/Ideology & Religion Roadmap (`techAndSociety`)",
            nb.ResearchSocietyAndReligionPlan,
            "*(Empty — call `save_notes(techAndSociety=...)` to track target technology branches, civic choices, and religious tenets.)*");

        AppendSection(sb, "[L4.4] Per-Empire Diplomatic Promises, Grievances, Trade & Military Plan (`diplomacy`)",
            nb.DiplomacyAndMilitaryLedger,
            "*(Empty — call `save_notes(diplomacy=...)` to track treaties, promises, threats, war plans, and army assignments.)*");

        sb.AppendLine($"### [L4.5] Permanent Pinned Strategic Milestones (`pinMilestone` — `{nb.PinnedMilestones.Count}/{MaxPinnedMilestones}` pinned; FIFO rolling cap: adding a new pin at `{MaxPinnedMilestones}/{MaxPinnedMilestones}` automatically evicts the oldest entry)");
        if (nb.PinnedMilestones.Count == 0)
        {
            sb.AppendLine("- *(Empty — pass `pinMilestone=...` in `save_notes` to pin durable multi-era commitments or key coordinates.)*");
        }
        else
        {
            foreach (var pin in nb.PinnedMilestones)
                sb.AppendLine($"- {pin}");
        }
        sb.AppendLine();

        sb.AppendLine($"### [L4.6] Rolling Cross-Turn Decision Chronicle (Last {Math.Min(MaxChronicleEntriesInPrompt, Math.Max(1, nb.TurnChronicle.Count))} of {nb.TurnChronicle.Count} Turn Entries)");
        if (nb.TurnChronicle.Count == 0)
        {
            sb.AppendLine("- *(No prior turn chronicle entries yet.)*");
        }
        else
        {
            foreach (var entry in nb.TurnChronicle.TakeLast(MaxChronicleEntriesInPrompt))
                sb.AppendLine($"- {entry}");
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendSection(StringBuilder sb, string heading, string content, string emptyPlaceholder)
    {
        int len = content != null ? content.Length : 0;
        string sizeBadge = len > SoftSectionCharLimit
            ? $" [`{len}/{SoftSectionCharLimit}` chars — OVER SOFT LIMIT, condense completed items next update]"
            : (len > 0 ? $" [`{len}/{SoftSectionCharLimit}` chars]" : "");
        sb.AppendLine($"### {heading}{sizeBadge}");
        sb.AppendLine(string.IsNullOrWhiteSpace(content) ? $"- {emptyPlaceholder}" : content);
        sb.AppendLine();
    }

    private static string ApplySoftAndHardLimit(string sectionName, string raw, List<string> warnings)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length > HardSectionCharCeiling)
        {
            warnings.Add($"Section `{sectionName}` (`{trimmed.Length}` chars) exceeded hard ceiling `{HardSectionCharCeiling}` and was truncated; please condense older completed items.");
            return TruncateWithEllipsis(trimmed, HardSectionCharCeiling);
        }
        if (trimmed.Length > SoftSectionCharLimit)
        {
            warnings.Add($"Section `{sectionName}` is `{trimmed.Length}/{SoftSectionCharLimit}` chars (above soft limit); consider condensing completed milestones on your next update.");
        }
        return trimmed;
    }

    /// <summary>
    /// Ensures at most ONE `[T{turn}]` entry exists per turn, intelligently deduplicating or merging
    /// `save_notes.note` and `end_turn.summary` when both are invoked on the same turn.
    /// </summary>
    public static void UpsertDeduplicatedTurnChronicle(
        EmpireStrategicNotebookDto nb,
        int turn,
        string rawNote,
        bool isEndTurnSummary)
    {
        string tag = $"[T{turn}]";
        string body = StripLeadingTurnPrefix(NormalizeSingleLineEntry(rawNote), turn);
        if (string.IsNullOrWhiteSpace(body))
            return;

        int existingIdx = -1;
        for (int i = nb.TurnChronicle.Count - 1; i >= Math.Max(0, nb.TurnChronicle.Count - 4); i--)
        {
            if (nb.TurnChronicle[i].StartsWith(tag + " ", StringComparison.OrdinalIgnoreCase) ||
                nb.TurnChronicle[i].Equals(tag, StringComparison.OrdinalIgnoreCase))
            {
                existingIdx = i;
                break;
            }
        }

        if (existingIdx < 0)
        {
            nb.FragmentTurn=turn;
            nb.CurrentTurnFragments=[body];
            string entry=$"{tag} {body}";
            if(entry.Length>HardChronicleEntryCharCeiling)nb.ShortenedChronicleTurn=turn;
            nb.TurnChronicle.Add(TruncateWithEllipsis(entry, HardChronicleEntryCharCeiling));
            if (nb.TurnChronicle.Count > MaxChronicleEntriesStored)
                nb.TurnChronicle.RemoveRange(0, nb.TurnChronicle.Count - MaxChronicleEntriesStored);
            return;
        }

        string existingBody = StripLeadingTurnPrefix(NormalizeSingleLineEntry(nb.TurnChronicle[existingIdx]), turn);
        if (nb.FragmentTurn!=turn || nb.CurrentTurnFragments is not {Count:>0})
        {
            nb.FragmentTurn=turn;
            nb.CurrentTurnFragments=[existingBody];
        }
        if (nb.CurrentTurnFragments.Contains(body,StringComparer.Ordinal))return;
        nb.CurrentTurnFragments.Add(body);
        string separator=isEndTurnSummary ? " | Summary: " : "; ";
        string updated=$"{tag} {existingBody}{separator}{body}";
        if(updated.Length>HardChronicleEntryCharCeiling)nb.ShortenedChronicleTurn=turn;
        nb.TurnChronicle[existingIdx]=TruncateWithEllipsis(updated, HardChronicleEntryCharCeiling);
    }

    private static string NormalizeSingleLineEntry(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = raw.Trim();
        if (s.IndexOfAny(new[] { '\r', '\n' }) < 0) return s;
        var sb = new StringBuilder(s.Length);
        bool prevBreak = false;
        foreach (char c in s)
        {
            if (c == '\r' || c == '\n')
            {
                if (!prevBreak)
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                        sb.Append(' ');
                    prevBreak = true;
                }
            }
            else
            {
                if (prevBreak && c == ' ') continue;
                prevBreak = false;
                sb.Append(c);
            }
        }
        return sb.ToString().Trim();
    }

    private static string StripLeadingTurnPrefix(string text, int turn)
    {
        string t = text.Trim();
        string bracketTag = $"[T{turn}]";
        while (t.StartsWith(bracketTag, StringComparison.OrdinalIgnoreCase))
            t = t[bracketTag.Length..].TrimStart(' ', ':');

        string colonTag = $"T{turn}:";
        if (t.StartsWith(colonTag, StringComparison.OrdinalIgnoreCase))
            t = t[colonTag.Length..].TrimStart();

        return t;
    }

    private static string TruncateWithEllipsis(string s, int maxChars)
    {
        if (s.Length <= maxChars) return s;
        int cut = Math.Max(0, maxChars - 3);
        if (cut > 0 && char.IsHighSurrogate(s[cut - 1]))
            cut--;
        return s[..cut].TrimEnd() + "...";
    }

    internal static EmpireStrategicNotebookDto ReadForPanel(string? runDirectory,EmpireCompleteHumanView view)
    {
        lock(FileLock)return LoadOrSeedUnlocked(runDirectory,view,forPanel:true);
    }

    private static EmpireStrategicNotebookDto LoadOrSeedUnlocked(string? runDirectory, EmpireCompleteHumanView view, bool persistSeed = false, bool forPanel = false)
    {
        int empIdx = view.Meta.EmpireIndex;
        string gameId = view.Meta.GameId ?? string.Empty;
        if (empIdx < 0) throw new InvalidDataException("Cannot load notes for an unknown player.");
        if (!string.IsNullOrWhiteSpace(runDirectory))
        {
            string jsonPath = GetJsonPath(runDirectory, empIdx);
            if (File.Exists(jsonPath))
            {
                var loaded = JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(
                    File.ReadAllText(jsonPath, Encoding.UTF8), ReadJson);
                if (loaded == null || loaded.EmpireIndex != empIdx ||
                    (gameId.Length > 0 && loaded.LastUpdatedTurn > view.Meta.Turn) ||
                    !MatchesGame(loaded, gameId, view.Meta.LoadId, runDirectory))
                    throw new InvalidDataException($"Notebook scope mismatch for E{empIdx}. Existing notes were left untouched.");
                FinalBatchScope.Check(loaded,runDirectory,view.Meta,forDisplay:persistSeed || forPanel);
                loaded.GameId = gameId;
                loaded.LoadId = view.Meta.LoadId ?? string.Empty;
                return loaded;
            }
        }

        var pad = view.MemoryScratchpad;
        if (pad?.EmpireIndex != empIdx || pad.UpdatedTurn > view.Meta.Turn) pad = null;
        var seeded = SeedFromBridgeScratchpad(empIdx, view.Meta.Turn, pad);
        seeded.GameId = gameId;
        seeded.LoadId = view.Meta.LoadId ?? string.Empty;
        if (persistSeed && !string.IsNullOrWhiteSpace(runDirectory))
            SaveInternalLocked(runDirectory, seeded);
        return seeded;
    }

    // A legacy notebook without a load id can only be migrated by the manifest
    // of the current load. No fallback across two branches of the same save.
    private static bool MatchesGame(EmpireStrategicNotebookDto notebook,string gameId,string? loadId,string runDirectory)
    {
        if(!string.IsNullOrEmpty(notebook.GameId) && notebook.GameId!=gameId)return false;
        if(!string.IsNullOrEmpty(notebook.LoadId) && notebook.LoadId!=loadId)return false;
        bool needsGame=string.IsNullOrEmpty(notebook.GameId) && !string.IsNullOrEmpty(gameId);
        bool needsLoad=string.IsNullOrEmpty(notebook.LoadId) && !string.IsNullOrEmpty(loadId);
        if(!needsGame && !needsLoad)return true;
        string path=Path.Combine(runDirectory,"match_manifest.json");
        if(!File.Exists(path))return false;
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        using var text=new StreamReader(input,Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        using var manifest=JsonDocument.Parse(text.ReadToEnd());
        var root=manifest.RootElement;
        return root.TryGetProperty("GameId",out var original) && original.GetString()==gameId &&
            (string.IsNullOrEmpty(loadId) ||
                root.TryGetProperty("LastLoadId",out var session) && session.GetString()==loadId);
    }

    private static EmpireStrategicNotebookDto SeedFromBridgeScratchpad(int empIdx, int turn, EmpireMemoryScratchpadDto? pad)
    {
        var nb = new EmpireStrategicNotebookDto
        {
            EmpireIndex = empIdx,
            LastUpdatedTurn = pad?.UpdatedTurn > 0 ? pad.UpdatedTurn : turn,
            GrandStrategyAndEraPlan = TruncateWithEllipsis(pad?.StrategicGoals?.Trim() ?? string.Empty, HardSectionCharCeiling),
            DiplomacyAndMilitaryLedger = TruncateWithEllipsis(pad?.GrudgeAndPromiseLedger?.Trim() ?? string.Empty, HardSectionCharCeiling)
        };

        if (pad?.RecentTurnNotes != null)
        {
            foreach (var n in pad.RecentTurnNotes)
            {
                if (!string.IsNullOrWhiteSpace(n))
                {
                    string cleaned = System.Text.RegularExpressions.Regex.Replace(
                        NormalizeSingleLineEntry(n),
                        @"^\[T(\d+)\]\s*T\1\s*[:\-–]\s*",
                        "[T$1] ",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    nb.TurnChronicle.Add(TruncateWithEllipsis(cleaned, HardChronicleEntryCharCeiling));
                }
            }
        }
        return nb;
    }

    private static void SaveInternalLocked(string runDirectory, EmpireStrategicNotebookDto nb)
    {
        string memDir = Path.Combine(runDirectory, "memory");
        Directory.CreateDirectory(memDir);

        string jsonPath = GetJsonPath(runDirectory, nb.EmpireIndex);
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(nb, PrettyJson), Encoding.UTF8);

        string mdPath = Path.Combine(memDir, $"empire_{nb.EmpireIndex}_memory.md");
        File.WriteAllText(mdPath, RenderForPrompt(nb), Encoding.UTF8);
    }

    private static string GetJsonPath(string runDirectory, int empireIndex) =>
        Path.Combine(runDirectory, "memory", $"empire_{empireIndex}_memory.json");
}
