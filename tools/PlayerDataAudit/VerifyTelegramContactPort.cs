using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>
/// C# port of tools/PlayerDataAudit/verify_telegram_contact.py.
/// Compiles the real DiplomaticTelegramBus, PlayerTelegramHistory, StrictInput, BoundContact,
/// and Telegram DTOs into an isolated temporary net8.0 fixture (in-memory mail only).
/// </summary>
public static class VerifyTelegramContactPort
{
    private const string ProbeTemplate = """
global using HumankindArena.PlayerScope;
using HumankindArena.Contracts;
using Amplitude.Mercury.Interop.AI;
using System;
using System.Threading;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Amplitude.Mercury.Interop.AI
{
    public sealed class GameSnapshot { public int Turn = 12; public Empire[] MajorEmpires; }
    public static class Snapshots { public static GameSnapshot Game = new(); }
    public sealed class Empire {
        public int EmpireIndex; public bool IsAlive = true; public string EmpireName;
        public Embassy[] EmbassiesByEmpireIndex = new Embassy[3];
    }
    public sealed class Embassy {
        public Empire OtherEmpire;
        public int OwnerEmpireIndex, OtherEmpireIndex;
        public bool IsKnown = true, FullyKnown = true;
    }
}
namespace HumankindLLMBridge
{
    public static class SandboxAccess {
        internal static object Mutex = new();
        public static string GameId = "fixture";
        internal static ManualResetEventSlim Began = new(false);
        public static object GetAiApiMutex() { var m = Mutex; Began.Set(); return m; }
    }
    public static class MainThreadWork {
        public static volatile bool IsInsideDispatchedWork;
        public const int DefaultTimeoutMs = DEFAULT_WAIT;
    }
    public static class OrderExecutor { public static volatile bool InsideOrderCheck; }
    public static class SnapshotSyncHook {
        public static string CurrentRulesLoadId = "A";
        public static string CacheKey => "game/" + CurrentRulesLoadId;
        public static bool MatchesLoad(string x) => x == CurrentRulesLoadId;
        public static int Invalidations;
        public static void InvalidateCache() => Invalidations++;
        public sealed class SnapshotUnavailableException : Exception {}
    }
    public static class Plugin { public static LogSink Log => null; }
    public sealed class LogSink { public void LogInfo(string x) {} }
    public static class DiplomacyRelationFacts { public static bool? FullyKnown(Embassy e) => e.FullyKnown; }
    public static class Runner {
        private static int checkedCount;
        static void Require(bool valid, string message) {
            if (!valid) throw new InvalidOperationException(message);
            checkedCount++;
        }
        static (bool ok, bool busy) Send(string text, int target = 1) {
            var r = DiplomaticTelegramBus.SendTelegram(new SendTelegramRequest {
                SenderEmpireIndex = 0, RecipientEmpireIndex = target, Message = text, Subject = "sample"
            }, 12, "A", out bool busy);
            return (r.ok, busy);
        }
        static T Contend<T>(Func<T> work, Action held, bool immediate = false) {
            Task<T> run;
            lock (SandboxAccess.Mutex) {
                SandboxAccess.Began.Reset(); run = Task.Run(work);
                Require(SandboxAccess.Began.Wait(3000), "worker never reached contact check");
                held();
                if (immediate) Require(run.Wait(450), "blocking inside game callback");
            }
            return run.GetAwaiter().GetResult();
        }
        public static void Main() {
            var group = Snapshots.Game.MajorEmpires = new[] { new Empire(), new Empire(), new Empire() };
            for (int i = 0; i < 3; i++) { group[i].EmpireIndex = i; group[i].EmpireName = "E" + i; }
            void Know(int me, int other) => group[me].EmbassiesByEmpireIndex[other] = new Embassy {
                OwnerEmpireIndex = me, OtherEmpireIndex = other, OtherEmpire = group[other] };
            Know(0, 1); Know(1, 0); Know(0, 2);
            int Received(int seat) => DiplomaticTelegramBus.GetFeed(seat).Telegrams.Count;
            Require(Contend(() => Send("one"), () => Thread.Sleep(800)) == (true, false), "lost slow valid contact");
            Require(Received(1) == 1 && Received(2) == 0 && Received(0) == 1, "wrong recipient");
            Require(Send("one") == (false, false) && Received(1) == 1, "duplicate delivered");
            Require(Contend(() => Received(1), () => Thread.Sleep(800)) == 1, "feed lost a covered message");
            Require(Send("two", 2) == (false, false), "one-way contact sent");
            Require(Contend(() => Send("three"), () => group[1].IsAlive = false) == (false, false), "eliminated recipient sent");
            group[1].IsAlive = true;
            Require(Contend(() => Send("four"), () => Snapshots.Game.Turn++) == (false, false), "cross-turn send");
            Snapshots.Game.Turn--;
            Require(Contend(() => Send("five"), () => SandboxAccess.Mutex = new()) == (false, false), "mutex replacement");
            MainThreadWork.IsInsideDispatchedWork = true;
            Require(Contend(() => Send("six"), () => {}, true) == (false, true), "missing callback busy flag");
            MainThreadWork.IsInsideDispatchedWork = false;
            OrderExecutor.InsideOrderCheck = true;
            Require(Contend(() => Send("seven"), () => {}, true) == (false, true), "missing order barrier busy flag");
            OrderExecutor.InsideOrderCheck = false;
            Require(Received(1) == 1 && Received(2) == 0 && SnapshotSyncHook.Invalidations == 1, "preflight had side effects");
            int broadcastRecipient = 0 - 1;
            Require(Send("broadcast", broadcastRecipient) == (true, false), "broadcast lost");
            Know(2, 0);
            Require(Received(2) == 0 && Received(1) == 2, "a past broadcast reached a new contact");
            var feed = DiplomaticTelegramBus.GetFeed(null, 11);
            Require(feed.Audience == "Observer" && feed.GameId == SandboxAccess.GameId &&
                feed.LoadId == SnapshotSyncHook.CurrentRulesLoadId && feed.NumberOfMajorEmpires == 3 &&
                feed.SinceTurn == 11 && feed.ViewerEmpireIndex == null && feed.Telegrams.Count == 2 &&
                feed.Telegrams.TrueForAll(m => !m.MailboxEmpireIndex.HasValue && m.MailboxLoadId == null),
                "observer feed missing scope or carried a mailbox identity");
            var mail = DiplomaticTelegramBus.GetFeed(1, 12);
            Require(mail.Audience == "Mailbox" && mail.GameId == feed.GameId && mail.LoadId == feed.LoadId &&
                mail.SinceTurn == 12 && mail.ViewerEmpireIndex == 1 &&
                mail.Telegrams.TrueForAll(m => m.MailboxEmpireIndex == 1 && m.MailboxLoadId == mail.LoadId),
                "wrong player scope");
            bool Block(int? viewer) {
                try { DiplomaticTelegramBus.GetFeed(viewer); return false; }
                catch (SnapshotSyncHook.SnapshotUnavailableException) { return true; }
            }
            int negSeat = 0 - 1;
            Require(Block(negSeat) && Block(3), "invalid seat read");
            bool Invalid(Dictionary<string, string> query) {
                try { DiplomaticTelegramBus.GetRequestedFeed(query); return false; }
                catch (PlayerInputError) { return true; }
            }
            Require(Invalid(null) && Invalid(new() { { "empir", "1" } }) &&
                Invalid(new() { { "empire", "1" }, { "Empire", "2" } }), "missing or misspelled mailbox filter");
            Require(Invalid(new() { { "empire", "" } }) && Invalid(new() { { "empire", "-1" } }) &&
                Invalid(new() { { "sinceTurn", "-1" } }) && Invalid(new() { { "empire", "1.0" } }), "malformed scope");
            var observed = DiplomaticTelegramBus.GetRequestedFeed(new Dictionary<string, string>());
            var known = DiplomaticTelegramBus.GetRequestedFeed(new Dictionary<string, string> { { "Empire", "0" }, { "sinceTurn", "12" } });
            Require(observed.Audience == "Observer" && observed.ViewerEmpireIndex == null &&
                known.Audience == "Mailbox" && known.ViewerEmpireIndex == 0 && known.Telegrams.Count == 2,
                "operator and seat-zero mailbox mixed");
            group[2].EmpireIndex = 1;
            Require(Block(1) && Block(null), "duplicate roster");
            Require(Send("bad-roster") == (false, false), "sent to a duplicate roster");
            group[2].EmpireIndex = 2;
            Snapshots.Game.Turn = 11;
            var old = DiplomaticTelegramBus.SendTelegram(new SendTelegramRequest {
                SenderEmpireIndex = 0, RecipientEmpireIndex = broadcastRecipient, Message = "reverse"
            }, 11, "A", out bool busy);
            Require(!old.ok && !busy && Block(1) && Block(null), "rewound clock changed a mailbox");
            Snapshots.Game.Turn = 12;
            Require(Received(0) == 2 && Received(1) == 2 && Received(2) == 0 &&
                DiplomaticTelegramBus.GetFeed(null).Telegrams.Count == 2, "partial dispatch after rewind");
            Require(Contend(() => Send("old"), () => SnapshotSyncHook.CurrentRulesLoadId = "new") == (false, false), "stale load");
            Require(Received(1) == 0 && Received(0) == 0 && SnapshotSyncHook.Invalidations == 2, "reload retained mail");
            Console.WriteLine($"Telegram contact checks passed {checkedCount} assertions. Isolated in-memory mail only.");
        }
    }
}
""";

