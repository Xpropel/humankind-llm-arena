using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Options;
using Amplitude.Mercury.Simulation;
using Amplitude.UI;
using HumankindArena.Contracts;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AITerritory = Amplitude.Mercury.Interop.AI.Entities.Territory;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // The banner and the diplomatic screen both use the native leaderboard
        // setting. A missing service or unreadable option cannot grant visibility.
        private static bool? ReadFameLeaderboard(EmpireCompleteHumanView view)
        {
            try
            {
                var options=Services.GetService<IGameOptionsService>();
                if (options!=null && options.TryParseBoolOption(GameOptionsManager.FameLeaderboardName,out bool enabled))
                    return enabled;
            }
            catch (Exception error)
            {
                view.DiagnosticsWarnings.Add("FameLeaderboard."+error.GetType().Name);
                return null;
            }
            view.DiagnosticsWarnings.Add("FameLeaderboard.OptionUnavailable");
            return null;
        }

        private static void ExtractDomain1Meta(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            Amplitude.Mercury.Interop.GameSnapshot.Data uiGameData,
            EmpireInfo? uiInfo,
            int? exploreBits,
            int? visBits,
            int? detectBits,
            bool hasL1Meta,
            MetaEraL1Facts.MetaAndEconomyL1Reading l1Meta)
        {
            var m = view.Meta;
            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex != me.EmpireIndex) uiInfo = null;
            m.BridgeVersion = Plugin.PluginVersion;
            m.GameId = SandboxAccess.GameId;
            m.Turn = gameSnap.Turn;
            m.SandboxFrame = gameSnap.SandboxFrame;
            m.SandboxStateName = gameSnap.CurrentSandboxStateName ?? string.Empty;
            m.GameSpeedMultiplier = NativeValue.Reading(gameSnap.GameSpeedMultiplier);
            m.WorldWidth = worldSnap.WorldWidth;
            m.WorldHeight = worldSnap.WorldHeight;
            m.WorldWrap = worldSnap.WorldWrap;
            // The host overview retains the seed for match management. A player snapshot must
            // never provide a way to reconstruct unrevealed terrain.
            m.WorldSeed = null;
            m.CapturedAtUtc = SnapshotSyncHook.NextCapturedAtUtc();

            m.EmpireIndex = me.EmpireIndex;
            m.NumberOfMajorEmpires = SandboxAccess.NumberOfMajorEmpires ?? gameSnap.MajorEmpires?.Length ??
                throw new SnapshotSyncHook.SnapshotUnavailableException();
            m.EmpireGuid = me.SimulationEntityGUID;
            m.EmpireName = me.EmpireName ?? string.Empty;
            m.PersonaName = me.PersonaName ?? string.Empty;
            m.PrimaryColor = me.PrimaryColor ?? string.Empty;
            m.Difficulty = me.GameDifficulty.ToString();
            m.IsAlive = me.IsAlive;
            m.IsControlledByHuman = me.IsControlledByHuman;
            m.IsReady = (hasL1Meta ? l1Meta.IsReady : null) ?? uiInfo?.IsReady;
            m.IsLockedByMandatories = (hasL1Meta ? l1Meta.IsLockedByMandatories : null) ?? uiInfo?.IsLockedByMandatories;
            m.IsInBattle = (hasL1Meta ? l1Meta.IsInBattle : null) ?? uiInfo?.IsInBattle;
            m.RevolutionState = SandboxLegalityAccess.ReadRevolutionState(me.EmpireIndex);
            m.IsInRevolution = (hasL1Meta ? l1Meta.IsInRevolution : null) ?? uiInfo?.IsInRevolution;
            ReadOwnCityControl(view,gameSnap);
            m.EmpireEndGameStatus = hasL1Meta && !string.IsNullOrEmpty(l1Meta.EmpireEndGameStatus)
                ? l1Meta.EmpireEndGameStatus
                : (uiInfo.HasValue ? uiInfo.Value.EmpireEndGameStatus.ToString() : string.Empty);
            m.GlobalEndGameStatus = ResolveLiveGlobalEndGameStatus(gameSnap);
            // The AI snapshot may include a private or inactive era condition. Bind it with the public rules.

            m.ExplorationBits = exploreBits;
            m.VisibilityBits = visBits;
            m.DetectionBits = detectBits;

            m.OwnFameExact = NativeValue.Exact(me.Fame);
            m.OwnFame = (float?)m.OwnFameExact;
            m.FameLeaderboardEnabled=ReadFameLeaderboard(view);
            bool showBoard=m.FameLeaderboardEnabled==true;
            m.OwnFameRank = showBoard
                ? (MetaEraL1Facts.TryReadFameRank(me.EmpireIndex, m.NumberOfMajorEmpires, out int l1OwnRank)
                    ? (int?)l1OwnRank
                    : GetFameRank(gameSnap, me.EmpireIndex, uiInfo))
                : null;
            m.FameGainBonus = hasL1Meta && l1Meta.HasFameGainBonus
                ? l1Meta.FameGainBonus
                : (uiInfo.HasValue ? NativeValue.Number(uiInfo.Value.FameGainBonus) : null);
            // The rank trend is the viewer's only. A stale UI frame must not overwrite the current rank.
            FameRankingEmpireInfo? ownRankInfo = null;
            if (showBoard)
            {
                if (MetaEraL1Facts.TryReadFameRankingInfo(me.EmpireIndex, out var l1RankInfo))
                    ownRankInfo = l1RankInfo;
                else
                {
                    var ranks = UISnapshots.FameSnapshot?.PresentationData?.FameRankingInfos;
                    if (ranks != null && me.EmpireIndex >= 0 && me.EmpireIndex < ranks.Length)
                        ownRankInfo = ranks[me.EmpireIndex];
                }
            }
            if (showBoard && ownRankInfo.HasValue)
            {
                var own = ownRankInfo.Value;
                if (own.MajorEmpireIndex == me.EmpireIndex && own.CurrentFameRank == m.OwnFameRank &&
                    own.TurnWhenRankHasBeenSet >= 0 && own.TurnWhenRankHasBeenSet <= m.Turn)
                {
                    var facts = m.EmpireInfo;
                    facts.RankSinceTurn = own.TurnWhenRankHasBeenSet;
                    MetaEraFameWarnings.AppendBaselineRankWarning(facts.Warnings, own.IsBaseLineSet(), own.BaseLineFameRank, own.CurrentFameRank);
                    if (own.IsBaseLineSet() && own.BaseLineFameRank >= 0 &&
                        own.BaseLineFameRank < m.NumberOfMajorEmpires &&
                        own.TurnWhenBaseLineRankHasBeenSet >= 0 && own.TurnWhenBaseLineRankHasBeenSet <= m.Turn)
                    {
                        facts.FameTrend = own.CurrentFameTrend.ToString();
                        facts.BaselineRank = own.BaseLineFameRank;
                        facts.BaselineTurn = own.TurnWhenBaseLineRankHasBeenSet;
                    }
                }
            }

            // Known fame standings (self + empires we have met / have embassies with)
            if (gameSnap.MajorEmpires != null)
            {
                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var other = gameSnap.MajorEmpires[i];
                    if (other == null || other.EmpireIndex != i) continue;
                    bool isSelf = other.EmpireIndex == me.EmpireIndex;
                    bool known = isSelf || (IsEmpireKnownTo(me, other.EmpireIndex) &&
                        me.EmbassiesByEmpireIndex[other.EmpireIndex].OtherEmpireIndex == other.EmpireIndex);
                    if (!known) continue;

                    int? standingRank = null;
                    if (showBoard)
                    {
                        if (MetaEraL1Facts.TryReadFameRank(other.EmpireIndex, m.NumberOfMajorEmpires, out int l1OtherRank))
                            standingRank = l1OtherRank;
                        else
                        {
                            var otherUi = TryGetEmpireInfo(uiGameData, other.EmpireIndex);
                            standingRank = GetFameRank(gameSnap, other.EmpireIndex, otherUi);
                        }
                    }
                    m.KnownFameStandings.Add(new FameStandingDto
                    {
                        EmpireIndex = other.EmpireIndex,
                        EmpireName = other.EmpireName ?? string.Empty,
                        PersonaName = other.PersonaName ?? string.Empty,
                        CurrentFactionName = other.FactionName.ToString(),
                        EraIndex = other.EraDefinitionIndex,
                        EraStarsCount = other.NumberOfEraStars,
                        EraStarsRequired = other.NumberOfEraStarsRequired,
                        FameExact = showBoard || isSelf ? NativeValue.Exact(other.Fame) : null,
                        Fame = showBoard || isSelf ? NativeValue.Number(other.Fame) : null,
                        Rank = standingRank,
                        IsAlive = other.IsAlive,
                        IsSelf = isSelf
                    });
                }
            }

            // Explicit mandatory blockers (Round 12 BUG 2.2: filter NoUI & Civics narrative events via
            // ReadNarrativeMenu so non-UI / civic-unlock notices never create false turn-end deadlocks).
            var neSnap = AISnapshots.NarrativeEvents;
            if (HasPendingMandatoryNarrativeChoice(neSnap, me.EmpireIndex))
            {
                m.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
                {
                    Category = "NarrativeEvent",
                    ReferenceId = "pending_narrative",
                    Description = "One or more narrative events require a choice."
                });
            }

            if (me.EmbassiesByEmpireIndex != null)
            {
                for (int i = 0; i < me.EmbassiesByEmpireIndex.Length; i++)
                {
                    var emb = me.EmbassiesByEmpireIndex[i];
                    if (emb == null || !DiplomaticViewerRules.BoundContact(me.EmpireIndex,i,
                        emb.OwnerEmpireIndex,emb.OtherEmpireIndex,emb.IsKnown)) continue;
                    if (emb.AnyEnforcedDemand)
                    {
                        m.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
                        {
                            Category = "EnforcedDemand",
                            ReferenceId = emb.OtherEmpireIndex.ToString(),
                            Description = $"Pending enforced diplomatic demand with empire {emb.OtherEmpireIndex}."
                        });
                    }
                    // Diplomacy extraction checks the actual editor and status
                    // before reporting the native forced-surrender reminder.
                }
            }

            var battleSnap = AISnapshots.Battle;
            if (battleSnap?.Battles != null)
            {
                int bCount = Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
                for (int i = 0; i < bCount; i++)
                {
                    var b = battleSnap.Battles[i];
                    // v0.6.7 (C-C1): passive Siege AND SiegeContinued are owned by siege_command and are
                    // multi-turn non-blocking; neither may become an ActiveBattle mandatory blocker.
                    // Round 12 (BUG 2.2): BattleRepository.ReadyForTurnFinishCompletion also skips
                    // WaitingSandboxTurnBegin (10) and pre-Start (< BattleState.Start: None/Initialized).
                    if (!b.IsFinished && (b.Participates(me.EmpireIndex) ||
                        IsBattleContender(b.SimulationEntityGUID, me.EmpireIndex)) &&
                        b.State >= BattleState.Start &&
                        b.State != BattleState.WaitingSandboxTurnBegin &&
                        b.State != BattleState.Siege && b.State != BattleState.SiegeContinued)
                    {
                        m.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
                        {
                            Category = "ActiveBattle",
                            ReferenceId = b.SimulationEntityGUID.ToString(),
                            Description = $"Active battle ({b.State}) involving empire {me.EmpireIndex}."
                        });
                    }
                }
            }

            // Batch 2 (P0-B): viewer-empire action locks (AI MajorEmpire.ActionFailureFlags, own snapshot
            // only). Powers the "buy_territory LOCKED: ActionLocked" style diagnostics.
            PopulateBlockedEmpireActions(m, me);
        }

        // Mirrors SocietyWondersEventsExtractor.ReadNarrativeMenu: excludes NoUI and Civics narrative
        // events (neither opens a player choice menu or locks Turn End in engine) while staying
        // conservative if the narrative pool or category database read is incomplete.
        private static bool HasPendingMandatoryNarrativeChoice(NarrativeEventsSnapshot neSnap, int viewerEmpireIndex)
        {
            if (neSnap == null || viewerEmpireIndex < 0) return false;
            var pool = neSnap.NarrativeEventInfo;
            if (pool.Data == null || pool.Length < 0)
                return neSnap.AnyPendingChoice(viewerEmpireIndex);
            bool complete = pool.Length <= pool.Data.Length;
            int count = Math.Min(pool.Length, pool.Data.Length);
            IDatabase<NarrativeEventDefinition> defDb = null;
            for (int i = 0; i < count; i++)
            {
                var info = pool.Data[i];
                if (info.PoolAllocationIndex < 0 || info.EmpireIndex != viewerEmpireIndex || info.Choice != -1)
                    continue;
                NarrativeEventDefinition def = (neSnap.DataPerInfo != null && i < neSnap.DataPerInfo.Length)
                    ? neSnap.DataPerInfo[i].Definition
                    : null;
                if (def == null && !StaticString.IsNullOrEmpty(info.NarrativeEventDefinitionName))
                {
                    if (defDb == null)
                        defDb = Databases.GetDatabase<NarrativeEventDefinition>(false);
                    if (defDb != null)
                        defDb.TryGetValue(info.NarrativeEventDefinitionName, out def);
                }
                bool? menu = ReadNarrativeMenu(info, i, viewerEmpireIndex, def);
                if (menu == true) return true;
                if (!menu.HasValue) complete = false;
            }
            return !complete && neSnap.AnyPendingChoice(viewerEmpireIndex);
        }

        private static readonly ViewerCultureChoiceTimeline CultureChoiceTimeline = new ViewerCultureChoiceTimeline();

        private static void ExtractDomain2EraAndCulture(
            EmpireCompleteHumanView view,
            AIEmpire me,
            EmpireInfo? uiInfo)
        {
            var ec = view.EraAndCulture;
            if (uiInfo.HasValue && (uiInfo.Value.EmpireIndex != me.EmpireIndex ||
                uiInfo.Value.EraIndex!=me.EraDefinitionIndex ||
                uiInfo.Value.CurrentFactionDefinitionName!=me.FactionName))uiInfo=null;
            ec.CurrentEraIndex = me.EraDefinitionIndex;
            ec.CurrentEraName = MetaEraL1Facts.TryReadCurrentEraName(
                me.EmpireIndex, (ulong)me.SimulationEntityGUID, me.EraDefinitionIndex, out string l1EraName)
                ? l1EraName
                : (uiInfo.HasValue ? uiInfo.Value.EraDefinitionName.ToString() : string.Empty);
            ec.CurrentFactionName = me.FactionName.ToString();
            ec.CurrentFactionLocalizedName = LocalizationResolver.Localize(me.FactionName);
            ec.AffinityOrientation = me.FactionOrientation.ToString();
            // The department and the UI copy publish a name and confirmation bit together.
            // Never splice a current button into the preceding reservation during a refresh.
            var development=CultureReadings.Read(me.EmpireIndex,me.EraDefinitionIndex);
            StaticString? name=development.NextName;
            bool? confirmed=development.IsConfirmed;
            if (!name.HasValue || !confirmed.HasValue)
            {
                if (uiInfo.HasValue && uiInfo.Value.EraIndex==me.EraDefinitionIndex &&
                    uiInfo.Value.CurrentFactionDefinitionName==me.FactionName)
                {
                    name=uiInfo.Value.NextFactionName;
                    confirmed=uiInfo.Value.IsNextFactionConfirmed;
                    view.DiagnosticsWarnings.Add("CultureChoice.UiFallback");
                }
                development.CanCancel=development.CanConfirm=null;
            }
            ec.HasChosenNextFaction = me.HasChosenNextFaction;
            ec.HasNextFactionCatalog = me.NextFactionInfo != null;
            ec.NeedsPrehistoricTraitChoice = (me.MiscFlags & EmpireMiscFlags.NeedPrehistoricTraitChoice) != 0;
            if (!ViewerCultureChoiceTimeline.Matches(me.HasChosenNextFaction,name?.ToString(),confirmed))
            {
                view.DiagnosticsWarnings.Add("CultureChoice.FrameSkew");
                name=null;
                confirmed=null;
                development.CanCancel=development.CanConfirm=null;
            }
            ec.NextFactionName = name?.ToString();
            ec.IsNextFactionConfirmed = confirmed;
            ec.NextFactionChoice = new NextFactionChoiceDto
            {
                NextFactionName = ec.NextFactionName,
                NextFactionDisplayName = name.HasValue && !StaticString.IsNullOrEmpty(name.Value)
                    ? LocalizationResolver.Localize(name.Value) : null,
                IsChosen = me.HasChosenNextFaction,
                IsConfirmed = ec.IsNextFactionConfirmed,
                CanConfirm = development.CanConfirm,
                CanCancel = development.CanCancel
            };
            int observed = CultureChoiceTimeline.Observe(SnapshotSyncHook.CacheKey, me.EmpireIndex, ec.CurrentEraIndex,
                ec.HasChosenNextFaction && ec.IsNextFactionConfirmed==false ? ec.NextFactionName : null, view.Meta.Turn);
            if (observed >= 0) ec.NextFactionChoice.FirstObservedPendingTurn = observed;
            ec.EraStarsEarned = me.NumberOfEraStars;
            ec.EraStarsRequired = me.NumberOfEraStarsRequired;
            ec.LockedEraStarsCount = me.NumberOfLockedEraStars;
            ec.IsNextEraUnlocked = development.EraUnlocked;
            ec.UnlockedFactionCount = development.UnlockedCount;
            ec.CulturalEraStarFameMultiplier = NativeValue.Number(me.CulturalEraStarFameMultiplier);
            ec.CulturalEraStarFameMultiplierExact = NativeValue.Exact(me.CulturalEraStarFameMultiplier);

            if (MetaEraL1Facts.TryReadHistoricalFactionNames(
                    me.EmpireIndex, (ulong)me.SimulationEntityGUID, me.EraDefinitionIndex, me.FactionName, me, out var l1History))
            {
                ec.HistoricalFactionNames.AddRange(l1History);
            }
            else if (uiInfo.HasValue && uiInfo.Value.FactionDefinitionNames != null)
            {
                for (int i = 0; i < uiInfo.Value.FactionDefinitionNames.Length; i++)
                {
                    var fn = uiInfo.Value.FactionDefinitionNames[i];
                    if (!StaticString.IsNullOrEmpty(fn))
                        ec.HistoricalFactionNames.Add(fn.ToString());
                }
            }

            if (me.LegacyTraits != null)
            {
                for (int i = 0; i < me.LegacyTraits.Count; i++)
                {
                    var tr = me.LegacyTraits[i];
                    if (DefinitionDatabaseResolver.VisibleFactionTrait(tr))
                        ec.LegacyTraitNames.Add(tr.Name.ToString());
                }
            }

            // CopyMajorEmpire copies FactionName and Faction from the same
            // native definition. Only this seat's matched current card can
            // supply its own items without a next-era menu.
            var card=me.Faction;
            bool current=me.EmpireIndex==view.Meta.EmpireIndex && card!=null &&
                !StaticString.IsNullOrEmpty(me.FactionName) && card.Name==me.FactionName;
            if (current && card.EmblematicExtensionDefinitions!=null)
            {
                var quarters=new List<string>();
                foreach (var quarter in card.EmblematicExtensionDefinitions)
                {
                    if (quarter==null || StaticString.IsNullOrEmpty(quarter.Name)) { quarters=null;break; }
                    quarters.Add(quarter.Name.ToString());
                }
                ec.CurrentEmblematicQuarterNames=quarters;
            }
            if (current && me.Faction.EmblematicUnitDefinitions != null)
            {
                for (int i = 0; i < me.Faction.EmblematicUnitDefinitions.Length; i++)
                {
                    var u = me.Faction.EmblematicUnitDefinitions[i];
                    if (u != null)
                        ec.EmblematicUnitNames.Add(u.Name.ToString());
                }
            }

            ExtractEraStarProgress(ec, me, uiInfo, view.Meta.Turn, view.DiagnosticsWarnings);
            if (MetaEraL1Facts.TryReadEraStarCatchupInfo(
                    me.EmpireIndex, (ulong)me.SimulationEntityGUID, me.EraDefinitionIndex, out var l1Catchup))
            {
                if (!StaticString.IsNullOrEmpty(l1Catchup.EraStarCatchupDefinitionName))
                    view.Meta.EmpireInfo.EraStarCatchupInfos.Add(BuildEraStarCatchupDto(ref l1Catchup, view.Meta.Turn));
            }
            else if (uiInfo.HasValue)
            {
                var catchup=uiInfo.Value.EraStarCatchupInfo;
                if (!StaticString.IsNullOrEmpty(catchup.EraStarCatchupDefinitionName))
                    view.Meta.EmpireInfo.EraStarCatchupInfos.Add(BuildEraStarCatchupDto(ref catchup,view.Meta.Turn));
            }

            // Next era culture options (v0.6.5 P1 / SRC-040: also fill LegacyTrait + Emblematic
            // name/description facts from the static L4 FactionDefinition/UIMapper tables).
            if (me.NextFactionInfo != null)
            {
                for (int i = 0; i < me.NextFactionInfo.Length; i++)
                {
                    var nf = me.NextFactionInfo[i];
                    if (StaticString.IsNullOrEmpty(nf.FactionDefinitionName)) continue;
                    var option = new NextCultureOptionDto
                    {
                        FactionName = nf.FactionDefinitionName.ToString(),
                        LocalizedName = LocalizationResolver.Localize(nf.FactionDefinitionName),
                        Orientation = nf.GameplayOrientation.ToString(),
                        EraIndex = nf.EraIndex,
                        Status = nf.Status.ToString(),
                        IsAvailable = nf.Status == FactionStatus.Unlocked
                    };
                    PopulateNextCultureOptionFacts(option, nf.FactionDefinitionName.ToString(), view.DiagnosticsWarnings);
                    ec.NextEraCultureOptions.Add(option);
                }
                if (me.EmpireIndex==view.Meta.EmpireIndex) CultureReadings.ReadCultureLocks(view);
            }
            else if (me.EmpireIndex==view.Meta.EmpireIndex)
            {
                // Era 6 seats and pre-unlock turns have NextFactionInfo == null; still scan own B5 orphaned locks.
                CultureReadings.ReadOwnOrphanedCultureLocks(view);
            }

            ExtractAffinityStatus(ec, me);
            ec.CurrentEraLegacyTooltipTraits=CurrentLegacySource.Observe(view,me);
        }

        private static void ExtractAffinityStatus(EraAndCultureState ec, AIEmpire me)
        {
            string orient = me.FactionOrientation.ToString();
            ec.AffinityStatus["Orientation"] = orient;
            void Timer(string name, int value)
            {
                if (NativeValue.FiniteTurns(value).HasValue) ec.AffinityStatus[name] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            void Quote(string name, decimal? price)
            {
                if (price >= 0) ec.AffinityStatus[name] = price.Value.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
            }

            if (me.FarmerAffinityInfo.IsCurrentlyActive || string.Equals(orient, "Farmer", StringComparison.OrdinalIgnoreCase))
            {
                var f = me.FarmerAffinityInfo;
                int cd = f.FarmerAffinityCooldown;
                // The complete generic tooltip comes from one synchronized row. Per-target
                // current validation and costs are read separately in AffinityTargets.
                decimal? cost = NativeValue.ExactPrice(f.FarmerAffinityInfluenceCost);
                string flags = f.StealPopulation.FailureFlags.ToString();
                Timer("CooldownTurns", cd);
                Quote("InfluenceCost", cost);
                ec.AffinityStatus["FailureFlags"] = flags;
            }
            else if (me.CulturalAffinityInfo.IsCurrentlyActive ||
                     string.Equals(orient, "Aesthete", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(orient, "Cultural", StringComparison.OrdinalIgnoreCase))
            {
                var c = me.CulturalAffinityInfo;
                var flags = c.CulturalAffinityAction.FailureFlags;
                if (AffinitySource.CulturalQuoteRead(flags))
                {
                    Timer("CooldownTurns", c.CultureAffinityCooldown);
                    Quote("MoneyCost", NativeValue.ExactPrice(c.CultureAffinityActionCost));
                }
                ec.AffinityStatus["FailureFlags"] = flags.ToString();
            }
            else if (me.MilitaristAffinityInfo.IsCurrentlyActive || AffinityGuard.Current(orient)==AffinityGuard.Militarist)
            {
                var ml = me.MilitaristAffinityInfo;
                int cd = ml.RaiseReservistCooldown;
                Timer("CooldownTurns", cd);
                Quote("PopCost", AffinitySource.ReservistPrice(ml));
                ec.AffinityStatus["FailureFlags"] = ml.RaiseReservistArmy.FailureFlags.ToString();
            }
            else if (me.ExpansionistAffinityInfo.IsCurrentlyActive || string.Equals(orient, "Expansionist", StringComparison.OrdinalIgnoreCase))
            {
                var ex = me.ExpansionistAffinityInfo;
                // Synchronize returns at IL_0035/0058 before either of these slots is written.
                if (ex.IsCurrentlyActive && (ex.ArmyStealTerritory.FailureFlags & AffinityActionFailureFlags.NoArmySelected)==0)
                {
                    Timer("CooldownTurns", ex.Cooldown);
                    ec.AffinityStatus["IsStealingTerritory"] = ex.IsArmyStealingTerritory.ToString();
                }
                ec.AffinityStatus["FailureFlags"] = ex.ArmyStealTerritory.FailureFlags.ToString();
            }
            else if (me.MerchantAffinityInfo.IsCurrentlyActive || string.Equals(orient, "Merchant", StringComparison.OrdinalIgnoreCase))
            {
                var mc = me.MerchantAffinityInfo;
                // The banner attaches its integer amount only to an unready
                // investment. Attach it to the matching live meter in InvestorQuotes.
                ec.AffinityStatus["FailureFlags"] = mc.InvestmentActionInfo.FailureFlags.ToString();
            }
            else if (me.DiplomatAffinityInfo.IsCurrentlyActive || string.Equals(orient, "Diplomat", StringComparison.OrdinalIgnoreCase))
            {
                var dp = me.DiplomatAffinityInfo;
                Timer("CooldownTurns", dp.Cooldown);
                Timer("DurationTurns", dp.Duration);
                ec.AffinityStatus["FailureFlags"] = dp.DiplomatAffinityAction.FailureFlags.ToString();
            }
            else if (string.Equals(orient, "Builder", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(orient, "Scientist", StringComparison.OrdinalIgnoreCase))
            {
                ExtractCityToggledAffinityStatus(ec, me, orient, Timer);
            }
        }

        private static void ExtractDomain3Economy(
            EmpireCompleteHumanView view,
            AIEmpire me,
            EmpireInfo? uiInfo,
            bool hasL1Econ,
            MetaEraL1Facts.MetaAndEconomyL1Reading l1Econ)
        {
            var e = view.Economy;
            if (uiInfo.HasValue && uiInfo.Value.EmpireIndex != me.EmpireIndex) uiInfo = null;
            e.FixedPointScale=FixedPoint.One.Raw;
            e.MoneyStockRaw=NativeValue.Present(me.MoneyStock)?me.MoneyStock.Raw:(int?)null;
            e.MoneyStockExact=NativeValue.Exact(me.MoneyStock);
            e.MoneyStock=(float?)e.MoneyStockExact;
            e.MoneyNetExact = NativeValue.Exact(me.MoneyNet);
            e.MoneyNet = (float?)e.MoneyNetExact;
            e.UnitCollectionUpkeepExact = NativeValue.Exact(me.UnitCollectionUpkeep);
            e.UnitCollectionUpkeep = (float?)e.UnitCollectionUpkeepExact;

            e.InfluenceStockRaw=NativeValue.Present(me.InfluenceStock)?me.InfluenceStock.Raw:(int?)null;
            e.InfluenceStockExact=NativeValue.Exact(me.InfluenceStock);
            e.InfluenceStock=(float?)e.InfluenceStockExact;
            e.InfluenceNetExact = NativeValue.Exact(me.InfluenceNet);
            e.InfluenceNet = (float?)e.InfluenceNetExact;
            // Use the synchronized viewer ledger. Never infer freshness from a positive amount.
            e.CulturalInfluenceCityCapUpkeep = NativeValue.Number(me.CulturalInfluenceCityCapUpkeep);
            if (!e.CulturalInfluenceCityCapUpkeep.HasValue && hasL1Econ && l1Econ.HasCityCapUpkeep)
                e.CulturalInfluenceCityCapUpkeep = l1Econ.CulturalInfluenceCityCapUpkeep;
            if (!e.CulturalInfluenceCityCapUpkeep.HasValue && uiInfo.HasValue)
                e.CulturalInfluenceCityCapUpkeep = NativeValue.Number(uiInfo.Value.CulturalInfluenceCityCapUpkeep);

            e.ResearchNetExact = NativeValue.Exact(me.ResearchNet);
            e.ResearchNet = (float?)e.ResearchNetExact;
            e.SwayStockExact = NativeValue.Exact(me.SwayStock);
            e.SwayStock = (float?)e.SwayStockExact;
            if (!float.IsNaN(me.Stability) && !float.IsInfinity(me.Stability)) e.Stability = NativeValue.Reading(me.Stability);
            e.PublicOrderCrisisThreshold = NativeValue.Reading(me.PublicOrderCrisisThreshold);
            e.PublicOrderEcstaticThreshold = NativeValue.Reading(me.PublicOrderEcstaticThreshold);
            e.AllOutWarStabilityPenaltyExact = NativeValue.Exact(me.AllOutWarStabilityPenalty);
            e.AllOutWarStabilityPenalty = (float?)e.AllOutWarStabilityPenaltyExact;
            if (hasL1Econ && l1Econ.HasRevolutionPointStock)
                e.RevolutionPointStock = l1Econ.RevolutionPointStock;
            else if (uiInfo.HasValue)
                e.RevolutionPointStock = NativeValue.Number(uiInfo.Value.RevolutionPointStock);
            if (hasL1Econ && l1Econ.HasRevolutionPointNet)
                e.RevolutionPointNet = l1Econ.RevolutionPointNet;
            else if (uiInfo.HasValue)
                e.RevolutionPointNet = NativeValue.Number(uiInfo.Value.RevolutionPointNet);

            e.CityCap = me.CityCap;
            e.CityCountingTowardCap = me.CityCountingTowardCap;
            e.ConsecutiveTurnsWithExtraCities = me.ConsecutiveTurnEndedWithExtraCities;
            e.CanAttachCamps = me.CanAttachCamps;
            e.TotalCitiesPopulation = me.TotalCitiesPopulation;
            e.TotalArmiesPopulation = me.TotalArmiesPopulation;
            e.TotalPopulationAndUnitsExact = SandboxAccess.TryReadMajorEmpireSumOfPopulationAndUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);
            e.TotalUnitsCountExact = SandboxAccess.TryReadMajorEmpireSumOfUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);
            e.AgentHardCapExact = NativeValue.Exact(me.AgentHardCap);
            e.AgentHardCap = (float?)e.AgentHardCapExact;

            e.PollutionEnabled = me.PollutionEnabled;
            e.EmpirePollutionStock = NativeValue.Number(me.PollutionStock);
            e.EmpirePollutionStockExact = NativeValue.Exact(me.PollutionStock);
            if (LateWarL1Pools.TryReadViewerEmpirePollutionNet(me.EmpireIndex, out FixedPoint l1ViewerPollNet))
            {
                e.EmpirePollutionNetExact = NativeValue.Exact(l1ViewerPollNet);
                e.EmpirePollutionNet = (float?)e.EmpirePollutionNetExact;
            }
            else
            {
                e.EmpirePollutionNet = NativeValue.Number(me.PollutionNet);
                e.EmpirePollutionNetExact = NativeValue.Exact(me.PollutionNet);
            }

            if (LateWarL1Pools.TryReadGlobalPollutionSummary(out var l1Poll))
            {
                e.GlobalPollutionStock = NativeValue.Number(l1Poll.PollutionStock);
                e.GlobalPollutionStockExact = NativeValue.Exact(l1Poll.PollutionStock);
                e.GlobalPollutionNet = NativeValue.Number(l1Poll.PollutionNet);
                e.GlobalPollutionNetExact = NativeValue.Exact(l1Poll.PollutionNet);
                e.GlobalLowPollutionThreshold = NativeValue.Number(l1Poll.LowStatusPollutionThreshold);
                e.GlobalLowPollutionThresholdExact = NativeValue.Exact(l1Poll.LowStatusPollutionThreshold);
                e.GlobalEndGamePollutionThreshold = NativeValue.Number(l1Poll.EndGamePollutionThreshold);
                e.GlobalEndGamePollutionThresholdExact = NativeValue.Exact(l1Poll.EndGamePollutionThreshold);
                e.TopPolluterEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, l1Poll.TopPolluterEmpireIndex);
            }
            else if (AISnapshots.Pollution != null)
            {
                var pollSnap = AISnapshots.Pollution;
                e.GlobalPollutionStock = NativeValue.Number(pollSnap.PollutionStock);
                e.GlobalPollutionStockExact = NativeValue.Exact(pollSnap.PollutionStock);
                e.GlobalPollutionNet = NativeValue.Number(pollSnap.PollutionNet);
                e.GlobalPollutionNetExact = NativeValue.Exact(pollSnap.PollutionNet);
                e.GlobalLowPollutionThreshold = NativeValue.Number(pollSnap.LowStatusPollutionThreshold);
                e.GlobalLowPollutionThresholdExact = NativeValue.Exact(pollSnap.LowStatusPollutionThreshold);
                e.GlobalEndGamePollutionThreshold = NativeValue.Number(pollSnap.EndGamePollutionThreshold);
                e.GlobalEndGamePollutionThresholdExact = NativeValue.Exact(pollSnap.EndGamePollutionThreshold);
                int top = pollSnap.TopPolluterEmpireIndex;
                e.TopPolluterEmpireIndex = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, top);
            }

            // Synchronous L1 Sandbox.MajorEmpires + PollutionManager.WorldAtmosphere.TopPolluter primary,
            // with AISnapshots.Game.MajorEmpires + AISnapshots.Pollution secondary and lagging
            // UISnapshots.PollutionSnapshot as guarded fallback only when neither synchronous source is available.
            if (LateWarL1Pools.TryReadGlobalPollutionParticipants(view.Meta, e.TopPolluterEmpireIndex, out var l1PollParticipants))
            {
                e.GlobalPollutionParticipants.AddRange(l1PollParticipants);
            }
            else if (LateWarL1Pools.TryReadAiPollutionParticipants(view.Meta, AISnapshots.Game?.MajorEmpires, e.TopPolluterEmpireIndex, out var aiPollParticipants))
            {
                e.GlobalPollutionParticipants.AddRange(aiPollParticipants);
            }
            else
            {
                var uiPollData = UISnapshots.PollutionSnapshot?.PresentationData;
                if (uiPollData != null && uiPollData.PollutionParticipants != null)
                {
                    int topIdx = DiplomaticViewerRules.KnownMajorOrUnknown(
                        view.Meta,
                        uiPollData.TopPolluterIndex >= 0 ? uiPollData.TopPolluterIndex : e.TopPolluterEmpireIndex);
                    for (int pi = 0; pi < uiPollData.PollutionParticipants.Length; pi++)
                    {
                        var part = uiPollData.PollutionParticipants[pi];
                        if (!DiplomaticViewerRules.KnowsMajor(view.Meta, part.EmpireIndex)) continue;
                        e.GlobalPollutionParticipants.Add(new GlobalPollutionParticipantDto
                        {
                            EmpireIndex = part.EmpireIndex,
                            PollutionStock = NativeValue.Number(part.PollutionStock),
                            PollutionNet = NativeValue.Number(part.PollutionNet),
                            IsTopPolluter = topIdx >= 0 && part.EmpireIndex == topIdx
                        });
                    }
                }
            }

            e.ExtractedStrategicsCount = me.NumberOfExtractedStrategics;
            e.ExtractedLuxuriesCount = me.NumberOfExtractedLuxuries;

            // Exact unmodified engine property breakdowns (human UI hover tooltips)
            e.MoneyBreakdown = SandboxAccess.ExtractPropertyBreakdown(me.SimulationEntityGUID, "MoneyNet");
            // The native empire property breakdown ignores a modifier with exactly zero
            // Gain before reading its descriptor. Balances and other zeros are independent.
            e.MoneyBreakdown?.RemoveAll(x=>x?.GainExact==0m);
            e.InfluenceBreakdown = SandboxAccess.ExtractPropertyBreakdown(me.SimulationEntityGUID, "InfluenceNet");
            e.ScienceBreakdown = SandboxAccess.ExtractPropertyBreakdown(me.SimulationEntityGUID, "ResearchNet");
            e.FaithBreakdown = SandboxAccess.ExtractPropertyBreakdown(me.SimulationEntityGUID, "SumOfFaithInEmpire");
            var simEmp = SandboxAccess.TryGetSimulationEntity(me.SimulationEntityGUID);
            if (simEmp != null)
            {
                if (simEmp.TryGetPropertyValue("SumOfFaithInEmpire", out var faithVal))
                {
                    e.FaithTotalExact=NativeValue.Exact(faithVal);
                    e.FaithTotal=(float?)e.FaithTotalExact;
                }
                if (simEmp.TryGetPropertyValue("TradeUpkeep", out var tradeUpkeepVal))
                {
                    e.TradeUpkeepExact=NativeValue.ExactPrice(tradeUpkeepVal);
                    e.TradeUpkeep=(float?)e.TradeUpkeepExact;
                }
            }

            if (me.Resources != null)
            {
                // Per-partner availability, prices and budget limits are native
                // trade rows. No global or reconstructed buyable count belongs here.
                for (int i = 0; i < me.Resources.Length; i++)
                {
                    var r = me.Resources[i];
                    // The AI ledger includes the exact number of deposits on owned land even before
                    // the technology that reveals them. IsDiscovered alone is true for future resources.
                    if (StaticString.IsNullOrEmpty(r.Name) || !r.HasAppeared || !r.IsDiscovered) continue;
                    var resDto = new EmpireResourceStateDto
                    {
                        Name = r.Name.ToString(),
                        MapResourceName = ResourceAliases.MapName(r.Name.ToString()),
                        LocalizedName = !string.IsNullOrEmpty(r.LocalizedName) ? r.LocalizedName : LocalizationResolver.Localize(r.Name),
                        IsStrategic = r.IsStrategic,
                        IsDiscovered = r.IsDiscovered,
                        HasAppeared = r.HasAppeared,
                        IsExtractionUnlocked = r.IsExtractionUnlocked,
                        TotalAccessCount = r.AccessCount>=0 ? NativeValue.Reading(r.AccessCount) : null,
                        DepositsInOwnTerritories = SocietyRead.Count(r.NumberOfAccessesInTerritories),
                        ExtractedInOwnTerritories = SocietyRead.Count(r.NumberOfExtractedAccessesInTerritories)
                    };
                    // R8-B4: Prefer synchronous L1 DepartmentOfResources + DepartmentOfScience
                    // so ZeroRender 1Hz UI lag never drops HaveGodAccess / IsWondrous /
                    // ResourceFailureFlags / ResourceUnlockInfo or wipes TotalAccessCount.
                    if (!MetaEraL1Facts.TryApplyL1ResourceFacts(
                            resDto, me.EmpireIndex, (ulong)me.SimulationEntityGUID, i,
                            FormatEngineEnumFlags, FormatResourceUnlockInfo, out bool hiddenByL1))
                    {
                        ApplyViewerUiResourceFacts(resDto, uiInfo, me.EmpireIndex, i);
                    }
                    else if (hiddenByL1)
                    {
                        continue;
                    }
                    if (!resDto.IsStrategic)
                        resDto.WondrousDefinitionName = ResourceAliases.WondrousName(resDto.Name);
                    SandboxTooltipEvaluators.TryPopulateResourceSupremacyTooltip(view.Meta, resDto, i);
                    if (resDto.HaveGodAccess==true)
                    {
                        // Preserve the violation so the host rejects this frame. Never serialize
                        // the affected figure or its source details into a player response.
                        e.Resources.Add(new EmpireResourceStateDto { HaveGodAccess=true });
                        continue;
                    }
                    if (resDto.HaveGodAccess!=false)
                    {
                        resDto.TotalAccessCount=null;
                        resDto.TotalAccessCountExact=null;
                    }
                    NativeDescriptorEffectFormatter.PopulateResourceEffects(resDto);
                    e.Resources.Add(resDto);
                }
            }
        }

        /// <summary>
        /// Merges the viewer-owned <c>EmpireInfo.ResourceInfo</c> row (indexed by the engine
        /// <c>ResourceType</c> enum) into an economy resource DTO. Only the viewer's own empire row is
        /// read. Require the same unique mapping as the receipt and supremacy queries.
        /// </summary>
        private static void ApplyViewerUiResourceFacts(EmpireResourceStateDto resDto, EmpireInfo? uiInfo, int viewer, int slot)
        {
            if (!uiInfo.HasValue || uiInfo.Value.EmpireIndex!=viewer ||
                !SandboxTooltipEvaluators.TryResolveResourceType(resDto, out var resource)) return;
            var uiResources = uiInfo.Value.ResourceInfo;
            int index = (int)resource;
            if (uiResources == null || index != slot || index < 0 || index >= uiResources.Length) return;
            var ui = uiResources[index];
            if (!ui.HasAppeared || !ui.IsDiscovered) return;
            resDto.HaveGodAccess = ui.HaveGodAccess;
            if (ui.HaveGodAccess)return;
            resDto.IsWondrous = ui.IsWondrous;
            resDto.ResourceFailureFlags = FormatEngineEnumFlags(ui.ResourceFailureFlags);
            if (NativeValue.Price(ui.AccessCount) is float count && count==resDto.TotalAccessCount)
                resDto.TotalAccessCountExact=NativeValue.ExactPrice(ui.AccessCount);
            if (ui.ResourceUnlockInfo.ResourceType!=resource)return;
            resDto.NeedToBeUnlocked = ui.ResourceUnlockInfo.NeedToBeUnlocked;
            if (ui.ResourceUnlockInfo.NeedToBeUnlocked)
                resDto.UnlockInfo = FormatResourceUnlockInfo(ui.ResourceUnlockInfo);
        }

        private static string FormatResourceUnlockInfo(Amplitude.Mercury.Interop.ResourceUnlockInfo unlock)
        {
            string typeName = unlock.UnlockedByDatatableElementType != null
                ? unlock.UnlockedByDatatableElementType.Name
                : string.Empty;
            string elementName = unlock.UnlockedByDatatableElementName.ToString();
            if (string.IsNullOrEmpty(typeName) && string.IsNullOrEmpty(elementName)) return null;
            return typeName + "|" + elementName + "|" + unlock.UnlockedBySubElementName.ToString();
        }

        // =====================================================================================
        // v0.6.5 P1 / SRC-040: next-Era culture legacy trait / emblematic name+description facts
        // =====================================================================================
        /// <summary>
        /// Fills <see cref="NextCultureOptionDto"/> LegacyTrait/Emblematic name+effect facts from the
        /// static L4 <c>FactionDefinition</c> tables (public definition data, no FoW concern) and the
        /// static UIMapper description texts. The effect mapper is not invoked here (extractor isolation);
        /// effect lines that would need it stay empty with an explicit warning - on-demand definition inspection
        /// remains the on-demand effect path.
        /// </summary>
        private static void PopulateNextCultureOptionFacts(
            NextCultureOptionDto option,
            string factionDefinitionName,
            List<string> warnings)
        {
            if (option == null || string.IsNullOrEmpty(factionDefinitionName)) return;

            try
            {
                var factionDb = Databases.GetDatabase<FactionDefinition>(false);
                if (factionDb == null ||
                    !factionDb.TryGetValue(new StaticString(factionDefinitionName), out FactionDefinition faction) ||
                    faction == null)
                {
                    if (warnings != null)
                    {
                        warnings.Add(
                            $"NextCultureOption[{factionDefinitionName}]: FactionDefinition not found in the L4 database; LegacyTrait/Emblematic facts unknown.");
                    }
                    return;
                }

                // Preserve all definition keys and titles. Static descriptions are
                // independent of the on-demand, seat-specific effect evaluator.
                CultureDefinitionReference Card(StaticString key,string title)
                {
                    string id=key.ToString();
                    return new CultureDefinitionReference
                    {
                        DefinitionName=id,
                        LocalizedName=string.IsNullOrEmpty(title)?null:title,
                        StaticDescription=TryGetUiMapperDescription(id,out var text)?text:null
                    };
                }
                var traits=faction.LegacyTraits;
                if (traits!=null)
                {
                    option.LegacyTraits=new List<CultureDefinitionReference>();
                    var traitEffectLines=new List<string>();
                    var traitCostLines=new List<string>();
                    foreach (var trait in traits)
                    {
                        if (!DefinitionDatabaseResolver.VisibleFactionTrait(trait))continue;
                        var card=Card(trait.Name,LocalizationResolver.Localize(trait.Name));
                        option.LegacyTraits.Add(card);
                        if (card.StaticDescription!=null)
                            CivicChoiceNativeEffects.AddUnique(option.LegacyTraitEffects,card.StaticDescription);
                        if (trait.SimulationEventEffects!=null && trait.SimulationEventEffects.Length>0)
                        {
                            traitEffectLines.Clear();
                            traitCostLines.Clear();
                            CivicChoiceNativeEffects.CollectEffectLines(trait.SimulationEventEffects,traitEffectLines,traitCostLines,skipFame:false);
                            for (int i=0;i<traitEffectLines.Count;i++)
                                CivicChoiceNativeEffects.AddUnique(option.LegacyTraitEffects,traitEffectLines[i]);
                            for (int i=0;i<traitCostLines.Count;i++)
                                CivicChoiceNativeEffects.AddUnique(option.LegacyTraitEffects,traitCostLines[i]);
                        }
                    }
                    if (option.LegacyTraits.Count==1)
                        option.LegacyTraitName=option.LegacyTraits[0].LocalizedName ?? option.LegacyTraits[0].DefinitionName;
                }
                var quarters=faction.EmblematicExtensionDefinitions;
                if (quarters!=null)
                {
                    option.EmblematicQuarters=new List<CultureDefinitionReference>();
                    foreach (var quarter in quarters)
                    {
                        if (quarter==null)continue;
                        var card=Card(quarter.Name,LocalizationResolver.LocalizeConstructible(quarter.Name));
                        option.EmblematicQuarters.Add(card);
                        NativeDescriptorEffectFormatter.PopulateEmblematicQuarterEffects(option.EmblematicQuarterEffects,quarter);
                    }
                    if (option.EmblematicQuarters.Count==1)
                        option.EmblematicQuarterName=option.EmblematicQuarters[0].LocalizedName ?? option.EmblematicQuarters[0].DefinitionName;
                }
                var units=faction.EmblematicUnitDefinitions;
                if (units!=null)
                {
                    option.EmblematicUnits=new List<CultureDefinitionReference>();
                    foreach (var unit in units)
                    {
                        if (unit==null)continue;
                        var card=Card(unit.Name,LocalizationResolver.Localize(unit.Name));
                        option.EmblematicUnits.Add(card);
                        option.EmblematicUnitNames.Add(card.LocalizedName??card.DefinitionName);
                    }
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                warnings?.Add("A culture definition is incomplete. Inspect its current faction card.");
            }
        }

        /// <summary>Resolves the static UIMapper.Description text (localization key -> display string).</summary>
        private static bool TryGetUiMapperDescription(string definitionName, out string description)
        {
            description = string.Empty;
            if (string.IsNullOrEmpty(definitionName)) return false;
            try
            {
                var mapperDb = Databases.GetDatabase<UIMapper>(false);
                if (mapperDb == null) return false;
                if (!mapperDb.TryGetValue(new StaticString(definitionName), out UIMapper mapper) || mapper == null)
                    return false;
                description = ResolveLocalizationDisplayText(mapper.Description);
                return !string.IsNullOrEmpty(description);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

    }
}
