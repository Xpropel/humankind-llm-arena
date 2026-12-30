using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots=Amplitude.Mercury.Interop.Snapshots;
using WorldPosition=Amplitude.Mercury.WorldPosition;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static readonly Type ReportSandboxType =
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type BombardmentAftermathMgrType =
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.BombardmentAftermathManager");
        private static readonly FieldInfo FiBombardmentAftermathMgr =
            ReportSandboxType != null ? AccessTools.Field(ReportSandboxType, "BombardmentAftermathManager") : null;
        private static readonly FieldInfo FiBombardmentAftermathInfo =
            BombardmentAftermathMgrType != null ? AccessTools.Field(BombardmentAftermathMgrType, "BombardmentAftermathInfo") : null;
        private static readonly FieldInfo FiBombardmentAftermathStack =
            BombardmentAftermathMgrType != null ? AccessTools.Field(BombardmentAftermathMgrType, "BombardmentAftermathStack") : null;

        internal sealed class ReportRef
        {
            internal PendingReportAck Row;
            internal ulong Strike;
            internal int? Pool;
            internal BombardmentAftermathInfo? Aftermath;
        }

        // Primary L1 reader against Sandbox.BombardmentAftermathManager pools with frame tear-check.
        // Survives ZeroRender and settles ack_bombardment immediately when AcknowledgeEmpireBits flips.
        private static bool TryReadPublishedReportsL1(int seat, out List<BombardmentAftermathInfo> rows)
        {
            rows = null;
            if (seat < 0 || seat >= sizeof(ushort) * 8) return false;
            try
            {
                object mgr = FiBombardmentAftermathMgr != null ? FiBombardmentAftermathMgr.GetValue(null) : null;
                if (mgr == null || FiBombardmentAftermathInfo == null || FiBombardmentAftermathStack == null)
                    return false;
                var infoPool = FiBombardmentAftermathInfo.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathInfo>;
                var stackPool = FiBombardmentAftermathStack.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathStack>;
                if (infoPool == null || stackPool == null) return false;

                int stackFrame0 = stackPool.Frame;
                int infoFrame0 = infoPool.Frame;
                if (stackFrame0 < 0 || infoFrame0 < 0) return false;

                int stackCap = stackPool.Capacity;
                int infoCap = infoPool.Capacity;
                if (stackCap < 0 || infoCap < 0) return false;

                var staged = new List<BombardmentAftermathInfo>();
                var seen = new HashSet<int>();
                for (int i = 0; i < stackCap; i++)
                {
                    var stack = stackPool[i];
                    if (stack.PoolAllocationIndex != i) continue;
                    foreach (int index in FieldIdentity.PublishedReportSlots(i, stack.PoolAllocationIndex, stack.TileIndex,
                        stack.AftermathAllocationIndexes, stack.AftermathAllocationIndexCount, infoCap))
                    {
                        var row = infoPool[index];
                        if (row.PoolAllocationIndex != index ||
                            row.TileIndex < 0 ||
                            (row.TileIndex!=stack.TileIndex && WorldPosition.GetTileIndexDistance(row.TileIndex, stack.TileIndex) > 1) ||
                            row.AftermathPerEmpireCount <= 0 ||
                            row.AftermathPerEmpire == null ||
                            row.AftermathPerEmpireCount > row.AftermathPerEmpire.Length ||
                            !seen.Add(index) ||
                            !row.IsEmpireConcerned(seat))
                            continue;
                        staged.Add(row);
                    }
                }

                if (stackFrame0 >= 0 && infoFrame0 >= 0 &&
                    stackPool.Frame == stackFrame0 && infoPool.Frame == infoFrame0)
                {
                    rows = staged;
                    return true;
                }

                staged.Clear();
                return false;
            }
            catch
            {
                rows = null;
                return false;
            }
        }

        // Match the UI's stack -> info -> IsEmpireConcerned traversal. The info
        // pool also contains allocated rows not yet finalized for presentation.
        private static IEnumerable<BombardmentAftermathInfo> PublishedReports(int seat)
        {
            if (seat < 0 || seat >= sizeof(ushort) * 8) return Array.Empty<BombardmentAftermathInfo>();
            if (TryReadPublishedReportsL1(seat, out List<BombardmentAftermathInfo> liveRows))
                return liveRows;

            var data=UISnapshots.BombardmentAftermathSnapshot?.PresentationData;
            if (data?.BombardmentAftermathStack.Data==null ||
                data.BombardmentAftermathInfo.Data==null)return Array.Empty<BombardmentAftermathInfo>();
            var stacks=data.BombardmentAftermathStack;
            var info=data.BombardmentAftermathInfo;
            if (stacks.Length<0 || stacks.Length>stacks.Data.Length || info.Length<0 || info.Length>info.Data.Length)
                return Array.Empty<BombardmentAftermathInfo>();
            var rows=new List<BombardmentAftermathInfo>();
            var seen=new HashSet<int>();
            for (int i=0;i<stacks.Length;i++)
            {
                var stack=stacks.Data[i];
                foreach (int index in FieldIdentity.PublishedReportSlots(i,stack.PoolAllocationIndex,stack.TileIndex,
                    stack.AftermathAllocationIndexes,stack.AftermathAllocationIndexCount,info.Length))
                {
                    var row=info.Data[index];
                    bool outsideStack;
                    try
                    {
                        outsideStack = row.TileIndex < 0 ||
                            (row.TileIndex!=stack.TileIndex && WorldPosition.GetTileIndexDistance(row.TileIndex, stack.TileIndex) > 1);
                    }
                    catch
                    {
                        outsideStack = true;
                    }
                    if (row.PoolAllocationIndex!=index || outsideStack ||
                        row.AftermathPerEmpireCount<=0 || row.AftermathPerEmpire==null ||
                        row.AftermathPerEmpireCount>row.AftermathPerEmpire.Length ||
                        !seen.Add(index) || !row.IsEmpireConcerned(seat))continue;
                    rows.Add(row);
                }
            }
            return rows;
        }

        // A fresh token refers to one verified participant report. Global allocator offsets,
        // other players' animation queues and the list of outstanding viewers stay private.
        private static readonly byte[] ReportKey=System.Guid.NewGuid().ToByteArray();
        internal static List<ReportRef> ReadPendingReports(int seat,int turn)
        {
            var rows=new List<ReportRef>();
            var game=AISnapshots.Game;
            var scope=SnapshotSyncHook.CacheKey;
            if (seat<0 || game?.Turn!=turn || string.IsNullOrEmpty(scope))return rows;
            void Add(string action,string stage,ulong strike,int? pool,int tile,BombardmentAftermathInfo? aftermath=null)
            {
                // An affected seat still owes a presentation acknowledgement
                // after losing visibility. Never locate it from a hidden tile.
                bool visible=tile>=0 && game.ExplorationMap!=null && tile<game.ExplorationMap.Length &&
                    game.VisibilityMap!=null && tile<game.VisibilityMap.Length &&
                    game.IsPositionExploredFor(tile,seat) && game.IsPositionVisibleFor(tile,seat);
                string identity=FormattableString.Invariant($"{scope}|{turn}|{seat}|{tile}|{action}|{stage}|{strike}|{pool}");
                using var h=new HMACSHA256(ReportKey);
                string token=BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-","");
                rows.Add(new ReportRef{Strike=strike,Pool=pool,Aftermath=aftermath,Row=new PendingReportAck
                {
                    Viewer=seat,Turn=turn,TileIndex=visible ? (int?)tile : null,OwnParticipationVerified=true,
                    Action=action,Phase=stage,ReportId=token
                }});
            }

            foreach (var row in PublishedReports(seat))
            {
                string stage=row.BombardmentType.ToString();
                if (FieldIdentity.ReportAction(stage))
                    Add("ack_bombardment",stage,row.StrikeGUID,row.PoolAllocationIndex,row.TileIndex,row);
            }
            if (!RequiresAnimationReceipt(seat))return rows;
            void Append(bool air)
            {
                var repo=(air?FiAirStrikeRepo:FiArtilleryStrikeRepo)?.GetValue(null);
                if (repo==null || !((air?FiAirStrikesList:FiArtilleryStrikesList)?.GetValue(repo) is IList items))return;
                foreach (var strike in items)
                {
                    if (strike==null || !((air?FiAirAck:FiArtilleryAck)?.GetValue(strike) is IList ack) || ack.Contains(seat) ||
                        !Equals((air?FiAirStrikeFinished:FiArtilleryStrikeFinished)?.GetValue(strike),false) ||
                        !((air?FiAirStrikeGuid:FiArtilleryStrikeGuid)?.GetValue(strike) is SimulationEntityGUID id) || (ulong)id==0)continue;
                    object Get(string field)=>AccessTools.Field(strike.GetType(),field)?.GetValue(strike);
                    bool Side(string group)
                    {
                        object value=Get(group);
                        return value!=null && Equals(AccessTools.Field(value.GetType(),"EmpireIndex")?.GetValue(value),seat);
                    }
                    bool victim=seat<sizeof(int)*8 && Get("BattleCollateralVictimEmpireBits") is int affected &&
                        (unchecked((uint)affected) & (1u<<seat))!=0;
                    bool concerned=rows.Any(r=>r.Pool.HasValue && r.Strike==(ulong)id);
                    bool ArtilleryParticipant(int targetTile)
                    {
                        if (Equals(Get("AttackerEmpireIndex"), seat)) return true;
                        object striker = Get("StrikerUnit");
                        if (striker != null)
                        {
                            object colRef = AccessTools.Field(striker.GetType(), "UnitCollection")?.GetValue(striker);
                            object col = colRef == null ? null : AccessTools.Field(colRef.GetType(), "Entity")?.GetValue(colRef);
                            object empRef = col == null ? null : AccessTools.Field(col.GetType(), "Empire")?.GetValue(col);
                            object emp = empRef == null ? null : AccessTools.Field(empRef.GetType(), "Entity")?.GetValue(empRef);
                            if (emp != null && Equals(AccessTools.Field(emp.GetType(), "Index")?.GetValue(emp) ??
                                AccessTools.Property(emp.GetType(), "Index")?.GetValue(emp, null), seat))
                                return true;
                        }
                        if (targetTile >= 0)
                        {
                            var me = game.MajorEmpires?.FirstOrDefault(e => e != null && e.EmpireIndex == seat);
                            if (me?.Armies != null)
                            {
                                for (int ai = 0; ai < me.Armies.Length; ai++)
                                {
                                    var a = me.Armies[ai];
                                    if (a != null && a.EmpireIndex == seat && a.TileIndex == targetTile)
                                        return true;
                                }
                            }
                            if (me?.Settlements != null)
                            {
                                for (int si = 0; si < me.Settlements.Length; si++)
                                {
                                    var s = me.Settlements[si];
                                    if (s == null || s.Empire?.EmpireIndex != seat) continue;
                                    if (s.TileIndex == targetTile) return true;
                                    if (s.Districts != null)
                                    {
                                        for (int di = 0; di < s.Districts.Length; di++)
                                        {
                                            if (s.Districts[di].TileIndex == targetTile) return true;
                                        }
                                    }
                                }
                            }
                            var worldSnap = AISnapshots.World;
                            if (worldSnap?.TileInfo != null && targetTile < worldSnap.TileInfo.Length &&
                                worldSnap.TerritoryInfo != null)
                            {
                                int terr = worldSnap.TileInfo[targetTile].TerritoryIndex;
                                if (terr >= 0 && terr < worldSnap.TerritoryInfo.Length)
                                {
                                    var terrInfo = worldSnap.TerritoryInfo[terr];
                                    if (terrInfo.EmpireIndex == seat && terrInfo.SettlementGUID != 0UL)
                                    {
                                        // Ownership of the territory alone cannot identify a
                                        // district. Bind the current tile to the seat's live L1 district row
                                        // (guarded UI snapshot fallback only when the L1 pool is unavailable).
                                        if (MilitaryL1Pools.TryGetDistrictInfoAtTile(targetTile, out var l1Row, out int l1Slot, out bool hasL1Dist))
                                        {
                                            if (l1Row.PoolAllocationIndex == l1Slot && l1Row.EmpireIndex == seat && l1Row.TileIndex == targetTile)
                                                return true;
                                        }
                                        else if (!hasL1Dist)
                                        {
                                            var uiGame = UISnapshots.GameSnapshot?.PresentationData;
                                            if (uiGame?.DistrictInfoIndexMap != null && targetTile < uiGame.DistrictInfoIndexMap.Length &&
                                                uiGame.DistrictInfo.Data != null && uiGame.DistrictInfo.Length <= uiGame.DistrictInfo.Data.Length)
                                            {
                                                int slot = uiGame.DistrictInfoIndexMap[targetTile];
                                                if (slot >= 0 && slot < uiGame.DistrictInfo.Length && uiGame.GetDistrictIndexAt(targetTile) == slot)
                                                {
                                                    var dRow = uiGame.DistrictInfo[slot];
                                                    if (dRow.PoolAllocationIndex == slot && dRow.EmpireIndex == seat && dRow.TileIndex == targetTile)
                                                        return true;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        var battleSnap = AISnapshots.Battle;
                        if (targetTile >= 0 && battleSnap?.Battles != null &&
                            Get("BattleGUID") is SimulationEntityGUID battleId && (ulong)battleId!=0)
                        {
                            int bCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
                            for (int bi = 0; bi < bCount; bi++)
                            {
                                var b = battleSnap.Battles[bi];
                                if (b.IsFinished || (ulong)b.SimulationEntityGUID!=(ulong)battleId) continue;
                                if (!b.Participates(seat) && !CompleteHumanStateExtractor.IsBattleContender(b.SimulationEntityGUID, seat))
                                    continue;
                                // Contending in a battle never makes an unseen opponent
                                // at a strike location evidence that this seat was affected.
                                if (BattleReportL1Reader.TryRead(b.SimulationEntityGUID, seat, out var live, false) &&
                                    live?.ViewerTurn?.EmpireIndex==seat && live.Units!=null &&
                                    live.Units.Any(lu=>lu!=null && lu.EmpireIndex==seat && lu.FillOk && lu.OnField &&
                                        !lu.IsDead && !lu.IsUndeployed && lu.TileIndex==targetTile))
                                    return true;
                            }
                        }
                        return false;
                    }
                    if (!(Get(air?"PositionTileIndex":"TargetTileIndex") is int tile))continue;
                    if (air ? !Side("AttackerGroup") && (!Equals(Get("IsInvisible"),false) || !Side("DefenderGroup")) && !victim && !concerned :
                        !ArtilleryParticipant(tile) && !victim && !concerned)continue;
                    string phase=(air?FiAirStrikeState:FiArtilleryStrikeState)?.GetValue(strike)?.ToString();
                    if (phase!="Start" && phase!="ResultAcknowledge")continue;
                    Add((air?"ack_air_strike_":"ack_artillery_strike_")+(phase=="Start"?"start":"result"),phase,id,null,tile);
                }
            }
            Append(true);
            Append(false);
            return rows;
        }
    }

    internal static partial class OrderExecutor
    {
        private static GameActionResultDto AcknowledgePlayerReport(int seat,int turn,string id,string type,string key,
            Dictionary<string,string> p)
        {
            StrictInput.Only(p,"reportId");
            string token=RequireString(p,"reportId");
            SandboxAccess.ReportRef Resolve()
            {
                var rows=SandboxAccess.ReadPendingReports(seat,turn).Where(x=>x.Row.Action==key && x.Row.ReportId==token)
                    .Take(2).ToList();
                return rows.Count==1 ? rows[0] : null;
            }
            SandboxAccess.ReportRef selected=null;
            if (!MainThreadWork.TryRun(()=>selected=Resolve(),DefaultOrderTimeoutMs,out _) || selected==null)
                return Fail(id,type,"Choose an outstanding report in this seat's military panel.");
            var guid=new SimulationEntityGUID(selected.Strike);
            Order order;
            switch(key)
            {
                case "ack_air_strike_start":order=new OrderAirStrikeStartAcknowledge(guid,seat);break;
                case "ack_air_strike_result":order=new OrderAirStrikeResultAcknowledge(guid,seat);break;
                case "ack_artillery_strike_start":order=new OrderArtilleryStrikeStartAcknowledge(guid,seat);break;
                case "ack_artillery_strike_result":order=new OrderArtilleryStrikeResultAcknowledge(guid,seat);break;
                case "ack_bombardment" when selected.Pool.HasValue:
                    order=new OrderAcknowledgeBombardmentAftermath
                    {
                        BombardmentAftermathPoolAllocationIndexes=new[]{selected.Pool.Value},EmpireIndex=seat
                    };
                    break;
                default:return Fail(id,type,"Unsupported report.");
            }
            return PostAndWaitOrder(seat,id,type,order,stillCurrent:()=>Resolve()!=null);
        }
    }
}
