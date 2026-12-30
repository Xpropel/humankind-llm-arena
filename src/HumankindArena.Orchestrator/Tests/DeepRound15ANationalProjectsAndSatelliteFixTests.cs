using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound15ANationalProjectsAndSatelliteFixTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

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

    private static string ReadRepoFile(params string[] parts)
    {
        string full = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        Assert(File.Exists(full), $"Expected repository file does not exist: {full}");
        return File.ReadAllText(full);
    }

    private static int CountRepoLines(params string[] parts)
    {
        string full = Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray());
        Assert(File.Exists(full), $"Expected repository file does not exist: {full}");
        return File.ReadAllLines(full).Length;
    }

    private static void AssertNet472CSharp73Clean(string fileLabel, string code)
    {
        Assert(!code.Contains(" is not ", StringComparison.Ordinal),
            $"{fileLabel} must remain C# 7.3 compatible (found `is not`).");
        Assert(!Regex.IsMatch(code, @"\bnew\s*\(\s*\)"),
            $"{fileLabel} must remain C# 7.3 compatible (found target-typed `new()`).");
        Assert(!Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;\s*$", RegexOptions.Multiline),
            $"{fileLabel} must remain C# 7.3 compatible (found file-scoped namespace).");
        Assert(!code.Contains("[^", StringComparison.Ordinal),
            $"{fileLabel} must remain C# 7.3 compatible (found index-from-end syntax).");
        Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
            $"{fileLabel} must never reference LocalEmpire.");
        Assert(!code.Contains("Effect" + "Mapper", StringComparison.Ordinal),
            $"{fileLabel} must never contain the forbidden Effect" + "Mapper token.");
    }

    private static EmpireCompleteHumanView BuildSatelliteView(int seat = 1, int turn = 356) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r15a",
                LoadId = "load-r15a",
                SandboxFrame = 3560,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Swedes",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818UL,
                    Name = "Stockholm",
                    Status = "City",
                    Districts = new List<DistrictCompleteState>
                    {
                        new()
                        {
                            DistrictGuid = 33293UL,
                            DefinitionName = "Extension_NationalProject_SatelliteLaunch_Level3",
                            TileIndex = 2545,
                            Column = 37,
                            Row = 33
                        }
                    }
                },
                new()
                {
                    SettlementGuid = 949UL,
                    Name = "Uppsala",
                    Status = "City"
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                NationalProjects = new List<NationalProjectDto>
                {
                    new()
                    {
                        Guid = 33292UL,
                        Family = "NationalProjectFamily_SatelliteLaunch",
                        EmpireIndex = seat,
                        Level = 3,
                        IterationCount = 3,
                        IsPlacedOnTerrain = false,
                        ExclusionRadius = 1,
                        LastCompletionTileIndex = 2545,
                        IsOwnEmpire = true
                    }
                }
            }
        };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR15A-1: DefinitionInspector.cs <= 850 lines delegates locked NationalProjectFamily_* lookups to net472/C# 7.3 DefinitionInspector.Projects.cs with zero LocalEmpire/EffectMapper", () =>
        {
            int inspectorLines = CountRepoLines("src", "HumankindLLMBridge", "DefinitionInspector.cs");
            Assert(inspectorLines <= 850,
                $"DefinitionInspector.cs must stay <= 850 lines (got {inspectorLines}).");

            string inspectorCode = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.cs");
            Assert(inspectorCode.Contains("TryResolveNationalProjectFamily(viewer, definitionName, contextGuid, out ResolvedSocietyDefinition familyRes)", StringComparison.Ordinal),
                "DefinitionInspector.cs must delegate failed constructible resolution to TryResolveNationalProjectFamily.");

            int projectsLines = CountRepoLines("src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            Assert(projectsLines is > 0 and <= 980,
                $"DefinitionInspector.Projects.cs must stay within 1..980 lines (got {projectsLines}).");

            string projectsCode = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            AssertNet472CSharp73Clean("DefinitionInspector.Projects.cs", projectsCode);

            foreach (string requiredToken in new[]
                     {
                         "Databases.GetDatabase<NationalProjectFamilyDefinition>(false)",
                         "TryResolveNationalProjectFamily",
                         "ConstructiblesByLevel",
                         "NationalProjectLevel",
                         "SimulationEventEffect_UnlockConstructible",
                         "SimulationEventEffect_ProhibitConstructibles",
                         "Databases.GetDatabase<CivicDefinition>(false)",
                         "Databases.GetDatabase<TechnologyDefinition>(false)",
                         "IsConstructibleUnlocked",
                         "IsConstructibleForbidden",
                         "SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex)"
                     })
            {
                Assert(projectsCode.Contains(requiredToken, StringComparison.Ordinal),
                    $"DefinitionInspector.Projects.cs must contain `{requiredToken}`.");
            }
        });

        runTest("DeepR15A-2: Extended district & national-project placement rules surface CanReplaceDistrict, OverADistrictPrerequisite, NeighbourTilesPrerequisite, and live ExclusionRadius", () =>
        {
            int extLines = CountRepoLines("src", "HumankindLLMBridge", "DefinitionInspector.Extended.cs");
            Assert(extLines <= 980,
                $"DefinitionInspector.Extended.cs must stay <= 980 lines (got {extLines}).");

            string extCode = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Extended.cs");
            Assert(extCode.Contains("AppendExtendedDistrictPlacementPrerequisites(dist, reqs);", StringComparison.Ordinal),
                "DefinitionInspector.Extended.cs must delegate extended placement rules to AppendExtendedDistrictPlacementPrerequisites.");

            string projectsCode = ReadRepoFile("src", "HumankindLLMBridge", "DefinitionInspector.Projects.cs");
            foreach (string requiredToken in new[]
                     {
                         "AppendExtendedDistrictPlacementPrerequisites(ConstructibleDefinition def, List<string> lines)",
                         "CanReplaceDistrict",
                         "CanReplaceExistingDistrict=",
                         "OverADistrictPrerequisite",
                         "ValidIfNoDistrict",
                         "NeighbourTilesPrerequisite",
                         "TileVisibilityPrerequisite",
                         "ExclusionRadiusRpnReference",
                         "ComputeEmpireWideConstructionRadius",
                         "ProjectRadius.Invoke(null,new object[]{stage,viewer})",
                         "p.EmpireIndex!=viewer",
                         "p.IterationCount!=expected.Value.Level",
                         "ExclusionRadius="
                     })
            {
                Assert(projectsCode.Contains(requiredToken, StringComparison.Ordinal),
                    $"DefinitionInspector.Projects.cs must surface `{requiredToken}`.");
            }
        });

        runTest("DeepR15A-3: An observed owner district binds its own stage without projecting iteration counters", () =>
        {
            string code=ReadRepoFile("src","HumankindLLMBridge","Extractors","LateSocietyEconomyExtractor.cs");
            AssertNet472CSharp73Clean("LateSocietyEconomyExtractor.cs",code);
            Assert(!code.Contains("Math.Floor(completedCount") && !code.Contains("bestLeqLevel") &&
                code.Contains("LastCompletionTileIndex") && code.Contains("IsVisibleCityPlacement") &&
                code.Contains("ProjectViewerRules.ObservedStage("),"Project identity must be confirmed on a seat-owned site.");
            string inspector=ReadRepoFile("src","HumankindLLMBridge","DefinitionInspector.Projects.cs");
            Assert(!inspector.Contains("TryEvaluateExclusionRadiusAtIterationZero") &&
                !inspector.Contains("new FixedPoint[] { FixedPoint.Zero }") &&
                !inspector.Contains("bool available = ac.FailureFlags") && inspector.Contains("ac.IsAvailable.ToString()") &&
                inspector.Contains("NativeValue.ExactPrice(ac.ProductionCost)"),"Static radius, permission or price override.");
            const string family="ProjectFamily";
            const string stage="UnnumberedDlcStage";
            string? Bound(bool active,ulong linked,string? current,ulong id=601,string source=family,string name=stage)=>
                ProjectViewerRules.ObservedStage(family,active,linked,current!,id,source,name);
            Assert(Bound(false,0,null)==stage && Bound(true,601,stage)==stage && Bound(true,601,null)==stage,
                "A real stage without a level suffix was lost.");
            Assert(Bound(false,0,null,0)==null && Bound(false,0,null,601,"OtherFamily")==null &&
                Bound(false,601,null)==null && Bound(false,0,"AnotherStage")==null &&
                Bound(true,602,stage)==null && Bound(true,601,"OtherStage")==null &&
                Bound(true,601,null,601,family,"")==null,"Missing, cross-family or contradictory stage accepted.");
        });

        runTest("DeepR15A-4: NationalProjects.cs clarifies Placed=`False` on completed projects with LastCompleted while preserving Placed=`unknown` when null and avoiding false claims when uncompleted", () =>
        {
            int panelLines = CountRepoLines("src", "HumankindArena.CliHost", "Panels", "NationalProjects.cs");
            Assert(panelLines <= 980,
                $"NationalProjects.cs must stay <= 980 lines (got {panelLines}).");

            var view = BuildSatelliteView(seat: 1);
            var completed = view.WondersAndProjects.NationalProjects[0];

            string overviewLine = EnginePanelInspector.FormatNationalProjectOverviewLine(completed, view.Meta.WorldWidth);
            Assert(overviewLine.Contains("LastCompleted=(37,33)", StringComparison.Ordinal) &&
                   overviewLine.Contains("Placed=`False` (no active build site, last completion at (37,33))", StringComparison.Ordinal) &&
                   !overviewLine.Contains("Site=", StringComparison.Ordinal),
                $"Completed SatelliteLaunch overview line must clarify Placed=False vs completed site:\n{overviewLine}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("Placed=`False` (no active build site, last completion at (37,33))", StringComparison.Ordinal) &&
                   wondersPanel.Contains("Extension_NationalProject_SatelliteLaunch_Level3", StringComparison.Ordinal),
                $"Wonders panel must surface completed-site clarification:\n{wondersPanel}");

            string familyCard = EnginePanelInspector.InspectNationalProjectFamily(
                view, new DefinitionInspectionRequestDto
                {
                    DefinitionType = "constructible",
                    DefinitionName = "NationalProjectFamily_SatelliteLaunch",
                    ContextCityId = "949"
                }) ?? string.Empty;
            Assert(familyCard.Contains("Placed=`False` (no active build site, last completion at (37,33))", StringComparison.Ordinal) &&
                   familyCard.Contains("LastCompleted=(37,33)", StringComparison.Ordinal) &&
                   familyCard.Contains("cityId=818", StringComparison.Ordinal),
                $"Family inspection card must clarify completed site without breaking historical fields:\n{familyCard}");

            view.Settlements[0].Districts.Clear();
            string afterRemoval=EnginePanelInspector.InspectPanel(view,"wonders",null);
            Assert(afterRemoval.Contains("LastCompleted=(37,33)") && !afterRemoval.Contains("stands at") &&
                !afterRemoval.Contains("Extension_NationalProject_SatelliteLaunch_Level3"),
                "A recorded completion was treated as proof of today's district.");

            // Preserve Placed=`unknown` when null (no synthetic false or completed-site claim).
            var unknownProj = new NationalProjectDto
            {
                Family = "NationalProjectFamily_SatelliteLaunch",
                EmpireIndex = 1,
                IsOwnEmpire = true,
                IsPlacedOnTerrain = null,
                IterationCount = null,
                LastCompletionTileIndex = null
            };
            string unknownLine = EnginePanelInspector.FormatNationalProjectOverviewLine(unknownProj, 76);
            Assert(unknownLine.Contains("Placed=`unknown`", StringComparison.Ordinal) &&
                   !unknownLine.Contains("completed site", StringComparison.Ordinal),
                $"Null IsPlacedOnTerrain must remain Placed=`unknown`:\n{unknownLine}");

            // Uncompleted project with IterationCount=0 must NOT claim a completed site.
            var zeroIterProj = new NationalProjectDto
            {
                Family = "NationalProjectFamily_SpaceRace",
                EmpireIndex = 1,
                IsOwnEmpire = true,
                IsPlacedOnTerrain = false,
                IterationCount = 0,
                LastCompletionTileIndex = 2545
            };
            string zeroIterLine = EnginePanelInspector.FormatNationalProjectOverviewLine(zeroIterProj, 76);
            Assert(zeroIterLine.Contains("Placed=`False`", StringComparison.Ordinal) &&
                   !zeroIterLine.Contains("completed site", StringComparison.Ordinal),
                $"Zero-iteration project must never claim a completed site:\n{zeroIterLine}");

            // Active placed project preserves Site=(0,0) and Placed=`True`.
            var activeProj = new NationalProjectDto
            {
                Family = "NationalProjectFamily_SpaceRace",
                EmpireIndex = 1,
                IsOwnEmpire = true,
                IsPlacedOnTerrain = true,
                Level = 0,
                IterationCount = 0,
                CurrentTileIndex = 0,
                ExclusionRadius = 0
            };
            string activeLine = EnginePanelInspector.FormatNationalProjectOverviewLine(activeProj, 76);
            Assert(activeLine.Contains("Site=(0,0)", StringComparison.Ordinal) &&
                   activeLine.Contains("Placed=`True`", StringComparison.Ordinal) &&
                   !activeLine.Contains("no active build site", StringComparison.Ordinal),
                $"Active placed project must preserve Site=(0,0) and Placed=`True`:\n{activeLine}");
        });

        runTest("DeepR15A-5: Unobserved locked families fall through InspectNationalProjectFamily to Bridge DefinitionInspector.Projects while foreign records stay fail-closed", () =>
        {
            var view = BuildSatelliteView(seat: 1);

            // Locked family not in own history or city catalogue must return null locally so Bridge inspects NationalProjectFamilyDefinition.
            string? lockedResult = EnginePanelInspector.InspectNationalProjectFamily(
                view, new DefinitionInspectionRequestDto
                {
                    DefinitionType = "constructible",
                    DefinitionName = "NationalProjectFamily_NuclearTest"
                });
            Assert(lockedResult == null,
                "Unobserved/locked NationalProjectFamily_NuclearTest must return null from local panel inspector so Orchestrator queries Bridge DefinitionInspector.Projects.");

            // Cross-seat history row must remain rejected fail-closed.
            view.WondersAndProjects.NationalProjects[0].EmpireIndex = 2;
            Assert(EnginePanelInspector.InspectNationalProjectFamily(
                       view, new DefinitionInspectionRequestDto
                       {
                           DefinitionType = "constructible",
                           DefinitionName = "NationalProjectFamily_SatelliteLaunch"
                       }) == null,
                "Foreign national project record must fail closed.");
        });
    }
}
