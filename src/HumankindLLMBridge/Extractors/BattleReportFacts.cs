using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HarmonyLib;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using SimEntityGuid = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using SimBattleUnitState = Amplitude.Mercury.Simulation.BattleUnitState;
using UnitTagAsAbility = Amplitude.Mercury.Data.Simulation.UnitTagAsAbility;
using UnitTagAvailability = Amplitude.Mercury.Interop.UnitTagAvailability;

namespace HumankindLLMBridge
{
    /// <summary>
    /// v0.6.5 (P1-6 / SRC-002..004 / SRC-010) military &amp; battle facts missing from the baseline DTO:
    /// <list type="bullet">
    /// <item><b>AvailableUnitTags</b> (viewer's OWN armies): AI-side authoritative
    /// <c>UnitCollection.UnitTagAsAbilityAvailability</c>; foreign armies stay empty/desensitized.</item>
    /// <item><b>BattleReport/Reinforcements/ExternalSupports</b> for VIEWER-PARTICIPANT battles only; per-unit rows use
    /// the engine's own <c>BattleUnit.FillReportInfo</c> (same fill the human battle-report UI uses), read-only L1.</item>
    /// <item><b>Reinforcements/ExternalSupports</b>: only the participant's own formations.
    /// External support uses a detached human panel filter for this empire, never an AI plan.</item>
    /// <item><b>BombardPreview</b> is requested on demand for a viewer-selected formation and cell.
    /// An unselected battle snapshot has no implicit player cursor.</item>
    /// </list>
    /// FoW/B-H3: own units always; foreign rows only when engine-filled, Deployed/Deploying (BeforeBattle/reserves stay
    /// private), not in a stealth-invisible army (<c>StealthAncillary.IsCollectionInvisible</c>) and on a viewer-visible tile. IsStealth is
    /// a static unit trait, never the dynamic unseen state. Non-participating battles carry no report lists; every
    /// unreadable field keeps its fail-closed default.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        /// <summary>Attaches the battle report/reinforcement/bombard mounts and enriches the already
        /// emitted <see cref="BattleUnitDto"/> rows with L1 per-unit details.</summary>
        private static void EnrichViewerBattleFacts(EmpireCompleteHumanView view, AIEmpire me, GameSnapshot gameSnap)
        {
            if (view == null || me == null || gameSnap == null) return;
            var military = view.Military;
            if (military?.ActiveBattles == null || military.ActiveBattles.Count == 0) return;

            var warnings = new HashSet<string>(StringComparer.Ordinal);
            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles == null)
            {
                AddBattleReportWarning(view, warnings, "BattleReports: AI battle snapshot unavailable; report/reinforcement extraction skipped (fail-closed).");
                return;
            }

            int battleCount = System.Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
            Dictionary<ulong, AIArmy> armiesByGuid = null;
            Dictionary<int, HashSet<int>> invisibleEmpiresByBattle = null;

