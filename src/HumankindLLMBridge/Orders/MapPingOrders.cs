using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using Native=HumankindLLMBridge.SandboxAccess.PingFacts;

namespace HumankindLLMBridge
{
    internal static partial class LlmTurnBarrierController
    {
        // The native order validator must never wait for a controller lock.
        internal static bool HasPingInput(int seat)
        {
            if(!Monitor.TryEnter(BarrierLock))return false;
            try { return _enabled && _holdTurnUntilLlmReady && _suppressNativeAiBrain && LlmEmpires.Contains(seat); }
            finally { Monitor.Exit(BarrierLock); }
        }
    }

    // Only fields from the viewer's chosen row survive queueing. Never retain
    // another player's response bits, a whole map or an empire snapshot.
    internal sealed class MapPingSelection
    {
        internal const string ExpiredCode="PingSelectionExpired";
        internal volatile bool Reviewed,Expired;
        internal int Viewer { get; private set; }
        internal string Reference {get;private set;}
        private MatchSnapshotLifetime scope;
        private WeakReference<Order> selected;
        private int count,turn,frame,slot=-1,source,oldTile,tile,owner,territory;
        private int[] approvedPeers;
        private PingContent content;
        private PingTargetFilter filter;
        private bool create,acknowledge;

        private static bool AllyChoice(DiplomaticStateType state) =>
            state == DiplomaticStateType.Alliance;

        private static bool Number(Dictionary<string,string> p,string field,out int value)
        {
            value=-1;
            return p.TryGetValue(field,out string raw) && int.TryParse(raw,NumberStyles.None,
                CultureInfo.InvariantCulture,out value) && value>=0 && raw==value.ToString(CultureInfo.InvariantCulture);
        }

        internal static MapPingSelection Resolve(PlayerObservation publication,int seat,int expectedTurn,
            string action,Dictionary<string,string> p,out Order order)
        {
            order=null;
            var view=publication?.View;
            var m=view?.Meta;
            var board=view?.Map?.MapPings;
            var current=SnapshotSyncHook.ObservedScope;
            if (m==null || board==null || !m.IsAlive || m.EmpireIndex!=seat || m.Turn!=expectedTurn ||
                current==null || current.Closed || current.LoadId!=m.LoadId || current.GameId!=m.GameId ||
                !PlayerPingScope.Scoped(view) || !LlmTurnBarrierController.HasPingInput(seat) ||
                !MapPingAuthority.Ready || p==null)return null;
            var q=new MapPingSelection{scope=current,Viewer=seat,turn=m.Turn,frame=m.SandboxFrame,count=m.NumberOfMajorEmpires,
                create=action=="create_map_ping",acknowledge=action=="acknowledge_map_ping"};
            var peers=view.Diplomacy.MajorRelations.Where(r=>r!=null && PlayerPingScope.Known(view,r.OtherEmpireIndex));
            PlayerPingDto item;
            if(q.create)
            {
                if (p.Keys.Any(k => k != "tileIndex" && k != "content" && k != "targetFilter" && k != "expectedOwner") ||
                    !Number(p,"tileIndex",out q.tile) || !PlayerPingScope.Explored(view,q.tile) ||
                    !p.TryGetValue("content",out var label) || !board.Contents.Contains(label) ||
                    !Enum.TryParse(label,false,out q.content) || q.content==PingContent.Count || q.content.ToString()!=label ||
                    !p.TryGetValue("targetFilter",out var target) || !board.TargetFilters.Contains(target) ||
                    !Enum.TryParse(target,false,out q.filter) || q.filter.ToString()!=target)return null;
                if ((q.filter==PingTargetFilter.TileOwner)!=p.ContainsKey("expectedOwner"))return null;
                if (q.filter==PingTargetFilter.TileOwner)
                {
                    if (!Number(p,"expectedOwner",out q.owner) || !PlayerPingScope.Known(view,q.owner))return null;
                    var cell=view.Map.ExploredHexTiles.Single(x=>x!=null && x.TileIndex==q.tile);
                    q.territory=cell.TerritoryIndex;
                    var regions=view.Map.ExploredTerritories?.Where(t=>t!=null &&
                        t.TerritoryIndex==q.territory).Take(2).ToArray();
                    if (cell.VisibilityState!="LiveVisible" || q.territory<0 || regions==null ||
                        regions.Length!=1 || regions[0].OwnerEmpireIndex!=q.owner)return null;
                }
                else if(q.filter==PingTargetFilter.Allies)
                    peers=peers.Where(r=>r.OtherIsAlive==true &&
                        Enum.TryParse(r.DiplomaticState,false,out DiplomaticStateType state) &&
                        state.ToString()==r.DiplomaticState && AllyChoice(state));
                else if(q.filter!=PingTargetFilter.AllMajorEmpires)return null;
                // An active UI toggle can only locate or dismiss its pin.
                // Never use ProcessOrderCreatePingAt's implicit replacement branch.
                if (board.Items.Any(x=>x.SourceEmpireIndex==seat && x.Content==label))return null;
                item=null;
            }
            else
            {
                if (!q.acknowledge && action!="destroy_map_ping" || p.Count!=1 || !p.Keys.Contains("reference",StringComparer.Ordinal) ||
                    !p.TryGetValue("reference",out var key) || !PlayerPingScope.Opaque(key))return null;
                item=board.Items.SingleOrDefault(x=>x.Reference==key);
                if (item==null || q.acknowledge==(item.SourceEmpireIndex==seat) ||
                    !Enum.TryParse(item.Content,false,out q.content) || q.content.ToString()!=item.Content ||
                    q.content==PingContent.Count)return null;
            }
            q.approvedPeers=peers.Select(r=>r.OtherEmpireIndex).ToArray();
            if (q.approvedPeers.Length==0)return null;
            if (item!=null)
            {
                if (!publication.TryRead(item,out var index) || index>int.MaxValue ||
                    !(item.SourceEmpireIndex is int from) || !(item.TileIndex is int cell))return null;
                q.slot=(int)index;q.source=from;q.oldTile=cell;q.Reference=item.Reference;
            }
            if(q.create)order=new OrderCreatePingAt{Content=q.content,TileIndex=q.tile,TargetFilter=q.filter};
            else if(q.acknowledge)order=new OrderAcknowledgePing{PingIndex=q.slot};
            else order=new OrderDestroyPing{PingIndex=q.slot};
            q.selected=new WeakReference<Order>(order);
            return q;
        }

