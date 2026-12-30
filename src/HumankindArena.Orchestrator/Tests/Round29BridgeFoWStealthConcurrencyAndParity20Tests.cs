using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 29 Track 1 (Bridge FoW/Stealth Hardening, Concurrency, Siege Parity &amp; Tactical Speeds)
/// deterministic offline unit test suite.
/// Covers P0-1..P0-5, P1-1..P1-4, P2-1..P2-2, and strict C# 7.3 / line-cap / isolation hygiene.
/// </summary>
public static class Round29BridgeFoWStealthConcurrencyAndParity20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    private static EmpireCompleteHumanView BuildBaseView(
        int seat = 0,
        int frame = 300,
        string bridgeVersion = "0.6.20",
        int width = 20,
        int height = 10,
        bool wrap = true)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat,
                EmpireGuid = 200UL + (ulong)seat,
                IsAlive = true,
                GameId = "r29-game",
                LoadId = "r29-load",
                Turn = 93,
                SandboxFrame = frame,
                BridgeVersion = bridgeVersion,
                WorldWidth = width,
                WorldHeight = height,
                WorldWrap = wrap,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = seat == 0 },
                    new() { EmpireIndex = 1, IsSelf = seat == 1 },
                    new() { EmpireIndex = 2, IsSelf = seat == 2 }
                }
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "EarlyModern" },
            Map = new MapVisionState
            {
                TotalWorldTiles = width * height,
                HexTilesIncluded = true,
                RawTileYieldsFilteredInBridge = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new()
                    {
                        TerritoryIndex = 1,
                        OwnerEmpireIndex = seat,
                        SettlementGuid = 5001UL,
                        SettlementCenterTileIndex = 21,
                        AdminCenterTileIndex = 21,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City"
                    },
                    new()
                    {
                        TerritoryIndex = 2,
                        OwnerEmpireIndex = 1,
                        SettlementGuid = 7001UL,
                        SettlementCenterTileIndex = 25,
                        AdminCenterTileIndex = 25,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City"
                    },
                    new()
                    {
                        TerritoryIndex = 3,
                        OwnerEmpireIndex = 2,
                        SettlementGuid = 7002UL,
                        SettlementCenterTileIndex = 46,
                        AdminCenterTileIndex = 46,
                        Claimed = true,
                        IsOwnedByCity = true,
                        SettlementStatus = "City"
                    }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = 21, Column = 1, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 22, Column = 2, Row = 1, TerritoryIndex = 2, VisibilityState = "LiveVisible" },
                    new() { TileIndex = 25, Column = 5, Row = 1, TerritoryIndex = 2, VisibilityState = "LiveVisible", DistrictName = "District_CityCenter" },
                    new() { TileIndex = 46, Column = 6, Row = 2, TerritoryIndex = 3, VisibilityState = "ExploredFogged", DistrictName = "District_CityCenter" },
                    new() { TileIndex = 65, Column = 5, Row = 3, TerritoryIndex = 1, VisibilityState = "ExploredFogged" }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 5001UL,
                    Name = "Capital",
                    Status = "City",
                    TileIndex = 21,
                    MainTerritoryIndex = 1
                }
            },
            Military = new MilitaryCompleteState
            {
                AirportTileIndices = new List<int> { 21, 65 },
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 6001UL,
                        OwnerEmpireIndex = seat,
                        TileIndex = 21,
                        MovementSpeed = 4f,
                        UnitsTotalCount = 1,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 6101UL, DefinitionName = "Unit_Spy" }
                        }
                    }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>(),
                ActiveBattles = new List<BattleCompleteState>(),
                ActiveSieges = new List<SiegeSummaryDto>(),
                ActiveInfiltrations = new List<ActiveInfiltrationDto>()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>(),
                Grievances = new List<GrievanceDto>(),
                Demands = new List<DemandDto>()
            }
        };
        return view;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R29-1 (P0-1): manipulated_status requires OwnsSettlement or HasActiveOwnManipulateCityOnSettlement on Bridge >= 0.6.20 while preserving < 0.6.20 legacy views", () =>
        {
            var before20 = BuildBaseView(seat: 0, frame: 300, bridgeVersion: "0.6.20");
            var after20 = BuildBaseView(seat: 0, frame: 302, bridgeVersion: "0.6.20");

            Assert(CombatPreviewChecks.SupportsBridgeVersion(before20, 0, 6, 20), "0.6.20 must satisfy SupportsBridgeVersion(0,6,20).");
            var v21 = BuildBaseView(bridgeVersion: "0.6.21");
            var v19 = BuildBaseView(bridgeVersion: "0.6.19");
            var v17 = BuildBaseView(bridgeVersion: "0.6.17");
            var vBad = BuildBaseView(bridgeVersion: "not-a-version");
            Assert(CombatPreviewChecks.SupportsBridgeVersion(v21, 0, 6, 20), "0.6.21 must satisfy >= 0.6.20.");
            Assert(!CombatPreviewChecks.SupportsBridgeVersion(v19, 0, 6, 20), "0.6.19 must NOT satisfy >= 0.6.20.");
            Assert(!CombatPreviewChecks.SupportsBridgeVersion(v17, 0, 6, 20), "0.6.17 must NOT satisfy >= 0.6.20.");
            Assert(!CombatPreviewChecks.SupportsBridgeVersion(vBad, 0, 6, 20), "Malformed BridgeVersion must fail closed.");

            var reqVisibleForeign = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = "r29-game", LoadId = "r29-load", Turn = 93,
                Kind = CombatPreviewChecks.ManipulatedStatusKind, SettlementGuid = 7001UL
            };
            var respVisibleForeign = new NativeCombatQueryResponse
            {
                Selection = reqVisibleForeign, SandboxFrame = 301, Succeeded = true,
                ManipulatedStatus = new ManipulatedStatusPreviewDto
                {
                    SettlementGuid = 7001UL,
                    Categories = new List<ManipulatedStatusCategoryDto>()
                }
            };

            Assert(CombatPreviewChecks.VisibleSettlement(before20, 7001UL), "Setup: 7001 is a live-visible foreign city.");
            Assert(!CombatPreviewChecks.SafeResponse(before20, after20, reqVisibleForeign, respVisibleForeign),
                "P0-1: On 0.6.20, visible foreign city WITHOUT active own ManipulateCity must be REJECTED.");

            // Mixed 0.6.17 -> 0.6.20 must also enforce strict 0.6.20 rule.
            var before17 = BuildBaseView(seat: 0, frame: 300, bridgeVersion: "0.6.17");
            var after17 = BuildBaseView(seat: 0, frame: 302, bridgeVersion: "0.6.17");
            Assert(!CombatPreviewChecks.SafeResponse(before17, after20, reqVisibleForeign, respVisibleForeign),
                "P0-1: Mixed <0.6.20 / >=0.6.20 pair must enforce strict ManipulatedStatus scope.");

            // Legacy < 0.6.20 views keep VisibleSettlement fallback so CombatPreviews17Tests.Extended stays green.
            Assert(CombatPreviewChecks.SafeResponse(before17, after17, reqVisibleForeign, respVisibleForeign),
                "P0-1: Legacy 0.6.17 view must preserve VisibleSettlement fallback for visible foreign settlement.");

            // Own settlement always passes on 0.6.20.
            var reqOwn = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = "r29-game", LoadId = "r29-load", Turn = 93,
                Kind = CombatPreviewChecks.ManipulatedStatusKind, SettlementGuid = 5001UL
            };
            var respOwn = new NativeCombatQueryResponse
            {
                Selection = reqOwn, SandboxFrame = 301, Succeeded = true,
                ManipulatedStatus = new ManipulatedStatusPreviewDto { SettlementGuid = 5001UL, Categories = new List<ManipulatedStatusCategoryDto>() }
            };
            Assert(CombatPreviewChecks.SafeResponse(before20, after20, reqOwn, respOwn),
                "P0-1: Own settlement must pass manipulated_status SafeResponse on 0.6.20.");

            // Active own finished ManipulateCity passes on 0.6.20.
            var inf = new ActiveInfiltrationDto
            {
                ArmyGuid = 6001UL, ArmyEmpireIndex = 0, TileIndex = 25,
                InfiltrationType = "ManipulateCity", IsFinished = true, EffectTurnsRemaining = 3
            };
            before20.Military.ActiveInfiltrations.Add(inf);
            after20.Military.ActiveInfiltrations.Add(inf);
            Assert(CombatPreviewChecks.SafeResponse(before20, after20, reqVisibleForeign, respVisibleForeign),
                "P0-1: Foreign settlement with active own finished ManipulateCity must pass on 0.6.20.");
        });

        run("R29-2 (P0-2): StatusCategory.Hidden == true internal statuses filtered in SandboxAccess.ExtractActiveStatuses and InspectStatusEffects", () =>
        {
            string root = FindRepoRoot();
            string sandboxAccess = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");
            string unitsPreview = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Units.cs");

            int extStart = sandboxAccess.IndexOf("public static List<ActiveStatusDto> ExtractActiveStatuses(", StringComparison.Ordinal);
            int extEnd = sandboxAccess.IndexOf("private static string TryResolveStatusUiMapperTitle(", extStart, StringComparison.Ordinal);
            Assert(extStart > 0 && extEnd > extStart, "ExtractActiveStatuses bounds not found.");
            string extBody = sandboxAccess.Substring(extStart, extEnd - extStart);

            Assert(extBody.Contains("Databases.GetDatabase<StatusCategory>(false)", StringComparison.Ordinal) &&
                   extBody.Contains("IsStatusCategoryHidden(st.StatusCategoryDefinitionName, st.StatusDefinitionName, statusCategoryDb, statusDb)", StringComparison.Ordinal) &&
                   extBody.Contains("if (statusCategoryDb == null)", StringComparison.Ordinal) &&
                   extBody.Contains("return category.Hidden;", StringComparison.Ordinal) &&
                   extBody.Contains("statusDef.Category.ElementName", StringComparison.Ordinal) &&
                   extBody.Contains("return defCategory.Hidden;", StringComparison.Ordinal),
                "P0-2: SandboxAccess must query IDatabase<StatusCategory>, check StatusCategory.Hidden on StatusCategoryDefinitionName/StatusDefinition.Category, and fail closed when DB/category is unresolved.");

            int prevStart = unitsPreview.IndexOf("private static NativeEmpireQueryResponse InspectStatusEffects(", StringComparison.Ordinal);
            Assert(prevStart > 0, "InspectStatusEffects not found.");
            string prevBody = unitsPreview.Substring(prevStart);

            Assert(prevBody.Contains("Databases.GetDatabase<StatusCategory>(false)", StringComparison.Ordinal) &&
                   prevBody.Contains("SandboxAccess.IsStatusCategoryHidden(catName, defKey, statusCategoryDb, statusDb)", StringComparison.Ordinal),
                "P0-2: InspectStatusEffects must filter StatusCategory.Hidden == true before sending RequestStatusInfosEffectsEvaluation.");
        });

        run("R29-3 (P0-3): LiveSurrender discards !Included territories with WrongOwner | OccupiedBySomeoneElse | NotClaimed (DiscardFailures=13) with consistent SurrenderBinding review", () =>
        {
            string root = FindRepoRoot();
            string liveSurrender = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "LiveSurrender.cs");

            Assert(liveSurrender.Contains("SurrenderTerritoryFailureFlags.WrongOwner", StringComparison.Ordinal) &&
                   liveSurrender.Contains("SurrenderTerritoryFailureFlags.OccupiedBySomeoneElse", StringComparison.Ordinal) &&
                   liveSurrender.Contains("SurrenderTerritoryFailureFlags.NotClaimed", StringComparison.Ordinal) &&
                   liveSurrender.Contains("if (!st.Included && (st.FailureFlags & discardFailures) != 0)continue;", StringComparison.Ordinal),
                "P0-3: LiveSurrender.ProjectTerms must discard !st.Included territory rows with WrongOwner | OccupiedBySomeoneElse | NotClaimed.");

            // SurrenderBinding.Review determinism & consistency when only valid candidate territories survive
            var draftA = new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = 0,
                Status = "None", EditorSlot = "ForcedOtherToSurrenderProposition",
                IncludedTermsComplete = true,
                TerritoryTerms = new List<SurrenderTerritoryTermDto>
                {
                    new() { TerritoryIndex = 12, Included = false, FailureFlags = "None", WarCostExact = 35m },
                    new() { TerritoryIndex = 14, Included = true, FailureFlags = "None", WarCostExact = 40m }
                }
            };
            var draftB = new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = 0,
                Status = "None", EditorSlot = "ForcedOtherToSurrenderProposition",
                IncludedTermsComplete = true,
                TerritoryTerms = new List<SurrenderTerritoryTermDto>
                {
                    new() { TerritoryIndex = 14, Included = true, FailureFlags = "None", WarCostExact = 40m },
                    new() { TerritoryIndex = 12, Included = false, FailureFlags = "None", WarCostExact = 35m }
                }
            };
            string hA = SurrenderBinding.Review(draftA);
            string hB = SurrenderBinding.Review(draftB);
            Assert(!string.IsNullOrEmpty(hA) && hA == hB,
                "P0-3: SurrenderBinding.Review must stay deterministic across territory order.");

            draftB.TerritoryTerms[1].FailureFlags = "CityBeingBesieged";
            Assert(SurrenderBinding.Review(draftB) != hA,
                "P0-3: Surviving non-discard failure flag change must alter SurrenderBinding.Review.");
        });

        run("R29-4 (P0-4): use_airport masks ArmyOnTopIsFull and IncompatibleArmyOnTop on fogged own arrival airport unless own army occupies tile", () =>
        {
            var before = BuildBaseView(seat: 0, frame: 300);
            var after = BuildBaseView(seat: 0, frame: 302);

            Assert(CombatPreviewChecks.OwnArmyAtTile(before, 21), "OwnArmyAtTile must find own army at tile 21.");
            Assert(!CombatPreviewChecks.OwnArmyAtTile(before, 65), "OwnArmyAtTile must return false when no own army is on tile 65.");
            Assert(!CombatPreviewChecks.OwnArmyAtTile(before, -1), "OwnArmyAtTile must reject negative tile index.");

            var req = new NativeCombatQueryRequest
            {
                Viewer = 0, GameId = "r29-game", LoadId = "r29-load", Turn = 93,
                Kind = CombatPreviewChecks.UseAirportKind, ArmyGuid = 6001UL,
                DepartureTileIndex = 21, ArrivalTileIndex = 65 // ExploredFogged own airport, NO own army on 65
            };
            NativeCombatQueryResponse MakeResp(string arrFlags, bool canUse) => new()
            {
                Selection = req, SandboxFrame = 301, Succeeded = true,
                UseAirport = new UseAirportPreviewDto
                {
                    ArmyGuid = 6001UL, DepartureTileIndex = 21, ArrivalTileIndex = 65,
                    IsArrivalAirport = true, DepartureFailureFlags = "None",
                    ArrivalFailureFlags = arrFlags, CanUse = canUse
                }
            };

            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("ArmyOnTopIsFull", false)),
                "P0-4: Fogged arrival airport without own army must reject ArmyOnTopIsFull.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("IncompatibleArmyOnTop", false)),
                "P0-4: Fogged arrival airport without own army must reject IncompatibleArmyOnTop.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("DistrictDamaged, ArmyOnTopIsFull", false)),
                "P0-4: Combined ArmyOnTopIsFull on fogged arrival airport must be rejected.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("DistrictDamaged, IncompatibleArmyOnTop", false)),
                "P0-4: Combined IncompatibleArmyOnTop on fogged arrival airport must be rejected.");
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("DistrictDamaged", false)),
                "P0-4: Non-occupancy DistrictDamaged on fogged arrival airport must pass.");
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("None", true)),
                "P0-4: Redacted None on fogged arrival airport must pass.");

            // When own army DOES occupy the fogged arrival airport, own-army incompatibility/fullness is explainable,
            // while ForeignArmyOnTop / BattleOnTop remain strictly rejected.
            var ownOnArrival = new ArmyCompleteState { ArmyGuid = 6002UL, OwnerEmpireIndex = 0, TileIndex = 65 };
            before.Military.OwnArmies.Add(ownOnArrival);
            after.Military.OwnArmies.Add(ownOnArrival);
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("ArmyOnTopIsFull", false)),
                "P0-4: Fogged arrival airport WITH own army on tile may explain ArmyOnTopIsFull.");
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("IncompatibleArmyOnTop", false)),
                "P0-4: Fogged arrival airport WITH own army on tile may explain IncompatibleArmyOnTop.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp("ForeignArmyOnTop", false)),
                "P0-4: Fogged arrival airport must STILL reject ForeignArmyOnTop even when own army is present.");

            // Bridge source check
            string root = FindRepoRoot();
            string airCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.cs");
            int start = airCode.IndexOf("private static NativeCombatQueryResponse InspectUseAirportPreview(", StringComparison.Ordinal);
            int end = airCode.IndexOf("private static NativeCombatQueryResponse InspectRansackTargetsPreview(", start, StringComparison.Ordinal);
            Assert(start > 0 && end > start, "InspectUseAirportPreview bounds not found.");
            string body = airCode.Substring(start, end - start);
            Assert(body.Contains("AvailableAirportFailureFlags.ArmyOnTopIsFull", StringComparison.Ordinal) &&
                   body.Contains("AvailableAirportFailureFlags.IncompatibleArmyOnTop", StringComparison.Ordinal) &&
                   body.Contains("CombatPreviewChecks.OwnArmyAtTile(before, arrivalTile)", StringComparison.Ordinal) &&
                   body.Contains("effectiveArrivalFailures &= ~foreignArmyDetailMask;", StringComparison.Ordinal),
                "P0-4: InspectUseAirportPreview must mask ArmyOnTopIsFull | IncompatibleArmyOnTop on fogged arrival airport when ForeignArmyOnTop is set or no own army occupies arrivalTile.");
        });

        run("R29-5 (P0-5): City spawn-tile stealth foreign army sensor masked across ConstructionQueue, AvailableConstructions, and SandboxLegalityAccess", () =>
        {
            string root = FindRepoRoot();
            string facts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.cs");
            string legality = ReadCode(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.cs");
            string mapExt = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs");

            Assert(facts.Contains("ConstructionFailureFlags.SettlementSpawnLocationIsFull", StringComparison.Ordinal) &&
                   facts.Contains("ConstructionFailureFlags.NomadicArmyAtSpawnLocation", StringComparison.Ordinal) &&
                   facts.Contains("ConstructionFailureFlags.NomadicUnitCannotBeAddedToRegularArmy", StringComparison.Ordinal) &&
                   facts.Contains("ConstructionFailureFlags.MercenaryArmyAtSpawnLocation", StringComparison.Ordinal) &&
                   facts.Contains("MaskHiddenSpawnArmyFailureFlags(", StringComparison.Ordinal) &&
                   facts.Contains("MaskHiddenSpawnArmyFailureFlagsByTile(", StringComparison.Ordinal) &&
                   facts.Contains("IsArmyInvisibleToViewer(army, viewer)", StringComparison.Ordinal) &&
                   facts.Contains("if (army.EmpireIndex == viewer)", StringComparison.Ordinal) &&
                   facts.Contains("acDto.IsAvailable =", StringComparison.Ordinal),
                "P0-5: SettlementLegalityFacts.cs must mask all 4 spawn-occupancy flags when spawn tile has an invisible foreign army or no visible/own army, and recompute IsAvailable.");

            Assert(legality.Contains("AccessTools.Field(SettlementSimType, \"UnitSpawnPositions\")", StringComparison.Ordinal) &&
                   legality.Contains("CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlagsByTile(", StringComparison.Ordinal),
                "P0-5: SandboxLegalityAccess.cs must mask L1 FullFailureFlags using UnitSpawnPositions + MaskHiddenSpawnArmyFailureFlagsByTile.");

            Assert(mapExt.Contains("MaskHiddenSpawnArmyFailureFlags(c.FailureFlags, c.ConstructibleDefinition, s, me.EmpireIndex)", StringComparison.Ordinal) &&
                   mapExt.Contains("ApplyAvailableConstructionLegality(acDto, ac, s, me.EmpireIndex, l1SettlementFacts);", StringComparison.Ordinal),
                "P0-5: MapAndSettlementExtractor.cs must call MaskHiddenSpawnArmyFailureFlags on ConstructionQueue and pass settlement/viewer to ApplyAvailableConstructionLegality.");
        });

        run("R29-6 (P1-1): anti_air stealth suppression normalizes to Unavailable and FormationMenus/FormationMenu close ally-in-reach stealth sensor", () =>
        {
            string root = FindRepoRoot();
            string antiAirExt = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Extended.cs");
            string antiAirHelper = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.AntiAir.cs");
            string formMenus = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "FormationMenus.cs");

            // 1. Anti-Air stealth oracle closed (strengthened in R30 P1-3 to zero-oracle visible-only foreign AA)
            int aaStart = antiAirExt.IndexOf("private static NativeCombatQueryResponse InspectAntiAirPreview(", StringComparison.Ordinal);
            int aaEnd = antiAirExt.IndexOf("private static NativeCombatQueryResponse InspectRansackTradeNodePreview(", aaStart, StringComparison.Ordinal);
            Assert(aaStart > 0 && aaEnd > aaStart, "InspectAntiAirPreview bounds not found.");
            string aaBody = antiAirExt.Substring(aaStart, aaEnd - aaStart);
            Assert(!antiAirHelper.Contains("hiddenEnemyArmy", StringComparison.Ordinal) &&
                   aaBody.Contains("InspectForeignAntiAirPreview", StringComparison.Ordinal) &&
                   antiAirHelper.Contains("IsCollectionInvisible", StringComparison.Ordinal),
                "P1-1/R30 P1-3: InspectAntiAirPreview must route foreign territories to visible-only InspectForeignAntiAirPreview without hiddenEnemyArmy oracle.");

            // 2. FormationMenu behavioral tests: allied army / district in reach MUST NOT unlock infiltration sensors!
            var view = BuildBaseView(seat: 0, frame: 300);
            var sel = FormationRoster.Select(view, false, 6001UL);
            Assert(sel != null, "Own army selection must succeed.");

            // Place a visible foreign major army of Empire 1 adjacent at tile 22 (dist 1 <= reach 5)
            view.Map.ExploredHexTiles.First(h => h.TileIndex == 22).VisibleArmyGuid = 9101UL;
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9101UL, OwnerEmpireIndex = 1, TileIndex = 22, Column = 2, Row = 1, IsInvisible = false
            });

            // Non-allied Empire 1 -> passes
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, DiplomaticState = "War"
            });
            Assert(FormationMenuChecks.HasVisibleForeignMajorArmyInReach(view, sel),
                "P1-1: Visible enemy major army in reach must pass HasVisibleForeignMajorArmyInReach.");
            Assert(FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(view, sel),
                "P1-1: Visible enemy major district in reach must pass HasVisibleForeignMajorDistrictInReach.");

            // Allied Empire 1 -> MUST FAIL CLOSED (blocks ally-in-reach stealth sensor!)
            view.Diplomacy.MajorRelations[0].DiplomaticState = "Alliance";
            Assert(!FormationMenuChecks.HasVisibleForeignMajorArmyInReach(view, sel),
                "P1-1: Visible ALLY army in reach must NOT unlock TrackArmy/DisorganizeArmy.");
            Assert(!FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(view, sel),
                "P1-1: Visible ALLY district in reach must NOT unlock district infiltrations.");

            foreach (string btnName in new[] { "TrackArmy", "DisorganizeArmy", "WatchCity", "ManipulateCity", "ExploitDistrict", "DisruptDistrict" })
            {
                var leakMenu = new FormationMenu
                {
                    Selection = sel, Frame = 300,
                    Buttons = new List<FormationButton>
                    {
                        new() { Name = btnName, Ready = true, FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>() }
                    }
                };
                Assert(!leakMenu.InView(view), $"P1-1: Non-withheld {btnName} with only an ALLY in reach must fail InView.");
                leakMenu.Buttons[0].Ready = null;
                leakMenu.Buttons[0].FailureFlags = null;
                Assert(leakMenu.InView(view), $"P1-1: Withheld {btnName} with only an ALLY in reach must pass InView.");
            }

            // Neutral state with StopAgentAction diplomatic ability -> also MUST FAIL CLOSED!
            view.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
            view.Diplomacy.MajorRelations[0].ViewerAccess = new EmbassyAccessDto { CurrentAbilities = "Trade, StopAgentAction" };
            Assert(!FormationMenuChecks.HasVisibleForeignMajorArmyInReach(view, sel) &&
                   !FormationMenuChecks.HasVisibleForeignMajorDistrictInReach(view, sel),
                "P1-1: Empire with StopAgentAction diplomatic ability must NOT unlock infiltration buttons.");

            // Visible-filtered target validity check when Targets list is populated
            view.Diplomacy.MajorRelations[0].ViewerAccess = null;
            view.Diplomacy.MajorRelations[0].DiplomaticState = "War";
            var failedTarget = new FormationTarget
            {
                Tile = 22, Entity = 9101UL,
                FailureFlags = new List<EngineFlags> { new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x1", Names = new[] { "NoTargetAround" } } }
            };
            var validTarget = new FormationTarget
            {
                Tile = 22, Entity = 9101UL,
                FailureFlags = new List<EngineFlags> { new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x0", Names = Array.Empty<string>() } }
            };
            Assert(!FormationMenuChecks.HasValidVisibleTarget(new List<FormationTarget> { failedTarget }) &&
                   FormationMenuChecks.HasValidVisibleTarget(new List<FormationTarget> { failedTarget, validTarget }),
                "P1-1: HasValidVisibleTarget must require at least one target with empty failure flags.");

            var badReadyMenu = new FormationMenu
            {
                Selection = sel, Frame = 300,
                Buttons = new List<FormationButton>
                {
                    new()
                    {
                        Name = "TrackArmy", Ready = true,
                        FailureFlags = new List<EngineFlags>(), OwnRestrictions = Array.Empty<string>(),
                        Targets = new List<FormationTarget> { failedTarget }
                    }
                }
            };
            Assert(!badReadyMenu.InView(view), "P1-1: Ready=true with zero valid visible targets must fail InView.");
            badReadyMenu.Buttons[0].Targets.Add(validTarget);
            Assert(badReadyMenu.InView(view), "P1-1: Ready=true with a valid visible target must pass InView.");

            // Bridge FormationMenus.cs static check
            Assert(formMenus.Contains("CheckHiddenForeignInfiltrationTargetsInReach(", StringComparison.Ordinal) &&
                   formMenus.Contains("CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army, viewer)", StringComparison.Ordinal) &&
                   formMenus.Contains("FormationMenuChecks.HasValidVisibleTarget(visibleTargets)", StringComparison.Ordinal),
                "P1-1: FormationMenus.cs must withhold infiltration buttons when hidden foreign targets are in reach and derive Ready strictly from visible-filtered targets.");
        });

        run("R29-7 (P1-2): Besieger/Defender participant sieges are visible in SiegeDataMerge and CombatPreviewChecks (VisibleSiege, InstantMode, VisibleBattle)", () =>
        {
            var view = BuildBaseView(seat: 2, frame: 300);
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleType = "Siege", BattleState = "Confirmation",
                AttackerEmpireIndex = 2, DefenderEmpireIndex = 1, CanHumanInstantResolve = true,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 2, BattleState = "Confirmation", RequireManualBattles = false }
            });
            // Legacy/fogged besieger siege with IsVisibleToViewer=false (reproducing t93_era3_siege E2)
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 8001UL, BattleGuid = 9001UL,
                BesiegerEmpireIndex = 2, DefenderEmpireIndex = 1,
                ViewerRole = "Besieger", SiegeState = "Assault",
                IsVisibleToViewer = false
            });
            // Unrelated third-party hidden siege with IsVisibleToViewer=false MUST remain hidden!
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 8002UL, BattleGuid = 9002UL,
                BesiegerEmpireIndex = 0, DefenderEmpireIndex = 1,
                ViewerRole = "ThirdPartyVisible", SiegeState = "Assault",
                IsVisibleToViewer = false
            });

            Assert(CombatPreviewChecks.VisibleSiege(view, 8001UL),
                "P1-2: Besieger participant siege must pass VisibleSiege even if IsVisibleToViewer was false.");
            Assert(CombatPreviewChecks.InstantMode(view, 9001UL) == "PlannedAssault",
                "P1-2: Besieger participant siege must resolve PlannedAssault in InstantMode.");
            Assert(CombatPreviewChecks.VisibleBattle(view, 9001UL),
                "P1-2: Besieger participant siege battle must pass VisibleBattle.");

            // Defender participant with IsVisibleToViewer=false also passes
            view.Military.ActiveSieges[0].BesiegerEmpireIndex = 1;
            view.Military.ActiveSieges[0].DefenderEmpireIndex = 2;
            view.Military.ActiveSieges[0].SiegeState = "Sortie";
            Assert(CombatPreviewChecks.VisibleSiege(view, 8001UL) &&
                   CombatPreviewChecks.InstantMode(view, 9001UL) == "PlannedSortie",
                "P1-2: Defender participant siege must pass VisibleSiege and resolve PlannedSortie.");

            // Non-participant hidden siege stays rejected
            Assert(!CombatPreviewChecks.VisibleSiege(view, 8002UL) &&
                   !CombatPreviewChecks.VisibleBattle(view, 9002UL),
                "P1-2: Non-participant siege with IsVisibleToViewer=false must stay rejected.");

            // CutForest SafeResponse accepts participant siege as RecipientSiegeGuid and rejects hidden third-party siege
            var cfReq = new NativeCombatQueryRequest
            {
                Viewer = 2, GameId = "r29-game", LoadId = "r29-load", Turn = 93,
                Kind = CombatPreviewChecks.CutForestKind, ArmyGuid = 6001UL
            };
            var cfResp = new NativeCombatQueryResponse
            {
                Selection = cfReq, SandboxFrame = 300, Succeeded = true,
                CutForest = new CutForestPreviewDto
                {
                    ArmyGuid = 6001UL,
                    Targets = new List<CutForestTargetPreviewDto>
                    {
                        new() { TileIndex = 21, CanCut = true, FailureFlags = "None", RecipientSiegeGuid = 8001UL }
                    }
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, cfReq, cfResp),
                "P1-2: CutForest referencing participant siege must pass SafeResponse.");
            cfResp.CutForest.Targets[0].RecipientSiegeGuid = 8002UL;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, cfReq, cfResp),
                "P1-2: CutForest referencing hidden third-party siege must fail SafeResponse.");

            // Bridge SiegeDataMerge check
            string root = FindRepoRoot();
            string siegeMerge = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs");
            Assert(siegeMerge.Contains("IsVisibleToViewer = participant || tileVisible,", StringComparison.Ordinal),
                "P1-2: SiegeDataMerge.cs must set IsVisibleToViewer = participant || tileVisible.");
        });

        run("R29-8 (P1-3): Pooled stale GrievanceDto/DemandDto TargetGainParamName emitted only for ForceCivic while preserving raw native GainParamName in PlayerObservation", () =>
        {
            string root = FindRepoRoot();
            string idCode = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "GrievanceIdentity.cs");
            string dipCode = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs");
            string batchCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "GrievanceBatchOrders.cs");

            Assert(idCode.Contains("WireGainParamName(string gainTypeName, string rawParamName)", StringComparison.Ordinal) &&
                   idCode.Contains("\"ForceCivic\"", StringComparison.Ordinal) &&
                   idCode.Contains("PlayerObservation.RememberGrievanceTerms(row,gainGuid,gainParam,gainName);", StringComparison.Ordinal) &&
                   idCode.Contains("row.TargetGainParamName=WireGainParamName(row.TargetGainType,row.TargetGainParamName);", StringComparison.Ordinal),
                "P1-3: GrievanceIdentity must emit TargetGainParamName only for ForceCivic while keeping raw native gainName in PlayerObservation.RememberGrievanceTerms.");

            Assert(dipCode.Contains("GrievanceIdentity.WireGainParamName(gainTypeName, rawGainParamName)", StringComparison.Ordinal) &&
                   dipCode.Contains("GrievanceIdentity.WireGainParamName(gainTypeName,", StringComparison.Ordinal) &&
                   dipCode.Contains("g.DemandGain.GainParam,rawGainParamName));", StringComparison.Ordinal),
                "P1-3: DiplomacyAndMinorExtractor must use WireGainParamName on wire GrievanceDto/DemandDto while passing raw native GainParamName to GrievanceIdentity.Bind.");

            // Direct runtime test on GrievanceIdentity.WireGainParamName + Bind + PlayerObservation!
            Assert(HumankindLLMBridge.GrievanceIdentity.WireGainParamName("ForceCivic", "Civics_Army02") == "Civics_Army02" &&
                   HumankindLLMBridge.GrievanceIdentity.WireGainParamName("Territory", "Civics_Army02") == string.Empty &&
                   HumankindLLMBridge.GrievanceIdentity.WireGainParamName("Money", "Civics_Army02") == string.Empty &&
                   HumankindLLMBridge.GrievanceIdentity.WireGainParamName("DiplomaticAction", "Civics_Army02") == string.Empty &&
                   HumankindLLMBridge.GrievanceIdentity.WireGainParamName("ForceReligion", "Civics_Army02") == string.Empty,
                "P1-3: GrievanceIdentity.WireGainParamName must emit param name ONLY for ForceCivic.");

            var obsView = BuildBaseView(seat: 0, frame: 300);
            GrievanceDto boundTerr = null!;
            var obs = HumankindLLMBridge.PlayerObservation.Capture(() =>
            {
                boundTerr = HumankindLLMBridge.GrievanceIdentity.Bind(
                    obsView,
                    new GrievanceDto
                    {
                        Index = 5, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1,
                        GrievanceType = "BorderFriction", TargetGainType = "Territory",
                        TargetTerritoryIndex = 2, TargetGainParamName = "Civics_Army02"
                    },
                    entity: 7001UL, gainGuid: 1234UL, gainParam: 0, gainName: "Civics_Army02");
                obsView.Diplomacy.Grievances.Add(boundTerr);
                return obsView;
            });
            Assert(boundTerr.TargetGainParamName == string.Empty &&
                   obs.MatchesGrievanceTerms(boundTerr, 1234UL, 0, "Civics_Army02") &&
                   !obs.MatchesGrievanceTerms(boundTerr, 1234UL, 0, string.Empty),
                "P1-3: GrievanceIdentity.Bind must clear stale Civics_Army02 from Territory wire DTO while preserving raw native GainParamName in PlayerObservation for GrievanceBatchOrders.");

            Assert(batchCode.Contains("observation.MatchesGrievanceTerms(captured,g.DemandGain.GainGuid,g.DemandGain.GainParam", StringComparison.Ordinal),
                "P1-3: GrievanceBatchOrders must continue matching raw pool structs verbatim via observation.MatchesGrievanceTerms.");

            // DiplomaticViewerRules.RelatedTerm parity between Territory and ForceCivic linked terms
            var gTerr = new GrievanceDto
            {
                Index = 1, LinkedDemandIndex = 0, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1,
                TurnCreated = 20, GrievanceType = "BorderFriction", TargetGainType = "Territory",
                TargetTerritoryIndex = 7, TargetGainParamName = string.Empty
            };
            var dTerr = new DemandDto
            {
                Index = 0, InitiatorEmpireIndex = 0, TargetEmpireIndex = 1, TurnCreated = 21,
                GrievanceCount = 1, GrievanceType = "BorderFriction", TargetGainType = "Territory",
                TargetTerritoryIndex = 7, TargetGainParamName = string.Empty
            };
            Assert(DiplomaticViewerRules.RelatedTerm(gTerr, dTerr, 25),
                "P1-3: Clean Territory grievance and demand with empty TargetGainParamName must match RelatedTerm.");

            var gCivic = new GrievanceDto
            {
                Index = 2, LinkedDemandIndex = 1, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1,
                TurnCreated = 20, GrievanceType = "DiscardedCivicsShakedown", TargetGainType = "ForceCivic",
                TargetTerritoryIndex = -1, TargetGainParamName = "Civics_Army02"
            };
            var dCivic = new DemandDto
            {
                Index = 1, InitiatorEmpireIndex = 0, TargetEmpireIndex = 1, TurnCreated = 21,
                GrievanceCount = 1, GrievanceType = "DiscardedCivicsShakedown", TargetGainType = "ForceCivic",
                TargetTerritoryIndex = -1, TargetGainParamName = "Civics_Army02"
            };
            Assert(DiplomaticViewerRules.RelatedTerm(gCivic, dCivic, 25),
                "P1-3: ForceCivic grievance and demand preserving TargetGainParamName must match RelatedTerm.");
        });

        run("R29-9 (P1-4): Concurrency hardening (PlayerBattle sync-thread routing, CityRead.Locked in TacticalOrders/PlayerBattleOrders, ransack_tile bounds+explored, volatile BattleRoundReader)", () =>
        {
            string root = FindRepoRoot();
            string syncCode = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs");
            string lateCode = ReadCode(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.LateUpdate.cs");
            string tacCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "TacticalOrders.cs");
            string pbCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs");
            string milCode = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrders.cs");
            string roundCode = ReadCode(root, "src", "HumankindLLMBridge", "BattleRoundReader.cs");

            int pbStart = syncCode.IndexOf("internal static PlayerObservation PlayerBattle(", StringComparison.Ordinal);
            int pbEnd = syncCode.IndexOf("public static EmpireCompleteHumanView GetEmpireHumanView(", pbStart, StringComparison.Ordinal);
            Assert(pbStart > 0 && pbEnd > pbStart, "PlayerBattle bounds not found.");
            string pbBody = syncCode.Substring(pbStart, pbEnd - pbStart);
            Assert(pbBody.Contains("return ExecutePlayerBattleCapture(scope, CaptureUnderApiMutex);", StringComparison.Ordinal),
                "P1-4: SnapshotSyncHook.PlayerBattle must delegate to ExecutePlayerBattleCapture.");

            int execStart = lateCode.IndexOf("private static PlayerObservation ExecutePlayerBattleCapture(", StringComparison.Ordinal);
            int execEnd = lateCode.IndexOf("private static void AbortPendingSyncWork()", execStart, StringComparison.Ordinal);
            Assert(execStart > 0 && execEnd > execStart, "ExecutePlayerBattleCapture bounds not found.");
            string execBody = lateCode.Substring(execStart, execEnd - execStart);
            Assert(execBody.Contains("TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   execBody.Contains("_inOffSyncFallbackCapture = true;", StringComparison.Ordinal) &&
                   execBody.Contains("Monitor.TryEnter(mutex, FallbackMutexTimeoutMs, ref taken);", StringComparison.Ordinal),
                "P1-4: ExecutePlayerBattleCapture must route through TryExecuteOnSandboxSyncThread with bounded off-sync fallback.");

            Assert(tacCode.Contains("CityRead.Locked(() => BattleSelectionCurrent(q, out var idNow, dispatchTiles, selected) && idNow == privateTarget)", StringComparison.Ordinal),
                "P1-4: TacticalOrders PostAndWaitOrder stillCurrent must wrap BattleSelectionCurrent in CityRead.Locked.");

            Assert(pbCode.Contains("stillCurrent: () => CityRead.Locked(Current)", StringComparison.Ordinal) &&
                   pbCode.Contains("MainThreadWork.TryRun(() => CityRead.Locked(() =>", StringComparison.Ordinal),
                "P1-4: PlayerBattleOrders must wrap both Send stillCurrent and assault/sortie Current() block in CityRead.Locked.");

            int rkStart = milCode.IndexOf("case \"ransack_tile\":", StringComparison.Ordinal);
            int rkEnd = milCode.IndexOf("case \"split_army\":", rkStart, StringComparison.Ordinal);
            Assert(rkStart > 0 && rkEnd > rkStart, "ransack_tile bounds not found.");
            string rkBody = milCode.Substring(rkStart, rkEnd - rkStart);
            Assert(Regex.Matches(rkBody, @"gameSnap\.VisibilityMap\s*!=\s*null\s*&&\s*tileIdx\s*<\s*gameSnap\.VisibilityMap\.Length").Count >= 2 &&
                   Regex.Matches(rkBody, @"gameSnap\.ExplorationMap\s*!=\s*null\s*&&\s*tileIdx\s*<\s*gameSnap\.ExplorationMap\.Length").Count >= 2 &&
                   Regex.Matches(rkBody, @"gameSnap\.IsPositionExploredFor\(tileIdx,\s*empireIndex\)").Count >= 2 &&
                   Regex.Matches(rkBody, @"gameSnap\.IsPositionVisibleFor\(tileIdx,\s*empireIndex\)").Count >= 2,
                "P1-4: ransack_tile must guard tileIdx bounds, ExplorationMap, VisibilityMap, IsPositionExploredFor, and IsPositionVisibleFor both up front and in stillCurrent.");

            Assert(roundCode.Contains("private static volatile bool _initDone;", StringComparison.Ordinal) &&
                   roundCode.Contains("private static volatile bool _initFailed;", StringComparison.Ordinal),
                "P1-4: BattleRoundReader._initDone and _initFailed must be volatile.");
        });

        run("R29-10 (P2-1 & P2-2): Tactical LandSpeed/NavalSpeed on own BattleViewerUnitTurnDto and suspended trade delivery guard in ReadExchangeRoutes", () =>
        {
            // 1. Contract defaults & JSON round-trip
            var empty = new BattleViewerUnitTurnDto();
            Assert(empty.LandSpeed == null && empty.NavalSpeed == null,
                "P2-1: BattleViewerUnitTurnDto.LandSpeed and NavalSpeed must default to null.");

            var populated = new BattleViewerUnitTurnDto { LandSpeed = 4, NavalSpeed = 0, MovementRatio = 0.75f };
            string json = JsonSerializer.Serialize(populated);
            var roundTripped = JsonSerializer.Deserialize<BattleViewerUnitTurnDto>(json);
            Assert(roundTripped != null && roundTripped.LandSpeed == 4 && roundTripped.NavalSpeed == 0,
                "P2-1: LandSpeed and NavalSpeed must round-trip cleanly (including 0).");

            // 2. Bridge extraction & reflection field list checks
            string root = FindRepoRoot();
            string turnFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "BattleTurnFacts.cs");
            string reportFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "BattleReportFacts.cs");
            string tradeNet = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "ViewerTradeNetwork.cs");

            Assert(reportFacts.Contains("\"LandSpeed\", \"NavalSpeed\"", StringComparison.Ordinal) &&
                   turnFacts.Contains("LandSpeed = ReadRaw(info, U(\"LandSpeed\"))", StringComparison.Ordinal) &&
                   turnFacts.Contains("NavalSpeed = ReadRaw(info, U(\"NavalSpeed\"))", StringComparison.Ordinal),
                "P2-1: BattleReportFacts.UnitInfoFieldNames and BattleTurnFacts.ReadViewerUnitTurn must bind LandSpeed and NavalSpeed.");

            // 3. Suspended/Destroyed/None trade guard in BOTH TryReadViewerExchangeDelivery and ReadExchangeRoutes
            int guardCalls = Regex.Matches(tradeNet, @"SanitizeDeliveredAccessForRoadStatus\(").Count;
            Assert(guardCalls >= 3 &&
                   tradeNet.Contains("string.Equals(roadStatus, \"Suspended\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   tradeNet.Contains("string.Equals(roadStatus, \"Destroyed\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   tradeNet.Contains("string.Equals(roadStatus, \"None\", StringComparison.Ordinal)", StringComparison.Ordinal),
                $"P2-2: ViewerTradeNetwork.cs must guard Suspended/Destroyed/None delivered access in both TryReadViewerExchangeDelivery and ReadExchangeRoutes (found {guardCalls} occurrences).");
        });

        run("R29-11 (Hygiene): Strict C# 7.3, line caps, zero LocalEmpire / EffectMapper / sk- secrets & PlayerScope isolation across all R29 Track 1 files", () =>
        {
            string root = FindRepoRoot();
            var checkedFiles = new (string Rel, int Cap, bool StrictCs73, bool PlayerScopePure)[]
            {
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs", 960, true, true),
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.cs", 960, true, true),
                ("src/PlayerScope/BridgeGuard/FormationMenu.cs", 960, false, true),
                ("src/HumankindLLMBridge/SandboxAccess.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/LiveSurrender.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/SettlementLegalityFacts.cs", 960, true, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 959, true, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.AntiAir.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/FormationMenus.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/GrievanceIdentity.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 968, true, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 945, true, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/TacticalOrders.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs", 960, true, false),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs", 960, true, false),
                ("src/HumankindLLMBridge/BattleRoundReader.cs", 960, true, false),
                ("src/HumankindArena.Contracts/BattleReportModels.cs", 970, true, true),
                ("src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs", 960, true, false)
            };

            string testSelfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests",
                "Round29BridgeFoWStealthConcurrencyAndParity20Tests.cs");
            Assert(File.Exists(testSelfPath), "R29 test file missing.");
            string testSelfRaw = File.ReadAllText(testSelfPath);
            int testSelfLines = File.ReadAllLines(testSelfPath).Length;
            Assert(testSelfLines <= 960, $"Round29BridgeFoWStealthConcurrencyAndParity20Tests.cs has {testSelfLines} lines (cap 960).");
            Assert(!Regex.IsMatch(testSelfRaw, @"sk-[A-Za-z0-9]{10,}"),
                "Round29BridgeFoWStealthConcurrencyAndParity20Tests.cs must not contain sk- secrets.");

            foreach (var (rel, cap, strictCs73, playerScopePure) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R29 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= cap, $"{rel} has {lines} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain sk- secrets.");

                if (strictCs73)
                {
                    Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"Strict C# 7.3 violation in {rel}.");
                }

                if (playerScopePure)
                {
                    Assert(!code.Contains("Amplitude.", StringComparison.Ordinal) &&
                           !code.Contains("HarmonyLib", StringComparison.Ordinal) &&
                           !code.Contains("UnityEngine", StringComparison.Ordinal),
                        $"Pure Contracts/PlayerScope file {rel} must not reference Amplitude/Harmony/Unity.");
                }
            }
        });
    }
}
