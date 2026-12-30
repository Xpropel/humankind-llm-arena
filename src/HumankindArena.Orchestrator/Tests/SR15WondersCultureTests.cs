using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-15 IndependentReview-SR10 closure suite (A04, R08, R09):
/// - SR15-WC-1 (A04 / MapLive): SelectMapArmy accepts verified VisibleForeignArmies on LiveVisible hexes
///   when VisibleArmyGuid matches or is 0 (rejecting conflicting IDs, non-live fog, bad coords, and zeroed own tiles),
///   and ViewerArmyProjection.Refresh backfills unique live foreign VisibleArmyGuid without touching fog or conflicts.
/// - SR15-WC-2 (R08 / Forwarding): ForeignArmyUnitsTotalCount and HUD never report "foreign units total=0"
///   for an active visible foreign army with UnitsTotalCount &lt; 0 or (UnitsTotalCount == 0 &amp;&amp; Units.Count == 0),
///   while preserving true empty-roster 0, partial "5 (observed=2/5)", and "unknown (observed=2)".
/// - SR15-WC-3 (R09 / Forwarding): 3-arg InspectPanel("military", "battle:812") and ("military", "air")
///   default to unclipped 35/35 reinforcements and 5/5 airfields/placements, while explicit 8-arg highCapacity: false
///   preserves SR-05 legacy 30/35 and 3/5 contracts.
/// - SR15-WC-4: Line caps, exact EOLs (CRLF preserved vs LF), zero BOM, lexical balance, C# 7.3 PlayerScope safety,
///   and strict purity.
/// </summary>
public static class SR15WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR15-WC-1 (A04): LiveVisible foreign army selectable when VisibleArmyGuid is 0 and uniquely synced by ViewerArmyProjection", () =>
        {
            var miSelect = typeof(LiveMapDatabase).GetMethod("SelectMapArmy", BindingFlags.Static | BindingFlags.NonPublic);
            Assert(miSelect != null, "Expected LiveMapDatabase.SelectMapArmy.");

            bool Selectable(EmpireCompleteHumanView view, ulong id, bool ownOnly = false)
            {
                var hexes = view.Map.ExploredHexTiles.ToDictionary(t => t.TileIndex);
                object[] args = { view, hexes, id, ownOnly, false };
                return miSelect!.Invoke(null, args) != null;
            }

            EmpireCompleteHumanView MakeView(string visibility, ulong cellArmyGuid, int col = 24, int row = 19)
            {
                int tileIdx = row * 80 + col;
                var v = BuildBaseView(turn: 296, frame: 328, seat: 1, w: 80, h: 40);
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 12, VisibleArmyGuids = new List<ulong> { 19000UL } });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tileIdx, Column = col, Row = row, TerritoryIndex = 12,
                    VisibilityState = visibility, VisibleArmyGuid = cellArmyGuid
                });
                v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 19000UL, OwnerEmpireIndex = 2, TerritoryIndex = 12,
                    TileIndex = tileIdx, Column = col, Row = row, UnitsTotalCount = 3,
                    Units = new List<UnitCompleteState> { new(), new(), new() }
                });
                return v;
            }

            Assert(Selectable(MakeView("LiveVisible", 19000UL), 19000UL), "Aligned LiveVisible foreign army must select.");
            Assert(Selectable(MakeView("LiveVisible", 0UL), 19000UL), "A04: LiveVisible foreign army with VisibleArmyGuid=0 must select.");
            Assert(!Selectable(MakeView("LiveVisible", 19001UL), 19000UL), "Conflicting non-zero VisibleArmyGuid must fail closed.");
            Assert(!Selectable(MakeView("Detected", 0UL), 19000UL), "Detected (non-live) foreign army must fail closed.");
            Assert(!Selectable(MakeView("ExploredFogged", 0UL), 19000UL), "Fogged foreign army must fail closed.");

            var badCoord = MakeView("LiveVisible", 0UL);
            badCoord.Military.VisibleForeignArmies[0].Column = 25;
            Assert(!Selectable(badCoord, 19000UL), "Coordinate mismatch must fail closed.");

            var ownZero = BuildBaseView(turn: 296, frame: 328, seat: 1, w: 80, h: 40);
            ownZero.Map.HexTilesIncluded = true;
            ownZero.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 1544, Column = 24, Row = 19, VisibilityState = "LiveVisible", VisibleArmyGuid = 0UL
            });
            ownZero.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 18000UL, OwnerEmpireIndex = 1, TileIndex = 1544, Column = 24, Row = 19
            });
            Assert(!Selectable(ownZero, 18000UL, ownOnly: true), "Own army must keep strict VisibleArmyGuid match.");

            // ViewerArmyProjection backfill: unique live foreign army synced, fog/ambiguous/own-tile untouched.
            var syncView = MakeView("LiveVisible", 0UL);
            ViewerArmyProjection.Refresh(syncView, 1);
            Assert(syncView.Map.ExploredHexTiles[0].VisibleArmyGuid == 19000UL,
                "ViewerArmyProjection must backfill unique LiveVisible foreign army GUID.");

            var fogSync = MakeView("Detected", 0UL);
            ViewerArmyProjection.Refresh(fogSync, 1);
            Assert(fogSync.Map.ExploredHexTiles[0].VisibleArmyGuid == 0UL && fogSync.Military.VisibleForeignArmies.Count == 0,
                "Detected tile must stay masked (VisibleArmyGuid=0, roster removed).");

            var ambig = MakeView("LiveVisible", 0UL);
            ambig.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 19002UL, OwnerEmpireIndex = 3, TerritoryIndex = 12,
                TileIndex = 1544, Column = 24, Row = 19, UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() }
            });
            ViewerArmyProjection.Refresh(ambig, 1);
            Assert(ambig.Map.ExploredHexTiles[0].VisibleArmyGuid == 0UL,
                "Ambiguous dual-army live tile must never guess a VisibleArmyGuid.");

            var ownTile = MakeView("LiveVisible", 0UL);
            ownTile.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 18001UL, OwnerEmpireIndex = 1, TileIndex = 1544, Column = 24, Row = 19
            });
            ViewerArmyProjection.Refresh(ownTile, 1);
            Assert(ownTile.Map.ExploredHexTiles[0].VisibleArmyGuid == 0UL,
                "Own army tile must never be backfilled with a foreign army GUID.");
        });

        run("SR15-WC-2 (R08): Unknown or empty-row foreign army counts never emit 'foreign units total=0'", () =>
        {
            var manuals = new ManualRepository();
            var high = PromptBudgetPolicy.HighCapacity1M70;

            EmpireCompleteHumanView MakeForeign(int reportedCount, int listRows)
            {
                var v = BuildBaseView(turn: 120, frame: 500, seat: 0, w: 20, h: 10);
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, VisibleArmyGuids = new List<ulong> { 456UL } });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = 82, Column = 2, Row = 4, TerritoryIndex = 3,
                    VisibilityState = "LiveVisible", VisibleArmyGuid = 456UL
                });
                var a = new ArmyCompleteState
                {
                    ArmyGuid = 456UL, OwnerEmpireIndex = 1, TileIndex = 82, Column = 2, Row = 4,
                    TerritoryIndex = 3, UnitsTotalCount = reportedCount
                };
                for (int i = 0; i < listRows; i++)
                    a.Units.Add(new UnitCompleteState { DefinitionName = "Warrior" });
                v.Military.VisibleForeignArmies.Add(a);
                return v;
            }

            foreach (int reported in new[] { 0 - 1, 0 })
            {
                var v = MakeForeign(reported, 0);
                ViewerArmyProjection.Refresh(v, 0);
                Assert(v.Military.ForeignArmyUnitsTotalCount < 0,
                    $"R08: reported={reported} with 0 rows must project to negative unknown sentinel, got {v.Military.ForeignArmyUnitsTotalCount}.");
                string hud = TurnPromptAssembler.AssembleWithReport(v, manuals, high).PromptMarkdown;
                Assert(!hud.Contains("foreign units total=0", StringComparison.Ordinal) &&
                       hud.Contains("foreign units total=unknown", StringComparison.Ordinal) &&
                       hud.Contains("(n=unknown)", StringComparison.Ordinal),
                    $"R08: reported={reported} with 0 rows leaked zero:\n{hud}");
            }

            // True empty roster (no visible foreign armies, known 0 totals) stays 0.
            var emptyRoster = BuildBaseView(turn: 120, frame: 500, seat: 0, w: 20, h: 10);
            emptyRoster.Map.HexTilesIncluded = true;
            emptyRoster.Military.VisibleForeignArmiesTotalCount = 0;
            emptyRoster.Military.VisibleForeignArmyCount = 0;
            emptyRoster.Military.ForeignArmyUnitsTotalCount = 0;
            ViewerArmyProjection.Refresh(emptyRoster, 0);
            Assert(emptyRoster.Military.ForeignArmyUnitsTotalCount == 0, "Empty foreign roster must stay 0.");

            // Partial observed roster keeps exact native total alongside observed count.
            var partial = MakeForeign(5, 2);
            ViewerArmyProjection.Refresh(partial, 0);
            Assert(partial.Military.ForeignArmyUnitsTotalCount == 5, "Partial roster must keep native total 5.");
            string partialHud = TurnPromptAssembler.AssembleWithReport(partial, manuals, high).PromptMarkdown;
            Assert(partialHud.Contains("foreign units total=5 (observed=2/5)", StringComparison.Ordinal),
                $"Partial foreign roster missing observed ratio:\n{partialHud}");

            // Negative native total with observed unit rows shows unknown (observed=2).
            var obsOnly = MakeForeign(0 - 1, 2);
            obsOnly.Military.VisibleForeignArmiesTotalCount = 1;
            obsOnly.Military.ForeignArmyUnitsTotalCount = 0 - 1;
            string obsHud = TurnPromptAssembler.AssembleWithReport(obsOnly, manuals, high).PromptMarkdown;
            Assert(obsHud.Contains("foreign units total=unknown (observed=2)", StringComparison.Ordinal),
                $"Observed-only foreign army must render unknown (observed=2):\n{obsHud}");
        });

        run("SR15-WC-3 (R09): highCapacity:true InspectPanel unclips battle:812 (35/35) and air (5/5) while 3-arg default and highCapacity:false preserve legacy caps", () =>
        {
            var bView = BuildBaseView(turn: 356, frame: 900, seat: 0, w: 40, h: 20);
            var b = new BattleCompleteState
            {
                BattleGuid = 812UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleState = "Confirmation", BattleTileIndex = 6, BattleColumn = 6, BattleRow = 0,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker", OwnContenderVerified = true, BattleState = "Confirmation" },
                Report = new BattleReportDto { Available = true },
                Reinforcements = new List<BattleReinforcementDto>()
            };
            bView.Military.ActiveBattles.Add(b);
            foreach (int i in Enumerable.Range(1, 35))
            {
                ulong id = (ulong)(3000 + i);
                bView.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = id, OwnerEmpireIndex = 0, TileIndex = i });
                b.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = id, EmpireIndex = 0, TileIndex = i, OwnCandidate = true,
                    CanJoinHere = false, IsVisibleToViewer = true,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                });
            }
            int CountIds(string s) => Enumerable.Range(3001, 35).Count(id => s.Contains(id.ToString(), StringComparison.Ordinal));
            string bHigh = EnginePanelInspector.InspectPanel(bView, "military", "battle:812", null, null, null, null, highCapacity: true);
            string bDefault = EnginePanelInspector.InspectPanel(bView, "military", "battle:812");
            string bLegacy = EnginePanelInspector.InspectPanel(bView, "military", "battle:812", null, null, null, null, highCapacity: false);
            Assert(CountIds(bHigh) == 35 && !bHigh.Contains("(+5 more)", StringComparison.Ordinal),
                $"highCapacity:true InspectPanel(military, battle:812) must show 35/35:\n{bHigh}");
            Assert(CountIds(bDefault) == 30 && bDefault.Contains("(+5 more)", StringComparison.Ordinal),
                $"Default 3-arg InspectPanel(military, battle:812) must preserve legacy 30/35:\n{bDefault}");
            Assert(CountIds(bLegacy) == 30 && bLegacy.Contains("(+5 more)", StringComparison.Ordinal),
                $"Explicit highCapacity:false must preserve 30/35:\n{bLegacy}");

            var airView = BuildBaseView(turn: 420, frame: 901, seat: 0, w: 80, h: 20);
            airView.Military.AirportTileIndices = Enumerable.Range(15, 5).ToList();
            var port = new SettlementCompleteState { SettlementGuid = 341UL, Name = "Demo", Status = "City" };
            port.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "AirUnit_Fighter", Category = "Air",
                FailureFlags = "NoAirSpawnPointAvailable", FullFailureFlags = "NoAirSpawnPointAvailable"
            });
            port.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Airfield", Category = "Air", IsAvailable = true, IsPositionable = true,
                ValidPlacementTilesTotalCount = 5,
                ValidPlacementTiles = Enumerable.Range(1, 5).Select(i => new DistrictPlacementOptionDto { TileIndex = 160 + i, Column = i, Row = 2 }).ToList()
            });
            airView.Settlements.Add(port);
            int Sites(string s) => Enumerable.Range(15, 5).Count(i => s.Contains($"({i},0)", StringComparison.Ordinal));
            int Placements(string s) => Enumerable.Range(1, 5).Count(i => s.Contains($"({i},2)", StringComparison.Ordinal));
            int OnFailureLine(string s) => Sites(s.Split('\n').FirstOrDefault(l => l.Contains("NoAirSpawnPointAvailable", StringComparison.Ordinal)) ?? string.Empty);

            string airHigh = EnginePanelInspector.InspectPanel(airView, "military", "air", null, null, null, null, highCapacity: true);
            string airDefault = EnginePanelInspector.InspectPanel(airView, "military", "air");
            string airLegacy = EnginePanelInspector.InspectPanel(airView, "military", "air", null, null, null, null, highCapacity: false);
            Assert(OnFailureLine(airHigh) == 5 && Placements(airHigh) == 5 && !airHigh.Contains("+2 more", StringComparison.Ordinal),
                $"highCapacity:true InspectPanel(military, air) must show 5/5 airfields & placements:\n{airHigh}");
            Assert(OnFailureLine(airDefault) == 3 && Placements(airDefault) == 3 && airDefault.Contains("+2 more", StringComparison.Ordinal),
                $"Default 3-arg InspectPanel(military, air) must preserve legacy 3/5:\n{airDefault}");
            Assert(OnFailureLine(airLegacy) == 3 && Placements(airLegacy) == 3 && airLegacy.Contains("+2 more", StringComparison.Ordinal),
                $"Explicit highCapacity:false must preserve 3/5:\n{airLegacy}");
        });

        run("SR15-WC-4: Line caps, exact EOLs, zero BOM, lexical balance, C# 7.3 PlayerScope safety, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf, bool CheckCs73)[]
            {
                ("src/HumankindArena.CliHost/Map/MapLensSelection.cs", 200, true, false),
                ("src/PlayerScope/BridgeGuard/ViewerArmyProjection.cs", 200, true, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 880, false, false),
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 880, false, false),
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", 960, true, false),
                ("src/HumankindArena.Orchestrator/Tests/SR15WondersCultureTests.cs", 1000, true, false)
            };

            foreach (var (rel, maxLines, requireLf, checkCs73) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                if (requireLf)
                    Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                else
                    Assert(lf == 0 && crlf > 0, $"{rel} must preserve pure CRLF (crlf={crlf}, lf={lf}).");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} exceeds line cap {maxLines} (actual {lines}).");
                AssertBalancedDelimiters(rel, text);
                if (checkCs73)
                {
                    string code = StripCommentsAndStrings(text);
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(") &&
                           !Regex.IsMatch(code, @"\bnamespace\s+[A-Za-z0-9_.]+\s*;"),
                        $"{rel} contains C# 8+ syntax incompatible with C# 7.3.");
                }
            }

            string self = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tests/SR15WondersCultureTests.cs"));
            string selfCode = StripCommentsAndStrings(self);
            string[] bannedTokens = { "must" + "Purge", "?" + "? 0", "GetValueOrDefault" + "()", "catch " + "{}" };
            foreach (string tok in bannedTokens)
                Assert(!selfCode.Contains(tok, StringComparison.Ordinal), $"SR15WondersCultureTests.cs contains banned token {tok}.");
            Assert(!Regex.IsMatch(selfCode, @"=\s*-1\b"), "SR15WondersCultureTests.cs must avoid raw negative-one assignment literals.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int seat, int w, int h)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                NumberOfMajorEmpires = 4,
                LoadId = "sr15-wc-load",
                WorldWidth = w,
                WorldHeight = h
            },
            Map = new MapVisionState(),
            Military = new MilitaryCompleteState()
        };
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0) { count++; idx += needle.Length; }
        return count;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from test directory.");
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if ((c == '@' && next == '"') || (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') || (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"'))
            {
                i += c == '@' && next == '"' ? 2 : 3;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } sb.Append(" \"\" "); continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } sb.Append("' '"); continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string source)
    {
        int br = 0, pa = 0, bk = 0;
        var interp = new Stack<(int Depth, bool Verbatim)>();
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"' || c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"')
            { i = SkipInterpString(source, i + 3, true, interp); continue; }
            if (c == '$' && next == '"') { i = SkipInterpString(source, i + 2, false, interp); continue; }
            if (c == '@' && next == '"')
            {
                i += 2;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } continue; }
            if (c == '{') { br++; if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth + 1, top.Verbatim)); } }
            else if (c == '}')
            {
                if (interp.Count > 0 && interp.Peek().Depth == 0) { var top = interp.Pop(); i = SkipInterpString(source, i + 1, top.Verbatim, interp); continue; }
                br--;
                if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth - 1, top.Verbatim)); }
            }
            else if (c == '(') pa++;
            else if (c == ')') pa--;
            else if (c == '[') bk++;
            else if (c == ']') bk--;
            i++;
        }
        Assert(br == 0 && pa == 0 && bk == 0 && interp.Count == 0,
            $"{rel} has unbalanced delimiters: br={br}, pa={pa}, bk={bk}, interp={interp.Count}.");
    }

    private static int SkipInterpString(string source, int i, bool verbatim, Stack<(int Depth, bool Verbatim)> interp)
    {
        int n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (!verbatim && c == '\\') { i += 2; continue; }
            if (verbatim && c == '"' && next == '"') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '{') { if (next == '{') { i += 2; continue; } interp.Push((0, verbatim)); return i + 1; }
            if (c == '}' && next == '}') { i += 2; continue; }
            i++;
        }
        return i;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR15-WC assertion failed: " + message);
    }
}
