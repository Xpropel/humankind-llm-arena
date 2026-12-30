#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class UnitResourceScope
    {
        public static bool SameObservation(EmpireCompleteHumanView view,LateWarTelemetryDto source) =>
            view?.Meta!=null && view.Meta.EmpireIndex>=0 && source!=null &&
            source.ViewerEmpireIndex==view.Meta.EmpireIndex && source.Turn==view.Meta.Turn &&
            source.SandboxFrame==view.Meta.SandboxFrame &&
            view.UnavailableSections?.Contains("Domain3.Economy")==false &&
            view.UnavailableSections?.Contains("Domain10e.LateWarTelemetry")==false;

        // AccessCount uses this seat's resource ledger. The enum and the
        // definition key have independent identities. Neither is a display label.
        public static EmpireResourceStateDto Match(EmpireCompleteHumanView v,ResourceAccessDetailDto need)
        {
            if (need==null || string.IsNullOrWhiteSpace(need.Resource) ||
                string.IsNullOrWhiteSpace(need.ResourceDefinitionName) || v?.Economy?.Resources==null)return null;
            EmpireResourceStateDto result=null;
            foreach(var r in v.Economy.Resources)
            {
                if (r==null || r.Name!=need.ResourceDefinitionName && r.MapResourceName!=need.Resource)continue;
                if (result!=null || r.Name!=need.ResourceDefinitionName || r.MapResourceName!=need.Resource ||
                    !r.IsDiscovered || !r.HasAppeared || r.HaveGodAccess!=false)return null;
                result=r;
            }
            return result;
        }

        public static bool Readable(EmpireCompleteHumanView v,LateWarTelemetryDto source,List<ResourceAccessDetailDto> rows)
        {
            if (!SameObservation(v,source) || rows==null)return false;
            foreach(var need in rows)
                if (Match(v,need)==null)return false;
            return true;
        }

        // Keep a native empty array distinct from a missing or partially
        // concealed one. Do not share an army's private rows with other seats.
        public static LateWarTelemetryDto Limit(EmpireCompleteHumanView v,LateWarTelemetryDto source)
        {
            if (source==null)return null;
            var infra=source.OwnAirInfrastructure;
            if (infra!=null && !Readable(v,source,infra.UseAirportResourceAccess))
                infra.UseAirportResourceAccess=null;
            if (source.OwnUnitAttritionDetails!=null)
                foreach(var unit in source.OwnUnitAttritionDetails)
                    if (unit!=null && !Readable(v,source,unit.HealResourceAccess))
                        unit.HealResourceAccess=null;
            return source;
        }

        public static bool MatchesAirportValue(EmpireCompleteHumanView v,LateWarTelemetryDto source,decimal? amount)
        {
            var rows=source?.OwnAirInfrastructure?.UseAirportResourceAccess;
            return amount>=0 && rows?.Count==1 && Readable(v,source,rows) &&
                rows[0].MinimalLevelAccessExact==amount && rows[0].OptimalLevelAccessExact==amount;
        }
    }
}
