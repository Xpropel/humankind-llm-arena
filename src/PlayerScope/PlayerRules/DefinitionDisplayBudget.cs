namespace HumankindArena.PlayerScope
{
    public static partial class DefinitionInspectionCodes
    {
        /// <summary>Client display budget when the request leaves <c>MaxLines</c> at -1.</summary>
        public const int DefaultMaxLines = 200;

        /// <summary>Maximum characters per emitted line (longer lines are trimmed by the formatter).</summary>
        public const int MaxLineChars = 300;

        /// <summary>Default client text display limit. This never limits the Bridge response.</summary>
        public const int MaxGroups = 6;

        /// <summary>Maximum characters of the Orchestrator's formatted tool text (overflow sets Truncated).</summary>
        public const int MaxFormattedChars = 2500;
    }
}
