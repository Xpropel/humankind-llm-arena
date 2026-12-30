using System;
using System.Collections.Generic;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool ValidStream(PatronageDefinition.PatronageInvestment value)
        {
            return value==PatronageDefinition.PatronageInvestment.None || value==PatronageDefinition.PatronageInvestment.Low ||
                value==PatronageDefinition.PatronageInvestment.Medium || value==PatronageDefinition.PatronageInvestment.High;
        }
        private static bool MinorStreamCurrent(int viewer,int minor,string cacheKey,int turn)
        {
            if (string.IsNullOrEmpty(cacheKey) || SnapshotSyncHook.CacheKey!=cacheKey)
            {
                if (insideOrderCheck) checkIssue="SnapshotFrameChanged";
                return false;
            }
            bool entered=false;
            string failure=null;
            bool ok=CityRead.Locked(()=>
            {
                entered=true;
                if (AISnapshots.Game?.Turn!=turn)
                {
                    failure="TurnChanged";
                    return false;
                }
                if (!DiplomacyL1Access.TryContact(viewer,minor,out var actor,out var receiver))
                {
                    failure="MinorContactUnavailable";
                    return false;
                }
                if (!DiplomacyL1Access.PatronageQuote(actor,receiver,out var flags))
                {
                    failure="PatronageQuoteUnavailable";
                    return false;
                }
                if (flags!="None")
                {
                    failure="PatronageBlocked:"+flags;
                    return false;
                }
                return true;
            });
            if (!entered) return false;
            if (!ok && insideOrderCheck && failure!=null) checkIssue=failure;
            return ok;
        }

        // The target is the other people's visible army in both commands. A camp
        // belongs to the viewer. The army's owner selects the recipient/contract.
        private static GameActionResultDto PostMinorArmyOrder(int viewer,int turn,string actionId,string actionType,
            bool give,Dictionary<string,string> args)
        {
            GameActionResultDto Decline()=>Fail(actionId,actionType,"Refresh your current independent people offers.");
            int minor=RequireInt(args,"minorEmpireIndex");
            ulong target=RequireUlong(args,"armyGuid");
            ulong camp=give ? RequireUlong(args,"settlementGuid") : 0;
            var v=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (v==null || v.Meta.EmpireIndex!=viewer || v.Meta.Turn!=turn || minor<0 ||
                minor<v.Meta.NumberOfMajorEmpires || minor>byte.MaxValue)return Decline();
            var visible=MinorArmyBinding.Visible(v,minor,target);
            if (visible==null || give && v.Settlements.FindAll(x=>x.SettlementGuid==camp).Count!=1)return Decline();
            bool Current()
            {
                if (!SnapshotSyncHook.MatchesLoad(v.Meta.LoadId))return false;
                return CityRead.Locked(()=>
                {
                    var game=AISnapshots.Game;
                    var me=FindMajorEmpire(viewer);
                    if (game?.Turn!=turn ||
                        game.MinorEmpires==null || me==null || !game.IsPositionVisibleFor(visible.TileIndex,viewer))return false;
                    foreach (var peer in game.MinorEmpires)
                    {
                        if (peer==null || peer.EmpireIndex!=minor)continue;
                        if (!peer.IsAlive || peer.Armies==null || (peer.MajorEmpireMet & me.EmpireBits)==0)return false;
                        foreach (var army in peer.Armies)
                        {
                            if (army==null || (ulong)army.SimulationEntityGUID!=target || army.EmpireIndex!=minor)continue;
                            if (army.TileIndex!=visible.TileIndex || CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army,viewer) ||
                                !SandboxAccess.IsArmyLiveInSandbox(target))return false;
                            if (!give)return true;
                            if (me.Settlements==null)return false;
                            foreach (var own in me.Settlements)
                                if (own?.Empire?.EmpireIndex==viewer && (ulong)own.SimulationEntityGUID==camp)return true;
                            return false;
                        }
                        return false;
                    }
                    return false;
                });
            }
            if (give)return PostAndWaitOrder(viewer,actionId,actionType,new OrderGiveCampToMinorFaction
            {
                SettlementGUID=new SimulationEntityGUID(camp), ArmyGUID=new SimulationEntityGUID(target)
            },stillCurrent:Current);
            return PostAndWaitOrder(viewer,actionId,actionType,new OrderRentArmy
            {
                ArmyGUID=new SimulationEntityGUID(target)
            },stillCurrent:Current);
        }
    }
}
