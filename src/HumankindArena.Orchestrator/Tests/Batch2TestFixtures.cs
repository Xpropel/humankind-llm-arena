using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Batch 2 (P0-B) offline test fixtures shared by the Batch 2 regression suites. Everything here is a
/// deterministic in-memory DTO factory: no game engine, no Bridge plugin loading, no network, no run
/// directory writes. The helpers intentionally mirror the real player-visible value ranges (unknown
/// scalars stay -1, strings stay empty) so fail-closed rendering is exercised with realistic input.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static string Batch2RepoRoot => TestProjectRoot;

    private static ManualRepository Batch2Manuals() => new(Path.Combine(Batch2RepoRoot, "manuals"));

    /// <summary>Assembles the [L1]..[L4] prompt offline (never writes a run directory when null).</summary>
    private static string Batch2Prompt(EmpireCompleteHumanView view, IReadOnlyDictionary<string, string>? excludedTools = null)
        => TurnPromptAssembler.Assemble(view, Batch2Manuals(), matchMaxTurns: 600, excludedTools: excludedTools).PromptMarkdown;

    /// <summary>Standard symmetric viewer view (world 76x43, wrap) with the viewer index applied.</summary>
    private static EmpireCompleteHumanView Batch2BaseView(int empireIndex = 0)
    {
        var view = BuildBaseEra1View();
        view.Meta.EmpireIndex = empireIndex;
        view.Meta.EmpireName = $"Empire{empireIndex}";
        view.Meta.NumberOfMajorEmpires = 4;
        view.Meta.BridgeVersion = string.Empty;
        view.Meta.EndGame = new EndGameStatusDto();
        view.Meta.BlockedEmpireActions = new List<BlockedEmpireActionDto>();
        return view;
    }

    private static void Batch2AssertContains(string? haystack, string needle, string message)
    {
        Assert(haystack != null, message + " (null text).");
        Assert(haystack!.Contains(needle, StringComparison.Ordinal),
            message + $" Missing `{needle}`. Actual: {Batch2Truncate(haystack)}");
    }

    private static void Batch2AssertNotContains(string? haystack, string needle, string message)
    {
        Assert(haystack != null, message + " (null text).");
        Assert(!haystack!.Contains(needle, StringComparison.Ordinal),
            message + $" Unexpectedly found `{needle}`. Actual: {Batch2Truncate(haystack)}");
    }

    private static string Batch2Truncate(string? text, int max = 600)
    {
        if (string.IsNullOrEmpty(text)) return "<empty>";
        string flattened = text.Replace('\n', ' ').Replace('\r', ' ');
        return flattened.Length <= max ? flattened : flattened[..max] + "…";
    }

    private static string Batch2LineContaining(string? text, string marker)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        foreach (string line in text.Split('\n'))
        {
            if (line.Contains(marker, StringComparison.Ordinal)) return line.TrimEnd('\r');
        }
        return string.Empty;
    }

    private static string Batch2Serialize(object value) => JsonSerializer.Serialize(value);

    // =====================================================================================
    // Siege (Batch 2 full viewer-safe SiegeInfo surface)
    // =====================================================================================

    /// <summary>
    /// One siege row. Participant fields are ALWAYS populated (BattleGuid, CanLaunchAssault/Sortie,
    /// flags, army refs) so a third-party renderer that leaks them is caught, not accidentally green.
    /// </summary>
    private static SiegeSummaryDto Batch2MakeSiege(string viewerRole)
    {
        return new SiegeSummaryDto
        {
            SiegeGuid = 4400UL,
            BattleGuid = 770042UL,
            ViewerBattleSlot = 0,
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
            WaitingForBesiegerFirstAction = true,
            SiegeEngineFailureFlags = "CoastalSiege",
            MilitiaDefinitionName = "Militia_Babylon",
            MilitiaLocalizedName = "Babylon Militia",
            CurrentMilitiaCount = 3,
            MilitiaFatigueStock = 6f,
            MilitiaFatigueNet = -1f,
            MilitiaFatigueMax = 10f,
            BesiegersCombatStrength = 120f,
            DefendersCombatStrength = 80f,
            FortificationImprovementDefinitionName = "Improvement_Walls",
            FortificationLocalizedName = "Walls",
            IsVisibleToViewer = true,
            BesiegerArmyGuid = 501UL,
            MainBesiegerEmpireIndex = 0,
            MilitiaUnitsCount = 3,
            SiegeEnginesCount = 4,
            BesiegingArmyGuids = new List<ulong> { 501UL },
            DefendingArmyGuids = new List<ulong> { 601UL }
        };
    }

    // =====================================================================================
    // Wonders / Empire-wide constructions / National projects
    // =====================================================================================

    private static ArtificialWonderDto Batch2MakeWonder()
    {
        return new ArtificialWonderDto
        {
            DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
            LocalizedName = "Angkor Wat",
            EraIndex = 3,
            Status = "Available",
            ClaimerEmpireIndex = -1,
            ClaimedByEmpireIndex = -1,
            CurrentEmpireIndex = -1,
            EraAtWhichItWasClaimed = -1,
            FameOnFirstCompletion = 250f,
            FameSource = "FirstOwnerAddFame",
            EngineProductionCost = 1200f,
            IsEngineProductionCostExact = true,
            ProductionCostSource = "EngineDefCost",
            ValidPlacementSitesKnown = true,
            ValidPlacementSiteCount = 3,
            ValidPlacementCityCount = 1,
            TerrainRequirementSummary = "Land; not Ocean"
        };
    }

    private static EmpireWideConstructionDto Batch2MakeEwc(int empireIndex, bool includePrivateProgress = true)
    {
        return new EmpireWideConstructionDto
        {
            DefinitionName = "Extension_EmpireWide_SharedProject_Era2",
            LocalizedName = "Shared Project",
            ParticipationDefinitionName = "Participation_SharedProject_Era2",
            EmpireIndex = empireIndex,
            TileIndex = 15 * 76 + 22,
            Cost = 500f,
            InvestedResource = includePrivateProgress ? 250f : 0f,
            Invested = includePrivateProgress ? 250f : -1f,
            InvestedPercent = includePrivateProgress ? 0.5f : -1f,
            ProgressPercent = includePrivateProgress ? 50 : -1,
            ProductionGainPerTurn = includePrivateProgress ? 12f : -1f,
            RemainingTurns = includePrivateProgress ? -2 : -1,
            IsFrozen = includePrivateProgress,
            FailureFlags = includePrivateProgress ? "None" : string.Empty,
            Status = "InConstruction",
            ParticipatingSettlementGuids = includePrivateProgress ? new List<ulong> { 791UL } : new List<ulong>()
        };
    }

    private static NationalProjectDto Batch2MakeNationalProject()
    {
        return new NationalProjectDto
        {
            Guid = 777UL,
            Family = "NationalProject_Forest",
            EmpireIndex = 0,
            Level = 2,
            TileIndex = 15 * 76 + 20,
            IsPlacedOnTerrain = false,
            ExclusionRadius = 2,
            CurrentTileIndex = 15 * 76 + 20,
            LastCompletionTileIndex = 15 * 76 + 22,
            IterationCount = 3,
            PoolAllocationIndex = 4,
            EmpireWideConstructionPoolAllocationIndex = 5,
            DistrictGuid = 9001UL,
            IsOwnEmpire = true,
            NextProjectDefinitionName = "NationalProject_Forest_Next"
        };
    }

    // =====================================================================================
    // Legality DTOs (deposits / constructions / 13 city-admin op summaries)
    // =====================================================================================

    private static DepositDevelopmentOptionDto Batch2MakeDepositOption(
        bool ready, bool alreadyExtracted, int column, int row, string blockReason = "", string fullFlags = "",
        string recommended = "", string extractor = "Extension_Base_Luxury", string resourceLabel = "Wine")
    {
        return new DepositDevelopmentOptionDto
        {
            DepositIndex = 17,
            TileIndex = row * 76 + column,
            Column = column,
            Row = row,
            TerritoryIndex = 3,
            ResourceName = "Resource21",
            NormalizedResourceId = "Luxury21",
            LocalizedResourceName = resourceLabel,
            IsStrategic = false,
            ExtractorDefinitionName = extractor,
            ExtractorLocalizedName = "Luxury Extractor",
            ExtractionUnlocked = ready || alreadyExtracted,
            AlreadyExtracted = alreadyExtracted,
            CanDevelopNow = ready,
            BlockReason = blockReason,
            FullFailureFlags = fullFlags,
            FailureFlags = fullFlags,
            InfluenceInstantCost = ready ? 30f : -1f,
            InfluenceBuyoutCost = ready ? 50f : -1f,
            InfluenceTotalCost = ready ? 80f : -1f,
            RecommendedAction = recommended,
            IsInSettlementCatalog = true
        };
    }

    private static AvailableConstructionDto Batch2MakeConstruction(
        int totalCount, int emittedCount, bool truncated, int limit = 64)
    {
        var construction = new AvailableConstructionDto
        {
            DefinitionName = "District_MakersQuarter",
            LocalizedName = "Makers Quarter",
            Category = "District",
            IsAvailable = true,
            ProductionCost = 195f,
            FullFailureFlags = "ActionLocked|MissingTechnology",
            FailureFlags = "ActionLocked",
            MinimalPopulation = 5,
            InfluenceTotalCost = 120f,
            InfluenceBuyoutCost = 60f,
            CanBeBoughtOutWithInfluence = true,
            ValidPlacementTilesTotalCount = totalCount,
            ValidPlacementTilesTruncated = truncated,
            ValidPlacementTilesLimit = truncated ? limit : -1,
            ValidPlacementTileOrder = "EngineTerritoryOrder"
        };
        construction.RequiredResources.Add(new ResourceRequirementDto
        {
            ResourceName = "Iron",
            ResourceDefinitionName = "Resource03",
            IsStrategic = true,
            MinimalLevelAccess = 1f,
            OptimalLevelAccess = 2f
        });
        construction.RequiredResources.Add(new ResourceRequirementDto
        {
            ResourceDefinitionName = "Resource_Luxury",
            IsStrategic = false
        });
        for (int i = 0; i < emittedCount; i++)
        {
            construction.ValidPlacementTiles.Add(new DistrictPlacementOptionDto
            {
                TileIndex = 15 * 76 + 20 + i,
                Column = 20 + i,
                Row = 15,
                TerritoryIndex = 3,
                RawTileFims = new FimsDto { Food = 1f, Industry = 2f, Money = 1f, Science = 1f },
                HasExactEngineBreakdown = false
            });
        }
        return construction;
    }

    private static SettlementActionSummaryDto Batch2MakeSummary(
        string op, bool canDo, float moneyCost = -1f, string failureFlags = "", string itemName = "",
        int remainingCooldown = -1, int cooldownDuration = -1, bool toggledOn = false, string unlockRequirement = "")
    {
        return new SettlementActionSummaryDto
        {
            OperationName = op,
            ActionName = $"Action_{op}",
            ItemName = itemName,
            CanDoNow = canDo,
            IsAvailable = canDo,
            MoneyCost = moneyCost,
            FailureFlags = failureFlags,
            RemainingCooldown = remainingCooldown,
            CooldownDuration = cooldownDuration,
            IsToggledOn = toggledOn,
            UnlockRequirement = unlockRequirement
        };
    }

    /// <summary>Own army with a real upgrade/heal decision attached (ready or locked).</summary>
    private static ArmyCompleteState Batch2MakeUpgradeArmy(bool ready)
    {
        var army = new ArmyCompleteState
        {
            ArmyGuid = 501UL,
            OwnerEmpireIndex = 0,
            Name = "OwnArmy",
            Column = 21,
            Row = 15,
            TileIndex = 15 * 76 + 21,
            TerritoryIndex = 3,
            MovementSpeed = 4f,
            CombatStrength = 15f,
            HealthRatio = ready ? 1f : 0.55f,
            CanUpgradeAnyNow = ready,
            UpgradeReadyUnitCount = ready ? 2 : 1,
            UpgradeCandidateUnitCount = 3,
            UpgradeTotalCost = ready ? 120f : 90f,
            UpgradeFailureFlags = ready ? "None" : "NotEnoughMoney",
            HealFailureFlags = ready ? string.Empty : "HealBlocked",
            HasUpgradeRightHere = true,
            CanHealNow = false,
            HealCost = 25f
        };
        army.Units.Add(new UnitCompleteState
        {
            UnitGuid = 601UL,
            DefinitionName = "Unit_Era1_Warrior",
            CombatStrength = 15f,
            HealthRatio = ready ? 1f : 0.55f,
            MovementRatio = 1f,
            HasUpgrade = true,
            CanUpgradeNow = ready,
            UpgradeFailureFlags = ready ? string.Empty : "NotEnoughVeterancyLevel",
            UpgradeBlockedReason = ready ? string.Empty : "NotEnoughVeterancyLevel"
        });
        return army;
    }

    // =====================================================================================
    // Source scans
    // =====================================================================================

    /// <summary>
    /// All non-generated C# files below the given repo-relative roots, optionally skipping Tests directories
    /// (a test file intentionally names a banned symbol; only product code references are violations).
    /// </summary>
    private static List<string> Batch2SourceFiles(IEnumerable<string> relativeRoots, bool excludeTests)
    {
        var files = new List<string>();
        foreach (string relativeRoot in relativeRoots)
        {
            string root = Path.Combine(Batch2RepoRoot, relativeRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(root)) continue;
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative="/"+Path.GetRelativePath(Batch2RepoRoot,path).Replace(Path.DirectorySeparatorChar,'/');
                if (relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                    relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase))continue;
                if (excludeTests && relative.Contains("/Tests/", StringComparison.OrdinalIgnoreCase))continue;
                files.Add(path);
            }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