            for (int i = 0; i < military.ActiveBattles.Count; i++)
            {
                var battleDto = military.ActiveBattles[i];
                if (battleDto == null) continue;
                if (!(battleDto.NativeBattleIndex is int battleIndex))continue;
                if (battleIndex < 0 || battleIndex >= battleCount) continue;
                // Only a battle the viewer actually fights (or an already-visible non-ambush battle where
                // the viewer is a verified allied non-contender reinforcement candidate) may populate reinforcements.
                if (me.EmpireIndex < 0 || view.Meta.EmpireIndex != me.EmpireIndex ||
                    battleSnap.Battles[battleIndex].SimulationEntityGUID != battleDto.BattleGuid) continue;
                bool isContender = battleSnap.Battles[battleIndex].Participates(me.EmpireIndex) ||
                    IsBattleContender(battleDto.BattleGuid, me.EmpireIndex);
                if (!isContender)
                {
                    if (TacticalGuard.AllyReinforcementCandidate(battleDto, me.EmpireIndex) &&
                        !battleSnap.Battles[battleIndex].IsFinished &&
                        BattleRoundReader.TryRead(battleDto.BattleGuid, me.EmpireIndex, out var allyLive) &&
                        allyLive.LiveBattle != null && allyLive.IsFinished == false &&
                        allyLive.BattleState == battleDto.BattleState &&
                        CanAllyReinforceVisibleBattle(allyLive.LiveBattle, gameSnap, me.EmpireIndex, out string allyRole) &&
                        allyRole == battleDto.ViewerTurn.OwnGroupRole)
                    {
                        FillBattleReinforcements(battleDto, gameSnap, me, military,
                            new BattleReportL1Snapshot { LiveBattle = allyLive.LiveBattle });
                    }
                    continue;
                }

                if (!BattleReportL1Reader.ReflectionAvailable)
                {
                    AddBattleReportWarning(view, warnings, "BattleReports.L1: Simulation battle reflection unavailable. Participant reports and reinforcements are unknown.");
                    break;
                }

                BattleReportL1Snapshot l1Snapshot;
                if (!BattleReportL1Reader.TryRead(battleDto.BattleGuid, me.EmpireIndex, out l1Snapshot) || l1Snapshot == null)
                {
                    AddBattleReportWarning(view, warnings, "BattleReports.L1: one or more viewer battles were not found in Sandbox.BattleRepository; Report/Reinforcements left empty (fail-closed).");
                    continue;
                }

                if (l1Snapshot.ViewerTurn?.EmpireIndex != me.EmpireIndex ||
                    l1Snapshot.ViewerTurn.BattleState != battleDto.BattleState) continue;
                battleDto.ViewerTurn = l1Snapshot.ViewerTurn;
                if (battleDto.ViewerTurn != null && battleDto.ViewerTurn.EmpireIndex == me.EmpireIndex)
                    battleDto.ViewerTurn.ViewerRole = battleDto.AttackerEmpireIndex == me.EmpireIndex ? "Attacker"
                        : battleDto.DefenderEmpireIndex == me.EmpireIndex ? "Defender" : "Reinforcement";
                BattleReportL1Reader.BindWithdrawal(battleDto,l1Snapshot.LiveBattle,me.EmpireIndex);
                var sight=SeatBattleSight.Read(l1Snapshot,me.EmpireIndex);
                ReadVisibleBattlefield(view,battleDto,l1Snapshot,gameSnap,sight);
                if (!l1Snapshot.ReportAvailable)
                {
                    AddBattleReportWarning(view, warnings, "BattleReports.L1: Simulation.Battle.BattleReport is not readable for a viewer battle; Report stays null (unknown).");
                }
                else
                {
                    battleDto.Report = BuildBattleReportDto(l1Snapshot, me);
                    if (battleDto.Report != null)
                    {
                        if (armiesByGuid == null) armiesByGuid = BuildBattleArmyLookup(gameSnap);
                        var hiddenArmies = CollectInvisibleForeignArmyGuids(armiesByGuid, me.EmpireIndex, l1Snapshot.Units);
                        if (invisibleEmpiresByBattle == null)
                            invisibleEmpiresByBattle = CollectInvisibleEmpiresInBattle(gameSnap, me, battleCount);
                        invisibleEmpiresByBattle.TryGetValue(battleIndex, out var hiddenEmpires);
                        FillBattleReportUnits(battleDto.Report, l1Snapshot, me, hiddenArmies, hiddenEmpires, gameSnap,battleDto,sight);
                        BattleReportL1Reader.ReadOwnEnds(battleDto.Report,l1Snapshot.LiveBattle,me.EmpireIndex);
                        if (!ParticipantSupport.Fill(battleDto,l1Snapshot.LiveBattle,view))
                            AddBattleReportWarning(view,warnings,"BattleReports.ExternalSupports: participant list unavailable.");
                    }
                }
                if (battleDto.Report == null && BattlePhase.IsRoundObservation(battleDto.BattleState))
                {
                    // The AI tile layer alone cannot prove the identity of a foreign battle contact.
                    battleDto.BattleUnits.RemoveAll(u => u.EmpireIndex != me.EmpireIndex);
                }
                // Viewer-safe tactical arena & terrain explainability (strictly visible cells, zero FoW leaks).
                if (!battleDto.IsWaterBattle.HasValue && battleDto.IsNavalBattle.HasValue)
                    battleDto.IsWaterBattle = battleDto.IsNavalBattle;
                bool? isAmbush = battleDto.IsAmbush.HasValue ? battleDto.IsAmbush : l1Snapshot.IsAmbush;
                int? provenVisibleMaxRange = ResolveProvenVisibleMaxAttackRange(battleDto, me.EmpireIndex);
                battleDto.BattleArenaConfigKind = BattleTacticalExplainability.ClassifyArenaConfigKind(
                    isAmbush, battleDto.IsNavalBattle, provenVisibleMaxRange);
                battleDto.VisibleTileTerrainTags = BattleReportL1Reader.ReadVisibleTileTerrainTags(
                    l1Snapshot.LiveBattle, battleDto, sight);
                FillBattleReinforcements(battleDto, gameSnap, me, military, l1Snapshot);
            }

        }

        // Only own units expose ViewerTurn.AttackRange. If an own unit proves AttackRange >= 3,
        // NavalHighRange is mathematically guaranteed without inspecting unseen enemy units.
        // Otherwise return null so we never leak hidden enemy range or misclassify as NavalLowRange.
        private static int? ResolveProvenVisibleMaxAttackRange(BattleCompleteState battleDto, int viewerEmpireIndex)
        {
            var units = battleDto?.Report?.Units;
            if (units == null) return null;
            int maxRange = -1;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || u.EmpireIndex != viewerEmpireIndex || u.ViewerTurn == null) continue;
                if (u.ViewerTurn.AttackRange is float ar && !float.IsNaN(ar) && !float.IsInfinity(ar) && ar >= 0f)
                {
                    int floored = (int)System.Math.Floor(ar);
                    if (floored > maxRange) maxRange = floored;
                }
            }
            return maxRange >= 3 ? (int?)maxRange : null;
        }

        private static void AddBattleReportWarning(EmpireCompleteHumanView view, HashSet<string> warnings, string message)
        {
            if (view?.DiagnosticsWarnings == null || message == null) return;
            if (warnings.Add(message)) view.DiagnosticsWarnings.Add(message);
        }

        /// <summary>Summary/group part of the report; per-unit rows and supports are filled afterwards.</summary>
        private static BattleReportDto BuildBattleReportDto(BattleReportL1Snapshot l1Snapshot, AIEmpire me)
        {
            if (l1Snapshot == null || !l1Snapshot.ReportAvailable) return null;
            var dto = new BattleReportDto
            {
                Available = true, MaximumRoundPerTurn = l1Snapshot.MaximumRoundPerTurn,
                RoundCount = BattlePhase.ProjectRound(l1Snapshot.ViewerTurn.BattleState, l1Snapshot.CurrentRound),
                WaitingForThirdPartyReinforcement = l1Snapshot.WaitingForThirdPartyReinforcement,
                CanHumanInstantResolve = l1Snapshot.CanHumanInstantResolve, IsAmbush = l1Snapshot.IsAmbush,
                SimulationBattleState = l1Snapshot.SimulationBattleState,
                AttackerEmpireIndex = l1Snapshot.AttackerEmpireIndex, DefenderEmpireIndex = l1Snapshot.DefenderEmpireIndex,
                AttackerTileIndex = l1Snapshot.AttackerTileIndex, DefenderTileIndex = l1Snapshot.DefenderTileIndex,
                Attacker = BuildBattleReportGroupDto(l1Snapshot.Attacker, me),
                Defender = BuildBattleReportGroupDto(l1Snapshot.Defender, me)
            };
            return dto;
        }

        /// <summary>One battle side. Hidden third parties are dropped from the index list (known-empire
        /// rule: own empire or a known viewer-side embassy); the engine waiting bool is the only hidden
        /// third-party signal.</summary>
        private static BattleReportGroupDto BuildBattleReportGroupDto(BattleReportL1GroupSnapshot group, AIEmpire me)
        {
            var dto = new BattleReportGroupDto();
            if (group == null || me == null) return dto;
            dto.Role = NormalizeBattleGroupRoleName(group.Role);
            dto.LeaderEmpireIndex = group.LeaderEmpireIndex;
            dto.LeaderIsWildlife = SandboxAccess.IsLesserEmpireIndex(group.LeaderEmpireIndex) == true ? (bool?)true : null;
            dto.ArmyGuid = group.ArmyGuid;
            var thirdPartyIndexes = group.ThirdPartyReinforcementEmpireIndexes;
            if (thirdPartyIndexes == null) return dto;
            for (int i = 0; i < thirdPartyIndexes.Length; i++)
            {
                int otherEmpireIndex = thirdPartyIndexes[i];
                if (otherEmpireIndex < 0 || otherEmpireIndex == dto.LeaderEmpireIndex) continue;
                if (otherEmpireIndex != me.EmpireIndex && !IsEmpireKnownToViewer(me, otherEmpireIndex)) continue;
                if (!dto.ThirdPartyReinforcementEmpireIndexes.Contains(otherEmpireIndex)) dto.ThirdPartyReinforcementEmpireIndexes.Add(otherEmpireIndex);
            }
            return dto;
        }

        private static string NormalizeBattleGroupRoleName(string roleName)
        {
            if (string.IsNullOrEmpty(roleName) || string.Equals(roleName, "None", StringComparison.Ordinal)) return string.Empty;
            return roleName;
        }

        /// <summary>Known-empire gate shared by battle third-party declarations (viewer-side embassies only).</summary>
        private static bool IsEmpireKnownToViewer(AIEmpire me, int otherEmpireIndex)
        {
            if (me == null || otherEmpireIndex < 0) return false;
            if (otherEmpireIndex == me.EmpireIndex) return true;
            var embassies = me.EmbassiesByEmpireIndex;
            if (embassies == null || otherEmpireIndex >= embassies.Length) return false;
            var embassy = embassies[otherEmpireIndex];
            return embassy != null && DiplomaticViewerRules.BoundContact(me.EmpireIndex,otherEmpireIndex,
                embassy.OwnerEmpireIndex,embassy.OtherEmpireIndex,embassy.IsKnown);
        }

        /// <summary>Per-unit report rows (B-H3/V67-H3: army-granularity stealth filtering via hiddenArmies, with hiddenEmpires fallback when ArmyGuid==0).</summary>
        private static void FillBattleReportUnits(
            BattleReportDto reportDto, BattleReportL1Snapshot l1Snapshot, AIEmpire me, HashSet<ulong> hiddenArmies, HashSet<int> hiddenEmpires, GameSnapshot gameSnap,
            BattleCompleteState battle,SeatBattleSight sight)
        {
            if (reportDto == null || l1Snapshot == null || me == null) return;
            var rows = l1Snapshot.Units;
            int viewerEmpireIndex = me.EmpireIndex;
            bool tactical = BattlePhase.IsRoundObservation(battle.BattleState);
            if(!l1Snapshot.UnitRowsRead || !l1Snapshot.FillReportInfoAvailable || l1Snapshot.OwnRowMissing)
                reportDto.Warnings.Add(BattleReportReadings.PartialRoster);
            if (rows == null || rows.Count == 0)
            {
                // The strategic layer cannot establish a currently observed enemy.
                if(tactical)battle.BattleUnits.RemoveAll(u=>u.EmpireIndex!=viewerEmpireIndex);
                return;
            }
            bool current = BattlePhase.MatchesRound(battle.BattleState, l1Snapshot.CurrentRound, battle.CurrentRound) &&
                battle.BattleState == l1Snapshot.SimulationBattleState && battle.ViewerTurn?.EmpireIndex == viewerEmpireIndex;
            var projected = new List<BattleUnitDto>();
            var ids = new HashSet<ulong>();
            var repeated = new HashSet<ulong>();
            foreach (var source in rows)
                if (source != null && source.BattleUnitGuid != 0 && !ids.Add(source.BattleUnitGuid))
                    repeated.Add(source.BattleUnitGuid);
            if (tactical && !sight.VisibilityAvailable)
                reportDto.Warnings.Add("Battle visibility unavailable. Opponent contacts are withheld.");
            if (tactical && !sight.DetectionAvailable)
                reportDto.Warnings.Add("Battle detection unavailable. Stealth contacts may be omitted.");
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null || repeated.Contains(row.BattleUnitGuid)) continue;
                bool isOwn = row.EmpireIndex == viewerEmpireIndex;
                bool worldVisible = IsForeignBattleUnitRowViewable(row, gameSnap, viewerEmpireIndex);
                bool battleOnly = !worldVisible && current && tactical &&
                    battle.ViewerTurn.BattleSightOnly.Contains(row.TileIndex);
                if (!isOwn)
                {
                    if (!current || !row.FillOk || row.BattleUnitGuid == 0 || row.EmpireIndex < 0 || row.IsDead ||
                        !row.OnField || row.IsUndeployed || row.UnitState != "Deployed" ||
                        !tactical || !(worldVisible || battleOnly)) continue;
                    if (row.ArmyGuid != 0UL) { if (hiddenArmies != null && hiddenArmies.Contains(row.ArmyGuid)) continue; }
                    else if (hiddenEmpires != null && hiddenEmpires.Contains(row.EmpireIndex)) continue;
                    // UnitTagAsAbility.Stealth (27) MUST NEVER leak via VisibilityMap alone:
                    // SeatBattleSight.Sees requires Battle.DetectionMap (intersected with VisibilityMap + ExplorationMap)
                    // when IsStealth != false, AND ParticipantWalls.IsDetected checks GetDetectedAndAliveBattleUnitAt.
                    if (!sight.Sees(row) || !ParticipantWalls.IsDetected(l1Snapshot.LiveBattle, viewerEmpireIndex, row)) continue;
                }
                bool? isWildlife = !isOwn && SandboxAccess.IsLesserEmpireIndex(row.EmpireIndex) == true ? (bool?)true : null;
                if (row.OnField && !row.IsDead && !row.IsUndeployed && row.BattleUnitGuid != 0 &&
                    (worldVisible || battleOnly) && row.TileIndex >= 0 && row.Column >= 0 && row.Row >= 0)
                    projected.Add(ProjectBattleContact(row, isOwn, battleOnly));
                var observation = new BattleReportUnitDto
                {
                    BattleUnitGuid = isOwn ? row.BattleUnitGuid : 0,
                    UnitGuid = isOwn ? row.UnitGuid : 0, ArmyGuid = isOwn ? row.ArmyGuid : 0,
                    EmpireIndex = row.EmpireIndex, IsWildlife = isWildlife, DefinitionName = row.DefinitionName ?? string.Empty,
                    VisibleGroupRole = isOwn ? null : BattleReportL1Reader.ObservedGroup(l1Snapshot.LiveBattle,row.EmpireIndex),
                    LocalizedName = LocalizeBattleUnitDefinition(row.DefinitionKey),
                    BattleEntityDefinitionName = row.BattleEntityDefinitionName ?? string.Empty,
                    BattleUnitState = row.UnitState ?? string.Empty,
                    TileIndex = row.TileIndex, Column = row.Column, Row = row.Row,
                    CombatStrength = row.CombatStrength, CombatStrengthExact = row.CombatStrengthExact,
                    HealthMax = row.HealthMax, HealthRatio = row.HealthRatio,
                    AttackDamage = row.AttackDamage, UnitsKilled = row.UnitsKilled, IsDead = row.IsDead,
                    CanMove = isOwn ? (bool?)row.CanMove : null, CanAttack = isOwn ? (bool?)row.CanAttack : null, IsRangedUnit = row.IsRangedUnit,
                    ViewerTurn = isOwn && row.FillOk ? BattleReportL1Reader.ReadViewerUnitTurn(row.ReportInfo,row.CannotAttackUnits,row.OwnRoundActions) : null,
                    IsUndeployed = row.IsUndeployed, IsFortified = row.IsFortified, AtSea = row.AtSea,
                    IsStealth = BattleReportL1Reader.ReadUnitStealthTrait(row),
                    IsEmbarked = row.IsEmbarked, IsLandUnit = row.IsLandUnit,
                    IsVisibleToViewer = true
                };
                if (!isOwn) BattleObservation.Remember(observation,row.BattleUnitGuid);
                reportDto.Units.Add(observation);
            }
            // Use complete per-entity rows. Multiple units may legitimately share a
            // staging cell. Never transfer HP, damage, kills or anti-air across identities.
            if (current && l1Snapshot.UnitRowsRead)
            {
                battle.BattleUnits.Clear();
                battle.BattleUnits.AddRange(projected);
            }
            else if (tactical) battle.BattleUnits.RemoveAll(u => u.EmpireIndex != viewerEmpireIndex);
        }

        /// <summary>B-H3: foreign rows require the engine fill, a deployed (not pre-deployment/reserve) state and a
        /// viewer-visible world tile. Hidden armies are handled separately by the <c>StealthAncillary.IsCollectionInvisible</c> set.</summary>
        private static bool IsForeignBattleUnitRowViewable(BattleReportL1UnitRow row, GameSnapshot gameSnap, int viewerEmpireIndex)
        {
            if (row == null || !row.OnField || row.IsUndeployed || row.TileIndex < 0 || gameSnap == null) return false;
            if (gameSnap.VisibilityMap == null || row.TileIndex >= gameSnap.VisibilityMap.Length ||
                gameSnap.ExplorationMap == null || row.TileIndex >= gameSnap.ExplorationMap.Length ||
                !gameSnap.IsPositionExploredFor(row.TileIndex, viewerEmpireIndex)) return false;
            return gameSnap.IsPositionVisibleFor(row.TileIndex, viewerEmpireIndex);
        }

        private static BattleUnitDto ProjectBattleContact(BattleReportL1UnitRow row, bool own, bool battleOnly)
        {
            float? Known(float? n) => n is float value && value>=0 && !float.IsInfinity(value) ? n : null;
            bool? isWildlife = !own && SandboxAccess.IsLesserEmpireIndex(row.EmpireIndex) == true ? (bool?)true : null;
            return new BattleUnitDto
            {
                OwnBattleUnitGuid = own && row.BattleUnitGuid != 0 ? (ulong?)row.BattleUnitGuid : null,
                EmpireIndex = row.EmpireIndex, IsWildlife = isWildlife, State = row.UnitState,
                TileIndex = row.TileIndex, Column = row.Column, Row = row.Row,
                IsVisibleToViewer = true, BattleSightOnly = battleOnly, IsDead = row.IsDead,
                // Caller guarantees this row is either own or already passed Battle.DetectionMap + IsDetected.
                IsStealthUnit = row.IsStealth,
                IsEmbarked = row.IsEmbarked, IsLandUnit = row.IsLandUnit,
                DefinitionName = row.DefinitionName,
                LocalizedName = LocalizeBattleUnitDefinition(row.DefinitionKey),
                CombatHealthRatio = Known(row.HealthRatio), TotalHealth = Known(row.HealthMax),
                AttackDamage = Known(row.AttackDamage), UnitsKilled = Known(row.UnitsKilled),
                AntiAirCombatStrength = row.AntiAirCombatStrength
            };
        }

        private static string LocalizeBattleUnitDefinition(StaticString definitionName)
        {
            return StaticString.IsNullOrEmpty(definitionName) ? string.Empty : LocalizationResolver.LocalizeConstructible(definitionName);
        }

        internal static bool ObservedBattleContact(BattleReportL1Snapshot live, SeatBattleSight sight,
            GameSnapshot game, int viewer, BattleReportL1UnitRow row)
        {
            if (row.EmpireIndex==viewer)return true;
            if (live.SimulationBattleState!="ContenderRound" || !row.FillOk || row.BattleUnitGuid==0 ||
                row.EmpireIndex<0 || row.UnitState!="Deployed" || !sight.Sees(row) ||
                !ParticipantWalls.IsDetected(live.LiveBattle,viewer,row))return false;
            // Militia can be a tactical contact without any strategic army record.
            // An actual strategic parent must also pass seat-specific concealment.
            if (row.ArmyGuid!=0 && BuildBattleArmyLookup(game).TryGetValue(row.ArmyGuid,out var army))
                return army.EmpireIndex==row.EmpireIndex && !IsArmyInvisibleToViewer(army,viewer);
            return true;
        }

        /// <summary>Viewer-side AI army lookup by simulation GUID (major + minor + lesser armies).</summary>
        private static Dictionary<ulong, AIArmy> BuildBattleArmyLookup(GameSnapshot gameSnap)
        {
            var result = new Dictionary<ulong, AIArmy>();
            if (gameSnap?.Empires == null) return result;
            for (int e = 0; e < gameSnap.Empires.Length; e++)
            {
                var empire = gameSnap.Empires[e];
                if (empire?.Armies == null) continue;
                for (int a = 0; a < empire.Armies.Length; a++)
                {
                    var army = empire.Armies[a];
                    if (army == null || army.SimulationEntityGUID == 0UL) continue;
                    result[army.SimulationEntityGUID] = army;
                }
            }
            return result;
        }

        /// <summary>v0.6.5 (P1-6 / SRC-010): own-army unit-tag capabilities from the AI-side
        /// authoritative array; each non-None tag becomes <c>Tag:AtLeastOne|EveryUnit</c>. Foreign armies
        /// never reach this method and are cleared centrally by <see cref="ForeignArmyDesensitizer"/>.</summary>
        private static void PopulateOwnArmyAvailableUnitTags(ArmyCompleteState dto, AIArmy army)
        {
            if (dto == null || army == null) return;
            UnitTagAvailability[] availability;
            try { availability = army.UnitTagAsAbilityAvailability; }
            catch { availability = null; }
            if (availability == null || availability.Length == 0) return;
            int count = System.Math.Min(availability.Length, (int)UnitTagAsAbility.Count);
            for (int i = 1; i < count; i++) // index 0 is UnitTagAsAbility.None
            {
                UnitTagAvailability value;
                try { value = availability[i]; }
                catch { CaptureDiagnostics.Unavailable(); continue; }
                if (value == UnitTagAvailability.None) continue;
                var tag = (UnitTagAsAbility)i;
                if (tag == UnitTagAsAbility.None || tag == UnitTagAsAbility.Count) continue;
                dto.AvailableUnitTags.Add(tag.ToString() + ":" + value.ToString());
            }
        }
    }

    /// <summary>Raw L1 per-unit report values (no FoW decision yet).</summary>
    internal sealed class BattleReportL1UnitRow
    {
        public bool FillOk;
        public object ReportInfo;
        public ulong BattleUnitGuid, UnitGuid, ArmyGuid;
        public bool? CannotAttackUnits;
        public EngineFlags OwnRoundActions;
        public int EmpireIndex = -1;
        public StaticString DefinitionKey;
        public string DefinitionName = string.Empty;
        public string BattleEntityDefinitionName = string.Empty;
        public string UnitState = string.Empty;
        public bool OnField;
        public int TileIndex = -1, Column = -1, Row = -1;
        public float? CombatStrength, HealthMax, HealthRatio, AttackDamage, UnitsKilled;
        public decimal? CombatStrengthExact;
        public bool IsDead, IsUndeployed;
        public bool? IsRangedUnit, IsFortified, AtSea;
        public bool? CanMove, CanAttack;
        public float? AntiAirCombatStrength;
        public bool? IsStealth, IsEmbarked, IsLandUnit;
    }

    /// <summary>One battle-side summary (<c>Interop.BattleReportGroupInfo</c>).</summary>
    internal sealed class BattleReportL1GroupSnapshot
    {
        public string Role = string.Empty;
        public int LeaderEmpireIndex = -1;
        public ulong ArmyGuid;
        public int[] ThirdPartyReinforcementEmpireIndexes;
    }

    /// <summary>Read-only extract of the L1 <c>Simulation.Battle.BattleReport</c> for one battle.</summary>
    internal sealed class BattleReportL1Snapshot
    {
        // Kept local to this extraction, never serialized into the player snapshot.
        public object LiveBattle;
        public bool ReportAvailable, UnitRowsRead, FillReportInfoAvailable, OwnRowMissing;
        public bool? WaitingForThirdPartyReinforcement;
        public bool? CanHumanInstantResolve, IsAmbush;
        public BattleViewerTurnDto ViewerTurn;
        public int? CurrentRound, MaximumRoundPerTurn;
        public string SimulationBattleState = string.Empty;
        public int AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, AttackerTileIndex = -1, DefenderTileIndex = -1;
        public BattleReportL1GroupSnapshot Attacker, Defender;
        public List<BattleReportL1UnitRow> Units = new List<BattleReportL1UnitRow>();
    }

    /// <summary>
    /// Cached read-only reflection over the L1 battle simulation: <c>Sandbox.BattleRepository.Battles</c>
    /// -&gt; <c>Simulation.Battle</c> -&gt; <c>Battle.BattleReport</c> / <c>Battle.AllUnits</c> -&gt;
    /// <c>Simulation.BattleUnit.FillReportInfo(BattleReportUnitInfo&amp;)</c>. Same access pattern as
    /// <see cref="BattleRoundReader"/>: members are resolved once and every read is guarded, so a game
    /// build change degrades to "unavailable" instead of throwing inside snapshot extraction.
    /// </summary>
    internal static partial class BattleReportL1Reader
    {
        private static readonly object InitGate = new object();
        private static volatile bool _initDone;
        private static volatile bool _initFailed;

        private static Type _sandboxType, _battleRepositoryType, _battleType, _battleUnitType, _reportType, _unitInfoType;
        private static FieldInfo _fiBattleRepository, _fiBattles, _fiBattleGuid, _fiCurrentRound, _fiBattleReport, _fiAllUnits;
        private static PropertyInfo _piBattleUnitEmpireIndex;
        private static MethodInfo _miOwnHasUnitTag;
        private static FieldInfo _fiOwnRoundFlags;
        private static MethodInfo _miFillReportInfo;

        private static readonly Dictionary<string, FieldInfo> ReportFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private static readonly Dictionary<string, FieldInfo> GroupFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private static readonly Dictionary<string, FieldInfo> UnitInfoFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private static readonly Dictionary<string, FieldInfo> BattleUnitFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

        private static readonly string[] ReportFieldNames =
        {
            "MaximumRoundPerTurn", "WaitingForThirdPartyReinforcement", "CanHumanInstantResolve", "IsAmbush",
            "BattleGuid", "SimulationBattleState", "AttackerEmpireIndex", "DefenderEmpireIndex", "AttackerTileIndex",
            "DefenderTileIndex", "Attacker", "Defender"
        };
        private static readonly string[] GroupFieldNames = { "Role", "LeaderEmpireIndex", "ArmyGuid", "ThirdPartyReinforcementEmpireIndexes" };
        private static readonly string[] UnitInfoFieldNames =
        {
            "BattleUnitGuid", "UnitGuid", "ArmyGuid", "EmpireIndex", "WorldPosition", "UnitDefinitionName",
            "BattleEntityDefinitionName", "CombatStrength", "HealthMax", "HealthRatio", "AttackDamage",
            "UnitsKilled", "IsDead", "CanMove", "CanAttack", "IsRangedUnit", "IsUndeployed", "IsFortified",
            "AtSea", "IsStealth", "BattleUnitState", "LandSpeed", "NavalSpeed", "MovementRatio", "AttackRange",
            "VisionRange", "IsTurnFinished", "IsImmobile", "BaseStrength", "DamageResistance",
            "VeterancyLevel", "IgnoreLineOfSight", "IsBreachUnit"
        };
        private static readonly string[] BattleUnitFieldNames = { "Unit", "GUID" };

        public static bool ReflectionAvailable
        {
            get { EnsureInit(); return !_initFailed; }
        }

        /// <summary>Reads the report snapshot of the active L1 battle with <paramref name="battleGuid"/>.
        /// Returns false only when the repository/battle object cannot be resolved; a battle without a
        /// readable report returns true with <see cref="BattleReportL1Snapshot.ReportAvailable"/> false.</summary>
        public static bool TryRead(ulong battleGuid, int viewerEmpireIndex, out BattleReportL1Snapshot snapshot, bool includeEligibilityButtons = true)
        {
            snapshot = null;
            if (battleGuid == 0UL || !EnsureInit()) return false;
            try
            {
                object repository = _fiBattleRepository.GetValue(null);
                if (repository == null) return false;
                var battles = _fiBattles.GetValue(repository) as IList;
                if (battles == null) return false;

                object battleObject = null;
                for (int i = 0; i < battles.Count; i++)
                {
                    object candidate = battles[i];
                    if (candidate == null) continue;
                    ulong candidateGuid = ReadUlong(candidate, _fiBattleGuid);
                    if (candidateGuid != battleGuid) continue;
                    battleObject = candidate;
                    break;
                }
                if (battleObject == null) return false;

                var result = new BattleReportL1Snapshot { LiveBattle = battleObject, CurrentRound = ReadInteger(battleObject,_fiCurrentRound) };
                object reportObject = ReadRaw(battleObject,_fiBattleReport);
                if (reportObject != null && _reportType != null && _reportType.IsInstanceOfType(reportObject))
                {
                    result.ReportAvailable = true;
                    ReadReportSummary(reportObject, result);
                    result.Attacker = ReadReportGroup(reportObject, R("Attacker"));
                    result.Defender = ReadReportGroup(reportObject, R("Defender"));
                }
                result.ViewerTurn = ReadViewerTurn(battleObject, viewerEmpireIndex, includeEligibilityButtons);
                ReadBattleUnits(battleObject, result,viewerEmpireIndex);
                ReadReserveQueues(result,viewerEmpireIndex);
                snapshot = result;
                return true;
            }
            catch (Exception e)
            {
                NoteReportReadFailure("Snapshot",e);
                snapshot = null;
                return false;
            }
        }

        private static void ReadReportSummary(object reportObject, BattleReportL1Snapshot result)
        {
            result.MaximumRoundPerTurn = ReadStaticIntConstant(R("MaximumRoundPerTurn"));
            result.WaitingForThirdPartyReinforcement = ReadBool(reportObject, R("WaitingForThirdPartyReinforcement"));
            result.CanHumanInstantResolve = ReadRaw(reportObject, R("CanHumanInstantResolve")) as bool?;
            result.IsAmbush = ReadRaw(reportObject, R("IsAmbush")) as bool?;
            result.SimulationBattleState = ReadEnumName(reportObject, R("SimulationBattleState"));
            result.AttackerEmpireIndex = ReadInt(reportObject, R("AttackerEmpireIndex"), -1);
            result.DefenderEmpireIndex = ReadInt(reportObject, R("DefenderEmpireIndex"), -1);
            result.AttackerTileIndex = ReadInt(reportObject, R("AttackerTileIndex"), -1);
            result.DefenderTileIndex = ReadInt(reportObject, R("DefenderTileIndex"), -1);
        }

        private static BattleReportL1GroupSnapshot ReadReportGroup(object reportObject, FieldInfo groupField)
        {
            object groupBox = ReadRaw(reportObject, groupField);
            if (groupBox == null) return null;
            var group = new BattleReportL1GroupSnapshot
            {
                Role = ReadEnumName(groupBox, G("Role")),
                LeaderEmpireIndex = ReadInt(groupBox, G("LeaderEmpireIndex"), -1),
                ArmyGuid = ReadUlong(groupBox, G("ArmyGuid"))
            };
            try { group.ThirdPartyReinforcementEmpireIndexes = ReadRaw(groupBox, G("ThirdPartyReinforcementEmpireIndexes")) as int[]; }
            catch (Exception e) { NoteReportReadFailure("Reinforcement list",e);group.ThirdPartyReinforcementEmpireIndexes = null; }
            return group;
        }

        private static void ReadBattleUnits(object battleObject, BattleReportL1Snapshot result,int viewer)
        {
            var units=ReadRaw(battleObject,_fiAllUnits) as IList;
            if (units == null)return;
            result.UnitRowsRead = true;
            result.FillReportInfoAvailable = _miFillReportInfo != null && _unitInfoType != null;
            if(!result.FillReportInfoAvailable)return;
            for (int i = 0; i < units.Count; i++)
            {
                object battleUnit=units[i];
                if(battleUnit==null)continue;
                int? owner=null;
                try
                {
                    owner=_piBattleUnitEmpireIndex?.GetValue(battleUnit,null) as int?;
                    if(TryReadUnitRow(battleUnit,out var row) && (!owner.HasValue || row.EmpireIndex==owner))
                    {
                        row.AntiAirCombatStrength=ReadBattleAntiAir(battleUnit,row);
                        row.IsEmbarked=ReadBattleUnitIsEmbarked(battleUnit,row);
                        row.IsLandUnit=ReadBattleUnitIsLandUnit(battleUnit,row);
                        if (viewer>=0 && owner==viewer && ReadRaw(battleUnit,_fiOwnRoundFlags) is
                            Amplitude.Mercury.Data.Simulation.BattleUnitAction[] actions && actions.Length>0)
                            row.OwnRoundActions=NativeFlags.Read(actions[0]);
                        if (viewer>=0 && owner==viewer && _miOwnHasUnitTag!=null)
                        {
                            try { row.CannotAttackUnits=_miOwnHasUnitTag.Invoke(battleUnit,new object[]{UnitTagAsAbility.CannotAttack}) as bool?; }
                            catch (Exception e) { NoteReportReadFailure("Own battle unit tag",e); }
                        }
                        result.Units.Add(row);
                        continue;
                    }
                }
                catch (Exception e) { NoteReportReadFailure("Unit projection",e); }
                // Do not let an unread opponent alter any warning, count or status.
                if(viewer>=0 && owner==viewer)result.OwnRowMissing=true;
            }
        }

        private static float? ReadBattleAntiAir(object battleUnit, BattleReportL1UnitRow row)
        {
            try
            {
                if (row.BattleUnitGuid == 0 || ReadUlong(battleUnit, BF("GUID")) != row.BattleUnitGuid ||
                    !(ReadRaw(battleUnit, BF("Unit")) is Amplitude.Framework.Simulation.BaseSimulationEntity unit) ||
                    !unit.TryGetPropertyValue("AntiAirCombatStrength", out FixedPoint value)) return null;
                return NativeValue.Number(value);
            }
            catch (Exception e) { NoteReportReadFailure("Anti-air reading",e); return null; }
        }

        private static bool TryReadUnitRow(object battleUnit, out BattleReportL1UnitRow row)
        {
            row = null;
            if (_miFillReportInfo==null || _unitInfoType==null)return false;
            // A default-initialized struct is not a report. Require the native
            // fill, exact identity, and both live/deployment statuses. Neither
            // status can be recovered from a health amount or a missing tile.
            object[] args = { Activator.CreateInstance(_unitInfoType) };
            _miFillReportInfo.Invoke(battleUnit, args);
            if (args[0]==null || !_unitInfoType.IsInstanceOfType(args[0]))return false;
            row=ReadUnitInfoRow(args[0]);
            if(row==null || row.EmpireIndex<0 || row.BattleUnitGuid==0 ||
                row.BattleUnitGuid!=ReadUlong(battleUnit,BF("GUID")))return false;
            row.FillOk=true;
            return true;
        }

        private static void ApplyWorldPosition(BattleReportL1UnitRow row, object rawWorldPosition)
        {
            if (row == null || !(rawWorldPosition is WorldPosition worldPosition)) return;
            try
            {
                if (!worldPosition.IsWorldPositionValid()) return;
                int tileIndex = worldPosition.ToTileIndex();
                // B-M2: only negative indexes are the "unknown position" sentinel; tile 0 is the legitimate (0,0).
                if (tileIndex < 0) return;
                row.TileIndex = tileIndex;
                row.Column = worldPosition.Column;
                row.Row = worldPosition.Row;
            }
            catch (Exception e) { NoteReportReadFailure("Position",e); }
        }

        private static void ApplyBattleUnitState(BattleReportL1UnitRow row, object rawState)
        {
            if (row == null || rawState == null) return;
            if (rawState is SimBattleUnitState simulationState)
            {
                row.UnitState = simulationState.ToString();
                // B-H3: BeforeBattle is the pre-deployment phase (hidden for foreign rows), not "on the field";
                // only Deployed/Deploying units are actually standing on the battlefield.
                row.OnField = simulationState == SimBattleUnitState.Deployed
                              || simulationState == SimBattleUnitState.Deploying;
                return;
            }
            row.UnitState = rawState.ToString();
        }

        private static bool EnsureInit()
        {
            if (_initDone) return !_initFailed;
            lock (InitGate)
            {
                if (_initDone) return !_initFailed;
                try
                {
                    _sandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
                    _battleRepositoryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleRepository");
                    _battleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
                    _battleUnitType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleUnit");
                    if (_sandboxType == null || _battleRepositoryType == null || _battleType == null)
                    {
                        _initFailed = true;
                        _initDone = true;
                        return false;
                    }

                    _fiBattleRepository = FindField(_sandboxType, "BattleRepository");
                    _fiBattles = FindField(_battleRepositoryType, "Battles");
                    _fiBattleGuid = FindField(_battleType, "GUID");
                    _fiCurrentRound = FindField(_battleType, "CurrentRound");
                    _fiBattleReport = FindField(_battleType, "BattleReport");
                    _fiAllUnits = FindField(_battleType, "AllUnits");
                    BindViewerTurnFields();

                    _reportType = _fiBattleReport != null ? _fiBattleReport.FieldType : null;
                    if (_reportType != null)
                    {
                        for (int i = 0; i < ReportFieldNames.Length; i++) ReportFields[ReportFieldNames[i]] = FindField(_reportType, ReportFieldNames[i]);
                        var groupType = ReportFields.TryGetValue("Attacker", out var attackerField) && attackerField != null ? attackerField.FieldType : null;
                        if (groupType != null)
                        {
                            for (int i = 0; i < GroupFieldNames.Length; i++) GroupFields[GroupFieldNames[i]] = FindField(groupType, GroupFieldNames[i]);
                        }
                    }

                    if (_battleUnitType != null)
                    {
                        for (int i = 0; i < BattleUnitFieldNames.Length; i++) BattleUnitFields[BattleUnitFieldNames[i]] = FindField(_battleUnitType, BattleUnitFieldNames[i]);
                        _piBattleUnitEmpireIndex = FindProperty(_battleUnitType, "EmpireIndex");
                        _fiOwnRoundFlags=FindField(_battleUnitType,"ActionDoneInRoundFlags");
                        _miOwnHasUnitTag=HarmonyLib.AccessTools.Method(_battleUnitType,"HasUnitTag",new[]{typeof(UnitTagAsAbility)});
                        _miFillReportInfo = FindMethod(_battleUnitType, "FillReportInfo", 1);
                        if (_miFillReportInfo != null)
                        {
                            var parameters = _miFillReportInfo.GetParameters();
                            if (parameters.Length == 1)
                            {
                                var parameterType = parameters[0].ParameterType;
                                _unitInfoType = parameterType != null && parameterType.IsByRef ? parameterType.GetElementType() : parameterType;
                                if (_unitInfoType != null)
                                {
                                    _deployedIdle = FindProperty(_unitInfoType, "IsDeployedAndIdle");
                                    for (int i = 0; i < UnitInfoFieldNames.Length; i++) UnitInfoFields[UnitInfoFieldNames[i]] = FindField(_unitInfoType, UnitInfoFieldNames[i]);
                                }
                            }
                        }
                    }

                    // Core contract: the battle repository + guid lookup must resolve, otherwise the whole
                    // reader degrades to unavailable so callers keep the fail-closed empty DTO mounts.
                    _initFailed = _fiBattleRepository == null || _fiBattles == null || _fiBattleGuid == null;
                }
                catch (Exception e) { NoteReportReadFailure("Member lookup",e);_initFailed = true; }
                _initDone = true;
                return !_initFailed;
            }
        }

        private static FieldInfo R(string name) { return ReportFields.TryGetValue(name, out var field) ? field : null; }
        private static FieldInfo G(string name) { return GroupFields.TryGetValue(name, out var field) ? field : null; }
        private static FieldInfo U(string name) { return UnitInfoFields.TryGetValue(name, out var field) ? field : null; }
        private static FieldInfo BF(string name) { return BattleUnitFields.TryGetValue(name, out var field) ? field : null; }

        // Reflection helpers: manual base-type walk (deterministic, fail-closed).
        private static FieldInfo FindField(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                try
                {
                    var field = current.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    if (field != null) return field;
                }
                catch { CaptureDiagnostics.Unavailable(); /* keep walking */ }
            }
            return null;
        }

        private static PropertyInfo FindProperty(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                try
                {
                    var property = current.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    if (property != null) return property;
                }
                catch { CaptureDiagnostics.Unavailable(); /* keep walking */ }
            }
            return null;
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                try
                {
                    var methods = current.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int i = 0; i < methods.Length; i++)
                    {
                        if (!string.Equals(methods[i].Name, name, StringComparison.Ordinal)) continue;
                        if (parameterCount >= 0 && methods[i].GetParameters().Length != parameterCount) continue;
                        return methods[i];
                    }
                }
                catch { CaptureDiagnostics.Unavailable(); /* keep walking */ }
            }
            return null;
        }

        // Preserve native zero, false and pre-round -1. Only structural indices
        // and invalid entity identifiers use the protocol's explicit sentinels.
        private static object ReadRaw(object box, FieldInfo field)
        {
            if (box == null || field == null) return null;
            try { return field.GetValue(box); }
            catch (Exception e) { NoteReportReadFailure("Field "+field.Name,e);return null; }
        }

        private static int? ReadInteger(object box,FieldInfo field)
        {
            object raw=ReadRaw(box,field);
            if (raw is int n)return n;
            if (raw is byte b)return b;
            if (raw is short s)return s;
            return null;
        }

        private static int ReadInt(object box, FieldInfo field, int fallback) =>
            ReadInteger(box,field) ?? fallback;

        private static bool? ReadBool(object box,FieldInfo field) => ReadRaw(box,field) as bool?;

        private static int? ReadCount(object box,FieldInfo field)
        {
            int? reading=ReadInteger(box,field);
            return reading>=0 ? reading : null;
        }

        private static ulong ReadUlong(object box, FieldInfo field)
        {
            object raw = ReadRaw(box, field);
            return raw is SimEntityGuid guid ? (ulong)guid : raw is ulong ulongValue ? ulongValue : 0UL;
        }

        private static float? ReadFixedPoint(object box,FieldInfo field)
        {
            var value=ReadRaw(box,field);
            if(value is FixedPoint number)return NativeValue.Number(number);
            return value is float legacy && !float.IsInfinity(legacy) && !float.IsNaN(legacy) ? (float?)legacy : null;
        }

        private static StaticString ReadStaticStringValue(object box, FieldInfo field)
        {
            return ReadRaw(box, field) is StaticString staticString ? staticString : StaticString.Empty;
        }

        private static string ReadEnumName(object box, FieldInfo field)
        {
            object raw = ReadRaw(box, field);
            return raw == null ? string.Empty : raw.ToString();
        }

        private static int? ReadStaticIntConstant(FieldInfo field)
        {
            if (field==null || !field.IsStatic)return null;
            try
            {
                var value=field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null);
                return value is int n && n>=0 ? (int?)n : null;
            }
            catch (Exception e) { NoteReportReadFailure("Round limit",e); return null; }
        }

        // Operator-only diagnostics, bounded to one entry per code-defined
        // reader. Never include exception messages, hidden identities or counts.
        private static readonly HashSet<string> LoggedReadFailures=new HashSet<string>();
        internal static void NoteReportReadFailure(string reader,Exception error)
        {
            lock(LoggedReadFailures)
                if(!LoggedReadFailures.Add(reader))return;
            Plugin.Log?.LogWarning("[Battle report] "+reader+" unavailable ("+error.GetType().Name+").");
        }
    }
}
