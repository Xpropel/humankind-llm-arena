using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-14 audit of RequestResourceEffectEvaluation (SR16 IL L76-103, L1583-1787):
/// - Native RequestResourceEffectEvaluation unconditionally reads Sandbox.LocalEmpireIndex (L1587)
///   and leaks unmet WondrousOwnerEmpireIndex / WondrousExtractorName (L1693-1728), so it MUST NOT be called directly.
/// - Bridge safely covers all 12 instance fields via SandboxTooltipEvaluators.TryPopulateResourceSupremacyTooltip,
///   ResourceSupremacyScope.VisibleCount, and NativeDescriptorEffectFormatter.PopulateResourceEffects.
/// </summary>
public static class SR14CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR14-CE-1 (SR16): ResourceSupremacyScope.VisibleCount masks unmet majors, wondrous owners, GodAccess & legacy field", () =>
        {
            static TurnMetaAndVictoryState BuildMeta(bool allMet) => new()
            {
                EmpireIndex = 0,
                NumberOfMajorEmpires = 3,
                KnownFameStandings = allMet
                    ? new List<FameStandingDto>
                    {
                        new() { EmpireIndex = 0, IsSelf = true },
                        new() { EmpireIndex = 1 },
                        new() { EmpireIndex = 2 }
                    }
                    : new List<FameStandingDto>
                    {
                        new() { EmpireIndex = 0, IsSelf = true },
                        new() { EmpireIndex = 1 }
                    }
            };
            static EmpireResourceStateDto BuildLuxury() => new()
            {
                Name = "Luxury01", MapResourceName = "Luxury_01", WondrousDefinitionName = "Extension_Base_WondrousExtractor",
                IsDiscovered = true, HasAppeared = true, IsStrategic = false,
                HaveGodAccess = false, IsWondrous = false, WondrousOwnerEmpireIndex = null,
                HasResourceSupremacy = false, WondrousTechnologyKnown = true, WondrousTechnologyResearched = true,
                WondrousTechnologyName = "Technology_Era4_Patronage",
                WorldTotalDepositsCount = 6, ResourceDepositSupremacyRatioExact = 0.5m,
                SupremacyRequiredCount = null, SupremacyConstructionMinimum = 3m, SupremacyConstructionOptimal = 3m,
                ProducedAccessCount = 1m
            };

            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: true), BuildLuxury()) == 3,
                "All-met unmet luxury supremacy check must return exact native required count 3.");
            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: false), BuildLuxury()) == null,
                "Unmet major empire must suppress NativeSupremacyRequiredCount to null.");

            var owned = BuildLuxury();
            owned.WondrousOwnerEmpireIndex = 1;
            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: true), owned) == null,
                "Known wondrous owner must suppress NativeSupremacyRequiredCount.");

            var god = BuildLuxury();
            god.HaveGodAccess = true;
            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: true), god) == null,
                "GodAccess must suppress NativeSupremacyRequiredCount.");

            var legacy = BuildLuxury();
            legacy.SupremacyRequiredCount = 3;
            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: true), legacy) == null,
                "Legacy SupremacyRequiredCount must block NativeSupremacyRequiredCount.");

            var metOrExceeded = BuildLuxury();
            metOrExceeded.ProducedAccessCount = 3m;
            Assert(ResourceSupremacyScope.VisibleCount(BuildMeta(allMet: true), metOrExceeded) == null,
                "ProducedAccessCount >= required must return null.");
        });

        run("SR14-CE-2 (SR16): HumankindLLMBridge never dispatches LocalEmpireIndex-bound RequestResourceEffectEvaluation directly", () =>
        {
            string root = FindRepoRoot();
            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
            foreach (string file in Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                Assert(!code.Contains("RequestResourceEffectEvaluation", StringComparison.Ordinal),
                    $"Direct RequestResourceEffectEvaluation usage found in {file} (reads Sandbox.LocalEmpireIndex and leaks unmet owners per SR16 IL).");
            }

            string mee = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs"));
            Assert(mee.Contains("SandboxTooltipEvaluators.TryPopulateResourceSupremacyTooltip(view.Meta, resDto, i);", StringComparison.Ordinal) &&
                   mee.Contains("if (resDto.HaveGodAccess==true)", StringComparison.Ordinal) &&
                   mee.Contains("NativeDescriptorEffectFormatter.PopulateResourceEffects(resDto);", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must route resources through seat-safe supremacy tooltip, GodAccess gate, and descriptor effects.");
        });

        run("SR14-CE-3 (SR16): Seat-safe replacement covers all 12 RequestResourceEffectEvaluation fields with unmet-owner & FoW gates", () =>
        {
            string root = FindRepoRoot();
            string ste = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SandboxTooltipEvaluators.cs"));
            string ndf = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs"));

            foreach (string marker in new[]
            {
                "DiplomaticViewerRules.KnowsMajor(viewer,i)",
                "MiIsResourceWondrous",
                "MiGetProducedResourceAccessCount",
                "dto.WondrousOwnerEmpireIndex=owner;",
                "dto.WondrousTechnologyName=",
                "dto.WondrousTechnologyResearched=",
                "dto.ResourceDepositSupremacyRatioExact=",
                "MiSupremacy.Invoke(null,args)",
                "dto.WorldTotalDepositsCount=sums[(int)rt];",
                "ResourceSupremacyScope.VisibleCount(viewer,dto)"
            })
            {
                Assert(ste.Contains(marker, StringComparison.Ordinal),
                    $"SandboxTooltipEvaluators.cs missing seat-safe supremacy marker: {marker}");
            }

            foreach (string marker in new[]
            {
                "!resDto.HasAppeared || !resDto.IsDiscovered ||",
                "resDto.HaveGodAccess == true",
                "resDto.FlatEffectLines",
                "resDto.ScaledEffectLines",
                "resDto.WondrousEffectLines",
                "SimulationEvaluatorHelper.Category.ResourceFirstAccess",
                "luxDef.WondrousDescriptorReferences"
            })
            {
                Assert(ndf.Contains(marker, StringComparison.Ordinal),
                    $"NativeDescriptorEffectFormatter.cs missing resource-effect marker: {marker}");
            }
        });

        run("SR14-CE-4: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap)[] files =
            {
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 1000),
                ("src/PlayerScope/BridgeGuard/ResourceSupremacyScope.cs", 1000),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR14CityEconTests.cs", 1000)
            };
            foreach (var (rel, cap) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR14CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR14-CityEcon assertion failed: " + message);
    }
}
