using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using WorldPosition = Amplitude.Mercury.WorldPosition;

namespace HumankindLLMBridge
{
    /// <summary>
    /// L1 (<c>Amplitude.Mercury.Simulation</c>) battle facts read through cached reflection.
    /// <para>
    /// The concrete round fields (<c>CurrentRound</c>, <c>MaximumRoundCount</c>,
    /// <c>CanHumanInstantResolve</c>, <c>IsFinished</c>), the battle arena tiles,
    /// <c>BattleGroup.Contenders</c> and <c>Participant.WorldPosition</c> are all
    /// <b>internal</b> members of <c>Amplitude.Mercury.Simulation.Battle</c> /
    /// <c>BattleGroup</c> / <c>Participant</c>, so they are read exclusively via reflection
    /// (same pattern as <see cref="SandboxAccess"/>) — never through a compile-time internal symbol.
    /// </para>
    /// <para>
    /// Every member is read-only. When the game build does not expose a member the reader degrades
    /// gracefully to <see cref="BattleL1Facts.Available"/> = <c>false</c> so callers keep the
    /// pre-Batch-1 behaviour instead of throwing inside snapshot extraction.
    /// </para>
    /// </summary>
    internal struct BattleL1Facts
    {
        /// <summary>True when the simulation battle was found and its core round fields were read.</summary>
        public bool Available;
        internal object LiveBattle;

        public int? CurrentRound;
        public int? MaximumRoundCount;
        public string BattleState;
        public bool? CanHumanInstantResolve;
        public bool? IsFinished;
        public bool? IsNavalBattle;

        /// <summary>
        /// World tile of the viewer's OWN participant army in this battle, or -1 when the viewer
        /// is not a participant / the position could not be resolved. Only the viewer's own
        /// participant is used so a viewer-involved battle can never reveal an ally's private
        /// army position; the caller must still re-check FoW before exposing it.
        /// </summary>
        public int ViewerParticipantTileIndex;

        /// <summary>
        /// World tiles covered by <c>Battle.Arena.Tiles</c> (the battlefield footprint on the world
        /// map). Null when the arena is unavailable. Each tile must pass a viewer sight check.
        /// </summary>
        public int[] ArenaTileIndices;
    }

    /// <summary>
    /// Cached read-only reflection accessors for the L1 battle simulation:
    /// <c>Sandbox.BattleRepository.Battles</c> -&gt; <c>Simulation.Battle</c> fields,
    /// <c>Battle.Arena.Tiles[].TileIndex</c>, and the viewer participant's
    /// <c>BattleGroup.Contenders[].Participants[]</c> -&gt; <c>Participant.WorldPosition</c>.
    /// </summary>
    internal static class BattleRoundReader
    {
        private static readonly object InitGate = new object();
        private static volatile bool _initDone;
        private static volatile bool _initFailed;

        private static Type _sandboxType;
        private static Type _battleRepositoryType;
        private static Type _battleType;
        private static Type _battleArenaType;
        private static Type _battleTileType;
        private static Type _battleGroupType;
        private static Type _battleContenderType;
        private static Type _participantType;

        private static FieldInfo _fiBattleRepository;
        private static FieldInfo _fiBattles;
        private static FieldInfo _fiBattleGuid;
        private static FieldInfo _fiCurrentRound;
        private static FieldInfo _fiBattleState;
        private static FieldInfo _fiMaximumRoundCount;
        private static FieldInfo _fiCanHumanInstantResolve;
        private static FieldInfo _fiIsFinished;
        private static FieldInfo _fiArena;
        private static FieldInfo _fiAttackerGroup;
        private static FieldInfo _fiDefenderGroup;
        private static FieldInfo _fiArenaTiles;
        private static FieldInfo _fiBattleTileIndex;
        private static FieldInfo _fiGroupContenders;
        private static FieldInfo _fiContenderEmpireIndex;
        private static FieldInfo _fiContenderParticipants;
        private static PropertyInfo _piParticipantEmpireIndex;
        private static PropertyInfo _piParticipantWorldPosition;
        private static MethodInfo _miIsNavalBattle;

