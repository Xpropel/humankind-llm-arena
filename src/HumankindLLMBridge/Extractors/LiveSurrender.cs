using System.Collections.Generic;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        // At dispatch use exactly the same projection as the viewer, including the
        // same explored-territory mask. Only the editor may see optional clauses.
        internal static SurrenderPropositionDto ProjectTerms(EmpireCompleteHumanView view,SurrenderProposition sp,string slot,
            bool? receivesEdits,string scope=null,Dictionary<int,int> displayedDemands=null)
        {
            int me=view.Meta.EmpireIndex;
            bool editing=sp.CurrentPropositionStatus==TreatyStatus.None;
            string termsStatus=sp.CurrentPropositionStatus.ToString();
            if (editing && slot==null)return null;
            if (!DiplomaticViewerRules.CanReadSurrender(me, sp.WinnerEmpire, sp.LoserEmpire,
                sp.EmpireToFill, termsStatus)) return null;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta, sp.WinnerEmpire) ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta, sp.LoserEmpire)) return null;
            var reference=SurrenderBinding.OfferKey(scope ?? SnapshotSyncHook.CacheKey,me,view.Meta.Turn,
                sp.WinnerEmpire,sp.LoserEmpire,sp.PoolAllocationIndex);
            if (reference==null)return null;
            var spDto = new SurrenderPropositionDto
            {
                OfferReference = reference,
                WinnerEmpireIndex = sp.WinnerEmpire,
                LoserEmpireIndex = sp.LoserEmpire,
                EmpireToFill = sp.EmpireToFill,
                ProposedAtTurn = editing ? (int?)null : sp.ProposedAtTurn,
                EditorSlot = slot,
                ReceivesEdits = receivesEdits,
                IncludedTermsComplete = true,
                Status = termsStatus,
                WinnerWarScore = NativeValue.Number(sp.WinnerWarScore),
                WinnerWarScoreExact = NativeValue.Exact(sp.WinnerWarScore),
                OverallDemandCost = NativeValue.Number(sp.OverallDemandCost),
                OverallDemandCostExact = NativeValue.Exact(sp.OverallDemandCost),
                MustIncludeDemands = editing && sp.EmpireToFill==me && receivesEdits==true &&
                    NativeValue.Exact(sp.WinnerWarScore).HasValue && NativeValue.Exact(sp.OverallDemandCost).HasValue
                    ? (bool?)sp.MustIncludeDemands : null,
                IncludedDemandCost = NativeValue.Number(sp.IncludedDemandCost),
                IncludedDemandCostExact = NativeValue.Exact(sp.IncludedDemandCost),
                IncludedTerritoriesCost = NativeValue.Number(sp.IncludedTerritoriesCost),
                IncludedTerritoriesCostExact = NativeValue.Exact(sp.IncludedTerritoriesCost),
                IsForced = editing ? (bool?)null : sp.IsSurrenderForced,
                MoneyRetributionIncluded = sp.MoneyRetribution.IsIncluded,
                MoneyRetributionCount = SocietyRead.Count(sp.MoneyRetribution.NumberOfRetribution),
                MoneyRetributionGainPer = NativeValue.Price(sp.MoneyRetribution.MoneyGainPerRetribution),
                MoneyRetributionGainPerExact = NativeValue.ExactPrice(sp.MoneyRetribution.MoneyGainPerRetribution),
                MoneyRetributionWarCostPer = NativeValue.Price(sp.MoneyRetribution.WarMoralCostPerRetribution),
                MoneyRetributionWarCostPerExact = NativeValue.ExactPrice(sp.MoneyRetribution.WarMoralCostPerRetribution),
                SubmissionIncluded = sp.SubmissionDemand.Included,
                SubmissionWarCost = NativeValue.Price(sp.SubmissionDemand.WarCost),
                SubmissionWarCostExact = NativeValue.ExactPrice(sp.SubmissionDemand.WarCost),
                SubmissionFailureFlags = sp.SubmissionDemand.FailureFlags.ToString()
            };
            if (sp.SurrenderTerritories != null)
            {
                const SurrenderTerritoryFailureFlags discardFailures =
                    SurrenderTerritoryFailureFlags.WrongOwner |
                    SurrenderTerritoryFailureFlags.OccupiedBySomeoneElse |
                    SurrenderTerritoryFailureFlags.NotClaimed;
                for (int t = 0; t < sp.SurrenderTerritories.Length; t++)
                {
                    var st = sp.SurrenderTerritories[t];
                    if (!editing && !st.Included)continue;
                    if (!st.Included && (st.FailureFlags & discardFailures) != 0)continue;
                    if (!SocietyVisibility.Explored(view,st.TerritoryIndex))
                    {
                        if (st.Included)spDto.IncludedTermsComplete=false;
                        continue;
                    }
                    if (st.Included)
                        spDto.IncludedTerritoryIndices.Add(st.TerritoryIndex);
                    spDto.TerritoryTerms.Add(new SurrenderTerritoryTermDto
                    {
                        TerritoryIndex = st.TerritoryIndex,
                        Included = st.Included,
                        WarCost = NativeValue.Price(st.WarCost),
                        WarCostExact = NativeValue.ExactPrice(st.WarCost),
                        Connectivity = st.Connectivity.ToString(),
                        FailureFlags = st.FailureFlags.ToString(),
                        TargetedByDemandCount = st.TargetedByDemandCount
                    });
                }
            }
            int peer=me==sp.WinnerEmpire ? sp.LoserEmpire : sp.WinnerEmpire;
            // A malformed active member suppresses the whole bilateral bundle.
            // Keep the editor and refusal visible, but never re-publish a single
            // side's terms through a separate surrender lookup.
            if (view.Diplomacy?.MajorRelations?.Find(r=>r.OtherEmpireIndex==peer)?.Conflict?.DemandSourcesRead!=true)
                spDto.IncludedTermsComplete=false;
            else if (sp.IncludedDemands != null)
            {
                var visible=new System.Collections.Generic.List<DemandDto>();
                var byNative=new Dictionary<int,DemandDto>();
                var majors=Amplitude.Mercury.Interop.AI.Snapshots.Game?.MajorEmpires;
                if (majors!=null)
                {
                    var claimant=System.Array.Find(majors,v=>v!=null && v.EmpireIndex==sp.WinnerEmpire);
                    if (!CompleteHumanStateExtractor.AppendMajorDemandsForViewer(visible,claimant,sp.LoserEmpire,view,
                        Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData,byNative,scope))
                        byNative.Clear();
                }
                for (int d = 0; d < sp.IncludedDemands.Length; d++)
                {
                    var sd = sp.IncludedDemands[d];
                    if (!editing && !sd.Included)continue;
                    if (sd.DemandIndex<0)
                    {
                        if (sd.Included)spDto.IncludedTermsComplete=false;
                        continue;
                    }
                    if (!byNative.TryGetValue(sd.DemandIndex,out var claim) ||
                        claim.InitiatorEmpireIndex!=sp.WinnerEmpire || claim.TargetEmpireIndex!=sp.LoserEmpire)
                    {
                        if (sd.Included)spDto.IncludedTermsComplete=false;
                        continue;
                    }
                    if (displayedDemands!=null)displayedDemands[sd.DemandIndex]=claim.Index;
                    var term=new SurrenderDemandTermDto
                    {
                        DemandIndex = claim.Index,
                        IncomingReference = claim.IncomingReference,
                        // The draft copies a cached inverse validity at creation. The
                        // surrender UI binds the active demand instead (see Bind below).
                        Included = sd.Included,
                        DemandGainType = sd.DemandGainType.ToString(),
                        WarCostPerGrievance = NativeValue.Price(sd.WarCostPerGrievance),
                        WarCostPerGrievanceExact = NativeValue.ExactPrice(sd.WarCostPerGrievance),
                        NumberOfGrievances = sd.NumberOfGrievances
                    };
                    SurrenderBinding.Bind(view.Meta,spDto,term,visible);
                    if (sd.Included && !SurrenderBinding.ObservedClaim(view,term))spDto.IncludedTermsComplete=false;
                    spDto.DemandTerms.Add(term);
                }
                if (me!=sp.WinnerEmpire)spDto.DemandTerms.Sort((a,b)=>a.DemandIndex.CompareTo(b.DemandIndex));
            }
            if (spDto.IncludedTerritoriesCostExact!=0 && spDto.IncludedTerritoryIndices.Count==0 ||
                spDto.IncludedDemandCostExact!=0 && !spDto.DemandTerms.Exists(t=>t.Included) ||
                spDto.MoneyRetributionIncluded && (!spDto.MoneyRetributionCount.HasValue || !spDto.MoneyRetributionGainPerExact.HasValue))
                spDto.IncludedTermsComplete=false;
            // Pure native forwarding (R14): never recompute surrender totals or synthesize
            // BetterPropositionPossible / NotEnoughWarScore inside the Bridge extractor.
            // Native action validator flags are forwarded directly on AvailableActions.
            spDto.TotalIncludedWarCostExact = null;
            spDto.RemainingWarScoreExact = null;
            spDto.BetterPropositionPossible = null;
            return spDto;
        }

        // The AI copy skips freed slots and omits ProposedAtTurn. A proposal can even become
        // actionable without dirtying that array. Follow only the viewer's embassy and actual
        // bilateral war. The caller supplies a known counterpart, never a pool index.
        internal static bool TryTerms(int me,int other,out List<(SurrenderProposition Row,string Slot,bool? Receives)> results)
        {
            results=new List<(SurrenderProposition,string,bool?)>();
            var rows=results;
            if (me<0 || other<0 || me==other || !TryGetRelationContext(me,other,out var relation,out var local) ||
                local==null || FiRelationDiplomaticState==null || FiSandboxDiplomaticAncillary==null) return false;
            try
            {
                object war=FiRelationDiplomaticState.GetValue(relation);
                if (war==null || war.GetType().Name!="DiplomaticState_War") return false;
                int proposed=(int)AccessTools.Field(war.GetType(),"ProposedSurrenderIndex").GetValue(war);
                int own=(int)AccessTools.Field(local.GetType(),"CurrentSurrenderToOtherProposition").GetValue(local);
                int forced=(int)AccessTools.Field(local.GetType(),"ForcedOtherToSurrenderProposition").GetValue(local);
                object ancillary=FiSandboxDiplomaticAncillary.GetValue(null);
                var terms=(Amplitude.Mercury.PoolAllocator<SurrenderProposition>)
                    AccessTools.Field(ancillary.GetType(),"SurrenderAllocator").GetValue(ancillary);
                bool complete=true;
                void Read(int index,string slot,bool? receives)
                {
                    if (index<0)return;
                    if (index>=terms.Capacity || rows.Exists(r=>r.Row.PoolAllocationIndex==index))
                    { complete=false; return; }
                    var row=terms[index];
                    if (row.PoolAllocationIndex!=index ||
                        !(row.WinnerEmpire==me && row.LoserEmpire==other || row.WinnerEmpire==other && row.LoserEmpire==me))
                        { complete=false; return; }
                    if (slot==null)
                    {
                        if (row.CurrentPropositionStatus!=TreatyStatus.Proposed &&
                            row.CurrentPropositionStatus!=TreatyStatus.Countered){ complete=false; return; }
                    }
                    else if (row.CurrentPropositionStatus!=TreatyStatus.None || row.EmpireToFill!=me ||
                        (slot=="ForcedOtherToSurrenderProposition")!=(row.WinnerEmpire==me)){ complete=false; return; }
                    rows.Add((row,slot,receives));
                }
                Read(proposed,null,null);
                Read(own,"CurrentSurrenderToOtherProposition",true);
                Read(forced,"ForcedOtherToSurrenderProposition",own<0);
                return complete;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
