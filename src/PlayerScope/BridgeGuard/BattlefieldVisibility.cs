#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Final projection on a single full seat snapshot. The battle report is historical, but its
    /// secondary references (start tiles, list indices, parent armies) must not reveal hidden entities.
    /// Invoke once after map, combat and siege joins, never against shared engine state.
    /// </summary>
    public static class BattlefieldVisibility
    {
        public static void Project(EmpireCompleteHumanView view)
        {
            if (view == null) return;
            void Unavailable(string section)
            {
                if (view.UnavailableSections != null && !view.UnavailableSections.Contains(section))
                    view.UnavailableSections.Add(section);
            }
            // Archived or partially captured snapshots can carry null containers.
            // Preserve that unknown state and stop before projection invents an
            // empty collection or throws while attempting to redact it.
            if (view.Meta == null) { Unavailable("Domain1.Meta"); return; }
            if (view.Map == null || view.Map.ExploredHexTiles == null) { Unavailable("Domain8.Map"); return; }
            if (view.Settlements == null) { Unavailable("Domain4.Settlements"); return; }
            if (view.Military == null) { Unavailable("Domain9.Military"); return; }
            if (view.Military.OwnArmies == null || view.Military.VisibleForeignArmies == null ||
                view.Military.OwnStrikeReports == null || view.Military.ActiveInfiltrations == null ||
                view.Military.ActiveTradeThefts == null || view.Military.CompletedRansacks == null ||
                view.Military.ActiveRansacks == null || view.Military.ActiveNuclearStrikes == null ||
                view.Military.ActiveBattles == null || view.Military.ActiveSieges == null)
            { Unavailable("Domain9.Military"); return; }
            var m = view.Meta;
            var military = view.Military;
            int me = m.EmpireIndex;
            var tiles = new HashSet<int>(view.Map.ExploredHexTiles.Where(h => h != null && h.VisibilityState == "LiveVisible")
                .Select(h => h.TileIndex));
            var own = new HashSet<ulong>(military.OwnArmies.Where(a => a != null && a.OwnerEmpireIndex == me).Select(a => a.ArmyGuid));
            var seen = new HashSet<ulong>(military.VisibleForeignArmies.Where(a => a != null && tiles.Contains(a.TileIndex)).Select(a => a.ArmyGuid));
            bool ArmyKnown(ulong id) => own.Contains(id) || seen.Contains(id);
            // An empire index above the major-empire range is a minor faction, not
            // an automatically-known identity.  The previous range check accepted
            // every minor index and could preserve a hidden minor owner in battle,
            // strike or siege references.  Keep the identity only when this seat's
            // diplomacy snapshot proves the contact.
            int Known(int id) => id < 0 ? -1 :
                DiplomaticViewerRules.KnowsMajor(m, id) ||
                ViewerMapProjection.KnowsOwner(view, id) ? id : -1;
            // Disjoint from MajorEmpire and diplomatic MinorEmpire: preserves wildlife
            // identities already tagged from singleton Sandbox.LesserEmpire on visible units.
            bool IsAllowedWildlife(int id, bool? isWildlife) =>
                isWildlife == true && m.NumberOfMajorEmpires > 0 && id >= m.NumberOfMajorEmpires &&
                (view.Diplomacy?.KnownMinorFactions == null ||
                 !view.Diplomacy.KnownMinorFactions.Exists(mf => mf != null && mf.MinorEmpireIndex == id)) &&
                (m.KnownFameStandings == null ||
                 !m.KnownFameStandings.Exists(fs => fs != null && fs.EmpireIndex == id));
            bool Live(int i) => i >= 0 && tiles.Contains(i);
            bool Exact(int i, int x, int y) => m.WorldWidth > 0 && Live(i) && i % m.WorldWidth == x && i / m.WorldWidth == y;
            military.OwnStrikeReports.RemoveAll(r => r == null || !FieldIdentity.SafeReport(r,me) || !Live(r.TileIndex) ||
                r.SourceReportId!=null && !FieldIdentity.PublishedForViewer(view,r));
            military.ActiveInfiltrations.RemoveAll(i => i == null || i.ArmyEmpireIndex != me);
            foreach (var row in military.ActiveInfiltrations)
            {
                row.TargetGuid = null;
                if (row.TargetEmpireIndex is int target && !CombatPreviewChecks.KnowsAnyEmpire(view,target))
                    row.TargetEmpireIndex=null;
                if (row.Gains?.LeverageAgainstEmpireIndex is int peer && (peer!=row.TargetEmpireIndex ||
                    !CombatPreviewChecks.KnowsAnyEmpire(view,peer)))
                {
                    row.Gains.LeverageAgainstEmpireIndex=null;
                    row.Gains.LeverageGain=null;
                }
            }
            military.ActiveTradeThefts.RemoveAll(r => r == null || r.StealerEmpireIndex != me);
            military.CompletedRansacks.RemoveAll(r=>r == null || !FieldIdentity.OwnRansackResult(view,r));
            military.ActiveRansacks.RemoveAll(r => r==null || r.TurnCompleted.HasValue ||
                (r.ArmyEmpireIndex == me ? !own.Contains(r.ArmyGuid) :
                !Exact(r.TileIndex,r.Column,r.Row) || !military.VisibleForeignArmies.Exists(a => a != null &&
                    a.ArmyGuid==r.ArmyGuid && a.TileIndex==r.TileIndex && a.OwnerEmpireIndex==r.ArmyEmpireIndex)));
            foreach (var r in military.ActiveRansacks)
            {
                r.ArmyEmpireIndex=Known(r.ArmyEmpireIndex);
                r.TargetEmpireIndex=Known(r.TargetEmpireIndex);
            }
            // A strike is a world-space observation only when its tile is currently
            // LiveVisible and its coordinates agree with the map. Do not let an
            // explored-but-fogged coordinate keep a stale/foreign strike alive.
            // A strike may remain known to its instigator or target after the tile
            // leaves current visibility. Other seats need both an explored, exact
            // coordinate and a currently published contact. Keep the native
            // participant exception and remove only malformed or unjustified rows.
            military.ActiveNuclearStrikes.RemoveAll(r => r == null || (!Exact(r.TargetTileIndex,r.TargetColumn,r.TargetRow) &&
                (r.InstigatorEmpireIndex != me && r.TargetEmpireIndex != me ||
                 !view.Map.ExploredHexTiles.Exists(h => h != null && h.TileIndex == r.TargetTileIndex &&
                     h.Column == r.TargetColumn && h.Row == r.TargetRow))));
            foreach (var r in military.ActiveNuclearStrikes)
            {
                r.InstigatorEmpireIndex=Known(r.InstigatorEmpireIndex);
                r.TargetEmpireIndex=Known(r.TargetEmpireIndex);
            }
            var slots = new Dictionary<int,int>();
            var ambiguousSlots = new HashSet<int>();
            var knownBattles = new Dictionary<ulong, int>();
            foreach (var b in military.ActiveBattles)
            {
                if (b == null) continue;
                bool deploying=b.BattleState=="Deployment" || b.BattleState=="DeploymentAcknowledge";
                var sightTurn=b.ViewerTurn;
                // Never consume another seat's tactical sight. Clear all dependent
                // branches before BattleCell/BattleUnits filtering can read it.
                if (sightTurn != null && sightTurn.EmpireIndex != me)
                {
                    // Scrub the detached turn before dropping the reference. This keeps
                    // every object in the projection graph safe, including callers that
                    // still hold the pre-projection reference.
                    sightTurn.BattleSightCapturePoints = null;
                    sightTurn.BattleSightOnly?.Clear();
                    sightTurn.VisibleArenaTiles?.Clear();
                    sightTurn.VisibleReinforcementEdges?.Clear();
                    sightTurn.ViewerDeploymentTiles?.Clear();
                    b.ViewerTurn = null;
                    b.Report = null;
                    b.Reinforcements?.Clear();
                    b.BombardPreview = null;
                    sightTurn = null;
                }
                if (sightTurn!=null)
                {
                    if (!BattleCellVisibility.Current(b,me) || sightTurn.VisibleArenaTiles==null ||
                        sightTurn.BattleSightOnly==null || sightTurn.BattleSightOnly.Count>b.ArenaSize ||
                        sightTurn.BattleSightOnly.Distinct().Count()!=sightTurn.BattleSightOnly.Count)
                    {
                        sightTurn.BattleSightOnly?.Clear();
                        sightTurn.BattleSightCapturePoints=null;
                    }
                    sightTurn.BattleSightOnly?.RemoveAll(x=>x<0 || x>=(long)m.WorldWidth*m.WorldHeight || Live(x));
                }
                bool BattleCell(int tile,int x,int y) => BattlePhase.IsRoundObservation(b.BattleState) &&
                    b.ViewerTurn?.BattleSightOnly?.Contains(tile)==true &&
                    tile>=0 && m.WorldWidth>0 && tile<(long)m.WorldWidth*m.WorldHeight && !Live(tile) &&
                    tile%m.WorldWidth==x && tile/m.WorldWidth==y;
                b.BattleUnits?.RemoveAll(u => u == null || !u.IsVisibleToViewer || deploying && u.EmpireIndex!=me ||
                    (u.BattleSightOnly ? !BattleCell(u.TileIndex,u.Column,u.Row) || u.State!="Deployed" ||
                      u.IsDead || b.Report?.Units?.Exists(r=>r.IsVisibleToViewer && !r.IsDead && !r.IsUndeployed &&
                       r.EmpireIndex==u.EmpireIndex && r.TileIndex==u.TileIndex && r.DefinitionName==u.DefinitionName &&
                       r.BattleUnitState=="Deployed") != true : !Exact(u.TileIndex, u.Column, u.Row)));
                if (!Exact(b.BattleTileIndex, b.BattleColumn, b.BattleRow))
                    b.BattleTileIndex = b.BattleColumn = b.BattleRow = -1;
                if (!IsAllowedWildlife(b.AttackerEmpireIndex, b.AttackerIsWildlife))
                {
                    b.AttackerIsWildlife = null;
                    b.AttackerEmpireIndex = Known(b.AttackerEmpireIndex);
                }
                if (!IsAllowedWildlife(b.DefenderEmpireIndex, b.DefenderIsWildlife))
                {
                    b.DefenderIsWildlife = null;
                    b.DefenderEmpireIndex = Known(b.DefenderEmpireIndex);
                }
                if (!((b.AttackerIsWildlife == true && b.EmpirePlayingIndex == b.AttackerEmpireIndex) ||
                      (b.DefenderIsWildlife == true && b.EmpirePlayingIndex == b.DefenderEmpireIndex)))
                    b.EmpirePlayingIndex = Known(b.EmpirePlayingIndex);
                bool attacker = me == b.AttackerEmpireIndex;
                bool defender = me == b.DefenderEmpireIndex;
                var t = b.ViewerTurn;
                bool participant = attacker || defender || (t?.EmpireIndex == me && t.ViewerRole == "Reinforcement" &&
                    t.BattleState == b.BattleState && (t.OwnContenderVerified == true ||
                    b.Report?.Units?.Exists(u => u.EmpireIndex == me && u.IsVisibleToViewer) == true));
                bool allyCandidate = !participant && TacticalGuard.AllyReinforcementCandidate(b, me) &&
                    Exact(b.BattleTileIndex, b.BattleColumn, b.BattleRow);
                if (!attacker || t?.EmpireIndex!=me || b.DefenderEmpireIndex<0 || defender ||
                    !own.Contains(b.AttackerMainArmyGuid) || b.IsFinished || b.IsAmbush != false || b.BattleGuid==0 ||
                    !Guid.TryParseExact(b.OwnEngagementReceipt,"N",out var token) || token==Guid.Empty)
                    b.OwnEngagementReceipt=null;
                if (!attacker)
                {
                    b.AttackerRetreatFailures = string.Empty;
                    b.AttackerConfirmationReady = null;
                    if (!military.VisibleForeignArmies.Exists(a => a.OwnerEmpireIndex == b.AttackerEmpireIndex &&
                        a.ArmyGuid == b.AttackerMainArmyGuid && Live(a.TileIndex))) b.AttackerMainArmyGuid = 0;
                }
                if (!defender)
                {
                    b.DefenderRetreatFailures = string.Empty;
                    b.DefenderConfirmationReady = null;
                    if (!military.VisibleForeignArmies.Exists(a => a.OwnerEmpireIndex == b.DefenderEmpireIndex &&
                        a.ArmyGuid == b.DefenderMainArmyGuid && Live(a.TileIndex))) b.DefenderMainArmyGuid = 0;
                }
                if (b.BattleUnits != null)
                    foreach (var unit in b.BattleUnits)
                    {
                        if (!IsAllowedWildlife(unit.EmpireIndex, unit.IsWildlife))
                        {
                            unit.IsWildlife = null;
                            unit.EmpireIndex = Known(unit.EmpireIndex);
                        }
                        if (unit.EmpireIndex != me || t?.EmpireIndex != me || t.BattleState != b.BattleState ||
                            b.Report?.Units?.Exists(row => row.EmpireIndex == me && row.BattleUnitGuid != 0 &&
                                row.BattleUnitGuid == unit.OwnBattleUnitGuid && row.TileIndex == unit.TileIndex) != true)
                            unit.OwnBattleUnitGuid = null;
                    }
                // Only the dedicated HUD origin reader can produce a public pin.
                // Never downgrade a participant row using its unit or arena tile.
                if (!participant && !allyCandidate)
                {
                    b.AttackerIsWildlife = b.DefenderIsWildlife = null;
                    continue;
                }
                // The participant's native instant-resolution reading is independent of arena policy.
                // A snapshot has no selected attacker or target. Only the explicit target
                // inspection can carry a preview, never a previous cursor's last result.
                b.BombardPreview = null;
                if (b.ViewerTurn != null)
                {
                    if (t.EmpireIndex != me || t.BattleState != b.BattleState)
                    {
                        t.BattleSightCapturePoints = null;
                        t.BattleSightOnly?.Clear();
                        t.VisibleArenaTiles?.Clear();
                        t.VisibleReinforcementEdges?.Clear();
                        t.ViewerDeploymentTiles?.Clear();
                        b.ViewerTurn = null;
                        b.Report = null;
                        b.Reinforcements?.Clear();
                        continue;
                    }
                    ReserveQueueChecks.RetainVerified(b,me);
                    t.VisibleArenaTiles?.RemoveAll(x => !Live(x));
                    t.VisibleReinforcementEdges?.RemoveAll(x => !Live(x) || t.VisibleArenaTiles?.Contains(x) != true);
                    t.ViewerDeploymentTiles?.RemoveAll(x => t.VisibleArenaTiles?.Contains(x)!=true && t.BattleSightOnly?.Contains(x)!=true);
                    if (t.VisibleFortifications != null)
                    {
                        t.VisibleFortifications.RemoveAll(w=>w==null || !w.Visible(view,b));
                        if (t.VisibleFortifications.Select(w=>w.TileIndex).Distinct().Count()!=t.VisibleFortifications.Count)
                            t.VisibleFortifications.Clear();
                    }
                    // Minor contacts are finalized by diplomacy after the military
                    // reader. Retain the objective but never an unconfirmed owner.
                    void SanitizePoints(List<BattleCapturePointDto> points,bool tactical)
                    {
                        if (points==null)return;
                        foreach (var p in points)
                            if (p!=null && p.OwnerEmpireIndex>=0 && !PreviewVisibility.KnownCaptureOwner(view,p.OwnerEmpireIndex))
                            {
                                p.OwnerEmpireIndex=-1;
                                p.OwnerGroup=null;
                            }
                        points.RemoveAll(p=>tactical ? !BattleCellVisibility.BattlePoint(view,b,p) :
                            !BattleCellVisibility.SafePoint(view,p) || !Exact(p.TileIndex,p.Column,p.Row) ||
                            t.VisibleArenaTiles?.Contains(p.TileIndex)!=true);
                        var conflicts=new HashSet<int>(points.GroupBy(p=>p.TileIndex).Where(g=>g.Count()>1).Select(g=>g.Key));
                        points.RemoveAll(p=>conflicts.Contains(p.TileIndex));
                    }
                    SanitizePoints(t.VisibleCapturePoints,false);
                    SanitizePoints(t.BattleSightCapturePoints,true);
                }
                if (b.ViewerTurn == null)
                {
                    b.Report = null;
                    b.Reinforcements?.Clear();
                    continue;
                }
                if (b.Reinforcements != null)
                {
                    b.Reinforcements.RemoveAll(r => !r.OwnCandidate || !r.IsVisibleToViewer || r.EmpireIndex != me ||
                        !military.OwnArmies.Exists(a => a.ArmyGuid == r.ArmyGuid && a.TileIndex == r.TileIndex));
                    foreach (var r in b.Reinforcements)
                    {
                        if (r.CanJoinHere!=false || !Live(r.TileIndex) ||
                            (t.OwnContenderVerified!=true && !allyCandidate) ||
                            !BattleReinforcementDtoExtensions.PublicJoinRefusal(r.DirectJoinFailure))
                            r.DirectJoinFailure=null;
                        if (!Live(r.DestinationTileIndex))
                        {
                            r.DestinationTileIndex = -1;
                            r.CanJoinAtDestination = null;
                        }
                    }
                }
                var report = b.Report;
                if (report == null) continue;
                if (!Live(report.AttackerTileIndex)) report.AttackerTileIndex = -1;
                if (!Live(report.DefenderTileIndex)) report.DefenderTileIndex = -1;
                report.AttackerEmpireIndex = b.AttackerEmpireIndex;
                report.DefenderEmpireIndex = b.DefenderEmpireIndex;
                report.SiegeInfoIndex = null;
                // Number of simulation actions includes hidden actions on other turns.
                report.BattleActionCount = null;
                foreach (var group in new[] {report.Attacker, report.Defender})
                {
                    if (group == null) continue;
                    if (!IsAllowedWildlife(group.LeaderEmpireIndex, group.LeaderIsWildlife))
                    {
                        group.LeaderIsWildlife = null;
                        group.LeaderEmpireIndex = Known(group.LeaderEmpireIndex);
                    }
                    if (group.LeaderEmpireIndex == me ? !own.Contains(group.ArmyGuid) :
                        !military.VisibleForeignArmies.Exists(a => a.OwnerEmpireIndex == group.LeaderEmpireIndex &&
                            a.ArmyGuid == group.ArmyGuid && Live(a.TileIndex))) group.ArmyGuid = 0;
                    group.ThirdPartyReinforcementEmpireIndexes?.RemoveAll(e => e != me);
                }
                if (report.SupportRosterAvailable != true)
                {
                    report.ExternalSupports?.Clear();
                    report.SupportRosterAvailable = report.SupportRosterComplete = null;
                }
                else if (report.ExternalSupports != null)
                {
                    // One formation can have more than one native action type. Remove
                    // only ambiguous rows for that exact pair, preserving other verified rows.
                    var repeated = report.ExternalSupports.Where(a => a != null)
                        .GroupBy(a => new { a.EntityGuid, a.SupportType })
                        .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                    if (report.ExternalSupports.RemoveAll(a => a == null || !a.MatchesRoster(military, me) ||
                        repeated.Contains(new { a.EntityGuid, a.SupportType })) > 0)
                        report.SupportRosterComplete = false;
                }
                if (report.Units != null)
                {
                    report.Units.RemoveAll(u => u == null || !u.IsVisibleToViewer || (u.EmpireIndex != me &&
                        (u.IsUndeployed || u.IsDead || !(Exact(u.TileIndex,u.Column,u.Row) || BattleCell(u.TileIndex,u.Column,u.Row)) ||
                         (Known(u.EmpireIndex) < 0 && !IsAllowedWildlife(u.EmpireIndex, u.IsWildlife)) ||
                         b.BattleUnits?.Exists(a => a.EmpireIndex == u.EmpireIndex && a.TileIndex == u.TileIndex) != true)));
                    foreach (var u in report.Units)
                    {
                        if (!IsAllowedWildlife(u.EmpireIndex, u.IsWildlife)) u.IsWildlife = null;
                        if (u.EmpireIndex == me) continue;
                        u.UnitGuid = u.ArmyGuid = u.BattleUnitGuid = 0;
                        u.ViewerTurn = null;
                        u.CanMove = u.CanAttack = null;
                    }
                }
                // Re-prune BattleSightOnly rows after Known(...) rewriting and report.Units
                // redaction (SR19-P0-1): an unknown minor/wildlife unit rewritten to -1 and
                // removed from report.Units must not remain in BattleUnits where BattleScope
                // requires exactly one matching deployed report row.
                if (b.BattleUnits != null)
                {
                    b.BattleUnits.RemoveAll(u => u != null && u.BattleSightOnly && (u.EmpireIndex < 0 ||
                        report.Units == null || report.Units.Count(row => row != null && row.IsVisibleToViewer &&
                            !row.IsDead && !row.IsUndeployed && row.EmpireIndex == u.EmpireIndex &&
                            row.TileIndex == u.TileIndex && row.DefinitionName == u.DefinitionName &&
                            row.BattleUnitState == "Deployed") != 1));
                    if (report.Units != null)
                    {
                        report.Units.RemoveAll(u => u != null && u.EmpireIndex != me &&
                            !b.BattleUnits.Exists(a => a != null && a.EmpireIndex == u.EmpireIndex && a.TileIndex == u.TileIndex));
                    }
                }
            }

            military.ActiveBattles.RemoveAll(b => b == null || (b.BattleGuid==0 ? !PublicBattleMarker.Visible(view,b) :
                b.AttackerEmpireIndex!=me && b.DefenderEmpireIndex!=me &&
                !(TacticalGuard.AllyReinforcementCandidate(b,me) && Exact(b.BattleTileIndex,b.BattleColumn,b.BattleRow)) &&
                !(b.ViewerTurn?.EmpireIndex==me && b.ViewerTurn.ViewerRole=="Reinforcement" &&
                    b.ViewerTurn.BattleState==b.BattleState && (b.ViewerTurn.OwnContenderVerified==true ||
                    b.Report?.Units?.Exists(u=>u.EmpireIndex==me && u.IsVisibleToViewer)==true))));
            // Retain viewer-local joins while removing the index into the global battle pool.
            static int? FirstValidSlot(int? primary, int? fallback) =>
                primary is int p && p >= 0 ? p : fallback is int f && f >= 0 ? f : null;
            for (int i = 0; i < military.ActiveBattles.Count; i++)
            {
                var b = military.ActiveBattles[i];
                if (FirstValidSlot(b.NativeBattleIndex,b.ViewerBattleSlot) is int index && !ambiguousSlots.Contains(index))
                {
                    if (slots.TryGetValue(index, out int existing) && existing != i)
                    {
                        slots.Remove(index);
                        ambiguousSlots.Add(index);
                    }
                    else slots[index] = i;
                }
                b.NativeBattleIndex = null;
                b.ViewerBattleSlot = i;
                if (b.BattleGuid != 0) knownBattles[b.BattleGuid] = i;
            }
            foreach (var a in military.OwnArmies.Where(a=>a != null).Concat(military.VisibleForeignArmies.Where(a=>a != null)))
            {
                int? previous = FirstValidSlot(a.NativeBattleIndex,a.ViewerBattleSlot);
                a.NativeBattleIndex = null;
                a.ViewerBattleSlot = previous is int prior && slots.TryGetValue(prior, out int local) ? (int?)local : null;
            }

            var ownBattleSightTiles = new HashSet<int>();
            for (int i = 0; i < military.ActiveBattles.Count; i++)
            {
                var b = military.ActiveBattles[i];
                if (b == null || b.BattleGuid == 0 || b.ViewerTurn == null || b.ViewerTurn.EmpireIndex != me) continue;
                bool ownBattle = b.AttackerEmpireIndex == me || b.DefenderEmpireIndex == me ||
                    b.ViewerTurn.ViewerRole == "Reinforcement";
                if (!ownBattle) continue;
                if (b.ViewerTurn.VisibleArenaTiles != null)
                {
                    for (int k = 0; k < b.ViewerTurn.VisibleArenaTiles.Count; k++)
                        ownBattleSightTiles.Add(b.ViewerTurn.VisibleArenaTiles[k]);
                }
                if (b.ViewerTurn.BattleSightOnly != null)
                {
                    for (int k = 0; k < b.ViewerTurn.BattleSightOnly.Count; k++)
                        ownBattleSightTiles.Add(b.ViewerTurn.BattleSightOnly[k]);
                }
            }
            bool InOwnBattleSight(int tile, int x, int y) =>
                tile >= 0 && m.WorldWidth > 0 && tile < (long)m.WorldWidth * m.WorldHeight &&
                tile % m.WorldWidth == x && tile / m.WorldWidth == y && ownBattleSightTiles.Contains(tile);

            military.ActiveSieges.RemoveAll(s => s == null ||
                (s.BesiegerEmpireIndex != me && s.DefenderEmpireIndex != me &&
                 !Exact(s.TileIndex, s.Column, s.Row) && !InOwnBattleSight(s.TileIndex, s.Column, s.Row)));
            var seenSieges = new List<SiegeSummaryDto>();
            foreach (var siege in military.ActiveSieges.Where(s=>s != null).Concat(view.Settlements.Where(c=>c != null).Select(c => c.ActiveSiege)))
            {
                if (siege == null) continue;
                if (seenSieges.Any(existing => ReferenceEquals(existing, siege))) continue;
                seenSieges.Add(siege);
                if (siege.BesiegerEmpireIndex != me && siege.DefenderEmpireIndex != me)
                {
                    siege.SiegeGuid = siege.BattleGuid = siege.BesiegerArmyGuid = 0;
                    siege.CanLaunchAssault = siege.CanLaunchSortie = siege.WaitingForBesiegerFirstAction = null;
                    siege.SiegeWorksStock = siege.SiegeWorksNet = siege.SiegeWorksMax = null;
                    siege.BesiegersCombatStrength = siege.DefendersCombatStrength = siege.SettlementFortification = null;
                    siege.BesiegersCombatStrengthExact = siege.DefendersCombatStrengthExact = siege.SettlementFortificationExact = null;
                    siege.MilitiaUnitsCount = siege.CurrentMilitiaCount = siege.SiegeEnginesCount = null;
                    siege.MilitiaFatigueStock = siege.MilitiaFatigueNet = siege.MilitiaFatigueMax = siege.MilitiaMaximumSize = null;
                    siege.MilitiaDefinitionName = siege.MilitiaLocalizedName = siege.SiegeEngineFailureFlags = string.Empty;
                    siege.NextSiegeEngineName = null;
                    siege.NextSiegeEngineCost = null;
                    siege.SpawnedSiegeEngineCount = null;
                    siege.IsCityBreached = null;
                    siege.MilitiaFatigueMaxSpeedScaled = null;
                    siege.SiegeAssaultReason = null;
                    siege.TurnsUntilMilitiaLoss = null;
                }
                int? previousSlot=FirstValidSlot(siege.NativeBattleIndex,siege.ViewerBattleSlot);
                siege.NativeBattleIndex = null;
                siege.ViewerBattleSlot = knownBattles.TryGetValue(siege.BattleGuid, out int local) ? (int?)local : null;
                if (siege.ViewerRole==BattlePhase.ViewerRoleThirdPartyVisible && siege.BattleGuid==0 &&
                    Exact(siege.TileIndex,siege.Column,siege.Row) && previousSlot is int oldSlot && slots.TryGetValue(oldSlot,out int observed))
                {
                    var linked=military.ActiveBattles[observed];
                    if (linked.BattleType=="Siege" && linked.BattleTileIndex==siege.TileIndex &&
                        (PublicBattleMarker.IsCurrent(view,linked) ||
                         (linked.ViewerTurn?.ViewerRole==TacticalGuard.ViewerRoleAllyReinforcementCandidate &&
                          TacticalGuard.AllyReinforcementCandidate(linked,me))))
                        siege.ViewerBattleSlot=observed;
                }
                siege.BesiegingArmyGuids?.RemoveAll(a => !ArmyKnown(a));
                siege.DefendingArmyGuids?.RemoveAll(a => !ArmyKnown(a));
                if (!ArmyKnown(siege.BesiegerArmyGuid)) siege.BesiegerArmyGuid = 0;
                siege.OriginalOwnerEmpireIndex = Known(siege.OriginalOwnerEmpireIndex);
                siege.BesiegerEmpireIndex = Known(siege.BesiegerEmpireIndex);
                siege.MainBesiegerEmpireIndex = Known(siege.MainBesiegerEmpireIndex);
                siege.DefenderEmpireIndex = Known(siege.DefenderEmpireIndex);
                if (siege.DefenderEmpireIndex != me &&
                    siege.BesiegerEmpireIndex != me &&
                    !Exact(siege.TileIndex, siege.Column, siege.Row) &&
                    !InOwnBattleSight(siege.TileIndex, siege.Column, siege.Row))
                {
                    siege.TileIndex = siege.Column = siege.Row = -1;
                    siege.SettlementGuid = 0;
                    siege.SettlementName = string.Empty;
                }
            }
        }
    }
}
