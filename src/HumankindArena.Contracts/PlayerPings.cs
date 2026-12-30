using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class PlayerPingDto
    {
        public string Reference {get;set;}
        public string Content {get;set;}
        public int? SourceEmpireIndex {get;set;}
        public int? TileIndex {get;set;}
    }

    public sealed class PlayerPingsDto
    {
        public string GameId {get;set;}
        public string LoadId {get;set;}
        public int? Turn {get;set;}
        public int? Frame {get;set;}
        public int? ViewerEmpireIndex {get;set;}
        public List<string> Contents {get;set;}
        public List<string> TargetFilters {get;set;}
        public List<PlayerPingDto> Items {get;set;}
    }

    public sealed partial class MapVisionState
    {
        /// <summary>Visible map messages and native menu labels. Null when unavailable.</summary>
        public PlayerPingsDto MapPings {get;set;}
    }
}
