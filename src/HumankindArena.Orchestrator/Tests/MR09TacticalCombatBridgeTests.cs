using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-09 Alpha verification suite (Block B — Manual Tactical Combat &amp; Order 137 Prep):
/// 1) BattleTileTerrainFlags / BattleTacticalExplainability bitmask decoding (0, combos, unknown/null)
/// 2) BattleArenaConfigKind classification (Ambush=3, NavalHighRange, NavalLowRange, Ground, null unknown) + DTO defaults
/// 3) BattleAckShimStatsDto State17SeenCount/LastState17SeenUtcMs + AutoAckBattleResult toggle &amp; strict State 17 lock
/// 4) SurrenderOrders.cs MR08 P2-4 MustIncludeDemands lock error, shortfall annotation, &amp; Order 186 read-only parity note
/// 5) Stealth DetectionMap/VisibilityMap FoW wiring, file line caps, &amp; strict C# 7.3 net472/netstandard2.0 hygiene
/// </summary>
public static class MR09TacticalCombatBridgeTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string StripComments(string source) =>
            Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        run("MR09-01: BattleTileTerrainFlags bitmask values and DecodeTileTypeFlags decode accurately and fail closed", () =>
        {
            Assert((int)BattleTileTerrainFlags.None == 0 &&
                   (int)BattleTileTerrainFlags.Regular == 1 &&
                   (int)BattleTileTerrainFlags.River == 2 &&
                   (int)BattleTileTerrainFlags.Forest == 4 &&
                   (int)BattleTileTerrainFlags.City == 8 &&
                   (int)BattleTileTerrainFlags.Ruin == 16 &&
                   (int)BattleTileTerrainFlags.Coastal == 32 &&
                   (int)BattleTileTerrainFlags.Algae == 64 &&
                   (int)BattleTileTerrainFlags.Reefs == 128 &&
                   (int)BattleTileTerrainFlags.Turbulent == 256 &&
                   (int)BattleTileTerrainFlags.Fog == 512,
                "BattleTileTerrainFlags values must match IL BattleTileTypeFlag (09_enums.il.txt:428-441).");

            List<string>? unsetTags = BattleTacticalExplainability.DecodeTileTypeFlags(0);
            Assert(unsetTags != null && unsetTags.Count == 0,
                "Bitmask 0 (Unset) must return an empty tag list distinct from null.");

            List<string>? riverForest = BattleTacticalExplainability.DecodeTileTypeFlags(
                (int)(BattleTileTerrainFlags.River | BattleTileTerrainFlags.Forest));
            Assert(riverForest != null &&
                   riverForest.SequenceEqual(new[] { "River", "Forest" }, StringComparer.Ordinal),
                "River|Forest (6) must decode to [River, Forest].");

            List<string>? cityFog = BattleTacticalExplainability.DecodeTileTypeFlags(
                (int)(BattleTileTerrainFlags.City | BattleTileTerrainFlags.Fog));
            Assert(cityFog != null &&
                   cityFog.SequenceEqual(new[] { "City", "Fog" }, StringComparer.Ordinal),
                "City|Fog (520) must decode to [City, Fog].");

            List<string>? allKnown = BattleTacticalExplainability.DecodeTileTypeFlags(
                BattleTacticalExplainability.KnownTileTypeFlagMask);
            Assert(allKnown != null &&
                   allKnown.SequenceEqual(
                       new[] { "Regular", "River", "Forest", "City", "Ruin", "Coastal", "Algae", "Reefs", "Turbulent", "Fog" },
                       StringComparer.Ordinal),
                "Full KnownTileTypeFlagMask (1023) must decode all 10 flags in ascending bit order.");

            Assert(BattleTacticalExplainability.DecodeTileTypeFlags(null) == null,
                "Null flags must fail closed to null.");
            Assert(BattleTacticalExplainability.DecodeTileTypeFlags(-1) == null,
                "Negative flags must fail closed to null.");
            Assert(BattleTacticalExplainability.DecodeTileTypeFlags(1024) == null &&
                   BattleTacticalExplainability.DecodeTileTypeFlags(2 | 2048) == null,
                "Unknown high bits must fail closed to null instead of silently dropping flags.");
        });

        run("MR09-02: BattleArenaConfigKind classification matches IL GetMaximumRoundCount and DTO fields default null", () =>
        {
            Assert(BattleTacticalExplainability.AmbushMaxRoundCount == 3,
                "Ambush max round count must be exact IL constant 3.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(true, null, null) == "Ambush" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(true, true, 5) == "Ambush" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(true, false, 1) == "Ambush",
                "Ambush=true must always classify as Ambush regardless of naval/range.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, false, null) == "Ground" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, false, 4) == "Ground",
                "Ambush=false & Naval=false must classify as Ground.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 3) == "NavalHighRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 5) == "NavalHighRange",
                "Ambush=false & Naval=true & range >= 3 must classify as NavalHighRange.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 0) == "NavalLowRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 1) == "NavalLowRange" &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, 2) == "NavalLowRange",
                "Ambush=false & Naval=true & 0 <= range < 3 must classify as NavalLowRange.");

            Assert(BattleTacticalExplainability.ClassifyArenaConfigKind(null, false, 1) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(null, true, 3) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, null, 2) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, null) == null &&
                   BattleTacticalExplainability.ClassifyArenaConfigKind(false, true, -1) == null,
                "Unknown ambush/naval/naval-range inputs must fail closed to null.");

            var battleDefault = new BattleCompleteState();
            Assert(battleDefault.BattleArenaConfigKind == null && battleDefault.VisibleTileTerrainTags == null,
                "BattleCompleteState MR-09 fields must default to null.");

            var unitDefault = new BattleUnitDto();
            Assert(unitDefault.IsStealthUnit == null,
                "BattleUnitDto.IsStealthUnit must default to null.");

            var tileTagDefault = new BattleTileTerrainTagDto();
            Assert(tileTagDefault.TileIndex == -1 && tileTagDefault.RawTileTypeFlags == null && tileTagDefault.Tags == null,
                "BattleTileTerrainTagDto must retain native -1 sentinel and nullable flag/tag fields.");
        });

        run("MR09-03: State17SeenCount/LastState17SeenUtcMs exist, AutoAckBattleResult gates participant ack, and Order 137 stays locked to state 17", () =>
        {
            Type statsType = typeof(BattleAckShimStatsDto);
            Assert(statsType.GetProperty("State17SeenCount")?.PropertyType == typeof(long),
                "BattleAckShimStatsDto.State17SeenCount must be long.");
            Assert(statsType.GetProperty("LastState17SeenUtcMs")?.PropertyType == typeof(long?),
                "BattleAckShimStatsDto.LastState17SeenUtcMs must be nullable long?.");
            var freshStats = new BattleAckShimStatsDto();
            Assert(freshStats.State17SeenCount == 0L && freshStats.LastState17SeenUtcMs == null,
                "Fresh BattleAckShimStatsDto must start with State17SeenCount=0 and LastState17SeenUtcMs=null.");

            static BattleAckBattleSnapshot Snap(int state) => new BattleAckBattleSnapshot
            {
                BattleGuid = 9100UL,
                BattleState = state,
                CurrentRound = 2,
                MajorEmpires = new List<BattleAckEmpireSnapshot>
                {
                    new BattleAckEmpireSnapshot { EmpireIndex = 0, IsControlledByHuman = true, HasAcknowledged = false, IsParticipant = true },
                    new BattleAckEmpireSnapshot { EmpireIndex = 1, IsControlledByHuman = true, HasAcknowledged = false, IsParticipant = false }
                }
            };

            // Order 137 must NEVER be emitted in any state other than 17 (0..16, 18..20).
            for (int state = 0; state <= 20; state++)
            {
                if (state == BattleAckShimConstants.StateResultAcknowledge)
                    continue;
                var plan = BattleAckShimPlanner.Plan(
                    "g", "l",
                    new List<BattleAckBattleSnapshot> { Snap(state) },
                    new List<BattleAckSessionMemberSnapshot>(),
                    new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 },
                    5000L,
                    new Dictionary<BattleAckDedupKey, long>(),
                    new Dictionary<BattleAckOrderKey, long>(),
                    new Dictionary<BattleAckBattleStateKey, long>());
                Assert(!plan.Orders.Any(o => o.OrderId == BattleAckShimConstants.OrderIdResultAck),
                    $"Order 137 must never be planned in BattleState={state}.");
            }

            // AutoAckBattleResult=false holds participant (seat 0) at State 17 while non-participant (seat 1) acks immediately.
            var firstSeenHold = new Dictionary<BattleAckBattleStateKey, long>();
            var holdPlan = BattleAckShimPlanner.Plan(
                "g", "l",
                new List<BattleAckBattleSnapshot> { Snap(BattleAckShimConstants.StateResultAcknowledge) },
                new List<BattleAckSessionMemberSnapshot>(),
                new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = false, AutoAckBattleResultDelayMs = 0 },
                1000L,
                new Dictionary<BattleAckDedupKey, long>(),
                new Dictionary<BattleAckOrderKey, long>(),
                firstSeenHold);
            Assert(holdPlan.Orders.Count == 1 &&
                   holdPlan.Orders[0].OrderId == BattleAckShimConstants.OrderIdResultAck &&
                   holdPlan.Orders[0].EmpireIndex == 1,
                "AutoAckBattleResult=false must hold participant seat 0 at state 17 and ack non-participant seat 1.");

            // AutoAckBattleResult=true waits until elapsedMs >= AutoAckBattleResultDelayMs before acking participant seat 0.
            var firstSeenAuto = new Dictionary<BattleAckBattleStateKey, long>();
            var autoEarly = BattleAckShimPlanner.Plan(
                "g", "l",
                new List<BattleAckBattleSnapshot> { Snap(BattleAckShimConstants.StateResultAcknowledge) },
                new List<BattleAckSessionMemberSnapshot>(),
                new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 1500 },
                1000L,
                new Dictionary<BattleAckDedupKey, long>(),
                new Dictionary<BattleAckOrderKey, long>(),
                firstSeenAuto);
            Assert(autoEarly.Orders.Count == 1 && autoEarly.Orders[0].EmpireIndex == 1,
                "Participant seat 0 must wait for AutoAckBattleResultDelayMs (1500ms) before Order 137.");

            var autoDue = BattleAckShimPlanner.Plan(
                "g", "l",
                new List<BattleAckBattleSnapshot> { Snap(BattleAckShimConstants.StateResultAcknowledge) },
                new List<BattleAckSessionMemberSnapshot>(),
                new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 1500 },
                2500L,
                new Dictionary<BattleAckDedupKey, long>(),
                new Dictionary<BattleAckOrderKey, long>(),
                firstSeenAuto);
            Assert(autoDue.Orders.Count == 2 &&
                   autoDue.Orders.All(o => o.OrderId == BattleAckShimConstants.OrderIdResultAck),
                "AutoAckBattleResult=true must emit Order 137 for participant seat 0 once delay elapses in state 17.");

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("State17SeenCount = _state17SeenCount", StringComparison.Ordinal) &&
                   shim.Contains("LastState17SeenUtcMs = _lastState17SeenUtcMs", StringComparison.Ordinal) &&
                   shim.Contains("LoggedState17Entries", StringComparison.Ordinal) &&
                   shim.Contains("Observed state=17 (ResultAcknowledge)", StringComparison.Ordinal) &&
                   shim.Contains("item.BattleState != BattleAckShimConstants.StateResultAcknowledge", StringComparison.Ordinal) &&
                   !shim.Contains("OrderBattleUnitActionAcknowledge", StringComparison.Ordinal) &&
                   !shim.Contains("OrderBattleUnitActionServerAcknowledge", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must expose State 17 observability, keep 137 locked to state 17, and never emit 152/154.");
        });

        run("MR09-04: SurrenderOrders closes MR08 P2-4 with MustIncludeDemands lock detail, shortfall annotation, and Order 186 read-only note", () =>
        {
            string root = FindRepoRoot();
            string surrender = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SurrenderOrders.cs"));
            Assert(surrender.Contains("WinnerWarScore >= OverallDemandCost locks demands; adjust territories/submission instead", StringComparison.Ordinal) &&
                   surrender.Contains("if (existing.MustIncludeDemands==true)return Reject(demandsLocked);", StringComparison.Ordinal) &&
                   surrender.Contains("checkIssue=\"MustIncludeDemandsLocked\";", StringComparison.Ordinal) &&
                   surrender.Contains("OrderChangeSurrenderMoneyState (186)", StringComparison.Ordinal) &&
                   surrender.Contains("Assembly-CSharp", StringComparison.Ordinal) &&
                   surrender.Contains("NotEnoughWarScore: included cost", StringComparison.Ordinal) &&
                   surrender.Contains("BetterPropositionPossible: WinnerWarScore", StringComparison.Ordinal) &&
                   surrender.Contains("AppendWarScoreRejectionDetail(submitResult, existing)", StringComparison.Ordinal),
                "SurrenderOrders.cs must provide specific MustIncludeDemands lock error, shortfall/slack annotations, and Order 186 read-only IL/UI parity note.");
        });

        run("MR09-05: Battle stealth/terrain extraction wiring, line caps, and C# 7.3 hygiene hold across all MR-09 Alpha files", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            string turnFacts = Read("src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs");
            Assert(turnFacts.Contains("Battle.DetectionMap", StringComparison.Ordinal) &&
                   turnFacts.Contains("UnitTagAsAbility.Stealth (27)", StringComparison.Ordinal) &&
                   turnFacts.Contains("ReadVisibleTileTerrainTags(", StringComparison.Ordinal) &&
                   turnFacts.Contains("new[] { typeof(int) }", StringComparison.Ordinal) &&
                   turnFacts.Contains("sight.Visible.Contains(tile)", StringComparison.Ordinal) &&
                   turnFacts.Contains("BattleTacticalExplainability.DecodeTileTypeFlags(", StringComparison.Ordinal),
                "BattleTurnFacts.cs must document DetectionMap stealth check and gate BattleTile.TileType strictly to visible & sight-visible tiles.");

            string reportFacts = Read("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs");
            Assert(reportFacts.Contains("UnitTagAsAbility.Stealth (27)", StringComparison.Ordinal) &&
                   reportFacts.Contains("Battle.DetectionMap", StringComparison.Ordinal) &&
                   reportFacts.Contains("IsStealthUnit = row.IsStealth", StringComparison.Ordinal) &&
                   reportFacts.Contains("BattleTacticalExplainability.ClassifyArenaConfigKind(", StringComparison.Ordinal) &&
                   reportFacts.Contains("ResolveProvenVisibleMaxAttackRange(", StringComparison.Ordinal) &&
                   reportFacts.Contains("BattleReportL1Reader.ReadVisibleTileTerrainTags(", StringComparison.Ordinal),
                "BattleReportFacts.cs must populate BattleArenaConfigKind, VisibleTileTerrainTags, and viewer-safe IsStealthUnit with DetectionMap documentation.");

            var lineCaps = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["src/HumankindArena.Contracts/MilitaryCombatModels.cs"] = 1000,
                ["src/HumankindArena.Contracts/BattleAckShimModels.cs"] = 550,
                ["src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs"] = 960,
                ["src/HumankindLLMBridge/Extractors/BattleTurnFacts.cs"] = 1000,
                ["src/HumankindLLMBridge/Extractors/BattleReportFacts.cs"] = 950,
                ["src/HumankindLLMBridge/Orders/SurrenderOrders.cs"] = 1000
            };

            foreach (var kv in lineCaps)
            {
                string raw = Read(kv.Key);
                int lines = raw.Split('\n').Length;
                Assert(lines <= kv.Value, $"{kv.Key} exceeds line cap {kv.Value} (got {lines}).");
                string code = StripCommentsAndStrings(raw);
                string noComments = StripComments(raw);
                Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal),
                    $"{kv.Key} must not use float.IsFinite on net472/netstandard2.0.");
                Assert(!code.Contains("is not ", StringComparison.Ordinal),
                    $"{kv.Key} must not use C# 9 'is not' pattern.");
                Assert(!Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                       !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{"),
                    $"{kv.Key} must remain strict C# 7.3 compatible.");
                Assert(!Regex.IsMatch(noComments, @"\?\?\s*(-1[fmdL]?|0UL|0L|0u|0[fmd]?|true|false)\b|\.GetValueOrDefault\(\)"),
                    $"{kv.Key} must not introduce null-coalescing sentinels or GetValueOrDefault().");
            }
        });
    }
}
