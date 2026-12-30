using System;
using System.Linq;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AgreementAction=Amplitude.Mercury.Data.Simulation.DiplomaticAction;
using AIEmbassy=Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;

namespace HumankindLLMBridge
{
    internal static class ConsulateFacts
    {
        private static readonly Type ContentType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DownloadableContentHelper");
        private static readonly System.Reflection.MethodInfo ContentEnabled=ContentType==null?null:
            AccessTools.Method(ContentType,"IsValid",new[]{typeof(DownloadableContentPrerequisite.DownloadableContents)});

        internal static bool? Expansion()
        {
            try
            {
                var pack=DownloadableContentPrerequisite.DownloadableContents.DiplomacyExpansionPack;
                return ContentEnabled?.Invoke(null,new object[]{pack}) as bool?;
            }
            catch { SocietyRead.Unavailable(); return null; }
        }

        private static class EconomyFields
        {
            private static readonly Type Ambassy = DiplomacyL1Access.SimAmbassyType;
            internal static readonly System.Reflection.FieldInfo LeverageNet = Ambassy == null ? null : AccessTools.Field(Ambassy, "LeverageActionPointNet");
            internal static readonly System.Reflection.FieldInfo ExploitedBonus = Ambassy == null ? null : AccessTools.Field(Ambassy, "LeverageActionPointBonusFromExploitedConsulat");
            internal static readonly System.Reflection.FieldInfo SharedTechReduction = Ambassy == null ? null : AccessTools.Field(Ambassy, "TechnologyCostReductionFactorForSharedTechnologyAgreement");
            internal static readonly System.Reflection.FieldInfo SharedDiplomatLeverage = Ambassy == null ? null : AccessTools.Field(Ambassy, "LeverageFactorSharedWithOtherForSharedDiplomatAgreement");
            internal static readonly System.Reflection.FieldInfo DestroyConsulatePenalty = Ambassy == null ? null : AccessTools.Field(Ambassy, "MoneyAskedForDestroyingAConsulatWhereIHaveAgreement");
            internal static readonly System.Reflection.FieldInfo SphereFoodBonus = Ambassy == null ? null : AccessTools.Field(Ambassy, "SphereOfInfluenceConsulatAgreementFoodForOtherBonus");
            internal static readonly System.Reflection.FieldInfo SphereProdBonus = Ambassy == null ? null : AccessTools.Field(Ambassy, "SphereOfInfluenceConsulatAgreementProductionForOtherBonus");
            internal static readonly System.Reflection.FieldInfo UnwelcomedDuration = Ambassy == null ? null : AccessTools.Field(Ambassy, "LeverageMarkArmiesAsUnwelcommedDuration");
            internal static readonly System.Reflection.FieldInfo LastExpelTurn = Ambassy == null ? null : AccessTools.Field(Ambassy, "LastTurnInExpelArmyLeverageAction");
        }

