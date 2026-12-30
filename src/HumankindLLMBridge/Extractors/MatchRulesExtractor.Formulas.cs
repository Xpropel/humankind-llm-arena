using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Framework.Simulation.Rpn;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;

namespace HumankindLLMBridge
{
    internal static partial class MatchRulesExtractor
    {
        private static readonly Regex HtmlTagRegex = new Regex(@"</?[A-Za-z][^>]*>", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DevPlaceholderTagRegex = new Regex(@"\[TBD_[A-Za-z0-9_]+\]\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex BracketTokenRegex = new Regex(@"\[([A-Za-z0-9_]+)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex LocKeyTokenRegex = new Regex(@"(?<![A-Za-z0-9])%([A-Za-z][A-Za-z0-9_]*)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DuplicateIconLabelRegex = new Regex(
            @"\b(Food|Industry|Money|Science|Influence|Faith|Stability|War Support|Fame|Turn|Leverage|Resource|Follower|Population|Combat Strength|Attack Range|Movement Speed|Vision Range|Vision Height|Pollution|Stealth|Stealth Detection|Patronage|Territory)\s+\1(s)?\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PascalSplitRegex = new Regex(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex WhitespaceCollapseRegex = new Regex(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DiplomaticMoralWordRegex = new Regex(@"\b(?:War\s+)?Morale?\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly string[] UnresolvedLocKeyPrefixes =
        {
            "DiplomaticMoral_OvertimeInfluenceType_", "DiplomaticMoral_InfluenceType_",
            "DiplomaticMoralOvertimeInfluenceType", "DiplomaticMoralInfluenceType",
            "DiplomaticMoral_", "Effect_UnitPrototype_", "Effect_Unit_", "UnitPrototype_", "Effect_"
        };

        private static readonly MethodInfo MiEffectTranslatorPair = AccessTools.Method(typeof(EffectTranslator), "Translate",
            new[] { typeof(PropertyEffectEvaluation).MakeByRefType(), typeof(EffectPathEvaluation).MakeByRefType() });
        private static readonly MethodInfo MiEffectTranslatorSingle = AccessTools.Method(typeof(EffectTranslator), "Translate",
            new[] { typeof(PropertyEffectEvaluation).MakeByRefType() });

        private static void ExtractDiplomacyAndWarScore(MatchRulesSnapshotDto dto, HashSet<string> referencedRpns)
        {
            var section = new DiplomacyAndWarScoreRulesDto
            {
                DemandWarCost = ReadInt(FiDemandWarCost, null), CapturedCityTerritoryWarScoreValue = ReadInt(FiCapturedCityTerrWarScore, null),
                MoneyPerWarScore = ReadInt(FiMoneyPerWarScore, null), PriceForTerritory = ReadInt(FiPriceForTerritory, null),
                AllOutWarPenaltyNotificationReminderCycle = ReadInt(FiAllOutWarReminder, null),
                DefaultWarSupport = ReadInt(FiDefaultMoralValue, null), MinWarSupport = ReadInt(FiMinMoralValue, null), MaxWarSupport = ReadInt(FiMaxMoralValue, null),
                BaseFormalWarSupportThreshold = ReadPropertyBaseValue(FiFormalWarThreshold), BaseSurpriseWarSupportThreshold = ReadPropertyBaseValue(FiSurpriseWarThreshold),
                BaseLowWarSupportNotificationThreshold = ReadPropertyBaseValue(FiLowMoralNotifyThreshold), BaseAllOutWarStabilityPenaltyMultiplier = ReadPropertyBaseValue(FiAllOutWarStabMult),
                BaseWarScoreGlobalMultiplier = ReadPropertyBaseValue(FiWarScoreGlobalMult), BaseWhitePeaceWarScoreSaved = ReadPropertyBaseValue(FiWhitePeaceSaved),
                BaseWhitePeaceWarScoreSavedWarmonger = ReadPropertyBaseValue(FiWhitePeaceSavedWarmonger), BaseWhitePeaceWarScoreSavedExpansionist = ReadPropertyBaseValue(FiWhitePeaceSavedExpansionist)
            };
            try
            {
                object diplo = FiSbDiploAncillary?.GetValue(null);
                if (diplo != null)
                {
                    section.IsVassalizationDisabled = ReadBool(FiIsVassalizationDisabled, diplo);
                    if (FiSubmissionCostRpn?.GetValue(diplo) is StaticString subRpn && !StaticString.IsNullOrEmpty(subRpn))
                        section.SubmissionCostRpnName = TrackRpn(subRpn.ToString(), referencedRpns);
                }
                for (int i = 0; i < DiploMoralBadgeRpnFields.Length; i++)
                    if (DiploMoralBadgeRpnFields[i]?.GetValue(null) is StaticString badgeRpn && !StaticString.IsNullOrEmpty(badgeRpn))
                        TrackRpn(badgeRpn.ToString(), referencedRpns);

                if (FiDescriptorPerDiploState?.GetValue(null) is StaticString[] stateDescs)
                {
                    for (int i = 0; i < stateDescs.Length; i++)
                    {
                        if (StaticString.IsNullOrEmpty(stateDescs[i])) continue;
                        string stateName = Enum.IsDefined(typeof(DiplomaticStateType), i) ? ((DiplomaticStateType)i).ToString() : "State_" + i;
                        var lines = TranslateAndRecordDescriptor(dto, stateDescs[i].ToString(), "Diplomacy");
                        if (lines.Count > 0) section.DiplomaticStateDescriptors[stateName] = lines;
                    }
                }

                AddStaticDescriptor(dto, section.DiplomaticStateDescriptors, DiploStateWarType, "EffectDiplomacyAllOutWarName", "AllOutWar", "Diplomacy");
                if (FiDiploAbilityFlagToCheck?.GetValue(null) is Array abilityFlags)
                {
                    for (int i = 0; i < abilityFlags.Length; i++)
                    {
                        object entry = abilityFlags.GetValue(i);
                        if (entry == null) continue;
                        Type et = entry.GetType();
                        object flagObj = AccessTools.Field(et, "Flag")?.GetValue(entry);
                        object descObj = AccessTools.Field(et, "DescriptorName")?.GetValue(entry);
                        if (!(descObj is StaticString descSs) || StaticString.IsNullOrEmpty(descSs)) continue;
                        string label = flagObj != null ? flagObj.ToString() : descSs.ToString();
                        var lines = TranslateAndRecordDescriptor(dto, descSs.ToString(), "Diplomacy");
                        if (lines.Count > 0) section.DiplomaticStateDescriptors[label + " (" + descSs.ToString() + ")"] = lines;
                    }
                }
                AddStaticDescriptor(dto, section.DiplomaticStateDescriptors, DiploConsulatHelperType, "DiplomaticRelationBothEmpiresHaveAFunctionalConsulatDescriptorName", "BothHaveConsulate", "Diplomacy");
                AddStaticDescriptor(dto, section.DiplomaticStateDescriptors, DiploConsulatHelperType, "DiplomaticAgreementEffectSphereOfInfluenceBonus", "AgreementSphereOfInfluence", "Diplomacy");
                AddStaticStatus(dto, section.DiplomaticStateDescriptors, DiploConsulatHelperType, "PopulationLossAgreementStatusName", "PopulationLossAgreement", "Diplomacy");
                AddStaticStatus(dto, section.DiplomaticStateDescriptors, DiploConsulatHelperType, "EconomicSanctionStatusName", "EconomicSanction", "Diplomacy");

                var badgeDb = Databases.GetDatabase<DiplomaticBadgeDefinition>(false);
                if (badgeDb != null)
                {
                    foreach (var badge in badgeDb.GetValues().Where(b => b != null).OrderBy(b => b.BadgeType.ToString(), StringComparer.Ordinal))
                    {
                        var bDto = new DiplomaticBadgeRuleDto { DefinitionName = SafeStaticString(badge.Name), BadgeType = badge.BadgeType.ToString() };
                        if (badge.DescriptorReferencesByLevel != null)
                            for (int i = 0; i < badge.DescriptorReferencesByLevel.Length; i++)
                            {
                                string dname = SafeRefName(badge.DescriptorReferencesByLevel[i]);
                                if (string.IsNullOrEmpty(dname)) continue;
                                var lvDto = new DiplomaticBadgeLevelRuleDto { LevelIndex = i + 1, DescriptorName = dname };
                                lvDto.DescriptorLines.AddRange(TranslateAndRecordDescriptor(dto, dname, "Diplomacy"));
                                bDto.Levels.Add(lvDto);
                            }
                        section.Badges.Add(bDto);
                    }
                }
            }
            catch (Exception ex) { dto.Warnings.Add("DiplomacyAndWarScore." + ex.GetType().Name); }
            dto.DiplomacyAndWarScore = section;
        }

        private static void ExtractCultureAndReligion(MatchRulesSnapshotDto dto, HashSet<string> referencedRpns)
        {
            var section = new CultureAndReligionRulesDto();
            try
            {
                object relMgr = FiSbReligionMgr?.GetValue(null);
                if (relMgr != null)
                {
                    section.TenetsAreExclusive = ReadBool(FiTenetAreExclusive, relMgr);
                    if (PiBeliefPropEnabled?.GetValue(relMgr, null) is bool propEn) section.IsBeliefPropagationEnabled = propEn;
                }
            }
            catch (Exception ex) { dto.Warnings.Add("CultureAndReligion.ReligionMgr." + ex.GetType().Name); }

            try
            {
                var osmosisList = new List<CulturalOsmosisDefinition>();
                var osmosisDb = Databases.GetDatabase<CulturalOsmosisDefinition>(false);
                if (osmosisDb != null)
                {
                    var vals = osmosisDb.GetValues();
                    if (vals != null) osmosisList.AddRange(vals.Where(x => x != null));
                }
                if (osmosisList.Count == 0 && FiSbCultureMgr?.GetValue(null) is object cm &&
                    FiCultureOsmosisDef?.GetValue(cm) is CulturalOsmosisDefinition activeOs)
                    osmosisList.Add(activeOs);
                foreach (var os in osmosisList)
                    section.CulturalOsmosis.Add(new CulturalOsmosisRuleDto
                    {
                        DefinitionName = SafeStaticString(os.Name),
                        OsmosisPerTurnRpn = TrackRpn(SafeRefName(os.OsmosisPerTurnReference), referencedRpns),
                        OsmosisThresholdRpn = TrackRpn(SafeRefName(os.OsmosisThresholdReference), referencedRpns),
                        ResearchBoostOnDiscardRpn = TrackRpn(SafeRefName(os.ResearchBoostOnDiscardReference), referencedRpns),
                        ScienceToMoneyExact = NativeValue.Exact(os.ScienceToMoney),
                        TechnologyForSaleCooldown = os.TechnologyForSaleCooldown,
                        CivicsShakedownCooldown = os.CivicsShakedownCooldown
                    });
            }
            catch (Exception ex) { dto.Warnings.Add("CultureAndReligion.Osmosis." + ex.GetType().Name); }

            try
            {
                CulturalProximityDefinition[] proxDefs = Databases.GetDatabase<CulturalProximityDefinition>(false)?.GetValues();
                if (proxDefs == null || proxDefs.Length == 0)
                    proxDefs = FiDeptDevCulturalProximities?.GetValue(null) as CulturalProximityDefinition[];
                if (proxDefs != null)
                    foreach (var pr in proxDefs.Where(x => x != null).OrderBy(x => x.RangeMin))
                    {
                        var pDto = new CulturalProximityRuleDto
                        {
                            DefinitionName = SafeStaticString(pr.Name),
                            RangeMin = NativeValue.Reading(pr.RangeMin), RangeMax = NativeValue.Reading(pr.RangeMax),
                            RangeMinType = pr.RangeMinType.ToString(), RangeMaxType = pr.RangeMaxType.ToString()
                        };
                        TranslateRefArray(dto, pr.AmbassyDescriptorReferences, null, pDto.EmbassyDescriptorLines, "Culture");
                        TranslateRefArray(dto, pr.TerritoryDescriptorReferences, null, pDto.TerritoryDescriptorLines, "Culture");
                        section.CulturalProximityBrackets.Add(pDto);
                    }
            }
            catch (Exception ex) { dto.Warnings.Add("CultureAndReligion.CulturalProximity." + ex.GetType().Name); }

            try
            {
                var seenBeliefs = new HashSet<string>(StringComparer.Ordinal);
                AddBeliefsFromDatabase(Databases.GetDatabase<ReligiousBeliefDefinition>(false), section.BeliefTypes, seenBeliefs);
                AddBeliefsFromDatabase(Databases.GetDatabase<CulturalBeliefDefinition>(false), section.BeliefTypes, seenBeliefs);
                AddBeliefsFromDatabase(Databases.GetDatabase<BeliefTypeDefinition>(false), section.BeliefTypes, seenBeliefs);

                var tenetTierDb = Databases.GetDatabase<TenetTierDefinition>(false);
                if (tenetTierDb != null)
                    foreach (var tt in tenetTierDb.GetValues().Where(x => x != null && !x.IsObsolete).OrderBy(x => x.Tier))
                        section.TenetTiers.Add(new TenetTierRuleDto
                        {
                            DefinitionName = SafeStaticString(tt.Name), Tier = tt.Tier,
                            FollowersThresholdRpnName = TrackRpn(SafeRefName(tt.FollowersThresholdRpnReference), referencedRpns)
                        });
            }
            catch (Exception ex) { dto.Warnings.Add("CultureAndReligion.Beliefs." + ex.GetType().Name); }
            dto.CultureAndReligion = section;
        }

        private static void AddBeliefsFromDatabase<T>(IDatabase<T> db, List<BeliefTypeRuleDto> target, HashSet<string> seen) where T : BeliefTypeDefinition
        {
            if (db == null) return;
            foreach (var b in db.GetValues().Where(x => x != null))
            {
                string name = SafeStaticString(b.Name);
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                var rel = b as ReligiousBeliefDefinition;
                target.Add(new BeliefTypeRuleDto
                {
                    DefinitionName = name, IsReligious = rel != null,
                    PropagationPower = NativeValue.Reading(b.PropagationPower),
                    PropagationDistanceCutoff = NativeValue.Reading(b.PropagationDistanceCutoff),
                    AmountOfExtraHoldValueToConvertTerritory = NativeValue.Reading(b.AmountOfExtraHoldValueToConvertTerritory),
                    NumberOfTurnToUnclaimedTerritory = b.NumberOfTurnToUnclaimedTerritory,
                    NumberOfTurnToConvertCamp = b.NumberOfTurnToConvertCamp, NumberOfTurnToConvertCity = b.NumberOfTurnToConvertCity,
                    NumberOfTurnToConvertOwnCamp = b.NumberOfTurnToConvertOwnCamp, NumberOfTurnToConvertOwnCity = b.NumberOfTurnToConvertOwnCity,
                    FirstReligionPopulationThreshold = rel != null ? (int?)rel.FirstReligionPopulationThreshold : null,
                    ReformationDuration = rel != null ? (int?)rel.ReformationDuration : null
                });
            }
        }

        private static void ExtractTradeAndMinors(MatchRulesSnapshotDto dto, HashSet<string> referencedRpns)
        {
            var section = new TradeAndMinorsRulesDto();
            try
            {
                var resDb = Databases.GetDatabase<ResourceDefinition>(false);
                if (resDb != null)
                    foreach (var r in resDb.GetValues().Where(x => x != null).OrderBy(x => x.EraOfApparition).ThenBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                        section.Resources.Add(new ResourceRuleDto
                        {
                            DefinitionName = SafeStaticString(r.Name), LocalizedName = CleanRichText(LocalizationResolver.Localize(r.Name)),
                            ResourceType = r.ResourceType.ToString(), EraOfApparition = r.EraOfApparition,
                            NeedToBeUnlocked = r.NeedToBeUnlocked, TradeBaseLicenceCost = r.TradeBaseLicenceCost
                        });

                var luxDb = Databases.GetDatabase<LuxuryCategoryDefinition>(false);
                if (luxDb != null)
                    foreach (var lux in luxDb.GetValues().Where(x => x != null).OrderBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                    {
                        var lDto = new LuxuryCategoryRuleDto { DefinitionName = SafeStaticString(lux.Name), LocalizedName = CleanRichText(LocalizationResolver.Localize(lux.Name)) };
                        if (lux.ResourceTypes != null)
                            for (int i = 0; i < lux.ResourceTypes.Length; i++) lDto.ResourceTypes.Add(lux.ResourceTypes[i].ToString());
                        TranslateRefArray(dto, lux.DescriptorReferences, null, lDto.DescriptorLines, "Trade");
                        TranslateRefArray(dto, lux.WondrousDescriptorReferences, null, lDto.WondrousDescriptorLines, "Trade");
                        section.LuxuryCategories.Add(lDto);
                    }
            }
            catch (Exception ex) { dto.Warnings.Add("TradeAndMinors.Resources." + ex.GetType().Name); }

            try
            {
                var patDb = Databases.GetDatabase<PatronageDefinition>(false);
                if (patDb != null)
                    foreach (var pat in patDb.GetValues().Where(x => x != null))
                    {
                        var pDto = new PatronageRuleDto { DefinitionName = SafeStaticString(pat.Name), NumberOfNonCenteredIdeologicalAxes = pat.NumberOfNonCenteredIdeologicalAxes };
                        if (pat.OrderedPatronageGroups != null)
                            for (int i = 0; i < pat.OrderedPatronageGroups.Length; i++)
                            {
                                var grp = pat.OrderedPatronageGroups[i];
                                var gDto = new PatronageGroupRuleDto
                                {
                                    Index = i, SwayBulkCap = grp.SwayBulkCap, SwayShareCapExact = NativeValue.Exact(grp.SwayShareCap),
                                    Permission = NativeFlags.Describe(grp.Permission), CanAutomaticalyEnactTreatyLost = grp.CanAutomaticalyEnactTreatyLost
                                };
                                AddSingleDesc(dto, grp.Descriptor, gDto.DescriptorLines, "Minors");
                                pDto.Groups.Add(gDto);
                            }
                        if (pat.Treaties != null)
                            foreach (var tref in pat.Treaties)
                            {
                                var tr = tref.GetDatatableElement<MinorPatronageTreaty>();
                                if (tr == null) continue;
                                var tDto = new PatronageTreatyRuleDto
                                {
                                    DefinitionName = SafeStaticString(tr.Name), Treaty = tr.Treaty.ToString(), GroupIndex = (int)tr.GroupIndex,
                                    Permission = NativeFlags.Describe(tr.Permission), CostRpnName = TrackRpn(SafeRefName(tr.CostRPN), referencedRpns)
                                };
                                AddSingleDesc(dto, tr.Descriptor, tDto.DescriptorLines, "Minors");
                                pDto.Treaties.Add(tDto);
                            }
                        AddTrackedRpn(pDto.RpnReferences, "TradeResourcePatronageStockGain", pat.TradeResourcePatronageStockGainRPN, referencedRpns);
                        AddTrackedRpn(pDto.RpnReferences, "RentArmyPatronageStockGain", pat.RentArmyPatronageStockGainRPN, referencedRpns);
                        AddTrackedRpn(pDto.RpnReferences, "TradeResourceLifeGain", pat.TradeResourceLifeGainRPN, referencedRpns);
                        AddTrackedRpn(pDto.RpnReferences, "RentArmyLifeGain", pat.RentArmyLifeGainRPN, referencedRpns);
                        AddTrackedRpn(pDto.RpnReferences, "MerchantInvestExtractorPatronageStockGain", pat.MerchantInvestExtractorPatronageStockGainRPN, referencedRpns);
                        AddTrackedRpn(pDto.RpnReferences, "MerchantInvestExtractorLifeGain", pat.MerchantInvestExtractorLifeGainRPN, referencedRpns);
                        AddSingleDesc(dto, pat.BaseRelationDescriptor, pDto.BaseRelationDescriptorLines, "Minors");
                        AddSingleDesc(dto, pat.SameReligionDescriptor, pDto.SameReligionDescriptorLines, "Minors");
                        AddSingleDesc(dto, pat.InSphereOfInfluenceDescriptor, pDto.InSphereOfInfluenceDescriptorLines, "Minors");
                        section.PatronageDefinitions.Add(pDto);
                    }
            }
            catch (Exception ex) { dto.Warnings.Add("TradeAndMinors.Patronage." + ex.GetType().Name); }

            try
            {
                object minorMgr = FiSbMinorFactionMgr?.GetValue(null);
                if (minorMgr != null)
                {
                    section.GlobalMaxMinorFactionFactor = ReadFloat(FiMinorMaxFactor, minorMgr);
                    section.TotalMaxFactionCount = ReadInt(FiMinorTotalMax, minorMgr);
                    section.MaxNumberOfFactionSpawnsPerTurn = ReadInt(FiMinorMaxSpawnsPerTurn, minorMgr);
                    if (FiMinorCurrentEraDef?.GetValue(minorMgr) is MinorFactionEraDefinition activeEra)
                        section.ActiveMinorEraRule = BuildMinorEraRule(activeEra);
                }

                foreach (var me in EnumerateLiveMinorFactionEras())
                    section.MinorEraRules.Add(BuildMinorEraRule(me));
            }
            catch (Exception ex) { dto.Warnings.Add("TradeAndMinors.MinorEras." + ex.GetType().Name); }
            dto.TradeAndMinors = section;
        }

        private static List<MinorFactionEraDefinition> EnumerateLiveMinorFactionEras()
        {
            var byKey = new Dictionary<string, MinorFactionEraDefinition>(StringComparer.Ordinal);
            MinorFactionEraDefinition[] fromDb = Databases.GetDatabase<MinorFactionEraDefinition>(false)?.GetValues();
            AddMinorEras(byKey, fromDb);
            object minorMgr = FiSbMinorFactionMgr?.GetValue(null);
            if (minorMgr != null)
            {
                if (FiMinorEraDefsArray?.GetValue(minorMgr) is MinorFactionEraDefinition[] fromMgr)
                    AddMinorEras(byKey, fromMgr);
                if (FiMinorCurrentEraDef?.GetValue(minorMgr) is MinorFactionEraDefinition active)
                    AddMinorEras(byKey, new[] { active });
            }
            return byKey.Values.OrderBy(x => x.EraIndex).ThenBy(x => SafeStaticString(x.Name), StringComparer.Ordinal).ToList();
        }

        private static void AddMinorEras(Dictionary<string, MinorFactionEraDefinition> target, MinorFactionEraDefinition[] items)
        {
            if (items == null) return;
            for (int i = 0; i < items.Length; i++)
            {
                var me = items[i];
                if (me == null) continue;
                string key = SafeStaticString(me.Name) ?? ("Era_" + me.EraIndex.ToString(CultureInfo.InvariantCulture));
                if (!target.ContainsKey(key)) target[key] = me;
            }
        }

        private static HumanSpawnerDefinition SafeGetHumanSpawner(MinorFactionEraDefinition def, bool violent)
        {
            if (def == null) return null;
            try { return violent ? def.ViolentHumanSpawnerDefinition : def.PeacefulHumanSpawnerDefinition; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static CrisisSpawnerDefinition SafeGetCrisisSpawner(MinorFactionEraDefinition def)
        {
            if (def == null) return null;
            try { return def.ViolentCrisisSpawnerDefinition; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static MinorEraRuleDto BuildMinorEraRule(MinorFactionEraDefinition def)
        {
            if (def == null) return null;
            var peaceful = SafeGetHumanSpawner(def, false);
            var violent = SafeGetHumanSpawner(def, true);
            var crisis = SafeGetCrisisSpawner(def);
            return new MinorEraRuleDto
            {
                DefinitionName = SafeStaticString(def.Name), EraIndex = def.EraIndex,
                MinorFactionDensity = NativeValue.Reading(def.MinorFactionDensity),
                MinorFactionStartingTurn = def.MinorFactionStartingTurn,
                MaxNumberOfMinorFactionSpawnInPercent = NativeValue.Reading(def.MaxNumberOfMinorFactionSpawnInPercent),
                PatronageBaseEraCost = def.PatronageBaseEraCost, CanSpawnOnNewContinents = def.CanSpawnOnNewContinents,
                CanSpawnOnIslands = def.CanSpawnOnIslands,
                PeacefulStartingCityPopulation = peaceful != null ? (int?)peaceful.StartingCityPopulation : null,
                PeacefulTimeBeforeEvolveToCity = peaceful != null ? (int?)peaceful.TimeBeforeEvolveToCity : null,
                ViolentStartingCityPopulation = violent != null ? (int?)violent.StartingCityPopulation : null,
                ViolentTimeBeforeEvolveToCity = violent != null ? (int?)violent.TimeBeforeEvolveToCity : null,
                CrisisPublicOrderThreshold = crisis != null ? (int?)crisis.CrisisPublicOrderThreshold : null
            };
        }

        private static string SafeStaticString(StaticString value)
        {
            if (StaticString.IsNullOrEmpty(value)) return null;
            string s = value.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        private static string SafeRefName(DatatableElementReference reference) => SafeStaticString(reference.ElementName);

        private static void AddRefNames(DatatableElementReference[] refs, List<string> target)
        {
            if (refs == null || target == null) return;
            for (int i = 0; i < refs.Length; i++)
                if (SafeRefName(refs[i]) is string name) target.Add(name);
        }

        private static string TrackRpn(string rpnName, HashSet<string> referencedRpns)
        {
            if (!string.IsNullOrEmpty(rpnName) && referencedRpns != null) referencedRpns.Add(rpnName);
            return rpnName;
        }

        private static void AddTrackedRpn(Dictionary<string, string> target, string label, DatatableElementReference reference, HashSet<string> referencedRpns)
        {
            string name = TrackRpn(SafeRefName(reference), referencedRpns);
            if (!string.IsNullOrEmpty(name)) target[label] = name;
        }

        private static void AddSingleDesc(MatchRulesSnapshotDto dto, DatatableElementReference reference, List<string> lines, string category)
        {
            string name = SafeRefName(reference);
            if (!string.IsNullOrEmpty(name)) lines.AddRange(TranslateAndRecordDescriptor(dto, name, category));
        }

        private static void TranslateRefArray(MatchRulesSnapshotDto dto, DatatableElementReference[] refs, List<string> names, List<string> lines, string category)
        {
            if (refs == null) return;
            for (int i = 0; i < refs.Length; i++)
            {
                string dname = SafeRefName(refs[i]);
                if (string.IsNullOrEmpty(dname)) continue;
                names?.Add(dname);
                lines?.AddRange(TranslateAndRecordDescriptor(dto, dname, category));
            }
        }

        private static void AddStaticDescriptor(MatchRulesSnapshotDto dto, Dictionary<string, List<string>> target, Type ownerType, string fieldName, string displayKey, string category = "BaseDescriptor")
        {
            if (Field(ownerType, fieldName)?.GetValue(null) is StaticString ss && !StaticString.IsNullOrEmpty(ss))
            {
                var lines = TranslateAndRecordDescriptor(dto, ss.ToString(), category);
                if (lines.Count > 0) target[displayKey + " (" + ss.ToString() + ")"] = lines;
            }
        }

        private static void AddStaticStatus(MatchRulesSnapshotDto dto, Dictionary<string, List<string>> target, Type ownerType, string fieldName, string displayKey, string category = "CombatStatus")
        {
            if (Field(ownerType, fieldName)?.GetValue(null) is StaticString statusKey && !StaticString.IsNullOrEmpty(statusKey))
            {
                var lines = TranslateStatusDescriptor(dto, statusKey, category);
                if (lines.Count > 0) target[displayKey + " (" + statusKey.ToString() + ")"] = lines;
            }
        }

        private static List<string> TranslateStatusDescriptor(MatchRulesSnapshotDto dto, StaticString statusName, string category)
        {
            var result = new List<string>();
            if (StaticString.IsNullOrEmpty(statusName)) return result;
            var statusDb = Databases.GetDatabase<StatusDefinition>(false);
            if (statusDb != null && statusDb.TryGetValue(statusName, out StatusDefinition statusDef) && statusDef != null)
            {
                string descName = SafeRefName(statusDef.Descriptor);
                if (!string.IsNullOrEmpty(descName)) result.AddRange(TranslateAndRecordDescriptor(dto, descName, category));
            }
            return result;
        }

        private static bool IsInternalDebugDescriptor(string descriptorName) =>
            !string.IsNullOrEmpty(descriptorName) &&
            (descriptorName.StartsWith("Cheat_", StringComparison.OrdinalIgnoreCase) ||
             descriptorName.StartsWith("Debug_", StringComparison.OrdinalIgnoreCase));

        private static List<string> TranslateAndRecordDescriptor(MatchRulesSnapshotDto dto, string descriptorName, string category)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(descriptorName) || IsInternalDebugDescriptor(descriptorName)) return lines;
            if (dto.RuleDescriptors.TryGetValue(descriptorName, out LiveRuleDescriptorDto existing) && existing?.Lines != null)
            {
                lines.AddRange(existing.Lines);
                return lines;
            }
            lines = ResolveDescriptorLines(descriptorName, out string localizedName);
            if (lines.Count > 0 || !string.IsNullOrEmpty(localizedName))
                dto.RuleDescriptors[descriptorName] = new LiveRuleDescriptorDto
                {
                    Key = descriptorName, Category = category, LocalizedName = localizedName, Lines = new List<string>(lines)
                };
            return lines;
        }

        private static List<string> ResolveDescriptorLines(string descriptorName, out string localizedName)
        {
            var lines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            localizedName = null;
            var evalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
            if (evalDb != null && evalDb.TryGetValue(new StaticString(descriptorName), out DescriptorEvaluation eval) && eval != null)
            {
                localizedName = CleanRichText(eval.LocalizedName);
                if (eval.PropertyEffectEvaluations != null)
                    for (int i = 0; i < eval.PropertyEffectEvaluations.Length; i++)
                    {
                        PropertyEffectEvaluation pe = eval.PropertyEffectEvaluations[i];
                        string line = CleanRichText(pe.TranslationCache);
                        if (string.IsNullOrEmpty(line) && !pe.IsRPNFormula)
                        {
                            if (MiEffectTranslatorPair != null && eval.EffectPathEvaluations != null &&
                                pe.EffectIndex >= 0 && pe.EffectIndex < eval.EffectPathEvaluations.Length)
                                try { line = CleanRichText(MiEffectTranslatorPair.Invoke(null, new object[] { pe, eval.EffectPathEvaluations[pe.EffectIndex] }) as string); } catch { CaptureDiagnostics.Unavailable(); }
                            if (string.IsNullOrEmpty(line) && MiEffectTranslatorSingle != null)
                                try { line = CleanRichText(MiEffectTranslatorSingle.Invoke(null, new object[] { pe }) as string); } catch { CaptureDiagnostics.Unavailable(); }
                        }
                        if (string.IsNullOrEmpty(line) && pe.IsRPNFormula)
                            line = TryDecompileSinglePropertyEffect(descriptorName, pe.EffectIndex, pe.PropertyEffectIndex);
                        if (string.IsNullOrEmpty(line)) line = CleanRichText(FormatPropertyEffectEvaluationFallback(pe));
                        if (!string.IsNullOrEmpty(line) && seen.Add(line)) lines.Add(line);
                    }
            }
            if (lines.Count == 0)
                foreach (string fb in DecompileDescriptorFallbackLines(descriptorName))
                    if (!string.IsNullOrEmpty(fb) && seen.Add(fb)) lines.Add(fb);
            return lines;
        }

        private static string TryDecompileSinglePropertyEffect(string descriptorName, int effectIndex, int propertyEffectIndex)
        {
            if (string.IsNullOrEmpty(descriptorName) || effectIndex < 0 || propertyEffectIndex < 0) return null;
            var descDb = Databases.GetDatabase<Descriptor>(false);
            if (descDb == null || !descDb.TryGetValue(new StaticString(descriptorName), out Descriptor desc) ||
                desc?.Effects == null || effectIndex >= desc.Effects.Length) return null;
            Effect eff = desc.Effects[effectIndex];
            if (eff.PropertyEffects == null || propertyEffectIndex >= eff.PropertyEffects.Length) return null;
            return FormatDescriptorPropertyEffect(desc, eff, eff.PropertyEffects[propertyEffectIndex]);
        }

        internal static List<string> DecompileDescriptorFallbackLines(string descriptorName)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(descriptorName)) return result;
            var descDb = Databases.GetDatabase<Descriptor>(false);
            if (descDb == null || !descDb.TryGetValue(new StaticString(descriptorName), out Descriptor desc) || desc?.Effects == null)
                return result;
            for (int i = 0; i < desc.Effects.Length; i++)
            {
                Effect eff = desc.Effects[i];
                if (eff.PropertyEffects == null) continue;
                for (int j = 0; j < eff.PropertyEffects.Length; j++)
                    if (FormatDescriptorPropertyEffect(desc, eff, eff.PropertyEffects[j]) is string cleaned) result.Add(cleaned);
            }
            return result;
        }

        private static string FormatDescriptorPropertyEffect(Descriptor desc, Effect eff, PropertyEffect pe)
        {
            if (pe == null || string.IsNullOrEmpty(pe.TargetProperty)) return null;
            string expr = DecompileRawStacks(pe.RpnOperationStack, pe.ConstantStack, pe.PropertyLocalName, null,
                desc.StartingType != null ? desc.StartingType.Name : null, null, null);
            if (string.IsNullOrEmpty(expr)) return null;
            string pathScope = eff.Path.PropertyToFollow != null && eff.Path.PropertyToFollow.Length > 0
                ? " on " + string.Join(".", eff.Path.PropertyToFollow) : string.Empty;
            return CleanRichText(FormatOperationLine(pe.TargetProperty, pe.ToTargetOperation, expr) + pathScope);
        }

        internal static string FormatPropertyEffectEvaluationFallbackClean(PropertyEffectEvaluation pe) =>
            CleanRichText(FormatPropertyEffectEvaluationFallback(pe));

        private static string FormatPropertyEffectEvaluationFallback(PropertyEffectEvaluation pe)
        {
            string prop = SafeStaticString(pe.TargetPropertyName);
            if (string.IsNullOrEmpty(prop)) return null;
            decimal? val = !pe.IsRPNFormula ? NativeValue.Exact(pe.Value) : (decimal?)null;
            string valStr = val.HasValue ? FormatDecimal(val.Value) : (pe.IsRPNFormula ? "<RPN>" : "unknown");
            string factor = SafeStaticString(pe.ValueFactorPropertyName);
            if (!string.IsNullOrEmpty(factor)) valStr = valStr + " * " + factor;
            return FormatOperationLine(prop, pe.Operation, valStr);
        }

        private static string FormatOperationLine(string prop, Operation op, string valueExpr)
        {
            switch (op)
            {
                case Operation.Add: return prop + " +" + valueExpr;
                case Operation.Sub: return prop + " -" + valueExpr;
                case Operation.Mult: return prop + " *" + valueExpr;
                case Operation.Div: return prop + " /" + valueExpr;
                case Operation.Percent: return prop + " +" + valueExpr + "%";
                case Operation.Max: return prop + " = Max(" + prop + ", " + valueExpr + ")";
                case Operation.Min: return prop + " = Min(" + prop + ", " + valueExpr + ")";
                default: return prop + " [" + op + "] " + valueExpr;
            }
        }

        private static void ExtractAllLiveRpnFormulas(MatchRulesSnapshotDto dto, HashSet<string> referencedRpns)
        {
            try
            {
                var rpnDb = Databases.GetDatabase<RpnDefinition>(false);
                if (rpnDb == null) { dto.Warnings.Add("Formulas.RpnDatabaseUnavailable"); return; }
                var allRpns = rpnDb.GetValues();
                if (allRpns == null) return;

                foreach (var rpn in allRpns.Where(r => r != null).OrderBy(r => SafeStaticString(r.Name), StringComparer.Ordinal))
                {
                    string key = SafeStaticString(rpn.Name);
                    if (string.IsNullOrEmpty(key)) continue;
                    var usedVars = new List<string>();
                    string targetType = rpn.TargetType != null ? rpn.TargetType.Name : rpn.TargetTypeName;
                    string sourceType = rpn.SourceType != null ? rpn.SourceType.Name : rpn.SourceTypeName;
                    string infix = DecompileRawStacks(rpn.RpnOperationStack, rpn.ConstantStack, rpn.PropertyLocalNameStack,
                        rpn.VariableNameStack, targetType, sourceType, usedVars);
                    if (string.IsNullOrEmpty(infix)) continue;

                    dto.Formulas[key] = new LiveRpnFormulaDto
                    {
                        Key = key, Category = ClassifyFormulaCategory(key, referencedRpns != null && referencedRpns.Contains(key)),
                        InfixFormula = infix, Variables = usedVars, TargetType = targetType, SourceType = sourceType,
                        Note = string.IsNullOrWhiteSpace(rpn.Note) ? null : rpn.Note.Trim()
                    };
                }
            }
            catch (Exception ex) { dto.Warnings.Add("Formulas." + ex.GetType().Name); }
        }

        private struct InfixNode { public string Text; public int Precedence; }

        private static string DecompileRawStacks(
            Operation[] ops, FixedPoint[] constants, string[] props, string[] vars,
            string targetType, string sourceType, List<string> usedVariables)
        {
            if (ops == null || ops.Length == 0)
            {
                if (constants != null && constants.Length > 0 && NativeValue.Exact(constants[0]) is decimal c0)
                    return FormatDecimal(c0);
                if (props != null && props.Length > 0 && !string.IsNullOrEmpty(props[0]))
                {
                    string sym = FormatSymbol(props[0], targetType);
                    RecordUnique(usedVariables, sym);
                    return sym;
                }
                return null;
            }

            bool hasTargetOp = false;
            bool hasSourceOp = false;
            for (int i = 0; i < ops.Length; i++)
            {
                if (ops[i] == Operation.GetPropertyFromTarget) hasTargetOp = true;
                else if (ops[i] == Operation.GetPropertyFromSource) hasSourceOp = true;
            }

            var stack = new Stack<InfixNode>();
            int cIdx = 0, pIdx = 0, vIdx = 0;
            for (int i = 0; i < ops.Length; i++)
            {
                Operation op = ops[i];
                switch (op)
                {
                    case Operation.GetFromConstantValue:
                    {
                        string text = constants != null && cIdx < constants.Length && NativeValue.Exact(constants[cIdx]) is decimal v
                            ? FormatDecimal(v) : "unknown";
                        cIdx++;
                        stack.Push(new InfixNode { Text = text, Precedence = 100 });
                        break;
                    }
                    case Operation.GetPropertyFromTarget:
                    case Operation.GetPropertyFromSource:
                    case Operation.GetPropertyFromWorld:
                    {
                        string raw = props != null && pIdx < props.Length ? props[pIdx] : "Property";
                        pIdx++;
                        string scope = ResolveRpnEntityScope(op, targetType, sourceType, hasTargetOp, hasSourceOp);
                        string sym = FormatSymbol(raw, scope);
                        RecordUnique(usedVariables, sym);
                        stack.Push(new InfixNode { Text = sym, Precedence = 100 });
                        break;
                    }
                    case Operation.GetFromVariable:
                    {
                        string raw = vars != null && vIdx < vars.Length ? vars[vIdx] : "Variable";
                        vIdx++;
                        RecordUnique(usedVariables, raw);
                        stack.Push(new InfixNode { Text = raw, Precedence = 100 });
                        break;
                    }
                    case Operation.Add:
                    case Operation.Sub:
                    case Operation.Mult:
                    case Operation.Div:
                    case Operation.Pow:
                    case Operation.Max:
                    case Operation.Min:
                    {
                        if (stack.Count < 2) return null;
                        InfixNode rhs = stack.Pop();
                        InfixNode lhs = stack.Pop();
                        stack.Push(CombineBinary(lhs, rhs, op));
                        break;
                    }
                    default:
                        return null;
                }
            }
            return stack.Count > 0 ? stack.Peek().Text : null;
        }

        private static InfixNode CombineBinary(InfixNode lhs, InfixNode rhs, Operation op)
        {
            if (op == Operation.Max) return new InfixNode { Text = "Max(" + lhs.Text + ", " + rhs.Text + ")", Precedence = 100 };
            if (op == Operation.Min) return new InfixNode { Text = "Min(" + lhs.Text + ", " + rhs.Text + ")", Precedence = 100 };

            int prec; string token; bool rightAssoc = false;
            switch (op)
            {
                case Operation.Add: prec = 1; token = " + "; break;
                case Operation.Sub: prec = 1; token = " - "; break;
                case Operation.Mult: prec = 2; token = " * "; break;
                case Operation.Div: prec = 2; token = " / "; break;
                case Operation.Pow: prec = 3; token = " ^ "; rightAssoc = true; break;
                default: prec = 2; token = " ? "; break;
            }
            string leftText = (lhs.Precedence < prec || (rightAssoc && lhs.Precedence == prec)) ? "(" + lhs.Text + ")" : lhs.Text;
            bool needRightParens = rhs.Precedence < prec || (!rightAssoc && rhs.Precedence == prec && (op == Operation.Sub || op == Operation.Div));
            string rightText = needRightParens ? "(" + rhs.Text + ")" : rhs.Text;
            return new InfixNode { Text = leftText + token + rightText, Precedence = prec };
        }

        private static string ResolveRpnEntityScope(Operation op, string targetType, string sourceType, bool hasTargetOp, bool hasSourceOp)
        {
            if (op == Operation.GetPropertyFromWorld) return "World";
            bool sameType = !string.IsNullOrEmpty(targetType) && !string.IsNullOrEmpty(sourceType) &&
                string.Equals(targetType, sourceType, StringComparison.Ordinal);
            if (op == Operation.GetPropertyFromSource)
                return sameType || string.IsNullOrEmpty(sourceType) ? "Source" : "Source(" + sourceType + ")";
            if (sameType) return "Target";
            if (hasSourceOp) return !string.IsNullOrEmpty(targetType) ? "Target(" + targetType + ")" : "Target";
            return targetType;
        }

        private static string FormatSymbol(string rawProp, string scope) =>
            string.IsNullOrEmpty(rawProp) ? "Property" : (!string.IsNullOrEmpty(scope) ? scope + "." + rawProp : rawProp);

        private static void RecordUnique(List<string> list, string item)
        {
            if (list != null && !string.IsNullOrEmpty(item) && !list.Contains(item)) list.Add(item);
        }

        private static string FormatDecimal(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        internal static string CleanRichText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string text = ResolveLocTokens(raw);
            text = text.Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ");
            text = HtmlTagRegex.Replace(text, string.Empty);
            text = DevPlaceholderTagRegex.Replace(text, string.Empty);
            text = BracketTokenRegex.Replace(text, match => MapIconToken(match.Groups[1].Value));
            text = WhitespaceCollapseRegex.Replace(text, " ").Trim();
            text = DuplicateIconLabelRegex.Replace(text, "$1$2");
            text = Regex.Replace(text, @"\bPop\s+Population\b", "Population", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            text = WhitespaceCollapseRegex.Replace(text, " ").Trim();
            return text.Length == 0 ? null : text;
        }

        private static string ResolveLocTokens(string input)
        {
            string current = input;
            for (int pass = 0; pass < 2; pass++)
            {
                if (current.IndexOf('%') < 0) break;
                bool changed = false;
                string next = LocKeyTokenRegex.Replace(current, match =>
                {
                    string key = match.Value;
                    string resolved = TryResolveLocalizationKey(key);
                    if (!string.IsNullOrEmpty(resolved))
                    {
                        changed = true;
                        return resolved;
                    }
                    changed = true;
                    return HumanizeUnresolvedLocKey(match.Groups[1].Value);
                });
                current = next;
                if (!changed) break;
            }
            return current;
        }

        private static string TryResolveLocalizationKey(string key)
        {
            string[] candidates = new[] { key, key + "Title", key + "Description" };
            for (int i = 0; i < candidates.Length; i++)
            {
                string val = LocalizationResolver.LocalizeKey(candidates[i], string.Empty);
                if (!string.IsNullOrEmpty(val) && !val.StartsWith("%", StringComparison.Ordinal) &&
                    !string.Equals(val, candidates[i], StringComparison.Ordinal))
                    return val;
            }
            return null;
        }

        internal static string HumanizeUnresolvedLocKey(string rawKey)
        {
            if (string.IsNullOrEmpty(rawKey)) return string.Empty;
            string s = rawKey;
            bool isDiplomaticMoral = s.StartsWith("DiplomaticMoral", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < UnresolvedLocKeyPrefixes.Length; i++)
                if (s.StartsWith(UnresolvedLocKeyPrefixes[i], StringComparison.Ordinal))
                {
                    s = s.Substring(UnresolvedLocKeyPrefixes[i].Length);
                    break;
                }
            if (s.EndsWith("_Description", StringComparison.Ordinal) && s.Length > "_Description".Length) s = s.Substring(0, s.Length - "_Description".Length);
            else if (s.EndsWith("Description", StringComparison.Ordinal) && s.Length > "Description".Length) s = s.Substring(0, s.Length - "Description".Length);
            else if (s.EndsWith("_Title", StringComparison.Ordinal) && s.Length > "_Title".Length) s = s.Substring(0, s.Length - "_Title".Length);
            else if (s.EndsWith("Title", StringComparison.Ordinal) && s.Length > "Title".Length) s = s.Substring(0, s.Length - "Title".Length);
            s = WhitespaceCollapseRegex.Replace(PascalSplitRegex.Replace(s.Replace('_', ' '), " "), " ").Trim();
            if (isDiplomaticMoral) s = DiplomaticMoralWordRegex.Replace(s, "War Support");
            return WhitespaceCollapseRegex.Replace(s, " ").Trim();
        }

        private static string MapIconToken(string token)
        {
            switch (token)
            {
                case "FoodColored": case "Food": return "Food";
                case "IndustryColored": case "Industry": return "Industry";
                case "MoneyColored": case "Money": return "Money";
                case "ScienceColored": case "Science": return "Science";
                case "CultureColored": case "Culture": case "InfluenceColored": case "Influence": return "Influence";
                case "FaithColored": case "Faith": return "Faith";
                case "PublicOrderColored": case "PublicOrder": return "Stability";
                case "Morale": case "MoraleColored": return "War Support";
                case "PopulationColored": case "Population": return "Population";
                case "CombatStrength": return "Combat Strength";
                case "AttackRange": return "Attack Range";
                case "MovementSpeed": return "Movement Speed";
                case "VisionRange": return "Vision Range";
                case "VisionHeight": return "Vision Height";
                case "StealthValue": return "Stealth";
                case "StealthDetection": return "Stealth Detection";
                case "PollutionColored": case "Pollution": return "Pollution";
                case "FameColored": case "Fame": return "Fame";
                case "LeverageColored": case "Leverage": return "Leverage";
                case "MinorSway": return "Patronage";
                case "Workplace": return "Workplace slot";
                case "Turn": return "Turn";
                case "Territory": return "Territory";
                case "ResourceAll": return "Resource";
                case "Bulletpoint": case "BulletPoint": return string.Empty;
                default:
                    return token.StartsWith("EmpireSymbol", StringComparison.Ordinal) ? "your empire" : token.Replace("Colored", string.Empty);
            }
        }

        private static string ClassifyFormulaCategory(string key, bool isReferenced)
        {
            string k = key.ToLowerInvariant();
            if (k.Contains("buyout") || (k.Contains("cost") && (k.Contains("production") || k.Contains("money") || k.Contains("influence") || k.Contains("civic"))))
                return "Economy & Buyouts";
            if (k.Contains("settle") || k.Contains("attach") || k.Contains("absorb") || k.Contains("outpost") || k.Contains("territory") || k.Contains("extension") || k.Contains("district"))
                return "Territory & Expansion";
            if (k.Contains("erastar") || k.Contains("era_") || k.Contains("tech") || k.Contains("science") || k.Contains("catchup") || k.Contains("curiosity"))
                return "Era Stars & Tech";
            if (k.Contains("stability") || k.Contains("publicorder") || k.Contains("growth") || k.Contains("population") || k.Contains("revolution"))
                return "Stability & Growth";
            if (k.Contains("osmosis") || k.Contains("culture") || k.Contains("cultural"))
                return "Culture & Osmosis";
            if (k.Contains("religion") || k.Contains("tenet") || k.Contains("faith") || k.Contains("follower"))
                return "Religion & Tenets";
            if (k.Contains("war") || k.Contains("moral") || k.Contains("surrender") || k.Contains("submission") || k.Contains("grievance") || k.Contains("diplom") || k.Contains("leverage"))
                return "Diplomacy & War";
            if (k.Contains("patronage") || k.Contains("minor") || k.Contains("assimilat") || k.Contains("rent") || k.Contains("trade") || k.Contains("deposit"))
                return "Trade & Minors";
            if (k.Contains("battle") || k.Contains("unit") || k.Contains("veterancy") || k.Contains("experience") || k.Contains("combat") || k.Contains("siege") || k.Contains("hunt") || k.Contains("forest") || k.Contains("reservist"))
                return "Combat & Units";
            return isReferenced ? "Match Rules" : "Other";
        }
    }
}
