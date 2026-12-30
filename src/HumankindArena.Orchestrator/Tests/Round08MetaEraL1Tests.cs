using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round08MetaEraL1Tests
{
    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildViewerView(int viewer = 1)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "round08-meta-era-l1",
                LoadId = "load-r08",
                SandboxFrame = 420,
                Turn = 68,
                WorldWidth = 40,
                WorldHeight = 24,
                WorldWrap = true,
                EmpireIndex = viewer,
                EmpireGuid = 2048UL,
                EmpireName = "Romans",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsControlledByHuman = true,
                IsReady = false,
                IsLockedByMandatories = false,
                IsInBattle = false,
                IsInRevolution = false,
                EmpireEndGameStatus = "InGame",
                OwnFame = 850f,
                OwnFameExact = 850m,
                FameLeaderboardEnabled = true,
                OwnFameRank = 1,
                FameGainBonus = 0f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Egyptians", IsSelf = false, IsAlive = true, EraIndex = 2, Fame = 900f, FameExact = 900m, Rank = 0 },
                    new() { EmpireIndex = viewer, EmpireName = "Romans", IsSelf = true, IsAlive = true, EraIndex = 2, Fame = 850f, FameExact = 850m, Rank = 1 }
                },
                EmpireInfo = new EmpireInfoExtraDto
                {
                    RankSinceTurn = 62,
                    FameTrend = "Stable",
                    BaselineRank = 1,
                    BaselineTurn = 55,
                    EraStarCatchupInfos = new List<EraStarCatchupInfoDto>
                    {
                        new()
                        {
                            EraStarCatchupDefinitionName = "EraStarCatchup_Default",
                            Threshold = 100f,
                            ThresholdExact = 100m,
                            Score = 40f,
                            ScoreExact = 40m,
                            PointsPerTurn = 10f,
                            PointsPerTurnExact = 10m,
                            Level = 1,
                            UnlockTurns = new List<int> { 65 }
                        }
                    }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentEraName = "Era2_Classical",
                CurrentFactionName = "Civilization_Era2_Rome",
                CurrentFactionLocalizedName = "Romans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 4,
                EraStarsRequired = 7,
                HistoricalFactionNames = new List<string> { "Civilization_Era1_Babylon", "Civilization_Era2_Rome" },
                LegacyTraitNames = new List<string> { "Trait_Earlier", "Trait_Rome_B", "Trait_Rome_A" },
                CurrentEraLegacyTooltipTraits = new List<string> { "Trait_Rome_B", "Trait_Rome_A" }
            },
            Economy = new EconomyAndResourcesState
            {
                FixedPointScale = 1000,
                MoneyStockRaw = 120000,
                MoneyStockExact = 120m,
                MoneyStock = 120f,
                InfluenceStockRaw = 45000,
                InfluenceStockExact = 45m,
                InfluenceStock = 45f,
                Stability = 72f,
                RevolutionPointStock = 0f,
                RevolutionPointNet = 0f,
                CityCap = 3,
                CityCountingTowardCap = 2,
                Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Strategic02",
                        MapResourceName = "Resource41",
                        LocalizedName = "Copper",
                        IsStrategic = true,
                        HasAppeared = true,
                        IsDiscovered = true,
                        IsExtractionUnlocked = true,
                        HaveGodAccess = false,
                        IsWondrous = false,
                        TotalAccessCount = 3f,
                        TotalAccessCountExact = 3m,
                        ResourceFailureFlags = "None",
                        NeedToBeUnlocked = true,
                        IsResourceUnlocked = true,
                        UnlockInfo = "TechnologyDefinition|Technology_Era1_CopperWorking|"
                    }
                }
            }
        };
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round08B-1: CurrentLegacySource replaces lagging UI GameSnapshot gate with synchronous L1 Sandbox.Timeline + MajorEmpire guards", () =>
        {
            string root = FindRepoRoot();
            string legacySrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "CurrentLegacySource.cs")));
            string l1Src = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs")));

            Assert(!legacySrc.Contains("Snapshots.GameSnapshot", StringComparison.Ordinal) &&
                   !legacySrc.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !legacySrc.Contains("PresentationData", StringComparison.Ordinal) &&
                   !legacySrc.Contains("TryGetEmpireInfo", StringComparison.Ordinal),
                "CurrentLegacySource.cs must not gate CurrentEraLegacyTooltipTraits on lagging UI GameSnapshot.PresentationData.");

            Assert(legacySrc.Contains("MetaEraL1Facts.TryReadLegacyGate(", StringComparison.Ordinal) &&
                   legacySrc.Contains("MetaEraL1Facts.VerifyLegacyGate(", StringComparison.Ordinal) &&
                   legacySrc.Contains("EraSummariesByEraIndex", StringComparison.Ordinal) &&
                   legacySrc.Contains("VisibleFactionTrait", StringComparison.Ordinal) &&
                   legacySrc.Contains("StaticEffects(trait)", StringComparison.Ordinal) &&
                   legacySrc.Contains("history.Frame==me.CivilizationInfo.Frame", StringComparison.Ordinal),
                "CurrentLegacySource.cs must preserve all L1 gate, EraSummariesByEraIndex, visibility, StaticEffects, and frame-consistency guards.");

            Assert(l1Src.Contains("\"Timeline\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"StartingEraIndex\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"EndingEraIndex\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"Turn\"", StringComparison.Ordinal) &&
                   l1Src.Contains("SandboxAccess.TryGetSimMajorEmpire(", StringComparison.Ordinal) &&
                   l1Src.Contains("\"DepartmentOfDevelopment\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"GetCurrentEraDefinition\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"FactionDefinition\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"CivilizationInfo\"", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must bind synchronous L1 Sandbox.Timeline, Sandbox.Turn, MajorEmpire, and DepartmentOfDevelopment members.");
        });

        Run("Round08B-2: Era/Culture reads CurrentEraName, HistoricalFactionNames (index 1..), and EraStarCatchupInfos from L1 primary with guarded UI fallback", () =>
        {
            string root = FindRepoRoot();
            string metaSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string l1Src = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs")));

            Assert(metaSrc.Contains("MetaEraL1Facts.TryReadCurrentEraName(", StringComparison.Ordinal) &&
                   metaSrc.Contains("MetaEraL1Facts.TryReadHistoricalFactionNames(", StringComparison.Ordinal) &&
                   metaSrc.Contains("MetaEraL1Facts.TryReadEraStarCatchupInfo(", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must read CurrentEraName, HistoricalFactionNames, and EraStarCatchupInfos from MetaEraL1Facts primary.");

            Assert(l1Src.Contains("for (int i = 1; i < before.EraSummariesLength; i++)", StringComparison.Ordinal) &&
                   l1Src.Contains("for (int i = 1; i < history.EraSummariesLength; i++)", StringComparison.Ordinal) &&
                   l1Src.Contains("before.UnlockTurn.Clone()", StringComparison.Ordinal) &&
                   l1Src.Contains("after.Frame != before.Frame", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must mirror native GameSnapshot FactionDefinitionNames[i-1] = EraSummariesByEraIndex[i] (skipping Era 0) and clone catchup UnlockTurn with frame verification.");

            var view = BuildViewerView(1);
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId, view.Meta.Turn);
            string empirePanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(empirePanel.Contains("Era 2 Era2_Classical", StringComparison.Ordinal) &&
                   empirePanel.Contains("Civilization_Era1_Babylon → Civilization_Era2_Rome", StringComparison.Ordinal) &&
                   empirePanel.Contains("Catch-up stars awarded on T65", StringComparison.Ordinal) &&
                   culturesPanel.Contains("legacy_current", StringComparison.Ordinal),
                $"Era/Legacy/Catchup DTO fields must render cleanly on empire and cultures panels.\nEMPIRE:\n{empirePanel}\nCULTURES:\n{culturesPanel}");
        });

        Run("Round08B-3: Resource facts read synchronous L1 DepartmentOfResources + DepartmentOfScience with strict FoW & HaveGodAccess gating", () =>
        {
            string root = FindRepoRoot();
            string metaSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string l1Src = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs")));

            Assert(metaSrc.Contains("MetaEraL1Facts.TryApplyL1ResourceFacts(", StringComparison.Ordinal) &&
                   metaSrc.Contains("else if (hiddenByL1)", StringComparison.Ordinal) &&
                   metaSrc.Contains("if (resDto.HaveGodAccess==true)", StringComparison.Ordinal) &&
                   metaSrc.Contains("if (resDto.HaveGodAccess!=false)", StringComparison.Ordinal) &&
                   metaSrc.Contains("resDto.TotalAccessCount=null;", StringComparison.Ordinal) &&
                   metaSrc.Contains("resDto.TotalAccessCountExact=null;", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must apply L1 resource facts first while preserving strict hiddenByL1 and HaveGodAccess gating.");

            Assert(l1Src.Contains("\"DepartmentOfResources\"", StringComparison.Ordinal) &&
                   l1Src.Contains("Amplitude.Mercury.Simulation.DepartmentOfScience", StringComparison.Ordinal) &&
                   l1Src.Contains("\"GetResourceCategory\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"HasResourceAppeared\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"HaveGodAccess\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"IsResourceWondrous\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"GetResourceFailureFlags\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"GetResourceAccess\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"ResourceUnlockInfo\"", StringComparison.Ordinal) &&
                   l1Src.Contains("unlocks[index].ResourceType == resource", StringComparison.Ordinal) &&
                   l1Src.Contains("if (haveGod) return true;", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must bind all IL-verified DepartmentOfResources & DepartmentOfScience.ResourceUnlockInfo members and abort on HaveGodAccess.");

            var view = BuildViewerView(1);
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId, view.Meta.Turn);
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("Copper", StringComparison.Ordinal) &&
                   econPanel.Contains("3", StringComparison.Ordinal),
                $"Economy panel must render L1-populated resource access when HaveGodAccess == false.\n{econPanel}");

            // HaveGodAccess == true must be rejected by PlayerViewBoundary.
            view.Economy.Resources[0].HaveGodAccess = true;
            bool godRejected = false;
            try { PlayerViewBoundary.Check(view, 1, view.Meta.GameId, view.Meta.Turn); }
            catch (InvalidDataException) { godRejected = true; }
            Assert(godRejected, "HaveGodAccess == true resource row must be rejected by PlayerViewBoundary.");

            // Unappeared resource with TotalAccessCountExact must be rejected by PlayerViewBoundary.
            view.Economy.Resources[0].HaveGodAccess = false;
            view.Economy.Resources[0].HasAppeared = false;
            bool unappearedRejected = false;
            try { PlayerViewBoundary.Check(view, 1, view.Meta.GameId, view.Meta.Turn); }
            catch (InvalidDataException) { unappearedRejected = true; }
            Assert(unappearedRejected, "Unappeared resource with TotalAccessCountExact must be rejected by PlayerViewBoundary.");
        });

        Run("Round08B-4: Meta & Economy L1 extraction covers revolution, endgame, fame bonus/ranking, and preserves real 0/false vs null", () =>
        {
            string root = FindRepoRoot();
            string metaSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string coreSrc = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs")));
            string l1Src = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs")));

            Assert((metaSrc.Contains("MetaEraL1Facts.TryReadMetaAndEconomy(", StringComparison.Ordinal) ||
                    (coreSrc.Contains("MetaEraL1Facts.TryReadMetaAndEconomy(", StringComparison.Ordinal) &&
                     metaSrc.Contains("MetaEraL1Facts.MetaAndEconomyL1Reading", StringComparison.Ordinal))) &&
                   metaSrc.Contains("MetaEraL1Facts.TryReadFameRank(", StringComparison.Ordinal) &&
                   metaSrc.Contains("MetaEraL1Facts.TryReadFameRankingInfo(", StringComparison.Ordinal) &&
                   metaSrc.Contains("UISnapshots.PollutionSnapshot?.PresentationData", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must read Meta/Economy/FameRanking from L1 primary while leaving Round 9 PollutionSnapshot fallback intact.");

            Assert(l1Src.Contains("\"IsReady\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"IsLockedByMandatories\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"IsInBattle\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"EmpireEndGameStatus\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"FameGainBonus\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"CulturalInfluenceCityCapUpkeep\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"RevolutionPointStock\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"RevolutionPointNet\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"RevolutionTimer\"", StringComparison.Ordinal) &&
                   l1Src.Contains("revTimer != FixedPoint.MaxValue", StringComparison.Ordinal) &&
                   l1Src.Contains("\"FameRankingController\"", StringComparison.Ordinal) &&
                   l1Src.Contains("\"FameRankingInfosPerEmpireIndex\"", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must bind IL-verified MajorEmpire revolution/endgame/fame/upkeep and FameRankingController members.");

            // Verify real 0 and false render distinctly from null (unknown).
            var zeroView = BuildViewerView(1);
            string empZero = EnginePanelInspector.InspectPanel(zeroView, "empire", null);
            string econZero = EnginePanelInspector.InspectPanel(zeroView, "economy", null);
            Assert(empZero.Contains("bonus 0%", StringComparison.Ordinal) &&
                   empZero.Contains("Revolution False", StringComparison.Ordinal) &&
                   empZero.Contains("In battle False", StringComparison.Ordinal) &&
                   econZero.Contains("RevolutionStock=`0` (`0.0/t`)", StringComparison.Ordinal),
                $"Real 0 and false values must render explicitly, not as unknown.\nEMPIRE:\n{empZero}\nECONOMY:\n{econZero}");

            var nullView = BuildViewerView(1);
            nullView.Meta.FameGainBonus = null;
            nullView.Meta.IsInRevolution = null;
            nullView.Meta.IsInBattle = null;
            nullView.Economy.RevolutionPointStock = null;
            nullView.Economy.RevolutionPointNet = null;
            string empNull = EnginePanelInspector.InspectPanel(nullView, "empire", null);
            string econNull = EnginePanelInspector.InspectPanel(nullView, "economy", null);
            Assert(empNull.Contains("bonus unknown", StringComparison.Ordinal) &&
                   empNull.Contains("Revolution unknown", StringComparison.Ordinal) &&
                   empNull.Contains("In battle unknown", StringComparison.Ordinal) &&
                   econNull.Contains("RevolutionStock=`unknown` (`unknown/t`)", StringComparison.Ordinal),
                $"Null readings must remain unknown rather than fabricating 0/false.\nEMPIRE:\n{empNull}\nECONOMY:\n{econNull}");
        });

        Run("Round08B-5: Bridge hygiene, zero LocalEmpire/EffectMapper/DefinitionInspector, line-count caps <= 970, and legacy source invariants intact", () =>
        {
            string root = FindRepoRoot();
            string forbiddenLocal = "Local" + "Empire";
            string[] bannedSnapshots =
            {
                "CuriositySnapshot", "DistrictCursorSnapshot", "ArmyCursorSnapshot",
                "CivilizationSnapshot", "DiplomaticSnapshot"
            };
            (string RelPath, int MaxLines, bool IsBridgeExtractor)[] owned =
            {
                ("src/HumankindLLMBridge/Extractors/CurrentLegacySource.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/Round08MetaEraL1Tests.cs", 970, false)
            };

            foreach (var (relPath, maxLines, isBridgeExtractor) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 8 Track B file: {relPath}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= maxLines, $"{relPath} has {lineCount} lines (cap <= {maxLines}).");

                if (isBridgeExtractor)
                {
                    string stripped = StripCSharpComments(File.ReadAllText(full));
                    Assert(!stripped.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase) &&
                           !stripped.Contains("EffectMapper", StringComparison.Ordinal) &&
                           !stripped.Contains("DefinitionInspector", StringComparison.Ordinal) &&
                           !stripped.Contains("inspect_definition", StringComparison.Ordinal),
                        $"{relPath} violated Bridge extractor hygiene (Local/EffectMapper/DefinitionInspector).");
                    foreach (string banned in bannedSnapshots)
                    {
                        Assert(!stripped.Contains(banned, StringComparison.Ordinal),
                            $"{relPath} must never reference banned snapshot `{banned}`.");
                    }
                }
            }

            string l1Stripped = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraL1Facts.cs")));
            Assert(!l1Stripped.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !l1Stripped.Contains("PresentationData", StringComparison.Ordinal),
                "MetaEraL1Facts.cs must be pure synchronous L1 with zero UI snapshot references.");

            // Verify preserved legacy source-invariant hooks checked by existing test suites (Ledger17, ReligionPop20, Batch3Hygiene, V067).
            string metaStripped = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            Assert(metaStripped.Contains("uiInfo.Value.EmpireIndex!=viewer", StringComparison.Ordinal) &&
                   metaStripped.Contains("index != slot", StringComparison.Ordinal) &&
                   metaStripped.Contains("ui.ResourceUnlockInfo.ResourceType!=resource", StringComparison.Ordinal) &&
                   metaStripped.Contains("e.TotalPopulationAndUnitsExact = SandboxAccess.TryReadMajorEmpireSumOfPopulationAndUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);", StringComparison.Ordinal) &&
                   metaStripped.Contains("e.TotalUnitsCountExact = SandboxAccess.TryReadMajorEmpireSumOfUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);", StringComparison.Ordinal) &&
                   metaStripped.Contains("NextFactionChoice = new NextFactionChoiceDto", StringComparison.Ordinal) &&
                   metaStripped.Contains("b.State != BattleState.Siege && b.State != BattleState.SiegeContinued)", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs broke an existing source-invariant contract required by earlier suites.");
        });
    }
}
