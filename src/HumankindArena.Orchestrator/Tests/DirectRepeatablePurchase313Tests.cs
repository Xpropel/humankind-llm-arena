using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDirectRepeatablePurchase313Tests(Action<string, Action> run)
    {
        const string item = "Repeatable_Synthetic";
        const string locked = "UniqueConstructibleInConstruction";
        const string tool = "city_buyout";
        var spec = TurnToolCatalog.AllSpecs[tool];

        // Two independent city menus with the same item, title, currency and price.
        static EmpireCompleteHumanView View(int slot = 2, string name = item)
        {
            var view = Batch2BaseView(1);
            var m = view.Meta;
            m.BridgeVersion = "0.6.20";
            m.GameId = "synthetic";
            m.LoadId = "session";
            m.Turn = 17;
            m.EmpireGuid = 46;
            m.IsAlive = true;
            m.WorldSeed = null;
            m.SandboxFrame = 78;
            m.SeatObservationSequence = 13;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(3);
            view.UnavailableSections = [];
            view.Economy.MoneyStock = 900;
            view.Economy.MoneyStockExact = 900m;
            view.Economy.MoneyStockRaw = 900000;
            view.Economy.FixedPointScale = 1000;
            SettlementCompleteState City(ulong id, bool queued)
            {
                string flag = queued ? locked : "None";
                return new()
                {
                    SettlementGuid = id, Name = "Sample", Status = "City", CityFlags = "None",
                    IsAbleToProduce = true, ObservedConstructionQueueLength = 4,
                    ConstructionQueue = Enumerable.Range(0, 4).Select(i => new QueuedConstructionDto
                    {
                        QueueIndex = i, ConstructionId = 10000UL * id + (ulong)i,
                        DefinitionName = queued && slot == i ? name : "Synthetic_" + i,
                        LocalizedName = "Shared label", Category = "Repeatable", Unicity = "OnePerSettlement",
                        TargetTileIndex = -1, TargetColumn = -1, TargetRow = -1, FailureFlags = "None",
                        ProductionCostExact = 130m, InvestedProductionExact = 0m, BuyoutMoneyExact = 87m,
                        BuyoutMoneyCost = 87, Presentation = new()
                        {
                            Frozen = false, FailureFlags = "None", InitialPopulationAffordable = true,
                            MoneyAllowed = true, MoneyAffordable = true, ConstructionQueueFrame = 73
                        }
                    }).ToList(),
                    AvailableConstructions = [new()
                    {
                        DefinitionName = name, LocalizedName = "Shared label", Category = "Repeatable",
                        Unicity = "OnePerSettlement", IsPositionable = false, ProviderEmpireIndex = -1,
                        IsSharedParticipation = false, IsEmpireWideConstruction = false, IsArtificialWonder = false,
                        IsAvailable = !queued, FailureFlags = flag, FullFailureFlags = flag, CanAffordMoneyBuyout = true,
                        ProductionCostExact = 130m, BuyoutMoneyExact = 87m, MoneyInstantExact = 0,
                        UiBuyoutPrices = new() { TotalBuyoutWithMoneyCost = 87m, MoneyCost = 0m },
                        BuyoutInputs = new()
                        {
                            SettlementStatus = "City", Captured = false, DefinitionAllowsBuyout = true,
                            BuyoutWithMoney = true, MoneyOnly = false, InfluenceOnly = false,
                            MoneyActionEnabledByScenario = true, MoneyActionRequiresUnlock = false
                        }
                    }]
                };
            }
            view.Settlements = [City(41, true), City(42, false)];
            return view;
        }

        static Dictionary<string, string> Args(string city = "41", string name = item) => new()
        {
            ["cityId"] = city, ["mode"] = "money", ["available"] = "true", ["item"] = name
        };
        static GameActionCommandDto Direct(EmpireCompleteHumanView v, string city = "41", string name = item) =>
            Sim.TranslateToBridgeCommand("buy", tool, Args(city, name), v).Cmd!;
        static string? Guard(GameActionCommandDto command, EmpireCompleteHumanView v) =>
            Sim.DirectRepeatableConflict(command, v, 1, 17);

        // No transport, recorder or game is available. Any attempted dispatch is an error.
        ToolProcessOutcome Stop(EmpireCompleteHumanView v, string name)
        {
            var call = new LlmToolCall
            {
                Id = "buy", Name = tool,
                ArgumentsJson = JsonSerializer.Serialize(new { cityId = "41", mode = "money", available = true, item = name })
            };
            var ctx = new ToolSessionContext(17, 1, new(), null!, null!, null!);
            return new Sim().ExecuteAsync(ctx, call, spec, Args(name: name), v, default).GetAwaiter().GetResult();
        }

        run("DirectRepeatable313 an affordable catalog card cannot buy an already queued unique project", () =>
        {
            var v = View();
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(v);
            var card = v.Settlements[0].AvailableConstructions.Single();
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(card, "Money") == true &&
                !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(card, "Money") &&
                CatalogQuote.TryGetDirectQuote(card, "Money") is { EngineAffordable: true, TotalAmount: 87m },
                "The fixture needs a valid channel, an affordable price and a construction lock.");
            var outcome = Stop(v, item);
            var (cmd, result) = outcome.AuditedActions.Single();
            const string expected = "ERROR [DuplicateQueuedProject] F78 cityId=41 Repeatable_Synthetic is queued at [2]. " +
                "No order sent. available=true requests a new copy. The catalog marks it affordable but reports UniqueConstructibleInConstruction. " +
                "This row is behind the head. Only the current head can be bought from the queue. " +
                "Check view_panel(tab=\"cities\",targetId=\"41:queue\").";
            Assert(outcome is { Succeeded: false, ErrorCode: "DuplicateQueuedProject", TargetKey: "41:catalog" } &&
                outcome.Feedback == expected && result.Message == expected && ReferenceEquals(v, outcome.UpdatedView) &&
                result is { Succeeded: false, OrderType: "PreFlightValidation", OrderResponse: "DuplicateQueuedProject",
                    PostOrderResponse: null, PostOrderResponseValue: null, ValidationStatus: null, ValidationReadings: null } &&
                OrderAudit.Kind(result) == OrderAudit.Rejected && OrderAudit.VerifiedActions([result]) == 0,
                "A local refusal was lost, attributed to the game or credited.");
            Assert(cmd.ActionType == "buyout_available_construction" && cmd.ActionId == "buy" &&
                cmd.Parameters.Count == 3 && cmd.Parameters["constructibleName"] == item &&
                cmd.Parameters["currency"] == "Money" && cmd.Parameters["settlementGuid"] == "41" &&
                snapshot.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(v)),
                "The direct request changed target or mutated the observed city.");
            var byName = Args();
            byName.Remove("available");
            Assert(Sim.TranslateToBridgeCommand("check", tool, byName, v).Error?.Contains("BuyoutCurrentOnly") == true,
                "Omitting available bypassed the current-head restriction.");
        });

        run("DirectRepeatable313 identical prices and labels in other cities do not transfer the lock", () =>
        {
            var v = View();
            var other = Direct(v, "42");
            Assert(Guard(other, v) == null && Sim.ValidateAgainstLiveState(other, v) == null &&
                Sim.ValidateDirectSiegePurchase(other, v, 1, 17) == null &&
                other.ActionType == "buyout_available_construction" && other.Parameters["settlementGuid"] == "42" &&
                BuyoutLedger.Selected(v, "42:buyout:item:" + item)?.Contains("Money=87") == true &&
                BuyoutLedger.Selected(v, "41:buyout:item:" + item)?.StartsWith("ERROR:") == true,
                "A neighboring city or a shared display title substituted for this menu.");
            var queued = v.Settlements[0].ConstructionQueue[2];
            Assert(queued.Presentation.MoneyAllowed && queued.Presentation.MoneyAffordable &&
                Guard(Direct(v), v) != null && Sim.ValidateAgainstLiveState(Direct(v), v) == null,
                "A queue quote became direct authority or later refreshes started returning a preflight-only refusal.");
            v.Settlements.Reverse();
            Assert(Guard(other, v) == null && Guard(Direct(v), v) != null, "Used settlement order as identity.");
            var changed = View(1);
            changed.Settlements[0].AvailableConstructions[0].UiBuyoutPrices.TotalBuyoutWithMoneyCost = 101m;
            Assert(Guard(Direct(changed), changed)?.Contains("is queued at [1]") == true,
                "A catalog price and a queued price need not be identical.");
        });

        run("DirectRepeatable313 a queued head retains its own selection and button checks", () =>
        {
            var v = View(0, "Another_Ceremony");
            var denied = Stop(v, "Another_Ceremony");
            Assert(!denied.Succeeded && denied.TargetKey == "41:catalog" &&
                denied.Feedback.Contains("Another_Ceremony is queued at [0]") &&
                denied.Feedback.Contains("Omit available for a queued buyout.") && !denied.Feedback.Contains("behind"),
                "The lock depended on one name or treated the head as a later row.");
            var byHead = new Dictionary<string, string> { ["cityId"] = "41", ["mode"] = "money", ["index"] = "0" };
            var chosen = Editor.DecisionQueues.Capture(v);
            var cmd = Sim.TranslateToBridgeCommand("head", tool, byHead, v).Cmd!;
            Assert(cmd.ActionType == "buyout_construction" && cmd.Parameters["constructionId"] == "410000" &&
                chosen.CheckBuyout("head", spec, byHead, v) == null && Guard(cmd, v) == null &&
                Sim.ValidateAgainstLiveState(cmd, v) == null && ToolSessionContext.BuildTargetScopeKey(spec, byHead) == "41:queue",
                "A new-copy restriction affected a lawful queued selection.");
            var head = v.Settlements[0].ConstructionQueue[0];
            head.Presentation.MoneyAffordable = false;
            Assert(Sim.ValidateAgainstLiveState(cmd, v)?.Contains("MoneyBuyoutUnavailable") == true,
                "The catalog budget overrode the queue button.");
            head.Presentation.MoneyAffordable = true;
            head.ConstructionId += 51;
            Assert(chosen.CheckBuyout("head", spec, byHead, v)?.ErrorCode == "BuyoutRowChanged",
                "A changed queue head reused the earlier selection.");
        });

        run("DirectRepeatable313 unknown city, queue, identity or position yields no new verdict", () =>
        {
            Action<SettlementCompleteState>[] mutations =
            [
                c => c.Status = "Camp",
                c => c.CityFlags = "Captured",
                c => c.IsAbleToProduce = false,
                c => c.ObservedConstructionQueueLength = null,
                c => c.ObservedConstructionQueueLength = 2,
                c => c.ConstructionQueue = null!,
                c => c.ConstructionQueue.Clear(),
                c => c.ConstructionQueue[1] = null!,
                c => c.ConstructionQueue[2].ConstructionId = 0,
                c => c.ConstructionQueue[0].ConstructionId = c.ConstructionQueue[1].ConstructionId,
                c => c.ConstructionQueue[2].QueueIndex = 9,
                c => c.ConstructionQueue[2].QueueIndex = 0,
                c => c.ConstructionQueue.Reverse(),
                c => c.ConstructionQueue[1].DefinitionName = item,
                c => c.ConstructionQueue[2].DefinitionName = item.ToLowerInvariant(),
                c => c.ConstructionQueue[2].DefinitionName = "Other",
                c => c.ConstructionQueue[2].Unicity = "Any",
                c => c.ConstructionQueue[2].Category = "Unit",
                c => c.ConstructionQueue[2].TargetTileIndex = 0,
                c => c.ConstructionQueue[2].Presentation = null!,
                c => c.ConstructionQueue[2].Presentation.Frozen = true,
                c => c.ConstructionQueue[2].Presentation.FailureFlags = "Unknown",
                c => c.ConstructionQueue[2].FailureFlags = "ConstructionInsideBattle",
                c => c.AvailableConstructions.Add(c.AvailableConstructions[0]),
                c => c.AvailableConstructions = null!,
                c => c.AvailableConstructions.Clear(),
                c => c.AvailableConstructions.Add(null!)
            ];
            foreach (var (change, i) in mutations.Select((change, i) => (change, i)))
            {
                var v = View();
                var cmd = Direct(v);
                change(v.Settlements[0]);
                Assert(Guard(cmd, v) == null, $"An uncertain queue produced a new verdict in case {i}.");
            }
        });

        run("DirectRepeatable313 only an isolated catalog lock on this repeatable declaration qualifies", () =>
        {
            Action<AvailableConstructionDto>[] mutations =
            [
                c => c.Category = "SettlementImprovement",
                c => c.Category = "Unit",
                c => c.Unicity = "OnePerEmpire",
                c => c.Unicity = "Any",
                c => c.IsAvailable = true,
                c => c.IsPositionable = null,
                c => c.IsPositionable = true,
                c => c.IsSharedParticipation = true,
                c => c.IsSharedParticipation = null,
                c => c.IsEmpireWideConstruction = true,
                c => c.IsArtificialWonder = true,
                c => c.ProviderEmpireIndex = 1,
                c => c.FailureFlags = "None",
                c => c.FullFailureFlags = "None",
                c => c.FailureFlags = c.FullFailureFlags = "CanOnlyBeBoughtOut",
                c => c.FailureFlags = c.FullFailureFlags = locked + "|ConstructionInsideBattle",
                c => c.BuyoutInputs = null!,
                c => c.BuyoutInputs.Captured = true,
                c => c.BuyoutInputs.SettlementStatus = "Camp",
                c => c.BuyoutInputs.DefinitionAllowsBuyout = false,
                c => c.BuyoutInputs.MoneyActionEnabledByScenario = false,
                c => c.UiBuyoutPrices = null!,
                c => c.UiBuyoutPrices.TotalBuyoutWithMoneyCost = null,
                c => c.CanAffordMoneyBuyout = null,
                c => c.CanAffordMoneyBuyout = false
            ];
            foreach (var (change, i) in mutations.Select((change, i) => (change, i)))
            {
                var v = View();
                var cmd = Direct(v);
                change(v.Settlements[0].AvailableConstructions[0]);
                Assert(Guard(cmd, v) == null, $"A different catalog operation matched in case {i}.");
            }
            var current = View();
            current.Settlements[0].AvailableConstructions[0].BuyoutInputs.BuyoutWithMoney = false;
            Assert(Stop(current, item).ErrorCode == "DirectBuyoutChannelBlocked",
                "The existing currency veto must keep priority.");
        });

        run("DirectRepeatable313 stale scope, unrelated purchases and extra selectors keep their original paths", () =>
        {
            var v = View();
            var cmd = Direct(v);
            Assert(Sim.DirectRepeatableConflict(cmd, v, 2, 17) == null &&
                Sim.DirectRepeatableConflict(cmd, v, 1, 18) == null, "The refusal crossed a player or turn.");
            Action<EmpireCompleteHumanView>[] mutations =
            [
                x => x.Meta.BridgeVersion = "0.6.19",
                x => x.Meta.IsAlive = false,
                x => x.Meta.EmpireGuid = 0,
                x => x.Meta.WorldSeed = 0,
                x => x.Meta.SeatObservationSequence = null,
                x => x.Meta.SandboxFrame = -1,
                x => x.Meta.NumberOfMajorEmpires = 1,
                x => x.Meta.GameId = "",
                x => x.Meta.LoadId = "",
                x => x.Meta.CapturedAtUtc = default,
                x => x.UnavailableSections.Add("Domain4.Settlements"),
                x => x.Settlements.Add(x.Settlements[0]),
                x => x.Settlements.Add(null!),
                x => x.Settlements = null!
            ];
            foreach (var (change, i) in mutations.Select((change, i) => (change, i)))
            {
                var altered = View();
                change(altered);
                Assert(Guard(cmd, altered) == null, $"An unbound player view matched in case {i}.");
            }
            Action<GameActionCommandDto>[] commands =
            [
                x => x.ActionType = "buyout_construction",
                x => x.ActionType = "enqueue_construction",
                x => x.ActionId = "",
                x => x.Parameters["currency"] = "Population",
                x => x.Parameters["currency"] = "Influence",
                x => x.Parameters["tileIndex"] = "0",
                x => x.Parameters["review"] = "synthetic",
                x => x.Parameters["constructionIndex"] = "0",
                x => x.Parameters["settlementGuid"] = "041",
                x => x.Parameters["constructibleName"] = "Shared label"
            ];
            foreach (var (change, i) in commands.Select((change, i) => (change, i)))
            {
                var altered = Direct(v);
                change(altered);
                Assert(Guard(altered, v) == null, $"An unrelated request matched in case {i}.");
            }
        });
    }
}
