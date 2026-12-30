using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR53RouteProofMatrixCompletenessTests(Action<string, Action> run)
    {
        static List<string> ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }
                else if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    fields.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    sb.Append(ch);
                }
            }
            Assert(!inQuotes, $"Unterminated CSV quote in line: {line}");
            fields.Add(sb.ToString());
            return fields;
        }

        static (List<string> Header, List<Dictionary<string, string>> Rows) LoadMatrix(string path)
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8)
                .Where(l => !string.IsNullOrEmpty(l))
                .ToList();
            Assert(lines.Count > 1, $"CSV must contain header and data rows: {path}");
            var header = ParseCsvLine(lines[0]);
            var rows = new List<Dictionary<string, string>>(lines.Count - 1);
            for (int i = 1; i < lines.Count; i++)
            {
                var cols = ParseCsvLine(lines[i]);
                Assert(cols.Count == header.Count,
                    $"Row {i} has {cols.Count} columns, expected {header.Count}: {lines[i]}");
                var dict = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
                for (int c = 0; c < header.Count; c++)
                    dict[header[c]] = cols[c];
                rows.Add(dict);
            }
            return (header, rows);
        }

        run("R53-1: RouteProofMatrix-411.csv has exact 411 unique native routes (313 Orders, 98 Requests) and zero unclassified rows", () =>
        {
            string csvPath = Path.Combine(TestProjectRoot, "docs", "RouteProofMatrix-411.csv");
            Assert(File.Exists(csvPath), $"Missing artifact: {csvPath}");

            var (header, rows) = LoadMatrix(csvPath);
            string[] requiredColumns =
            {
                "Type", "NativeClass", "Classification", "DirectOrIndirectTool",
                "HasBridgeConstructor", "HasPlayerOrCursorEntry",
                "SeatGuard", "OwnershipGuard", "FowGuard",
                "NativeValidation", "ReceiptVerifier", "IlEvidenceNote"
            };
            foreach (string col in requiredColumns)
                Assert(header.Contains(col, StringComparer.Ordinal), $"Missing required column '{col}'.");

            Assert(rows.Count == 411, $"Expected exactly 411 routes, found {rows.Count}.");
            int orderCount = rows.Count(r => r["Type"] == "Order");
            int requestCount = rows.Count(r => r["Type"] == "Request");
            Assert(orderCount == 313 && requestCount == 98,
                $"Expected 313 Orders and 98 Requests, found {orderCount} Orders and {requestCount} Requests.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                string cls = row["NativeClass"];
                Assert(!string.IsNullOrWhiteSpace(cls), "NativeClass must be non-empty.");
                Assert(seen.Add(cls), $"Duplicate NativeClass found: {cls}");

                string cat = row["Classification"];
                Assert(!string.IsNullOrWhiteSpace(cat) &&
                       !string.Equals(cat, "Unclassified", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(cat, "Unknown", StringComparison.OrdinalIgnoreCase),
                    $"Row '{cls}' has empty or unclassified Classification '{cat}'.");
            }
        });

        run("R53-2: Every BridgeDirect row specifies non-empty 5-factor proofs and RouteProofMatrix-411.json matches CSV counts", () =>
        {
            string csvPath = Path.Combine(TestProjectRoot, "docs", "RouteProofMatrix-411.csv");
            string jsonPath = Path.Combine(TestProjectRoot, "docs", "RouteProofMatrix-411.json");
            Assert(File.Exists(csvPath) && File.Exists(jsonPath), "Both CSV and JSON matrix artifacts must exist.");

            var (_, rows) = LoadMatrix(csvPath);
            string[] proofColumns = { "SeatGuard", "OwnershipGuard", "FowGuard", "NativeValidation", "ReceiptVerifier" };
            int bridgeDirectCount = 0;
            foreach (var row in rows)
            {
                if (row["Classification"] != "BridgeDirect") continue;
                bridgeDirectCount++;
                foreach (string col in proofColumns)
                {
                    string val = row[col];
                    Assert(!string.IsNullOrWhiteSpace(val) &&
                           !val.StartsWith("N/A", StringComparison.OrdinalIgnoreCase),
                        $"BridgeDirect row '{row["NativeClass"]}' has missing/invalid {col}='{val}'.");
                }
                Assert(row["FowGuard"] != "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:Explored,Stealth,Visibility" &&
                       row["FowGuard"] != "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs:Explored,IsVisible" &&
                       row["FowGuard"] != "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs:Explored" &&
                       row["FowGuard"] != "SelfOnlyOwnEmpireOrActiveBattleState (no foreign FoW hex/stat read)" &&
                       row["FowGuard"] != "OwnSettlement:IsOwnSettlementGuid" &&
                       row["FowGuard"] != "Spatial:IsPositionExploredFor/VisibleTargetTile(MilitaryAndCombatOrders.cs)" &&
                       row["FowGuard"] != "NonSpatial:OwnSeatOnly" &&
                       row["FowGuard"] != "OwnEntity:FindOwnArmy/TryOwnCollection" &&
                       row["FowGuard"] != "Spatial:IsVisibleCityPlacement/IsPositionExploredFor(SettlementAndEconomyOrders.cs)" &&
                       row["FowGuard"] != "src/HumankindLLMBridge/Orders/TacticalOrders.cs:Explored,Mask,Masks" &&
                       row["FowGuard"] != "src/HumankindLLMBridge/Orders/ArmyCursor.cs:FogOfWar" &&
                       row["FowGuard"] != "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs:Explored,KnowsMajor,KnowsMinor",
                    $"BridgeDirect row '{row["NativeClass"]}' still uses boilerplate file-level FowGuard='{row["FowGuard"]}'.");
            }
            Assert(bridgeDirectCount == 221, $"Expected 221 BridgeDirect rows (148 Orders + 73 Requests incl. 7 MR03 Request* upgrades), found {bridgeDirectCount}.");
            var bdRows = rows.Where(r => r["Classification"] == "BridgeDirect").ToList();
            Assert(bdRows.Count(r => r["Type"] == "Order") == 148 && bdRows.Count(r => r["Type"] == "Request") == 73,
                "Expected exactly 148 BridgeDirect Orders and 73 BridgeDirect Requests.");
            var dupFow = bdRows.GroupBy(r => r["FowGuard"], StringComparer.Ordinal).Where(g => g.Count() > 1).ToList();
            Assert(dupFow.Count == 0,
                $"BridgeDirect rows must not duplicate FowGuard strings; found {dupFow.Count} duplicate group(s), e.g. '{dupFow.FirstOrDefault()?.Key}' ({dupFow.FirstOrDefault()?.Count()}x).");
            var dupSeat = bdRows.GroupBy(r => r["SeatGuard"], StringComparer.Ordinal).Where(g => g.Count() > 2).ToList();
            Assert(dupSeat.Count == 0,
                $"BridgeDirect SeatGuard must be per-route line-range verified (max 2x on shared ternary); found '{dupSeat.FirstOrDefault()?.Key}' ({dupSeat.FirstOrDefault()?.Count()}x).");
            var dupOwn = bdRows.GroupBy(r => r["OwnershipGuard"], StringComparer.Ordinal).Where(g => g.Count() > 5).ToList();
            Assert(dupOwn.Count == 0,
                $"BridgeDirect OwnershipGuard must be per-route verified (max 5x on shared agent guard); found '{dupOwn.FirstOrDefault()?.Key}' ({dupOwn.FirstOrDefault()?.Count()}x).");

            var byClass = rows.ToDictionary(r => r["NativeClass"], StringComparer.Ordinal);
            foreach (string nonSpatial in new[]
            {
                "OrderActivateCivic", "OrderCancelCivic", "OrderChangeReligion", "OrderChooseNextTenet",
                "OrderClaimArtificialWonder", "OrderChangeFaction", "OrderEnqueueTechnology",
                "OrderRemoveTechnologyAt", "OrderRemoveTechnologyByName", "OrderMoveTechnologyInQueue"
            })
            {
                Assert(!byClass[nonSpatial]["FowGuard"].Contains(":Explored", StringComparison.Ordinal) &&
                       !byClass[nonSpatial]["FowGuard"].Contains("IsPositionExploredFor", StringComparison.Ordinal) &&
                       !byClass[nonSpatial]["FowGuard"].Contains("IsPositionVisibleFor", StringComparison.Ordinal),
                    $"Non-spatial order '{nonSpatial}' must not claim spatial ':Explored'/visibility FowGuard; got '{byClass[nonSpatial]["FowGuard"]}'.");
            }

            foreach (var row in rows)
            {
                foreach (var kv in row)
                {
                    Assert(!kv.Value.Contains("MR03-Blueprint", StringComparison.Ordinal),
                        $"Row '{row["NativeClass"]}' column '{kv.Key}' must not retain stale MR03-Blueprint placeholder.");
                }
            }

            foreach (string mr03Req in new[]
            {
                "RequestConstructibleEffectEvaluation", "RequestStatusInfosEffectsPreview",
                "RequestUnlockEmpireBonusEffectEvaluation", "RequestSimulationEventEffectsEvaluation",
                "RequestAllTechnologies", "RequestDiplomaticAbility",
                "RequestNarrativeEventLocalizedStringParameters"
            })
            {
                Assert(byClass[mr03Req]["Classification"] == "BridgeDirect" &&
                       byClass[mr03Req]["HasBridgeConstructor"] == "True" &&
                       !byClass[mr03Req]["DirectOrIndirectTool"].Contains("MR03 blueprint", StringComparison.OrdinalIgnoreCase) &&
                       byClass[mr03Req]["IlEvidenceNote"].Contains("Wired MR03", StringComparison.Ordinal) &&
                       byClass[mr03Req]["IlEvidenceNote"].Contains("Mr03NativeExtrasPreviews.cs", StringComparison.Ordinal),
                    $"MR03 Request '{mr03Req}' must be wired BridgeDirect with HasBridgeConstructor=True and source citation.");
            }
            Assert(byClass["RequestAllTechnologies"]["DirectOrIndirectTool"].Contains("/api/v1/empires/{id}/tech-tree", StringComparison.Ordinal) &&
                   byClass["RequestAllTechnologies"]["DirectOrIndirectTool"].Contains("BridgeHttpServer.Workers.cs", StringComparison.Ordinal),
                "RequestAllTechnologies must cite live /api/v1/empires/{id}/tech-tree and BridgeHttpServer.Workers.cs.");
            Assert(byClass["RequestAllTechnologies"]["SeatGuard"].Contains("EmpireIndex=seat", StringComparison.Ordinal) &&
                   byClass["RequestDiplomaticAbility"]["FowGuard"].Contains("HasAbility=true", StringComparison.Ordinal) &&
                   byClass["RequestNarrativeEventLocalizedStringParameters"]["OwnershipGuard"].Contains("PendingNarrativeEvents", StringComparison.Ordinal),
                "MR03 Request* guards must record exact engine bug / seat-isolation proofs.");

            foreach (string techOrder in new[]
            {
                "OrderEnqueueTechnology", "OrderRemoveTechnologyAt",
                "OrderRemoveTechnologyByName", "OrderMoveTechnologyInQueue"
            })
            {
                string rv = byClass[techOrder]["ReceiptVerifier"];
                Assert(rv.Contains("QueueEvidence.cs:147-207", StringComparison.Ordinal) &&
                       !rv.Contains("SocietyAndDiplomacyDiffVerifier", StringComparison.Ordinal),
                    $"Tech queue order '{techOrder}' must attribute QueueEvidence.cs:147-207; got '{rv}'.");
            }

            Assert(byClass["OrderAcknowledgeBombardmentAftermath"]["DirectOrIndirectTool"].Contains("bridge:ack_bombardment", StringComparison.Ordinal) &&
                   byClass["OrderAcknowledgeBombardmentAftermath"]["ReceiptVerifier"].Contains("StateDiffVerifier.cs:34", StringComparison.Ordinal),
                "OrderAcknowledgeBombardmentAftermath must map to bridge:ack_bombardment and StateDiffVerifier.cs:34.");

            Assert(byClass["RequestTerritoryStealthDetection"]["Classification"] == "FoWUnsafeUnwired" &&
                   byClass["RequestTerritoryStealthDetection"]["IlEvidenceNote"].Contains("stealth_detection.il.txt:107-154", StringComparison.Ordinal),
                "RequestTerritoryStealthDetection must be FoWUnsafeUnwired citing stealth_detection.il.txt:107-154.");

            Assert(byClass["OrderCompleteConstructionAt"]["IlEvidenceNote"].Contains("BuyOutType=0", StringComparison.Ordinal) &&
                   byClass["OrderForceDistrictAffinity"]["IlEvidenceNote"].Contains("DistrictPainterCursor", StringComparison.Ordinal),
                "OrderCompleteConstructionAt and OrderForceDistrictAffinity must carry exact IL cheat/painter proofs.");

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            var root = doc.RootElement;
            Assert(root.GetProperty("totalRoutes").GetInt32() == 411, "JSON totalRoutes must be 411.");
            Assert(root.GetProperty("orderCount").GetInt32() == 313, "JSON orderCount must be 313.");
            Assert(root.GetProperty("requestCount").GetInt32() == 98, "JSON requestCount must be 98.");
            Assert(root.GetProperty("unclassifiedCount").GetInt32() == 0, "JSON unclassifiedCount must be 0.");
            Assert(root.GetProperty("bridgeDirectCount").GetInt32() == 221, "JSON bridgeDirectCount must be 221.");
            Assert(root.GetProperty("bridgeDirectDistinctFowGuards").GetInt32() == 221, "JSON bridgeDirectDistinctFowGuards must be 221.");
            var notes = root.GetProperty("notes");
            Assert(notes.GetArrayLength() >= 3, "JSON notes must include matrix summary notes.");
            string notes1 = notes[1].GetString() ?? "";
            Assert(notes1.Contains("221 BridgeDirect", StringComparison.Ordinal) &&
                   notes1.Contains("148 Orders + 73 Requests", StringComparison.Ordinal) &&
                   !notes1.Contains("214", StringComparison.Ordinal) &&
                   !notes1.Contains("66 Requests", StringComparison.Ordinal),
                $"JSON notes[1] must match live 148 Orders + 73 Requests = 221 BridgeDirect counts; got '{notes1}'.");
            Assert(!root.TryGetProperty("mr03PlannedRequestUpgrades", out _),
                "Stale mr03PlannedRequestUpgrades key must be replaced by mr03WiredRequests.");
            Assert(root.GetProperty("mr03WiredRequests").GetArrayLength() == 7,
                "JSON mr03WiredRequests must list all 7 wired MR03 Request* types.");
            Assert(root.GetProperty("mr04UiOnlyOrderDispositions").EnumerateObject().Count() == 38,
                "JSON mr04UiOnlyOrderDispositions must account for all 38/38 R42 non-editor UI-only orders.");
            string sha = root.GetProperty("sourceSha256").GetString() ?? "";
            Assert(sha.Length == 64 && sha.All(Uri.IsHexDigit), $"Invalid sourceSha256: '{sha}'.");

            var jsonCounts = root.GetProperty("countsByClassification");
            var actualCounts = rows.GroupBy(r => r["Classification"])
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            Assert(jsonCounts.EnumerateObject().Count() == actualCounts.Count,
                "JSON countsByClassification key count must match CSV.");
            foreach (var kv in actualCounts)
                Assert(jsonCounts.GetProperty(kv.Key).GetInt32() == kv.Value,
                    $"JSON count mismatch for '{kv.Key}': expected {kv.Value}.");
        });

        run("R53-3: All 38/38 R42 non-editor UI-only Orders are explicitly classified with MR04 §2.4 dispositions", () =>
        {
            string csvPath = Path.Combine(TestProjectRoot, "docs", "RouteProofMatrix-411.csv");
            var (_, rows) = LoadMatrix(csvPath);
            var byClass = rows.ToDictionary(r => r["NativeClass"], StringComparer.Ordinal);

            string[] audited =
            {
                "OrderAcknowledgeNarratorSentence", "OrderAcknowledgeTransactions",
                "OrderAddNextNomadicUnit", "OrderAddUnitToArmy", "OrderAddUnitToSquadron",
                "OrderBattleDeploymentAcknowledge", "OrderBattleEndUnstack",
                "OrderBattleInstantResolve", "OrderBattleRoundAcknowledge",
                "OrderBattleUnitActionAcknowledge", "OrderBattleUnitActionClientAcknowledge",
                "OrderBattleUnitSetHealth", "OrderBattleUnstackAcknowledge",
                "OrderChangeCameraSequenceState", "OrderChangeGameOption",
                "OrderChangeGodPublicOrder", "OrderChangeMovementRatio",
                "OrderChangeNotificationFlags", "OrderChangeUnitsXP",
                "OrderCompleteAvailableConstruction", "OrderCompleteConstructionAt",
                "OrderCompleteEmpireWideConstruction", "OrderContinueGameAfterEndGame",
                "OrderDeclareAnyWar", "OrderEmpireLockedByMandatories", "OrderEmpireResign",
                "OrderForceDistrictAffinity", "OrderForceGainEraStarScore",
                "OrderForceMinorLifeTime", "OrderForcePatronageStock",
                "OrderGainInfluence", "OrderGainMoney", "OrderGiveGodResource",
                "OrderGiveVisionAtPosition", "OrderModifyIdeologicalAxis",
                "OrderSpawnArmy", "OrderSpawnSquadron", "OrderTutorialMinorArmyFreeze"
            };
            var actualUi38 = rows
                .Where(r => r["Type"] == "Order" &&
                            r["Classification"] is not ("BridgeDirect" or "EditorOnly" or "NoUiInternalOrAi"))
                .Select(r => r["NativeClass"])
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert(audited.Length == 38 && actualUi38.Count == 38 &&
                   actualUi38.SequenceEqual(audited.OrderBy(x => x, StringComparer.Ordinal), StringComparer.Ordinal),
                $"Expected exact 38/38 R42 non-editor UI-only orders; got {actualUi38.Count}.");

            foreach (string name in audited)
            {
                Assert(byClass.TryGetValue(name, out var row), $"Missing audited order: {name}");
                Assert(row!["Classification"] is "IndirectOrWrapper" or "PresentationAck" or "SessionOrHostOnly" or "ArenaPolicyExcluded" or "GodOrDebugCheat",
                    $"Unexpected classification '{row["Classification"]}' for audited UI-only order '{name}'.");
                Assert(!string.IsNullOrWhiteSpace(row["IlEvidenceNote"]),
                    $"Audited UI-only order '{name}' must carry IlEvidenceNote.");
            }

            Assert(byClass["OrderEmpireResign"]["Classification"] == "ArenaPolicyExcluded",
                "OrderEmpireResign must be classified as ArenaPolicyExcluded (any human player can post).");
            foreach (string shimAck in new[]
            {
                "OrderBattleEndUnstack", "OrderBattleUnstackAcknowledge",
                "OrderBattleDeploymentAcknowledge", "OrderBattleRoundAcknowledge",
                "OrderBattleUnitActionClientAcknowledge"
            })
            {
                Assert(byClass[shimAck]["IlEvidenceNote"].Contains("MajorRound04AckCheck", StringComparison.Ordinal) &&
                       byClass[shimAck]["IlEvidenceNote"].Contains("ZeroRenderBattleAckShim", StringComparison.Ordinal),
                    $"Battle shim order '{shimAck}' must carry MajorRound04AckCheck and ZeroRenderBattleAckShim tags.");
            }
            Assert(byClass["OrderBattleResultAcknowledge"]["Classification"] == "BridgeDirect" &&
                   byClass["OrderBattleResultAcknowledge"]["IlEvidenceNote"].Contains("ZeroRenderBattleAckShim", StringComparison.Ordinal) &&
                   byClass["OrderBattleResultAcknowledge"]["IlEvidenceNote"].Contains("ResultAcknowledge(17)", StringComparison.Ordinal),
                "OrderBattleResultAcknowledge (137) must stay BridgeDirect and note ZeroRenderBattleAckShim locked strictly to state 17.");
            Assert(byClass["OrderBattleUnitActionAcknowledge"]["IlEvidenceNote"].Contains("SkippedUse138", StringComparison.Ordinal),
                "OrderBattleUnitActionAcknowledge (152) must carry SkippedUse138 tag.");
            Assert(byClass["OrderBattleUnitActionServerAcknowledge"]["Classification"] == "NoUiInternalOrAi" &&
                   byClass["OrderBattleUnitActionServerAcknowledge"]["IlEvidenceNote"].Contains("Never shim-emitted", StringComparison.Ordinal),
                "OrderBattleUnitActionServerAcknowledge (154) must stay NoUiInternalOrAi and never be shim-emitted.");
            foreach (string noop in new[]
            {
                "OrderAcknowledgeTransactions", "OrderChangeNotificationFlags", "OrderEmpireLockedByMandatories"
            })
            {
                Assert(byClass[noop]["IlEvidenceNote"].Contains("VerifiedNoOp", StringComparison.Ordinal),
                    $"Confirmed no-op order '{noop}' must carry VerifiedNoOp tag.");
            }
            Assert(byClass["OrderDeclareAnyWar"]["Classification"] == "IndirectOrWrapper" &&
                   byClass["OrderDeclareAnyWar"]["IlEvidenceNote"].Contains("ExcludedPreferExplicitOrder", StringComparison.Ordinal),
                "OrderDeclareAnyWar (179) must be IndirectOrWrapper with ExcludedPreferExplicitOrder tag.");
            foreach (string cheat in new[] { "OrderCompleteConstructionAt", "OrderForceDistrictAffinity" })
            {
                Assert(byClass[cheat]["Classification"] == "GodOrDebugCheat" &&
                       byClass[cheat]["IlEvidenceNote"].Contains("UnflaggedCheatBlocked", StringComparison.Ordinal),
                    $"Unflagged cheat '{cheat}' must remain GodOrDebugCheat with UnflaggedCheatBlocked tag.");
            }
        });
    }
}
