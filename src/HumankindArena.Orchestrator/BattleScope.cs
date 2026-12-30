using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class BattleScope
{
    // Independently validate the game-side projection against the receiving seat's own map.
    // Failure reasons are strictly static predicate identifiers (zero coords/GUIDs/seats/names).
    private static bool Fail(out string reason, string code)
    {
        reason = code;
        return false;
    }

    internal static bool IsSafe(EmpireCompleteHumanView view, HashSet<int> visible) =>
        IsSafe(view, visible, out _);

    internal static bool IsSafe(EmpireCompleteHumanView view, HashSet<int> visible, out string reason)
    {
        reason = string.Empty;
        var mil = view.Military;
        int me = view.Meta.EmpireIndex;
        int width = view.Meta.WorldWidth;
        if (width <= 0 || me < 0 || mil.ActiveBattles == null || mil.ActiveSieges == null)
            return Fail(out reason, "BattleScope.MissingCore");
        bool Tile(int tile) => tile == -1 || visible.Contains(tile);
        bool Position(int tile, int x, int y) => tile == -1 ? x == -1 && y == -1 :
            tile >= 0 && visible.Contains(tile) && x == tile % width && y == tile / width;
        bool Known(int id) => id == -1 || id >= view.Meta.NumberOfMajorEmpires || DiplomaticViewerRules.KnowsMajor(view.Meta, id);
        bool ValidWildlife(int id, bool? isWildlife) => isWildlife != true ||
            (view.Meta.NumberOfMajorEmpires > 0 && id >= view.Meta.NumberOfMajorEmpires &&
             (view.Diplomacy?.KnownMinorFactions == null ||
              !view.Diplomacy.KnownMinorFactions.Exists(mf => mf != null && mf.MinorEmpireIndex == id)) &&
             (view.Meta.KnownFameStandings == null ||
              !view.Meta.KnownFameStandings.Exists(fs => fs != null && fs.EmpireIndex == id)));
        bool Army(ulong id, int owner) => id == 0 || owner == me ||
            mil.VisibleForeignArmies.Exists(a => a.ArmyGuid == id && a.OwnerEmpireIndex == owner && visible.Contains(a.TileIndex));
        if (mil.OwnArmies.Concat(mil.VisibleForeignArmies).Any(a => a == null || a.NativeBattleIndex.HasValue ||
            a.ViewerBattleSlot is int slot && (slot < 0 || slot >= mil.ActiveBattles.Count)))
            return Fail(out reason, "BattleScope.ArmyBattleSlot");
        var ids = new HashSet<ulong>();
        for (int i = 0; i < mil.ActiveBattles.Count; ++i)
        {
            var b = mil.ActiveBattles[i];
            if (b == null || b.NativeBattleIndex.HasValue || b.ViewerBattleSlot != i)
                return Fail(out reason, "BattleScope.BattleSlot");
            if (b.BattleGuid == 0)
            {
                if (!PublicBattleMarker.IsCurrent(view, b) || !visible.Contains(b.BattleTileIndex))
                    return Fail(out reason, "BattleScope.PublicPin");
                continue;
            }
            if (!ids.Add(b.BattleGuid))
                return Fail(out reason, "BattleScope.DuplicateBattleGuid");
            if (!Position(b.BattleTileIndex, b.BattleColumn, b.BattleRow))
                return Fail(out reason, "BattleScope.BattlePosition");
            if (b.BattleUnits == null || b.BombardPreview != null || !Known(b.AttackerEmpireIndex) ||
                !Known(b.DefenderEmpireIndex) || !Known(b.EmpirePlayingIndex) ||
                !Army(b.AttackerMainArmyGuid, b.AttackerEmpireIndex) ||
                !Army(b.DefenderMainArmyGuid, b.DefenderEmpireIndex))
                return Fail(out reason, "BattleScope.BattleCore");
            if (!ValidWildlife(b.AttackerEmpireIndex, b.AttackerIsWildlife) ||
                !ValidWildlife(b.DefenderEmpireIndex, b.DefenderIsWildlife))
                return Fail(out reason, "BattleScope.WildlifeSpoof");
            if (me != b.AttackerEmpireIndex && (b.AttackerConfirmationReady.HasValue || !string.IsNullOrEmpty(b.AttackerRetreatFailures)) ||
                me != b.DefenderEmpireIndex && (b.DefenderConfirmationReady.HasValue || !string.IsNullOrEmpty(b.DefenderRetreatFailures)))
                return Fail(out reason, "BattleScope.ConfirmationLeak");
            bool Extra(int tile, int x, int y) => tile >= 0 && BattleActionPolicy.IsRoundObservation(b.BattleState) &&
                BattleCellVisibility.Current(b, me) &&
                b.ViewerTurn.BattleSightOnly?.Contains(tile) == true && !visible.Contains(tile) &&
                x == tile % width && y == tile / width;
            foreach (var u in b.BattleUnits)
            {
                if (u == null || u.TileIndex < 0 || !Known(u.EmpireIndex) || !u.IsVisibleToViewer)
                    return Fail(out reason, "BattleScope.BattleUnitInvalid");
                if (!ValidWildlife(u.EmpireIndex, u.IsWildlife))
                    return Fail(out reason, "BattleScope.WildlifeSpoof");
                if (u.OwnBattleUnitGuid is ulong ownId && (ownId == 0 || u.EmpireIndex != me || b.ViewerTurn?.EmpireIndex != me ||
                    b.Report?.Units.Count(x => x.EmpireIndex == me && x.BattleUnitGuid == ownId && x.TileIndex == u.TileIndex) != 1))
                    return Fail(out reason, "BattleScope.BattleUnitOwnGuid");
                if (u.BattleSightOnly)
                {
                    if (!Extra(u.TileIndex, u.Column, u.Row) || u.IsDead || u.State != "Deployed" ||
                        b.Report.Units.Count(x => x.IsVisibleToViewer && !x.IsDead && !x.IsUndeployed &&
                            x.EmpireIndex == u.EmpireIndex && x.TileIndex == u.TileIndex && x.DefinitionName == u.DefinitionName &&
                            x.BattleUnitState == "Deployed") != 1)
                        return Fail(out reason, "BattleScope.BattleUnitSightOnly");
                }
                else if (!Position(u.TileIndex, u.Column, u.Row))
                    return Fail(out reason, "BattleScope.BattleUnitPosition");
                if (u.EmpireIndex != me && b.BattleState is "Deployment" or "DeploymentAcknowledge")
                    return Fail(out reason, "BattleScope.BattleUnitDeployForeign");
            }
            var t = b.ViewerTurn;
            var r = b.Report;
            if (t == null)
            {
                if (r != null || b.Reinforcements.Count != 0)
                    return Fail(out reason, "BattleScope.NullViewerTurnLeak");
                if (me != b.AttackerEmpireIndex && me != b.DefenderEmpireIndex)
                    return Fail(out reason, "BattleScope.NullViewerTurnNonParticipant");
                continue;
            }
            bool allyCandidate = TacticalGuard.AllyReinforcementCandidate(b, me);
            if (!allyCandidate)
            {
                if (t.EmpireIndex != me || t.BattleState != b.BattleState ||
                    t.ViewerRole != (me == b.AttackerEmpireIndex ? "Attacker" : me == b.DefenderEmpireIndex ? "Defender" : "Reinforcement"))
                    return Fail(out reason, "BattleScope.ViewerTurnMismatch");
                if (t.ViewerRole == "Reinforcement" && r?.Units.Any(u => u.EmpireIndex == me) != true &&
                    !(t.OwnContenderVerified == true && t.OwnGroupRole is "Attacker" or "Defender"))
                    return Fail(out reason, "BattleScope.ViewerReinforcementUnverified");
            }
            else if (b.BattleTileIndex < 0 || !visible.Contains(b.BattleTileIndex))
                return Fail(out reason, "BattleScope.AllyCandidatePosition");
            if (!ReserveQueueChecks.Valid(b, me))
                return Fail(out reason, "BattleScope.ReserveQueue");
            if (t.VisibleArenaTiles?.Any(tile => !visible.Contains(tile)) == true ||
                t.VisibleReinforcementEdges?.Any(tile => !visible.Contains(tile) || t.VisibleArenaTiles?.Contains(tile) != true) == true)
                return Fail(out reason, "BattleScope.VisibleArenaTiles");
            if (t.BattleSightOnly == null || t.BattleSightOnly.Count != t.BattleSightOnly.Distinct().Count() ||
                (t.BattleSightOnly.Count > 0 || t.BattleSightCapturePoints != null) &&
                    (!BattleCellVisibility.Current(b, me) || t.BattleSightOnly.Count > b.ArenaSize || t.VisibleArenaTiles == null ||
                    t.BattleSightOnly.Any(x => x < 0 || x >= (long)width * view.Meta.WorldHeight || visible.Contains(x))))
                return Fail(out reason, "BattleScope.BattleSightOnly");
            if (t.ViewerDeploymentTiles?.Any(tile => t.VisibleArenaTiles?.Contains(tile) != true && !t.BattleSightOnly.Contains(tile)) == true)
                return Fail(out reason, "BattleScope.ViewerDeploymentTiles");
            if (t.VisibleFortifications == null || t.VisibleFortifications.Any(w => w == null || !w.Visible(view, b)) ||
                t.VisibleFortifications.Select(w => w.TileIndex).Distinct().Count() != t.VisibleFortifications.Count)
                return Fail(out reason, "BattleScope.VisibleFortifications");
            if (t.VisibleCapturePoints == null || t.VisibleCapturePoints.Any(p => !BattleCellVisibility.SafePoint(view, p) ||
                t.VisibleArenaTiles?.Contains(p.TileIndex) != true || !Position(p.TileIndex, p.Column, p.Row)) ||
                t.VisibleCapturePoints.Select(p => p.TileIndex).Distinct().Count() != t.VisibleCapturePoints.Count)
                return Fail(out reason, "BattleScope.VisibleCapturePoints");
            if (t.BattleSightCapturePoints != null && (t.BattleSightCapturePoints.Any(p =>
                !BattleCellVisibility.BattlePoint(view, b, p) || visible.Contains(p.TileIndex)) ||
                t.BattleSightCapturePoints.Select(p => p.TileIndex).Distinct().Count() != t.BattleSightCapturePoints.Count))
                return Fail(out reason, "BattleScope.BattleSightCapturePoints");
            if (b.Reinforcements.Any(a => !a.OwnCandidate || !a.IsVisibleToViewer || a.EmpireIndex != me ||
                a.DirectJoinFailure != null && (a.CanJoinHere != false || (t.OwnContenderVerified != true && !allyCandidate) ||
                    !visible.Contains(a.TileIndex) || !BattleReinforcementDtoExtensions.PublicJoinRefusal(a.DirectJoinFailure)) ||
                a.PositionJoinFailure != null && (a.PositionJoinAllowed != false || (t.OwnContenderVerified != true && !allyCandidate) ||
                    !visible.Contains(a.TileIndex) || !BattleReinforcementDtoExtensions.PublicJoinRefusal(a.PositionJoinFailure)) ||
                (a.CanJoinAtDestination != null && a.DestinationTileIndex < 0) ||
                !Tile(a.DestinationTileIndex) || !mil.OwnArmies.Exists(army => army.ArmyGuid == a.ArmyGuid && army.TileIndex == a.TileIndex)))
                return Fail(out reason, "BattleScope.Reinforcements");
            if (r == null) continue;
            if (!Tile(r.AttackerTileIndex) || !Tile(r.DefenderTileIndex) || r.SiegeInfoIndex >= 0 || r.BattleActionCount >= 0 ||
                r.AttackerEmpireIndex != b.AttackerEmpireIndex || r.DefenderEmpireIndex != b.DefenderEmpireIndex)
                return Fail(out reason, "BattleScope.ReportHeader");
            if (r.ExternalSupports.Count > 0 && r.SupportRosterAvailable != true ||
                r.ExternalSupports.Any(a => a == null || !a.MatchesRoster(mil, me)) ||
                r.ExternalSupports.Select(a => (a.EntityGuid, a.SupportType)).Distinct().Count() != r.ExternalSupports.Count)
                return Fail(out reason, "BattleScope.ReportSupports");
            foreach (var side in new[] { r.Attacker, r.Defender })
                if (side != null && (!Known(side.LeaderEmpireIndex) || !ValidWildlife(side.LeaderEmpireIndex, side.LeaderIsWildlife) ||
                    !Army(side.ArmyGuid, side.LeaderEmpireIndex) ||
                    side.ThirdPartyReinforcementEmpireIndexes.Any(id => id != me)))
                    return Fail(out reason, "BattleScope.ReportGroup");
            foreach (var u in r.Units)
            {
                if (u == null || !u.IsVisibleToViewer)
                    return Fail(out reason, "BattleScope.ReportUnitInvalid");
                if (!ValidWildlife(u.EmpireIndex, u.IsWildlife))
                    return Fail(out reason, "BattleScope.WildlifeSpoof");
                if (u.EmpireIndex == me) continue;
                if (u.EmpireIndex < 0 || !Known(u.EmpireIndex) || u.ViewerTurn != null || u.UnitGuid != 0 || u.ArmyGuid != 0 ||
                    u.BattleUnitGuid != 0 || u.IsDead || u.IsUndeployed || u.CanAttack.HasValue || u.CanMove.HasValue ||
                    !(Position(u.TileIndex, u.Column, u.Row) || Extra(u.TileIndex, u.Column, u.Row)) || !b.BattleUnits.Exists(a =>
                        a.EmpireIndex == u.EmpireIndex && a.TileIndex == u.TileIndex))
                    return Fail(out reason, "BattleScope.ReportUnitForeign");
            }
        }
        bool VisibleArmy(ulong id) => id != 0 && mil.VisibleForeignArmies.Exists(a => a.ArmyGuid == id &&
            a.OwnerEmpireIndex != me && visible.Contains(a.TileIndex));
        bool PublicBattleSlot(SiegeSummaryDto s)
        {
            // A public join requires both the local slot and a shared live origin.
            if (s.ViewerBattleSlot == null || s.ViewerBattleSlot == -1) return true;
            if (s.ViewerBattleSlot < 0 || s.ViewerBattleSlot >= mil.ActiveBattles.Count) return false;
            var b = mil.ActiveBattles[s.ViewerBattleSlot.Value];
            return (PublicBattleMarker.IsCurrent(view, b) ||
                    (b.ViewerTurn?.ViewerRole == TacticalGuard.ViewerRoleAllyReinforcementCandidate &&
                     TacticalGuard.AllyReinforcementCandidate(b, me))) &&
                b.BattleType == "Siege" && b.BattleTileIndex == s.TileIndex;
        }
        var ownBattleSightTiles = new HashSet<int>();
        foreach (var b in mil.ActiveBattles)
        {
            if (b?.ViewerTurn == null) continue;
            if (b.AttackerEmpireIndex != me && b.DefenderEmpireIndex != me && b.ViewerTurn.OwnContenderVerified != true) continue;
            if (b.ViewerTurn.VisibleArenaTiles != null)
                foreach (int bt in b.ViewerTurn.VisibleArenaTiles) ownBattleSightTiles.Add(bt);
            if (b.ViewerTurn.BattleSightOnly != null)
                foreach (int bt in b.ViewerTurn.BattleSightOnly) ownBattleSightTiles.Add(bt);
        }
        bool InOwnBattleSight(int tile, int x, int y) =>
            tile >= 0 && tile < (long)width * view.Meta.WorldHeight &&
            x == tile % width && y == tile / width && ownBattleSightTiles.Contains(tile);
        bool ValidCoords(int tile, int x, int y) => tile == -1 ? x == -1 && y == -1 :
            tile >= 0 && tile < (long)width * view.Meta.WorldHeight && x == tile % width && y == tile / width;
        foreach (var s in mil.ActiveSieges.Concat(view.Settlements.Where(c => c.ActiveSiege != null).Select(c => c.ActiveSiege)))
        {
            if (s == null || s.NativeBattleIndex.HasValue || !ValidCoords(s.TileIndex, s.Column, s.Row))
                return Fail(out reason, "BattleScope.SiegeInvalid");
            if (s.DefenderEmpireIndex != me && s.BesiegerEmpireIndex != me &&
                !Position(s.TileIndex, s.Column, s.Row) && !InOwnBattleSight(s.TileIndex, s.Column, s.Row))
                return Fail(out reason, "BattleScope.SiegePosition");
            if (s.BesiegerEmpireIndex != me && s.DefenderEmpireIndex != me &&
                (s.TileIndex < 0 || !s.IsVisibleToViewer || s.CanLaunchAssault.HasValue || s.CanLaunchSortie.HasValue ||
                 s.SiegeGuid != 0 || s.BattleGuid != 0 || s.BesiegerArmyGuid != 0 || !PublicBattleSlot(s) ||
                 s.WaitingForBesiegerFirstAction.HasValue || !string.IsNullOrEmpty(s.SiegeEngineFailureFlags) ||
                 !string.IsNullOrEmpty(s.MilitiaDefinitionName) || !string.IsNullOrEmpty(s.MilitiaLocalizedName) ||
                 s.CurrentMilitiaCount.HasValue || s.MilitiaUnitsCount.HasValue || s.SettlementFortification.HasValue ||
                 s.SettlementFortificationExact.HasValue || s.BesiegersCombatStrengthExact.HasValue ||
                 s.DefendersCombatStrengthExact.HasValue ||
                 s.SiegeWorksStock.HasValue || s.SiegeWorksNet.HasValue || s.SiegeWorksMax.HasValue || s.SiegeEnginesCount.HasValue ||
                 s.MilitiaFatigueStock.HasValue || s.MilitiaFatigueNet.HasValue || s.MilitiaFatigueMax.HasValue ||
                 s.MilitiaMaximumSize.HasValue || s.BesiegersCombatStrength.HasValue || s.DefendersCombatStrength.HasValue ||
                 !string.IsNullOrEmpty(s.NextSiegeEngineName) || s.NextSiegeEngineCost.HasValue || s.SpawnedSiegeEngineCount.HasValue ||
                 s.BesiegingArmyGuids == null || s.DefendingArmyGuids == null ||
                 !s.BesiegingArmyGuids.All(VisibleArmy) || !s.DefendingArmyGuids.All(VisibleArmy) ||
                 !string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleThirdPartyVisible, StringComparison.Ordinal)))
                return Fail(out reason, "BattleScope.SiegeThirdPartyLeak");
        }
        return true;
    }
}
