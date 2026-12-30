#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Permissions for an individual pending story. The simulation pool is global.
    // Only the native receiver and an entity already present in this player's
    // own assets may accompany the current choice.
    public static class NarrativeScope
    {
        public static bool Current(TurnMetaAndVictoryState meta) =>
            Version.TryParse(meta?.BridgeVersion,out var version) && version>=new Version(0,6,20);

        public static bool OwnTarget(EmpireCompleteHumanView view,ulong id)
        {
            if (id==0 || view?.Meta==null || view.Meta.EmpireIndex<0)return false;
            int matches=0;
            if (view.Meta.EmpireGuid==id)matches++;
            if (view.Settlements!=null)
                foreach (var city in view.Settlements)
                {
                    if (city==null)continue;
                    if (city.SettlementGuid==id)matches++;
                    if (city.Districts!=null)
                        foreach (var dist in city.Districts)
                            if (dist?.DistrictGuid==id)matches++;
                }
            if (view.Military?.OwnArmies!=null)
                foreach (var army in view.Military.OwnArmies)
                {
                    if (army==null || army.OwnerEmpireIndex!=view.Meta.EmpireIndex)continue;
                    if (army.ArmyGuid==id)matches++;
                    if (army.Units!=null)
                        foreach (var unit in army.Units)if(unit?.UnitGuid==id)matches++;
                }
            if (view.Military?.OwnSquadrons!=null)
                foreach (var sq in view.Military.OwnSquadrons)
                {
                    if (sq==null || sq.OwnerEmpireIndex!=view.Meta.EmpireIndex)continue;
                    if (sq.SquadronGuid==id)matches++;
                    if (sq.Units!=null)
                        foreach (var unit in sq.Units)if(unit?.UnitGuid==id)matches++;
                }
            return matches==1;
        }

        public static bool Visible(EmpireCompleteHumanView view,int col,int row)
        {
            var m=view?.Meta;
            var tiles=view?.Map?.ExploredHexTiles;
            if (m==null || view.Map?.HexTilesIncluded!=true || tiles==null ||
                col<0 || row<0 || col>=m.WorldWidth || row>=m.WorldHeight)return false;
            long index=(long)row*m.WorldWidth+col;
            bool found=false;
            foreach (var tile in tiles)
            {
                if (tile==null || tile.TileIndex!=index && (tile.Column!=col || tile.Row!=row))continue;
                if (found || tile.TileIndex!=index || tile.Column!=col || tile.Row!=row ||
                    tile.VisibilityState!="LiveVisible")return false;
                found=true;
            }
            return found;
        }

        private static bool Bound(EmpireCompleteHumanView view,NarrativeEventDto story)
        {
            var m=view.Meta;
            if (story==null || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
                string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) ||
                story.ViewerEmpireIndex!=m.EmpireIndex || story.ObservedAtTurn!=m.Turn ||
                story.ObservedLoadId!=m.LoadId || story.EventGuid==0 ||
                story.TriggerTurn is not int trigger || trigger<0 || trigger>m.Turn ||
                string.IsNullOrWhiteSpace(story.DefinitionName) || story.LocalizationArgs==null ||
                story.LocalizationArgs.Exists(string.IsNullOrWhiteSpace) ||
                story.TargetEntityGuid is ulong target && !OwnTarget(view,target) ||
                story.TargetColumn.HasValue!=story.TargetRow.HasValue ||
                story.TargetColumn is int x && (!story.TargetEntityGuid.HasValue || !Visible(view,x,story.TargetRow.Value)) ||
                story.Choices==null)return false;
            var used=new HashSet<int>();
            foreach (var c in story.Choices)
            {
                // Only the bits set by NarrativeEventInfo.GetFailureFlags survive.
                // The native UI removes discarded choices but retains disabled ones.
                if (c==null || c.ChoiceIndex<0 || c.ChoiceIndex>=sizeof(ushort)*8 ||
                    c.Effects==null || c.EffectLines!=null || c.IdeologyEffectSummary!=null ||
                    !used.Add(c.ChoiceIndex) || c.FailureFlags!=(c.IsAvailable?"None":"Disable"))return false;
            }
            return true;
        }

        public static bool Scoped(EmpireCompleteHumanView view,bool requireLive=false)
        {
            var events=view?.EventsAndNotifications;
            var rows=events?.PendingNarrativeEvents;
            if (view?.Meta==null || rows==null)return false;
            if (!requireLive && !Current(view.Meta) && !rows.Exists(r=>r==null || r.ViewerEmpireIndex.HasValue ||
                r.ObservedAtTurn.HasValue || r.ObservedLoadId!=null))return true;
            var ids=new HashSet<ulong>();
            foreach (var item in rows)
                if (!Bound(view,item) || !ids.Add(item.EventGuid) ||
                    item.Choices.Count==0 && events.NarrativeListComplete==true)return false;
            return rows.Count>0 ? events.HasPendingNarrativeChoice==true :
                events.NarrativeListComplete!=true || events.HasPendingNarrativeChoice==false;
        }

        // Each included row is an allocated, owned Choice == -1 from the
        // ordinary native menu. A missing list is not a negative answer.
        public static bool? Pending(EventsAndNotificationsState events,bool nativeAiBit)
        {
            if (events?.PendingNarrativeEvents==null)return null;
            if (events.PendingNarrativeEvents.Count>0)return true;
            if (events.NarrativeListComplete==true)return false;
            return nativeAiBit ? (bool?)true : null;
        }

        public static bool DetailChoices(EmpireCompleteHumanView view,NarrativeEventDetailsPreviewDto detail,int? selected)
        {
            if (!Current(view?.Meta))return true;
            if (!Scoped(view) || detail?.Choices==null || detail.Choices.Count==0)return false;
            var story=view.EventsAndNotifications.PendingNarrativeEvents.Find(e=>e.EventGuid==detail.NarrativeEventGuid);
            if (story==null || detail.Choices.Count!=(selected.HasValue?1:story.Choices.Count))return false;
            var unique=new HashSet<int>();
            foreach (var choice in detail.Choices)
                if (choice==null || !unique.Add(choice.ChoiceIndex) || selected.HasValue && selected!=choice.ChoiceIndex ||
                    !Listed(story,choice.ChoiceIndex) ||
                    !NarrativePreviewScope.Allowed(view,story.Choices.Find(x=>x.ChoiceIndex==choice.ChoiceIndex),choice))
                    return false;
            return true;
        }

        public static bool Listed(NarrativeEventDto story,int choice) =>
            story?.Choices?.FindAll(c=>c!=null && c.ChoiceIndex==choice).Count==1;

        public static EventsAndNotificationsState WithoutSites(EventsAndNotificationsState source)
        {
            if (source?.PendingNarrativeEvents==null || !source.PendingNarrativeEvents.Exists(e=>e!=null &&
                (e.TargetColumn.HasValue || e.TargetRow.HasValue)))return source;
            var result=new EventsAndNotificationsState
            {
                HasPendingNarrativeChoice=source.HasPendingNarrativeChoice,
                NarrativeListComplete=source.NarrativeListComplete,NotificationCount=source.NotificationCount,
                NotificationsTruncated=source.NotificationsTruncated,
                UnreadableNotificationCount=source.UnreadableNotificationCount,RecentNotifications=source.RecentNotifications
            };
            foreach (var e in source.PendingNarrativeEvents)
                result.PendingNarrativeEvents.Add(e==null ? null : new NarrativeEventDto {
                    ViewerEmpireIndex=e.ViewerEmpireIndex,ObservedAtTurn=e.ObservedAtTurn,ObservedLoadId=e.ObservedLoadId,
                    EventGuid=e.EventGuid,DefinitionName=e.DefinitionName,Title=e.Title,Description=e.Description,
                    TriggerTurn=e.TriggerTurn,TargetEntityGuid=e.TargetEntityGuid,
                    LocalizationArgs=e.LocalizationArgs,Choices=e.Choices
                });
            return result;
        }
    }
}
