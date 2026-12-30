using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.5 (Wave C) shared offline fixtures for the V065 regression suites (#218+).
/// Every builder is a deterministic in-memory DTO factory: no game engine, no Bridge plugin loading,
/// no network and no run-directory writes (the only disk IO is the explicit telemetry temp directory,
/// always cleaned up by the caller). Helpers mirror the real player-visible ranges: unknown scalars stay
/// -1 / empty / false so fail-closed rendering is exercised with realistic data.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static string V065RepoRoot => TestProjectRoot;

    /// <summary>Raw source text of one repo-relative file (e.g. "src/HumankindLLMBridge/SandboxAccess.cs").</summary>
    private static string V065Source(string relativePath) =>
        File.ReadAllText(Path.Combine(V065RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Comment-stripped product source: only executable references remain (documentation is ignored).</summary>
    private static string V065Code(string relativePath) => StripCSharpComments(V065Source(relativePath));

    private static bool V065FileExists(string relativePath) =>
        File.Exists(Path.Combine(V065RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static int V065LineCount(string relativePath) =>
        File.ReadAllLines(Path.Combine(V065RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar))).Length;

    private static string V065Prompt(EmpireCompleteHumanView view) =>
        TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(V065RepoRoot, "manuals")), matchMaxTurns: 600).PromptMarkdown;

    private static string V065Panel(EmpireCompleteHumanView view, string tab, string? targetId = null) =>
        EnginePanelInspector.InspectPanel(view, tab, targetId);

    /// <summary>All non-generated product C# files under the given repo-relative roots (Tests optionally excluded).</summary>
    private static List<string> V065SourceFiles(IEnumerable<string> relativeRoots, bool excludeTests)
        => Batch2SourceFiles(relativeRoots, excludeTests);

    // =============================================================================================
    // Siege
    // =============================================================================================

    /// <summary>
    /// v0.6.5 canonical siege row: participant fields always populated so a leaked third-party field is
    /// caught (not accidentally green). MilitiaMaximumSize (size) is deliberately different from
    /// MilitiaFatigueMax (fatigue cap) so the two quantities can never be swapped unnoticed.
    /// </summary>
    private static SiegeSummaryDto V065MakeSiege(string viewerRole, bool includeNewFields = true) => new()
    {
        SiegeGuid = 4400UL,
        BattleGuid = includeNewFields ? 770042UL : 0UL,
        ViewerBattleSlot = includeNewFields ? 0 : -1,
        SettlementGuid = 791UL,
        SettlementName = "Babylon",
        SiegeState = "Assault",
        TileIndex = 15 * 76 + 20,
        Column = 20,
        Row = 15,
        BesiegerEmpireIndex = 0,
        DefenderEmpireIndex = 1,
        OriginalOwnerEmpireIndex = 1,
        ViewerRole = viewerRole,
        SettlementFortification = 55f,
        SiegeWorksStock = 40f,
        SiegeWorksNet = 5f,
        SiegeWorksMax = 100f,
        CanLaunchSortie = true,
        CanLaunchAssault = true,
        WaitingForBesiegerFirstAction = false,
        SiegeEngineFailureFlags = "CoastalSiege",
        MilitiaDefinitionName = "Militia_Babylon",
        MilitiaLocalizedName = "Babylon Militia",
        CurrentMilitiaCount = 4,
        MilitiaUnitsCount = 4,
        MilitiaFatigueStock = 6f,
        MilitiaFatigueNet = -1f,
        // v0.6.5: fatigue CAP (engine constant 100); the militia SIZE lives in MilitiaMaximumSize below.
        MilitiaFatigueMax = includeNewFields ? 100f : 8f,
        MilitiaMaximumSize = includeNewFields ? 5 : -1,
        BesiegersCombatStrength = 120f,
        DefendersCombatStrength = 80f,
        FortificationImprovementDefinitionName = "Improvement_Walls",
        FortificationLocalizedName = "Stone Walls",
        IsVisibleToViewer = true,
        BesiegerArmyGuid = 501UL,
        MainBesiegerEmpireIndex = 0,
        SiegeEnginesCount = 4,
        BesiegingArmyGuids = new List<ulong> { 501UL },
        DefendingArmyGuids = new List<ulong> { 601UL },
        SiegeDataSource = includeNewFields ? "Merged" : string.Empty,
        SiegeDataStale = false
    };

    /// <summary>Base era-1 view whose own City (guid 791) is under the supplied siege.</summary>
    private static EmpireCompleteHumanView V065SiegeView(SiegeSummaryDto siege, int viewerEmpireIndex = 0)
    {
        var view = Batch2BaseView(viewerEmpireIndex);
        view.Settlements[0].ActiveSiege = siege;
        view.Military.ActiveSieges = new List<SiegeSummaryDto> { siege };
        return view;
    }

    // =============================================================================================
    // Military
    // =============================================================================================

    private static ArmyCompleteState V065MakeArmy(
        ulong armyGuid,
        int ownerEmpireIndex,
        int column,
        int row,
        float healthRatio = 1f,
        int unitCount = 1,
        string name = "")
    {
        var army = new ArmyCompleteState
        {
            ArmyGuid = armyGuid,
            OwnerEmpireIndex = ownerEmpireIndex,
            Name = name.Length > 0 ? name : $"Army{armyGuid}",
            Column = column,
            Row = row,
            TileIndex = row * 76 + column,
            TerritoryIndex = 3,
            MovementSpeed = 4f,
            CombatStrength = 20f,
            HealthRatio = healthRatio,
            UnitsTotalCount = unitCount
        };
        var units = new List<UnitCompleteState>();
        for (int i = 0; i < unitCount; i++)
        {
            units.Add(new UnitCompleteState
            {
                UnitGuid = armyGuid * 10UL + (ulong)i,
                DefinitionName = $"Unit_Era1_{i}",
                LocalizedName = $"Unit {i}",
                CombatStrength = 15f,
                HealthRatio = healthRatio,
                MovementRatio = 1f
            });
        }
        army.Units = units;
        return army;
    }

    private static MajorDiplomaticRelationDto V065MakeRelation(int otherEmpireIndex, bool atWar)
    {
        return new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = otherEmpireIndex,
            OtherEmpireName = $"Empire{otherEmpireIndex}",
            OtherEraIndex = 1,
            OtherIsAlive = true,
            DiplomaticState = atWar ? "War" : "Peace",
            IsAtWar = atWar,
            WarStartingTurn = atWar ? 10 : -1,
            MyWarSupport = 60f,
            TheirWarSupport = 45f,
            WarSupportMaximum = 100f,
            WarSupportDeltaOverTime = -1.5f,
            WarSupportDeltaInstant = -3f,
            MyCurrentWarScore = 120f,
            TheirCurrentWarScore = 80f,
            AvailableActions = new List<DiplomaticActionOptionDto>()
        };
    }

    /// <summary>View with a single own army (guid 501 @ 21,15) and one visible foreign army.</summary>
    private static EmpireCompleteHumanView V065BattleView(int viewerEmpireIndex = 0)
    {
        var view = Batch2BaseView(viewerEmpireIndex);
        view.Military.OwnArmies.Clear();
        view.Military.VisibleForeignArmies.Clear();
        view.Military.ActiveBattles.Clear();
        view.Military.OwnArmies.Add(V065MakeArmy(501UL, viewerEmpireIndex, 21, 15, name: "OwnArmy"));
        view.Military.OwnArmyCount = 1;
        return view;
    }

    private static ArmyCompleteState V065AddForeignArmy(
        EmpireCompleteHumanView view,
        ulong guid,
        int ownerEmpireIndex,
        int column,
        int row,
        string domain = "Land",
        bool atWar = true,
        bool onWater = false)
    {
        var army = V065MakeArmy(guid, ownerEmpireIndex, column, row, name: $"Foreign{guid}");
        army.Domain = domain;
        army.IsOnWater = onWater;
        army.IsAtWarWithViewer = atWar;
        army.MinDistanceToOwnArmy = 1;
        view.Military.VisibleForeignArmies.Add(army);
        view.Military.VisibleForeignArmyCount = view.Military.VisibleForeignArmies.Count;
        return army;
    }

    // =============================================================================================
    // Wonders
    // =============================================================================================

    private static ArtificialWonderDto V065MakeWonder(
        string definitionName,
        bool claimableNow,
        bool sitesKnown = false,
        int siteCount = -1,
        int cityCount = -1)
    {
        return new ArtificialWonderDto
        {
            DefinitionName = definitionName,
            LocalizedName = definitionName,
            EraIndex = 3,
            Status = claimableNow ? "Unclaimed" : "Built",
            ClaimerEmpireIndex = claimableNow ? -1 : 0,
            ClaimedByEmpireIndex = claimableNow ? -1 : 0,
            CurrentEmpireIndex = 0,
            EraAtWhichItWasClaimed = claimableNow ? -1 : 1,
            FameOnFirstCompletion = 250f,
            EngineProductionCost = 1200f,
            IsEngineProductionCostExact = true,
            ProductionCostSource = "EngineDefCost",
            CanClaimNow = claimableNow,
            CanPlaceNow = false,
            ValidPlacementSitesKnown = sitesKnown,
            ValidPlacementSiteCount = siteCount>=0 ? siteCount : null,
            ValidPlacementCityCount = cityCount>=0 ? cityCount : null,
            TerrainRequirementSummary = "Land; not Ocean"
        };
    }

    // =============================================================================================
    // Misc
    // =============================================================================================

    private static string V065Json(object value) => JsonSerializer.Serialize(value);

    /// <summary>Reads all lines of a JSONL file and proves every line is independently valid JSON.</summary>
    private static List<JsonElement> V065ReadJsonl(string path)
    {
        var rows = new List<JsonElement>();
        foreach (string line in File.ReadAllLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            rows.Add(doc.RootElement.Clone());
        }
        return rows;
    }

    private static void V065DeleteDirectoryBestEffort(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Best effort only: a locked temp file must never fail the test.
        }
    }
}
