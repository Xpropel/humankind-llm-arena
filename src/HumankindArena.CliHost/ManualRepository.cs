using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Pure-C# repository for the Two-Tier Objective Game Rules Manual (manuals/*.md).
/// Estimates token counts with a standard ~4-char English / ~1.5-char CJK heuristic.
/// </summary>
public sealed class ManualRepository
{
    public static readonly string[] CanonicalTopics =
    {
        "00_core_rules_charter",
        "01_neolithic_and_era_evolution",
        "02_settlements_districts_and_economy",
        "03_military_movement_and_combat_commander",
        "04_diplomacy_grievances_and_war_support",
        "05_technology_civics_religion_and_wonders",
        "06_action_tools_and_protocol_reference"
    };

    public string ManualsDir { get; }

    public ManualRepository(string? explicitDir = null)
    {
        ManualsDir = ResolveManualsDirectory(explicitDir);
    }

    public List<ManualChapterSummaryDto> ListChapters()
    {
        var list = new List<ManualChapterSummaryDto>();
        if (!Directory.Exists(ManualsDir))
            return list;

        var files = Directory.GetFiles(ManualsDir, "*.md").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            var fileName = Path.GetFileName(file);
            var topicId = Path.GetFileNameWithoutExtension(file);
            int tier = fileName.StartsWith("00_", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            string title = ExtractMarkdownTitle(text, topicId);
            string recommended = ResolveRecommendedContext(topicId);

            list.Add(new ManualChapterSummaryDto
            {
                TopicId = topicId,
                FileName = fileName,
                Tier = tier,
                Title = title,
                RecommendedContext = recommended,
                CharCount = text.Length,
                EstimatedTokens = EstimateTokens(text)
            });
        }

        return list;
    }

    public ManualChapterDto? ReadChapter(string topicOrPrefix)
    {
        if (string.IsNullOrWhiteSpace(topicOrPrefix) || !Directory.Exists(ManualsDir))
            return null;

        var query = topicOrPrefix.Trim();
        var chapters = ListChapters();
        var match = chapters.FirstOrDefault(c => c.TopicId.Equals(query, StringComparison.OrdinalIgnoreCase))
                    ?? chapters.FirstOrDefault(c => c.FileName.Equals(query, StringComparison.OrdinalIgnoreCase))
                    ?? chapters.FirstOrDefault(c => c.TopicId.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                    ?? chapters.FirstOrDefault(c => c.TopicId.Contains(query, StringComparison.OrdinalIgnoreCase));

        if (match == null)
            return null;

        var fullPath = Path.Combine(ManualsDir, match.FileName);
        return new ManualChapterDto
        {
            Summary = match,
            MarkdownContent = File.ReadAllText(fullPath, Encoding.UTF8)
        };
    }

    public const long CjkWeightNumerator = 21L;       // 21/30 = 0.7 tokens per CJK char
    public const long NonCjkWeightNumerator = 10L;    // 10/30 = 1/3 token per non-CJK char (3.0 c/t)
    public const long WeightDenominator = 30L;
    public const double CjkTokenWeight = 0.7;
    public const double NonCjkTokenWeight = 1.0 / 3.0;

    public static void AddTokenCounts(string? text, ref long cjkChars, ref long nonCjkChars)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (char ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
                cjkChars++;
            else
                nonCjkChars++;
        }
    }

    public static int CeilingFromCounts(long cjkChars, long nonCjkChars)
    {
        long numerator = cjkChars * CjkWeightNumerator + nonCjkChars * NonCjkWeightNumerator;
        return numerator <= 0L ? 0 : (int)((numerator + WeightDenominator - 1L) / WeightDenominator);
    }

    // Calibrated from SR-18..SR-22 empirical marginals (~3.0 c/t non-CJK, 0.7 tok/CJK char).
    // Uses exact rational integer counts so repeated non-CJK chars never drift past Math.Ceiling.
    public static double EstimateTokenWeight(string? text)
    {
        long cjk = 0L;
        long nonCjk = 0L;
        AddTokenCounts(text, ref cjk, ref nonCjk);
        return (cjk * CjkWeightNumerator + nonCjk * NonCjkWeightNumerator) / (double)WeightDenominator;
    }

    public static int EstimateTokens(string? text)
    {
        long cjk = 0L;
        long nonCjk = 0L;
        AddTokenCounts(text, ref cjk, ref nonCjk);
        return CeilingFromCounts(cjk, nonCjk);
    }

    private static string ResolveManualsDirectory(string? explicitDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
            return Path.GetFullPath(explicitDir);

        // The loaded version wins when two sets of manuals coexist.
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "manuals");
                if (Directory.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }
        }

        return Path.Combine(AppContext.BaseDirectory,"manuals");
    }

    private static string ExtractMarkdownTitle(string text, string fallback)
    {
        using var sr = new StringReader(text);
        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            if (line.StartsWith("# ", StringComparison.Ordinal))
                return line[2..].Trim();
        }
        return fallback;
    }

    private static string ResolveRecommendedContext(string topicId)
    {
        if (topicId.StartsWith("00_", StringComparison.OrdinalIgnoreCase)) return "Always Loaded (L1 System Charter)";
        if (topicId.StartsWith("01_", StringComparison.OrdinalIgnoreCase)) return "Era 0 Neolithic / Era Evolution & Affinities";
        if (topicId.StartsWith("02_", StringComparison.OrdinalIgnoreCase)) return "Outposts, Cities, Districts, Stability & Economy";
        if (topicId.StartsWith("03_", StringComparison.OrdinalIgnoreCase)) return "Military Movement, Sieges & Option A Commander Combat";
        if (topicId.StartsWith("04_", StringComparison.OrdinalIgnoreCase)) return "Diplomacy, Grievances, War Support, Trade & Minors";
        if (topicId.StartsWith("05_", StringComparison.OrdinalIgnoreCase)) return "Tech Tree, Civics, Osmosis, Religion & Wonders";
        if (topicId.StartsWith("06_", StringComparison.OrdinalIgnoreCase)) return "Full Action JSON Schema & Memory Protocol";
        return "On-Demand Reference";
    }
}
