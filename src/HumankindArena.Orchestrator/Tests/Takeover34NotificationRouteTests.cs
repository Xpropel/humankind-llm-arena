using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RegisterTakeover34NotificationRouteTests(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Takeover34 notification routes remain typed battle-pin only", () =>
        {
            string root = TestProjectRoot;
            string bridge = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "BattlePinOrders.cs"));
            string[] orderFiles = Directory.GetFiles(Path.Combine(root, "src", "HumankindLLMBridge", "Orders"), "*.cs", SearchOption.AllDirectories);
            var occurrences = orderFiles.SelectMany(path => File.ReadAllLines(path)
                .Select((line, index) => new { Path = path, Line = index + 1, Text = line }))
                .Where(x => x.Text.Contains("OrderChangeNotificationStatus", StringComparison.Ordinal))
                .ToArray();

            Assert(occurrences.Length == 1 && occurrences[0].Path.EndsWith("BattlePinOrders.cs", StringComparison.Ordinal),
                "OrderChangeNotificationStatus escaped the single typed battle-pin route.");
            Assert(bridge.Contains("StrictInput.Only(parameters,\"reportId\")", StringComparison.Ordinal) &&
                   bridge.Contains("RequireString(parameters,\"reportId\")", StringComparison.Ordinal) &&
                   bridge.Contains("BattlePins(seat,turn)", StringComparison.Ordinal) &&
                   bridge.Contains("Where(x=>x.Screen.ReportId==token).Take(2)", StringComparison.Ordinal) &&
                   bridge.Contains("NewStatus=NotificationStatus.Dismissed", StringComparison.Ordinal) &&
                   bridge.Contains("stillCurrent:StillSelected", StringComparison.Ordinal),
                "The battle-pin route does not bind the native status order to one current hashed report.");
            Assert(!bridge.Contains("OrderChangeNotificationFlags", StringComparison.Ordinal) &&
                   !bridge.Contains("Enum.Parse", StringComparison.Ordinal) &&
                   !bridge.Contains("notificationId", StringComparison.Ordinal),
                "The battle-pin route exposes raw notification identifiers or flags.");

            foreach (string name in new[] { "mark_notification_read", "change_notification_status", "notification_status", "set_notification_status" })
            {
                Assert(!TurnToolCatalog.TryGetSpec(name, out _), $"Generic notification writer was offered: {name}.");
                var result = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "r34-notification", name,
                    new Dictionary<string, string> { ["notificationId"] = "7", ["status"] = "Dismissed" },
                    new EmpireCompleteHumanView { Meta = new() { EmpireIndex = 0, Turn = 1, BridgeVersion = "0.6.20" } });
                Assert(result.Cmd == null, $"Generic notification writer translated into a bridge command: {name}.");
            }
        });

        Run("Takeover34 battle-pin acknowledgement preserves report identity across dismissal", () =>
        {
            string key = new string('A', 64);
            EmpireCompleteHumanView Build(string status, string flags, int frame)
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new() { EmpireIndex = 0, Turn = 11, SandboxFrame = frame, IsAlive = true, BridgeVersion = "0.6.20", GameId = "g", LoadId = "l" },
                    EventsAndNotifications = new()
                    {
                        NotificationCount = 1,
                        NotificationsTruncated = false,
                        UnreadableNotificationCount = 0,
                        RecentNotifications = new List<TurnNotificationDto>
                        {
                            new()
                            {
                                NotificationId = 91,
                                Category = "BattleAftermath",
                                DataType = "BattleAftermathNotificationData",
                                ViewerEmpireIndex = 0,
                                ObservedAtTurn = 11,
                                FirstSeenTurn = 11,
                                IsNewThisTurn = true,
                                Status = status,
                                Flags = flags,
                                Fields = new Dictionary<string, string>
                                {
                                    ["BattleGUID"] = "901",
                                    ["AttackerEmpireIndex"] = "0",
                                    ["AttackerResult"] = "Victory"
                                }
                            }
                        }
                    },
                    Military = new()
                };
                if (status != "Dismissed")
                    v.Military.ReportAcknowledgements.Add(new PendingReportAck
                    {
                        Viewer = 0, Turn = 11, ResultBattleGuid = 901, ReportId = key,
                        Action = BattlePin.Action, Phase = status, OwnParticipationVerified = true
                    });
                return v;
            }

            var before = Build("None", "DeletionLock", 10);
            var after = Build("Dismissed", "None", 11);
            Assert(BattlePin.Current(before, before.Military.ReportAcknowledgements[0]),
                "A native None battle aftermath pin was not recognized as current.");
            Assert(BattlePin.Dismissed(before, after, key),
                "A matching native Dismissed transition was not verified.");
            var altered = Build("Dismissed", "None", 11);
            altered.EventsAndNotifications.RecentNotifications[0].Fields["AttackerResult"] = "Defeat";
            Assert(!BattlePin.Dismissed(before, altered, key),
                "A changed battle result was accepted as the same notification dismissal.");
        });
    }
}
