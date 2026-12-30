using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-20 Beta verification suite:
/// - DiplomacyPanel.Compact clarifies CurrentUpkeep signed outflow vs positive trade tab Current=X/t,
///   emits DiplomaticParameter=65 note only when offers exist, and provides fail-closed helper
///   FormatBuyAllTradeLogParameterNote("ResourceTrade", 65) == "category trade (engine log parameter unavailable — B1)".
/// - Gift wake-up rendering (WakeUpReply / BuildPendingGiftPromptLines) preserves exact MoneyExact/InfluenceExact.
/// - TradeNetworkPanel legend explains Buy=None, Cancel=InvalidAmountSelected, setup Price vs recurring Link upkeep,
///   and TradeRoads=0 while preserving all MR-19 warnings and keeping trade:internal domestic-only.
/// - CurrentRulesPanel &amp; CurrentRulesPanel.Sections (&lt;= 890L) clarify PollutionDefinition_Disabled vs
///   PollutionDefinition_Fast, Atmosphere Level 1 [CURRENT / MAX TIER REACHED] alongside _Disabled status IDs,
///   and own-territory pollution "none active" / "[ACTIVE: k own terr]" with strict seat/frame/FoW isolation.
/// </summary>
public static class MR20DiplomacyAndPollutionUxTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR20-Beta-1: DiplomacyPanel.Compact clarifies CurrentUpkeep sign, handles DiplomaticParameter=65 fail-closed, and gift wake-ups preserve exact amounts", () =>
        {
            var view = BuildTradeView(upkeepExact: 8m);
            string partnerPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(partnerPanel.Contains("CurrentUpkeep=`-8/t` (outflow; shown positive in trade tab)", StringComparison.Ordinal) &&
                   partnerPanel.Contains("Reducing/cancelling licenses grants 0% refund (B12).", StringComparison.Ordinal) &&
                   partnerPanel.Contains("Category buy-all triggers engine payout bug B1 on >=2 resources or vassal sellers — prefer per-resource trade_buy.", StringComparison.Ordinal) &&
                   partnerPanel.Contains("Buy-all trade logs emit DiplomaticParameter=65: category trade (engine log parameter unavailable — B1).", StringComparison.Ordinal),
                $"Targeted diplomacy panel must clarify CurrentUpkeep sign and DiplomaticParameter=65 while preserving MR-19 strings:\n{partnerPanel}");

            string overviewPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(overviewPanel.Contains("CurrentUpkeep=`-8/t` (outflow; shown positive in trade tab)", StringComparison.Ordinal) &&
                   !overviewPanel.Contains("*Trade Quirks*:", StringComparison.Ordinal),
                $"Compact diplomacy overview must clarify CurrentUpkeep sign without duplicating *Trade Quirks*:\n{overviewPanel}");

            // Zero and unknown upkeep must NOT attach outflow sign note.
            view.Diplomacy.MajorRelations[0].ExternalTrade!.CurrentUpkeepExact = 0m;
            view.Diplomacy.MajorRelations[0].ExternalTrade!.CurrentUpkeep = 0f;
            string zeroPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(zeroPanel.Contains("CurrentUpkeep=`0/t`", StringComparison.Ordinal) &&
                   !zeroPanel.Contains("outflow; shown positive in trade tab", StringComparison.Ordinal),
                $"Zero CurrentUpkeep must not emit outflow sign note:\n{zeroPanel}");

            view.Diplomacy.MajorRelations[0].ExternalTrade!.CurrentUpkeepExact = null;
            view.Diplomacy.MajorRelations[0].ExternalTrade!.CurrentUpkeep = null;
            string unknownPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(unknownPanel.Contains("CurrentUpkeep=`unknown`", StringComparison.Ordinal) &&
                   !unknownPanel.Contains("outflow; shown positive in trade tab", StringComparison.Ordinal),
                $"Unknown CurrentUpkeep must not emit outflow sign note:\n{unknownPanel}");

            // Empty offers omits *Trade Quirks* line.
            view.Diplomacy.MajorRelations[0].ExternalTrade!.Offers.Clear();
            Assert(!EnginePanelInspector.InspectPanel(view, "diplomacy", "1").Contains("*Trade Quirks*:", StringComparison.Ordinal),
                "Empty offers list must omit *Trade Quirks*.");

            // Fail-closed helper check for DiplomaticParameter == 65.
            const string expectedB1Log = "category trade (engine log parameter unavailable — B1)";
            Assert(EnginePanelInspector.FormatBuyAllTradeLogParameterNote("ResourceTrade", 65) == expectedB1Log &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote("resourcetrade", 65, null) == expectedB1Log &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote("ResourceTrade", 65, "Iron") == null &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote("ResourceTrade", 64) == null &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote("DiplomaticTransaction", 65) == null &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote(null, 65) == null &&
                   EnginePanelInspector.FormatBuyAllTradeLogParameterNote("ResourceTrade", null) == null,
                "FormatBuyAllTradeLogParameterNote must return the B1 note ONLY for unresolved ResourceTrade DiplomaticParameter==65.");

            // Confirm gift wake-ups render exact MoneyExact/InfluenceExact without rounding.
            var giftView = BuildBaseView(seat: 0, width: 20, height: 10, turn: 190, frame: 650);
            giftView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "AcceptGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "RefuseGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            giftView.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                Review = new string('a', 64),
                ProposedAtTurn = 190, InitiatorEmpireIndex = 1, OtherEmpireIndex = 0,
                IsInitiator = false, Status = "Proposed",
                MoneyExact = 123.456m, MoneyCurrent = 123.456f,
                InfluenceExact = 78.875m, InfluenceCurrent = 78.875f
            });
            var giftLines = V065FollowupRenderFacts.BuildPendingGiftPromptLines(giftView.Diplomacy, giftView);
            Assert(giftLines.Count == 1 &&
                   giftLines[0].Contains("Money=`123.456`", StringComparison.Ordinal) &&
                   giftLines[0].Contains("Influence=`78.875`", StringComparison.Ordinal),
                $"BuildPendingGiftPromptLines must preserve exact MoneyExact/InfluenceExact:\n{string.Join("\n", giftLines)}");

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var wake = TurnPromptAssembler.WakeUpReply(giftView, manuals);
            Assert(wake.HasValue &&
                   wake.Value.PromptMarkdown.Contains("Money=`123.456`", StringComparison.Ordinal) &&
                   wake.Value.PromptMarkdown.Contains("Influence=`78.875`", StringComparison.Ordinal),
                $"TacticalReplyPrompt WakeUpReply must preserve exact MoneyExact/InfluenceExact:\n{wake?.PromptMarkdown}");
        });

        run("MR20-Beta-2: TradeNetworkPanel legend explains Buy=None, Cancel=InvalidAmountSelected, setup vs upkeep, and TradeRoads=0", () =>
        {
            var view = BuildTradeView(upkeepExact: 8m);
            string tradePanel = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(tradePanel.Contains("Current=8/t", StringComparison.Ordinal) &&
                   tradePanel.Contains("`Buy=None` = no failure flag blocking purchase", StringComparison.Ordinal) &&
                   tradePanel.Contains("`Cancel=InvalidAmountSelected` occurs when `0` licenses are held", StringComparison.Ordinal) &&
                   tradePanel.Contains("`Price` = one-time upfront setup fee per added copy", StringComparison.Ordinal) &&
                   tradePanel.Contains("`Link upkeep` (`Current=X/t`, shown positive here vs signed negative `CurrentUpkeep=-X/t` in `diplomacy`) = recurring per-turn partner link cost", StringComparison.Ordinal) &&
                   tradePanel.Contains("`TradeRoads=N`", StringComparison.Ordinal) &&
                   tradePanel.Contains("0% refund on license reduction", StringComparison.Ordinal) &&
                   tradePanel.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal) &&
                   tradePanel.Contains("bug B1", StringComparison.Ordinal),
                $"TradeNetworkPanel must emit concise legend while preserving MR-19 warnings and positive Current=8/t:\n{tradePanel}");

            // Also verify the Cancel=InvalidAmountSelected row actually renders alongside the legend.
            Assert(tradePanel.Contains("Buy=None Cancel=InvalidAmountSelected", StringComparison.Ordinal),
                $"Expected live Cancel=InvalidAmountSelected row on 0-license offer:\n{tradePanel}");

            string tradeAll = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(tradeAll.Contains("`Buy=None` = no failure flag blocking purchase", StringComparison.Ordinal) &&
                   tradeAll.Contains("`Cancel=InvalidAmountSelected` occurs when `0` licenses are held", StringComparison.Ordinal),
                $"Untargeted trade panel must emit the MR-20 legend:\n{tradeAll}");

            string internalPanel = EnginePanelInspector.InspectPanel(view, "trade", "internal");
            Assert(!internalPanel.Contains("`Buy=None`", StringComparison.Ordinal) &&
                   !internalPanel.Contains("InvalidAmountSelected", StringComparison.Ordinal) &&
                   !internalPanel.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal),
                $"Domestic trade:internal panel must not emit external trade legend:\n{internalPanel}");
        });

        run("MR20-Beta-3: CurrentRulesPanel clarifies PollutionDefinition_Disabled vs Fast, Level 1 _Disabled status IDs, and territory none active with seat/frame isolation", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 200, frame: 700);
            view.Economy.PollutionEnabled = false;
            view.Economy.GlobalPollutionStockExact = 18500m;
            view.Map.ExploredTerritories.AddRange(new[]
            {
                new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0 },
                new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 0 },
                new TerritoryCompleteState { TerritoryIndex = 9, OwnerEmpireIndex = 1 }
            });
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = false }
                }
            };
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 200, SandboxFrame = 700,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 1, AtmospherePollutionLevelName = "High Pollution",
                    AtmospherePollutionStatusName = "Status_Atmo_L1_Disabled",
                    WorldAtmospherePollutionStockExact = 18500m,
                    NextAtmospherePollutionThresholdExact = null,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m, StatusName = "Status_Atmo_L0_Disabled" },
                        new() { Level = 1, LevelName = "High", ThresholdExact = 10000m, StatusName = "Status_Atmo_L1_Disabled" }
                    }
                },
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto
                {
                    TerritoryFaithDetails = new List<TerritoryFaithDetailDto>
                    {
                        new() { TerritoryIndex = 1, LivePollutionLevel = -1 },
                        new() { TerritoryIndex = 9, LivePollutionLevel = 1 } // foreign territory — must NEVER leak!
                    }
                }
            };
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, ExtractedTurn = 200, SandboxFrame = 700,
                GameSpeed = new GameSpeedRulesDto { DefinitionName = "GameSpeed_Fast", PollutionDefinitionName = "PollutionDefinition_Fast" },
                EndGame = new EndGameRulesDto
                {
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = false }
                    }
                },
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "PollutionDefinition_Disabled", IsPollutionDisabled = true,
                    WorldSizeFactorExact = 1.5m, MajorEmpireCount = 4,
                    AtmosphereTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 3333m, EffectiveThresholdExact = 5000m, StatusName = "Status_Atmo_L0_Disabled" },
                        new() { LevelIndex = 1, BaseThresholdExact = 6667m, EffectiveThresholdExact = 10000m, StatusName = "Status_Atmo_L1_Disabled" }
                    },
                    TerritoryTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 10m, EffectiveThresholdExact = 10m, StatusName = "Status_Terr_L0_Disabled" },
                        new() { LevelIndex = 1, BaseThresholdExact = 30m, EffectiveThresholdExact = 30m, StatusName = "Status_Terr_L1_Disabled" }
                    }
                }
            };

            string speed = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string pol = CurrentRulesPanel.Format(view, rules, null, "pollution");
            string polViewOnly = CurrentRulesPanel.Format(view, null, null, "pollution");

            // PollutionDefinition_Fast vs PollutionDefinition_Disabled reconciliation (preserving R24 phrasing).
            Assert(speed.Contains("PollutionDefinition_Fast (Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active) [GameSpeed template; active PollutionManager=PollutionDefinition_Disabled]", StringComparison.Ordinal) &&
                   pol.Contains("Definition: PollutionDefinition_Disabled (active PollutionManager def; differs from GameSpeed template `PollutionDefinition_Fast` shown in `rules:speed_endgame`)", StringComparison.Ordinal),
                $"Expected explicit GameSpeed vs PollutionManager definition reconciliation.\nSPEED:\n{speed}\nPOL:\n{pol}");

            // Level 1 [CURRENT / MAX TIER REACHED] alongside _Disabled status IDs (both live & offline view-only).
            Assert(pol.Contains("Level 1 [CURRENT / MAX TIER REACHED]", StringComparison.Ordinal) &&
                   pol.Contains("AppliedStatus=Status_Atmo_L1_Disabled [active tier matches; `_Disabled` is the engine status ID suffix under `PollutionDefinition_Disabled`]", StringComparison.Ordinal) &&
                   polViewOnly.Contains("Level 1 (High) [CURRENT / MAX TIER REACHED]", StringComparison.Ordinal) &&
                   polViewOnly.Contains("AppliedStatus=Status_Atmo_L1_Disabled [active tier matches; `_Disabled` is the engine status ID suffix]", StringComparison.Ordinal),
                $"Level 1 _Disabled status ID clarification mismatch.\nLIVE:\n{pol}\nVIEW:\n{polViewOnly}");

            // Own territory below tier threshold -> "none active" (1/2 observed, 1 unobserved), foreign Terr#9 Level 1 ignored!
            Assert(pol.Contains("- Territory tier status: none active (1/2 own territories observed below tier thresholds; 1 unobserved).", StringComparison.Ordinal) &&
                   !pol.Contains("[ACTIVE:", StringComparison.Ordinal),
                $"Expected fail-closed territory 'none active' ignoring foreign Terr#9:\n{pol}");

            // Matching own territory marks [ACTIVE: 1 own terr] and drops "none active".
            view.LateSocietyEconomy.ReligionBarriersAndTerritories.TerritoryFaithDetails.Add(new() { TerritoryIndex = 2, LivePollutionLevel = 0 });
            string polMatch = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(polMatch.Contains("Level 0 [ACTIVE: 1 own terr]", StringComparison.Ordinal) &&
                   !polMatch.Contains("Territory tier status: none active", StringComparison.Ordinal),
                $"Matching own territory must mark Level 0 active:\n{polMatch}");

            // Fully disabled match with matching definitions omits comparison tag & preserves DeepR15C-4.
            rules.GameSpeed.PollutionDefinitionName = "PollutionDefinition_Disabled";
            view.LateSocietyEconomy = null;
            string speedSame = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string polUnobs = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(speedSame.Contains("PollutionDefinition: PollutionDefinition_Disabled", StringComparison.Ordinal) &&
                   !speedSame.Contains("GameSpeed template;", StringComparison.Ordinal) &&
                   !polUnobs.Contains("differs from GameSpeed template", StringComparison.Ordinal) &&
                   !polUnobs.Contains("none active", StringComparison.Ordinal),
                $"Matching defs / unobserved territories must not emit mismatch or 'none active'.\nSPEED:\n{speedSame}\nPOL:\n{polUnobs}");

            // Strict seat & frame isolation via public CurrentRulesPanel.Format (neither "none active" nor "[ACTIVE:" leaks).
            foreach (var bad in new[]
                     {
                         (Viewer: 1, Frame: 700, Level: -1, Label: "wrong seat / -1"),
                         (Viewer: 1, Frame: 700, Level: 0, Label: "wrong seat / 0"),
                         (Viewer: 0, Frame: 699, Level: -1, Label: "stale frame / -1"),
                         (Viewer: 0, Frame: 699, Level: 0, Label: "stale frame / 0")
                     })
            {
                view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
                {
                    ViewerEmpireIndex = bad.Viewer, Turn = 200, SandboxFrame = bad.Frame,
                    ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto
                    {
                        TerritoryFaithDetails = new List<TerritoryFaithDetailDto> { new() { TerritoryIndex = 1, LivePollutionLevel = bad.Level } }
                    }
                };
                string badPol = CurrentRulesPanel.Format(view, rules, null, "pollution");
                Assert(!badPol.Contains("none active", StringComparison.Ordinal) &&
                       !badPol.Contains("[ACTIVE:", StringComparison.Ordinal),
                    $"Out-of-scope ({bad.Label}) territory pollution must fail closed:\n{badPol}");
            }
        });

        run("MR20-Beta-4: Owned files satisfy strict line caps, pure LF endings, and zero LocalEmpire/EffectMapper", () =>
        {
            string repo = FindRepoRoot();
            var checks = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/TradeNetworkPanel.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.Orchestrator/Tests/MR20DiplomacyAndPollutionUxTests.cs", 1000, false)
            };
            foreach (var (rel, maxLines, checkHygiene) in checks)
            {
                string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] rawBytes = File.ReadAllBytes(full);
                Assert(!rawBytes.Contains((byte)'\r'), $"{rel} must preserve pure LF line endings.");
                string[] lines = Encoding.UTF8.GetString(rawBytes).TrimEnd('\n').Split('\n');
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{rel} has {lines.Length} lines (limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string src = Encoding.UTF8.GetString(rawBytes);
                    Assert(!src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !src.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must not reference LocalEmpire or EffectMapper.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildTradeView(decimal upkeepExact)
    {
        var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 180, frame: 600);
        view.Economy.Resources.Add(new EmpireResourceStateDto
        {
            Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt",
            IsStrategic = false, IsDiscovered = true, HasAppeared = true,
            TotalAccessCount = 2, TotalAccessCountExact = 2m
        });
        view.Economy.Resources.Add(new EmpireResourceStateDto
        {
            Name = "Luxury12", MapResourceName = "Resource12", LocalizedName = "Tea",
            IsStrategic = false, IsDiscovered = true, HasAppeared = true,
            TotalAccessCount = 0, TotalAccessCountExact = 0m
        });
        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace",
            ExternalTrade = new TradePartnerStateDto
            {
                RoadStatus = "Active", TradeFailureFlags = "None",
                CurrentUpkeep = (float)upkeepExact, CurrentUpkeepExact = upkeepExact,
                IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                LuxuryCatalogVisible = true, StrategicCatalogVisible = true,
                Offers = new List<TradedResourceOfferDto>
                {
                    new()
                    {
                        ResourceName = "Luxury11", ResourceType = "Resource11", LocalizedName = "Salt",
                        IsStrategic = false, AvailableCount = 3, PurchasedCount = 1, AffordableCount = 1,
                        MoneyCostExact = 100m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None"
                    },
                    new()
                    {
                        ResourceName = "Luxury12", ResourceType = "Resource12", LocalizedName = "Tea",
                        IsStrategic = false, AvailableCount = 2, PurchasedCount = 0, AffordableCount = 2,
                        MoneyCostExact = 50m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "InvalidAmountSelected"
                    }
                }
            }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr20-beta-test", LoadId = "mr20-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (parent == dir) break;
            dir = parent!;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR20-Beta assertion failed: " + message);
    }
}
