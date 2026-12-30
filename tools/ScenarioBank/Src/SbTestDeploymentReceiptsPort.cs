using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Full C# port of tools/ScenarioBank/test_deployment_receipts.py (all 19 adversarial replay tests
/// exercising live PlayerDataAudit.dll --audit-deployment when compiled, plus unconditional
/// structural checks across all 10 deployment20/siege20/field20 specs and strict JSON hygiene).
/// </summary>
public static class SbTestDeploymentReceiptsPort
{
    private const int Unset = 0 - 1;
    private static readonly string[] ExpectedSpecs =
    {
        "deployment20.t356.json", "deployment20-next.t356.json", "deployment20-first.t356.json",
        "deployment20-reverse.t356.json", "siege20-wait.t356.json", "siege20-surrender.t356.json",
        "siege20-abandon.t356.json", "field20-confirm.t147.json", "field20-deploy.t147.json",
        "field20-retreat.t147.json"
    };
    private static readonly JsonSerializerOptions TightJson = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };

    internal static (int ExitCode, string StdOut, string StdErr) InvokePda(string pdaDll, string repoRoot, params string[] cliArgs)
    {
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(pdaDll);
        psi.ArgumentList.Add(repoRoot);
        foreach (string a in cliArgs) psi.ArgumentList.Add(a);
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PlayerDataAudit");
        Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(30000))
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException ex)
            {
                throw new TimeoutException("PlayerDataAudit timed out while stopping: " + ex.Message, ex);
            }
            throw new TimeoutException("PlayerDataAudit timed out");
        }
        return (proc.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
    }

    internal static byte[] Enc(JsonNode? node) => ScenarioJson.Utf8NoBom.GetBytes(node == null ? "null" : node.ToJsonString(TightJson));
    internal static void WriteObj(string path, JsonNode obj) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, Enc(obj)); }
    internal static void WriteRows(string path, IEnumerable<JsonObject> items)
    {
        var sb = new StringBuilder();
        foreach (var x in items) sb.Append(x.ToJsonString(TightJson)).Append('\n');
        File.WriteAllBytes(path, ScenarioJson.Utf8NoBom.GetBytes(sb.ToString()));
    }
    internal static JsonObject CloneObj(JsonObject src) => src.DeepClone().AsObject();
    internal static JsonObject? ObjAt(JsonNode? n, string k) => n is JsonObject o && o[k] is JsonObject c ? c : null;
    internal static JsonArray? ArrAt(JsonNode? n, string k) => n is JsonObject o && o[k] is JsonArray a ? a : null;
    internal static JsonObject? Sel0(JsonObject tool, string side) => ObjAt(ArrAt(ObjAt(ObjAt(tool, "Observation"), side), "Selections")?[0], "OwnBattle");
    internal static bool IsTrue(JsonNode? n) => ScenarioJson.IsBool(n, out bool b) && b;
    internal static bool IsFalse(JsonNode? n) => ScenarioJson.IsBool(n, out bool b) && !b;
    internal static bool IsInt(JsonNode? n, long expected) => ScenarioJson.IsExactInt(n, out long v) && v == expected;
    internal static string StrPy(JsonNode? n) => n == null ? "None" : ScenarioJson.IsBool(n, out bool b) ? (b ? "True" : "False") :
        ScenarioJson.IsStr(n, out string s) ? s : n.ToJsonString(TightJson);
    internal static string? FindPdaDll(string repoRoot)
    {
        string rel = Path.Combine(repoRoot, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
        return File.Exists(rel) ? rel : null;
    }

    internal sealed class DeploymentTrial : IDisposable
    {
        public string Tmp, CasesDir, SpecPath, Tag, OperatorDir, OpeningDir, RunDir, ArchiveDir;
        public JsonObject Plan, Manifest, Report;
        public List<JsonObject> Players = new(), Orders = new(), Tools = new(), Executions = new();

        public DeploymentTrial(string repoRoot, string variant, bool field = false)
        {
            Tmp = ScenarioJson.CreatePhysicalTempDir("sb_dep_");
            Directory.CreateDirectory(Tmp);
            CasesDir = Path.Combine(repoRoot, "docs", "cases");
            Tag = new string('1', 32);
            OperatorDir = Path.Combine(Tmp, "Operator");
            OpeningDir = Path.Combine(Tmp, "opening");
            string file = variant + (field ? ".t147.json" : ".t356.json");
            SpecPath = Path.Combine(Tmp, file);
            File.Copy(Path.Combine(CasesDir, file), SpecPath, overwrite: true);
            Plan = ScenarioJson.ReadStrictObject(SpecPath);
            int turn = field ? 147 : 356;
            string runName = field ? "20261216_012345_prepare_147_operator" : "20261216_012345_prepare_356_operator";
            RunDir = Path.Combine(OperatorDir, Tag, runName);
            ArchiveDir = Path.Combine(OpeningDir, "turns", $"turn_{turn:D4}");
            Directory.CreateDirectory(RunDir);
            Directory.CreateDirectory(ArchiveDir);
            JsonArray steps = Plan["AtHandoff"]!.AsArray();
            int n = steps.Count;
            Manifest = new JsonObject
            {
                ["RunId"] = runName, ["Status"] = "Completed", ["GameId"] = "game", ["LastLoadId"] = "scope",
                ["NumberOfMajorEmpires"] = 4, ["FirstRecordedTurn"] = turn, ["LastRecordedTurn"] = turn,
                ["WorldWidth"] = 100, ["WorldHeight"] = 60, ["TotalLlmCalls"] = 0, ["TotalPromptTokens"] = 0,
                ["TotalCompletionTokens"] = 0, ["TotalCommandsExecuted"] = n, ["TotalCommandsSucceeded"] = n,
                ["TotalCommandsFailed"] = 0, ["TotalToolCalls"] = n, ["AppliedOrders"] = n, ["PendingOrders"] = 0,
                ["RejectedOrders"] = 0, ["TurnControlRows"] = 0, ["VerifiedQueueMembers"] = 0, ["NonGameRows"] = 0
            };
            var mods = new JsonObject { ["Bridge"] = new string('a', 32), ["Simulation"] = new string('b', 32), ["Contracts"] = new string('c', 32) };
            var planCopy = CloneObj(Plan);
            foreach (JsonObject s in planCopy["AtHandoff"]!.AsArray().OfType<JsonObject>()) { s["Turn"] = Unset; s["ExpectedPurchased"] = null; }
            planCopy["Stocks"] = new JsonArray(); planCopy["BeforeHandoff"] = new JsonArray();
            planCopy["NewGame"] = null; planCopy["Players"] = null; planCopy["TimeoutSeconds"] = 21600;
            Report = new JsonObject
            {
                ["Schema"] = 2, ["FingerprintVersion"] = 14, ["Plan"] = planCopy, ["PreparationId"] = Tag,
                ["BeforeTargetOrders"] = new string('d', 64), ["GameId"] = "game", ["LoadId"] = "scope", ["PluginVersion"] = "0.6.20",
                ["Modules"] = mods, ["Build"] = new JsonObject { ["Game"] = mods.DeepClone(), ["Contracts"] = new string('c', 32), ["Host"] = new string('e', 32), ["Client"] = new string('f', 32), ["ManualsSha256"] = new string('d', 64) },
                ["ConditionsMet"] = true, ["Failures"] = new JsonArray(), ["Turn"] = turn, ["StartFrame"] = 100, ["EndFrame"] = 102, ["DistinctCaptureFrames"] = 3,
                ["Captures"] = new JsonArray(new[] { 100, 101, 102 }.Select(f => (JsonNode)new JsonObject { ["SandboxFrame"] = f, ["Fingerprint"] = new string('7', 64), ["Automatic"] = false }).ToArray()),
                ["Fingerprint"] = new string('7', 64)
            };
            for (int seat = 0; seat < 4; seat++)
            {
                string role = seat == 1 ? "Attacker" : "Defender";
                var vt = new JsonObject { ["EmpireIndex"] = seat, ["ViewerRole"] = role, ["OwnGroupRole"] = role, ["OwnContenderVerified"] = true, ["ForceAIControl"] = false, ["PlayerControlEnabled"] = true, ["CurrentTurn"] = 0, ["BattleState"] = "ContenderRound", ["DeploymentReady"] = true };
                var b = new JsonObject { ["BattleGuid"] = 45641, ["AttackerEmpireIndex"] = 1, ["DefenderEmpireIndex"] = 2, ["ViewerTurn"] = vt, ["IsFinished"] = false, ["CurrentRound"] = variant.EndsWith("-next", StringComparison.Ordinal) ? 1 : 0, ["BattleState"] = "ContenderRound", ["EmpirePlayingIndex"] = 1 };
                var mil = new JsonObject { ["ActiveBattles"] = seat is 1 or 2 ? new JsonArray(b) : new JsonArray(), ["ActiveSieges"] = new JsonArray(), ["RetainedBattleResults"] = new JsonArray() };
                if (field) mil["ActiveBattles"] = new JsonArray();
                else if (seat is 1 or 2 && (variant.EndsWith("-surrender", StringComparison.Ordinal) || variant.EndsWith("-abandon", StringComparison.Ordinal))) mil["ActiveBattles"] = new JsonArray();
                else if (variant.EndsWith("-first", StringComparison.Ordinal)) { b["BattleState"] = "Deployment"; vt["BattleState"] = "Deployment"; b["CurrentRound"] = Unset; vt["DeploymentReady"] = seat == 1; }
                else if (variant.EndsWith("-wait", StringComparison.Ordinal)) { b["BattleState"] = "SiegeContinued"; vt["BattleState"] = "SiegeContinued"; b["CurrentRound"] = null; vt["WantsToContinueSiege"] = true; }
                Players.Add(new JsonObject { ["Meta"] = new JsonObject { ["EmpireIndex"] = seat, ["GameId"] = "game", ["LoadId"] = "scope", ["Turn"] = turn, ["SandboxFrame"] = 102, ["WorldWidth"] = 100, ["WorldHeight"] = 60, ["IsAlive"] = true, ["BridgeVersion"] = "0.6.20", ["NumberOfMajorEmpires"] = 4 }, ["UnavailableSections"] = new JsonArray(), ["Map"] = new JsonObject { ["HexTilesIncluded"] = true }, ["Military"] = mil });
            }
            if (field) BuildField(variant, steps);
            else BuildSiege(variant, steps);
            Flush();
        }

        private void BuildSiege(string variant, JsonArray steps)
        {
            for (int k = 1; k <= steps.Count; k++)
            {
                JsonObject step = steps[k - 1]!.AsObject();
                int seat = (int)(ScenarioJson.IsExactInt(step["Seat"], out long sv) ? sv : 0);
                string who = "operator-" + k, role = seat == 1 ? "Attacker" : "Defender", tag = k.ToString("x32");
                JsonObject p = step["Args"]!.AsObject();
                string? op = ScenarioJson.GetStrOrNull(p, "action");
                string act, kind;
                JsonObject parms;
                JsonObject proof = new();
                JsonObject? inp = null, outObj = null;
                if (k == 1) { act = "move_army"; kind = "OrderGoTo"; parms = new() { ["armyGuid"] = "33412", ["tileIndex"] = "873", ["maxTurns"] = "2" }; }
                else if (k == 2) { act = "diplomatic_action"; kind = "OrderDiplomaticAction"; parms = new() { ["otherEmpireIndex"] = "2", ["action"] = "DeclareFormalWar" }; }
                else if (k == 3) { act = "create_battle"; kind = "OrderCreateBattle"; parms = new() { ["attackerArmyGuid"] = "33412", ["tileIndex"] = "874", ["targetGuid"] = "4411", ["useInstantResolve"] = "false" }; proof["SubmittedTargetTile"] = 874; proof["SubmittedTargetKind"] = "District"; }
                else
                {
                    var own = new JsonObject { ["BattleGuid"] = 45641, ["EmpireIndex"] = seat, ["ViewerRole"] = role, ["OwnGroupRole"] = role, ["OwnContenderVerified"] = true, ["ForceAIControl"] = false, ["PlayerControlEnabled"] = true, ["CurrentTurn"] = 0, ["BattleState"] = "Siege", ["IsFinished"] = false, ["CurrentRound"] = null };
                    JsonObject after = CloneObj(own);
                    parms = new() { ["battleGuid"] = "45641" };
                    if (ScenarioJson.GetStrOrNull(step, "Tool") == "siege_command")
                    {
                        parms["decision"] = op; act = "manage_siege";
                        kind = op switch { "assault" => "OrderBattleLaunchCityAssault", "abandon" => "OrderBattleAbandonSiege", "surrender" => "OrderBattleSurrender", _ => "OrderBattleContinueSiege" };
                        if (op == "continue") { own["CanContinueSiegeNow"] = true; var sg = new JsonObject { ["SiegeGuid"] = 88, ["ViewerRole"] = seat == 1 ? "Besieger" : "Defender", ["WantsToContinueSiege"] = false, ["WaitingForBesiegerFirstAction"] = true }; own["OwnSiege"] = sg; after["OwnSiege"] = CloneObj(sg); after["OwnSiege"]!["WantsToContinueSiege"] = true; }
                        else if (op == "assault") after["BattleState"] = "Confirmation";
                        else if (op == "abandon") own["CanAbandonSiegeNow"] = true;
                        else own["CanSurrenderNow"] = true;
                    }
                    else if (op == "confirm") { act = "confirm_battle"; kind = "OrderBattleConfirmation"; own["BattleState"] = "Confirmation"; own["OwnConfirmationReady"] = false; own["CanConfirmNow"] = true; after["BattleState"] = seat == 1 ? "Confirmation" : "Unstack"; after["OwnConfirmationReady"] = true; }
                    else
                    {
                        bool end = op == "end_round";
                        act = "battle_tactical"; kind = end ? "OrderBattleEndRound" : "OrderBattleEndDeployment";
                        string phase = end ? "ContenderRound" : "Deployment"; int r = end ? 0 : Unset;
                        parms["operation"] = op; parms["phase"] = phase; parms["round"] = r.ToString(); parms["battleTurn"] = "0"; parms["battleUnitGuid"] = "0"; parms["tileIndex"] = Unset.ToString(); parms["target"] = ""; parms["from"] = Unset.ToString();
                        own["BattleState"] = phase; own["CurrentRound"] = r; own["OwnActing"] = end ? true : null; own["DeploymentReady"] = end; own["OwnEndRoundCount"] = 0;
                        after["BattleState"] = end ? "ContenderRoundAcknowledge" : "Deployment"; after["OwnActing"] = false; after["CurrentRound"] = r; after["DeploymentReady"] = true; after["OwnEndRoundCount"] = end ? 1 : 0;
                        var sel = new JsonObject { ["Viewer"] = seat, ["Turn"] = 356, ["GameId"] = "game", ["LoadId"] = "scope", ["BattleGuid"] = 45641, ["Phase"] = phase, ["Round"] = r, ["BattleTurn"] = 0, ["Unit"] = 0, ["From"] = Unset, ["To"] = Unset, ["Target"] = "", ["ReservePosition"] = 0, ["PenultimateTileIndex"] = null };
                        if (end) proof["ObservedEndRound"] = sel;
                        else proof["ObservedEndDeployment"] = new JsonObject { ["ActionId"] = who, ["EventType"] = "EndDeployment", ["EmpireIndex"] = seat, ["OwnGroupRole"] = role, ["DeploymentReady"] = true, ["SelectionFrame"] = 6 * k + 1, ["ObservedAtFrame"] = 6 * k + 2, ["Selection"] = sel };
                    }
                    inp = new JsonObject { ["OwnBattle"] = own };
                    if (op is not ("surrender" or "abandon")) outObj = new JsonObject { ["OwnBattle"] = after };
                }
                AddStep(356, k, seat, who, tag, ScenarioJson.GetStrOrNull(step, "Tool")!, p, act, kind, parms, proof, inp, outObj);
            }
        }

        private void BuildField(string variant, JsonArray steps)
        {
            if (variant == "field20-retreat") Deliver(1, field: true);
            else Players[1]["Military"]!["ActiveBattles"] = new JsonArray(new JsonObject
            {
                ["BattleGuid"] = 7826, ["IsFinished"] = false, ["IsAmbush"] = false, ["BattleState"] = "Deployment", ["AttackerEmpireIndex"] = 5, ["DefenderEmpireIndex"] = 1,
                ["ViewerTurn"] = new JsonObject { ["EmpireIndex"] = 1, ["BattleState"] = "Deployment", ["ViewerRole"] = "Defender", ["OwnGroupRole"] = "Defender", ["OwnContenderVerified"] = true, ["PlayerControlEnabled"] = true, ["ForceAIControl"] = false, ["OwnConfirmationReady"] = true, ["CurrentTurn"] = 0, ["DeploymentReady"] = variant == "field20-deploy" }
            });
            for (int k = 1; k <= steps.Count; k++)
            {
                JsonObject step = steps[k - 1]!.AsObject(); JsonObject p = step["Args"]!.AsObject();
                string op = ScenarioJson.GetStrOrNull(p, "action")!, who = "operator-" + k, tag = k.ToString("x32"), phase = k == 1 ? "Confirmation" : "Deployment";
                var item = new JsonObject { ["BattleGuid"] = 7826, ["EmpireIndex"] = 1, ["ViewerRole"] = "Defender", ["OwnGroupRole"] = "Defender", ["OwnContenderVerified"] = true, ["PlayerControlEnabled"] = true, ["ForceAIControl"] = false, ["OwnConfirmationReady"] = k != 1, ["CurrentRound"] = Unset, ["CurrentTurn"] = 0, ["IsFinished"] = false, ["BattleState"] = phase, ["CanRetreatNow"] = k == 1, ["CanConfirmNow"] = k == 1, ["DeploymentReady"] = false };
                var parms = new JsonObject { ["battleGuid"] = "7826" }; var proof = new JsonObject();
                string act, kind; JsonObject updated;
                if (op == "retreat") { act = "retreat_battle"; kind = "OrderBattleRetreat"; updated = new() { ["OwnRetreatResult"] = new JsonObject { ["BattleGuid"] = 7826, ["NotificationId"] = 19, ["ObservedAtTurn"] = 147, ["SeenInFrame"] = 9, ["OwnGroupRole"] = "Defender", ["VictoryType"] = "Retreat", ["GroupResult"] = "Defeat", ["NumberOfRounds"] = 0 } }; }
                else if (op == "confirm") { act = "confirm_battle"; kind = "OrderBattleConfirmation"; var a = CloneObj(item); a["OwnConfirmationReady"] = true; updated = new() { ["OwnBattle"] = a }; }
                else
                {
                    act = "battle_tactical"; kind = "OrderBattleEndDeployment"; var a = CloneObj(item); a["DeploymentReady"] = true; updated = new() { ["OwnBattle"] = a };
                    parms["operation"] = op; parms["phase"] = phase; parms["round"] = Unset.ToString(); parms["battleTurn"] = "0"; parms["battleUnitGuid"] = "0"; parms["tileIndex"] = Unset.ToString(); parms["target"] = ""; parms["from"] = Unset.ToString();
                    proof["ObservedEndDeployment"] = new JsonObject { ["ActionId"] = who, ["EventType"] = "EndDeployment", ["EmpireIndex"] = 1, ["OwnGroupRole"] = "Defender", ["DeploymentReady"] = true, ["SelectionFrame"] = 13, ["ObservedAtFrame"] = 14, ["Selection"] = new JsonObject { ["Viewer"] = 1, ["Turn"] = 147, ["GameId"] = "game", ["LoadId"] = "scope", ["BattleGuid"] = 7826, ["Phase"] = "Deployment", ["Round"] = Unset, ["BattleTurn"] = 0, ["Unit"] = 0, ["From"] = Unset, ["To"] = Unset, ["Target"] = "", ["ReservePosition"] = 0, ["PenultimateTileIndex"] = null } };
                }
                AddStep(147, k, 1, who, tag, ScenarioJson.GetStrOrNull(step, "Tool")!, p, act, kind, parms, proof, new() { ["OwnBattle"] = item }, updated);
            }
        }

        private void AddStep(int turn, int k, int seat, string who, string tag, string tool, JsonObject args, string act, string kind, JsonObject parms, JsonObject proof, JsonObject? inp, JsonObject? outObj)
        {
            var obs = new JsonObject { ["Turn"] = turn, ["EmpireIndex"] = seat, ["GameId"] = "game", ["LoadId"] = "scope", ["InputFrame"] = 6 * k, ["ReturnedFrame"] = 6 * k + 3, ["ActionIds"] = new JsonArray(who), ["Input"] = new JsonObject { ["Selections"] = new JsonArray(inp), ["UnavailableSections"] = new JsonArray() }, ["Returned"] = new JsonObject { ["Selections"] = new JsonArray(outObj), ["UnavailableSections"] = new JsonArray() } };
            var res = new JsonObject { ["ActionId"] = who, ["ActionType"] = act, ["OrderType"] = kind, ["Succeeded"] = true, ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["PostOrderResponseValue"] = 1, ["IsTimeout"] = false, ["OutcomeKind"] = 1 };
            foreach (var kv in proof) res[kv.Key] = kv.Value?.DeepClone();
            var ord = new JsonObject { ["Turn"] = turn, ["EmpireIndex"] = seat, ["Round"] = k, ["ToolCallId"] = who, ["ReceiptId"] = tag, ["SubPhase"] = k, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Operator", ["Parameters"] = CloneObj(parms), ["Outcome"] = "Applied" };
            foreach (var kv in res) ord[kv.Key] = kv.Value?.DeepClone();
            Orders.Add(ord);
            Tools.Add(new JsonObject { ["Turn"] = turn, ["EmpireIndex"] = seat, ["Round"] = k, ["ToolCallId"] = who, ["ReceiptId"] = tag, ["ToolName"] = tool, ["ArgumentsJson"] = args.ToJsonString(TightJson), ["Observation"] = obs, ["OrderRows"] = 1, ["VerifiedActions"] = 1, ["PendingVerification"] = false, ["IsEndTurnGate"] = false, ["Succeeded"] = true });
            Executions.Add(new JsonObject { ["Turn"] = turn, ["EmpireIndex"] = seat, ["Round"] = k, ["ToolCallId"] = who, ["ReceiptId"] = tag, ["SubPhase"] = k, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Operator", ["Request"] = new JsonObject { ["ExpectedTurn"] = turn, ["Commands"] = new JsonArray(new JsonObject { ["ActionId"] = who, ["ActionType"] = act, ["Parameters"] = CloneObj(parms) }) }, ["Response"] = new JsonObject { ["EmpireIndex"] = seat, ["Turn"] = turn, ["TotalCommands"] = 1, ["SucceededCount"] = 1, ["FailedCount"] = 0, ["Results"] = new JsonArray(res) } });
        }

        public JsonObject Deliver(int seat, bool field = false, bool linked = false)
        {
            string role = seat == 1 && !field ? "Attacker" : "Defender";
            int turn = (int)(ScenarioJson.IsExactInt(Plan["TargetTurn"], out long tv) ? tv : 356);
            bool won = !field && seat == (Path.GetFileName(SpecPath).StartsWith("siege20-surrender", StringComparison.Ordinal) ? 1 : 2);
            var body = new JsonObject { ["BattleGUID"] = field ? 7826 : 45641, ["VictoryType"] = linked ? "None" : (field ? "Retreat" : "Surrender"), ["WasSiege"] = !field, ["WasAmbush"] = false, ["NumberOfRounds"] = 0, [role + "EmpireIndex"] = seat, [role + "Result"] = linked ? "Draw" : (won ? "Victory" : "Defeat"), [role + "Units"] = 3, [role + "DeadUnits"] = 0 };
            if (!field) { body["AttackerEmpireIndex"] = 1; body["DefenderEmpireIndex"] = 2; }
            var fields = new JsonObject(); foreach (var kv in body) fields[kv.Key] = StrPy(kv.Value);
            var ev = new JsonObject { ["ViewerEmpireIndex"] = seat, ["FirstSeenTurn"] = turn, ["ObservedAtTurn"] = turn, ["IsNewThisTurn"] = true, ["NotificationId"] = 19, ["Category"] = "BattleAftermath", ["DataType"] = "BattleAftermathNotificationData", ["Payload"] = body, ["Fields"] = fields };
            var notes = new JsonArray(ev);
            if (linked) { string tag = won ? "BattleWon" : "BattleLost"; ev["ParticipantVerdictNotificationId"] = 18; notes.Insert(0, new JsonObject { ["ViewerEmpireIndex"] = seat, ["FirstSeenTurn"] = turn, ["ObservedAtTurn"] = turn, ["IsNewThisTurn"] = true, ["Category"] = tag, ["DataType"] = tag + "NotificationData", ["NotificationId"] = 18, ["Fields"] = new JsonObject { ["OtherEmpireIndex"] = (3 - seat).ToString(), ["IsAmbush"] = "False", ["IsSiege"] = "True" } }); }
            Players[seat]["Military"]!["RetainedBattleResults"] = new JsonArray();
            Players[seat]["EventsAndNotifications"] = new JsonObject { ["NotificationCount"] = notes.Count, ["UnreadableNotificationCount"] = 0, ["NotificationsTruncated"] = false, ["RecentNotifications"] = notes };
            return ev;
        }

        public void SignSiege(string mode)
        {
            bool defend = mode == "surrender"; int actor = defend ? 2 : 1;
            Report["ObservedSiegeResolution"] = new JsonObject { ["PreparationId"] = Tag, ["GameId"] = "game", ["LoadId"] = "scope", ["Turn"] = 356, ["EmpireIndex"] = actor, ["ActionId"] = "operator-4", ["BattleGuid"] = 45641, ["OwnGroupRole"] = defend ? "Defender" : "Attacker", ["OrderType"] = defend ? "OrderBattleSurrender" : "OrderBattleAbandonSiege", ["VictoryType"] = "Surrender", ["OwnResult"] = "Defeat", ["BattleState"] = "Finished", ["EntryFrame"] = 25, ["FinishFrame"] = 26, ["NotificationId"] = 177 };
            Players[actor]["EventsAndNotifications"] = new JsonObject { ["NotificationCount"] = 1, ["NotificationsTruncated"] = false, ["UnreadableNotificationCount"] = 0, ["RecentNotifications"] = new JsonArray(new JsonObject { ["NotificationId"] = 177, ["Category"] = "BattleLost", ["DataType"] = "BattleLostNotificationData", ["ObservedAtTurn"] = 356, ["FirstSeenTurn"] = 356, ["IsNewThisTurn"] = true, ["ViewerEmpireIndex"] = actor, ["Fields"] = new JsonObject { ["IsSiege"] = "True", ["IsAmbush"] = "False", ["IsRetreat"] = "True" }, ["Payload"] = new JsonObject { ["IsSiege"] = true, ["IsAmbush"] = false, ["IsRetreat"] = true } }) };
            Flush();
        }

        public void Flush()
        {
            var hashes = new JsonArray();
            for (int seat = 0; seat < Players.Count; seat++)
            {
                byte[] raw = Enc(Players[seat]); hashes.Add(ScenarioJson.Sha256HexLower(raw));
                string dest = Path.Combine(ArchiveDir, "empire_" + seat, "human_view.json.gz"); Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var ms = new MemoryStream(); using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(raw, 0, raw.Length);
                File.WriteAllBytes(dest, ms.ToArray());
            }
            Report["ArchiveSeatSha256"] = hashes;
            WriteObj(Path.Combine(ArchiveDir, "operator.json"), Report);
            WriteObj(Path.Combine(Path.GetDirectoryName(SpecPath)!, Path.GetFileNameWithoutExtension(SpecPath) + "." + Tag + ".operator.json"), Report);
            WriteObj(Path.Combine(RunDir, "match_manifest.json"), Manifest);
            WriteRows(Path.Combine(RunDir, "action_audit.jsonl"), Orders);
            WriteRows(Path.Combine(RunDir, "tool_calls.jsonl"), Tools);
            int turn = (int)(ScenarioJson.IsExactInt(Plan["TargetTurn"], out long tv) ? tv : 356);
            for (int k = 1; k <= Executions.Count; k++)
                WriteObj(Path.Combine(RunDir, "turns", $"turn_{turn:D4}", "empire_" + Executions[k - 1]["EmpireIndex"], $"execution_subphase_{k:D2}.json"), Executions[k - 1]);
        }

        public (int Code, JsonObject Json) Verify(string pdaDll, string repoRoot, string? specSha = null)
        {
            var a = specSha == null ? new[] { "--audit-deployment", "--spec", SpecPath, "--opening", OpeningDir, "--operator-root", OperatorDir }
                : new[] { "--audit-deployment", "--spec", SpecPath, "--opening", OpeningDir, "--operator-root", OperatorDir, "--spec-sha256", specSha };
            var (code, stdout, _) = InvokePda(pdaDll, repoRoot, a);
            return (code, ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(stdout.Trim())));
        }

        public void Dispose() { if (Directory.Exists(Tmp)) Directory.Delete(Tmp, recursive: true); }
    }

    public static int RunSelfTest(string repoRoot)
    {
        string casesDir = Path.Combine(repoRoot, "docs", "cases");
        foreach (string name in ExpectedSpecs)
        {
            JsonObject spec = ScenarioJson.ReadStrictObject(Path.Combine(casesDir, name), rejectDuplicateKeys: true);
            int expectedTurn = name.Contains("t147", StringComparison.Ordinal) ? 147 : 356;
            ScenarioJson.Check(IsInt(spec["TargetTurn"], expectedTurn) && ScenarioJson.GetArr(spec, "AtHandoff") is JsonArray ah && ah.Count > 0, "spec valid: " + name);
            foreach (JsonObject s in spec["AtHandoff"]!.AsArray().OfType<JsonObject>())
                ScenarioJson.Check(ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(s, "Args"), "useInstantResolve") != "true", "no instant resolve: " + name);
        }
        bool dup = false;
        try { ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes("{\"ActionId\":\"a\",\"ActionId\":\"b\"}")); } catch (InvalidDataException) { dup = true; }
        ScenarioJson.Check(dup, "duplicate ActionId key rejected");

        string? pdaDll = FindPdaDll(repoRoot);
        if (pdaDll == null) { Console.WriteLine("SbTestDeploymentReceiptsPort self-test: 2/2 structural passed (PlayerDataAudit.dll absent; 19 live replay suites skipped)"); return 0; }

        void Must(string variant, bool field, Action<DeploymentTrial> mutate, int want, string label) { using var t = new DeploymentTrial(repoRoot, variant, field); mutate(t); t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == want, label); }
        var tests = new (string Name, Action Run)[]
        {
            ("test_specs", () => {
                foreach (string v in new[] { "deployment20", "deployment20-next", "deployment20-first", "deployment20-reverse", "siege20-wait", "siege20-surrender", "siege20-abandon" })
                {
                    using var t = new DeploymentTrial(repoRoot, v); var (c, r) = t.Verify(pdaDll, repoRoot);
                    bool late = v is "siege20-surrender" or "siege20-abandon";
                    ScenarioJson.Check(c == (late ? 3 : 0) && IsFalse(r["fullBattleVerified"]) && IsFalse(r["officialMatchVerified"]) && !r.ToJsonString().Contains("scope", StringComparison.Ordinal), v);
                    if (late) ScenarioJson.Check(IsFalse(r["pairedResult"]) && IsFalse(r["aftermathExpected"]) && ScenarioJson.GetStrOrNull(r, "verdict") == "no_bound_siege_resolution", v + " late");
                    if (v == "deployment20-next") ScenarioJson.Check(IsInt(r["endRound"]?[0], 1) && IsInt(r["endRound"]?[1], 2), "deployment20-next endRound");
                }
            }),
            ("test_deployment_invalid_actor_or_event", () => {
                foreach (var (k, x) in new (string, JsonNode?)[] { ("ActionId", "operator-8"), ("EventType", "EndEmpireRound"), ("EmpireIndex", 2), ("OwnGroupRole", "Defender"), ("ObservedAtFrame", 500), ("SelectionFrame", 41), ("DeploymentReady", null) })
                    Must("deployment20", false, t => t.Orders[6]["ObservedEndDeployment"]![k] = x?.DeepClone(), 2, "dep " + k);
                foreach (var (k, x) in new (string, JsonNode?)[] { ("GameId", "X"), ("LoadId", "Y"), ("Viewer", 2), ("BattleTurn", 1), ("Round", 0), ("Phase", "ContenderRound"), ("BattleGuid", 45642), ("Unit", 88) })
                    Must("deployment20", false, t => t.Orders[6]["ObservedEndDeployment"]!["Selection"]![k] = x?.DeepClone(), 2, "sel " + k);
            }),
            ("test_no_unverified_or_extra_orders", () => {
                Action<DeploymentTrial>[] edits = {
                    t => t.Orders[7].Remove("ObservedEndDeployment"), t => t.Orders[7]["PostOrderResponseValue"] = true, t => t.Orders[7]["Outcome"] = "PendingOrUnverified",
                    t => t.Tools[7]["ReceiptId"] = t.Tools[6]["ReceiptId"]!.DeepClone(), t => t.Tools[7]["Observation"]!["LoadId"] = "old", t => t.Tools[7]["ProviderCallSequence"] = 2,
                    t => Sel0(t.Tools[7], "Returned")!["DeploymentReady"] = false, t => t.Executions[7]["Response"]!["Results"]![0]!["ObservedEndDeployment"] = null,
                    t => t.Executions[7]["Request"]!["Commands"]![0]!["Parameters"]!["operation"] = "end_round", t => t.Orders.Add(CloneObj(t.Orders[0])),
                    t => t.Manifest["TotalLlmCalls"] = 1, t => t.Players[2]["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnContenderVerified"] = null,
                    t => t.Report["Plan"]!["AtHandoff"]![2]!["Args"]!["useInstantResolve"] = "true", t => t.Report["Plan"]!["Stocks"] = new JsonArray(new JsonObject { ["Seat"] = 1, ["Money"] = 50 }),
                    t => t.Report["Plan"]!["Players"] = new JsonObject { ["Seats"] = new JsonArray(1, 2) }, t => t.Report["Captures"]![1]!["Automatic"] = true
                };
                for (int i = 0; i < edits.Length; i++) Must("deployment20", false, edits[i], 2, "extra #" + i);
            }),
            ("test_precombat_siege_has_no_retained_reports", () => {
                foreach (string m in new[] { "siege20-surrender", "siege20-abandon" })
                    foreach (string kind in new[] { "Retreat", "Surrender", "None", "Extermination", "Attrition", "NoContest", "Other" })
                    {
                        using var t = new DeploymentTrial(repoRoot, m); int win = m == "siege20-surrender" ? 1 : 2;
                        foreach (int s in new[] { 1, 2 }) t.Players[s]["Military"]!["RetainedBattleResults"] = new JsonArray(new JsonObject { ["BattleGuid"] = 45641, ["GameId"] = "game", ["LoadId"] = "scope", ["ViewerEmpireIndex"] = s, ["ObservedAtTurn"] = 356, ["ObservedAtFrame"] = 88, ["OwnGroupRole"] = s == 1 ? "Attacker" : "Defender", ["NumberOfRounds"] = 0, ["WasSiege"] = true, ["WasAmbush"] = false, ["NotificationId"] = 11, ["GroupResult"] = s == win ? "Victory" : "Defeat", ["VictoryType"] = kind });
                        t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, m + " " + kind);
                        t.Players[2]["Military"]!["RetainedBattleResults"] = new JsonArray(); t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, m + " 1side " + kind);
                    }
            }),
            ("test_siege_closure_needs_absence_from_both_active_lists", () => {
                foreach (string m in new[] { "siege20-surrender", "siege20-abandon" })
                {
                    foreach (int s in new[] { 1, 2 }) foreach (string f in new[] { "ActiveBattles", "ActiveSieges" })
                        Must(m, false, t => t.Players[s]["Military"]![f] = new JsonArray(new JsonObject { ["BattleGuid"] = 45641 }), 2, m + " " + f);
                    Must(m, false, t => t.Tools[^1]["Observation"]!["Returned"] = t.Tools[^1]["Observation"]!["Input"]!.DeepClone(), 2, m + " unchanged");
                }
            }),
            ("test_sole_actor_receipt_is_not_a_paired_report", () => {
                foreach (string m in new[] { "surrender", "abandon" })
                {
                    using var t = new DeploymentTrial(repoRoot, "siege20-" + m); t.SignSiege(m); var (c, z) = t.Verify(pdaDll, repoRoot);
                    ScenarioJson.Check(c == 0 && z["pairedResult"] == null && IsTrue(z["ownResult"]) && IsFalse(z["hmacReverified"]) && !z.ToJsonString().Contains("NotificationId", StringComparison.Ordinal), "signed " + m);
                    t.Report.Remove("ObservedSiegeResolution"); t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 3, "unsigned " + m);
                }
            }),
            ("test_actor_receipt_cannot_change_side_turn_or_outcome", () => {
                foreach (var (k, v) in new (string, JsonNode?)[] { ("PreparationId", new string('a', 32)), ("GameId", "other"), ("LoadId", "other"), ("Turn", 357), ("EmpireIndex", 1), ("ActionId", "operator-3"), ("BattleGuid", 4411), ("OwnGroupRole", "Attacker"), ("OrderType", "OrderBattleAbandonSiege"), ("VictoryType", "Retreat"), ("OwnResult", "Victory"), ("BattleState", "Siege"), ("EntryFrame", 23), ("FinishFrame", 28), ("NotificationId", false), ("OtherResult", "Victory") })
                    Must("siege20-surrender", false, t => { t.SignSiege("surrender"); t.Report["ObservedSiegeResolution"]![k] = v?.DeepClone(); }, 2, "obs " + k);
                Must("siege20-abandon", false, t => { t.SignSiege("abandon"); t.Report["ObservedSiegeResolution"]!["VictoryType"] = "None"; }, 2, "abandon none");
                Must("siege20-surrender", false, t => { t.SignSiege("surrender"); t.Deliver(1); }, 2, "deliver 1");
                Must("deployment20", false, t => t.Report["ObservedSiegeResolution"] = new JsonObject(), 2, "empty obs");
            }),
            ("test_actor_receipt_still_needs_the_exact_delivered_loss", () => {
                Action<JsonObject>[] bads = { m => m["ViewerEmpireIndex"] = 1, m => m["ObservedAtTurn"] = 357, m => m["Category"] = "BattleWon", m => m["Fields"]!["IsRetreat"] = "False", m => m["Payload"]!["IsSiege"] = 1, m => m["Payload"]!["IsAmbush"] = true };
                foreach (var fn in bads) Must("siege20-surrender", false, t => { t.SignSiege("surrender"); fn(t.Players[2]["EventsAndNotifications"]!["RecentNotifications"]![0]!.AsObject()); }, 2, "bad notice");
                Action<JsonObject>[] inb = { i => { i["NotificationCount"] = 0; i["RecentNotifications"] = new JsonArray(); }, i => i["NotificationsTruncated"] = true, i => i["RecentNotifications"]![0]!["NotificationId"] = 175 };
                foreach (var fn in inb) Must("siege20-abandon", false, t => { t.SignSiege("abandon"); fn(t.Players[1]["EventsAndNotifications"]!.AsObject()); }, 3, "inbox");
                Must("siege20-surrender", false, t => { t.SignSiege("surrender"); var n = t.Players[2]["EventsAndNotifications"]!.AsObject(); n["NotificationCount"] = 2; n["RecentNotifications"]!.AsArray().Add(n["RecentNotifications"]![0]!.DeepClone()); }, 2, "dup notice");
            }),
            ("test_wrong_round", () => Must("deployment20-next", false, t => Sel0(t.Tools[^1], "Input")!["OwnActing"] = false, 2, "wrong round")),
            ("test_component_and_archive_scope", () => {
                Action<DeploymentTrial>[] edits = { t => t.Report["Build"]!["Contracts"] = new string('d', 32), t => t.Report["GameId"] = "other", t => t.Players[2]["Meta"]!["SandboxFrame"] = 99, t => t.Players[2]["Meta"]!["WorldSeed"] = 1, t => t.Players[2]["Military"]!["ActiveBattles"]![0]!["EmpirePlayingIndex"] = 2 };
                foreach (var fn in edits) Must("deployment20", false, fn, 2, "scope");
                using var cg = new DeploymentTrial(repoRoot, "deployment20"); using (var ms = new MemoryStream()) { using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true)) gz.Write(Encoding.UTF8.GetBytes("{}")); File.WriteAllBytes(Path.Combine(cg.ArchiveDir, "empire_2", "human_view.json.gz"), ms.ToArray()); }
                ScenarioJson.Check(cg.Verify(pdaDll, repoRoot).Code == 2, "corrupt gz");
            }),
            ("test_missing_report_or_mixed_data_is_never_certified", () => {
                using var t1 = new DeploymentTrial(repoRoot, "deployment20"); File.Delete(Path.Combine(Path.GetDirectoryName(t1.SpecPath)!, Path.GetFileNameWithoutExtension(t1.SpecPath) + "." + t1.Tag + ".operator.json")); ScenarioJson.Check(t1.Verify(pdaDll, repoRoot).Code == 2, "missing report");
                using var t2 = new DeploymentTrial(repoRoot, "deployment20"); File.WriteAllBytes(Path.Combine(t2.RunDir, "llm_calls.jsonl"), Encoding.UTF8.GetBytes("must not read")); ScenarioJson.Check(t2.Verify(pdaDll, repoRoot).Code == 2, "llm calls");
                using var t3 = new DeploymentTrial(repoRoot, "deployment20"); var z = t3.Verify(pdaDll, repoRoot).Json;
                ScenarioJson.Check(t3.Verify(pdaDll, repoRoot, new string('1', 64)).Code == 2 && t3.Verify(pdaDll, repoRoot, ScenarioJson.GetStrOrNull(z, "specSha256")).Code == 0, "specSha pin");
            }),
            ("test_field_input_never_credits_the_minor_or_infers_its_decision", () => {
                foreach (string c in new[] { "field20-confirm", "field20-deploy", "field20-retreat" })
                {
                    using var t = new DeploymentTrial(repoRoot, c, field: true); var (code, r) = t.Verify(pdaDll, repoRoot);
                    ScenarioJson.Check(code == 0 && r["pairedResult"] == null, c);
                    Sel0(t.Tools[0], "Input")!["OwnContenderVerified"] = false; t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, c + " unverified");
                }
            }),
            ("test_no_direct_siege_command_can_claim_an_aftermath", () => {
                foreach (string c in new[] { "siege20-surrender", "siege20-abandon" })
                    foreach (string kind in new[] { "Surrender", "Retreat", "Attrition", "Extermination", "NoContest", "None", "Unknown" })
                        foreach (bool lk in kind == "None" ? new[] { true, false } : new[] { false })
                        {
                            using var t = new DeploymentTrial(repoRoot, c);
                            foreach (int s in new[] { 1, 2 }) { var ev = t.Deliver(s, linked: lk); ev["Payload"]!["VictoryType"] = kind; ev["Fields"]!["VictoryType"] = kind; }
                            t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, c + " " + kind);
                            t.Players[1].Remove("EventsAndNotifications"); t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, c + " 1side");
                            t.Players[2]["EventsAndNotifications"]!["NotificationsTruncated"] = true; t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, c + " trunc");
                        }
            }),
            ("test_unrelated_report_and_banners_do_not_upgrade_the_siege", () => {
                foreach (string c in new[] { "siege20-surrender", "siege20-abandon" })
                    Must(c, false, t => { foreach (int s in new[] { 1, 2 }) { var ev = t.Deliver(s, linked: true); ev["Fields"]!["BattleGUID"] = "45642"; ev["Payload"]!["BattleGUID"] = 45642; foreach (JsonObject row in t.Players[s]["EventsAndNotifications"]!["RecentNotifications"]!.AsArray().OfType<JsonObject>()) if (ScenarioJson.GetStrOrNull(row, "Category") == "BattleLost") row["Fields"]!["IsRetreat"] = "True"; } }, 3, "unrelated " + c);
            }),
            ("test_missing_delivery_remains_unproven", () => {
                Must("field20-retreat", true, t => t.Players[1].Remove("EventsAndNotifications"), 3, "missing inbox");
                foreach (var (k, v) in new (string, JsonNode)[] { ("NotificationCount", 2), ("UnreadableNotificationCount", 1), ("NotificationsTruncated", true) })
                    Must("field20-retreat", true, t => t.Players[1]["EventsAndNotifications"]![k] = v.DeepClone(), 3, "inbox " + k);
            }),
            ("test_field_defender_receipt_can_only_be_a_zero_round_retreat", () => {
                foreach (var (k, v) in new (string, JsonNode)[] { ("VictoryType", "None"), ("VictoryType", "Surrender"), ("VictoryType", "Extermination"), ("VictoryType", "Fake"), ("DefenderResult", "Victory"), ("DefenderResult", "Draw"), ("WasAmbush", true), ("WasSiege", true), ("NumberOfRounds", 1), ("AttackerEmpireIndex", 2) })
                    Must("field20-retreat", true, t => { var ev = t.Deliver(1, field: true); ev["Fields"]![k] = StrPy(v); ev["Payload"]![k] = v.DeepClone(); }, 2, "retreat " + k);
                using var ok = new DeploymentTrial(repoRoot, "field20-retreat", field: true); var evOk = ok.Deliver(1, field: true); evOk["Fields"]!["AttackerEmpireIndex"] = "5"; evOk["Payload"]!["AttackerEmpireIndex"] = 5; ok.Flush();
                var (rc, rep) = ok.Verify(pdaDll, repoRoot); ScenarioJson.Check(rc == 0 && IsTrue(rep["ownResult"]) && ScenarioJson.GetStrOrNull(rep, "channel") == "delivered", "minor attacker ok");
            }),
            ("test_replay_cannot_read_current_retreat_from_last_turn_retained_history", () => {
                foreach (int old in new[] { 146, 147 })
                {
                    using var t = new DeploymentTrial(repoRoot, "field20-retreat", field: true);
                    t.Players[1]["Military"]!["RetainedBattleResults"] = new JsonArray(new JsonObject { ["BattleGuid"] = 7826, ["GameId"] = "game", ["LoadId"] = "scope", ["ViewerEmpireIndex"] = 1, ["ObservedAtTurn"] = old, ["ObservedAtFrame"] = 81, ["OwnGroupRole"] = "Defender", ["NumberOfRounds"] = 0, ["WasSiege"] = false, ["WasAmbush"] = false, ["NotificationId"] = 19, ["GroupResult"] = "Defeat", ["VictoryType"] = "Retreat" });
                    t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, "retained " + old);
                    t.Players[1].Remove("EventsAndNotifications"); t.Flush(); ScenarioJson.Check(t.Verify(pdaDll, repoRoot).Code == 2, "retained no inbox " + old);
                }
            }),
            ("test_tampered_delivery", () => {
                Action<JsonObject>[] edits = { d => d["FirstSeenTurn"] = 146, d => d["ViewerEmpireIndex"] = 2, d => d["Payload"]!["DefenderResult"] = "Victory", d => d["Fields"]!["AttackerResult"] = "Defeat", d => d["Fields"]!["BattleGUID"] = "123", d => d["Payload"]!["AttackerDeadUnits"] = 7, d => d["Payload"]!["DefenderDeadUnits"] = 7, d => d["ParticipantVerdictNotificationId"] = 17 };
                foreach (var fn in edits) Must("field20-retreat", true, t => fn(t.Deliver(1, field: true)), 2, "tampered");
            }),
            ("test_missing_deployment_and_old_notice_do_not_count", () => {
                Must("field20-deploy", true, t => t.Orders[1].Remove("ObservedEndDeployment"), 2, "missing deploy");
                Must("field20-retreat", true, t => ObjAt(ArrAt(ObjAt(ObjAt(t.Tools[0], "Observation"), "Returned"), "Selections")?[0], "OwnRetreatResult")!["NotificationId"] = 21, 2, "old notice");
            })
        };
        Parallel.ForEach(tests, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item => item.Run());
        Console.WriteLine($"SbTestDeploymentReceiptsPort self-test: {tests.Length}/{tests.Length} passed");
        return 0;
    }
}
