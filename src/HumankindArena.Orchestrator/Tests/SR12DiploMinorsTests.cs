using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 Diplomacy Part B (Minor Faction / Independent People T017/T028 extraction parity &amp; sync-thread safety):
/// - SR12-DiploMinors-1: DiplomacyAndMinorExtractor.Minors.cs + Propositions.cs marshal FillRentArmyFailures and
///   GetPatronageBonusForTrading/RentArmy onto the Sandbox sync thread (re-resolving L1 objects by primitive IDs)
///   and guard negative HealthRatio sentinels while keeping AllowInvestment + Trade/Rent gates and Puppet-only rule.
/// - SR12-DiploMinors-2: MinorQuotes.cs marshals PatronageQuote onto the Sandbox sync thread (matching TreatyQuote)
///   and preserves AssimilationCost + EnactTreatyBaseCostsWithoutProximity extraction.
/// - SR12-DiploMinors-3: Paired action_views/ recording covers minor_action (pre_action, post_accept, post_reject,
///   post_pending) and SR-12 IL facts (no native Bribe/Praise minor orders exist; Assimilate is a MinorTreaty).
/// - SR12-DiploMinors-4: Minor panels display Assimilate cost, InvestmentTiers, RentableArmies (duration/defender/roster),
///   and fail-closed unknown rent eligibility when LiveRentQuote is unavailable.
/// - SR12-DiploMinors-5: Owned SR-12 files obey line caps, pure LF, zero BOM, C# 7.3 net472 safety, balanced delimiters, and strict purity.
/// </summary>
public static class SR12DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-DiploMinors-1: Rent quotes and minor patronage bonuses marshal safely onto Sandbox sync thread", () =>
        {
            string repo = FindRepoRoot();
            string minors = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs");
            string props = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs");
            string diploL1 = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");

            Assert(minors.Contains("TryFillRentArmyFailuresSafe(", StringComparison.Ordinal) &&
                   minors.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread", StringComparison.Ordinal) &&
                   minors.Contains("DiplomacyL1Access.TryFillRentArmyFailures(viewerEmpireIndex, minorArmyGuid", StringComparison.Ordinal) &&
                   minors.Contains("DiplomacyL1Access.TryGetSimMinorAndViewerRelation(minorEmpireIndex, viewerEmpireIndex", StringComparison.Ordinal) &&
                   minors.Contains("u.HealthRatio.Value >= 0f", StringComparison.Ordinal) &&
                   props.Contains("TryFillRentArmyFailuresSafe(me.EmpireIndex, ma.SimulationEntityGUID", StringComparison.Ordinal),
                "Minor rent quotes and patronage bonuses must marshal onto Sandbox sync thread and guard negative HP ratios.");

            Assert(minors.Contains("bool canTrade = allowInvest && (viewerPerm & MinorPermission.TradeResources) != 0;", StringComparison.Ordinal) &&
                   minors.Contains("bool canRent = allowInvest && (viewerPerm & MinorPermission.RentArmy) != 0;", StringComparison.Ordinal) &&
                   minors.Contains("MinorTreaty.Puppet", StringComparison.Ordinal) &&
                   diploL1.Contains("SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal),
                "Existing AllowInvestment+Trade/Rent gates, Puppet-only competitor rule, and L1 sync guard must hold.");
        });

        run("SR12-DiploMinors-2: MinorQuotes.PatronageQuote marshals off-sync callers and keeps Assimilate base cost", () =>
        {
            string repo = FindRepoRoot();
            string quotes = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/MinorQuotes.cs");
            string pSrc = quotes[quotes.IndexOf("internal static bool PatronageQuote(", StringComparison.Ordinal)..];
            Assert(pSrc.Contains("MetaEraL1Facts.IsOnSandboxSyncThreadSafe()", StringComparison.Ordinal) &&
                   pSrc.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread", StringComparison.Ordinal) &&
                   pSrc.Contains("TryContact(patronIdx,partnerIdx,out freshPatron,out freshPartner)", StringComparison.Ordinal) &&
                   quotes.Contains("output.EnactTreatyBaseCostsWithoutProximity", StringComparison.Ordinal) &&
                   quotes.Contains("output.EnactTreatyCostsExact.Add(price);", StringComparison.Ordinal),
                "MinorQuotes.PatronageQuote must marshal off-sync callers via primitive IDs while retaining Assimilate base cost.");
        });

        run("SR12-DiploMinors-3: minor_action routes through paired action_views/ capture pipeline", () =>
        {
            string repo = FindRepoRoot();
            string handler = ReadRepo(repo, "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            Assert(handler.Contains("\"minor_action\"", StringComparison.Ordinal) &&
                   handler.Contains("\"pre_action\"", StringComparison.Ordinal) &&
                   handler.Contains("\"post_pending\"", StringComparison.Ordinal) &&
                   handler.Contains("\"post_reject\"", StringComparison.Ordinal) &&
                   handler.Contains("\"post_accept\"", StringComparison.Ordinal),
                "SimulationOrderToolHandler must cover minor_action with paired pre/post action_views stages.");

            string orders = ReadRepo(repo, "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");
            Assert(orders.Contains("new OrderPatronizeMinorEmpire", StringComparison.Ordinal) &&
                   orders.Contains("new OrderEnactTreatyMinorEmpire", StringComparison.Ordinal) &&
                   !orders.Contains("OrderBribeMinor", StringComparison.Ordinal) &&
                   !orders.Contains("OrderPraiseMinor", StringComparison.Ordinal),
                "Native minor orders must map to OrderPatronizeMinorEmpire / OrderEnactTreatyMinorEmpire (no fake Bribe/Praise orders).");
        });

        run("SR12-DiploMinors-4: Minor panel displays Assimilate cost, InvestmentTiers, mercenary roster, and fail-closed unknown rent", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", GameId = "sr12-m-g", LoadId = "sr12-m-l",
                    EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 17, SandboxFrame = 120, IsAlive = true
                },
                Economy = new EconomyAndResourcesState { MoneyStock = 600f, MoneyStockExact = 600m, InfluenceStock = 900f, InfluenceStockExact = 900m },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto>
                    {
                        new()
                        {
                            MinorEmpireIndex = 5, Name = "Harappans", Status = "Zenith", EraIndex = 1,
                            IsPeaceful = true, RemainingLifeTurns = 22f, RemainingLifeTurnsExact = 22m,
                            CurrentPermission = "AllowInvestment, RentArmy", PatronizeFailures = "None",
                            TerritoryIndices = new List<int> { 9 },
                            InvestmentTiers = new List<MinorInvestmentTierDto>
                            {
                                new() { Currency = "Money", Tier = "Low", Cost = 20f, CostExact = 20m, PatronageGain = 1f, PatronageGainExact = 1m }
                            },
                            EnactedTreatiesKnown = true, EnactedTreatiesCount = 2,
                            EnactedTreaties = new List<string> { "OpenContact", "MercenaryCharter" },
                            LiveTreatyQuotes = true,
                            EnactTreatyFailures = new List<string> { "Assimilate=MinorPatronizationNotHighEnough" },
                            EnactTreatyCosts = new List<float?> { 480f },
                            EnactTreatyCostsExact = new List<decimal?> { 480m },
                            EnactTreatyBaseCostsWithoutProximity = new Dictionary<string, decimal> { ["Assimilate"] = 600m },
                            RentableArmies = new List<RentableMercenaryArmyDto>
                            {
                                new()
                                {
                                    ArmyGuid = 777UL, Column = 5, Row = 6, UnitCount = 2,
                                    RentCost = 140f, RentCostExact = 140m, CanRentNow = null,
                                    RentDurationTurns = 10, IsDefenderArmy = false,
                                    Units = new List<MercenaryUnitSummaryDto>
                                    {
                                        new() { DefinitionName = "Unit_Spearman", LocalizedName = "Spearman", HealthPercent = 85f, CombatStrengthExact = 22m }
                                    }
                                }
                            }
                        }
                    }
                }
            };

            string panel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
            Assert(panel.Contains("Money/Low 20 => 1", StringComparison.Ordinal) &&
                   panel.Contains("Assimilate(cost=`480` Inf (baseNoProx=`600`), flags=`MinorPatronizationNotHighEnough`)", StringComparison.Ordinal) &&
                   panel.Contains("Current rental eligibility unknown", StringComparison.Ordinal) &&
                   panel.Contains("Duration=10t", StringComparison.Ordinal) &&
                   panel.Contains("(`Unit_Spearman`)(85%HP, Str=22)", StringComparison.Ordinal) &&
                   panel.Contains("Spearman", StringComparison.Ordinal) &&
                   !panel.Contains("READY (CanRent=True)", StringComparison.Ordinal),
                "Minors panel failed to render Assimilate baseNoProx, tier gain, roster, or fail-closed unknown rent:\n" + panel);
        });

        run("SR12-DiploMinors-5: Owned SR-12 files obey line caps, pure LF, zero BOM, C# 7.3 net472 safety, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool BridgeFile)[]
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs", 480, true),
                ("src/HumankindLLMBridge/Extractors/MinorQuotes.cs", 960, true),
                ("src/HumankindArena.Orchestrator/Tests/SR12DiploMinorsTests.cs", 1000, false)
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not contain UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");

                string raw = Encoding.UTF8.GetString(bytes);
                string code = StripCommentsAndStrings(raw);
                Assert(CountDelta(code, '{', '}') == 0 &&
                       CountDelta(code, '(', ')') == 0 &&
                       CountDelta(code, '[', ']') == 0,
                    entry.Rel + " has unbalanced delimiters.");
                string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1\b"), entry.Rel + " must not use = -1.");
                Assert(!Regex.IsMatch(noComments, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
                Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
                if (entry.BridgeFile)
                {
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains(".Contains(\"NoCity\", StringComparison", StringComparison.Ordinal),
                        entry.Rel + " violated Bridge purity or net472 safety.");
                }
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            if (i + 1 < n && source[i] == '/' && source[i + 1] == '/')
                while (i < n && source[i] != '\n') i++;
            else if (i + 1 < n && source[i] == '/' && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
            }
            else if (source[i] == '"' || (source[i] == '$' && i + 1 < n && source[i + 1] == '"'))
            {
                bool interp = source[i] == '$';
                i += interp ? 2 : 1;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (interp && source[i] == '{' && i + 1 < n && source[i + 1] != '{')
                    {
                        sb.Append('(');
                        int depth = 1;
                        i++;
                        while (i < n && depth > 0)
                        {
                            if (source[i] == '{') { depth++; sb.Append('{'); }
                            else if (source[i] == '}') { depth--; sb.Append(depth > 0 ? '}' : ')'); }
                            else sb.Append(source[i]);
                            i++;
                        }
                    }
                    else if (source[i] == '"') { i++; break; }
                    else i++;
                }
            }
            else if (source[i] == '\'')
            {
                i++;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (source[i] == '\'') { i++; break; }
                    else i++;
                }
            }
            else sb.Append(source[i++]);
        }
        return sb.ToString();
    }

    private static int CountDelta(string code, char open, char close)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == open) depth++;
            else if (code[i] == close) depth--;
        }
        return depth;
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
            throw new InvalidOperationException("SR12-DiploMinors assertion failed: " + message);
    }
}
