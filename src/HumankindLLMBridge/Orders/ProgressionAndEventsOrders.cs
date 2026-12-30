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
        private static GameActionResultDto TryDispatchProgressionAndEvents(
            int empireIndex, int currentTurn, string actionId, string actionType, string key,
            Dictionary<string, string> p, ref bool isSimOrder)
        {
            switch (key)
            {
                // =========================================================================
                // Family 1: Narrative Events and Cultural Osmosis
                // =========================================================================
                case "choose_narrative_event":
                {
                    StrictInput.Only(p,"eventGuid","choiceIndex");
                    ulong id=RequireUlong(p,"eventGuid");
                    int choice=StrictInput.NonNegative(p,"choiceIndex");
                    if (choice>short.MaxValue)throw new PlayerInputError("choiceIndex");
                    var order=new OrderMakeNarrativeEventChoice
                    {
                        NarrativeEventGUID=new SimulationEntityGUID(id),Choice=(short)choice
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,_=>NarrativeCurrent(empireIndex,id,choice)));
                }

                case "resolve_osmosis_event":
                {
                    StrictInput.Only(p,"playerEventId","decision");
                    string id=RequireString(p,"playerEventId");
                    Order order=RequireString(p,"decision") switch
                    {
                        "discard"=>new OrderDiscardCulturalOsmosisEvent(),
                        "purchase"=>new OrderPurchaseCulturalOsmosisEvent(),
                        _=>throw new PlayerInputError("decision")
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,_=>MatchingOsmosisPopup(empireIndex,currentTurn,id,order)));
                }

                case "evolve_culture":
                case "adopt_culture":
                case "transcend_culture":
                {
                    StrictInput.Forbid(p,"defer","ignoreFactionStatus");
                    string faction=RequireString(p,"factionName");
                    bool confirm=RequireBool(p,"confirm");
                    bool Current() => CityRead.Locked(() =>
                    {
                        var me=FindMajorEmpire(empireIndex);
                        if (me?.EmpireIndex!=empireIndex || me.HasChosenNextFaction || AISnapshots.Game?.Turn!=currentTurn)return false;
                        // [ERRATA-1 / B5] ComputeFactionStatus returns LockedByEra (16) for B != A when IgnoreFactionStatus=false,
                        // so ProcessOrderChangeFaction's missing UnlockFaction leak is only reachable via IgnoreFactionStatus=true
                        // (blocked below), OrderInstantChangeFaction (0 non-test ctors), or pre-existing save corruption.
                        // Note: LockFaction calls Dictionary.Add (not []=) and ValidateOrderChangeFaction skips checking confirmed
                        // overwrites when IgnoreFactionStatus=true. Keep this non-empty NextName guard as defense-in-depth.
                        var prior=CultureReadings.Read(empireIndex,me.EraDefinitionIndex);
                        if (prior.IsConfirmed!=false || !prior.NextName.HasValue ||
                            !StaticString.IsNullOrEmpty(prior.NextName.Value))return false;
                        if (key=="transcend_culture")return me.FactionName.ToString()==faction;
                        return me.NextFactionInfo!=null && Array.Exists(me.NextFactionInfo,
                            row=>row.FactionDefinitionName.ToString()==faction);
                    });
                    // Do not expose the developer-only IgnoreFactionStatus bypass.
                    var change=new OrderChangeFaction
                    {
                        NextFactionName=new StaticString(faction),
                        ConfirmFactionChange=confirm
                    };
                    if (change.IgnoreFactionStatus) return Fail(actionId,actionType,"Normal player culture checks are unavailable.");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,change,stillCurrent:Current);
                }

                case "confirm_culture_change":
                case "cancel_culture_change":
                {
                    StrictInput.Only(p,"expectedCulture");
                    string expected=RequireString(p,"expectedCulture");
                    bool isConfirm=key=="confirm_culture_change";
                    bool Current() => CityRead.Locked(() =>
                    {
                        if (AISnapshots.Game?.Turn!=currentTurn)return false;
                        var info=CultureReadings.Read(empireIndex);
                        bool actionAllowed=isConfirm ? info.CanConfirm==true : info.CanCancel==true;
                        return info.NextName.HasValue && info.NextName.Value.ToString()==expected &&
                            info.IsConfirmed==false && actionAllowed;
                    });
                    Order order=isConfirm
                        ? (Order)new OrderConfirmChangeFaction() : new OrderCancelChangeFaction();
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:Current);
                }

                case "enqueue_technology":
                {
                    string techName = RequireString(p, "technologyName");
                    StrictInput.Forbid(p,"clearQueue");
                    bool atTop=RequireBool(p,"atTop");
                    var order = new OrderEnqueueTechnology
                    {
                        TechnologyName = new StaticString(techName),
                        EnqueuePosition = atTop ? EnqueuePosition.AtBegin : EnqueuePosition.AtEnd
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order);
                }

                case "remove_technology":
                {
                    string techName = RequireString(p, "technologyName");
                    var order = new OrderRemoveTechnologyByName
                    {
                        TechnologyName = new StaticString(techName)
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,null,named:techName);
                }

                case "activate_civic":
                {
                    string civicName = RequireString(p, "civicName");
                    int choiceIndex = StrictInput.NonNegative(p, "choiceIndex");
                    var order = new OrderActivateCivic
                    {
                        CivicName = new StaticString(civicName),
                        ChoiceIndex = choiceIndex
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order);
                }

                case "cancel_civic":
                {
                    string civicName = RequireString(p, "civicName");
                    var order = new OrderCancelCivic
                    {
                        CivicName = new StaticString(civicName)
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order);
                }

                case "choose_religious_tenet":
                {
                    StrictInput.Only(p,"tenetName","orderKind","expectedReligion","expectedTier","religionAffinity");
                    string name=RequireString(p,"tenetName");
                    string kind=RequireString(p,"orderKind");
                    int religion=RequireInt(p,"expectedReligion");
                    int tier=StrictInput.NonNegative(p,"expectedTier");
                    string affinity=p.ContainsKey("religionAffinity") ? RequireString(p,"religionAffinity") : null;
                    Order order;
                    switch(kind)
                    {
                        case nameof(OrderCreateFirstReligion):
                            if (religion>=0 || tier!=0 || affinity!=null)throw new PlayerInputError("ReligionSelection");
                            order=new OrderCreateFirstReligion{TenetName=new StaticString(name)};
                            break;
                        case nameof(OrderChooseNextTenet):
                            if (religion<0 || tier==0)throw new PlayerInputError("ReligionSelection");
                            var next=new OrderChooseNextTenet{TenetName=new StaticString(name)};
                            if (affinity!=null)next.ReligionAffinity=new StaticString(affinity);
                            order=next;
                            break;
                        default:throw new PlayerInputError("orderKind");
                    }
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,
                            me=>TenetCurrent(me,name,religion,tier,affinity)));
                }

                case "change_state_religion":
                {
                    StrictInput.Only(p,"religionIndex");
                    int relIdx = StrictInput.NonNegative(p,"religionIndex");
                    var order = new OrderChangeReligion { ReligionIndex = relIdx };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,
                            me=>SandboxOrderDiagnostics.IsKnownReligionSocProg(empireIndex,relIdx)));
                }

                case "claim_wonder":
                {
                    var wonder = new StaticString(RequireString(p, "wonderName"));
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderClaimArtificialWonder
                    {
                        ArtificialWonderName = wonder
                    }, stillCurrent: () => SocietyCurrent(empireIndex, currentTurn, me =>
                        me.IsAlive && SandboxWondersL1Access.ReadVisibleClaim(empireIndex, wonder, out _, out _)));
                }

                case "unclaim_wonder":
                {
                    string wonderName = RequireString(p, "wonderName");
                    var order = new OrderUnclaimArtificialWonder { ArtificialWonderName = new StaticString(wonderName) };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent: () => SocietyCurrent(empireIndex, currentTurn, me =>
                            me.IsAlive && OwnClaimedWonder(empireIndex, wonderName)));
                }

                // Revolution transitions belong to the engine's turn-end pass.
                case "move_technology":
                {
                    int fromIdx = StrictInput.NonNegative(p, "fromIndex");
                    int toIdx = StrictInput.NonNegative(p, "toIndex");
                    var order = new OrderMoveTechnologyInQueue
                    {
                        FromTechnologyIndex = fromIdx,
                        ToTechnologyIndex = toIdx
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,null,fromIdx,toIdx);
                }

                case "use_affinity_ability":
                    return ExecuteAffinityAbility(empireIndex, currentTurn, actionId, actionType, p);

                default:
                    return null;
            }
        }

        // Never wait for a worker to release the AI API lock while inside an order check
        // or main-thread dispatched work; HTTP worker threads may wait up to 500ms.
        private static bool SocietyCurrent(int seat,int turn,Func<AIEmpire,bool> inspect)
        {
            object mutex=SandboxAccess.GetAiApiMutex();
            if (mutex==null)return CheckUnavailable();
            int timeout=(insideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500;
            bool taken=false;
            try
            {
                if (timeout==0)Monitor.TryEnter(mutex,0,ref taken);
                else Monitor.TryEnter(mutex,timeout,ref taken);
                if (!taken)PlayerRequest.NotifyDispatchBusy();
                if (!taken)return CheckUnavailable(busy:true);
                if (!ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()) || AISnapshots.Game?.Turn!=turn)
                    return CheckUnavailable();
                var me=FindMajorEmpire(seat);
                return me!=null && me.EmpireIndex==seat && inspect(me);
            }
            finally { if (taken)Monitor.Exit(mutex); }
        }

        private static bool TenetCurrent(AIEmpire me,string name,int expectedReligion,int expectedTier,string affinity)
        {
            var snap=AISnapshots.Religion;
            if (snap==null || me.ReligionIndex!=expectedReligion || snap.TenetInfo.Data==null ||
                snap.TenetInfo.Length>snap.TenetInfo.Data.Length)return false;
            int matches=0;
            for (int i=0;i<snap.TenetInfo.Length;i++)
            {
                var tenet=snap.TenetInfo[i];
                if (tenet.TenetDefinitionName.ToString()!=name)continue;
                if (++matches!=1 || tenet.TierIndex!=expectedTier)return false;
            }
            if (matches!=1)return false;
            if (expectedReligion<0)return (me.MiscFlags&EmpireMiscFlags.CanCreateFirstReligion)!=0;
            if (snap.ReligionInfo.Data==null || expectedReligion>=snap.ReligionInfo.Length ||
                expectedReligion>=snap.ReligionInfo.Data.Length)return false;
            var own=snap.ReligionInfo[expectedReligion];
            if (own.LeaderEmpireIndex!=me.EmpireIndex || own.CurrentTierIndex!=expectedTier-1)return false;
            if (affinity==null)return true;
            var options=snap.AvailableReligionAffinityNames;
            if (options==null || options.Data==null || options.Length>options.Data.Length)return false;
            int count=0;
            for (int i=0;i<options.Length;i++)if (options.Data[i].ToString()==affinity)count++;
            return count==1;
        }

        private static bool OwnClaimedWonder(int seat, string wonderName)
        {
            if (string.IsNullOrEmpty(wonderName) || !SandboxWondersL1Access.TryGetWonders(out var wonders))
                return false;
            for (int i = 0; i < wonders.Count; i++)
            {
                var w = wonders[i];
                if (w.DefinitionName == wonderName)
                    return w.ClaimerEmpireIndex == seat;
            }
            return false;
        }

        private static bool OwnAffinitySettlement(int seat,ulong id)
        {
            var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
            return owner!=null && CompleteHumanStateExtractor.OwnsLiveSettlement(
                SandboxAccess.TryGetSimulationEntity(id),owner);
        }

        private static GameActionResultDto ExecuteAffinityAbility(int empireIndex, int expectedTurn, string actionId, string actionType, Dictionary<string, string> p)
        {
            string ability = RequireString(p, "ability").ToLowerInvariant();
            switch (ability)
            {
                case AffinityGuard.Cultural:
                {
                    StrictInput.Only(p,"ability","territoryIndex");
                    int index=StrictInput.NonNegative(p,"territoryIndex");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderUseCulturalAffinity{TerritoryIndex=index},
                        stillCurrent:()=>SandboxAccess.OwnExploredTerritory(empireIndex,index));
                }
                case AffinityGuard.Farmer:
                case AffinityGuard.Builder:
                case AffinityGuard.Scientist:
                case AffinityGuard.Militarist:
                {
                    StrictInput.Only(p,"ability","settlementGuid");
                    ulong id=RequireUlong(p,"settlementGuid");
                    var city=new SimulationEntityGUID(id);
                    Order selected=ability switch
                    {
                        AffinityGuard.Farmer=>new OrderStealPopulationWithFarmerAffinity{SettlementGUID=city},
                        AffinityGuard.Builder=>new OrderToggleIndustryModeAt{SettlementGUID=city},
                        AffinityGuard.Scientist=>new OrderToggleScienceModeAt{SettlementGUID=city},
                        AffinityGuard.Militarist=>new OrderRaiseSettlementReservistArmy{SettlementGUID=city},
                        _=>throw new PlayerInputError("AffinitySelection")
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,selected,
                        stillCurrent:()=>CityRead.Locked(()=>AISnapshots.Game?.Turn==expectedTurn && OwnAffinitySettlement(empireIndex,id)));
                }
                case "expansionist_annex":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    StrictInput.Only(p,"ability","armyGuid","expectedState","expectedOrigin","tileIndex");
                    RequireString(p,"expectedState");
                    StrictInput.NonNegative(p,"expectedOrigin");
                    var res = PostAndWaitOrder(empireIndex, actionId, actionType,
                        new OrderToggleArmyStealTerritoryAction(new SimulationEntityGUID(armyGuid)),
                        stillCurrent:()=>AnnexStillCurrent(empireIndex,armyGuid,expectedTurn,p,false));
                    return res;
                }
                default:
                    throw new PlayerInputError("AffinitySelection");
            }
        }
    }
}
