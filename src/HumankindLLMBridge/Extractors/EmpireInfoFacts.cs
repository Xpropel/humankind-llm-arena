using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI.Entities;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// v0.6.5 (V065-EconomyEmpire) extractor facts that live on the viewer's own allowed snapshots:
    ///   - viewer-owned <c>GameSnapshot.Data.EmpireInfo</c> UI surface (SRC-050), current research mirror
    ///     (SRC-042) and era-star catch-up (SRC-041);
    ///   - engine technology research cost / lock / prerequisite / reverse-unlock facts (DTO-001,
    ///     SRC-043) from the viewer's L1 AI technology snapshot plus the viewer's own
    ///     <c>Simulation.DepartmentOfScience</c> unlock tables (read-only reflection - the same department
    ///     the human technology screen reads; only the viewer's department instance is touched);
    ///   - extractor-layer display-name / engine-sentinel normalization (LIVE-05/06/09) and the
    ///     <c>WondersAndProjects.ClaimableWondersTotalCount</c> render helper (P1-8).
    /// Every lookup is fail-closed: unknown values keep the DTO defaults (-1 / empty / false) and only
    /// informational entries are appended to the view warnings. Nothing here mutates the simulation.
    /// Collectible/mercenary extraction lives in MapAndSettlementLiveDataHelpers.cs; next-Era culture
    /// option facts live in MetaEraEconomyExtractor.cs (file-size budget).
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        // ------------------------------------------------------------------ reflection caches (L1)
        private static readonly Type SimMajorEmpireFactsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly FieldInfo FiSimMajorDeptScience = SimMajorEmpireFactsType != null
            ? AccessTools.Field(SimMajorEmpireFactsType, "DepartmentOfScience")
            : null;
        private static readonly Type SimDeptScienceFactsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
        private static readonly FieldInfo FiDeptActionUnlockInfo = SimDeptScienceFactsType != null
            ? AccessTools.Field(SimDeptScienceFactsType, "ActionUnlockInfo")
            : null;
        private static readonly FieldInfo FiDeptArmySlotUnlockInfo = SimDeptScienceFactsType != null
            ? AccessTools.Field(SimDeptScienceFactsType, "ArmyUnitSlotUnlockInfo")
            : null;

        // =====================================================================================
        // P1-6 / SRC-050: viewer-owned EmpireInfo UI facts (EmpireInfoExtraDto)
        // =====================================================================================
        /// <summary>
        /// Fills <see cref="TurnMetaAndVictoryState.EmpireInfo"/> from the viewer's own
        /// <c>GameSnapshot.Data.EmpireInfo</c> row. The caller only ever passes the viewer's row
        /// (<c>TryGetEmpireInfo(uiGameData, me.EmpireIndex)</c>), so no foreign private data is read.
        /// </summary>
        private static void PopulateEmpireInfoExtraFacts(EmpireCompleteHumanView view, EmpireInfo? uiInfo)
        {
            var extra = view.Meta.EmpireInfo;
            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex != view.Meta.EmpireIndex)
            {
                extra.Warnings.Add("EmpireInfo unavailable for this seat.");
                return;
            }

            bool hasL1 = MetaEraL1Facts.TryReadEmpireInfoExtra(view.Meta.EmpireIndex, out var l1);

            if (uiInfo.HasValue)
            {
                var ui = uiInfo.Value;
                extra.PopulationTotal = NativeValue.Price(ui.SumOfPopulation);
                extra.PopulationTotalExact = NativeValue.ExactPrice(ui.SumOfPopulation);
                extra.KnowledgeStock = NativeValue.Price(ui.KnowledgeStock);
                extra.KnowledgeStockExact = NativeValue.ExactPrice(ui.KnowledgeStock);
                extra.ArmyReinforcementCap = NativeValue.Price(ui.ArmyReinforcementCap);
                extra.ArmyReinforcementCapExact = NativeValue.ExactPrice(ui.ArmyReinforcementCap);
                extra.NavalTransportName = ui.NavalTransportName.ToString();
                extra.MilitiaUnitName = ui.MilitiaUnitName.ToString();
                extra.CurrentAgentCount = NativeValue.Price(ui.CurrentAgentCount);
                extra.CurrentAgentCountExact = NativeValue.ExactPrice(ui.CurrentAgentCount);
                extra.OverallAgentCount = NativeValue.Price(ui.OverallAgentCount);
                extra.OverallAgentCountExact = NativeValue.ExactPrice(ui.OverallAgentCount);

                // Engine AvailableSiegeUnit is a single struct; emit it only when the engine names a unit.
                if (!StaticString.IsNullOrEmpty(ui.AvailableSiegeUnit.UnitDefinitionName))
                {
                    extra.AvailableSiegeUnits.Add(new EmpireAvailableSiegeUnitDto
                    {
                        UnitDefinitionName = ui.AvailableSiegeUnit.UnitDefinitionName.ToString(),
                        LocalizedName = LocalizationResolver.Localize(ui.AvailableSiegeUnit.UnitDefinitionName),
                        Cost = NativeValue.Price(ui.AvailableSiegeUnit.Cost),
                        CostExact = NativeValue.ExactPrice(ui.AvailableSiegeUnit.Cost)
                    });
                }

                if (ui.ArmyUnitSlotUnlockInfos != null)
                {
                    for (int i = 0; i < ui.ArmyUnitSlotUnlockInfos.Length; i++)
                    {
                        var slot = ui.ArmyUnitSlotUnlockInfos[i];
                        extra.ArmyUnitSlotUnlockInfos.Add(new EmpireArmyUnitSlotUnlockDto
                        {
                            EraIndex = SocietyRead.Count(slot.EraIndex),
                            UnlockedByDatatableElementType = slot.UnlockedByDatatableElementType != null
                                ? slot.UnlockedByDatatableElementType.Name
                                : string.Empty,
                            UnlockedByDatatableElementName = slot.UnlockedByDatatableElementName.ToString(),
                            UnlockedBySubElementName = slot.UnlockedBySubElementName.ToString()
                        });
                    }
                }

                extra.ResearchStock = NativeValue.Price(ui.ResearchStock);
                extra.ResearchStockExact = NativeValue.ExactPrice(ui.ResearchStock);
                extra.StrategicResourceAccessCount = NativeValue.Price(ui.StrategicResourceAccessCount);
                extra.StrategicResourceAccessCountExact = NativeValue.ExactPrice(ui.StrategicResourceAccessCount);
                extra.LuxuryResourceAccessCount = NativeValue.Price(ui.LuxuryResourceAccessCount);
                extra.LuxuryResourceAccessCountExact = NativeValue.ExactPrice(ui.LuxuryResourceAccessCount);
                extra.CapitalSettlementIndex = ui.CapitalSettlementIndex;
                extra.ChangeCapitalRemainingCooldown = PublicTimer(ui.ChangeCapitalRemainingCooldown);
                extra.EmpireStability = NativeValue.Number(ui.EmpireStability);
                extra.EmpireStabilityExact = NativeValue.Exact(ui.EmpireStability);
                extra.EmpireStabilityDefinitionName = ui.EmpireStabilityDefinitionName.ToString();
                extra.RevolutionTimer = NativeValue.Price(ui.RevolutionTimer);
                extra.RevolutionTimerExact = NativeValue.ExactPrice(ui.RevolutionTimer);
                extra.CultureAffinityWonderPointsBonus = NativeValue.Number(ui.CultureAffinityWonderPointsBonus);
                extra.CultureAffinityWonderPointsBonusExact = NativeValue.Exact(ui.CultureAffinityWonderPointsBonus);
            }
            else if (!hasL1)
            {
                extra.Warnings.Add("EmpireInfo unavailable: viewer GameSnapshot.Data.EmpireInfo row missing; UI-only facts unknown.");
            }

            // Synchronous L1 backing overrides 1Hz ZeroRender UISnapshots lag when available.
            if (hasL1)
            {
                if (l1.HasPopulationTotal)
                {
                    extra.PopulationTotal = NativeValue.Price(l1.PopulationTotal);
                    extra.PopulationTotalExact = NativeValue.ExactPrice(l1.PopulationTotal);
                }
                if (l1.HasKnowledgeStock)
                {
                    extra.KnowledgeStock = NativeValue.Price(l1.KnowledgeStock);
                    extra.KnowledgeStockExact = NativeValue.ExactPrice(l1.KnowledgeStock);
                }
                if (l1.HasArmyReinforcementCap)
                {
                    extra.ArmyReinforcementCap = NativeValue.Price(l1.ArmyReinforcementCap);
                    extra.ArmyReinforcementCapExact = NativeValue.ExactPrice(l1.ArmyReinforcementCap);
                }
                if (l1.HasNavalTransportName)
                {
                    extra.NavalTransportName = l1.NavalTransportName;
                }
                if (l1.HasMilitiaUnitName)
                {
                    extra.MilitiaUnitName = l1.MilitiaUnitName;
                }
                if (l1.HasCurrentAgentCount)
                {
                    extra.CurrentAgentCount = NativeValue.Price(l1.CurrentAgentCount);
                    extra.CurrentAgentCountExact = NativeValue.ExactPrice(l1.CurrentAgentCount);
                }
                if (l1.HasOverallAgentCount)
                {
                    extra.OverallAgentCount = NativeValue.Price(l1.OverallAgentCount);
                    extra.OverallAgentCountExact = NativeValue.ExactPrice(l1.OverallAgentCount);
                }
                if (l1.HasAvailableSiegeUnit)
                {
                    extra.AvailableSiegeUnits.Clear();
                    if (!StaticString.IsNullOrEmpty(l1.AvailableSiegeUnitName))
                    {
                        extra.AvailableSiegeUnits.Add(new EmpireAvailableSiegeUnitDto
                        {
                            UnitDefinitionName = l1.AvailableSiegeUnitName.ToString(),
                            LocalizedName = LocalizationResolver.Localize(l1.AvailableSiegeUnitName),
                            Cost = NativeValue.Price(l1.AvailableSiegeUnitCost),
                            CostExact = NativeValue.ExactPrice(l1.AvailableSiegeUnitCost)
                        });
                    }
                }
                if (l1.HasArmyUnitSlotUnlockInfos)
                {
                    extra.ArmyUnitSlotUnlockInfos.Clear();
                    if (l1.ArmyUnitSlotUnlockInfos != null)
                    {
                        for (int i = 0; i < l1.ArmyUnitSlotUnlockInfos.Length; i++)
                        {
                            var slot = l1.ArmyUnitSlotUnlockInfos[i];
                            extra.ArmyUnitSlotUnlockInfos.Add(new EmpireArmyUnitSlotUnlockDto
                            {
                                EraIndex = SocietyRead.Count(slot.EraIndex),
                                UnlockedByDatatableElementType = slot.UnlockedByDatatableElementType != null
                                    ? slot.UnlockedByDatatableElementType.Name
                                    : string.Empty,
                                UnlockedByDatatableElementName = slot.UnlockedByDatatableElementName.ToString(),
                                UnlockedBySubElementName = slot.UnlockedBySubElementName.ToString()
                            });
                        }
                    }
                }
                if (l1.HasResearchStock)
                {
                    extra.ResearchStock = NativeValue.Price(l1.ResearchStock);
                    extra.ResearchStockExact = NativeValue.ExactPrice(l1.ResearchStock);
                }
                if (l1.HasStrategicResourceAccessCount)
                {
                    extra.StrategicResourceAccessCount = NativeValue.Price(l1.StrategicResourceAccessCount);
                    extra.StrategicResourceAccessCountExact = NativeValue.ExactPrice(l1.StrategicResourceAccessCount);
                }
                if (l1.HasLuxuryResourceAccessCount)
                {
                    extra.LuxuryResourceAccessCount = NativeValue.Price(l1.LuxuryResourceAccessCount);
                    extra.LuxuryResourceAccessCountExact = NativeValue.ExactPrice(l1.LuxuryResourceAccessCount);
                }
                if (l1.HasCapitalSettlementIndex)
                {
                    extra.CapitalSettlementIndex = l1.CapitalSettlementIndex;
                }
                if (l1.HasChangeCapitalRemainingCooldown)
                {
                    extra.ChangeCapitalRemainingCooldown = PublicTimer(l1.ChangeCapitalRemainingCooldown);
                }
                if (l1.HasEmpireStability)
                {
                    extra.EmpireStability = NativeValue.Number(l1.EmpireStability);
                    extra.EmpireStabilityExact = NativeValue.Exact(l1.EmpireStability);
                }
                if (l1.HasEmpireStabilityDefinitionName)
                {
                    extra.EmpireStabilityDefinitionName = l1.EmpireStabilityDefinitionName;
                }
                if (l1.HasRevolutionTimer)
                {
                    extra.RevolutionTimer = NativeValue.Price(l1.RevolutionTimer);
                    extra.RevolutionTimerExact = NativeValue.ExactPrice(l1.RevolutionTimer);
                }
                if (l1.HasCultureAffinityWonderPointsBonus)
                {
                    extra.CultureAffinityWonderPointsBonus = NativeValue.Number(l1.CultureAffinityWonderPointsBonus);
                    extra.CultureAffinityWonderPointsBonusExact = NativeValue.Exact(l1.CultureAffinityWonderPointsBonus);
                }
            }
        }

        private static bool TryReadCurrentTechnologyFromL1(EmpireCompleteHumanView view, int seat)
        {
            if (!MetaEraL1Facts.TryReadCurrentTechnologyInfo(seat, out var l1Tech))
                return false;
            if (!l1Tech.HasActiveTechnology || StaticString.IsNullOrEmpty(l1Tech.TechnologyDefinitionName))
            {
                if (view?.Meta?.EmpireInfo != null)
                    view.Meta.EmpireInfo.CurrentTechnologyInfo = null;
                return true;
            }
            var current = new CurrentTechnologyInfoDto
            {
                TechnologyDefinitionName = l1Tech.TechnologyDefinitionName.ToString(),
                LocalizedName = LocalizationResolver.Localize(l1Tech.TechnologyDefinitionName),
                TechnologyState = l1Tech.TechnologyState.ToString(),
                ResearchCost = NativeValue.Price(l1Tech.ResearchCost),
                ResearchCostExact = NativeValue.ExactPrice(l1Tech.ResearchCost),
                ResearchInvestedInPercent = NativeValue.Price(l1Tech.ResearchInvestedInPercent),
                ResearchInvestedInPercentExact = NativeValue.ExactPrice(l1Tech.ResearchInvestedInPercent),
                ResearchGainInPercent = NativeValue.Number(l1Tech.ResearchGainInPercent),
                ResearchGainInPercentExact = NativeValue.Exact(l1Tech.ResearchGainInPercent),
                NumberOfRemainingResearchTurn = PublicTimer(l1Tech.NumberOfRemainingResearchTurn),
                TechnologyEraIndex = SocietyRead.Count(l1Tech.TechnologyEraIndex)
            };
            current.AnonymousResearchContributors = ResearchVisibility.Project(view.Meta, seat,
                current.TechnologyDefinitionName, l1Tech.OtherEmpireContributingFlag, out var safeMask);
            current.OtherEmpireContributingFlag = safeMask;
            current.NativeUnlocks = ReadUnlockList(l1Tech.UnlockInfo);
            ResearchVisibility.PublishHead(view, seat, current);
            return true;
        }

        // SynchronizeEmpireInfo initializes a new TechnologyInfo without the queue index
        // or its parent array. Bind the name, era and state to this seat's observed queue.
        private static void ReadCurrentTechnology(EmpireCompleteHumanView view, EmpireInfo ui)
        {
            var uiTech = ui.CurrentTechnologyInfo;
            if (!StaticString.IsNullOrEmpty(uiTech.TechnologyDefinitionName))
            {
                var current = new CurrentTechnologyInfoDto
                {
                    TechnologyDefinitionName = uiTech.TechnologyDefinitionName.ToString(),
                    LocalizedName = LocalizationResolver.Localize(uiTech.TechnologyDefinitionName),
                    TechnologyState = uiTech.TechnologyState.ToString(),
                    ResearchCost = NativeValue.Price(uiTech.ResearchCost),
                    ResearchCostExact = NativeValue.ExactPrice(uiTech.ResearchCost),
                    ResearchInvestedInPercent = NativeValue.Price(uiTech.ResearchInvestedInPercent),
                    ResearchInvestedInPercentExact = NativeValue.ExactPrice(uiTech.ResearchInvestedInPercent),
                    ResearchGainInPercent = NativeValue.Number(uiTech.ResearchGainInPercent),
                    ResearchGainInPercentExact = NativeValue.Exact(uiTech.ResearchGainInPercent),
                    NumberOfRemainingResearchTurn = PublicTimer(uiTech.NumberOfRemainingResearchTurn),
                    TechnologyEraIndex = SocietyRead.Count(uiTech.TechnologyEraIndex)
                };
                current.AnonymousResearchContributors=ResearchVisibility.Project(view.Meta,ui.EmpireIndex,
                    current.TechnologyDefinitionName,uiTech.OtherEmpireContributingFlag,out var safeMask);
                current.OtherEmpireContributingFlag=safeMask;
                current.NativeUnlocks=ReadUnlockList(uiTech.UnlockInfo);
                ResearchVisibility.PublishHead(view,ui.EmpireIndex,current);
            }
        }

        private static int? PublicTimer(int value) => value >= 0 && value < int.MaxValue ? (int?)value : null;

        private static EraStarCatchupInfoDto BuildEraStarCatchupDto(ref EraStarCatchupInfo catchup,int turn)
        {
            var row = new EraStarCatchupInfoDto
            {
                EraStarCatchupDefinitionName = catchup.EraStarCatchupDefinitionName.ToString(),
                Threshold = NativeValue.Price(catchup.Threshold),
                ThresholdExact = NativeValue.ExactPrice(catchup.Threshold),
                Score = NativeValue.Price(catchup.Score),
                ScoreExact = NativeValue.ExactPrice(catchup.Score),
                PointsPerTurn = NativeValue.Price(catchup.PointsPerTurn),
                PointsPerTurnExact = NativeValue.ExactPrice(catchup.PointsPerTurn),
                Level = PublicTimer(catchup.Level)
            };
            if (catchup.UnlockTurn != null)
            {
                for (int u = 0; u < catchup.Level && u < catchup.UnlockTurn.Length; u++)
                    if (ViewerEraStars.EarnedTurn(catchup.UnlockTurn,u,catchup.Level,turn) is int earned)
                        row.UnlockTurns.Add(earned);
            }
            return row;
        }

        // =====================================================================================
        // P1-1 / DTO-001 / SRC-042/043: technology engine facts (cost / locks / prereqs / unlocks)
        // =====================================================================================
        /// <summary>
        /// Post-processes <see cref="TechnologyCompleteState.AllTechnologies"/> (built by the Domain 5
        /// extractor from the viewer's L1 AI technology list) with the engine facts the human tech screen
        /// reads: real research cost, era/prerequisite lock classification, unsatisfied prerequisites and
        /// the reverse unlock map (actions + army unit slots) from the viewer's own
        /// <c>Simulation.DepartmentOfScience</c> tables. Also mirrors the authoritative
        /// <c>EmpireInfo.ResearchStock</c> into the legacy <c>CurrentResearchStock</c> sink (SRC-042).
        /// Never -1 for a researchable technology when the engine cost is available.
        /// </summary>
        private static void FillTechnologyEngineFactsFromL1(
            EmpireCompleteHumanView view,
            AIEmpire me,
            EmpireInfo? uiInfo)
        {
            var techState = view.Technology;
            if (me == null || techState == null) return;

            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex != me.EmpireIndex) uiInfo = null;
            ReadPlayerScience(view,me.EmpireIndex);
            if (techState.QueueSource==null) ReadAiResearchQueue(view,me);
            if (!techState.AllTechnologiesResearched.HasValue && FiSimMajorDeptScience != null)
            {
                var simOwner = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
                var simScience = simOwner == null ? null : FiSimMajorDeptScience.GetValue(simOwner);
                if (simOwner != null && simScience != null)
                    ReadTechnologyCompletion(view, me.EmpireIndex, simOwner, simScience);
            }
            if (!TryReadCurrentTechnologyFromL1(view, me.EmpireIndex) && uiInfo.HasValue)
                ReadCurrentTechnology(view, uiInfo.Value);

            var actionsByTech = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var armySlotsByTech = new Dictionary<string, List<EmpireArmyUnitSlotUnlockDto>>(StringComparer.Ordinal);
            bool deptUnlocksAvailable = TryReadViewerScienceUnlockMaps(me.EmpireIndex, actionsByTech, armySlotsByTech);

            int costFilled = 0;
            int unlockFilled = 0;

            for (int i = 0; i < techState.AllTechnologies.Count; i++)
            {
                var node = techState.AllTechnologies[i];
                if (node == null) continue;

                string state = node.State ?? string.Empty;
                node.IsEraLocked = string.Equals(state, "LockedByEra", StringComparison.OrdinalIgnoreCase);
                node.IsPrerequisiteLocked = string.Equals(state, "LockedByTechnology", StringComparison.OrdinalIgnoreCase);

                node.ResearchCostExact=node.CostExact;
                node.ResearchCost=node.Cost;
                if (node.ResearchCostExact.HasValue) costFilled++;

                // Reverse unlock map (viewer-owned DepartmentOfScience tables).
                if (actionsByTech.TryGetValue(node.DefinitionName, out var actionNames))
                {
                    for (int a = 0; a < actionNames.Count; a++)
                    {
                        if (!node.UnlockedActions.Contains(actionNames[a])) node.UnlockedActions.Add(actionNames[a]);
                        if (!node.UnlockedBy.Contains(actionNames[a])) node.UnlockedBy.Add(actionNames[a]);
                    }
                }
                if (armySlotsByTech.TryGetValue(node.DefinitionName, out var slots))
                    node.ArmySlotSources=slots;

                // UIMapperOverride is a display key. UnlockAction and ProhibitAction
                // both produce UnlockTypes.Action. Keep these rows in NativeUnlocks,
                // never cast them back into a positive grant.
                if (node.UnlockedBy.Count > 0 || node.ArmySlotSources?.Count > 0) unlockFilled++;
            }

            if (!deptUnlocksAvailable)
            {
                view.DiagnosticsWarnings.Add(
                    "Technology.DepartmentUnlocks.Unavailable");
            }
            else if (unlockFilled == 0 && techState.AllTechnologies.Count > 0)
            {
                view.DiagnosticsWarnings.Add(
                    "Technology.DepartmentUnlocks.NoMatchingRows");
            }
            if (costFilled == 0 && techState.AllTechnologies.Count > 0)
            {
                view.DiagnosticsWarnings.Add("Technology.ResearchCost: no engine research cost available.");
            }
        }

        /// <summary>
        /// Reads the viewer's own <c>Simulation.DepartmentOfScience.ActionUnlockInfo</c> /
        /// <c>ArmyUnitSlotUnlockInfo</c> tables (the exact data the human technology screen uses to list
        /// "unlocks" per technology). Read-only reflection; returns false when the types are stripped or
        /// the sandbox entity is not reachable (fail-closed, caller emits a degradation warning).
        /// </summary>
        private static bool TryReadViewerScienceUnlockMaps(
            int viewerEmpireIndex,
            Dictionary<string, List<string>> actionsByTech,
            Dictionary<string, List<EmpireArmyUnitSlotUnlockDto>> armySlotsByTech)
        {
            actionsByTech.Clear();
            armySlotsByTech.Clear();
            if (viewerEmpireIndex < 0 || FiSimMajorDeptScience == null ||
                (FiDeptActionUnlockInfo == null && FiDeptArmySlotUnlockInfo == null))
                return false;

            try
            {
                object simEmpire = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (simEmpire == null) return false;
                object dept = FiSimMajorDeptScience.GetValue(simEmpire);
                if (dept == null || !ReferenceEquals(ResearchFields.Owner?.GetValue(dept),simEmpire)) return false;

                if (FiDeptActionUnlockInfo != null)
                {
                    var actionUnlocks = FiDeptActionUnlockInfo.GetValue(null) as Amplitude.Mercury.Interop.ActionUnlockInfo[];
                    if (actionUnlocks != null)
                    {
                        for (int i = 0; i < actionUnlocks.Length; i++)
                        {
                            var row = actionUnlocks[i];
                            string unlockerName = row.UnlockedByDatatableElementName.ToString();
                            if (string.IsNullOrEmpty(unlockerName)) continue;
                            string unlockerType = row.UnlockedByDatatableElementType != null
                                ? row.UnlockedByDatatableElementType.Name
                                : string.Empty;
                            // Only technology-granted actions belong to a TechnologyNodeDto.
                            if (row.UnlockedByDatatableElementType==null || !typeof(Amplitude.Mercury.Data.Simulation.TechnologyDefinition).IsAssignableFrom(row.UnlockedByDatatableElementType)) continue;
                            string actionName = row.ActionType.ToString();
                            if (string.IsNullOrEmpty(actionName)) continue;
                            AddToFactListMap(actionsByTech, unlockerName, actionName);
                        }
                    }
                }

                if (FiDeptArmySlotUnlockInfo != null)
                {
                    var slotUnlocks = FiDeptArmySlotUnlockInfo.GetValue(null) as Amplitude.Mercury.Interop.ArmyUnitSlotUnlockInfo[];
                    if (slotUnlocks != null)
                    {
                        for (int i = 0; i < slotUnlocks.Length; i++)
                        {
                            var row = slotUnlocks[i];
                            string unlockerName = row.UnlockedByDatatableElementName.ToString();
                            if (string.IsNullOrEmpty(unlockerName)) continue;
                            string unlockerType = row.UnlockedByDatatableElementType != null
                                ? row.UnlockedByDatatableElementType.Name
                                : string.Empty;
                            if (row.UnlockedByDatatableElementType==null || !typeof(Amplitude.Mercury.Data.Simulation.TechnologyDefinition).IsAssignableFrom(row.UnlockedByDatatableElementType)) continue;
                            if(!armySlotsByTech.TryGetValue(unlockerName,out var slots))
                            {
                                slots=new List<EmpireArmyUnitSlotUnlockDto>();
                                armySlotsByTech.Add(unlockerName,slots);
                            }
                            slots.Add(new EmpireArmyUnitSlotUnlockDto{
                                EraIndex=SocietyRead.Count(row.EraIndex),
                                UnlockedByDatatableElementType=unlockerType,
                                UnlockedByDatatableElementName=unlockerName,
                                UnlockedBySubElementName=row.UnlockedBySubElementName.ToString()
                            });
                        }
                    }
                }

                return actionsByTech.Count > 0 || armySlotsByTech.Count > 0;
            }
            catch
            {
                actionsByTech.Clear();
                armySlotsByTech.Clear();
                return false;
            }
        }

        private static void AddToFactListMap(Dictionary<string, List<string>> map, string key, string value)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<string>(2);
                map[key] = list;
            }
            if (!list.Contains(value)) list.Add(value);
        }

        // =====================================================================================
        // C2 / LIVE-06: religion display names (engine-default "Religion N" names)
        // =====================================================================================
        /// <summary>
        /// Rewrites engine-default religion names ("Religion N" - the engine fallback for religions that
        /// were founded without a name prompt) to "&lt;branch&gt; (Religion N)", where the branch is the
        /// religion's actual founding branch tenet (Polytheism / Shamanism / Animism / Atheism / Spiritual
        /// beliefs, already localized). Also fills the generic religions (Animism / Atheism / Spiritual
        /// beliefs) and the state religion name from the same source. Unknown/invalid religions are kept
        /// untouched. The AI snapshot's <c>EntityNameInfo</c> is used when it carries a real name.
        /// </summary>
        private static void NormalizeReligionDisplayNames(EmpireCompleteHumanView view, AIEmpire me)
        {
            var religion = view.Religion;
            if (religion == null || religion.KnownReligions == null) return;

            var religionSnap = AISnapshots.Religion;
            var known = religion.KnownReligions;
            for (int i = 0; i < known.Count; i++)
            {
                var summary = known[i];
                if (summary == null) continue;

                string engineName = summary.Name ?? string.Empty;
                if (!string.IsNullOrEmpty(engineName) && !IsEngineDefaultReligionName(engineName))
                    continue;

                // Prefer a real localized name carried by the AI EntityNameInfo (definition/localization key).
                string resolvedName = string.Empty;
                int index=summary.ReligionIndex;
                if (religionSnap?.ReligionInfo.Data != null && index>=0 && index<religionSnap.ReligionInfo.Length &&
                    index<religionSnap.ReligionInfo.Data.Length)
                {
                    var religionInfo = religionSnap.ReligionInfo[index];
                    resolvedName = ResolveReligionEntityName(religionInfo);
                }
                if (!string.IsNullOrEmpty(resolvedName) && !IsEngineDefaultReligionName(resolvedName))
                {
                    summary.Name = resolvedName;
                    continue;
                }

                // A tenet conveys doctrine. It is not a replacement for the religion's own name.
            }

            // Keep the legacy state-religion name in sync with the (normalized) per-religion list.
            if (religion.StateReligionIndex<0)return;
            foreach (var entry in known)
            {
                if (entry!=null && entry.ReligionIndex==religion.StateReligionIndex && !string.IsNullOrEmpty(entry.Name))
                {
                    religion.StateReligionName=entry.Name;
                    break;
                }
            }
        }

        private static bool IsEngineDefaultReligionName(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (!name.StartsWith("Religion", StringComparison.OrdinalIgnoreCase)) return false;
            string suffix = name.Substring("Religion".Length).Trim();
            return suffix.Length > 0 && int.TryParse(suffix, out _);
        }

        /// <summary>Uses the AI snapshot's EntityNameInfo localized display name; empty when it only has an id.</summary>
        private static string ResolveReligionEntityName(Amplitude.Mercury.Interop.ReligionInfo religionInfo)
        {
            try
            {
                string display = religionInfo.Name.ToString();
                if (!string.IsNullOrEmpty(display) && !IsEngineDefaultReligionName(display) &&
                    !display.StartsWith("%", StringComparison.Ordinal))
                    return display;

                string localizationKey = religionInfo.Name.LocalizationKey;
                string localized = ResolveLocalizationDisplayText(localizationKey);
                if (!string.IsNullOrEmpty(localized)) return localized;

                string definitionName = religionInfo.Name.DefinitionName.ToString();
                return ResolveLocalizationDisplayText(definitionName);
            }
            catch
            {
                return string.Empty;
            }
        }

        // =====================================================================================
        // C2 / LIVE-06/09: display-name + sentinel normalization pass
        // =====================================================================================
        /// <summary>
        /// One post-extraction pass over the viewer's view:
        ///   - territory continent display names (<c>%Ocean4Title</c> keys, LIVE-06);
        ///   - religion display names (engine "Religion N" defaults, LIVE-06);
        ///   - deposit resource display names (internal "ResourceNN" ids, LIVE-06);
        ///   - engine FixedPoint.MaxValue cost sentinels (~2.1e6, LIVE-09);
        ///   - <c>WondersAndProjects.ClaimableWondersTotalCount</c> (render consumes the true count).
        /// Only display/derived facts change here; no new engine truth is invented.
        /// </summary>
        private static void NormalizeViewL10nAndSentinels(
            EmpireCompleteHumanView view,
            AIEmpire me)
        {
            NormalizeTerritoryDisplayNames(view);
            NormalizeReligionDisplayNames(view, me);
            NormalizeDepositDisplayNames(view);

            // P1-8 render helper: true claimable count (the renderer caps the wonder list).
            if (view.WondersAndProjects != null && view.WondersAndProjects.ClaimableWondersTotalCount < 0)
            {
                int claimable = 0;
                var wonders = view.WondersAndProjects.ArtificialWonders;
                if (wonders != null)
                {
                    for (int i = 0; i < wonders.Count; i++)
                    {
                        if (wonders[i] != null && wonders[i].CanClaimNow) claimable++;
                    }
                }
                view.WondersAndProjects.ClaimableWondersTotalCount = claimable;
            }
        }

        /// <summary>
        /// Resolves a localization display string from a raw key. Accepts keys both with and without the
        /// Amplitude data-key '%' prefix; returns empty when the database cannot resolve it (never echoes
        /// the key back).
        /// </summary>
        internal static string ResolveLocalizationDisplayText(string rawKey)
        {
            if (string.IsNullOrEmpty(rawKey)) return string.Empty;

            string localized = LocalizationResolver.LocalizeKey(rawKey, string.Empty);
            if (IsResolvedDisplayText(localized, rawKey)) return localized;

            if (rawKey[0] == '%' && rawKey.Length > 1)
            {
                string stripped = rawKey.Substring(1);
                localized = LocalizationResolver.LocalizeKey(stripped, string.Empty);
                if (IsResolvedDisplayText(localized, stripped)) return localized;
            }
            return string.Empty;
        }

        private static bool IsResolvedDisplayText(string localized, string rawKey)
        {
            if (string.IsNullOrEmpty(localized)) return false;
            if (localized.StartsWith("%", StringComparison.Ordinal)) return false;
            return !string.Equals(localized, rawKey, StringComparison.Ordinal);
        }

        // =====================================================================================
        // Relocated settlement/map DTO mappers (moved here to keep every extractor file <=1000 lines;
        // they remain part of the same partial extractor).
        // =====================================================================================
        private static SettlementActionDto MapSettlementAction(string name, SettlementActionInfo info)
        {
            var quoted = MapSettlementActionInfoSummary(name, info);
            var actionDto = new SettlementActionDto
            {
                ActionName = name,
                IsAvailable = info.IsValid,
                Cost = quoted.Cost,
                CostExact = quoted.CostExact,
                MoneyCostExact = quoted.MoneyCostExact,
                InfluenceCostExact = quoted.InfluenceCostExact,
                PopulationCostExact = quoted.PopulationCostExact,
                CurrencyType = quoted.CurrencyType,
                FailureFlags = info.FailureFlags.ToString(),
                // Batch 2 (P0-B): split costs / cooldown / unlock / warning surface kept from the engine.
                MoneyCost = quoted.MoneyCost,
                PopulationCost = quoted.PopulationCost,
                InfluenceCost = quoted.InfluenceCost,
                CooldownDuration = PublicTimer(info.CooldownDuration),
                RemainingCooldown = PublicTimer(info.RemainingCooldown),
                StatusDefinitionName = info.StatusDefinitionName.ToString(),
                EffectDurationTurns=info.StatusInitialDuration>0 ? PublicTimer(info.StatusInitialDuration) : null,
                EffectIsPermanent=info.StatusInitialDuration>0
                    ? (bool?)(info.StatusInitialDuration==Amplitude.Mercury.Data.Simulation.StatusDefinition.Forever) : null,
                IsToggledOn = info.IsToggledOn,
                WarningFlags = info.SettlementActionWarning.ToString()
            };

            var unlock = info.ActionUnlockInfo;
            if (unlock.NeedToBeUnlocked)
            {
                string typeName = unlock.UnlockedByDatatableElementType != null
                    ? unlock.UnlockedByDatatableElementType.Name
                    : string.Empty;
                string elementName = unlock.UnlockedByDatatableElementName.ToString();
                actionDto.UnlockSource = typeName + "|" + elementName + "|" + unlock.UnlockedBySubElementName;
                actionDto.UnlockRequirement = elementName;
            }
            else if (!string.IsNullOrEmpty(quoted.UnlockRequirement) || !string.IsNullOrEmpty(quoted.UnlockSource))
            {
                actionDto.UnlockSource = quoted.UnlockSource;
                actionDto.UnlockRequirement = quoted.UnlockRequirement;
            }
            CityStatusDurations.Apply(actionDto);
            return actionDto;
        }

        private static Dictionary<int, string> BuildExtensionDistrictNameByTile(Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            var map = new Dictionary<int, string>();
            if (worldSnap?.Territories == null)
                return map;
            for (int i = 0; i < worldSnap.Territories.Length; i++)
            {
                var st = worldSnap.Territories[i]?.Settlement;
                if (st?.Districts == null) continue;
                for (int d = 0; d < st.Districts.Length; d++)
                {
                    var dist = st.Districts[d];
                    if (dist.DistrictType != Amplitude.Mercury.Simulation.DistrictTypes.Extension || dist.TileIndex < 0) continue;
                    string dName = dist.ConstructibleDefinition != null ? dist.ConstructibleDefinition.Name.ToString() : string.Empty;
                    if (!string.IsNullOrEmpty(dName))
                        map[dist.TileIndex] = dName;
                }
            }
            return map;
        }
    }
}
