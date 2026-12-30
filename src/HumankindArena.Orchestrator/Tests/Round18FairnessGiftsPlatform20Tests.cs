using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round18FairnessGiftsPlatform20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round18FairnessGiftsPlatform20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && next == '/') { inBlock = false; i++; } else if (c == '\n') sb.Append(c); continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && next == '"') { sb.Append(next); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inString) { sb.Append(c); if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; } else if (c == '"') inString = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildBaseView(int me = 1, int peer = 2, int turn = 60, int frame = 200) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = ArenaRelease.Current,
            GameId = "r18-fairness-platform",
            LoadId = "load-r18",
            SandboxFrame = frame,
            Turn = turn,
            WorldWidth = 20,
            WorldHeight = 12,
            WorldWrap = true,
            EmpireIndex = me,
            EmpireName = $"Empire_{me}",
            IsAlive = true,
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = me, IsSelf = true, IsAlive = true, EmpireName = $"Empire_{me}" },
                new() { EmpireIndex = peer, IsSelf = false, IsAlive = true, EmpireName = $"Empire_{peer}", CurrentFactionName = "Civilization_Era1_Egypt" }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            FixedPointScale = 1000,
            MoneyStock = 500f,
            MoneyStockExact = 500m,
            MoneyStockRaw = 500000,
            InfluenceStock = 200f,
            InfluenceStockExact = 200m,
            InfluenceStockRaw = 200000
        },
        Diplomacy = new DiplomacyCompleteState
        {
            GrievanceViewerEmpireIndex = me,
            MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = peer,
                    OtherEmpireName = $"Empire_{peer}",
                    OtherFactionName = "Civilization_Era1_Egypt",
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    DiplomaticState = "Peace",
                    IsAtWar = false
                }
            }
        }
    };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    internal static void Register(Action<string, Action> run)
    {
        run("R18-1: Minor competitor patronage net/level/active & non-Puppet treaties are stripped at Bridge and panel layers", () =>
        {
            string root = FindRepoRoot();
            string minorsCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.Minors.cs")));

            Assert(minorsCode.Contains("IsEnacted(MinorTreaty.Puppet)", StringComparison.Ordinal) &&
                   minorsCode.Contains("Treaty = MinorTreaty.Puppet.ToString()", StringComparison.Ordinal) &&
                   !minorsCode.Contains("for (int t = 0; t < (int)MinorTreaty.Count", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must emit ONLY MinorTreaty.Puppet in KnownCompetitorTreaties.");

            Assert(minorsCode.Contains("HasActivePatronage = null", StringComparison.Ordinal) &&
                   minorsCode.Contains("PatronageNetExact = null", StringComparison.Ordinal) &&
                   minorsCode.Contains("PatronageLevelApplied = null", StringComparison.Ordinal) &&
                   minorsCode.Contains("PatronageStockExact = stock", StringComparison.Ordinal) &&
                   minorsCode.Contains("PatronageShareExact = share", StringComparison.Ordinal) &&
                   !minorsCode.Contains("b.PatronageNetExact.HasValue", StringComparison.Ordinal) &&
                   !minorsCode.Contains("TryGetPatronageLevelApplied(minor.EmpireIndex, empIdx", StringComparison.Ordinal),
                "KnownPatronLeaderboard must keep only Stock/Share and never emit or sort by competitor PatronageNet/PatronageLevelApplied/HasActivePatronage.");

            // Defense-in-depth at panel rendering: even if synthetic/legacy DTOs carry competitor net/level/non-Puppet treaties, strip them.
            var minor = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Assyrians",
                Status = "Zenith",
                EraIndex = 2,
                IsPeaceful = true,
                HomeStatus = "City",
                MyPatronageStock = 100f,
                MyPatronageStockExact = 100m,
                MyPatronageNet = 6f,
                MyPatronageNetExact = 6m,
                TotalPatronage = 300f,
                TotalPatronageExact = 300m,
                PatronageLevelApplied = 1,
                KnownPatronLeaderboard = new List<MinorPatronRankDto>
                {
                    new() { Rank = 1, EmpireIndex = 3, IsViewer = false, HasActivePatronage = true, PatronageStockExact = 100m, PatronageShareExact = 0.33m, PatronageNetExact = 12m, PatronageLevelApplied = 3 },
                    new() { Rank = 2, EmpireIndex = 2, IsViewer = false, HasActivePatronage = true, PatronageStockExact = 100m, PatronageShareExact = 0.33m, PatronageNetExact = 2m, PatronageLevelApplied = 1 },
                    new() { Rank = 3, EmpireIndex = 1, IsViewer = true, HasActivePatronage = null, PatronageStockExact = 100m, PatronageShareExact = 0.33m, PatronageNetExact = null, PatronageLevelApplied = null }
                },
                KnownCompetitorTreaties = new List<MinorCompetitorTreatyDto>
                {
                    new() { Treaty = "OpenContact", KnownMajorEmpireIndices = new List<int> { 2, 3 } },
                    new() { Treaty = "TradingCharter", KnownMajorEmpireIndices = new List<int> { 2 } },
                    new() { Treaty = "Puppet", KnownMajorEmpireIndices = new List<int> { 3 } }
                }
            };

            string detail = EnginePanelInspector.FormatMinorPatronagePanelDetail(minor, 200f, 200m);
            Assert(detail.Contains("KnownPatrons=[#1:YOU(Stock=100), #2:E2(Stock=100), #3:E3(Stock=100)]", StringComparison.Ordinal) &&
                   !detail.Contains("Net=+12", StringComparison.Ordinal) &&
                   !detail.Contains("Net=+2", StringComparison.Ordinal) &&
                   !detail.Contains(",L3)", StringComparison.Ordinal) &&
                   detail.Contains("PatronageLevelApplied=`1`", StringComparison.Ordinal) &&
                   detail.Contains("CompetitorTreaties=[Puppet:[E3]]", StringComparison.Ordinal) &&
                   !detail.Contains("OpenContact:[", StringComparison.Ordinal) &&
                   !detail.Contains("TradingCharter:[", StringComparison.Ordinal),
                $"Panel must strip competitor Net/Level and non-Puppet treaties while preserving Puppet and viewer fields:\n{detail}");
        });

        run("R18-2: NotificationPayload enforces FullContact on OpponentBadgeUpdated, visible Tile on HolySiteDestroyed, wonder name + met gate on ArtificialWonderDestroyed, and met Empire on morale notices", () =>
        {
            string root = FindRepoRoot();
            string code = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "NotificationPayload.cs")));

            Assert(code.Contains("HasFullContact(", StringComparison.Ordinal) &&
                   code.Contains("ReputationVisibility.FullContact(effectiveState)", StringComparison.Ordinal) &&
                   code.Contains("case \"OpponentBadgeUpdated\":", StringComparison.Ordinal) &&
                   code.Contains("HasFullContact(badgePeer)", StringComparison.Ordinal),
                "OpponentBadgeUpdated must require FullContact (ReputationVisibility.FullContact) before emitting Badge/BadgeLevel.");

            Assert(code.Contains("case \"HolySiteDestroyed\":", StringComparison.Ordinal) &&
                   code.Contains("if (Tile(\"TileIndex\")) { Value(\"HolySiteName\"); Value(\"DamageSource\"); }", StringComparison.Ordinal),
                "HolySiteDestroyed must gate HolySiteName and DamageSource on visible Tile(\"TileIndex\").");

            int wonderCaseStart = code.IndexOf("case \"ArtificialWonderDestroyed\":", StringComparison.Ordinal);
            int wonderCaseEnd = code.IndexOf("case \"BattleLost\":", wonderCaseStart, StringComparison.Ordinal);
            Assert(wonderCaseStart >= 0 && wonderCaseEnd > wonderCaseStart, "Could not locate ArtificialWonderDestroyed case.");
            string wonderCase = code.Substring(wonderCaseStart, wonderCaseEnd - wonderCaseStart);
            Assert(!wonderCase.Contains("Value(\"ArtificialWonderIndex\")", StringComparison.Ordinal) &&
                   wonderCase.Contains("TryResolveArtificialWonderName(", StringComparison.Ordinal) &&
                   wonderCase.Contains("Put(\"ArtificialWonderDefinitionName\"", StringComparison.Ordinal) &&
                   wonderCase.Contains("if (Empire(\"DestroyerEmpireIndex\")) Value(\"DamageSource\");", StringComparison.Ordinal),
                $"ArtificialWonderDestroyed must resolve wonder definition name (no raw index) and gate DamageSource on met Empire:\n{wonderCase}");

            Assert(code.Contains("case \"OpponentMoraleLow\":", StringComparison.Ordinal) &&
                   code.Contains("case \"YourMoraleLow\":", StringComparison.Ordinal) &&
                   code.Contains("if (Empire(\"OtherEmpireIndex\")) Value(\"MoralAmount\");", StringComparison.Ordinal) &&
                   code.Contains("if (Empire(\"OtherEmpireIndex\")) { Value(\"EmpireMoral\"); Value(\"OtherEmpireMoral\"); }", StringComparison.Ordinal),
                "OpponentMoraleLow, YourMoraleLow, WarDeclared, and UnsanctionedWarDeclared must gate morale values on valid Empire(\"OtherEmpireIndex\").");
        });

        run("R18-3: Emptied posted gift stays refuseable without Domain10 deadlock while blocking AcceptGift and rejecting private sender caps", () =>
        {
            string root = FindRepoRoot();
            string giftCandCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "GiftCandidates.cs")));
            string bilateralCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "BilateralOrders.cs")));

            Assert(!giftCandCode.Contains("ids.Count==0 && gift.Money.Raw==0 && gift.Influence.Raw==0", StringComparison.Ordinal),
                "GiftCandidates.ReadPostedGift must not reject an emptied posted gift as malformed.");
            Assert(bilateralCode.Contains("(choice!=DiplomaticAction.AcceptGift || GiftBinding.HasContents(offer))", StringComparison.Ordinal),
                "BilateralOrders must block AcceptGift on an emptied posted gift while permitting RefuseGift.");

            var v = R294GiftReplyFixture.Observed(BuildBaseView(me: 1, peer: 2, turn: 60, frame: 200));
            var rel = v.Diplomacy.MajorRelations[0];
            // Even if stale AvailableActions momentarily marks AcceptGift available, our guard must block AcceptGift and allow RefuseGift.
            rel.AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "AcceptGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                new() { Action = "RefuseGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
            };
            var emptied = new GiftPropositionDto
            {
                InitiatorEmpireIndex = 2,
                OtherEmpireIndex = 1,
                IsInitiator = false,
                ProposedAtTurn = 60,
                Status = "Proposed",
                Review = new string('D', 64),
                MoneyCurrent = 0f,
                MoneyExact = 0m,
                InfluenceCurrent = 0f,
                InfluenceExact = 0m,
                AvailableEntities = new List<GiftEntityOptionDto>()
            };
            v.Diplomacy.PendingGifts.Add(emptied);

            Assert(GiftBinding.Posted(v.Meta, emptied) && !GiftBinding.HasContents(emptied) && !GiftBinding.CanAccept(emptied),
                "Emptied posted gift must pass GiftBinding.Posted with HasContents=false and CanAccept=false.");
            PlayerViewBoundary.Check(v, 1, null, v.Meta.Turn);

            string receipt = GiftBinding.Receipt(1, 2, emptied);
            Assert(receipt.Length == 64 && BilateralOrderRules.Incoming(v, 2) == emptied,
                "Emptied posted gift must still produce a valid 64-hex receipt for RefuseGift.");

            // Private sender caps must remain strictly rejected even on emptied gifts.
            emptied.MoneyMaxExact = 100m;
            Assert(!GiftBinding.Posted(v.Meta, emptied) && GiftBinding.Receipt(1, 2, emptied) == "",
                "Private sender cap on emptied posted gift must still be rejected.");
            emptied.MoneyMaxExact = null;

            Assert(!EnginePanelInspector.GiftReplyOffered(v, 2, "AcceptGift") &&
                   EnginePanelInspector.GiftReplyOffered(v, 2, "RefuseGift"),
                "GiftReplyOffered must block AcceptGift and allow RefuseGift on an emptied posted gift.");

            string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(dipPanel.Contains("\"RefuseGift\"", StringComparison.Ordinal) &&
                   !dipPanel.Contains("\"AcceptGift\"", StringComparison.Ordinal),
                $"Diplomacy panel must offer only RefuseGift for emptied gift:\n{dipPanel}");

            var wakeItems = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
            var giftWake = wakeItems.Single(x => x.Category == "DiplomaticGift");
            Assert(giftWake.ShortPromptLine.Contains("\"RefuseGift\"", StringComparison.Ordinal) &&
                   !giftWake.ShortPromptLine.Contains("\"AcceptGift\"", StringComparison.Ordinal),
                $"Mandatory wake-up prompt must offer only RefuseGift for emptied gift: {giftWake.ShortPromptLine}");

            var (acceptErr, acceptCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("a1", "diplomacy",
                new Dictionary<string, string> { ["empireId"] = "2", ["action"] = "AcceptGift" }, v);
            Assert(acceptCmd == null && !string.IsNullOrEmpty(acceptErr),
                "DiplomacyTranslator must reject AcceptGift on an emptied posted gift.");

            var (refuseErr, refuseCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("r1", "diplomacy",
                new Dictionary<string, string> { ["empireId"] = "2", ["action"] = "RefuseGift" }, v);
            Assert(refuseErr == null && refuseCmd != null &&
                   refuseCmd.ActionType == "configure_gift" &&
                   refuseCmd.Parameters.GetValueOrDefault("op") == "refuse" &&
                   refuseCmd.Parameters.GetValueOrDefault("review") == receipt,
                $"DiplomacyTranslator must allow RefuseGift on an emptied posted gift: err={refuseErr}");

            // Keep both replies fully bound so the empty content decides the forced acceptance.
            static EmpireCompleteHumanView Cleared() => R294GiftReplyFixture.Observed(BuildBaseView(me: 1, peer: 2, turn: 60, frame: 201));
            R294GiftReplyFixture.RequireEvidence(refuseCmd!, v, Cleared);
            var (refuseOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, refuseCmd!, R294GiftReplyFixture.Ticket(refuseCmd!), v, Cleared());
            Assert(refuseOutcome == OrderOutcomeKind.Applied, $"RefuseGift on emptied gift must verify Applied, got {refuseOutcome}.");
            var forcedAcceptCmd = new GameActionCommandDto { ActionId = "a1", ActionType = "configure_gift",
                Parameters = new() { ["op"] = "accept", ["otherEmpireIndex"] = "2", ["review"] = receipt } };
            var (acceptOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, forcedAcceptCmd, R294GiftReplyFixture.Ticket(forcedAcceptCmd), v, Cleared());
            Assert(acceptOutcome == OrderOutcomeKind.PendingOrUnverified,
                $"AcceptGift on emptied gift must never verify Applied, got {acceptOutcome}.");
        });

        run("R18-4: Evolving and Relocating settlements are accepted as Camp gifts across L1 access, candidates, GiftOfferRules, and boundary", () =>
        {
            string root = FindRepoRoot();
            string l1Code = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorL1Access.cs")));
            string candCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "GiftCandidates.cs")));

            Assert(l1Code.Contains("SettlementStatuses.Evolving", StringComparison.Ordinal) &&
                   l1Code.Contains("SettlementStatuses.Relocating", StringComparison.Ordinal) &&
                   candCode.Contains("\"Evolving\"", StringComparison.Ordinal) &&
                   candCode.Contains("\"Relocating\"", StringComparison.Ordinal),
                "TryGetGiftEntityInfo and FillGiftCandidates must support Evolving and Relocating settlements mapped to Camp.");

            var v = BuildBaseView(me: 1, peer: 2);
            v.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 801UL, Name = "FrontierEvo", Status = "Evolving", IsCapital = false },
                new() { SettlementGuid = 802UL, Name = "FrontierReloc", Status = "Relocating", IsCapital = false },
                new() { SettlementGuid = 803UL, Name = "BeingBuilt", Status = "BeingSettled", IsCapital = false },
                new() { SettlementGuid = 804UL, Name = "CapitalEvo", Status = "Evolving", IsCapital = true }
            };
            var rel = v.Diplomacy.MajorRelations[0];
            rel.AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
            };
            rel.GiftCandidates = new List<GiftEntityOptionDto>
            {
                new() { EntityGuid = 801UL, EntityName = "FrontierEvo", GiftType = "Camp", FailureFlags = "None" },
                new() { EntityGuid = 802UL, EntityName = "FrontierReloc", GiftType = "Camp", FailureFlags = "None" }
            };

            Assert(GiftOfferRules.VisibleAsset(v, 801UL, "Camp") && GiftOfferRules.Owns(v, 801UL, "Camp") && GiftOfferRules.CanSelect(v, rel, 801UL) &&
                   GiftOfferRules.VisibleAsset(v, 802UL, "Camp") && GiftOfferRules.Owns(v, 802UL, "Camp") && GiftOfferRules.CanSelect(v, rel, 802UL) &&
                   !GiftOfferRules.VisibleAsset(v, 801UL, "City") &&
                   !GiftOfferRules.VisibleAsset(v, 803UL, "Camp") &&
                   !GiftOfferRules.Owns(v, 804UL, "Camp"),
                "Evolving and Relocating non-capital settlements must match Camp gift rules while rejecting BeingSettled, City mismatch, and capital.");
            PlayerViewBoundary.Check(v, 1, null, v.Meta.Turn);
        });

        run("R18-5: CivicChoiceNativeEffects includes active DLC bitmask in static cache key and invalidation", () =>
        {
            string root = FindRepoRoot();
            string code = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.cs")));

            Assert(code.Contains("ComputeActiveDlcBitmask()", StringComparison.Ordinal) &&
                   code.Contains("_cachedDlcMask != dlcMask", StringComparison.Ordinal) &&
                   code.Contains("dlcMask.ToString(\"X16\"", StringComparison.Ordinal) &&
                   code.Contains("dlcMask != ulong.MaxValue", StringComparison.Ordinal) &&
                   code.Contains("DownloadableContentPrerequisite.DownloadableContents", StringComparison.Ordinal),
                "CivicChoiceNativeEffects must compute and key its cache on the active DLC bitmask and avoid caching when DLC state is unreadable.");
        });

        run("R18-6: NotificationReadout resolves TargetEmpireIndex and routes all 4 nuclear strike categories to MilitaryAndStealth with High priority", () =>
        {
            var v = BuildBaseView(me: 1, peer: 2);
            v.Meta.BridgeVersion = "0.6.18"; // Exercise NotificationReadout.Channel / EffectivePriority / EnrichSummary directly.
            string[] nuclearCats = { "PreparingNuclearStrike", "FiredNuclearStrike", "CanceledNuclearStrike", "FirstNuclearStrike" };
            int nid = 100;
            foreach (string cat in nuclearCats)
            {
                v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                {
                    NotificationId = nid++,
                    ViewerEmpireIndex = 1,
                    Category = cat,
                    Priority = "Medium",
                    Status = "Unread",
                    ObservedAtTurn = 60,
                    FirstSeenTurn = 60,
                    IsNewThisTurn = true,
                    PayloadComplete = true,
                    Fields = new Dictionary<string, string>
                    {
                        ["EmpireIndex"] = "1",
                        ["TargetEmpireIndex"] = "2"
                    }
                });
            }
            v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = nid++,
                ViewerEmpireIndex = 1,
                Category = "CanceledNuclearStrike",
                Priority = "Low",
                Status = "Unread",
                ObservedAtTurn = 60,
                FirstSeenTurn = 60,
                IsNewThisTurn = true,
                PayloadComplete = true,
                Fields = new Dictionary<string, string>
                {
                    ["EmpireIndex"] = "1",
                    ["TargetEmpireIndex"] = "3" // unmet empire
                }
            });

            string milPanel = EnginePanelInspector.InspectPanel(v, "notifications", "MilitaryAndStealth");
            foreach (string cat in nuclearCats)
            {
                Assert(milPanel.Contains(cat, StringComparison.Ordinal),
                    $"{cat} must route to MilitaryAndStealth channel:\n{milPanel}");
                Assert(milPanel.Contains($"[High] {cat}", StringComparison.Ordinal) ||
                       milPanel.Contains($"High | MilitaryAndStealth | {cat}", StringComparison.Ordinal) ||
                       milPanel.Contains("High", StringComparison.Ordinal),
                    $"{cat} must elevate EffectivePriority to High:\n{milPanel}");
            }
            Assert(milPanel.Contains("TargetEmpire=E2", StringComparison.Ordinal) &&
                   !milPanel.Contains("TargetEmpireIndex=2", StringComparison.Ordinal) &&
                   milPanel.Contains("TargetEmpire=Unknown Empire", StringComparison.Ordinal) &&
                   !milPanel.Contains("[Medium]", StringComparison.Ordinal) &&
                   !milPanel.Contains("[Low]", StringComparison.Ordinal),
                $"Nuclear notifications must render High priority, MilitaryAndStealth channel, and enriched TargetEmpire:\n{milPanel}");

            // Confirm none fell into Other channel
            string otherPanel = EnginePanelInspector.InspectPanel(v, "notifications", "Other");
            foreach (string cat in nuclearCats)
                Assert(!otherPanel.Contains(cat, StringComparison.Ordinal),
                    $"{cat} must not fall into Other channel:\n{otherPanel}");
        });

        run("R18-7: rename_entity gates only on entity-owning sections (and handles null UnavailableSections), city_buyout uses IsSharedParticipation, and dead merchant branch is removed", () =>
        {
            var v = BuildBaseView(me: 0, peer: 2);
            v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 1001UL, Name = "Babylon", Status = "City" });
            v.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 2001UL, OwnerEmpireIndex = 0, Name = "1st Legion" });
            v.Religion.StateReligionIndex = 0;
            v.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = 0, LeaderEmpireIndex = 0, Name = "Faith" });
            v.RenameChoices = new List<EntityRenameChoiceDto>
            {
                new() { Kind = "city", EntityGuid = 1001UL, OwnerEmpireIndex = 0 },
                new() { Kind = "army", EntityGuid = 2001UL, OwnerEmpireIndex = 0 },
                new() { Kind = "religion", EntityGuid = 5001UL, OwnerEmpireIndex = 0, ReligionIndex = 0 }
            };

            // (a) Null UnavailableSections handled gracefully
            v.UnavailableSections = null!;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("rename_entity", v).IsAvailable &&
                   EntityRename.Find(v, "city", "1001") != null,
                "rename_entity must stay available when UnavailableSections is null.");

            // (b) Unrelated section unavailable (Diplomacy) must NOT disable rename_entity
            v.UnavailableSections = new List<string> { "Domain10.Diplomacy", "Domain11.WondersAndProjects" };
            var palUnrelated = TurnToolCatalog.EvaluateDynamicPalette(v, new HashSet<string>());
            TurnToolCatalog.ApplyCompactRenameInput(palUnrelated, v);
            Assert(palUnrelated.ActiveToolNames.Contains("rename_entity") &&
                   EntityRename.Find(v, "city", "1001") != null &&
                   EntityRename.Find(v, "army", "2001") != null &&
                   EntityRename.Find(v, "religion", "5001") != null,
                "Unrelated unavailable sections must not block rename_entity.");

            // (c) Domain7.Religion unavailable blocks religion rename only; city & army stay renameable
            v.UnavailableSections = new List<string> { "Domain7.Religion" };
            var palNoRel = TurnToolCatalog.EvaluateDynamicPalette(v, new HashSet<string>());
            TurnToolCatalog.ApplyCompactRenameInput(palNoRel, v);
            int rIdx = palNoRel.ActiveToolNames.IndexOf("rename_entity");
            string rJson = JsonSerializer.Serialize(palNoRel.OpenAiTools[rIdx]);
            Assert(rIdx >= 0 && EntityRename.Find(v, "religion", "5001") == null &&
                   EntityRename.Find(v, "city", "1001") != null &&
                   !rJson.Contains("\"religion\"", StringComparison.Ordinal) &&
                   rJson.Contains("\"city\"", StringComparison.Ordinal),
                $"Domain7.Religion unavailability must exclude religion targets while keeping city/army targets:\n{rJson}");

            // (d) Domain1.Meta unavailable blocks all rename targets
            v.UnavailableSections = new List<string> { "Domain1.Meta" };
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("rename_entity", v).IsAvailable &&
                   EntityRename.Find(v, "city", "1001") == null,
                "Domain1.Meta unavailability must block rename_entity.");

            // (e) city_buyout legacy branch uses CatalogBuyoutInputs.IsSharedParticipation(ac), not substring check
            var legacyBuyout = BuildBaseView(me: 0, peer: 2);
            legacyBuyout.Meta.BridgeVersion = "0.6.15";
            legacyBuyout.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "District_CivicParticipation_Hall",
                        Category = "District",
                        IsSharedParticipation = false,
                        IsAvailable = true,
                        CanBeBoughtOutWithMoney = true,
                        BuyoutWithMoneyCost = 50f,
                        BuyoutMoneyExact = 50m,
                        MoneyInstantCost = 0f,
                        MoneyInstantExact = 0m
                    }
                }
            });
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout", legacyBuyout).IsAvailable,
                "Non-shared constructible with 'Participation' in DefinitionName must not be excluded by substring check.");

            legacyBuyout.Settlements[0].AvailableConstructions[0].IsSharedParticipation = true;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("city_buyout", legacyBuyout).IsAvailable,
                "True IsSharedParticipation row must be excluded from direct city buyout.");

            string root = FindRepoRoot();
            string evalCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "ActionAvailabilityEvaluator.cs")));
            int devStart = evalCode.IndexOf("case \"develop_deposit\":", StringComparison.Ordinal);
            int devEnd = evalCode.IndexOf("case \"", devStart + 23, StringComparison.Ordinal);
            Assert(devStart >= 0 && devEnd > devStart, "Could not locate develop_deposit branch.");
            string devBranch = evalCode.Substring(devStart, devEnd - devStart);
            Assert(!evalCode.Contains("DefinitionName.Contains(\"Participation\"", StringComparison.Ordinal) &&
                   evalCode.Contains("CatalogBuyoutInputs.IsSharedParticipation(ac)", StringComparison.Ordinal) &&
                   !devBranch.Contains("AffinityTargetsUnavailable", StringComparison.Ordinal) &&
                   !devBranch.Contains("LiveSocietyReadout.Current(v)", StringComparison.Ordinal),
                "ActionAvailabilityEvaluator must use CatalogBuyoutInputs.IsSharedParticipation and drop the unreachable merchant check.");
        });

        run("R18-8: RequireServedModelMatch defaults to true while honoring explicit false in config", () =>
        {
            Assert(new LlmEndpointProfile().RequireServedModelMatch,
                "LlmEndpointProfile.RequireServedModelMatch must default to true.");

            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllText(tmp, "{}");
                var defaultCfg = ArenaMatchConfig.LoadFromFile(tmp);
                Assert(defaultCfg.DefaultModelProfile.RequireServedModelMatch,
                    "Empty config must deserialize with RequireServedModelMatch=true.");

                File.WriteAllText(tmp, "{\"DefaultModelProfile\":{\"RequireServedModelMatch\":false}}");
                var optOutCfg = ArenaMatchConfig.LoadFromFile(tmp);
                Assert(!optOutCfg.DefaultModelProfile.RequireServedModelMatch,
                    "Explicit RequireServedModelMatch=false in config must remain honored.");
            }
            finally { File.Delete(tmp); }

            const string mismatchedBody = "{\"id\":\"m1\",\"model\":\"different-model\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}],\"usage\":{\"prompt_tokens\":5,\"completion_tokens\":2}}";
            using var defaultClient = new OpenAiStreamingClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(mismatchedBody) }));
            var strictProfile = new LlmEndpointProfile { Model = "expected-model", BaseUrl = "https://fixture.invalid/v1", ApiKey = "k", MaxRetries = 1 };
            var strictRes = defaultClient.CompleteAsync(strictProfile, new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } }, CancellationToken.None, null, "none").GetAwaiter().GetResult();
            Assert(!strictRes.Succeeded, "Default profile (RequireServedModelMatch=true) must reject mismatched ServedModel.");

            strictProfile.RequireServedModelMatch = false;
            var relaxedRes = defaultClient.CompleteAsync(strictProfile, new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } }, CancellationToken.None, null, "none").GetAwaiter().GetResult();
            Assert(relaxedRes.Succeeded && relaxedRes.ServedModel == "different-model",
                "Explicit RequireServedModelMatch=false must still accept mismatched ServedModel.");
        });

        run("R18-9: BridgeHttpServer (/scratchpad 409, /telegrams 503, <=975 lines), WatchLive (fresh=false), and Bridge red lines", () =>
        {
            string root = FindRepoRoot();
            string httpPath = Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs");
            string httpRaw = File.ReadAllText(httpPath);
            string httpCode = StripComments(httpRaw);
            int httpLines = File.ReadAllLines(httpPath).Length;
            Assert(httpLines <= 975, $"BridgeHttpServer.cs must remain <= 975 lines (got {httpLines}).");

            Assert(httpCode.Contains("DiplomaticTelegramBus.SendTelegram(body, expectedMailTurn, mailLoad, out bool contactBusy)", StringComparison.Ordinal) &&
                   httpCode.Contains("contactBusy ? 503 : 400", StringComparison.Ordinal) &&
                   httpCode.Contains("Service Unavailable", StringComparison.Ordinal),
                "POST /api/v1/diplomacy/telegrams must use the contactBusy overload and return HTTP 503 when busy.");

            int scratchStart = httpCode.IndexOf("parts[4].Equals(\"scratchpad\"", StringComparison.Ordinal);
            scratchStart = httpCode.IndexOf("parts[4].Equals(\"scratchpad\"", scratchStart + 1, StringComparison.Ordinal);
            Assert(scratchStart > 0, "Could not locate POST /scratchpad handler.");
            string scratchHandler = httpCode.Substring(scratchStart, Math.Min(650, httpCode.Length - scratchStart));
            Assert(scratchHandler.Contains("X-Arena-Session", StringComparison.Ordinal) &&
                   scratchHandler.Contains("SnapshotSyncHook.MatchesLoad(", StringComparison.Ordinal) &&
                   scratchHandler.Contains("X-Arena-Turn", StringComparison.Ordinal) &&
                   scratchHandler.Contains("Snapshots.Game?.Turn", StringComparison.Ordinal) &&
                   scratchHandler.Contains("409", StringComparison.Ordinal),
                $"POST /scratchpad must verify load + live turn and return 409 Conflict when stale:\n{scratchHandler}");

            string watchCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchLive.cs")));
            Assert(watchCode.Contains("bool needsFresh=false;", StringComparison.Ordinal) &&
                   watchCode.Contains("?includeHexes=true&fresh=false", StringComparison.Ordinal) &&
                   !watchCode.Contains("fresh=true", StringComparison.Ordinal) &&
                   !watchCode.Contains("live.Fresh?\"true\"", StringComparison.Ordinal),
                "WatchLive must always poll with fresh=false to prevent AiApiMutex contention.");

            (string RelPath, int Cap)[] bridgeOwned =
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 980),
                ("src/HumankindLLMBridge/NotificationPayload.cs", 970),
                ("src/HumankindLLMBridge/Extractors/GiftCandidates.cs", 980),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs", 980),
                ("src/HumankindLLMBridge/Orders/BilateralOrders.cs", 980),
                ("src/HumankindLLMBridge/CivicChoiceNativeEffects.cs", 980),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 975)
            };
            foreach (var (relPath, cap) in bridgeOwned)
            {
                string full = Path.Combine(root, relPath);
                int lines = File.ReadAllLines(full).Length;
                string stripped = StripComments(File.ReadAllText(full));
                Assert(lines <= cap, $"{relPath} exceeded line cap {cap} (got {lines}).");
                Assert(!stripped.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !System.Text.RegularExpressions.Regex.IsMatch(stripped, @"\bEffectMapper\b"),
                    $"{relPath} must never reference LocalEmpire or EffectMapper.");
            }
        });
    }
}
