using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        // World.PingInfo is the input to PingSnapshot.Synchronize. The UI
        // snapshot itself belongs to one screen and cannot stand in for a seat.
        internal static class PingFacts
        {
            private static readonly FieldInfo PoolField=AccessTools.Field(WorldSimType,"PingInfo");
            private static readonly FieldInfo Slots=AccessTools.Field(DeptCommType,"PingIndexPerContent");
            private static readonly FieldInfo TileData=AccessTools.Field(WorldSimType,"TileInfo");
            private static readonly FieldInfo ActorAlive=AccessTools.Field(EmpireSimType,"IsAlive");
            private static readonly FieldInfo ActorBits=AccessTools.Field(MajorEmpireSimType,"Bits");
            private static readonly FieldInfo Relations=AccessTools.Field(MajorEmpireSimType,"DiplomaticRelationByOtherEmpireIndex");
            private static readonly FieldInfo Instance=AccessTools.Field(typeof(SandboxManager),"Sandbox");
            private static readonly PropertyInfo Turn=AccessTools.Property(SandboxType,"Turn");
            private static readonly PropertyInfo Online=AccessTools.Property(SandboxType,"IsSessionOnline");
            private static readonly PropertyInfo Role=AccessTools.Property(SandboxType,"Role");
            private static readonly Type RelationType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
            private static readonly FieldInfo Left=AccessTools.Field(RelationType,"LeftEmpireIndex");
            private static readonly FieldInfo Right=AccessTools.Field(RelationType,"RightEmpireIndex");
            private static readonly FieldInfo RelationState=AccessTools.Field(RelationType,"CurrentState");
            private static readonly FieldInfo State=AccessTools.Field(RelationType,"DiplomaticState");
            private static readonly FieldInfo LeftKnows=AccessTools.Field(
                AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticState_PartialyKnown"),"LeftKnowRight");

            internal static PoolAllocator<PingInfo> Pool(object world) =>
                world==null ? null : PoolField.GetValue(world) as PoolAllocator<PingInfo>;

            internal static bool ReadActor(int seat,int turn,int count,out object actor,out object agency,
                out object world,out PoolAllocator<PingInfo> pool)
            {
                actor=agency=world=null;pool=null;
                if (count<=0 || count>sizeof(int)*8 || seat<0 || seat>=count || count!=NumberOfMajorEmpires ||
                    !(Instance.GetValue(null) is object instance) || !Equals(Turn.GetValue(instance,null),turn) ||
                    !Equals(Online.GetValue(instance,null),false) || Role.GetValue(instance,null)?.ToString()!="Authority")
                    return false;
                actor=TryGetSimMajorEmpire(seat);
                if (actor==null || !Equals(ActorAlive.GetValue(actor),true) ||
                    !Equals(ActorBits.GetValue(actor),1<<seat) ||
                    !(FiEmpires.GetValue(null) is Array empires) || seat>=empires.Length ||
                    !ReferenceEquals(empires.GetValue(seat),actor))return false;
                agency=FiDeptComm.GetValue(actor);
                world=FiWorld.GetValue(null);
                pool=Pool(world);
                return agency!=null && pool!=null;
            }

            internal static bool IsPeerAlive(int other)
            {
                object peer = TryGetSimMajorEmpire(other);
                return peer != null && Equals(ActorAlive.GetValue(peer), true);
            }

            internal static bool CurrentSlot(object agency,PingContent content,out int slot)
            {
                slot=-1;
                if (agency==null || !(Slots.GetValue(agency) is int[] slots) ||
                    (int)content<0 || (int)content>=slots.Length || content==PingContent.Count)return false;
                slot=slots[(int)content];
                return slot>=-1;
            }

            // The partial-contact relation is directional. Match SynchronizeRelations
            // and the same owner's IsMajorEmpireKnown without reading another inbox.
            internal static bool Contact(object actor,int viewer,int peer,out DiplomaticStateType state)
            {
                state=default(DiplomaticStateType);
                if (viewer==peer || peer<0 || !(Relations.GetValue(actor) is Array rows) || peer>=rows.Length ||
                    !(rows.GetValue(peer) is object relation) || !(Left.GetValue(relation) is int left) ||
                    !(Right.GetValue(relation) is int right) ||
                    !(left==viewer && right==peer || right==viewer && left==peer) ||
                    !(RelationState.GetValue(relation) is DiplomaticStateType value) ||
                    !Enum.IsDefined(typeof(DiplomaticStateType),value) || value==DiplomaticStateType.Unknown)return false;
                state=value;
                if (value!=DiplomaticStateType.PartialyKnown)return true;
                var data=State.GetValue(relation);
                return data!=null && LeftKnows.DeclaringType.IsInstanceOfType(data) &&
                    LeftKnows.GetValue(data) is bool knows && knows==(left==viewer);
            }

            internal static bool Sight(int seat,int tile,bool live)
            {
                var controller=ReadMapSightController(seat);
                if (controller==null || tile<0)return false;
                var method=AccessTools.Method(controller.GetType(),live?"IsWorldPositionVisibleFor":"IsWorldPositionExploredFor",
                    new[]{typeof(int),typeof(int)});
                return method?.Invoke(controller,new object[]{tile,seat}) is bool visible && visible;
            }

            private static object Entity(object owner,string name)
            {
                if (owner==null)return null;
                var reference=AccessTools.Field(owner.GetType(),name)?.GetValue(owner);
                return reference==null?null:AccessTools.Property(reference.GetType(),"Entity")?.GetValue(reference,null);
            }

            // TargetFilter.TileOwner routes by Region.Settlement.Empire. Do not
            // inspect it until the caller has proved this tile is live-visible.
            internal static bool SameOwner(object world,int tile,int territory,int expected)
            {
                if (territory<0 || expected<0 || !(TileData.GetValue(world) is ArrayWithFrame<TileInfo> tiles) ||
                    tiles.Data==null || tile<0 || tile>=tiles.Length || tile>=tiles.Data.Length ||
                    tiles.Data[tile].TerritoryIndex!=territory || !(FiWorldTerritories.GetValue(world) is Array land) ||
                    territory>=land.Length || !(land.GetValue(territory) is object area) ||
                    !Equals(AccessTools.Field(area.GetType(),"Index")?.GetValue(area),territory))return false;
                var empire=Entity(Entity(Entity(area,"Region"),"Settlement"),"Empire");
                return empire!=null && ReferenceEquals(empire,TryGetSimMajorEmpire(expected));
            }
        }
    }

    internal static class MapPingFacts
    {
        private static readonly string[] Contents=Enum.GetNames(typeof(PingContent)).Where(x=>x!=nameof(PingContent.Count)).ToArray();
        private static readonly string[] Filters=Enum.GetNames(typeof(PingTargetFilter));

        internal static void Capture(EmpireCompleteHumanView view,MatchSnapshotLifetime scope)
        {
            try
            {
                var m=view?.Meta;
                if (m==null || scope==null || scope.Closed || !m.IsAlive || m.GameId!=scope.GameId ||
                    !string.IsNullOrEmpty(m.LoadId) && m.LoadId!=scope.LoadId ||
                    m.Turn<0 || m.SandboxFrame<0 || view.Map?.HexTilesIncluded!=true ||
                    view.Diplomacy?.MajorRelations==null || view.UnavailableSections==null ||
                    view.UnavailableSections.Any(k => k == "Domain1.Meta" || k == "Domain8.Map" || k == "Domain10.Diplomacy" || k == "Map.ViewerIdentity") ||
                    !view.Diplomacy.MajorRelations.Any(r=>r!=null && PlayerPingScope.Known(view,r.OtherEmpireIndex)) ||
                    !MapPingAuthority.Ready ||
                    !SandboxAccess.PingFacts.ReadActor(m.EmpireIndex,m.Turn,m.NumberOfMajorEmpires,
                        out var actor,out var agency,out _,out var pool))return;

                int viewer=m.EmpireIndex;
                var known=new HashSet<int>();
                bool hasLivingAlly=false;
                for (int rIdx=0;rIdx<view.Diplomacy.MajorRelations.Count;rIdx++)
                {
                    var rel=view.Diplomacy.MajorRelations[rIdx];
                    if (rel==null || !PlayerPingScope.Known(view,rel.OtherEmpireIndex))continue;
                    if (!SandboxAccess.PingFacts.Contact(actor,viewer,rel.OtherEmpireIndex,out DiplomaticStateType relState))continue;
                    known.Add(rel.OtherEmpireIndex);
                    if (rel.OtherIsAlive==true && relState==DiplomaticStateType.Alliance &&
                        SandboxAccess.PingFacts.IsPeerAlive(rel.OtherEmpireIndex))
                    {
                        hasLivingAlly=true;
                    }
                }
                if (known.Count==0)return;
                var items=new List<PlayerPingDto>();
                var keys=new HashSet<(int,PingContent)>();
                int capacity=pool.Capacity;
                for(int i=0;i<capacity;i++)
                {
                    var row=pool[i];
                    int source=row.SourceEmpireIndex;
                    if (row.PoolAllocationIndex!=i ||
                        !PlayerPingScope.Inbox(viewer,source,m.NumberOfMajorEmpires,known.Contains(source),
                            row.TargetEmpireBits,row.AcknowlegdeEmpireBits) ||
                        !PlayerPingScope.Explored(view,row.TileIndex) ||
                        !SandboxAccess.PingFacts.Sight(viewer,row.TileIndex,false))continue;
                    string content=row.PingContent.ToString();
                    if (!Contents.Contains(content) || !keys.Add((source,row.PingContent)))return;
                    if (source==viewer && (!SandboxAccess.PingFacts.CurrentSlot(agency,row.PingContent,out int slot) || slot!=i))
                        return;
                    var item=new PlayerPingDto{Content=content,TileIndex=row.TileIndex,SourceEmpireIndex=source,
                        Reference=PlayerPingScope.Reference(m.GameId,scope.LoadId,m.Turn,viewer,i,source,row.TileIndex,
                            content,MapPingAuthority.Incarnation(pool,i))};
                    if (!PlayerPingScope.Opaque(item.Reference))return;
                    PlayerObservation.Remember(item,(ulong)i);
                    items.Add(item);
                }
                // Do not leak the pool traversal order, free slots or recipient masks.
                if (!MapPingAuthority.Ready || scope.Closed || capacity!=pool.Capacity)return;
                var filters = hasLivingAlly
                    ? Filters.ToList()
                    : Filters.Where(f => !string.Equals(f, nameof(PingTargetFilter.Allies), StringComparison.Ordinal)).ToList();
                view.Map.MapPings=new PlayerPingsDto
                {
                    GameId=m.GameId,LoadId=scope.LoadId,Turn=m.Turn,Frame=m.SandboxFrame,ViewerEmpireIndex=viewer,
                    Contents=Contents.ToList(),TargetFilters=filters,
                    Items=items.OrderBy(x=>x.SourceEmpireIndex).ThenBy(x=>x.Content,StringComparer.Ordinal).ToList()
                };
            }
            catch(Exception) { CaptureDiagnostics.Unavailable(); /* No published menu on an incomplete capture. */ }
        }
    }
}
