using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AITerritory = Amplitude.Mercury.Interop.AI.Entities.Territory;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractDomain5Technology(EmpireCompleteHumanView view, AIEmpire me)
        {
            var t = view.Technology;
            t.CompletedCount = 0;
            t.QueueObserved = false;

            // Technology unlocks are read from this viewer's science department
            // after the visible nodes have been bound. Prefer synchronous L1
            // DepartmentOfScience.Technologies + TechnologicalEras over the AI snapshot
            // so SciencePrerequisites / ScienceCensus / ScienceQueue never hit frame drift.
            bool hasL1Techs = TryReadL1TechnologiesAndEras(me.EmpireIndex, out var l1Techs, out var l1Eras);
            if (l1Eras != null && l1Eras.Count > 0)
                t.EraUnlockStates.AddRange(l1Eras);

            if ((hasL1Techs && l1Techs != null) || me.Technologies != null)
            {
                var descriptorDb = Amplitude.Framework.Databases.GetDatabase<Amplitude.Framework.Simulation.Description.Descriptor>(false);
                int completedVisible = 0;
                int techCount = hasL1Techs ? l1Techs.Count : me.Technologies.Length;

                for (int i = 0; i < techCount; i++)
                {
                    TechnologyDefinition techDef;
                    int techEraIndex;
                    string techState;
                    FixedPoint techCost;
                    FixedPoint techInvested;
                    if (hasL1Techs)
                    {
                        var l1Row = l1Techs[i];
                        techDef = l1Row.Definition;
                        techEraIndex = l1Row.EraIndex;
                        techState = l1Row.State;
                        techCost = l1Row.Cost;
                        techInvested = l1Row.InvestedResource;
                    }
                    else
                    {
                        var tech = me.Technologies[i];
                        techDef = tech.TechnologyDefinition;
                        techEraIndex = tech.EraIndex;
                        techState = tech.TechnologyState.ToString();
                        techCost = tech.Cost;
                        techInvested = tech.InvestedResource;
                    }
                    if (techDef == null) continue;
                    // Future eras may be browsed in the technology screen. Never index an
                    // internal definition with neither player-facing visibility flag.
                    var visibleIn = techDef.Visibility;
                    if ((visibleIn & (TechnologyDefinition.VisibilityFlags.TechnologyScreen |
                                      TechnologyDefinition.VisibilityFlags.ControlBannerTechnologyPopup)) == 0)
                        continue;
                    var defName = techDef.Name;
                    string defStr = defName.ToString();

                    var node = new TechnologyNodeDto
                    {
                        DefinitionName = defStr,
                        LocalizedName = LocalizationResolver.Localize(defName),
                        EraIndex = techEraIndex,
                        State = techState,
                        Cost = NativeValue.Price(techCost),
                        CostExact = NativeValue.ExactPrice(techCost),
                        InvestedScience = NativeValue.Price(techInvested),
                        InvestedScienceExact = NativeValue.ExactPrice(techInvested),
                    };
                    if (string.Equals(node.State, "Completed", StringComparison.Ordinal))
                        completedVisible++;

                    var prereq = techDef.TechnologyPrerequisite;
                    if (prereq.TechnologyNames != null)
                    {
                        for (int p = 0; p < prereq.TechnologyNames.Length; p++)
                        {
                            if (StaticString.IsNullOrEmpty(prereq.TechnologyNames[p])) continue;
                            string pStr = prereq.TechnologyNames[p].ToString();
                            node.Prerequisites.Add(pStr);
                        }
                    }

                    var effects = techDef.SimulationEventEffects;
                    if (effects != null)
                    {
                        foreach (var effect in effects)
                        {
                            // UpdateTechnologyUnlockInfo filters ConstructibleReferences by this
                            // empire's faction and level. Only its scoped UnlockInfo[] is public.
                            if (effect is SimulationEventEffect_UnlockConstructible) continue;
                            var row=PublicEffect(effect);
                            if (row==null)continue;
                            node.PublicEffects.Add(row);
                            if (effect is SimulationEventEffect_UnlockAction ability)
                            {
                                string action=ability.ActionType.ToString();
                                if (!node.UnlockedActions.Contains(action))node.UnlockedActions.Add(action);
                            }
                            else if (effect is SimulationEventEffect_ApplyDescriptor appliedDesc && descriptorDb != null &&
                                !StaticString.IsNullOrEmpty(appliedDesc.Descriptor.ElementName))
                            {
                                AppendArmySlotFromDescriptor(descriptorDb, appliedDesc.Descriptor.ElementName, node);
                            }
                        }
                    }
                    t.AllTechnologies.Add(node);
                }
                // An unavailable parent cannot be used to infer a named hidden technology.
                var shown = new HashSet<string>(t.AllTechnologies.ConvertAll(n=>n.DefinitionName), StringComparer.Ordinal);
                foreach (var n in t.AllTechnologies)
                    if (n.Prerequisites.Exists(p=>!shown.Contains(p))) n.Prerequisites.Clear();
                t.CompletedCount = completedVisible;
                t.AvailableCount = ReadAvailableTechnologyCount(view,me);
            }
        }

        private static void ExtractDomain6CultureAndCivics(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            EmpireInfo? uiInfo)
        {
            var cc = view.CultureAndCivics;
            // Synchronous L1 read matches GameSnapshot.SynchronizeEmpireInfo:
            // DepartmentOfDevelopment.GetEnactCivicInfluenceCost / GetCancelCivicInfluenceCost
            // and DepartmentOfCulture.CanAffordWithInfluence. Never overwrite live L1 values
            // with lagging 1Hz UI snapshot data, and never fabricate affordability from balance >= cost.
            FixedPoint enact;
            FixedPoint cancel;
            if (SocietyL1Facts.TryReadCivicCostsAndAffordability(
                me, out var l1Enact, out var l1Cancel, out bool l1CanAffordEnact, out bool l1CanAffordCancel))
            {
                enact = l1Enact;
                cancel = l1Cancel;
                cc.CanAffordEnactCivic = l1CanAffordEnact;
                cc.CanAffordCancelCivic = l1CanAffordCancel;
            }
            else
            {
                enact = me.EnactCivicInfluenceCost;
                cancel = me.CancelCivicInfluenceCost;
                int expectedTurn = gameSnap != null ? gameSnap.Turn : view.Meta.Turn;
                if (SocietyL1Facts.IsCurrentTurnUiInfo(uiInfo, me, expectedTurn))
                {
                    cc.CanAffordEnactCivic = uiInfo.Value.CanAffordEnactCivic;
                    cc.CanAffordCancelCivic = uiInfo.Value.CanAffordCancelCivic;
                }
            }
            cc.EnactCivicInfluenceCost = NativeValue.Price(enact);
            cc.EnactCivicInfluenceCostExact = NativeValue.ExactPrice(enact);
            cc.CancelCivicInfluenceCost = NativeValue.Price(cancel);
            cc.CancelCivicInfluenceCostExact = NativeValue.ExactPrice(cancel);
            cc.CulturallyControlledTerritoryCount = OwnCulturalInfluenceCount(view.Meta,me,gameSnap);

            cc.AxesUnlocked = me.IdeologyInfo.AreAxesUnlocked;
            cc.CombinationUnlocked = me.IdeologyInfo.IsCombinationUnlocked;
            if (me.IdeologyInfo.IsCombinationUnlocked && !StaticString.IsNullOrEmpty(me.IdeologyInfo.IdeologicalCombination))
                cc.ActiveCombination = me.IdeologyInfo.IdeologicalCombination.ToString();

            // Ideological Axes
            if (me.IdeologyInfo.AxisInfo.Data != null && me.IdeologyInfo.AxisInfo.Length > 0)
            {
                for (int i = 0; i < Math.Min(me.IdeologyInfo.AxisInfo.Length, me.IdeologyInfo.AxisInfo.Data.Length); i++)
                {
                    var ax = me.IdeologyInfo.AxisInfo[i];
                    cc.IdeologicalAxes.Add(new IdeologicalAxisDto
                    {
                        AxisName = ax.AxisName.ToString(),
                        Sections = ReadIdeologySections(ax.AxisName),
                        LocalizedAxisName = LocalizationResolver.Localize(ax.AxisName),
                        OrientationName = ax.OrientationName.ToString(),
                        Value = ax.Value,
                        SectionIndex = ax.SectionIndex,
                        IsActive = ax.IsActive
                    });
                }
            }

            // Civics
            cc.CivicEffectsPopulatedByBridge = CivicChoiceNativeEffects.IsDatabaseReady();
            if (me.Civics.Data != null && me.Civics.Length > 0)
            {
                for (int i = 0; i < Math.Min(me.Civics.Length, me.Civics.Data.Length); i++)
                {
                    var cv = me.Civics[i];
                    if (cv.Definition == null) continue;
                    var defName = cv.Definition.Name;
                    var cvDto = new CivicStateDto
                    {
                        DefinitionName = defName.ToString(),
                        LocalizedName = LocalizationResolver.Localize(defName),
                        Status = cv.Status.ToString(),
                        ActiveChoiceName = cv.ActiveChoiceName.ToString(),
                        LocalizedActiveChoiceName = LocalizationResolver.Localize(cv.ActiveChoiceName),
                        IsReversible = cv.Definition.IsReversible,
                        ActivateFailureFlags = cv.ActivateFailures.ToString(),
                        CancelFailureFlags = me.EmpireIndex==view.Meta.EmpireIndex
                            ? CultureReadings.ReadCancelFlags(me.EmpireIndex,defName,cv.ActiveChoiceName,cv.Status.ToString()) : null,
                        CanEnactNow = cv.ActivateFailures == CivicActionFailureFlag.None
                    };

                    var requirements = cv.Definition.CivicPrerequisite;
                    if (requirements != null)
                    {
                        cvDto.RequiredCivic = requirements.NecessaryCivicReference.ElementName.ToString();
                        cvDto.ForbiddenCivic = requirements.ForbiddenCivicReference.ElementName.ToString();
                        cvDto.MutuallyExclusiveCivic = requirements.MutuallyExclusiveCivic.ElementName.ToString();
                        if (requirements.ValidNecessaryChoiceNames != null)
                            foreach (var choice in requirements.ValidNecessaryChoiceNames)
                                if (!StaticString.IsNullOrEmpty(choice)) cvDto.RequiredChoices.Add(choice.ToString());
                        if (requirements.ValidForbiddenChoiceNames != null)
                            foreach (var choice in requirements.ValidForbiddenChoiceNames)
                                if (!StaticString.IsNullOrEmpty(choice)) cvDto.ForbiddenChoices.Add(choice.ToString());
                    }

                    if (cv.Definition.Choices != null)
                    {
                        for (int c = 0; c < cv.Definition.Choices.Length; c++)
                        {
                            var ch = cv.Definition.Choices[c];
                            if (ch == null) continue;
                            string axis = null, localizedAxis = null;
                            int? delta=null;
                            if (cv.IdeologicalAxisModificationPerChoice != null && c < cv.IdeologicalAxisModificationPerChoice.Length)
                            {
                                var mod = cv.IdeologicalAxisModificationPerChoice[c];
                                if (!StaticString.IsNullOrEmpty(mod.AxisName))
                                {
                                    axis=mod.AxisName.ToString();
                                    localizedAxis=LocalizationResolver.Localize(mod.AxisName);
                                    delta=mod.Delta;
                                }
                            }
                            string shiftText = !string.IsNullOrEmpty(axis) && delta.HasValue
                                ? ((!string.IsNullOrEmpty(localizedAxis) && !localizedAxis.StartsWith("%", StringComparison.Ordinal) ? localizedAxis : axis)
                                    + " " + delta.Value.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture))
                                : null;
                            var choiceDto = new CivicChoiceDto
                            {
                                ChoiceIndex = c,
                                Name = ch.Name.ToString(),
                                LocalizedName = LocalizationResolver.Localize(ch.Name),
                                IdeologicalShift = shiftText,
                                ShiftAxis = axis, LocalizedShiftAxis = localizedAxis, ShiftDelta=delta
                            };
                            CivicChoiceNativeEffects.Populate(choiceDto, cvDto.DefinitionName, c);
                            cvDto.Choices.Add(choiceDto);
                        }
                    }

                    cc.Civics.Add(cvDto);
                }
            }

            // Cultural Osmosis & Territory Spheres (explored territories only)
            var cultureSnap = AISnapshots.Culture;
            cc.OsmosisListComplete=false;
            if (cultureSnap != null)
            {
                var pool=cultureSnap.CulturalOsmosisEventInfo;
                bool complete=pool.Length>=0 && pool.Length<=(pool.Data?.Length??0);
                var slots=new HashSet<int>();
                if (cultureSnap.CulturalOsmosisEventInfo.Data != null && cultureSnap.CulturalOsmosisEventInfo.Length > 0)
                {
                    for (int i = 0; i < Math.Min(cultureSnap.CulturalOsmosisEventInfo.Length, cultureSnap.CulturalOsmosisEventInfo.Data.Length); i++)
                    {
                        var osm = cultureSnap.CulturalOsmosisEventInfo[i];
                        // Only the receiving empire has an actionable purchase/discard decision, and valid pool entries must have a real proposer & item/choice
                        if (osm.PoolAllocationIndex!=i || osm.ReceivingEmpireIndex!=me.EmpireIndex)continue;
                        bool choice=osm.IsAChoice();
                        if (osm.ProposingEmpireIndex<0 || osm.ProposingEmpireIndex==me.EmpireIndex ||
                            StaticString.IsNullOrEmpty(osm.ItemName) && StaticString.IsNullOrEmpty(osm.CivicChoiceName))
                        {
                            if (choice)complete=false;
                            continue;
                        }
                        if (!slots.Add(osm.PoolAllocationIndex))complete=false;
                        var city = osm.SettlementSimulationEntityGUID == 0 ? null :
                            view.Settlements.Find(s => s.SettlementGuid == osm.SettlementSimulationEntityGUID);
                        string token=SandboxOrderDiagnostics.PopupToken(me.EmpireIndex,view.Meta.Turn,osm);
                        bool? purchase=null,discard=null;
                        if (choice && (city==null || !SandboxOrderDiagnostics.ReadPopupChecks(me.EmpireIndex,
                            view.Meta.Turn,i,token,out purchase,out discard)))complete=false;
                        // A native osmosis row without a resolved city cannot be safely
                        // represented by SettlementGuid=0/TerritoryIndex=-1. Keep the row
                        // only when both identity fields came from the viewer snapshot.
                        // Marking the list incomplete tells the caller to refresh instead
                        // of treating the event as an actionable, fully identified choice.
                        if (city == null)
                        {
                            complete = false;
                            view.DiagnosticsWarnings.Add("Osmosis.UnboundCity:slot=" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",type=" + osm.EventType.ToString());
                            continue;
                        }
                        cc.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
                        {
                            IsChoice=choice,PlayerEventId=token,PurchaseOrderValid=purchase,DiscardOrderValid=discard,
                            SettlementGuid = city.SettlementGuid,
                            TerritoryIndex = city.MainTerritoryIndex,
                            Receiver = me.EmpireIndex,
                            AcceptMoneyCost = NativeValue.Price(osm.AcceptMoneyCost),
                            AcceptMoneyCostExact = NativeValue.ExactPrice(osm.AcceptMoneyCost),
                            DiscardInfluenceCost = NativeValue.Price(osm.DiscardInfluenceCost),
                            DiscardInfluenceCostExact = NativeValue.ExactPrice(osm.DiscardInfluenceCost),
                            DiscardScienceBoost = NativeValue.Number(osm.DiscardScienceBoost),
                            DiscardScienceBoostExact = NativeValue.Exact(osm.DiscardScienceBoost),
                            AcceptFailureFlags = osm.AcceptFailureFlags.ToString(),
                            DiscardFailureFlags = osm.DiscardFailureFlags.ToString(),
                            DiscardTriggeringGrievanceType = osm.DiscardTriggeringGrievanceType.ToString(),
                            CivicsPublicOrderPenalty = osm.EventType==CulturalOsmosisEventInfo.Type.CivicsShakedown
                                ? NativeValue.Number(cultureSnap.CivicsOsmosisPublicOrderPenalty) : null,
                            CivicsPublicOrderPenaltyExact = osm.EventType==CulturalOsmosisEventInfo.Type.CivicsShakedown
                                ? NativeValue.Exact(cultureSnap.CivicsOsmosisPublicOrderPenalty) : null,
                            InfluencerEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,osm.ProposingEmpireIndex),
                            OsmosisType = osm.EventType.ToString(),
                            ItemName = osm.ItemName.ToString(),
                            CivicChoiceName = osm.CivicChoiceName.ToString(),
                            EffectsDefinition = osm.OsmosisEffectsDefinitionName.ToString(),
                            SpyingOsmosis = osm.SpyingOsmosis,
                            Details = FormatOsmosisDetails(osm)
                        });
                    }
                }

                cc.OsmosisListComplete=complete;
                if (cultureSnap.CulturalBeliefInfo.Data != null && worldSnap.Territories != null)
                {
                    int len = Math.Min(Math.Min(cultureSnap.CulturalBeliefInfo.Length, cultureSnap.CulturalBeliefInfo.Data.Length), worldSnap.Territories.Length);
                    for (int t = 0; t < len; t++)
                    {
                        var terr = worldSnap.Territories[t];
                        if (terr == null || gameSnap.ComputeTerritoryExploredPercentage(terr, me.EmpireBits) <= 0f)
                            continue;
                        var cb = cultureSnap.CulturalBeliefInfo[t];
                        bool own = view.Settlements.Exists(s => s.MainTerritoryIndex == t ||
                            (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(t)));
                        int? challenger = own && cb.ContestantBeliefIndex >= 0
                            ? ResolveCultureEmpireFromBelief(worldSnap, cb.ContestantBeliefIndex) : (int?)null;
                        cc.TerritoryCulturalSpheres.Add(new TerritoryBeliefDto
                        {
                            TerritoryIndex = t,
                            DominantIndex = -1, // joined to the contact-filtered territory in SocietyVisibility.Project
                            ConversionDurationTurns = own ? NativeValue.FiniteTurns(cb.NumberOfTurnForConversion) : null,
                            TurnsBeforeConversion = own ? NativeValue.FiniteTurns(cb.NumberOfTurnBeforeConversion) : null,
                            CanBeInfluenced = own ? (bool?)cb.CanBeInfluenced : null,
                            CanProduceInfluence = own ? (bool?)cb.CanProduceInfluence : null,
                            ContestantCultureEmpireIndex = challenger.HasValue && DiplomaticViewerRules.KnowsMajor(view.Meta, challenger.Value) ? challenger.Value : -1
                        });
                    }
                }
            }
        }

        private static void ExtractDomain7Religion(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            EmpireInfo? uiInfo)
        {
            var rel = view.Religion;
            rel.StateReligionIndex = me.ReligionIndex;
            rel.CanCreateFirstReligion = (me.MiscFlags & EmpireMiscFlags.CanCreateFirstReligion) != 0;
            rel.FirstReligionPopulationThreshold = ReligionTenetFacts.ReadFirstReligionPopulationThreshold();
            rel.IsAtheist = (me.MiscFlags & EmpireMiscFlags.IsAtheist) != 0;
            rel.IsSecular = (me.MiscFlags & EmpireMiscFlags.IsSecular) != 0;
            // Synchronous L1 read matches GameSnapshot.SynchronizeEmpireInfo:
            // MajorEmpire.StateReligionHolySiteCount (EditableProperty) and Empire.EmpireDioceses.Count.
            // Fall back to current-turn uiInfo only if the L1 read is unavailable.
            int expectedTurn = gameSnap != null ? gameSnap.Turn : view.Meta.Turn;
            int? l1HolySiteCount;
            int? l1DioceseCount;
            SocietyL1Facts.TryReadReligionCounts(me, out l1HolySiteCount, out l1DioceseCount);
            if (l1HolySiteCount.HasValue)
                rel.StateReligionHolySiteCount = l1HolySiteCount.Value;
            else if (SocietyL1Facts.IsCurrentTurnUiInfo(uiInfo, me, expectedTurn) &&
                     uiInfo.Value.StateReligionHolySiteCount >= 0)
                rel.StateReligionHolySiteCount = uiInfo.Value.StateReligionHolySiteCount;

            if (l1DioceseCount.HasValue)
                rel.EmpireDioceseCount = l1DioceseCount.Value;
            else if (SocietyL1Facts.IsCurrentTurnUiInfo(uiInfo, me, expectedTurn) &&
                     uiInfo.Value.EmpireDioceseCount >= 0)
                rel.EmpireDioceseCount = uiInfo.Value.EmpireDioceseCount;

            var relSnap = AISnapshots.Religion;
            if (relSnap == null) return;

            // v0.6.5 (P1-3 / SRC-030/031): tenet-tier thresholds / remaining picks / viewer-empire religion scale,
            // from the public AI religion snapshot (engine copy of L1 ReligionManager). Only the viewer's own
            // per-empire follower/influence rows are emitted; foreign per-empire rows are never read.
            ReligionTenetFacts.FillTenetTiers(rel, me, relSnap);
            ReligionTenetFacts.FillStateReligionAggregates(rel, me, relSnap);

            rel.TenetsExclusive = ReligionTenetFacts.ReadTenetExclusivity();
            rel.AtheistReligionIndex = relSnap.AtheistReligionIndex;
            rel.AnimismReligionIndex = relSnap.AnimismReligionIndex;
            var viewerReligions = relSnap.ReligionEmpireInfoPerEmpirePerReligion;
            var local = viewerReligions != null && me.EmpireIndex >= 0 && me.EmpireIndex < viewerReligions.Length
                ? viewerReligions[me.EmpireIndex] : null;
            if (relSnap.ReligionInfo.Data != null && relSnap.ReligionInfo.Length > 0)
            {
                for (int i = 0; i < Math.Min(relSnap.ReligionInfo.Length, relSnap.ReligionInfo.Data.Length); i++)
                {
                    var ri = relSnap.ReligionInfo[i];
                    if (ri.ReligionStatus != ReligionStatuses.Active && i != me.ReligionIndex) continue;
                    string customName = ri.Name.GetValidUserDefinedNameOrNull();
                    string name = !string.IsNullOrEmpty(customName)
                        ? customName
                        : (!string.IsNullOrEmpty(ri.Name.UniqueName)
                            ? ri.Name.UniqueName
                            : (!string.IsNullOrEmpty(ri.Name.UserDefinedName) ? ri.Name.UserDefinedName : ri.Name.DefinitionName.ToString()));
                    if (i == me.ReligionIndex)
                    {
                        rel.StateReligionName = name;
                        rel.CurrentTierIndex = ri.CurrentTierIndex;
                        rel.StateReligionHolySiteCap = SocietyRead.Count(ri.HolySiteCap);
                        if (!StaticString.IsNullOrEmpty(ri.ReligionAffinityReference))
                            rel.StateReligionAffinity = ri.ReligionAffinityReference.ToString();
                        if (ri.LeaderEmpireIndex == me.EmpireIndex && relSnap.AvailableReligionAffinityNames != null)
                        {
                            var options = relSnap.AvailableReligionAffinityNames;
                            int count = Math.Min(options.Length, options.Data?.Length ?? 0);
                            for (int j = 0; j < count; j++)
                            {
                                var affinity = options.Data[j];
                                if (!StaticString.IsNullOrEmpty(affinity) && !rel.AvailableReligionAffinityNames.Contains(affinity.ToString()))
                                    rel.AvailableReligionAffinityNames.Add(affinity.ToString());
                            }
                        }
                    }

                    string convertFail = (me.CanChangeStateReligionPerReligion != null && i < me.CanChangeStateReligionPerReligion.Length)
                        ? me.CanChangeStateReligionPerReligion[i].ToString()
                        : string.Empty;

                    bool globalTenets=false;
                    var adoptedNames = new List<string>();
                    if (ri.ChosenTenetIndexes.Data != null && ri.ChosenTenetIndexes.Length > 0 && relSnap.TenetInfo.Data != null)
                    {
                        int cLen = Math.Min(ri.ChosenTenetIndexes.Length, ri.ChosenTenetIndexes.Data.Length);
                        for (int ci = 0; ci < cLen; ci++)
                        {
                            int tIdx = ri.ChosenTenetIndexes.Data[ci];
                            if (tIdx < 0 || relSnap.TenetInfo.Data == null || tIdx >= Math.Min(relSnap.TenetInfo.Length, relSnap.TenetInfo.Data.Length)) continue;
                            var chosenTi = relSnap.TenetInfo[tIdx];
                            if (chosenTi.TierIndex>0)globalTenets=true;
                            if (StaticString.IsNullOrEmpty(chosenTi.TenetDefinitionName)) continue;
                            string tDef = chosenTi.TenetDefinitionName.ToString();
                            if (!adoptedNames.Contains(tDef)) adoptedNames.Add(tDef);
                        }
                    }

                    // ReligionTenetsScreen_ReligionsList only lists active faiths with a post-founding tenet.
                    // Other faiths need positive viewer-side evidence, such as local followers or an adoption option.
                    bool localContact = local!=null && i<local.Length &&
                        (local[i].FollowersCount>0 || local[i].InfluencedTerritoriesCount>0);
                    bool conversion = me.CanChangeStateReligionPerReligion!=null &&
                        i<me.CanChangeStateReligionPerReligion.Length &&
                        me.CanChangeStateReligionPerReligion[i]==ReligionFailureFlags.None;
                    if (i!=me.ReligionIndex && !globalTenets && !localContact && !conversion &&
                        ri.LeaderEmpireIndex!=me.EmpireIndex)continue;
                    rel.KnownReligions.Add(new ReligionSummaryDto
                    {
                        ReligionIndex = i,
                        Name = name,
                        LeaderEmpireIndex = DiplomaticViewerRules.KnowsMajor(view.Meta, ri.LeaderEmpireIndex)
                            ? (int?)ri.LeaderEmpireIndex : null,
                        ReligionStatus = ri.ReligionStatus.ToString(),
                        CanBeStateReligion = ri.CanBeStateReligion,
                        ConversionKnown = me.CanChangeStateReligionPerReligion != null &&
                            i < me.CanChangeStateReligionPerReligion.Length,
                        ViewerFollowers = local != null && i < local.Length ? SocietyRead.Count(local[i].FollowersCount) : null,
                        ViewerInfluencedTerritories = local != null && i < local.Length ? SocietyRead.Count(local[i].InfluencedTerritoriesCount) : null,
                        ViewerHolySites = ri.HolySiteCountPerMajorEmpireIndex != null && me.EmpireIndex >= 0 &&
                            me.EmpireIndex < ri.HolySiteCountPerMajorEmpireIndex.Length
                            ? SocietyRead.Count(ri.HolySiteCountPerMajorEmpireIndex[me.EmpireIndex]) : null,
                        FollowersCount = SocietyRead.Count(ri.FollowerCount),
                        HolySitesCount = SocietyRead.Count(ri.HolySiteCount),
                        Tier = ri.CurrentTierIndex,
                        CanConvertTo = me.CanChangeStateReligionPerReligion != null &&
                                       i < me.CanChangeStateReligionPerReligion.Length ? (bool?)conversion : null,
                        ConvertFailureFlags = convertFail,
                        AdoptedTenetNames = adoptedNames,
                        // v0.6.5 (P1-3 / SRC-031): public religion-wide aggregates (identical for the four empires,
                        // sourced from L1 ReligionInfo: DioceseCount / InfluencedTerritoryCount / NumberOfEmpires).
                        InfluencedTerritoryCount = SocietyRead.Count(ri.InfluencedTerritoryCount),
                        DioceseCount = SocietyRead.Count(ri.DioceseCount),
                        NumberOfEmpires = SocietyRead.Count(ri.NumberOfEmpires)
                    });
                }
            }

            if (relSnap.TenetInfo.Data != null && relSnap.TenetInfo.Length > 0)
            {
                for (int i = 0; i < Math.Min(relSnap.TenetInfo.Length, relSnap.TenetInfo.Data.Length); i++)
                {
                    var ti = relSnap.TenetInfo[i];
                    if (StaticString.IsNullOrEmpty(ti.TenetDefinitionName)) continue;
                    int ownerRel = ti.LockedByReligion;
                    // FillLocalReligionCanChooseNextTenetFailureFlags tests
                    // LockedByReligion > 0. Index zero is not a selection lock.
                    // Do not supply a public identity for a private lock.
                    // Another religion using a shared tenet never blocks this player's choice.
                    var tenetDto = new TenetDto
                    {
                        DefinitionName = ti.TenetDefinitionName.ToString(),
                        LocalizedName = LocalizationResolver.Localize(ti.TenetDefinitionName),
                        TierIndex = ti.TierIndex,
                        OwnerReligionIndex = ownerRel>0 && rel.KnownReligions.Exists(r => r.ReligionIndex == ownerRel) ? (int?)ownerRel : null,
                        IsAvailable = ownerRel <= 0
                    };
                    ReligionTenetFacts.FillTenetFacts(tenetDto, me, relSnap, i);
                    rel.Tenets.Add(tenetDto);
                }
                if (NativeDescriptorEffectFormatter.IsTenetDatabaseReady())
                    rel.TenetsEffectsPopulatedByBridge = true;
            }

            if (relSnap.ReligionBeliefInfo.Data != null && worldSnap.Territories != null)
            {
                int len = Math.Min(Math.Min(relSnap.ReligionBeliefInfo.Length, relSnap.ReligionBeliefInfo.Data.Length), worldSnap.Territories.Length);
                for (int t = 0; t < len; t++)
                {
                    var terr = worldSnap.Territories[t];
                    if (terr == null || gameSnap.ComputeTerritoryExploredPercentage(terr, me.EmpireBits) <= 0f)
                        continue;
                    var rb = relSnap.ReligionBeliefInfo[t];
                    bool own = view.Settlements.Exists(s => s.MainTerritoryIndex == t ||
                        (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(t)));
                    bool knownContender = own && rb.ContestantBeliefIndex >= 0 &&
                        rel.KnownReligions.Exists(r => r.ReligionIndex == rb.ContestantBeliefIndex);
                    rel.TerritoryReligiousSpheres.Add(new TerritoryBeliefDto
                    {
                        TerritoryIndex = t,
                        DominantIndex = rel.KnownReligions.Exists(r => r.ReligionIndex == rb.InfluencerBeliefIndex)
                            ? rb.InfluencerBeliefIndex : -1,
                        ConversionDurationTurns = own ? NativeValue.FiniteTurns(rb.NumberOfTurnForConversion) : null,
                        TurnsBeforeConversion = own ? NativeValue.FiniteTurns(rb.NumberOfTurnBeforeConversion) : null,
                        ContestantBeliefIndex = knownContender ? rb.ContestantBeliefIndex : -1
                    });
                }
            }
        }


        // The player window indexes Definition.Choices. AI.ChoicesData omits disabled
        // choices and is not populated when this seat has no active AI brain.
        internal static bool PlayerNarrativeMenu(NarrativeEventInfo info,int slot,int viewer,
            NarrativeEventDefinition definition) =>
            ReadNarrativeMenu(info,slot,viewer,definition)==true;

        // Civic unlocks have a distinct window with no choice grid. A missing
        // category or damaged player menu is an incomplete observation instead.
        private static bool? ReadNarrativeMenu(NarrativeEventInfo info,int slot,int viewer,
            NarrativeEventDefinition definition)
        {
            if (viewer<0 || info.EmpireIndex!=viewer || info.PoolAllocationIndex!=slot || slot<0 ||
                info.Choice!=-1 || info.SimulationEntityGUID==0 || definition==null ||
                StaticString.IsNullOrEmpty(info.NarrativeEventDefinitionName) ||
                definition.Name!=info.NarrativeEventDefinitionName)return null;
            var category=definition.Category.ElementName;
            if (StaticString.IsNullOrEmpty(category))return null;
            if (category==NarrativeEventCategoryDefinition.CivicsCategoryName)return false;
            var categories=Amplitude.Framework.Databases.GetDatabase<NarrativeEventCategoryDefinition>(false);
            if (categories==null || !categories.TryGetValue(category,out var row) || row==null)return null;
            if (row.NoUI)return false;
            if (definition.Choices==null || definition.Choices.Length==0 ||
                definition.Choices.Length>sizeof(ushort)*8)return null;
            return true;
        }

        private static void ExtractDomain12Events(EmpireCompleteHumanView view, AIEmpire me, Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Dictionary<int,CompetitiveDeedDto> deedNotices,
            Dictionary<TurnNotificationDto,PendingBattleSlotNotice> pendingBattleNotices = null)
        {
            var ev = view.EventsAndNotifications;
            ev.NarrativeListComplete=false;

            if (gameSnap!=null)TurnNotificationExtractor.PopulateNotifications(view,me.EmpireIndex,gameSnap.Turn,deedNotices,pendingBattleNotices);

            var neSnap = AISnapshots.NarrativeEvents;
            var scope=SnapshotSyncHook.ObservedScope;
            if (neSnap==null || scope==null || !scope.Matches(view.Meta.GameId) ||
                me.EmpireIndex!=view.Meta.EmpireIndex || gameSnap?.Turn!=view.Meta.Turn)return;
            // SynchronizeData copies the owner and choice before the brain check.
            // The AI-only bit cannot invalidate a real pending menu or establish
            // absence when the underlying list is incomplete.
            bool reported=neSnap.AnyPendingChoice(me.EmpireIndex);
            var pool=neSnap.NarrativeEventInfo;
            bool complete=pool.Length>=0 && pool.Length<=(pool.Data?.Length??0);
            var ids=new HashSet<ulong>();

            if (neSnap.NarrativeEventInfo.Data != null && neSnap.NarrativeEventInfo.Length > 0)
            {
                for (int i = 0; i < Math.Min(neSnap.NarrativeEventInfo.Length,neSnap.NarrativeEventInfo.Data.Length); i++)
                {
                    var info = neSnap.NarrativeEventInfo[i];
                    if (info.PoolAllocationIndex < 0 || info.EmpireIndex != me.EmpireIndex || info.Choice != -1) continue;
                    if (!ids.Add(info.SimulationEntityGUID))
                    {
                        ev.PendingNarrativeEvents.RemoveAll(x=>x.EventGuid==info.SimulationEntityGUID);
                        complete=false;
                        continue;
                    }
                    var menu=neSnap.DataPerInfo==null || i>=neSnap.DataPerInfo.Length ? (bool?)null :
                        ReadNarrativeMenu(info,i,me.EmpireIndex,neSnap.DataPerInfo[i].Definition);
                    if (menu==false)continue;
                    if (!menu.HasValue || info.TurnWhenLastTriggered<0 || info.TurnWhenLastTriggered>view.Meta.Turn)
                    {
                        complete=false;
                        continue;
                    }
                    ulong target=info.GeoLocalization;
                    bool ownedTarget=NarrativeScope.OwnTarget(view,target);
                    var position=info.WorldPosition;
                    bool unanchored=target==0 && !position.IsWorldPositionValid();
                    bool site=ownedTarget && position.IsWorldPositionValid() &&
                        NarrativeScope.Visible(view,position.Column,position.Row) &&
                        gameSnap.IsPositionVisibleFor(position.ToTileIndex(),me.EmpireIndex);
                    var neDto = new NarrativeEventDto
                    {
                        EventGuid = info.SimulationEntityGUID,
                        DefinitionName = info.NarrativeEventDefinitionName.ToString(),
                        TriggerTurn = info.TurnWhenLastTriggered,
                        ViewerEmpireIndex = info.EmpireIndex,
                        ObservedAtTurn = gameSnap.Turn,
                        ObservedLoadId = scope.LoadId,
                        TargetEntityGuid = ownedTarget ? (ulong?)target : null,
                        TargetColumn = site ? (int?)position.Column : null,
                        TargetRow = site ? (int?)position.Row : null
                    };

                    {
                        var ed = neSnap.DataPerInfo[i];
                        bool allowLocArgs = unanchored || ownedTarget || LiveSafeNarrativeLocalizationTarget(view, me, target);
                        string[] locArgs = allowLocArgs ? SandboxAccess.TryGetNarrativeEventLocalizationArgs(info,me.EmpireIndex,ed.Definition) : null;
                        // An event location identifies its anchor only. It does not
                        // specify the meaning or value of a localization parameter.
                        if (locArgs != null && locArgs.Length > 0)
                        {
                            for (int a = 0; a < locArgs.Length; a++)
                                neDto.LocalizationArgs.Add(locArgs[a]);
                        }
                        string rawTitle = !string.IsNullOrEmpty(ed.LocalizedTitle)
                            ? ed.LocalizedTitle
                            : (ed.Definition != null ? LocalizationResolver.LocalizeKey(ed.Definition.Title, info.NarrativeEventDefinitionName.ToString()) : info.NarrativeEventDefinitionName.ToString());
                        string rawDesc = ed.Definition != null
                            ? LocalizationResolver.LocalizeKey(ed.Definition.Description, string.Empty)
                            : string.Empty;
                        neDto.Title = FormatNarrativePlaceholders(rawTitle, locArgs);
                        neDto.Description = FormatNarrativePlaceholders(rawDesc, locArgs);

                        var choices=ed.Definition.Choices;
                        for (short c=0;c<choices.Length;c++)
                        {
                            var flags=info.GetFailureFlags(c);
                            if ((flags & Amplitude.Mercury.Data.Simulation.FailureFlags.Discard)!=0) continue;
                            var ch=choices[c];
                            if (ch==null) { complete=false;continue; }
                            var choiceDto=new NarrativeChoiceDto
                            {
                                ChoiceIndex=c,
                                Title=FormatNarrativePlaceholders(LocalizationResolver.LocalizeKey(ch.Title,string.Empty),locArgs),
                                Description=FormatNarrativePlaceholders(LocalizationResolver.LocalizeKey(ch.Description,string.Empty),locArgs),
                                IsAvailable=flags==Amplitude.Mercury.Data.Simulation.FailureFlags.None,
                                FailureFlags=flags.ToString()
                            };
                            PopulateNarrativeChoiceEffects(ch,choiceDto);
                            neDto.Choices.Add(choiceDto);
                        }
                    }

                    if (neDto.Choices.Count==0)complete=false;
                    ev.PendingNarrativeEvents.Add(neDto);
                }
            }
            if (!ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) || !scope.Matches(view.Meta.GameId) ||
                !ReferenceEquals(neSnap,AISnapshots.NarrativeEvents) || !ReferenceEquals(gameSnap,AISnapshots.Game) ||
                gameSnap.Turn!=view.Meta.Turn || pool.Frame!=neSnap.NarrativeEventInfo.Frame ||
                !ReferenceEquals(pool.Data,neSnap.NarrativeEventInfo.Data) || pool.Length!=neSnap.NarrativeEventInfo.Length)
            {
                ev.PendingNarrativeEvents.Clear();
                return;
            }
            ev.NarrativeListComplete=complete;
            ev.HasPendingNarrativeChoice=NarrativeScope.Pending(ev,reported);
        }

        private static void PopulateNarrativeChoiceEffects(NarrativeEventChoice def, NarrativeChoiceDto dto)
        {
            if (def == null || def.NarrativeEventEffects == null || def.NarrativeEventEffects.Length == 0)
                return;

            // The current contract transports each public effect once. The
            // client localizes it, while recordings retain their older text.
            foreach (var entry in def.NarrativeEventEffects)
            {
                var row=PublicEffect(entry?.SimulationEventEffect);
                if (row!=null)dto.Effects.Add(row);
            }
        }

        private static void AppendArmySlotFromDescriptor(
            Amplitude.Framework.IDatabase<Amplitude.Framework.Simulation.Description.Descriptor> db,
            StaticString descriptorName,
            TechnologyNodeDto node)
        {
            if (db == null || node == null || StaticString.IsNullOrEmpty(descriptorName)) return;
            try
            {
                if (!db.TryGetValue(descriptorName, out var desc) || desc == null || desc.Effects == null) return;
                for (int e = 0; e < desc.Effects.Length; e++)
                {
                    var propEffects = desc.Effects[e].PropertyEffects;
                    if (propEffects == null) continue;
                    for (int pe = 0; pe < propEffects.Length; pe++)
                    {
                        var prop = propEffects[pe];
                        if (prop == null || string.IsNullOrEmpty(prop.TargetProperty)) continue;
                        if (!string.Equals(prop.TargetProperty, "ArmyMaximumSize", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(prop.TargetProperty, "ArmyMaxSize", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string deltaSuffix = string.Empty;
                        if (prop.ConstantStack != null && prop.ConstantStack.Length == 1)
                        {
                            decimal? exact = NativeValue.Exact(prop.ConstantStack[0]);
                            if (exact.HasValue)
                                deltaSuffix = " (" + exact.Value.ToString("+0.############################;-0.############################;0",
                                    System.Globalization.CultureInfo.InvariantCulture) + " " + prop.TargetProperty + ")";
                        }
                        string slotEntry = descriptorName.ToString() + deltaSuffix;
                        if (!node.UnlockedArmySlots.Contains(slotEntry))
                            node.UnlockedArmySlots.Add(slotEntry);
                    }
                }
            }
            catch (Exception) { SocietyRead.Unavailable(); }
        }

        private static string FormatOsmosisDetails(CulturalOsmosisEventInfo osm)
        {
            var parts = new List<string>(4);
            if (!StaticString.IsNullOrEmpty(osm.ItemName))
                parts.Add("Item=" + osm.ItemName.ToString());
            if (!StaticString.IsNullOrEmpty(osm.CivicChoiceName))
                parts.Add("Choice=" + osm.CivicChoiceName.ToString());
            if (!StaticString.IsNullOrEmpty(osm.OsmosisEffectsDefinitionName))
                parts.Add("Effects=" + osm.OsmosisEffectsDefinitionName.ToString());
            parts.Add(osm.SpyingOsmosis ? "Origin=SpyingOsmosis" : "Origin=Organic");
            return string.Join(", ", parts);
        }

        private static readonly System.Text.RegularExpressions.Regex UnresolvedNarrativePlaceholderRegex =
            new System.Text.RegularExpressions.Regex(@"\{\d+\}", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static NarrativeEffectDto PublicEffect(Amplitude.Mercury.Data.Simulation.SimulationEventEffect eff)
        {
            if (eff==null || eff.Hidden || !ActiveContent(eff.DlcPrerequisite))return null;
            // One row for every visible effect. Never walk targets, arbitrary fields, variables,
            // random branches or linked future events to fill in a missing description.
            var row=new NarrativeEffectDto {Kind=eff.GetType().Name};
            void Name(StaticString id)
            {
                if (!StaticString.IsNullOrEmpty(id))row.DefinitionNames.Add(id.ToString());
            }
            try
            {
                if (!string.IsNullOrEmpty(eff.SimulationEffectDescriptionOverride))
                {
                    string loc = LocalizationResolver.LocalizeKey(eff.SimulationEffectDescriptionOverride, string.Empty);
                    if (!string.IsNullOrEmpty(loc) && !UnresolvedNarrativePlaceholderRegex.IsMatch(loc))
                        row.LocalizedDescription = loc;
                }
                var type=eff.GetType();
                if (type.GetField("AmountRpn")?.GetValue(eff) is SimulationEventEffectRpn formula &&
                    !StaticString.IsNullOrEmpty(formula.RpnDefinition.ElementName))
                    row.AmountRpnDefinition=formula.RpnDefinition.ElementName.ToString();
                else
                {
                    object literal=type.GetField("Amount")?.GetValue(eff);
                    if (literal is int integer)row.Amount=integer;
                    if (literal is FixedPoint fixedAmount)row.Amount=NativeValue.Exact(fixedAmount);
                }
                if (type.GetField("Duration")?.GetValue(eff) is int duration)row.Duration=duration;
                switch (eff)
                {
                    case SimulationEventEffect_ModifyIdeologicalAxis axis:
                        Name(axis.IdeologicalAxisReference.ElementName);
                        row.LocalizedAxis=LocalizationResolver.Localize(axis.IdeologicalAxisReference.ElementName);
                        row.Amount=axis.Delta;break;
                    case SimulationEventEffect_ApplyStatus st:
                        Name(st.StatusDefinition.ElementName);
                        row.Duration=st.Duration;
                        if (!string.IsNullOrWhiteSpace(st.TargetID)) row.TargetScope = st.TargetID.Trim();
                        NarrativeStatusReading.Bind(row,st);
                        break;
                    case SimulationEventEffect_AddSettlementEventStatus city:
                        Name(city.StatusToApply.ElementName);
                        row.Duration=city.Duration;
                        if (!string.IsNullOrWhiteSpace(city.TargetID)) row.TargetScope = city.TargetID.Trim();
                        AppendScopeTag(row, "Event=" + city.SettlementEvent.ToString());
                        NarrativeStatusReading.Bind(row,city);
                        break;
                    case SimulationEventEffect_ApplyDescriptor descriptor:
                        Name(descriptor.Descriptor.ElementName);
                        NativeDescriptorEffectFormatter.PopulateNarrativeDescriptorEffects(row, descriptor.Descriptor.ElementName);
                        break;
                    case SimulationEventEffect_AddEmpirePermanentFactionTrait trait:
                        Name(trait.FactionTrait.ElementName);
                        NativeDescriptorEffectFormatter.PopulateNarrativeFactionTraitEffects(row, trait.FactionTrait.ElementName, ActiveContent);
                        break;
                    case SimulationEventEffect_SpawnArmy army:
                        if (army.UnitDefinitions!=null)foreach (var unit in army.UnitDefinitions)Name(unit.ElementName);
                        break;
                    case SimulationEventEffect_AddStatusOnSettlementCreation created:
                        Name(created.StatusDefinition.ElementName);
                        NativeDescriptorEffectFormatter.PopulateNarrativeStatusEffectsByKey(row, created.StatusDefinition.ElementName);
                        break;
                    case SimulationEventEffect_UnlockConstructible unlocked:
                        if (unlocked.ConstructibleReferences!=null)foreach (var item in unlocked.ConstructibleReferences)Name(item.ElementName);
                        break;
                    case SimulationEventEffect_UnlockCivics civic:Name(civic.CivicReference.ElementName);break;
                    case SimulationEventEffect_UnlockTechnology tech:Name(tech.TechnologyReference.ElementName);break;
                    case SimulationEventEffect_ProhibitAction prohibit:row.DefinitionNames.Add(prohibit.ActionType.ToString());break;
                    case SimulationEventEffect_UnlockAction action:row.DefinitionNames.Add(action.ActionType.ToString());break;
                    case SimulationEventEffect_AddOrRemovePopulation pop:row.Amount=pop.Population;break;
                    case SimulationEventEffect_AddOrRemovePublicOrder order:row.Amount=order.PublicOrderDelta;break;
                    case SimulationEventEffect_AddSynergyToAllSettlements synergy:Name(synergy.SynergyReference.ElementName);break;
                    case SimulationEventEffect_ApplyCostModifier modifier:Name(modifier.CostModifierReference.ElementName);break;
                    case SimulationEventEffect_ApplyExperienceModifier xp:Name(xp.ExperienceModifierReference.ElementName);break;
                    case SimulationEventEffect_AddEmpireBattleAbility ability:
                        Name(ability.BattleAbilityDefinition.ElementName);
                        if (!StaticString.IsNullOrEmpty(ability.UnitFamilyDefinitionFilter.ElementName))
                            AppendScopeTag(row, "Family=" + ability.UnitFamilyDefinitionFilter.ElementName.ToString());
                        if (!StaticString.IsNullOrEmpty(ability.UnitClassFilter.ElementName))
                            AppendScopeTag(row, "Class=" + ability.UnitClassFilter.ElementName.ToString());
                        if (!StaticString.IsNullOrEmpty(ability.UnitSpecialtyFilter.ElementName))
                            AppendScopeTag(row, "Specialty=" + ability.UnitSpecialtyFilter.ElementName.ToString());
                        break;
                    case SimulationEventEffect_AddEmpireExoticDiplomaticAbility dip:row.DefinitionNames.Add(dip.DiplomaticAbilities.ToString());break;
                    default:
                        PopulateExtendedPublicEffect(eff, row, Name);
                        break;
                }
            }
            catch (Exception) { SocietyRead.Unavailable(); }
            return row;
        }

        private static string FormatNarrativePlaceholders(string text, string[] locArgs)
        {
            if (string.IsNullOrEmpty(text) || locArgs == null || locArgs.Length == 0 || text.IndexOf('{') < 0)
                return text;
            string result = text;
            for (int i = 0; i < locArgs.Length; i++)
            {
                string val = locArgs[i];
                if (string.IsNullOrEmpty(val)) continue;
                if (val.StartsWith("%", StringComparison.Ordinal))
                {
                    string loc = LocalizationResolver.LocalizeKey(val, val);
                    if (!string.IsNullOrEmpty(loc)) val = loc;
                }
                result = result.Replace("{" + i + "}", val);
            }
            return result;
        }

    }
}
