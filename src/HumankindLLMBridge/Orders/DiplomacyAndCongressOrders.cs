using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static GameActionResultDto TryDispatchDiplomacyAndCongress(
            int empireIndex, int currentTurn, string actionId, string actionType, string key,
            Dictionary<string, string> p, ref bool isSimOrder)
        {
            switch (key)
            {
                // =========================================================================
                // Family 6: Diplomacy, Grievances, Surrender, Trade, Minors & Congress
                // =========================================================================
                case "diplomatic_action":
                {
                    int otherIdx = RequireInt(p, "otherEmpireIndex");
                    var dipAction = ParseEnumRequired<DiplomaticAction>(RequireString(p, "action"));
                    // This enum is a quote slot. ExecuteAction has no corresponding
                    // agreement selector. Only OrderMakeConsulatAgreementAction does.
                    if (dipAction==DiplomaticAction.ProposeConsulatAgreement)
                        return Fail(actionId,actionType,"Choose a specific agreement in the consulate panel.");
                    if (!IsAllowedHumanDiplomaticAction(dipAction))
                        return Fail(actionId, actionType, $"AntiCheatRejected: DiplomaticAction '{dipAction}' is a debug/internal engine action and is strictly forbidden.");
                    if (!string.Equals(RequireString(p,"action"),dipAction.ToString(),StringComparison.OrdinalIgnoreCase) ||
                        !Enum.IsDefined(typeof(DiplomaticAction),dipAction) ||
                        IsDedicatedChannelDiplomaticAction(dipAction))
                        return Fail(actionId,actionType,"Select a current action from the player embassy.");
                    string scope=SnapshotSyncHook.CacheKey;
                    EmpireCompleteHumanView demandViewer=null;
                    if (DemandBinding.IsResponse(dipAction.ToString()))
                    {
                        var v=SnapshotSyncHook.GetEmpireHumanView(empireIndex,true,true);
                        if (v?.Meta?.EmpireIndex!=empireIndex || v.Meta.Turn!=currentTurn ||
                            !p.TryGetValue("review",out var review) || string.IsNullOrWhiteSpace(review) ||
                            DemandBinding.Review(v.Meta,v.Diplomacy.Demands,otherIdx,dipAction.ToString())!=review)
                            return Fail(actionId,actionType,"Demand terms changed. Inspect your current embassy.");
                        demandViewer=v;
                    }
                    var order = new OrderDiplomaticAction
                    {
                        OtherEmpireIndex = otherIdx,
                        DiplomaticAction = dipAction
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent:()=>CurrentEmbassy(empireIndex,otherIdx,currentTurn,scope,dipAction,p,demandViewer));
                }

                case "grievance_action_batch":
                    return PostGrievanceBatch(empireIndex,currentTurn,actionId,actionType,p);

                case "grievance_action":
                {
                    int otherIdx = RequireInt(p, "otherEmpireIndex");
                    int grievanceIdx = RequireInt(p, "grievanceIndex");
                    var gAction = ParseEnumRequired<DiplomaticGrievanceAction>(RequireString(p, "action"));
                    GameActionResultDto Decline()=>Fail(actionId,actionType,"Refresh your bilateral grievance and select an active action.");
                    if (p.ContainsKey("targetEntityGuid") || grievanceIdx<0 ||
                        (gAction!=DiplomaticGrievanceAction.CreateDemand && gAction!=DiplomaticGrievanceAction.RenounceGrievance))
                        return Decline();
                    var observation=SnapshotSyncHook.Player(empireIndex,true,true);
                    var v=observation?.View;
                    if (v==null || v.Meta.Turn!=currentTurn || v.Meta.EmpireIndex!=empireIndex ||
                        !DiplomaticViewerRules.CanReadGrievancePartner(v,otherIdx))return Decline();
                    var allIdMatches=v.Diplomacy.Grievances.FindAll(g=>g!=null && g.Index==grievanceIdx);
                    var current=allIdMatches.Count==1 && allIdMatches[0].OffenderEmpireIndex==otherIdx &&
                        allIdMatches[0].AggrievedEmpireIndex==empireIndex && allIdMatches[0].Status=="Active" &&
                        allIdMatches[0].LinkedDemandIndex<0 && allIdMatches[0].Renounced!=true &&
                        allIdMatches[0].OverridedByDemand!=true ? allIdMatches[0] : null;
                    var peer=v.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==otherIdx);
                    if (current==null || peer==null || peer.IsAtWar==true || peer.GrievanceOpportunities==null ||
                        peer.GrievanceOpportunities.FindAll(a=>a.GrievanceIndex==grievanceIdx && a.Action==gAction.ToString() &&
                            a.IsAvailable && DiplomaticViewerRules.MatchesGrievance(v,otherIdx,a)).Count!=1)return Decline();
                    if (!GrievanceIdentity.TryTarget(observation,empireIndex,otherIdx,current,out var target))return Decline();
                    bool CurrentGrievance()
                    {
                        if (!SnapshotSyncHook.MatchesLoad(v.Meta.LoadId) || AISnapshots.Game?.Turn!=currentTurn)return false;
                        var me=FindMajorEmpire(empireIndex);
                        if (me==null || me.DiplomaticGrievances.Data==null ||
                            me.DiplomaticGrievances.Length>me.DiplomaticGrievances.Data.Length)return false;
                        int matches=0;
                        for(int pos=0;pos<me.DiplomaticGrievances.Length;pos++)
                        {
                            var own=me.DiplomaticGrievances[pos];
                            if (!own.IsAllocated || own.PoolAllocationIndex!=grievanceIdx)continue;
                            if (++matches!=1 || own.MyEmpireIndex!=empireIndex || own.OtherEmpireIndex!=otherIdx ||
                                own.Renounced || own.OverridedByDemand || own.DemandIndex>=0 ||
                                own.TurnWhenObserved!=current.TurnCreated || own.MaxDuration!=current.MaxDuration ||
                                own.GrievanceType.ToString()!=current.GrievanceType ||
                                own.DemandGainType.ToString()!=current.TargetGainType ||
                                (ulong)own.EntityGUID!=target)return false;
                        }
                        return matches==1;
                    }
                    var order = new OrderExecuteGrievanceAction
                    {
                        OtherEmpireIndex = otherIdx,
                        GrievanceIndex = grievanceIdx,
                        GrievanceAction = gAction,
                        TargetEntityGUID = new SimulationEntityGUID(target)
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,_=>CurrentGrievance()));
                }

                case "configure_surrender_terms":
                    return ExecuteConfigureSurrenderTerms(empireIndex,currentTurn,actionId,actionType,p);

                case "clear_bought_trade":
                    return Fail(actionId,actionType,"Select one resource and an explicit total.");
                case "trade_resource":
                    return PostReviewedTrade(empireIndex,currentTurn,actionId,actionType,p);

                case "patronize_minor":
                {
                    byte minorIdx = checked((byte)RequireInt(p, "minorEmpireIndex"));
                    if (p.ContainsKey("moneyInvestment") || p.ContainsKey("influenceInvestment")) return Fail(actionId,actionType,"Choose one investment stream.");
                    var curr = ParseEnumRequired<PatronageDefinition.PatronizeCurrency>(RequireString(p, "currency"));
                    var inv = ParseEnumRequired<PatronageDefinition.PatronageInvestment>(RequireString(p, "investment"));
                    if (curr.ToString()!= "Money" && curr.ToString()!="Influence" || !ValidStream(inv))
                        return Fail(actionId,actionType,"Choose a known currency and a supported level.");
                    var order = new OrderPatronizeMinorEmpire
                    {
                        MinorEmpireIndex = minorIdx,
                        Currency = curr,
                        Investment = inv
                    };
                    string load=SnapshotSyncHook.CacheKey;
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,stillCurrent:()=>
                        MinorStreamCurrent(empireIndex,minorIdx,load,currentTurn));
                }

                case "set_patronage_levels":
                    return Fail(actionId,actionType,"No matching player operation is available.");

                case "give_camp_to_minor":
                case "rent_mercenary_army":
                    return PostMinorArmyOrder(empireIndex,currentTurn,actionId,actionType,key=="give_camp_to_minor",p);

                case "minor_treaty":
                {
                    byte minorIdx = checked((byte)RequireInt(p, "minorEmpireIndex"));
                    var treaty = ParseEnumRequired<MinorTreaty>(RequireString(p, "treaty"));
                    if (!p.TryGetValue("treatyInfluence",out var price) ||
                        !decimal.TryParse(price,NumberStyles.Float,CultureInfo.InvariantCulture,out var quote) || quote<0 ||
                        !p.TryGetValue("replaces",out var replaced) || (int)treaty<0 || treaty>=MinorTreaty.Count)
                        return Fail(actionId,actionType,"Request the current player treaty quote.");
                    var v=SnapshotSyncHook.GetEmpireHumanView(empireIndex,true,true);
                    var partner=v?.Diplomacy?.KnownMinorFactions?.Find(x=>x.MinorEmpireIndex==minorIdx);
                    if (v?.Meta.EmpireIndex!=empireIndex || v.Meta.Turn!=currentTurn || partner==null ||
                        !partner.EnactedTreatiesKnown ||
                        partner.ReplacedBy(treaty.ToString())!=replaced || partner.TreatyInfluenceCostExact((int)treaty)!=quote)
                        return Fail(actionId,actionType,"Current treaties changed. Review the independent people panel.");
                    bool ConfirmTreaty()=>SnapshotSyncHook.MatchesLoad(v.Meta.LoadId) && AISnapshots.Game?.Turn==currentTurn &&
                        DiplomacyL1Access.TryContact(empireIndex,minorIdx,out var actor,out var receiver) &&
                        CompleteHumanStateExtractor.SameTreatyReplacement(empireIndex,partner,treaty,replaced) &&
                        DiplomacyL1Access.TreatyQuote(actor,receiver,treaty,out _,out var cost) && cost==quote;
                    var order = new OrderEnactTreatyMinorEmpire
                    {
                        MinorEmpireIndex = minorIdx,
                        Treaty = treaty
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,stillCurrent:ConfirmTreaty);
                }

                case "consulate_agreement":
                case "leverage_action":
                case "demilitarize_territory":
                    return SendConsulateChoice(empireIndex,currentTurn,actionId,key,p);

                // NativeOrders17.md:9 — OrderStartCrisisVote is strictly blocked; human path uses DeclareInternationalCrisis via OrderDiplomaticAction.
                case "start_crisis_vote": return Fail(actionId,actionType,"Use the available DeclareInternationalCrisis action in diplomacy.");
                case "start_civic_vote":
                case "vote_congress":
                    return DispatchCongress(empireIndex,currentTurn,actionId,actionType,key,p);

                case "configure_gift":
                    return ExecuteConfigureGift(empireIndex,currentTurn,actionId,actionType,p);

                default:
                    return null;
            }
        }

        private static bool IsAllowedHumanInternationalAction(InternationalAction action)
        {
            return action == InternationalAction.VoteForCivicChoiceIndex ||
                   action == InternationalAction.BribeForCivicVote ||
                   action == InternationalAction.SideWithCrisisDeclarator ||
                   action == InternationalAction.SideWithCrisisTargeted ||
                   action == InternationalAction.BribeForCrisisVote ||
                   action == InternationalAction.ContributeToIdeologicalConsensus;
        }

        private static bool IsDedicatedChannelDiplomaticAction(DiplomaticAction action)
        {
            switch (action)
            {
                case DiplomaticAction.DeclareSurrender:
                case DiplomaticAction.StartToFillSurrenderProposition:
                case DiplomaticAction.CancelSurrenderProposition:
                case DiplomaticAction.ProposeToSurrender:
                case DiplomaticAction.RefuseSurrender:
                case DiplomaticAction.AcceptSurrender:
                case DiplomaticAction.AllowToForceOtherToSurrender:
                case DiplomaticAction.AllowToForceOtherToSurrenderToAlly:
                case DiplomaticAction.StartToFillGiftProposition:
                case DiplomaticAction.CancelGiftProposition:
                case DiplomaticAction.ProposeGift:
                case DiplomaticAction.AcceptGift:
                case DiplomaticAction.RefuseGift:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsAllowedHumanDiplomaticAction(DiplomaticAction action)
        {
            switch (action)
            {
                case DiplomaticAction.FirstMeet:
                case DiplomaticAction.ForceWhitePeace:
                case DiplomaticAction.DeclareForcedWar:
                case DiplomaticAction.ForceSignAlliance:
                case DiplomaticAction.ForceSignEndWar:
                case DiplomaticAction.ForceSignEndCrisis:
                case DiplomaticAction.ForceSignCulturalAgreement:
                case DiplomaticAction.ForceSignInformationAgreement:
                case DiplomaticAction.ForceSignEconomicalAgreement:
                case DiplomaticAction.ForceSignMilitaryAgreement:
                case DiplomaticAction.Count:
                    return false;
                default:
                    // Backlog #26: AllowToForceOtherToSurrender (37) & AllowToForceOtherToSurrenderToAlly (38)
                    // are legitimate human UI "Force Surrender" actions gated by WrongMoralForceOtherToSurrender.
                    return true;
            }
        }

        private static GameActionResultDto ExecuteConfigureGift(int empireIndex,int currentTurn, string actionId, string actionType, Dictionary<string, string> p)
        {
            int otherIdx = RequireInt(p, "otherEmpireIndex");
            string op=RequireString(p,"op").ToLowerInvariant();
            if (op=="accept" || op=="refuse")
            {
                string scope=SnapshotSyncHook.CacheKey;
                StrictInput.Only(p,"op","otherEmpireIndex","review");
                var choice=op=="accept"?DiplomaticAction.AcceptGift:DiplomaticAction.RefuseGift;
                return PostAndWaitOrder(empireIndex,actionId,actionType,new OrderDiplomaticAction {
                    OtherEmpireIndex=otherIdx,DiplomaticAction=choice},
                    stillCurrent:()=>CurrentEmbassy(empireIndex,otherIdx,currentTurn,scope,choice,p));
            }

            return SubmitPlayerGift(empireIndex,otherIdx,currentTurn,actionId,actionType,op,p);
        }

    }
}
