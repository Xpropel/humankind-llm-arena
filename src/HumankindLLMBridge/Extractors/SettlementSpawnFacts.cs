using System;
using System.Collections.Generic;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 3 (P1): viewer-owned City unit spawn-point facts.
    /// <para>
    /// Extraction: reads the engine's per-type CURRENT spawn slots
    /// (<c>AI.Entities.Settlement.UnitSpawnPositionsPerUnitSpawnType</c>) plus the engine-offered candidate
    /// pins (<c>Settlement.AvailableSpawns</c>; <c>AvailableSpawn.Failures</c> is the engine's
    /// <c>ConstructibleHelper.CheckSpawnPosition</c> result, the same value the human spawn-pin UI uses to
    /// decide whether a pin is clickable) and fills
    /// <see cref="SettlementCompleteState.UnitSpawnSlots"/> /
    /// <see cref="AvailableSpawnDto.IsSelected"/> / <see cref="AvailableSpawnDto.CanSelectNow"/>.
    /// Viewer-safe: own settlements only (the caller iterates <c>me.Settlements</c>), City status only (the
    /// engine order validator accepts Cities only). Never consumes any cursor/UI snapshot.
    /// </para>
    /// <para>
    /// Read-only preflight mirror: <see cref="SettlementSpawnFacts.Preflight"/> replays the engine validator
    /// rules for <c>OrderChangeUnitSpawnPosition</c> from the same engine-authored snapshot flags
    /// (major-empire proxy = own settlement, valid spawn type, SettlementStatus == City, candidate must be a
    /// READY pin of this City, same-tile no-op rejected). It never invokes simulation code off the main
    /// thread and never invents flags the engine did not produce.
    /// </para>
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        internal static readonly UnitSpawnType[] SpawnTypesForFacts = BuildSelectableSpawnTypes();

        private static UnitSpawnType[] BuildSelectableSpawnTypes()
        {
            var list = new List<UnitSpawnType>();
            foreach (UnitSpawnType value in Enum.GetValues(typeof(UnitSpawnType)))
            {
                if (value == UnitSpawnType.None || value == UnitSpawnType.Count) continue;
                list.Add(value);
            }
            return list.ToArray();
        }

        /// <summary>
        /// Fills the Batch 3 spawn-slot / selectability fields for one viewer-owned City. Fail-closed: when
        /// anything cannot be read the added list stays empty and the new candidate flags stay false
        /// (consumers must treat that as "not extracted", never as "no spawn points").
        /// </summary>
        private static void PopulateSettlementSpawnFacts(
            SettlementCompleteState dto,
            AISettlement settlement,
            AIEmpire viewerEmpire)
        {
            if (dto == null || settlement == null || viewerEmpire == null) return;
            if (settlement.SettlementStatus != SettlementStatuses.City ||
                settlement.Empire?.EmpireIndex != viewerEmpire.EmpireIndex ||
                dto.SettlementGuid == 0 || dto.SettlementGuid != settlement.SimulationEntityGUID) return;

            var currentSlots = settlement.UnitSpawnPositionsPerUnitSpawnType;
            if (currentSlots == null) return; // not extracted: UnitSpawnSlots stays empty (fail-closed)

            try
            {
                // Only the viewer's AI settlement selected by ExtractDomain4Settlements.
                // A city can have a selectable spawn point without a buildable unit of that type.
                bool[] buildable = SandboxLegalityAccess.TryReadOwnBuildSlots(dto.SettlementGuid, viewerEmpire.EmpireIndex);
                var available = settlement.AvailableSpawns;
                for (int t = 0; t < SpawnTypesForFacts.Length; t++)
                {
                    var spawnType = SpawnTypesForFacts[t];
                    var slot = new UnitSpawnSlotDto { UnitSpawnType = spawnType.ToString() };

                    // Current persisted slot per type: index == (int)UnitSpawnType (engine array of 4).
                    int typeIndex = (int)spawnType;
                    if (buildable != null && typeIndex >= 0 && typeIndex < buildable.Length)
                    {
                        slot.HasAvailableUnitToBuild = buildable[typeIndex];
                        slot.BuildAvailabilityKnown = true;
                    }
                    if (typeIndex >= 0 && typeIndex < currentSlots.Length)
                    {
                        var currentPosition = currentSlots[typeIndex].Position;
                        slot.HasSpawnPoint = currentPosition.IsWorldPositionValid();
                        if (slot.HasSpawnPoint)
                        {
                            slot.TileIndex = currentPosition.ToTileIndex();
                            if (!IsVisibleCityPlacement(AISnapshots.Game,AISnapshots.World,viewerEmpire.EmpireIndex,
                                dto.SettlementGuid,slot.TileIndex,out _))continue;
                            slot.Column = currentPosition.Column;
                            slot.Row = currentPosition.Row;
                            // The engine stores exactly one spawn position per type; it IS the selected pin.
                            slot.IsSelected = true;
                            slot.UnlockSource = ResolveSpawnDistrictDefinitionName(settlement, slot.TileIndex);
                        }
                    }

                    bool currentCandidateFound = false;
                    string currentCandidateFlags = string.Empty;
                    if (available.Data != null)
                    {
                        int candidateCount = Math.Min(available.Length, available.Data.Length);
                        for (int c = 0; c < candidateCount; c++)
                        {
                            var candidate = available.Data[c];
                            if (candidate.UnitSpawnType != spawnType) continue;
                            if (!IsVisibleCityPlacement(AISnapshots.Game,AISnapshots.World,viewerEmpire.EmpireIndex,
                                dto.SettlementGuid,candidate.TileIndex,out _))continue;
                            if (candidate.Failures == ConstructionFailureFlags.None) slot.CanSelectNow = true;
                            if (!slot.HasSpawnPoint || candidate.TileIndex != slot.TileIndex) continue;
                            currentCandidateFound = true;
                            currentCandidateFlags = NativeFlags.Describe(candidate.Failures);
                            slot.IsValidForSelection = candidate.Failures == ConstructionFailureFlags.None;
                        }
                    }

                    if (slot.HasSpawnPoint && !slot.IsValidForSelection)
                    {
                        slot.FailureFlags = currentCandidateFound ? currentCandidateFlags : null;
                    }

                    dto.UnitSpawnSlots.Add(slot);
                }

                SyncAvailableSpawnSelectionFlags(dto);
            }
            catch
            {
                // Fail-closed: a partial extraction must never fabricate slot / selection state.
                dto.UnitSpawnSlots = new List<UnitSpawnSlotDto>();
                if (dto.AvailableSpawns != null)
                {
                    for (int c = 0; c < dto.AvailableSpawns.Count; c++)
                    {
                        if (dto.AvailableSpawns[c] == null) continue;
                        dto.AvailableSpawns[c].IsSelected = false;
                        dto.AvailableSpawns[c].CanSelectNow = false;
                    }
                }
            }
        }

        /// <summary>Mirrors the Batch 3 candidate flags from the already-extracted candidate list.</summary>
        private static void SyncAvailableSpawnSelectionFlags(SettlementCompleteState dto)
        {
            if (dto.AvailableSpawns == null || dto.AvailableSpawns.Count == 0) return;
            for (int c = 0; c < dto.AvailableSpawns.Count; c++)
            {
                var candidate = dto.AvailableSpawns[c];
                if (candidate == null) continue;
                // Human UI parity: a spawn pin is clickable only when the failure flags are None.
                candidate.CanSelectNow = string.Equals(candidate.FailureFlags, "None", StringComparison.Ordinal);

                UnitSpawnSlotDto slot = null;
                for (int s = 0; s < dto.UnitSpawnSlots.Count; s++)
                {
                    var row = dto.UnitSpawnSlots[s];
                    if (row != null && string.Equals(row.UnitSpawnType, candidate.UnitSpawnType, StringComparison.Ordinal))
                    {
                        slot = row;
                        break;
                    }
                }

                candidate.IsSelected = slot != null && slot.HasSpawnPoint && slot.TileIndex == candidate.TileIndex;
            }
        }

        /// <summary>District definition name of the current spawn tile (factual unlock-source hint; empty = unknown).</summary>
        private static string ResolveSpawnDistrictDefinitionName(AISettlement settlement, int tileIndex)
        {
            if (tileIndex < 0) return string.Empty;
            try
            {
                var districts = settlement.Districts;
                if (districts == null) return string.Empty;
                for (int d = 0; d < districts.Length; d++)
                {
                    var district = districts[d];
                    if (district.TileIndex != tileIndex) continue;
                    return district.ConstructibleDefinition != null
                        ? district.ConstructibleDefinition.Name.ToString()
                        : string.Empty;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Informational only.
            }
            return string.Empty;
        }
    }

    /// <summary>
    /// Batch 3 (P1) read-only mirror of the engine <c>OrderChangeUnitSpawnPosition</c> validation rules, used
    /// as the Bridge-side preflight for <c>change_unit_spawn_position</c>. Sources are viewer-safe AI snapshot
    /// facts only (own City settlement + its engine-authored <c>AvailableSpawns</c> candidate flags); no L1
    /// simulation call is made and no failure flag is invented.
    /// </summary>
    internal static class SettlementSpawnFacts
    {
        /// <summary>
        /// Returns a non-null result; <see cref="SpawnPointPreflightResult.Succeeded"/> is true only when the
        /// engine validator (mirrored) should accept the order for this own City / type / tile.
        /// </summary>
        internal static SpawnPointPreflightResult Preflight(AISettlement settlement, UnitSpawnType spawnType, int tileIndex)
        {
            var result = new SpawnPointPreflightResult();

            if (settlement == null)
            {
                result.ReasonCode = "SettlementNotFound";
                result.Message = "ERROR [SettlementNotFound]: the target settlement is not among your empire's settlements (an own City is required for change_unit_spawn_position).";
                return result;
            }

            if (!IsValidSpawnType(spawnType))
            {
                result.ReasonCode = "InvalidSpawnType";
                result.Message = $"ERROR [InvalidSpawnType]: UnitSpawnType '{(int)spawnType}/{spawnType}' is not a selectable spawn type; use one of {string.Join(", ", CompleteHumanStateExtractor.SpawnTypesForFacts)}.";
                return result;
            }

            if (settlement.SettlementStatus != SettlementStatuses.City)
            {
                result.ReasonCode = "CannotChangeSpawnOnOutpost";
                result.Message = $"ERROR [CannotChangeSpawnOnOutpost]: settlement '{settlement.Name}' has status '{settlement.SettlementStatus}'; the engine only accepts a unit spawn-point change on a City (Camp/Outpost/BeingSettled/Evolving are rejected).";
                return result;
            }

            bool anyCandidateOfType = false;
            bool targetCandidateFound = false;
            var targetCandidateFlags = ConstructionFailureFlags.None;
            var available = settlement.AvailableSpawns;
            if (available.Data != null)
            {
                int candidateCount = Math.Min(available.Length, available.Data.Length);
                for (int c = 0; c < candidateCount; c++)
                {
                    var candidate = available.Data[c];
                    if (candidate.UnitSpawnType != spawnType) continue;
                    anyCandidateOfType = true;
                    if (candidate.TileIndex != tileIndex) continue;
                    targetCandidateFound = true;
                    targetCandidateFlags = candidate.Failures;
                    break;
                }
            }

            if (!anyCandidateOfType)
            {
                result.ReasonCode = "NoSpawnDistrictForType";
                result.Message = $"ERROR [NoSpawnDistrictForType]: City '{settlement.Name}' offers no {spawnType} spawn district.";
                return result;
            }

            if (!targetCandidateFound)
            {
                result.ReasonCode = "SpawnPointNotSelectable";
                result.Message = $"ERROR [SpawnPointNotSelectable]: tile {tileIndex} is not a {spawnType} spawn pin of City '{settlement.Name}'. READY {spawnType} pins now: {FormatReadyCandidates(settlement, spawnType)}. Use one of those exact tiles.";
                return result;
            }

            if (targetCandidateFlags != ConstructionFailureFlags.None)
            {
                result.ReasonCode = "SpawnPointBlocked";
                result.NativeMask = NativeFlags.Read(targetCandidateFlags);
                result.FailureFlags = NativeFlags.Describe(targetCandidateFlags);
                result.Message = $"ERROR [SpawnPointBlocked]: the {spawnType} spawn pin at tile {tileIndex} of City '{settlement.Name}' is not selectable now. EngineFlags={result.FailureFlags}. READY {spawnType} pins now: {FormatReadyCandidates(settlement, spawnType)}.";
                return result;
            }

            int? currentTileIndex = GetCurrentSpawnTileIndex(settlement, spawnType);
            if (currentTileIndex.HasValue && currentTileIndex.Value == tileIndex)
            {
                result.ReasonCode = "SpawnPointAlreadySelected";
                result.Message = $"ERROR [SpawnPointAlreadySelected]: tile {tileIndex} is already the current {spawnType} spawn point of City '{settlement.Name}'; choose a different READY pin (no order was sent).";
                return result;
            }

            result.Succeeded = true;
            return result;
        }

        private static bool IsValidSpawnType(UnitSpawnType spawnType) =>
            Enum.IsDefined(typeof(UnitSpawnType), spawnType) &&
            spawnType != UnitSpawnType.None &&
            spawnType != UnitSpawnType.Count;

        private static int? GetCurrentSpawnTileIndex(AISettlement settlement, UnitSpawnType spawnType)
        {
            var slots = settlement.UnitSpawnPositionsPerUnitSpawnType;
            int typeIndex = (int)spawnType;
            if (slots == null || typeIndex < 0 || typeIndex >= slots.Length) return null;
            var currentPosition = slots[typeIndex].Position;
            return currentPosition.IsWorldPositionValid() ? (int?)currentPosition.ToTileIndex() : null;
        }

        private static string FormatReadyCandidates(AISettlement settlement, UnitSpawnType spawnType)
        {
            var ready = new List<string>(4);
            var available = settlement.AvailableSpawns;
            if (available.Data != null)
            {
                int candidateCount = Math.Min(available.Length, available.Data.Length);
                for (int c = 0; c < candidateCount; c++)
                {
                    var candidate = available.Data[c];
                    if (candidate.UnitSpawnType != spawnType) continue;
                    if (candidate.Failures != ConstructionFailureFlags.None) continue;
                    if (settlement.Empire==null || !CompleteHumanStateExtractor.IsVisibleCityPlacement(AISnapshots.Game,
                        AISnapshots.World,settlement.Empire.EmpireIndex,settlement.SimulationEntityGUID,candidate.TileIndex,out _))continue;
                    ready.Add(FormatCandidate(settlement, candidate.TileIndex));
                }
            }
            return ready.Count > 0 ? string.Join("; ", ready) : "none (no READY pin for this type)";
        }

        private static string FormatCandidate(AISettlement settlement, int tileIndex)
        {
            try
            {
                var worldSnap = AISnapshots.World;
                if (worldSnap?.Tiles != null && tileIndex >= 0 && tileIndex < worldSnap.Tiles.Length)
                {
                    var worldPosition = worldSnap.Tiles[tileIndex].WorldPosition;
                    return $"tile {tileIndex} (col {worldPosition.Column}, row {worldPosition.Row})";
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Coordinates are a nicety; the tile index is authoritative.
            }
            return $"tile {tileIndex}";
        }
    }

    /// <summary>Outcome of the Bridge-side read-only spawn-point preflight (never fabricated; empty flags = unknown).</summary>
    internal sealed class SpawnPointPreflightResult
    {
        public bool Succeeded { get; set; }
        public string ReasonCode { get; set; } = string.Empty;
        public EngineFlags NativeMask { get; set; }
        public string FailureFlags { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
