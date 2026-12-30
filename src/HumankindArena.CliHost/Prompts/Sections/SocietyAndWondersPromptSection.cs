using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    private static string BuildSocietyAndWondersSections(HudPromptContext ctx)
    {
        var sb = new StringBuilder(24576);
        var view = ctx.View;
        var m = view.Meta;
        var ec = view.EraAndCulture;
        var e = view.Economy;
        var appearedResources = ctx.AppearedResources;
        var previousTurnRejections = ctx.PreviousTurnRejections;
        var selfName = ctx.SelfName;
        var curCulture = ctx.CurCulture;
        var mandatoryItems = ctx.MandatoryItems;
        var v = ctx.Level;
        _ = (m, ec, e, appearedResources, previousTurnRejections, selfName, curCulture, mandatoryItems);

        // =====================================================================
        // [L2.5] TECHNOLOGY RESEARCH QUEUE & ADAPTIVE TECH MENU
        // =====================================================================
        sb.AppendLine("## [L2.5] Technology Research Queue & Selectable Technologies (`research_queue`, `view_panel(tab=\"research\")`)");
        if (ec.CurrentEraIndex == 0)
        {
            sb.AppendLine($"- **Neolithic Era**: Technology tree unlocks upon advancing to Era 1 (Accumulated Science Stock=`{ResearchQueueTiming.Stock(view.Technology)}`).");
        }
        else
        {
            sb.AppendLine("- Research filters: targetId=era:N, Technology_* or unlock:<name/ID>.");
            var completedTechs = view.Technology.AllTechnologies
                .Where(t => !string.IsNullOrEmpty(t.State) &&
                            (t.State.Contains("Completed", StringComparison.OrdinalIgnoreCase) || t.State.Contains("Researched", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(t => t.EraIndex)
                .ToList();
            if (completedTechs.Count > 0)
            {
                int shownCompleted = ctx.BudgetPolicy.ResolveMaxCompletedTechsShown(v.Level);
                string recentCompleted = string.Join(", ", completedTechs.Take(shownCompleted).Select(t =>
                    OfficialEnglishLocalization.ResolveOfficialTitle(t.DefinitionName, t.LocalizedName) ?? t.DefinitionName));
                sb.AppendLine($"- **Completed Technologies (`{view.Technology.CompletedCount}` total)**: {recentCompleted}{(completedTechs.Count > shownCompleted ? $", +{completedTechs.Count - shownCompleted} more (full tree: `view_panel(tab=\"research\")`)" : "")}");
            }

            var indModeCities = view.Settlements
                .Where(s => s.IndustryModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase)))
                .Select(s => MapIdentity.Name(s.Name, $"City_{s.SettlementGuid}"))
                .ToList();
            if (indModeCities.Count > 0)
            {
                sb.AppendLine($"- **Active Affinity Conversion Notice**: `{string.Join(", ", indModeCities)}` currently has `IndustryMode` (Builder Affinity) active. Check current yields in the cities panel.");
            }

            var queueRate=CityReadings.SignedRate(ResearchQueueTiming.Rate(view));
            if (!ResearchQueueTiming.Observed(view))
                sb.AppendLine("- **Active Research Queue** unavailable");
            else if (view.Technology.Queue.Count == 0)
            {
                bool hasResearchable = ActionAvailabilityEvaluator.HasAnyResearchableTechnology(view);
                if (hasResearchable)
                {
                    sb.AppendLine($"- **Active Research Queue (`{queueRate}` Sci/t{ResearchQueueTiming.Source(view.Technology)})**: `[EMPTY — optional, may remain idle]`");
                }
                else
                {
                    sb.AppendLine($"- **Active Research Queue (`{queueRate}` Sci/t{ResearchQueueTiming.Source(view.Technology)})**: `[EMPTY — No selectable technologies in Era {view.EraAndCulture.CurrentEraIndex}; end_turn is NOT blocked]`");
                }
            }
            else
            {
                sb.AppendLine($"- **Active Research Queue (`{queueRate}` Sci/t{ResearchQueueTiming.Source(view.Technology)} — Rows={view.Technology.Queue.Count} · `research_queue` add/top, move/remove recheck all rows)**:");
                long? cumSciTurns = 0;
                foreach (var q in view.Technology.Queue)
                {
                    string timeLabel = ResearchQueueTiming.Label(view, q, ref cumSciTurns);
                    // Batch 2 (P0-B) [L2.5]: expose engine prerequisite chain for the queued technology only
                    // when a prerequisite is still unsatisfied (engine States; empty when all satisfied/unknown).
                    string queuedPrereqSuffix = FormatQueuedTechPrerequisiteSuffix(q, view.Technology);
                    sb.AppendLine($"  - `[{q.QueueIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)} (Era {q.EraIndex}) | `{ResearchQueueTiming.Progress(view, q)}` Sci | {timeLabel}{queuedPrereqSuffix}");
                }
            }

            bool techQueueEmptyOrShort = view.Technology.Queue.Count == 0 ||
                                         (view.Technology.Queue.Count == 1 && ResearchQueueTiming.Turns(view, view.Technology.Queue[0]) is >= 0 and <= 2);
            if (techQueueEmptyOrShort && !v.CompactL25)
            {
                string techMenu = EnginePanelInspector.FormatResearchSelectableMenuForPolicy(view, ctx.BudgetPolicy);
                int maxMenuChars = ctx.BudgetPolicy.IsHighCapacity ? 12_000 : 1_200;
                if (techMenu.Length > maxMenuChars)
                    techMenu = EnginePanelInspector.FormatResearchCompactSummaryForPolicy(view, ctx.BudgetPolicy);
                sb.AppendLine(techMenu);
            }
            else
            {
                sb.AppendLine(EnginePanelInspector.FormatResearchCompactSummaryForPolicy(view, ctx.BudgetPolicy));
            }

            // Batch 2 (P0-B) [L2.5]: engine prerequisite chain + reverse unlock map diagnostics (only when the
            // extractor provided new engine fields; legacy snapshots add nothing).
            string techPrerequisiteLine = FormatTechPrerequisiteDiagnosticsLineForPolicy(view.Technology, ctx.BudgetPolicy);
            if (!string.IsNullOrEmpty(techPrerequisiteLine))
                sb.AppendLine(techPrerequisiteLine);
        }
        sb.AppendLine();

        // =====================================================================
        // [L2.6] IDEOLOGICAL AXES & CIVICS (ENACTED + UNLOCKED LAWS)
        // =====================================================================
        var cc = view.CultureAndCivics;
        bool liveSociety = LiveSocietyReadout.Current(view);
        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        bool skipLegacyCivicDesc = cc.CivicEffectsPopulatedByBridge == true || liveSociety;
        sb.AppendLine($"## [L2.6] Society, Ideological Axes & Civics (`enact_civic`, `repeal_civic` | {LiveSocietyReadout.FormatPromptCivicCosts(view)}, CulturalTerritories=`{LiveSocietyReadout.CulturalTerritories(cc)}`)");
        if (liveSociety || LiveSocietyReadout.UsesGameRules(cc))
            sb.AppendLine("- **Ideological Axes**: " + LiveSocietyReadout.Summary(cc, detailed: false, liveView: live0620 || cc.CivicEffectsPopulatedByBridge == true));
        else if (cc.IdeologicalAxes.Count > 0)
        {
            string axes = string.Join("; ", cc.IdeologicalAxes.Select(ax =>
            {
                int trueTier = OfficialEnglishLocalization.ComputeIdeologyTier(ax.Value);
                string activeSuffix = OfficialEnglishLocalization.ResolveIdeologySectionSuffix(ax.Value);
                string rangeLbl = activeSuffix switch
                {
                    "Left02" => "Left Extreme -10..-7",
                    "Left01" => "Left Leaning -6..-3",
                    "Middle01" => "Neutral -2..+2",
                    "Right01" => "Right Leaning +3..+6",
                    _ => "Right Extreme +7..+10"
                };
                string? activeFx = OfficialEnglishLocalization.ResolveIdeologySectionEffect(ax.AxisName, activeSuffix);
                string fxPart = !string.IsNullOrWhiteSpace(activeFx) ? $", ActiveBonus: `{activeFx}`" : string.Empty;
                return $"{OfficialEnglishLocalization.ToPureEnglishName(ax.LocalizedAxisName, ax.AxisName)}: `{ax.OrientationName}` (Value=`{ax.Value}`, Tier=`{trueTier}/2` [{rangeLbl}]{fxPart})";
            }));
            sb.AppendLine($"- **Ideological Axes** (Scale `-10..+10`, clamped at poles; Tiers: `0/2` Neutral `[-2..+2]`, `1/2` Leaning `[-6..-3]`/`[+3..+6]`, `2/2` Extreme `[-10..-7]`/`[+7..+10]` — see `view_panel(tab=\"civics\")` for full axis scales): {axes}");
        }

        // R23 (P1-2): Hoist unlocked/pending Civics ABOVE enacted civics so enact_civic candidates are never truncated in Era 5-6.
        var unlockedUnenactedCivics = cc.Civics
            .Where(c => string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                        (c.CanEnactNow ||
                         (!string.Equals(c.Status, "Locked", StringComparison.OrdinalIgnoreCase) &&
                          (string.IsNullOrWhiteSpace(c.ActivateFailureFlags) || !c.ActivateFailureFlags.Contains("MustBeAvailable", StringComparison.OrdinalIgnoreCase)))))
            .ToList();
        if (unlockedUnenactedCivics.Count > 0)
        {
            sb.AppendLine($"- **Unlocked Pending Civics ({unlockedUnenactedCivics.Count})** (*parent `Civics_...` + choice `Civics_..._ChoiceNN` — both forms accepted by `inspect_definition(definitionType=\"civic\")`*):");
            int maxPendingCivics = ctx.BudgetPolicy.ResolveMaxPendingCivicLines(v.Level);
            int maxPendingChoices = v.Level >= 2 ? PromptBudget.MaxPendingCivicChoiceLines : int.MaxValue;
            foreach (var c in unlockedUnenactedCivics.Take(maxPendingCivics))
            {
                string statusTag = LiveSocietyReadout.Enactment(view, c, true);
                string irrevPendingTag = ActionAvailabilityEvaluator.IsIrreversibleCivic(c, view) ? " **[IRREVERSIBLE — CANNOT BE REPEALED]**" : string.Empty;
                string choicesStr = string.Join(" || ", c.Choices.Take(maxPendingChoices).Select(ch =>
                {
                    var nativeLines = (ch.EffectLines ?? Enumerable.Empty<string>())
                        .Concat(ch.CostModifierLines ?? Enumerable.Empty<string>())
                        .Where(l => !string.IsNullOrWhiteSpace(l))
                        .ToList();
                    string fx = nativeLines.Count > 0
                        ? string.Join(", ", nativeLines)
                        : (skipLegacyCivicDesc ? string.Empty : (OfficialEnglishLocalization.ResolveOfficialDescription(ch.Name, 600) ?? ""));
                    string rawShift = LiveSocietyReadout.Shift(ch, liveSociety);
                    string shift = !string.IsNullOrWhiteSpace(rawShift) && !rawShift.StartsWith("Amplitude.", StringComparison.Ordinal)
                        ? $" [{rawShift}]"
                        : "";
                    string conflictNote;
                    if (liveSociety)
                    {
                        var forbiddenByChoice = cc.Civics.Where(other => !string.IsNullOrWhiteSpace(other.ActiveChoiceName) &&
                                ((string.Equals(other.ForbiddenCivic, c.DefinitionName, StringComparison.OrdinalIgnoreCase) &&
                                  (other.ForbiddenChoices == null || other.ForbiddenChoices.Count == 0 ||
                                   other.ForbiddenChoices.Contains(ch.Name, StringComparer.OrdinalIgnoreCase))) ||
                                 (string.Equals(c.ForbiddenCivic, other.DefinitionName, StringComparison.OrdinalIgnoreCase) &&
                                  (c.ForbiddenChoices == null || c.ForbiddenChoices.Count == 0 ||
                                   c.ForbiddenChoices.Contains(other.ActiveChoiceName, StringComparer.OrdinalIgnoreCase))) ||
                                 string.Equals(other.MutuallyExclusiveCivic, c.DefinitionName, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(c.MutuallyExclusiveCivic, other.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                            .Select(other => OfficialEnglishLocalization.FormatDefinitionLabel(other.LocalizedName, other.DefinitionName))
                            .ToList();
                        conflictNote = forbiddenByChoice.Count > 0
                            ? $" [Conflicts with enacted civic(s): {string.Join(", ", forbiddenByChoice)} — inspect definition effects and repeal rules before enactment]"
                            : string.Empty;
                    }
                    else
                    {
                        conflictNote = ch.Name.Equals("Civics_Religion06_Choice02", StringComparison.OrdinalIgnoreCase)
                            ? EnginePanelInspector.FormatStateAtheismAutoCancelWarning(view)
                            : string.Empty;
                    }
                    return $"choice={ch.ChoiceIndex} {OfficialEnglishLocalization.FormatDefinitionLabel(ch.LocalizedName, ch.Name)}{shift} ({fx}){conflictNote}";
                }));
                if (c.Choices.Count > maxPendingChoices)
                    choicesStr += $" || +{c.Choices.Count - maxPendingChoices} more choice(s) (view_panel(tab=\"civics\"))";
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{irrevPendingTag} [{statusTag}]: {choicesStr}");
            }
            if (unlockedUnenactedCivics.Count > maxPendingCivics)
                sb.AppendLine($"  - *(+{unlockedUnenactedCivics.Count - maxPendingCivics} more unlocked civic(s) — full list: `view_panel(tab=\"civics\")`)*");
        }
        else
        {
            sb.AppendLine("- **Unlocked Pending Civics**: `0` currently awaiting decision (call `view_panel(tab=\"civics\")` to browse all future societal laws).");
        }

        var enactedLaws = cc.Civics.Where(c => !string.IsNullOrWhiteSpace(c.ActiveChoiceName)).ToList();
        if (enactedLaws.Count > 0)
        {
            sb.AppendLine($"- **Enacted Civics ({enactedLaws.Count})**:");
            bool compactEnacted = v.CompactCivicEffects || enactedLaws.Count > PromptBudget.MaxEnactedCivicLines;
            foreach (var c in enactedLaws)
            {
                var activeCh = c.Choices.FirstOrDefault(ch => string.Equals(ch.Name, c.ActiveChoiceName, StringComparison.OrdinalIgnoreCase));
                var activeNativeLines = activeCh == null
                    ? new List<string>()
                    : (activeCh.EffectLines ?? Enumerable.Empty<string>())
                        .Concat(activeCh.CostModifierLines ?? Enumerable.Empty<string>())
                        .Where(l => !string.IsNullOrWhiteSpace(l))
                        .ToList();
                string? rawFx = activeNativeLines.Count > 0
                    ? string.Join(", ", activeNativeLines)
                    : (skipLegacyCivicDesc ? string.Empty : (OfficialEnglishLocalization.ResolveOfficialDescription(c.ActiveChoiceName, 600) ?? ""));
                string irrevTag = ActionAvailabilityEvaluator.IsIrreversibleCivic(c, view) ? " `[IRREVERSIBLE]`" : string.Empty;
                var depChildren = liveSociety ? new List<CivicStateDto>() : ActionAvailabilityEvaluator.GetEnactedDependentChildCivics(c, cc.Civics);
                string depTag = depChildren.Count > 0
                    ? $" `[RepealBlocked: OtherCivicDependant — repeal {string.Join(", ", depChildren.Select(d => d.DefinitionName))} first]`"
                    : string.Empty;
                if (liveSociety) depTag = $" [CancelFailureFlags={c.CancelFailureFlags ?? "unknown"}]";
                if (compactEnacted && !string.IsNullOrWhiteSpace(rawFx) && rawFx.Length > PromptBudget.MaxEnactedCivicEffectChars)
                    rawFx = TruncateAtWordBoundary(rawFx, PromptBudget.MaxEnactedCivicEffectChars) + "…";
                string fx = rawFx ?? string.Empty;
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{irrevTag}{depTag} => **{OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedActiveChoiceName, c.ActiveChoiceName)}**{(string.IsNullOrWhiteSpace(fx) ? "" : $" ({fx})")}");
            }
        }
        sb.AppendLine();

        // =====================================================================
        // [L2.7] RELIGION, FAITH, WORLD RELIGIONS & TENETS
        // =====================================================================
        var relState = view.Religion;
        var irrelLock = ActionAvailabilityEvaluator.GetIrreligionLockState(view);
        decimal? totalEmpirePopForReligion = EnginePanelInspector.ResolveNativeTotalPopulation(view);
        int ownPhysicalHolySites = view.Settlements
            .SelectMany(s => s.Districts ?? new List<DistrictCompleteState>())
            .Count(d => EnginePanelInspector.IsPhysicalNonWonderHolySite(d, live0620));
        string holySitesHdr = (!liveSociety && irrelLock.IsLocked && ownPhysicalHolySites > 0 && relState.StateReligionHolySiteCount == 0)
            ? $"StateReligionHolySites=`0` (`{ownPhysicalHolySites}` legacy physical Holy Site district(s) standing from prior religion)"
            : $"HolySites=`{relState.StateReligionHolySiteCount?.ToString() ?? "unknown"}`";
        sb.AppendLine($"## [L2.7] Religion, Faith & Tenets (`pick_tenet`, `adopt_religion` | Faith={EnginePanelInspector.FormatEmpireFaithSummary(view)}, {holySitesHdr}, Dioceses=`{relState.EmpireDioceseCount?.ToString() ?? "unknown"}`)");
        if (liveSociety && irrelLock.IsLocked)
            sb.AppendLine($"- Current empire status `{irrelLock.ChoiceLabel}`. No current founding, conversion or tenet choice.");
        else if (irrelLock.IsLocked)
        {
            bool fromMiscFlags = relState.IsAtheist == true || relState.IsSecular == true;
            string sourceLabel = fromMiscFlags ? "EmpireMiscFlags" : "Irreligion";
            sb.AppendLine($"- **State Religion**: **{(irrelLock.IsStateAtheism ? "Atheism" : "Secularism")}** (`{sourceLabel}` -> `{irrelLock.ChoiceLabel}`, `religionId={relState.StateReligionIndex}`, **IRREVERSIBLE**) — picking Tenets (`pick_tenet`), founding a Pantheon, building new Holy Sites, and converting State Religion are **permanently disabled** (`{irrelLock.ChoiceLabel}` bonuses remain permanently active).");
        }
        else if (relState.StateReligionIndex < 0)
        {
            string foundingNote = relState.CanCreateFirstReligion.HasValue
                ? $"CanCreateFirstReligion=`{relState.CanCreateFirstReligion}`, TotalEmpirePopulation=`{ActionAvailabilityEvaluator.FoundingPopulation(relState, totalEmpirePopForReligion, view)}`"
                : liveSociety ? "Founding eligibility unreported" : $"Legacy pantheon population estimate `{ActionAvailabilityEvaluator.FoundingPopulation(relState, totalEmpirePopForReligion, view)}`";
            sb.AppendLine($"- **State Religion**: None founded yet ({foundingNote}).");
        }
        else
        {
            var myRel = relState.KnownReligions.FirstOrDefault(r => r.ReligionIndex == relState.StateReligionIndex);
            string ownDomNote = string.Empty;
            if (relState.TerritoryReligiousSpheres != null && relState.TerritoryReligiousSpheres.Count > 0 && view.Settlements.Count > 0)
            {
                var sphereByTerr = relState.TerritoryReligiousSpheres
                    .GroupBy(ts => ts.TerritoryIndex)
                    .Where(g => !live0620 || g.Count() == 1)
                    .ToDictionary(g => g.Key, g => g.First());
                int ownTerrTotal = 0;
                int ownTerrFollow = 0;
                var ownSeen = new HashSet<int>();
                foreach (var st in view.Settlements)
                {
                    if (st.MainTerritoryIndex >= 0 && ownSeen.Add(st.MainTerritoryIndex))
                    {
                        ownTerrTotal++;
                        if (sphereByTerr.TryGetValue(st.MainTerritoryIndex, out var ts) && ts.DominantIndex == relState.StateReligionIndex)
                            ownTerrFollow++;
                    }
                    if (st.AttachedTerritoryIndices != null)
                    {
                        foreach (int ti in st.AttachedTerritoryIndices)
                        {
                            if (ti >= 0 && ownSeen.Add(ti))
                            {
                                ownTerrTotal++;
                                if (sphereByTerr.TryGetValue(ti, out var ts) && ts.DominantIndex == relState.StateReligionIndex)
                                    ownTerrFollow++;
                            }
                        }
                    }
                }
                // An unreported or unrecognized dominant belief cannot establish a non-match.
                if (live0620 && ownTerrTotal > 0 && (myRel == null || ownSeen.Any(index =>
                    !sphereByTerr.TryGetValue(index, out var row) ||
                    !HumankindArena.PlayerScope.SocietyVisibility.KnownReligion(view, row.DominantIndex))))
                    ownDomNote = $", OwnTerrsFollowingState=`?/{ownTerrTotal}`";
                else if (ownTerrTotal > 0)
                {
                    string zeroHint = myRel?.FollowersCount == 0 && ownTerrFollow == 0 &&
                        (live0620 ? view.Settlements.All(st => st.LiveMeasures?.FollowerCount == 0) :
                            !view.Settlements.Any(st => st.LiveMeasures?.FollowerCount > 0)) &&
                        ownSeen.All(index => sphereByTerr.TryGetValue(index, out var s) && s.DominantIndex >= 0)
                        ? " — competing religion/Atheism currently dominates your territories; `Followers` counts Population of territories where your State Religion is Dominant via passive Faith spread [no missionary units in HUMANKIND; inspect `view_panel(tab=\"religion\")`]"
                        : string.Empty;
                    ownDomNote = $", OwnTerrsFollowingState=`{ownTerrFollow}/{ownTerrTotal}`{zeroHint}";
                }
            }
            sb.AppendLine($"- **Your State Religion**: **{EntityNameDisplay.ReligionName(relState.StateReligionName, relState.StateReligionIndex)}** (`religionId={relState.StateReligionIndex}`, Tier=`{myRel?.Tier.ToString() ?? "?"}`, Followers=`{myRel?.FollowersCount?.ToString() ?? "?"}`{ownDomNote}, Leader={(myRel is { LeaderEmpireIndex: >= 0 } ? $"Empire #{myRel.LeaderEmpireIndex}" : "unreported")})");
            // v0.6.5 follow-up (P1-3 / SRC-030): engine tenet-tier thresholds/remaining picks + viewer-empire
            // religion scale (conditional; legacy snapshots without TenetTiers render nothing).
            foreach (string religionProgressLine in V065FollowupRenderFacts.BuildReligionProgressLines(relState))
                sb.AppendLine(religionProgressLine);

            bool tenetsPopulatedByBridge = relState.TenetsEffectsPopulatedByBridge == true || live0620;
            var myAdoptedNames = new HashSet<string>(myRel?.AdoptedTenetNames ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var myTenets = relState.Tenets
                .Where(t => t.TierIndex >= 0 &&
                            (t.OwnerReligionIndex == relState.StateReligionIndex || myAdoptedNames.Contains(t.DefinitionName)))
                .OrderBy(t => t.TierIndex)
                .ToList();
            if (myTenets.Count > 0)
            {
                sb.AppendLine("- **Adopted State Religion Tenets**:");
                foreach (var t in myTenets)
                {
                    string fx = t.EffectLines is { Count: > 0 }
                        ? string.Join(", ", t.EffectLines.Where(l => !string.IsNullOrWhiteSpace(l)))
                        : (tenetsPopulatedByBridge ? string.Empty : (OfficialEnglishLocalization.ResolveOfficialDescription(t.DefinitionName, 360) ?? ""));
                    if (fx.Length > 360) fx = EnginePanelInspector.TruncateWonderTextAtWordBoundary(fx, 360);
                    sb.AppendLine($"  - `[Tier {t.TierIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)}{(string.IsNullOrWhiteSpace(fx) ? "" : $" ({fx})")}{(liveSociety ? "" : V065FollowupRenderFacts.FormatTenetPrereqTag(t))}");
                }
            }
            else if (myRel?.AdoptedTenetNames != null && myRel.AdoptedTenetNames.Count > 0)
            {
                sb.AppendLine("- **Adopted State Religion Tenets**:");
                foreach (string tn in myRel.AdoptedTenetNames)
                {
                    string fx = tenetsPopulatedByBridge ? string.Empty : (OfficialEnglishLocalization.ResolveOfficialDescription(tn, 360) ?? "");
                    if (fx.Length > 360) fx = EnginePanelInspector.TruncateWonderTextAtWordBoundary(fx, 360);
                    sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(null, tn)}{(string.IsNullOrWhiteSpace(fx) ? "" : $" ({fx})")}");
                }
            }
        }

        var foundedWorldReligions=LiveSocietyReadout.Religions(view).ToList();
        if (foundedWorldReligions.Count > 0)
        {
            string worldRels = string.Join("; ", foundedWorldReligions.Select(r =>
                $"religionId={r.ReligionIndex} `{EntityNameDisplay.ReligionName(r.Name, r.ReligionIndex)}` (Leader={(r.LeaderEmpireIndex >= 0 ? $"E{r.LeaderEmpireIndex}" : "unreported")}, Tier={r.Tier}, Followers={r.FollowersCount?.ToString() ?? "unknown"}, HolySites={r.HolySitesCount?.ToString() ?? "unknown"}, CanConvert={LiveSocietyReadout.Conversion(r,view)}{V065FollowupRenderFacts.FormatReligionSummaryScaleTag(r)})"));
            sb.AppendLine($"- **Known World Religions**: {worldRels}");
        }

        if ((liveSociety || ec.CurrentEraIndex >= 1) && !irrelLock.IsLocked)
        {
            var myStateRel = relState.StateReligionIndex >= 0
                ? relState.KnownReligions.FirstOrDefault(r => r.ReligionIndex == relState.StateReligionIndex)
                : null;
            int targetTier = relState.StateReligionIndex < 0 ? 0 : ActionAvailabilityEvaluator.ResolveCurrentTenetTier(relState,view) + 1;
            int maxTier = ActionAvailabilityEvaluator.ResolveMaxTenetTier(relState,view);
            if (maxTier >= 0 && targetTier > maxTier)
            {
                sb.AppendLine($"- **All Tenet Tiers (0–{maxTier}) Maxed**");
            }
            else
            {
                var (canPickNow, pickReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
                var candidateTenets = relState.Tenets
                    .Where(t => t.TierIndex == targetTier && t.IsAvailable && t.OwnerReligionIndex is not >=0 &&
                        (!canPickNow || ActionAvailabilityEvaluator.IsTenetCandidate(t, targetTier)))
                    .ToList();
                if (candidateTenets.Count > 0)
                {
                    int threshold = ActionAvailabilityEvaluator.ResolveTenetTierFollowerThreshold(relState,targetTier,view);
                    string requirement = targetTier > 0 && threshold >= 0 ? $", needs `{threshold}` State Religion Followers" : "";
                    string headerState = canPickNow
                        ? $"**SELECTABLE NOW (`pick_tenet` — Tier `{targetTier}`)**"
                        : $"Next Unclaimed Tier `{targetTier}` Tenets (Currently Locked — {pickReason}{requirement})";
                    sb.AppendLine($"- {headerState}:");
                    if (canPickNow && targetTier > 0 && myStateRel?.LeaderEmpireIndex == m.EmpireIndex &&
                        relState.AvailableReligionAffinityNames.Count > 0)
                        sb.AppendLine("- Optional `religionAffinity` choices are listed in `view_panel(tab='religion')`.");
                    bool unclipTenets = ctx.BudgetPolicy.IsHighCapacity;
                    if (!unclipTenets && candidateTenets.Count > 12)
                        sb.AppendLine($"- Showing 12 of {candidateTenets.Count}. Open `view_panel(tab=\"religion\")` for the complete tier.");
                    bool tenetsPopulatedByBridge = relState.TenetsEffectsPopulatedByBridge == true || live0620;
                    foreach (var t in unclipTenets ? candidateTenets : candidateTenets.Take(12))
                    {
                        string fx = t.EffectLines is { Count: > 0 }
                            ? string.Join(", ", t.EffectLines.Where(l => !string.IsNullOrWhiteSpace(l)))
                            : (tenetsPopulatedByBridge ? string.Empty : (OfficialEnglishLocalization.ResolveOfficialDescription(t.DefinitionName, 110) ?? ""));
                        sb.AppendLine($"  - `[Tier {t.TierIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)}{(string.IsNullOrWhiteSpace(fx) ? "" : $" — {fx}")}{(liveSociety ? "" : V065FollowupRenderFacts.FormatTenetPrereqTag(t))}");
                    }
                }
            }
        }
        sb.AppendLine();

        // =====================================================================
        // [L2.8] CULTURAL WONDERS, SHARED PROJECTS & COMPETITIVE FAME DEEDS
        // =====================================================================
        var wp = view.WondersAndProjects;
        bool nativeClaim = ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17);
        var claimPrice = EnginePanelInspector.ClaimThreshold(wp);
        var wonderStock = BalanceReading.Influence(e);
        string priceText = EnginePanelInspector.WonderPrice(claimPrice);
        string stockText = EnginePanelInspector.WonderPrice(wonderStock);
        // v0.6.5 (P1-7 / RND-002): the extractor caps the wonder list; the header must still report the TRUE
        // claimable count so an empire with many completed wonders never sees "ClaimableNow=0" while an
        // actionable wonder exists beyond the list cap.
        int claimableNowCount = V065RenderFacts.ResolveTotalCount(wp.ClaimableWondersTotalCount, wp.ArtificialWonders.Count(w => w.CanClaimNow));
        int placementBlockedClaimableCount = wp.ArtificialWonders.Count(w => w.CanClaimNow && w.ValidPlacementSitesKnown==true && w.ValidPlacementSiteCount <= 0);
        int placementNotEvaluatedClaimableCount = wp.ArtificialWonders.Count(w => w.CanClaimNow && w.ValidPlacementSitesKnown!=true);
        string claimablePlacementTag = nativeClaim ? string.Empty : placementBlockedClaimableCount > 0
            ? $", {placementBlockedClaimableCount} placement-BLOCKED (0 valid sites)"
            : (placementNotEvaluatedClaimableCount > 0
                ? $", {placementNotEvaluatedClaimableCount} placement=NotEvaluated"
                : string.Empty);
        var ownUnfinishedWonder = wp.ArtificialWonders.FirstOrDefault(w =>
            w.ClaimedByEmpireIndex == m.EmpireIndex &&
            !string.Equals(w.Status, "Built", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(w.Status, "Destroyed", StringComparison.OrdinalIgnoreCase));
        string activeWonderSlotTag = ownUnfinishedWonder != null
            ? $"ActiveWonderSlot=`0/1 free` (occupied by `{OfficialEnglishLocalization.ToPureEnglishName(ownUnfinishedWonder.LocalizedName, ownUnfinishedWonder.DefinitionName)}` [`{ownUnfinishedWonder.Status}`]; max 1 active Claimed/InConstruction Wonder per empire — reopens immediately on completion)"
            : "ActiveWonderSlot=`1/1 free` (max 1 active Claimed/InConstruction Cultural Wonder per empire at a time)";
        string wonderStockTag = ownUnfinishedWonder != null
            ? $"Blocked: `OtherArtificialWonderAlreadyClaimed` / `InConstruction` (`{OfficialEnglishLocalization.ToPureEnglishName(ownUnfinishedWonder.LocalizedName, ownUnfinishedWonder.DefinitionName)}`)"
            : !claimPrice.HasValue || !wonderStock.HasValue ? "Influence comparison unavailable"
            : (wonderStock < claimPrice
                ? $"`NotEnoughWonderCulturalStock` = needs `{priceText}` Influence"
                : (claimableNowCount > 0
                    ? $"ClaimableNow={claimableNowCount}{claimablePlacementTag}, Influence sufficient"
                    : "ClaimableNow=0 — no Wonders currently claimable; all current/prior-Era Wonders already claimed (Claimed, InConstruction, or Built) and future-Era Wonders era-locked"));
        string shortfallTag = claimPrice.HasValue && wonderStock.HasValue && wonderStock.Value < claimPrice.Value
            ? $", shortfall={EnginePanelInspector.WonderPrice(claimPrice.Value - wonderStock.Value)} Influence"
            : string.Empty;
        if (nativeClaim)
            sb.AppendLine($"## [L2.8] Cultural Wonders, Shared Projects & Competitive Deeds (`claim_wonder` | ClaimableNow={claimableNowCount}{claimablePlacementTag} | Claim threshold {priceText} Influence, stock {stockText}{shortfallTag})");
        else sb.AppendLine($"## [L2.8] Cultural Wonders, Shared Projects & Competitive Deeds (`claim_wonder` | NextClaimThreshold=`{priceText}` Inf vs YourStock=`{stockText}` Inf{shortfallTag} [{wonderStockTag}] | {activeWonderSlotTag} | shared empire-wide claim cost for ANY unclaimed wonder across all eras; escalates per wonder claimed)");
        if (EnginePanelInspector.WonderRelease(view) is string release)sb.AppendLine(release);
        // v0.6.5 (P1-7 / RND-002): ACTIONABLE-FIRST ordering inside the [L2.8] character cap. Previously the
        // list was ordered by Era and then tail-trimmed by the layer cap, so an empire with 8+ own completed
        // wonders lost the ONE claimable wonder (live E0 BigBen regression). Claimable rows now always come
        // first, then own in-progress, then own completed, then era order; and the row cap is widened to keep
        // every claimable row even at guard level 2.
        // v0.6.7 (C-M6): a claimable-but-0-valid-placement-site wonder is NOT actionable this turn
        // (`claim_wonder` is pruned for it), so it must never share the top priority with a placement-READY
        // claimable wonder; it is ordered below own in-progress/completed rows.
        bool IsPlacementBlockedClaimable(ArtificialWonderDto w) =>
            w.CanClaimNow && w.ValidPlacementSitesKnown==true && w.ValidPlacementSiteCount <= 0;
        int WonderPriority(ArtificialWonderDto w)
        {
            if (w.CanClaimNow)
                return !nativeClaim && IsPlacementBlockedClaimable(w) ? 2 : 0;
            if (w.ClaimedByEmpireIndex == m.EmpireIndex)
                return EnginePanelInspector.IsWonderCompletedOrDestroyed(w) ? 3 : 1;
            if (nativeClaim && w.Status=="Unclaimed" && !w.IsBuilt && !w.IsInConstruction)return 2;
            return 4;
        }
        // New snapshots have already passed the game's visible claim check and
        // the player boundary. A missing claimant is never an availability test.
        // Reserve detailed rows for decisions, then group identical readouts.
        // The grouping key includes the native flags and both public identities.
        bool StatusOnly(ArtificialWonderDto w) =>
            nativeClaim && w.ClaimCheckKnown.HasValue && !w.CanClaimNow &&
            (w.ClaimedByEmpireIndex!=m.EmpireIndex || EnginePanelInspector.IsWonderCompletedOrDestroyed(w));
        var relevantWonders = wp.ArtificialWonders
            .Where(w => !StatusOnly(w) && (nativeClaim || w.ClaimedByEmpireIndex == m.EmpireIndex ||
                        w.CanClaimNow ||
                        (w.ClaimedByEmpireIndex is not >=0 &&
                         ActionAvailabilityEvaluator.ResolveWonderEraIndex(w) <= ec.CurrentEraIndex + 1 &&
                         (string.IsNullOrWhiteSpace(w.ClaimFailureFlags) || !w.ClaimFailureFlags.Contains("ArtificialWonderLockedByEra", StringComparison.OrdinalIgnoreCase)))))
            .OrderBy(WonderPriority)
            .ThenBy(w=>nativeClaim ? w.EraIndex : ActionAvailabilityEvaluator.ResolveWonderEraIndex(w))
            .ToList();
        bool bridgePopulatedWonderEffects = wp.ArtificialWonders.Any(x => x?.EffectLines is { Count: > 0 });
        var actionableWonders = relevantWonders
            .Where(w => w.CanClaimNow || (w.ClaimedByEmpireIndex == m.EmpireIndex && !EnginePanelInspector.IsWonderCompletedOrDestroyed(w)))
            .ToList();
        var otherWonders = relevantWonders.Where(w => !actionableWonders.Contains(w)).ToList();

        void AppendWonderRow(ArtificialWonderDto w)
        {
            int wEra = nativeClaim || w.EraIndex > 0 ? w.EraIndex : ActionAvailabilityEvaluator.ResolveWonderEraIndex(w);
            string displayedEra = nativeClaim && wEra < 1 ? "unreported" : wEra.ToString();
            string st;
            if (nativeClaim && w.ClaimCheckKnown.HasValue)
                st = EnginePanelInspector.WonderClaimCard(view, w);
            else if (w.ClaimedByEmpireIndex == m.EmpireIndex)
                st = $"**CLAIMED BY YOU (`{w.Status}`)**";
            else if (w.CanClaimNow)
            {
                if (nativeClaim)
                    st = "CLAIMABLE · select a city site after claiming";
                else if (w.ValidPlacementSitesKnown == true && w.ValidPlacementSiteCount <= 0)
                    st = "Unclaimed [**PLACEMENT BLOCKED — 0 engine-valid placement sites**]";
                else if (w.ValidPlacementSitesKnown == true && w.ValidPlacementSiteCount > 0)
                    st = $"**CLAIMABLE NOW (`claim_wonder`; placement READY {w.ValidPlacementSiteCount} site(s))**";
                else
                    st = "CLAIMABLE (placement **NotEvaluated** — check before spending Influence)";
            }
            else
                st = $"Unclaimed [`{w.ClaimFailureFlags}`]";
            string famePart = FormatWonderEngineFameTag(w);
            if (famePart.Length == 0) famePart = EnginePanelInspector.FormatWonderFameTag(w);
            string costPart = FormatWonderEngineCostTag(w);
            if (costPart.Length == 0) costPart = EnginePanelInspector.FormatWonderCostTag(w);
            string placePart;
            if (w.ClaimedByEmpireIndex is not >= 0 && !EnginePanelInspector.IsWonderCompletedOrDestroyed(w) &&
                !w.IsInConstruction && (!nativeClaim || w.Status == "Unclaimed"))
            {
                bool engineWonderData = !string.IsNullOrEmpty(w.FameSource) || !string.IsNullOrEmpty(w.ProductionCostSource);
                string engineRequirements = engineWonderData ? ActionAvailabilityEvaluator.FormatWonderEngineRequirements(w) : string.Empty;
                placePart = !string.IsNullOrWhiteSpace(engineRequirements)
                    ? $" | Placement: {engineRequirements}"
                    : $" | Placement: {OfficialEnglishLocalization.ResolveWonderPlacementHint(w)}";
            }
            else
                placePart = string.Empty;
            string lifecyclePart = FormatWonderLifecycleTag(w, view);
            string fx = EnginePanelInspector.ResolveWonderEffectDescription(w, 220, stripFlavorParentheticals: false, bridgePopulatedAny: bridgePopulatedWonderEffects, allowLegacyDb: !live0620) ?? string.Empty;
            if (fx.Length > PromptBudget.MaxWonderEffectChars && (v.CompactL28 || relevantWonders.Count > 6))
                fx = TruncateAtWordBoundary(fx, PromptBudget.MaxWonderEffectChars) + "…";
            sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(w.LocalizedName, w.DefinitionName)} (Era {displayedEra}{famePart}{costPart}) | {st}{placePart}{lifecyclePart}{(string.IsNullOrWhiteSpace(fx) ? "" : $" — {fx}")}");
        }

        int claimableRowCount = relevantWonders.Count(w => w.CanClaimNow);
        int maxWonderRows = nativeClaim ? relevantWonders.Count : Math.Max(v.Level >= 2 ? 3 : 8, claimableRowCount);
        int renderedWonders = 0;
        foreach (var w in actionableWonders.Take(maxWonderRows))
        {
            AppendWonderRow(w);
            renderedWonders++;
        }

        string wonderGlobalBlockLine = FormatWonderClaimGlobalBlockLine(wp);
        if (!string.IsNullOrEmpty(wonderGlobalBlockLine))
            sb.AppendLine(wonderGlobalBlockLine);

        // R23 (P1-2): Hoist active shared projects & National Projects ABOVE already-built Wonders so
        // Era 6 SatelliteLaunch & SpaceRace are never truncated by MaxL28Chars compaction.
        var activeEwcs = wp.EmpireWideConstructions
            .Where(ew => !string.IsNullOrWhiteSpace(ew.DefinitionName) &&
                         !ew.DefinitionName.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
                         (ew.Cost >= 0f || (ew.EmpireIndex != view.Meta.EmpireIndex && ew.IsAllocated &&
                          (ew.VisibleSiteOnly == true || ew.Status == "Visible") && ew.TileIndex >= 0)) &&
                         !string.Equals(ew.Status, "Finished", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (activeEwcs.Count > 0)
        {
            int wW = Math.Max(1, m.WorldWidth);
            foreach (var stalledEw in activeEwcs.Where(ew => EnginePanelInspector.IsOwnSharedConstructionStalled(view, ew)))
            {
                string sCoord = stalledEw.TileIndex >= 0 ? $" @({stalledEw.TileIndex % wW},{stalledEw.TileIndex / wW})" : "";
                string fundingHint = string.IsNullOrWhiteSpace(stalledEw.ParticipationDefinitionName)
                    ? "inspect the active project for its participation name"
                    : $"assign an eligible City via `city_queue(cityId, op=\"shared\", item=\"{stalledEw.ParticipationDefinitionName}\")`";
                bool isWonderStalled = stalledEw.DefinitionName.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase);
                string wonderStallExtra = isWonderStalled
                    ? " — **NOT cancelled & NOT a permanent match-long lock**: `OtherArtificialWonderInConstruction` clears immediately with zero cooldown once completed"
                    : string.Empty;
                string stalledInvestedTag = ConstructionDuration.ProjectInvestment(stalledEw) is decimal progress &&
                    ConstructionDuration.ProjectCost(stalledEw) is decimal price
                    ? $"{progress:0.###}/{price:0.###}"
                    : "Progress=Unknown";
                sb.AppendLine($"- **[STALLED SHARED PROJECT — 0 Cities Actively Funding]**: {OfficialEnglishLocalization.FormatDefinitionLabel(stalledEw.LocalizedName, stalledEw.DefinitionName)}{sCoord} (`{stalledInvestedTag}` Ind, `+0.0 Ind/t`) has no City funding it at queue `[0]`{wonderStallExtra} — {fundingHint} (or move a paused participation row to `[0]`){FormatEwcOwnProgressTag(stalledEw, view)}.");
            }
            string ewcStr = string.Join("; ", activeEwcs.Select(ew =>
            {
                string coord = ew.TileIndex >= 0 ? $" @({ew.TileIndex % wW},{ew.TileIndex / wW})" : "";
                string partDef = ew.ParticipationDefinitionName;
                string partStatus = ew.EmpireIndex == m.EmpireIndex
                    ? EnginePanelInspector.FormatSharedConstructionParticipantsTag(view, ew)
                    : string.Empty;
                string joinPart = ew.EmpireIndex == m.EmpireIndex && !string.IsNullOrWhiteSpace(partDef) ? $", join=`{partDef}`" : "";
                string fameTag = FormatEwcCompletionFameTag(ew, wp);
                string ownProgressTag = FormatEwcOwnProgressTag(ew, view);
                string investedPart = ownProgressTag.Length > 0
                    ? string.Empty
                    : FormatEwcInvestedOrUnknownTag(ew, m.EmpireIndex);
                return $"{OfficialEnglishLocalization.FormatDefinitionLabel(ew.LocalizedName, ew.DefinitionName)}{coord} (Owner=E{ew.EmpireIndex}{investedPart}, `{ew.Status ?? (ew.VisibleSiteOnly == true ? "visible site" : "state unreported")}`{ownProgressTag}{fameTag}{partStatus}{joinPart})";
            }));
            sb.AppendLine($"- **Active Wonder / Holy Site Constructions (`city_queue(cityId, op='shared', item='<join>')`)**: {ewcStr}");
        }

        string nationalProjectLine = FormatNationalProjectLinesForPolicy(wp, view, ctx.BudgetPolicy);
        if (!string.IsNullOrEmpty(nationalProjectLine))
            sb.AppendLine(nationalProjectLine);

        var openDeeds = wp.CompetitiveDeeds.Where(d => d.CanBeWonByViewer == true).ToList();
        if (openDeeds.Count > 0)
        {
            int limit = v.Level >= 2 ? 4 : PromptBudget.MaxDeedRows;
            string offered = string.Join("; ", openDeeds.Take(limit).Select(d => EnginePanelInspector.DescribeDeed(view, d)));
            sb.AppendLine($"- **Competitive Fame Deeds open to you** (achievements only, never city_queue IDs). " +
                $"Multiple empires can win on the same turn. Full panel `view_panel(tab=\"deeds\")`. {offered}");
        }

        int remWonderSlots = Math.Max(0, maxWonderRows - renderedWonders);
        foreach (var w in otherWonders.Take(remWonderSlots))
        {
            AppendWonderRow(w);
            renderedWonders++;
        }
        if (relevantWonders.Count > renderedWonders)
        {
            int omittedWonders = relevantWonders.Count - renderedWonders;
            int omittedClaimable = relevantWonders.Skip(renderedWonders).Count(w => w.CanClaimNow);
            string claimableTag = omittedClaimable > 0 ? $", {omittedClaimable} claimable" : string.Empty;
            sb.AppendLine($"- *(+{omittedWonders} more relevant wonder(s){claimableTag}; ClaimableNow total=`{claimableNowCount}` — full list: `view_panel(tab=\"wonders\")`)*");
        }

        if (nativeClaim)
        {
            var groups = wp.ArtificialWonders.Where(StatusOnly)
                .OrderBy(w => w.Status == "Unclaimed" ? 0 : 1)
                .GroupBy(w => EnginePanelInspector.WonderClaimCard(view, w), StringComparer.Ordinal);
            foreach (var group in groups)
                sb.AppendLine($"- {string.Join(", ", group.Select(w => w.DefinitionName))} | {group.Key}");
        }
        sb.AppendLine();

        return sb.ToString().TrimEnd();
    }
}
