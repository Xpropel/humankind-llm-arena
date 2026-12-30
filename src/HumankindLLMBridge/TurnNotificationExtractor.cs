using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Localization;
using Amplitude.Mercury.UI;
using UIMapper = Amplitude.UI.UIMapper;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using Math = System.Math;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static class TurnNotificationExtractor
    {
        // DataUtils builds its cache from this existing database, indexed by the exact CLR name.
        // Do not initialize a desktop UI class or invoke a description callback during capture.
        private static IDatabase<UIMapper> DisplayTable()
        {
            try { return Databases.GetDatabase<UIMapper>(false); }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool VerifiedDescriptionBuild()
        {
            // Type metadata only. A Type object does not execute its static initializer.
            var controller=AccessTools.TypeByName("Amplitude.Mercury.UI.NotificationsController");
            return NoticeDescriptionProof.Verified(controller?.Module.ModuleVersionId,
                typeof(Notification).Module.ModuleVersionId,typeof(NotificationUIMapper).Module.ModuleVersionId,
                typeof(UIMapper).Module.ModuleVersionId,typeof(ILocalizationService).Module.ModuleVersionId);
        }

        private static void ReadDisplay(TurnNotificationDto row, Type type, IDatabase<UIMapper> table)
        {
            if (table==null) return;
            try
            {
                if (!table.TryGetValue(new StaticString(type.Name),out var raw) ||
                    !(raw is NotificationUIMapper mapper) || mapper==null)return;
                row.Channel=mapper.Category.ToString();
                // Only the localized generic title of the event, never a format string or
                // interpolated city, player or unit data. The payload remains independently scoped.
                string title=CompleteHumanStateExtractor.ResolveLocalizationDisplayText(mapper.Title);
                if (!string.IsNullOrWhiteSpace(title) && title.IndexOfAny(new[]{'{','}','[',']','<','>','\r','\n'})<0)
                    row.Summary=title;
                if (NotificationGuard.StaticDescriptionSource(row) && NotificationGuard.Fieldless(type) &&
                    VerifiedDescriptionBuild())
                {
                    // UILabel and TextUtils both localize a leading percent key and preserve literal labels.
                    string text=mapper.Description;
                    if (!string.IsNullOrEmpty(text) && text[0]=='%')
                        text=LocalizationResolver.LocalizeKey(text,string.Empty);
                    if (NotificationGuard.PlainDescription(text))row.StaticDescription=text;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* A missing UI translation cannot discard a received event. */ }
        }

        internal static bool TryParseNotificationCategory(Type type, out string category)
        {
            category = null;
            if (type == null || type.Assembly != typeof(Notification).Assembly || type.Namespace != typeof(Notification).Namespace)
                return false;
            string name = type.Name;
            int suffixLen = name.EndsWith("NotificationData", StringComparison.Ordinal) ? "NotificationData".Length
                : (type.IsValueType && name.EndsWith("Notification", StringComparison.Ordinal) ? "Notification".Length
                : (type.IsValueType && name.EndsWith("_Data", StringComparison.Ordinal) ? "_Data".Length : 0));
            if (suffixLen <= 0 || name.Length <= suffixLen) return false;
            category = name.Substring(0, name.Length - suffixLen);
            return true;
        }

        // Mirrors the 8 native gameplay UI ShouldIgnore predicates in NotificationsController..cctor
        // strictly viewer-scoped (zero implicit host-seat reads) and fail-open when pools are unavailable.
        internal static bool ShouldIgnore(object data, int viewerIndex)
        {
            if (data == null || viewerIndex < 0) return false;
            try
            {
                switch (data)
                {
                    case DiplomaticAgreementSignedNotificationData signed:
                        return signed.InitiatorEmpireIndex == viewerIndex;
                    case DiplomaticAgreementRefusedNotificationData refused:
                        return refused.InitiatorEmpireIndex == viewerIndex;
                    case CuriosityCollectedNotificationData curiosity:
                        return curiosity.PoolAllocationIndex < 0;
                    case CityManipulatedByThemNotificationData manipThem:
                        return IsSettlementMissing((ulong)manipThem.CityGuid);
                    case CityManipulatedByUsNotificationData manipUs:
                        return IsSettlementMissing((ulong)manipUs.CityGuid);
                    case ArmyDisorganizedByThemNotificationData disorg:
                        return IsArmyMissing((ulong)disorg.ArmyGuid);
                    case BattleWonNotificationData battleWon:
                        return battleWon.IsSiege && IsSiegeSettlementMissing(battleWon.BattlePosition);
                    case BattleLostNotificationData battleLost:
                        return battleLost.IsSiege && IsSiegeSettlementMissing(battleLost.BattlePosition);
                    case BombardmentSufferedNotificationData bombardment:
                        return NotificationPayload.IsBombardmentStackAcknowledgedByViewer(
                            bombardment.StackPoolAllocationIndex, viewerIndex);
                    default:
                        return false;
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static bool IsSettlementMissing(ulong guid)
        {
            bool hasL1 = WorldL1Pools.TryGetSettlementInfoPool(out var l1Pool, out int l1Cap);
            var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            if (!hasL1 && (uiData == null || uiData.SettlementInfo.Data == null ||
                uiData.SettlementInfo.Length < 0 || uiData.SettlementInfo.Length > uiData.SettlementInfo.Data.Length))
                return false;
            if (guid == 0UL) return true;
            int len = hasL1 ? l1Cap : uiData.SettlementInfo.Length;
            for (int i = 0; i < len; i++)
            {
                var row = hasL1 ? l1Pool[i] : uiData.SettlementInfo.Data[i];
                if (row.PoolAllocationIndex == i && row.SimulationEntityGUID == guid) return false;
            }
            return true;
        }

        private static bool IsArmyMissing(ulong guid)
        {
            bool hasL1 = WorldL1Pools.TryGetArmyInfoPool(out var l1Pool, out int l1Cap);
            var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            if (!hasL1 && (uiData == null || uiData.ArmyInfo.Data == null ||
                uiData.ArmyInfo.Length < 0 || uiData.ArmyInfo.Length > uiData.ArmyInfo.Data.Length))
                return false;
            if (guid == 0UL) return true;
            int len = hasL1 ? l1Cap : uiData.ArmyInfo.Length;
            for (int i = 0; i < len; i++)
            {
                var row = hasL1 ? l1Pool[i] : uiData.ArmyInfo.Data[i];
                if (row.PoolAllocationIndex == i && row.SimulationEntityGUID == guid) return false;
            }
            return true;
        }

        private static bool IsSiegeSettlementMissing(WorldPosition pos)
        {
            if (!pos.IsWorldPositionValid()) return false;
            int tileIndex = pos.ToTileIndex();
            var world = AISnapshots.World;
            if (world?.TileInfo == null || tileIndex < 0 || tileIndex >= world.TileInfo.Length) return false;
            int terrIdx = world.TileInfo[tileIndex].TerritoryIndex;
            if (terrIdx < 0) return false;
            ulong settlementGuid;
            if (WorldL1Pools.TryGetTerritoryInfo(terrIdx, out var l1Terr, out bool l1Ready))
            {
                settlementGuid = l1Terr.SettlementGUID;
            }
            else if (l1Ready)
            {
                return false;
            }
            else
            {
                var uiData = UISnapshots.GameSnapshot?.PresentationData;
                if (uiData == null || uiData.TerritoryInfo.Data == null ||
                    terrIdx >= Math.Min(uiData.TerritoryInfo.Length, uiData.TerritoryInfo.Data.Length))
                    return false;
                settlementGuid = uiData.TerritoryInfo.Data[terrIdx].SettlementGUID;
            }
            return IsSettlementMissing(settlementGuid);
        }

        public static void PopulateNotifications(EmpireCompleteHumanView view,int empireIndex,int currentTurn,
            Dictionary<int,CompetitiveDeedDto> deedNotices,
            Dictionary<TurnNotificationDto,PendingBattleSlotNotice> pendingBattleNotices = null)
        {
            if (view?.Meta?.EmpireIndex!=empireIndex || empireIndex<0 || view.Meta.Turn!=currentTurn ||
                view.EventsAndNotifications==null)return;
            var actor=SandboxAccess.TryGetSimMajorEmpire(empireIndex);
            if (actor==null || !(AccessTools.Field(actor.GetType(),"Index")?.GetValue(actor) is int index) ||
                index!=empireIndex)return;
            string load=SnapshotSyncHook.CacheKey;
            if (string.IsNullOrEmpty(load))return;
            NotificationTimelineCache.ObserveCities(load,view);
            var rawList=SandboxAccess.GetEmpireNotificationsList(empireIndex);
            if (rawList==null)return;
            var department=AccessTools.Field(actor.GetType(),"DepartmentOfCommunication")?.GetValue(actor);
            if (department==null || !ReferenceEquals(rawList,
                AccessTools.Field(department.GetType(),"Notifications")?.GetValue(department)))return;
            var events=view.EventsAndNotifications;
            int count=rawList.Count;
            var display=count>0 ? DisplayTable() : null;
            int missing=0;
            var keptRaw=new List<Notification>(count);
            var payload=new NotificationPayload(view,load,deedNotices,pendingBattleNotices);
            for (int i=0;i<count;i++)
            {
                if (!(rawList[i] is Notification notice) || notice.NotificationId<0){missing++;continue;}
                FieldInfo field=null;
                Type type=null;
                object data=null;
                string category=null;
                bool hasKnownData=false;
                bool readFailed=false;
                try
                {
                    // One native wrapper field. IL proves Notification / Notification<T> carries no creation turn
                    // (only NotificationId, NotificationPriority, NotificationStatus, NotificationFlags, and Data).
                    // Payload members and any real native event turns are deliberately enumerated per concrete event.
                    field=notice.GetType().GetField("Data",BindingFlags.Instance|BindingFlags.Public);
                    type=field?.FieldType;
                    if (TryParseNotificationCategory(type, out category))
                    {
                        data=field.GetValue(notice);
                        if (data!=null && data.GetType()==type)
                        {
                            if (ShouldIgnore(data, empireIndex)) continue;
                            hasKnownData=true;
                        }
                    }
                }
                catch (Exception) { readFailed=true; }
                int? first=NotificationTimelineCache.GetFirstSeenTurn(load,empireIndex,notice.NotificationId,currentTurn);
                var row=new TurnNotificationDto
                {
                    NotificationId=notice.NotificationId,
                    ViewerEmpireIndex=empireIndex,
                    ObservedAtTurn=currentTurn,
                    FirstSeenTurn=first.HasValue ? first.Value : -1,
                    IsNewThisTurn=first.HasValue && first.Value==currentTurn,
                    Priority=notice.NotificationPriority.ToString(),
                    Status=notice.NotificationStatus.ToString(),
                    Flags=NativeFlags.Describe(notice.NotificationFlags),
                    DataType=notice.GetType().Name,
                    PayloadComplete=false
                };
                if (!readFailed && hasKnownData)
                {
                    try
                    {
                        row.DataType=type.Name;
                        row.Category=category;
                        ReadDisplay(row,type,display);
                        payload.Write(row,data);
                    }
                    catch (Exception) { row.PayloadComplete=false; }
                }
                else if (!readFailed && !string.IsNullOrEmpty(category) && type!=null)
                {
                    row.DataType=type.Name;
                    row.Category=category;
                }
                if (!NotificationGuard.ValidDescription(row))row.StaticDescription=null;
                keptRaw.Add(notice);
                events.RecentNotifications.Add(row);
            }
            events.NotificationCount=events.RecentNotifications.Count+missing;
            events.UnreadableNotificationCount=missing;
            events.NotificationsTruncated=missing!=0 || rawList.Count!=count;
            if (events.NotificationsTruncated==false)
            {
                try { SandboxAccess.PublishBattlePins(view,rawList); }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* Keep the report without a dismissal token. */ }
                try { BattleVerdictNotice.Bind(view.Meta,load,keptRaw,events.RecentNotifications); }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* Preserve the received payload without an uncertain link. */ }
            }
        }
    }
}
