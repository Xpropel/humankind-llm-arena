using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

internal static partial class AdmissionTests
{
    internal static int Run(string dir)
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            ScenarioJson.Check(ok, label);
            checks++;
            Console.WriteLine($"  [PASS] {label}");
        }
        var build = new
        {
            Game = new { Bridge = new string('a',32), Contracts = new string('b',32), Simulation = new string('c',32) },
            Contracts = new string('b',32), Host = new string('d',32), Client = new string('e',32),
            ManualsSha256 = new string('f',64)
        };
        int[] players = [0,1];
        const string prep = "11223344556677889900aabbccddeeff";
        JsonObject Obj(object data) => System.Text.Json.JsonSerializer.SerializeToNode(data)!.AsObject();
        var man = Obj(new
        {
            RunId = "r1", GameId = "g1", LastLoadId = "l1", Status = "Completed", ConfirmedGameEnd = true,
            Build = build, NumberOfMajorEmpires = 2, FirstRecordedTurn = 1, LastRecordedTurn = 5,
            RedactedConfig = new { PlayerSeats = players }
        });
        var reference = Obj(new
        {
            Id = prep, GameId = "g1", LoadId = "l1", Turn = 1, Players = players, Verified = true,
            Build = build, SandboxFrame = 10, FingerprintVersion = 14
        });
        var control = Obj(new
        {
            Schema = 1, Mode = "IndependentPlayerOpening", RunId = "r1", PreparationId = prep, GameId = "g1", LoadId = "l1",
            NumberOfMajorEmpires = 2, Turn = 1, SandboxFrame = 10, BarrierFrame = 11, BarrierEnabled = true,
            MetricOpening = new { Turn = 1, Frame = 10 }, RequireModelDecisions = true, Modules = build.Game,
            Config = new { Enabled = true, LlmControlledEmpireIndices = players, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true },
            Control = players.Select(i => new { EmpireIndex = i, IsAlive = true, IsLlmControlled = true }),
            ArchiveSeatSha256 = players.Select(i => new { Seat = i, Sha256 = new string((char)('a'+i),64) }),
            FirstPlayableTurnProof = new
            {
                Schema = 1, PreparationId = prep, TargetTurn = 1, FirstObservedSandboxTurn = 1,
                PreArmedBeforeTurn1 = true, EnableAllAiPreserved = true,
                Seats = players.Select(i => new { Seat = i, Turn = 1, ArmyCount = 1, PriorMovedUnitsCount = 0,
                    NativeAiOrdersOnControlledSeats = 0, PreArmUnsuppressedAiBrainRunCount = 0 })
            }
        });
        Directory.CreateDirectory(Path.Combine(dir,"operator_control"));
        void T1(string label, string? issue = null, Action<JsonObject>? change = null, int[]? expected = null,
            Action<JsonObject>? changeRef = null, Action<JsonObject>? changeMan = null)
        {
            var doc = control.DeepClone().AsObject();
            var scenario = reference.DeepClone().AsObject();
            var manifest = man.DeepClone().AsObject();
            change?.Invoke(doc);
            changeRef?.Invoke(scenario);
            changeMan?.Invoke(manifest);
            File.WriteAllText(Path.Combine(dir,"match_manifest.json"),manifest.ToJsonString());
            File.WriteAllText(Path.Combine(dir,"scenario_reference.json"),scenario.ToJsonString());
            File.WriteAllText(Path.Combine(dir,"operator_control","turn_0001.json"),doc.ToJsonString());
            var result = ClassifyPort.CheckFirstPlayableTurnProof(dir,expected ?? players);
            Check(issue == null ? result.Verified : !result.Verified && result.Issues.Contains(issue),label);
        }
        JsonObject Proof(JsonObject x) => x["FirstPlayableTurnProof"]!.AsObject();
        JsonObject First(JsonObject x) => Proof(x)["Seats"]![0]!.AsObject();
        T1("08 current T1 clocks");
        T1("08 unknown proof schema", "T1_PROOF_INVALID_SCHEMA", x => Proof(x)["Schema"] = 999);
        T1("08 missing receipt schema", "T1_PROOF_INVALID_SCHEMA", x => x.Remove("Schema"));
        T1("08 wrong target", "T1_PROOF_INVALID_TARGET_TURN", x => Proof(x)["TargetTurn"] = 7);
        T1("08 missing observation", "T1_PROOF_INVALID_OBSERVED_TURN", x => Proof(x).Remove("FirstObservedSandboxTurn"));
        T1("08 non-integral observation", "T1_PROOF_INVALID_OBSERVED_TURN", x => Proof(x)["FirstObservedSandboxTurn"] = JsonNode.Parse("1.0"));
        T1("08 stale observation", "T1_PROOF_INVALID_OBSERVED_TURN", x => Proof(x)["FirstObservedSandboxTurn"] = 8);
        T1("08 mismatched opening metric", "T1_PROOF_INVALID_OPENING_CLOCK", x => x["MetricOpening"]!["Turn"] = 2);
        T1("08 barrier predates frame", "T1_PROOF_INVALID_OPENING_CLOCK", x => x["BarrierFrame"] = 9);
        T1("08 pre-arm missing", "T1_PROOF_NOT_PRE_ARMED", x => Proof(x).Remove("PreArmedBeforeTurn1"));
        T1("09 different pre-arm proof", "T1_PROOF_PREPARATION_MISMATCH", x => Proof(x)["PreparationId"] = Guid.NewGuid().ToString("N"));
        T1("09 different receipt", "T1_PROOF_PREPARATION_MISMATCH", x => x["PreparationId"] = Guid.NewGuid().ToString("N"));
        T1("09 missing preparation reference", "T1_PROOF_PREPARATION_MISMATCH", changeRef: x => x.Remove("Id"));
        T1("09 wrong game", "T1_PROOF_IDENTITY_MISMATCH", changeRef: x => x["GameId"] = "g2");
        T1("09 wrong load", "T1_PROOF_IDENTITY_MISMATCH", changeMan: x => x["LastLoadId"] = "l2");
        T1("09 wrong run", "T1_PROOF_IDENTITY_MISMATCH", x => x["RunId"] = "r2");
        T1("09 unverified reference", "T1_PROOF_IDENTITY_MISMATCH", changeRef: x => x["Verified"] = false);
        T1("09 wrong frame", "T1_PROOF_FIRST_TURN_MISMATCH", changeRef: x => x["SandboxFrame"] = 11);
        T1("09 missing first recorded turn", "T1_PROOF_FIRST_TURN_MISMATCH", changeMan: x => x.Remove("FirstRecordedTurn"));
        File.Delete(Path.Combine(dir,"scenario_reference.json"));
        Check(!ClassifyPort.CheckFirstPlayableTurnProof(dir,players).Verified,"09 missing reference fails closed");
        T1("10 missing seat", "T1_PROOF_MISSING_CONTROLLED_SEAT", expected: [0,1,2]);
        T1("10 order independent",expected: [1,0]);
        T1("10 no expected seats", "T1_PROOF_INVALID_EXPECTED_SEATS", expected: []);
        T1("10 duplicate expected seat", "T1_PROOF_INVALID_EXPECTED_SEATS", expected: [0,1,1]);
        T1("10 duplicate proof seat", "T1_PROOF_DUPLICATE_SEAT", x => First(x)["Seat"] = 1);
        T1("10 seat from another turn", "T1_PROOF_SEAT_WRONG_TURN", x => First(x)["Turn"] = 4);
        T1("10 missing seat turn", "T1_PROOF_SEAT_WRONG_TURN", x => First(x).Remove("Turn"));
        T1("10 unknown seat", "T1_PROOF_UNEXPECTED_SEAT", x => First(x)["Seat"] = 4);
        T1("10 overflow seat", "T1_PROOF_SEAT_ENTRY_INVALID", x => First(x)["Seat"] = 4294967296L);
        T1("10 wrong players", "T1_PROOF_ROSTER_MISMATCH", changeRef: x => x["Players"] = new JsonArray(0,0));
        T1("10 duplicate config seat", "T1_PROOF_ROSTER_MISMATCH", changeMan: x => x["RedactedConfig"]!["PlayerSeats"] = new JsonArray(0,0));
        T1("10 duplicate control", "T1_PROOF_CONTROL_MISMATCH", x => x["Control"]![0]!["EmpireIndex"] = 1);
        T1("10 inactive seat", "T1_PROOF_CONTROL_MISMATCH", x => x["Control"]![0]!["IsAlive"] = false);
        T1("10 missing archive row", "T1_PROOF_ROSTER_MISMATCH", x => x["ArchiveSeatSha256"]!.AsArray().RemoveAt(1));
        T1("10 disabled barrier", "T1_PROOF_BARRIER_NOT_HELD", x => x["Config"]!["Enabled"] = false);
        T1("11 moved", "T1_PROOF_PRIOR_MOVED_UNITS_NONZERO_OR_MISSING", x => First(x)["PriorMovedUnitsCount"] = 1);
        T1("11 null native", "T1_PROOF_NATIVE_AI_ORDERS_NONZERO_OR_MISSING", x => First(x)["NativeAiOrdersOnControlledSeats"] = null);
        T1("11 disabled spectator", "T1_PROOF_ALL_AI_NOT_PRESERVED", x => Proof(x)["EnableAllAiPreserved"] = false);
        T1("11 missing spectator", "T1_PROOF_ALL_AI_NOT_PRESERVED", x => Proof(x).Remove("EnableAllAiPreserved"));
        T1("11 unblocked AI", "T1_PROOF_UNSUPPRESSED_AI_NONZERO_OR_MISSING", x => First(x)["PreArmUnsuppressedAiBrainRunCount"] = 1);
        T1("11 missing unsuppressed count", "T1_PROOF_UNSUPPRESSED_AI_NONZERO_OR_MISSING", x => First(x).Remove("PreArmUnsuppressedAiBrainRunCount"));
        T1("11 missing movement", "T1_PROOF_PRIOR_MOVED_UNITS_NONZERO_OR_MISSING", x => First(x)["PriorMovedUnitsCount"] = null);
        T1("11 no army observed", "T1_PROOF_ARMY_EVIDENCE_MISSING", x => First(x)["ArmyCount"] = 0);
        T1("12 wrong opening build", "T1_PROOF_BUILD_MISMATCH", changeRef: x => x["Build"]!["Host"] = new string('a',32));
        T1("T1 valid after mutations");

        string journal = Path.Combine(dir,"trial_continuations.jsonl");
        var continuation = Obj(new
        {
            Turn = 2, OriginalOpeningFrame = 20, ResumeFrame = 22, GameId = "g1", LoadId = "l1",
            Build = build, Time = "2026-01-01T00:00:02Z", Waves = 1, Pending = new[] {1},
            TacticalPending = Array.Empty<int>(), DraftPending = Array.Empty<int>(), ClosingPending = Array.Empty<int>(),
            ReviewPending = Array.Empty<int>(), TacticalContinuationSeats = Array.Empty<int>()
        });
        void Resume(string label, string? issue = null, Action<JsonObject>? change = null,
            Action<JsonObject>? changeMan = null, Func<JsonObject,JsonObject>? another = null)
        {
            var row = continuation.DeepClone().AsObject();
            var manifest = man.DeepClone().AsObject();
            change?.Invoke(row);
            changeMan?.Invoke(manifest);
            string lines = row.ToJsonString()+"\n";
            if (another != null) lines += another(row.DeepClone().AsObject()).ToJsonString()+"\n";
            File.WriteAllText(journal,lines);
            var result = ClassifyPort.CheckInPlaceResume(dir,manifest);
            Check(result.HasResume && (issue == null ? result.Verified : !result.Verified && result.Issues.Contains(issue)),label);
        }
        Check(!ClassifyPort.CheckInPlaceResume(dir,man).HasResume,"no continuation file");
        Resume("same turn in-place resume");
        Resume("different load","IN_PLACE_RESUME_IDENTITY_MISMATCH",x => x["LoadId"] = "y");
        Resume("manifest identity missing","IN_PLACE_RESUME_MISSING_IDENTITY",changeMan: x => x.Remove("GameId"));
        Resume("later build changed","IN_PLACE_RESUME_BUILD_DRIFT",another: x => { x["Turn"] = 3; x["Build"]!["Host"] = new string('a',32); return x; });
        Resume("12 wrong single build","IN_PLACE_RESUME_BUILD_DRIFT",x => x["Build"]!["Host"] = new string('a',32));
        Resume("12 empty build","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"] = new JsonObject());
        Resume("12 missing build","IN_PLACE_RESUME_MISSING_BUILD",x => x.Remove("Build"));
        Resume("12 extra build key","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"]!["Extra"] = true);
        Resume("12 missing manifest build","IN_PLACE_RESUME_INVALID_MANIFEST_BUILD",changeMan: x => x.Remove("Build"));
        Resume("12 no build on either side","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"] = new JsonObject(),x => x["Build"] = new JsonObject());
        Resume("12 inconsistent Contracts","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"]!["Contracts"] = new string('f',32));
        Resume("12 zero manuals hash","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"]!["ManualsSha256"] = new string('0',64));
        Resume("12 empty MVID","IN_PLACE_RESUME_INVALID_BUILD",x => x["Build"]!["Client"] = new string('0',32));
        foreach (string key in new[]{"Bridge","Simulation"})
            Resume("12 wrong "+key,"IN_PLACE_RESUME_BUILD_DRIFT",x => x["Build"]!["Game"]![key] = new string('d',32));
        Resume("13 restored same-turn row");
        Resume("13 repeated row","IN_PLACE_RESUME_DUPLICATE",another: x => x);
        Resume("13 same event different time","IN_PLACE_RESUME_DUPLICATE",another: x => { x["Time"]="2026-01-01T00:00:03Z"; return x; });
        Resume("13 later recovery same turn",another: x => { x["Time"]="2026-01-01T00:00:03Z"; x["ResumeFrame"]=23; return x; });
        Resume("13 unknown mode","IN_PLACE_RESUME_UNKNOWN_MODE",x => x["Mode"]="other");
        Resume("13 explicit null mode","IN_PLACE_RESUME_UNKNOWN_MODE",x => x["Mode"]=null);
        Resume("13 mixed modes","IN_PLACE_RESUME_CONFLICTING_MODE",x => x["NextFrame"]=10);
        Resume("13 interval start",changeMan: x => x["FirstRecordedTurn"]=2);
        Resume("13 interval end",changeMan: x => x["LastRecordedTurn"]=2);
        Resume("13 before start","IN_PLACE_RESUME_INVALID_TURN",changeMan: x => x["FirstRecordedTurn"]=3);
        Resume("13 future turn","IN_PLACE_RESUME_INVALID_TURN",x => x["Turn"]=991);
        Resume("13 decreasing frame","IN_PLACE_RESUME_INVALID_FRAME",x => x["ResumeFrame"]=19);
        Resume("13 backwards journal","IN_PLACE_RESUME_OUT_OF_ORDER",another: x => { x["Turn"]=1; return x; });
        Resume("13 missing time","IN_PLACE_RESUME_INVALID_TIME",x => x.Remove("Time"));
        Resume("13 unknown pending seat","IN_PLACE_RESUME_INVALID_PENDING",x => x["ReviewPending"]=new JsonArray(9));
        Resume("13 repeated recipient","IN_PLACE_RESUME_INVALID_PENDING",x => x["Pending"]=new JsonArray(1,1));
        Resume("13 missing bound","IN_PLACE_RESUME_INVALID_INTERVAL",changeMan: x => x.Remove("LastRecordedTurn"));
        File.WriteAllText(journal,"");
        var empty = ClassifyPort.CheckInPlaceResume(dir,man);
        Check(empty.HasResume && !empty.Verified,"13 blank journal not skipped");
        File.WriteAllText(journal,"{\"Turn\":1,\"Turn\":2}");
        Check(!ClassifyPort.CheckInPlaceResume(dir,man).Verified,"13 duplicate key");
        File.Delete(journal);
        Check(ClassifyPort.DetermineStratum("Completed",true,true,true,[],false,true,false)=="AuditRejected",
            "13 invalid resume also rejects late terminal");
        RunBoundaryChecks(dir,man,players,prep,Check);
        return checks;
    }
}
