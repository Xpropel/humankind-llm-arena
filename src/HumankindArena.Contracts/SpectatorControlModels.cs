namespace HumankindArena.Contracts
{
    public enum SpectatorVisionMode
    {
        Default = 0,
        OmniVision = 1,
        Empire = 2
    }

    public sealed class SpectatorConfigDto
    {
        public bool AllAiAutoPlay { get; set; }
        public string VisionMode { get; set; }
        public int? VisionEmpireIndex {get;set;}
        public bool HudVisible {get;set;}
    }

    public sealed class SpectatorConfigUpdateRequest
    {
        public bool? AllAiAutoPlay { get; set; }
        public string VisionMode { get; set; }
        public int? VisionEmpireIndex { get; set; }
        public bool? HudVisible { get; set; }
    }
}
