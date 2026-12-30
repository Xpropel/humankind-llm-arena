using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 Minor / Mercenary &amp; Naval / Embark / Coastal regression and IL-parity tests:
/// - SR15 IL L196-780: MinorQuotes off-sync primitive re-resolution, PatronageQuote/TreatyQuote sync guards,
///   NoCity/NotVisible/Defender/InDecline/Crisis/Money/Charter refusal diagnostics.
/// - MercenaryInfoDto (7 serialized fields), MercenaryScope sentinel/turn bounds,
///   MapAndSettlementLiveDataHelpers frame-tear &amp; PublicTimer duration normalization.
/// - SR13 IL L2175-2662: BattleUnit.IsEmbarked() Gunship exemption, NavalSpeed/LandSpeed int.MaxValue guard,
///   foreign LostAtSea* + MercenaryDurationInTurns masking, and distinct coastline/embark/seafaring diagnostics.
/// </summary>
public static class SR18MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-MN-1: MercenaryInfoDto 7 serialized fields and MercenaryScope sentinel/turn bounds", () =>
        {
            var serializedProps = typeof(MercenaryInfoDto).GetProperties()
                .Where(p => !Attribute.IsDefined(p, typeof(IgnoreDataMemberAttribute)))
                .Select(p => p.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var expected = new[]
            {
                nameof(MercenaryInfoDto.ArmyGuid),
                nameof(MercenaryInfoDto.BattleThirdPartyReinforcement),
                nameof(MercenaryInfoDto.LenderEmpireIndex),
                nameof(MercenaryInfoDto.NumberOfTurnRemaining),
                nameof(MercenaryInfoDto.OriginalLenderEmpireIndex),
                nameof(MercenaryInfoDto.RenterEmpireIndex),
                nameof(MercenaryInfoDto.TurnWhenRentingStarted)
            };
            Assert(serializedProps.SequenceEqual(expected, StringComparer.Ordinal),
                $"MercenaryInfoDto serialized schema drift: [{string.Join(", ", serializedProps)}]");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 17, BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new() { EmpireIndex = 0, IsSelf = true },
                        new() { EmpireIndex = 1 }
                    }
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    KnownMinorFactions = new List<MinorFactionRelationDto> { new() { MinorEmpireIndex = 5 } }
                },
                Economy = new EconomyAndResourcesState
                {
                    MercenaryInfos = new List<MercenaryInfoDto>
                    {
                        new()
                        {
                            ArmyGuid = 9101UL, RenterEmpireIndex = -1, LenderEmpireIndex = -1, OriginalLenderEmpireIndex = 0,
                            NumberOfTurnRemaining = 0, TurnWhenRentingStarted = 17, BattleThirdPartyReinforcement = true
                        }
                    }
                }
            };
            Assert(MercenaryScope.Valid(view), "Re-lent contract with OriginalLender=YOU and masked counterparties must be valid.");

            var row = view.Economy.MercenaryInfos[0];
            row.TurnWhenRentingStarted = int.MaxValue;
            Assert(!MercenaryScope.Valid(view), "int.MaxValue TurnWhenRentingStarted must fail MercenaryScope.Valid.");
            row.TurnWhenRentingStarted = 17;
            view.Meta.Turn = -1;
            Assert(!MercenaryScope.Valid(view), "Negative Meta.Turn must fail MercenaryScope.Valid.");
            view.Meta.Turn = 17;
            row.NumberOfTurnRemaining = int.MaxValue;
            Assert(!MercenaryScope.Valid(view), "int.MaxValue NumberOfTurnRemaining must fail MercenaryScope.Valid.");
            row.NumberOfTurnRemaining = 4;
            row.PoolAllocationIndex = 2;
            Assert(!MercenaryScope.Valid(view), "Non-sentinel PoolAllocationIndex must fail MercenaryScope.Valid.");
            row.PoolAllocationIndex = -1;

            var rendered = V065FollowupRenderFacts.BuildMercenaryLines(view.Economy, 0);
            Assert(rendered.Count == 1 &&
                   rendered[0].Contains("armyId=`9101`", StringComparison.Ordinal) &&
                   rendered[0].Contains("Renter=unknown", StringComparison.Ordinal) &&
                   rendered[0].Contains("Lender=unknown", StringComparison.Ordinal) &&
                   rendered[0].Contains("OriginalLender=YOU", StringComparison.Ordinal) &&
                   rendered[0].Contains("Remaining=4t", StringComparison.Ordinal) &&
                   rendered[0].Contains("Started=T17", StringComparison.Ordinal) &&
                   rendered[0].Contains("ThirdPartyJoin=True", StringComparison.Ordinal) &&
                   !rendered[0].Contains("-1", StringComparison.Ordinal),
                $"BuildMercenaryLines unexpected output: {string.Join(" | ", rendered)}");
        });

        run("SR18-MN-2: MapAndSettlementLiveDataHelpers mercenary section guards frame tears, zero-GUID dups, and int.MaxValue duration", () =>
        {
            string root = FindRepoRoot();
            string helpers = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");
            int start = helpers.IndexOf("private static void ExtractViewerMercenaryFacts(", StringComparison.Ordinal);
            int end = helpers.IndexOf("private static readonly Type CultureSandbox", StringComparison.Ordinal);
            Assert(start > 0 && end > start, "ExtractViewerMercenaryFacts bounds not found.");
            string body = helpers.Substring(start, end - start);

            Assert(body.Contains("armyFrameBefore = hasL1ArmyPool ? l1ArmyPool.Frame : -1;", StringComparison.Ordinal) &&
                   body.Contains("mercFrameBefore = hasL1MercPool ? l1MercPool.Frame : -1;", StringComparison.Ordinal) &&
                   body.Contains("if (frameTorn)", StringComparison.Ordinal) &&
                   body.Contains("pendingContracts", StringComparison.Ordinal) &&
                   body.Contains("pendingDurationByArmy", StringComparison.Ordinal),
                "ExtractViewerMercenaryFacts must stage mercenary rows and reject torn L1 PoolAllocator frames.");
            Assert(body.Contains("(ulong)row.ArmyGUID!=0UL && !contracts.Add(row.ArmyGUID)", StringComparison.Ordinal),
                "Duplicate-contract pre-pass must skip zero ArmyGUID entries.");
            Assert(body.Contains("PublicTimer(ownInfo.MercenaryDurationInTurns)", StringComparison.Ordinal) &&
                   !body.Contains("armyDto.MercenaryDurationInTurns = ownInfo.MercenaryDurationInTurns;", StringComparison.Ordinal),
                "MercenaryDurationInTurns must pass through PublicTimer so int.MaxValue/<0 sentinels never leak.");
            Assert(body.Contains("NumberOfTurnRemaining = PublicTimer(merc.NumberOfTurnRemaining)", StringComparison.Ordinal) &&
                   body.Contains("TurnWhenRentingStarted = PublicTimer(merc.TurnWhenRentingStarted)", StringComparison.Ordinal) &&
                   body.Contains("BattleThirdPartyReinforcement = merc.BattleThirdPartyReinforcement", StringComparison.Ordinal),
                "ExtractViewerMercenaryFacts must normalize timers and preserve BattleThirdPartyReinforcement.");
            Assert(V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = -1 }) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = 0 }) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = 6 }) == ", MercenaryContract=`6`t",
                "FormatArmyMercenaryTag must suppress -1/0 and format positive durations.");
        });

        run("SR18-MN-3: MinorQuotes off-sync primitive re-resolution and minor/rent refusal diagnostics fail closed", () =>
        {
            string root = FindRepoRoot();
            string quotes = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MinorQuotes.cs");
            int treatyIdx = quotes.IndexOf("internal static bool TreatyQuote(object patron,object partner,MinorTreaty treaty,out string flags,out decimal? price,\n", StringComparison.Ordinal);
            int patronIdx = quotes.IndexOf("internal static bool PatronageQuote(", StringComparison.Ordinal);
            Assert(treatyIdx > 0 && patronIdx > treatyIdx, "MinorQuotes.TreatyQuote/PatronageQuote bounds not found.");
            string treatyBody = quotes.Substring(treatyIdx, patronIdx - treatyIdx);
            Assert(treatyBody.Contains("if (patronIdx < 0 || partnerIdx < 0)", StringComparison.Ordinal) &&
                   treatyBody.Contains("TryContact(patronIdx, partnerIdx, out freshPatron, out freshPartner)", StringComparison.Ordinal) &&
                   treatyBody.Contains("EvalTreatyQuoteOnSyncThread(freshPatron, freshPartner, patronIdx, partnerIdx, treaty,", StringComparison.Ordinal),
                "TreatyQuote off-sync cache-miss path must validate IDs and re-resolve entities via TryContact on the sync thread.");

            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 17, IsAlive = true
                },
                EraAndCulture = new EraAndCultureState { CurrentEraIndex = 1 },
                Economy = new EconomyAndResourcesState { MoneyStock = 50f, MoneyStockExact = 50m, InfluenceStock = 20f, InfluenceStockExact = 20m }
            };
            var noCity = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5, LiveTreatyQuotes = true, EnactedTreatiesKnown = true,
                PatronizeFailures = "NoCity",
                EnactTreatyFailures = new List<string> { "OpenContact=NoCity", "Assimilate=NoCity" },
                EnactTreatyCostsExact = new List<decimal?> { 40m, 400m }
            };
            Assert(!ActionAvailabilityEvaluator.CanInteractWithMinorNow(view, noCity),
                "NoCity minor must fail closed in CanInteractWithMinorNow.");

            var blockedMerc = new RentableMercenaryArmyDto
            {
                ArmyGuid = 777UL, CanRentNow = false, RentCostExact = 150m,
                RentFailureFlags = "IsDefenderArmy, MinorEmpireInDecline, MinorCrisisFromSourceEmpire"
            };
            string mercStatus = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, noCity, blockedMerc);
            Assert(mercStatus.Contains("LOCKED", StringComparison.Ordinal) &&
                   mercStatus.Contains("MercenaryCharter", StringComparison.Ordinal) &&
                   mercStatus.Contains("NotEnoughMoney", StringComparison.Ordinal) &&
                   mercStatus.Contains("IsDefenderArmy", StringComparison.Ordinal) &&
                   mercStatus.Contains("MinorEmpireInDecline", StringComparison.Ordinal) &&
                   mercStatus.Contains("MinorCrisisFromSourceEmpire", StringComparison.Ordinal),
                $"Mercenary refusal diagnostics missing decisive blockers: {mercStatus}");

            var unknownMerc = new RentableMercenaryArmyDto { ArmyGuid = 778UL, CanRentNow = null, LiveRentQuote = null };
            Assert(EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, noCity, unknownMerc) == "Current rental eligibility unknown",
                "Unknown rental eligibility must stay fail-closed.");
        });

        run("SR18-MN-4: BattleTurnFacts naval/embark Gunship exemption, int.MaxValue speed guard, and foreign LostAtSea masking", () =>
        {
            string root = FindRepoRoot();
            string battleFacts = ReadRepo(root, "src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs");
            Assert(battleFacts.Contains("FindMethod(_battleUnitType, \"IsEmbarked\", 0)", StringComparison.Ordinal) &&
                   battleFacts.Contains("row.IsUndeployed || row.TileIndex < 0", StringComparison.Ordinal) &&
                   battleFacts.Contains("_miBattleUnitIsEmbarked.Invoke(battleUnit, null) as bool?", StringComparison.Ordinal),
                "BattleTurnFacts must delegate IsEmbarked to native BattleUnit.IsEmbarked() (inherits GunshipClassName exemption).");
            Assert(battleFacts.Contains("LandSpeed = ReadRaw(info, U(\"LandSpeed\")) is int landSpeed && landSpeed >= 0 && landSpeed < int.MaxValue", StringComparison.Ordinal) &&
                   battleFacts.Contains("NavalSpeed = ReadRaw(info, U(\"NavalSpeed\")) is int navalSpeed && navalSpeed >= 0 && navalSpeed < int.MaxValue", StringComparison.Ordinal),
                "BattleTurnFacts must guard LandSpeed and NavalSpeed against int.MaxValue sentinels.");

            Assert(BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(0) == true &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(1) == false &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(2) == false &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(3) == false &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(-1) == null &&
                   BattleTacticalExplainability.DeriveIsLandUnitFromSpawnType(4) == null,
                "DeriveIsLandUnitFromSpawnType must map Land=0->true, Maritime/Air/Missile->false, sentinels->null.");

            string desens = ReadRepo(root, "src/HumankindLLMBridge/ForeignArmyDesensitizer.cs");
            string boundary = ReadRepo(root, "src/HumankindArena.Orchestrator/PlayerViewBoundary.cs");
            foreach (string field in new[] { "LostAtSeaDamageRatio", "IsLostAtSeaFatal", "TurnsBeforeDyingInDeepWater", "IsLostAtSea", "MercenaryDurationInTurns" })
            {
                Assert(desens.Contains($"army.{field} = null;", StringComparison.Ordinal) &&
                       boundary.Contains($"a.{field}!=null", StringComparison.Ordinal),
                    $"Foreign masking missing for {field}.");
            }
        });

        run("SR18-MN-5: TacticalRules.ExplainRestriction gives distinct native coastline/embark/seafaring guidance", () =>
        {
            var view = BuildMinimalNavalBattleView(seat: 1, foe: 2, frame: 500);
            var q = TacticalRules.Select(view, 99UL, 88UL, 2, "inspect");
            Assert(q != null, "Expected valid inspect request for visible enemy target.");

            string Explain(string flag, string hex) => TacticalRules.ExplainRestriction(view, q!, new BattleCellResult
            {
                Succeeded = false, Selection = q, SandboxFrame = 501, Action = "",
                Path = new List<int>(), Reachable = new List<int>(),
                ActorRestriction = flag,
                ActionFailureMask = new EngineFlags { EnumType = "BattleAttackFailureFlags", MaskHex = hex, Names = new[] { flag } }
            });

            string seaLand = Explain("SeaLandIncompatible", "0x100");
            string landSea = Explain("LandSeaIncompatible", "0x80");
            string landSeafaring = Explain("LandSeafaringIncompatible", "0x200");

            Assert(seaLand.Contains("disembark", StringComparison.OrdinalIgnoreCase) &&
                   landSea.Contains("embark onto coastal water", StringComparison.OrdinalIgnoreCase) &&
                   landSeafaring.Contains("seafaring/embark capability", StringComparison.OrdinalIgnoreCase),
                $"Expected distinct coastline/tech guidance:\n  SeaLand={seaLand}\n  LandSea={landSea}\n  LandSeafaring={landSeafaring}");
            Assert(seaLand != landSea && seaLand != landSeafaring && landSea != landSeafaring,
                "All three naval/land incompatibility explanations must be distinct.");
            Assert(!seaLand.Contains("do not support this attack", StringComparison.OrdinalIgnoreCase) &&
                   !seaLand.StartsWith(" ", StringComparison.Ordinal),
                $"Unexpected opaque or leading-space message: '{seaLand}'");
            string legacy = TacticalRules.ExplainRestriction(view, q!, new BattleCellResult
            {
                Succeeded = false, Selection = q, SandboxFrame = 501, Action = "",
                Path = new List<int>(), Reachable = new List<int>(), ActorRestriction = "LandSeafaringIncompatible"
            });
            Assert(legacy.Contains("seafaring/embark", StringComparison.OrdinalIgnoreCase) &&
                   !legacy.Contains("do not support this attack", StringComparison.OrdinalIgnoreCase),
                $"Legacy ActorRestriction path lost seafaring explanation: '{legacy}'");
        });

        run("SR18-MN-6: Owned SR-18 files obey pure LF, zero BOM, line caps, balanced braces, and no GetValueOrDefault", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/Extractors/MinorQuotes.cs", 960),
                ("src/PlayerScope/BridgeGuard/MercenaryScope.cs", 1000),
                ("src/PlayerScope/PlayerRules/TacticalRules.cs", 1000),
                ("src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs", 1000),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR18MinorNavalTests.cs", 1000)
            };
            foreach (var f in files)
            {
                string full = Path.Combine(root, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), f.Rel + " has UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), f.Rel + " contains CR.");
                string text = Encoding.UTF8.GetString(bytes);
                int lines = CountLines(text);
                Assert(lines > 0 && lines <= f.MaxLines, $"{f.Rel} has {lines} lines (cap {f.MaxLines}).");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, f.Rel + " has unbalanced braces.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), f.Rel + " uses nullable .GetValueOrDefault().");
            }
        });
    }

    private static EmpireCompleteHumanView BuildMinimalNavalBattleView(int seat, int foe, int frame)
    {
        var tiles = new List<HexTileCompleteState>();
        for (int t = 0; t < 4; t++)
            tiles.Add(new HexTileCompleteState { TileIndex = t, Column = t, Row = 0, VisibilityState = "LiveVisible" });
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr18-mn", LoadId = "sr18-l",
                EmpireIndex = seat, NumberOfMajorEmpires = 4, Turn = 17, SandboxFrame = frame,
                WorldWidth = 12, WorldHeight = 12, IsAlive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredHexTiles = tiles },
            Military = new()
            {
                ActiveBattles = new List<BattleCompleteState>
                {
                    new()
                    {
                        BattleGuid = 99UL, BattleState = BattlePhase.StateContenderRound, IsAmbush = false,
                        CurrentRound = 1, MaximumRoundCount = 3,
                        AttackerEmpireIndex = seat, DefenderEmpireIndex = foe, EmpirePlayingIndex = seat,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = seat, PlayerControlEnabled = true, BattleState = BattlePhase.StateContenderRound,
                            ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true,
                            ForceAIControl = false, CurrentTurn = 0,
                            VisibleArenaTiles = new List<int> { 0, 1, 2, 3 },
                            ViewerDeploymentTiles = new List<int>()
                        },
                        Report = new BattleReportDto
                        {
                            Available = true, RoundCount = 1, SimulationBattleState = BattlePhase.StateContenderRound,
                            AttackerEmpireIndex = seat, DefenderEmpireIndex = foe,
                            Units = new List<BattleReportUnitDto>
                            {
                                new()
                                {
                                    EmpireIndex = seat, UnitGuid = 1088UL, BattleUnitGuid = 88UL, TileIndex = 0, Column = 0, Row = 0,
                                    BattleUnitState = "Deployed", IsVisibleToViewer = true, CanMove = true, CanAttack = true,
                                    DefinitionName = "Unit_Warrior",
                                    ViewerTurn = new BattleViewerUnitTurnDto { IsDeployedAndIdle = true, IsTurnFinished = false }
                                },
                                new()
                                {
                                    EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0,
                                    BattleUnitState = "Deployed", IsVisibleToViewer = true,
                                    DefinitionName = "Unit_Archer", VisibleGroupRole = "Defender"
                                }
                            }
                        },
                        BattleUnits = new List<BattleUnitDto>
                        {
                            new() { OwnBattleUnitGuid = 88UL, EmpireIndex = seat, TileIndex = 0, Column = 0, Row = 0, State = "Deployed", IsVisibleToViewer = true },
                            new() { EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0, State = "Deployed", IsVisibleToViewer = true }
                        }
                    }
                }
            }
        };
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
            throw new InvalidOperationException("SR18-MinorNaval assertion failed: " + message);
    }
}
