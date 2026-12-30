using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-02 Era 0->2 progression, HighCapacity panel/prompt wiring (V065RenderFacts, Batch2PromptFormatters,
/// SocietyAndWondersPromptSection, ProgressionAndSocietyPanels.HighCap, WonderPlacementSiteRegistry),
/// BF[1] shared-project failure flag reporting (CityQueueWonderPlacement), WonderPlacementEnricher cap audit,
/// and strict purity / EOL / BOM / lexical brace verification.
/// </summary>
public static class SR02EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR02-1: V065RenderFacts uncaps live AffinityTargets and scales legacy AffinityStatus under HighCapacity without breaking reflection", () =>
        {
            var v065Type = typeof(EnginePanelInspector).Assembly.GetType("HumankindArena.CliHost.V065RenderFacts");
            var mi = v065Type?.GetMethod("FormatAffinityTargetAvailability", BindingFlags.Public | BindingFlags.Static);
            var miPolicy = v065Type?.GetMethod("FormatAffinityTargetAvailabilityForPolicy", BindingFlags.Public | BindingFlags.Static);
            Assert(mi != null && miPolicy != null,
                "V065RenderFacts.FormatAffinityTargetAvailability must remain uniquely reflectable alongside FormatAffinityTargetAvailabilityForPolicy.");

            var liveView = BuildBuilderAffinityView(cityCount: 10);
            string liveOut = (string)mi!.Invoke(null, new object[] { liveView })!;
            string liveHi = (string)miPolicy!.Invoke(null, new object[] { liveView, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(liveOut == liveHi, "Live AffinityTargets output must be unbounded on both entry points.");
            Assert(!liveOut.Contains("more in view_panel(tab=cultures)", StringComparison.Ordinal),
                $"V065RenderFacts must not clip live AffinityTargets at 8:\n{liveOut}");
            for (int i = 0; i < 10; i++)
                Assert(liveOut.Contains($"cityId={101 + i}", StringComparison.Ordinal), $"Missing cityId={101 + i}:\n{liveOut}");

            var legacyAesthete = BuildBaseView(empireIndex: 0, turn: 15, frame: 30, eraIndex: 1);
            legacyAesthete.EraAndCulture.AffinityOrientation = "Aesthete";
            legacyAesthete.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            for (int i = 0; i < 9; i++)
                legacyAesthete.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = i + 1, OwnerEmpireIndex = 0 });
            string legA = (string)miPolicy.Invoke(null, new object[] { legacyAesthete, PromptBudgetPolicy.Legacy80K })!;
            string hiA = (string)miPolicy.Invoke(null, new object[] { legacyAesthete, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(legA.Contains("+3 more; use", StringComparison.Ordinal), $"Legacy Aesthete cap broken:\n{legA}");
            Assert(!hiA.Contains("more; use", StringComparison.Ordinal) && hiA.Contains("Terr#9(", StringComparison.Ordinal),
                $"HighCapacity Aesthete must render all 9 territories:\n{hiA}");

            var legacyExp = BuildBaseView(empireIndex: 0, turn: 15, frame: 30, eraIndex: 1);
            legacyExp.EraAndCulture.AffinityOrientation = "Expansionist";
            legacyExp.EraAndCulture.AffinityStatus["CooldownTurns"] = "0";
            for (int i = 0; i < 8; i++)
                legacyExp.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = (ulong)(200 + i), OwnerEmpireIndex = 0, IsLocked = false, CombatStrength = 25f, IsOnWater = false, Column = i, Row = 2 });
            string legE = (string)miPolicy.Invoke(null, new object[] { legacyExp, PromptBudgetPolicy.Legacy80K })!;
            string hiE = (string)miPolicy.Invoke(null, new object[] { legacyExp, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(legE.Contains("+3 more; use", StringComparison.Ordinal), $"Legacy Expansionist cap broken:\n{legE}");
            Assert(!hiE.Contains("more; use", StringComparison.Ordinal) && hiE.Contains("armyId=207@", StringComparison.Ordinal),
                $"HighCapacity Expansionist must render all 8 armies:\n{hiE}");
        });

        run("SR02-2: Batch2PromptFormatters and SocietyAndWondersPromptSection wire NationalProjects and Research HighCapacity APIs", () =>
        {
            var view = BuildNationalProjectView(buildableCount: 9, blockedCount: 1);
            var miLegacy = typeof(TurnPromptAssembler).GetMethod("FormatNationalProjectLines", BindingFlags.NonPublic | BindingFlags.Static);
            var miPolicy = typeof(TurnPromptAssembler).GetMethod("FormatNationalProjectLinesForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miLegacy != null && miPolicy != null, "Expected FormatNationalProjectLines and FormatNationalProjectLinesForPolicy.");

            string legacyOut = (string)miLegacy!.Invoke(null, new object[] { view.WondersAndProjects, view })!;
            string legPolicyOut = (string)miPolicy!.Invoke(null, new object[] { view.WondersAndProjects, view, PromptBudgetPolicy.Legacy80K })!;
            string hiPolicyOut = (string)miPolicy.Invoke(null, new object[] { view.WondersAndProjects, view, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(legacyOut == legPolicyOut && legacyOut.Contains(", +3 more", StringComparison.Ordinal),
                $"Legacy compact NationalProjects lines must preserve +3 more:\n{legacyOut}");
            Assert(!hiPolicyOut.Contains("more", StringComparison.Ordinal) &&
                   hiPolicyOut.Contains("\"ProjCity8\"(6350)", StringComparison.Ordinal),
                $"HighCapacity NationalProjects lines must render all 9 buildable cities:\n{hiPolicyOut}");

            string root = FindRepoRoot();
            string section = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs"));
            Assert(section.Contains("FormatResearchSelectableMenuForPolicy(view, ctx.BudgetPolicy)", StringComparison.Ordinal) &&
                   section.Contains("FormatResearchCompactSummaryForPolicy(view, ctx.BudgetPolicy)", StringComparison.Ordinal) &&
                   section.Contains("FormatNationalProjectLinesForPolicy(wp, view, ctx.BudgetPolicy)", StringComparison.Ordinal),
                "SocietyAndWondersPromptSection.cs must wire HighCapacity policy companions for research and national projects.");
        });

        run("SR02-3: ProgressionAndSocietyPanels.HighCap scales Take(8/12/24/8) cleanly while leaving ProgressionAndSocietyPanels.cs untouched <= 905L", () =>
        {
            var techView = BuildBaseView(empireIndex: 1, turn: 30, frame: 80, eraIndex: 1);
            techView.Technology.QueueObserved = true;
            techView.Technology.QueueViewerEmpireIndex = 1;
            techView.Technology.QueueSource = ResearchVisibility.Department;
            techView.Technology.ResearchNetExact = 25m;
            for (int i = 0; i < 10; i++)
            {
                techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era1_Tech{i}",
                    LocalizedName = $"Tech{i}",
                    EraIndex = 1,
                    State = "Available",
                    IsInQueue = false,
                    CostExact = 100m + i,
                    InvestedScienceExact = 0m
                });
            }

            string legCompact = EnginePanelInspector.FormatResearchCompactSummaryForPolicy(techView, PromptBudgetPolicy.Legacy80K);
            string hiCompact = EnginePanelInspector.FormatResearchCompactSummaryForPolicy(techView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legCompact.Contains(", +2 more", StringComparison.Ordinal), $"Legacy compact tech summary must show +2 more:\n{legCompact}");
            Assert(!hiCompact.Contains("more", StringComparison.Ordinal) && hiCompact.Contains("Technology_Era1_Tech9", StringComparison.Ordinal),
                $"HighCapacity compact tech summary must show all 10 techs:\n{hiCompact}");

            var lockedView = BuildBaseView(empireIndex: 1, turn: 30, frame: 81, eraIndex: 1);
            lockedView.Technology.QueueObserved = true;
            lockedView.Technology.QueueViewerEmpireIndex = 1;
            lockedView.Technology.QueueSource = ResearchVisibility.Department;
            for (int i = 0; i < 15; i++)
            {
                lockedView.Technology.AllTechnologies.Add(new TechnologyNodeDto
                {
                    DefinitionName = $"Technology_Era2_Lock{i}",
                    LocalizedName = $"Lock{i}",
                    EraIndex = 2,
                    State = "LockedByEra",
                    IsInQueue = false
                });
            }
            string legMenu = EnginePanelInspector.FormatResearchSelectableMenuForPolicy(lockedView, PromptBudgetPolicy.Legacy80K);
            string hiMenu = EnginePanelInspector.FormatResearchSelectableMenuForPolicy(lockedView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legMenu.Contains("; +3 more", StringComparison.Ordinal), $"Legacy locked tech menu must show +3 more:\n{legMenu}");
            Assert(!hiMenu.Contains("more", StringComparison.Ordinal) && hiMenu.Contains("Lock14", StringComparison.Ordinal),
                $"HighCapacity locked tech menu must show all 15 locked techs:\n{hiMenu}");

            var thirtyLocked = Enumerable.Range(0, 30).Select(i => new TechnologyNodeDto
            {
                DefinitionName = $"Technology_Era1_Upcoming{i}",
                EraIndex = 1,
                State = "LockedByTechnology"
            }).ToList();
            var miUpcoming = typeof(EnginePanelInspector).GetMethod("SelectUpcomingLockedTechnologiesForPolicy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miUpcoming != null, "Expected SelectUpcomingLockedTechnologiesForPolicy.");
            var legUpcoming = (List<TechnologyNodeDto>)miUpcoming!.Invoke(null, new object[] { thirtyLocked, 1, PromptBudgetPolicy.Legacy80K })!;
            var hiUpcoming = (List<TechnologyNodeDto>)miUpcoming.Invoke(null, new object[] { thirtyLocked, 1, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(legUpcoming.Count == 24 && hiUpcoming.Count == 30,
                $"Expected 24 legacy / 30 HighCapacity upcoming locked techs, got {legUpcoming.Count}/{hiUpcoming.Count}.");

            var cdView = BuildBuilderAffinityView(cityCount: 10);
            foreach (var t in cdView.EraAndCulture.AffinityTargets.Targets)
            {
                t.FailureFlags = "ActionNotReady";
                t.CooldownTurns = 3;
            }
            string legCd = EnginePanelInspector.FormatCulturesAffinitySummaryForPolicy(cdView, PromptBudgetPolicy.Legacy80K);
            string hiCd = EnginePanelInspector.FormatCulturesAffinitySummaryForPolicy(cdView, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legCd.Contains(", +2 more", StringComparison.Ordinal), $"Legacy shared-cooldown summary must show +2 more:\n{legCd}");
            Assert(!hiCd.Contains("more", StringComparison.Ordinal) && hiCd.Contains("110", StringComparison.Ordinal),
                $"HighCapacity shared-cooldown summary must show all 10 IDs:\n{hiCd}");
        });

        run("SR02-4 (BF[1]): SharedProjectUnavailable surfaces exact FailureFlags instead of blaming parent vs participation name", () =>
        {
            EmpireCompleteHumanView MakeSharedView(bool? isAvailable, bool? isSharedPart, string? fullFlags, string? flags)
            {
                var v = BuildBaseView(empireIndex: 0, turn: 94, frame: 410, eraIndex: 3);
                v.Meta.BridgeVersion = "0.6.17";
                v.Meta.GameId = "bf1-test";
                v.Meta.LoadId = "bf1-load";
                var city = new SettlementCompleteState
                {
                    SettlementGuid = 791UL,
                    Name = "BesiegedCity",
                    Status = "City",
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, ConstructionId = 30, DefinitionName = "Workshop", TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>()
                };
                if (isAvailable.HasValue || isSharedPart.HasValue)
                {
                    city.AvailableConstructions.Add(new AvailableConstructionDto
                    {
                        DefinitionName = "FundExact",
                        Category = "EmpireWideConstructionParticipation",
                        IsSharedParticipation = isSharedPart,
                        IsAvailable = isAvailable == true,
                        FullFailureFlags = fullFlags,
                        FailureFlags = flags
                    });
                }
                v.Settlements.Add(city);
                v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                {
                    DefinitionName = "Temple",
                    ParticipationDefinitionName = "FundExact",
                    IsAllocated = true,
                    EmpireIndex = 0,
                    Status = "InConstruction",
                    TileIndex = 77,
                    ParticipatingSettlementGuids = new List<ulong>()
                });
                return v;
            }

            static QueueTool.QueueInputException ExpectReject(EmpireCompleteHumanView v, string item)
            {
                try
                {
                    QueueTool.MakeQueuePlan(v, "bf1", new Dictionary<string, string>
                    {
                        ["op"] = "shared",
                        ["cityId"] = "791",
                        ["item"] = item
                    }, false);
                }
                catch (QueueTool.QueueInputException ex)
                {
                    Assert(ex.Code == "SharedProjectUnavailable", $"Expected SharedProjectUnavailable, got {ex.Code} ({ex.Message})");
                    return ex;
                }
                throw new InvalidOperationException($"Expected SharedProjectUnavailable for item={item}.");
            }

            var besieged = MakeSharedView(isAvailable: false, isSharedPart: true, fullFlags: "SettlementBesieged|ConstructionInsideBattle", flags: "SettlementBesieged");
            var exBesieged = ExpectReject(besieged, "FundExact");
            Assert(exBesieged.Message.Contains("SettlementBesieged|ConstructionInsideBattle", StringComparison.Ordinal) &&
                   !exBesieged.Message.Contains("parent name cannot authorize", StringComparison.Ordinal),
                $"BF[1] must report actual blockers instead of blaming parent name:\n{exBesieged.Message}");

            var unknownFlag = MakeSharedView(isAvailable: false, isSharedPart: true, fullFlags: "", flags: "None");
            var exUnknown = ExpectReject(unknownFlag, "FundExact");
            Assert(exUnknown.Message.Contains("FailureFlags=unknown", StringComparison.Ordinal),
                $"Missing blockers must emit FailureFlags=unknown:\n{exUnknown.Message}");

            var notShared = MakeSharedView(isAvailable: true, isSharedPart: false, fullFlags: "", flags: "None");
            var exNotShared = ExpectReject(notShared, "FundExact");
            Assert(exNotShared.Message.Contains("not a shared-project participation entry", StringComparison.Ordinal),
                $"Non-shared entry message wrong:\n{exNotShared.Message}");

            var wrongParent = ExpectReject(besieged, "Temple");
            Assert(wrongParent.Message.Contains("parent name cannot authorize", StringComparison.Ordinal),
                $"Parent name rejection must keep exact guidance:\n{wrongParent.Message}");

            var ready = MakeSharedView(isAvailable: true, isSharedPart: true, fullFlags: null, flags: "None");
            var plan = QueueTool.MakeQueuePlan(ready, "bf1-ok", new Dictionary<string, string>
            {
                ["op"] = "shared",
                ["cityId"] = "791",
                ["item"] = "FundExact"
            }, false);
            Assert(plan.Orders.Single().ActionType == "participate_shared_project",
                "Valid available participation entry must still succeed.");
        });

        run("SR02-5: WonderPlacementSiteRegistry scales cities and coords under HighCapacity and preserves WonderPlacementEnricher.MaxWondersPerTurn pin", () =>
        {
            Assert(WonderPlacementEnricher.MaxWondersPerTurn == 8,
                "WonderPlacementEnricher.MaxWondersPerTurn must remain 8 (pinned by V065Hygiene/V065P0Regression).");

            WonderPlacementSiteRegistry.ClearAllForTesting();
            try
            {
                var view = BuildBaseView(empireIndex: 0, turn: 40, frame: 99, eraIndex: 2);
                view.Meta.GameId = "sr02-wonder";
                view.Meta.LoadId = "sr02-load";
                var wonder = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Era2_Colossus" };
                var validTiles = new List<DistrictPlacementOptionDto>();
                var perSett = new List<WonderPlacementSiteDto>();
                for (int c = 0; c < 7; c++)
                {
                    ulong guid = (ulong)(5000 + c);
                    view.Settlements.Add(new SettlementCompleteState { SettlementGuid = guid, Name = $"WonderCity{c}", Status = "City" });
                    var indices = Enumerable.Range(0, 5).Select(k => (c + 1) * view.Meta.WorldWidth + 10 + k).ToList();
                    foreach (int ti in indices)
                        validTiles.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = ti % view.Meta.WorldWidth, Row = ti / view.Meta.WorldWidth, TerritoryIndex = c + 1 });
                    perSett.Add(new WonderPlacementSiteDto { SettlementGuid = guid, SettlementName = $"WonderCity{c}", ValidTileCount = 5, ValidTileIndices = indices });
                }
                var preview = new WonderPlacementPreviewDto
                {
                    EmpireIndex = 0,
                    DefinitionName = wonder.DefinitionName,
                    Succeeded = true,
                    ValidTileCount = validTiles.Count,
                    ValidTiles = validTiles,
                    PerSettlement = perSett
                };
                WonderPlacementSiteRegistry.RecordFromPreview(0, view.Meta.Turn, wonder.DefinitionName, preview, view.Meta.GameId, view.Meta.LoadId);

                string leg = WonderPlacementSiteRegistry.FormatEngineSiteBreakdownForPolicy(view, wonder, PromptBudgetPolicy.Legacy80K);
                string hi = WonderPlacementSiteRegistry.FormatEngineSiteBreakdownForPolicy(view, wonder, PromptBudgetPolicy.HighCapacity1M70);
                Assert(leg.Contains("+3 more own city/cities", StringComparison.Ordinal) && leg.Contains("+2 more; use map_city", StringComparison.Ordinal),
                    $"Legacy site breakdown must preserve 4-city/3-coord caps:\n{leg}");
                Assert(!hi.Contains("more own city/cities", StringComparison.Ordinal) && !hi.Contains("more; use map_city", StringComparison.Ordinal),
                    $"HighCapacity site breakdown must show all 7 cities and all 5 coords each:\n{hi}");
                for (int c = 0; c < 7; c++)
                    Assert(hi.Contains($"cityId={5000 + c}", StringComparison.Ordinal), $"Missing WonderCity{c}:\n{hi}");
                Assert(hi.Contains("(14,7)[Terr#7]", StringComparison.Ordinal), $"Missing last coord of WonderCity6:\n{hi}");
            }
            finally
            {
                WonderPlacementSiteRegistry.ClearAllForTesting();
            }
        });

        run("SR02-6: All SR-02 modified/created files satisfy line caps, EOL, zero BOM, lexical brace balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/V065RenderFacts.cs", 700, true),
                ("src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.WondersAndProjects.cs", 220, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, false),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.HighCap.cs", 250, true),
                ("src/HumankindArena.CliHost/WonderPlacementSiteRegistry.cs", 400, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs", 220, true),
                ("src/HumankindArena.Orchestrator/Tests/SR02EarlyProgressTests.cs", 1000, true)
            };

            string nullZeroPat = @"\?\?\s*" + "0" + @"\b";
            string nullMaxPat = @"\?\?\s*int\." + "MaxValue" + @"\b";
            string emptyCatchPat = @"catch\s*\{\s*" + @"\}";
            string negOnePat = @"\b=\s*-" + "1" + @"\b";
            string secretPat = @"\bsk-" + "st-";
            var forbidden = new Regex(nullZeroPat + "|" + nullMaxPat + "|" + emptyCatchPat + "|" + negOnePat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, maxLines, requireLf) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                if (requireLf)
                    Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF line endings.");
                string text = File.ReadAllText(full);
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");
                Assert(CountBracesLexically(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!forbidden.IsMatch(text), $"{rel} triggered strict-gate forbidden pattern check.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int empireIndex, int turn, int frame, int eraIndex)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = empireIndex,
                Turn = turn,
                SandboxFrame = frame,
                BridgeVersion = "0.6.20",
                WorldWidth = 80,
                WorldHeight = 40,
                NumberOfMajorEmpires = 4
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = eraIndex
            }
        };
    }

    private static EmpireCompleteHumanView BuildBuilderAffinityView(int cityCount)
    {
        var view = BuildBaseView(empireIndex: 1, turn: 20, frame: 55, eraIndex: 1);
        view.EraAndCulture.AffinityOrientation = "Builder";
        var set = new AffinityChoiceSet
        {
            ViewerEmpireIndex = 1,
            Turn = 20,
            SandboxFrame = 55,
            Ability = AffinityChoices.Builder
        };
        for (int i = 0; i < cityCount; i++)
        {
            ulong id = (ulong)(101 + i);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = id, Name = $"BuildCity{i}", Status = "City" });
            set.Targets.Add(new AffinityChoice
            {
                TargetId = id,
                FailureFlags = "None",
                ToggledOn = false,
                CooldownTurns = 0,
                ActiveDurationMaximum = 5,
                CooldownDuration = 4
            });
        }
        view.EraAndCulture.AffinityTargets = set;
        return view;
    }

    private static EmpireCompleteHumanView BuildNationalProjectView(int buildableCount, int blockedCount)
    {
        var view = BuildBaseView(empireIndex: 1, turn: 80, frame: 240, eraIndex: 2);
        const string defName = "Extension_NationalProject_SpaceRace_Level1";
        int total = buildableCount + blockedCount;
        for (int c = 0; c < total; c++)
        {
            bool canBuild = c < buildableCount;
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = (ulong)(2000 + c),
                Name = canBuild ? $"ProjCity{c}" : $"BlockedCity{c}",
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = defName,
                        Category = "NationalProject",
                        IsPositionable = true,
                        IsAvailable = canBuild,
                        FailureFlags = canBuild ? "None" : "NoValidTileInRegion",
                        ProductionCostExact = 6350m
                    }
                }
            });
        }
        view.WondersAndProjects.NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
        {
            new()
            {
                ViewerEmpireIndex = 1,
                Family = "NationalProjectFamily_SpaceRace",
                DefinitionName = defName,
                NationalProjectLevel = 1,
                NeedToBeUnlocked = true,
                IsUnlocked = true,
                IsForbidden = false,
                ProductionCostExact = 6350m
            }
        };
        return view;
    }

    private static int CountBracesLexically(string s)
    {
        int i = 0;
        int n = s.Length;
        int depth = 0;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '}')
                {
                    if (i + 1 < n && s[i + 1] == '}') i += 2;
                    else i++;
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR02EarlyProgress assertion failed: " + message);
    }
}
