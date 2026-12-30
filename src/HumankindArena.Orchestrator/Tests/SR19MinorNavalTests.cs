using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 Mercenary lifecycle &amp; render alignment tests cross-checked against
/// <c>SR18_merc_rent_dogfight_aa_interception.il.txt</c> (<c>S2_MERC_RENT_LIFECYCLE</c>):
/// - <c>FillRentArmyFailures</c> bits (<c>536870912</c> IsDefenderArmy, <c>268435456</c> MinorCrisisFromSourceEmpire,
///   <c>33554432</c> MinorEmpireInDecline, <c>1</c> ActionLocked, <c>262144</c> TargetNotVisible, <c>8</c> NotEnoughMoney,
///   <c>1024</c> IsRented / <c>64</c> ArmyLocked / <c>4096</c> SameEmpire / <c>16777216</c> TargetOwnerNotMinorEmpire).
/// - <c>NewTurnBeginPass_UpdateMercenaries</c> (<c>!army.get_IsLocked()</c>): locked rented armies remain past nominal expiry.
/// - <c>LendArmyForThirdPartyBattleReinforcement</c>: fresh &amp; re-lent third-party reinforcement contracts.
/// - <c>V065FollowupRenderFacts.FormatArmyMercenaryTag</c> suppresses <c>int.MaxValue</c> sentinel (aligned with <c>BuildMercenaryLines</c>).
/// </summary>
public static class SR19MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-MN-1: FormatArmyMercenaryTag aligns int.MaxValue suppression with BuildMercenaryLines", () =>
        {
            Assert(V065FollowupRenderFacts.FormatArmyMercenaryTag(null) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = null }) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = -1 }) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = 0 }) == string.Empty &&
                   V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = int.MaxValue }) == string.Empty,
                "FormatArmyMercenaryTag must suppress null, negative, zero, and int.MaxValue sentinels.");
            Assert(V065FollowupRenderFacts.FormatArmyMercenaryTag(new ArmyCompleteState { MercenaryDurationInTurns = 10 }) == ", MercenaryContract=`10`t",
                "FormatArmyMercenaryTag must format finite positive durations.");

            var eco = new EconomyAndResourcesState
            {
                MercenaryInfos = new List<MercenaryInfoDto>
                {
                    new()
                    {
                        ArmyGuid = 9201UL, RenterEmpireIndex = 0, LenderEmpireIndex = 5,
                        NumberOfTurnRemaining = int.MaxValue, TurnWhenRentingStarted = int.MaxValue,
                        BattleThirdPartyReinforcement = false
                    }
                }
            };
            var lines = V065FollowupRenderFacts.BuildMercenaryLines(eco, 0);
            Assert(lines.Count == 1 &&
                   !lines[0].Contains("2147483647", StringComparison.Ordinal) &&
                   !lines[0].Contains("Remaining=", StringComparison.Ordinal) &&
                   !lines[0].Contains("Started=", StringComparison.Ordinal) &&
                   lines[0].Contains("ThirdPartyJoin=False", StringComparison.Ordinal),
                $"BuildMercenaryLines leaked int.MaxValue timer: {string.Join(" | ", lines)}");
        });

        run("SR19-MN-2: MercenaryScope matches SR18 NewTurnBeginPass_UpdateMercenaries locked expiry & third-party lending", () =>
        {
            // SR18 IL L3256-3270: ReturnMercenaryToOwner runs only when NumberOfTurnRemaining <= 0 && !army.get_IsLocked().
            Assert(MercenaryScope.InForce(remaining: 0, slot: 7, armyContract: 7, locked: true) &&
                   !MercenaryScope.InForce(remaining: 0, slot: 7, armyContract: 7, locked: false) &&
                   !MercenaryScope.InForce(remaining: -1, slot: 7, armyContract: 7, locked: false) &&
                   MercenaryScope.InForce(remaining: 1, slot: 7, armyContract: 7, locked: false) &&
                   !MercenaryScope.InForce(remaining: 0, slot: 7, armyContract: 8, locked: true) &&
                   !MercenaryScope.InForce(remaining: 0, slot: 7, armyContract: null, locked: true),
                "MercenaryScope.InForce drifted from native locked-expiry semantics.");

            // SR18 IL L3076-3199: fresh third-party loan sets OriginalLender=-1, Remaining=1, BattleThirdPartyReinforcement=true.
            var freshLoanView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 42,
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
                            ArmyGuid = 9202UL, RenterEmpireIndex = 0, LenderEmpireIndex = 1, OriginalLenderEmpireIndex = -1,
                            NumberOfTurnRemaining = 1, TurnWhenRentingStarted = 42, BattleThirdPartyReinforcement = true
                        }
                    }
                }
            };
            Assert(MercenaryScope.Valid(freshLoanView), "Fresh third-party reinforcement loan must pass MercenaryScope.Valid.");

            // Re-lent loan (OriginalLender=5, Lender=1, Renter=0) stays visible to all three parties.
            var relend = freshLoanView.Economy.MercenaryInfos[0];
            relend.OriginalLenderEmpireIndex = 5;
            Assert(MercenaryScope.Valid(freshLoanView) &&
                   MercenaryScope.Party(relend, 0) &&
                   MercenaryScope.Party(relend, 1) &&
                   MercenaryScope.Party(relend, 5) &&
                   !MercenaryScope.Party(relend, 2),
                "Re-lent third-party contract must scope strictly to renter, lender, and original lender.");

            // Expired locked contract (Remaining=0) with live battle lock stays renderable without -1 leaks.
            relend.NumberOfTurnRemaining = 0;
            var lockedLines = V065FollowupRenderFacts.BuildMercenaryLines(freshLoanView.Economy, 0);
            Assert(MercenaryScope.Valid(freshLoanView) &&
                   lockedLines.Count == 1 &&
                   lockedLines[0].Contains("Remaining=0t", StringComparison.Ordinal) &&
                   lockedLines[0].Contains("OriginalLender=E5", StringComparison.Ordinal) &&
                   lockedLines[0].Contains("ThirdPartyJoin=True", StringComparison.Ordinal),
                $"Locked expiry contract failed render: {string.Join(" | ", lockedLines)}");
        });

        run("SR19-MN-3: RentableMercenaryArmyDto honors SR18 FillRentArmyFailures refusal bits & live-quote gating", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 42, IsAlive = true
                },
                Economy = new EconomyAndResourcesState { MoneyStock = 100f, MoneyStockExact = 100m }
            };
            var minor = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                CurrentPermission = "AllowInvestment" // missing RentArmy (bit 2 -> ActionLocked=1)
            };

            // Legacy / null LiveRentQuote surfaces decisive native FillRentArmyFailures blockers (536870912, 268435456, 33554432, 1, 262144, 8).
            var blocked = new RentableMercenaryArmyDto
            {
                ArmyGuid = 9301UL, CanRentNow = false, LiveRentQuote = null, RentCostExact = 250m,
                RentFailureFlags = "ActionLocked, NotEnoughMoney, TargetNotVisible, MinorEmpireInDecline, MinorCrisisFromSourceEmpire, IsDefenderArmy"
            };
            string status = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, blocked);
            Assert(status.Contains("MercenaryCharter", StringComparison.Ordinal) &&
                   status.Contains("NotEnoughMoney", StringComparison.Ordinal) &&
                   status.Contains("TargetNotVisible", StringComparison.Ordinal) &&
                   status.Contains("MinorEmpireInDecline", StringComparison.Ordinal) &&
                   status.Contains("MinorCrisisFromSourceEmpire", StringComparison.Ordinal) &&
                   status.Contains("IsDefenderArmy", StringComparison.Ordinal),
                $"Missing FillRentArmyFailures blocker in status: {status}");

            // When LiveRentQuote=false (e.g. off-sync / unavailable live quote), never claim READY.
            var unquoted = new RentableMercenaryArmyDto
            {
                ArmyGuid = 9302UL, CanRentNow = true, LiveRentQuote = false, RentCostExact = 50m, RentFailureFlags = "None"
            };
            string unquotedStatus = EnginePanelInspector.FormatRentableMercenaryArmyStatus(view, minor, unquoted);
            Assert(!unquotedStatus.Contains("READY (CanRent=True)", StringComparison.Ordinal) &&
                   unquotedStatus.Contains("Unavailable", StringComparison.Ordinal),
                $"LiveRentQuote=false must never claim READY: {unquotedStatus}");

            // Source pin verifying ProcessOrderRentArmy/FillRentArmyFailures hook & V065FollowupRenderFacts sentinel alignment.
            string root = FindRepoRoot();
            string v065 = ReadRepo(root, "src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs");
            Assert(v065.Contains("army.MercenaryDurationInTurns is null or <= 0 or int.MaxValue", StringComparison.Ordinal),
                "V065FollowupRenderFacts.FormatArmyMercenaryTag must guard int.MaxValue.");
            string helpers = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");
            Assert(helpers.Contains("MercenaryScope.InForce(merc.NumberOfTurnRemaining,i,hasArmy?(int?)binding.Slot:null,liveBattleLocked)", StringComparison.Ordinal) &&
                   helpers.Contains("binding.Slot==i && binding.Locked", StringComparison.Ordinal),
                "MapAndSettlementLiveDataHelpers must preserve liveBattleLocked expiry matching SR18 IL L3266.");
        });

        run("SR19-MN-4: Touched SR-19 files obey pure LF, zero BOM, line caps, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR19MinorNavalTests.cs", 1000)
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
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), f.Rel + " contains secret prefix.");
            }
        });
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
            throw new InvalidOperationException("SR19-MinorNaval assertion failed: " + message);
    }
}
