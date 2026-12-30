using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class PartialContactFairness20Tests
{
    private const int ViewerSeat = 1;
    private const int PartnerSeat = 2;
    private const string GameId = "fairness-partial-contact-20";

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void AssertRejected(EmpireCompleteHumanView view, string label)
    {
        Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(view),
            $"Expected HasPrivateDiplomacyRows=true for {label}.");
        bool threw = false;
        try
        {
            PlayerViewBoundary.Check(view, ViewerSeat, GameId);
        }
        catch (InvalidDataException)
        {
            threw = true;
        }
        Assert(threw, $"Expected PlayerViewBoundary.Check to throw InvalidDataException for {label}.");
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

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLineComment = false;
        bool inBlockComment = false;
        bool inString = false;
        bool inVerbatim = false;
        bool inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLineComment)
            {
                if (c == '\n')
                {
                    inLineComment = false;
                    sb.Append(c);
                }
                continue;
            }
            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                else if (c == '\n')
                {
                    sb.Append(c);
                }
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"')
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '"')
                {
                    inVerbatim = false;
                }
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '\'')
                {
                    inChar = false;
                }
                continue;
            }
            if (c == '/' && next == '/')
            {
                inLineComment = true;
                i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }
            if (c == '@' && next == '"')
            {
                inVerbatim = true;
                sb.Append(c).Append(next);
                i++;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '\'') inChar = true;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildView(string bridgeVersion, MajorDiplomaticRelationDto relation)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = GameId,
                LoadId = "load-partial-20",
                Turn = 56,
                SandboxFrame = 1200,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = ViewerSeat,
                NumberOfMajorEmpires = 4,
                EmpireName = "Assyrians",
                IsAlive = true,
                FameLeaderboardEnabled = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = ViewerSeat, IsSelf = true, EmpireName = "Assyrians", IsAlive = true, EraIndex = 2 },
                    new() { EmpireIndex = PartnerSeat, IsSelf = false, EmpireName = "Nubians", IsAlive = true, EraIndex = 2 }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 250f,
                MoneyStockExact = 250m,
                InfluenceStock = 80f,
                InfluenceStockExact = 80m
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 791UL,
                    Name = "Assur",
                    Status = "City",
                    IsCapital = false
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = ViewerSeat,
                ExpansionActive = true,
                HasConsulate = true,
                MajorRelations = new List<MajorDiplomaticRelationDto> { relation }
            }
        };
    }

    private static MajorDiplomaticRelationDto CleanPartialRelation() => new()
    {
        OtherEmpireIndex = PartnerSeat,
        OtherEmpireName = "Nubians",
        OtherPersonaName = "Makeda",
        OtherFactionName = "Civilization_Era2_Carthage",
        OtherEraIndex = 2,
        OtherIsAlive = true,
        IsFullyKnown = false,
        DiplomaticState = "PartialyKnown",
        TurnWhenStateBegun = 54,
        IsAtWar = false,
        WarScoreStatus = "None",
        MyWarSupport = 50f,
        ActiveAgreements = string.Empty,
        HighestAllowedAgreements = string.Empty,
        AvailableActions = new List<DiplomaticActionOptionDto>
        {
            new()
            {
                Action = "IntroduceYourself",
                IsAvailable = true,
                CanAfford = true,
                FailureFlags = "None"
            }
        }
    };

    private static MajorDiplomaticRelationDto FullPeaceRelation() => new()
    {
        OtherEmpireIndex = PartnerSeat,
        OtherEmpireName = "Nubians",
        OtherPersonaName = "Makeda",
        OtherFactionName = "Civilization_Era2_Carthage",
        OtherEraIndex = 2,
        OtherIsAlive = true,
        IsFullyKnown = true,
        DiplomaticState = "Peace",
        TurnWhenStateBegun = 50,
        IsAtWar = false,
        WarScoreStatus = "None",
        MyWarSupport = 52f,
        TheirWarSupport = 48f,
        TheirWarSupportKnown = true,
        WarSupportMaximum = 100f,
        WarSupportDeltaOverTime = 2f,
        WarSupportDeltaInstant = 0f,
        WarSupportMultiplier = 1f,
        WarSupportThresholdToDeclareFormalWar = 80f,
        DeclareFormalWarMoralThreshold = 80f,
        DeclareSurpriseWarMoralThreshold = 0m,
        ActiveAgreements = "Military=None, Economical=None, Cultural=None, Information=None",
        HighestAllowedAgreements = "Military=NonAggression, Economical=OpenBorders, Cultural=SharedMaps, Information=OpenBorders",
        CurrentLevels = new AgreementLevelsDto { Military = "None", Economical = "None", Cultural = "None", Information = "None" },
        NextLevels = new AgreementLevelsDto { Military = "NonAggression", Economical = "OpenBorders", Cultural = "SharedMaps", Information = "OpenBorders" },
        MaximumLevels = new AgreementLevelsDto { Military = "NonAggression", Economical = "OpenBorders", Cultural = "SharedMaps", Information = "OpenBorders" },
        MyLeverageStock = 15f,
        MyLeverageStockExact = 15m,
        LeverageUsedThisTurn = false,
        CanLaunchNuclearStrike = false,
        BribeCosts = new List<BribeCostDto>
        {
            new() { CostKind = "AgreementCategory", Name = "Economical", Index = 0, Cost = 120f, CostExact = 120m }
        },
        LeverageActions = new List<LeverageActionDto>
        {
            new() { Name = "LeverageReduceWarSupport", IsAvailable = true, FailureFlags = "None", LeveragePointCost = 10f, LeveragePointCostExact = 10m }
        },
        GiftCandidates = new List<GiftEntityOptionDto>
        {
            new() { EntityGuid = 791UL, EntityName = "Assur", GiftType = "City", IsIncluded = false, FailureFlags = "None" }
        },
        ExternalTrade = new TradePartnerStateDto
        {
            RoadStatus = "Active",
            TradeFailureFlags = "None"
        },
        AvailableActions = new List<DiplomaticActionOptionDto>
        {
            new() { Action = "DeclareSurpriseWar", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
            new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
            new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
        }
    };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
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
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("PartialContact20-1: Clean 0.6.20 PartialyKnown relation with only IntroduceYourself passes boundary and renders cleanly", () =>
        {
            var view = BuildView("0.6.20", CleanPartialRelation());
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(view),
                "Clean 0.6.20 PartialyKnown relation must not be flagged as private.");
            PlayerViewBoundary.Check(view, ViewerSeat, GameId);

            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(panel.Contains("Nubians", StringComparison.Ordinal) &&
                   panel.Contains("Contact=PartialyKnown", StringComparison.Ordinal) &&
                   panel.Contains("State=PartialyKnown", StringComparison.Ordinal) &&
                   panel.Contains("IntroduceYourself", StringComparison.Ordinal) &&
                   !panel.Contains("YourDeltaOverTime", StringComparison.Ordinal) &&
                   !panel.Contains("Bribe", StringComparison.OrdinalIgnoreCase) &&
                   !panel.Contains("DeclareSurpriseWar", StringComparison.Ordinal),
                $"Clean PartialyKnown diplomacy panel rendered unexpected locked fields:\n{panel}");
        });

        runTest("PartialContact20-2: Same visible PartialyKnown state rejects every leaked hidden field on 0.6.20", () =>
        {
            var cases = new (string Label, Action<MajorDiplomaticRelationDto> Inject)[]
            {
                ("WarSupportDeltaOverTime", r => r.WarSupportDeltaOverTime = 2f),
                ("WarSupportDeltaInstant", r => r.WarSupportDeltaInstant = -1f),
                ("WarSupportMultiplier", r => r.WarSupportMultiplier = 1f),
                ("WarSupportThresholdToDeclareFormalWar", r => r.WarSupportThresholdToDeclareFormalWar = 80f),
                ("DeclareFormalWarMoralThreshold", r => r.DeclareFormalWarMoralThreshold = 80f),
                ("DeclareSurpriseWarMoralThreshold", r => r.DeclareSurpriseWarMoralThreshold = 0m),
                ("TheirWarSupportKnown=true", r => { r.TheirWarSupportKnown = true; r.TheirWarSupport = 50f; }),
                ("TheirWarSupport", r => r.TheirWarSupport = 50f),
                ("BribeCosts", r => r.BribeCosts.Add(new BribeCostDto { CostKind = "AgreementCategory", Name = "Economical", Index = 0, Cost = 120f, CostExact = 120m })),
                ("LeverageActions", r => r.LeverageActions.Add(new LeverageActionDto { Name = "LeverageReduceWarSupport", IsAvailable = true, FailureFlags = "None", LeveragePointCost = 10f, LeveragePointCostExact = 10m })),
                ("ConsulateAgreements", r => r.ConsulateAgreements.Add(new ConsulateAgreementDto { AgreementType = "SharedTechnology", State = "Active", InitiatorEmpireIndex = ViewerSeat, TurnActivated = 55 })),
                ("MyLeverageStockExact", r => { r.MyLeverageStock = 0f; r.MyLeverageStockExact = 0m; }),
                ("LeverageUsedThisTurn", r => r.LeverageUsedThisTurn = false),
                ("GiftCandidates", r => r.GiftCandidates.Add(new GiftEntityOptionDto { EntityGuid = 791UL, EntityName = "Assur", GiftType = "City", IsIncluded = false, FailureFlags = "None" })),
                ("GiftDraft", r => r.GiftDraft = new OwnGiftDraftDto { Sender = ViewerSeat, Recipient = PartnerSeat, Money = 0m, Influence = 0m }),
                ("ExternalTrade", r => r.ExternalTrade = new TradePartnerStateDto { RoadStatus = "Active", TradeFailureFlags = "None" }),
                ("CurrentLevels", r => r.CurrentLevels = new AgreementLevelsDto { Military = "None" }),
                ("NextLevels", r => r.NextLevels = new AgreementLevelsDto { Military = "NonAggression" }),
                ("MaximumLevels", r => r.MaximumLevels = new AgreementLevelsDto { Military = "NonAggression" }),
                ("ActiveAgreements", r => r.ActiveAgreements = "Military=None"),
                ("CanLaunchNuclearStrike", r => r.CanLaunchNuclearStrike = false),
                ("Non-IntroduceYourself AvailableActions", r => r.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "DeclareSurpriseWar", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticState" }))
            };

            foreach (var (label, inject) in cases)
            {
                var rel = CleanPartialRelation();
                inject(rel);
                var view = BuildView("0.6.20", rel);
                AssertRejected(view, label);
            }
        });

        runTest("PartialContact20-3: Fully known Peace relation with full treaties/trade/gifts/actions passes 0.6.20 boundary", () =>
        {
            var view = BuildView("0.6.20", FullPeaceRelation());
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(view),
                "Full Peace relation must not be flagged as private on 0.6.20.");
            PlayerViewBoundary.Check(view, ViewerSeat, GameId);
        });

        runTest("PartialContact20-4: Legacy 0.6.17 and 0.6.19 PartialyKnown archives remain accepted without regression", () =>
        {
            foreach (string legacyVersion in new[] { "0.6.17", "0.6.19" })
            {
                var rel = CleanPartialRelation();
                rel.WarSupportDeltaOverTime = 3f;
                rel.TheirWarSupport = 50f;
                rel.TheirWarSupportKnown = true;
                rel.BribeCosts.Add(new BribeCostDto { CostKind = "AgreementCategory", Name = "Economical", Index = 0, Cost = 100f, CostExact = 100m });
                rel.LeverageActions.Add(new LeverageActionDto { Name = "LeverageReduceWarSupport", IsAvailable = false, FailureFlags = "ActionNotReady", LeveragePointCost = 10f, LeveragePointCostExact = 10m });
                rel.MyLeverageStock = 0f;
                rel.MyLeverageStockExact = 0m;
                rel.LeverageUsedThisTurn = false;
                rel.GiftCandidates.Add(new GiftEntityOptionDto { EntityGuid = 791UL, EntityName = "Assur", GiftType = "City", IsIncluded = false, FailureFlags = "None" });
                rel.ExternalTrade = new TradePartnerStateDto { RoadStatus = "None", TradeFailureFlags = "None" };
                rel.CurrentLevels = new AgreementLevelsDto { Military = "None" };
                rel.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "DeclareSurpriseWar", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticState" });

                var view = BuildView(legacyVersion, rel);
                Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(view),
                    $"Legacy {legacyVersion} archive must remain compatible.");
                PlayerViewBoundary.Check(view, ViewerSeat, GameId);
            }
        });

        runTest("PartialContact20-5: Source guard verifies IsFullyKnown gating, client isolation, zero LocalEmpire reads, and line caps", () =>
        {
            string root = FindRepoRoot();
            string extractorPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs");
            string relFactsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyRelationFacts.cs");
            string estimatesPath = Path.Combine(root, "src", "PlayerScope", "PlayerRules", "DiplomaticEstimates.cs");
            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "PartialContactFairness20Tests.cs");

            string extractorCode = StripCSharpComments(File.ReadAllText(extractorPath));
            string relFactsCode = StripCSharpComments(File.ReadAllText(relFactsPath));
            string estimatesCode = StripCSharpComments(File.ReadAllText(estimatesPath));

            Assert(extractorCode.Contains("if (relDto.IsFullyKnown == true && rel != null)", StringComparison.Ordinal) &&
                   extractorCode.Contains("if (relDto.IsFullyKnown == true)", StringComparison.Ordinal) &&
                   extractorCode.Contains("da.Action != Amplitude.Mercury.Data.Simulation.DiplomaticAction.IntroduceYourself", StringComparison.Ordinal) &&
                   extractorCode.Contains("if (relDto.IsFullyKnown == true &&", StringComparison.Ordinal) &&
                   extractorCode.Contains("relDto.IsFullyKnown == true && dip.ExpansionActive==true", StringComparison.Ordinal) &&
                   extractorCode.Contains("FillGiftCandidates(view, relDto);", StringComparison.Ordinal) &&
                   extractorCode.Contains("FillCurrentGift(view, relDto, simRelation);", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.cs must gate agreements, war-support deltas, trade, nuclear strike, actions, leverage-used, and gifts on IsFullyKnown == true.");

            Assert(relFactsCode.Contains("if (dto.IsFullyKnown == true)", StringComparison.Ordinal) &&
                   relFactsCode.Contains("FillBribeCosts(dto, emb);", StringComparison.Ordinal) &&
                   relFactsCode.Contains("if (expansionActive == true)", StringComparison.Ordinal),
                "DiplomacyRelationFacts.cs must gate FillBribeCosts and Consulate Leverage fields on dto.IsFullyKnown == true.");

            Assert(estimatesCode.Contains("new Version(0, 6, 20)", StringComparison.Ordinal) &&
                   estimatesCode.Contains("HasLeakedPartialContactFields", StringComparison.Ordinal) &&
                   !estimatesCode.Contains("HumankindLLMBridge", StringComparison.Ordinal) &&
                   !estimatesCode.Contains("Amplitude.", StringComparison.Ordinal),
                "DiplomaticEstimates.cs must enforce 0.6.20 PartialContact leak rejection while staying strictly client-isolated.");

            foreach (var (label, code) in new[]
            {
                ("DiplomacyAndMinorExtractor.cs", extractorCode),
                ("DiplomacyRelationFacts.cs", relFactsCode),
                ("DiplomaticEstimates.cs", estimatesCode)
            })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                    $"{label} must contain zero LocalEmpire references.");
            }

            foreach (var (label, path, maxLines) in new[]
            {
                ("DiplomacyAndMinorExtractor.cs", extractorPath, 980),
                ("DiplomacyRelationFacts.cs", relFactsPath, 980),
                ("DiplomaticEstimates.cs", estimatesPath, 980),
                ("PartialContactFairness20Tests.cs", testPath, 980)
            })
            {
                int count = File.ReadAllLines(path).Length;
                Assert(count > 0 && count <= maxLines, $"{label} exceeds {maxLines}-line cap ({count} lines).");
            }
        });
    }
}
