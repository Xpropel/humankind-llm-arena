using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Military Air &amp; Operations tests:
/// - BF#5: LiveMovementPanel annotates viewer-visible candidate water hexes with ShallowWater (Safe) vs
///   DeepWater (AtHighSea / LostAtSea risk) matching SR09 IL and post-move army flags, without leaking fogged tiles.
/// - T420 air/missile/nuclear readiness: FieldOperationsPanel surfaces nuclear_strike orders, exact unit selector
///   templates, distinct effects and readiness selectors, and footer docs across air overview and squadron detail panels.
/// </summary>
public static class SR07MilAirOpsTests
{
    private const int Width = 10, Height = 5, Seat = 0, Turn = 420, Frame = 900;

    public static void Register(Action<string, Action> run)
    {
        run("SR37 sea ratios distinguish aggregate status, roster exposure and minimum timer",()=>{
            var v=BuildFleetView(true,0,0);v.Meta.SeatObservationSequence=74;v.Meta.BridgeVersion=ArenaRelease.Current;
            var a=v.Military.OwnArmies.Single();a.IsOnWater=false;a.IsLostAtSea=false;
            a.OwnCondition=new(){OwnRosterVerified=true};
            a.Units[0].OwnCondition=new(){LostAtSeaDamageRatio=1,TurnsBeforeDyingInDeepWater=0};
            a.Units.Add(new(){UnitGuid=102,MovementRatio=1,MovementRatioExact=1,
                OwnCondition=new(){LostAtSeaDamageRatio=.25f,TurnsBeforeDyingInDeepWater=3}});
            a.UnitsTotalCount=2;
            string detail=OwnSeaReadout.Describe(v,a);
            Assert(detail.Contains("IsLostAtSea=False") && detail.Contains("current army LostAtSeaDamageRatio=0") &&
                detail.Contains("TurnsBeforeDyingInDeepWater=0") && detail.Contains("101=1/0, 102=0.25/3") &&
                detail.Contains("no spare damage ticks") && !detail.Contains("penalty only"),"unsafe aggregate "+detail);
            string range=QueryRange(v,[3],out bool ok);
            Assert(ok && range.Contains("101=1/0, 102=0.25/3") && !range.Contains("move-speed penalty only"),"water range "+range);
            Assert(!QueryRange(v,[1],out _).Contains("Sea risk F"),"land-only list");
            a.IsLostAtSea=true;a.LostAtSeaDamageRatio=.625f;
            a.Units[1].OwnCondition!.LostAtSeaDamageRatio=null;
            a.Units[1].OwnCondition!.TurnsBeforeDyingInDeepWater=null;
            string next=OwnSeaReadout.Describe(v,a);
            Assert(next.Contains("IsLostAtSea=True") && next.Contains("LostAtSeaDamageRatio=0.625") &&
                next.Contains("102=unknown/unknown"),"missing data "+next);
        });
        run("SR37 sea risk does not show private unit values outside a unique own roster",()=>{
            for(int i=0;i<15;i++){
                var v=BuildFleetView(true,0,0);v.Meta.SeatObservationSequence=74;v.Meta.BridgeVersion=ArenaRelease.Current;
                var a=v.Military.OwnArmies.Single();a.OwnCondition=new(){OwnRosterVerified=true};
                a.Units[0].OwnCondition=new(){LostAtSeaDamageRatio=1,TurnsBeforeDyingInDeepWater=0};
                switch(i){
                    case 0:v.Meta.SeatObservationSequence=null;break;
                    case 1:v.Meta.EmpireIndex=3;break;
                    case 2:v.Meta.LoadId="";break;
                    case 3:v.Meta.GameId="";break;
                    case 4:v.Meta.WorldSeed=3;break;
                    case 5:v.Meta.BridgeVersion="0.6.19";break;
                    case 6:v.UnavailableSections.Add("Military");break;
                    case 7:a.OwnerEmpireIndex=3;break;
                    case 8:a.OwnCondition.OwnRosterVerified=false;break;
                    case 9:a.UnitsTotalCount=0;break;
                    case 10:a.Units[0].UnitGuid=0;break;
                    case 11:v.Military.OwnArmies.Add(a);break;
                    case 12:v.Military.OwnArmies.Add(new(){ArmyGuid=2345,Units=a.Units});break;
                    case 13:v.Military.OwnArmies.Clear();break;
                    case 14:a.Units.Add(a.Units[0]);a.UnitsTotalCount=2;break;
                }
                Assert(OwnSeaReadout.Describe(v,a)=="","foreign roster "+i);
            }
        });
        run("SR07-MAO-1 (BF#5): range: annotates LiveVisible ShallowWater/DeepWater/Water safety tags aligned with SR09 IL", () =>
        {
            var view = BuildFleetView(canLostAtSea: true, turnsLeft: 2, dmgRatio: 0.25f);
            string output = QueryRange(view, [1, 2, 3, 4, 5], out bool ok);
            Assert(ok, $"Expected succeeded range output:\n{output}");
            Assert(output.Contains("(1,0)", StringComparison.Ordinal) &&
                   !output.Contains("(1,0)[", StringComparison.Ordinal) &&
                   output.Contains("(2,0)[ShallowWater:Safe]", StringComparison.Ordinal) &&
                   output.Contains("(4,0)[ShallowWater:Safe]", StringComparison.Ordinal) &&
                   output.Contains("(3,0)[DeepWater:AtHighSea/LostAtSea]", StringComparison.Ordinal) &&
                   output.Contains("(5,0)[Water]", StringComparison.Ordinal),
                $"Candidate water-safety tags mismatch:\n{output}");
            Assert(output.Contains("Water safety: ShallowWater (Safe)=2, DeepWater (AtHighSea / LostAtSea risk)=1, OtherWater=1", StringComparison.Ordinal) &&
                   output.Contains("current DeepWaterTurnsLeft=2", StringComparison.Ordinal) &&
                   output.Contains("attrition=25%/t", StringComparison.Ordinal),
                $"Water safety summary mismatch:\n{output}");

            // CanLostAtSea=false reports DeepWater without LostAtSea alarm.
            var oceanSafe = BuildFleetView(canLostAtSea: false, turnsLeft: null, dmgRatio: null);
            string safeOut = QueryRange(oceanSafe, [2, 3], out bool safeOk);
            Assert(safeOk &&
                   safeOut.Contains("(2,0)[ShallowWater:Safe]", StringComparison.Ordinal) &&
                   safeOut.Contains("(3,0)[DeepWater]", StringComparison.Ordinal) &&
                   !safeOut.Contains("AtHighSea/LostAtSea", StringComparison.Ordinal) &&
                   !safeOut.Contains("LostAtSea risk", StringComparison.Ordinal) &&
                   safeOut.Contains("CanLostAtSea=False", StringComparison.Ordinal),
                $"CanLostAtSea=false must not label DeepWater as LostAtSea risk:\n{safeOut}");

            // The army aggregate covers an active status only. A land army
            // can show zero while individual units have positive ratios.
            var zeroSummary = BuildFleetView(canLostAtSea: true, turnsLeft: int.MaxValue, dmgRatio: 0f);
            string zeroOut = QueryRange(zeroSummary, [3], out bool valid);
            Assert(valid && zeroOut.Contains("(3,0)[DeepWater:AtHighSea/LostAtSea]") &&
                zeroOut.Contains("current army LostAtSeaDamageRatio=0, crossing risk still applies") &&
                !zeroOut.Contains("move-speed penalty only") && !zeroOut.Contains("current DeepWaterTurnsLeft="),
                $"Unmeasured future crossing:\n{zeroOut}");

            // Land-only stops omit Water safety summary.
            string landOut = QueryRange(view, [1], out bool landOk);
            Assert(landOk && !landOut.Contains("Water safety:", StringComparison.Ordinal),
                $"Land-only range must omit Water safety line:\n{landOut}");

            // Fogged deep-water hex fails closed (no hidden-tile leak).
            string fogOut = QueryRange(view, [6], out bool fogOk);
            Assert(!fogOk && !fogOut.Contains("(6,0)", StringComparison.Ordinal),
                $"Fogged tile 6 must be rejected by range: safety check:\n{fogOut}");
        });

        run("SR07-MAO-2 (T420 readiness): military/air and squadron detail panels distinguish effects from readiness", () =>
        {
            var view = BuildNuclearAirView();
            string airOverview = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airOverview.Contains("nuclear_strike", StringComparison.Ordinal) &&
                   airOverview.Contains("Orders: disband, nuclear_strike", StringComparison.Ordinal) &&
                   airOverview.Contains("(`air_strike`|`missile_strike`|`nuclear_strike`)", StringComparison.Ordinal),
                $"military/air overview must surface nuclear_strike orders and footer:\n{airOverview}");

            string sqDetail = EnginePanelInspector.InspectPanel(view, "military", "squadron:9001");
            Assert(sqDetail.Contains("nuclear_strike · exactly one ID per selection", StringComparison.Ordinal) &&
                   sqDetail.Contains("Matching unitId values [5001]", StringComparison.Ordinal) &&
                   sqDetail.Contains("bombard:nuclear_strike:9001:<unitId>:<x>:<y> estimates effects.", StringComparison.Ordinal) &&
                   sqDetail.Contains("nuclear:9001:<x>,<y> checks readiness. Both require LiveVisible.", StringComparison.Ordinal) &&
                   !sqDetail.Contains("Blast preview: nuclear:", StringComparison.Ordinal),
                $"squadron:9001 detail must distinguish effects from readiness:\n{sqDetail}");
            var help = System.Text.Json.JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties")
                .GetProperty("tab").GetProperty("description").GetString()!;
            Assert(help.Contains("bombard:<op>:<sourceId>:<unitIds>:<x>,<y> (own strategic IDs, LiveVisible).") &&
                   help.Contains("Battles use own tactical IDs and battle-visible cells."),
                "A battle selector cannot supply strategic sight or formation IDs.");

            // Multi-squadron compact view also lists nuclear_strike on the compact summary line.
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9002UL, OwnerEmpireIndex = Seat, TileIndex = 2, Column = 2, Row = 0,
                SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true, MovementRatio = 1f, MovementRatioExact = 1m,
                IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 5002UL, DefinitionName = "AirUnit_Fighter", HealthRatio = 1f, MovementRatio = 1f, OwnAbilityTags = new List<string> { "AirStrike" } }
                }
            });
            string multiAir = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(multiAir.Contains("Orders: disband, nuclear_strike", StringComparison.Ordinal) &&
                   multiAir.Contains("Orders: disband, air_strike", StringComparison.Ordinal),
                $"Compact multi-squadron military/air must list nuclear_strike and air_strike:\n{multiAir}");
            string other = EnginePanelInspector.InspectPanel(view, "military", "squadron:9002");
            Assert(other.Contains("Preview selector bombard:air_strike:9002:<unitId>:<x>:<y>.") &&
                !other.Contains("checks readiness."), "A different operation inherited the readiness hint.");
        });

        run("R314 military preview refuses unconfirmed sight before any query in ordinary and reply windows", () =>
        {
            const string expected = "ERROR [CombatPreviewOutOfScope]: Tile `2` is not confirmed LiveVisible on your map. " +
                "No range or target check ran. Omit the tile for unit readiness only.";
            foreach (var state in new[] { "Detected", "ExploredFogged", "missing", "partial", "misplaced" })
            {
                var v = BuildNuclearAirView();
                var hex = v.Map.ExploredHexTiles.Single(h => h.TileIndex == 2);
                hex.DistrictName = "SyntheticHiddenDistrict";
                if (state == "missing") v.Map.ExploredHexTiles.Remove(hex);
                else if (state == "partial") v.Map.HexTilesIncluded = false;
                else if (state == "misplaced") hex.Column++;
                else hex.VisibilityState = state;
                foreach (bool reply in new[] { false, true })
                foreach (string id in new[] { "nuclear:9001:2,0", "nuclear:9001:2" })
                {
                    var read = LiveCombatPreviewPanel.ReadAsync(v, Seat, Turn, "military", id, null,
                        (_, _, _) => throw new InvalidOperationException("Unexpected preview query."),
                        CancellationToken.None, replyOnly: reply).GetAwaiter().GetResult();
                    Assert(!read.Succeeded && read.ErrorCode == "CombatPreviewOutOfScope" &&
                        read.TargetKey == "military" && read.Feedback == expected && read.Feedback.Length <= 180 &&
                        read.AuditedActions.Count == 0 && ReferenceEquals(v, read.UpdatedView),
                        "The refusal must disclose no district, cause, target or range verdict.");
                }
            }
        });

        run("R314 military preview checks the squadron first and keeps successful reads separate", () =>
        {
            var v = BuildNuclearAirView();
            int queries = 0;
            ToolProcessOutcome Read(string selector) => LiveCombatPreviewPanel.ReadAsync(v, Seat, Turn,
                "military", selector, null, (q, _, _) =>
                {
                    queries++;
                    Assert(q.SquadronGuid == 9001UL && q.Viewer == Seat && q.Turn == Turn &&
                        q.TileIndex is null or 2, "Unexpected request identity.");
                    return Task.FromResult<NativeCombatQueryResponse?>(new()
                    {
                        Selection = q, SandboxFrame = Frame, Succeeded = true, RequestStatus = "Ok",
                        NuclearReadiness = new()
                        {
                            SquadronGuid = 9001UL,
                            Units = [new() { UnitGuid = 5001UL, CanLaunch = true, FailureFlags = "None" }],
                            TargetTileIndex = q.TileIndex,
                            TargetExists = q.TileIndex.HasValue ? false : null,
                            CanStrikeTarget = q.TileIndex.HasValue ? false : null,
                            TargetFailureFlags = q.TileIndex.HasValue ? "NoTargetOnTile" : null
                        }
                    });
                }, CancellationToken.None, replyOnly: true).GetAwaiter().GetResult();
            var live = Read("nuclear:9001:2,0");
            Assert(queries == 1 && live.Succeeded && live.AuditedActions.Count == 0 &&
                live.Feedback.Contains("NoTargetOnTile") && !live.Feedback.Contains("No range or target check ran."),
                "A confirmed visible tile with no target must preserve the native reading.");
            v.Map.HexTilesIncluded = false;
            var roster = Read("nuclear:9001");
            Assert(queries == 2 && roster.Succeeded && roster.AuditedActions.Count == 0 &&
                roster.Feedback.Contains("CanLaunch=`true`") && !roster.Feedback.Contains("Target Tile Check"),
                "A readiness-only read must not require a tile or supply a target result.");
            Assert(Read("nuclear:5001:2,0").Feedback.Contains("Own squadron `5001`"),
                "A unit ID was treated as a squadron.");
            var squad = v.Military.OwnSquadrons.Single();
            squad.OwnerEmpireIndex = 1;
            var foreign = Read("nuclear:9001:2,0");
            squad.OwnerEmpireIndex = Seat;
            v.Military.OwnSquadrons.Add(squad);
            var duplicate = Read("nuclear:9001:2,0");
            Assert(queries == 2 && !foreign.Succeeded && !duplicate.Succeeded &&
                foreign.Feedback == duplicate.Feedback && foreign.Feedback.Contains("Own squadron `9001`") &&
                !foreign.Feedback.Contains("LiveVisible"), "A roster failure gave a tile verdict.");
        });

        run("SR07-MAO-3: Modified and created SR-07 files obey pure LF, zero BOM, <=1000L, balanced braces, and strict hygiene", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.Orchestrator/Tools/LiveMovementPanel.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/SR07MilAirOpsTests.cs"
            };
            foreach (string rel in files)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= 1000, $"{rel} has {lines} lines (>1000).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\("),
                    rel + " violates strict hygiene gate.");
            }
        });
    }

    private static string QueryRange(EmpireCompleteHumanView view, int[] stops, out bool succeeded)
    {
        var outcome = LiveMovementPanel.ReadAsync(
            view, Seat, Turn, "range:24996:2", null,
            (q, _) => Task.FromResult<MovementRange?>(new MovementRange
            {
                Selection = q, SandboxFrame = Frame, RequestStatus = "Completed",
                PathResultStatus = "Success", VisibleStops = stops.ToList()
            }),
            CancellationToken.None).GetAwaiter().GetResult();
        succeeded = outcome.Succeeded;
        return outcome.Feedback;
    }

    private static EmpireCompleteHumanView BuildFleetView(bool canLostAtSea, int? turnsLeft, float? dmgRatio)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                WorldWidth = Width, WorldHeight = Height,
                GameId = "offline-sr07-mao", LoadId = "local", IsAlive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
        };
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible", IsWater = true, MovementType = "ShallowWater" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible", IsWater = false, MovementType = "Land" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2, Column = 2, Row = 0, VisibilityState = "LiveVisible", IsWater = true, MovementType = "ShallowWater" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 3, Column = 3, Row = 0, VisibilityState = "LiveVisible", IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 4, Column = 4, Row = 0, VisibilityState = "LiveVisible", IsWater = true, TerrainType = "TerrainType_CoastalWater" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible", IsWater = true, MovementType = "Water" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 6, Column = 6, Row = 0, VisibilityState = "ExploredFogged", IsWater = true, MovementType = "DeepWater", TerrainType = "TerrainType_Ocean" });
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = 24996UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
            State = "Idle", IsOnWater = true, IsLocked = false, MovementSpeed = 4f,
            CanLostAtSea = canLostAtSea, TurnsBeforeDyingInDeepWater = turnsLeft, LostAtSeaDamageRatio = dmgRatio,
            UnitsTotalCount = 1,
            Units = new List<UnitCompleteState> { new() { UnitGuid = 101UL, MovementRatio = 1f, MovementRatioExact = 1m } }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildNuclearAirView()
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                WorldWidth = Width, WorldHeight = Height,
                GameId = "offline-sr07-nuke", LoadId = "local", IsAlive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
        };
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 2, Column = 2, Row = 0, VisibilityState = "LiveVisible" });
        view.Military.OwnSquadrons.Add(new SquadronCompleteState
        {
            SquadronGuid = 9001UL, OwnerEmpireIndex = Seat, TileIndex = 1, Column = 1, Row = 0,
            SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true, MovementRatio = 1f, MovementRatioExact = 1m,
            IsLockedByBattle = false, IsLockedByAirStrike = false,
            Units = new List<UnitCompleteState>
            {
                new()
                {
                    UnitGuid = 5001UL, DefinitionName = "AirUnit_Era6_ThermonuclearMissile",
                    HealthRatio = 1f, MovementRatio = 1f, OwnAbilityTags = new List<string> { "NuclearStrike" }
                }
            }
        });
        return view;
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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR07-MilAirOps assertion failed: " + message);
    }
}
