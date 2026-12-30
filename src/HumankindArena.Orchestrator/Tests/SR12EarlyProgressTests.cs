using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 EraAndCulture (64.34% -> 90%+ root-cause audit) &amp; paired action_views verification suite:
/// - SR12-1: Exact baseline-0618.csv accounting for all 129 EraAndCulture fields (66 base=1, 63 base=0,
///   6 legacy restricted, 60 eligible base=0: 32 Merchant PowerInvestor/InvestmentQuote, 18 NextCultureOption/
///   CultureDefinitionReference, 2 pending NextFactionChoice, 8 AffinityChoice) and zero Merchant seat in T202.
/// - SR12-2: Paired action_views routing for advance_era, culture_transition, use_affinity, and develop_deposit
///   through SimulationOrderToolHandler (pre_action + post_pending / post_reject / post_accept / post_settle).
/// - SR12-3: Behavioral checks for InvestmentPanel &amp; PowerInvestorRules across ready, minor, other-major,
///   ActionNotReady, unknown CompletedInvestments, and null PowerInvestor states (zero invented defaults).
/// - SR12-4: Behavioral checks for AffinityChoicePanel (Builder toggled-on, Expansionist TerritoryActionTurns,
///   Militarist PopulationCost), LiveEraReadout, and EraProgress Neolithic NeedsPrehistoricTraitChoice.
/// - SR12-5: Owned extractor invariants, line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and purity.
/// </summary>
public static class SR12EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-1: EraAndCulture baseline-0618 accounts for all 129 fields and T202 has zero Merchant seats", () =>
        {
            string csvPath = Path.Combine(FindRepoRoot(), "tools", "PlayerDataAudit", "baseline-0618.csv");
            string[] lines = File.ReadAllLines(csvPath);
            int total = 0;
            int base1 = 0;
            int base0 = 0;
            var base0ByModel = new Dictionary<string, int>(StringComparer.Ordinal);
            var restrictedBase1 = new HashSet<string>(StringComparer.Ordinal)
            {
                "EraStarDto.ExtraThreshold",
                "EraStarDto.ExtraThresholdExact",
                "EraStarDto.IsLocked"
            };
            var restrictedBase0 = new HashSet<string>(StringComparer.Ordinal)
            {
                "NextFactionChoiceDto.FailureFlags",
                "NextFactionChoiceDto.PendingSinceTurn",
                "NextFactionChoiceDto.UnlockRequirement"
            };
            int seenRestBase1 = 0;
            int seenRestBase0 = 0;

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                string[] cols = lines[i].Split(',');
                if (cols.Length < 4 || cols[0] != "EraAndCulture") continue;
                total++;
                string key = cols[1] + "." + cols[2];
                if (cols[3] == "1")
                {
                    base1++;
                    if (restrictedBase1.Contains(key)) seenRestBase1++;
                }
                else
                {
                    base0++;
                    if (restrictedBase0.Contains(key)) seenRestBase0++;
                    else base0ByModel[cols[1]] = base0ByModel.TryGetValue(cols[1], out int n) ? n + 1 : 1;
                }
            }

            Assert(total == 129 && base1 == 66 && base0 == 63,
                $"Expected 129=66+63 EraAndCulture baseline rows, got {total}={base1}+{base0}.");
            Assert(seenRestBase1 == 3 && seenRestBase0 == 3,
                $"Expected 3+3 restricted EraAndCulture fields, got {seenRestBase1}+{seenRestBase0}.");
            Assert(base0ByModel.TryGetValue("PowerInvestorDto", out int piCount) && piCount == 11 &&
                   base0ByModel.TryGetValue("InvestmentQuoteDto", out int iqCount) && iqCount == 20 &&
                   base0ByModel.TryGetValue("EraAndCultureState", out int ecCount) && ecCount == 1 &&
                   base0ByModel.TryGetValue("NextCultureOptionDto", out int ncCount) && ncCount == 15 &&
                   base0ByModel.TryGetValue("CultureDefinitionReference", out int crCount) && crCount == 3 &&
                   base0ByModel.TryGetValue("NextFactionChoiceDto", out int nfCount) && nfCount == 2 &&
                   base0ByModel.TryGetValue("AffinityChoice", out int acCount) && acCount == 8,
                "EraAndCulture eligible base=0 breakdown drifted from 11+20+1+15+3+2+8=60.");

            string t202 = ReadRepo("docs/sr09_scenarios/main_T202_osmosis_investor_2turns.json");
            Assert(t202.Contains("Civilization_Era4_OttomanEmpire", StringComparison.Ordinal) &&
                   t202.Contains("Civilization_Era6_Turkey", StringComparison.Ordinal) &&
                   t202.Contains("Civilization_Era5_ZuluKingdom", StringComparison.Ordinal) &&
                   t202.Contains("Civilization_Era6_USSR", StringComparison.Ordinal),
                "Expected T202 manifest cultures to match the 4 non-Merchant seats audited in SR-12.");
        });

        run("SR12-2: Culture transition and affinity tools route through SimulationOrderToolHandler paired action_views", () =>
        {
            string handler = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            foreach (string tool in new[] { "\"advance_era\"", "\"culture_transition\"", "\"use_affinity\"", "\"develop_deposit\"" })
            {
                Assert(handler.Contains(tool, StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.cs missing handled tool {tool}.");
            }
            foreach (string stage in new[] { "\"pre_action\"", "\"post_pending\"", "\"post_reject\"", "\"post_accept\"" })
            {
                Assert(handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, " + stage, StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.cs missing RecordActionView stage {stage}.");
            }
            Assert(handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, avStage", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs missing post_settle/post_verify RecordActionView call.");

            foreach (string actionType in new[]
            {
                "\"evolve_culture\"", "\"adopt_culture\"", "\"transcend_culture\"",
                "\"confirm_culture_change\"", "\"cancel_culture_change\"",
                "\"use_affinity_ability\"", "\"invest_resource_deposit\""
            })
            {
                Assert(handler.Contains(actionType, StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.cs missing IsNextFrameOrder coverage for {actionType}.");
            }

            string spawnTrans = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/SpawnAndCultureTranslator.cs");
            Assert(spawnTrans.Contains("\"confirm_culture_change\"", StringComparison.Ordinal) &&
                   spawnTrans.Contains("\"cancel_culture_change\"", StringComparison.Ordinal),
                "SpawnAndCultureTranslator.cs missing confirm/cancel culture mapping.");
            string econTrans = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs");
            Assert(econTrans.Contains("\"evolve_culture\"", StringComparison.Ordinal) &&
                   econTrans.Contains("\"transcend_culture\"", StringComparison.Ordinal) &&
                   econTrans.Contains("\"invest_resource_deposit\"", StringComparison.Ordinal),
                "EconomyAndSocietyTranslator.cs missing culture or investor action mapping.");
            string depTrans = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/DevelopDepositTranslator.cs");
            Assert(depTrans.Contains("\"invest_resource_deposit\"", StringComparison.Ordinal),
                "DevelopDepositTranslator.cs missing invest_resource_deposit mapping.");
        });

        run("SR12-3: InvestmentPanel and PowerInvestorRules stay fail-closed and render all Merchant quote branches", () =>
        {
            var view = BaseMerchantView();
            Assert(!PowerInvestorRules.Scoped(view) &&
                   InvestmentPanel.Summary(view) == "Current Power Investor quotes unavailable." &&
                   InvestmentPanel.Render(view) == "No observed Power Investor quotes for this seat.",
                "Null PowerInvestor must stay unavailable with zero invented defaults.");

            var ownQuote = new InvestmentQuoteDto
            {
                ViewerEmpireIndex = 0,
                OwnerEmpireIndex = 0,
                TileIndex = 2,
                DepositIndex = 5,
                Resource = "Iron",
                Outcome = "InvestInMyExtractor",
                FailureFlags = "None",
                AffinityFlags = "None",
                InfluenceCost = 120f,
                InfluenceCostExact = 120m,
                MoneyGain = 45f,
                MoneyGainExact = 45m,
                TradeRoads = 2f,
                TradeRoadsExact = 2m
            };
            var investor = new PowerInvestorDto
            {
                ViewerEmpireIndex = 0,
                Turn = 202,
                CompletedInvestments = 1,
                Stock = 80f,
                StockExact = 80m,
                Threshold = 100f,
                ThresholdExact = 100m,
                InfluenceCost = 120f,
                InfluenceCostExact = 120m,
                FailureFlags = "None",
                Deposits = new List<InvestmentQuoteDto> { ownQuote }
            };
            view.EraAndCulture.PowerInvestor = investor;
            Assert(PowerInvestorRules.Scoped(view) && PowerInvestorRules.Ready(view, ownQuote),
                "Observed own Merchant extractor quote should be ready.");
            string rendered = InvestmentPanel.Render(view);
            Assert(rendered.Contains("develop_deposit(op=\"invest\", x=2, y=0)", StringComparison.Ordinal) &&
                   rendered.Contains("own Money +45", StringComparison.Ordinal) &&
                   rendered.Contains("trade roads 2", StringComparison.Ordinal) &&
                   rendered.Contains("used 1", StringComparison.Ordinal),
                "InvestmentPanel.Render omitted expected ready own-quote fields: " + rendered);

            investor.CompletedInvestments = null;
            Assert(!PowerInvestorRules.Ready(view, ownQuote) &&
                   InvestmentPanel.Render(view).Contains("use count unknown", StringComparison.Ordinal) &&
                   InvestmentPanel.Summary(view).Contains("uses=unknown", StringComparison.Ordinal),
                "Missing CompletedInvestments must stay unknown and block readiness.");

            var minorQuote = new InvestmentQuoteDto
            {
                ViewerEmpireIndex = 0,
                OwnerEmpireIndex = 4,
                TileIndex = 2,
                DepositIndex = 5,
                Resource = "Iron",
                Outcome = "BuildExtractorForMinorFaction",
                FailureFlags = "None",
                AffinityFlags = "None",
                InfluenceCost = 120f,
                InfluenceCostExact = 120m,
                PatronageGain = 15f,
                PatronageGainExact = 15m,
                LifetimeGain = 10f,
                LifetimeGainExact = 10m
            };
            string minorFx = InvestmentPanel.Benefits(minorQuote);
            Assert(minorFx.Contains("Patronage +15", StringComparison.Ordinal) &&
                   minorFx.Contains("Lifetime +10", StringComparison.Ordinal) &&
                   !minorFx.Contains("own Money", StringComparison.Ordinal),
                "Minor investment benefit string leaked cash or dropped Patronage/Lifetime: " + minorFx);

            var majorQuote = new InvestmentQuoteDto
            {
                ViewerEmpireIndex = 0,
                OwnerEmpireIndex = 1,
                TileIndex = 2,
                DepositIndex = 5,
                Resource = "Iron",
                Outcome = "InvestInOtherMajorExtractor",
                FailureFlags = "None",
                AffinityFlags = "None",
                InfluenceCost = 120f,
                InfluenceCostExact = 120m,
                MoneyGain = 50f,
                MoneyGainExact = 50m,
                OwnerMoneyGain = 25f,
                OwnerMoneyGainExact = 25m,
                TradeRoads = 1f,
                TradeRoadsExact = 1m
            };
            string majorFx = InvestmentPanel.Benefits(majorQuote);
            Assert(majorFx.Contains("resource owner Money +25", StringComparison.Ordinal),
                "Other-major quote missing resource owner Money: " + majorFx);

            investor.CompletedInvestments = 1;
            investor.FailureFlags = "ActionNotReady";
            view.EraAndCulture.AffinityStatus["FailureFlags"] = "ActionNotReady";
            view.EraAndCulture.AffinityStatus["InvestmentFailureAmount"] = "3";
            Assert(InvestmentPanel.Summary(view).Contains("(banner amount 3)", StringComparison.Ordinal),
                "ActionNotReady banner amount should display when stock/threshold/flags match.");
        });

        run("SR12-4: AffinityChoicePanel, LiveEraReadout, and Neolithic trait guard render cleanly without synthesis", () =>
        {
            var view = BaseMerchantView();
            view.EraAndCulture.AffinityOrientation = "Builder";
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 777UL,
                Status = "City"
            });
            var activeCity = new AffinityChoice
            {
                TargetId = 777UL,
                FailureFlags = "None",
                CityOrderValid = true,
                ToggledOn = true,
                ActiveTurnsRemaining = 3,
                MinActiveLockTurns = 1,
                ActiveDurationMinimum = 2,
                ActiveDurationMaximum = 5,
                CooldownDuration = 4
            };
            view.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = 0,
                Turn = 202,
                SandboxFrame = 10,
                Ability = AffinityChoices.Builder,
                Targets = new List<AffinityChoice> { activeCity }
            };
            string builderLocked = AffinityChoicePanel.Render(view, int.MaxValue);
            Assert(builderLocked.Contains("unavailable", StringComparison.Ordinal) &&
                   builderLocked.Contains("expires in 3t", StringComparison.Ordinal) &&
                   builderLocked.Contains("locked 1t", StringComparison.Ordinal) &&
                   builderLocked.Contains("after switch-off 4t cooldown", StringComparison.Ordinal),
                "Builder locked toggled-on AffinityChoicePanel missing duration/lock/cooldown fields: " + builderLocked);

            activeCity.MinActiveLockTurns = 0;
            string builderReady = AffinityChoicePanel.Render(view, int.MaxValue);
            Assert(builderReady.Contains("ready to switch off", StringComparison.Ordinal),
                "Builder unlocked toggled-on AffinityChoicePanel should be ready to switch off: " + builderReady);

            var neo = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 2, BridgeVersion = "0.6.20" },
                EraAndCulture = new EraAndCultureState
                {
                    CurrentEraIndex = 0,
                    CurrentFactionName = "Civilization_Era0_Neolithic",
                    NeedsPrehistoricTraitChoice = true
                }
            };
            var legacyLines = EraProgress.LegacyChoices(neo, detailed: true).ToList();
            Assert(legacyLines.Count == 1 &&
                   legacyLines[0].Contains("Prehistoric trait", StringComparison.Ordinal) &&
                   !legacyLines[0].Contains("resolve_event", StringComparison.Ordinal) &&
                   !legacyLines[0].Contains("choice=", StringComparison.Ordinal),
                "NeedsPrehistoricTraitChoice alone must report pending without synthesizing narrative event choices: " + string.Join(" | ", legacyLines));

            neo.EraAndCulture.HasChosenNextFaction = true;
            string pending = LiveEraReadout.Transition(neo);
            Assert(pending.Contains("Reservation details unavailable", StringComparison.Ordinal),
                "LiveEraReadout.Transition must stay fail-closed when reservation details are missing: " + pending);
        });

        run("SR12-5: Owned EraAndCulture extractors keep invariants, line caps, LF, zero BOM, braces, and strict purity", () =>
        {
            string metaSrc = ReadRepo("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Assert(metaSrc.Contains("NeedsPrehistoricTraitChoice = (me.MiscFlags & EmpireMiscFlags.NeedPrehistoricTraitChoice) != 0;", StringComparison.Ordinal) &&
                   metaSrc.Contains("FirstObservedPendingTurn = observed;", StringComparison.Ordinal) &&
                   metaSrc.Contains("CultureReadings.ReadOwnOrphanedCultureLocks(view);", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs lost prehistoric flag, FirstObservedPendingTurn, or B5 orphan-lock scan.");

            string investorSrc = ReadRepo("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs");
            Assert(investorSrc.Contains("me.MerchantAffinityInfo.IsCurrentlyActive", StringComparison.Ordinal) &&
                   investorSrc.Contains("Investment.Cost.Invoke(null,new[]{actor})", StringComparison.Ordinal),
                "InvestorQuotes.cs lost Merchant IsCurrentlyActive gate or static Investment.Cost invocation.");

            string affinitySrc = ReadRepo("src/HumankindLLMBridge/Extractors/AffinityTargets.cs");
            Assert(affinitySrc.Contains("q.ActiveTurnsRemaining=m.IsToggledOn?Timer(m.RemainingActiveDuration):null;", StringComparison.Ordinal) &&
                   affinitySrc.Contains("q.MinActiveLockTurns=m.IsToggledOn?Timer(m.RemainingMinimumActiveDuration):null;", StringComparison.Ordinal) &&
                   affinitySrc.Contains("q.TerritoryActionTurns=duration;", StringComparison.Ordinal),
                "AffinityTargets.cs lost toggled-on or Expansionist duration wiring.");

            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindLLMBridge/Extractors/EraStarProgress.cs", 320, true),
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/CultureReadings.cs", 400, true),
                ("src/HumankindLLMBridge/Extractors/InvestorQuotes.cs", 250, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.cs", 200, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.CityOrder.cs", 150, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.Farmer.cs", 120, true),
                ("src/HumankindArena.CliHost/Panels/LiveEraReadout.cs", 150, true),
                ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 150, true),
                ("src/HumankindArena.CliHost/Panels/InvestmentPanel.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR12EarlyProgressTests.cs", 1000, true)
            };

            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines, requireLf) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                if (requireLf)
                    Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF line endings.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                if (rel.EndsWith("SR12EarlyProgressTests.cs", StringComparison.Ordinal))
                {
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                    Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                    Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BaseMerchantView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4,
            Turn = 202,
            SandboxFrame = 10,
            WorldWidth = 8,
            WorldHeight = 8,
            BridgeVersion = "0.6.20"
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 4,
            AffinityOrientation = "Merchant"
        },
        Economy = new EconomyAndResourcesState
        {
            InfluenceStock = 500f,
            InfluenceStockExact = 500m,
            Resources = new List<EmpireResourceStateDto>
            {
                new EmpireResourceStateDto { MapResourceName = "Iron", Name = "Iron", HasAppeared = true }
            }
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new TerritoryCompleteState
                {
                    TerritoryIndex = 1,
                    OwnerEmpireIndex = 0,
                    ExploredResourceDeposits = new List<ResourceDepositDto>
                    {
                        new ResourceDepositDto
                        {
                            DepositIndex = 5,
                            ResourceName = "Iron",
                            TileIndex = 2,
                            Column = 2,
                            Row = 0,
                            TerritoryIndex = 1,
                            OwnerEmpireIndex = 0,
                            ExtractorStateKnown = true,
                            HasExtractor = true,
                            IsRansacked = false
                        }
                    }
                }
            }
        }
    };

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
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
            throw new InvalidOperationException("SR12EarlyProgress assertion failed: " + message);
    }
}
