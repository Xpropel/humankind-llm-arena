using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 21 Track 3 (Fairness, Action Failure Diagnostics, L1 Auth, Prompt/Schema Diet,
/// Preview Scope Headers &amp; Platform Provenance) offline regression tests.
/// </summary>
public static class Round21FairnessDiagnosticsPlatform20Tests
{
    private const string GameId = "r21-track3-game";
    private const string LoadId = "r21-track3-load";
    private const int Turn = 210;
    private const int Frame = 140;

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static EmpireCompleteHumanView BaseView(int viewer = 1) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = viewer,
            EmpireGuid = 2000UL + (ulong)viewer,
            EmpireName = $"Empire{viewer}",
            Turn = Turn,
            SandboxFrame = Frame,
            GameId = GameId,
            LoadId = LoadId,
            BridgeVersion = "0.6.20",
            IsAlive = true,
            NumberOfMajorEmpires = 4,
            WorldWidth = 32,
            WorldHeight = 20,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStockExact = 500m,
            InfluenceStockExact = 240m,
            Resources = new List<EmpireResourceStateDto>()
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, Name = "HomeTerr", OwnerEmpireIndex = viewer },
                new() { TerritoryIndex = 2, Name = "PeerTerr", OwnerEmpireIndex = 2 },
                new() { TerritoryIndex = 3, Name = "FogTerr", OwnerEmpireIndex = 3 }
            },
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 40, Column = 8, Row = 1, VisibilityState = "LiveVisible", TerritoryIndex = 1 },
                new() { TileIndex = 50, Column = 18, Row = 1, VisibilityState = "LiveVisible", TerritoryIndex = 2 },
                new() { TileIndex = 60, Column = 28, Row = 1, VisibilityState = "ExploredFogged", TerritoryIndex = 3 }
            }
        },
        Diplomacy = new DiplomacyCompleteState
        {
            HasConsulate = true,
            MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherEmpireName = "Peer2",
                    DiplomaticState = "Peace",
                    IsFullyKnown = true,
                    ConsulateOptions = new List<ConsulateOption>
                    {
                        new() { Agreement = "Embassy", Action = "ProposeConsulatAgreement", Flags = "NotEnoughInfluence" }
                    },
                    LeverageActions = new List<LeverageActionDto>
                    {
                        new() { Name = "ExpelArmy", IsAvailable = false, FailureFlags = "ActionOnCooldown", LeveragePointCost = 25f }
                    },
                    GrievanceOpportunities = new List<GrievanceOpportunityDto>
                    {
                        new() { GrievanceIndex = 0, GrievanceType = "Religion", Action = "Demand", IsAvailable = false, FailureFlags = "AlreadyActive" }
                    }
                }
            },
            KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new() { MinorEmpireIndex = 10, Name = "MetMinor" }
            },
            Demilitarization = new DemilitarizationState
            {
                Flags = "None",
                Cooldown = 2,
                TerritoryFlags = new Dictionary<int, string> { [1] = "InvalidTerritory" },
                Eligible = new List<int> { 1 }
            },
            InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                IsCivicVoteUnlocked = true,
                ActiveCivicVote = new InternationalCivicVoteDto { CivicName = "Civics_Test", State = "Voting" },
                Options = new List<CongressOptionDto>
                {
                    new() { Action = "start_civic_vote", Definition = "Civics_Test", Flags = "VoteAlreadyInProgress" },
                    new() { Action = "VoteForCivicChoiceIndex", Definition = "Civics_Test", Choice = 0, Flags = "AlreadyVoted" }
                }
            },
            SurrenderPropositions = new List<SurrenderPropositionDto>
            {
                new()
                {
                    WinnerEmpireIndex = viewer,
                    LoserEmpireIndex = 2,
                    EmpireToFill = viewer,
                    Status = "WaitingForFill",
                    OverallDemandCost = 100f,
                    IncludedDemandCost = 40f
                }
            }
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 7001UL,
                    Column = 8,
                    Row = 1,
                    IsLocked = false,
                    State = "Idle"
                }
            },
            OwnSquadrons = new List<SquadronCompleteState>
            {
                new()
                {
                    SquadronGuid = 8001UL,
                    Column = 8,
                    Row = 1,
                    UnitCount = 1,
                    SquadronState = "Idle",
                    AttackRange = 6f
                }
            },
            ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 9001UL,
                    BattleState = "Fighting",
                    EmpirePlayingIndex = viewer,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = viewer,
                        ViewerRole = "Attacker",
                        BattleState = "Fighting",
                        RequireManualBattles = true,
                        ForceAIControl = false,
                        AutoDeploy = false
                    },
                    Reinforcements = new List<BattleReinforcementDto>
                    {
                        new()
                        {
                            EmpireIndex = viewer,
                            ArmyGuid = 7001UL,
                            Role = "Attacker",
                            CanJoin = false,
                            CanJoinHere = false,
                            DirectJoinFailure = new EngineFlags { Names = new[] { "NoFreeSpawnPoint" } }
                        }
                    }
                }
            }
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 2,
            CurrentFactionName = "Culture_Egyptians",
            EraStarsEarned = 5,
            EraStarsRequired = 7,
            IsNextEraUnlocked = false
        },
        EventsAndNotifications = new EventsAndNotificationsState
        {
            PendingNarrativeEvents = new List<NarrativeEventDto>
            {
                new()
                {
                    EventGuid = 5501UL,
                    DefinitionName = "Narrative_Test",
                    Choices = new List<NarrativeChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Title = "OptionA", IsAvailable = false, FailureFlags = "NotEnoughMoney" }
                    }
                }
            }
        },
        CultureAndCivics = new CultureAndCivicsState
        {
            ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PlayerEventId = "osm-1",
                    PoolAllocationIndex = 0,
                    OsmosisType = "Civic",
                    ItemName = "Civics_Test",
                    PurchaseOrderValid = false,
                    AcceptFailureFlags = "NotEnoughMoney"
                }
            }
        }
    };

    public static void Register(Action<string, Action> run)
    {
        run("R21-P0-C1: InspectTradeRoads closes stealth IsStolen oracle, unappeared-resource leak, and met-minor drop", () =>
        {
            var view = BaseView(viewer: 1);

            // 1) CanSeeTradeNodeStolen is unconditionally false (own, LiveVisible foreign, fogged)
            Assert(!EmpirePreviewChecks.CanSeeTradeNodeStolen(view, 1, 40), "Own trade node must still withhold IsStolen.");
            Assert(!EmpirePreviewChecks.CanSeeTradeNodeStolen(view, 2, 50), "LiveVisible foreign node must withhold IsStolen.");
            Assert(!EmpirePreviewChecks.CanSeeTradeNodeStolen(view, 3, 60), "Fogged node must withhold IsStolen.");

            // 2) KnowsAnyEmpire accepts self, met major, met minor; rejects unmet major & unmet minor
            Assert(EmpirePreviewChecks.KnowsAnyEmpire(view, 1), "Self must be known.");
            Assert(EmpirePreviewChecks.KnowsAnyEmpire(view, 2), "Met major must be known.");
            Assert(EmpirePreviewChecks.KnowsAnyEmpire(view, 10), "Met minor must be known.");
            Assert(!EmpirePreviewChecks.KnowsAnyEmpire(view, 3), "Unmet major must be rejected.");
            Assert(!EmpirePreviewChecks.KnowsAnyEmpire(view, 11), "Unmet minor must be rejected.");

            var req = new NativeEmpireQueryRequest
            {
                GameId = GameId,
                LoadId = LoadId,
                Turn = Turn,
                Viewer = 1,
                Kind = EmpirePreviewChecks.TradeRoadsKind,
                TerritoryIndex = 2
            };
            NativeEmpireQueryResponse MakeResp(bool? stolen, int empIdx) => new()
            {
                Selection = req,
                SandboxFrame = Frame,
                Succeeded = true,
                RequestStatus = "Completed",
                TradeRoads = new TradeRoadsPreviewDto
                {
                    TerritoryIndex = 2,
                    NodeTileIndex = 50,
                    SellingRoads = new List<TradeNodeRoadCountEntryDto>
                    {
                        new() { EmpireIndex = empIdx, OverallResources = 2, NumberOfDifferentResources = 1, IsStolen = stolen }
                    }
                }
            };

            // 3) Unredacted IsStolen fails SafeResponse even on LiveVisible node; null passes
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, req, MakeResp(true, 2)),
                "IsStolen=true must fail PlayerScope SafeResponse.");
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, req, MakeResp(false, 2)),
                "IsStolen=false must fail PlayerScope SafeResponse.");
            Assert(EmpirePreviewChecks.SafeResponse(view, view, req, MakeResp(null, 2)),
                "IsStolen=null on met major must pass SafeResponse.");

            // 4) Met minor passes SafeResponse; unmet minor fails SafeResponse
            Assert(EmpirePreviewChecks.SafeResponse(view, view, req, MakeResp(null, 10)),
                "Met minor trade road row must pass SafeResponse.");
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, req, MakeResp(null, 11)),
                "Unmet minor trade road row must fail SafeResponse.");

            // 5) Bridge source recomputes counts from HasAppeared-filtered ResourceMaxTransit & nulls IsStolen
            string extSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            Assert(extSrc.Contains("HasAppeared", StringComparison.Ordinal) &&
                   extSrc.Contains("ResourceMaxTransit", StringComparison.Ordinal) &&
                   extSrc.Contains("IsStolen = null", StringComparison.Ordinal) &&
                   extSrc.Contains("EmpirePreviewChecks.KnowsAnyEmpire", StringComparison.Ordinal),
                "InspectTradeRoads must filter ResourceMaxTransit via HasAppeared, allow met minors via KnowsAnyEmpire, and null IsStolen.");
        });

        run("R21-P1-C1A: Dead action names fixed and all 25 new live failure-echo cases emit fresh viewer state", () =>
        {
            var view = BaseView(viewer: 1);

            string Echo(string action, Dictionary<string, string> p) =>
                SimulationOrderToolHandler.AppendEngineDiagnostics(
                    new GameActionCommandDto { ActionType = action, Parameters = p },
                    "Order failed",
                    view);

            // 4 fixed dead action names + set_battle_auto_deploy
            string surrEcho = Echo("configure_surrender_terms", new() { ["otherEmpireIndex"] = "2" });
            Assert(surrEcho.Contains("Surrender", StringComparison.OrdinalIgnoreCase),
                $"configure_surrender_terms must emit live surrender echo, got: {surrEcho}");
            Assert(Echo("demilitarize_territory", new() { ["territoryIndex"] = "1" }).Contains("Demilitarize", StringComparison.Ordinal),
                "demilitarize_territory must emit Demilitarize live echo.");
            Assert(Echo("leverage_action", new() { ["otherEmpireIndex"] = "2", ["action"] = "ExpelArmy" }).Contains("Leverage", StringComparison.Ordinal),
                "leverage_action must emit Leverage live echo.");
            Assert(Echo("set_battle_ai_control", new() { ["battleGuid"] = "9001" }).Contains("Battle", StringComparison.Ordinal),
                "set_battle_ai_control must emit battle policy live echo.");
            Assert(Echo("set_battle_auto_deploy", new() { ["battleGuid"] = "9001" }).Contains("Battle", StringComparison.Ordinal),
                "set_battle_auto_deploy must emit battle policy live echo.");

            // All newly added live failure-echo cases
            var cases = new (string Act, Dictionary<string, string> Params, string ExpectedToken)[]
            {
                ("grievance_action", new() { ["otherEmpireIndex"] = "2", ["grievanceIndex"] = "0", ["action"] = "Demand" }, "Grievance"),
                ("grievance_action_batch", new() { ["otherEmpireIndex"] = "2", ["action"] = "Demand" }, "Grievance"),
                ("consulate_agreement", new() { ["otherEmpireIndex"] = "2", ["agreement"] = "Embassy", ["action"] = "ProposeConsulatAgreement" }, "Consulate"),
                ("start_civic_vote", new() { ["civicName"] = "Civics_Test" }, "Congress"),
                ("vote_congress", new() { ["action"] = "VoteForCivicChoiceIndex" }, "Congress"),
                ("choose_narrative_event", new() { ["eventGuid"] = "5501", ["choiceIndex"] = "0" }, "NarrativeEvent"),
                ("resolve_osmosis_event", new() { ["osmosisEventId"] = "osm-1", ["decision"] = "purchase" }, "OsmosisEvent"),
                ("evolve_culture", new() { ["factionName"] = "Culture_Romans" }, "EraStars=5/7"),
                ("transcend_culture", new(), "EraStars=5/7"),
                ("air_strike", new() { ["squadronGuid"] = "8001", ["tileIndex"] = "50" }, "air_strike"),
                ("artillery_strike", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "ArtilleryStrike"),
                ("nuclear_strike", new() { ["squadronGuid"] = "8001", ["tileIndex"] = "50" }, "nuclear_strike"),
                ("missile_strike", new() { ["squadronGuid"] = "8001", ["tileIndex"] = "50" }, "missile_strike"),
                ("battle_tactical", new() { ["battleGuid"] = "9001", ["action"] = "move" }, "BattleTactical"),
                ("ransack_tile", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "Ransack"),
                ("manipulate_city", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "manipulate_city"),
                ("disrupt_district", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "disrupt_district"),
                ("exploit_district", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "exploit_district"),
                ("steal_trade", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "steal_trade"),
                ("watch_city", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "watch_city"),
                ("disorganize_army", new() { ["armyGuid"] = "7001", ["tileIndex"] = "50" }, "disorganize_army"),
                ("reinforce_battle", new() { ["armyGuid"] = "7001", ["battleGuid"] = "9001" }, "BattleJoin"),
                ("join_battle", new() { ["armyGuid"] = "7001", ["battleGuid"] = "9001" }, "BattleJoin"),
                ("goto_and_join_battle", new() { ["armyGuid"] = "7001", ["battleGuid"] = "9001" }, "BattleJoin")
            };

            foreach (var (act, prms, token) in cases)
            {
                string diag = Echo(act, prms);
                Assert(diag.Contains(token, StringComparison.Ordinal),
                    $"Action '{act}' expected live failure echo containing '{token}', got: {diag}");
            }
        });

        run("R21-P1-C1B: SurrenderSubmissionFailureFlags extraction + all 11 BridgeFailureGuidance flag families", () =>
        {
            string diploDiagSrc = StripComments(ReadRepo("src/HumankindLLMBridge/SandboxOrderDiagnostics.Diplomacy.cs"));
            Assert(diploDiagSrc.Contains("OrderChangeSurrenderSubmissionState", StringComparison.Ordinal) &&
                   diploDiagSrc.Contains("SurrenderSubmissionDemand.FailureFlags", StringComparison.Ordinal) &&
                   diploDiagSrc.Contains("draft.SubmissionDemand.FailureFlags", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Diplomacy.cs must extract SurrenderSubmissionDemand.FailureFlags.");

            var flagProbes = new (string Flag, string Action, string ExpectedSubstring)[]
            {
                ("DiplomaticActionFailureFlags:BelowFormalWarMoralThreshold", "diplomatic_action", "War Support"),
                ("DiplomaticGrievanceActionFailureFlags:NoAvailableGrievances", "grievance_action", "grievance"),
                ("SurrenderTerritoryFailureFlags:InvalidConnectivity", "configure_surrender_terms", "territory"),
                ("SurrenderSubmissionFailureFlags:HasALiege", "configure_surrender_terms", "vassal"),
                ("SurrenderSubmissionFailureFlags:NotEnoughToFulfillDemands", "configure_surrender_terms", "War Score"),
                ("InternationalFailureFlags:VoteActive", "start_civic_vote", "Congress"),
                ("ConsulatAgreementFailureFlags:AgreementAlreadyActive", "consulate_agreement", "Consulate"),
                ("ConsulatActionFailureFlags:NotEnoughLeveragePoints", "leverage_action", "Leverage"),
                ("FailureFlags:MinorPatronizationNotHighEnough", "minor_action", "Patronage"),
                ("TradeFailureFlags:NoPath", "trade_buy", "trade route"),
                ("SquadronActionFailureFlags:TargetOutOfRange", "air_strike", "range"),
                ("BattleActionFailureFlags:AlreadyPlayed", "battle_tactical", "already acted")
            };

            foreach (var (flag, act, expected) in flagProbes)
            {
                var res = new GameActionResultDto
                {
                    FailureCode = flag.Split(':')[0],
                    EngineFailureFlags = new List<string> { flag }
                };
                string echo = SimulationOrderToolHandler.FormatBridgeEngineFlagsEcho(res, act, null);
                Assert(echo.Contains("NextStep=", StringComparison.Ordinal) &&
                       echo.Contains(expected, StringComparison.OrdinalIgnoreCase),
                    $"Expected actionable NextStep guidance containing '{expected}' for '{flag}', got: {echo}");
            }
        });

        run("R21-P1-C2: Synchronous L1 own-entity auth primary in EmpireAndSocietyPreviews", () =>
        {
            string extSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            string unitsSrc = StripComments(ReadRepo("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs"));

            int sqL1 = extSrc.IndexOf("MilitaryL1Pools.TryGetSquadronInfoPool", StringComparison.Ordinal);
            int sqUnitL1 = extSrc.IndexOf("MilitaryL1Pools.TryGetSquadronUnitInfoPool", StringComparison.Ordinal);
            int sqPres = extSrc.IndexOf("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);
            Assert(sqL1 > 0 && sqUnitL1 > 0 && sqPres > sqL1,
                "LiveOwnsSquadron / LiveOwnsUnit must check MilitaryL1Pools before PresentationData fallback.");

            int distL1 = unitsSrc.IndexOf("LateWarL1Pools.TryGetDistrictInfoPool", StringComparison.Ordinal);
            int uSqL1 = unitsSrc.IndexOf("MilitaryL1Pools.TryGetSquadronInfoPool", StringComparison.Ordinal);
            int uUnitL1 = unitsSrc.IndexOf("MilitaryL1Pools.TryGetSquadronUnitInfoPool", StringComparison.Ordinal);
            Assert(distL1 > 0 && uSqL1 > 0 && uUnitL1 > 0,
                "LiveCollectOwnedStatusTargets must read synchronous LateWarL1Pools/MilitaryL1Pools primary.");
        });

        run("R21-P1-C3 & P2-C3: DiplomaticTargets.Hint restores late_diplo/ability_fx/minor:* and view_panel.targetId schema diet is safe", () =>
        {
            var withContacts = BaseView(viewer: 1);
            string hintWith = DiplomaticTargets.Hint(withContacts);
            Assert(hintWith.Contains("late_diplo", StringComparison.Ordinal) &&
                   hintWith.Contains("ability_fx:<category>:<level|name>", StringComparison.Ordinal) &&
                   hintWith.Contains("minor:<minorId>:relation|tendency:<axis>|treaty:<name>", StringComparison.Ordinal),
                $"DiplomaticTargets.Hint(withContacts) must preserve static filters. Got: {hintWith}");

            var noContacts = BaseView(viewer: 1);
            noContacts.Diplomacy!.MajorRelations!.Clear();
            string hintZero = DiplomaticTargets.Hint(noContacts);
            Assert(hintZero.Contains("late_diplo", StringComparison.Ordinal) &&
                   hintZero.Contains("ability_fx:<category>:<level|name>", StringComparison.Ordinal) &&
                   hintZero.Contains("minor:<minorId>:relation|tendency:<axis>|treaty:<name>", StringComparison.Ordinal) &&
                   hintZero.EndsWith(DiplomaticTargets.Overview, StringComparison.Ordinal),
                $"Zero-contact DiplomaticTargets.Hint must keep static filters AND end with Overview. Got: {hintZero}");

            // view_panel.targetId schema compression + locked tokens + manual-battle :instant strip + 4-seat parity
            var palette0 = TurnToolCatalog.EvaluateDynamicPalette(BaseView(0), new HashSet<string>());
            var palette3 = TurnToolCatalog.EvaluateDynamicPalette(BaseView(3), new HashSet<string>());
            int vp0 = palette0.ActiveToolNames.IndexOf("view_panel");
            int vp3 = palette3.ActiveToolNames.IndexOf("view_panel");
            string vpJson0 = JsonSerializer.Serialize(palette0.OpenAiTools[vp0]);
            string vpJson3 = JsonSerializer.Serialize(palette3.OpenAiTools[vp3]);
            Assert(vpJson0 == vpJson3, "view_panel tool schema must maintain 4-empire byte-parity.");
            using var doc = JsonDocument.Parse(vpJson0);
            string targetDesc = doc.RootElement.GetProperty("function").GetProperty("parameters")
                .GetProperty("properties").GetProperty("targetId").GetProperty("description").GetString() ?? "";
            Assert(targetDesc.Length < 1450,
                $"Compressed view_panel.targetId description should be <1450 chars (was 2331), got {targetDesc.Length}.");
            Assert(targetDesc.Contains("'stars' | 'options'", StringComparison.Ordinal) &&
                   targetDesc.Contains("cityId:catalog|infra|districts|units|projects|queue|overview", StringComparison.Ordinal) &&
                   targetDesc.Contains("|:instant[:assault|:sortie]", StringComparison.Ordinal),
                "Compressed view_panel.targetId must retain all locked selector hints.");

            EmpireTurnToolSession.OnlyManualBattleInput(palette0);
            string manualVpJson = JsonSerializer.Serialize(palette0.OpenAiTools[vp0]);
            Assert(!manualVpJson.Contains(":instant", StringComparison.Ordinal),
                "OnlyManualBattleInput must still cleanly strip :instant from compressed view_panel schema.");

            // Contract-locked parameters stay intact
            int defIdx = palette0.ActiveToolNames.IndexOf("inspect_definition");
            Assert(defIdx >= 0 && JsonSerializer.Serialize(palette0.OpenAiTools[defIdx]).Contains("contextTileIndex", StringComparison.Ordinal),
                "Contract-locked inspect_definition.contextTileIndex must remain intact.");
        });

        run("R21-P2-C2: BridgeHttpServer enforces X-Arena-Game/Session/Turn scope headers on all 3 remaining preview routes", () =>
        {
            string serverSrc = StripComments(ReadRepo("src/HumankindLLMBridge/BridgeHttpServer.cs"));
            foreach (string route in new[] { "route-preview", "battle-preview", "wonder-placement-preview" })
            {
                int idx = serverSrc.IndexOf($"\"{route}\"", StringComparison.Ordinal);
                Assert(idx > 0, $"Route '{route}' not found in BridgeHttpServer.cs.");
                string window = serverSrc.Substring(idx, Math.Min(1200, serverSrc.Length - idx));
                Assert(window.Contains("X-Arena-Session", StringComparison.Ordinal) &&
                       window.Contains("X-Arena-Turn", StringComparison.Ordinal) &&
                       window.Contains("409", StringComparison.Ordinal),
                    $"Route '{route}' must enforce X-Arena-Session/X-Arena-Turn scope headers with 409 Conflict.");
            }
        });

        run("R21-P2-C4: WebDashboard trade_buy cancel fix, MatchTelemetryRecorder startup provenance & xs default BaseUrl", () =>
        {
            // 1) Default BaseUrl aligned to relay.example.invalid
            Assert(string.Equals(new LlmEndpointProfile().BaseUrl, "https://relay.example.invalid/v1", StringComparison.Ordinal),
                "LlmEndpointProfile default BaseUrl must be https://relay.example.invalid/v1.");

            // 2) WebDashboard RunAnalyticsSynthesizer.IsTradeBuyCancel via reflection (or source fallback)
            string repoRoot = FindRepoRoot();
            string dashDll = Path.Combine(repoRoot, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
            if (File.Exists(dashDll))
            {
                var asm = Assembly.LoadFrom(dashDll);
                var synthType = asm.GetType("HumankindArena.WebDashboard.RunAnalyticsIndexer");
                var helper = synthType?.GetMethod("IsTradeBuyCancel", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(helper != null, "RunAnalyticsSynthesizer.IsTradeBuyCancel helper not found.");
                Assert((bool)helper!.Invoke(null, new object?[] { "cancel", "{}" })!, "op='cancel' must be tracked as trade_buy cancel.");
                Assert((bool)helper.Invoke(null, new object?[] { "reduce", "{\"count\":0}" })!, "op='reduce' with count=0 must be tracked as trade_buy cancel.");
                Assert(!(bool)helper.Invoke(null, new object?[] { "reduce", "{\"count\":2}" })!, "op='reduce' with count=2 must NOT be tracked as cancel.");
                Assert(!(bool)helper.Invoke(null, new object?[] { "buy", "{\"count\":0}" })!, "op='buy' must NOT be tracked as cancel.");
            }
            else
            {
                string dashSrc = StripComments(ReadRepo("src/HumankindArena.WebDashboard/Analytics/RunAnalyticsSynthesizer.cs"));
                Assert(dashSrc.Contains("IsTradeBuyCancel", StringComparison.Ordinal) &&
                       dashSrc.Contains("ExtractJsonInt(argsJson, \"count\", -1) == 0", StringComparison.Ordinal),
                    "RunAnalyticsSynthesizer.cs must track op == \"reduce\" && count == 0 as trade_buy cancel.");
            }

            // 3) MatchTelemetryRecorder persists Build (MVIDs + ManualsSha256), SystemPromptSha256, ToolCatalogSha256 & PluginVersion
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r21_prov_" + Guid.NewGuid().ToString("N"));
            try
            {
                var cfg = new ArenaMatchConfig { RunName = "prov_test", RunsOutputDirectory = tempRoot };
                var rec = new MatchTelemetryRecorder(cfg);
                string manifestPath = Path.Combine(rec.RunDirectory, "match_manifest.json");
                Assert(File.Exists(manifestPath), "match_manifest.json must be written on recorder startup.");
                var m0 = JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllText(manifestPath))!;
                var b0 = m0.Build ?? throw new InvalidOperationException("Startup MatchManifestRecord.Build must not be null.");
                Assert(Regex.IsMatch(b0.Contracts, "^[0-9a-fA-F]{32}$") &&
                       Regex.IsMatch(b0.Client, "^[0-9a-fA-F]{32}$") &&
                       Regex.IsMatch(b0.Host, "^[0-9a-fA-F]{32}$") &&
                       Regex.IsMatch(b0.ManualsSha256 ?? string.Empty, "^[0-9a-fA-F]{64}$"),
                    "Startup MatchManifestRecord.Build must populate Contracts/Client/Host MVIDs and ManualsSha256.");
                Assert(!string.IsNullOrEmpty(m0.SystemPromptSha256) && Regex.IsMatch(m0.SystemPromptSha256, "^[0-9a-fA-F]{64}$") &&
                       !string.IsNullOrEmpty(m0.ToolCatalogSha256) && Regex.IsMatch(m0.ToolCatalogSha256, "^[0-9a-fA-F]{64}$"),
                    "Startup MatchManifestRecord must populate 64-hex SystemPromptSha256 and ToolCatalogSha256.");

                rec.UpdateGameMetadata(new GameOverviewDto
                {
                    PluginVersion = "0.6.20",
                    GameId = GameId,
                    LoadId = LoadId,
                    Turn = Turn,
                    NumberOfMajorEmpires = 4,
                    Modules = new BridgeModulesDto
                    {
                        Bridge = "11111111111111111111111111111111",
                        Contracts = b0.Contracts,
                        Simulation = "33333333333333333333333333333333"
                    }
                });
                var m1 = JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllText(manifestPath))!;
                Assert(m1.PluginVersion == "0.6.20" && m1.Build?.Game?.Bridge == "11111111111111111111111111111111",
                    "UpdateGameMetadata must persist PluginVersion and Build.Game MVIDs.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("R21-Hygiene: Track 3 line caps (<=980), strict C# 7.3 on Bridge/PlayerScope, and zero forbidden symbols", () =>
        {
            string[] allTrack3Cs =
            {
                "src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs",
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.Diplomacy.cs",
                "src/HumankindLLMBridge/BridgeHttpServer.cs",
                "src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs",
                "src/HumankindArena.CliHost/Panels/DiplomaticTargets.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/InspectionAndMetaToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.Extended.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/OrderFailureLiveEcho.Guidance.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/SpawnAndCultureFailureDiagnostics.cs",
                "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs",
                "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Provenance.cs",
                "src/HumankindArena.Orchestrator/OrchestratorConfig.cs",
                "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsSynthesizer.cs",
                "src/HumankindArena.Orchestrator/Tests/Round21FairnessDiagnosticsPlatform20Tests.cs"
            };
            string[] csharp73Files =
            {
                "src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs",
                "src/HumankindLLMBridge/SandboxOrderDiagnostics.Diplomacy.cs",
                "src/HumankindLLMBridge/BridgeHttpServer.cs"
            };

            foreach (string rel in allTrack3Cs)
            {
                string full = Path.Combine(FindRepoRoot(), rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 980, $"File '{rel}' exceeds 980-line cap ({lines} lines).");
            }

            foreach (string rel in csharp73Files)
            {
                string code = StripComments(ReadRepo(rel));
                Assert(!Regex.IsMatch(code, @"\bis\s+not\s+null\b"), $"{rel}: C# 9 'is not null' forbidden.");
                Assert(!Regex.IsMatch(code, @"\bnew\s*\(\s*\)"), $"{rel}: C# 9 target-typed 'new()' forbidden.");
                Assert(!Regex.IsMatch(code, @"\busing\s+var\b"), $"{rel}: C# 8 'using var' forbidden.");
                Assert(!Regex.IsMatch(code, @"\bswitch\s*\{"), $"{rel}: C# 8 switch expression forbidden.");
                Assert(!Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\r\n;]+;\s*$"), $"{rel}: C# 10 file-scoped namespace forbidden.");
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire(Info)?\b"), $"{rel}: LocalEmpire / LocalEmpireInfo reference forbidden.");
                Assert(!Regex.IsMatch(code, @"(?<!\bLocalEmpireIndex\s*=\s*viewer\b)(?:\.\s*LocalEmpireIndex\b)"), $"{rel}: reading LocalEmpireIndex forbidden.");
                if (!rel.EndsWith("BridgeHttpServer.cs", StringComparison.OrdinalIgnoreCase))
                    Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel}: EffectMapper reference forbidden.");
            }
        });
    }
}
