using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class SR33CounterfactualFowTests
{
    private static void RegisterSourceControls(Action<string, Action> run)
    {
        run("SR36 R15 directed embassy must be the viewer's own known slot", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var v = BuildCleanView(me, peer, left, right, false);
                var row = v.Diplomacy.MajorRelations.Single();
                Assert(SeatReadProjection.Embassy(v.Meta, me, peer, me, peer, true, row) == row &&
                    SeatReadProjection.Embassy(v.Meta, me, peer, me, peer, false, row) == null &&
                    SeatReadProjection.Embassy(v.Meta, me, peer, me, right, true, row) == null &&
                    SeatReadProjection.Embassy(v.Meta, left, peer, left, peer, true, row) == null &&
                    SeatReadProjection.Embassy(v.Meta, me, 4, me, 4, true, row) == null, "Embassy slot binding failed.");
            }
        });
        run("SR36 R16 unidentified or transferred city cannot supply a queue", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var v = BuildCleanView(me, peer, left, right, false);
                var row = v.Settlements.Single();
                Assert(SeatReadProjection.OwnSettlement(v.Meta, me, me, row) == row &&
                    SeatReadProjection.OwnSettlement(v.Meta, me, null, row) == null &&
                    SeatReadProjection.OwnSettlement(v.Meta, me, peer, row) == null &&
                    SeatReadProjection.OwnSettlement(v.Meta, peer, peer, row) == null, "City owner mismatch accepted.");
            }
        });
        run("SR36 R17 undetected or unbound foreign contact stays hidden", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var v = BuildCleanView(me, peer, left, right, false);
                var row = new ArmyCompleteState { OwnerEmpireIndex = peer };
                Assert(SeatReadProjection.DetectedArmy(v.Meta, me, peer, peer, true, false, row) == row &&
                    SeatReadProjection.DetectedArmy(v.Meta, me, peer, peer, true, null, row) == null &&
                    SeatReadProjection.DetectedArmy(v.Meta, me, peer, peer, true, true, row) == null &&
                    SeatReadProjection.DetectedArmy(v.Meta, me, peer, peer, false, false, row) == null &&
                    SeatReadProjection.DetectedArmy(v.Meta, me, left, peer, true, false, row) == null,
                    "Undetected contact or foreign roster mismatch accepted.");
            }
        });
        run("SR36 R18 duplicate or missing major cannot supply private ledgers", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var own = new Ledger(me, 1 << left, [], []);
                var other = new Ledger(peer, 1 << right, [], []);
                Ledger? Select(params Ledger[] rows) => SeatReadProjection.Major(rows, me, r => r.EmpireIndex);
                Assert(Select(other, own) == own && Select(own, other) == own && Select(other) == null &&
                    Select(own, other, own with { Contributors = 1 << right }) == null,
                    "Duplicate or missing ledger row selected.");
            }
        });
        run("SR36 R19 player cache fails closed on stale load, wrong seat or absent row", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var current = BuildCleanView(me, peer, left, right, false);
                var stale = BuildCleanView(me, peer, left, right, false);
                stale.Meta.LoadId = "earlier-load";
                var other = BuildCleanView(peer, left, right, me, false);
                EmpireCompleteHumanView? Read(EmpireCompleteHumanView? input) =>
                    SeatReadProjection.HumanView(me, false, () => input!,
                        () => throw new InvalidOperationException("Player cache fell back to observer data."), id => id == LoadId);
                Assert(Read(current) == current && Read(stale) == null && Read(other) == null && Read(null) == null,
                    "Cache accepted an unbound player observation.");
                stale.Meta.LoadId = string.Empty;
                Assert(Read(stale) == null, "Empty load id accepted.");
            }
        });
        run("SR36 R20 negotiation requires a known bilateral pair and a current turn", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var m = BuildCleanView(me, peer, left, right, false).Meta;
                Assert(SeatReadProjection.PendingBilateral(m, peer, peer, me, TurnNumber) &&
                    !SeatReadProjection.PendingBilateral(m, peer, left, right, TurnNumber) &&
                    !SeatReadProjection.PendingBilateral(m, left, me, left, TurnNumber) &&
                    !SeatReadProjection.ValidProposalTurn(TurnNumber + 1, TurnNumber) &&
                    !SeatReadProjection.PendingBilateral(m, peer, peer, me, TurnNumber + 1) &&
                    DiplomaticViewerRules.CanReadSurrender(me, me, peer, me, "None") &&
                    !DiplomaticViewerRules.CanReadSurrender(me, me, peer, peer, "None"),
                    "Treaty turn/seat or surrender editor binding failed.");
            }
        });
        run("SR36 R17 trade theft identifies the live actor and produces a translatable stop hint", () =>
        {
            foreach (var (me, peer, left, right) in SeatRotations)
            {
                var v = BuildCleanView(me, peer, left, right, false);
                var own = v.Military.OwnArmies.Single();
                own.State = "StealingTrade";
                var row = new ActiveTradeTheftDto
                {
                    StealerEmpireIndex = me, TileIndex = own.TileIndex, Column = own.Column, Row = own.Row,
                    ArmyGuid = own.ArmyGuid, AllocationVerified = true, IsStealing = false, SetupRemainingTurns = 2
                };
                v.Military.ActiveTradeThefts.Add(row);
                string Panel() => EnginePanelInspector.InspectPanel(v, "military", "operations");
                void NoOrder() => Assert(!Panel().Contains("Stop: agent_action("), "Unverified stop hint.");
                var setup = Panel();
                Assert(setup.Contains("Stealing=False, SetupLeft=2, Phase=SettingUp") &&
                    setup.Contains($"Stealer=E{me}, AllocationVerified=True (Bridge)"), "Verified setup was omitted.");
                var hint = Regex.Match(setup, @"Stop: agent_action\(([^)]+)\)");
                Assert(hint.Success, "No stop hint for verified setup.");
                var args = hint.Groups[1].Value.Split(", ").Select(a => a.Split('=')).ToDictionary(a => a[0], a => a[1]);
                var (error, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("trade-setup", "agent_action", args, v);
                Assert(error == null && cmd?.ActionType == "steal_trade" && cmd.Parameters["stop"] == "true" &&
                    cmd.Parameters["armyGuid"] == OwnArmyGuid.ToString() && cmd.Parameters["tileIndex"] == OwnTile.ToString() &&
                    FieldOperationRules.Check(v, cmd.ActionType, cmd.Parameters) == null, "Stop hint rejected or misdirected.");
                args.Remove("op");
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("old", "agent_action", args, v).Cmd == null,
                    "Missing operation unexpectedly translated.");
                row.IsStealing = true;
                Assert(!Panel().Contains("setup complete") && Panel().Contains("Stealing=True, SetupLeft=2"),
                    "Positive setup timer was overwritten.");
                row.SetupRemainingTurns = 0;
                Assert(Panel().Contains("Stealing (setup complete)"), "Active theft not rendered.");
                row.IsStealing = false;
                Assert(Panel().Contains("Stealing=False, SetupLeft=0, Phase=unconfirmed"), "Allocation lost or misclassified.");
                NoOrder();
                row.IsStealing = true;
                row.AllocationVerified = false;
                NoOrder();
                row.AllocationVerified = true;
                row.ArmyGuid = HiddenForeignArmyGuid;
                NoOrder();
                row.ArmyGuid = own.ArmyGuid;
                v.Military.ActiveTradeThefts.Add(row);
                NoOrder();
                v.Military.ActiveTradeThefts.RemoveAt(1);
                v.Map.ExploredHexTiles.Single(h => h.TileIndex == OwnTile).VisibilityState = "ExploredFogged";
                NoOrder();
                row.StealerEmpireIndex = peer;
                Assert(!Panel().Contains("Trade theft @"), "Another player's trade operation reached the panel.");
            }
        });
        run("SR36 R21 equal upstream inputs must fail before projection", () =>
        {
            int projections = 0;
            bool rejected = false;
            try
            {
                Project((_, _) => new ArmyCompleteState { ArmyGuid = HiddenForeignArmyGuid },
                    _ => { projections++; return BuildCleanView(0, 1, 2, 3, false); });
            }
            catch (InvalidDataException) { rejected = true; }
            Assert(rejected && projections == 0, "Equivalent upstream rows counted as counterfactual evidence.");
        });
    }
}
