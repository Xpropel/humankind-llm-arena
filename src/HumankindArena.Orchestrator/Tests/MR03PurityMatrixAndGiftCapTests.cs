using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class MR03PurityMatrixAndGiftCapTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static EmpireCompleteHumanView MakeLegacyView(int turn = 80, int seat = 1, int frame = 200) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "mr03-gamma",
                LoadId = "load-1",
                BridgeVersion = "0.6.14",
                EmpireIndex = seat,
                Turn = turn,
                SandboxFrame = frame,
                WorldWidth = 20,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = seat, IsSelf = true },
                    new() { EmpireIndex = 2 },
                    new() { EmpireIndex = 3 }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f,
                MoneyStockExact = 500m,
                MoneyNet = 25f,
                MoneyNetExact = 25m,
                InfluenceStock = 300f,
                InfluenceStockExact = 300m,
                Stability = 80f
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentFactionName = "Faction_Test",
                AffinityStatus = new Dictionary<string, string> { ["CooldownTurns"] = "0" }
            },
            Map = new MapVisionState
            {
                ExploredTerritories = new()
                {
                    new()
                    {
                        TerritoryIndex = 7,
                        OwnerEmpireIndex = seat,
                        DominantCultureEmpireIndex = 2
                    }
                }
            },
            Settlements = new()
            {
                new() { SettlementGuid = 501, Name = "TestCity", Status = "City", Population = 6f }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                LiegeEmpireIndex = -1,
                MajorRelations = new()
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherIsAlive = true,
                        DiplomaticState = "War",
                        IsAtWar = true,
                        MyWarSupport = 60f,
                        TheirWarSupport = 10f
                    },
                    new()
                    {
                        OtherEmpireIndex = 3,
                        OtherIsAlive = true,
                        DiplomaticState = "Peace",
                        IsAtWar = false,
                        MyWarSupport = 50f,
                        TheirWarSupport = 50f
                    }
                }
            },
            Military = new MilitaryCompleteState()
        };

        var validTicket = new GameActionResultDto { Succeeded = true, OrderResponse = "Valid" };

        run("MR03-P1-7a: Legacy configure_surrender_terms rejects unbound aProps != bProps and enforces op/role/status binding", () =>
        {
            static GameActionCommandDto SurrenderCmd(string op, string peer = "2") => new()
            {
                ActionType = "configure_surrender_terms",
                Parameters = new() { ["op"] = op, ["otherEmpireIndex"] = peer }
            };

            static SurrenderPropositionDto Prop(int winner, int loser, string status, string offerRef = "S1", int slot = 3) => new()
            {
                WinnerEmpireIndex = winner,
                LoserEmpireIndex = loser,
                OfferReference = offerRef,
                PoolAllocationIndex = slot,
                Status = status
            };

            // (1) force must NOT verify when an existing peer prop disappears (1 -> 0) without war ending.
            var bOne = MakeLegacyView();
            bOne.Diplomacy.SurrenderPropositions.Add(Prop(1, 2, "Proposed"));
            var aNone = MakeLegacyView(frame: 201);
            var forceDrop = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("force"), validTicket, bOne, aNone);
            Assert(forceDrop.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"force must reject 1->0 prop removal without war end; got {forceDrop.Outcome}: {forceDrop.Feedback}");

            // (2) force must NOT verify when a loser-side prop (winner=2, loser=1) appears.
            var bEmpty = MakeLegacyView();
            var aWrongRole = MakeLegacyView(frame: 201);
            aWrongRole.Diplomacy.SurrenderPropositions.Add(Prop(2, 1, "Proposed"));
            var forceWrongRole = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("force"), validTicket, bEmpty, aWrongRole);
            Assert(forceWrongRole.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"force must reject wrong-direction proposition (loser=1,winner=2); got {forceWrongRole.Outcome}: {forceWrongRole.Feedback}");

            // (3) force DOES verify when a winner=1,loser=2 non-rejected prop appears.
            var aForced = MakeLegacyView(frame: 201);
            aForced.Diplomacy.SurrenderPropositions.Add(Prop(1, 2, "Proposed"));
            var forceOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("force"), validTicket, bEmpty, aForced);
            Assert(forceOk.Outcome == OrderOutcomeKind.Applied,
                $"force must verify matching winner=1,loser=2 proposition; got {forceOk.Outcome}: {forceOk.Feedback}");

            // (4) cancel must NOT verify when a new prop appears (0 -> 1) or when war ends concurrently.
            var cancelGrow = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("cancel"), validTicket, bEmpty, aForced);
            Assert(cancelGrow.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"cancel must reject 0->1 proposition growth; got {cancelGrow.Outcome}: {cancelGrow.Feedback}");

            var aWarEnded = MakeLegacyView(frame: 201);
            aWarEnded.Diplomacy.MajorRelations[0].IsAtWar = false;
            aWarEnded.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
            var cancelWarEnd = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("cancel"), validTicket, bEmpty, aWarEnded);
            Assert(cancelWarEnd.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"cancel must reject concurrent warEnded without peer proposition transition; got {cancelWarEnd.Outcome}: {cancelWarEnd.Feedback}");

            // (5) cancel DOES verify on Proposed -> Canceled transition of the same peer proposition.
            var aCanceled = MakeLegacyView(frame: 201);
            aCanceled.Diplomacy.SurrenderPropositions.Add(Prop(1, 2, "Canceled"));
            var cancelOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("cancel"), validTicket, bOne, aCanceled);
            Assert(cancelOk.Outcome == OrderOutcomeKind.Applied,
                $"cancel must verify Proposed->Canceled transition; got {cancelOk.Outcome}: {cancelOk.Feedback}");

            // (6) accept DOES verify Proposed -> Accepted status transition and 1 -> 0 clearance.
            var aAccepted = MakeLegacyView(frame: 201);
            aAccepted.Diplomacy.SurrenderPropositions.Add(Prop(1, 2, "Accepted"));
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("accept"), validTicket, bOne, aAccepted).Outcome == OrderOutcomeKind.Applied,
                "accept must verify Proposed->Accepted status transition.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("accept"), validTicket, bOne, aNone).Outcome == OrderOutcomeKind.Applied,
                "accept must verify 1->0 peer prop clearance.");

            // (7) unknown / edit op fails closed even when prop count changes.
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, SurrenderCmd("unknown_op"), validTicket, bEmpty, aForced).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "unknown surrender op must fail closed.");
        });

        run("MR03-P2-4: diplomatic_action rejects unrelated MyWarSupport shifts on target and third-party peers", () =>
        {
            foreach (string action in new[] { "ProposeAlliance", "SignAgreement", "IntroduceYourself", "DeclareFormalWar" })
            {
                var before = MakeLegacyView();
                before.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
                before.Diplomacy.MajorRelations[0].IsAtWar = false;

                var after = MakeLegacyView(frame: 201);
                after.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
                after.Diplomacy.MajorRelations[0].IsAtWar = false;
                after.Diplomacy.MajorRelations[0].MyWarSupport = 42f; // target peer fluctuation
                after.Diplomacy.MajorRelations[1].MyWarSupport = 77f; // unrelated peer E3 fluctuation

                var cmd = new GameActionCommandDto
                {
                    ActionType = "diplomatic_action",
                    Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = action }
                };
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, before, after);
                Assert(res.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"diplomatic_action '{action}' must not verify from MyWarSupport shift alone; got {res.Outcome}: {res.Feedback}");
            }

            // Third-party MyWarSupport change must never satisfy even a demand action targeted at E2.
            var bDemand = MakeLegacyView();
            bDemand.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
            bDemand.Diplomacy.MajorRelations[0].IsAtWar = false;
            var aThirdPeer = MakeLegacyView(frame: 201);
            aThirdPeer.Diplomacy.MajorRelations[0].DiplomaticState = "Peace";
            aThirdPeer.Diplomacy.MajorRelations[0].IsAtWar = false;
            aThirdPeer.Diplomacy.MajorRelations[1].MyWarSupport = 99f;
            var demandCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "StallForTime" }
            };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, demandCmd, validTicket, bDemand, aThirdPeer).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "E3 MyWarSupport fluctuation must never satisfy a targeted E2 StallForTime.");

            // Bound DiplomaticState change on E2 still verifies Applied.
            var aState = MakeLegacyView(frame: 201);
            aState.Diplomacy.MajorRelations[0].DiplomaticState = "Alliance";
            aState.Diplomacy.MajorRelations[0].IsAtWar = false;
            var allyCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new() { ["otherEmpireIndex"] = "2", ["action"] = "ProposeAlliance" }
            };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, allyCmd, validTicket, bDemand, aState).Outcome == OrderOutcomeKind.Applied,
                "Bound E2 DiplomaticState transition must still verify Applied.");
        });

        run("MR03-P2-3: aesthete_culture_bomb fails closed when bTerr == null", () =>
        {
            var beforeMissing = MakeLegacyView();
            beforeMissing.Map.ExploredTerritories.Clear(); // bTerr == null!

            var afterConverted = MakeLegacyView(frame: 201);
            afterConverted.EraAndCulture.AffinityStatus["CooldownTurns"] = "5";
            afterConverted.Map.ExploredTerritories[0].DominantCultureEmpireIndex = 1;

            var cmd = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new() { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "7" }
            };
            var missingOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, beforeMissing, afterConverted);
            Assert(missingOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"aesthete_culture_bomb with bTerr==null must fail closed as PendingOrUnverified; got {missingOutcome.Outcome}: {missingOutcome.Feedback}");

            var beforeKnown = MakeLegacyView();
            var okOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, validTicket, beforeKnown, afterConverted);
            Assert(okOutcome.Outcome == OrderOutcomeKind.Applied,
                $"aesthete_culture_bomb with known bTerr!=seat and aTerr==seat + cooldown must verify Applied; got {okOutcome.Outcome}: {okOutcome.Feedback}");
        });

        run("MR03-GiftCap: PlayerGiftOrders enforces exact <= 16,777.216 IEEE-754 Single wire round-trip cap", () =>
        {
            static int RoundTripRaw(decimal amount, int scale = 1000)
            {
                int raw = decimal.ToInt32(amount * scale);
                float packed = (float)((float)raw / (float)scale);
                float scaled = (float)(packed * (float)scale);
                return (int)Math.Round((double)scaled, MidpointRounding.AwayFromZero);
            }

            Assert(RoundTripRaw(0m) == 0 && RoundTripRaw(1.234m) == 1234 && RoundTripRaw(16_777.215m) == 16_777_215 && RoundTripRaw(16_777.216m) == 16_777_216,
                "Exact IEEE-754 Single round-trip must hold up to 16,777.216.");
            Assert(RoundTripRaw(16_777.217m) != 16_777_217 && RoundTripRaw(18_765.451m) != 18_765_451,
                "Sanity: values above 16,777.216 lose milli-unit precision on Single wire.");

            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Orders", "PlayerGiftOrders.cs"));
            Assert(src.Contains("MaxExactSingleWireGiftAmount = 16_777.216m", StringComparison.Ordinal) &&
                   src.Contains("amount>MaxExactSingleWireGiftAmount", StringComparison.Ordinal) &&
                   src.Contains("amount<0", StringComparison.Ordinal) &&
                   src.Contains("wireUnpacked!=value.Raw", StringComparison.Ordinal) &&
                   src.Contains("OrderUpdateGiftFimsInfo (Id=194)", StringComparison.Ordinal),
                "PlayerGiftOrders.cs must enforce nonnegative <= 16_777.216m and exact IEEE-754 Single wire round-trip.");
        });

        run("MR03-P2-2: WatchLateGame eliminates ?? 0 and preserves null unknown for missing OwnSquadrons and VoterCount", () =>
        {
            string repo = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(repo, "src", "HumankindArena.WebDashboard", "Watch", "WatchLateGame.cs"));
            Assert(!src.Contains("?? 0", StringComparison.Ordinal),
                "WatchLateGame.cs must contain zero '?? 0' silent fallback expressions.");
            Assert(src.Contains("ownSquadronsMissingInGod", StringComparison.Ordinal) &&
                   src.Contains("allTalliesKnown", StringComparison.Ordinal),
                "WatchLateGame.cs must propagate null unknown when God-mode OwnSquadrons or civic VoterCount is missing.");

            string webDll = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
            if (!File.Exists(webDll))
                webDll = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
            if (!File.Exists(webDll))
                return;

            var asm = Assembly.LoadFrom(webDll);
            var projType = asm.GetType("HumankindArena.WebDashboard.WatchProjection", throwOnError: true)!;
            var congMethod = projType.GetMethod("ProjectCongressSummary", BindingFlags.NonPublic | BindingFlags.Static)!;

            static int? InvokeBallotCount(MethodInfo m, string json)
            {
                using var doc = JsonDocument.Parse(json);
                object? summary = m.Invoke(null, new object[] { doc.RootElement });
                Assert(summary != null, "Expected non-null WatchCongressSummary.");
                return (int?)summary!.GetType().GetProperty("CivicBallotCount")!.GetValue(summary);
            }

            Assert(InvokeBallotCount(congMethod, """{"SnapshotKnown":true,"ActiveCivicVote":{"ChoiceTallies":[{"VoterCount":2},{"VoterCount":1}]}}""") == 3,
                "Complete ChoiceTallies must sum exact VoterCount (2+1=3).");
            Assert(InvokeBallotCount(congMethod, """{"SnapshotKnown":true,"ActiveCivicVote":{"ChoiceTallies":[{"VoterCount":2},{}]}}""") == null,
                "Missing VoterCount in ChoiceTallies must return null, never 0.");
            Assert(InvokeBallotCount(congMethod, """{"SnapshotKnown":true,"ActiveCivicVote":{"ChoiceTallies":[{"VoterCount":2},{"VoterCount":-1}]}}""") == null,
                "Negative VoterCount in ChoiceTallies must return null, never clamp to 0.");

            var readLate = projType.GetMethod("ReadLateGame", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var ctor = projType.GetConstructor(BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(JsonElement), typeof(int) }, null)!;
            var viewsField = projType.GetField("views", BindingFlags.NonPublic | BindingFlags.Instance)!;

            static int? RunGodOwnSquadrons(ConstructorInfo c, FieldInfo vf, MethodInfo rl, string view0, string view1)
            {
                using var rootDoc = JsonDocument.Parse("""{"Overview":{"NumberOfMajorEmpires":2,"WorldWidth":4,"WorldHeight":4,"Turn":10,"SandboxFrame":50,"GameId":"g"}}""");
                using var v0 = JsonDocument.Parse(view0);
                using var v1 = JsonDocument.Parse(view1);
                object proj = c.Invoke(new object[] { rootDoc.RootElement, -1 });
                var dict = (Dictionary<int, JsonElement>)vf.GetValue(proj)!;
                dict[0] = v0.RootElement.Clone();
                dict[1] = v1.RootElement.Clone();
                object? late = rl.Invoke(proj, null);
                if (late == null) return null;
                object? air = late.GetType().GetProperty("AirAndMissiles")!.GetValue(late);
                return air == null ? null : (int?)air.GetType().GetProperty("OwnSquadrons")!.GetValue(air);
            }

            Assert(RunGodOwnSquadrons(ctor, viewsField, readLate,
                """{"Military":{"OwnSquadrons":[{},{}]}}""",
                """{"Military":{"OwnSquadrons":[{},{},{}]}}""") == 5,
                "God-mode sum with complete OwnSquadrons arrays must equal 5.");
            Assert(RunGodOwnSquadrons(ctor, viewsField, readLate,
                """{"Military":{"OwnSquadrons":[{},{}]}}""",
                """{"Military":{}}""") == null,
                "God-mode sum with missing OwnSquadrons on seat 1 must return null, never silent 0.");
        });

        run("MR03-P2-1: PromptBudgetPolicy.HighCapacity1M70 reserves >= 10K tokens headroom at dense 2.5 chars/token", () =>
        {
            var hi = PromptBudgetPolicy.HighCapacity1M70;
            Assert(hi.ContinuationHardBudgetChars == 980_000,
                $"Expected ContinuationHardBudgetChars == 980,000, got {hi.ContinuationHardBudgetChars}.");
            Assert(hi.ContinuationReadOnlyTargetChars < hi.ContinuationTriggerChars &&
                   hi.ContinuationTriggerChars < hi.ContinuationHardBudgetChars,
                "Continuation char thresholds must remain strictly ordered.");

            double denseTokens = (hi.TargetUserPromptChars + hi.ContinuationHardBudgetChars) / 2.5;
            double totalTokens = denseTokens + PromptBudgetPolicy.DefaultOutputReserveTokens +
                                 PromptBudgetPolicy.DefaultSystemAndToolSchemaReserveTokens;
            double headroom = 1_000_000 - totalTokens;
            Assert(totalTokens == 989_216 && headroom >= 10_000,
                $"Expected 989,216 total tokens (>=10K headroom under 1M), got {totalTokens:F0} (headroom={headroom:F0}).");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln above AppContext.BaseDirectory.");
    }
}
