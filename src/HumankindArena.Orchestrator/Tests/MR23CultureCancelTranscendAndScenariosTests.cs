using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-23 Gamma verification suite:
/// - CultureEvidence !Empty(old) cancel-before-reselect &amp; transcendence invariants + [ERRATA-1] documentation.
/// - manuals/01_neolithic_and_era_evolution.md [ERRATA-5] LastTurn-bypass and ComputeFactionStatus lock notes,
///   plus &lt;= 807-char cap across manuals/00..06.
/// - docs/mr23_scenarios/*.json are 4 strict unique ScenarioPlan specs (unique SHA-256 &amp; TimeoutSeconds vs mr08..mr22)
///   pinning auto-save 1655.ctr (T296) and auto-save 1561.ctr (T202).
/// - Self-contained PlayerEventSelection osmosis gate (excluding ScientificOsmosis), line-count safety, and Contracts purity.
/// </summary>
public static class MR23CultureCancelTranscendAndScenariosTests
{
    private const string Era5Germany = "Civilization_Era5_Germany";
    private const string Era6China = "Civilization_Era6_China";
    private const string Era6Japan = "Civilization_Era6_Japan";
    private const string Era4Ottoman = "Civilization_Era4_OttomanEmpire";
    private const string Era5Zulu = "Civilization_Era5_ZuluKingdom";
    private const string Era6Turkey = "Civilization_Era6_Turkey";
    private const string Era6Brazil = "Civilization_Era6_Brazil";
    private const string Era6Ussr = "Civilization_Era6_USSR";

