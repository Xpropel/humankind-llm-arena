using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using ReportAction = Amplitude.Mercury.Interop.BattleReportActionTypes;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class BattleReportL1Reader
    {
        private static FieldInfo _turn, _phase, _confirmationReady, _deploymentReady, _unstackReady;
        private static PropertyInfo _deployedIdle;
        private static MethodInfo _tryGetContender, _withdrawalCheck, _isNavalBattle, _miBattleUnitIsEmbarked;
        private static FieldInfo _withdrawingGroup, _fiUnitDefinition;
        private static PropertyInfo _piUnitDefSpawnType;
        private static FieldInfo _arena, _battleTileType;
        private static MethodInfo _getTileAtPosition;
        private static FieldInfo _contenderEmpire, _forceAI, _instant, _deployedCount, _continueSiege;
        private static FieldInfo _warSupportWonByUnits, _warSupportLossByUnits;

        private static void BindViewerTurnFields()
        {
            BindViewerPhaseFields();
            _turn = FindField(_battleType, "CurrentTurn");
            _phase = FindField(_battleType, "BattleState");
            _withdrawalCheck=FindMethod(_battleType,"GetRetreatFailureFlags",1);
            _isNavalBattle=_battleType==null?null:HarmonyLib.AccessTools.Method(_battleType,"IsNavalBattle",new[]{_battleType});
            _miBattleUnitIsEmbarked = _battleUnitType == null ? null : FindMethod(_battleUnitType, "IsEmbarked", 0);
            var unitField = _battleUnitType == null ? null : FindField(_battleUnitType, "Unit");
            _fiUnitDefinition = unitField == null ? null : FindField(unitField.FieldType, "UnitDefinition");
            _piUnitDefSpawnType = _fiUnitDefinition == null ? null : FindProperty(_fiUnitDefinition.FieldType, "SpawnType");
            _withdrawingGroup=FindField(_battleType,"MidBattleRetreatingGroup");
            _arena = FindField(_battleType, "Arena");
            _getTileAtPosition = _arena == null ? null : HarmonyLib.AccessTools.Method(_arena.FieldType, "GetTileAtPosition", new[] { typeof(int) });
            _battleTileType = _getTileAtPosition == null ? null : FindField(_getTileAtPosition.ReturnType, "TileType");
            _confirmationReady = FindField(_battleType, "ConfirmationReadyByEmpire");
            _deploymentReady = FindField(_battleType, "DeploymentReadyByEmpire");
            _unstackReady = FindField(_battleType, "UnstackReadyByEmpire");
            _tryGetContender = FindMethod(_battleType, "TryGetContender", 2);
            var contender = _tryGetContender?.GetParameters()[1].ParameterType.GetElementType();
            _contenderEmpire = FindField(contender, "EmpireIndex");
            _forceAI = FindField(contender, "ForceAIControl");
            _continueSiege = FindField(contender, "WantToContinueSieging");
            _instant = FindField(contender, "WantsInstantResolve");
            _deployedCount = FindField(contender, "DeployedUnitThisRound");
            _warSupportWonByUnits = FindField(contender, "WarSupportWonByUnits");
            _warSupportLossByUnits = FindField(contender, "WarSupportLossByUnits");
        }

        // The AI snapshot can keep confirmation-phase eligibility into a naval round.
        // Use the same per-player check as RequestCanRetreatBattle, including the
        // active phase and the game's own first-turn/round/scenario restrictions.
        internal static string WithdrawalFlags(object battle,int viewer)
        {
            if (battle==null || viewer<0 || _withdrawalCheck==null)return null;
            try
            {
                object flags=_withdrawalCheck.Invoke(battle,new object[]{viewer});
                return flags is Amplitude.Mercury.Interop.BattleRetreatFailureFlags f ? f.ToString() : null;
            }
            catch (System.Exception e) { NoteReportReadFailure("Withdrawal",e);return null; }
        }

        internal static void BindWithdrawal(BattleCompleteState b,object battle,int me)
        {
            var t=b.ViewerTurn;
            if (me<0 || t?.EmpireIndex<0 || t?.EmpireIndex!=me || !TacticalGuard.Participant(b,me) ||
                b.IsFinished || b.BattleState!=t.BattleState) return;
            if (ReadUlong(battle, _fiBattleGuid) != b.BattleGuid || b.BattleGuid == 0 ||
                ReadEnumName(battle, _phase) != t.BattleState) return;
            if (!b.IsNavalBattle.HasValue && _isNavalBattle != null && _isNavalBattle.IsStatic)
            {
                try { b.IsNavalBattle = _isNavalBattle.Invoke(null, new[] { battle }) as bool?; }
                catch (System.Exception e) { NoteReportReadFailure("IsNavalBattle", e); }
            }
            if (!b.IsWaterBattle.HasValue && b.IsNavalBattle.HasValue)
                b.IsWaterBattle = b.IsNavalBattle;
            bool leader=b.AttackerEmpireIndex==me || b.DefenderEmpireIndex==me;
            bool show=leader && BattleViewerProjection.RetreatVisible(b,me);
            string flags = show ? WithdrawalFlags(battle,me) : null;
            if (!string.IsNullOrEmpty(flags))
            {
                if (b.AttackerEmpireIndex==me)b.AttackerRetreatFailures=flags;
                else b.DefenderRetreatFailures=flags;
            }
            if (_withdrawingGroup!=null && b.BattleState=="ContenderRound")
            {
                string role=ReadEnumName(battle,_withdrawingGroup);
                // StartMidBattleRetreat copies GetBattleGroup(empire).Role. A sortie
                // reverses the current attacker and defender without swapping those groups.
                if (role=="None") t.OwnRetreatInProgress=false;
                else if ((role=="Attacker" || role=="Defender") &&
                    (t.OwnGroupRole=="Attacker" || t.OwnGroupRole=="Defender"))
                    t.OwnRetreatInProgress=role==t.OwnGroupRole;
            }
            if (!leader)return;
            BattleViewerProjection.BindWithdrawalOptions(b, me,
                show ? OwnBattleEligibility.Retreat(me, b.BattleGuid) : null, OwnBattleEligibility.Surrender(me, b.BattleGuid));
        }

        // Confirmation and retreat can arrive in the same native phase.
        // Re-read the player's own dictionary at the final dispatch boundary.
        internal static bool CurrentRetreatWindow(BattleCompleteState previous,object battle,int viewer)
        {
            if (battle==null || viewer<0 || !EnsureInit() || !BattleViewerProjection.RetreatVisible(previous,viewer) ||
                previous.ViewerTurn?.OwnContenderVerified!=true || ReadUlong(battle,_fiBattleGuid)!=previous.BattleGuid ||
                ReadEnumName(battle,_phase)!=previous.BattleState ||
                !(ReadInteger(battle,_turn) is int liveTurn) || liveTurn<0 || previous.ViewerTurn.CurrentTurn<0 ||
                liveTurn!=previous.ViewerTurn.CurrentTurn ||
                !BattlePhase.MatchesRound(previous.BattleState,ReadInteger(battle,_fiCurrentRound),previous.CurrentRound))
                return false;
            return previous.BattleState==BattlePhase.StateContenderRound ||
                ReadViewerReady(battle,_confirmationReady,viewer)==false;
        }

        private static BattleViewerTurnDto ReadViewerTurn(object battle, int viewer, bool includeEligibilityButtons = true)
        {
            if (viewer < 0) return null;
            var turn = new BattleViewerTurnDto
            {
                EmpireIndex = viewer,
                PlayerControlEnabled = LlmTurnBarrierController.HasBattleInput(viewer),
                RequireManualBattles = LlmTurnBarrierController.IsManualBattleSeat(viewer),
                CurrentTurn = ReadInt(battle, _turn, -1),
                BattleState = ReadEnumName(battle, _phase),
                DeploymentReady = ReadViewerReady(battle, _deploymentReady, viewer),
                UnstackReady = ReadViewerReady(battle, _unstackReady, viewer)
            };
            ReadViewerPhase(battle, turn);
            // Read only this participant's settings. Never publish other contenders' choices.
            if (_tryGetContender == null) return turn;
            try
            {
                object[] args = { viewer, null };
                if (_tryGetContender.Invoke(battle, args) is bool found && found &&
                    ReadInt(args[1], _contenderEmpire, -1) == viewer)
                {
                    turn.OwnContenderVerified = true;
                    turn.OwnConfirmationReady = ReadViewerReady(battle, _confirmationReady, viewer);
                    turn.ForceAIControl = ReadRaw(args[1], _forceAI) as bool?;
                    turn.AutoDeploy = ReadOwnAutoDeploy(viewer);
                    turn.WantsToContinueSiege = ReadRaw(args[1], _continueSiege) as bool?;
                    turn.WantsInstantResolve = ReadRaw(args[1], _instant) as bool?;
                    turn.DeployedUnitThisRound = ReadCount(args[1], _deployedCount);
                    turn.OwnWarSupportWonByUnitsExact = ReadRaw(args[1], _warSupportWonByUnits) is FixedPoint wsWon
                        ? NativeValue.Exact(wsWon)
                        : null;
                    turn.OwnWarSupportLossByUnitsExact = ReadRaw(args[1], _warSupportLossByUnits) is FixedPoint wsLoss
                        ? NativeValue.Exact(wsLoss)
                        : null;
                    if (includeEligibilityButtons)
                        OwnBattleEligibility.ReadButtons(viewer, ReadUlong(battle, _fiBattleGuid), turn);
                    else if (turn.BattleState == Amplitude.Mercury.Interop.BattleState.Result.ToString() ||
                        turn.BattleState == Amplitude.Mercury.Interop.BattleState.ResultAcknowledge.ToString())
                        turn.NativeResultPresentationActive = RenderModeController.NativeBattleResultPresentation();
                }
            }
            catch (System.Exception e) { NoteReportReadFailure("Contender controls",e); }
            return turn;
        }

        private static bool? ReadOwnAutoDeploy(int viewer)
        {
            try
            {
                var own = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (own == null || !(HarmonyLib.AccessTools.Field(own.GetType(), "Index")?.GetValue(own) is int index) ||
                    index < 0 || index != viewer) return null;
                return HarmonyLib.AccessTools.Field(own.GetType(), "BattleAutoDeployment")?.GetValue(own) as bool?;
            }
            catch (System.Exception e) { NoteReportReadFailure("Auto-deploy",e);return null; }
        }

        private static bool? ReadViewerReady(object battle, FieldInfo field, int viewer)
        {
            var values = ReadRaw(battle, field) as Dictionary<int, bool>;
            if (values != null && values.TryGetValue(viewer, out bool value)) return value;
            return null;
        }

        // Read the participant's entries from the retained native log. This is an action count,
        // never an order ID or a claim that a particular player command caused an event.
        internal static void ReadOwnEnds(BattleReportDto dto,object live,int me)
        {
            if (live==null || dto?.Units==null || !dto.Available || me<0 || _fiBattleReport==null)return;
            if (!(_fiBattleReport.GetValue(live) is Amplitude.Mercury.Interop.BattleReport report))return;
            var events=report.BattleActions;
            int count=report.BattleActionCount;
            if (events==null || count<0 || count>events.Length)return;
            var own=new Dictionary<(ulong,ulong),(int Ends,int Direct,int Moving)>();
            foreach (var u in dto.Units)
            {
                if (u?.EmpireIndex!=me || u.ViewerTurn==null || u.BattleUnitGuid==0 || u.UnitGuid==0)continue;
                var key=(u.BattleUnitGuid,u.UnitGuid);
                if (own.ContainsKey(key))return;
                own.Add(key,(0,0,0));
            }
            int roundEnds=0;
            for (int i=0;i<count;i++)
            {
                var ev=events[i];
                if (ev.Type==ReportAction.EndEmpireRound)
                {
                    if (ev.EmpireIndex==me)roundEnds++;
                    continue;
                }
                if (ev.Type==ReportAction.UnitEndTurn)
                {
                    if (ev.BattleUnitInfo==null || ev.BattleUnitInfo.Length!=1)continue;
                    var fin=ev.BattleUnitInfo[0];
                    if (fin.EmpireIndex!=me || !fin.IsTurnFinished)continue;
                    var key=((ulong)fin.BattleUnitGuid,(ulong)fin.UnitGuid);
                    if (own.TryGetValue(key,out var counters))own[key]=(counters.Ends+1,counters.Direct,counters.Moving);
                    continue;
                }
                bool moving=ev.Type==ReportAction.UnitMoveAndAttack;
                if (ev.EmpireIndex!=me || !moving && ev.Type!=ReportAction.UnitAttack)continue;
                // ExecuteMoveAndAttack adds a wrapper even if movement failed or stopped early.
                // Only its second child can establish an actual attack.
                if (moving)
                {
                    if (ev.ChildrenCount<1 || ev.Children==null || ev.ChildrenCount>ev.Children.Length)return;
                    if (ev.ChildrenCount<2 || ev.Children[1].Type!=ReportAction.UnitAttack)continue;
                }
                var attack=moving?ev.Children[1]:ev;
                if (attack.EmpireIndex!=me || (ulong)attack.EntityGUID!=(ulong)ev.EntityGUID ||
                    attack.BattleUnitInfo==null || attack.BattleUnitInfo.Length==0)return;
                // Entry 0 is filled by the attacking unit. Do not read the defender,
                // AdditionalData (target identifier), visibility layers or global action IDs.
                var row=attack.BattleUnitInfo[0];
                if (row.EmpireIndex!=me || (ulong)row.BattleUnitGuid!=(ulong)attack.EntityGUID)return;
                var id=((ulong)row.BattleUnitGuid,(ulong)row.UnitGuid);
                if (own.TryGetValue(id,out var n))
                    own[id]=moving?(n.Ends,n.Direct,n.Moving+1):(n.Ends,n.Direct+1,n.Moving);
            }
            if (report.BattleActionCount!=count || !ReferenceEquals(report.BattleActions,events) ||
                !ReferenceEquals(_fiBattleReport.GetValue(live),report))return;
            dto.OwnEndRoundCount=roundEnds;
            foreach (var u in dto.Units)
                if (u?.EmpireIndex==me && u.ViewerTurn!=null && own.TryGetValue((u.BattleUnitGuid,u.UnitGuid),out var n))
                {
                    u.ViewerTurn.EndUnitOrderCount=n.Ends;
                    u.ViewerTurn.AttackCount=n.Direct;
                    u.ViewerTurn.MoveAttackCount=n.Moving;
                }
        }

        // Current viewer only. Use the game's public idle predicate instead of guessing an
        // order ID sentinel or exporting an internal order handle. Null means unreadable.
        internal static BattleViewerUnitTurnDto ReadViewerUnitTurn(object info,bool? cannotAttackUnits,EngineFlags roundActions)
        {
            // Missing action flags never grant eligibility. Other independently
            // read attributes on a verified own unit remain useful to the player.
            if (info == null) return null;
            var turn = new BattleViewerUnitTurnDto
            {
                LandSpeed = ReadRaw(info, U("LandSpeed")) is int landSpeed && landSpeed >= 0 && landSpeed < int.MaxValue ? (int?)landSpeed : null,
                NavalSpeed = ReadRaw(info, U("NavalSpeed")) is int navalSpeed && navalSpeed >= 0 && navalSpeed < int.MaxValue ? (int?)navalSpeed : null,
                MovementRatio = ReadFixedPoint(info, U("MovementRatio")),
                BaseStrength = ReadFixedPoint(info, U("BaseStrength")),
                BaseStrengthExact = ReadRaw(info,U("BaseStrength")) is FixedPoint strength ? NativeValue.Exact(strength) : null,
                DamageResistance = ReadFixedPoint(info, U("DamageResistance")),
                VeterancyLevel = ReadFixedPoint(info, U("VeterancyLevel")),
                IgnoreLineOfSight = ReadRaw(info, U("IgnoreLineOfSight")) as bool?,
                CannotAttackUnits = cannotAttackUnits,
                OwnRoundActions = roundActions,
                IsBreachUnit = ReadRaw(info, U("IsBreachUnit")) as bool?,
                AttackRange = ReadFixedPoint(info, U("AttackRange")),
                VisionRange = ReadFixedPoint(info, U("VisionRange")),
                IsTurnFinished = ReadRaw(info, U("IsTurnFinished")) as bool?,
                IsImmobile = ReadRaw(info, U("IsImmobile")) as bool?
            };
            try { turn.IsDeployedAndIdle = _deployedIdle?.GetValue(info, null) as bool?; }
            catch (System.Exception e) { NoteReportReadFailure("Unit readiness",e); }
            return turn;
        }

        // UnitTagAsAbility.Stealth (27) is a static unit trait, never a visibility override.
        // Foreign stealth units MUST pass SeatBattleSight.Sees(row) (Battle.DetectionMap intersected
        // with VisibilityMap and ExplorationMap) AND ParticipantWalls.IsDetected (GetDetectedAndAliveBattleUnitAt).
        internal static bool? ReadUnitStealthTrait(BattleReportL1UnitRow row) => row?.IsStealth;

        internal static bool? ReadBattleUnitIsEmbarked(object battleUnit, BattleReportL1UnitRow row)
        {
            if (battleUnit == null || row == null || row.BattleUnitGuid == 0UL ||
                row.IsUndeployed || row.TileIndex < 0 || _miBattleUnitIsEmbarked == null)
                return null;
            try
            {
                if (ReadUlong(battleUnit, BF("GUID")) != row.BattleUnitGuid) return null;
                return _miBattleUnitIsEmbarked.Invoke(battleUnit, null) as bool?;
            }
            catch (System.Exception e) { NoteReportReadFailure("IsEmbarked", e); return null; }
        }

        internal static bool? ReadBattleUnitIsLandUnit(object battleUnit, BattleReportL1UnitRow row)
        {
            if (battleUnit == null || row == null || row.BattleUnitGuid == 0UL ||
                _fiUnitDefinition == null || _piUnitDefSpawnType == null)
                return null;
            try
            {
                if (ReadUlong(battleUnit, BF("GUID")) != row.BattleUnitGuid) return null;
                object unit = ReadRaw(battleUnit, BF("Unit"));
                if (unit == null) return null;
                object unitDef = _fiUnitDefinition.GetValue(unit);
                if (unitDef == null) return null;
                object rawSpawnType = _piUnitDefSpawnType.GetValue(unitDef, null);
                if (rawSpawnType == null || (!rawSpawnType.GetType().IsEnum && !(rawSpawnType is int)))
                    return null;
                int spawnType = System.Convert.ToInt32(rawSpawnType, System.Globalization.CultureInfo.InvariantCulture);
                return BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(spawnType);
            }
            catch (System.Exception e) { NoteReportReadFailure("UnitDefinition.SpawnType", e); return null; }
        }

        // Reads BattleTile.TileType (BattleTileTypeFlag) strictly for tiles present in BOTH
        // viewer-visible world tiles (VisibleArenaTiles) AND SeatBattleSight.Visible. Never exposes fogged cells.
        internal static List<BattleTileTerrainTagDto> ReadVisibleTileTerrainTags(
            object liveBattle,
            BattleCompleteState battle,
            SeatBattleSight sight)
        {
            if (liveBattle == null || battle?.ViewerTurn?.VisibleArenaTiles == null ||
                sight == null || !sight.VisibilityAvailable ||
                _arena == null || _getTileAtPosition == null || _battleTileType == null ||
                battle.BattleGuid == 0UL || ReadUlong(liveBattle, _fiBattleGuid) != battle.BattleGuid)
                return null;

            try
            {
                object arena = ReadRaw(liveBattle, _arena);
                if (arena == null) return null;
                var visibleTiles = battle.ViewerTurn.VisibleArenaTiles;
                var result = new List<BattleTileTerrainTagDto>();
                var seen = new HashSet<int>();
                for (int i = 0; i < visibleTiles.Count; i++)
                {
                    int tile = visibleTiles[i];
                    if (tile < 0 || !seen.Add(tile) || !sight.Visible.Contains(tile))
                        continue;
                    object cell = _getTileAtPosition.Invoke(arena, new object[] { tile });
                    if (cell == null) continue;
                    object rawFlag = ReadRaw(cell, _battleTileType);
                    int? rawBits = rawFlag != null ? (int?)System.Convert.ToInt32(rawFlag) : null;
                    var tags = BattleTacticalExplainability.DecodeTileTypeFlags(rawBits);
                    if (tags == null) continue;
                    result.Add(new BattleTileTerrainTagDto
                    {
                        TileIndex = tile,
                        RawTileTypeFlags = rawBits,
                        Tags = tags
                    });
                }
                return result;
            }
            catch (System.Exception e)
            {
                NoteReportReadFailure("TileTerrainTags", e);
                return null;
            }
        }

        private static BattleReportL1UnitRow ReadUnitInfoRow(object infoBox)
        {
            if (!(ReadBool(infoBox,U("IsDead")) is bool dead) ||
                !(ReadBool(infoBox,U("IsUndeployed")) is bool undeployed))return null;
            var row = new BattleReportL1UnitRow
            {
                ReportInfo = infoBox,
                BattleUnitGuid = ReadUlong(infoBox, U("BattleUnitGuid")),
                UnitGuid = ReadUlong(infoBox, U("UnitGuid")),
                ArmyGuid = ReadUlong(infoBox, U("ArmyGuid")),
                EmpireIndex = ReadInt(infoBox, U("EmpireIndex"), -1),
                DefinitionKey = ReadStaticStringValue(infoBox, U("UnitDefinitionName")),
                BattleEntityDefinitionName = ReadStaticStringValue(infoBox, U("BattleEntityDefinitionName")).ToString(),
                CombatStrength = ReadFixedPoint(infoBox, U("CombatStrength")),
                CombatStrengthExact = ReadRaw(infoBox,U("CombatStrength")) is FixedPoint strength ? NativeValue.Exact(strength) : null,
                HealthMax = ReadFixedPoint(infoBox, U("HealthMax")),
                HealthRatio = ReadFixedPoint(infoBox, U("HealthRatio")),
                AttackDamage = ReadFixedPoint(infoBox, U("AttackDamage")),
                UnitsKilled = ReadFixedPoint(infoBox, U("UnitsKilled")),
                IsDead = dead,
                CanMove = ReadRaw(infoBox, U("CanMove")) as bool?,
                CanAttack = ReadRaw(infoBox, U("CanAttack")) as bool?,
                IsRangedUnit = ReadBool(infoBox, U("IsRangedUnit")),
                IsUndeployed = undeployed,
                IsFortified = ReadBool(infoBox, U("IsFortified")),
                AtSea = ReadBool(infoBox, U("AtSea")),
                IsStealth = ReadRaw(infoBox, U("IsStealth")) as bool?
            };
            row.DefinitionName = StaticString.IsNullOrEmpty(row.DefinitionKey) ? string.Empty : row.DefinitionKey.ToString();
            ApplyWorldPosition(row, ReadRaw(infoBox, U("WorldPosition")));
            ApplyBattleUnitState(row, ReadRaw(infoBox, U("BattleUnitState")));
            return row;
        }

    }
}
