using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSettlementBattle296Tests(Action<string, Action> run)
    {
        static BattleCompleteState Battle(ulong id = 71, int slot = 0, ulong defender = 33) => new()
        {
            BattleGuid = id, ViewerBattleSlot = slot, BattleState = "Confirmation", BattleType = "Normal",
            CurrentRound = -1, IsAmbush = false, AttackerEmpireIndex = 2, DefenderEmpireIndex = 1,
            DefenderMainArmyGuid = defender, DefenderConfirmationReady = false,
            ViewerTurn = new()
            {
                EmpireIndex = 1, ViewerRole = "Defender", OwnGroupRole = "Defender", OwnContenderVerified = true,
                BattleState = "Confirmation", CanConfirmNow = true, OwnConfirmationReady = false, CurrentTurn = 0,
                ForceAIControl = false, RequireManualBattles = true, PlayerControlEnabled = true, VisibleArenaTiles = []
            }
        };

        static EmpireCompleteHumanView Page(bool later)
        {
            var v = TacticalView(1);
            v.Meta.BridgeVersion = ArenaRelease.Current;
            v.Meta.EmpireGuid = 40;
            v.Meta.IsAlive = true;
            v.Meta.SandboxFrame = later ? 55 : 50;
            v.Meta.SeatObservationSequence = later ? 9 : 7;
            v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(v.Meta.SandboxFrame);
            v.Military.ActiveBattles.Clear();
            if (later) v.Military.ActiveBattles.Add(Battle());
            int tile = later ? 1 : 0;
            foreach (var cell in v.Map.ExploredHexTiles) cell.TerritoryIndex = 4;
            v.Map.ExploredHexTiles[tile].VisibleArmyGuid = 33;
            v.Military.OwnArmyCount = v.Military.OwnArmiesTotalCount = 1;
            v.Military.OwnArmies = [new()
            {
                ArmyGuid = 33, OwnerEmpireIndex = 1, Column = tile, Row = 0, TileIndex = tile, TerritoryIndex = 4,
                State = "Idle", IsLocked = later, IsAutoExplore = false, ViewerBattleSlot = later ? 0 : null,
                OwnCondition = new() { OwnRosterVerified = true, IsLockedByBattle = later,
                    BattleRole = later ? "MainParticipant" : "", HasGoToAction = false, CanFurtherGoToAction = false },
                UnitsTotalCount = 1, Units = [new() { UnitGuid = 34, DefinitionName = "Scout", HealthRatio = 1 }]
            }];
            return v;
        }

        static GameActionCommandDto Move(EmpireCompleteHumanView v) =>
            SimulationOrderToolHandler.TranslateToBridgeCommand("camp-request", "found_outpost",
                new() { ["mode"] = "move", ["armyId"] = "33", ["x"] = "1", ["y"] = "0",
                    ["maxTurns"] = "2", ["convertIntoCity"] = "false" }, v).Cmd!;

        static GameActionResultDto Ticket() => new()
        {
            ActionId = "camp-request", ActionType = "goto_and_settle", OrderType = "OrderGoToAndSettle",
            Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
            PathResultStatus = "Success", OutcomeKind = OrderOutcomeKind.PendingOrUnverified
        };
        const string note = "Order accepted. Army 33 at target (1,0) in battle 71. Settlement unconfirmed. " +
            "Do not resend. Recheck the site after combat.";
        run("R296 battle context keeps arrival and an own confirmation separate from settlement", () =>
        {
            var a = Page(false);
            var b = Page(true);
            var cmd = Move(a);
            var receipt = Ticket();
            var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, receipt, a, b);
            string? alert = SimulationOrderToolHandler.FormatNewlySpawnedActiveBattlesAlert(a, b, cmd.ActionType);
            Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified && result.Feedback == note + alert &&
                alert?.Contains("battleId=\"71\"") == true && !result.Feedback.Contains("RouteCommittedInTransit") &&
                EmpireTurnToolSession.CombatInputAllowed("battle_command", new() { ["battleId"] = "71",
                    ["action"] = "confirm" }, b), "Arrival must neither replace the live alert nor claim a camp.");
            var other = Battle(72, 1, 61);
            b.Military.ActiveBattles.Add(other);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, receipt, a, b)
                .Feedback.Split('\n')[0] == note, "An unrelated battle replaced the founder's battle.");
            var own = b.Military.ActiveBattles[0];
            own.DefenderConfirmationReady = own.ViewerTurn.OwnConfirmationReady = true;
            Assert(!SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, receipt, a, b)
                .Feedback.Contains("Army 33 at target") &&
                !EmpireTurnToolSession.CombatInputAllowed("battle_command", new() { ["battleId"] = "71",
                    ["action"] = "confirm" }, b), "A finished decision received a second confirmation cue.");
            var next = Page(true);
            var attack = next.Military.ActiveBattles.Single();
            attack.AttackerEmpireIndex = 1;
            attack.DefenderEmpireIndex = 2;
            attack.AttackerMainArmyGuid = 33;
            attack.DefenderMainArmyGuid = 0;
            attack.AttackerConfirmationReady = false;
            attack.DefenderConfirmationReady = null;
            attack.ViewerTurn.OwnGroupRole = attack.ViewerTurn.ViewerRole = "Attacker";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, receipt, a, next)
                .Feedback.Split('\n')[0] == note, "A confirmed attacker identity needs the same neutral arrival notice.");
        });

        run("R296 battle context still waits for a later visible site and keeps the initial warning pending", () =>
        {
            var a = Page(false);
            var b = Page(true);
            var done = Page(true);
            done.Meta.SandboxFrame++;
            done.Meta.SeatObservationSequence++;
            done.Meta.CapturedAtUtc = done.Meta.CapturedAtUtc.AddSeconds(1);
            done.Military.ActiveBattles.Clear();
            var actor = done.Military.OwnArmies.Single();
            actor.ViewerBattleSlot = null;
            actor.IsLocked = actor.OwnCondition.IsLockedByBattle = false;
            actor.OwnCondition.BattleRole = "";
            done.Settlements.Add(new() { SettlementGuid = 94, Status = "BeingSettled", MainTerritoryIndex = 4,
                TileIndex = 1, Column = 1, Row = 0 });
            var cmd = Move(a);
            var ticket = Ticket();
            int reads = 0;
            var last = SimulationOrderToolHandler.ReadArrivalAsync(cmd, ticket, a, b,
                (_, _) => ++reads == 1 ? Task.FromResult(done) : throw new InvalidOperationException("Extra poll."),
                () => false, default).GetAwaiter().GetResult();
            var completed = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, last);
            var pending = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
            Assert(reads == 1 && ReferenceEquals(last, done) && completed.Outcome == OrderOutcomeKind.Applied &&
                completed.Feedback.Contains("Started outpost construction") && !completed.Feedback.Contains(note) &&
                pending.Outcome == OrderOutcomeKind.PendingOrUnverified && pending.Feedback.StartsWith(note),
                "A manual battle stopped the arrival window or the final observation changed a previous warning.");
        });

        run("R296 battle context rejects unrelated locks, foreign scope, stale clocks and uncertain tickets", () =>
        {
            foreach (string variant in new[] { "id", "ticket", "timeout", "path", "convert", "flags", "load", "seat",
                "owner", "turn", "frame", "sequence", "utc", "source", "origin", "fog", "marker", "different tile",
                "member", "roster", "lock", "role", "wrong army", "candidate", "slot", "collision", "previous",
                "observer", "other side", "unverified", "closed", "pin", "delegated", "no confirm", "existing",
                "route options", "double marker", "prior battle", "conflicting readiness", "both sides" })
            {
                var a = Page(false);
                var b = Page(true);
                var actor = b.Military.OwnArmies.Single();
                var battle = b.Military.ActiveBattles.Single();
                var cmd = Move(a);
                var ticket = Ticket();
                switch (variant)
                {
                    case "id": ticket.ActionId = "unrelated"; break;
                    case "ticket": ticket.PostOrderResponseValue = 2; break;
                    case "timeout": ticket.IsTimeout = true; break;
                    case "path": ticket.PathResultStatus = null; break;
                    case "convert": cmd.Parameters["convertIntoCity"] = "true"; break;
                    case "flags": ticket.EngineFailureFlags = ["Blocked"]; break;
                    case "load": b.Meta.LoadId = "other"; break;
                    case "seat": b.Meta.EmpireIndex = 2; break;
                    case "owner": b.Meta.EmpireGuid++; break;
                    case "turn": b.Meta.Turn++; break;
                    case "frame": b.Meta.SandboxFrame = a.Meta.SandboxFrame; break;
                    case "sequence": b.Meta.SeatObservationSequence = a.Meta.SeatObservationSequence; break;
                    case "utc": b.Meta.CapturedAtUtc = a.Meta.CapturedAtUtc; break;
                    case "source": b.UnavailableSections.Add("Domain9.Military"); break;
                    case "origin": a.Map.ExploredHexTiles[0].VisibleArmyGuid = 0; break;
                    case "fog": b.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged"; break;
                    case "marker": b.Map.ExploredHexTiles[1].VisibleArmyGuid = 80; break;
                    case "different tile": actor.TileIndex = actor.Column = 2; break;
                    case "member": actor.Units[0].UnitGuid = 62; break;
                    case "roster": actor.OwnCondition.OwnRosterVerified = null; break;
                    case "lock": actor.OwnCondition.IsLockedByBattle = null; break;
                    case "role": actor.OwnCondition.BattleRole = "Reinforcement"; break;
                    case "wrong army": battle.DefenderMainArmyGuid = 61; break;
                    case "candidate":
                        battle.DefenderMainArmyGuid = 61;
                        battle.Reinforcements.Add(new() { ArmyGuid = 33, OwnCandidate = true, EmpireIndex = 1 });
                        break;
                    case "slot": actor.ViewerBattleSlot = 1; break;
                    case "collision": b.Military.ActiveBattles.Add(Battle(72, 1)); break;
                    case "previous": a.Military.ActiveBattles.Add(Battle()); break;
                    case "observer": battle.ViewerTurn.EmpireIndex = 2; break;
                    case "other side": battle.ViewerTurn.OwnGroupRole = "Attacker"; break;
                    case "unverified": battle.ViewerTurn.OwnContenderVerified = false; break;
                    case "closed": battle.IsFinished = true; break;
                    case "pin": battle.BattleGuid = 0; break;
                    case "delegated": battle.ViewerTurn.ForceAIControl = true; break;
                    case "no confirm": battle.ViewerTurn.CanConfirmNow = false; break;
                    case "existing": a.Settlements.Add(new() { SettlementGuid = 24, TileIndex = 1 }); break;
                    case "route options": cmd.Parameters["acceptHostileAtDestination"] = "false"; break;
                    case "double marker": b.Map.ExploredHexTiles[2].VisibleArmyGuid = 33; break;
                    case "prior battle": a.Military.ActiveBattles.Add(Battle(72)); break;
                    case "conflicting readiness": battle.DefenderConfirmationReady = true; break;
                    case "both sides": battle.AttackerEmpireIndex = 1; break;
                    default: throw new ArgumentOutOfRangeException(nameof(variant));
                }
                var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
                Assert(result.Outcome != OrderOutcomeKind.Applied && !result.Feedback.Contains("Army 33 at target"),
                    "Unverified settlement or battle binding: " + variant);
            }
        });

        static EmpireCompleteHumanView Queues()
        {
            var v = Page(true);
            v.Economy.MoneyStock = 200;
            v.Economy.MoneyStockExact = 200;
            v.Settlements = [
                new() { SettlementGuid = 105, Name = "West", Status = "City", TileIndex = 0, Column = 0,
                    Row = 0, MainTerritoryIndex = 4, ConstructionQueue = [
                        new() { QueueIndex = 0, DefinitionName = "Example", ConstructionId = 41, TargetTileIndex = 1,
                            TargetColumn = 1, TargetRow = 0, FailureFlags = "ConstructionInsideBattle" },
                        new() { QueueIndex = 1, DefinitionName = "Example", ConstructionId = 42, TargetTileIndex = 2,
                            TargetColumn = 2, TargetRow = 0, FailureFlags = "ConstructionInsideBattle" }] },
                new() { SettlementGuid = 106, Name = "East", Status = "City", TileIndex = 2, Column = 2,
                    Row = 0, MainTerritoryIndex = 5, ConstructionQueue = [
                        new() { QueueIndex = 0, DefinitionName = "Example", ConstructionId = 43, TargetTileIndex = -1,
                            TargetColumn = -1, TargetRow = -1, FailureFlags = "None", BuyoutMoneyCost = 12,
                            BuyoutMoneyExact = 12, Presentation = new() { FailureFlags = "None", MoneyAllowed = true,
                                MoneyAffordable = true, InitialPopulationAffordable = true, Frozen = false } }] }
            ];
            v.Map.ExploredHexTiles[2].TerritoryIndex = 5;
            return v;
        }
        static GameActionCommandDto Buy(EmpireCompleteHumanView v, string city) =>
            SimulationOrderToolHandler.TranslateToBridgeCommand("queue-request", "city_buyout",
                new() { ["cityId"] = city, ["mode"] = "money", ["index"] = "0" }, v).Cmd!;
        static string Blocked(EmpireCompleteHumanView v) =>
            SimulationOrderToolHandler.ValidateAgainstLiveState(Buy(v, "105"), v) ?? "";

        run("R296 battle context reports an unsent buyout for one city without attributing all city queues", () =>
        {
            var v = Queues();
            var call = new LlmToolCall { Id = "queue-request", Name = "city_buyout",
                ArgumentsJson = """{"cityId":"105","mode":"money","index":0}""" };
            var args = TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson);
            // Only the preflight path is reachable here. No transport is available.
            var ctx = new ToolSessionContext(v.Meta.Turn, 1, new() { MapDiskSyncMode = "Disabled" }, null!, null!, null!);
            var result = new SimulationOrderToolHandler().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name],
                args, v, default).GetAwaiter().GetResult();
            var (cmd, rejection) = result.AuditedActions.Single();
            Assert(!result.Succeeded && result.ErrorCode == "BuyoutBlockedByActiveBattle" &&
                rejection.OrderType == "PreFlightValidation" && rejection.PostOrderResponse == null &&
                rejection.PostOrderResponseValue == null && OrderAudit.VerifiedActions([rejection]) == 0 &&
                cmd.Parameters["constructionId"] == "41" && result.Feedback == Blocked(v) &&
                result.Feedback.Contains("No buyout order sent.") && result.Feedback.Contains("cityId=105") &&
                result.Feedback.Contains("No arena overlap verified.") && !result.Feedback.Contains("battleId=") &&
                !result.Feedback.Contains("retry after"), "A queue flag alone identified a battle or implied dispatch.");
            var other = Buy(v, "106");
            Assert(other.Parameters["constructionId"] == "43" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(other, v) == null,
                "The occupied queue or matching name blocked an independent city.");
            cmd.Parameters["constructionId"] = "42";
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, v)?.Contains("BuyoutRowChanged") == true,
                "The pause displaced the existing row identity check.");
        });

        run("R296 battle context checks the selected head and center across the entire visible battle list", () =>
        {
            var v = Queues();
            var battles = v.Military.ActiveBattles;
            var related = battles[0];
            related.ViewerBattleSlot = 2;
            battles.Insert(0, Battle(81, 0, 91));
            battles.Insert(1, Battle(82, 1, 92));
            battles[0].ViewerTurn.VisibleArenaTiles = [2];
            related.ViewerTurn.VisibleArenaTiles = [1];
            string message = Blocked(v);
            Assert(message.Contains("Queue target in visible arena of battleId=71.") &&
                !message.Contains("battleId=81") && !message.Contains("battleId=82"),
                "List order or a second queued row selected the arena.");
            related.ViewerTurn.VisibleArenaTiles = [0];
            Assert(Blocked(v).Contains("Settlement center in visible arena of battleId=71."),
                "The visible settlement center was ignored.");
            battles[1].ViewerTurn.VisibleArenaTiles = [1];
            Assert(!Blocked(v).Contains("battleId="), "Ambiguous intersections selected one battle.");
        });

        run("R296 battle context does not infer arena identity from pins, tactical sight, other rows or stale details", () =>
        {
            foreach (string variant in new[] { "empty", "absent", "pin", "observer", "seat", "phase", "unbound",
                "closed", "verdict", "other row", "wrong target", "marker", "sight", "fog", "duplicate tile",
                "duplicate id", "slot", "stale", "siege", "unavailable", "load", "wrong role" })
            {
                var v = Queues();
                var b = v.Military.ActiveBattles.Single();
                b.ViewerTurn.VisibleArenaTiles = [1];
                switch (variant)
                {
                    case "empty": b.ViewerTurn.VisibleArenaTiles.Clear(); break;
                    case "absent": v.Military.ActiveBattles.Clear(); break;
                    case "pin": b.BattleGuid = 0; b.ViewerTurn = null!; break;
                    case "observer": b.DefenderEmpireIndex = 3; break;
                    case "seat": b.ViewerTurn.EmpireIndex = 2; break;
                    case "phase": b.ViewerTurn.BattleState = "Deployment"; break;
                    case "unbound": b.ViewerTurn.OwnContenderVerified = null; break;
                    case "closed": b.IsFinished = true; break;
                    case "verdict": b.BattleState = b.ViewerTurn.BattleState = "Result"; break;
                    case "other row": b.ViewerTurn.VisibleArenaTiles = [2]; break;
                    case "wrong target": v.Settlements[0].ConstructionQueue[0].TargetColumn = 2; break;
                    case "marker":
                        b.BattleTileIndex = b.BattleColumn = 1;
                        b.BattleRow = 0;
                        b.ViewerTurn.VisibleArenaTiles = null!;
                        break;
                    case "sight": b.ViewerTurn.BattleSightOnly = [1]; break;
                    case "fog": v.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged"; break;
                    case "duplicate tile": b.ViewerTurn.VisibleArenaTiles.Add(1); break;
                    case "duplicate id": v.Military.ActiveBattles.Add(Battle(71, 1, 91)); break;
                    case "slot": b.ViewerBattleSlot = 1; break;
                    case "stale": v.Meta.SeatObservationSequence = null; break;
                    case "siege": v.Settlements[0].ConstructionQueue[0].FailureFlags = "SettlementBesieged"; break;
                    case "unavailable": v.UnavailableSections.Add("Domain9.Military"); break;
                    case "load": v.Meta.LoadId = ""; break;
                    case "wrong role": b.ViewerTurn.ViewerRole = "Attacker"; break;
                    default: throw new ArgumentOutOfRangeException(nameof(variant));
                }
                var message = Blocked(v);
                Assert(message.StartsWith("ERROR [BuyoutBlockedByActiveBattle]") &&
                    message.Contains("No arena overlap verified.") && !message.Contains("battleId=") &&
                    !message.Contains(" @ ("), "Unverified queue association: " + variant);
            }
        });
    }
}
