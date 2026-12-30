using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class ManualChapterSummaryDto
    {
        public string TopicId { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public int Tier { get; set; }
        public string Title { get; set; } = string.Empty;
        public string RecommendedContext { get; set; } = string.Empty;
        public int CharCount { get; set; }
        public int EstimatedTokens { get; set; }
    }

    public sealed class ManualChapterDto
    {
        public ManualChapterSummaryDto Summary { get; set; } = new ManualChapterSummaryDto();
        public string MarkdownContent { get; set; } = string.Empty;
    }

    public sealed class PromptTokenBreakdownDto
    {
        public int EmpireIndex { get; set; }
        public int Turn { get; set; }
        public int Layer1CharterTokens { get; set; }
        public int Layer2StateAndFeedTokens { get; set; }
        public int Layer3DiplomacyAndNotesTokens { get; set; }
        public int Layer4MemoryAndActionsTokens { get; set; }
        public int TotalChars { get; set; }
        public int TotalEstimatedTokens { get; set; }
        public List<string> RecommendedTier2Topics { get; set; } = new List<string>();
    }
}
