using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static string StripCSharpStringAndCharLiterals(string code)
    {
        var sb = new StringBuilder(code.Length);
        int i = 0;
        while (i < code.Length)
        {
            char c = code[i];
            if (c == '@' && i + 1 < code.Length && code[i + 1] == '"')
            {
                sb.Append("\"\"");
                i += 2;
                while (i < code.Length)
                {
                    if (code[i] == '"')
                    {
                        if (i + 1 < code.Length && code[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(quote).Append(quote);
                i++;
                while (i < code.Length)
                {
                    if (code[i] == '\\') { i += 2; continue; }
                    if (code[i] == quote) { i++; break; }
                    i++;
                }
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static List<(string FileName, int Order, string FieldName, string Initializer)> ExtractStaticReadonlyDecls(
        IEnumerable<(string FileName, string Source)> files)
    {
        var decls = new List<(string FileName, int Order, string FieldName, string Initializer)>();
        var rxStaticReadonly = new Regex(@"\bstatic\s+readonly\b", RegexOptions.CultureInvariant);

        foreach (var (fileName, source) in files)
        {
            string cleaned = StripCSharpStringAndCharLiterals(StripCSharpComments(source));
            int order = 0;
            foreach (Match m in rxStaticReadonly.Matches(cleaned))
            {
                int pos = m.Index + m.Length;
                int semi = cleaned.IndexOf(';', pos);
                if (semi < 0) continue;
                string stmt = cleaned[pos..semi].Trim();
                if (stmt.Length == 0) continue;

                // Skip type specification (handles generic <...> and array [] suffixes).
                int idx = 0;
                int angle = 0;
                while (idx < stmt.Length)
                {
                    char ch = stmt[idx];
                    if (ch == '<') angle++;
                    else if (ch == '>' && angle > 0) angle--;
                    else if (angle == 0 && char.IsWhiteSpace(ch))
                    {
                        int next = idx;
                        while (next < stmt.Length && char.IsWhiteSpace(stmt[next])) next++;
                        if (next < stmt.Length && stmt[next] != '<' && stmt[next] != '[')
                        {
                            idx = next;
                            break;
                        }
                    }
                    idx++;
                }
                if (idx >= stmt.Length) continue;
                string rest = stmt[idx..];

                // Split declarators on top-level commas.
                var parts = new List<string>();
                int start = 0, paren = 0, brace = 0, bracket = 0, ang = 0;
                for (int k = 0; k < rest.Length; k++)
                {
                    char ch = rest[k];
                    if (ch == '(') paren++;
                    else if (ch == ')') paren = Math.Max(0, paren - 1);
                    else if (ch == '{') brace++;
                    else if (ch == '}') brace = Math.Max(0, brace - 1);
                    else if (ch == '[') bracket++;
                    else if (ch == ']') bracket = Math.Max(0, bracket - 1);
                    else if (ch == '<') ang++;
                    else if (ch == '>' && ang > 0) ang--;
                    else if (ch == ',' && paren == 0 && brace == 0 && bracket == 0 && ang == 0)
                    {
                        parts.Add(rest[start..k]);
                        start = k + 1;
                    }
                }
                parts.Add(rest[start..]);

                foreach (string part in parts)
                {
                    int eq = part.IndexOf('=');
                    string lhs = (eq >= 0 ? part[..eq] : part).Trim();
                    string rhs = eq >= 0 ? part[(eq + 1)..].Trim() : string.Empty;
                    if (Regex.IsMatch(lhs, @"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant))
                    {
                        decls.Add((fileName, order++, lhs, rhs));
                    }
                }
            }
        }
        return decls;
    }

    private static List<string> FindCrossPartialStaticInitViolations(
        IEnumerable<(string FileName, string Source)> files)
    {
        var decls = ExtractStaticReadonlyDecls(files);
        var ownerMap = new Dictionary<string, (string FileName, int Order)>(StringComparer.Ordinal);
        foreach (var d in decls)
            ownerMap[d.FieldName] = (d.FileName, d.Order);

        var violations = new List<string>();
        var rxIdent = new Regex(@"\b[A-Za-z_][A-Za-z0-9_]*\b", RegexOptions.CultureInvariant);
        foreach (var d in decls)
        {
            if (string.IsNullOrEmpty(d.Initializer)) continue;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match tok in rxIdent.Matches(d.Initializer))
            {
                string id = tok.Value;
                if (!seenIds.Add(id)) continue;
                if (!ownerMap.TryGetValue(id, out var target)) continue;
                if (!string.Equals(target.FileName, d.FileName, StringComparison.Ordinal))
                {
                    violations.Add($"{d.FileName}:{d.FieldName} initializes from {target.FileName}:{id}");
                }
                else if (target.Order >= d.Order)
                {
                    violations.Add($"{d.FileName}:{d.FieldName} forward-references {id}");
                }
            }
        }
        return violations;
    }

    internal static void RunDeepRound04ALiveBugFixesTests(Action<string, Action> Run)
    {
        Run("DeepR4A-1: EmpireAndSocietyPreviews.Districts.cs uses local sim types with ZERO cross-partial-file static-init dependencies across all EmpireAndSocietyPreviews.*.cs", () =>
        {
            string distCode = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs");
            string distRaw = V065Source("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs");
            Assert(distCode.Contains("SettlementSimTypeLocal", StringComparison.Ordinal) &&
                   distCode.Contains("DistrictSimTypeLocal", StringComparison.Ordinal) &&
                   distRaw.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.District\")", StringComparison.Ordinal) &&
                   distRaw.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.Settlement\")", StringComparison.Ordinal) &&
                   distCode.Contains("PiDistPropSettlementEntity", StringComparison.Ordinal) &&
                   !distCode.Contains("ExtDistrictSimType", StringComparison.Ordinal) &&
                   !distCode.Contains("ExtSettlementSimType", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Districts.cs must declare local DistrictSimTypeLocal/SettlementSimTypeLocal and have zero cross-file Ext*SimType references.");

            // Verify scanner catches cross-partial static-init bugs on a synthetic repro.
            var syntheticBug = FindCrossPartialStaticInitViolations(new[]
            {
                ("A.Districts.cs", "static partial class C { private static readonly FieldInfo FiA = ExtDistType != null ? AccessTools.Field(ExtDistType, \"X\") : null; }"),
                ("A.PropertyDetails.cs", "static partial class C { private static readonly Type ExtDistType = AccessTools.TypeByName(\"T\"); }")
            });
            Assert(syntheticBug.Count == 1 && syntheticBug[0].Contains("FiA", StringComparison.Ordinal) &&
                   syntheticBug[0].Contains("ExtDistType", StringComparison.Ordinal),
                "Cross-partial static-init scanner must detect cross-file static readonly initializer dependencies.");

            // Scan ALL live EmpireAndSocietyPreviews*.cs partial files.
            string ordersDir = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Orders");
            var previewFiles = Directory.GetFiles(ordersDir, "EmpireAndSocietyPreviews*.cs")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), File.ReadAllText(p)))
                .ToList();
            Assert(previewFiles.Count >= 5, $"Expected >= 5 EmpireAndSocietyPreviews*.cs partial files, found {previewFiles.Count}.");

            var violations = FindCrossPartialStaticInitViolations(previewFiles);
            Assert(violations.Count == 0,
                $"Cross-partial-file static readonly initializer dependency detected:\n{string.Join("\n", violations)}");
        });

        Run("DeepR4A-2: Default military/late_war compacts >=6 patrols, baseline NoUnitsCanBeStealth armies, and >=4 identical statuses to 1 crisp page (<12KB) while subviews stay verbatim", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;

            // 21 territory air patrols (live T356 scale, including own units + visible foreign + FoW unknown).
            var patrols = new List<TerritoryAirPatrolDto>();
            for (int t = 1; t <= 21; t++)
            {
                patrols.Add(new TerritoryAirPatrolDto
                {
                    TerritoryIndex = t,
                    PatrollingUnitCount = t <= 15 ? 2 : null,
                    OwnPatrollingUnitGuids = t <= 8 ? new List<ulong> { (ulong)(900 + t) } : new List<ulong>(),
                    ForeignPatrollingUnitCount = t <= 15 ? (t % 3 == 0 ? 1 : 0) : null
                });
            }

            // 40 baseline non-stealth armies (NoUnitsCanBeStealth / SomeUnitsCannotBeStealth) + 2 real uncovered spy armies.
            var stealthList = new List<ArmyStealthDetailDto>();
            for (int i = 1; i <= 40; i++)
            {
                stealthList.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7200 + i),
                    UncoveredCauseFlags = i % 2 == 0 ? "NoUnitsCanBeStealth" : "SomeUnitsCannotBeStealth",
                    IsWatchingCity = false,
                    IsDecoy = false,
                    IsTrespassingFatal = false,
                    SpyHuntedDamageRatioExact = 0m,
                    IsSpyHuntedFatal = false,

                });
            }
            stealthList.Add(new ArmyStealthDetailDto
            {
                ArmyGuid = 7901UL,
                UncoveredCauseFlags = "StealthValueDepleted",
                IsWatchingCity = true,
                IsDecoy = false,
                IsTrespassingFatal = false,
                SpyHuntedDamageRatioExact = 0.25m,
                IsSpyHuntedFatal = false,

            });
            stealthList.Add(new ArmyStealthDetailDto
            {
                ArmyGuid = 7902UL,
                UncoveredCauseFlags = "SomeUnitsCannotBeStealth | StealthValueDepleted",
                IsWatchingCity = false,
                IsDecoy = false,
                IsTrespassingFatal = false,
                SpyHuntedDamageRatioExact = 0m,
                IsSpyHuntedFatal = false,

            });

            // 20 Outlaw units + 15 Rested armies + 30 Supplied units + 2 Spy Hunted armies (<4 -> verbatim).
            var statuses = new List<EntityActiveStatusesDto>();
            for (int i = 1; i <= 20; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(8000 + i),
                    EntityKind = "Unit",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new() { DefinitionName = "Status_Unit_Outlaw", LocalizedName = "Outlaw", State = "Running", RemainingTurns = 3, InitialDuration = 5, TurnWhenApplied = 354 }
                    }
                });
            }
            for (int i = 1; i <= 15; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(8100 + i),
                    EntityKind = "Army",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new() { DefinitionName = "Status_Army_Rested", LocalizedName = "Rested", State = "Running", RemainingTurns = 2, InitialDuration = 2, TurnWhenApplied = 355 }
                    }
                });
            }
            for (int i = 1; i <= 30; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(8200 + i),
                    EntityKind = "Unit",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new() { DefinitionName = "Status_Unit_StartedAlliedTerritory", LocalizedName = "Supplied", State = "Running", RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue, TurnWhenApplied = 300 }
                    }
                });
            }
            for (int i = 1; i <= 2; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(8900 + i),
                    EntityKind = "Army",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new() { DefinitionName = "Status_Army_SpyHunted", LocalizedName = "Spy Hunted", State = "Running", RemainingTurns = 2, InitialDuration = 4, TurnWhenApplied = 354 }
                    }
                });
            }

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 3560,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = patrols,
                OwnArmyStealthDetails = stealthList,
                OwnArmyStatuses = statuses
            };

            var compact = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(compact.Succeeded &&
                   compact.Feedback.StartsWith("[Panel page 1/1]", StringComparison.Ordinal) &&
                   compact.Feedback.Length < 12000,
                $"T356-scale default military/late_war must fit in 1 crisp page (<12KB); len={compact.Feedback.Length}:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("21 territories covered", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("targetId=\"patrols\"", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("6 terrs unknown", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("  - Terr#21:", StringComparison.Ordinal),
                $"Default late_war must compact >=6 air patrols without masking unknown foreign counts:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("40 armies without highlighted activity", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("armyId=7901", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("armyId=7902", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("armyId=7240", StringComparison.Ordinal),
                $"Default late_war must fold NoUnitsCanBeStealth/SomeUnitsCannotBeStealth baseline armies while keeping uncovered spies verbatim:\n{compact.Feedback}");
            Assert(compact.Feedback.Contains("Outlaw (3/5t, State=Running): 20 Units", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Rested (2/2t, State=Running): 15 Armies", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Supplied (permanent, State=Running): 30 Units", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Army `8901`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Army `8902`", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("Unit `8020`", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("Army `8115`", StringComparison.Ordinal),
                $"Default late_war must group >=4 identical statuses across all status types while keeping <4 verbatim:\n{compact.Feedback}");

            // Dedicated subviews stay full & verbatim.
            var fullPatrols = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "patrols", null);
            Assert(fullPatrols.Succeeded &&
                   fullPatrols.Feedback.Contains("Terr#1:", StringComparison.Ordinal) &&
                   fullPatrols.Feedback.Contains("Terr#21:", StringComparison.Ordinal),
                $"military/patrols must stay full & verbatim:\n{fullPatrols.Feedback}");

            var stealthIntel = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "stealth_intel", null);
            Assert(stealthIntel.Succeeded &&
                   stealthIntel.Feedback.Contains("armyId=7901", StringComparison.Ordinal) &&
                   stealthIntel.Feedback.Contains("armyId=7201", StringComparison.Ordinal),
                $"military/stealth_intel must remain verbatim for non-None flags:\n{stealthIntel.Feedback}");

            var fullStatuses = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:statuses", null);
            Assert(fullStatuses.Succeeded &&
                   fullStatuses.Feedback.Contains("Unit `8020`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Army `8115`", StringComparison.Ordinal),
                $"late_war:statuses must stay full & verbatim:\n{fullStatuses.Feedback}");

            // <6 patrols fixture stays verbatim even in default late_war.
            view.LateWarTelemetry.TerritoryAirPatrols = patrols.Take(5).ToList();
            var smallPatrols = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(smallPatrols.Succeeded &&
                   smallPatrols.Feedback.Contains("Terr#1:", StringComparison.Ordinal) &&
                   smallPatrols.Feedback.Contains("Terr#5:", StringComparison.Ordinal) &&
                   !smallPatrols.Feedback.Contains("5 territories covered", StringComparison.Ordinal),
                $"<6 patrol fixtures must stay verbatim in default late_war:\n{smallPatrols.Feedback}");
        });

        Run("DeepR4A-3: BattleTurnPanel fixes reinforcement edge header, collapses >=5 identical DirectJoin=False refusals, keeps <5 and DirectJoin=True verbatim, and clarifies SiegeWorks=0/0", () =>
        {
            var view = Batch2BaseView(0);
            view.Meta.Turn = 356;
            view.Military.OwnArmies.Clear();

            var battle = new BattleCompleteState
            {
                BattleGuid = 45641UL,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleState = "Siege",
                IsFinished = false,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "Siege",
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    PlayerControlEnabled = true,
                    ForceAIControl = false,
                    AutoDeploy = false,
                    VisibleArenaTiles = null,
                    VisibleReinforcementEdges = null
                },
                Report = new BattleReportDto { Available = true, RoundCount = 0, Units = new List<BattleReportUnitDto>() }
            };

            // 22 armies failing with identical CannotJoinInnerAreaOfBattle + 1 DirectJoin=True army + 1 concealed OccupiedPosition army.
            for (int i = 0; i < 22; i++)
            {
                ulong aid = (ulong)(5993 + i * 10);
                view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = aid, OwnerEmpireIndex = 0, TileIndex = 10 + i, Column = 1, Row = 1 });
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = aid,
                    TileIndex = 10 + i,
                    EmpireIndex = 0,
                    OwnCandidate = true,
                    IsVisibleToViewer = true,
                    CanJoinHere = false,
                    DestinationTileIndex = -1,
                    DirectJoinFailure = new EngineFlags
                    {
                        EnumType = "BattleReinforcementFailureFlags",
                        MaskHex = "0x1000",
                        Names = new[] { "CannotJoinInnerAreaOfBattle" }
                    }
                });
            }
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 99001UL, OwnerEmpireIndex = 0, TileIndex = 50, Column = 2, Row = 2 });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 99001UL,
                TileIndex = 50,
                EmpireIndex = 0,
                OwnCandidate = true,
                IsVisibleToViewer = true,
                CanJoinHere = true,
                DestinationTileIndex = -1
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 99002UL, OwnerEmpireIndex = 0, TileIndex = 51, Column = 2, Row = 3 });
            battle.Reinforcements.Add(new BattleReinforcementDto
            {
                ArmyGuid = 99002UL,
                TileIndex = 51,
                EmpireIndex = 0,
                OwnCandidate = true,
                IsVisibleToViewer = true,
                CanJoinHere = false,
                DestinationTileIndex = -1,
                DirectJoinFailure = new EngineFlags
                {
                    EnumType = "BattleReinforcementFailureFlags",
                    MaskHex = "0x4",
                    Names = new[] { "OccupiedPosition" }
                }
            });

            view.Military.ActiveBattles.Add(battle);
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 45642UL,
                BattleGuid = 45641UL,
                SettlementGuid = 8801UL,
                SettlementName = "Memphis",
                SiegeState = "WaitTurn",
                TileIndex = 44,
                Column = 4,
                Row = 4,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SettlementFortification = 140f,
                SettlementFortificationExact = 140m,
                SiegeWorksStock = 0f,
                SiegeWorksMax = 0f,
                SiegeWorksNet = 6f,
                SiegeDataSource = "L1",
                SiegeDataStale = false,
                IsVisibleToViewer = true
            });

            string rendered = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            Assert(!rendered.Contains("Reinforcement edge data unavailable.", StringComparison.Ordinal) &&
                   rendered.Contains("No free reinforcement edge tiles currently open/reported; direct-join checks below:", StringComparison.Ordinal),
                $"BattleTurnPanel must clarify missing edge tiles instead of printing contradictory unavailable header:\n{rendered}");
            Assert(rendered.Contains("- 22 armies cannot direct-join (`CannotJoinInnerAreaOfBattle`): [5993, 6003,", StringComparison.Ordinal) &&
                   rendered.Contains("- Reinforcement armyId=99001 DirectJoin=True", StringComparison.Ordinal) &&
                   !rendered.Contains("- Reinforcement armyId=5993", StringComparison.Ordinal) &&
                   !rendered.Contains("OccupiedPosition", StringComparison.Ordinal),
                $"BattleTurnPanel must collapse >=5 identical refusal rows, keep DirectJoin=True verbatim, and never leak concealed refusals:\n{rendered}");
            Assert(rendered.Contains("SiegeWorks=`0` (no siege engine cost target yet; net `+6/t`)", StringComparison.Ordinal) &&
                   !rendered.Contains("SiegeWorks=`0/0`", StringComparison.Ordinal),
                $"BattleTurnPanel must clarify SiegeWorks=0/0 when no siege engine cost target is active:\n{rendered}");

            // <5 identical refusal rows must remain verbatim.
            battle.Reinforcements = battle.Reinforcements.Take(4).ToList();
            string smallRendered = EnginePanelInspector.InspectPanel(view, "military", "battle:45641");
            Assert(smallRendered.Contains("- Reinforcement armyId=5993 DirectJoin=False CannotJoinInnerAreaOfBattle", StringComparison.Ordinal) &&
                   smallRendered.Contains("- Reinforcement armyId=6023 DirectJoin=False CannotJoinInnerAreaOfBattle", StringComparison.Ordinal) &&
                   !smallRendered.Contains("armies cannot direct-join", StringComparison.Ordinal),
                $"<5 identical reinforcement refusals must remain verbatim:\n{smallRendered}");
        });

        Run("DeepR4A-4: DefinitionInspector.Extended reconciles EffectiveMatchEndGameThreshold via live WorldSizeFactor & LateSocietyEconomyPanels omits FirstT/Roads=unknown", () =>
        {
            string extCode = V065Code("src/HumankindLLMBridge/DefinitionInspector.Extended.cs");
            string extRaw = V065Source("src/HumankindLLMBridge/DefinitionInspector.Extended.cs");
            foreach (string token in new[]
                     {
                         "FiExtPollutionDisabled",
                         "\"IsPollutionDisabled\"",
                         "FiExtWorldAtmosphere",
                         "\"WorldAtmosphere\"",
                         "FiExtAtmoWorldSizeFactor",
                         "\"WorldSizeFactor\"",
                         "MiExtGetEndGamePollutionThreshold",
                         "\"GetEndGamePollutionThreshold\"",
                         "EffectiveMatchEndGameThreshold:",
                         "WorldSizeFactor=",
                         "PollutionDisabledInCurrentMatch:",
                         "GetAtmospherePollutionThresholdValue"
                     })
            {
                Assert(extRaw.Contains(token, StringComparison.Ordinal),
                    $"DefinitionInspector.Extended.cs must wire live pollution scaling token `{token}`.");
            }
            Assert(!extCode.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !extCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Extended.cs must contain ZERO EffectMapper or LocalEmpire references.");

            // LateSocietyEconomyPanels.FormatTransitNetwork: omit FirstT=unknown / Roads=unknown, preserve native 0, add clarifying note.
            var view = BuildBaseEra1View();
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, Name = "Alpha" },
                new() { TerritoryIndex = 2, Name = "Beta" },
                new() { TerritoryIndex = 3, Name = "Gamma" }
            };
            var links = new List<TransitLineDto>
            {
                new()
                {
                    TransitKind = "PrimaryLandTransit", LeftTerritoryIndex = 1, RightTerritoryIndex = 2,
                    LeftEndpointTileIndex = 10, RightEndpointTileIndex = 20,
                    TurnNumberAtFirstActivation = null, NumberOfTradeRoad = null,
                    TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 4
                },
                new()
                {
                    TransitKind = "Trainline", LeftTerritoryIndex = 2, RightTerritoryIndex = 3,
                    LeftEndpointTileIndex = 21, RightEndpointTileIndex = 31,
                    TurnNumberAtFirstActivation = 0, NumberOfTradeRoad = 0,
                    TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 3
                }
            };
            string rendered = LateSocietyEconomyPanels.FormatTransitNetwork(view, links);
            Assert(rendered.Contains("Static territory-adjacency transit graph; live multi-hop trade routes are in `view_panel(tab=\"trade\")`.", StringComparison.Ordinal) &&
                   !rendered.Contains("FirstT=`unknown`", StringComparison.Ordinal) &&
                   !rendered.Contains("Roads=`unknown`", StringComparison.Ordinal) &&
                   !rendered.Contains("FirstT=unknown", StringComparison.Ordinal) &&
                   !rendered.Contains("Roads=unknown", StringComparison.Ordinal) &&
                   rendered.Contains("FirstT=`0`, Roads=`0`,", StringComparison.Ordinal),
                $"FormatTransitNetwork must omit null FirstT/Roads, preserve native 0, and print clarifying header note:\n{rendered}");
        });

        Run("DeepR4A-5: All Round 4A owned files stay strictly within line ceilings", () =>
        {
            (string Path, int MaxLines)[] caps =
            {
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Districts.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 980),
                ("src/HumankindLLMBridge/DefinitionInspector.Extended.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound04ALiveBugFixesTests.cs", 980)
            };

            foreach (var (rel, cap) in caps)
            {
                Assert(V065FileExists(rel), $"Missing Round 4A file: {rel}");
                int count = V065LineCount(rel);
                Assert(count > 0 && count <= cap, $"{rel} has {count} lines (ceiling {cap}).");
            }
        });
    }
}
