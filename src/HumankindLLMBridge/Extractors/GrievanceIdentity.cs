#nullable disable
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Scope the live order guard to the lifetime of this particular DTO.
    // Neither the hidden entity nor a hash of it is sent to the player.
    internal static class GrievanceIdentity
    {
        // Native pool structs only populate DemandGain.GainParamName for ForceCivic; recycled
        // Territory/Money/other slots retain stale strings (e.g. "Civics_Army02"). Emit only
        // ForceCivic on wire DTOs while keeping raw native GainParamName in PlayerObservation.
        internal static string WireGainParamName(string gainTypeName, string rawParamName)
        {
            return string.Equals(gainTypeName, "ForceCivic", System.StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(rawParamName)
                ? rawParamName
                : string.Empty;
        }

        internal static GrievanceDto Bind(EmpireCompleteHumanView view,GrievanceDto row,ulong entity,ulong gainGuid=0,int gainParam=0,string gainName="")
        {
            PlayerObservation.Remember(row,entity);
            PlayerObservation.RememberGrievanceTerms(row,gainGuid,gainParam,gainName);
            row.TargetEntityGuid=SocietyVisibility.KnownEntity(view,entity)?(ulong?)entity:null;
            row.TargetGainParamName=WireGainParamName(row.TargetGainType,row.TargetGainParamName);
            return row;
        }

        // SelectionPanel uses the current grievance's own entity, including
        // a real empty GUID. Only the exact captured row can resolve the value.
        internal static bool TryTarget(PlayerObservation snapshot,int seat,int peer,
            GrievanceDto row,out ulong entity)
        {
            entity=0;
            var view=snapshot?.View;
            if (view?.Meta==null || seat<0 || view.Meta.EmpireIndex!=seat || peer<0 || peer==seat ||
                row==null || row.Index<0 || row.AggrievedEmpireIndex!=seat || row.OffenderEmpireIndex!=peer ||
                view.Diplomacy?.Grievances==null)return false;
            int matches=0;
            foreach (var candidate in view.Diplomacy.Grievances)
                if (candidate!=null && candidate.Index==row.Index)
                {
                    if (!object.ReferenceEquals(candidate,row))return false;
                    matches++;
                }
            return matches==1 && snapshot.TryRead(row,out entity);
        }
    }
}
