using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-19 Alpha verification suite:
/// 1) Trade B1/B12 metadata on TradeSelection.Preview: populates UnpurchasedResourceRowCount,
///    HasEngineB1PayoutQuirk (&gt;= 2 unpurchased rows OR viewer-visible VassalToLiege/VassalToExternal seller),
///    and ZeroRefundOnReduction=true while preserving default CanRequest=true for Audit19 and rejecting when
///    enforceStrictB1PerResource=true. Fails closed on unmet sellers (zero hidden state leak).
/// 2) Trade B2 lock: OrderClearBoughtResourceAccesses stays absent (0 constructors) across non-test src/,
///    and TradeOrders.cs keeps buyAllCategory forwarding active while documenting B1/B2/B12.
/// 3) Bug B11 (uniform FoW-safe caveat): SandboxOrderDiagnostics.Field.cs attaches
///    "StealthOccupancyNotCheckedByNativeFlag" (MaskHex="0x0") whenever GetDestinationAirportFailureFlags
///    returns AvailableAirportFailureFlags.None, identically regardless of hidden stealth occupancy.
/// 4) MR18 P1-3 instrumentation: TryDetachment logs rate-limited non-throwing guard warnings on every
///    early-return branch while preserving MR18-Alpha-1 markers; TryExecuteOnSandboxSyncThread logs
///    rate-limited warnings on SyncCaptureWaitMs expiration and _inOffSyncFallbackCapture skip.
/// 5) Bridge MP-EMPTY-CATCH Batch #9 (20 files, 40 entries / 48 sites): 0 silent catches, &lt;= 1,000 lines,
///    LF preserved, balanced braces/parens, and net472 hygiene clean (no new 'is not' / float|double.IsFinite).
/// </summary>
public static class MR19TradeB1B11B12AndCatchBatch9Tests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR19-Alpha assertion failed: " + message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string ReadRepo(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        static string ExtractSlice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert(start >= 0, $"Could not locate start marker '{startMarker}'.");
            int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            Assert(end > start, $"Could not locate end marker '{endMarker}' after '{startMarker}'.");
            return source.Substring(start, end - start);
        }

        static bool HasSilentCatch(string rawSource)
        {
            string noComments = Regex.Replace(rawSource, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            var silent = new Regex(
                @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
                RegexOptions.Singleline);
            return silent.IsMatch(noComments);
        }

        static EmpireCompleteHumanView BuildMarket(
            int unpurchasedRows,
            string diplomaticState,
            bool sellerKnownInFame)
        {
            var trade = new TradePartnerStateDto
            {
                TradeFailureFlags = "None",
                IsStrategicTradeAllowed = true,
                StrategicCatalogVisible = true,
                Offers = new List<TradedResourceOfferDto>
                {
                    new()
                    {
                        ResourceName = "Strategic02",
                        ResourceType = "Resource02",
                        IsStrategic = true,
                        PurchasedCount = 5,
                        AvailableCount = 6,
                        AffordableCount = 1,
                        IncreaseTradeFailures = "None",
                        DecreaseTradeFailures = "None",
                        MoneyCostExact = 88m
                    },
                    new()
                    {
                        ResourceName = "Strategic03",
                        ResourceType = "Resource03",
                        IsStrategic = true,
                        PurchasedCount = 0,
                        AvailableCount = unpurchasedRows >= 2 ? 2 : 0,
                        AffordableCount = unpurchasedRows >= 2 ? 2 : 0,
                        IncreaseTradeFailures = "None",
                        DecreaseTradeFailures = "None",
                        MoneyCostExact = 514m
                    }
                }
            };

            var fameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1 } };
            if (sellerKnownInFame)
                fameStandings.Add(new() { EmpireIndex = 2 });

            return new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 1,
                    NumberOfMajorEmpires = 4,
                    KnownFameStandings = fameStandings
                },
                Economy = new EconomyAndResourcesState
                {
                    MoneyStockExact = 1116m,
                    Resources = new List<EmpireResourceStateDto>
                    {
                        new()
                        {
                            Name = "Strategic02",
                            MapResourceName = "Resource02",
                            IsStrategic = true,
                            IsDiscovered = true,
                            HasAppeared = true,
                            HaveGodAccess = false
                        },
                        new()
                        {
                            Name = "Strategic03",
                            MapResourceName = "Resource03",
                            IsStrategic = true,
                            IsDiscovered = true,
                            HasAppeared = true,
                            HaveGodAccess = false
                        }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = 2,
                            OtherIsAlive = true,
                            DiplomaticState = diplomaticState,
                            ExternalTrade = trade
                        }
                    }
                }
            };
        }

        run("MR19-Alpha-1: TradeSelection.Preview exposes B1/B12 metadata, keeps Audit19 default true, and gates opt-in strict mode", () =>
        {
            // Two unpurchased rows (Audit19 shape): default allows, opt-in strict rejects.
            var twoRow = BuildMarket(unpurchasedRows: 2, diplomaticState: "Peace", sellerKnownInFame: true);
            var twoLink = twoRow.Diplomacy.MajorRelations[0].ExternalTrade;
            var defaultBasket = TradeSelection.Preview(twoRow, twoLink, "Strategic");
            Assert(defaultBasket.Estimate == 1116m &&
                   defaultBasket.CanRequest &&
                   defaultBasket.UnpurchasedResourceRowCount == 2 &&
                   defaultBasket.HasEngineB1PayoutQuirk &&
                   defaultBasket.ZeroRefundOnReduction,
                "Default Preview on 2-row Market must preserve CanRequest=true while flagging B1/B12 metadata.");

            var strictBasket = TradeSelection.Preview(twoRow, twoLink, "Strategic", enforceStrictB1PerResource: true);
            Assert(strictBasket.Estimate == 1116m &&
                   !strictBasket.CanRequest &&
                   strictBasket.UnpurchasedResourceRowCount == 2 &&
                   strictBasket.HasEngineB1PayoutQuirk &&
                   strictBasket.ZeroRefundOnReduction &&
                   !string.IsNullOrWhiteSpace(strictBasket.Reason) &&
                   strictBasket.Reason.Contains("individually", StringComparison.OrdinalIgnoreCase),
                "Strict B1 Preview on 2-row Market must reject with per-resource guidance.");

            // One unpurchased row, non-vassal seller: allowed even in strict mode.
            var oneRowPeace = BuildMarket(unpurchasedRows: 1, diplomaticState: "Peace", sellerKnownInFame: true);
            var oneRowPeaceBasket = TradeSelection.Preview(
                oneRowPeace, oneRowPeace.Diplomacy.MajorRelations[0].ExternalTrade, "Strategic", enforceStrictB1PerResource: true);
            Assert(oneRowPeaceBasket.Estimate == 88m &&
                   oneRowPeaceBasket.CanRequest &&
                   oneRowPeaceBasket.UnpurchasedResourceRowCount == 1 &&
                   !oneRowPeaceBasket.HasEngineB1PayoutQuirk &&
                   oneRowPeaceBasket.ZeroRefundOnReduction,
                "Single unpurchased row from non-vassal seller must stay allowed under strict B1 mode.");

            // One unpurchased row, viewer-visible vassal sellers: VassalToLiege & VassalToExternal trigger B1.
            foreach (string vassalState in new[] { "VassalToLiege", "VassalToExternal" })
            {
                var vassalView = BuildMarket(unpurchasedRows: 1, diplomaticState: vassalState, sellerKnownInFame: true);
                var vassalLink = vassalView.Diplomacy.MajorRelations[0].ExternalTrade;
                var vDefault = TradeSelection.Preview(vassalView, vassalLink, "Strategic");
                var vStrict = TradeSelection.Preview(vassalView, vassalLink, "Strategic", enforceStrictB1PerResource: true);
                Assert(vDefault.CanRequest && vDefault.HasEngineB1PayoutQuirk && vDefault.UnpurchasedResourceRowCount == 1 &&
                       !vStrict.CanRequest && vStrict.HasEngineB1PayoutQuirk && vStrict.ZeroRefundOnReduction,
                    $"Known {vassalState} seller must set HasEngineB1PayoutQuirk=true and block only when strict mode is enabled.");
            }

            // FoW/contact privacy: unmet seller NOT in KnownFameStandings must NOT leak vassalage status.
            var unmetVassal = BuildMarket(unpurchasedRows: 1, diplomaticState: "VassalToLiege", sellerKnownInFame: false);
            var unmetBasket = TradeSelection.Preview(
                unmetVassal, unmetVassal.Diplomacy.MajorRelations[0].ExternalTrade, "Strategic", enforceStrictB1PerResource: true);
            Assert(unmetBasket.CanRequest && !unmetBasket.HasEngineB1PayoutQuirk,
                "Unmet seller vassalage must never leak into HasEngineB1PayoutQuirk.");

            // Missing catalog fails closed with ZeroRefundOnReduction still true.
            var hidden = BuildMarket(unpurchasedRows: 2, diplomaticState: "Peace", sellerKnownInFame: true);
            hidden.Diplomacy.MajorRelations[0].ExternalTrade.StrategicCatalogVisible = false;
            var hiddenBasket = TradeSelection.Preview(hidden, hidden.Diplomacy.MajorRelations[0].ExternalTrade, "Strategic");
            Assert(!hiddenBasket.CanRequest && hiddenBasket.ZeroRefundOnReduction,
                "Hidden catalog must fail closed while preserving ZeroRefundOnReduction=true.");
        });

        run("MR19-Alpha-2: B2 OrderClearBoughtResourceAccesses has 0 non-test constructors and TradeOrders preserves buyAllCategory", () =>
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");
            string testsSeg = Path.DirectorySeparatorChar + "Tests" + Path.DirectorySeparatorChar;
            int constructorHits = 0;
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(testsSeg, StringComparison.OrdinalIgnoreCase))
                    continue;
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                if (code.Contains("OrderClearBoughtResourceAccesses", StringComparison.Ordinal))
                    constructorHits++;
            }
            Assert(constructorHits == 0, $"B2 lock broken: found OrderClearBoughtResourceAccesses in {constructorHits} non-test src file(s).");

            string tradeOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/TradeOrders.cs");
            Assert(tradeOrders.Contains("new OrderBuyAllTradeResourceAccesses", StringComparison.Ordinal) &&
                   tradeOrders.Contains("B1", StringComparison.Ordinal) &&
                   tradeOrders.Contains("B2", StringComparison.Ordinal) &&
                   tradeOrders.Contains("B12", StringComparison.Ordinal),
                "TradeOrders.cs must retain buyAllCategory forwarding and document B1/B2/B12.");
        });

        run("MR19-Alpha-3: SandboxOrderDiagnostics.Field.cs emits uniform FoW-safe B11 stealth caveat on AvailableAirportFailureFlags.None", () =>
        {
            string root = FindRepoRoot();
            string fieldDiag = ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs");
            string airportMethod = ExtractSlice(
                fieldDiag,
                "private static void ReadDestinationAirportFailures(",
                "private static MethodInfo Lookup(");

            Assert(airportMethod.Contains("flags == AvailableAirportFailureFlags.None", StringComparison.Ordinal) &&
                   airportMethod.Contains("\"StealthOccupancyNotCheckedByNativeFlag\"", StringComparison.Ordinal) &&
                   airportMethod.Contains("MaskHex = \"0x0\"", StringComparison.Ordinal) &&
                   airportMethod.Contains("ForeignArmyOnTop=4", StringComparison.Ordinal) &&
                   airportMethod.Contains("ArmyOnTopIsFull=64", StringComparison.Ordinal) &&
                   airportMethod.Contains("IncompatibleArmyOnTop=128", StringComparison.Ordinal),
                "ReadDestinationAirportFailures must attach uniform StealthOccupancyNotCheckedByNativeFlag (0x0) on None with verified enum docs.");

            string exec = StripCommentsAndStrings(airportMethod);
            Assert(!exec.Contains("Stealth", StringComparison.OrdinalIgnoreCase) &&
                   !exec.Contains("IsInvisible", StringComparison.OrdinalIgnoreCase) &&
                   !exec.Contains("ArmyOnTile", StringComparison.OrdinalIgnoreCase),
                "B11 caveat must be purely static/uniform with zero stealth occupancy inspection (no stealth oracle).");
        });

        run("MR19-Alpha-4: TryDetachment & TryExecuteOnSandboxSyncThread emit non-throwing rate-limited guard/timeout warnings", () =>
        {
            string root = FindRepoRoot();
            string expansion = ReadRepo(root, "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs");
            string detachBody = ExtractSlice(expansion, "internal static bool TryDetachment(", "internal static bool TryAttachment(");

            string[] requiredGuards =
            {
                "if (viewer==null)return false;",
                "\"viewer_null\"",
                "\"dept_interior_null\"",
                "\"settlement_not_owned\"",
                "\"territory_null\"",
                "\"territory_type_mismatch\"",
                "\"can_detach_method_missing\"",
                "\"can_detach_method_static\"",
                "\"raw_not_sim_failure_flags\"",
                "\"sync_dispatch_failed\"",
                "WarnDetachGuard("
            };
            foreach (string token in requiredGuards)
                Assert(detachBody.Contains(token, StringComparison.Ordinal), $"TryDetachment missing guard instrumentation '{token}'.");

            Assert(!detachBody.Contains("seat +", StringComparison.Ordinal) &&
                   !detachBody.Contains("city +", StringComparison.Ordinal) &&
                   !detachBody.Contains("index +", StringComparison.Ordinal) &&
                   !detachBody.Contains(".Message", StringComparison.Ordinal),
                "TryDetachment guard warnings must leak zero seat/GUID/territory/message secrets.");

            string syncHook = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");
            string execBody = ExtractSlice(syncHook, "internal static bool TryExecuteOnSandboxSyncThread<T>(", "private static PlayerObservation ExecutePlayerBattleCapture(");
            Assert(syncHook.Contains("private static void WarnSyncDispatchThrottled(", StringComparison.Ordinal) &&
                   execBody.Contains("if (_inOffSyncFallbackCapture)", StringComparison.Ordinal) &&
                   execBody.Contains("off-sync fallback capture active.", StringComparison.Ordinal) &&
                   execBody.Contains("timed out after ", StringComparison.Ordinal) &&
                   execBody.Contains("wait expired after ", StringComparison.Ordinal) &&
                   execBody.Contains("boundedWait", StringComparison.Ordinal),
                "TryExecuteOnSandboxSyncThread must log rate-limited warnings on _inOffSyncFallbackCapture skip and SyncCaptureWaitMs expiration.");
        });

        run("MR19-Alpha-5: Batch #9 (20 files) has 0 silent catches, <= 1,000L, LF preserved, balanced syntax, and net472 hygiene", () =>
        {
            string root = FindRepoRoot();
            string[] batch9 =
            {
                "src/HumankindLLMBridge/Extractors/EndGameL1Scoreboard.cs",
                "src/HumankindLLMBridge/Extractors/EraStarProgress.cs",
                "src/HumankindLLMBridge/Extractors/IdeologySections.cs",
                "src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.Pollution.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.ForeignDistrict.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.DistrictMeta.cs",
                "src/HumankindLLMBridge/Extractors/ObservedDepositState.cs",
                "src/HumankindLLMBridge/Extractors/OwnQueuePresentation.cs",
                "src/HumankindLLMBridge/Extractors/ParticipantWalls.cs",
                "src/HumankindLLMBridge/Extractors/SeatMapSight.cs",
                "src/HumankindLLMBridge/Extractors/SettlementLiveMeasures.cs",
                "src/HumankindLLMBridge/Extractors/SettlementSpawnFacts.cs",
                "src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs",
                "src/HumankindLLMBridge/Extractors/UnitOperations.cs",
                "src/HumankindLLMBridge/Extractors/VisibleArmyRelations.cs",
                "src/HumankindLLMBridge/NotificationPayload.Bombardment.cs",
                "src/HumankindLLMBridge/Orders/AirDisband.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.DistrictFailures.cs",
                "src/HumankindLLMBridge/Orders/GrievanceBatchOrders.cs",
                "src/HumankindLLMBridge/Orders/MapPingAuthority.cs"
            };
            Assert(batch9.Length == 20, "Batch #9 must cover exactly 20 files.");

            string[] task1And2Bridge =
            {
                "src/HumankindLLMBridge/Orders/TradeOrders.cs",
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.Field.cs",
                "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs"
            };

            foreach (string rel in batch9.Concat(task1And2Bridge))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!bytes.Contains((byte)'\r'), $"Unexpected CRLF/CR in LF file: {rel}");
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000 lines ({lineCount}L).");

                if (batch9.Contains(rel, StringComparer.Ordinal))
                {
                    Assert(!HasSilentCatch(text), $"Silent catch remains in Batch #9 file: {rel}");
                    Assert(text.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                        $"Batch #9 file must call CaptureDiagnostics.Unavailable(): {rel}");
                }

                string code = StripCommentsAndStrings(text);
                int braceBalance = code.Count(c => c == '{') - code.Count(c => c == '}');
                int parenBalance = code.Count(c => c == '(') - code.Count(c => c == ')');
                Assert(braceBalance == 0 && parenBalance == 0,
                    $"Unbalanced delimiters in {rel}: brace={braceBalance}, paren={parenBalance}.");
                Assert(!Regex.IsMatch(code, @"\b(?:float|double)\.IsFinite\b"),
                    $"Forbidden IsFinite call in net472 file: {rel}");

                int isNotCount = Regex.Matches(code, @"\bis\s+not\b").Count;
                // Pre-existing untouched lines 35-36 in GrievanceBatchOrders.cs use 'is not int'.
                int maxAllowedIsNot = rel.EndsWith("GrievanceBatchOrders.cs", StringComparison.Ordinal) ? 2 : 0;
                Assert(isNotCount <= maxAllowedIsNot,
                    $"Unexpected 'is not' count ({isNotCount} > {maxAllowedIsNot}) in net472 file: {rel}");
            }
        });
    }
}
