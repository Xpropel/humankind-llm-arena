using System;
using System.Collections.Generic;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // A defender can retreat between two player observations. Correlate only a
    // successfully submitted, already visible pair with this attacker's own result.
    // Keep the opponent's roster and the native participant objects in the plugin.
    internal static class EngagementReceipts
    {
        private struct DistrictSubmission
        {
            public string Token;
            public string Kind;
            public ulong Target;
            public ulong? City;
            public ulong? ActiveBattle;
            public HumankindArena.PlayerScope.MatchSnapshotLifetime ProofScope;
        }

        private static readonly object Gate=new object();
        private static readonly Dictionary<(int seat,ulong army,ulong target),string> Submitted=
            new Dictionary<(int,ulong,ulong),string>();
        private static readonly Dictionary<(int seat,ulong army),DistrictSubmission> SubmittedDistrict=
            new Dictionary<(int,ulong),DistrictSubmission>();
        private static readonly HashSet<(int seat,ulong army)> ArmySubmittedActors=
            new HashSet<(int,ulong)>();
        private static readonly HashSet<(int seat,ulong army)> DistrictSubmittedActors=
            new HashSet<(int,ulong)>();
        private static readonly Dictionary<string,ulong> BoundNotificationBattle=
            new Dictionary<string,ulong>(StringComparer.Ordinal);
        private static readonly HashSet<ulong> BoundBattles=new HashSet<ulong>();
        private static readonly HashSet<ulong> SeenDistrictBattles=new HashSet<ulong>();
        private static readonly HashSet<ulong> AmbiguousDistrictBattles=new HashSet<ulong>();
        private static int current=-1;
        private static string load="";

        private static bool CurrentScope(int turn,string key,bool registering=false)
        {
            var scope=SnapshotSyncHook.ObservedBattleScope;
            if (SnapshotSyncHook.Closing || scope==null || scope.Closed || scope.CacheKey!=key)return false;
            // The order already passed its turn check. A gap may retain that ticket, never publish it.
            int? observed=Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn;
            return observed.HasValue ? observed.Value==turn : registering;
        }

        // A delayed completion must never evict a newer turn or a replacement load.
        private static bool EnterTurn(int turn,string key)
        {
            if (!CurrentScope(turn,key,registering:true) || load==key && current>turn)return false;
            if (load!=key || current!=turn)
            {
                Submitted.Clear();
                SubmittedDistrict.Clear();
                ArmySubmittedActors.Clear();
                DistrictSubmittedActors.Clear();
                BoundNotificationBattle.Clear();
                BoundBattles.Clear();
                SeenDistrictBattles.Clear();
                AmbiguousDistrictBattles.Clear();
                load=key;
                current=turn;
            }
            return true;
        }

        private static bool CurrentProof(DistrictSubmission district,int turn) =>
            OwnDistrictEngagement.Enabled && !SnapshotSyncHook.Closing && district.ProofScope!=null && !district.ProofScope.Closed &&
            ReferenceEquals(district.ProofScope,SnapshotSyncHook.ObservedBattleScope) &&
            Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn==turn;

        private static bool TryBindTokenToBattle(string token,ulong battleGuid)
        {
            if (string.IsNullOrEmpty(token) || battleGuid==0)return false;
            ulong existing;
            if (BoundNotificationBattle.TryGetValue(token,out existing))
            {
                if (existing==battleGuid)return true;
                // Two distinct BattleGUIDs matching one token on the same turn are ambiguous: poison permanently.
                BoundNotificationBattle[token]=0UL;
                return false;
            }
            // Preserve the reverse direction too. One battle cannot authenticate a second receipt.
            if (!BoundBattles.Add(battleGuid))return false;
            BoundNotificationBattle[token]=battleGuid;
            return true;
        }

        internal static void Record(GameActionResultDto ticket,int seat,int turn,string key,ulong army,ulong target)
        {
            if (string.IsNullOrEmpty(key) || ticket==null || !ticket.Succeeded || ticket.IsTimeout ||
                ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
                (ticket.OrderType!="OrderCreateBattle" && ticket.OrderType!="OrderGoToAndCreateBattle") ||
                seat<0 || turn<0 || army==0 || target==0 || army==target || SnapshotSyncHook.CacheKey!=key)return;
            lock (Gate)
            {
                if(!EnterTurn(turn,key))return;
                var actorKey=(seat,army);
                ArmySubmittedActors.Add(actorKey);
                if (SubmittedDistrict.ContainsKey(actorKey))
                    SubmittedDistrict[actorKey]=new DistrictSubmission { Token="" };
                var pair=(seat,army,target);
                // Two direct orders for the same pair or mixing army+district for one actor cannot be disambiguated.
                if (Submitted.ContainsKey(pair)) {Submitted[pair]="";return;}
                if (DistrictSubmittedActors.Contains(actorKey)) {Submitted[pair]="";return;}
                string token=Guid.NewGuid().ToString("N");
                Submitted.Add(pair,token);
                ticket.EngagementReceipt=token;
            }
        }

        internal static void RecordDistrict(GameActionResultDto ticket,int seat,int turn,string key,
            ulong army,ulong target,string kind,ulong? city,OwnDistrictEngagement.Watch witness=null)
        {
            if (string.IsNullOrEmpty(key) || ticket==null || !ticket.Succeeded || ticket.IsTimeout ||
                ticket.OrderResponse!="Valid" || ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
                (ticket.OrderType!="OrderCreateBattle" && ticket.OrderType!="OrderGoToAndCreateBattle") ||
                (kind!="District" && kind!="MainBorough") ||
                seat<0 || turn<0 || army==0 || target==0 || army==target || SnapshotSyncHook.CacheKey!=key)return;
            ulong? normalizedCity=city.HasValue && city.Value!=0 ? city : null;
            ulong? verified=witness?.Confirm(ticket,seat,turn,key,army,target,kind);
            if(verified==0UL)verified=null;
            lock (Gate)
            {
                if(!EnterTurn(turn,key))return;
                var actorKey=(seat,army);
                // Keep the battle claim even when this actor's second receipt is invalidated.
                if(verified.HasValue && !SeenDistrictBattles.Add(verified.Value))
                    AmbiguousDistrictBattles.Add(verified.Value);
                DistrictSubmittedActors.Add(actorKey);
                // Two attack orders by the same army on one turn cannot be disambiguated for district targets.
                if (ArmySubmittedActors.Contains(actorKey) || SubmittedDistrict.ContainsKey(actorKey))
                {
                    SubmittedDistrict[actorKey]=new DistrictSubmission { Token="" };
                    return;
                }
                string token=Guid.NewGuid().ToString("N");
                SubmittedDistrict.Add(actorKey,new DistrictSubmission
                {
                    Token=token,
                    Kind=kind,
                    Target=target,
                    ActiveBattle=verified,
                    ProofScope=verified.HasValue?witness.Scope:null,
                    City=normalizedCity
                });
                ticket.EngagementReceipt=token;
            }
        }

        // Called on this seat's own participant row before visibility projection.
        // A known, legal dispatch can outlive sight of its target (e.g. at sea).
        // No opponent id, route or new entity is looked up or returned.
        internal static string ForActiveAttack(int seat,int turn,BattleCompleteState battle)
        {
            if (battle==null || battle.BattleGuid==0 || battle.IsFinished || battle.IsAmbush!=false ||
                battle.AttackerEmpireIndex!=seat || battle.ViewerTurn?.EmpireIndex!=seat ||
                battle.DefenderEmpireIndex<0 || battle.DefenderEmpireIndex==seat ||
                battle.AttackerMainArmyGuid==0)return null;
            string key=SnapshotSyncHook.CacheKey;
            lock (Gate)
            {
                if (load!=key || turn!=current || !CurrentScope(turn,key))return null;
                var actor=(seat,battle.AttackerMainArmyGuid);
                if (SubmittedDistrict.TryGetValue(actor,out var district))
                {
                    if (district.Kind!="MainBorough" || district.ActiveBattle!=battle.BattleGuid ||
                        !CurrentProof(district,turn) ||
                        string.IsNullOrEmpty(district.Token) || ArmySubmittedActors.Contains(actor) ||
                        AmbiguousDistrictBattles.Contains(battle.BattleGuid) || battle.BattleState!="Siege" ||
                        battle.ViewerTurn.OwnContenderVerified!=true || battle.ViewerTurn.BattleState!="Siege" ||
                        battle.ViewerTurn.OwnGroupRole!="Attacker" || battle.ViewerTurn.ViewerRole!="Attacker")return null;
                    return TryBindTokenToBattle(district.Token,battle.BattleGuid)?district.Token:null;
                }
                if (battle.DefenderMainArmyGuid==0 || Submitted.Count==0 || SeenDistrictBattles.Contains(battle.BattleGuid))return null;
                return Submitted.TryGetValue((seat,battle.AttackerMainArmyGuid,battle.DefenderMainArmyGuid),out var token)
                    && token!="" && TryBindTokenToBattle(token,battle.BattleGuid)?token:null;
            }
        }

        private static ulong MainArmy(BattleGroupAftermathInfo group)
        {
            var lists=group.BattleContenderAftermathInfos;
            if (lists==null)return 0;
            ulong selected=0;
            foreach (var army in lists)
            {
                if (army.EmpireIndex!=group.LeaderEmpireIndex || army.ParticipantAftermathInfosCount==0)continue;
                var units=army.ParticipantAftermathInfos;
                if (units==null || army.ParticipantAftermathInfosCount<0 || army.ParticipantAftermathInfosCount>units.Length)
                    return 0;
                for (int i=0;i<army.ParticipantAftermathInfosCount;i++)
                {
                    var party=units[i];
                    if (party.EmpireIndex!=group.LeaderEmpireIndex || party.ParticipantType.ToString()!="Army" ||
                        party.ParticipantRole.ToString()!="MainParticipant")continue;
                    if (selected!=0 || (ulong)party.ParticipantGUID==0)return 0;
                    selected=party.ParticipantGUID;
                }
            }
            return selected;
        }

        private static bool TryReadSingleMainCity(BattleGroupAftermathInfo group,out ulong cityGuid,out bool sawCityMain)
        {
            cityGuid=0;
            sawCityMain=false;
            var lists=group.BattleContenderAftermathInfos;
            if (lists==null)return false;
            foreach (var contender in lists)
            {
                if (contender.EmpireIndex!=group.LeaderEmpireIndex || contender.ParticipantAftermathInfosCount==0)continue;
                var parties=contender.ParticipantAftermathInfos;
                if (parties==null || contender.ParticipantAftermathInfosCount<0 || contender.ParticipantAftermathInfosCount>parties.Length)
                    return false;
                for (int i=0;i<contender.ParticipantAftermathInfosCount;i++)
                {
                    var party=parties[i];
                    if (party.EmpireIndex!=group.LeaderEmpireIndex || party.ParticipantRole.ToString()!="MainParticipant")continue;
                    if (party.ParticipantType.ToString()=="City")
                    {
                        if (sawCityMain || (ulong)party.ParticipantGUID==0)return false;
                        sawCityMain=true;
                        cityGuid=party.ParticipantGUID;
                    }
                }
            }
            return true;
        }

        internal static string ForOwnNotification(int seat,int turn,BattleAftermathInfo info)
        {
            if (info.Attacker.LeaderEmpireIndex!=seat || info.Defender.LeaderEmpireIndex==seat ||
                info.WasAmbush || (ulong)info.BattleGUID==0)return null;
            string key=SnapshotSyncHook.CacheKey;
            lock (Gate)
            {
                if (current!=turn || load!=key || !CurrentScope(turn,key) ||
                    (Submitted.Count==0 && SubmittedDistrict.Count==0))return null;
                bool claimed=SeenDistrictBattles.Contains((ulong)info.BattleGUID);
                if (claimed && !info.WasSiege)return null;
                ulong actor=MainArmy(info.Attacker);
                if (actor==0)return null;
                if (!info.WasSiege)
                {
                    ulong target=MainArmy(info.Defender);
                    if (target!=0 && !DistrictSubmittedActors.Contains((seat,actor)) &&
                        Submitted.TryGetValue((seat,actor,target),out var token) && token!="")
                        return TryBindTokenToBattle(token,(ulong)info.BattleGUID)?token:null;
                }
                var actorKey=(seat,actor);
                if (ArmySubmittedActors.Contains(actorKey) ||
                    !SubmittedDistrict.TryGetValue(actorKey,out var dist) ||
                    string.IsNullOrEmpty(dist.Token))
                    return null;
                if (claimed && !dist.ActiveBattle.HasValue)return null;
                if (dist.ActiveBattle.HasValue && (dist.ActiveBattle!=(ulong)info.BattleGUID ||
                    !CurrentProof(dist,turn) ||
                    AmbiguousDistrictBattles.Contains(dist.ActiveBattle.Value)))return null;
                bool expectSiege=dist.Kind=="MainBorough";
                if (info.WasSiege!=expectSiege)return null;
                if (!TryReadSingleMainCity(info.Defender,out ulong mainCity,out bool sawCityMain))return null;
                if (sawCityMain && dist.City.HasValue && mainCity!=dist.City.Value)return null;
                // A main army alone cannot identify the submitted district.
                if (expectSiege && !dist.ActiveBattle.HasValue && (!sawCityMain || !dist.City.HasValue))return null;
                return TryBindTokenToBattle(dist.Token,(ulong)info.BattleGUID)?dist.Token:null;
            }
        }
    }
}
