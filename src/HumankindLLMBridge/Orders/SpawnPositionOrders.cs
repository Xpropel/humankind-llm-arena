using System;
using System.Collections.Generic;
using System.Threading;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 3 (P1) high-value action A: <c>change_unit_spawn_position</c>.
    /// <para>
    /// Human-UI parity: the human city view offers spawn pins (<c>UI.UnitSpawnPointPin</c>) and only pins whose
    /// failure flags are None are clickable; selecting one posts
    /// <c>OrderChangeUnitSpawnPosition{SettlementGUID, UnitSpawnType, WorldPosition}</c>. This Bridge action
    /// mirrors that exactly: own City only, only tiles listed in that City's own engine-authored
    /// <c>AvailableSpawns</c> for the requested type, and only READY pins (no engine-external gameplay
    /// restrictions are added: no cost / cooldown / queue-empty / unit-availability checks).
    /// </para>
    /// <para>
    /// Preflight is the read-only <see cref="SettlementSpawnFacts.Preflight"/> mirror (AI snapshot candidate
    /// flags = the engine's <c>ConstructibleHelper.CheckSpawnPosition</c> result); a rejected order returns the
    /// engine flag names (SpawnLocationIsOccupied / SpawnLocationOutsideBesiegedMainBorough /
    /// ConstructionInsideBattle / SpawnLocationBlockedByConstruction / SpawnLocationIsInvalid /
    /// NoSpawnPositionAvailable / ...) plus the READY candidate list. Ownership is centrally guarded by
    /// <c>OrderExecutor.ValidateOwnOnlyEntities</c> (change_unit_spawn_position is in SettlementOwnActions).
    /// When the own-empire AI snapshot is not readable (mid-refresh), preflight fail-opens so a legal order is
    /// never rejected just because the snapshot has not synced yet; the engine validator stays the authority.
    /// </para>
    /// </summary>
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto TryDispatchChangeUnitSpawnPosition(
            int empireIndex, string actionId, string actionType, Dictionary<string, string> p)
        {
            UnitSpawnType spawnType = ParseSpawnTypeParameter(p);
            int tileIndex = ResolveSpawnTileIndexParameter(p);
            ulong settlementGuid = ResolveSettlementGuid(p);

            AISettlement settlement = null;
            SpawnPointPreflightResult preflight = null;
            bool preflightSkipped = false;
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex != null) Monitor.TryEnter(mutex, 500, ref taken);
                if (!taken || !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()))
                {
                    // Never read an absent, busy or replaced snapshot. The native validator
                    // still handles a selection already verified by the ownership gate.
                    preflightSkipped = true;
                }
                else
                {
                    settlement = FindOwnSettlementForSpawn(empireIndex, settlementGuid);
                    if (settlement != null)
                    {
                        if (!OwnSite(empireIndex,settlementGuid,tileIndex))
                            return Fail(actionId,actionType,"Choose an explored site in this settlement.");
                        preflight = SettlementSpawnFacts.Preflight(settlement, spawnType, tileIndex);
                    }
                    else
                    {
                        // Fail-open: the AI snapshot is not synced yet / the settlement is not mirrored. The
                        // engine re-validates ownership + City status + CheckSpawnPosition on dispatch.
                        preflightSkipped = true;
                    }
                }
            }
            catch
            {
                // Fail-open on a transient snapshot read problem; the engine validator remains the authority.
                preflight = null;
                preflightSkipped = true;
            }
            finally
            {
                if (taken) Monitor.Exit(mutex);
            }

            if (!preflightSkipped && (preflight == null || !preflight.Succeeded))
            {
                return new GameActionResultDto
                {
                    ActionId = actionId,
                    ActionType = actionType,
                    Succeeded = false,
                    OrderType = "SpawnPositionPreflight",
                    EngineFailureFlags = preflight?.NativeMask?.Names==null ? null : new List<string>(preflight.NativeMask.Names),
                    ValidationReadings = preflight?.NativeMask==null ? null : new List<OrderValidationReading>
                    {
                        new OrderValidationReading{Source="AvailableSpawn.Failures",Masks=new List<EngineFlags>{preflight.NativeMask}}
                    },
                    OrderResponse = preflight != null ? preflight.ReasonCode : "SpawnPositionPreflightFailed",
                    OutcomeKind = OrderOutcomeKind.Failed,
                    Message = preflight != null
                        ? preflight.Message
                        : "ERROR [SpawnPositionPreflightFailed]: the City spawn facts could not be read from the AI snapshot; the order was not dispatched."
                };
            }

            var order = new OrderChangeUnitSpawnPosition
            {
                SettlementGUID = new SimulationEntityGUID(settlementGuid),
                UnitSpawnType = spawnType,
                WorldPosition = new WorldPosition(tileIndex)
            };

            var res = PostAndWaitOrder(empireIndex, actionId, actionType, order,
                stillCurrent:()=>OwnSite(empireIndex,settlementGuid,tileIndex));
            if (res.Succeeded)
            {
                res.Message = $"{res.Message} {spawnType} spawn point is now tile {tileIndex}{DescribeTileCoordinates(tileIndex)}. The engine revalidated this City's construction queue, so queued units may change buildability."
                    + (preflightSkipped ? " Preflight was skipped (AI snapshot not readable at dispatch); verify the new pin in the cities panel." : string.Empty);
            }
            else if (!res.IsTimeout && settlement != null)
            {
                // PostOrderTicket does not expose ConstructionFailureFlags; append live snapshot evidence instead.
                object diagMutex = SandboxAccess.GetAiApiMutex();
                bool diagTaken = false;
                try
                {
                    if (diagMutex != null) Monitor.TryEnter(diagMutex, 500, ref diagTaken);
                    if (diagTaken && ReferenceEquals(diagMutex,SandboxAccess.GetAiApiMutex()))
                    {
                        var current=FindOwnSettlementForSpawn(empireIndex,settlementGuid);
                        if (current?.Empire?.EmpireIndex==empireIndex && OwnSite(empireIndex,settlementGuid,tileIndex))
                        {
                            var mask=SettlementSpawnFacts.Preflight(current,spawnType,tileIndex).NativeMask;
                            if (mask!=null)
                            {
                                res.EngineFailureFlags=mask.Names==null ? null : new List<string>(mask.Names);
                                res.ValidationStatus="Rechecked";
                                res.ValidationFrame=Amplitude.Mercury.Interop.AI.Snapshots.Game.SandboxFrame;
                                res.ValidationReadings=new List<OrderValidationReading>{
                                    new OrderValidationReading{Source="AvailableSpawn.Failures",Masks=new List<EngineFlags>{mask}}};
                            }
                        }
                    }
                }
                catch
                {
                    CaptureDiagnostics.Unavailable();
                    // Diagnostics are best-effort; keep the engine rejection message.
                }
                finally
                {
                    if (diagTaken) Monitor.Exit(diagMutex);
                }
            }

            return res;
        }

        /// <summary>Parses spawnType (Land|Maritime|Air|Missile, canonical Contracts names; engine None/Count rejected).</summary>
        private static UnitSpawnType ParseSpawnTypeParameter(Dictionary<string, string> p)
        {
            string raw=null;
            foreach(var key in new[]{"spawnType","unitSpawnType","spawnTypeName","spawn","unitType"})
            {
                if(!p.ContainsKey(key))continue;
                if(raw!=null)throw new PlayerInputError("Specify one spawn type.");
                raw=RequireString(p,key);
            }
            if (!UnitSpawnTypeNames.IsValid(raw))
            {
                throw new PlayerInputError(
                    $"Parameter 'spawnType' must be one of {string.Join("|", UnitSpawnTypeNames.All)} (got '{raw}'). Engine UnitSpawnType None/Count are not selectable.");
            }

            string value = raw.Trim();
            if (value.Equals(UnitSpawnTypeNames.Maritime, StringComparison.OrdinalIgnoreCase)) return UnitSpawnType.Maritime;
            if (value.Equals(UnitSpawnTypeNames.Air, StringComparison.OrdinalIgnoreCase)) return UnitSpawnType.Air;
            if (value.Equals(UnitSpawnTypeNames.Missile, StringComparison.OrdinalIgnoreCase)) return UnitSpawnType.Missile;
            if (value.Equals(UnitSpawnTypeNames.Land, StringComparison.OrdinalIgnoreCase)) return UnitSpawnType.Land;
            throw new PlayerInputError("Unknown spawn type.");
        }

        /// <summary>Accepts tileIndex or x/y (mapped to column+row) or column+row.</summary>
        private static int ResolveSpawnTileIndexParameter(Dictionary<string, string> p)
        {
            if (p.ContainsKey("x")!=p.ContainsKey("y") || (p.ContainsKey("x") &&
                (p.ContainsKey("column") || p.ContainsKey("row"))))
                throw new PlayerInputError("Use either x and y or column and row.");
            if (p.TryGetValue("x", out string x)) p["column"] = x;
            if (!p.ContainsKey("row") && p.TryGetValue("y", out string y)) p["row"] = y;

            int? tileIndex = ResolveOptionalTileIndex(p);
            if (!tileIndex.HasValue)
            {
                throw new PlayerInputError("Missing required 'tileIndex' (or 'x'+'y' / 'column'+'row') parameter for change_unit_spawn_position (copy it from the City's READY Unit Spawn Points).");
            }
            return tileIndex.Value;
        }

        private static AISettlement FindOwnSettlementForSpawn(int empireIndex, ulong settlementGuid)
        {
            var me = FindMajorEmpire(empireIndex);
            if (me?.Settlements == null) return null;
            for (int i = 0; i < me.Settlements.Length; i++)
            {
                var settlement = me.Settlements[i];
                if (settlement != null && (ulong)settlement.SimulationEntityGUID == settlementGuid)
                    return settlement;
            }
            return null;
        }

        private static string DescribeTileCoordinates(int tileIndex)
        {
            try
            {
                var worldSnap = Amplitude.Mercury.Interop.AI.Snapshots.World;
                if (worldSnap?.Tiles != null && tileIndex >= 0 && tileIndex < worldSnap.Tiles.Length)
                {
                    var worldPosition = worldSnap.Tiles[tileIndex].WorldPosition;
                    return $" (col {worldPosition.Column}, row {worldPosition.Row})";
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Coordinates are a nicety; the tile index is authoritative.
            }
            return string.Empty;
        }
    }
}
