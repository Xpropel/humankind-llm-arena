using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using GiftStep = HumankindArena.Orchestrator.PreparationOrder.GiftStep;
using PreparedGifts = HumankindArena.Orchestrator.PreparationOrder.PreparedGifts;

namespace HumankindArena.Orchestrator;

internal static class GiftAndDemilitarize20Tests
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
            Path.GetDirectoryName(typeof(GiftAndDemilitarize20Tests).Assembly.Location) ?? string.Empty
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
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildDiplomacyView(int me = 1, int peer = 2, int frame = 200)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "gift-demil-20",
                LoadId = "load-20",
                SandboxFrame = frame,
                Turn = 60,
                WorldWidth = 12,
                WorldHeight = 10,
                WorldWrap = true,
                EmpireIndex = me,
                EmpireName = $"Empire_{me}",
                IsAlive = true,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = me, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = peer, IsSelf = false, IsAlive = true }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                FixedPointScale = 1000,
                MoneyStock = 50f,
                MoneyStockExact = 50m,
                InfluenceStock = 10f,
                InfluenceStockExact = 10m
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
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Peace",
                        IsAtWar = false
                    }
                }
            }
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        run("Gift20-1.1: DiplomacyActionCostFacts mirrors both draft.Money and draft.Influence onto ProposeGift", () =>
        {
            string factsPath = Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "DiplomacyActionCostFacts.cs");
            string code = StripCSharpComments(File.ReadAllText(factsPath));

            Assert(code.Contains("draft.Money >= 0m && draft.Influence >= 0m", StringComparison.Ordinal) &&
                   code.Contains("option.MoneyCostExact = draft.Money;", StringComparison.Ordinal) &&
                   code.Contains("option.MoneyCost = (float?)draft.Money;", StringComparison.Ordinal) &&
                   code.Contains("option.InfluenceCostExact = draft.Influence;", StringComparison.Ordinal) &&
                   code.Contains("option.InfluenceCost = (float?)draft.Influence;", StringComparison.Ordinal),
                "ApplyPostDemandGiftAndSurrenderFacts must mirror both draft.Money and draft.Influence onto ProposeGift.");
            Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !code.Contains("EffectMapper", StringComparison.Ordinal),
                "DiplomacyActionCostFacts must remain free of LocalEmpire and EffectMapper.");

            var v = BuildDiplomacyView();
            var rel = v.Diplomacy.MajorRelations[0];
            rel.GiftDraft = new OwnGiftDraftDto
            {
                Sender = 1, Recipient = 2, Money = 0m, Influence = 45.5m, Review = "draft-inf", Entities = new()
            };
            rel.AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new()
                {
                    Action = "ProposeGift", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    MoneyCost = 0f, MoneyCostExact = 0m, InfluenceCost = 45.5f, InfluenceCostExact = 45.5m
                }
            };
            string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(panel.Contains("`ProposeGift`(Money=0,Inf=45.5,", StringComparison.Ordinal) &&
                   !panel.Contains("`ProposeGift`(Money=0,Inf=0,", StringComparison.Ordinal),
                $"Open influence gift draft must render ProposeGift with Inf=45.5 rather than Inf=0.\n{panel}");
        });

        run("Gift20-1.2: MilitaryAndDiplomacyPanels renders open gift draft candidate EntityName with Entity fallback and anti-leak filter", () =>
        {
            var v = BuildDiplomacyView();
            v.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 506UL, Name = "Memphis", Status = "City" },
                new() { SettlementGuid = 507UL, Name = "", Status = "Camp" }
            };
            v.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 505UL, OwnerEmpireIndex = 1, Name = "1st Vanguard" }
            };
            var rel = v.Diplomacy.MajorRelations[0];
            rel.GiftDraft = new OwnGiftDraftDto
            {
                Sender = 1, Recipient = 2, Money = 0m, Influence = 0m, Review = "draft-assets", Entities = new()
            };
            rel.GiftCandidates = new List<GiftEntityOptionDto>
            {
                new() { EntityGuid = 506UL, GiftType = "City", EntityName = "Memphis", IsIncluded = false, FailureFlags = "None" },
                new() { EntityGuid = 507UL, GiftType = "Camp", EntityName = "   ", IsIncluded = false, FailureFlags = "None" },
                new() { EntityGuid = 505UL, GiftType = "Army", EntityName = "1st Vanguard", IsIncluded = false, FailureFlags = "None" },
                new() { EntityGuid = 999UL, GiftType = "City", EntityName = "ForeignSecret", IsIncluded = false, FailureFlags = "None" }
            };

            string focused = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(focused.Contains("City Memphis giftEntityId=506, included=False, flags=None.", StringComparison.Ordinal) &&
                   focused.Contains("Camp Entity giftEntityId=507, included=False, flags=None.", StringComparison.Ordinal) &&
                   focused.Contains("Army \"1st Vanguard\" giftEntityId=505, included=False, flags=None.", StringComparison.Ordinal) &&
                   !focused.Contains("999", StringComparison.Ordinal) &&
                   !focused.Contains("ForeignSecret", StringComparison.Ordinal),
                $"Open gift draft must render MapIdentity.Name(EntityName, \"Entity\") and exclude unowned candidates.\n{focused}");

            rel.GiftDraft.Entities.Add(506UL);
            rel.GiftCandidates[0].IsIncluded = true;
            string overview = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(overview.Contains("City Memphis giftEntityId=506, included=True, flags=None.", StringComparison.Ordinal),
                $"Included asset line must display EntityName on diplomacy overview.\n{overview}");
        });

        run("Gift20-1.3: BilateralEvidence CancelGift verifies CancelOnly and GiftAlreadyProposed while rejecting open or viewer-sent gifts", () =>
        {
            static OrderOutcomeKind VerifyCancel(EmpireCompleteHumanView before, EmpireCompleteHumanView after, string review = "own-draft-1")
            {
                var cmd = new GameActionCommandDto
                {
                    ActionType = "configure_gift",
                    Parameters = new Dictionary<string, string>
                    {
                        ["op"] = "cancel",
                        ["otherEmpireIndex"] = "2",
                        ["review"] = review
                    }
                };
                return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                    1, cmd,
                    new GameActionResultDto { Succeeded = true, OrderResponse = "Valid", OrderType = "OrderDiplomaticAction" },
                    before, after).Outcome;
            }

            // (a) CancelOnly draft where StartToFillGiftProposition is unavailable in after
            var before = BuildDiplomacyView(frame: 200);
            var after = BuildDiplomacyView(frame: 201);
            before.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
            {
                Sender = 1, Recipient = 2, CancelOnly = true, Entities = new(), Review = "own-draft-1"
            };
            after.Diplomacy.MajorRelations[0].GiftDraft = null;
            Assert(!GiftOfferRules.CanStart(after, after.Diplomacy.MajorRelations[0]),
                "Precondition: after must not satisfy CanStart.");
            Assert(VerifyCancel(before, after) == OrderOutcomeKind.Applied,
                "Cancelling a CancelOnly draft must verify Applied without requiring CanStart(after, b).");

            // (b) Simultaneous incoming gift from peer (GiftAlreadyProposed blocks CanStart)
            var beforeSim = BuildDiplomacyView(frame: 200);
            var afterSim = BuildDiplomacyView(frame: 201);
            beforeSim.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
            {
                Sender = 1, Recipient = 2, Money = 25m, Influence = 0m, Entities = new(), Review = "own-draft-1"
            };
            afterSim.Diplomacy.MajorRelations[0].GiftDraft = null;
            afterSim.Diplomacy.MajorRelations[0].AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "StartToFillGiftProposition", IsAvailable = false, CanAfford = true, FailureFlags = "GiftAlreadyProposed" }
            };
            afterSim.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                InitiatorEmpireIndex = 2, OtherEmpireIndex = 1, IsInitiator = false,
                ProposedAtTurn = 60, Status = "Proposed", Review = new string('B', 64),
                MoneyCurrent = 10f, MoneyExact = 10m, InfluenceCurrent = 0f, InfluenceExact = 0m, AvailableEntities = new()
            });
            Assert(!GiftOfferRules.CanStart(afterSim, afterSim.Diplomacy.MajorRelations[0]) &&
                   VerifyCancel(beforeSim, afterSim) == OrderOutcomeKind.Applied,
                "Cancelling while peer posts an incoming gift (GiftAlreadyProposed) must verify Applied.");

            // (c) Negative: draft remains open
            var stillOpen = BuildDiplomacyView(frame: 201);
            stillOpen.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
            {
                Sender = 1, Recipient = 2, Money = 25m, Influence = 0m, Entities = new(), Review = "own-draft-1"
            };
            Assert(VerifyCancel(beforeSim, stillOpen) == OrderOutcomeKind.PendingOrUnverified,
                "CancelGift must reject when the draft remains open.");

            // (d) Negative: draft became a viewer-initiated outgoing PendingGift
            var becameSent = BuildDiplomacyView(frame: 201);
            becameSent.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                InitiatorEmpireIndex = 1, OtherEmpireIndex = 2, IsInitiator = true,
                ProposedAtTurn = 60, Status = "Proposed", Review = new string('A', 64),
                MoneyCurrent = 25f, MoneyExact = 25m, InfluenceCurrent = 0f, InfluenceExact = 0m, AvailableEntities = new()
            });
            Assert(VerifyCancel(beforeSim, becameSent) == OrderOutcomeKind.PendingOrUnverified,
                "CancelGift must reject when an outgoing PendingGift was created by the viewer.");

            // (e) Negative: wrong review token
            Assert(VerifyCancel(beforeSim, afterSim, review: "wrong-review") == OrderOutcomeKind.PendingOrUnverified,
                "CancelGift must reject a mismatched draft review token.");
        });

        run("Gift20-1.4: BilateralEvidence AcceptGift tolerates same-frame concurrent bonus while failing closed on remaining gift or uncredited treasury", () =>
        {
            static GiftPropositionDto IncomingGift(decimal money, decimal influence, params ulong[] entityIds) => new()
            {
                InitiatorEmpireIndex = 2, OtherEmpireIndex = 1, IsInitiator = false,
                ProposedAtTurn = 60, Status = "Proposed", Review = new string('B', 64),
                MoneyCurrent = (float)money, MoneyExact = money,
                InfluenceCurrent = (float)influence, InfluenceExact = influence,
                AvailableEntities = entityIds.Select(id => new GiftEntityOptionDto { EntityGuid = id, IsIncluded = true }).ToList()
            };

            static OrderOutcomeKind VerifyAccept(EmpireCompleteHumanView before, EmpireCompleteHumanView after, GiftPropositionDto incoming)
            {
                string review = BilateralOrderRules.Gift(1, 2, incoming);
                Assert(review.Length == 64, "Test setup must produce a valid 64-hex incoming gift receipt.");
                var cmd = new GameActionCommandDto
                {
                    ActionType = "configure_gift",
                    Parameters = new Dictionary<string, string>
                    {
                        ["op"] = "accept",
                        ["otherEmpireIndex"] = "2",
                        ["review"] = review
                    }
                };
                return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                    1, cmd,
                    new GameActionResultDto { Succeeded = true, OrderResponse = "Valid", OrderType = "OrderDiplomaticAction" },
                    before, after).Outcome;
            }

            var gift = IncomingGift(100m, 25m);
            var before = BuildDiplomacyView(frame: 200);
            before.Diplomacy.PendingGifts.Add(gift);

            // (a) Exact credit
            var exact = BuildDiplomacyView(frame: 201);
            exact.Economy.MoneyStockExact = 150m; exact.Economy.MoneyStock = 150f;
            exact.Economy.InfluenceStockExact = 35m; exact.Economy.InfluenceStock = 35f;
            Assert(VerifyAccept(before, exact, gift) == OrderOutcomeKind.Applied,
                "Exact gift credit must verify Applied.");

            // (b) Same-frame concurrent income bonus (+25 extra Money, +5 extra Influence)
            var bonus = BuildDiplomacyView(frame: 201);
            bonus.Economy.MoneyStockExact = 175m; bonus.Economy.MoneyStock = 175f;
            bonus.Economy.InfluenceStockExact = 40m; bonus.Economy.InfluenceStock = 40f;
            Assert(VerifyAccept(before, bonus, gift) == OrderOutcomeKind.Applied,
                "AcceptGift with same-frame concurrent positive income must verify Applied.");

            // (c) Negative: incoming gift still present
            var stillPending = BuildDiplomacyView(frame: 201);
            stillPending.Economy.MoneyStockExact = 150m; stillPending.Economy.MoneyStock = 150f;
            stillPending.Economy.InfluenceStockExact = 35m; stillPending.Economy.InfluenceStock = 35f;
            stillPending.Diplomacy.PendingGifts.Add(IncomingGift(100m, 25m));
            Assert(VerifyAccept(before, stillPending, gift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject while the incoming gift remains pending.");

            // (d) Negative: uncredited treasury (e.g. refused/cancelled instead of accepted)
            var uncredited = BuildDiplomacyView(frame: 201);
            Assert(VerifyAccept(before, uncredited, gift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject when treasury was not credited.");

            // (e) Negative: partially credited Money (< expected 100)
            var partial = BuildDiplomacyView(frame: 201);
            partial.Economy.MoneyStockExact = 140m; partial.Economy.MoneyStock = 140f;
            partial.Economy.InfluenceStockExact = 35m; partial.Economy.InfluenceStock = 35f;
            Assert(VerifyAccept(before, partial, gift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject partial treasury credit.");

            // (f) Negative: treasury decreased
            var decreased = BuildDiplomacyView(frame: 201);
            decreased.Economy.MoneyStockExact = 20m; decreased.Economy.MoneyStock = 20f;
            decreased.Economy.InfluenceStockExact = 35m; decreased.Economy.InfluenceStock = 35f;
            Assert(VerifyAccept(before, decreased, gift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject decreased treasury.");

            // (g) Negative: missing after balance
            var missingBal = BuildDiplomacyView(frame: 201);
            missingBal.Economy.MoneyStockExact = null; missingBal.Economy.MoneyStock = null;
            missingBal.Economy.InfluenceStockExact = 35m; missingBal.Economy.InfluenceStock = 35f;
            Assert(VerifyAccept(before, missingBal, gift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject missing/unknown balance.");

            // (h) Entity + Money gift with concurrent Money bonus
            var assetGift = IncomingGift(100m, 0m, 506UL);
            var beforeAsset = BuildDiplomacyView(frame: 200);
            beforeAsset.Diplomacy.PendingGifts.Add(assetGift);
            var afterNoAsset = BuildDiplomacyView(frame: 201);
            afterNoAsset.Economy.MoneyStockExact = 165m; afterNoAsset.Economy.MoneyStock = 165f;
            Assert(VerifyAccept(beforeAsset, afterNoAsset, assetGift) == OrderOutcomeKind.PendingOrUnverified,
                "AcceptGift must reject until the gifted entity transfers ownership.");
            afterNoAsset.Settlements.Add(new SettlementCompleteState { SettlementGuid = 506UL, Status = "Camp" });
            Assert(VerifyAccept(beforeAsset, afterNoAsset, assetGift) == OrderOutcomeKind.Applied,
                "AcceptGift with entity transfer and concurrent money bonus must verify Applied.");
        });

        run("Gift20-1.5: PreparationOrder.Gifts accepts, validates and verifies SetGiftEntity lifecycle", () =>
        {
            static PreparationOrder GiftOrder(string action, int seat = 0, int peer = 2,
                string? currency = null, string? amount = null, string? entityId = null, string? include = null)
            {
                var row = new PreparationOrder
                {
                    Seat = seat,
                    Tool = "diplomacy",
                    Args = new Dictionary<string, string>
                    {
                        ["action"] = action,
                        ["empireId"] = peer.ToString(CultureInfo.InvariantCulture)
                    }
                };
                if (currency != null) row.Args["currency"] = currency;
                if (amount != null) row.Args["amount"] = amount;
                if (entityId != null) row.Args["giftEntityId"] = entityId;
                if (include != null) row.Args["include"] = include;
                return row;
            }
            static void Validate(params PreparationOrder[] steps) =>
                new ScenarioPlan { SourceTitle = "Sample", SourceTurn = 50, TargetTurn = 50, SeatCount = 4, AtHandoff = steps.ToList() }.Validate();
            static void Reject(Action a)
            {
                try { a(); } catch (InvalidDataException) { return; }
                throw new Exception("Invalid gift preparation plan or transition was accepted.");
            }

            var open = GiftOrder("OpenGift");
            var add506 = GiftOrder("SetGiftEntity", entityId: "506", include: "true");
            var remove506 = GiftOrder("SetGiftEntity", entityId: "506", include: "false");
            var addMoney = GiftOrder("SetGiftAmount", currency: "Money", amount: "10");
            var propose = GiftOrder("ProposeGift");
            var cancel = GiftOrder("CancelGift");
            var accept = GiftOrder("AcceptGift", seat: 2, peer: 0);
            var refuse = GiftOrder("RefuseGift", seat: 2, peer: 0);

            // Valid plans
            Validate(open, add506, propose, accept);
            Validate(open, add506, addMoney, propose, refuse);
            Validate(open, add506, remove506, cancel);
            Validate(open, add506, remove506, addMoney, propose);
            add506.Turn = 50;
            Assert(!add506.IsValid(4) && add506.IsValid(4, 50), "SetGiftEntity must require a held handoff turn.");
            add506.Turn = -1;

            // Invalid plans
            Reject(() => Validate(open, add506, remove506, propose)); // empty after removal
            Reject(() => Validate(open, add506, GiftOrder("SetGiftEntity", entityId: "506", include: "true"), propose)); // duplicate add
            Reject(() => Validate(open, remove506, cancel)); // remove unadded
            Reject(() => Validate(add506, propose)); // no OpenGift
            Reject(() => Validate(open, GiftOrder("SetGiftEntity", entityId: "0", include: "true"), propose));
            Reject(() => Validate(open, GiftOrder("SetGiftEntity", entityId: "00506", include: "true"), propose));
            Reject(() => Validate(open, GiftOrder("SetGiftEntity", entityId: "506", include: "yes"), propose));
            var extraArg = GiftOrder("SetGiftEntity", entityId: "506", include: "true");
            extraArg.Args["review"] = "injected";
            Reject(() => Validate(open, extraArg, propose));

            // Full PreparedGifts Review + Confirm lifecycle for a live Camp entity gift
            var game = new GameOverviewDto { GameId = "gift-entity-prep", LoadId = "load-prep", Turn = 50 };
            var planSteps = new[] { open, GiftOrder("SetGiftEntity", entityId: "506", include: "true"), propose, accept };
            EmpireCompleteHumanView SeatView(int me, int peer)
            {
                var v = BuildDiplomacyView(me, peer, frame: 30);
                v.Meta.GameId = game.GameId;
                v.Meta.LoadId = game.LoadId;
                v.Meta.Turn = game.Turn!.Value;
                v.Economy.MoneyStockExact = 100m; v.Economy.MoneyStock = 100f;
                v.Economy.InfluenceStockExact = 40m; v.Economy.InfluenceStock = 40f;
                v.Diplomacy.MajorRelations[0].AvailableActions = new[] { "StartToFillGiftProposition", "ProposeGift", "AcceptGift", "RefuseGift" }
                    .Select(n => new DiplomaticActionOptionDto { Action = n, FailureFlags = "None", CanAfford = true, IsAvailable = true }).ToList();
                return v;
            }
            static GameActionCommandDto Translate(PreparationOrder order, EmpireCompleteHumanView v)
            {
                var (err, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("operator", order.Tool, new(order.Args), v);
                return cmd ?? throw new InvalidOperationException($"Unexpected translation error: {err}");
            }

            var sender = SeatView(0, 2);
            var recipient = SeatView(2, 0);
            sender.Settlements.Add(new SettlementCompleteState { SettlementGuid = 506UL, Name = "OutpostA", Status = "Camp" });
            var sRel = sender.Diplomacy.MajorRelations[0];
            sRel.GiftCandidates.Add(new GiftEntityOptionDto { EntityGuid = 506UL, EntityName = "OutpostA", GiftType = "Camp", FailureFlags = "None", IsIncluded = false });

            var ledger = new PreparedGifts(game, planSteps, 4);
            GiftStep sOpen = new(0, 2, "open"), sEntity = new(0, 2, "entity", EntityGuid: 506UL, Include: true),
                sPropose = new(0, 2, "propose"), sAccept = new(0, 2, "accept");

            // Step 1: OpenGift
            var cmd = Translate(planSteps[0], sender);
            var check = ledger.Review(sOpen, sender, recipient, "operator", cmd);
            sender.Meta.SandboxFrame++;
            sRel.GiftDraft = new OwnGiftDraftDto { Sender = 0, Recipient = 2, Review = "r1", Money = 0m, Influence = 0m, Entities = new() };
            ledger.Confirm(check, sender, recipient, cmd, new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied });

            // Step 2: SetGiftEntity (506, include=true)
            cmd = Translate(planSteps[1], sender);
            sRel.GiftCandidates[0].FailureFlags = "Blocked";
            Reject(() => ledger.Review(sEntity, sender, recipient, "operator", cmd));
            sRel.GiftCandidates[0].FailureFlags = "None";
            check = ledger.Review(sEntity, sender, recipient, "operator", cmd);

            sender.Meta.SandboxFrame++;
            sRel.GiftDraft.Entities.Add(506UL);
            sRel.GiftDraft.Review = "r2";
            sRel.GiftCandidates[0].IsIncluded = true;
            // Wrong OrderType rejected
            Reject(() => ledger.Confirm(check, sender, recipient, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied }));
            // Correct OrderUpdateGiftInfo accepted
            ledger.Confirm(check, sender, recipient, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderUpdateGiftInfo", OutcomeKind = OrderOutcomeKind.Applied });

            // Step 3: ProposeGift (entity-only!)
            cmd = Translate(planSteps[2], sender);
            check = ledger.Review(sPropose, sender, recipient, "operator", cmd);
            sender.Meta.SandboxFrame++;
            sRel.GiftDraft = null;
            GiftPropositionDto Posted(bool mine, params ulong[] ids) => new()
            {
                IsInitiator = mine, InitiatorEmpireIndex = 0, OtherEmpireIndex = 2,
                Review = new string(mine ? 'A' : 'B', 64), ProposedAtTurn = 50, Status = "Proposed",
                MoneyCurrent = 0f, MoneyExact = 0m, InfluenceCurrent = 0f, InfluenceExact = 0m,
                AvailableEntities = ids.Select(id => new GiftEntityOptionDto { EntityGuid = id, IsIncluded = true }).ToList()
            };
            sender.Diplomacy.PendingGifts = new List<GiftPropositionDto> { Posted(true, 506UL) };
            recipient.Diplomacy.PendingGifts = new List<GiftPropositionDto> { Posted(false, 507UL) };
            Reject(() => ledger.Confirm(check, sender, recipient, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied }));
            recipient.Diplomacy.PendingGifts = new List<GiftPropositionDto> { Posted(false, 506UL) };
            ledger.Confirm(check, sender, recipient, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied });

            // Step 4: AcceptGift (ownership must transfer from sender to recipient)
            cmd = Translate(planSteps[3], recipient);
            check = ledger.Review(sAccept, recipient, sender, "operator", cmd);
            recipient.Meta.SandboxFrame++;
            sender.Diplomacy.PendingGifts.Clear();
            recipient.Diplomacy.PendingGifts.Clear();
            // Reject when sender still owns 506 and recipient does not
            Reject(() => ledger.Confirm(check, recipient, sender, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied }));
            // Transfer ownership cleanly
            sender.Settlements.Clear();
            recipient.Settlements.Add(new SettlementCompleteState { SettlementGuid = 506UL, Name = "OutpostA", Status = "Camp" });
            ledger.Confirm(check, recipient, sender, cmd,
                new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OutcomeKind = OrderOutcomeKind.Applied });
        });

        run("Gift20-1.6: ConsulateBinding.CanSee permits met Minor and unclaimed territories while strictly rejecting unmet/fogged owners", () =>
        {
            var v = BuildDiplomacyView(me: 1, peer: 2);
            v.Diplomacy.ExpansionActive = true;
            v.Diplomacy.KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new() { MinorEmpireIndex = 5, Name = "Hurrians", Status = "Zenith" }
            };
            v.Map.HexTilesIncluded = true;
            v.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 2, Column = 2, Row = 0, TerritoryIndex = 9, VisibilityState = "LiveVisible" }
            };
            var t = new TerritoryCompleteState
            {
                TerritoryIndex = 9,
                OwnerEmpireIndex = 5,
                AdminCenterTileIndex = 2,
                TotalTileCount = 1
            };
            v.Map.ExploredTerritories = new List<TerritoryCompleteState> { t };
            v.Diplomacy.Demilitarization = new DemilitarizationState
            {
                Viewer = 1, Turn = v.Meta.Turn, Duration = 6, Cooldown = 0, Flags = "None", Eligible = new List<int> { 9 }
            };

            // (a) Met Minor Faction (owner=5 >= NumberOfMajorEmpires=4, in KnownMinorFactions) + LiveVisible -> allowed
            Assert(ConsulateBinding.CanSee(v, t) && ConsulateChoice.Scoped(v),
                "Met Minor Faction territory with LiveVisible admin center must pass ConsulateBinding.CanSee and ConsulateChoice.Scoped.");

            // (b) Met Minor Faction but fogged -> rejected
            v.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            Assert(!ConsulateBinding.CanSee(v, t) && !ConsulateChoice.Scoped(v),
                "Fogged met Minor Faction territory must be strictly rejected.");
            v.Map.ExploredHexTiles[0].VisibilityState = "LiveVisible";

            // (c) Unmet Minor Faction (owner=6 >= 4, NOT in KnownMinorFactions) -> rejected
            t.OwnerEmpireIndex = 6;
            Assert(!ConsulateBinding.CanSee(v, t) && !ConsulateChoice.Scoped(v),
                "Unmet Minor Faction territory must be strictly rejected.");

            // (d) Unmet Major Empire (owner=3 < 4, NOT in KnownFameStandings) -> rejected
            t.OwnerEmpireIndex = 3;
            Assert(!ConsulateBinding.CanSee(v, t),
                "Unmet Major Empire territory must be strictly rejected.");

            // (e) Anti-spoof: unmet Major Empire index placed in KnownMinorFactions must still be rejected
            v.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto { MinorEmpireIndex = 3, Name = "SpoofedMajor" });
            Assert(!ConsulateBinding.CanSee(v, t),
                "Major empire index (< NumberOfMajorEmpires) must never be authorized via KnownMinorFactions.");
            v.Diplomacy.KnownMinorFactions.RemoveAt(1);

            // (f) Met Major Empire (owner=2) -> allowed
            t.OwnerEmpireIndex = 2;
            Assert(ConsulateBinding.CanSee(v, t),
                "Met Major Empire territory with LiveVisible center must remain allowed.");

            // (g) Unclaimed territory (owner=-1) -> allowed when LiveVisible, rejected when fogged
            t.OwnerEmpireIndex = -1;
            Assert(ConsulateBinding.CanSee(v, t),
                "Unclaimed (-1) territory with LiveVisible center must be allowed.");
            v.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            Assert(!ConsulateBinding.CanSee(v, t),
                "Fogged unclaimed territory must be rejected.");
            v.Map.ExploredHexTiles[0].VisibilityState = "LiveVisible";

            // (h) Unknown null owner -> rejected; own territory -> allowed even when fogged
            t.OwnerEmpireIndex = null;
            Assert(!ConsulateBinding.CanSee(v, t), "Claimed territory with unknown null owner must be rejected.");
            t.OwnerEmpireIndex = 1;
            v.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            Assert(ConsulateBinding.CanSee(v, t), "Own territory must always be allowed.");
        });

        run("Gift20-Config: PreserveToolHistory treats all 5 XS thinking models symmetrically while keeping DeepSeekTools/QwenTools wire separation", () =>
        {
            string[] xsModels =
            {
                "qwen4-max",
                "deepseek-v4.1-flash-1017",
                "glm-5.3",
                "minimax-m4",
                "kimi-k3.1-pro"
            };
            var chat = new List<LlmChatMessage>
            {
                new() { Role = "assistant", Content = "thinking step", ReasoningContent = "hidden trace" }
            };

            foreach (string model in xsModels)
            {
                foreach (string effort in new[] { "max", "" })
                {
                    var p = new LlmEndpointProfile
                    {
                        BaseUrl = "https://relay.example.invalid/v1",
                        Model = model,
                        ReasoningEffort = effort,
                        MaxOutputTokens = 262144
                    };
                    bool isDeepSeek = model == "deepseek-v4.1-flash-1017";
                    bool isQwen = model == "qwen4-max";
                    Assert(p.IsXsRelay() && !p.IsOfficialDeepSeek() && p.PreserveToolHistory(),
                        $"XS model {model} (effort='{effort}') must preserve tool history symmetrically.");
                    Assert(p.DeepSeekTools() == isDeepSeek && p.QwenTools() == isQwen,
                        $"XS model {model} violated DeepSeekTools/QwenTools wire protocol separation.");

                    if (!isDeepSeek && !isQwen)
                    {
                        string raw = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(p, chat, true, new List<object> { new { } }, "auto", false);
                        using var doc = JsonDocument.Parse(raw);
                        var root = doc.RootElement;
                        Assert(!root.TryGetProperty("thinking", out _) &&
                               !root.TryGetProperty("enable_thinking", out _) &&
                               !root.TryGetProperty("thinking_budget", out _) &&
                               !root.GetProperty("messages")[0].TryGetProperty("reasoning_content", out _),
                            $"XS model {model} must not inherit DeepSeek or Qwen wire-only request fields.");
                    }
                }
            }

            // Generic future XS model with non-empty ReasoningEffort preserves tool history; empty effort non-thinking model does not
            var futureXs = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "future-reasoner-v1",
                ReasoningEffort = "high"
            };
            Assert(futureXs.PreserveToolHistory() && !futureXs.DeepSeekTools() && !futureXs.QwenTools(),
                "Future XS model with ReasoningEffort must preserve tool history.");
            futureXs.ReasoningEffort = "";
            futureXs.ThinkingBudget = null;
            Assert(!futureXs.PreserveToolHistory(),
                "Non-thinking XS model without ReasoningEffort/ThinkingBudget must not force tool-history preservation.");

            // Non-XS / non-official endpoints keep PreserveToolHistory=false
            foreach (string model in xsModels)
            {
                var otherHost = new LlmEndpointProfile
                {
                    BaseUrl = "https://legacy-relay.example.invalid/v1",
                    Model = model,
                    ReasoningEffort = "max"
                };
                Assert(!otherHost.IsXsRelay() && !otherHost.IsOfficialDeepSeek() && !otherHost.PreserveToolHistory(),
                    $"Non-XS host must not inherit XS PreserveToolHistory for {model}.");
            }

            // Official DeepSeek remains unaffected
            var official = new LlmEndpointProfile
            {
                BaseUrl = "https://api.deepseek.com",
                Model = "deepseek-reasoner",
                ReasoningEffort = "max"
            };
            Assert(official.IsOfficialDeepSeek() && official.DeepSeekTools() && !official.IsXsRelay() &&
                   !official.XsRelayThinkingTools() && official.PreserveToolHistory(),
                "Official DeepSeek profile contract must remain unchanged.");
        });
    }
}