        /// <summary>Canonical world tile of a participant, or null when unusable.</summary>
        private static int? ResolveTile(object participant)
        {
            if (participant == null || _piParticipantWorldPosition == null) return null;
            try
            {
                object boxed = _piParticipantWorldPosition.GetValue(participant, null);
                if (!(boxed is WorldPosition wp) || !wp.IsWorldPositionValid()) return null;
                int tile = wp.ToTileIndex();
                return tile >= 0 ? (int?)tile : null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static bool GroupContainsEmpire(object group, int empireIndex)
        {
            if (group == null || _fiGroupContenders == null || _fiContenderEmpireIndex == null) return false;
            try
            {
                var contenders = _fiGroupContenders.GetValue(group) as IList;
                if (contenders == null) return false;
                for (int i = 0; i < contenders.Count; i++)
                {
                    object contender = contenders[i];
                    if (contender == null) continue;
                    try
                    {
                        object empire = _fiContenderEmpireIndex.GetValue(contender);
                        if (empire is int idx && idx == empireIndex) return true;
                    }
                    catch
                    {
                        // A single unreadable contender must not abort the whole scan.
                        CaptureDiagnostics.Unavailable();
                    }
                }
            }
            catch
            {
                // Ignore and fall through as "not a participant".
                CaptureDiagnostics.Unavailable();
            }
            return false;
        }

        /// <summary>
        /// World tile of the viewer's own participant inside a group (first own participant found).
        /// Only the viewer's own participant is returned; allies/foreign participants are ignored so a
        /// viewer-involved battle never exposes another empire's army position.
        /// </summary>
        private static int? FindViewerParticipantTile(object group, int viewerEmpireIndex)
        {
            if (group == null || _fiGroupContenders == null) return null;
            try
            {
                var contenders = _fiGroupContenders.GetValue(group) as IList;
                if (contenders == null) return null;
                for (int i = 0; i < contenders.Count; i++)
                {
                    object contender = contenders[i];
                    if (contender == null) continue;

                    int contenderEmpire = -1;
                    try
                    {
                        if (_fiContenderEmpireIndex != null && _fiContenderEmpireIndex.GetValue(contender) is int idx)
                            contenderEmpire = idx;
                    }
                    catch
                    {
                        CaptureDiagnostics.Unavailable();
                        continue;
                    }
                    if (contenderEmpire != viewerEmpireIndex) continue;

                    if (_fiContenderParticipants == null) return null;
                    var participants = _fiContenderParticipants.GetValue(contender) as IList;
                    if (participants == null) return null;
                    for (int p = 0; p < participants.Count; p++)
                    {
                        object participant = participants[p];
                        if (participant == null) continue;
                        try
                        {
                            int owner = _piParticipantEmpireIndex != null
                                ? (int)_piParticipantEmpireIndex.GetValue(participant, null)
                                : -1;
                            if (owner != viewerEmpireIndex) continue;
                        }
                        catch
                        {
                            CaptureDiagnostics.Unavailable();
                            continue;
                        }
                        int? tile = ResolveTile(participant);
                        if (tile.HasValue) return tile;
                    }
                    return null;
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
            }
            return null;
        }

        // No arbitrary cap. A partial arena is not a complete set of deployment cells.
        private static int[] ReadArenaTiles(object arena)
        {
            if (!(TryGetField(arena, _fiArenaTiles) is IList tiles) || _fiBattleTileIndex == null) return null;
            try
            {
                var result = new int[tiles.Count];
                for (int i = 0; i < result.Length; i++)
                {
                    if (!(TryGetField(tiles[i], _fiBattleTileIndex) is int tile) || tile < 0) return null;
                    result[i] = tile;
                }
                return tiles.Count == result.Length ? result : null;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        /// <summary>
        /// True when the L1 battle reflection contract resolved (Sandbox.BattleRepository ->
        /// BattleRepository.Battles -> Battle.GUID/round fields). False means the extractor cannot fill
        /// CurrentRound/MaximumRoundCount/CanHumanInstantResolve for this game build; callers may add a
        /// diagnostic warning (never a fabricated value).
        /// </summary>
        public static bool ReflectionAvailable
        {
            get { return EnsureInit(); }
        }

        /// <summary>
        /// Reads the L1 facts for the active simulation battle with <paramref name="battleGuid"/>.
        /// Returns false when the battle/repository is unavailable (e.g. snapshots not yet created,
        /// or a game build without the reflected members) — callers must treat that as "no L1 data".
        /// </summary>
        public static bool TryRead(ulong battleGuid, int viewerEmpireIndex, out BattleL1Facts facts)
        {
            facts = new BattleL1Facts { ViewerParticipantTileIndex = -1 };
            if (battleGuid == 0UL) return false;
            if (!EnsureInit() || _fiBattleRepository == null || _fiBattles == null || _fiBattleGuid == null) return false;

            try
            {
                object repository = _fiBattleRepository.GetValue(null);
                if (repository == null) return false;
                var battles = _fiBattles.GetValue(repository) as IList;
                if (battles == null || battles.Count == 0) return false;

                for (int i = 0; i < battles.Count; i++)
                {
                    object battle = battles[i];
                    if (battle == null) continue;

                    ulong guid;
                    try
                    {
                        object rawGuid = _fiBattleGuid.GetValue(battle);
                        guid = rawGuid is SimulationEntityGUID simGuid ? (ulong)simGuid : 0UL;
                    }
                    catch
                    {
                        CaptureDiagnostics.Unavailable();
                        continue;
                    }
                    if (guid != battleGuid) continue;

                    facts.LiveBattle = battle;
                    facts.BattleState = TryGetField(battle, _fiBattleState)?.ToString();
                    int? rawCurrentRound = ReadInt(battle, _fiCurrentRound);
                    facts.CurrentRound = NormalizeCurrentRound(rawCurrentRound, facts.BattleState);
                    facts.MaximumRoundCount = ReadInt(battle, _fiMaximumRoundCount);
                    facts.IsFinished = ReadBool(battle, _fiIsFinished);
                    facts.CanHumanInstantResolve = ReadBool(battle, _fiCanHumanInstantResolve);
                    facts.IsNavalBattle = ReadIsNavalBattle(battle);
                    facts.Available = rawCurrentRound.HasValue && facts.MaximumRoundCount.HasValue &&
                        facts.IsFinished.HasValue && facts.CanHumanInstantResolve.HasValue && facts.BattleState != null;

                    object arena = TryGetField(battle, _fiArena);
                    facts.ArenaTileIndices = ReadArenaTiles(arena);

                    object attackerGroup = TryGetField(battle, _fiAttackerGroup);
                    object defenderGroup = TryGetField(battle, _fiDefenderGroup);

                    // Negative viewer index = god/spectator extraction: read the round data and arena
                    // footprint, skip per-viewer participant resolution entirely.
                    if (viewerEmpireIndex >= 0)
                    {
                        int? tile = null;
                        if (attackerGroup != null && GroupContainsEmpire(attackerGroup, viewerEmpireIndex))
                            tile = FindViewerParticipantTile(attackerGroup, viewerEmpireIndex);
                        if (!tile.HasValue && defenderGroup != null && GroupContainsEmpire(defenderGroup, viewerEmpireIndex))
                            tile = FindViewerParticipantTile(defenderGroup, viewerEmpireIndex);
                        facts.ViewerParticipantTileIndex = tile.HasValue ? tile.Value : -1;
                    }
                    return true;
                }
            }
            catch
            {
                // Never let a mid-pass simulation mutation break snapshot extraction.
                CaptureDiagnostics.Unavailable();
            }
            return false;
        }

        internal static int? NormalizeCurrentRound(int? rawCurrentRound, string battleState) =>
            BattlePhase.ProjectRound(battleState, rawCurrentRound);

        // The final dispatch already holds the selected live battle. Read the
        // native permission on that object without collecting an arena or units.
        internal static ulong? NativeBattleGuid(object battle) =>
            battle!=null && EnsureInit() && TryGetField(battle,_fiBattleGuid) is SimulationEntityGUID id
                ? (ulong?)((ulong)id) : null;

        internal static bool MatchesBattle(object battle,ulong expected) =>
            expected!=0 && NativeBattleGuid(battle)==expected;

        internal static bool InstantPreferenceAllowed(object battle,ulong expected) =>
            MatchesBattle(battle,expected) &&
            ReadBool(battle,_fiIsFinished)==false && ReadBool(battle,_fiCanHumanInstantResolve)==true;

        private static object TryGetField(object instance, FieldInfo field)
        {
            if (instance == null || field == null) return null;
            try
            {
                return field.GetValue(instance);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static int? ReadInt(object instance, FieldInfo field)
        {
            object raw = TryGetField(instance, field);
            return raw is int value ? (int?)value : null;
        }

        private static bool? ReadBool(object instance, FieldInfo field)
        {
            object raw = TryGetField(instance, field);
            return raw as bool?;
        }

        internal static bool? ReadIsNavalBattle(object battle)
        {
            if (battle == null || !EnsureInit() || _miIsNavalBattle == null || !_miIsNavalBattle.IsStatic)
                return null;
            try
            {
                return _miIsNavalBattle.Invoke(null, new[] { battle }) as bool?;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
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
                    _battleArenaType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleArena");
                    _battleTileType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleTile");
                    _battleGroupType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleGroup");
                    _battleContenderType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleContender");
                    _participantType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Participant");

                    if (_sandboxType == null || _battleRepositoryType == null || _battleType == null)
                    {
                        _initFailed = true;
                        _initDone = true;
                        return false;
                    }

                    _fiBattleRepository = AccessTools.Field(_sandboxType, "BattleRepository");
                    _fiBattles = AccessTools.Field(_battleRepositoryType, "Battles");
                    _fiBattleGuid = AccessTools.Field(_battleType, "GUID");
                    _fiBattleState = AccessTools.Field(_battleType, "BattleState");
                    _fiCurrentRound = AccessTools.Field(_battleType, "CurrentRound");
                    _fiMaximumRoundCount = AccessTools.Field(_battleType, "MaximumRoundCount");
                    _fiCanHumanInstantResolve = AccessTools.Field(_battleType, "CanHumanInstantResolve");
                    _fiIsFinished = AccessTools.Field(_battleType, "IsFinished");
                    _fiArena = AccessTools.Field(_battleType, "Arena");
                    _fiAttackerGroup = AccessTools.Field(_battleType, "AttackerGroup");
                    _fiDefenderGroup = AccessTools.Field(_battleType, "DefenderGroup");

                    _fiArenaTiles = _battleArenaType != null ? AccessTools.Field(_battleArenaType, "Tiles") : null;
                    _fiBattleTileIndex = _battleTileType != null ? AccessTools.Field(_battleTileType, "TileIndex") : null;
                    _fiGroupContenders = _battleGroupType != null ? AccessTools.Field(_battleGroupType, "Contenders") : null;
                    _fiContenderEmpireIndex = _battleContenderType != null ? AccessTools.Field(_battleContenderType, "EmpireIndex") : null;
                    _fiContenderParticipants = _battleContenderType != null ? AccessTools.Field(_battleContenderType, "Participants") : null;
                    _piParticipantEmpireIndex = _participantType != null ? AccessTools.Property(_participantType, "EmpireIndex") : null;
                    _piParticipantWorldPosition = _participantType != null ? AccessTools.Property(_participantType, "WorldPosition") : null;
                    _miIsNavalBattle = AccessTools.Method(_battleType, "IsNavalBattle", new[] { _battleType });

                    // A missing optional reading leaves that field unknown. GUID is compulsory.
                    _initFailed = _fiBattleRepository == null || _fiBattles == null || _fiBattleGuid == null;
                }
                catch
                {
                    _initFailed = true;
                }
                _initDone = true;
                return !_initFailed;
            }
        }
    }
}
