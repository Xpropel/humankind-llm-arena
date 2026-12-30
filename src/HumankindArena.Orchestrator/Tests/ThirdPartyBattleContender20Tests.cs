using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class ThirdPartyBattleContender20Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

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
            Path.GetDirectoryName(typeof(ThirdPartyBattleContender20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static void AssertCSharp73Compatible(string rel, string code, bool disallowUsingVar)
    {
        Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
        Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
        Assert(!code.Contains("DefinitionInspector", StringComparison.Ordinal), $"{rel} must never reference DefinitionInspector.");
        Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"\bnew\(\)") &&
               !Regex.IsMatch(code, @"\bswitch\s*\{") &&
               !code.Contains("^1", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
            $"{rel} must stay C# 7.3 compatible.");
        if (disallowUsingVar)
            Assert(!code.Contains("using var ", StringComparison.Ordinal), $"{rel} must not use C# 8 using declarations.");
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;

            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, methods);
        }
        return result;
    }

    private static EmpireCompleteHumanView BuildAftermathView(
        int viewerSeat,
        int turn,
        ulong battleGuid,
        string? attackerLeader,
        string? defenderLeader,
        string? ownGroupRole,
        string resultSide,
        string resultValue,
        int units,
        int? deadUnits,
        string victoryType = "Extermination",
        bool wasSiege = false,
        bool done = false,
        string? reportKey = null,
        int notificationId = 211)
    {
        var fields = new Dictionary<string, string>
        {
            ["BattleGUID"] = battleGuid.ToString(CultureInfo.InvariantCulture),
            ["VictoryType"] = victoryType,
            ["WasSiege"] = wasSiege ? "True" : "False",
            ["WasAmbush"] = "False",
            ["NumberOfRounds"] = "2",
            [resultSide + "Result"] = resultValue,
            [resultSide + "Units"] = units.ToString(CultureInfo.InvariantCulture)
        };
        if (attackerLeader != null) fields["AttackerEmpireIndex"] = attackerLeader;
        if (defenderLeader != null) fields["DefenderEmpireIndex"] = defenderLeader;
        if (ownGroupRole != null) fields["OwnGroupRole"] = ownGroupRole;
        if (deadUnits.HasValue) fields[resultSide + "DeadUnits"] = deadUnits.Value.ToString(CultureInfo.InvariantCulture);

        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "tp-game-20",
                LoadId = "tp-load-20",
                EmpireIndex = viewerSeat,
                Turn = turn,
                SandboxFrame = done ? 502 : 501,
                IsAlive = true,
                NumberOfMajorEmpires = 4,
                WorldWidth = 20,
                WorldHeight = 12
            },
            Map = new MapVisionState(),
            Military = new MilitaryCompleteState(),
            EventsAndNotifications = new EventsAndNotificationsState
            {
                NotificationCount = 1,
                NotificationsTruncated = false,
                UnreadableNotificationCount = 0,
                RecentNotifications = new List<TurnNotificationDto>
                {
                    new()
                    {
                        NotificationId = notificationId,
                        Category = "BattleAftermath",
                        DataType = "BattleAftermathNotificationData",
                        ViewerEmpireIndex = viewerSeat,
                        ObservedAtTurn = turn,
                        FirstSeenTurn = turn,
                        IsNewThisTurn = true,
                        Status = done ? "Dismissed" : "None",
                        Flags = done ? "None" : "DeletionLock",
                        Fields = fields
                    }
                }
            }
        };

        if (!done && !string.IsNullOrEmpty(reportKey))
        {
            view.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = viewerSeat,
                Turn = turn,
                ResultBattleGuid = battleGuid,
                ReportId = reportKey,
                Action = BattlePin.Action,
                Phase = "None",
                OwnParticipationVerified = true
            });
        }
        return view;
    }

    internal static void Run(Action<string, Action> run)
    {
        run("ThirdPartyBattleContender20-1: BattlePin accepts 3rd-party OwnGroupRole notices (including withheld leaders), rejects ambiguous/mismatched notices, and enforces OwnGroupRole equality on Dismissed", () =>
        {
            string key = new string('E', 64);
            GameActionResultDto DismissTicket() => new()
            {
                ActionId = "tp-pin",
                ActionType = BattlePin.Action,
                OrderType = "OrderChangeNotificationStatus",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };

            // Both OwnGroupRole="Attacker" and "Defender" across all 4 leader-visibility combinations (including uncontacted withheld leaders)
            var visibilityCases = new (string? Att, string? Def)[]
            {
                ("0", "1"),
                ("0", null),
                (null, "1"),
                (null, null)
            };
            foreach (string role in new[] { "Attacker", "Defender" })
            {
                int viewer = role == "Attacker" ? 2 : 3;
                foreach (var (att, def) in visibilityCases)
                {
                    var before = BuildAftermathView(viewer, 64, 9001UL, att, def, role, role, "Victory", 3, 1, done: false, reportKey: key);
                    var after = BuildAftermathView(viewer, 64, 9001UL, att, def, role, role, "Victory", 3, 1, done: true);

                    Assert(BattlePin.Find(before, 9001UL) != null,
                        $"BattlePin.Find must accept valid 3rd-party role={role} att={att ?? "null"} def={def ?? "null"}.");
                    Assert(BattlePin.Current(before, before.Military.ReportAcknowledgements[0]),
                        $"BattlePin.Current must accept valid 3rd-party pin for role={role}.");
                    Assert(PlayerMissionReports.Pending(before).Count() == 1,
                        $"PlayerMissionReports.Pending must expose 3rd-party pin for role={role}.");

                    var cmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                        "tp-pin", "acknowledge_report", new Dictionary<string, string> { ["reportId"] = key }, before).Cmd;
                    Assert(cmd != null && cmd.ActionType == BattlePin.Action && cmd.Parameters["reportId"] == key,
                        $"acknowledge_report must translate 3rd-party pin for role={role}.");
                    Assert(BattlePin.Dismissed(before, after, key),
                        $"BattlePin.Dismissed must verify 3rd-party pin closure for role={role} att={att ?? "null"} def={def ?? "null"}.");

                    var verified = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd!, DismissTicket(), before, after);
                    Assert(verified.Outcome == OrderOutcomeKind.Applied,
                        $"VerifySimulationStateDiffOutcome must confirm 3rd-party pin closure (got {verified.Outcome}: {verified.Feedback}).");
                }
            }

            // Negative guards on BattlePin.Find / Current
            var badEdits = new Action<EmpireCompleteHumanView>[]
            {
                v => v.EventsAndNotifications.RecentNotifications[0].Fields.Remove("OwnGroupRole"),
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["OwnGroupRole"] = "Reinforcement",
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["OwnGroupRole"] = "",
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["DefenderResult"] = "Defeat", // dual result
                v =>
                {
                    var f = v.EventsAndNotifications.RecentNotifications[0].Fields;
                    f.Remove("AttackerResult");
                    f["DefenderResult"] = "Victory"; // mismatched role vs result
                },
                v =>
                {
                    var f = v.EventsAndNotifications.RecentNotifications[0].Fields;
                    f["AttackerEmpireIndex"] = "0";
                    f["DefenderEmpireIndex"] = "0"; // equal leaders
                },
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerEmpireIndex"] = "01", // non-canonical
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["DefenderEmpireIndex"] = "bogus",
                v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerEmpireIndex"] = ""
            };
            foreach (var edit in badEdits)
            {
                var bad = BuildAftermathView(2, 64, 9001UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1, done: false, reportKey: key);
                edit(bad);
                Assert(BattlePin.Find(bad, 9001UL) == null && !PlayerMissionReports.Pending(bad).Any(),
                    "BattlePin must reject ambiguous, dual-result, malformed, or mismatched-role 3rd-party notices.");
            }

            // Leader notice with contradictory OwnGroupRole or dual result is rejected; legacy leader notice without OwnGroupRole stays accepted
            {
                var leaderBadRole = BuildAftermathView(0, 64, 9002UL, "0", "1", "Defender", "Attacker", "Victory", 4, 1, done: false, reportKey: key);
                Assert(BattlePin.Find(leaderBadRole, 9002UL) == null, "Leader notice with contradictory OwnGroupRole must be rejected.");

                var leaderDual = BuildAftermathView(0, 64, 9002UL, "0", "1", "Attacker", "Attacker", "Victory", 4, 1, done: false, reportKey: key);
                leaderDual.EventsAndNotifications.RecentNotifications[0].Fields["DefenderResult"] = "Defeat";
                Assert(BattlePin.Find(leaderDual, 9002UL) == null, "Leader notice with dual results must be rejected.");

                var legacyBefore = BuildAftermathView(0, 64, 9002UL, "0", null, null, "Attacker", "Victory", 4, 1, done: false, reportKey: key);
                var legacyAfter = BuildAftermathView(0, 64, 9002UL, "0", null, null, "Attacker", "Victory", 4, 1, done: true);
                Assert(BattlePin.Find(legacyBefore, 9002UL) != null && BattlePin.Dismissed(legacyBefore, legacyAfter, key),
                    "Legacy leader BattlePin without OwnGroupRole must remain backward compatible.");
            }

            // Dismissed enforces OwnGroupRole equality
            {
                var before = BuildAftermathView(2, 64, 9001UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1, done: false, reportKey: key);
                var mutatedRole = BuildAftermathView(2, 64, 9001UL, "0", "1", "Defender", "Defender", "Victory", 3, 1, done: true);
                Assert(!BattlePin.Dismissed(before, mutatedRole, key),
                    "BattlePin.Dismissed must reject changed OwnGroupRole between before and after.");

                var leaderBefore = BuildAftermathView(0, 64, 9002UL, "0", "1", "Attacker", "Attacker", "Victory", 4, 1, done: false, reportKey: key);
                var leaderDroppedRole = BuildAftermathView(0, 64, 9002UL, "0", "1", null, "Attacker", "Victory", 4, 1, done: true);
                Assert(!BattlePin.Dismissed(leaderBefore, leaderDroppedRole, key),
                    "BattlePin.Dismissed must reject dropped OwnGroupRole on leader notice.");
            }
        });

        run("ThirdPartyBattleContender20-2: ParticipantAftermath parses 3rd-party aftermath without fabricating withheld leaders or missing dead counts while preserving leader paths", () =>
        {
            // (a) 3rd-party Attacker with known leaders and verified losses=1/3
            {
                var v = BuildAftermathView(2, 64, 9001UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1);
                var rows = ParticipantAftermath.Recent(v).ToList();
                Assert(rows.Count == 1, $"Expected 1 3rd-party aftermath row, got {rows.Count}.");
                var r = rows[0];
                Assert(r.Id == 9001UL && r.IsThirdParty && r.OwnGroupRole == "Attacker" &&
                       r.Attacker == 0 && r.Defender == 1 && r.SideUnits == 3 && r.SideLosses == 1 &&
                       r.Result == "Victory" && r.Resolution == "Extermination" &&
                       r.Summary.Contains("role=Attacker (reinforcement)", StringComparison.Ordinal) &&
                       r.Summary.Contains("your losses=1/3", StringComparison.Ordinal),
                    $"Unexpected 3rd-party aftermath row: {r.Summary}");
            }

            // (b) 3rd-party Defender with withheld uncontacted enemy leader AND omitted DeadUnits -> Attacker=null, SideLosses=null ("unknown")
            {
                var v = BuildAftermathView(3, 64, 9003UL, null, "1", "Defender", "Defender", "Defeat", 2, null);
                var rows = ParticipantAftermath.Recent(v).ToList();
                Assert(rows.Count == 1, "3rd-party aftermath with withheld leader and omitted DeadUnits must still be parsed.");
                var r = rows[0];
                Assert(r.IsThirdParty && r.OwnGroupRole == "Defender" &&
                       r.Attacker == null && r.Defender == 1 &&
                       r.SideUnits == 2 && r.SideLosses == null &&
                       r.Summary.Contains("role=Defender (reinforcement)", StringComparison.Ordinal) &&
                       r.Summary.Contains("your losses=unknown/2", StringComparison.Ordinal),
                    $"Withheld leader or incomplete dead count must never be fabricated: {r.Summary}");

                string battlePanel = EnginePanelInspector.InspectPanel(v, "military", "battle:9003");
                string notifPanel = EnginePanelInspector.InspectPanel(v, "notifications", null);
                Assert(battlePanel.Contains("your losses=unknown/2", StringComparison.Ordinal) &&
                       notifPanel.Contains("role=Defender (reinforcement)", StringComparison.Ordinal),
                    $"Panels must render 3rd-party aftermath cleanly.\nbattlePanel={battlePanel}\nnotifPanel={notifPanel}");
            }

            // (c) Real zero own deaths (0/2) stays 0 and both leaders withheld stays null/null
            {
                var v = BuildAftermathView(3, 64, 9004UL, null, null, "Defender", "Defender", "Victory", 2, 0);
                var r = ParticipantAftermath.Recent(v).Single();
                Assert(r.IsThirdParty && r.Attacker == null && r.Defender == null &&
                       r.SideUnits == 2 && r.SideLosses == 0 &&
                       r.Summary.Contains("your losses=0/2", StringComparison.Ordinal),
                    $"Real zero losses must be preserved distinctly from unknown: {r.Summary}");
            }

            // (d) Malformed / ambiguous 3rd-party notices rejected
            {
                var badCases = new Action<EmpireCompleteHumanView>[]
                {
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields.Remove("OwnGroupRole"),
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["OwnGroupRole"] = "Other",
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["DefenderResult"] = "Defeat",
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerDeadUnits"] = "4", // > units (3)
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerDeadUnits"] = "-1",
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerDeadUnits"] = "",
                    v => v.EventsAndNotifications.RecentNotifications[0].Fields["AttackerEmpireIndex"] = "1" // == DefenderEmpireIndex
                };
                foreach (var edit in badCases)
                {
                    var v = BuildAftermathView(2, 64, 9001UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1);
                    edit(v);
                    Assert(!ParticipantAftermath.Recent(v).Any(),
                        "ParticipantAftermath.Recent must reject malformed/contradictory 3rd-party notices.");
                }
            }

            // (e) Leader-only BattleNoticeBinding.SameDelivery / LinkVerdicts still work for leaders and do not misbind 3rd-party notices
            {
                var tp = BuildAftermathView(2, 64, 9005UL, null, "1", "Attacker", "Attacker", "Draw", 2, 0, victoryType: "None", wasSiege: true, notificationId: 30);
                var tpNote = tp.EventsAndNotifications.RecentNotifications[0];
                var banner = new TurnNotificationDto
                {
                    NotificationId = 29,
                    Category = "BattleWon",
                    DataType = "BattleWonNotificationData",
                    ViewerEmpireIndex = 2,
                    ObservedAtTurn = 64,
                    FirstSeenTurn = 64,
                    IsNewThisTurn = true,
                    Fields = new Dictionary<string, string>
                    {
                        ["OtherEmpireIndex"] = "1",
                        ["IsAmbush"] = "False",
                        ["IsSiege"] = "True",
                        ["BattlePosition"] = "(5,4#85)"
                    }
                };
                tp.EventsAndNotifications.RecentNotifications.Insert(0, banner);
                tp.EventsAndNotifications.NotificationCount = 2;
                var sites = new Dictionary<TurnNotificationDto, (string Position, int Prior)> { [tpNote] = ("(5,4#85)", 20) };
                ParticipantAftermath.LinkVerdicts(tp.EventsAndNotifications.RecentNotifications, 2, 64, sites);
                Assert(tpNote.ParticipantVerdictNotificationId == null, "LinkVerdicts must not bind leader banners onto 3rd-party aftermath.");
                tpNote.ParticipantVerdictNotificationId = 29; // even if forced, Recent must ignore verdict linkage on 3rd-party
                var tpRow = ParticipantAftermath.Recent(tp).Single();
                Assert(tpRow.VerdictNotice == null && tpRow.Result == "Unconfirmed",
                    "Recent must not apply leader BattleNoticeBinding to 3rd-party aftermath.");

                // Leader path remains 100% functional
                var leader = BuildAftermathView(0, 64, 9006UL, "0", "1", "Attacker", "Attacker", "Draw", 4, 1, victoryType: "None", wasSiege: true, notificationId: 40);
                var leaderNote = leader.EventsAndNotifications.RecentNotifications[0];
                var leaderBanner = new TurnNotificationDto
                {
                    NotificationId = 39,
                    Category = "BattleWon",
                    DataType = "BattleWonNotificationData",
                    ViewerEmpireIndex = 0,
                    ObservedAtTurn = 64,
                    FirstSeenTurn = 64,
                    IsNewThisTurn = true,
                    Fields = new Dictionary<string, string>
                    {
                        ["OtherEmpireIndex"] = "1",
                        ["IsAmbush"] = "False",
                        ["IsSiege"] = "True"
                    }
                };
                leader.EventsAndNotifications.RecentNotifications.Insert(0, leaderBanner);
                leader.EventsAndNotifications.NotificationCount = 2;
                BattleNoticeBinding.Attach(leader.Meta, leader.EventsAndNotifications.RecentNotifications,
                    new List<BattleNoticeBinding.Evidence> { new(0, 1, 39, 9006UL) });
                Assert(leaderNote.ParticipantVerdictNotificationId == 39,
                    "BattleNoticeBinding.Attach must still bind leader verdict notices.");
                var leaderRow = ParticipantAftermath.Recent(leader).Single();
                Assert(!leaderRow.IsThirdParty && leaderRow.VerdictNotice == 39 && leaderRow.Result == "Victory" &&
                       leaderRow.Summary.Contains("own side losses=1/4", StringComparison.Ordinal),
                    $"Leader BattleNoticeBinding path must stay intact: {leaderRow.Summary}");
            }

            // (f) DirectResult remains leader-only (rejects 3rd-party even with token) and NewlyClosed supports verified 3rd-party closure
            {
                string token = Guid.NewGuid().ToString("N");
                var before = BuildAftermathView(2, 64, 9007UL, "0", null, "Attacker", "Attacker", "Victory", 2, 0);
                before.EventsAndNotifications.RecentNotifications.Clear();
                before.EventsAndNotifications.NotificationCount = 0;
                var after = BuildAftermathView(2, 64, 9007UL, "0", null, "Attacker", "Attacker", "Victory", 2, 0, done: true);
                after.EventsAndNotifications.RecentNotifications[0].EngagementReceipt = token;

                var ticket = new GameActionResultDto
                {
                    Succeeded = true,
                    IsTimeout = false,
                    OrderType = "OrderCreateBattle",
                    EngagementReceipt = token
                };
                Assert(ParticipantAftermath.DirectResult(before, after, ticket, 1) == null,
                    "DirectResult must remain leader-only and reject 3rd-party aftermath.");

                var leaderBefore = BuildAftermathView(0, 64, 9008UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1);
                leaderBefore.EventsAndNotifications.RecentNotifications.Clear();
                leaderBefore.EventsAndNotifications.NotificationCount = 0;
                var leaderAfter = BuildAftermathView(0, 64, 9008UL, "0", "1", "Attacker", "Attacker", "Victory", 3, 1, done: true);
                leaderAfter.EventsAndNotifications.RecentNotifications[0].EngagementReceipt = token;
                var leaderDirect = ParticipantAftermath.DirectResult(leaderBefore, leaderAfter, ticket, 1);
                Assert(leaderDirect != null && !leaderDirect.IsThirdParty &&
                       leaderDirect.Attacker == 0 && leaderDirect.Defender == 1 && leaderDirect.Id == 9008UL,
                    "DirectResult must remain intact for leader attacker notices.");

                var activeThirdParty = new BattleCompleteState
                {
                    BattleGuid = 9007UL,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = -1,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 2,
                        ViewerRole = "Reinforcement",
                        OwnGroupRole = "Attacker",
                        OwnContenderVerified = true
                    }
                };
                var closed = ParticipantAftermath.NewlyClosed(before, after, activeThirdParty);
                Assert(closed != null && closed.IsThirdParty && closed.Id == 9007UL && closed.Defender == null,
                    "NewlyClosed must match a verified 3rd-party reinforcement battle closing even when defender is withheld.");

                activeThirdParty.ViewerTurn.OwnGroupRole = "Defender";
                Assert(ParticipantAftermath.NewlyClosed(before, after, activeThirdParty) == null,
                    "NewlyClosed must reject a 3rd-party aftermath whose OwnGroupRole disagrees with active ViewerTurn.");
            }
        });

        run("ThirdPartyBattleContender20-3: Static source, C# 7.3, line-cap, zero-LocalEmpire, and 3rd-party IL-safety checks", () =>
        {
            string root = FindRepoRoot();
            string[] ownedFiles =
            {
                "src/HumankindLLMBridge/NotificationPayload.cs",
                "src/HumankindLLMBridge/Orders/BattlePinOrders.cs",
                "src/PlayerScope/BridgeGuard/BattlePin.cs",
                "src/PlayerScope/PlayerRules/ParticipantAftermath.cs"
            };

            var stripped = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string rel in ownedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing owned file {rel}.");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 980, $"{rel} has {lineCount} lines (cap <= 980).");
                string code = StripCSharpComments(File.ReadAllText(full));
                AssertCSharp73Compatible(rel, code, disallowUsingVar: true);
                stripped[rel] = code;
            }

            // NotificationPayload.cs: contender-side resolution + 3rd-party isolation from group.NumberOfDeadUnits and EngagementReceipt
            string payloadCode = stripped["src/HumankindLLMBridge/NotificationPayload.cs"];
            Assert(!payloadCode.Contains("contender.NumberOfDeadUnits", StringComparison.Ordinal),
                "NotificationPayload.cs must NEVER read BattleContenderAftermathInfo.NumberOfDeadUnits (engine leaves it 0).");
            int aftermathStart = payloadCode.IndexOf("private void Aftermath(BattleAftermathInfo battle)", StringComparison.Ordinal);
            int simpleStart = payloadCode.IndexOf("private void Simple(object data)", StringComparison.Ordinal);
            Assert(aftermathStart >= 0 && simpleStart > aftermathStart, "Could not locate Aftermath method in NotificationPayload.cs.");
            string aftermathSection = payloadCode.Substring(aftermathStart, simpleStart - aftermathStart);

            Assert(aftermathSection.Contains("(ulong)battle.BattleGUID==0", StringComparison.Ordinal) &&
                   aftermathSection.Contains("battle.IsContender(me)", StringComparison.Ordinal) &&
                   aftermathSection.Contains("ThirdPartyReinforcementEmpireIndexes?.Contains(me)==true", StringComparison.Ordinal) &&
                   aftermathSection.Contains("group.TryGetContender(me,", StringComparison.Ordinal) &&
                   aftermathSection.Contains("Put(\"OwnGroupRole\",", StringComparison.Ordinal) &&
                   aftermathSection.Contains("if (me==group.LeaderEmpireIndex)", StringComparison.Ordinal) &&
                   !aftermathSection.Contains("is not ", StringComparison.Ordinal) &&
                   !aftermathSection.Contains("using var ", StringComparison.Ordinal),
                "NotificationPayload.Aftermath must implement C# 7.3 contender-side resolution and emit OwnGroupRole.");

            int leaderBranchIdx = aftermathSection.IndexOf("if (me==group.LeaderEmpireIndex)", StringComparison.Ordinal);
            int elseIdx = aftermathSection.IndexOf("else", leaderBranchIdx, StringComparison.Ordinal);
            int partialIdx = aftermathSection.IndexOf("Partial();", elseIdx, StringComparison.Ordinal);
            Assert(leaderBranchIdx >= 0 && elseIdx > leaderBranchIdx && partialIdx > elseIdx,
                "NotificationPayload.Aftermath must separate leader and 3rd-party stat emission into explicit branches.");
            string thirdPartyBranch = aftermathSection.Substring(elseIdx, partialIdx - elseIdx);

            Assert(thirdPartyBranch.Contains("contender.NumberOfUnits", StringComparison.Ordinal) &&
                   thirdPartyBranch.Contains("TryCountOwnDeadUnits(contender,", StringComparison.Ordinal) &&
                   thirdPartyBranch.Contains("contender.HealthRatioBeforeBattle", StringComparison.Ordinal) &&
                   thirdPartyBranch.Contains("contender.HealthRatioAfterBattle", StringComparison.Ordinal) &&
                   !thirdPartyBranch.Contains("group.NumberOfDeadUnits", StringComparison.Ordinal) &&
                   !thirdPartyBranch.Contains("group.NumberOfUnits", StringComparison.Ordinal) &&
                   !thirdPartyBranch.Contains("group.HealthRatio", StringComparison.Ordinal) &&
                   !thirdPartyBranch.Contains("EngagementReceipt", StringComparison.Ordinal),
                "3rd-party aftermath branch must emit only contender-scoped stats and never leak group stats or EngagementReceipt.");

            int helperIdx = aftermathSection.IndexOf("TryCountOwnDeadUnits(", partialIdx, StringComparison.Ordinal);
            Assert(helperIdx > partialIdx, "NotificationPayload must define TryCountOwnDeadUnits helper.");
            string helperBody = aftermathSection.Substring(helperIdx);
            Assert(helperBody.Contains("contender.EmpireIndex!=seat", StringComparison.Ordinal) &&
                   helperBody.Contains("party.EmpireIndex!=seat", StringComparison.Ordinal) &&
                   helperBody.Contains("u.EmpireIndex!=seat", StringComparison.Ordinal) &&
                   helperBody.Contains("u.IsDead", StringComparison.Ordinal) &&
                   helperBody.Contains("total!=contender.NumberOfUnits", StringComparison.Ordinal) &&
                   !helperBody.Contains("NumberOfDeadUnits", StringComparison.Ordinal),
                "TryCountOwnDeadUnits must sum only complete, seat-validated BattleUnitAftermathInfos entries.");

            // BattlePinOrders.cs: contender-side exclusivity matching OwnBattleResultHistory
            string pinOrdersCode = stripped["src/HumankindLLMBridge/Orders/BattlePinOrders.cs"];
            Assert(pinOrdersCode.Contains("IsOwnContenderAftermath(", StringComparison.Ordinal) &&
                   pinOrdersCode.Contains("ThirdPartyReinforcementEmpireIndexes?.Contains(seat)==true", StringComparison.Ordinal) &&
                   pinOrdersCode.Contains("group.IndexOfContender(seat)", StringComparison.Ordinal) &&
                   pinOrdersCode.Contains("result.IsContender(seat)", StringComparison.Ordinal) &&
                   !pinOrdersCode.Contains("(result.Attacker.LeaderEmpireIndex==seat)==(result.Defender.LeaderEmpireIndex==seat)", StringComparison.Ordinal),
                "BattlePinOrders must replace leader-only XOR with full contender-side exclusivity.");

            // BattlePin.cs & ParticipantAftermath.cs: Contracts-only boundary & OwnGroupRole support
            string battlePinCode = stripped["src/PlayerScope/BridgeGuard/BattlePin.cs"];
            string aftermathRulesCode = stripped["src/PlayerScope/PlayerRules/ParticipantAftermath.cs"];
            Assert(battlePinCode.Contains("Value(row,\"OwnGroupRole\")", StringComparison.Ordinal) &&
                   battlePinCode.Contains("Value(a,\"OwnGroupRole\")==Value(b,\"OwnGroupRole\")", StringComparison.Ordinal) &&
                   !battlePinCode.Contains("Amplitude.Mercury", StringComparison.Ordinal) &&
                   !battlePinCode.Contains("HumankindLLMBridge", StringComparison.Ordinal),
                "BattlePin.cs must validate OwnGroupRole, enforce it on Dismissed, and remain Contracts-only.");
            Assert(aftermathRulesCode.Contains("Text(\"OwnGroupRole\")", StringComparison.Ordinal) &&
                   aftermathRulesCode.Contains("IsThirdParty", StringComparison.Ordinal) &&
                   !aftermathRulesCode.Contains("Amplitude.Mercury", StringComparison.Ordinal) &&
                   !aftermathRulesCode.Contains("HumankindLLMBridge", StringComparison.Ordinal),
                "ParticipantAftermath.cs must support OwnGroupRole and remain Contracts-only.");

            // Verify native IL symbols against Amplitude.Mercury.Firstpass.dll when available
            if (File.Exists(FirstpassDllPath))
            {
                var pe = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Interop.BattleAftermathInfo",
                    "Amplitude.Mercury.Interop.BattleGroupAftermathInfo",
                    "Amplitude.Mercury.Interop.BattleContenderAftermathInfo",
                    "Amplitude.Mercury.Interop.ParticipantAftermathInfo",
                    "Amplitude.Mercury.Interop.BattleUnitAftermathInfo");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BattleAftermathInfo", out var bai) &&
                       bai.Fields.Contains("BattleGUID") &&
                       bai.Fields.Contains("Attacker") &&
                       bai.Fields.Contains("Defender") &&
                       bai.Methods.Contains("IsContender"),
                    "BattleAftermathInfo members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BattleGroupAftermathInfo", out var bgai) &&
                       bgai.Fields.Contains("LeaderEmpireIndex") &&
                       bgai.Fields.Contains("Role") &&
                       bgai.Fields.Contains("ThirdPartyReinforcementEmpireIndexes") &&
                       bgai.Fields.Contains("BattleContenderAftermathInfos") &&
                       bgai.Methods.Contains("TryGetContender") &&
                       bgai.Methods.Contains("IndexOfContender"),
                    "BattleGroupAftermathInfo members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BattleContenderAftermathInfo", out var bcai) &&
                       bcai.Fields.Contains("EmpireIndex") &&
                       bcai.Fields.Contains("Role") &&
                       bcai.Fields.Contains("NumberOfUnits") &&
                       bcai.Fields.Contains("HealthRatioBeforeBattle") &&
                       bcai.Fields.Contains("HealthRatioAfterBattle") &&
                       bcai.Fields.Contains("ParticipantAftermathInfos") &&
                       bcai.Fields.Contains("ParticipantAftermathInfosCount"),
                    "BattleContenderAftermathInfo members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.ParticipantAftermathInfo", out var pai) &&
                       pai.Fields.Contains("EmpireIndex") &&
                       pai.Fields.Contains("BattleUnitAftermathInfos"),
                    "ParticipantAftermathInfo members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BattleUnitAftermathInfo", out var buai) &&
                       buai.Fields.Contains("EmpireIndex") &&
                       buai.Fields.Contains("UnitGUID") &&
                       buai.Fields.Contains("HealthRatioAfter") &&
                       buai.Methods.Contains("get_IsDead"),
                    "BattleUnitAftermathInfo members missing in Amplitude.Mercury.Firstpass.dll.");
            }
        });
    }
}