    public static int RunSelfTest(string repoRoot)
    {
        string src = Path.Combine(Path.GetFullPath(repoRoot), "src");
        string bus = Path.Combine(src, "HumankindLLMBridge", "DiplomaticTelegramBus.cs");
        string hist = Path.Combine(src, "PlayerScope", "BridgeGuard", "PlayerTelegramHistory.cs");
        string strict = Path.Combine(src, "PlayerScope", "BridgeGuard", "StrictInput.cs");
        string sentinelAttr = Path.Combine(src, "HumankindArena.Contracts", "NativeSentinelAttribute.cs");
        string guardsPath = Path.Combine(src, "PlayerScope", "BridgeGuard", "DiplomaticViewerRules.cs");
        string typesPath = Path.Combine(src, "HumankindArena.Contracts", "ActionAndTurnBarrierModels.cs");
        string syncPath = Path.Combine(src, "HumankindLLMBridge", "MainThreadWork.cs");

        string guards = File.ReadAllText(guardsPath, Encoding.UTF8).TrimStart('\uFEFF');
        var contactMatch = Regex.Match(guards, @"public static bool BoundContact\([^;]*?;");
        if (!contactMatch.Success) throw new InvalidDataException("BoundContact not found in DiplomaticViewerRules.cs.");

        string types = File.ReadAllText(typesPath, Encoding.UTF8).TrimStart('\uFEFF');
        int dtoStart = types.IndexOf("public sealed class DiplomaticTelegramDto", StringComparison.Ordinal);
        int dtoEnd = types.IndexOf("public sealed class UpdateScratchpadRequest", StringComparison.Ordinal);
        if (dtoStart < 0 || dtoEnd <= dtoStart) throw new InvalidDataException("DiplomaticTelegramDto slice not found.");
        string dtos = types.Substring(dtoStart, dtoEnd - dtoStart);

        string sync = File.ReadAllText(syncPath, Encoding.UTF8).TrimStart('\uFEFF');
        var waitMatch = Regex.Match(sync, @"internal const int DefaultTimeoutMs\s*=\s*(\d+);");
        if (!waitMatch.Success) throw new InvalidDataException("DefaultTimeoutMs not found in MainThreadWork.cs.");
        string wait = waitMatch.Groups[1].Value;

        string tempDir = Path.Combine(Path.GetTempPath(), "arena-mail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var proj = new XDocument(
                new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
                    new XElement("PropertyGroup",
                        new XElement("OutputType", "Exe"),
                        new XElement("TargetFramework", "net8.0"),
                        new XElement("NuGetAudit", "false")),
                    new XElement("ItemGroup",
                        new XElement("Compile", new XAttribute("Include", bus), new XAttribute("Link", Path.GetFileName(bus))),
                        new XElement("Compile", new XAttribute("Include", hist), new XAttribute("Link", Path.GetFileName(hist))),
                        new XElement("Compile", new XAttribute("Include", strict), new XAttribute("Link", Path.GetFileName(strict))),
                        new XElement("Compile", new XAttribute("Include", sentinelAttr), new XAttribute("Link", Path.GetFileName(sentinelAttr))))));
            File.WriteAllText(Path.Combine(tempDir, "Probe.csproj"), proj.ToString(SaveOptions.DisableFormatting), Encoding.UTF8);
            string program = ProbeTemplate.Replace("DEFAULT_WAIT", wait, StringComparison.Ordinal)
                + "\nnamespace HumankindArena.Contracts {" + dtos + "}\n"
                + "namespace HumankindArena.PlayerScope { public static class DiplomaticViewerRules { "
                + contactMatch.Value + " } }\n";
            File.WriteAllText(Path.Combine(tempDir, "Program.cs"), program, Encoding.UTF8);
            File.WriteAllText(Path.Combine(tempDir, "NuGet.Config"),
                "<configuration><packageSources><clear /></packageSources></configuration>", Encoding.UTF8);

            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = tempDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("run");
            psi.ArgumentList.Add("--project");
            psi.ArgumentList.Add(Path.Combine(tempDir, "Probe.csproj"));
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("Release");
            // This temporary project builds independently of the outer test host.
            psi.ArgumentList.Add("--disable-build-servers");
            psi.ArgumentList.Add("-p:UseSharedCompilation=false");
            psi.ArgumentList.Add("-p:BuildInParallel=false");
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            psi.Environment["DOTNET_NOLOGO"] = "1";

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
            proc.StandardInput.Close();
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(120000))
            {
                try { proc.Kill(entireProcessTree: true); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                Console.Error.WriteLine("VerifyTelegramContactPort timed out.");
                return 1;
            }
            string stdout = outTask.GetAwaiter().GetResult();
            string stderr = errTask.GetAwaiter().GetResult();
            if (!string.IsNullOrEmpty(stdout)) Console.Write(stdout);
            if (!string.IsNullOrEmpty(stderr)) Console.Error.Write(stderr);
            return proc.ExitCode;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception ex) { Console.Error.WriteLine("Cleanup warning: " + ex.Message); }
        }
    }
}
