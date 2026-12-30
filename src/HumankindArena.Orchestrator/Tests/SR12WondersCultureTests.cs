using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 Wonders, SharedProject (EWC), Culture/Civics, CulturalOsmosis, and action_views verification suite:
/// - SR12-WC-1: 3-branch Bridge foreign EWC masking pins (L1 pool, UI snapshot, AI world snapshot),
///   Finished/Cancelled/BoughtOut filtering matching SR03 IL, and PlayerViewBoundary.HasSafeProjects
///   3-group enforcement (own, foreign visible-site, foreign fogged / leaked private fields).
/// - SR12-WC-2: Pre/post action_views/ hook coverage for claim_wonder, unclaim_wonder, enact_civic,
///   repeal_civic (cancel_civic), resolve_event (osmosis purchase/discard), and city_queue shared ops,
///   plus live MatchTelemetryRecorder.RecordActionView round-trip and seat-mismatch refusal.
/// - SR12-WC-3: SR-04/SR-14 DTO coverage audit (NationalProjectDefinitionDto, NationalProjectDto,
///   CulturalOsmosisDto 25 live + 1 legacy fields, legacy-only fields absent on 0.6.20, osmosis
///   validator race guards, civic effects/cancel-flag guards, territory culture sphere gating).
/// - SR12-WC-4: Line caps, exact EOLs (CRLF vs LF preserved), zero BOM, lexical delimiter balance,
///   C# 7.3 cleanliness on Bridge files, and strict-gate purity.
/// </summary>
public static class SR12WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-WC-1: 3-branch Bridge foreign EWC masking and 3-group HasSafeProjects boundary hold", () =>
        {
            string root = FindRepoRoot();
            string wp = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs")));
            string l1 = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxWondersL1Access.cs")));

            Assert(l1.Contains("statusRaw == (int)EmpireWideConstructionStatuses.Finished || statusRaw == (int)EmpireWideConstructionStatuses.BoughtOut", StringComparison.Ordinal) &&
                   l1.Contains("statusRaw == (int)EmpireWideConstructionStatuses.Cancelled", StringComparison.Ordinal),
                "SandboxWondersL1Access must exclude Finished, BoughtOut, and Cancelled EWCs (SR03 IL).");

            int popStart = wp.IndexOf("private static void PopulateEmpireWideConstructions(", StringComparison.Ordinal);
            int popEnd = wp.IndexOf("private static void AddEwcRow(", popStart, StringComparison.Ordinal);
            Assert(popStart >= 0 && popEnd > popStart, "Could not locate PopulateEmpireWideConstructions body.");
            string pop = wp.Substring(popStart, popEnd - popStart);

            // All 3 extraction branches must enforce VisibleSite check, null Cost/CostExact/Status, and negative pool slot on foreign rows.
            Assert(CountOccurrences(pop, "ProjectViewerRules.VisibleSite(") == 3,
                "All 3 PopulateEmpireWideConstructions branches (L1 pool, UI fallback, AI fallback) must gate foreign rows with VisibleSite.");
            Assert(pop.Contains("Cost = null, CostExact = null, IsAllocated = true, PoolAllocationIndex = -" + "1, VisibleSiteOnly = true, Status = null", StringComparison.Ordinal),
                "Branch 1 (L1 pool) foreign EWC row must zero cost/slot/status and mark VisibleSiteOnly=true.");
            Assert(pop.Contains("Cost = own ? NativeValue.Price(info.Cost) : null,", StringComparison.Ordinal) &&
                   pop.Contains("PoolAllocationIndex = own ? i : -" + "1,", StringComparison.Ordinal) &&
                   pop.Contains("VisibleSiteOnly = !own,", StringComparison.Ordinal) &&
                   pop.Contains("if (own) PopulateOwnEwcProgress(dto, info, null);", StringComparison.Ordinal),
                "Branch 2 (UI snapshot fallback) must isolate foreign EWC progress and slot.");
            Assert(pop.Contains("Cost = empireIndex == viewerEmpireIndex ? NativeValue.Price(ewc.Cost) : null,", StringComparison.Ordinal) &&
                   pop.Contains("CostExact = empireIndex == viewerEmpireIndex ? NativeValue.ExactPrice(ewc.Cost) : null,", StringComparison.Ordinal) &&
                   pop.Contains("VisibleSiteOnly = empireIndex != viewerEmpireIndex,", StringComparison.Ordinal) &&
                   pop.Contains("Status = empireIndex == viewerEmpireIndex ? ewc.Status.ToString() : null,", StringComparison.Ordinal) &&
                   pop.Contains("IsAllocated = true, PoolAllocationIndex = -" + "1", StringComparison.Ordinal),
                "Branch 3 (AI world snapshot fallback) must explicitly enforce PoolAllocationIndex=-1 and mask foreign cost/status.");
            Assert(wp.Contains("if (ewc == null || ewc.EmpireIndex != viewerEmpireIndex) continue;", StringComparison.Ordinal),
                "EnrichOwnEmpireWideConstructions must skip foreign rows.");

            // Live 3-group HasSafeProjects check: Group 1 own, Group 2 foreign visible-site, Group 3 foreign fogged / private leak.
            var visible = new HashSet<int> { 42, 45 };
            EmpireCompleteHumanView MakeView()
            {
                var v = BuildBaseView(turn: 202, frame: 910, empireIndex: 1, loadId: "sr12-ewc-load");
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
                v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
                v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                {
                    DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                    ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_AngkorWat",
                    EmpireIndex = 1, IsAllocated = true, VisibleSiteOnly = false, Status = "InConstruction",
                    TileIndex = 42, Cost = 800f, CostExact = 800m, Invested = 200f, InvestedExact = 200m,
                    ProductionInvestedRatio = 0.25m, InvestedPercent = 0.25f, PoolAllocationIndex = 2,
                    ParticipantsObserved = true, ParticipatingSettlementGuids = new List<ulong> { 1001UL }
                });
                v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                {
                    DefinitionName = "Extension_ArtificialWonder_Era3_NotreDame",
                    ParticipationDefinitionName = "Extension_ArtificialWonderParticipation_Era3_NotreDame",
                    EmpireIndex = 2, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 45
                });
                return v;
            }

            Assert(PlayerViewBoundary.HasSafeProjects(MakeView(), visible),
                "Clean own + foreign visible-site view (static ParticipationDefinitionName kept) must pass HasSafeProjects.");

            var fogView = MakeView();
            fogView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_Hidden",
                EmpireIndex = 2, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 205
            });
            Assert(!PlayerViewBoundary.HasSafeProjects(fogView, visible), "Foreign fogged EWC row must fail HasSafeProjects.");

            var unmetView = MakeView();
            unmetView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_Unmet",
                EmpireIndex = 3, IsAllocated = true, VisibleSiteOnly = true, Status = null, TileIndex = 45
            });
            Assert(!PlayerViewBoundary.HasSafeProjects(unmetView, visible), "Unmet foreign empire EWC row must fail HasSafeProjects.");

            var leaks = new (string Label, Action<EmpireWideConstructionDto> Mutate)[]
            {
                ("Cost", r => r.Cost = 500f),
                ("CostExact", r => r.CostExact = 500m),
                ("Invested", r => r.Invested = 100f),
                ("InvestedExact", r => r.InvestedExact = 100m),
                ("ProductionInvestedRatio", r => r.ProductionInvestedRatio = 0.2m),
                ("ProductionGainPerTurn", r => r.ProductionGainPerTurn = 50f),
                ("RawProductionTimer", r => r.RawProductionTimer = 6),
                ("RemainingTurns", r => r.RemainingTurns = 6),
                ("IsFrozen", r => r.IsFrozen = false),
                ("CanCancelNow", r => r.CanCancelNow = true),
                ("ParticipantsObserved", r => r.ParticipantsObserved = true),
                ("ParticipatingSettlementGuids", r => r.ParticipatingSettlementGuids.Add(999UL)),
                ("PoolAllocationIndex", r => r.PoolAllocationIndex = 0),
                ("Status", r => r.Status = "InConstruction"),
                ("VisibleSiteOnly", r => r.VisibleSiteOnly = false),
                ("FailureFlags", r => r.FailureFlags = "None"),
                ("PresentationFailureFlags", r => r.PresentationFailureFlags = "None"),
                ("ProjectReference", r => r.ProjectReference = "opaque-leak")
            };
            foreach (var (label, mutate) in leaks)
            {
                var bad = MakeView();
                mutate(bad.WondersAndProjects.EmpireWideConstructions[1]);
                Assert(!PlayerViewBoundary.HasSafeProjects(bad, visible),
                    $"Foreign visible-site EWC leaking {label} must fail HasSafeProjects.");
            }
        });

        run("SR12-WC-2: action_views/ hooks cover wonders, civics, osmosis, and shared-project queue ops", () =>
        {
            string root = FindRepoRoot();
            string handler = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs")));
            string translator = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs")));
            string queueExec = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs")));

            foreach (string tool in new[] { "\"claim_wonder\"", "\"enact_civic\"", "\"repeal_civic\"", "\"resolve_event\"", "\"city_admin\"" })
            {
                Assert(handler.Contains(tool, StringComparison.Ordinal),
                    $"SimulationOrderToolHandler.HandledTools must route {tool} through RecordActionView.");
            }
            Assert(translator.Contains("case \"claim_wonder\":", StringComparison.Ordinal) &&
                   translator.Contains("case \"enact_civic\":", StringComparison.Ordinal) &&
                   translator.Contains("case \"repeal_civic\":", StringComparison.Ordinal) &&
                   translator.Contains("bridgeAction = \"cancel_civic\";", StringComparison.Ordinal) &&
                   translator.Contains("case \"resolve_event\":", StringComparison.Ordinal),
                "EconomyAndSocietyTranslator must map claim_wonder, enact_civic, repeal_civic->cancel_civic, and resolve_event.");

            string[] stages = { "\"pre_action\"", "\"post_pending\"", "\"post_reject\"", "\"post_accept\"" };
            foreach (string stage in stages)
            {
                Assert(handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, " + stage, StringComparison.Ordinal),
                    $"SimulationOrderToolHandler missing RecordActionView stage {stage}.");
            }
            Assert(handler.Contains("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, avStage", StringComparison.Ordinal) &&
                   handler.Contains("\"post_settle\"", StringComparison.Ordinal) &&
                   handler.Contains("\"post_verify\"", StringComparison.Ordinal),
                "SimulationOrderToolHandler missing post-verification avStage RecordActionView call.");

            // Only IsMapPing may return early after pre_action before post_reject.
            int preIdx = handler.IndexOf("\"pre_action\"", StringComparison.Ordinal);
            int settleIdx = handler.IndexOf("RecordActionView(ctx.Turn, ctx.EmpireIndex, lower, cmd.ActionType, avStage", StringComparison.Ordinal);
            Assert(preIdx > 0 && settleIdx > preIdx, "Could not bound pre_action..avStage span.");
            string bodyBetween = handler.Substring(preIdx, settleIdx - preIdx);
            Assert(CountOccurrences(bodyBetween, "return new ToolProcessOutcome(") == 4,
                "Expected exactly 4 early ToolProcessOutcome returns (pending, IsMapPing, reject, meta accept) — audit any new bypass.");
            Assert(bodyBetween.Contains("if (IsMapPing(cmd.ActionType) && primaryRes.FailureCode==\"PingSelectionExpired\")", StringComparison.Ordinal),
                "Only IsMapPing expired selection may skip post_reject.");

            // Shared-project queue ops emit paired ActionViewBatchMeta views.
            Assert(queueExec.Contains("\"start_empire_wide_construction\" => \"OrderStartEmpireWideConstruction\"", StringComparison.Ordinal) &&
                   queueExec.Contains("\"participate_shared_project\" => \"OrderParticipateToEmpireWideConstruction\"", StringComparison.Ordinal) &&
                   queueExec.Contains("\"leave_shared_project\" => \"OrderRemoveConstructionsByName\"", StringComparison.Ordinal) &&
                   queueExec.Contains("EmitView(\"pre_action\"", StringComparison.Ordinal) &&
                   queueExec.Contains("EmitView(\"post_accept\"", StringComparison.Ordinal) &&
                   queueExec.Contains("EmitView(pending ? \"post_pending\" : \"post_reject\"", StringComparison.Ordinal) &&
                   queueExec.Contains("EmitView(\"post_pending\"", StringComparison.Ordinal),
                "QueueExecution must emit paired pre/post views for start/participate/leave shared project orders.");

            // Real MatchTelemetryRecorder round-trip in isolated temp directory.
            string tempDir = Path.Combine(Path.GetTempPath(), "sr12_wc_av_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var rec = new MatchTelemetryRecorder(new ArenaMatchConfig { RunsOutputDirectory = tempDir, EmpireCount = 2 });
                var vPre = BuildBaseView(turn: 202, frame: 1000, empireIndex: 0, loadId: "sr12-av-load");
                var vPost = BuildBaseView(turn: 202, frame: 1001, empireIndex: 0, loadId: "sr12-av-load");
                var vWrongSeat = BuildBaseView(turn: 202, frame: 1001, empireIndex: 1, loadId: "sr12-av-load");

                var ops = new (string Tool, string Action)[]
                {
                    ("claim_wonder", "claim_wonder"),
                    ("enact_civic", "activate_civic"),
                    ("repeal_civic", "cancel_civic"),
                    ("resolve_event", "resolve_osmosis_event")
                };
                int id = 1;
                foreach (var (tool, action) in ops)
                {
                    string actionId = "sr12-act-" + id;
                    id++;
                    rec.RecordActionView(202, 0, tool, action, "pre_action", vPre, actionId);
                    rec.RecordActionView(202, 0, tool, action, "post_settle", vPost, actionId);
                }
                rec.RecordActionView(202, 0, "claim_wonder", "claim_wonder", "bad_seat", vWrongSeat, "sr12-bad");

                string indexPath = Path.Combine(rec.RunDirectory, "action_view_index.jsonl");
                Assert(File.Exists(indexPath), "Expected action_view_index.jsonl to be created.");
                var rows = File.ReadAllLines(indexPath)
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .Select(l => JsonSerializer.Deserialize<ActionViewIndexLine>(l)!)
                    .ToList();
                Assert(rows.Count == 8, $"Expected 8 recorded rows (4 paired ops, wrong-seat refused), got {rows.Count}.");
                foreach (var (tool, action) in ops)
                {
                    var matched = rows.Where(r => r.ToolName == tool && r.ActionType == action).ToList();
                    Assert(matched.Count == 2 && matched[0].Stage == "pre_action" && matched[1].Stage == "post_settle" &&
                           matched[0].SandboxFrame == 1000 && matched[1].SandboxFrame == 1001 &&
                           matched[0].ActionId == matched[1].ActionId,
                        $"Missing paired pre_action/post_settle rows for {tool}/{action}.");
                }
                Assert(rows.Count(r => !r.Deduplicated) == 2 && rows.Count(r => r.Deduplicated) == 6,
                    "Expected content-hash dedup across 2 unique snapshots (6 deduplicated).");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        });

        run("SR12-WC-3: SR-04/SR-14 DTO coverage, osmosis validator race guards, and civic/national project pins", () =>
        {
            string root = FindRepoRoot();
            string osmosisDiag = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.Osmosis.cs")));
            string socExt = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs")));
            string npFacts = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs")));
            string cultureReadings = StripComments(File.ReadAllText(Path.Combine(
                root, "src/HumankindLLMBridge/Extractors/CultureReadings.cs")));

            // CulturalOsmosisDto: 25 live properties + 1 legacy-archive PoolAllocationIndex = 26 total.
            var osmProps = typeof(CulturalOsmosisDto).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            Assert(osmProps.Count == 26 && osmProps.Contains("PoolAllocationIndex") &&
                   osmProps.Contains("PurchaseOrderValid") && osmProps.Contains("DiscardOrderValid") &&
                   osmProps.Contains("PlayerEventId"),
                $"Unexpected CulturalOsmosisDto property set (count={osmProps.Count}).");

            // Private global pool indices must stay excluded from serialization.
            Assert(typeof(ArtificialWonderDto).GetProperty("EmpireWideConstructionIndex")?.GetCustomAttribute<IgnoreDataMemberAttribute>() != null &&
                   typeof(EmpireWideConstructionDto).GetProperty("PoolAllocationIndex")?.GetCustomAttribute<IgnoreDataMemberAttribute>() != null,
                "Internal pool indices on wonder/EWC DTOs must carry [IgnoreDataMember].");

            // SR-14 IL parity in SandboxOrderDiagnostics.Osmosis.cs (pool slot, IsAChoice, own settlement, frame stability).
            Assert(osmosisDiag.Contains("row.PoolAllocationIndex!=index || !row.IsAChoice() || PopupToken(seat,turn,row)!=token", StringComparison.Ordinal) &&
                   osmosisDiag.Contains("OwnsSettlementSocProg(actor,row.SettlementSimulationEntityGUID)==null", StringComparison.Ordinal) &&
                   osmosisDiag.Contains("MiValidatePurchaseOsmosisSocProg", StringComparison.Ordinal) &&
                   osmosisDiag.Contains("MiValidateDiscardOsmosisSocProg", StringComparison.Ordinal) &&
                   osmosisDiag.Contains("frame!=pool.Frame || PopupToken(seat,turn,pool[index])!=token", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Osmosis.cs must mirror SR14 native osmosis checks with frame stability guard.");

            // Domain 6 osmosis & civic & territory sphere invariants.
            Assert(socExt.Contains("osm.EventType==CulturalOsmosisEventInfo.Type.CivicsShakedown", StringComparison.Ordinal) &&
                   socExt.Contains("if (city == null)", StringComparison.Ordinal) &&
                   socExt.Contains("cc.CivicEffectsPopulatedByBridge = CivicChoiceNativeEffects.IsDatabaseReady();", StringComparison.Ordinal) &&
                   socExt.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, challenger.Value)", StringComparison.Ordinal),
                "SocietyWondersEventsExtractor.cs must keep CivicsShakedown penalty gating, unresolved-city fail-closed, civic effects flag, and KnowsMajor sphere filter.");

            // CultureReadings.ReadCancelFlags binds viewer + active choice + frame stability.
            Assert(cultureReadings.Contains("def.Name!=name || def.GetChoiceIndex(choice)<0", StringComparison.Ordinal) &&
                   cultureReadings.Contains("!Equals(frame.GetValue(after),before) || !ReferenceEquals(data.GetValue(after),rows)", StringComparison.Ordinal),
                "CultureReadings.ReadCancelFlags must validate civic definition/choice and ArrayWithFrame stability.");

            // NationalProjectFacts keeps full active-ruleset definitions unlocked with off-sync SandboxCostCache fallback.
            Assert(npFacts.Contains("bool onSandboxSync = MetaEraL1Facts.IsOnSandboxSyncThreadSafe();", StringComparison.Ordinal) &&
                   npFacts.Contains("SandboxCostCache.TryGetEwcProductionCost(me, pair.Key, out var cachedCost)", StringComparison.Ordinal) &&
                   npFacts.Contains("wp.NationalProjectDefinitions.Add(stage);", StringComparison.Ordinal),
                "NationalProjectFacts.cs must keep full catalog unlocked and off-sync cost cache safe.");
        });

        run("SR12-WC-4: File caps, exact EOLs, zero BOM, lexical balance, C# 7.3 Bridge safety, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf, bool CheckCs73)[]
            {
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs", 1000, true, false),
                ("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs", 960, false, true),
                ("src/HumankindLLMBridge/Extractors/NationalProjectFacts.cs", 960, true, true),
                ("src/HumankindLLMBridge/SandboxWondersL1Access.cs", 960, true, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.Osmosis.cs", 200, true, true),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, false, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false, false),
                ("src/HumankindArena.Orchestrator/Tests/SR12WondersCultureTests.cs", 1000, true, false)
            };

            foreach (var (rel, maxLines, requireLf, checkCs73) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                if (requireLf)
                    Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                else
                    Assert(lf == 0 && crlf > 0, $"{rel} must preserve pure CRLF (crlf={crlf}, lf={lf}).");

                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} exceeds line cap {maxLines} (actual {lines}).");
                AssertBalancedDelimiters(rel, text);

                if (checkCs73)
                {
                    string code = StripCommentsAndStrings(text);
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(") &&
                           !Regex.IsMatch(code, @"\bnamespace\s+[A-Za-z0-9_.]+\s*;"),
                        $"{rel} contains C# 8+ syntax incompatible with Bridge C# 7.3.");
                }
            }

            string self = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tests/SR12WondersCultureTests.cs"));
            string selfCode = StripCommentsAndStrings(self);
            string[] bannedTokens = { "must" + "Purge", "?" + "? 0", "GetValueOrDefault" + "()", "catch " + "{}" };
            foreach (string tok in bannedTokens)
                Assert(!selfCode.Contains(tok, StringComparison.Ordinal), $"SR12WondersCultureTests.cs contains banned token {tok}.");
            Assert(!Regex.IsMatch(selfCode, @"=\s*-1\b"), "SR12WondersCultureTests.cs must avoid raw negative-one assignment literals.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int empireIndex, string loadId)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = empireIndex,
                NumberOfMajorEmpires = 4,
                LoadId = loadId,
                WorldWidth = 40,
                WorldHeight = 20
            },
            WondersAndProjects = new WondersAndProjectsState(),
            CultureAndCivics = new CultureAndCivicsState(),
            Map = new MapVisionState()
        };
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from test directory.");
    }

    private static string StripComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        bool inStr = false, inVerbatim = false, inChar = false;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < n) { sb.Append(next); i += 2; continue; }
                if (c == '\'') inChar = false;
                i++; continue;
            }
            if (inStr)
            {
                sb.Append(c);
                if (inVerbatim)
                {
                    if (c == '"' && next == '"') { sb.Append(next); i += 2; continue; }
                    if (c == '"') { inStr = false; inVerbatim = false; }
                    i++; continue;
                }
                if (c == '\\' && i + 1 < n) { sb.Append(next); i += 2; continue; }
                if (c == '"') inStr = false;
                i++; continue;
            }
            if (c == '/' && next == '/')
            {
                while (i < n && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i += 2; continue;
            }
            if (c == '@' && next == '"') { sb.Append("@\""); inStr = true; inVerbatim = true; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') { sb.Append("$@\""); inStr = true; inVerbatim = true; i += 3; continue; }
            if (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"') { sb.Append("@$\""); inStr = true; inVerbatim = true; i += 3; continue; }
            if (c == '"') { sb.Append(c); inStr = true; inVerbatim = false; i++; continue; }
            if (c == '\'') { sb.Append(c); inChar = true; i++; continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if ((c == '@' && next == '"') || (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') || (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"'))
            {
                i += c == '@' && next == '"' ? 2 : 3;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '"')
            {
                i++;
                while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '\'')
            {
                i++;
                while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; }
                sb.Append("' '"); continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string source)
    {
        int br = 0, pa = 0, bk = 0;
        var interp = new Stack<(int Depth, bool Verbatim)>();
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"' || c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"')
            { i = SkipInterpString(source, i + 3, true, interp); continue; }
            if (c == '$' && next == '"')
            { i = SkipInterpString(source, i + 2, false, interp); continue; }
            if (c == '@' && next == '"')
            {
                i += 2;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } continue; }
            if (c == '{') { br++; if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth + 1, top.Verbatim)); } }
            else if (c == '}')
            {
                if (interp.Count > 0 && interp.Peek().Depth == 0) { var top = interp.Pop(); i = SkipInterpString(source, i + 1, top.Verbatim, interp); continue; }
                br--;
                if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth - 1, top.Verbatim)); }
            }
            else if (c == '(') pa++;
            else if (c == ')') pa--;
            else if (c == '[') bk++;
            else if (c == ']') bk--;
            i++;
        }
        Assert(br == 0 && pa == 0 && bk == 0 && interp.Count == 0,
            $"{rel} has unbalanced delimiters: br={br}, pa={pa}, bk={bk}, interp={interp.Count}.");
    }

    private static int SkipInterpString(string source, int i, bool verbatim, Stack<(int Depth, bool Verbatim)> interp)
    {
        int n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (!verbatim && c == '\\') { i += 2; continue; }
            if (verbatim && c == '"' && next == '"') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '{') { if (next == '{') { i += 2; continue; } interp.Push((0, verbatim)); return i + 1; }
            if (c == '}' && next == '}') { i += 2; continue; }
            i++;
        }
        return i;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR12-WC assertion failed: " + message);
    }
}
