using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Localize only the actor's own modifier lines. The selected contact's
        // typed gains and base kinds cannot carry entity names or tooltip links.
        private static List<BattleStrengthLine> ReadBattleBreakdown(PropertyBreakdownOutput breakdown, bool own)
        {
            if (breakdown?.Lines == null) return null;
            var lines = new List<BattleStrengthLine>(breakdown.Lines.Count);
            foreach (var part in breakdown.Lines)
            {
                string kind = part.BaseValue.ToString();
                string text = own ? part.Line : null;
                lines.Add(new BattleStrengthLine
                {
                    BaseValue = kind, BaseValueCode = NativeFlags.Bits(part.BaseValue), Gain = NativeValue.Exact(part.Gain),
                    OwnLabel = string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl) ? null : text
                });
            }
            return lines;
        }

        // Cursor and forecast are separate native reads. A unit can act twice
        // from one tile in one round. Compare only facts in this participant's
        // two public reports, in addition to the private entity check.
        private static bool SamePreviewState(EmpireCompleteHumanView first, EmpireCompleteHumanView next,
            BattleCellRequest q)
        {
            bool Complete(EmpireCompleteHumanView v) => v?.Meta!=null && v.Meta.IsAlive &&
                v.Meta.EmpireIndex==q.Viewer && v.Meta.GameId==q.GameId && v.Meta.LoadId==q.LoadId &&
                v.Meta.Turn==q.Turn && v.Meta.SandboxFrame>=0 && v.Map?.HexTilesIncluded==true &&
                v.UnavailableSections?.Any(x=>x is "Domain1.Meta" or "Domain8.Map" or "Domain9.Military" or "Map.ViewerIdentity")==false;
            if (!Complete(first) || !Complete(next) || next.Meta.SandboxFrame<first.Meta.SandboxFrame ||
                next.Meta.BridgeVersion!=first.Meta.BridgeVersion || next.Meta.WorldWidth!=first.Meta.WorldWidth ||
                next.Meta.WorldHeight!=first.Meta.WorldHeight || next.Meta.WorldWrap!=first.Meta.WorldWrap ||
                next.Meta.NumberOfMajorEmpires!=first.Meta.NumberOfMajorEmpires)return false;
            var before=TacticalGuard.Find(first,q.BattleGuid);
            var after=TacticalGuard.Find(next,q.BattleGuid);
            bool Bound(BattleCompleteState b) => TacticalGuard.InputBound(b,q.Viewer) && b.BattleState==q.Phase &&
                b.CurrentRound==q.Round && b.ViewerTurn.CurrentTurn==q.BattleTurn;
            if (!Bound(before) || !Bound(after) ||
                before.ViewerTurn.OwnContenderVerified!=after.ViewerTurn.OwnContenderVerified ||
                before.ViewerTurn.OwnGroupRole!=after.ViewerTurn.OwnGroupRole)return false;

            bool SameUnit(BattleReportUnitDto a,BattleReportUnitDto b) => a!=null && b!=null &&
                a.EmpireIndex==b.EmpireIndex && a.DefinitionName==b.DefinitionName && a.BattleUnitState==b.BattleUnitState &&
                a.HealthRatio==b.HealthRatio && a.HealthMax==b.HealthMax && a.CombatStrength==b.CombatStrength &&
                a.CombatStrengthExact==b.CombatStrengthExact && a.VisibleGroupRole==b.VisibleGroupRole;
            var actor=TacticalGuard.UnitAt(before,q.From);
            var current=TacticalGuard.UnitAt(after,q.From);
            if (!SameUnit(actor,current) || actor.EmpireIndex!=q.Viewer || actor.BattleUnitGuid!=q.Unit ||
                current.BattleUnitGuid!=q.Unit || current.UnitGuid!=actor.UnitGuid ||
                current.CanAttack!=actor.CanAttack || current.CanMove!=actor.CanMove)return false;
            var a=actor.ViewerTurn;
            var b=current.ViewerTurn;
            if (a==null || b==null || a.IsTurnFinished!=false || b.IsTurnFinished!=false ||
                a.IsDeployedAndIdle!=true || b.IsDeployedAndIdle!=true || a.MovementRatio!=b.MovementRatio ||
                a.EndUnitOrderCount!=b.EndUnitOrderCount || a.AttackCount!=b.AttackCount ||
                a.MoveAttackCount!=b.MoveAttackCount || a.OwnRoundActions?.MaskHex!=b.OwnRoundActions?.MaskHex)return false;

            if (q.To<0 || q.Target=="open")return true;
            if (!q.Target.StartsWith("fort:",StringComparison.Ordinal))
                return SameUnit(TacticalGuard.UnitAt(before,q.To),TacticalGuard.UnitAt(after,q.To));
            var x=before.ViewerTurn.VisibleFortifications?.Find(w=>w?.TileIndex==q.To);
            var y=after.ViewerTurn.VisibleFortifications?.Find(w=>w?.TileIndex==q.To);
            return x!=null && y!=null && x.EmpireIndex==y.EmpireIndex && x.HealthRatio==y.HealthRatio &&
                x.VisibleGroupRole==y.VisibleGroupRole;
        }

        // Battle.UpdateNeighbours and BattleAbilityController neighbour checks inspect
        // BattleTile.UnitOnTop on every adjacent arena tile without visibility checks.
        // Verify live battle visibility on all adjacent arena tiles around the fighting
        // tile (and defender tile for unit targets) while holding CityRead.Locked.
        private static bool ForecastNeighboursVisible(BattleCellRequest q, int from, bool wall)
        {
            if (q == null || q.Viewer < 0 || from < 0 || q.To < 0) return false;
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (game?.ExplorationMap == null || game.VisibilityMap == null || world?.Tiles == null) return false;
            if (!BattleReportL1Reader.TryRead(q.BattleGuid, q.Viewer, out var live, false) || live?.LiveBattle == null ||
                !BattleRoundReader.TryRead(q.BattleGuid, q.Viewer, out var facts) || facts.ArenaTileIndices == null ||
                !object.ReferenceEquals(facts.LiveBattle, live.LiveBattle) || facts.IsFinished == true ||
                facts.BattleState != q.Phase || facts.CurrentRound != q.Round) return false;
            var sight = SeatBattleSight.Read(live, q.Viewer);
            var arena = new HashSet<int>(facts.ArenaTileIndices);
            IEnumerable<int> AdjacentOf(int tile)
            {
                if (tile < 0 || tile >= world.Tiles.Length) return null;
                var adjacent = world.Tiles[tile].AdjacentTiles;
                if (adjacent == null) return null;
                var indices = new int[adjacent.Length];
                for (int i = 0; i < adjacent.Length; i++) indices[i] = adjacent[i].TileIndex;
                return indices;
            }
            bool Live(int tile) => tile >= 0 && tile < game.ExplorationMap.Length && tile < game.VisibilityMap.Length &&
                sight.VisibilityAvailable && sight.Visible.Contains(tile);
            return BattleScopeGuard.AllAdjacentArenaTilesVisible(from, q.To, wall, arena, AdjacentOf, Live);
        }

        // Runs only the native RequestBattleActionPreview against the bound selection and
        // builds the unverified exchange estimate without triggering a snapshot capture.
        // Callers MUST bracket with a post-capture check (SamePreviewState + BattleObservation.Matches
        // + SafeAnswer) before exposing any result or forecast.
        private static bool TryExecuteForecastRequest(EmpireCompleteHumanView view, BattleCellRequest q,
            BattleCellResult result, ulong target, out BattleExchangeForecast estimate)
        {
            estimate = null;
            if (q.Phase != "ContenderRound" || q.To < 0 || target == 0 || !TacticalGuard.SafeAnswer(view,q,result) ||
                !TacticalGuard.VisibleAttackTarget(view,q) ||
                !(TacticalGuard.AttackOrigin(q,result) is int from)) return false;
            try
            {
                bool moving = TacticalGuard.MovingAttack(result.Action);
                bool wall = TacticalGuard.WallAction(result.Action);
                var action = moving ? RequestBattleActionPreview.TypeFlag.Attack | RequestBattleActionPreview.TypeFlag.Move
                    : RequestBattleActionPreview.TypeFlag.Attack;
                int approach = moving ? from : -1;
                var engine = new RequestBattleActionPreview
                {
                    BattleGUID = q.BattleGuid, BattleUnitGUID = new SimulationEntityGUID(q.Unit),
                    Type = action, ForcedPenultimateStepIndex = approach
                };
                bool neighboursFogged = false;
                bool Current(bool initialize)
                {
                    if (initialize) neighboursFogged = false;
                    if (!BattleSelectionCurrent(q, out var id, result.Path) || id != target) return false;
                    if (initialize)
                    {
                        if (!ForecastNeighboursVisible(q, from, wall))
                        {
                            neighboursFogged = true;
                            return false;
                        }
                        var tiles = AISnapshots.World?.Tiles;
                        if (tiles == null || q.To >= tiles.Length) return false;
                        engine.Destination = tiles[q.To].WorldPosition;
                    }
                    return engine.Destination.IsWorldPositionValid() && engine.Destination.ToTileIndex() == q.To &&
                        engine.BattleGUID == q.BattleGuid && engine.BattleUnitGUID == q.Unit &&
                        engine.ForcedPenultimateStepIndex == approach && engine.Type == action;
                }
                bool answered = PreviewLockRetry.TryReadPlayerRequestWithRetry(engine, q.Turn, q.LoadId,
                    () => CityRead.Locked(() => Current(true)), out string status, out _,
                    MainThreadWork.DefaultTimeoutMs, waitForDispatchMutex: true);
                if (neighboursFogged)
                {
                    // An adjacent arena hex lacks live battle visibility. Omit the forecast
                    // without denying the already-observed legal attack action.
                    return true;
                }
                // A missing estimate is not a denial of the already-observed action.
                // A stale cursor is different: its action must disappear as well.
                if (!answered && status != "RequestFailed") return BattleObservation.Rejected("forecast." + status);
                bool postFogged = false;
                if (!PreviewLockRetry.TryMainThreadLocked(() =>
                    {
                        postFogged = false;
                        if (!Current(false)) return false;
                        if (!ForecastNeighboursVisible(q, from, wall)) postFogged = true;
                        return true;
                    }, out _, out _, q.LoadId, MainThreadWork.DefaultTimeoutMs, waitForTargetMutex: true))
                    return BattleObservation.Rejected("forecast.selection");

                BattleExchangeForecast Estimate()
                {
                    var output = engine.Output;
                    var rows = output.AllDamageResults;
                    if (rows?.Data == null || rows.Length <= 0 || rows.Length > rows.Data.Length) return null;
                    var forecast = new BattleExchangeForecast
                    {
                        OwnBattleUnit = q.Unit, ContactTile = q.To, TargetIsFortification = wall, AttackerTileIndex = from
                    };
                    bool main = false, response = false;
                    for (int i = 0; i < rows.Length; i++)
                    {
                        var row = rows.Data[i];
                        if (row.Attack == AttackType.MainAttack && row.Attacker == q.Unit && row.Defender == target &&
                            row.DefenderTileIndex == q.To && row.AttackerTileIndex == from)
                        {
                            if (main) return null;
                            main = true;
                            forecast.DamageMin = NativeValue.Price(row.Damage.MinimumDamage);
                            forecast.DamageMax = NativeValue.Price(row.Damage.MaximumDamage);
                        }
                        else if (!wall && row.Attack == AttackType.MainRetaliation && row.Attacker == target && row.Defender == q.Unit &&
                            row.AttackerTileIndex == q.To && row.DefenderTileIndex == from)
                        {
                            if (response) return null;
                            response = true;
                            forecast.ResponseMin = NativeValue.Price(row.Damage.MinimumDamage);
                            forecast.ResponseMax = NativeValue.Price(row.Damage.MaximumDamage);
                        }
                    }
                    if (!main) return null;
                    var actor = output.AttackerCombatStrength;
                    var contact = wall ? output.TargetDistrictCombatStrength : output.TargetUnitCombatStrength;
                    if (actor.SimulationEntityGUID == q.Unit)
                    {
                        forecast.OwnStrength = NativeValue.Number(actor.CombatStrength);
                        if (forecast.OwnStrength.HasValue)
                            forecast.OwnCombatStrengthBreakdown = ReadBattleBreakdown(actor.CombatStrengthBreakdown, true);
                    }
                    if (contact.SimulationEntityGUID == target)
                    {
                        forecast.ContactStrength = NativeValue.Number(contact.CombatStrength);
                        if (forecast.ContactStrength.HasValue)
                            forecast.ContactCombatStrengthBreakdown = ReadBattleBreakdown(contact.CombatStrengthBreakdown, false);
                    }
                    return forecast;
                }

                estimate = answered && !postFogged ? Estimate() : null;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug("Battle preview unavailable (" + ex.GetType().Name + ").");
                return false;
            }
        }

        // The game projects the selected unit and district using distinct native
        // structures. Keep the original private binding across both engine requests.
        private static bool TryReadForecast(EmpireCompleteHumanView view, BattleCellRequest q,
            BattleCellResult result, ulong target)
        {
            if (!TryExecuteForecastRequest(view, q, result, target, out var estimate))
                return false;
            try
            {
                // The exact private contact must still belong to this player
                // observation even on the no-estimate path. Never return the
                // earlier offer if a later read invalidated the path or actor.
                var observed=SnapshotSyncHook.PlayerBattle(q.Viewer);
                var latest=observed?.View;
                if (!SamePreviewState(view,latest,q) || latest.Meta.SandboxFrame<result.SandboxFrame ||
                    !BattleObservation.Matches(observed,q,target))
                    return BattleObservation.Rejected("forecast.changed");
                result.SandboxFrame=latest.Meta.SandboxFrame;
                if (!TacticalGuard.SafeAnswer(latest,q,result) || !TacticalGuard.VisibleAttackTarget(latest,q))
                    return BattleObservation.Rejected("forecast.hidden");
                if (estimate!=null && estimate.Matches(view,q,result.Action) && estimate.Matches(latest,q,result.Action))
                    result.Forecast=estimate;
                return TacticalGuard.SafeAnswer(view,q,result) && TacticalGuard.SafeAnswer(latest,q,result);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug("Battle preview unavailable (" + ex.GetType().Name + ").");
                return false;
            }
        }
    }
}
