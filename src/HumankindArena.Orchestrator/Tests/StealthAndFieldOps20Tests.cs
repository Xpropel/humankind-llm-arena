using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class StealthAndFieldOps20Tests
{
    private const int Seat = 0;
    private const int Turn = 88;
    private const int BaseFrame = 400;
    private const int WorldWidth = 20;
    private const int WorldHeight = 20;
    private const string GameId = "stealth-ops-20";
    private const string LoadId = "load-stealth-20";

    private const ulong OwnArmyGuid = 501UL;
    private const ulong OwnUnitGuid = 601UL;
    private const ulong ForeignArmyGuid = 901UL;

    private const int ExploredTerritoryIndex = 3;
    private const int OwnArmyTile = 24;       // (4,1) LiveVisible, own army
    private const int EmptyVisibleTile = 25;  // (5,1) LiveVisible, empty (or stealthed enemy)
    private const int ForeignArmyTile = 26;   // (6,1) LiveVisible, visible foreign army
    private const int FoggedTile = 27;        // (7,1) ExploredFogged

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(StealthAndFieldOps20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string StripCSharpComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c).Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static EmpireCompleteHumanView BuildView(
        int frame = BaseFrame,
        string bridgeVersion = "0.6.20",
        bool includeVisibleForeignArmy = true,
        bool setForeignHexArmyGuid = true)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = bridgeVersion,
                GameId = GameId,
                LoadId = LoadId,
                Turn = Turn,
                SandboxFrame = frame,
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight,
                EmpireIndex = Seat,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = Seat, IsSelf = true },
                    new() { EmpireIndex = 1, IsSelf = false }
                }
            }
        };

        view.Map.HexTilesIncluded = true;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = ExploredTerritoryIndex,
            OwnerEmpireIndex = 1
        });

        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = OwnArmyTile,
            Column = OwnArmyTile % WorldWidth,
            Row = OwnArmyTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "LiveVisible",
            VisibleArmyGuid = OwnArmyGuid
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = EmptyVisibleTile,
            Column = EmptyVisibleTile % WorldWidth,
            Row = EmptyVisibleTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "LiveVisible",
            VisibleArmyGuid = 0UL
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = ForeignArmyTile,
            Column = ForeignArmyTile % WorldWidth,
            Row = ForeignArmyTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "LiveVisible",
            VisibleArmyGuid = includeVisibleForeignArmy && setForeignHexArmyGuid ? ForeignArmyGuid : 0UL
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FoggedTile,
            Column = FoggedTile % WorldWidth,
            Row = FoggedTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            VisibilityState = "ExploredFogged",
            VisibleArmyGuid = 0UL
        });

        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = OwnArmyGuid,
            OwnerEmpireIndex = Seat,
            TileIndex = OwnArmyTile,
            Column = OwnArmyTile % WorldWidth,
            Row = OwnArmyTile / WorldWidth,
            TerritoryIndex = ExploredTerritoryIndex,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = OwnUnitGuid, DefinitionName = "Unit_Era5_Spy" }
            }
        });

        if (includeVisibleForeignArmy)
        {
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = ForeignArmyGuid,
                OwnerEmpireIndex = 1,
                TileIndex = ForeignArmyTile,
                Column = ForeignArmyTile % WorldWidth,
                Row = ForeignArmyTile / WorldWidth,
                TerritoryIndex = ExploredTerritoryIndex
            });
        }

        return view;
    }

    private static NativeCombatQueryRequest MakeReq(string kind) => new()
    {
        Viewer = Seat,
        GameId = GameId,
        LoadId = LoadId,
        Turn = Turn,
        Kind = kind
    };

    internal static void Run(Action<string, Action> run)
    {
        run("StealthOps20-1: CombatPreviewChecks rejects ArmyDecoy candidate hexes and invisible TrackArmy/DisorganizeArmy candidates while accepting withheld/empty ArmyDecoy and visible targets", () =>
        {
            var before = BuildView(frame: BaseFrame);
            var after = BuildView(frame: BaseFrame + 1);
            var req = MakeReq(CombatPreviewChecks.InfiltrationCandidatesKind);
            req.ArmyGuid = OwnArmyGuid;
            req.TerritoryIndex = ExploredTerritoryIndex;

            NativeCombatQueryResponse MakeCandResp(params InfiltrationActionCandidatesDto[] actions) => new()
            {
                Selection = req,
                SandboxFrame = BaseFrame + 1,
                Succeeded = true,
                RequestStatus = "Completed",
                InfiltrationCandidates = new InfiltrationCandidatesPreviewDto
                {
                    ArmyGuid = OwnArmyGuid,
                    TargetTerritoryIndex = ExploredTerritoryIndex,
                    Actions = new List<InfiltrationActionCandidatesDto>(actions)
                }
            };

            // (a) Non-empty ArmyDecoy candidate tile MUST be rejected (closes 6-hex radar exploit)
            foreach (string decoyName in new[] { "ArmyDecoy", "armydecoy", "army_decoy", "create_army_decoy" })
            {
                var leaked = MakeCandResp(new InfiltrationActionCandidatesDto
                {
                    ActionType = decoyName,
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = EmptyVisibleTile, Column = EmptyVisibleTile % WorldWidth, Row = EmptyVisibleTile / WorldWidth }
                    }
                });
                Assert(!CombatPreviewChecks.SafeResponse(before, after, req, leaked),
                    $"InfiltrationCandidates with non-empty {decoyName} tiles must fail SafeResponse.");
            }

            // (b) Empty ArmyDecoy row is accepted alongside valid visible non-decoy actions
            var emptyDecoy = MakeCandResp(
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "WatchCity",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = EmptyVisibleTile, Column = EmptyVisibleTile % WorldWidth, Row = EmptyVisibleTile / WorldWidth }
                    }
                },
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "TrackArmy",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = ForeignArmyTile, Column = ForeignArmyTile % WorldWidth, Row = ForeignArmyTile / WorldWidth }
                    }
                },
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "ArmyDecoy",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>()
                });
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, emptyDecoy),
                "Withheld/empty ArmyDecoy alongside valid visible non-decoy actions must pass SafeResponse.");

            // (c) Omitted ArmyDecoy row with valid WatchCity + TrackArmy + DisorganizeArmy passes
            var withheldDecoy = MakeCandResp(
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "WatchCity",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = EmptyVisibleTile, Column = EmptyVisibleTile % WorldWidth, Row = EmptyVisibleTile / WorldWidth }
                    }
                },
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "TrackArmy",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = ForeignArmyTile, Column = ForeignArmyTile % WorldWidth, Row = ForeignArmyTile / WorldWidth }
                    }
                },
                new InfiltrationActionCandidatesDto
                {
                    ActionType = "DisorganizeArmy",
                    CandidateTiles = new List<InfiltrationCandidateTileDto>
                    {
                        new() { TileIndex = ForeignArmyTile, Column = ForeignArmyTile % WorldWidth, Row = ForeignArmyTile / WorldWidth }
                    }
                });
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, withheldDecoy),
                "InfiltrationCandidates omitting ArmyDecoy with visible targets must pass SafeResponse.");

            // (d) TrackArmy/DisorganizeArmy candidate on empty/stealthed tile or own-army tile MUST be rejected
            foreach (string op in new[] { "TrackArmy", "DisorganizeArmy" })
            {
                var emptyTarget = MakeCandResp(new InfiltrationActionCandidatesDto
                {
                    ActionType = op,
                    CandidateTiles = new List<InfiltrationCandidateTileDto> { new() { TileIndex = EmptyVisibleTile } }
                });
                Assert(!CombatPreviewChecks.SafeResponse(before, after, req, emptyTarget),
                    $"{op} candidate tile without a visible foreign army must fail SafeResponse.");

                var ownTarget = MakeCandResp(new InfiltrationActionCandidatesDto
                {
                    ActionType = op,
                    CandidateTiles = new List<InfiltrationCandidateTileDto> { new() { TileIndex = OwnArmyTile } }
                });
                Assert(!CombatPreviewChecks.SafeResponse(before, after, req, ownTarget),
                    $"{op} candidate tile occupied by own army must fail SafeResponse.");
            }

            // (e) Foreign army disappearing in after view must fail SafeResponse
            var afterStealthed = BuildView(frame: BaseFrame + 1, includeVisibleForeignArmy: false);
            Assert(!CombatPreviewChecks.SafeResponse(before, afterStealthed, req, withheldDecoy),
                "TrackArmy/DisorganizeArmy candidate whose target disappeared in after must fail SafeResponse.");
        });

        run("StealthOps20-2: CombatPreviewChecks rejects Mode B TrackArmy/DisorganizeArmy effects without a visible foreign army (empty and stealthed tiles indistinguishable)", () =>
        {
            var before = BuildView(frame: BaseFrame);
            var after = BuildView(frame: BaseFrame + 1);

            NativeCombatQueryRequest MakeFxReq(string infType, int tile, ulong? unitGuid = null)
            {
                var r = MakeReq(CombatPreviewChecks.InfiltrationEffectsKind);
                r.ArmyGuid = OwnArmyGuid;
                r.UnitGuid = unitGuid;
                r.InfiltrationType = infType;
                r.TileIndex = tile;
                return r;
            }

            NativeCombatQueryResponse MakeFxResp(NativeCombatQueryRequest r) => new()
            {
                Selection = r,
                SandboxFrame = BaseFrame + 1,
                Succeeded = true,
                RequestStatus = "Completed",
                InfiltrationEffects = new InfiltrationEffectsPreviewDto
                {
                    InfiltrationInfoIndex = null,
                    InfiltrationType = r.InfiltrationType,
                    ArmyGuid = r.ArmyGuid,
                    UnitGuid = r.UnitGuid,
                    TileIndex = r.TileIndex,
                    Effects = "Applies army infiltration effect."
                }
            };

            foreach (string op in new[] { "TrackArmy", "DisorganizeArmy" })
            {
                // Empty visible tile (indistinguishable from stealthed enemy tile) MUST fail
                var emptyReq = MakeFxReq(op, EmptyVisibleTile, OwnUnitGuid);
                Assert(!CombatPreviewChecks.SafeResponse(before, after, emptyReq, MakeFxResp(emptyReq)),
                    $"Mode B {op} on tile with no VisibleForeignArmies entry must fail SafeResponse.");

                // Identical fail-closed OutOfScope response with zero payloads passes SafeResponse
                var failClosed = new NativeCombatQueryResponse
                {
                    Selection = emptyReq,
                    SandboxFrame = BaseFrame,
                    Succeeded = false,
                    RequestStatus = "OutOfScope"
                };
                Assert(CombatPreviewChecks.SafeResponse(before, after, emptyReq, failClosed),
                    $"Mode B {op} clean OutOfScope failure must pass SafeResponse.");

                // Own army tile MUST fail
                var ownReq = MakeFxReq(op, OwnArmyTile);
                Assert(!CombatPreviewChecks.SafeResponse(before, after, ownReq, MakeFxResp(ownReq)),
                    $"Mode B {op} on own army tile must fail SafeResponse.");

                // Fogged tile MUST fail
                var fogReq = MakeFxReq(op, FoggedTile);
                Assert(!CombatPreviewChecks.SafeResponse(before, after, fogReq, MakeFxResp(fogReq)),
                    $"Mode B {op} on fogged tile must fail SafeResponse.");

                // Visible foreign army tile MUST pass
                var foeReq = MakeFxReq(op, ForeignArmyTile, OwnUnitGuid);
                Assert(CombatPreviewChecks.SafeResponse(before, after, foeReq, MakeFxResp(foeReq)),
                    $"Mode B {op} on tile occupied by visible foreign army must pass SafeResponse.");

                // Foreign army gone in after (re-stealthed or moved) MUST fail
                var afterGone = BuildView(frame: BaseFrame + 1, includeVisibleForeignArmy: false);
                Assert(!CombatPreviewChecks.SafeResponse(before, afterGone, foeReq, MakeFxResp(foeReq)),
                    $"Mode B {op} must fail SafeResponse when target foreign army is absent in after.");

                // 0.6.20 view missing HexTileCompleteState.VisibleArmyGuid MUST fail closed
                var missingHexGuid = BuildView(frame: BaseFrame + 1, bridgeVersion: "0.6.20", includeVisibleForeignArmy: true, setForeignHexArmyGuid: false);
                Assert(!CombatPreviewChecks.SafeResponse(before, missingHexGuid, foeReq, MakeFxResp(foeReq)),
                    $"Mode B {op} on 0.6.20 view with zero HexTileCompleteState.VisibleArmyGuid must fail SafeResponse.");

                // Legacy 0.6.17 view omitting VisibleArmyGuid still requires a unique VisibleForeignArmies row
                var legacyBefore = BuildView(frame: BaseFrame, bridgeVersion: "0.6.17", includeVisibleForeignArmy: true, setForeignHexArmyGuid: false);
                var legacyAfter = BuildView(frame: BaseFrame + 1, bridgeVersion: "0.6.17", includeVisibleForeignArmy: true, setForeignHexArmyGuid: false);
                Assert(CombatPreviewChecks.SafeResponse(legacyBefore, legacyAfter, foeReq, MakeFxResp(foeReq)),
                    $"Legacy 0.6.17 Mode B {op} with unique VisibleForeignArmies entry at tile must remain compatible.");
                Assert(!CombatPreviewChecks.SafeResponse(legacyBefore, legacyAfter, emptyReq, MakeFxResp(emptyReq)),
                    $"Legacy 0.6.17 Mode B {op} on empty tile without VisibleForeignArmies entry must fail SafeResponse.");
            }

            // Non-army infiltration (WatchCity) on a visible tile with no foreign army still passes
            var watchReq = MakeFxReq("WatchCity", EmptyVisibleTile);
            Assert(CombatPreviewChecks.SafeResponse(before, after, watchReq, MakeFxResp(watchReq)),
                "Mode B WatchCity on live-visible tile without foreign army must remain accepted.");
        });

        run("StealthOps20-3: Static source guard on CombatAndAirPreviews.Operations.cs and CombatPreviewChecks.cs proves ArmyDecoy withholding and pre-CurrentModeB gating", () =>
        {
            string root = FindRepoRoot();
            string opsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "CombatAndAirPreviews.Operations.cs");
            string checksPath = Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "CombatPreviewChecks.cs");

            int opsLines = File.ReadAllLines(opsPath).Length;
            int checksLines = File.ReadAllLines(checksPath).Length;
            Assert(opsLines > 0 && opsLines <= 980, $"CombatAndAirPreviews.Operations.cs exceeds 980 lines ({opsLines}).");
            Assert(checksLines > 0 && checksLines <= 980, $"CombatPreviewChecks.cs exceeds 980 lines ({checksLines}).");

            string opsCode = StripCSharpComments(File.ReadAllText(opsPath));
            string checksCode = StripCSharpComments(File.ReadAllText(checksPath));

            // Isolate InspectInfiltrationCandidatesPreview and InspectInfiltrationEffectsPreview bodies
            int candStart = opsCode.IndexOf("InspectInfiltrationCandidatesPreview(", StringComparison.Ordinal);
            int fxStart = opsCode.IndexOf("InspectInfiltrationEffectsPreview(", StringComparison.Ordinal);
            int stealthStart = opsCode.IndexOf("InspectStealthRegenPreview(", StringComparison.Ordinal);
            Assert(candStart > 0 && fxStart > candStart && stealthStart > fxStart,
                "Could not locate InspectInfiltrationCandidatesPreview / InspectInfiltrationEffectsPreview in CombatAndAirPreviews.Operations.cs.");

            string candBody = opsCode.Substring(candStart, fxStart - candStart);
            int decoySkipIdx = candBody.IndexOf("infType == InfiltrationType.ArmyDecoy", StringComparison.Ordinal);
            int rawTilesIdx = candBody.IndexOf("req.CandidatesPerAction[actionIdx]", StringComparison.Ordinal);
            Assert(decoySkipIdx > 0 && rawTilesIdx > decoySkipIdx &&
                   candBody.Substring(decoySkipIdx, rawTilesIdx - decoySkipIdx).Contains("continue;", StringComparison.Ordinal),
                "InspectInfiltrationCandidatesPreview must skip InfiltrationType.ArmyDecoy BEFORE reading req.CandidatesPerAction[actionIdx].");
            Assert(candBody.Contains("FieldIdentity.VisibleForeignArmy(before, tile)", StringComparison.Ordinal) &&
                   candBody.Contains("FieldIdentity.VisibleForeignArmy(after, tile)", StringComparison.Ordinal) &&
                   candBody.Contains("IsArmyInvisibleToViewer(tileArmy, viewer)", StringComparison.Ordinal),
                "InspectInfiltrationCandidatesPreview must gate TrackArmy/DisorganizeArmy on FieldIdentity.VisibleForeignArmy(before/after) plus IsArmyInvisibleToViewer.");

            string fxBody = opsCode.Substring(fxStart, stealthStart - fxStart);
            int beforeGateIdx = fxBody.IndexOf("FieldIdentity.VisibleForeignArmy(before, tileIndex)", StringComparison.Ordinal);
            int currentModeBIdx = fxBody.IndexOf("bool CurrentModeB()", StringComparison.Ordinal);
            int readRetryBIdx = fxBody.IndexOf("CombatPreviewReadWithRetry(reqB", StringComparison.Ordinal);
            Assert(beforeGateIdx > 0 && currentModeBIdx > beforeGateIdx && readRetryBIdx > currentModeBIdx,
                "InspectInfiltrationEffectsPreview Mode B must gate TrackArmy/DisorganizeArmy on FieldIdentity.VisibleForeignArmy(before, tileIndex) BEFORE defining/invoking CurrentModeB() or native request.");
            string preGateSegment = fxBody.Substring(beforeGateIdx, currentModeBIdx - beforeGateIdx);
            Assert(preGateSegment.Contains("CombatPreviewFail(q, \"OutOfScope\")", StringComparison.Ordinal),
                "Mode B pre-check must return CombatPreviewFail(q, \"OutOfScope\") for both empty and invisible-army tiles (zero Stale oracle).");
            Assert(fxBody.Contains("FieldIdentity.VisibleForeignArmy(afterB, tileIndex)", StringComparison.Ordinal),
                "Mode B post-check must re-verify FieldIdentity.VisibleForeignArmy(afterB, tileIndex).");

            // BridgeGuard isolation + fail-closed checks
            Assert(checksCode.Contains("IsArmyDecoyInfiltration", StringComparison.Ordinal) &&
                   checksCode.Contains("IsArmyTargetInfiltration", StringComparison.Ordinal) &&
                   checksCode.Contains("VisibleForeignArmyAtTile", StringComparison.Ordinal) &&
                   checksCode.Contains("FieldIdentity.VisibleForeignArmy", StringComparison.Ordinal),
                "CombatPreviewChecks.cs must enforce ArmyDecoy rejection and VisibleForeignArmyAtTile verification.");
            Assert(!checksCode.Contains("HumankindLLMBridge", StringComparison.Ordinal) &&
                   !checksCode.Contains("Amplitude.", StringComparison.Ordinal),
                "CombatPreviewChecks.cs must stay strictly isolated from HumankindLLMBridge and Amplitude assemblies.");

            foreach (var (label, code) in new[]
            {
                ("CombatAndAirPreviews.Operations.cs", opsCode),
                ("CombatPreviewChecks.cs", checksCode)
            })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{label} must contain zero LocalEmpire or EffectMapper references.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{label} must remain strictly C# 7.3 / net472 compatible.");
            }
        });

        run("StealthOps20-4: Static source and binding guard on MilitaryAndCombatExtractor.cs proves L1 CutForestActionInfo fallback, own-army gating, zero LocalEmpire, <= 970 lines, and C# 7.3 compatibility", () =>
        {
            string root = FindRepoRoot();
            string milPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs");
            int milLines = File.ReadAllLines(milPath).Length;
            Assert(milLines > 0 && milLines <= 970,
                $"MilitaryAndCombatExtractor.cs has {milLines} lines (must stay <= 970 / <= 980).");

            string code = StripCSharpComments(File.ReadAllText(milPath));

            // Keep existing ExtendedInfoPerArmyInfoIndex path
            Assert(code.Contains("uiData.ExtendedInfoPerArmyInfoIndex[i].CutForestActionInfo", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must keep the existing ExtendedInfoPerArmyInfoIndex CutForestActionInfo path.");

            // Cached L1 Simulation.Army reflection handles (same-file SimArmyNomadicType -> zero cross-partial init dep)
            Assert(code.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.Army\")", StringComparison.Ordinal) &&
                   code.Contains("AccessTools.Field(SimArmyNomadicType, \"CutForestActionInfo\")", StringComparison.Ordinal) &&
                   code.Contains("AccessTools.Field(SimArmyNomadicType, \"State\")", StringComparison.Ordinal) &&
                   code.Contains("AccessTools.Field(SimArmyNomadicType, \"CombatStrength\")", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must cache L1 Simulation.Army CutForestActionInfo/State/CombatStrength reflection fields on SimArmyNomadicType.");

            // Strictly own live army fallback method & call site
            int methodStart = code.IndexOf("TryReadOwnCutForestFromSim(", StringComparison.Ordinal);
            Assert(methodStart > 0, "MilitaryAndCombatExtractor.cs must define TryReadOwnCutForestFromSim.");
            int nextMethod = code.IndexOf("HasLiveOwnUnit(", methodStart, StringComparison.Ordinal);
            Assert(nextMethod > methodStart, "Could not bound TryReadOwnCutForestFromSim body.");
            string methodBody = code.Substring(methodStart, nextMethod - methodStart);

            Assert(methodBody.Contains("dto.OwnerEmpireIndex != viewerIndex", StringComparison.Ordinal) &&
                   methodBody.Contains("dto.OwnCondition.OwnRosterVerified != true", StringComparison.Ordinal) &&
                   methodBody.Contains("dto.OwnCondition.CutForest != null", StringComparison.Ordinal) &&
                   methodBody.Contains("SandboxAccess.TryGetSimulationEntity(dto.ArmyGuid)", StringComparison.Ordinal) &&
                   methodBody.Contains("PiArmyEmpireIndex.GetValue(simArmy, null) is int owner) || owner != viewerIndex", StringComparison.Ordinal) &&
                   methodBody.Contains("FiUnitCollectionWorldPos.GetValue(simArmy) is WorldPosition pos", StringComparison.Ordinal) &&
                   methodBody.Contains("FiArmySimState.GetValue(simArmy) is ArmyState simState) || simState != ArmyState.CuttingForest", StringComparison.Ordinal) &&
                   methodBody.Contains("FiArmyCutForestActionInfo.GetValue(simArmy) is ArmyCutForestActionInfo cut", StringComparison.Ordinal) &&
                   methodBody.Contains("BuildCutForestProgress(cut, strength, verified)", StringComparison.Ordinal),
                "TryReadOwnCutForestFromSim must strictly verify own live Simulation.Army identity, owner, position, CuttingForest state, and active CutForestActionInfo.");

            // Call site inside own verified roster block right after ReadFormationUiFacts(dto)
            int ownBlock = code.IndexOf("if (dto.OwnCondition.OwnRosterVerified==true)", StringComparison.Ordinal);
            int foreignBlock = code.IndexOf("if (!exposePrivateStats)", StringComparison.Ordinal);
            Assert(ownBlock > 0 && foreignBlock > ownBlock, "Could not locate own vs foreign army blocks in BuildArmyDto.");
            string ownSegment = code.Substring(ownBlock, foreignBlock - ownBlock);
            Assert(ownSegment.Contains("ReadFormationUiFacts(dto);", StringComparison.Ordinal) &&
                   ownSegment.Contains("TryReadOwnCutForestFromSim(viewerEmpire.EmpireIndex, dto);", StringComparison.Ordinal),
                "BuildArmyDto must invoke TryReadOwnCutForestFromSim(viewerEmpire.EmpireIndex, dto) inside the own-army OwnRosterVerified block.");
            string foreignSegment = code.Substring(foreignBlock, Math.Min(300, code.Length - foreignBlock));
            Assert(!foreignSegment.Contains("TryReadOwnCutForestFromSim", StringComparison.Ordinal),
                "BuildArmyDto must never call TryReadOwnCutForestFromSim for foreign armies.");

            Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !code.Contains("EffectMapper", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must contain zero LocalEmpire or EffectMapper references.");
            Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"\bnew\(\)") &&
                   !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                   !code.Contains("^1", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                "MilitaryAndCombatExtractor.cs must remain strictly C# 7.3 / net472 compatible.");
        });
    }
}