    public static void Register(Action<string, Action> run)
    {
        run("MR23-Gamma-1: CultureEvidence enforces !Empty(old) cancel-before-reselect, transcendence, and [ERRATA-1] notes", () =>
        {
            var empty10 = EraView(seat: 0, frame: 10, era: 5, current: Era5Germany, next: "", confirmed: false);
            var reservedA11 = EraView(seat: 0, frame: 11, era: 5, current: Era5Germany, next: Era6China, confirmed: false);
            var reservedB12 = EraView(seat: 0, frame: 12, era: 5, current: Era5Germany, next: Era6Japan, confirmed: false);
            var empty12 = EraView(seat: 0, frame: 12, era: 5, current: Era5Germany, next: "", confirmed: false);
            var reservedB13 = EraView(seat: 0, frame: 13, era: 5, current: Era5Germany, next: Era6Japan, confirmed: false);
            var confirmedB14 = EraView(seat: 0, frame: 14, era: 5, current: Era5Germany, next: Era6Japan, confirmed: true);
            var confirmedSelf11 = EraView(seat: 0, frame: 11, era: 5, current: Era5Germany, next: Era5Germany, confirmed: true);

            var reserveA = AdoptCmd("mr23-res-a", "adopt_culture", Era6China, confirm: false);
            var r1 = Verify(reserveA, OkTicket("mr23-res-a", "adopt_culture", "OrderChangeFaction"), empty10, reservedA11);
            Assert(r1.Outcome == OrderOutcomeKind.Applied && r1.Feedback.Contains(Era6China, StringComparison.Ordinal),
                $"Initial reservation A from empty must apply, got {r1.Outcome}: {r1.Feedback}");

            var overwriteB = AdoptCmd("mr23-ow-b", "adopt_culture", Era6Japan, confirm: false);
            var rOverwrite = Verify(overwriteB, OkTicket("mr23-ow-b", "adopt_culture", "OrderChangeFaction"), reservedA11, reservedB12);
            Assert(rOverwrite.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Replacing reservation A->B without cancel must fail closed (!Empty(old)), got {rOverwrite.Outcome}: {rOverwrite.Feedback}");

            string? preflightErr = SimulationOrderToolHandler.ValidateAgainstLiveState(overwriteB, reservedA11);
            Assert(preflightErr != null && preflightErr.Contains("ERROR [PendingCultureConfirmation]", StringComparison.Ordinal),
                $"Validator must reject adopt_culture(B) while A is reserved, got: {preflightErr}");

            var cancelA = TransitionCmd("mr23-cancel-a", "cancel_culture_change", Era6China);
            var rCancel = Verify(cancelA, OkTicket("mr23-cancel-a", "cancel_culture_change", "OrderCancelChangeFaction"), reservedA11, empty12);
            Assert(rCancel.Outcome == OrderOutcomeKind.Applied && rCancel.Feedback.Contains("cleared", StringComparison.OrdinalIgnoreCase),
                $"Cancel A must verify empty state, got {rCancel.Outcome}: {rCancel.Feedback}");

            var reserveB = AdoptCmd("mr23-res-b", "adopt_culture", Era6Japan, confirm: false);
            var r2 = Verify(reserveB, OkTicket("mr23-res-b", "adopt_culture", "OrderChangeFaction"), empty12, reservedB13);
            Assert(r2.Outcome == OrderOutcomeKind.Applied && r2.Feedback.Contains(Era6Japan, StringComparison.Ordinal),
                $"Reselecting B after cancel must apply, got {r2.Outcome}: {r2.Feedback}");

            var confirmB = TransitionCmd("mr23-confirm-b", "confirm_culture_change", Era6Japan);
            var rConfirm = Verify(confirmB, OkTicket("mr23-confirm-b", "confirm_culture_change", "OrderConfirmChangeFaction"), reservedB13, confirmedB14);
            Assert(rConfirm.Outcome == OrderOutcomeKind.Applied,
                $"Confirming reserved B must apply, got {rConfirm.Outcome}: {rConfirm.Feedback}");

            var rConfirmFromEmpty = Verify(confirmB, OkTicket("mr23-confirm-b", "confirm_culture_change", "OrderConfirmChangeFaction"), empty12, confirmedB14);
            Assert(rConfirmFromEmpty.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Confirming without an unconfirmed reservation must stay PendingOrUnverified, got {rConfirmFromEmpty.Outcome}.");

            var rWrongOrder = Verify(confirmB, OkTicket("mr23-confirm-b", "confirm_culture_change", "OrderChangeFaction"), reservedB13, confirmedB14);
            Assert(rWrongOrder.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"confirm_culture_change with wrong native OrderType must stay PendingOrUnverified, got {rWrongOrder.Outcome}.");

            var transcendOk = AdoptCmd("mr23-tr-ok", "transcend_culture", Era5Germany, confirm: true);
            var rTranscendOk = Verify(transcendOk, OkTicket("mr23-tr-ok", "transcend_culture", "OrderChangeFaction"), empty10, confirmedSelf11);
            Assert(rTranscendOk.Outcome == OrderOutcomeKind.Applied,
                $"Transcendence matching CurrentFactionName must apply, got {rTranscendOk.Outcome}: {rTranscendOk.Feedback}");

            var transcendBad = AdoptCmd("mr23-tr-bad", "transcend_culture", Era6China, confirm: true);
            var rTranscendBad = Verify(transcendBad, OkTicket("mr23-tr-bad", "transcend_culture", "OrderChangeFaction"), empty10, reservedA11);
            Assert(rTranscendBad.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Transcendence with mismatched factionName must stay PendingOrUnverified, got {rTranscendBad.Outcome}.");

            string root = FindRepoRoot();
            string cePath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "CultureEvidence.cs");
            string ceSrc = File.ReadAllText(cePath, Encoding.UTF8);
            foreach (string tok in new[] { "[ERRATA-1]", "!Empty(old)", "LockedByEra(16)", "IgnoreFactionStatus=false", "OrderInstantChangeFaction" })
                Assert(ceSrc.Contains(tok, StringComparison.Ordinal), $"CultureEvidence.cs missing '{tok}'.");
        });

        run("MR23-Gamma-2: manuals/01 documents LastTurn bypass & ComputeFactionStatus locks and manuals/00..06 stay <= 807 chars", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m01 = File.ReadAllText(Path.Combine(manualsDir, "01_neolithic_and_era_evolution.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "FactionConfirmation (1)",
                         "OrderConfirmChangeFaction",
                         "82",
                         "EveryoneIsDead (12)",
                         "EndGameStatus = 2",
                         "bypassing `LastTurn (1)`",
                         "ComputeFactionStatus",
                         "LockedByFame(4)",
                         "LockedByScience(8)",
                         "LockedByEra(16)",
                         "IgnoreFactionStatus=false"
                     })
                Assert(m01.Contains(tok, StringComparison.Ordinal), $"manuals/01 missing '{tok}'.");
        });

        run("MR23-Gamma-3: 4 strict unique docs/mr23_scenarios/*.json specs pinning auto-save 1655 (T296) & 1561 (T202)", () =>
        {
            string root = FindRepoRoot();
            string mr23Dir = Path.Combine(root, "docs", "mr23_scenarios");
            string[] expected =
            {
                "mr23_b5_b10_diagnostics_and_lock_guard.json",
                "mr23_era5_secondary_and_osmosis_gate.json",
                "mr23_era5_transition_and_cancel_reselect.json",
                "mr23_era_limit_faction_confirmation_bypass.json"
            };
            Assert(Directory.Exists(mr23Dir), "docs/mr23_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr23Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr23_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr23Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr23_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-23.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 14700, 15000, 15300, 15600 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-23 TimeoutSeconds must be exactly [14700, 15000, 15300, 15600], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios", "mr20_scenarios", "mr21_scenarios", "mr22_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-23 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-23 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
            const string t202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";

            AssertPin1655(plans["mr23_era5_transition_and_cancel_reselect.json"], t296Sha, "mr23_era5_transition_and_cancel_reselect.json");
            AssertPin1655(plans["mr23_b5_b10_diagnostics_and_lock_guard.json"], t296Sha, "mr23_b5_b10_diagnostics_and_lock_guard.json");
            AssertPin1561(plans["mr23_era5_secondary_and_osmosis_gate.json"], t202Sha, "mr23_era5_secondary_and_osmosis_gate.json");
            AssertPin1561(plans["mr23_era_limit_faction_confirmation_bypass.json"], t202Sha, "mr23_era_limit_faction_confirmation_bypass.json");
        });

        run("MR23-Gamma-4: PlayerEventSelection excludes ScientificOsmosis, line-count guardholds, and Contracts purity", () =>
        {
            string root = FindRepoRoot();
            string cePath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "CultureEvidence.cs");
            string prepPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Scenarios", "PreparationOrder.Culture.cs");
            string eventSelPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "PlayerEventSelection.cs");
            Assert(File.ReadAllLines(cePath, Encoding.UTF8).Length < 950 &&
                   File.ReadAllLines(prepPath, Encoding.UTF8).Length < 950 &&
                   File.ReadAllLines(eventSelPath, Encoding.UTF8).Length < 950,
                "CultureEvidence.cs, PreparationOrder.Culture.cs, and PlayerEventSelection.cs must stay < 950 lines.");

            string eventSelSrc = File.ReadAllText(eventSelPath, Encoding.UTF8);
            Assert(eventSelSrc.Contains("offer.OsmosisType is not (\"TechnologyForSale\" or \"CivicsShakedown\")", StringComparison.Ordinal) &&
                   eventSelSrc.Contains("item.OsmosisType is not (\"TechnologyForSale\" or \"CivicsShakedown\")", StringComparison.Ordinal),
                "PlayerEventSelection.cs must gate both translate and receipt paths strictly to {TechnologyForSale, CivicsShakedown}.");

            bool referencesPlayerScope = typeof(EraAndCultureState).Assembly.GetReferencedAssemblies()
                .Any(a => string.Equals(a.Name, "PlayerScope", StringComparison.OrdinalIgnoreCase) ||
                          (a.Name?.Contains("PlayerScope", StringComparison.OrdinalIgnoreCase) ?? false));
            Assert(!referencesPlayerScope, "HumankindArena.Contracts must remain pure DTOs with zero PlayerScope reference.");

            // auto-save 1561 (T202) E0 Era 4 OttomanEmpire osmosis gate check.
            var osmView = BuildBaseView(seat: 0, frame: 29, turn: 202);
            osmView.Meta.KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 0, IsSelf = true }, new() { EmpireIndex = 2 } };
            osmView.EraAndCulture.CurrentEraIndex = 4;
            osmView.EraAndCulture.CurrentFactionName = Era4Ottoman;
            osmView.CultureAndCivics.OsmosisListComplete = true;
            osmView.Settlements = new List<SettlementCompleteState> { new() { SettlementGuid = 9001UL, Status = "City" } };

            string passiveId = PlayerEventIdentity.Offer(0, 202, 2, 2, 9001UL, "ScientificOsmosis", "Technology_Era4_01", "", "mr23", "t");
            string techId = PlayerEventIdentity.Offer(0, 202, 3, 2, 9001UL, "TechnologyForSale", "Technology_Era4_02", "", "mr23", "t");
            string civicId = PlayerEventIdentity.Offer(0, 202, 5, 2, 9001UL, "CivicsShakedown", "Civics_Army01", "Civics_Army01_Choice02", "mr23", "t");
            osmView.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PlayerEventId = passiveId, Receiver = 0, InfluencerEmpireIndex = 2, SettlementGuid = 9001UL,
                    OsmosisType = "ScientificOsmosis", ItemName = "Technology_Era4_01", IsChoice = true,
                    PurchaseOrderValid = true, DiscardOrderValid = true
                },
                new()
                {
                    PlayerEventId = techId, Receiver = 0, InfluencerEmpireIndex = 2, SettlementGuid = 9001UL,
                    OsmosisType = "TechnologyForSale", ItemName = "Technology_Era4_02", IsChoice = true,
                    PurchaseOrderValid = true, DiscardOrderValid = true
                },
                new()
                {
                    PlayerEventId = civicId, Receiver = 0, InfluencerEmpireIndex = 2, SettlementGuid = 9001UL,
                    OsmosisType = "CivicsShakedown", ItemName = "Civics_Army01", CivicChoiceName = "Civics_Army01_Choice02",
                    IsChoice = true, PurchaseOrderValid = true, DiscardOrderValid = true
                }
            };

            var passiveBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr23-osm-passive-buy", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = passiveId, ["choice"] = "purchase" }, osmView);
            var passiveDiscard = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr23-osm-passive-dis", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = passiveId, ["choice"] = "discard" }, osmView);
            Assert(passiveBuy.Cmd == null && passiveDiscard.Cmd == null,
                $"ScientificOsmosis must be rejected for purchase and discard, got buy={passiveBuy.Error}, discard={passiveDiscard.Error}");

            var techBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr23-osm-tech", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = techId, ["choice"] = "purchase" }, osmView);
            var civicBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr23-osm-civic", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = civicId, ["choice"] = "purchase" }, osmView);
            Assert(techBuy.Cmd != null && civicBuy.Cmd != null,
                $"TechnologyForSale and CivicsShakedown must remain actionable (techErr={techBuy.Error}, civicErr={civicBuy.Error}).");
        });
    }

    private static (OrderOutcomeKind Outcome, string Feedback) Verify(
        GameActionCommandDto cmd, GameActionResultDto ticket, EmpireCompleteHumanView before, EmpireCompleteHumanView after) =>
        SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);

    private static GameActionCommandDto AdoptCmd(string id, string op, string faction, bool confirm) => new()
    {
        ActionId = id,
        ActionType = op,
        Parameters = new Dictionary<string, string> { ["factionName"] = faction, ["confirm"] = confirm ? "true" : "false" }
    };

    private static GameActionCommandDto TransitionCmd(string id, string op, string target) => new()
    {
        ActionId = id,
        ActionType = op,
        Parameters = new Dictionary<string, string> { ["expectedCulture"] = target }
    };

    private static GameActionResultDto OkTicket(string id, string op, string orderType) => new()
    {
        ActionId = id,
        ActionType = op,
        OrderType = orderType,
        OrderResponse = "Valid",
        PostOrderResponse = "Valid",
        PostOrderResponseValue = 1,
        Succeeded = true
    };

    private static EmpireCompleteHumanView EraView(int seat, int frame, int era, string current, string next, bool confirmed)
    {
        var view = BuildBaseView(seat, frame, turn: 296);
        bool chosen = next.Length > 0;
        view.EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = era,
            CurrentFactionName = current,
            IsNextEraUnlocked = true,
            HasNextFactionCatalog = true,
            EraStarsEarned = 7,
            EraStarsRequired = 7,
            HasChosenNextFaction = chosen,
            NextFactionName = next,
            IsNextFactionConfirmed = confirmed,
            NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = Era6China, EraIndex = 6, IsAvailable = true, Status = "Unlocked" },
                new() { FactionName = Era6Japan, EraIndex = 6, IsAvailable = true, Status = "Unlocked" },
                new() { FactionName = current, EraIndex = era, IsAvailable = true, Status = "Unlocked" }
            },
            NextFactionChoice = new NextFactionChoiceDto
            {
                NextFactionName = next,
                IsChosen = chosen,
                IsConfirmed = confirmed,
                CanConfirm = chosen && !confirmed,
                CanCancel = chosen && !confirmed,
                FirstObservedPendingTurn = chosen ? 296 : null
            }
        };
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr23-gamma", LoadId = "mr23-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = 20, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 200 },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static void AssertPin1655(ScenarioPlan plan, string sha, string name)
    {
        AssertPin(plan, "auto-save 1655", sha, 296, name);
        AssertSeat(plan, 0, 5, Era5Germany, minStars: 7, minOsmosis: null, name);
        AssertSeat(plan, 1, 6, Era6Turkey, minStars: 21, minOsmosis: 1, name);
        AssertSeat(plan, 2, 6, Era6Brazil, minStars: 4, minOsmosis: null, name);
        AssertSeat(plan, 3, 6, Era6Ussr, minStars: 4, minOsmosis: null, name);
    }

    private static void AssertPin1561(ScenarioPlan plan, string sha, string name)
    {
        AssertPin(plan, "auto-save 1561", sha, 202, name);
        AssertSeat(plan, 0, 4, Era4Ottoman, minStars: 4, minOsmosis: 2, name);
        AssertSeat(plan, 1, 6, Era6Turkey, minStars: 0, minOsmosis: null, name);
        AssertSeat(plan, 2, 5, Era5Zulu, minStars: 7, minOsmosis: null, name);
        AssertSeat(plan, 3, 6, Era6Ussr, minStars: 0, minOsmosis: null, name);
    }

    private static void AssertSeat(ScenarioPlan plan, int seat, int era, string culture, int minStars, int? minOsmosis, string name)
    {
        var req = plan.Require.SingleOrDefault(r => r.Seat == seat);
        Assert(req != null && req.Alive == true && req.Era == era && req.Culture == culture &&
               req.MinEraStars == minStars && req.MinOsmosis == minOsmosis,
            $"{name} seat {seat} baseline mismatch (expected Era {era} {culture}, stars>={minStars}, osm={minOsmosis?.ToString() ?? "null"}).");
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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
        if (!condition) throw new InvalidOperationException("MR23-Gamma assertion failed: " + message);
    }
}
