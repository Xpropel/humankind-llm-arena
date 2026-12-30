using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-13 golden-save affinity matrix &amp; SR15 IL §3 refusal-decode / diagnostic parity suite:
/// - SR13-1: Verifies golden-save manifest evidence for Merchant (T147 auto-save 1506.ctr VenetianRepublic,
///   T6 auto-save 1365.ctr Phoenicia candidate), Builder (T296 auto-save 1655.ctr Germany), and zero Merchant
///   seat in T202 (auto-save 1561.ctr).
/// - SR13-2: Pins SR15 IL §3 diagnostic parity across SandboxAccess.cs, SandboxOrderDiagnostics.cs,
///   SandboxOrderDiagnostics.SocietyAndProgression.cs, and AffinityTargets.CityOrder.cs (and confirms
///   OrderAddNextNomadicUnit / OrderForceDistrictAffinity remain excluded from Bridge Orders/).
/// - SR13-3: Behavioral refusal-decode checks on AffinityChoicePanel across Cultural, Farmer, Militarist,
///   and Expansionist affinities (verbatim FailureFlags, CityOrderValid=false ActionType=20 veto, unknown timer,
///   and prospective Expansionist TerritoryActionTurns).
/// - SR13-4: Line caps, pure LF, zero UTF-8 BOM, interpolation-aware brace balance, and strict purity.
/// </summary>
public static class SR13EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR13-1: Golden-save manifests pin T147/T6 Merchant, T296 Builder, and T202 zero-Merchant findings", () =>
        {
            string t147 = ReadRepo("docs/sr03_scenarios/main_T147_choice.json");
            Assert(t147.Contains("auto-save 1506.ctr", StringComparison.Ordinal) &&
                   t147.Contains("\"SourceTurn\": 147", StringComparison.Ordinal),
                "T147 manifest should point to auto-save 1506.ctr (Seat 1 VenetianRepublic verified in SR-03 archive).");

            string sr04Csv = Path.Combine(
                Path.GetDirectoryName(Path.GetDirectoryName(FindRepoRoot())) ?? string.Empty,
                "outputs", "双端复审-20261220-SR04", "16-逐席战后与时代快照.csv");
            if (File.Exists(sr04Csv))
            {
                string csv = File.ReadAllText(sr04Csv);
                Assert(csv.Contains("Civilization_Era4_VenetianRepublic", StringComparison.Ordinal) &&
                       csv.Contains("Civilization_Era4_OttomanEmpire", StringComparison.Ordinal),
                    "SR-04 seat snapshot CSV missing expected T147 VenetianRepublic or OttomanEmpire rows.");
            }

            string t6 = ReadRepo("docs/sr03_scenarios/sr03_t6_era1_phoenicia_2turns.json");
            Assert(t6.Contains("auto-save 1365.ctr", StringComparison.Ordinal) &&
                   t6.Contains("\"SourceTurn\": 6", StringComparison.Ordinal),
                "T6 Phoenicia candidate manifest drifted.");

            string t296 = ReadRepo("docs/sr02_scenarios/sr02_t296_era5_transition_2turns.json");
            Assert(t296.Contains("auto-save 1655.ctr", StringComparison.Ordinal) &&
                   t296.Contains("Civilization_Era5_Germany", StringComparison.Ordinal),
                "T296 manifest should retain auto-save 1655.ctr Seat 0 Germany.");

            string t202 = ReadRepo("docs/sr09_scenarios/main_T202_osmosis_investor_2turns.json");
            Assert(t202.Contains("auto-save 1561.ctr", StringComparison.Ordinal) &&
                   !t202.Contains("Venetian", StringComparison.Ordinal) &&
                   !t202.Contains("Phoenicia", StringComparison.Ordinal) &&
                   !t202.Contains("Dutch", StringComparison.Ordinal) &&
                   !t202.Contains("Holland", StringComparison.Ordinal),
                "T202 manifest unexpectedly gained a Merchant culture string.");
        });

        run("SR13-2: SR15 IL §3 diagnostics stay aligned and non-player cheat orders stay excluded from Orders/", () =>
        {
            string access = ReadRepo("src/HumankindLLMBridge/SandboxAccess.cs");
            Assert(access.Contains("TryGetCulturalAffinityDiagnostics", StringComparison.Ordinal) &&
                   access.Contains("MiGetCulturalAffInfos.Invoke(null,args)", StringComparison.Ordinal) &&
                   access.Contains("MiGetCulturalAffTerrFailures.Invoke(null,new object[]{simEmp,territoryIndex})", StringComparison.Ordinal) &&
                   access.Contains("localFlags=(empire|territory).ToString();", StringComparison.Ordinal),
                "TryGetCulturalAffinityDiagnostics drifted from SR15 IL L865-873 (empire | territory).");

            Assert(access.Contains("TryGetFarmerStealPopDiagnostics", StringComparison.Ordinal) &&
                   access.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread", StringComparison.Ordinal),
                "TryGetFarmerStealPopDiagnostics lost Sandbox sync-thread marshaling.");

            string cityOrder = ReadRepo("src/HumankindLLMBridge/Extractors/AffinityTargets.CityOrder.cs");
            Assert(cityOrder.Contains("ValidateOrderStealPopulationWithFarmerAffinity", StringComparison.Ordinal) &&
                   cityOrder.Contains("ValidateOrderRaiseSettlementReservistArmy", StringComparison.Ordinal) &&
                   cityOrder.Contains("ValidateOrderToggleIndustryModeAt", StringComparison.Ordinal) &&
                   cityOrder.Contains("ValidateOrderToggleScienceModeAt", StringComparison.Ordinal),
                "AffinityTargets.CityOrder.cs lost one of the four native city ability validators.");

            string socDiag = ReadRepo("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs");
            Assert(socDiag.Contains("if (order.IgnoreFactionStatus) return;", StringComparison.Ordinal) &&
                   socDiag.Contains("ValidateOrderChangeFaction", StringComparison.Ordinal) &&
                   socDiag.Contains("ValidateOrderConfirmChangeFaction", StringComparison.Ordinal) &&
                   socDiag.Contains("ValidateOrderCancelChangeFaction", StringComparison.Ordinal) &&
                   socDiag.Contains("IsSeatFactionCandidateSocProg", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.SocietyAndProgression.cs lost SR15 IL culture-change validator guards.");

            string root = FindRepoRoot();
            string ordersDir = Path.Combine(root, "src", "HumankindLLMBridge", "Orders");
            foreach (string file in Directory.GetFiles(ordersDir, "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(file);
                Assert(!src.Contains("OrderAddNextNomadicUnit", StringComparison.Ordinal) &&
                       !src.Contains("OrderForceDistrictAffinity", StringComparison.Ordinal),
                    $"Non-player debug/painter order appeared in {Path.GetFileName(file)}.");
            }
        });

        run("SR13-3: AffinityChoicePanel decodes SR15 §3 refusals, ActionType=20 veto, and Expansionist duration", () =>
        {
            var farmerView = BaseView("Farmer");
            farmerView.Settlements.Add(new SettlementCompleteState { SettlementGuid = 101UL, Status = "City" });
            var vetoedFarmer = new AffinityChoice
            {
                TargetId = 101UL,
                FailureFlags = "None",
                CityOrderValid = false,
                CooldownTurns = 0,
                InfluenceCost = 40m
            };
            farmerView.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = 0,
                Turn = 147,
                SandboxFrame = 43,
                Ability = AffinityChoices.Farmer,
                Targets = new List<AffinityChoice> { vetoedFarmer }
            };
            string farmerText = AffinityChoicePanel.Render(farmerView, int.MaxValue);
            Assert(farmerText.Contains("native city order unavailable", StringComparison.Ordinal) &&
                   farmerText.Contains("40 Influence", StringComparison.Ordinal),
                "Farmer CityOrderValid=false (e.g. ActionType=20 veto) must surface clearly: " + farmerText);

            vetoedFarmer.CityOrderValid = null;
            vetoedFarmer.CooldownTurns = null;
            string unknownTimer = AffinityChoicePanel.Render(farmerView, int.MaxValue);
            Assert(unknownTimer.Contains("timer unknown", StringComparison.Ordinal),
                "Missing CooldownTurns with unknown CityOrderValid must print timer unknown: " + unknownTimer);

            var culturalView = BaseView("Aesthete");
            culturalView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 7,
                OwnerEmpireIndex = 0
            });
            culturalView.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = 0,
                Turn = 147,
                SandboxFrame = 43,
                Ability = AffinityChoices.Cultural,
                Targets = new List<AffinityChoice>
                {
                    new AffinityChoice
                    {
                        TargetId = 7UL,
                        FailureFlags = "ActionNotReady, NotEnoughMoney",
                        CooldownTurns = 4,
                        MoneyCost = 250m
                    }
                }
            };
            string culturalText = AffinityChoicePanel.Render(culturalView, int.MaxValue);
            Assert(culturalText.Contains("ActionNotReady, NotEnoughMoney", StringComparison.Ordinal) &&
                   culturalText.Contains("250 Money", StringComparison.Ordinal) &&
                   culturalText.Contains("cooldown 4t", StringComparison.Ordinal),
                "Cultural refusal flags/cost/cooldown missing verbatim: " + culturalText);

            var expView = BaseView("Expansionist");
            expView.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto { MinorEmpireIndex = 4 });
            expView.Map.HexTilesIncluded = true;
            expView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 9,
                OwnerEmpireIndex = 4,
                SettlementStatus = "Camp"
            });
            expView.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 12,
                Column = 4,
                Row = 1,
                TerritoryIndex = 9,
                VisibilityState = "LiveVisible",
                DistrictName = "Extension_Base_Outpost"
            });
            expView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 555UL,
                OwnerEmpireIndex = 0,
                TileIndex = 12,
                Column = 4,
                Row = 1,
                State = "Idle"
            });
            expView.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = 0,
                Turn = 147,
                SandboxFrame = 43,
                Ability = AffinityChoices.Expansionist,
                Targets = new List<AffinityChoice>
                {
                    new AffinityChoice
                    {
                        TargetId = 555UL,
                        FailureFlags = "None",
                        Annexing = false,
                        TerritoryActionTurns = 5
                    }
                }
            };
            string expText = AffinityChoicePanel.Render(expView, int.MaxValue);
            Assert(expText.Contains("ready", StringComparison.Ordinal) &&
                   expText.Contains("duration 5t", StringComparison.Ordinal) &&
                   expText.Contains("at (4,1)", StringComparison.Ordinal),
                "Expansionist prospective TerritoryActionTurns failed to render: " + expText);
        });

        run("SR13-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindLLMBridge/SandboxAccess.cs", 900, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs", 250, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs", 600, true),
                ("src/HumankindLLMBridge/Extractors/AffinityTargets.CityOrder.cs", 150, true),
                ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 150, true),
                ("src/HumankindArena.Orchestrator/Tests/SR13EarlyProgressTests.cs", 1000, true)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines, requireLf) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                if (requireLf)
                    Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                if (rel.EndsWith("SR13EarlyProgressTests.cs", StringComparison.Ordinal))
                {
                    foreach (string token in banned)
                        Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                    Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                    Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BaseView(string orientation) => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4,
            Turn = 147,
            SandboxFrame = 43,
            WorldWidth = 8,
            WorldHeight = 8,
            BridgeVersion = "0.6.20"
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 4,
            AffinityOrientation = orientation
        },
        Map = new MapVisionState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState()
    };

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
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
            throw new InvalidOperationException("SR13EarlyProgress assertion failed: " + message);
    }
}