        internal bool Current(Order order,object validator,bool acknowledged)
        {
            if (Expired || !MapPingAuthority.Ready || !selected.TryGetTarget(out var exact) || !ReferenceEquals(exact,order) ||
                scope.Closed || !ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) || scope.GameId!=SandboxAccess.GameId ||
                !(AISnapshots.Game?.SandboxFrame>=frame) || AISnapshots.Game.Turn!=turn ||
                !LlmTurnBarrierController.HasPingInput(Viewer) ||
                !Native.ReadActor(Viewer,turn,count,out var actor,out var agency,out var world,out var pool) ||
                validator!=null && !ReferenceEquals(validator,agency))return false;

            bool Peer(int other)=>Native.Contact(actor,Viewer,other,out var state) &&
                (!create || filter!=PingTargetFilter.Allies || (AllyChoice(state) && Native.IsPeerAlive(other)));
            if(!approvedPeers.Any(Peer))return false;
            if (create)
            {
                if (!(order is OrderCreatePingAt put) || put.Content!=content || put.TileIndex!=tile ||
                    put.TargetFilter!=filter || !Native.Sight(Viewer,tile,false) ||
                    filter==PingTargetFilter.TileOwner && (!Native.Sight(Viewer,tile,true) || !Peer(owner) ||
                        !Native.SameOwner(world,tile,territory,owner)))return false;
            }
            else if (acknowledge ? !(order is OrderAcknowledgePing a) || a.PingIndex!=slot :
                !(order is OrderDestroyPing d) || d.PingIndex!=slot)return false;
            if (!acknowledge && (!Native.CurrentSlot(agency,content,out int owned) || owned!=slot))return false;
            if (create)return slot==-1 && Reference==null && !acknowledged;
            if (slot<0)return false;
            if (slot>=pool.Capacity || !Native.Sight(Viewer,oldTile,false))return false;
            var live=pool[slot];
            if (live.PoolAllocationIndex!=slot || live.PingContent!=content || live.SourceEmpireIndex!=source ||
                live.TileIndex!=oldTile || Reference!=PlayerPingScope.Reference(scope.GameId,scope.LoadId,turn,Viewer,
                    slot,source,oldTile,content.ToString(),MapPingAuthority.Incarnation(pool,slot)))return false;
            if(!acknowledge)return !acknowledged && source==Viewer;
            if(source==Viewer || !Peer(source))return false;
            // Only the selected viewer bit is evidence. Other readers may
            // acknowledge concurrently without expiring this selection.
            int bit=1<<Viewer;
            return (live.TargetEmpireBits&bit)!=0 && ((live.AcknowlegdeEmpireBits&bit)!=0)==acknowledged;
        }
    }

    internal static partial class OrderExecutor
    {
        private static GameActionResultDto SubmitMapPing(int viewer,int turn,string id,string type,Dictionary<string,string> p)
        {
            GameActionResultDto Stale()
            {
                var r=Fail(id,type,"Refresh the current map messages and verify the selected operation. No order sent.");
                r.FailureCode=MapPingSelection.ExpiredCode;
                return r;
            }
            if(!LlmTurnBarrierController.HasPingInput(viewer))return Stale();
            var own=SnapshotSyncHook.Player(viewer,true,true);
            var q=MapPingSelection.Resolve(own,viewer,turn,type,p,out var order);
            if(q==null)return Stale();
            MapPingAuthority.Bind(order,q);
            bool Live()=>SocietyCurrent(viewer,turn,actor=>actor.IsAlive && q.Current(order,null,false));
            var ticket=PostAndWaitOrder(viewer,id,type,order,stillCurrent:Live);
            if (q.Expired || ticket.OrderResponse=="SelectionUnconfirmed")
            {
                ticket.FailureCode=MapPingSelection.ExpiredCode;
                return ticket;
            }
            if (q.Reviewed && order is OrderAcknowledgePing && ticket.Succeeded && !ticket.IsTimeout &&
                ticket.PostOrderResponse=="Valid" && ticket.OrderResponse=="Valid" &&
                ticket.OrderType==nameof(OrderAcknowledgePing) && ticket.ActionId==id && ticket.ActionType==type)
            {
                bool seen=false;
                if (MainThreadWork.TryRun(()=>seen=q.Current(order,null,true),DefaultOrderTimeoutMs,out _) && seen)
                    ticket.ObservedPingAcknowledgement=q.Reference;
            }
            return ticket;
        }
    }
}
