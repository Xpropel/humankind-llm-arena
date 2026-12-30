using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-06 Alpha verification suite:
/// 1) NativeSentinelAttribute contract and non-breaking [NativeSentinel] annotations across
///    BattleReportModels, MilitaryCombatModels, BattlePreviewModels, and EngineFlags
/// 2) Purged PlayerScope MR-06 null-vs-false/unknown behavior (MercenaryScope, ViewerArmyProjection,
///    GrievanceBatch, SurrenderLedger, TacticalGuard, MinorFactionDisplayExtensions, FormationRoster)
/// 3) Bridge MR-06 purges + ArmyCursor nullable wire default fill + C# 7.3 &amp; line-cap hygiene
/// 4) PlayerDataAudit --fallback-audit tooling contract, Build-Arena.ps1 gate, and allowlist schema
/// </summary>
public static class MR06FallbackAuditAndBridgeMilTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")) &&
                    File.Exists(Path.Combine(dir.FullName, "tools", "PlayerDataAudit", "FallbackAudit.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/FallbackAuditAllowlist.json.");
        }

        static void AssertAnnotatedIntSentinel(Type type, object instance, params string[] propNames)
        {
            foreach (string propName in propNames)
            {
                PropertyInfo? prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
                Assert(prop != null, $"{type.Name}.{propName} missing.");
                Assert(prop!.PropertyType == typeof(int), $"{type.Name}.{propName} signature changed from int.");
                var attr = prop.GetCustomAttribute<NativeSentinelAttribute>();
                Assert(attr != null && !string.IsNullOrWhiteSpace(attr.Meaning),
                    $"{type.Name}.{propName} missing [NativeSentinel].");
                int defaultValue = (int)prop.GetValue(instance)!;
                Assert(defaultValue == -1, $"{type.Name}.{propName} default expected -1, got {defaultValue}.");
            }
        }

        run("MR06-01 (Contracts): NativeSentinelAttribute validation and military DTO = -1 annotations stay non-breaking", () =>
        {
            bool threwEmpty = false;
            try { _ = new NativeSentinelAttribute("   "); }
            catch (ArgumentException) { threwEmpty = true; }
            Assert(threwEmpty, "NativeSentinelAttribute must reject whitespace meaning.");

            var attr = new NativeSentinelAttribute("test sentinel");
            Assert(attr.Meaning == "test sentinel", "NativeSentinelAttribute did not preserve meaning.");

            AssertAnnotatedIntSentinel(typeof(FormationTarget), new FormationTarget(), "Tile");
            AssertAnnotatedIntSentinel(typeof(VisibleFortification), new VisibleFortification(), "TileIndex", "EmpireIndex");
            AssertAnnotatedIntSentinel(typeof(BattleViewerTurnDto), new BattleViewerTurnDto(), "EmpireIndex", "CurrentTurn");
            AssertAnnotatedIntSentinel(typeof(BattleReportDto), new BattleReportDto(),
                "AttackerEmpireIndex", "DefenderEmpireIndex", "AttackerTileIndex", "DefenderTileIndex");
            AssertAnnotatedIntSentinel(typeof(BattleReportGroupDto), new BattleReportGroupDto(), "LeaderEmpireIndex");
            AssertAnnotatedIntSentinel(typeof(BattleReportUnitDto), new BattleReportUnitDto(),
                "EmpireIndex", "TileIndex", "Column", "Row");
            AssertAnnotatedIntSentinel(typeof(BattleExternalSupportDto), new BattleExternalSupportDto(),
                "EmpireIndex", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(BattleReinforcementDto), new BattleReinforcementDto(),
                "EmpireIndex", "TileIndex", "DestinationTileIndex");
            AssertAnnotatedIntSentinel(typeof(BombardPreviewDto), new BombardPreviewDto(), "CenterTileIndex");
            AssertAnnotatedIntSentinel(typeof(BombardResultDto), new BombardResultDto(), "EmpireIndex", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(BombardAntiAirSourceDto), new BombardAntiAirSourceDto(), "TileIndex");

            AssertAnnotatedIntSentinel(typeof(SquadronCompleteState), new SquadronCompleteState(), "TileIndex", "TerritoryIndex");
            AssertAnnotatedIntSentinel(typeof(OwnStrikeReport), new OwnStrikeReport(), "Viewer", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(NuclearStrikeDto), new NuclearStrikeDto(),
                "InstigatorEmpireIndex", "TargetEmpireIndex", "TargetTileIndex");
            AssertAnnotatedIntSentinel(typeof(ActiveRansackDto), new ActiveRansackDto(),
                "ArmyEmpireIndex", "TargetEmpireIndex", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(ActiveInfiltrationDto), new ActiveInfiltrationDto(),
                "ArmyEmpireIndex", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(ActiveTradeTheftDto), new ActiveTradeTheftDto(),
                "StealerEmpireIndex", "TileIndex");
            AssertAnnotatedIntSentinel(typeof(BattleCompleteState), new BattleCompleteState(),
                "EmpirePlayingIndex", "AttackerEmpireIndex", "DefenderEmpireIndex",
                "BattleTileIndex", "BattleColumn", "BattleRow");

            AssertAnnotatedIntSentinel(typeof(BattlePreviewRequestDto), new BattlePreviewRequestDto(),
                "ExpectedTurn", "TargetTileIndex");
            AssertAnnotatedIntSentinel(typeof(BattlePreviewDto), new BattlePreviewDto(),
                "ViewerEmpireIndex", "Turn", "AttackerEmpireIndex", "DefenderEmpireIndex",
                "AttackerTileIndex", "BattleTileIndex", "BattleColumn", "BattleRow");
            AssertAnnotatedIntSentinel(typeof(BattleGroupPreviewDto), new BattleGroupPreviewDto(), "EmpireIndex");
            AssertAnnotatedIntSentinel(typeof(BattlePreviewArmyRefDto), new BattlePreviewArmyRefDto(),
                "EmpireIndex", "TileIndex", "Column", "Row");
            AssertAnnotatedIntSentinel(typeof(BattlePreviewUnitDto), new BattlePreviewUnitDto(),
                "EmpireIndex", "TileIndex", "Column", "Row");
            AssertAnnotatedIntSentinel(typeof(BattleCapturePointDto), new BattleCapturePointDto(),
                "TileIndex", "Column", "Row", "OwnerEmpireIndex");

            var unit = new BattleUnitDto();
            Assert(unit.CombatHealthRatio == null && unit.TotalHealth == null &&
                   unit.AttackDamage == null && unit.UnitsKilled == null,
                "BattleUnitDto nullable combat metrics must default to null, never -1.");
        });

        run("MR06-02 (PlayerScope): MercenaryScope.KnownPartyOrNull distinguishes null from 0 and preserves KnownParty sentinel", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    NumberOfMajorEmpires = 3,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new FameStandingDto { EmpireIndex = 0 },
                        new FameStandingDto { EmpireIndex = 2 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto>
                    {
                        new MinorFactionRelationDto { MinorEmpireIndex = 5 }
                    }
                }
            };

            Assert(MercenaryScope.KnownPartyOrNull(view, 0) == 0, "Own seat 0 must stay 0.");
            Assert(MercenaryScope.KnownPartyOrNull(view, 1) == null, "Unmet major seat must return null.");
            Assert(MercenaryScope.KnownPartyOrNull(view, 4) == null, "Unmet minor seat must return null.");
            Assert(MercenaryScope.KnownPartyOrNull(view, 5) == 5, "Met minor seat must return 5.");
            Assert(MercenaryScope.KnownPartyOrNull(view, -1) == null, "Negative seat must return null.");
            Assert(MercenaryScope.KnownParty(view, 1) == -1 && MercenaryScope.KnownParty(view, 4) == -1,
                "Legacy KnownParty wrapper must preserve -1 sentinel.");

            MethodInfo? mi = typeof(MercenaryScope).GetMethod("KnownParty", BindingFlags.Public | BindingFlags.Static);
            Assert(mi?.GetCustomAttribute<NativeSentinelAttribute>() != null,
                "MercenaryScope.KnownParty must carry [NativeSentinel].");

            MethodInfo? treatyWrapper = typeof(MinorFactionDisplayExtensions).GetMethod("TreatyInfluenceCost", BindingFlags.Public | BindingFlags.Static);
            Assert(treatyWrapper?.GetCustomAttribute<NativeSentinelAttribute>() != null,
                "MinorFactionDisplayExtensions.TreatyInfluenceCost must carry [NativeSentinel].");
            Assert(new MinorFactionRelationDto().TreatyInfluenceCost(0) == -1f,
                "TreatyInfluenceCost must return -1f when TreatyInfluenceCostExact is null.");
        });

        run("MR06-03 (PlayerScope): ViewerArmyProjection never fabricates 0 foreign unit total when Units list is null", () =>
        {
            EmpireCompleteHumanView MakeView(List<UnitCompleteState>? foreignUnits) => new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    WorldWidth = 10,
                    WorldHeight = 10
                },
                Map = new MapVisionState { HexTilesIncluded = false },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>(),
                    OwnSquadrons = new List<SquadronCompleteState>(),
                    VisibleForeignSquadrons = new List<SquadronCompleteState>(),
                    VisibleForeignArmies = new List<ArmyCompleteState>
                    {
                        new ArmyCompleteState
                        {
                            ArmyGuid = 77UL,
                            OwnerEmpireIndex = 1,
                            TileIndex = 12,
                            Column = 2,
                            Row = 1,
                            Units = foreignUnits!
                        }
                    }
                }
            };

            var unknownView = MakeView(null);
            ViewerArmyProjection.Refresh(unknownView, 0);
            Assert(unknownView.Military.ForeignArmyUnitsTotalCount == -1,
                "Null foreign Units list must produce -1 (unknown), not fabricated 0.");

            var emptyView = MakeView(new List<UnitCompleteState>());
            ViewerArmyProjection.Refresh(emptyView, 0);
            Assert(emptyView.Military.ForeignArmyUnitsTotalCount == -1,
                "R08: Active visible foreign army with UnitsTotalCount=-1 and 0 observed rows must produce -1 (unknown), not 0.");

            var populatedView = MakeView(new List<UnitCompleteState> { new UnitCompleteState(), new UnitCompleteState() });
            ViewerArmyProjection.Refresh(populatedView, 0);
            Assert(populatedView.Military.ForeignArmyUnitsTotalCount == 2,
                "Populated foreign Units list must sum exactly.");
        });

        run("MR06-04 (PlayerScope): GrievanceBatch, SurrenderLedger, FormationRoster, and TacticalGuard fail closed on nulls", () =>
        {
            // GrievanceBatch: NumberOfUsableGrievances == null must fail closed (not GetValueOrDefault() -> 0)
            var gView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g",
                    LoadId = "l",
                    Turn = 5,
                    EmpireIndex = 0,
                    NumberOfMajorEmpires = 2,
                    IsAlive = true,
                    IsReady = false,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new FameStandingDto { EmpireIndex = 0 },
                        new FameStandingDto { EmpireIndex = 1 }
                    }
                },
                UnavailableSections = new List<string>(),
                Diplomacy = new DiplomacyCompleteState
                {
                    GrievanceViewerEmpireIndex = 0,
                    Grievances = new List<GrievanceDto>
                    {
                        new GrievanceDto
                        {
                            Index = 0, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1,
                            TurnCreated = 3, Status = "Active", Renounced = false,
                            OverridedByDemand = false, LinkedDemandIndex = -1,
                            GrievanceType = "Trespassing"
                        }
                    },
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new MajorDiplomaticRelationDto
                        {
                            OtherEmpireIndex = 1,
                            IsAtWar = false,
                            DiplomaticState = "Peace",
                            GrievanceOpportunities = new List<GrievanceOpportunityDto>
                            {
                                new GrievanceOpportunityDto
                                {
                                    Action = GrievanceBatch.Demand,
                                    GrievanceIndex = 0,
                                    IsAvailable = true,
                                    BatchAvailable = true,
                                    FailureFlags = "None",
                                    NumberOfUsableGrievances = null,
                                    GrievanceType = "Trespassing",
                                    TurnObserved = 3
                                }
                            }
                        }
                    }
                }
            };
            Assert(GrievanceBatch.Read(gView, 1, GrievanceBatch.Demand) == null,
                "GrievanceBatch must reject null NumberOfUsableGrievances.");

            // SurrenderLedger: null Reparations keeps Unresolved = true and KnownDebit = null while accumulating claims safely
            var draft = new SurrenderPropositionDto
            {
                IncludedTermsComplete = true,
                MoneyRetributionIncluded = true,
                MoneyRetributionCount = null,
                DemandTerms = new List<SurrenderDemandTermDto>
                {
                    new SurrenderDemandTermDto
                    {
                        DemandIndex = 1,
                        Included = true,
                        CurrentValidity = true,
                        DemandGainType = "Money",
                        NumberOfGrievances = 1,
                        MoneyAmount = 25m
                    }
                }
            };
            SurrenderLedger ledger = SurrenderLedger.Read(draft);
            Assert(ledger.Unresolved && ledger.Reparations == null && ledger.KnownDebit == null && ledger.Claims == 25m,
                "SurrenderLedger must keep Reparations/KnownDebit null without coalescing Reparations to 0m.");

            // TacticalGuard: partial battle report (Attacker non-null, Defender null) must fail closed
            var battle = new BattleCompleteState
            {
                BattleGuid = 99UL,
                BattleState = "ContenderRound",
                CurrentRound = 1,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "ContenderRound" },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    Attacker = new BattleReportGroupDto { LeaderEmpireIndex = 0 },
                    Defender = null,
                    Units = new List<BattleReportUnitDto>
                    {
                        new BattleReportUnitDto
                        {
                            EmpireIndex = 1, TileIndex = 5, Column = 5, Row = 0,
                            IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
                            BattleUnitState = "Deployed"
                        }
                    }
                },
                BattleUnits = new List<BattleUnitDto>
                {
                    new BattleUnitDto { EmpireIndex = 1, TileIndex = 5, IsVisibleToViewer = true, IsDead = false }
                }
            };
            var tView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, WorldWidth = 10, WorldHeight = 10 },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" }
                    }
                }
            };
            Assert(!TacticalGuard.VisibleOpponents(tView, battle).Any(),
                "Partial BattleReport (missing Defender group) must fail closed in TacticalGuard.");

            // FormationRoster: null army and null squadron must return null
            Assert(FormationRoster.Select(tView, false, 123UL) == null,
                "FormationRoster.Select must fail closed when formation is absent.");
        });

        run("MR06-05 (Bridge): ArmyCursor nullable wire fill, purged MR-06 Bridge sites, diagnostics, and C# 7.3/line caps", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            string armyCursor = Read("src/HumankindLLMBridge/Orders/ArmyCursor.cs");
            Assert(armyCursor.Contains("ResolveNativePenultimate(int? penultimate)", StringComparison.Ordinal) &&
                   armyCursor.Contains("ResolveNativeIsRanged(bool? ranged)", StringComparison.Ordinal) &&
                   armyCursor.Contains("NativeUnsetPenultimateTile = -1", StringComparison.Ordinal) &&
                   armyCursor.Contains("NativeDefaultIsRangedAction = false", StringComparison.Ordinal) &&
                   !armyCursor.Contains("selection.Penultimate.Value", StringComparison.Ordinal) &&
                   !armyCursor.Contains("selection.Ranged.Value", StringComparison.Ordinal),
                "ArmyCursor.cs must fill native -1/false defaults strictly inside Bridge wire helper.");

            string battleRound = Read("src/HumankindLLMBridge/BattleRoundReader.cs");
            Assert(!battleRound.Contains("private static int ResolveTile(", StringComparison.Ordinal) &&
                   !battleRound.Contains("private static int FindViewerParticipantTile(", StringComparison.Ordinal) &&
                   battleRound.Contains("private static int? ResolveTile(", StringComparison.Ordinal) &&
                   battleRound.Contains("private static int? FindViewerParticipantTile(", StringComparison.Ordinal),
                "BattleRoundReader.cs helpers must return int? instead of -1.");

            string combatOps = Read("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs");
            Assert(!combatOps.Contains("q.UnitGuid ?? 0UL", StringComparison.Ordinal),
                "CombatAndAirPreviews.Operations.cs must not coalesce UnitGuid to 0UL.");

            string deathObs = Read("src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs");
            string moveObs = Read("src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs");
            Assert(!deathObs.Contains("BattleActions?.Length??0", StringComparison.Ordinal) &&
                   !deathObs.Contains("BattleActions?.Length ?? 0", StringComparison.Ordinal) &&
                   !moveObs.Contains("BattleActions?.Length ?? 0", StringComparison.Ordinal),
                "Battle observers must not coalesce null BattleActions?.Length to 0.");

            string tactical = Read("src/HumankindLLMBridge/Orders/TacticalOrders.cs");
            Assert(!tactical.Contains("q.PenultimateTileIndex ?? -1", StringComparison.Ordinal) &&
                   tactical.Contains("NativePenultimateTile(q.PenultimateTileIndex)", StringComparison.Ordinal),
                "TacticalOrders.cs must route PenultimateTileIndex through NativePenultimateTile.");

            string battleViewer = Read("src/HumankindLLMBridge/Extractors/MilitaryBattleViewerFacts.cs");
            string siegeState = Read("src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs");
            Assert(battleViewer.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal) &&
                   siegeState.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                "MilitaryBattleViewerFacts and SiegeStateFacts must call CaptureDiagnostics.Unavailable() in catches.");

            string[] checkedFiles =
            {
                "src/HumankindLLMBridge/Orders/ArmyCursor.cs",
                "src/HumankindLLMBridge/BattleRoundReader.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindLLMBridge/Extractors/MilitaryBattleViewerFacts.cs",
                "src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs",
                "src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs",
                "src/PlayerScope/BridgeGuard/FormationMenu.cs",
                "src/PlayerScope/BridgeGuard/MercenaryScope.cs",
                "src/PlayerScope/BridgeGuard/StrikePreviewGuard.cs",
                "src/PlayerScope/BridgeGuard/TacticalGuard.cs",
                "src/PlayerScope/BridgeGuard/ViewerArmyProjection.cs",
                "src/PlayerScope/BridgeGuard/GrievanceBatch.cs",
                "src/PlayerScope/PlayerRules/MilitaryAndDiplomacyModelsExtensions.cs",
                "src/PlayerScope/PlayerRules/SurrenderLedger.cs",
                "tools/PlayerDataAudit/FallbackAudit.cs",
                "tools/PlayerDataAudit/FallbackAudit.Allowlist.cs"
            };
            static string StripComments(string source) =>
                Regex.Replace(source, @"//.*?$|/\*.*?\*/", "", RegexOptions.Multiline | RegexOptions.Singleline);

            foreach (string rel in checkedFiles)
            {
                string raw = Read(rel);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= 980, $"{rel} has {lineCount} lines (cap 980).");
                if (rel.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal) ||
                    rel.StartsWith("src/PlayerScope/BridgeGuard/", StringComparison.Ordinal))
                {
                    string code = StripComments(raw);
                    Assert(!code.Contains("is not ", StringComparison.Ordinal),
                        $"{rel} must not contain C# 9 'is not ' pattern.");
                }
            }
        });

        run("MR06-06 (Tooling): FallbackAudit gate wiring, 14 MP-* rules, exit codes, and allowlist schema v1", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            string programCs = Read("tools/PlayerDataAudit/Program.cs");
            Assert(programCs.Contains("\"--fallback-audit\"", StringComparison.Ordinal) &&
                   programCs.Contains("FallbackAudit.RunCli(args)", StringComparison.Ordinal),
                "Program.cs must dispatch --fallback-audit to FallbackAudit.RunCli.");

            string buildScript = Read("scripts/Build-Arena.ps1");
            int isoIdx = buildScript.IndexOf("--isolation", StringComparison.Ordinal);
            int fbIdx = buildScript.IndexOf("--fallback-audit", StringComparison.Ordinal);
            Assert(isoIdx >= 0 && fbIdx > isoIdx &&
                   buildScript.Contains("FallbackAuditAllowlist.json", StringComparison.Ordinal) &&
                   buildScript.Contains("--mode strict", StringComparison.Ordinal),
                "Build-Arena.ps1 must run --fallback-audit --mode strict with allowlist after --isolation.");

            string auditCs = Read("tools/PlayerDataAudit/FallbackAudit.cs");
            string[] expectedRules =
            {
                "MP-NUM-ZERO", "MP-COLL-COUNT-ZERO", "MP-GUID-ZERO", "MP-NUM-LITERAL",
                "MP-NEG1-COALESCE", "MP-PARAM-ZERO", "MP-BOOL-FAILOPEN", "MP-BOOL-DEFAULT",
                "MP-SENTINEL-LITERAL", "MP-GVOD-NULLABLE", "MP-RET-NEG1",
                "MP-STR-DOMAIN-DEFAULT", "MP-EMPTY-CATCH", "MP-DTO-NEG1"
            };
            foreach (string rule in expectedRules)
                Assert(auditCs.Contains("\"" + rule + "\"", StringComparison.Ordinal), $"FallbackAudit missing rule {rule}.");
            Assert(auditCs.Contains("ExitFallbackViolation = 16", StringComparison.Ordinal) &&
                   auditCs.Contains("ExitAllowlistError = 17", StringComparison.Ordinal) &&
                   auditCs.Contains("TestRules(", StringComparison.Ordinal),
                "FallbackAudit must define exit codes 16/17 and TestRules().");

            using var doc = JsonDocument.Parse(Read("docs/FallbackAuditAllowlist.json"));
            var rootEl = doc.RootElement;
            Assert(rootEl.GetProperty("schemaVersion").GetString() == "MR06-FallbackAuditAllowlist-v1",
                "Allowlist schemaVersion mismatch.");
            var entries = rootEl.GetProperty("entries");
            Assert(entries.ValueKind == JsonValueKind.Array && entries.GetArrayLength() >= 1,
                "Allowlist entries must be a non-empty array.");
            string[] reqFields = { "ruleId", "file", "symbol", "reason", "owner", "ticket", "expiresOrPermanent" };
            foreach (var entry in entries.EnumerateArray())
            {
                foreach (string field in reqFields)
                {
                    Assert(entry.TryGetProperty(field, out var val) &&
                           val.ValueKind == JsonValueKind.String &&
                           !string.IsNullOrWhiteSpace(val.GetString()),
                        $"Allowlist entry missing non-empty '{field}'.");
                }
                string relFile = entry.GetProperty("file").GetString()!;
                Assert(!relFile.Contains("..", StringComparison.Ordinal) &&
                       !Regex.IsMatch(relFile, @"^[A-Za-z]:") &&
                       File.Exists(Path.Combine(root, relFile.Replace('/', Path.DirectorySeparatorChar))),
                    $"Allowlist file missing or unsafe: {relFile}");
            }
        });
    }
}