        internal static void ReadLiveEconomy(EmpireCompleteHumanView v, MajorDiplomaticRelationDto r, AIEmbassy own)
        {
            if (v?.Meta == null || r == null || own == null || v.Diplomacy?.ExpansionActive != true ||
                r.OtherIsAlive != true || r.IsFullyKnown != true) return;
            int viewer = v.Meta.EmpireIndex;
            int peer = r.OtherEmpireIndex;
            if (!DiplomaticViewerRules.BoundContact(viewer, peer, own.OwnerEmpireIndex, own.OtherEmpireIndex, own.IsKnown) ||
                !DiplomaticViewerRules.KnowsMajor(v.Meta, peer)) return;
            if (!DiplomacyL1Access.TryGetRelationContext(viewer, peer, out _, out var simAmbassy) || simAmbassy == null)
                return;
            try
            {
                r.LeverageActionPointNetExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.LeverageNet);
                r.LeverageBonusFromExploitedConsulateExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.ExploitedBonus);
                r.SharedTechnologyCostReductionFactorExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.SharedTechReduction);
                r.SharedDiplomatLeverageFactorExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.SharedDiplomatLeverage);
                r.DestroyConsulateMoneyPenaltyExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.DestroyConsulatePenalty);
                r.SphereAgreementFoodBonusExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.SphereFoodBonus);
                r.SphereAgreementProductionBonusExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.SphereProdBonus);
                r.MarkArmiesUnwelcomedDurationExact = DiplomacyL1Access.ReadFixedPointField(simAmbassy, EconomyFields.UnwelcomedDuration);
                if (EconomyFields.LastExpelTurn != null && EconomyFields.LastExpelTurn.GetValue(simAmbassy) is int expelTurn)
                    r.LastTurnInExpelArmyLeverageAction = SocietyRead.Count(expelTurn);
            }
            catch { SocietyRead.Unavailable(); }
        }

        internal static void Agreements(EmpireCompleteHumanView v,MajorDiplomaticRelationDto r,AIEmbassy own)
        {
            var m=v.Meta;
            int peer=r.OtherEmpireIndex;
            if (v.Diplomacy?.ExpansionActive != true || own?.Relation==null || !DiplomaticViewerRules.BoundContact(m.EmpireIndex,peer,
                own.OwnerEmpireIndex,own.OtherEmpireIndex,own.IsKnown) || r.IsFullyKnown!=true ||
                !DiplomaticViewerRules.KnowsMajor(m,peer))return;
            var source=own.Relation;
            if (source.ConsulateAgreementsInfo!=null)
                foreach(var x in source.ConsulateAgreementsInfo)
                {
                    if (x.State==ConsulatAgreementState.None)continue;
                    if (x.InitiatorEmpire>=0 && x.InitiatorEmpire!=m.EmpireIndex && x.InitiatorEmpire!=peer)return;
                    r.ConsulateAgreements.Add(new ConsulateAgreementDto{AgreementType=x.AgreementType.ToString(),
                        State=x.State.ToString(),InitiatorEmpireIndex=x.InitiatorEmpire,TurnActivated=x.TurnActivated});
                }
            var offer=source.ConsulateAgreementProposition;
            if (offer.Status!=TreatyStatus.None)
            {
                if (!DiplomaticViewerRules.IsBilateralProposal(m.EmpireIndex,peer,
                    offer.EmpireIndexWhoInitiated,offer.EmpireIndexWhoNeedToSign))return;
                r.PendingConsulateProposition=new ConsulatePropositionDto{InitiatorEmpireIndex=offer.EmpireIndexWhoInitiated,
                    SignerEmpireIndex=offer.EmpireIndexWhoNeedToSign,AgreementType=offer.AgreementType.ToString(),
                    TurnProposed=offer.TurnWhenProposed,Status=offer.Status.ToString(),
                    BribeExact=NativeValue.ExactPrice(offer.Bribe),Bribe=NativeValue.Price(offer.Bribe)};
            }
            if (r.OtherIsAlive!=true) return;
            ReadLiveEconomy(v, r, own);
            if (!v.Diplomacy.HasConsulate && r.PendingConsulateProposition==null && r.ConsulateAgreements.Count==0)return;

            // DiplomaticEmbassy.Synchronize already calls the native cost helper
            // for both action slots. The UI reads the cultural slot, the order
            // reads the consulate slot. Never evaluate the shared RPN scratch
            // buffer on a reader thread or substitute an absent or duplicate row.
            decimal? Quote(AgreementAction action)
            {
                var cells=own.AvailableDiplomaticActions?.Where(x=>x.Action==action).Take(2).ToArray();
                return cells?.Length==1 ? NativeValue.ExactPrice(cells[0].MyEmpireInfluenceCost) : null;
            }
            r.ConsulatePanelProposeInfluence=Quote(AgreementAction.ProposeCulturalAgreement);
            r.ConsulateOrderProposeInfluence=Quote(AgreementAction.ProposeConsulatAgreement);
            var matrix=own.ConsulateFailuresPerAgreementPerAction;
            if (matrix==null || source.ConsulateAgreementsInfo==null)return;
            for(int i=0;i<matrix.Length && i<(int)DiplomaticConsulatAgreement.Count;i++)
            {
                var row=matrix[i];
                if(row==null)continue;
                string agreement=((DiplomaticConsulatAgreement)i).ToString();
                // The engine repeats reply flags for other agreements. Preserve
                // every raw cell. ConsulateBinding binds a button to one agreement.
                foreach(ConsulatAgreementAction action in Enum.GetValues(typeof(ConsulatAgreementAction)))
                {
                    int j=(int)action;
                    if (j<0 || j>=row.Length)continue;
                    r.ConsulateOptions.Add(new ConsulateOption{Viewer=m.EmpireIndex,Peer=r.OtherEmpireIndex,
                        Turn=m.Turn,Agreement=agreement,Action=action.ToString(),Flags=row[j].ToString()});
                }
            }
        }

        private static class Cursor
        {
            internal static readonly Type Helper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.AffinityActionHelper");
            internal static readonly System.Reflection.MethodInfo Global=Helper==null?null:
                AccessTools.Method(Helper,"GetDemilitarizeTerritoryActionInfos");
            internal static readonly System.Reflection.MethodInfo Territory=Helper==null?null:
                AccessTools.Method(Helper,"GetDemilitarizeTerritoryActionTerritoryFailureFlags");
        }

        internal static DemilitarizationState Zones(EmpireCompleteHumanView v,AIEmpire own)
        {
            if (!SnapshotSyncHook.IsOnSandboxSyncThread ||
                !own.DiplomatAffinityInfo.IsCurrentlyActive || v.Meta.EmpireIndex!=own.EmpireIndex ||
                Cursor.Global==null || Cursor.Territory==null)return null;
            try
            {
                var me=SandboxAccess.TryGetSimMajorEmpire(own.EmpireIndex);
                if (me==null)return null;
                object[] inputs={me,default(AffinityActionFailureFlags),-1,-1};
                Cursor.Global.Invoke(null,inputs);
                if (!(inputs[1] is AffinityActionFailureFlags flags) || !(inputs[2] is int cooldown) ||
                    !(inputs[3] is int duration))return null;
                var result=new DemilitarizationState{Viewer=own.EmpireIndex,Turn=v.Meta.Turn,
                    Cooldown=SocietyRead.Count(cooldown),Duration=SocietyRead.Count(duration),Flags=flags.ToString()};
                foreach(var t in v.Map.ExploredTerritories)
                {
                    if (!ConsulateBinding.CanSee(v,t))continue;
                    if (t.TerritoryIndex==own.DemilitarizedTerritoryIndex && t.DemilitarizedByEmpireIndex==own.EmpireIndex)
                        result.ActiveTerritory=t.TerritoryIndex;
                    if (Cursor.Territory.Invoke(null,new[]{me,(object)t.TerritoryIndex}) is AffinityActionFailureFlags current)
                    {
                        result.TerritoryFlags[t.TerritoryIndex]=current.ToString();
                        if (flags==AffinityActionFailureFlags.None && current==AffinityActionFailureFlags.None)
                            result.Eligible.Add(t.TerritoryIndex);
                    }
                }
                return result;
            }
            catch { SocietyRead.Unavailable(); return null;}
        }
    }
}
