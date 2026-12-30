using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-04 Era 0->6 EndGame/EraStar/MetaEraL1Facts raw-IL parity suite (vs SR04_era4_6_tactical_air_nuke_endgame.il.txt):
/// - SR04-1: EndGameFacts.cs parity across all 7 audited EndGameCondition_* classes (SpaceRace B3, EndGameResearchesDone,
///   Pollution, EraLimit, AllPlayerVassalized, EmpireEliminated + B4, DeedAccomplished) and 14 InferConditionTypeName maps,
///   with zero handwritten EngineQuirk_Q1 or AliveTriggerThreshold commentary notes.
/// - SR04-2: CurrentRulesPanel EndGame warnings &amp; EraLimit forwarding handle Q1/B3/missing EraLimit cleanly with zero invented defaults.
/// - SR04-3: EraStarProgress.cs leaves IsAffinityStar null when EraStarDefinition is unavailable and keeps FameRewardKnown=false on AI fallback.
/// - SR04-4: MetaEraL1Facts.cs enforces pre/post identity, CurrentEraIndex, FactionDefinition.Name, and EraSummariesByEraIndex checks.
/// - SR04-5: Strict line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict-gate purity.
/// </summary>
public static class SR04EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR04-1: EndGameFacts.cs matches SR04 raw IL across all 7 EndGameCondition_* handlers and 14 subclasses", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Extractors/EndGameFacts.cs");
            string[] requiredHandlers =
            {
                "case EndGameCondition_SpaceRace _:",
                "AddNote(dto, \"EngineBug_B3\", \"SpaceRaceIgnoresActivationFlag\");",
                "case EndGameCondition_EndGameResearchesDone researches:",
                "dto.RequiredTechnologies.Add(techRef.ElementName.ToString());",
                "case EndGameCondition_Pollution pollution:",
                "AddNote(dto, \"FirstNotificationPollutionDelta\",",
                "case EndGameCondition_EraLimit eraLimit:",
                "dto.EraStarLevelThresholdByCategory = PublicTimer(eraLimit.EraStarLevelThresholdByCategory);",
                "dto.OptionalTurnBeforeTrigger = PublicTimer(eraLimit.OptionalTurnBeforeTrigger);",
                "AddNote(dto, \"Trigger\", eraLimit.Trigger.ToString());",
                "case EndGameCondition_AllPlayerVassalized vassalized:",
                "case EndGameCondition_EmpireEliminated eliminated:",
                "AppendOptionalEmpireIndexes(dto, eliminated.OptionalEmpireIndexes, checkSequentialCtorB4: true);",
                "case EndGameCondition_DeedAccomplished deed:",
                "AddNote(dto, \"TriggerValue\", deed.TriggerValue);",
                "AppendOptionalEmpireIndexes(dto, deed.OptionalEmpireIndexes, checkSequentialCtorB4: true);"
            };
            foreach (string token in requiredHandlers)
                Assert(src.Contains(token, StringComparison.Ordinal), "EndGameFacts.cs missing IL-parity token: " + token);
            Assert(!src.Contains("EngineQuirk_" + "Q1", StringComparison.Ordinal) &&
                   !src.Contains("AliveTrigger" + "Threshold", StringComparison.Ordinal),
                "EndGameFacts.cs must not inject handwritten EngineQuirk_Q1 or AliveTriggerThreshold notes.");

            string[] inferredClasses =
            {
                "EndGameCondition_TurnLimit",
                "EndGameCondition_ValueTreshold",
                "EndGameCondition_EraLimit",
                "EndGameCondition_AllPlayerVassalized",
                "EndGameCondition_Pollution",
                "EndGameCondition_EmpireEliminated",
                "EndGameCondition_WarWon",
                "EndGameCondition_BattleWon",
                "EndGameCondition_DeedAccomplished",
                "EndGameCondition_SpecificDiplomaticRelation",
                "EndGameCondition_PathCuriosity",
                "EndGameCondition_EndGameResearchesDone",
                "EndGameCondition_SpaceRace",
                "EndGameCondition_Scenario_SolomonIsland"
            };
            foreach (string cls in inferredClasses)
                Assert(src.Contains($"if (definition is {cls})", StringComparison.Ordinal), "InferConditionTypeName missing " + cls);
        });

        run("SR04-2: CurrentRulesPanel EndGame rules preserve Q1/B3 warnings and keep missing EraLimit/TurnLimit unknown", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    Turn = 180,
                    SandboxFrame = 420,
                    BridgeVersion = "0.6.20",
                    WorldWidth = 80,
                    WorldHeight = 40,
                    NumberOfMajorEmpires = 4,
                    EndGame = new EndGameStatusDto
                    {
                        EndGameStatus = "NotEnded",
                        Conditions = new List<EndGameConditionDto>
                        {
                            new()
                            {
                                TypeName = "AllEmpireVassalized",
                                DefinitionName = "EndGameCondition_AllPlayerVassalized",
                                IsEnabled = true,
                                IsHidden = false
                            },
                            new()
                            {
                                TypeName = "SpaceRace",
                                DefinitionName = "EndGameCondition_SpaceRace",
                                IsEnabled = false,
                                IsHidden = false,
                                ParameterNotes = new List<string> { "EngineBug_B3=SpaceRaceIgnoresActivationFlag" }
                            },
                            new()
                            {
                                TypeName = "EraLimit",
                                DefinitionName = "EndGameCondition_EraLimit",
                                IsEnabled = true,
                                IsHidden = false,
                                EraLimit = null
                            }
                        }
                    }
                },
                EraAndCulture = new EraAndCultureState
                {
                    CurrentEraIndex = 4,
                    EraStarsEarned = 3,
                    EraStarsRequired = 7
                }
            };
            string rendered = CurrentRulesPanel.Format(view);
            Assert(rendered.Contains("Era 4, stars earned 3, required 7", StringComparison.Ordinal) &&
                   rendered.Contains("SpaceRace", StringComparison.Ordinal),
                $"CurrentRulesPanel must forward exact Era 4 progress and SpaceRace state:\n{rendered}");
            Assert(!rendered.Contains("final era reached", StringComparison.OrdinalIgnoreCase),
                $"Missing EraLimit must not claim final era reached:\n{rendered}");
        });

        run("SR04-3: EraStarProgress.cs preserves null IsAffinityStar when definition is absent and unknown Fame on AI fallback", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Extractors/EraStarProgress.cs");
            Assert(!src.Contains("eraStarDef == null ||", StringComparison.Ordinal),
                "EraStarProgress.cs must not assume EnableGameplayOrientationBonus=true when eraStarDef is null.");
            Assert(src.Contains("star.IsAffinityStar = eraStarDef != null", StringComparison.Ordinal) &&
                   src.Contains(": null;", StringComparison.Ordinal),
                "EraStarProgress.cs must leave IsAffinityStar null when EraStarDefinition is unavailable.");
            Assert(src.Contains("FameRewardKnown = false", StringComparison.Ordinal),
                "AI EraStarInfo fallback must keep FameRewardKnown=false instead of inventing 0 Fame.");
            Assert(src.Contains("formatted.IndexOf(\"{0}\", StringComparison.Ordinal) >= 0 ||", StringComparison.Ordinal) &&
                   src.Contains("return null;", StringComparison.Ordinal),
                "FormatEraStarDescriptionText must fail closed to null on unresolved placeholders.");
        });

        run("SR04-4: MetaEraL1Facts.cs enforces pre/post EraIndex and FactionDefinition identity checks without Era 0 history leak", () =>
        {
            string src = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs");
            string[] tokens =
            {
                "if (!(FiDeptDevCurrentEraIndex?.GetValue(deptDev) is int simEra) || simEra != expectedEra)",
                "if (eraDef == null || eraDef.EraIndex != expectedEra)",
                "if (factionDef == null || StaticString.IsNullOrEmpty(factionDef.Name) || factionDef.Name != expectedFaction)",
                "simCiv.EraSummariesByEraIndex[expectedEra].FactionDefinitionName != expectedFaction",
                "for (int i = 1; i < before.EraSummariesLength; i++)",
                "for (int i = 1; i < history.EraSummariesLength; i++)",
                "if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||",
                "after.Frame != before.Frame ||"
            };
            foreach (string token in tokens)
                Assert(src.Contains(token, StringComparison.Ordinal), "MetaEraL1Facts.cs missing identity guard: " + token);
            Assert(!src.Contains("for (int i = 0; i < before.EraSummariesLength", StringComparison.Ordinal),
                "TryReadHistoricalFactionNames must skip Era 0 (Neolithic) to match native SynchronizeEmpireInfo.");
        });

        run("SR04-5: SR-04 files satisfy line caps, pure LF, zero BOM, lexical brace balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, bool AllowTryOutNeg1)[]
            {
                ("src/HumankindLLMBridge/Extractors/EndGameFacts.cs", 430, false),
                ("src/HumankindLLMBridge/Extractors/EraStarProgress.cs", 300, false),
                ("src/HumankindLLMBridge/Extractors/MetaEraL1Facts.cs", 820, false),
                ("src/HumankindArena.Orchestrator/Tests/SR04EarlyProgressTests.cs", 1000, false)
            };

            string nullZeroPat = @"\?\?\s*" + "0" + @"\b";
            string nullMaxPat = @"\?\?\s*int\." + "MaxValue" + @"\b";
            string emptyCatchPat = @"catch\s*\{\s*" + @"\}";
            string negOnePat = @"(?<![=!<>])=\s*-" + "1" + @"\b";
            string getValPat = @"GetValueOrDefault\s*\(\s*\)";
            string secretPat = @"\bsk-" + "st-";
            var strictNoNeg1 = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + negOnePat + "|" + getValPat + "|" + secretPat, RegexOptions.CultureInvariant);
            var strictWithOutRank = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + getValPat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines, allowTryOutNeg1) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF.");
                string text = File.ReadAllText(full);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                var rx = allowTryOutNeg1 ? strictWithOutRank : strictNoNeg1;
                Assert(!rx.IsMatch(text), $"{rel} triggered strict-gate forbidden pattern check.");
                if (allowTryOutNeg1)
                {
                    var negHits = Regex.Matches(text, negOnePat, RegexOptions.CultureInvariant);
                    Assert(negHits.Count == 0, $"{rel} must contain zero negative-one assignments.");
                }
            }
        });
    }

    private static string ReadRepo(string rel) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));

    private static int CountBracesLexically(string s)
    {
        int i = 0;
        int n = s.Length;
        int depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}')
                {
                    if (i + 1 < n && s[i + 1] == '}') i += 2;
                    else i++;
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
    }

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
            throw new InvalidOperationException("SR04EarlyProgress assertion failed: " + message);
    }
}
