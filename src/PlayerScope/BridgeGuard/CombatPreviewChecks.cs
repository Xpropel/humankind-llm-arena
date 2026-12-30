#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class CombatPreviewChecks
    {
        public const string RetreatKind = "retreat";
        public const string InstantBattleKind = "instant_battle";
        public const string JoinBattleKind = "join_battle";
        public const string SquadronPatrolKind = "squadron_patrol";
        public const string UseAirportKind = "use_airport";
        public const string RansackTargetsKind = "ransack_targets";
        public const string InfiltrationCandidatesKind = "infiltration_candidates";
        public const string InfiltrationEffectsKind = "infiltration_effects";
        public const string StealthRegenKind = "stealth_regen";
        public const string TerritoryStealthKind = "territory_stealth";
        public const string CutForestKind = "cut_forest";
        public const string AntiAirKind = "anti_air";
        public const string RansackTradeNodeKind = "ransack_trade_node";
        public const string StealTargetKind = "steal_target";
        public const string LeechTargetsKind = "leech_targets";
        public const string StealingTradeKind = "stealing_trade";
        public const string ManipulatedStatusKind = "manipulated_status";
        public const string TerritoryStealthBreakdownKind = "territory_stealth_breakdown";
        public const string NuclearReadinessKind = "nuclear_readiness";

        public static bool IsKnownKind(string kind)
        {
            if (string.IsNullOrEmpty(kind)) return false;
            switch (kind)
            {
                case RetreatKind:
                case InstantBattleKind:
                case JoinBattleKind:
                case SquadronPatrolKind:
                case UseAirportKind:
                case RansackTargetsKind:
                case InfiltrationCandidatesKind:
                case InfiltrationEffectsKind:
                case StealthRegenKind:
                case TerritoryStealthKind:
                case CutForestKind:
                case AntiAirKind:
                case RansackTradeNodeKind:
                case StealTargetKind:
                case LeechTargetsKind:
                case StealingTradeKind:
                case ManipulatedStatusKind:
                case TerritoryStealthBreakdownKind:
                case NuclearReadinessKind:
                    return true;
                default:
                    return false;
            }
        }

        public static bool ValidRequest(NativeCombatQueryRequest q) =>
            q != null &&
            q.Viewer >= 0 &&
            !string.IsNullOrEmpty(q.GameId) &&
            !string.IsNullOrEmpty(q.LoadId) &&
            q.Turn >= 0 &&
            IsKnownKind(q.Kind);

        public static bool MatchesView(EmpireCompleteHumanView view, NativeCombatQueryRequest q)
        {
            var meta = view?.Meta;
            return meta != null &&
                ValidRequest(q) &&
                meta.EmpireIndex == q.Viewer &&
                meta.Turn == q.Turn &&
                meta.GameId == q.GameId &&
                meta.LoadId == q.LoadId;
        }

        public static bool SameRequest(NativeCombatQueryRequest a, NativeCombatQueryRequest b) =>
            a != null && b != null &&
            a.Viewer == b.Viewer &&
            a.GameId == b.GameId &&
            a.LoadId == b.LoadId &&
            a.Turn == b.Turn &&
            a.Kind == b.Kind &&
            a.BattleGuid == b.BattleGuid &&
            a.ArmyGuid == b.ArmyGuid &&
            a.SquadronGuid == b.SquadronGuid &&
            a.UnitGuid == b.UnitGuid &&
            a.TerritoryIndex == b.TerritoryIndex &&
            a.TileIndex == b.TileIndex &&
            a.DepartureTileIndex == b.DepartureTileIndex &&
            a.ArrivalTileIndex == b.ArrivalTileIndex &&
            a.BattleType == b.BattleType &&
            a.InfiltrationInfoIndex == b.InfiltrationInfoIndex &&
            a.InfiltrationType == b.InfiltrationType &&
            a.EmpireIndex == b.EmpireIndex &&
            a.StealingTradeInfoIndex == b.StealingTradeInfoIndex &&
            a.SettlementGuid == b.SettlementGuid;

        public static bool OwnsArmy(EmpireCompleteHumanView view, ulong armyGuid) =>
            FieldIdentity.Army(view, armyGuid) != null;

        public static bool OwnsSquadron(EmpireCompleteHumanView view, ulong squadronGuid) =>
            FieldIdentity.Squadron(view, squadronGuid) != null;

        public static bool OwnsUnitInArmy(EmpireCompleteHumanView view, ulong armyGuid, ulong unitGuid)
        {
            if (unitGuid == 0UL) return false;
            var army = FieldIdentity.Army(view, armyGuid);
            return army?.Units != null && army.Units.Count(u => u != null && u.UnitGuid == unitGuid) == 1;
        }

        public static bool OwnsUnit(EmpireCompleteHumanView view, ulong unitGuid)
        {
            if (unitGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military == null)
                return false;
            int me = view.Meta.EmpireIndex;
            if (view.Military.OwnArmies != null)
            {
                for (int i = 0; i < view.Military.OwnArmies.Count; i++)
                {
                    var army = view.Military.OwnArmies[i];
                    if (army == null || army.OwnerEmpireIndex != me || army.Units == null) continue;
                    for (int u = 0; u < army.Units.Count; u++)
                    {
                        var unit = army.Units[u];
                        if (unit != null && unit.UnitGuid == unitGuid) return true;
                    }
                }
            }
            if (view.Military.OwnSquadrons != null)
            {
                for (int i = 0; i < view.Military.OwnSquadrons.Count; i++)
                {
                    var sq = view.Military.OwnSquadrons[i];
                    if (sq == null || sq.OwnerEmpireIndex != me || sq.Units == null) continue;
                    for (int u = 0; u < sq.Units.Count; u++)
                    {
                        var unit = sq.Units[u];
                        if (unit != null && unit.UnitGuid == unitGuid) return true;
                    }
                }
            }
            if (view.Military.ActiveBattles != null)
            {
                for (int i = 0; i < view.Military.ActiveBattles.Count; i++)
                {
                    var b = view.Military.ActiveBattles[i];
                    if (b == null || !TacticalGuard.Participant(b, me) || b.Report?.Units == null) continue;
                    for (int u = 0; u < b.Report.Units.Count; u++)
                    {
                        var row = b.Report.Units[u];
                        if (row != null && row.EmpireIndex == me &&
                            (row.UnitGuid == unitGuid || row.BattleUnitGuid == unitGuid))
                            return true;
                    }
                }
            }
            return false;
        }

        public static bool OwnsSettlement(EmpireCompleteHumanView view, ulong settlementGuid) =>
            settlementGuid != 0UL && view?.Settlements != null &&
            view.Settlements.Count(s => s != null && s.SettlementGuid == settlementGuid) == 1;

        public static bool OwnArmyAtTile(EmpireCompleteHumanView view, int tileIndex)
        {
            if (tileIndex < 0 || view?.Meta == null || view.Meta.EmpireIndex < 0 ||
                view.Military?.OwnArmies == null)
                return false;
            int me = view.Meta.EmpireIndex;
            for (int i = 0; i < view.Military.OwnArmies.Count; i++)
            {
                var a = view.Military.OwnArmies[i];
                if (a != null && a.OwnerEmpireIndex == me && a.TileIndex == tileIndex)
                    return true;
            }
            return false;
        }

        public static bool IsClaimedUnmetTerritory(EmpireCompleteHumanView view, int territoryIndex)
        {
            if (territoryIndex < 0 || view?.Map?.ExploredTerritories == null)
                return false;
            for (int i = 0; i < view.Map.ExploredTerritories.Count; i++)
            {
                var t = view.Map.ExploredTerritories[i];
                if (t != null && t.TerritoryIndex == territoryIndex)
                    return t.Claimed == true && !t.OwnerEmpireIndex.HasValue;
            }
            return false;
        }

        private static bool IsParticipantSiege(EmpireCompleteHumanView view, SiegeSummaryDto s)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || s == null)
                return false;
            int me = view.Meta.EmpireIndex;
            return s.BesiegerEmpireIndex == me || s.DefenderEmpireIndex == me;
        }

        private static bool SiegeVisibleToViewer(EmpireCompleteHumanView view, SiegeSummaryDto s) =>
            s != null && (s.IsVisibleToViewer || IsParticipantSiege(view, s));

        public static bool VisibleSiege(EmpireCompleteHumanView view, ulong siegeGuid) =>
            siegeGuid != 0UL && view?.Military?.ActiveSieges != null &&
            view.Military.ActiveSieges.Count(s => s != null && s.SiegeGuid == siegeGuid && SiegeVisibleToViewer(view, s)) == 1;

        public static bool ParticipatesInBattle(EmpireCompleteHumanView view, ulong battleGuid)
        {
            if (battleGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0) return false;
            var battle = TacticalGuard.Find(view, battleGuid);
            return battle != null && !battle.IsFinished && TacticalGuard.Participant(battle, view.Meta.EmpireIndex);
        }

        // BattleInstantResultAsyncOperation.Start takes the current siege state.
        // An optional selector may only assert the same mode, never choose a hypothetical one.
        public static string InstantMode(EmpireCompleteHumanView view, ulong id)
        {
            if (!CanInstantResolveBattle(view,id) || view.Military.ActiveSieges==null) return null;
            var rows=view.Military.ActiveSieges.Where(s=>s!=null && s.BattleGuid==id).Take(2).ToArray();
            if (rows.Length==0)
            {
                var battle=TacticalGuard.Find(view,id);
                return battle?.BattleType=="Siege" ? null : "Normal";
            }
            if (rows.Length!=1 || !SiegeVisibleToViewer(view, rows[0])) return null;
            switch(rows[0].SiegeState)
            {
                case "Sortie": return "PlannedSortie";
                case "Assault": return "PlannedAssault";
                case "WaitTurn": case "None": return "Normal";
                default: return null;
            }
        }

        public static bool CanInstantResolveBattle(EmpireCompleteHumanView view, ulong battleGuid)
        {
            if (battleGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0) return false;
            int me = view.Meta.EmpireIndex;
            var battle = TacticalGuard.Find(view, battleGuid);
            if (battle == null || battle.IsFinished || !TacticalGuard.Participant(battle, me))
                return false;
            if (battle.BattleState!=BattlePhase.StateConfirmation ||
                (battle.ViewerTurn!=null && (battle.ViewerTurn.EmpireIndex!=me ||
                 battle.ViewerTurn.BattleState!=BattlePhase.StateConfirmation)))return false;
            if (battle.ViewerTurn?.RequireManualBattles == true)
                return false;
            if (battle.CanHumanInstantResolve != true)
                return false;
            if (battle.Report?.CanHumanInstantResolve == false)
                return false;
            if (battle.Report?.Units != null)
            {
                for (int i = 0; i < battle.Report.Units.Count; i++)
                {
                    var u = battle.Report.Units[i];
                    if (u != null && u.EmpireIndex >= 0 && u.EmpireIndex != me && !u.IsDead && !u.IsVisibleToViewer)
                        return false;
                }
            }
            return true;
        }

        public static bool VisibleBattle(EmpireCompleteHumanView view, ulong battleGuid)
        {
            if (battleGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0) return false;
            var battle = TacticalGuard.Find(view, battleGuid);
            if (battle != null && !battle.IsFinished) return true;
            return view.Military?.ActiveSieges != null &&
                view.Military.ActiveSieges.Exists(s => s != null && s.BattleGuid == battleGuid && SiegeVisibleToViewer(view, s));
        }

        public static bool ExploredTerritory(EmpireCompleteHumanView view, int territoryIndex) =>
            territoryIndex >= 0 && view?.Map?.ExploredTerritories != null &&
            view.Map.ExploredTerritories.Count(t => t != null && t.TerritoryIndex == territoryIndex) == 1;

        public static bool VisibleTile(EmpireCompleteHumanView view, int tileIndex) =>
            FieldIdentity.Visible(view, tileIndex) != null;

        private static bool IsArmyDecoyInfiltration(string infiltrationType) =>
            string.Equals(infiltrationType, "ArmyDecoy", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(infiltrationType, "army_decoy", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(infiltrationType, "create_army_decoy", StringComparison.OrdinalIgnoreCase);

        private static bool IsArmyTargetInfiltration(string infiltrationType) =>
            string.Equals(infiltrationType, "TrackArmy", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(infiltrationType, "DisorganizeArmy", StringComparison.OrdinalIgnoreCase);

        public static bool HasFlagToken(string failureFlags, string token)
        {
            if (string.IsNullOrEmpty(failureFlags) || string.IsNullOrEmpty(token))
                return false;
            string[] parts = failureFlags.Split(new[] { ',', '|' });
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i].Trim(), token, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static bool CanExplainJoinBattleOccupiedPosition(EmpireCompleteHumanView view, int tileIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || !VisibleTile(view, tileIndex))
                return false;
            int me = view.Meta.EmpireIndex;
            if (view.Military?.OwnArmies != null)
            {
                for (int i = 0; i < view.Military.OwnArmies.Count; i++)
                {
                    var a = view.Military.OwnArmies[i];
                    if (a != null && a.OwnerEmpireIndex == me && a.TileIndex == tileIndex)
                        return true;
                }
            }
            if (VisibleForeignArmyAtTile(view, tileIndex))
                return true;
            if (view.LateWarTelemetry?.DistrictCombatDetails != null)
            {
                for (int i = 0; i < view.LateWarTelemetry.DistrictCombatDetails.Count; i++)
                {
                    var d = view.LateWarTelemetry.DistrictCombatDetails[i];
                    if (d != null && d.TileIndex == tileIndex &&
                        ((d.FortificationBonusExact.HasValue && d.FortificationBonusExact.Value > 0m) ||
                         !string.IsNullOrEmpty(d.FortificationBonusDisplay)))
                        return true;
                }
            }
            if (view.Settlements != null)
            {
                for (int i = 0; i < view.Settlements.Count; i++)
                {
                    var s = view.Settlements[i];
                    if (s != null && s.TileIndex == tileIndex && s.Fortification.HasValue && s.Fortification.Value > 0f)
                        return true;
                }
            }
            return false;
        }

        public static bool VisibleForeignArmyAtTile(EmpireCompleteHumanView view, int tileIndex)
        {
            if (FieldIdentity.VisibleForeignArmy(view, tileIndex) != null)
                return true;
            // On 0.6.20+ views, require full HexTileCompleteState.VisibleArmyGuid + VisibleForeignArmies agreement.
            if (CurrentStealthLayer(view))
                return false;
            var cell = FieldIdentity.Visible(view, tileIndex);
            if (cell == null || cell.VisibleArmyGuid != 0UL || view?.Meta == null ||
                view.Meta.EmpireIndex < 0 || view.Military?.VisibleForeignArmies == null)
                return false;
            int me = view.Meta.EmpireIndex;
            int count = 0;
            for (int i = 0; i < view.Military.VisibleForeignArmies.Count; i++)
            {
                var army = view.Military.VisibleForeignArmies[i];
                if (army != null && army.ArmyGuid != 0UL && army.TileIndex == tileIndex &&
                    army.OwnerEmpireIndex >= 0 && army.OwnerEmpireIndex != me)
                {
                    count++;
                    if (count > 1) return false;
                }
            }
            return count == 1;
        }

        public static bool ExploredTile(EmpireCompleteHumanView view, int tileIndex)
        {
            if (view?.Map?.HexTilesIncluded != true || view.Meta == null || tileIndex < 0 ||
                view.Meta.WorldWidth <= 0 || tileIndex >= (long)view.Meta.WorldWidth * view.Meta.WorldHeight ||
                view.Map.ExploredHexTiles == null)
                return false;
            var hex = view.Map.ExploredHexTiles.FirstOrDefault(h => h != null && h.TileIndex == tileIndex);
            return hex != null &&
                hex.Column == tileIndex % view.Meta.WorldWidth &&
                hex.Row == tileIndex / view.Meta.WorldWidth;
        }

        public static bool OwnAirportTile(EmpireCompleteHumanView view, int tileIndex) =>
            tileIndex >= 0 && view?.Military?.AirportTileIndices != null &&
            view.Military.AirportTileIndices.Contains(tileIndex);

        public static bool CanInspectAirportTile(EmpireCompleteHumanView view, int tileIndex) =>
            VisibleTile(view, tileIndex) || (ExploredTile(view, tileIndex) && OwnAirportTile(view, tileIndex));

        public static bool KnowsEmpire(EmpireCompleteHumanView view, int empireIndex) =>
            view?.Meta != null && DiplomaticViewerRules.KnowsMajor(view.Meta, empireIndex);

        public static bool KnowsAnyEmpire(EmpireCompleteHumanView view, int empireIndex) =>
            PreviewVisibility.KnownCaptureOwner(view, empireIndex);

        public static bool HasActiveInfiltration(
            EmpireCompleteHumanView view, ulong armyGuid, int tileIndex, string infiltrationType)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || armyGuid == 0UL || tileIndex < 0 ||
                string.IsNullOrEmpty(infiltrationType) || view.Military?.ActiveInfiltrations == null)
                return false;
            int me = view.Meta.EmpireIndex;
            return view.Military.ActiveInfiltrations.Exists(inf => inf != null &&
                inf.ArmyEmpireIndex == me &&
                inf.ArmyGuid == armyGuid &&
                inf.TileIndex == tileIndex &&
                inf.InfiltrationType == infiltrationType);
        }

        public static bool HasActiveInfiltrationForArmy(EmpireCompleteHumanView view, ulong armyGuid)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || armyGuid == 0UL ||
                view.Military?.ActiveInfiltrations == null)
                return false;
            int me = view.Meta.EmpireIndex;
            int matches = 0;
            for (int i = 0; i < view.Military.ActiveInfiltrations.Count; i++)
            {
                var inf = view.Military.ActiveInfiltrations[i];
                if (inf == null || inf.ArmyEmpireIndex != me || inf.ArmyGuid != armyGuid)
                    continue;
                if (inf.TileIndex < 0 || string.IsNullOrEmpty(inf.InfiltrationType) ||
                    string.Equals(inf.InfiltrationType, "None", StringComparison.OrdinalIgnoreCase))
                    return false;
                matches++;
            }
            return matches == 1;
        }

        private static int CountPopulatedPayloads(NativeCombatQueryResponse resp)
        {
            int count = 0;
            if (resp.Retreat != null) count++;
            if (resp.InstantBattle != null) count++;
            if (resp.JoinBattle != null) count++;
            if (resp.SquadronPatrol != null) count++;
            if (resp.UseAirport != null) count++;
            if (resp.RansackTargets != null) count++;
            if (resp.InfiltrationCandidates != null) count++;
            if (resp.InfiltrationEffects != null) count++;
            if (resp.StealthRegen != null) count++;
            if (resp.TerritoryStealth != null) count++;
            if (resp.CutForest != null) count++;
            if (resp.AntiAir != null) count++;
            if (resp.RansackTradeNode != null) count++;
            if (resp.StealTarget != null) count++;
            if (resp.LeechTargets != null) count++;
            if (resp.StealingTrade != null) count++;
            if (resp.ManipulatedStatus != null) count++;
            if (resp.TerritoryStealthBreakdown != null) count++;
            if (resp.NuclearReadiness != null) count++;
            return count;
        }

        private static bool SafeSimplifiedUnits(
            List<UnitSimplifiedPreviewDto> units, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
        {
            if (units == null) return false;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null) return false;
                if (u.UnitGuid.HasValue &&
                    (u.UnitGuid.Value == 0UL || !OwnsUnit(before, u.UnitGuid.Value) || !OwnsUnit(after, u.UnitGuid.Value)))
                    return false;
            }
            return true;
        }

        public static bool SafeResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeCombatQueryRequest q,
            NativeCombatQueryResponse resp)
        {
            if (!MatchesView(before, q) || !MatchesView(after, q) || resp == null || !SameRequest(q, resp.Selection))
                return false;
            if (after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return false;
            if (!resp.Succeeded)
            {
                if (CountPopulatedPayloads(resp) != 0) return false;
                return !resp.SandboxFrame.HasValue || resp.SandboxFrame.Value >= before.Meta.SandboxFrame;
            }

            if (!resp.SandboxFrame.HasValue || resp.SandboxFrame.Value < before.Meta.SandboxFrame ||
                (!ReferenceEquals(before, after) && resp.SandboxFrame.Value > after.Meta.SandboxFrame))
                return false;
            if (CountPopulatedPayloads(resp) != 1)
                return false;

            switch (q.Kind)
            {
                case RetreatKind:
                {
                    var p = resp.Retreat;
                    return p != null &&
                        q.BattleGuid.HasValue && p.BattleGuid == q.BattleGuid.Value &&
                        ParticipatesInBattle(before, p.BattleGuid) && ParticipatesInBattle(after, p.BattleGuid) &&
                        BattleViewerProjection.SameRetreatWindow(TacticalGuard.Find(before,p.BattleGuid),
                            TacticalGuard.Find(after,p.BattleGuid),q.Viewer) &&
                        (p.FailureFlags != null || !p.CanRetreat.HasValue);
                }

                case InstantBattleKind:
                {
                    var p = resp.InstantBattle;
                    if (p == null || !q.BattleGuid.HasValue || p.BattleGuid != q.BattleGuid.Value ||
                        string.IsNullOrEmpty(p.BattleType) || p.BattleType!=q.BattleType ||
                        p.BattleType!=InstantMode(before,p.BattleGuid) || p.BattleType!=InstantMode(after,p.BattleGuid))
                        return false;
                    if (p.RequestSuccess != true)
                        return p.Winner == null && !p.TotalFortificationDamageExact.HasValue &&
                            p.AttackerUnits == null && p.DefenderUnits == null;
                    return SafeSimplifiedUnits(p.AttackerUnits, before, after) &&
                        SafeSimplifiedUnits(p.DefenderUnits, before, after);
                }

                case JoinBattleKind:
                {
                    var p = resp.JoinBattle;
                    if (p == null ||
                        !q.BattleGuid.HasValue || p.BattleGuid != q.BattleGuid.Value ||
                        !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.TileIndex.HasValue || p.TargetTileIndex != q.TileIndex.Value ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !VisibleBattle(before, p.BattleGuid) || !VisibleBattle(after, p.BattleGuid) ||
                        !ExploredTile(before, p.TargetTileIndex) || !ExploredTile(after, p.TargetTileIndex) ||
                        !VisibleTile(before, p.TargetTileIndex) || !VisibleTile(after, p.TargetTileIndex) ||
                        (p.FailureFlags == null && p.CanJoin.HasValue))
                        return false;
                    if (HasFlagToken(p.FailureFlags, "OccupiedPosition") &&
                        (!CanExplainJoinBattleOccupiedPosition(before, p.TargetTileIndex) ||
                         !CanExplainJoinBattleOccupiedPosition(after, p.TargetTileIndex)))
                        return false;
                    return true;
                }

                case SquadronPatrolKind:
                {
                    var p = resp.SquadronPatrol;
                    if (p == null || !q.SquadronGuid.HasValue || p.SquadronGuid != q.SquadronGuid.Value ||
                        p.Units == null || !OwnsSquadron(before, p.SquadronGuid) || !OwnsSquadron(after, p.SquadronGuid))
                        return false;
                    var sq = FieldIdentity.Squadron(after, p.SquadronGuid);
                    if (sq?.Units == null) return false;
                    var seen = new HashSet<ulong>();
                    for (int i = 0; i < p.Units.Count; i++)
                    {
                        var u = p.Units[i];
                        if (u == null || u.UnitGuid == 0UL || !seen.Add(u.UnitGuid)) return false;
                        if (!sq.Units.Exists(x => x != null && x.UnitGuid == u.UnitGuid)) return false;
                        if (u.FailureFlags == null && u.CanPatrol.HasValue) return false;
                    }
                    return true;
                }

                case UseAirportKind:
                {
                    var p = resp.UseAirport;
                    if (p == null ||
                        !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.DepartureTileIndex.HasValue || p.DepartureTileIndex != q.DepartureTileIndex.Value ||
                        !q.ArrivalTileIndex.HasValue || p.ArrivalTileIndex != q.ArrivalTileIndex.Value ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !CanInspectAirportTile(before, p.DepartureTileIndex) || !CanInspectAirportTile(after, p.DepartureTileIndex) ||
                        !CanInspectAirportTile(before, p.ArrivalTileIndex) || !CanInspectAirportTile(after, p.ArrivalTileIndex) ||
                        (p.IsArrivalAirport == false && p.ArrivalFailureFlags != null) ||
                        (p.DepartureFailureFlags == null && p.CanUse.HasValue) ||
                        (p.IsArrivalAirport == true && p.ArrivalFailureFlags == null && p.CanUse.HasValue))
                        return false;
                    if (p.IsArrivalAirport == true &&
                        (!VisibleTile(before, p.ArrivalTileIndex) || !VisibleTile(after, p.ArrivalTileIndex)))
                    {
                        if (HasFlagToken(p.ArrivalFailureFlags, "ForeignArmyOnTop") ||
                            HasFlagToken(p.ArrivalFailureFlags, "BattleOnTop"))
                            return false;
                        bool ownArmyOnArrival = OwnArmyAtTile(before, p.ArrivalTileIndex) &&
                            OwnArmyAtTile(after, p.ArrivalTileIndex);
                        if (!ownArmyOnArrival &&
                            (HasFlagToken(p.ArrivalFailureFlags, "ArmyOnTopIsFull") ||
                             HasFlagToken(p.ArrivalFailureFlags, "IncompatibleArmyOnTop")))
                            return false;
                    }
                    return true;
                }

                case RansackTargetsKind:
                {
                    var p = resp.RansackTargets;
                    if (p == null || !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.TerritoryIndex.HasValue || p.TerritoryIndex != q.TerritoryIndex.Value ||
                        p.Targets == null ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !ExploredTerritory(before, p.TerritoryIndex) || !ExploredTerritory(after, p.TerritoryIndex))
                        return false;
                    for (int i = 0; i < p.Targets.Count; i++)
                    {
                        var t = p.Targets[i];
                        if (t == null || !VisibleTile(before, t.TileIndex) || !VisibleTile(after, t.TileIndex))
                            return false;
                        if (t.TargetEmpireIndex.HasValue &&
                            (!KnowsAnyEmpire(before, t.TargetEmpireIndex.Value) || !KnowsAnyEmpire(after, t.TargetEmpireIndex.Value)))
                            return false;
                        if (!t.TargetEmpireIndex.HasValue &&
                            (SupportsBridgeVersion(before, 0, 6, 20) || SupportsBridgeVersion(after, 0, 6, 20)))
                        {
                            if ((t.DiplomaticMoralGainForInitiatorExact.HasValue && t.DiplomaticMoralGainForInitiatorExact.Value != 0m) ||
                                (t.DiplomaticMoralGainForTargetExact.HasValue && t.DiplomaticMoralGainForTargetExact.Value != 0m))
                                return false;
                            if (IsClaimedUnmetTerritory(before, p.TerritoryIndex) || IsClaimedUnmetTerritory(after, p.TerritoryIndex))
                            {
                                if (t.DiplomaticMoralGainForInitiatorExact.HasValue || t.DiplomaticMoralGainForTargetExact.HasValue)
                                    return false;
                            }
                        }
                        if (t.PopulationReward?.DestinationSettlementGuid is ulong destGuid && !OwnsSettlement(after, destGuid))
                            return false;
                    }
                    return true;
                }

                case InfiltrationCandidatesKind:
                {
                    var p = resp.InfiltrationCandidates;
                    if (p == null || !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.TerritoryIndex.HasValue || p.TargetTerritoryIndex != q.TerritoryIndex.Value ||
                        p.Actions == null ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !ExploredTerritory(before, p.TargetTerritoryIndex) || !ExploredTerritory(after, p.TargetTerritoryIndex))
                        return false;
                    for (int i = 0; i < p.Actions.Count; i++)
                    {
                        var action = p.Actions[i];
                        if (action == null || string.IsNullOrEmpty(action.ActionType) || action.CandidateTiles == null)
                            return false;
                        // Native GetArmyDecoyFailureFlags inspects all 6 neighbors without FoW/stealth checks;
                        // fail closed if any ArmyDecoy candidate tile ever appears.
                        if (IsArmyDecoyInfiltration(action.ActionType) && action.CandidateTiles.Count > 0)
                            return false;
                        bool requiresForeignArmy = IsArmyTargetInfiltration(action.ActionType);
                        for (int j = 0; j < action.CandidateTiles.Count; j++)
                        {
                            var tile = action.CandidateTiles[j];
                            if (tile == null || !VisibleTile(before, tile.TileIndex) || !VisibleTile(after, tile.TileIndex))
                                return false;
                            if (requiresForeignArmy &&
                                (!VisibleForeignArmyAtTile(before, tile.TileIndex) ||
                                 !VisibleForeignArmyAtTile(after, tile.TileIndex)))
                                return false;
                        }
                    }
                    return true;
                }

                case InfiltrationEffectsKind:
                {
                    var p = resp.InfiltrationEffects;
                    if (p == null) return false;
                    if (q.InfiltrationInfoIndex.HasValue)
                    {
                        return !q.ArmyGuid.HasValue && !q.TileIndex.HasValue &&
                            string.IsNullOrEmpty(q.InfiltrationType) &&
                            p.InfiltrationInfoIndex.HasValue &&
                            p.InfiltrationInfoIndex.Value >= 0 &&
                            p.InfiltrationInfoIndex.Value == q.InfiltrationInfoIndex.Value &&
                            p.ArmyGuid.HasValue && p.TileIndex.HasValue &&
                            (!p.UnitGuid.HasValue || OwnsUnit(after, p.UnitGuid.Value)) &&
                            HasActiveInfiltration(before, p.ArmyGuid.Value, p.TileIndex.Value, p.InfiltrationType) &&
                            HasActiveInfiltration(after, p.ArmyGuid.Value, p.TileIndex.Value, p.InfiltrationType);
                    }
                    if (q.ArmyGuid.HasValue && !q.TileIndex.HasValue && string.IsNullOrEmpty(q.InfiltrationType))
                    {
                        return !p.InfiltrationInfoIndex.HasValue &&
                            q.ArmyGuid.Value != 0UL &&
                            p.ArmyGuid == q.ArmyGuid.Value &&
                            p.TileIndex.HasValue &&
                            !string.IsNullOrEmpty(p.InfiltrationType) &&
                            (!p.UnitGuid.HasValue || OwnsUnit(after, p.UnitGuid.Value)) &&
                            HasActiveInfiltration(before, p.ArmyGuid.Value, p.TileIndex.Value, p.InfiltrationType) &&
                            HasActiveInfiltration(after, p.ArmyGuid.Value, p.TileIndex.Value, p.InfiltrationType);
                    }
                    bool requiresForeignArmy = IsArmyTargetInfiltration(p.InfiltrationType);
                    return !p.InfiltrationInfoIndex.HasValue &&
                        q.ArmyGuid.HasValue && p.ArmyGuid == q.ArmyGuid.Value &&
                        p.UnitGuid == q.UnitGuid &&
                        q.TileIndex.HasValue && p.TileIndex == q.TileIndex.Value &&
                        !string.IsNullOrEmpty(p.InfiltrationType) &&
                        p.InfiltrationType == q.InfiltrationType &&
                        OwnsArmy(before, p.ArmyGuid.Value) && OwnsArmy(after, p.ArmyGuid.Value) &&
                        (!p.UnitGuid.HasValue || (OwnsUnitInArmy(before, p.ArmyGuid.Value, p.UnitGuid.Value) &&
                            OwnsUnitInArmy(after, p.ArmyGuid.Value, p.UnitGuid.Value))) &&
                        VisibleTile(before, p.TileIndex.Value) && VisibleTile(after, p.TileIndex.Value) &&
                        (!requiresForeignArmy ||
                            (VisibleForeignArmyAtTile(before, p.TileIndex.Value) &&
                             VisibleForeignArmyAtTile(after, p.TileIndex.Value)));
                }

                case StealthRegenKind:
                {
                    var p = resp.StealthRegen;
                    if (p == null || p.Lines == null) return false;
                    bool hasArmy = q.ArmyGuid.HasValue && q.ArmyGuid.Value != 0UL;
                    bool hasSquadron = q.SquadronGuid.HasValue && q.SquadronGuid.Value != 0UL;
                    if (hasArmy == hasSquadron) return false;
                    if (hasArmy)
                    {
                        if (p.ArmyGuid != q.ArmyGuid.Value || p.SquadronGuid.HasValue ||
                            !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid))
                            return false;
                    }
                    else
                    {
                        if (p.ArmyGuid != 0UL || p.SquadronGuid != q.SquadronGuid.Value ||
                            !OwnsSquadron(before, p.SquadronGuid.Value) || !OwnsSquadron(after, p.SquadronGuid.Value))
                            return false;
                    }
                    for (int i = 0; i < p.Lines.Count; i++)
                    {
                        if (p.Lines[i] == null) return false;
                    }
                    return true;
                }

                case TerritoryStealthKind:
                {
                    var p = resp.TerritoryStealth;
                    if (p == null || !q.TerritoryIndex.HasValue || p.TerritoryIndex != q.TerritoryIndex.Value ||
                        p.KnownEmpireDetections == null ||
                        !ExploredTerritory(before, p.TerritoryIndex) || !ExploredTerritory(after, p.TerritoryIndex))
                        return false;
                    if (!SameStealthPin(before,after,p))return false;
                    if (p.HostileDetectionKnownEmpireIndex.HasValue &&
                        (!KnowsEmpire(before, p.HostileDetectionKnownEmpireIndex.Value) ||
                         !KnowsEmpire(after, p.HostileDetectionKnownEmpireIndex.Value)))
                        return false;
                    var seen = new HashSet<int>();
                    for (int i = 0; i < p.KnownEmpireDetections.Count; i++)
                    {
                        var row = p.KnownEmpireDetections[i];
                        if (row == null || !seen.Add(row.EmpireIndex) ||
                            !KnowsEmpire(before, row.EmpireIndex) || !KnowsEmpire(after, row.EmpireIndex))
                            return false;
                    }
                    return true;
                }

                case CutForestKind:
                {
                    var p = resp.CutForest;
                    if (p == null || !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        p.Targets == null || !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid))
                        return false;
                    for (int i = 0; i < p.Targets.Count; i++)
                    {
                        var t = p.Targets[i];
                        if (t == null || !VisibleTile(before, t.TileIndex) || !VisibleTile(after, t.TileIndex))
                            return false;
                        if (t.FailureFlags == null && t.CanCut.HasValue) return false;
                        if (t.CanCut != true &&
                            (t.Duration.HasValue || t.ProductionGainExact.HasValue || t.RecipientSettlementGuid.HasValue ||
                             t.SiegePointNetExact.HasValue || t.RecipientSiegeGuid.HasValue || t.PollutionGainExact.HasValue ||
                             t.DestinationTerrainType != null))
                            return false;
                        if (t.RecipientSettlementGuid.HasValue && !OwnsSettlement(after, t.RecipientSettlementGuid.Value))
                            return false;
                        if (t.RecipientSiegeGuid.HasValue && !VisibleSiege(after, t.RecipientSiegeGuid.Value))
                            return false;
                    }
                    return true;
                }

                case AntiAirKind:
                case RansackTradeNodeKind:
                case StealTargetKind:
                case LeechTargetsKind:
                case StealingTradeKind:
                case ManipulatedStatusKind:
                case TerritoryStealthBreakdownKind:
                case NuclearReadinessKind:
                    return SafeExtendedResponse(before, after, q, resp);

                default:
                    return false;
            }
        }
    }
}
