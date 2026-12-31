using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArmyOrderBrief297Tests(Action<string, Action> run)
    {
        RunPastCampRoute299Tests(run);
        const string lead = "- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: 97\n  - Telemetry: Synthetic";
        const string tail = "- **Updated this turn** Money=400";
        const string warning = "WARNING [PendingOrUnverified] ";

        static EmpireCompleteHumanView Page(int seat, int frame, int observation)
        {
            var page = TacticalView(seat);
            var m = page.Meta;
            m.Turn = 17;
            m.BridgeVersion = ArenaRelease.Current;
            m.EmpireGuid = 82;
            m.IsAlive = true;
            m.IsReady = false;
            m.SandboxFrame = frame;
            m.SeatObservationSequence = observation;
            m.ObservationSequence = 100 + observation * 2;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddDays(2).AddMilliseconds(100 * observation);
            page.Military.ActiveBattles.Clear();
            page.Military.OwnArmyCount = page.Military.OwnArmiesTotalCount = 1;
            foreach (var h in page.Map.ExploredHexTiles) h.TerritoryIndex = 6;
            return page;
        }

        static BattleCompleteState Battle(ulong battle, int slot, ulong army) => new()
        {
            BattleGuid = battle, ViewerBattleSlot = slot, BattleState = "Confirmation", BattleType = "Normal",
            CurrentRound = -1, IsAmbush = false, AttackerEmpireIndex = 2, DefenderEmpireIndex = 1,
            DefenderMainArmyGuid = army, DefenderConfirmationReady = false,
            ViewerTurn = new()
            {
                EmpireIndex = 1, ViewerRole = "Defender", OwnGroupRole = "Defender", OwnContenderVerified = true,
                BattleState = "Confirmation", CanConfirmNow = true, OwnConfirmationReady = false, CurrentTurn = 0,
                ForceAIControl = false, RequireManualBattles = true, PlayerControlEnabled = true, VisibleArenaTiles = []
            }
        };

        static (LlmToolCall Call, EmpireCompleteHumanView Before, ToolProcessOutcome Result) Camp(
            ToolSessionContext ctx, bool inBattle, bool wide)
        {
            var a = Page(1, 50, 7);
            var b = Page(1, 55, 9);
            ulong army = wide ? ulong.MaxValue : 33UL;
            foreach (var v in new[] { a, b })
            {
                int tile = v == a ? 0 : 1;
                bool locked = inBattle && v == b;
                decimal ratio = v == a ? 1 : .75m;
                v.Military.OwnArmies = [new()
                {
                    ArmyGuid = army, OwnerEmpireIndex = 1, TileIndex = tile, Column = tile, Row = 0,
                    TerritoryIndex = 6, State = "Idle", IsLocked = locked, IsAutoExplore = false,
                    MovementSpeed = 4, ViewerBattleSlot = locked ? 1 : null,
                    OwnCondition = new() { OwnRosterVerified = true, IsLockedByBattle = locked,
                        BattleRole = locked ? "MainParticipant" : "", HasGoToAction = false, CanFurtherGoToAction = false },
                    UnitsTotalCount = 1, Units = [new() { UnitGuid = 34, DefinitionName = "Scout", MovementRatio = (float)ratio,
                        MovementRatioExact = ratio, HealthRatio = 1 }]
                }];
                v.Map.ExploredHexTiles[tile].VisibleArmyGuid = army;
                if (!inBattle)
                {
                    v.Map.ExploredHexTiles.Add(new() { TileIndex = 16, Column = 4, Row = 1, TerritoryIndex = 9,
                        VisibilityState = "LiveVisible", TerrainType = "Plain", BattleUnitIndex = -1, BorderDistance = -1 });
                    v.Map.VisibleTileCount++;
                    v.Map.ExploredTileCount++;
                    v.Map.ExploredTerritories = [new() { TerritoryIndex = 9, OwnerEmpireIndex = -1,
                        Claimed = false, IsOwnedByCity = false, SettlementCenterTileIndex = -1, AdminCenterTileIndex = -1 }];
                }
            }
            if (inBattle)
            {
                // The first battle in the actual post-order notice belongs to another army.
                b.Military.ActiveBattles.Add(Battle(72, 0, 61));
                b.Military.ActiveBattles.Add(Battle(wide ? ulong.MaxValue - 1UL : 71UL, 1, army));
            }
            var call = new LlmToolCall
            {
                Name = "found_outpost", Id = "synthetic-camp",
                ArgumentsJson = JsonSerializer.Serialize(new { mode = "move", armyId = army.ToString(CultureInfo.InvariantCulture),
                    x = inBattle ? 1 : 4, y = inBattle ? 0 : 1, maxTurns = 3, convertIntoCity = false })
            };
            var args = TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson);
            var cmd = Orders.TranslateToBridgeCommand(call.Id, call.Name, args, a).Cmd!;
            var r = new GameActionResultDto
            {
                ActionId = call.Id, ActionType = "goto_and_settle", OrderType = "OrderGoToAndSettle", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                PathResultStatus = inBattle ? "Success" : null, OutcomeKind = OrderOutcomeKind.PendingOrUnverified
            };
            var read = Orders.VerifySimulationStateDiffOutcome(1, cmd, r, a, b);
            Assert(read.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                (inBattle ? read.Feedback.Contains("at target (1,0)") && read.Feedback.Contains("battleId=\"72\"")
                    : read.Feedback.Contains("No GoTo shown.")), "The fixture did not reach the intended pending reading.");
            r.VerificationMessage = read.Feedback;
            var scope = ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[call.Name], args);
            ctx.NeedsFreshViewBeforeNextMutation = true;
            return (call, a, new ToolProcessOutcome(false, warning + read.Feedback, [(cmd, r)], b, OrderAudit.Pending, scope));
        }

        static (LlmToolCall Call, EmpireCompleteHumanView Before, ToolProcessOutcome Result) Split(
            ToolSessionContext ctx, ScriptedObservations wire)
        {
            var a = Page(2, 35, 8);
            var b = Page(2, 35, 9);
            foreach (var v in new[] { a, b })
            {
                v.Military.OwnArmies = [new()
                {
                    ArmyGuid = 42, OwnerEmpireIndex = 2, TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 6,
                    State = "Idle", MovementSpeed = 3, IsLocked = false, IsAutoExplore = false, UnitsTotalCount = 3,
                    OwnCondition = new() { OwnRosterVerified = true, IsLockedByBattle = false,
                        HasGoToAction = false, CanFurtherGoToAction = false },
                    Units = new ulong[] { 43, 44, 45 }.Select(n => new UnitCompleteState
                        { UnitGuid = n, DefinitionName = "Synthetic", MovementRatio = 1, MovementRatioExact = 1, HealthRatio = 1 }).ToList()
                }];
                var start = v.Map.ExploredHexTiles[1];
                var end = v.Map.ExploredHexTiles[2];
                start.VisibleArmyGuid = 42;
                start.NodeFlags = end.NodeFlags = "CanGoThrough, Stoppable";
                start.Elevation = 5;
                end.Elevation = 3;
                start.Neighbors = [new() { TileIndex = 2, Column = 2, Row = 0, Direction = "East", HasRidge = false }];
                end.Neighbors = [new() { TileIndex = 1, Column = 1, Row = 0, Direction = "West", HasRidge = false }];
            }
            static OrderValidationReading Recheck(string source, ulong? unit = null) => new()
            {
                Source = "ArmyActionHelper." + source, OwnUnitId = unit, Masks = [
                    new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x0", Names = [] },
                    new() { EnumType = "ArmyActionFailureFlags_Part2", MaskHex = "0x0", Names = [] }]
            };
            var call = new LlmToolCall { Name = "army_transfer", Id = "synthetic-split",
                ArgumentsJson = """{"op":"split","armyId":"42","units":"45","x":2,"y":0}""" };
            var r = new GameActionResultDto
            {
                ActionId = call.Id, ActionType = "split_army", OrderType = "OrderSplitArmy", OrderResponse = "Invalid",
                PostOrderResponse = "Invalid", PostOrderResponseValue = 2, OutcomeKind = OrderOutcomeKind.Failed,
                Message = "Order OrderSplitArmy returned Invalid. Check current player restrictions and refresh the target.",
                ValidationStatus = "Rechecked", ValidationFrame = 35, EngineFailureFlags = [],
                ValidationReadings = [Recheck("FillTransferUnitFailures_SourcePart"), Recheck("FillCommonArmyFailures"),
                    Recheck("FillTransferUnitFailuresPerUnit", 45)]
            };
            ctx.Bridge.BindLiveMatch(new() { IsInGame = true, GameId = a.Meta.GameId, LoadId = a.Meta.LoadId,
                PluginVersion = a.Meta.BridgeVersion, Turn = 17, NumberOfMajorEmpires = 4 });
            ctx.Bridge.BindPlayerTurn(17);
            wire.Add(new GameActionBatchResponse { Turn = 17, EmpireIndex = 2, TotalCommands = 1, FailedCount = 1, Results = [r] });
            wire.Add(b);
            var result = new Orders().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name],
                TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), a, default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.ErrorCode == "Invalid" && result.Feedback.Contains("Cause unknown.") &&
                wire.Requests.Count == 2 && wire.Replies.Count == 0, "The split fixture did not return a verified rejection.");
            return (call, a, result);
        }

        static void Check(string kind, string change, string notices = "both")
        {
            bool split = kind == "split";
            var wire = new ScriptedObservations();
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("http://test.invalid") });
            var ctx = new ToolSessionContext(17, split ? 2 : 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!)
                { CurrentRoundIndex = 3 };
            var (call, input, raw) = split ? Split(ctx, wire) : Camp(ctx, kind != "stride", kind == "wide");
            int issued = wire.Requests.Count;
            var result = raw;
            if (notices is "before" or "both") result = result.PrependReadAlert(lead);
            if (notices is "after" or "both") result = result.AppendTurnAlert(tail);
            var (cmd, ticket) = result.AuditedActions.Single();
            var page = result.UpdatedView;
            var after = page.Meta;
            var actor = page.Military.OwnArmies.Single();
            switch (change)
            {
                case "ok": break;
                case "legacy": input.Meta.BridgeVersion = after.BridgeVersion = "0.6.19"; break;
                case "wrong game": after.GameId += "-other"; break;
                case "reload": after.LoadId += "-other"; break;
                case "turn": after.Turn++; break;
                case "seat": after.EmpireIndex++; break;
                case "other owner": after.EmpireGuid++; break;
                case "round": ctx.CurrentRoundIndex++; break;
                case "reply only": ctx.ReplyOnlyGuidance = true; break;
                case "ready": ctx.AfterReady = true; break;
                case "failed refresh": ctx.MarkRefreshFailed(); break;
                case "no pending refresh": ctx.NeedsFreshViewBeforeNextMutation = false; break;
                case "seat sequence": after.SeatObservationSequence = input.Meta.SeatObservationSequence; break;
                case "global sequence": after.ObservationSequence = input.Meta.ObservationSequence; break;
                case "missing clock": after.ObservationSequence = null; break;
                case "timestamp": after.CapturedAtUtc = input.Meta.CapturedAtUtc; break;
                case "offset": after.CapturedAtUtc = after.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)); break;
                case "wrong scope": result = result with { TargetKey = split ? "army_transfer:42" : "33" }; break;
                case "changed id": call.Id += "-other"; break;
                case "other ticket": ticket.ActionId += "-other"; break;
                case "other command": cmd.ActionType = "move_army"; break;
                case "other tool": call.Name = "army_upkeep"; break;
                case "other army": cmd.Parameters["armyGuid"] = "61"; break;
                case "extra action": result.AuditedActions.Add((cmd, ticket)); break;
                case "success": result = result with { Succeeded = true }; break;
                case "wrong code": result = result with { ErrorCode = split ? OrderAudit.Pending : "Invalid" }; break;
                case "wrong result": ticket.OutcomeKind = OrderOutcomeKind.Applied; break;
                case "timeout": ticket.IsTimeout = true; break;
                case "post": ticket.PostOrderResponseValue = (byte)(split ? 1 : 2); break;
                case "wrong order": ticket.OrderType = "PreFlightValidation"; break;
                case "other coordinate": call.ArgumentsJson = call.ArgumentsJson.Replace("\"x\":", "\"x\":9"); break;
                case "duplicate key": call.ArgumentsJson = "{\"x\":1," + call.ArgumentsJson[1..]; break;
                case "extra field": call.ArgumentsJson = "{\"route\":true," + call.ArgumentsJson[1..]; break;
                case "wrong type": call.ArgumentsJson = call.ArgumentsJson.Replace("\"armyId\":\"", "\"armyId\":").Replace(
                    split ? "42\"" : "33\"", split ? "42" : "33"); break;
                case "empty args": call.ArgumentsJson = "{}"; break;
                case "short body": result = result with { Feedback = result.Feedback.Replace(raw.Feedback, raw.Feedback[..^1]) }; break;
                case "duplicate body": result = result with { Feedback = result.Feedback.Replace(raw.Feedback, raw.Feedback + raw.Feedback) }; break;
                case "bad prefix": result = result with { Feedback = result.Feedback.Replace("97\n", "98\n") }; break;
                case "bad suffix": result = result with { Feedback = result.Feedback.Replace("Money=400", "Money=401") }; break;
                case "unmarked prefix": result = raw with { Feedback = lead + "\n\n" + raw.Feedback }; break;
                case "unmarked suffix": result = raw with { Feedback = raw.Feedback + "\n" + tail }; break;
                case "nested warning": result = raw.PrependReadAlert("- " + warning + "another army"); break;
                case "nested error": result = raw.AppendTurnAlert("- ERROR [Invalid] other army"); break;
                case "malformed lead": result = raw.PrependReadAlert("wrong"); break;
                case "malformed tail": result = raw.AppendTurnAlert("wrong"); break;
                case "missing map": page.UnavailableSections.Add("Map"); break;
                case "member changed": actor.Units[0].UnitGuid = 87; break;
                case "marker changed": page.Map.ExploredHexTiles[1].VisibleArmyGuid = 90; break;
                case "same frame": after.SandboxFrame = input.Meta.SandboxFrame; break;
                case "other horizon": call.ArgumentsJson = call.ArgumentsJson.Replace("\"maxTurns\":3", "\"maxTurns\":4"); break;
                case "city": call.ArgumentsJson = call.ArgumentsJson.Replace("false", "true"); break;
                case "already founded": page.Settlements.Add(new() { SettlementGuid = 98, TileIndex = int.Parse(cmd.Parameters["tileIndex"], CultureInfo.InvariantCulture) }); break;
                case "no verification": ticket.VerificationMessage = null; break;
                case "forged verification":
                    ticket.VerificationMessage += "x";
                    result = result with { Feedback = result.Feedback.Replace(raw.Feedback, raw.Feedback + "x") };
                    break;
                case "alert reordered": page.Military.ActiveBattles[0].BattleGuid = 73; break;
                case "other main army": page.Military.ActiveBattles[1].DefenderMainArmyGuid = 61; break;
                case "stale slot": actor.ViewerBattleSlot = 0; break;
                case "unknown role": actor.OwnCondition.BattleRole = ""; break;
                case "other movement": actor.GoToDestinationTileIndex = 16; actor.OwnCondition.HasGoToAction = true; break;
                case "same movement points": actor.Units[0].MovementRatio = 1; actor.Units[0].MovementRatioExact = 1; break;
                case "site fog": page.Map.ExploredHexTiles.Single(h => h.TileIndex == 16).VisibilityState = "ExploredFogged"; break;
                case "other unit": call.ArgumentsJson = call.ArgumentsJson.Replace("\"45\"", "\"44\""); break;
                case "merge": call.ArgumentsJson = call.ArgumentsJson.Replace("split", "merge"); break;
                case "different frame": after.SandboxFrame++; break;
                case "skipped observation": after.SeatObservationSequence++; break;
                case "wrong recheck": ticket.ValidationFrame++; break;
                case "recheck missing": ticket.ValidationReadings = null; break;
                case "nonzero mask": ticket.ValidationReadings![2].Masks[1].MaskHex = "0x1"; break;
                case "other mask owner": ticket.ValidationReadings![2].OwnUnitId = 44; break;
                case "wrong height": page.Map.ExploredHexTiles[2].Elevation++; break;
                case "missing note": result = raw with { Feedback = "ERROR [Invalid] " + ticket.Message }; break;
                case "extra rejection": ticket.Message += "x"; break;
                default: throw new ArgumentException("Unknown control.");
            }
            string body = result.Feedback;
            string? vm = ticket.VerificationMessage;
            var stamp = ToolDeliveryProof.Capture(body, ctx.EmpireIndex, ctx.Turn, input, page,
                call.Name, call.ArgumentsJson, action: call.Id);
            string? brief = Orders.ArmyOrderBrief(call, input, result, ctx, 3);
            Assert(issued == wire.Requests.Count && result.Feedback == body && ticket.VerificationMessage == vm,
                "An optional summary touched the original interaction.");
            if (change != "ok")
            {
                Assert(brief == null, "Unexpected summary for " + kind + " / " + change);
                return;
            }
            if (brief == null) throw new InvalidOperationException("Missing short summary for " + kind + " / " + notices);
            Assert(stamp != null && stamp.HasFullBody(body) && !stamp.HasFullBody(brief) &&
                stamp == ToolDeliveryProof.Capture(result.Feedback, ctx.EmpireIndex, ctx.Turn, input, page,
                    call.Name, call.ArgumentsJson, action: call.Id) &&
                OrderAudit.Kind(ticket) == (split ? OrderAudit.Rejected : OrderAudit.Pending) &&
                OrderAudit.VerifiedActions([ticket]) == 0 && !brief.Contains('\n') && !brief.Contains("ALERT") &&
                !brief.Contains("Money="), "Signed message, alert or disposition changed.");
            if (split)
                Assert(brief.Contains("Split rejected.") && brief.Contains("unit 45 to (2,0)") && brief.Contains("Height gap 2.") &&
                    brief.Contains("Stoppable does not prove passage.") && brief.Contains("Cause unknown.") &&
                    brief.Contains("army_cursor_preview if offered") && !brief.Contains("accepted"),
                    "A rejected split lost its cause boundary or selected soldier.");
            else
            {
                Assert(brief.StartsWith("Order accepted.") && brief.Contains("unconfirmed.") &&
                    !brief.Contains("rejected") && !brief.Contains("battle 72"), "Wrong pending attribution.");
                if (kind == "stride")
                    Assert(brief.Contains("F50 (0,0) -> F55 (1,0)") && brief.Contains("No GoTo shown.") &&
                        brief.Contains("Outpost (4,1) unconfirmed.") && brief.Contains("Recheck") && !brief.Contains("battle"),
                        "A stride was treated as arrival or a standing route.");
                else
                    Assert(brief.Contains("battle " + page.Military.ActiveBattles[1].BattleGuid.ToString(CultureInfo.InvariantCulture)) &&
                        brief.Contains("Do not resend.") && (kind == "wide" || brief.Contains("F55 army 33 at (1,0)")),
                        "The alert supplied the battle or the resubmission warning was clipped.");
            }
            void Save(string text) => ctx.RecordToolOutcomeForRejectionFeedback(call.Name, result.TargetKey, false, result.ErrorCode, text);
            Save(body);
            var old = ctx.CollectTopUnrecoverableRejections().Single();
            if (notices is "before" or "both") Assert(old.Contains("ACTIVE BATTLE ALERT"), "Missing original alert case.");
            if (notices == "none") Assert(old.Length > 180, "Fixture does not exercise scope clipping.");
            var history = new EarlierMoveGoal().Record(call, input, result, ctx, brief, split);
            Save(history);
            Save(history);
            string item = ctx.CollectTopUnrecoverableRejections().Single();
            string prefix = split ? "[Invalid @ army_transfer(42)] " :
                "[PendingOrUnverified @ found_outpost(found_outpost:" + cmd.Parameters["armyGuid"] + ")] ";
            Assert(history == brief && item == prefix + brief && item.Length <= 180 && !item.EndsWith("..."),
                "The complete scoped reminder exceeded its budget.");
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name, split ? "61" : "found_outpost:61", true, "", "");
            var next = Batch2BaseView(ctx.EmpireIndex);
            next.Meta.Turn = ctx.Turn + 1;
            next.Meta.BridgeVersion = ArenaRelease.Current;
            next.Meta.GameId = after.GameId;
            next.Meta.LoadId = after.LoadId;
            next.Meta.EmpireGuid = after.EmpireGuid;
            string Prompt() => TurnPromptAssembler.Assemble(next, new ManualRepository(),
                previousTurnRejections: ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
            Assert(Prompt().Split(item, StringSplitOptions.None).Length == 2,
                "Lost or repeated the bound previous-turn item in the actual opening prompt.");
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name, result.TargetKey, true, "", "");
            Assert(ctx.CollectTopUnrecoverableRejections().Count == 0 && !Prompt().Contains(item),
                "Same-scope success did not clear the reminder.");
        }

        foreach (var kind in new[] { "battle", "stride", "split" })
        {
            foreach (var notices in new[] { "none", "before", "after", "both" })
                run("R297 army brief prompt " + kind + " / " + notices, () => Check(kind, "ok", notices));
            run("R297 army brief rejects substituted scopes, selection and clocks for " + kind, () =>
            {
                foreach (var change in new[] { "legacy", "wrong game", "reload", "turn", "seat", "other owner", "round",
                    "reply only", "ready", "failed refresh", "no pending refresh", "seat sequence", "global sequence",
                    "missing clock", "timestamp", "offset", "wrong scope", "changed id", "other ticket", "other command",
                    "other tool", "other army", "extra action", "success", "wrong code", "wrong result", "timeout", "post",
                    "wrong order", "other coordinate", "duplicate key", "extra field", "wrong type", "empty args",
                    "missing map", "member changed", "marker changed" })
                    Check(kind, change);
            });
            run("R297 army brief keeps the original projection for unbound alerts and bodies for " + kind, () =>
            {
                foreach (var change in new[] { "short body", "duplicate body", "bad prefix", "bad suffix",
                    "unmarked prefix", "unmarked suffix", "nested warning", "nested error", "malformed lead", "malformed tail" })
                    Check(kind, change);
            });
        }
        run("R297 army brief protects the complete scope with wide identifiers", () => Check("wide", "ok"));
        run("R297 army brief requires the original pending verification and visible camp selection", () =>
        {
            foreach (var kind in new[] { "battle", "stride" })
                foreach (var change in new[] { "same frame", "other horizon", "city", "already founded",
                    "no verification", "forged verification" })
                    Check(kind, change);
        });
        run("R297 army brief excludes other battle slots and unbound battle notices", () =>
        {
            foreach (var change in new[] { "alert reordered", "other main army", "stale slot", "unknown role" })
                Check("battle", change);
        });
        run("R297 army brief requires a verified stride without a standing route", () =>
        {
            foreach (var change in new[] { "other movement", "same movement points", "site fog" })
                Check("stride", change);
        });
        run("R297 army brief requires the rejected split and independent edge recheck", () =>
        {
            foreach (var change in new[] { "other unit", "merge", "different frame", "skipped observation", "wrong recheck",
                "recheck missing", "nonzero mask", "other mask owner", "wrong height", "missing note", "extra rejection" })
                Check("split", change);
        });
    }
}
