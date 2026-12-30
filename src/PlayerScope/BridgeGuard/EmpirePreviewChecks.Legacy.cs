#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        public const string CurrentLegacyKind="current_legacy_tooltip";

        // ComputeLegacyTraits appends in chronological UI order. The current
        // collection must therefore be the exact suffix of the visible history.
        public static bool CurrentLegacyOffered(EmpireCompleteHumanView v)
        {
            var m=v?.Meta;
            var e=v?.EraAndCulture;
            var list=e?.CurrentEraLegacyTooltipTraits;
            var names=e?.LegacyTraitNames;
            if (m==null || !m.IsAlive || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
                m.EmpireGuid==0 || m.SandboxFrame<0 || m.Turn<0 || v.UnavailableSections==null ||
                v.UnavailableSections.Contains("Domain2.EraAndCulture") || e==null ||
                e.CurrentEraIndex<0 || string.IsNullOrWhiteSpace(e.CurrentFactionName) ||
                list==null || list.Count<2 || names==null || list.Count>names.Count)return false;
            int offset=names.Count-list.Count;
            for (int i=0;i<list.Count;i++)
                if (string.IsNullOrWhiteSpace(list[i]) || names[offset+i]!=list[i])return false;
            return true;
        }

        private static bool CurrentLegacyQuery(EmpireCompleteHumanView view,NativeEmpireQueryRequest q) =>
            CurrentLegacyOffered(view) && SameRequest(q,new NativeEmpireQueryRequest{
                Kind=CurrentLegacyKind,Viewer=q.Viewer,GameId=q.GameId,LoadId=q.LoadId,Turn=q.Turn
            });

        private static bool CurrentLegacyResult(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            NativeEmpireQueryResponse response)
        {
            var p=response.CurrentLegacyTooltip;
            bool Matches(EmpireCompleteHumanView view)
            {
                var e=view.EraAndCulture;
                var names=e.CurrentEraLegacyTooltipTraits;
                if (p?.Rows==null || p.ViewerEmpireGuid!=view.Meta.EmpireGuid ||
                    p.CurrentEraIndex!=e.CurrentEraIndex || p.CurrentFactionName!=e.CurrentFactionName ||
                    names==null || p.Rows.Count!=names.Count)return false;
                for (int i=0;i<names.Count;i++)
                    if (p.Rows[i]?.Effects==null || string.IsNullOrWhiteSpace(p.Rows[i].Title) ||
                        p.Rows[i].Title.StartsWith("%",StringComparison.Ordinal) ||
                        p.Rows[i].TraitName!=names[i])return false;
                return true;
            }
            return response.Succeeded && response.RequestStatus=="Completed" && Matches(before) && Matches(after);
        }
    }
}
