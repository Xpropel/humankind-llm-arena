using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound18CNativePreviewAndWarScoreTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildPreviewView(int viewer = 1, int turn = 356, int frame = 950) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.17",
            GameId = "game-r18c",
            LoadId = "load-r18c",
            Turn = turn,
            SandboxFrame = frame,
            EmpireIndex = viewer,
            EmpireGuid = 77UL,
            EmpireName = $"Empire{viewer}",
            NumberOfMajorEmpires = 4,
            IsAlive = true
        },
        Settlements = new List<SettlementCompleteState>
        {
            new() { SettlementGuid = 818UL, Name = "Assur", Status = "City", MainTerritoryIndex = 3 }
        }
    };

    private static EmpireCompleteHumanView BuildDiplomacyView(
        int viewer,
        int partner,
        bool includePartnerRelation,
        string state = "Peace",
        bool isAtWar = false,
        string warScoreStatus = "None",
        bool fullyKnown = true,
        bool partnerAlive = true,
        bool partnerInKnownFame = true)
    {
        var standings = new List<FameStandingDto>
        {
            new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true }
        };
        if (partnerInKnownFame)
            standings.Add(new FameStandingDto { EmpireIndex = partner, IsSelf = false, IsAlive = partnerAlive });

        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r18c-dip",
                LoadId = "load-r18c-dip",
                Turn = 351,
                SandboxFrame = 50,
                EmpireIndex = viewer,
                EmpireName = $"Empire{viewer}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = standings
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                MajorRelations = new List<MajorDiplomaticRelationDto>()
            }
        };

        if (includePartnerRelation)
        {
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = partner,
                OtherIsAlive = partnerAlive,
                IsFullyKnown = fullyKnown,
                DiplomaticState = state,
                IsAtWar = isAtWar,
                WarScoreStatus = warScoreStatus,
                MyCurrentWarScoreExact = warScoreStatus == "Direct" ? 60m : null,
                TheirCurrentWarScoreExact = warScoreStatus == "Direct" ? 25m : null,
                MyWarSupport = 75f,
                TheirWarSupport = 40f,
                TheirWarSupportKnown = fullyKnown
            });
        }

        return v;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR18C-1: FormatPropertyBreakdown adds inline ForceMax/ForceMin clamp clarity on Surplus/Deficit rows while preserving Cycle6-10 & DeepR2A-3 exclusivity", () =>
        {
            var view = BuildPreviewView();

            // (a) Live 818:prop:Stability case: CurrentValue=100, Surplus=-945 -> uncapped=1045 inline on -945 row.
            string liveSurplus = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "PublicOrderTarget",
                    CurrentValueExact = 100m,
                    LocalizedPropertyName = "Stability",
                    IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = -945m, BaseValue = "Surplus", Line = "" },
                        new() { GainExact = -571m, BaseValue = "None", Line = "-571 Stability from District" }
                    }
                }
            });
            Assert(liveSurplus.Contains(
                       "- `-945` | Base=`Surplus` | (Surplus aggregate line; engine provides no text label) — ForceMax cap clamp to `100` (uncapped `1045`; not a penalty)",
                       StringComparison.Ordinal) &&
                   !liveSurplus.Contains("ForceMin", StringComparison.Ordinal),
                $"Live Surplus inline ForceMax clamp clarity mismatch:\n{liveSurplus}");

            // (b) Null CurrentValueExact preserves Cycle6-10 prefix and falls back cleanly without uncapped value.
            string nullSurplus = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "PublicOrderTarget",
                    CurrentValueExact = null,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = -838m, BaseValue = "Surplus", Line = "" }
                    }
                }
            });
            Assert(nullSurplus.Contains(
                       "- `-838` | Base=`Surplus` | (Surplus aggregate line; engine provides no text label) — ForceMax cap clamp (trims excess above property maximum; not a penalty)",
                       StringComparison.Ordinal) &&
                   !nullSurplus.Contains("uncapped", StringComparison.Ordinal) &&
                   !nullSurplus.Contains("ForceMin", StringComparison.Ordinal),
                $"Null-CurrentValue Surplus fallback mismatch:\n{nullSurplus}");

            // (c) Overflow-safe subtraction (decimal.MaxValue - (-1m)) falls back cleanly without throwing.
            string overflowSurplus = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "PublicOrderTarget",
                    CurrentValueExact = decimal.MaxValue,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = -1m, BaseValue = "Surplus", Line = "" }
                    }
                }
            });
            Assert(overflowSurplus.Contains(
                       " — ForceMax cap clamp (trims excess above property maximum; not a penalty)",
                       StringComparison.Ordinal) &&
                   !overflowSurplus.Contains("ForceMin", StringComparison.Ordinal),
                $"Overflow-safe Surplus fallback mismatch:\n{overflowSurplus}");

            // (d) Base=Deficit emits ForceMin floor clamp inline (and NEVER mentions ForceMax).
            string deficit = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "PublicOrderTarget",
                    CurrentValueExact = 0m,
                    LocalizedPropertyName = "Stability",
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 42m, BaseValue = "Deficit", Line = "" },
                        new() { GainExact = -42m, BaseValue = "None", Line = "-42 Stability from District" }
                    }
                }
            });
            Assert(deficit.Contains(
                       "- `+42` | Base=`Deficit` | (Deficit aggregate line; engine provides no text label) — ForceMin floor clamp to `0` (unclamped `-42`)",
                       StringComparison.Ordinal) &&
                   !deficit.Contains("ForceMax", StringComparison.Ordinal),
                $"Deficit inline ForceMin clamp clarity mismatch:\n{deficit}");

            // (e) Deficit with null CurrentValueExact or overflow never throws and never mentions ForceMax.
            string deficitNull = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "PublicOrderTarget",
                    CurrentValueExact = null,
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 15m, BaseValue = "Deficit", Line = "" }
                    }
                }
            });
            Assert(deficitNull.Contains("- `+15` | Base=`Deficit` | (Deficit aggregate line; engine provides no text label)", StringComparison.Ordinal) &&
                   deficitNull.Contains("ForceMin", StringComparison.Ordinal) &&
                   !deficitNull.Contains("ForceMax", StringComparison.Ordinal),
                $"Null-CurrentValue Deficit mismatch:\n{deficitNull}");

            // (f) Normal breakdown emits neither ForceMax nor ForceMin.
            string normal = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 818UL,
                    PropertyName = "Fortification",
                    CurrentValueExact = 95m,
                    LocalizedPropertyName = "Fortification",
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", Line = "+95 Fortification base" }
                    }
                }
            });
            Assert(!normal.Contains("ForceMax", StringComparison.Ordinal) &&
                   !normal.Contains("ForceMin", StringComparison.Ordinal),
                $"Normal breakdown must not emit ForceMax or ForceMin:\n{normal}");
        });

        runTest("DeepR18C-2: FormatFortificationBreakdown reconciles Settlement.Fortification + District.FortificationBonus == PartsSum while preserving DeepR3 and Cycle4C outputs", () =>
        {
            var view = BuildPreviewView();

            // (a) Live 818:fortification:820 additive case: 95 + 20 = 115.
            string additive = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = 95m,
                    SettlementFortificationLevel = 3,
                    DistrictFortificationBonusExact = 20m,
                    DistrictFortificationHealthRatioExact = 1m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(additive.Contains(
                       "PartsTotal**: PartsSum=`115` (district total = citywide Settlement.Fortification `95` + District.FortificationBonus `20`)",
                       StringComparison.Ordinal) &&
                   additive.Contains("818:prop:Fortification", StringComparison.Ordinal),
                $"Additive fortification reconciliation mismatch:\n{additive}");

            // (b) Non-equal non-additive difference (e.g., extra terrain/other parts or null DistrictBonus).
            string nonAdditive = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = 95m,
                    DistrictFortificationBonusExact = 10m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Terrain", SourceType = "Terrain", NumberOfSources = 1, SourceName = "HighGround" }
                    }
                }
            });
            Assert(nonAdditive.Contains(
                       "PartsTotal**: PartsSum=`115` (PartsSum is this district's combined total across all listed fortification parts; Settlement.Fortification `95` is the citywide contribution)",
                       StringComparison.Ordinal) &&
                   !nonAdditive.Contains("district total = citywide", StringComparison.Ordinal),
                $"Non-additive fortification reconciliation mismatch:\n{nonAdditive}");

            // (c) Overflow-safe add (SettlementFortificationExact = decimal.MaxValue, DistrictBonus = 1m) never throws.
            string overflowFort = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = decimal.MaxValue,
                    DistrictFortificationBonusExact = 1m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 100m, BaseValue = "Standard", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Walls" }
                    }
                }
            });
            Assert(overflowFort.Contains("PartsTotal**: PartsSum=`100` (PartsSum is this district's combined total", StringComparison.Ordinal),
                $"Overflow-safe fortification reconciliation mismatch:\n{overflowFort}");

            // (d) DeepR3 equal case (115 == 115) omits redundant reconciliation suffix and preserves exact DeepR3 output.
            string equalDeepR3 = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 1200,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = 115m,
                    SettlementFortificationLevel = 3,
                    DistrictFortificationBonusExact = 20m,
                    DistrictFortificationHealthRatioExact = 0.75m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95m, BaseValue = "Standard", SourceCategory = "City", SourceType = "None", NumberOfSources = 0 },
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(equalDeepR3.Contains("PartsTotal**: PartsSum=`115`", StringComparison.Ordinal) &&
                   !equalDeepR3.Contains("district total = citywide", StringComparison.Ordinal) &&
                   !equalDeepR3.Contains("PartsSum is this district's combined total", StringComparison.Ordinal),
                $"DeepR3 equal-sum fortification case must omit redundant reconciliation note:\n{equalDeepR3}");

            // (e) Cycle4C all-null GainExact preserves PartsSum=`unknown` and native 0 Settlement.Fortification reconciles honestly.
            string unknownCycle4C = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 120,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = 95m,
                    DistrictFortificationBonusExact = 20m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = null, SourceName = "Walls" }
                    }
                }
            });
            Assert(unknownCycle4C.Contains("PartsTotal**: PartsSum=`unknown`", StringComparison.Ordinal) &&
                   !unknownCycle4C.Contains("district total = citywide", StringComparison.Ordinal) &&
                   !unknownCycle4C.Contains("PartsSum is this district's combined total", StringComparison.Ordinal),
                $"All-null fortification parts must keep PartsSum=`unknown` with no reconciliation suffix:\n{unknownCycle4C}");

            string zeroSett = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 950,
                Succeeded = true,
                RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 818UL,
                    DistrictGuid = 820UL,
                    SettlementFortificationExact = 0m,
                    DistrictFortificationBonusExact = 20m,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 20m, BaseValue = "None", SourceCategory = "Extension", SourceType = "Extension", NumberOfSources = 1, SourceName = "Extension_Base_CityCenter" }
                    }
                }
            });
            Assert(zeroSett.Contains(
                       "PartsTotal**: PartsSum=`20` (district total = citywide Settlement.Fortification `0` + District.FortificationBonus `20`)",
                       StringComparison.Ordinal),
                $"Native zero Settlement.Fortification must reconcile distinctly from null:\n{zeroSett}");
        });

        runTest("DeepR18C-3: LiveDiplomacyDetailsPanel WarScoreUnavailable and LinkedWarHasNoBilateralWarScore point to <partner>:morale with strict FoW parity", () =>
        {
            static Task<DiplomaticDetailResponse?> NeverCallBridge(
                DiplomaticDetailRequest _, EmpireCompleteHumanView __, CancellationToken ___) =>
                throw new InvalidOperationException("Rejected warscore query must never invoke live bridge.");

            // (a) Met Peace, Unmet, PartialyKnown, and Eliminated partner all return IDENTICAL WarScoreUnavailable text (zero FoW leak).
            var metPeace = BuildDiplomacyView(viewer: 3, partner: 1, includePartnerRelation: true, state: "Peace", isAtWar: false, warScoreStatus: "None", fullyKnown: true, partnerAlive: true, partnerInKnownFame: true);
            var unmet = BuildDiplomacyView(viewer: 3, partner: 1, includePartnerRelation: false, partnerInKnownFame: false);
            var partial = BuildDiplomacyView(viewer: 3, partner: 1, includePartnerRelation: true, state: "PartialyKnown", isAtWar: false, warScoreStatus: "None", fullyKnown: false, partnerAlive: true, partnerInKnownFame: true);
            var eliminated = BuildDiplomacyView(viewer: 3, partner: 1, includePartnerRelation: true, state: "Peace", isAtWar: false, warScoreStatus: "None", fullyKnown: true, partnerAlive: false, partnerInKnownFame: true);

            var rPeace = LiveDiplomacyDetailsPanel.ReadAsync(metPeace, 3, 351, "1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            var rPeacePrefix = LiveDiplomacyDetailsPanel.ReadAsync(metPeace, 3, 351, "E1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            var rUnmet = LiveDiplomacyDetailsPanel.ReadAsync(unmet, 3, 351, "1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            var rPartial = LiveDiplomacyDetailsPanel.ReadAsync(partial, 3, 351, "1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            var rDead = LiveDiplomacyDetailsPanel.ReadAsync(eliminated, 3, 351, "1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();

            string expectedPointer = "Use view_panel(tab=\"diplomacy\", targetId=\"1:morale\") for bilateral War Support & peaceful diplomatic gauges.";
            foreach (var r in new[] { rPeace, rPeacePrefix, rUnmet, rPartial, rDead })
            {
                Assert(!r.Succeeded &&
                       r.ErrorCode == "WarScoreUnavailable" &&
                       r.Feedback.Contains("No direct bilateral war with E1 is active for your seat.", StringComparison.Ordinal) &&
                       r.Feedback.Contains(expectedPointer, StringComparison.Ordinal) &&
                       string.Equals(r.Feedback, rPeace.Feedback, StringComparison.Ordinal),
                    $"WarScoreUnavailable pointer or FoW parity mismatch:\nActual:   {r.Feedback}\nExpected: {rPeace.Feedback}");
            }

            // Following the pointer to 1:morale on an unmet seat still enforces its own FoW gate.
            var unmetMorale = LiveDiplomacyDetailsPanel.ReadAsync(unmet, 3, 351, "1:morale", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!unmetMorale.Succeeded && unmetMorale.ErrorCode == "MoraleDetailsUnavailable",
                $"Unmet seat following :morale pointer must remain blocked with MoraleDetailsUnavailable, got {unmetMorale.ErrorCode}: {unmetMorale.Feedback}");

            // (b) Linked vassal war keeps LinkedWarHasNoBilateralWarScore + existing wording and appends :morale pointer.
            var linked = BuildDiplomacyView(viewer: 2, partner: 1, includePartnerRelation: true, state: "VassalToExternal", isAtWar: true, warScoreStatus: "Linked", fullyKnown: true, partnerAlive: true, partnerInKnownFame: true);
            var rLinked = LiveDiplomacyDetailsPanel.ReadAsync(linked, 2, 351, "1:warscore", null, NeverCallBridge, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!rLinked.Succeeded &&
                   rLinked.ErrorCode == "LinkedWarHasNoBilateralWarScore" &&
                   rLinked.Feedback.Contains("E1 is only in a linked conflict (VassalToExternal); bilateral war score breakdown applies only to a direct war.", StringComparison.Ordinal) &&
                   rLinked.Feedback.Contains("Use view_panel(tab=\"diplomacy\", targetId=\"1:morale\") for bilateral War Support gauges.", StringComparison.Ordinal),
                $"LinkedWarHasNoBilateralWarScore pointer mismatch:\n{rLinked.Feedback}");
        });

        runTest("DeepR18C-4: Round 18C owned files stay within strict line caps (NativeEmpirePreviewPanels.Extended <= 900, others <= 980) with zero engine LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines)[] caps =
            {
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.Orchestrator/Tools/LiveDiplomacyDetailsPanel.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound18CNativePreviewAndWarScoreTests.cs", 980)
            };

            foreach (var (relPath, maxLines) in caps)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 18C owned file: {relPath}");
                int lineCount = File.ReadAllLines(fullPath).Length;
                Assert(lineCount > 0 && lineCount <= maxLines,
                    $"Owned file {relPath} has {lineCount} lines (strict cap <= {maxLines}).");
            }

            string dipCode = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "LiveDiplomacyDetailsPanel.cs"));
            Assert(!dipCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !dipCode.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                "LiveDiplomacyDetailsPanel.cs must contain zero LocalEmpire or EffectMapper references.");

            string extCode = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "NativeEmpirePreviewPanels.Extended.cs"));
            Assert(!extCode.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase) &&
                   !extCode.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                   !extCode.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !extCode.Contains("LocalEmpireIndex", StringComparison.OrdinalIgnoreCase),
                "NativeEmpirePreviewPanels.Extended.cs must contain zero EffectMapper or engine LocalEmpire references.");

            // Any remaining LocalEmpire token in NativeEmpirePreviewPanels.Extended.cs may only be the pre-existing MinorTendency DTO label/property.
            string strippedMinorDto = extCode
                .Replace("LocalEmpireAxisValue", string.Empty, StringComparison.Ordinal)
                .Replace("LocalEmpire=`", string.Empty, StringComparison.Ordinal);
            Assert(!strippedMinorDto.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "NativeEmpirePreviewPanels.Extended.cs must contain zero non-DTO LocalEmpire references.");
        });
    }
}
