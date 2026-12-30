using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Do not infer a previous count from the current absence of visible rows.
    // The order receipt can compare the previous snapshot, the panel cannot.
    public static string? AllianceGrievanceNote(EmpireCompleteHumanView view,MajorDiplomaticRelationDto relation)
    {
        if(view?.Meta is not {} m || view.Diplomacy is not {} ledger || relation==null ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || m.EmpireIndex<0 ||
            !m.IsAlive || m.WorldSeed.HasValue || m.Turn<1 || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections?.Count!=0 || ledger.GrievanceViewerEmpireIndex!=m.EmpireIndex ||
            ledger.Grievances is not {} rows || ledger.MajorRelations is not {} contacts ||
            relation.DiplomaticState!="Alliance" || relation.Conflict?.EffectiveState!="Alliance" ||
            relation.OtherIsAlive!=true || relation.IsFullyKnown!=true || relation.IsAtWar!=false ||
            relation.TurnWhenStateBegun is not >=0 || relation.TurnWhenStateBegun>m.Turn ||
            !DiplomaticViewerRules.ConflictVisible(m,relation) ||
            !DiplomaticViewerRules.CanReadGrievancePartner(view,relation.OtherEmpireIndex))return null;
        int peer=relation.OtherEmpireIndex;
        if(contacts.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var selected] || selected!=relation ||
            rows.Any(x=>x==null || x.AggrievedEmpireIndex!=m.EmpireIndex || x.Index<0 || x.OffenderEmpireIndex==peer ||
                x.OffenderEmpireIndex<0 || x.OffenderEmpireIndex==m.EmpireIndex || x.TurnCreated<0 || x.TurnCreated>m.Turn) ||
            rows.DistinctBy(x=>x.Index).Count()!=rows.Count ||
            relation.GrievanceOpportunities?.Any(x=>x==null || x.GrievanceIndex>=0)!=false)return null;
        return $"Grievances against E{peer} | none listed for you on T{m.Turn}. "+
            "Signing an alliance clears prior grievances between its two members.";
    }
}