using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public enum RenderExecutionMode
    {
        Normal = 0,
        ZeroRender = 1,
        PureSandboxHeadless = 2
    }

    public sealed class RenderConfigDto
    {
        public string Mode { get; set; }
        public string StartupMode { get; set; }
        public int TargetFrameRate { get; set; }
        public int RenderFrameInterval { get; set; }
        public bool MuteAudio { get; set; }
        public bool AlwaysSkipVideos { get; set; }
        public bool DisableTelemetryAndCloudSync { get; set; }
        public bool NoPawnPhysics { get; set; }
        public int DisabledCameraCount { get; set; }
        public bool? WindowMinimized {get;set;}
        public string GraphicsDeviceType { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
    }

    public sealed class RenderConfigUpdateRequest
    {
        public string Mode { get; set; }
        public int? TargetFrameRate { get; set; }
        public int? RenderFrameInterval { get; set; }
        public bool? MuteAudio { get; set; }
        public bool? AlwaysSkipVideos { get; set; }
        public bool? DisableTelemetryAndCloudSync { get; set; }
    }

    public sealed class SessionStatusDto
    {
        public string RuntimeState { get; set; }
        public bool LoadingScreenVisible { get; set; }
        public string LoadingScreenTags { get; set; } = string.Empty;
        public bool SandboxStarted { get; set; }
        public int Turn { get; set; }
        public string PreparationId { get; set; } = string.Empty;
        public string PreparationState { get; set; } = string.Empty;
        // Set only when a named local preparation shut down before binding a world.
        public string AbortedPreparationId { get; set; } = string.Empty;
        [NativeSentinel("Unset preparation start turn sentinel (non-native orchestrator state, future int?; -1 = none/inactive).")]
        public int PreparationTurn { get; set; } = -1;
        [NativeSentinel("Unset preparation stop turn sentinel (non-native orchestrator state, future int?; -1 = none/inactive).")]
        public int PreparationStopTurn { get; set; } = -1;
        public bool PreparationResultHeld { get; set; }
        public string LastSessionAction { get; set; } = string.Empty;
        public string LastError { get; set; } = string.Empty;
    }

    public sealed class SaveDescriptorDto
    {
        public string Title { get; set; } = string.Empty;
        public int Turn { get; set; }
        public DateTime SavedAt { get; set; }
        public string PublisherName { get; set; } = string.Empty;
        public int PublisherFame { get; set; }
        public bool IsSoloSave { get; set; }
        public string GameSpeed { get; set; } = string.Empty;
    }

    public sealed class SessionLoadSaveRequest
    {
        public bool? RequireIdleMenu { get; set; }
        public string LocalSetupId { get; set; }
        public int? ExpectedTurn { get; set; }
        public bool? Latest { get; set; }
        public string Title { get; set; }
        public bool? EnableAllAi { get; set; }
    }

    public sealed class SessionNewGameRequest
    {
        // A verification run must never leave an active match, even if the menu changed after GET.
        public bool? RequireIdleMenu { get; set; }
        public string LocalSetupId { get; set; }
        public int? SlotCount { get; set; }
        public string WorldSize { get; set; }
        public string GameSpeed { get; set; }
        public string Difficulty { get; set; }
        public string EndGameConditions { get; set; }
        public Dictionary<string, string> ExtraGameOptions { get; set; }
        public bool? EnableAllAi { get; set; }
    }

    public sealed class SessionSaveGameRequest
    {
        public string ExpectedLoadId { get; set; }
        public int? ExpectedTurn { get; set; }
        public bool? QuickSave { get; set; }
        public string Title { get; set; }
    }

    public sealed class SessionActionResponseDto
    {
        public bool Accepted { get; set; }
        public string Message { get; set; } = string.Empty;
        public SessionStatusDto Status { get; set; }
    }

    public sealed class LobbyOptionValueDto
    {
        public string Value { get; set; } = string.Empty;
        public string Visibility { get; set; }
    }

    public sealed class LobbyOptionChoiceDto
    {
        public string Name { get; set; } = string.Empty;
        public string Current { get; set; }
        public bool IsCoreOption { get; set; }
        public List<LobbyOptionValueDto> Values { get; set; } = new List<LobbyOptionValueDto>();
    }

    public sealed class LobbyChoicesSnapshotDto
    {
        public string PluginVersion { get; set; } = string.Empty;
        public BridgeModulesDto Modules { get; set; }
        public List<LobbyOptionChoiceDto> Options { get; set; } = new List<LobbyOptionChoiceDto>();
    }
}
