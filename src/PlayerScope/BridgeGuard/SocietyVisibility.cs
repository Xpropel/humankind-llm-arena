#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // The map and the society pages are two routes to the same observation.
    // A native belief index is not evidence of religious or diplomatic contact.
    public static class SocietyVisibility
    {
        public static bool VisibleCultureLock(TurnMetaAndVictoryState meta, NextCultureOptionDto option, int owner) =>
            meta!=null && owner>=0 && owner<meta.NumberOfMajorEmpires && owner!=meta.EmpireIndex &&
            option!=null && !option.IsAvailable && !string.IsNullOrEmpty(option.FactionName) &&
            Array.Exists((option.Status??"").Split(','),f=>f.Trim()=="LockedByOthers") &&
            DiplomaticViewerRules.KnowsMajor(meta,owner);

        public static bool KnownReligion(EmpireCompleteHumanView view,int id) =>
            id>=0 && view?.Religion?.KnownReligions?.Exists(r=>r!=null && r.ReligionIndex==id)==true;

        public static bool Explored(EmpireCompleteHumanView view,int territory) =>
            territory>=0 && view?.Map?.ExploredTerritories?.Exists(t=>t?.TerritoryIndex==territory)==true;

        // A grievance carries an internal target id even when the target has
        // left sight. Keep only references already present in this observation.
        public static bool KnownEntity(EmpireCompleteHumanView view,ulong id)
        {
            if (view?.Meta==null || id==0)return false;
            int me=view.Meta.EmpireIndex;
            return view.Settlements?.Exists(c=>c!=null && (c.SettlementGuid==id ||
                    c.Districts?.Exists(d=>d!=null && d.DistrictGuid==id)==true))==true ||
                view.Military?.OwnArmies?.Exists(a=>a!=null && a.OwnerEmpireIndex==me &&
                    (a.ArmyGuid==id || a.Units?.Exists(u=>u!=null && u.UnitGuid==id)==true))==true ||
                view.Military?.OwnSquadrons?.Exists(s=>s!=null && s.OwnerEmpireIndex==me &&
                    (s.SquadronGuid==id || s.Units?.Exists(u=>u!=null && u.UnitGuid==id)==true))==true ||
                view.Map?.ExploredTerritories?.Exists(t=>t!=null && t.SettlementGuid==id)==true ||
                view.Military?.VisibleForeignArmies?.Exists(a=>a!=null && a.ArmyGuid==id)==true ||
                view.Military?.ActiveBattles?.Exists(b=>b!=null && b.BattleGuid==id)==true;
        }

        public static bool Controls(EmpireCompleteHumanView view,int territory)
        {
            if (view?.Meta==null || view.Meta.EmpireIndex<0 || !Explored(view,territory))return false;
            var t=view.Map.ExploredTerritories.Find(x=>x?.TerritoryIndex==territory);
            return t.OwnerEmpireIndex==view.Meta.EmpireIndex && view.Settlements?.Exists(c=>c!=null &&
                (t.SettlementGuid==0 || t.SettlementGuid==c.SettlementGuid) &&
                (c.MainTerritoryIndex==territory || c.AttachedTerritoryIndices?.Contains(territory)==true))==true;
        }

        public static bool OwnerDominates(EmpireCompleteHumanView view,TerritoryBeliefDto row,bool faith)
        {
            if (row==null || row.DominantIndex<0 || !Controls(view,row.TerritoryIndex))return false;
            var region=view.Map.ExploredTerritories.Find(t=>t?.TerritoryIndex==row.TerritoryIndex);
            return faith ? KnownReligion(view,row.DominantIndex) && row.DominantIndex==view.Religion.StateReligionIndex &&
                    row.DominantIndex==region.DominantReligionIndex :
                region.DominantCultureEmpireIndex==view.Meta.EmpireIndex &&
                    row.DominantIndex==region.DominantCultureBeliefIndex;
        }

        public static bool StrengthMatches(EmpireCompleteHumanView view,TerritoryBeliefDto row,bool faith)
        {
            if (row==null)return false;
            if (row.OwnerStrengthExact.HasValue && !Controls(view,row.TerritoryIndex))return false;
            if (!row.DominantStrengthExact.HasValue && !row.DominantStrength.HasValue)return true;
            return row.DominantStrengthExact.HasValue && row.DominantStrengthExact==row.OwnerStrengthExact &&
                row.DominantStrength==(float)row.DominantStrengthExact.Value && OwnerDominates(view,row,faith);
        }

        public static bool BoundNotice(TurnMetaAndVictoryState me,TurnNotificationDto notice) =>
            me!=null && me.EmpireIndex>=0 && notice!=null && notice.NotificationId>=0 &&
            notice.ViewerEmpireIndex==me.EmpireIndex && notice.ObservedAtTurn==me.Turn &&
            notice.FirstSeenTurn>=0 && notice.FirstSeenTurn<=me.Turn &&
            (!notice.Turn.HasValue || notice.Turn>=0 && notice.Turn<=me.Turn) &&
            notice.IsNewThisTurn==(notice.FirstSeenTurn==me.Turn) && NotificationGuard.ValidDescription(notice);

        // Called after religion and map extraction, even when a domain read
        // was incomplete. Never join through another seat or an earlier frame.
        public static void Project(EmpireCompleteHumanView view)
        {
            var explored=new HashSet<int>();
            var culture=new Dictionary<int,int>();
            if (view.Map?.ExploredTerritories!=null)
                foreach (var t in view.Map.ExploredTerritories)
                {
                    if (t==null)continue;
                    if (t.TerritoryIndex>=0)explored.Add(t.TerritoryIndex);
                    if (!KnownReligion(view,t.DominantReligionIndex))t.DominantReligionIndex=-1;
                    if (t.TerritoryIndex>=0 && DiplomaticViewerRules.KnowsMajor(view.Meta,t.DominantCultureEmpireIndex))
                        culture[t.TerritoryIndex]=t.DominantCultureBeliefIndex;
                    else
                    {
                        t.DominantCultureEmpireIndex=-1;
                        t.DominantCultureBeliefIndex=-1;
                    }
                }
            var cultural=view.CultureAndCivics?.TerritoryCulturalSpheres;
            if (cultural!=null)
            {
                cultural.RemoveAll(row=>row==null || !explored.Contains(row.TerritoryIndex));
                foreach (var row in cultural)
                {
                    row.DominantIndex=culture.TryGetValue(row.TerritoryIndex,out var id)?id:-1;
                    if (!DiplomaticViewerRules.KnowsMajor(view.Meta,row.ContestantCultureEmpireIndex))
                        row.ContestantCultureEmpireIndex=-1;
                    row.ContestantBeliefIndex=-1;
                }
            }
            var religious=view.Religion?.TerritoryReligiousSpheres;
            if (religious!=null)
            {
                religious.RemoveAll(row=>row==null || !explored.Contains(row.TerritoryIndex));
                foreach (var row in religious)
                {
                    if (!KnownReligion(view,row.DominantIndex))row.DominantIndex=-1;
                    if (!KnownReligion(view,row.ContestantBeliefIndex))row.ContestantBeliefIndex=-1;
                    row.ContestantCultureEmpireIndex=-1;
                }
            }
            if (view.Diplomacy?.Grievances!=null)
            {
                foreach (var g in view.Diplomacy.Grievances)
                    if (g!=null && g.TargetEntityGuid is ulong target && target!=0 && !KnownEntity(view,target))
                        g.TargetEntityGuid=null;
            }
        }

        public static bool Matches(EmpireCompleteHumanView view)
        {
            if (view?.Meta==null || view.Map?.ExploredTerritories==null ||
                view.CultureAndCivics?.CulturallyControlledTerritoryCount<0 ||
                view.EraAndCulture?.CurrentEraLegacyTooltipTraits!=null && !EmpirePreviewChecks.CurrentLegacyOffered(view) ||
                !ViewerEraStars.LegacyPreview(view.Meta.BridgeVersion) &&
                view.EraAndCulture?.EraStars?.Exists(x=>x==null || x.ExtraThreshold.HasValue ||
                    x.ExtraThresholdExact.HasValue || x.IsLocked.HasValue)==true ||
                view.EraAndCulture?.NextEraCultureOptions?.Exists(o=>o?.LockingEmpireIndex is int id &&
                    !VisibleCultureLock(view.Meta,o,id))==true ||
                view.EventsAndNotifications?.RecentNotifications==null ||
                view.EventsAndNotifications.RecentNotifications.Exists(n=>!BoundNotice(view.Meta,n) || !NoticeNameScope.Valid(view,n)))return false;
            if (view.Diplomacy?.Grievances?.Exists(g=>g==null ||
                g.TargetTerritoryIndex>=0 && !Explored(view,g.TargetTerritoryIndex) ||
                g.TargetEntityGuid is ulong target && target!=0 && !KnownEntity(view,target))==true ||
                view.Diplomacy?.Demands?.Exists(d=>d==null ||
                d.TargetTerritoryIndex>=0 && !Explored(view,d.TargetTerritoryIndex))==true ||
                view.Diplomacy?.SurrenderPropositions?.Exists(p=>p==null ||
                    p.TerritoryTerms?.Exists(t=>t==null || !Explored(view,t.TerritoryIndex))==true ||
                    p.DemandTerms?.Exists(t=>t==null || t.TargetTerritoryIndex>=0 && !Explored(view,t.TargetTerritoryIndex))==true ||
                    p.IncludedTerritoryIndices?.Exists(t=>!Explored(view,t))==true)==true)return false;
            var explored=new HashSet<int>();
            var culture=new Dictionary<int,int>();
            foreach(var t in view.Map.ExploredTerritories)
            {
                if (t==null || t.DominantReligionIndex>=0 && !KnownReligion(view,t.DominantReligionIndex))return false;
                if (t.TerritoryIndex>=0)explored.Add(t.TerritoryIndex);
                if (t.DominantCultureEmpireIndex>=0 || t.DominantCultureBeliefIndex>=0)
                {
                    if (!DiplomaticViewerRules.KnowsMajor(view.Meta,t.DominantCultureEmpireIndex))return false;
                    culture[t.TerritoryIndex]=t.DominantCultureBeliefIndex;
                }
            }
            if (view.CultureAndCivics?.TerritoryCulturalSpheres?.Exists(s=>s==null ||
                !explored.Contains(s.TerritoryIndex) || s.ContestantBeliefIndex>=0 || !StrengthMatches(view,s,false) ||
                s.DominantIndex>=0 && (!culture.TryGetValue(s.TerritoryIndex,out var id) || s.DominantIndex!=id) ||
                s.ContestantCultureEmpireIndex>=0 && !DiplomaticViewerRules.KnowsMajor(view.Meta,s.ContestantCultureEmpireIndex))==true)
                return false;
            if (view.Religion?.TerritoryReligiousSpheres?.Exists(s=>s==null ||
                !explored.Contains(s.TerritoryIndex) || s.ContestantCultureEmpireIndex>=0 || !StrengthMatches(view,s,true) ||
                s.DominantIndex>=0 && !KnownReligion(view,s.DominantIndex) ||
                s.ContestantBeliefIndex>=0 && !KnownReligion(view,s.ContestantBeliefIndex))==true)return false;
            return true;
        }
    }
}
