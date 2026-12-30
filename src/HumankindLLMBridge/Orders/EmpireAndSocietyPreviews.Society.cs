using System;
using System.Collections.Generic;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using DataFailureFlags = Amplitude.Mercury.Data.Simulation.FailureFlags;
using DataNarrativeEventChoice = Amplitude.Mercury.Data.Simulation.NarrativeEventChoice;
using SimulationEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {

        private static bool LiveFindPendingNarrativeEvent(
            int viewer, ulong eventGuid, int turn, string loadId, out NarrativeEventDefinition definition)
        {
            definition = null;
            if (eventGuid == 0UL || !LiveInScope(viewer, turn, loadId, out _))
                return false;
            var snap = AISnapshots.NarrativeEvents;
            if (snap == null || snap.NarrativeEventInfo.Data == null || snap.DataPerInfo == null ||
                snap.NarrativeEventInfo.Length < 0 ||
                snap.NarrativeEventInfo.Length > snap.NarrativeEventInfo.Data.Length ||
                snap.NarrativeEventInfo.Length > snap.DataPerInfo.Length)
                return false;
            int matched = 0;
            for (int i = 0; i < snap.NarrativeEventInfo.Length; i++)
            {
                var info = snap.NarrativeEventInfo[i];
                if (info.PoolAllocationIndex != i || info.EmpireIndex != viewer ||
                    info.Choice != -1 || info.SimulationEntityGUID != eventGuid)
                    continue;
                var def = snap.DataPerInfo[i].Definition;
                if (!CompleteHumanStateExtractor.PlayerNarrativeMenu(info, i, viewer, def))
                    continue;
                definition = def;
                matched++;
            }
            return matched == 1 && definition != null;
        }

        // PreviewIdeologicalAxis consumes all ModifyIdeologicalAxis entries,
        // even those filtered by Synchronize_NarrativeEvent. Do not run it
        // if the displayed list cannot prove every axis input, including a
        // second entry on an otherwise visible axis.
        private static bool PublicStoryRuler(DataNarrativeEventChoice definition,NarrativeChoiceDetailDto visible)
        {
            if (!NarrativePreviewScope.HasTooltip(visible) || definition?.NarrativeEventEffects==null)return false;
            int next=0;
            foreach (var item in definition.NarrativeEventEffects)
            {
                var axis=item?.SimulationEventEffect as SimulationEventEffect_ModifyIdeologicalAxis;
                if (axis==null)continue;
                if (axis.Hidden || StaticString.IsNullOrEmpty(axis.IdeologicalAxisReference.ElementName))return false;
                while(next<visible.Effects.Count && visible.Effects[next].EffectType!=NarrativePreviewScope.AxisEffect)next++;
                if (next==visible.Effects.Count || visible.Effects[next].AxisName!=axis.IdeologicalAxisReference.ElementName.ToString() ||
                    visible.Effects[next].AxisDelta!=axis.Delta)return false;
                next++;
            }
            for (;next<visible.Effects.Count;next++)
                if (visible.Effects[next].EffectType==NarrativePreviewScope.AxisEffect)return false;
            return true;
        }

        private static NativeEmpireQueryResponse InspectNarrativeEvent(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong eventGuid = q.NarrativeEventGuid.Value;
            NarrativeEventDefinition eventDef = null;
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveFindPendingNarrativeEvent(viewer, eventGuid, q.Turn, q.LoadId, out eventDef), out bool evBusy, q.LoadId) ||
                eventDef == null)
            {
                return FailEmpirePreview(q, evBusy ? "DispatchUnavailable" : "OutOfScope");
            }
            if (q.ChoiceIndex.HasValue &&
                (eventDef.Choices == null || q.ChoiceIndex.Value >= eventDef.Choices.Length ||
                 eventDef.Choices[q.ChoiceIndex.Value] == null))
            {
                return FailEmpirePreview(q, "OutOfScope");
            }

            var story=before.EventsAndNotifications.PendingNarrativeEvents.Find(x=>x.EventGuid==eventGuid);
            if (story==null || eventDef.Name.ToString()!=story.DefinitionName)return FailEmpirePreview(q,"Stale");
            bool Current() => CityRead.Locked(() =>
                LiveFindPendingNarrativeEvent(viewer,eventGuid,q.Turn,q.LoadId,out var live) && ReferenceEquals(live,eventDef));

            var detailReq = new RequestNarrativeEventDetails
            {
                NarrativeEventGUID = eventGuid
            };
            if (!ReadWithTransientRetry(detailReq, q.Turn, q.LoadId, Current, out string detailStatus))
                return FailEmpirePreview(q, detailStatus);

            var payload = new NarrativeEventDetailsPreviewDto
            {
                NarrativeEventGuid = eventGuid
            };

            var localized=detailReq.LocalizedStringParameters;
            if (localized!=null)
                payload.LocalizedParams=EmpirePreviewChecks.NarrativeParameters(before,q,
                    eventDef.Name.ToString(),localized.Length,i=>localized[i].StringValue);

            if (detailReq.NarrativeEventChoices == null ||
                detailReq.NarrativeEventChoices.Length == 0 ||
                detailReq.NarrativeEventChoices.Length != eventDef.Choices.Length ||
                (q.ChoiceIndex.HasValue && q.ChoiceIndex.Value >= detailReq.NarrativeEventChoices.Length))
            {
                return FailEmpirePreview(q, "Stale");
            }

            {
                int start = q.ChoiceIndex.HasValue ? q.ChoiceIndex.Value : 0;
                int end = q.ChoiceIndex.HasValue
                    ? Math.Min(q.ChoiceIndex.Value + 1, detailReq.NarrativeEventChoices.Length)
                    : detailReq.NarrativeEventChoices.Length;

                for (int c = start; c < end; c++)
                {
                    var nativeChoice = detailReq.NarrativeEventChoices[c];
                    if ((nativeChoice.FailureFlags & DataFailureFlags.Discard) != 0)
                    {
                        if (q.ChoiceIndex.HasValue) return FailEmpirePreview(q, "OutOfScope");
                        continue;
                    }

                    bool isDisabled = (nativeChoice.FailureFlags & DataFailureFlags.Disable) != 0;
                    string lockFailure = isDisabled && !string.IsNullOrWhiteSpace(nativeChoice.Failure)
                        ? LocalizationResolver.LocalizeKey(nativeChoice.Failure, nativeChoice.Failure)
                        : null;
                    if (string.IsNullOrWhiteSpace(lockFailure))
                        lockFailure = null;
                    var choiceDto = new NarrativeChoiceDetailDto
                    {
                        ChoiceIndex = c,
                        FailureFlags = NativeFlags.Describe(nativeChoice.FailureFlags),
                        Failure = lockFailure
                    };

                    var menu=story.Choices.Find(x=>x.ChoiceIndex==c);
                    if (menu==null || nativeChoice.EffectInfo==null || nativeChoice.EffectInfo.Length<0 ||
                        nativeChoice.EffectInfo.Length>(nativeChoice.EffectInfo.Data?.Length??0))
                        return FailEmpirePreview(q,"Stale");
                    if (nativeChoice.EffectInfo.Length > 0)
                    {
                        int effCount = nativeChoice.EffectInfo.Length;
                        for (int e = 0; e < effCount; e++)
                        {
                            var eff = nativeChoice.EffectInfo.Data[e];
                            string axisName = StaticStringOrNull(eff.IdeologicalAxisDefinitionName);
                            choiceDto.Effects.Add(new NarrativeChoiceEffectDetailDto
                            {
                                EffectType = eff.SimulationEventEffectDefinitionType?.Name,
                                StatusName = StaticStringOrNull(eff.StatusName),
                                StatusDuration = eff.StatusDuration>=0 && eff.StatusDuration!=StatusDefinition.Forever
                                    ? (int?)eff.StatusDuration : null,
                                StatusDurationIsPermanent = eff.StatusDuration>=0
                                    ? (bool?)(eff.StatusDuration==StatusDefinition.Forever) : null,
                                EntityType = eff.EntityType != SimulationEventEffectInfo.EntityTypes.None
                                    ? NativeFlags.Describe(eff.EntityType)
                                    : null,
                                EntityName = StaticStringOrNull(eff.EntityName),
                                Action = eff.Action != ActionType.Count
                                    ? NativeFlags.Describe(eff.Action)
                                    : null,
                                ExoticDiplomaticAbility = eff.ExoticDiplomaticAbility != ExoticDiplomaticAbility.None
                                    ? NativeFlags.Describe(eff.ExoticDiplomaticAbility)
                                    : null,
                                AxisName = axisName,
                                AxisDelta = axisName != null || eff.IdeologicalAxisDelta != 0
                                    ? (int?)eff.IdeologicalAxisDelta
                                    : null,
                                CivicName = StaticStringOrNull(eff.CivicName),
                                CivicChoiceName = StaticStringOrNull(eff.CivicChoiceName),
                                Localization = eff.Localization
                            });
                        }
                    }

                    DataNarrativeEventChoice choiceDef = eventDef.Choices != null && c < eventDef.Choices.Length
                        ? eventDef.Choices[c]
                        : null;
                    if (!NarrativePreviewScope.SameEffects(menu,choiceDto))return FailEmpirePreview(q,"Stale");
                    if (PublicStoryRuler(choiceDef,choiceDto))
                    {
                        WorkingEffectEvaluation lostWork = null;
                        WorkingCostModifiersEvaluation lostCostWork = null;
                        WorkingEffectEvaluation newWork = null;
                        WorkingCostModifiersEvaluation newCostWork = null;
                        bool allocated = false;
                        if (!MainThreadWork.TryRun(() =>
                        {
                            lostWork = new WorkingEffectEvaluation();
                            lostCostWork = new WorkingCostModifiersEvaluation();
                            newWork = new WorkingEffectEvaluation();
                            newCostWork = new WorkingCostModifiersEvaluation();
                            allocated = true;
                        }, MainThreadWork.DefaultTimeoutMs, out _) || !allocated)
                        {
                            return FailEmpirePreview(q, "DispatchUnavailable");
                        }

                        var ideoReq = new RequestNarrativeEventChoiceIdeologyEffects
                        {
                            MajorEmpireIndex = viewer,
                            NarrativeEventChoice = choiceDef,
                            LostEffectOutput = lostWork,
                            LostCostModifierOutput = lostCostWork,
                            NewEffectOutput = newWork,
                            NewCostModifierOutput = newCostWork
                        };
                        if (!ReadWithTransientRetry(ideoReq, q.Turn, q.LoadId, Current, out string ideoStatus))
                            return FailEmpirePreview(q, ideoStatus);

                        List<string> lostEffects = null;
                        List<string> newEffects = null;
                        List<string> lostCosts = null;
                        List<string> newCosts = null;
                        bool filled = PreviewLockRetry.TryMainThreadLocked(() =>
                        {
                            if (!LiveFindPendingNarrativeEvent(viewer,eventGuid,q.Turn,q.LoadId,out var live) ||
                                !ReferenceEquals(live,eventDef) || !PublicStoryRuler(choiceDef,choiceDto))return false;
                            var lostEval = new EffectEvaluation();
                            var newEval = new EffectEvaluation();
                            var lostCostCol = new LocalizedCostModifierLineCollection();
                            var newCostCol = new LocalizedCostModifierLineCollection();
                            lostWork.FillOutputEvaluation(ref lostEval);
                            newWork.FillOutputEvaluation(ref newEval);
                            lostCostWork.FillOutput(ref lostCostCol);
                            newCostWork.FillOutput(ref newCostCol);
                            lostEffects = ExtractEffectEvaluationLines(lostEval);
                            newEffects = ExtractEffectEvaluationLines(newEval);
                            lostCosts = ExtractCostModifierLines(lostCostCol);
                            newCosts = ExtractCostModifierLines(newCostCol);
                            return true;
                        }, out bool fillBusy, out bool fillDispatchBusy, q.LoadId);
                        if (!filled)
                        {
                            return FailEmpirePreview(q, (fillBusy || fillDispatchBusy) ? "DispatchUnavailable" : "Stale");
                        }

                        if (ideoReq.CurrentAxisInfos==null || ideoReq.PreviewAxisInfos==null ||
                            ideoReq.CurrentAxisInfos.Length!=ideoReq.PreviewAxisInfos.Length)
                            return FailEmpirePreview(q,"Stale");
                        // RefreshWithPreview highlights only values that changed.
                        // It otherwise renders the same ruler as the current view.
                        var seen=new HashSet<string>(StringComparer.Ordinal);
                        for (int a=0;a<ideoReq.CurrentAxisInfos.Length;a++)
                        {
                            var cur=ideoReq.CurrentAxisInfos[a];
                            var pre=ideoReq.PreviewAxisInfos[a];
                            string axisName=StaticStringOrNull(cur.AxisName);
                            if (string.IsNullOrWhiteSpace(axisName) || !seen.Add(axisName) ||
                                axisName!=StaticStringOrNull(pre.AxisName))return FailEmpirePreview(q,"Stale");
                            if (cur.Value==pre.Value)
                            {
                                if (cur.SectionIndex!=pre.SectionIndex || cur.OrientationName!=pre.OrientationName)
                                    return FailEmpirePreview(q,"Stale");
                                continue;
                            }
                            choiceDto.IdeologyShifts.Add(new NarrativeIdeologyShiftDto
                            {
                                AxisName=axisName,CurrentOrientation=StaticStringOrNull(cur.OrientationName),
                                CurrentSection=cur.SectionIndex,CurrentValue=cur.Value,
                                PreviewOrientation=StaticStringOrNull(pre.OrientationName),
                                PreviewSection=pre.SectionIndex,PreviewValue=pre.Value
                            });
                        }
                        choiceDto.LostEffectLines=lostEffects;
                        choiceDto.NewEffectLines=newEffects;
                        choiceDto.LostCostModifierLines=lostCosts;
                        choiceDto.NewCostModifierLines=newCosts;
                        if (!NarrativePreviewScope.Allowed(before,menu,choiceDto))return FailEmpirePreview(q,"Stale");
                    }

                    payload.Choices.Add(choiceDto);
                }
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                NarrativeEvent = payload
            });
        }

        // =========================================================================
        // 6. cultural_osmosis -> RequestCulturalOsmosisSaleItem
        // =========================================================================
        private static bool LiveFindOsmosisEvent(
            int viewer, int turn, string loadId, string osmosisEventId, out CulturalOsmosisEventInfo matched)
        {
            matched = default(CulturalOsmosisEventInfo);
            if (string.IsNullOrEmpty(osmosisEventId) || !LiveInScope(viewer, turn, loadId, out _))
                return false;
            var game = AISnapshots.Game;
            var snap = AISnapshots.Culture;
            if (game?.MajorEmpires == null || snap == null || snap.CulturalOsmosisEventInfo.Data == null ||
                snap.CulturalOsmosisEventInfo.Length < 0 ||
                snap.CulturalOsmosisEventInfo.Length > snap.CulturalOsmosisEventInfo.Data.Length)
                return false;
            int matches = 0;
            for (int i = 0; i < snap.CulturalOsmosisEventInfo.Length; i++)
            {
                var osm = snap.CulturalOsmosisEventInfo[i];
                if (osm.PoolAllocationIndex != i || osm.ReceivingEmpireIndex != viewer ||
                    osm.ProposingEmpireIndex < 0 || osm.ProposingEmpireIndex == viewer ||
                    osm.ProposingEmpireIndex >= game.MajorEmpires.Length ||
                    StaticString.IsNullOrEmpty(osm.ItemName))
                    continue;
                string id=SandboxOrderDiagnostics.PopupToken(viewer,turn,osm);
                if (id != osmosisEventId) continue;
                matched = osm;
                matches++;
            }
            return matches == 1 &&
                   (matched.EventType == CulturalOsmosisEventInfo.Type.TechnologyForSale ||
                    matched.EventType == CulturalOsmosisEventInfo.Type.CivicsShakedown);
        }

        private static NativeEmpireQueryResponse InspectCulturalOsmosis(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            CulturalOsmosisEventInfo matched = default(CulturalOsmosisEventInfo);
            if (!PreviewLockRetry.TryWorkerLocked(() => LiveFindOsmosisEvent(viewer, q.Turn, q.LoadId, q.OsmosisEventId, out matched), out bool osmBusy, q.LoadId))
                return FailEmpirePreview(q, osmBusy ? "DispatchUnavailable" : "OutOfScope");

            OsmosisEffectsDefinition effectsDef = null;
            if (!StaticString.IsNullOrEmpty(matched.OsmosisEffectsDefinitionName))
            {
                bool lookedUp = false;
                if (!MainThreadWork.TryRun(() =>
                {
                    var db = Databases.GetDatabase<OsmosisEffectsDefinition>(false);
                    if (db != null && db.TryGetValue(matched.OsmosisEffectsDefinitionName, out var found))
                        effectsDef = found;
                    lookedUp = true;
                }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
                {
                    return FailEmpirePreview(q, "DispatchUnavailable");
                }
            }

            var req = new RequestCulturalOsmosisSaleItem
            {
                ReceivingEmpireIndex = viewer,
                ProposingEmpireIndex = matched.ProposingEmpireIndex,
                SettlementGuid = matched.SettlementSimulationEntityGUID,
                EventType = matched.EventType,
                ItemName = matched.ItemName,
                ChoiceName = matched.CivicChoiceName,
                OsmosisEffectsDefinition = effectsDef
            };

            bool Current() => CityRead.Locked(() =>
                LiveFindOsmosisEvent(viewer, q.Turn, q.LoadId, q.OsmosisEventId, out var cur) &&
                cur.PoolAllocationIndex == matched.PoolAllocationIndex &&
                cur.EventType == matched.EventType);

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new CulturalOsmosisPreviewDto
            {
                OsmosisEventId = q.OsmosisEventId,
                EventType = NativeFlags.Describe(matched.EventType),
                ItemName = StaticStringOrNull(matched.ItemName),
                ChoiceName = StaticStringOrNull(matched.CivicChoiceName)
            };

            if (matched.EventType == CulturalOsmosisEventInfo.Type.TechnologyForSale)
            {
                var tech = req.TechnologyInfo;
                payload.TechnologyName = StaticStringOrNull(tech.TechnologyDefinitionName);
                payload.TechnologyState = NativeFlags.Describe(tech.TechnologyState);
                payload.ResearchCostExact = NativeValue.Exact(tech.ResearchCost);
                payload.ResearchInvestedPercentExact = NativeValue.Exact(tech.ResearchInvestedInPercent);
                payload.RemainingTurns = NativeValue.FiniteTurns(tech.NumberOfRemainingResearchTurn);
                payload.TechnologyEraIndex = tech.TechnologyEraIndex >= 0 ? (int?)tech.TechnologyEraIndex : null;
                if (tech.UnlockInfo != null)
                {
                    for (int i = 0; i < tech.UnlockInfo.Length; i++)
                    {
                        var u = tech.UnlockInfo[i];
                        string unlockName = StaticStringOrNull(u.UnlockElementName) ?? NativeFlags.Describe(u.UnlockType);
                        if (!string.IsNullOrEmpty(unlockName))
                            payload.TechUnlocks.Add(unlockName);
                    }
                }
                if (tech.PrerequisiteTechnologyNames != null)
                {
                    for (int i = 0; i < tech.PrerequisiteTechnologyNames.Length; i++)
                    {
                        string pre = StaticStringOrNull(tech.PrerequisiteTechnologyNames[i]);
                        if (!string.IsNullOrEmpty(pre))
                            payload.TechPrerequisites.Add(pre);
                    }
                }
            }
            else if (matched.EventType == CulturalOsmosisEventInfo.Type.CivicsShakedown)
            {
                var civic = req.CivicInfo;
                payload.CivicName = StaticStringOrNull(civic.CivicDefinitionName);
                payload.CurrentChoiceIndex = civic.CurrentChoiceIndex >= 0 ? (int?)civic.CurrentChoiceIndex : null;
                payload.ForcedChoiceIndex = civic.ForcedChoiceIndex >= 0 ? (int?)civic.ForcedChoiceIndex : null;
                payload.ChoiceEffectLines = ExtractEffectEvaluationLines(civic.ChoiceEffectOutput);
                payload.ChoiceCostModifierLines = ExtractCostModifierLines(civic.ChoiceCostModifierOutput);
                payload.DiscardEffectLines = ExtractEffectEvaluationLines(civic.DiscardCivicsShakedownEffectOutput);
                payload.DiscardCostModifierLines = ExtractCostModifierLines(civic.DiscardCivicsShakedownCostModifierOutput);
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                CulturalOsmosis = payload
            });
        }

        // =========================================================================
        // 7. terraformation -> RequestTerraformationPlacementEvaluation
        // =========================================================================
        private static NativeEmpireQueryResponse InspectTerraformation(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            ulong settlementGuid = q.SettlementGuid.Value;
            string defName = q.DefinitionName.Trim();
            TerraformationDefinition terraDef = null;
            bool lookedUp = false;
            if (!MainThreadWork.TryRun(() =>
            {
                var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                if (db != null && db.TryGetValue(new StaticString(defName), out var found))
                    terraDef = found as TerraformationDefinition;
                lookedUp = true;
            }, MainThreadWork.DefaultTimeoutMs, out _) || !lookedUp)
            {
                return FailEmpirePreview(q, "DispatchUnavailable");
            }
            if (terraDef == null)
                return FailEmpirePreview(q, "DefinitionNotFound");

            bool Current() => CityRead.Locked(() => LiveOwnsSettlement(viewer, settlementGuid, q.Turn, q.LoadId));

            var evaluation = new PlacementEvaluation();
            var req = new RequestTerraformationPlacementEvaluation
            {
                SettlementGUID = new SimulationEntityGUID(settlementGuid),
                TerraformationName = terraDef.Name,
                PlacementEvaluation = evaluation
            };

            if (!ReadWithTransientRetry(req, q.Turn, q.LoadId, Current, out string status))
                return FailEmpirePreview(q, status);

            var payload = new TerraformationPreviewDto
            {
                SettlementGuid = settlementGuid,
                TerraformationName = terraDef.Name.ToString()
            };

            bool projected = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                payload.ValidTiles.Clear();
                if (!LiveOwnsSettlement(viewer, settlementGuid, q.Turn, q.LoadId))
                    return false;
                var gameSnap = AISnapshots.Game;
                var worldSnap = AISnapshots.World;
                if (gameSnap == null || worldSnap?.Tiles == null || gameSnap.ExplorationMap == null)
                    return false;
                var eval = req.PlacementEvaluation;
                if (eval == null || eval.ValidTileCount < 0)
                    return false;
                if (eval.ValidTileCount > 0 && (eval.ValidTiles == null || eval.ValidTileCount > eval.ValidTiles.Length))
                    return false;
                var seen = new HashSet<int>();
                for (int i = 0; i < eval.ValidTileCount; i++)
                {
                    int tileIndex = eval.ValidTiles[i];
                    if (tileIndex < 0 || tileIndex >= worldSnap.Tiles.Length ||
                        tileIndex >= gameSnap.ExplorationMap.Length ||
                        !gameSnap.IsPositionExploredFor(tileIndex, viewer) ||
                        !seen.Add(tileIndex))
                        continue;
                    var wp = worldSnap.Tiles[tileIndex].WorldPosition;
                    payload.ValidTiles.Add(new TerraformationValidTileDto
                    {
                        TileIndex = tileIndex,
                        Column = wp.Column,
                        Row = wp.Row
                    });
                }
                return true;
            }, out bool terraBusy, out bool terraDispatchBusy, q.LoadId);
            if (!projected)
            {
                return FailEmpirePreview(q, (terraBusy || terraDispatchBusy) ? "DispatchUnavailable" : "Stale");
            }

            return FinalizeResponse(before, viewer, q, new NativeEmpireQueryResponse
            {
                Selection = q,
                Terraformation = payload
            });
        }

        // =========================================================================
        // 8. faith_religion -> RequestFaithBreakdown + RequestReligionDetails
        // =========================================================================
        private static bool LiveFaithReligionScopeValid(
            int viewer, int turn, string loadId, int religionIndex, int? territoryIndex, ulong? settlementGuid)
        {
            if (!LiveInScope(viewer, turn, loadId, out var me)) return false;
            var relSnap = AISnapshots.Religion;
            if (relSnap == null || relSnap.ReligionInfo.Data == null ||
                religionIndex < 0 || religionIndex >= relSnap.ReligionInfo.Length ||
                religionIndex >= relSnap.ReligionInfo.Data.Length)
                return false;
            if (settlementGuid.HasValue && !LiveOwnsSettlement(viewer, settlementGuid.Value, turn, loadId))
                return false;
            if (territoryIndex.HasValue && !LiveOwnsTerritory(viewer, territoryIndex.Value))
                return false;
            return true;
        }

        [NativeSentinel("Maps nullable territoryIndex onto native RequestFaithBreakdown.TerritoryIndex (-1 = unset).")]
        private static int ResolveNativeFaithTerritoryIndex(int? territoryIndex) =>
            territoryIndex.HasValue ? territoryIndex.Value : -1;

        private static NativeEmpireQueryResponse InspectFaithAndReligion(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            int religionIndex = q.ReligionIndex.Value;
            bool wantBreakdown = q.SettlementGuid.HasValue || q.TerritoryIndex.HasValue;
            bool Current() => CityRead.Locked(() =>
                LiveFaithReligionScopeValid(viewer, q.Turn, q.LoadId, religionIndex, q.TerritoryIndex, q.SettlementGuid));

            PropertyBreakdownOutput breakdownOutput = null;
            if (wantBreakdown)
            {
                breakdownOutput = new PropertyBreakdownOutput();
                var faithReq = new RequestFaithBreakdown
                {
                    ReligionIndex = religionIndex,
                    TerritoryIndex = ResolveNativeFaithTerritoryIndex(q.TerritoryIndex),
                    SettlementGuid = q.SettlementGuid.HasValue
                        ? new SimulationEntityGUID(q.SettlementGuid.Value)
                        : default(SimulationEntityGUID),
                    PropertyBreakdownOutput = breakdownOutput
                };
                if (!ReadWithTransientRetry(faithReq, q.Turn, q.LoadId, Current, out string faithStatus))
                    return FailEmpirePreview(q, faithStatus);
            }

            var detailsReq = new RequestReligionDetails
            {
                ReligionIndex = religionIndex
            };
            if (!ReadWithTransientRetry(detailsReq, q.Turn, q.LoadId, Current, out string detailsStatus))
                return FailEmpirePreview(q, detailsStatus);

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailEmpirePreview(q, "Stale");

            var payload = new FaithAndReligionPreviewDto
            {
                ReligionIndex = religionIndex,
                TerritoryIndex = q.TerritoryIndex,
                SettlementGuid = q.SettlementGuid,
                FaithLines = wantBreakdown ? MapBreakdownLines(breakdownOutput) : new List<NativeBreakdownLineDto>()
            };

            int majorCount = after.Meta.NumberOfMajorEmpires;
            if (majorCount < 0) majorCount = 0;
            for (int e = 0; e < majorCount; e++)
            {
                if (e != viewer &&
                    (!EmpirePreviewChecks.KnowsMajor(before, e) || !EmpirePreviewChecks.KnowsMajor(after, e)))
                    continue;
                bool? isState = detailsReq.IsReligiousStatePerEmpire != null && e < detailsReq.IsReligiousStatePerEmpire.Length
                    ? (bool?)detailsReq.IsReligiousStatePerEmpire[e]
                    : null;
                int? holySites = detailsReq.NumberOfHolySitesPerEmpire != null && e < detailsReq.NumberOfHolySitesPerEmpire.Length
                    ? (int?)detailsReq.NumberOfHolySitesPerEmpire[e]
                    : null;
                int? followers = detailsReq.NumberOfFollowersPerEmpire != null && e < detailsReq.NumberOfFollowersPerEmpire.Length
                    ? (int?)detailsReq.NumberOfFollowersPerEmpire[e]
                    : null;
                payload.KnownEmpireFollowers.Add(new ReligionEmpireFollowerDto
                {
                    EmpireIndex = e,
                    IsStateReligion = isState,
                    HolySitesCount = holySites,
                    FollowersCount = followers
                });
            }

            var resp = new NativeEmpireQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                FaithAndReligion = payload
            };
            return EmpirePreviewChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailEmpirePreview(q, "Stale");
        }

        // =========================================================================
        // 9. sphere_minor -> RequestSphereOfInfluenceWithOtherEmpire
        //                  + RequestMinorFactionRelationEvaluation
        // =========================================================================
        private static bool LiveSphereMinorScopeValid(
            int viewer, int turn, string loadId, int? partnerIndex, int? minorIndex)
        {
            if (!LiveInScope(viewer, turn, loadId, out var me)) return false;
            if (partnerIndex.HasValue && !LiveFullyKnowsMajor(me, viewer, partnerIndex.Value))
                return false;
            if (minorIndex.HasValue && !LiveKnowsMinor(me, viewer, minorIndex.Value))
                return false;
            return partnerIndex.HasValue || minorIndex.HasValue;
        }

        private static NativeEmpireQueryResponse InspectSphereAndMinor(
            int viewer, EmpireCompleteHumanView before, NativeEmpireQueryRequest q)
        {
            bool Current() => CityRead.Locked(() =>
                LiveSphereMinorScopeValid(viewer, q.Turn, q.LoadId, q.PartnerEmpireIndex, q.MinorEmpireIndex));

            RequestSphereOfInfluenceWithOtherEmpire sphereReq = null;
            if (q.PartnerEmpireIndex.HasValue)
            {
                sphereReq = new RequestSphereOfInfluenceWithOtherEmpire
                {
                    EmpireIndex = viewer,
                    OtherEmpireIndex = q.PartnerEmpireIndex.Value
                };
                if (!ReadWithTransientRetry(sphereReq, q.Turn, q.LoadId, Current, out string sphereStatus))
                    return FailEmpirePreview(q, sphereStatus);
            }

            RequestMinorFactionRelationEvaluation minorReq = null;
            if (q.MinorEmpireIndex.HasValue)
            {
                minorReq = new RequestMinorFactionRelationEvaluation
                {
                    MinorFactionIndex = q.MinorEmpireIndex.Value,
                    PatronIndex = viewer,
                    PatronageNetBreakdown = new PropertyBreakdownOutput(),
                    PatronageStockPerEmpireIndex = new ListOfStruct<FixedPoint>()
                };
                if (!ReadWithTransientRetry(minorReq, q.Turn, q.LoadId, Current, out string minorStatus))
                    return FailEmpirePreview(q, minorStatus);
            }

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: false, fresh: true);
            if (after == null || after.Meta == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return FailEmpirePreview(q, "Stale");

            var payload = new SphereAndMinorPreviewDto
            {
                PartnerEmpireIndex = q.PartnerEmpireIndex,
                OtherTerritoriesInMySphere = sphereReq != null
                    ? (int?)sphereReq.NumberOfOtherTerritoryInMySphereOfInfluence
                    : null,
                MyTerritoriesInOtherSphere = sphereReq != null
                    ? (int?)sphereReq.NumberOfMyTerritoryInOtherSphereOfInfluence
                    : null,
                MinorEmpireIndex = q.MinorEmpireIndex,
                PatronageNetLines = minorReq != null
                    ? MapBreakdownLines(minorReq.PatronageNetBreakdown)
                    : new List<NativeBreakdownLineDto>()
            };

            if (minorReq?.PatronageStockPerEmpireIndex != null &&
                minorReq.PatronageStockPerEmpireIndex.Data != null &&
                minorReq.PatronageStockPerEmpireIndex.Length > 0)
            {
                int majorCount = after.Meta.NumberOfMajorEmpires;
                int len = Math.Min(
                    Math.Min(minorReq.PatronageStockPerEmpireIndex.Length, minorReq.PatronageStockPerEmpireIndex.Data.Length),
                    Math.Max(0, majorCount));
                for (int e = 0; e < len; e++)
                {
                    if (e != viewer &&
                        (!EmpirePreviewChecks.KnowsMajor(before, e) || !EmpirePreviewChecks.KnowsMajor(after, e)))
                        continue;
                    decimal? stockExact = NativeValue.Exact(minorReq.PatronageStockPerEmpireIndex.Data[e]);
                    if (e != viewer && (!stockExact.HasValue || stockExact.Value <= 0m))
                        continue;
                    payload.KnownEmpirePatronageStocks.Add(new EmpirePatronageStockDto
                    {
                        EmpireIndex = e,
                        PatronageStockExact = stockExact
                    });
                }
            }

            var resp = new NativeEmpireQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                SphereAndMinor = payload
            };
            return EmpirePreviewChecks.SafeResponse(before, after, q, resp)
                ? resp
                : FailEmpirePreview(q, "Stale");
        }
    }
}
