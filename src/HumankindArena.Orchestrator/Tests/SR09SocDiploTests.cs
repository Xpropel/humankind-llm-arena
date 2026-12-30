using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 Society &amp; Diplomacy verification suite (T147 4-turn war -&gt; loss -&gt; terms -&gt; recovery audit):
/// - SR09-SocDiplo-1: SurrenderBinding disambiguates simultaneous own draft + incoming forced offer,
///   enforces OwnDraft/ReplyEmpire, and keeps OfferKey viewer-isolated.
/// - SR09-SocDiplo-2: OccupiedCityObservationDto (all 6 fields) passes CityControlVisibility when
///   LiveVisible and fails closed on fogged/zero-count/same-owner/hex-free views.
/// - SR09-SocDiplo-3: LiveSurrender, DiplomacyRelationFacts, and SurrenderBinding.Bind preserve R14
///   pure-native nulls, post-war TryTerms exit, eliminated-state filters, and demand-rebinding guards.
/// - SR09-SocDiplo-4: Line caps, pure LF, zero BOM, balanced delimiters, strict-gate purity, and C# 7.3.
/// </summary>
public static class SR09SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-SocDiplo-1 (T147): SurrenderBinding disambiguates simultaneous draft and incoming forced surrender offer", () =>
        {
            string keyOwn = SurrenderBinding.OfferKey("sr09-secret", viewer: 0, turn: 148, winner: 1, loser: 0, slot: 3)!;
            string keyForced = SurrenderBinding.OfferKey("sr09-secret", viewer: 0, turn: 148, winner: 1, loser: 0, slot: 7)!;
            string keyOtherViewer = SurrenderBinding.OfferKey("sr09-secret", viewer: 1, turn: 148, winner: 1, loser: 0, slot: 7)!;
            Assert(keyOwn.Length == 64 && keyForced.Length == 64 && keyOwn != keyForced && keyForced != keyOtherViewer,
                "OfferKey must produce distinct 64-hex HMAC keys per slot and viewer.");

            var ownDraft = new SurrenderPropositionDto
            {
                OfferReference = keyOwn,
                WinnerEmpireIndex = 1,
                LoserEmpireIndex = 0,
                EmpireToFill = 0,
                EditorSlot = "CurrentSurrenderToOtherProposition",
                ReceivesEdits = true,
                Status = "None",
                IncludedTermsComplete = true
            };
            var incomingForced = new SurrenderPropositionDto
            {
                OfferReference = keyForced,
                WinnerEmpireIndex = 1,
                LoserEmpireIndex = 0,
                EmpireToFill = 1,
                EditorSlot = null,
                IsForced = true,
                ProposedAtTurn = 148,
                Status = "Proposed",
                IncludedTermsComplete = true
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 148, NumberOfMajorEmpires = 4 },
                Diplomacy = new DiplomacyCompleteState
                {
                    SurrenderPropositions = new List<SurrenderPropositionDto> { ownDraft, incomingForced }
                }
            };

            var propose = SurrenderBinding.Parse<SurrenderBinding>(new Dictionary<string, string> { ["op"] = "propose", ["otherEmpireIndex"] = "1" })!;
            var cancel = SurrenderBinding.Parse<SurrenderBinding>(new Dictionary<string, string> { ["op"] = "cancel", ["otherEmpireIndex"] = "1" })!;
            var accept = SurrenderBinding.Parse<SurrenderBinding>(new Dictionary<string, string> { ["op"] = "accept", ["otherEmpireIndex"] = "1" })!;
            var refuse = SurrenderBinding.Parse<SurrenderBinding>(new Dictionary<string, string> { ["op"] = "refuse", ["otherEmpireIndex"] = "1" })!;

            Assert(ReferenceEquals(propose.Current(view), ownDraft) &&
                   ReferenceEquals(cancel.Current(view), ownDraft) &&
                   ReferenceEquals(accept.Current(view), incomingForced) &&
                   ReferenceEquals(refuse.Current(view), incomingForced) &&
                   propose.OwnDraft(0, ownDraft) &&
                   !propose.OwnDraft(0, incomingForced) &&
                   SurrenderBinding.ReplyEmpire(incomingForced) == 0 &&
                   SurrenderBinding.ReplyEmpire(ownDraft) == null &&
                   SurrenderBinding.IsPrivateOffer(ownDraft) &&
                   !SurrenderBinding.SameOffer(ownDraft, incomingForced),
                "SurrenderBinding must cleanly separate simultaneous own draft vs incoming forced offer.");
        });

        run("SR09-SocDiplo-2 (T147): OccupiedCityObservationDto 6-field FoW and ownership validation", () =>
        {
            var view = BuildOccupiedCityView(visibility: "LiveVisible", occupiedCount: 1, controller: 1, hexTilesIncluded: true);
            var row = view.Map.VisibleOccupiedCities[0];
            Assert(row.TerritoryIndex == 6 &&
                   row.CenterTileIndex == 42 &&
                   row.SettlementGuid == 923UL &&
                   row.IsCaptured == true &&
                   row.OriginalEmpireIndex == 0 &&
                   row.ControllerEmpireIndex == 1 &&
                   CityControlVisibility.Center(view, row) != null &&
                   CityControlVisibility.Safe(view),
                "All 6 OccupiedCityObservationDto fields must pass CityControlVisibility on LiveVisible captured city.");

            var fogged = BuildOccupiedCityView(visibility: "ExploredFogged", occupiedCount: 1, controller: 1, hexTilesIncluded: true);
            Assert(CityControlVisibility.Center(fogged, fogged.Map.VisibleOccupiedCities[0]) == null &&
                   !CityControlVisibility.Safe(fogged),
                "Fogged captured city center must fail CityControlVisibility.");

            var zeroCount = BuildOccupiedCityView(visibility: "LiveVisible", occupiedCount: 0, controller: 1, hexTilesIncluded: true);
            Assert(!CityControlVisibility.Safe(zeroCount),
                "VisibleOccupiedCities row must be rejected when OccupiedCityCount == 0.");

            var selfOwned = BuildOccupiedCityView(visibility: "LiveVisible", occupiedCount: 1, controller: 0, hexTilesIncluded: true);
            Assert(!CityControlVisibility.Safe(selfOwned),
                "ControllerEmpireIndex equal to viewer must fail CityControlVisibility.");

            var hexFree = BuildOccupiedCityView(visibility: "LiveVisible", occupiedCount: 1, controller: 1, hexTilesIncluded: false);
            Assert(!CityControlVisibility.Safe(hexFree),
                "HexTilesIncluded=false with non-null VisibleOccupiedCities must fail CityControlVisibility.Safe.");

            string root = FindRepoRoot();
            string occSrc = ReadRepo(root, "src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs");
            Assert(occSrc.Contains("TerritoryIndex=t.TerritoryIndex,CenterTileIndex=tile,SettlementGuid=t.SettlementGuid,", StringComparison.Ordinal) &&
                   occSrc.Contains("IsCaptured=true,OriginalEmpireIndex=viewer,ControllerEmpireIndex=holder", StringComparison.Ordinal) &&
                   occSrc.Contains("(flags&CityFlags.Captured)==0", StringComparison.Ordinal) &&
                   occSrc.Contains("if (!CityControlVisibility.Safe(v))v.Map.VisibleOccupiedCities=null;", StringComparison.Ordinal),
                "OccupiedCityFacts.cs must populate all 6 fields with live CityFlags.Captured and Safe() checks.");
        });

        run("SR09-SocDiplo-3 (T147): LiveSurrender, DiplomacyRelationFacts, and SurrenderBinding.Bind safety contracts", () =>
        {
            string root = FindRepoRoot();
            string liveSrc = ReadRepo(root, "src/HumankindLLMBridge/Extractors/LiveSurrender.cs");
            string relSrc = ReadRepo(root, "src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");

            Assert(liveSrc.Contains("if (war==null || war.GetType().Name!=\"DiplomaticState_War\") return false;", StringComparison.Ordinal) &&
                   liveSrc.Contains("spDto.TotalIncludedWarCostExact = null;", StringComparison.Ordinal) &&
                   liveSrc.Contains("spDto.RemainingWarScoreExact = null;", StringComparison.Ordinal) &&
                   liveSrc.Contains("spDto.BetterPropositionPossible = null;", StringComparison.Ordinal) &&
                   !liveSrc.Contains("SurrenderWarScoreMath", StringComparison.Ordinal) &&
                   liveSrc.Contains("DemandSourcesRead!=true", StringComparison.Ordinal) &&
                   liveSrc.Contains("SurrenderBinding.ObservedClaim(view,term)", StringComparison.Ordinal),
                "LiveSurrender.cs must exit cleanly outside war, keep R14 fields null, and enforce DemandSourcesRead/ObservedClaim.");

            Assert(relSrc.Contains("eff==DiplomaticStateType.PartialyEliminated", StringComparison.Ordinal) &&
                   relSrc.Contains("eff==DiplomaticStateType.BothEliminated", StringComparison.Ordinal) &&
                   relSrc.Contains("Pair(crisis.LastRefuserEmpireIndex)", StringComparison.Ordinal) &&
                   relSrc.Contains("Pair(crisis.InternationalCrisisWinnerEmpireIndex)", StringComparison.Ordinal) &&
                   relSrc.Contains("Pair(p.EmpireIndexWhoInitiated)", StringComparison.Ordinal) &&
                   relSrc.Contains("Pair(p.EmpireIndexWhoNeedToSign)", StringComparison.Ordinal) &&
                   relSrc.Contains("AccessTools.Field(own.GetType(),\"HasStalled\")", StringComparison.Ordinal),
                "DiplomacyRelationFacts.cs must exclude eliminated third parties, scope Crisis/Proposal pairs, and guard HasStalled.");

            // SurrenderBinding.Bind clears stale fields on mismatch and binds exact matching valid demand.
            var meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 0,
                Turn = 148,
                BridgeVersion = "0.6.20",
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0 },
                    new() { EmpireIndex = 1 }
                }
            };
            var prop = new SurrenderPropositionDto
            {
                OfferReference = new string('d', 64),
                WinnerEmpireIndex = 1,
                LoserEmpireIndex = 0,
                EmpireToFill = 1,
                Status = "Proposed",
                IsForced = true,
                ProposedAtTurn = 148
            };
            var term = new SurrenderDemandTermDto
            {
                DemandIndex = 2,
                IncomingReference = new string('e', 64),
                DemandGainType = "Money",
                NumberOfGrievances = 1,
                GrievanceType = "StaleType",
                CurrentStatus = "Stale",
                ClaimCreated = 99
            };
            SurrenderBinding.Bind(meta, prop, term, Array.Empty<DemandDto>());
            Assert(term.GrievanceType == null && term.CurrentStatus == null && term.ClaimCreated < 0,
                "SurrenderBinding.Bind must clear stale claim metadata when no matching demand exists.");
        });

        run("SR09-SocDiplo-4: Audited SR-09 files obey line caps, pure LF, zero BOM, balanced delimiters, strict purity, and C# 7.3", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int Cap, bool RequireCSharp73, bool CheckStrict)[]
            {
                ("src/HumankindLLMBridge/Extractors/LiveSurrender.cs", 960, true, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs", 960, true, true),
                ("src/PlayerScope/BridgeGuard/SurrenderBinding.cs", 960, true, false),
                ("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs", 960, true, true),
                ("src/PlayerScope/BridgeGuard/CityControlVisibility.cs", 960, true, true),
                ("src/HumankindArena.Orchestrator/Tests/SR09SocDiploTests.cs", 980, false, false)
            };

            foreach (var (rel, cap, req73, strict) in files)
            {
                string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(path);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must use pure LF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap <= {cap}).");

                string codeOnly = StripCommentsAndStrings(raw);
                int braces = 0, parens = 0, brackets = 0;
                foreach (char c in codeOnly)
                {
                    if (c == '{') braces++;
                    else if (c == '}') braces--;
                    else if (c == '(') parens++;
                    else if (c == ')') parens--;
                    else if (c == '[') brackets++;
                    else if (c == ']') brackets--;
                    Assert(braces >= 0 && parens >= 0 && brackets >= 0, $"{rel} has unmatched closing delimiter.");
                }
                Assert(braces == 0 && parens == 0 && brackets == 0, $"{rel} has unbalanced delimiters.");

                if (strict)
                {
                    string noComments = StripComments(raw);
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*0\b"), $"{rel} contains '?? 0'.");
                    Assert(!Regex.IsMatch(codeOnly, @"=\s*-1\b"), $"{rel} contains '= -1'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*int\.MaxValue\b"), $"{rel} contains '?? int.MaxValue'.");
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), $"{rel} contains zero-arg '.GetValueOrDefault()'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), $"{rel} contains silent catch.");
                }
                if (req73)
                {
                    Assert(!codeOnly.Contains("is not ", StringComparison.Ordinal), $"{rel} violates C# 7.3 ('is not ').");
                    Assert(!codeOnly.Contains("float.IsFinite", StringComparison.Ordinal), $"{rel} violates net472 ('float.IsFinite').");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildOccupiedCityView(
        string visibility,
        decimal occupiedCount,
        int controller,
        bool hexTilesIncluded) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 148,
            SandboxFrame = 700,
            WorldWidth = 20,
            WorldHeight = 20,
            NumberOfMajorEmpires = 4,
            BridgeVersion = "0.6.20",
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsAlive = true },
                new() { EmpireIndex = 1, IsAlive = true }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0,
                Turn = 148,
                SandboxFrame = 700,
                OccupiedCityCount = occupiedCount
            }
        },
        Settlements = new List<SettlementCompleteState>(),
        Map = new MapVisionState
        {
            HexTilesIncluded = hexTilesIncluded,
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 42, Column = 2, Row = 2, TerritoryIndex = 6, VisibilityState = visibility }
            },
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 6,
                    Claimed = true,
                    IsOwnedByCity = true,
                    SettlementStatus = "City",
                    SettlementGuid = 923UL,
                    OwnerEmpireIndex = controller,
                    SettlementCenterTileIndex = 42
                }
            },
            VisibleOccupiedCities = new List<OccupiedCityObservationDto>
            {
                new()
                {
                    TerritoryIndex = 6,
                    CenterTileIndex = 42,
                    SettlementGuid = 923UL,
                    IsCaptured = true,
                    OriginalEmpireIndex = 0,
                    ControllerEmpireIndex = controller
                }
            }
        },
        Diplomacy = new DiplomacyCompleteState()
    };

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && n == '"') { sb.Append(n); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '"') inStr = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; sb.Append(c).Append(n); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { if (c == '"' && n == '"') i++; else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { if (c == '\\' && n != '\0') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\' && n != '\0') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; i++; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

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
        if (!condition) throw new InvalidOperationException("SR09-SocDiplo assertion failed: " + message);
    }
}
