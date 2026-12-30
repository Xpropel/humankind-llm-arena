#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ReputationVisibility
    {

        public static bool FullContact(string state)
        {
            switch (state)
            {
                case "Peace": case "War": case "Alliance":
                case "VassalToLiege": case "VassalToFellowVassal": return true;
                default: return false;
            }
        }

        public static bool Scoped(this DiplomaticReputation source, TurnMetaAndVictoryState meta, MajorDiplomaticRelationDto peer)
        {
            bool own=peer==null;
            if (meta==null || source.Viewer<0 || meta.EmpireIndex!=source.Viewer || meta.Turn!=source.Turn || source.Badges==null ||
                (own ? source.Owner!=source.Viewer || source.DisplayState!="Self" :
                 source.Owner==source.Viewer || peer.OtherEmpireIndex!=source.Owner || peer.OtherIsAlive!=true ||
                 !DiplomaticViewerRules.KnowsMajor(meta,source.Owner) || DiplomaticViewerRules.PartialContact(peer) ||
                 !FullContact(source.DisplayState) ||
                 (peer.DiplomaticState!="VassalToExternal" && source.DisplayState!=peer.DiplomaticState)))return false;
            var used=new HashSet<string>();
            foreach(var row in source.Badges)
            {
                if (row==null || row.Level<=0 || row.RemainingTurns<0 || (!own && row.RemainingTurns.HasValue))return false;
                if (string.IsNullOrWhiteSpace(row.Name) || !used.Add(row.Name))return false;
            }
            return true;
        }
    }
}
