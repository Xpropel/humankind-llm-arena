#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Natural wonder names are authorized by explored hexes. A compact
    // observation keeps the deed, reward and icons, but has no such evidence.
    // Never change a DTO retained by a concurrent full view or by a replay.
    public static class CompactDeeds
    {
        public static void Project(EmpireCompleteHumanView source,out WondersAndProjectsState projects,
            out EventsAndNotificationsState events)
        {
            var p=projects=source.WondersAndProjects;
            var e=events=source.EventsAndNotifications;
            if(p?.CompetitiveDeeds==null || !p.CompetitiveDeeds.Any(NeedsMap))return;
            projects=new WondersAndProjectsState
            {
                WonderClaimInfluenceThreshold=p.WonderClaimInfluenceThreshold,ClaimInfluenceExact=p.ClaimInfluenceExact,
                ClaimAnyWonderFailures=p.ClaimAnyWonderFailures,ClaimableWondersTotalCount=p.ClaimableWondersTotalCount,
                ArtificialWonders=p.ArtificialWonders,EmpireWideConstructions=p.EmpireWideConstructions,
                NationalProjects=p.NationalProjects,NationalProjectDefinitions=p.NationalProjectDefinitions,
                CompetitiveDeedsEnabled=p.CompetitiveDeedsEnabled,CompetitiveDeedsObserved=p.CompetitiveDeedsObserved,
                CompetitiveDeeds=p.CompetitiveDeeds.Select(d=>NeedsMap(d)?RemoveSite(d):d).ToList()
            };
            if(e?.RecentNotifications==null || !e.RecentNotifications.Any(HasSite))return;
            var hidden=p.CompetitiveDeeds.Where(NeedsMap).Select(d=>(d.DefinitionName,d.MapTargetName));
            var omitted=new HashSet<(string,string)>(hidden);
            events=new EventsAndNotificationsState
            {
                HasPendingNarrativeChoice=e.HasPendingNarrativeChoice,NarrativeListComplete=e.NarrativeListComplete,
                PendingNarrativeEvents=e.PendingNarrativeEvents,NotificationCount=e.NotificationCount,
                NotificationsTruncated=e.NotificationsTruncated,UnreadableNotificationCount=e.UnreadableNotificationCount,
                RecentNotifications=e.RecentNotifications.Select(n=>RemoveSite(n,omitted)).ToList()
            };
        }

        private static bool NeedsMap(CompetitiveDeedDto row)=>row?.DeedType=="PerNaturalWonder" && row.MapTargetName!=null;
        private static CompetitiveDeedDto RemoveSite(CompetitiveDeedDto d)=>new CompetitiveDeedDto
        {
            DefinitionName=d.DefinitionName,LocalizedName=d.LocalizedName,Description=d.Description,DeedType=d.DeedType,
            ViewerEmpireIndex=d.ViewerEmpireIndex,IsSpecified=d.IsSpecified,GroupedUntilWon=d.GroupedUntilWon,
            IsActive=d.IsActive,CanBeWonByViewer=d.CanBeWonByViewer,WonByViewer=d.WonByViewer,
            ViewerWinningTurn=d.ViewerWinningTurn,WinningEmpireIndices=d.WinningEmpireIndices,
            ElementName=d.ElementName,FameReward=d.FameReward,FameRewardExact=d.FameRewardExact,
            ViewerFameRewardExact=d.ViewerFameRewardExact,InstanceIndex=d.InstanceIndex,IsCompleted=d.IsCompleted,
            WinnerEmpireIndex=d.WinnerEmpireIndex
        };

        private const string Target="CompetitiveDeedMapTarget";
        private static bool HasSite(TurnNotificationDto n)=>n?.Fields?.ContainsKey(Target)==true;
        private static TurnNotificationDto RemoveSite(TurnNotificationDto n,HashSet<(string,string)> omitted)
        {
            if(!HasSite(n) || !n.Fields.TryGetValue("CompetitiveDeedDefinitionName",out var key) ||
                !omitted.Contains((key,n.Fields[Target])) || n.Payload==null)return n;
            var result=new TurnNotificationDto
            {
                EngagementReceipt=n.EngagementReceipt,ParticipantVerdictNotificationId=n.ParticipantVerdictNotificationId,
                NotificationId=n.NotificationId,ViewerEmpireIndex=n.ViewerEmpireIndex,Turn=n.Turn,TurnSource=n.TurnSource,
                ObservedAtTurn=n.ObservedAtTurn,PayloadComplete=false,FirstSeenTurn=n.FirstSeenTurn,IsNewThisTurn=n.IsNewThisTurn,
                DataType=n.DataType,Channel=n.Channel,Category=n.Category,Priority=n.Priority,Status=n.Status,Flags=n.Flags,
                Summary=n.Summary,Fields=new Dictionary<string,string>(n.Fields,n.Fields.Comparer),
                Payload=new Dictionary<string,object>(n.Payload,n.Payload.Comparer)
            };
            result.Fields.Remove(Target);
            result.Payload.Remove(Target);
            return result;
        }
    }
}
