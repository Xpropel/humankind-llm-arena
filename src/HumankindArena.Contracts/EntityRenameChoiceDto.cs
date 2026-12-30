namespace HumankindArena.Contracts
{
    public sealed class EntityRenameChoiceDto
    {
        public string Kind { get; set; }
        public ulong EntityGuid { get; set; }
        [NativeSentinel("Native invalid owner empire index sentinel (-1 = unknown/unbound).")]
        public int OwnerEmpireIndex { get; set; } = -1;
        public int? ReligionIndex { get; set; }
        // Same-seat receipt comparisons only. No public or unverified free text.
        public string UserNameHash { get; set; }
        public string EffectiveNameHash { get; set; }
    }
}
