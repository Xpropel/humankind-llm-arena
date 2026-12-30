using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 16/20 late-war bug fixes &amp; regression tests:
///  - R16-1: BUG 16.1 ConsulateOrders L1 WorldL1Pools territory verification &amp; UI-lag avoidance on LeverageEnforceDemands / demilitarize_territory.
///  - R16-2: BUG 16.2 nuclear_strike routed through PollStrikeMissionAsync + strict OwnLauncherUnitGuid disambiguation when concurrent launches exist.
///  - R16-3: BUG 16.3 ransack_tile validates visible target tile up front and inside stillCurrent alongside CurrentMilitaryActor.
///  - R16-4: BUG 16.4 SandboxOrderDiagnostics.Field invokes actor-only FillInfiltrationActionFailures + FillInfiltrationActionFailuresPerUnit per InfiltrationType (zero target helpers).
///  - R16-5: BUG 16.5 NotificationPayload projects FoW-gated TargetEmpireIndex, TargetTileIndex/TargetPosition/LaunchSitePosition &amp; UnitDefinitionName on all 4 nuclear notification kinds + PE metadata parity &amp; <=970 line caps.
/// </summary>
internal static class Round16LateWarFixesTests
{
    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new InvalidOperationException("Unable to locate HumankindLLMArena.sln.");
    }

    private static string StripCSharpComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*[\s\S]*?\*/", string.Empty);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullTypeNames)
    {
        var wanted = new HashSet<string>(fullTypeNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)>(StringComparer.Ordinal);
        using var fs = File.OpenRead(dllPath);
        using var pe = new PEReader(fs);
        MetadataReader mr = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle tdh in mr.TypeDefinitions)
        {
            TypeDefinition td = mr.GetTypeDefinition(tdh);
            string ns = mr.GetString(td.Namespace);
            string name = mr.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!wanted.Contains(full)) continue;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fdh in td.GetFields())
                fields.Add(mr.GetString(mr.GetFieldDefinition(fdh).Name));
            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mdh in td.GetMethods())
                methods.Add(mr.GetString(mr.GetMethodDefinition(mdh).Name));
            result[full] = (fields, methods);
        }
        return result;
    }

    private static EmpireCompleteHumanView BuildNuclearView(int frame, bool launcherOnMission, params NuclearStrikeDto[] strikes)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "g-r16",
                LoadId = "l-r16",
                Turn = 210,
                SandboxFrame = frame,
                EmpireIndex = 1,
                WorldWidth = 12,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, IsSelf = false, IsAlive = true }
                }
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new()
                {
                    new() { TileIndex = 2, Column = 2, Row = 0, TerritoryIndex = 1, VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnSquadrons = new()
                {
                    new()
                    {
                        SquadronGuid = 701UL,
                        OwnerEmpireIndex = 1,
                        OwnRosterVerified = true,
                        UnitCount = 2,
                        TileIndex = 10,
                        Column = 10,
                        Row = 0,
                        SquadronState = launcherOnMission ? "OnMission" : "Idle",
                        IsLockedByBattle = false,
                        IsLockedByAirStrike = launcherOnMission,
                        Units = new()
                        {
                            new()
                            {
                                UnitGuid = 73UL,
                                DefinitionName = "Unit_Era6_ThermonuclearMissile",
                                OwnAbilityTags = new() { "MissileStrike", "NuclearStrike" },
                                HealthRatio = 1f,
                                MovementRatio = 1f,
                                MovementRatioExact = 1m,
                                Operations = new() { FlightState = launcherOnMission ? "OnMission" : "Idle" }
                            },
                            new()
                            {
                                UnitGuid = 74UL,
                                DefinitionName = "Unit_Era6_ThermonuclearMissile",
                                OwnAbilityTags = new() { "MissileStrike", "NuclearStrike" },
                                HealthRatio = 1f,
                                MovementRatio = 1f,
                                MovementRatioExact = 1m,
                                Operations = new() { FlightState = "Idle" }
                            }
                        }
                    }
                },
                ActiveNuclearStrikes = strikes.ToList()
            }
        };
        return v;
    }

    public static void Register(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R16-1: BUG 16.1 ConsulateOrders uses synchronous L1 WorldL1Pools for demilitarize_territory and LeverageEnforceDemands", () =>
        {
            string root = FindRepoRoot();
            string code = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ConsulateOrders.cs")));

            Assert(code.Contains("WorldL1Pools.TryGetTerritoryInfo(region", StringComparison.Ordinal),
                "ConsulateOrders must verify demilitarize_territory owner against synchronous L1 WorldL1Pools.");
            Assert(code.Contains("WorldL1Pools.TryGetTerritoryInfo(0, out _, out bool l1TerrReady)", StringComparison.Ordinal),
                "ConsulateOrders must bypass lagging PresentationData on LeverageEnforceDemands whenever L1 WorldL1Pools is ready.");
        });

        Run("R16-2: BUG 16.2 nuclear_strike uses PollStrikeMissionAsync and strict OwnLauncherUnitGuid disambiguation", () =>
        {
            Assert(!SimulationOrderToolHandler.IsFastFieldOrAckNextFrameOrder("nuclear_strike"),
                "nuclear_strike must route through live strike mission polling instead of fast-only next-frame polling.");

            var cmd = new GameActionCommandDto
            {
                ActionId = "nuke-r16",
                ActionType = "nuclear_strike",
                Parameters = StrikePreviewRules.Parameters("nuclear_strike", 701UL, new ulong[] { 73UL }, 2)
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "nuke-r16",
                ActionType = "nuclear_strike",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                OrderType = "OrderNuclearStrike"
            };

            // Concurrent own nuclear strike (launcher 74 has GUID populated) + unrelated null-GUID row must NOT verify launcher 73.
            var before = BuildNuclearView(500, launcherOnMission: false,
                new NuclearStrikeDto { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = 2, TurnLaunched = 210, TurnToTrigger = 211, OwnLauncherUnitGuid = 74UL, IsCanceled = false });
            var afterMismatchedNull = BuildNuclearView(501, launcherOnMission: true,
                new NuclearStrikeDto { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = 2, TurnLaunched = 210, TurnToTrigger = 211, OwnLauncherUnitGuid = 74UL, IsCanceled = false },
                new NuclearStrikeDto { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = 2, TurnLaunched = 210, TurnToTrigger = 211, OwnLauncherUnitGuid = null, IsCanceled = false });
            var resMismatch = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterMismatchedNull);
            Assert(resMismatch.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"When OwnLauncherUnitGuid is populated on concurrent launches, a null-GUID row must NOT match launcher 73 (got {resMismatch.Outcome}).");

            // Exact OwnLauncherUnitGuid == 73 verifies cleanly through PollStrikeMissionAsync.
            var afterExact = BuildNuclearView(502, launcherOnMission: true,
                new NuclearStrikeDto { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = 2, TurnLaunched = 210, TurnToTrigger = 211, OwnLauncherUnitGuid = 74UL, IsCanceled = false },
                new NuclearStrikeDto { InstigatorEmpireIndex = 1, TargetEmpireIndex = 2, TargetTileIndex = 2, TurnLaunched = 210, TurnToTrigger = 211, OwnLauncherUnitGuid = 73UL, IsCanceled = false });
            int reads = 0;
            var polled = SimulationOrderToolHandler.PollStrikeMissionAsync(
                1, cmd, ticket, before, before,
                v => v.Military.OwnSquadrons.Any(s => s.SquadronGuid == 701UL && s.IsLockedByAirStrike == true),
                (_, _) => Task.FromResult(++reads == 1 ? before : afterExact),
                () => false,
                CancellationToken.None).GetAwaiter().GetResult();
            var resExact = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, polled);
            Assert(reads >= 2 && resExact.Outcome == OrderOutcomeKind.Applied,
                $"PollStrikeMissionAsync must settle nuclear_strike as Applied once matching OwnLauncherUnitGuid arrives (reads={reads}, outcome={resExact.Outcome}).");
        });

        Run("R16-3: BUG 16.3 ransack_tile guards target tile visibility both before dispatch and inside stillCurrent", () =>
        {
            string root = FindRepoRoot();
            string code = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "MilitaryAndCombatOrders.cs")));
            int start = code.IndexOf("case \"ransack_tile\":", StringComparison.Ordinal);
            int end = code.IndexOf("case \"split_army\":", start, StringComparison.Ordinal);
            Assert(start > 0 && end > start, "Could not locate ransack_tile handler.");
            string block = code.Substring(start, end - start);
            int visChecks = Regex.Matches(block, @"IsPositionVisibleFor\(tileIdx,\s*empireIndex\)").Count;
            Assert(visChecks >= 2 && block.Contains("CurrentMilitaryActor(empireIndex,armyGuid,origin)", StringComparison.Ordinal),
                $"ransack_tile must check target tile visibility both up front and inside stillCurrent alongside CurrentMilitaryActor (found {visChecks}).");
        });

        Run("R16-4: BUG 16.4 SandboxOrderDiagnostics.Field binds actor-only InfiltrationType checks for all 7 agent orders with zero target helpers", () =>
        {
            string root = FindRepoRoot();
            string code = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.Field.cs")));

            foreach (string enumVal in new[]
            {
                "InfiltrationType.WatchCity", "InfiltrationType.ManipulateCity",
                "InfiltrationType.ExploitDistrict", "InfiltrationType.DisruptDistrict",
                "InfiltrationType.TrackArmy", "InfiltrationType.DisorganizeArmy",
                "InfiltrationType.ArmyDecoy"
            })
            {
                Assert(code.Contains(enumVal, StringComparison.Ordinal),
                    $"SandboxOrderDiagnostics.Field must pass {enumVal} into actor-only infiltration checks.");
            }
            Assert(code.Contains("\"FillInfiltrationActionFailures\"", StringComparison.Ordinal) &&
                   code.Contains("\"FillInfiltrationActionFailuresPerUnit\"", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Field must invoke FillInfiltrationActionFailures and FillInfiltrationActionFailuresPerUnit.");
            Assert(!code.Contains("FillInfiltrationFailures", StringComparison.Ordinal) &&
                   !code.Contains("GetInfiltrableDistrictAt", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.Field must NEVER invoke target-tile infiltration helpers.");
        });

        Run("R16-5: BUG 16.5 Nuclear notifications project FoW-gated payload fields + PE metadata parity & strict <=970 line caps", () =>
        {
            string root = FindRepoRoot();
            string notifyCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "NotificationPayload.cs")));
            Assert(notifyCode.Contains("case \"PreparingNuclearStrike\":", StringComparison.Ordinal) &&
                   notifyCode.Contains("Empire(\"TargetEmpireIndex\")", StringComparison.Ordinal) &&
                   notifyCode.Contains("Tile(\"TargetTileIndex\")", StringComparison.Ordinal) &&
                   notifyCode.Contains("Value(\"UnitDefinitionName\")", StringComparison.Ordinal) &&
                   notifyCode.Contains("Site(\"LaunchSitePosition\")", StringComparison.Ordinal) &&
                   notifyCode.Contains("Site(\"TargetPosition\")", StringComparison.Ordinal),
                "NotificationPayload must project FoW-gated nuclear notification target empire, tile/position, and unit definition.");

            string? gameDir = Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR");
            if (string.IsNullOrWhiteSpace(gameDir)) gameDir = Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR");
            if (string.IsNullOrWhiteSpace(gameDir)) gameDir = @".local\HUMANKIND";
            string fpDll = Path.Combine(gameDir, "Humankind_Data", "Managed", "Amplitude.Mercury.Firstpass.dll");
            string dataDll = Path.Combine(gameDir, "Humankind_Data", "Managed", "Amplitude.Mercury.Data.dll");

            if (File.Exists(fpDll))
            {
                var fp = ReadPeTypeMembers(fpDll,
                    "Amplitude.Mercury.Interop.PreparingNuclearStrikeNotificationData",
                    "Amplitude.Mercury.Interop.FiredNuclearStrikeNotificationData",
                    "Amplitude.Mercury.Interop.CanceledNuclearStrikeNotificationData",
                    "Amplitude.Mercury.Interop.FirstNuclearStrikeNotificationData",
                    "Amplitude.Mercury.Simulation.ArmyActionHelper");
                Assert(fp["Amplitude.Mercury.Interop.PreparingNuclearStrikeNotificationData"].Fields.IsSupersetOf(
                        new[] { "EmpireIndex", "TargetEmpireIndex", "TargetTileIndex", "UnitDefinitionName" }),
                    "PreparingNuclearStrikeNotificationData fields missing in Firstpass DLL.");
                Assert(fp["Amplitude.Mercury.Interop.FiredNuclearStrikeNotificationData"].Fields.IsSupersetOf(
                        new[] { "EmpireIndex", "TargetEmpireIndex", "TargetTileIndex", "UnitDefinitionName" }),
                    "FiredNuclearStrikeNotificationData fields missing in Firstpass DLL.");
                Assert(fp["Amplitude.Mercury.Interop.CanceledNuclearStrikeNotificationData"].Fields.IsSupersetOf(
                        new[] { "EmpireIndex", "TargetEmpireIndex", "TargetTileIndex", "LaunchSitePosition" }),
                    "CanceledNuclearStrikeNotificationData fields missing in Firstpass DLL.");
                Assert(fp["Amplitude.Mercury.Interop.FirstNuclearStrikeNotificationData"].Fields.IsSupersetOf(
                        new[] { "EmpireIndex", "TargetPosition" }),
                    "FirstNuclearStrikeNotificationData fields missing in Firstpass DLL.");
                Assert(fp["Amplitude.Mercury.Simulation.ArmyActionHelper"].Methods.IsSupersetOf(
                        new[] { "FillInfiltrationActionFailures", "FillInfiltrationActionFailuresPerUnit" }),
                    "ArmyActionHelper infiltration action methods missing in Firstpass DLL.");
            }
            if (File.Exists(dataDll))
            {
                var data = ReadPeTypeMembers(dataDll, "Amplitude.Mercury.Data.Simulation.InfiltrationType");
                Assert(data["Amplitude.Mercury.Data.Simulation.InfiltrationType"].Fields.IsSupersetOf(
                        new[] { "WatchCity", "ExploitDistrict", "ManipulateCity", "DisruptDistrict", "TrackArmy", "DisorganizeArmy", "ArmyDecoy" }),
                    "InfiltrationType enum members missing in Data DLL.");
            }

            string forbiddenLocal = "Local" + "Empire";
            foreach (string rel in new[]
            {
                @"src\HumankindLLMBridge\Orders\ConsulateOrders.cs",
                @"src\HumankindLLMBridge\Orders\MilitaryAndCombatOrders.cs",
                @"src\HumankindLLMBridge\SandboxOrderDiagnostics.Field.cs",
                @"src\HumankindLLMBridge\NotificationPayload.cs",
                @"src\HumankindArena.Orchestrator\Tools\Simulation\SimulationOrderToolHandler.cs",
                @"src\HumankindArena.Orchestrator\Tools\Simulation\Diffs\FieldOperationEvidence.cs"
            })
            {
                string full = Path.Combine(root, rel);
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 970, $"Round 16 file {rel} has {lines.Length} lines (strict limit <= 970).");
                string clean = StripCSharpComments(string.Join("\n", lines));
                Assert(!clean.Contains(forbiddenLocal, StringComparison.Ordinal),
                    $"Round 16 file {rel} must never reference {forbiddenLocal}.");
            }
        });
    }
}
