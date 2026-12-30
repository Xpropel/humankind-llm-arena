using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 city/economy audit verification suite (0.6.16 vs 0.6.20 ledger + R15 deposit read-write race):
/// - SR18-CE-1: RenderEconomyPanelForPolicy preserves 0.6.16 legacy ledger reconciliation while 0.6.20 PlayerLedger
///   intentionally omits client-reconstructed Empire Money Ledger Breakdown, emits all native Money Breakdown modifiers
///   (12 EmpMod + 12 SettleMod), excludes Effect_Vassal_Tribute from OtherMoneyLines (shown once as its own bullet),
///   and scales Top Military Upkeep from 6/8 (+2 more) under Legacy80K to 8/8 under HighCapacity1M70.
/// - SR18-CE-2 (R15): OutpostPurchase.Review/Match and every deposit review caller (DevelopDepositTranslator,
///   SettlementAndEconomyValidator, DepositOrders, CityPurchaseReadback, SameFramePurchase, SelectedPaymentObservation,
///   ActionFailureDiagnostics.FlagEcho) fail closed on expired/mismatched/altered tokens with zero silent token rewrite.
/// - SR18-CE-3 (R15): BuyoutEvidence and DepositEvidence classify stale/altered/timeout/canceled/incomplete deposit
///   orders as PendingOrUnverified or Failed (never Applied), and PendingBuyoutReadback never misfires on deposit buyouts.
/// - SR18-CE-4: Line caps, EOL integrity (LF on LF-native files), zero BOM, balanced braces, and strict-gate purity
///   across SR18CityEconTests.cs and audited SR-18 files.
/// </summary>
public static class SR18CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-CE-1: 0.6.16 vs 0.6.20 economy ledger matches PlayerLedger contract and keeps 12+12 native modifiers & 8/8 HiCap upkeep", () =>
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var helperType = typeof(SR02CityEconTests);
            T Call<T>(string name, params object[] args) => (T)helperType.GetMethod(name, flags)!.Invoke(null, args)!;

            EmpireCompleteHumanView BuildLedgerFixture(string version, bool includeTribute)
            {
                var v = Call<EmpireCompleteHumanView>("MakeBaseView", version, 20, 20);
                var ec = v.Economy;
                ec.MoneyStock = 500f;
                ec.MoneyStockExact = 500m;
                ec.MoneyNet = 250f;
                ec.MoneyNetExact = 250m;
                ec.UnitCollectionUpkeep = 800f;
                ec.UnitCollectionUpkeepExact = 800m;
                ec.TradeUpkeep = 0f;
                ec.TradeUpkeepExact = 0m;
                v.Settlements.Add(Call<SettlementCompleteState>("MakeCity", 2100UL, "Nineveh", 0));
                for (int i = 1; i <= 8; i++)
                {
                    v.Military.OwnArmies.Add(new ArmyCompleteState
                    {
                        ArmyGuid = (ulong)(30000 + i),
                        OwnerEmpireIndex = 0,
                        Column = i,
                        Row = 2,
                        UnitsTotalCount = 1,
                        Upkeep = 100f - i,
                        UpkeepExact = 100m - i
                    });
                }
                for (int i = 1; i <= 12; i++)
                {
                    ec.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                    {
                        Label = $"SettleMod_{i:00}",
                        DescriptorName = $"SettleMod_{i:00}",
                        SourceType = "Settlement",
                        Operation = "Add",
                        Gain = 10f + i,
                        GainExact = 10m + i
                    });
                    ec.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                    {
                        Label = $"EmpMod_{i:00}",
                        DescriptorName = $"EmpMod_{i:00}",
                        SourceType = "MajorEmpire",
                        Operation = "Add",
                        Gain = 5f + i,
                        GainExact = 5m + i
                    });
                }
                if (includeTribute)
                {
                    ec.MoneyBreakdown.Add(new PropertyBreakdownLineDto
                    {
                        Label = "Effect_Vassal_Tribute",
                        DescriptorName = "Effect_Vassal_Tribute",
                        SourceType = "MajorEmpire",
                        Operation = "Add",
                        Gain = 42f,
                        GainExact = 42m
                    });
                }
                return v;
            }

            var v0616 = BuildLedgerFixture("0.6.16", includeTribute: false);
            var v0620 = BuildLedgerFixture("0.6.20", includeTribute: true);
            Assert(!TreasuryReading.PlayerLedger(v0616), "0.6.16 must use legacy ledger path.");
            Assert(TreasuryReading.PlayerLedger(v0620), "0.6.20 must use PlayerLedger path.");

            string legacyLow = EnginePanelInspector.RenderEconomyPanelForPolicy(v0616, null, PromptBudgetPolicy.Legacy80K);
            string legacyHi = EnginePanelInspector.RenderEconomyPanelForPolicy(v0616, null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legacyLow.Contains("- **Empire Money Ledger Breakdown**:", StringComparison.Ordinal) &&
                   legacyLow.Contains(", +2 more", StringComparison.Ordinal) &&
                   !legacyLow.Contains("armyId=30008", StringComparison.Ordinal),
                "0.6.16 Legacy80K must keep legacy ledger breakdown and Top-6 military upkeep.");
            Assert(legacyHi.Contains("- **Empire Money Ledger Breakdown**:", StringComparison.Ordinal) &&
                   !Regex.IsMatch(legacyHi, @"\+\d+ more", RegexOptions.CultureInvariant) &&
                   legacyHi.Contains("armyId=30008", StringComparison.Ordinal),
                "0.6.16 HighCapacity1M70 must expand all 12+12 modifiers and all 8 armies.");

            string liveLow = EnginePanelInspector.RenderEconomyPanelForPolicy(v0620, null, PromptBudgetPolicy.Legacy80K);
            string liveHi = EnginePanelInspector.RenderEconomyPanelForPolicy(v0620, null, PromptBudgetPolicy.HighCapacity1M70);
            Assert(!liveLow.Contains("Empire Money Ledger Breakdown", StringComparison.Ordinal) &&
                   !liveHi.Contains("Empire Money Ledger Breakdown", StringComparison.Ordinal),
                "0.6.20 PlayerLedger must intentionally omit client-reconstructed Empire Money Ledger Breakdown.");

            foreach (string text in new[] { liveLow, liveHi })
            {
                string moneyLine = text.Split('\n').FirstOrDefault(l => l.Contains("- **Money Breakdown (Engine Native Modifiers)**:", StringComparison.Ordinal)) ?? string.Empty;
                Assert(moneyLine.Length > 0, "0.6.20 must render Money Breakdown (Engine Native Modifiers).");
                for (int i = 1; i <= 12; i++)
                {
                    Assert(moneyLine.Contains($"EmpMod_{i:00}", StringComparison.Ordinal) &&
                           moneyLine.Contains($"SettleMod_{i:00}", StringComparison.Ordinal),
                        $"0.6.20 Money Breakdown dropped modifier index {i:00}.");
                }
                Assert(!moneyLine.Contains("Effect_Vassal_Tribute", StringComparison.Ordinal),
                    "0.6.20 OtherMoneyLines must exclude Effect_Vassal_Tribute to avoid double display.");
                Assert(text.Contains("- **Vassal Tribute Received**: `+42.0/t` (included in MoneyNet).", StringComparison.Ordinal),
                    "0.6.20 PlayerLedger must render Vassal Tribute Received once as its own bullet.");
            }

            Assert(liveLow.Contains(", +2 more", StringComparison.Ordinal) && !liveLow.Contains("armyId=30008", StringComparison.Ordinal),
                "0.6.20 Legacy80K Top Military Upkeep must stay capped at 6/8 (+2 more).");
            Assert(!Regex.IsMatch(liveHi, @"\+\d+ more", RegexOptions.CultureInvariant) && liveHi.Contains("armyId=30008", StringComparison.Ordinal),
                "0.6.20 HighCapacity1M70 Top Military Upkeep must include all 8/8 positive-upkeep armies.");
            Assert(TreasuryReading.OtherMoneyLines(v0620)?.Count == 24,
                "0.6.20 OtherMoneyLines must retain exactly all 24 non-tribute modifiers.");
        });

        run("SR18-CE-2 (R15): OutpostPurchase review token fails closed on race/expiry with zero silent rewrite across all callers", () =>
        {
            string root = FindRepoRoot();
            string depositOrders = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/DepositOrders.cs"));
            string translator = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/DevelopDepositTranslator.cs"));
            string validator = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs"));
            string readback = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/CityPurchaseReadback.cs"));
            string sameFrame = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/SameFramePurchase.cs"));
            string selected = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/SelectedPaymentObservation.cs"));
            string flagEcho = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.FlagEcho.cs"));

            Assert(depositOrders.Contains("if (liveReview!=review)", StringComparison.Ordinal) &&
                   depositOrders.Contains("DepositReviewChanged:", StringComparison.Ordinal) &&
                   depositOrders.Contains("DepositSyncDispatchUnavailable:", StringComparison.Ordinal) &&
                   depositOrders.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   depositOrders.Contains("InvestorGuard.Review(meter,latest,build)==review", StringComparison.Ordinal) &&
                   depositOrders.Contains("PostBuyout(seat,turn,id,type,purchase,Current)", StringComparison.Ordinal) &&
                   !depositOrders.Contains("[\"review\"]=", StringComparison.Ordinal) &&
                   !depositOrders.Contains("[\"review\"] =", StringComparison.Ordinal),
                "DepositOrders must verify review on Sandbox sync thread before and during dispatch with zero token rewrite.");
            Assert(translator.Contains("if (review==\"\")return (\"ERROR [DepositIdentity]", StringComparison.Ordinal) &&
                   validator.Contains("if (option==null)return \"ERROR [DepositQuoteChanged]", StringComparison.Ordinal) &&
                   validator.Contains("ERROR [DepositBuyoutUnavailable]", StringComparison.Ordinal) &&
                   readback.Contains("OutpostPurchase.Match(before,args,out _) is not {} selected", StringComparison.Ordinal) &&
                   sameFrame.Contains("OutpostPurchase.Match(v,a,out var own) is not {} option", StringComparison.Ordinal) &&
                   selected.Contains("OutpostPurchase.Match(input,args,out ulong id) is not {} prior", StringComparison.Ordinal) &&
                   flagEcho.Contains("var reviewed=OutpostPurchase.Match(view,p,out var city);", StringComparison.Ordinal),
                "Every Orchestrator review caller must fail closed through OutpostPurchase.Match.");

            var opt = new DepositDevelopmentOptionDto
            {
                DepositIndex = 17,
                TileIndex = 42,
                Column = 2,
                Row = 2,
                TerritoryIndex = 3,
                ResourceName = "Copper",
                ExtractorDefinitionName = "Extension_Base_Copper",
                AlreadyExtracted = false,
                CatalogMatchCount = 1,
                SimulationCatalogMatchCount = 1,
                IsPlacementValid = true,
                CanBuyWithMoney = true,
                CanBuyWithInfluence = true,
                CanBuyWithPopulation = false,
                CanAffordMoney = true,
                MoneyTotalCost = 120f,
                MoneyTotalExact = 120m
            };
            string token = OutpostPurchase.Review(0, 147, 500UL, opt, "Money");
            Assert(token.Length == 64, "Valid OutpostPurchase.Review must return a 64-hex SHA-256 token.");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 147, SandboxFrame = 10, BridgeVersion = "0.6.20" },
                Settlements = new List<SettlementCompleteState>
                {
                    new SettlementCompleteState
                    {
                        SettlementGuid = 500UL,
                        Status = "Camp",
                        DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto> { opt }
                    }
                }
            };
            var args = new Dictionary<string, string>
            {
                ["settlementGuid"] = "500",
                ["tileIndex"] = "42",
                ["constructibleName"] = "Extension_Base_Copper",
                ["currency"] = "Money",
                ["review"] = token
            };
            Assert(OutpostPurchase.Match(view, args, out ulong matchedCity) != null && matchedCity == 500UL,
                "Matching snapshot must pass OutpostPurchase.Match.");

            view.Meta.Turn = 148;
            Assert(OutpostPurchase.Match(view, args, out _) == null, "Turn rollover (expired token) must fail Match.");
            view.Meta.Turn = 147;

            opt.AlreadyExtracted = true;
            Assert(OutpostPurchase.Match(view, args, out _) == null, "Already-extracted deposit must invalidate token.");
            opt.AlreadyExtracted = false;

            opt.MoneyTotalExact = 121m;
            Assert(OutpostPurchase.Match(view, args, out _) == null, "Changed MoneyTotalExact must invalidate token.");
            opt.MoneyTotalExact = 120m;

            opt.CatalogMatchCount = 2;
            Assert(OutpostPurchase.Match(view, args, out _) == null, "Changed CatalogMatchCount must invalidate token.");
            opt.CatalogMatchCount = 1;

            view.Settlements[0].DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto { TileIndex = 42, ExtractorDefinitionName = "Extension_Base_Copper" });
            Assert(OutpostPurchase.Match(view, args, out _) == null, "Duplicate tile option must fail Match.");
        });

        run("SR18-CE-3 (R15): BuyoutEvidence & DepositEvidence never promote stale/timeout/unverified deposit orders to Applied", () =>
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var buyoutMethod = typeof(SimulationOrderToolHandler).GetMethod("BuyoutEvidence", flags)!;
            var pendingReadbackMethod = typeof(SimulationOrderToolHandler).GetMethod("PendingBuyoutReadback", flags)!;
            var opt = new DepositDevelopmentOptionDto
            {
                DepositIndex = 17,
                TileIndex = 42,
                Column = 2,
                Row = 2,
                TerritoryIndex = 3,
                ResourceName = "Copper",
                ExtractorDefinitionName = "Extension_Base_Copper",
                AlreadyExtracted = false,
                CatalogMatchCount = 1,
                SimulationCatalogMatchCount = 1,
                IsPlacementValid = true,
                CanBuyWithMoney = true,
                CanAffordMoney = true,
                MoneyTotalCost = 120f,
                MoneyTotalExact = 120m
            };
            string token = OutpostPurchase.Review(0, 147, 500UL, opt, "Money");
            EmpireCompleteHumanView MakeSnap(int frame, bool extracted) => new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 147, SandboxFrame = frame,
                    GameId = "g1", LoadId = "l1", BridgeVersion = "0.6.20",
                    WorldWidth = 20, WorldHeight = 20
                },
                UnavailableSections = new List<string>(),
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0, SettlementGuid = 500UL }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = 42, Column = 2, Row = 2, TerritoryIndex = 3, VisibilityState = "LiveVisible" }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new SettlementCompleteState
                    {
                        SettlementGuid = 500UL, Status = "Camp",
                        ConstructionQueue = new List<QueuedConstructionDto>(),
                        ObservedConstructionQueueLength = 0,
                        DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
                        {
                            new DepositDevelopmentOptionDto
                            {
                                DepositIndex = 17, TileIndex = 42, Column = 2, Row = 2, TerritoryIndex = 3,
                                ResourceName = "Copper", ExtractorDefinitionName = "Extension_Base_Copper",
                                AlreadyExtracted = extracted, CatalogMatchCount = 1, SimulationCatalogMatchCount = 1,
                                IsPlacementValid = true, CanBuyWithMoney = true, CanAffordMoney = true,
                                MoneyTotalCost = 120f, MoneyTotalExact = 120m
                            }
                        },
                        Districts = extracted
                            ? new List<DistrictCompleteState> { new DistrictCompleteState { TileIndex = 42, DefinitionName = "Extension_Base_Copper" } }
                            : new List<DistrictCompleteState>()
                    }
                }
            };
            var before = MakeSnap(10, extracted: false);
            var after = MakeSnap(11, extracted: true);
            var cmd = new GameActionCommandDto
            {
                ActionId = "dep-1",
                ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "500",
                    ["tileIndex"] = "42",
                    ["constructibleName"] = "Extension_Base_Copper",
                    ["currency"] = "Money",
                    ["review"] = token
                }
            };
            var validProof = new OwnBuyoutCompletionDto
            {
                ActionId = "dep-1", ViewerEmpireIndex = 0, Turn = 147,
                GameId = "g1", LoadId = "l1", SettlementGuid = 500UL,
                OrderType = "OrderBuyoutAvailableConstruction", OrderCurrencyType = "Money",
                ConstructionId = 999UL, TileIndex = 42, DefinitionName = "Extension_Base_Copper",
                HasBeenBoughtOut = true, HasBeenBuyWith = "Money", Completed = true,
                FailureFlags = "None", MoneyPaidExact = 120m, InfluencePaidExact = 0m
            };
            var okTicket = new GameActionResultDto
            {
                ActionId = "dep-1", ActionType = "buyout_available_construction",
                OrderType = "OrderBuyoutAvailableConstruction", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid", ObservedBuyout = validProof
            };
            var applied = ((OrderOutcomeKind Outcome, string Feedback))buyoutMethod.Invoke(null, new object[] { cmd, okTicket, before, after })!;
            Assert(applied.Outcome == OrderOutcomeKind.Applied, $"Control deposit buyout must confirm Applied, got {applied.Outcome}: {applied.Feedback}");

            // Stale/altered review token must stay PendingOrUnverified even with a Valid ticket and proof.
            var staleCmd = new GameActionCommandDto
            {
                ActionId = "dep-1",
                ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>(cmd.Parameters) { ["review"] = "0".PadLeft(64, '0') }
            };
            var stale = ((OrderOutcomeKind Outcome, string Feedback))buyoutMethod.Invoke(null, new object[] { staleCmd, okTicket, before, after })!;
            Assert(stale.Outcome == OrderOutcomeKind.PendingOrUnverified && stale.Feedback.Contains("CompletionProof=Unverified", StringComparison.Ordinal),
                $"Stale review token must stay PendingOrUnverified, got {stale.Outcome}: {stale.Feedback}");

            // Timeout ticket must stay PendingOrUnverified with PaymentReceipt=Unconfirmed(timeout).
            var timeoutTicket = new GameActionResultDto
            {
                ActionId = "dep-1", ActionType = "buyout_available_construction",
                OrderType = "OrderBuyoutAvailableConstruction", Succeeded = false, IsTimeout = true,
                OrderResponse = "Timeout", PostOrderResponse = "Timeout", ObservedBuyout = validProof
            };
            var timedOut = ((OrderOutcomeKind Outcome, string Feedback))buyoutMethod.Invoke(null, new object[] { cmd, timeoutTicket, before, after })!;
            Assert(timedOut.Outcome == OrderOutcomeKind.PendingOrUnverified && timedOut.Feedback.Contains("PaymentReceipt=Unconfirmed(timeout)", StringComparison.Ordinal),
                $"Timeout deposit buyout must stay PendingOrUnverified, got {timedOut.Outcome}: {timedOut.Feedback}");

            // PendingBuyoutReadback must return null for direct deposit buyouts (no queue-head retry guidance).
            var noProofTicket = new GameActionResultDto
            {
                ActionId = "dep-1", ActionType = "buyout_available_construction",
                OrderType = "OrderBuyoutAvailableConstruction", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid", ObservedBuyout = null
            };
            string? readback = (string?)pendingReadbackMethod.Invoke(null, new object[] { cmd, noProofTicket, before, after });
            Assert(readback == null, "PendingBuyoutReadback must not emit queue-head retry advice on direct deposit buyouts.");

            // DepositEvidence must reject stale/unverified invest_resource_deposit cleanly (never throw or apply).
            string depositEvidence = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DepositEvidence.cs"));
            Assert(depositEvidence.Contains("before.UnavailableSections?.Count!=0", StringComparison.Ordinal) &&
                   depositEvidence.Contains("after.UnavailableSections?.Count!=0", StringComparison.Ordinal) &&
                   depositEvidence.Contains("(long)newUses-oldUses!=1", StringComparison.Ordinal),
                "DepositEvidence must keep strict completion-count and UnavailableSections fail-closed guards.");
        });

        run("SR18-CE-4: SR18CityEconTests and audited SR-18 files pass line-cap, EOL, zero-BOM, brace, and strict-gate purity checks", () =>
        {
            string root = FindRepoRoot();
            var lfFiles = new[]
            {
                ("src/HumankindArena.Orchestrator/Tests/SR18CityEconTests.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/DevelopDepositTranslator.cs", 1000, 4),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/CityPurchaseReadback.cs", 1000, 4),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/SameFramePurchase.cs", 1000, 0),
                ("src/HumankindArena.Orchestrator/SelectedPaymentObservation.cs", 1000, 1),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs", 1000, 5),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DepositEvidence.cs", 1000, 0),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 1000, 0),
                ("src/PlayerScope/BridgeGuard/OutpostPurchase.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in lfFiles)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} must not contain UTF-8 BOM.");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int count = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count <= cap, $"{rel} exceeded line cap: {count}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} contains forbidden empty catch.");
                int gvod = Regex.Matches(code, @"\.GetValueOrDefault\(", RegexOptions.CultureInvariant).Count;
                Assert(gvod <= maxGvod, $"{rel} GetValueOrDefault count regressed: {gvod} > {maxGvod}.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR18CityEconTests assertion failed: " + message);
    }
}
