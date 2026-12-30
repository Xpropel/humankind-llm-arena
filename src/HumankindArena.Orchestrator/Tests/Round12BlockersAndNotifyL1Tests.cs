using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round12BlockersAndNotifyL1Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";
    private const string DataDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Data.dll";
    private const string AssemblyCSharpDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Assembly-CSharp.dll";

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round12BlockersAndNotifyL1Tests).Assembly.Location) ?? string.Empty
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
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Methods)> ReadPeTypeMembers(
        string dllPath, params string[] fullNames)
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

    private static EmpireCompleteHumanView BuildCleanViewerView(int seat = 0)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "round12-blockers-notify",
                LoadId = "load-r12",
                SandboxFrame = 900,
                Turn = 42,
                WorldWidth = 10,
                WorldHeight = 10,
                EmpireIndex = seat,
                EmpireGuid = 1000UL + (ulong)seat,
                EmpireName = "Egyptians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsControlledByHuman = true
            },
            CultureAndCivics = new CultureAndCivicsState
            {
                OsmosisListComplete = true
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                NarrativeListComplete = true,
                HasPendingNarrativeChoice = false,
                PendingNarrativeEvents = new List<NarrativeEventDto>()
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 501UL,
                        OwnerEmpireIndex = seat,
                        Column = 2,
                        Row = 3,
                        TileIndex = 32
                    }
                }
            }
        };
    }

    private static BattleCompleteState BuildBattle(
        ulong guid, string state, int viewerSeat, int attacker, int defender,
        int currentRound, int playingEmpire, bool? deploymentReady = null, bool? ownConfirmed = null,
        bool? canConfirmNow = null)
    {
        return new BattleCompleteState
        {
            BattleGuid = guid,
            ViewerBattleSlot = 0,
            BattleState = state,
            IsFinished = false,
            CurrentRound = currentRound,
            EmpirePlayingIndex = playingEmpire,
            AttackerEmpireIndex = attacker,
            DefenderEmpireIndex = defender,
            AttackerMainArmyGuid = attacker == viewerSeat ? 501UL : 9001UL,
            DefenderMainArmyGuid = defender == viewerSeat ? 501UL : 9002UL,
            AttackerConfirmationReady = attacker == viewerSeat ? ownConfirmed : false,
            DefenderConfirmationReady = defender == viewerSeat ? ownConfirmed : false,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = viewerSeat,
                CurrentTurn = 1,
                BattleState = state,
                OwnContenderVerified = true,
                OwnGroupRole = attacker == viewerSeat ? "Attacker" : "Defender",
                PlayerControlEnabled = true,
                ForceAIControl = false,
                DeploymentReady = deploymentReady,
                OwnConfirmationReady = ownConfirmed,
                CanConfirmNow = canConfirmNow
            }
        };
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round12B-1: NoUI and Civics narrative events are excluded from mandatory turn blockers and never deadlock wake-up or end_turn", () =>
        {
            string root = FindRepoRoot();
            string metaCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string socCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SocietyWondersEventsExtractor.cs")));

            Assert(metaCode.Contains("HasPendingMandatoryNarrativeChoice(neSnap, me.EmpireIndex)", StringComparison.Ordinal) &&
                   metaCode.Contains("ReadNarrativeMenu(info, i, viewerEmpireIndex, def)", StringComparison.Ordinal) &&
                   !metaCode.Contains("if (neSnap != null && neSnap.AnyPendingChoice(me.EmpireIndex))", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must filter pending narrative blockers via ReadNarrativeMenu rather than raw AnyPendingChoice.");

            Assert(socCode.Contains("if (category==NarrativeEventCategoryDefinition.CivicsCategoryName)return false;", StringComparison.Ordinal) &&
                   socCode.Contains("if (row.NoUI)return false;", StringComparison.Ordinal),
                "ReadNarrativeMenu must continue excluding CivicsCategoryName and NoUI narrative events.");

            // CliHost wake-up & hard-lock guard: a coarse NarrativeEvent blocker left over from a
            // NoUI/Civics event must NOT lock end_turn once Domain 12 proves a complete empty list.
            var view = BuildCleanViewerView(0);
            var staleBlocker = new MandatoryBlockerDto
            {
                Category = "NarrativeEvent",
                ReferenceId = "pending_narrative",
                Description = "One or more narrative events require a choice."
            };
            view.Meta.MandatoryTurnBlockers.Add(staleBlocker);

            Assert(MandatoryDecisionService.IsNonBlockingNarrativeBlocker(view, staleBlocker),
                "Complete Domain 12 scan with zero player-menu events must classify stale NoUI/Civics NarrativeEvent blocker as non-blocking.");
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Count == 0,
                "NoUI/Civics narrative event must NOT trigger same-turn wake-up.");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "NoUI/Civics narrative event must NOT keep HasUnresolvedHardEngineLocks true.");
            Assert(MandatoryDecisionService.EvaluateEndTurnGate(view, 1, "turn done").AllowedToEndTurn,
                "end_turn must remain allowed when only NoUI/Civics narrative events existed.");
            Assert(string.IsNullOrEmpty(MandatoryDecisionService.BuildSameTurnWakeUpSignature(view)),
                "Wake-up signature must be empty when no genuine narrative menu is pending.");
        });

        Run("Round12B-2: Genuine unresolved UI narrative events and incomplete narrative reads STILL block end_turn and trigger wake-up", () =>
        {
            var view = BuildCleanViewerView(0);
            view.EventsAndNotifications.HasPendingNarrativeChoice = true;
            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                ViewerEmpireIndex = 0,
                ObservedAtTurn = view.Meta.Turn,
                ObservedLoadId = view.Meta.LoadId,
                EventGuid = 90201UL,
                DefinitionName = "NarrativeEvent_Regular01",
                Title = "Frontier Petition",
                Description = "A frontier settlement requests royal patronage.",
                TriggerTurn = view.Meta.Turn,
                Choices = new List<NarrativeChoiceDto>
                {
                    new() { ChoiceIndex = 0, Title = "Grant", IsAvailable = true, FailureFlags = "None" },
                    new() { ChoiceIndex = 1, Title = "Refuse", IsAvailable = false, FailureFlags = "Disable" }
                }
            });
            var blocker = new MandatoryBlockerDto
            {
                Category = "NarrativeEvent",
                ReferenceId = "pending_narrative",
                Description = "One or more narrative events require a choice."
            };
            view.Meta.MandatoryTurnBlockers.Add(blocker);

            Assert(!MandatoryDecisionService.IsNonBlockingNarrativeBlocker(view, blocker),
                "A genuine pending narrative event must NEVER be classified as non-blocking.");
            var wakeItems = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view);
            Assert(wakeItems.Any(x => x.Category == "NarrativeEvent" && x.IsHardEngineLock && x.ReferenceId == "90201"),
                "Genuine unresolved narrative event must emit a HARD LOCK same-turn wake-up item.");
            Assert(MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "Genuine unresolved narrative event must keep HasUnresolvedHardEngineLocks true.");
            Assert(!MandatoryDecisionService.EvaluateEndTurnGate(view, 1, "done").AllowedToEndTurn,
                "Genuine unresolved narrative event must block end_turn.");
            Assert(!string.IsNullOrEmpty(MandatoryDecisionService.BuildSameTurnWakeUpSignature(view)),
                "Genuine unresolved narrative event must produce a non-empty wake-up signature.");

            // Incomplete / unavailable Domain 12 reads must stay conservative and keep the lock!
            foreach (var mutate in new Action<EmpireCompleteHumanView>[]
            {
                v => v.EventsAndNotifications.NarrativeListComplete = false,
                v => v.EventsAndNotifications.NarrativeListComplete = null,
                v => v.UnavailableSections.Add("Domain12.EventsAndNotifications"),
                v => v.EventsAndNotifications.HasPendingNarrativeChoice = true
            })
            {
                var incomplete = BuildCleanViewerView(0);
                incomplete.Meta.MandatoryTurnBlockers.Add(blocker);
                mutate(incomplete);
                Assert(!MandatoryDecisionService.IsNonBlockingNarrativeBlocker(incomplete, blocker) &&
                       MandatoryDecisionService.HasUnresolvedHardEngineLocks(incomplete),
                    "An incomplete or contradictory Domain 12 read must NEVER clear a reported NarrativeEvent blocker.");
            }
        });

        Run("Round12B-3: WaitingSandboxTurnBegin / WaitForTurnBegin paused battles never block wake-up/end_turn while ContenderRound / Deployment / Confirmation STILL block", () =>
        {
            string root = FindRepoRoot();
            string metaCode = StripCSharpComments(File.ReadAllText(
                Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            Assert(metaCode.Contains("b.State >= BattleState.Start", StringComparison.Ordinal) &&
                   metaCode.Contains("b.State != BattleState.WaitingSandboxTurnBegin", StringComparison.Ordinal) &&
                   metaCode.Contains("b.State != BattleState.Siege && b.State != BattleState.SiegeContinued)", StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must exclude pre-Start, WaitingSandboxTurnBegin, Siege, and SiegeContinued battles while preserving the C-C1 invariant.");

            // (a) Non-blocking paused / passive battle states must NEVER deadlock wake-up or end_turn.
            foreach (string pausedState in new[] { "WaitingSandboxTurnBegin", "WaitForTurnBegin", "Siege", "SiegeContinued" })
            {
                var pausedView = BuildCleanViewerView(0);
                var pausedBattle = BuildBattle(
                    9102UL, pausedState, viewerSeat: 0, attacker: 0, defender: 1,
                    currentRound: 1, playingEmpire: 0, deploymentReady: false, ownConfirmed: false, canConfirmNow: true);
                pausedView.Military.ActiveBattles.Add(pausedBattle);
                var pausedBlocker = new MandatoryBlockerDto
                {
                    Category = "ActiveBattle",
                    ReferenceId = "9102",
                    Description = $"Active battle ({pausedState}) involving empire 0."
                };
                pausedView.Meta.MandatoryTurnBlockers.Add(pausedBlocker);

                Assert(MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(pausedState),
                    $"{pausedState} must be classified as a multi-turn non-blocking battle state.");
                Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(pausedBattle, 0),
                    $"{pausedState} must never require a viewer command.");
                Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(pausedView, pausedBattle),
                    $"{pausedState} must never pass BattleRequiresViewerCommandNow.");
                Assert(MandatoryDecisionService.IsNonBlockingBattleBlocker(pausedView, pausedBlocker),
                    $"{pausedState} blocker must be classified as non-blocking.");
                Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(pausedView).Count == 0 &&
                       !MandatoryDecisionService.HasUnresolvedHardEngineLocks(pausedView) &&
                       MandatoryDecisionService.EvaluateEndTurnGate(pausedView, 1, "done").AllowedToEndTurn,
                    $"{pausedState} paused/passive battle must NOT trigger wake-up or block end_turn.");

                // Even if ActiveBattles omits the battle row, a blocker whose description names the paused state must not deadlock!
                pausedView.Military.ActiveBattles.Clear();
                Assert(MandatoryDecisionService.IsNonBlockingBattleBlocker(pausedView, pausedBlocker) &&
                       !MandatoryDecisionService.HasUnresolvedHardEngineLocks(pausedView),
                    $"{pausedState} blocker description must remain non-blocking even when absent from ActiveBattles.");
            }

            // (b) Positive controls: Confirmation (unconfirmed), Deployment (unready), and ContenderRound (own turn) STILL block!
            var activeCases = new (string State, int Round, int Playing, bool? DeployReady, bool? Confirmed, bool? CanConfirm)[]
            {
                ("Confirmation", 0, -1, null, false, true),
                ("Deployment", 0, 0, false, null, null),
                ("ContenderRound", 1, 0, true, null, null)
            };

            foreach (var (state, round, playing, deployReady, confirmed, canConfirm) in activeCases)
            {
                var activeView = BuildCleanViewerView(0);
                var activeBattle = BuildBattle(
                    88001UL, state, viewerSeat: 0, attacker: 0, defender: 1,
                    currentRound: round, playingEmpire: playing,
                    deploymentReady: deployReady, ownConfirmed: confirmed, canConfirmNow: canConfirm);
                activeView.Military.ActiveBattles.Add(activeBattle);
                var activeBlocker = new MandatoryBlockerDto
                {
                    Category = "ActiveBattle",
                    ReferenceId = "88001",
                    Description = $"Active battle ({state}) involving empire 0."
                };
                activeView.Meta.MandatoryTurnBlockers.Add(activeBlocker);

                Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(activeView, activeBattle),
                    $"Active {state} battle must still require viewer command.");
                Assert(!MandatoryDecisionService.IsNonBlockingBattleBlocker(activeView, activeBlocker),
                    $"Active {state} battle blocker must NOT be skipped.");
                Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(activeView)
                           .Any(x => x.Category == "ActiveBattle" && x.IsHardEngineLock),
                    $"Active {state} battle must still trigger a HARD LOCK same-turn wake-up.");
                Assert(MandatoryDecisionService.HasUnresolvedHardEngineLocks(activeView) &&
                       !MandatoryDecisionService.EvaluateEndTurnGate(activeView, 1, "done").AllowedToEndTurn,
                    $"Active {state} battle must still block end_turn.");
            }
        });

        Run("Round12B-4: NotificationPayload.cs resolves DemandGainType.Territory via synchronous L1 WorldL1Pools.TryGetTerritoryInfo primary with guarded UI fallback and FoW isolation", () =>
        {
            string root = FindRepoRoot();
            string payloadRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "NotificationPayload.cs"));
            string payloadCode = StripCSharpComments(payloadRaw);

            int resolveIdx = payloadCode.IndexOf("private int? ResolveGainTerritoryIndex(ulong gainGuid)", StringComparison.Ordinal);
            int gainIdx = payloadCode.IndexOf("private Data Gain(DemandGain g,DemandGainType type)", StringComparison.Ordinal);
            int recordIdx = payloadCode.IndexOf("private void RecordEventTurn(", StringComparison.Ordinal);
            Assert(resolveIdx >= 0 && gainIdx > resolveIdx && recordIdx > gainIdx,
                "NotificationPayload.cs must define ResolveGainTerritoryIndex before Gain and RecordEventTurn.");

            string resolveBody = payloadCode.Substring(resolveIdx, gainIdx - resolveIdx);
            string gainBody = payloadCode.Substring(gainIdx, recordIdx - gainIdx);

            int l1Idx = resolveBody.IndexOf("WorldL1Pools.TryGetTerritoryInfo(territoryIndex,out var l1Terr,out bool l1Ready)", StringComparison.Ordinal);
            int l1ShortCircuitIdx = resolveBody.IndexOf("if (anyL1Ready)return null;", StringComparison.Ordinal);
            int uiFallbackIdx = resolveBody.IndexOf("Amplitude.Mercury.Interop.Snapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal);

            Assert(l1Idx >= 0 && l1ShortCircuitIdx > l1Idx && uiFallbackIdx > l1ShortCircuitIdx,
                "ResolveGainTerritoryIndex must query synchronous L1 WorldL1Pools.TryGetTerritoryInfo primary and only fall back to PresentationData when L1 is unavailable.");
            Assert(resolveBody.Contains("foreach (int territoryIndex in regions)", StringComparison.Ordinal) &&
                   resolveBody.Contains("l1Terr.GUID==gainGuid", StringComparison.Ordinal) &&
                   resolveBody.Contains("SocietyVisibility.Explored(view,territoryIndex)", StringComparison.Ordinal),
                "ResolveGainTerritoryIndex must preserve strict FoW isolation (viewer explored regions + SocietyVisibility.Explored).");
            Assert(gainBody.Contains("ResolveGainTerritoryIndex(g.GainGuid)", StringComparison.Ordinal) &&
                   gainBody.Contains("Partial();", StringComparison.Ordinal) &&
                   !gainBody.Contains("PresentationData", StringComparison.Ordinal),
                "Gain() must route DemandGainType.Territory through ResolveGainTerritoryIndex and mark Partial() when unresolved.");
        });

        Run("Round12B-5: PE metadata verification, C# 7.3 / net472 hygiene, zero forbidden symbols, and <=970-line caps across all Round 12 Track B files", () =>
        {
            string root = FindRepoRoot();

            if (File.Exists(FirstpassDllPath))
            {
                var fp = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Interop.BattleState",
                    "Amplitude.Mercury.Interop.TerritoryInfo",
                    "Amplitude.Mercury.Interop.DemandGain",
                    "Amplitude.Mercury.Interop.NarrativeEventInfo",
                    "Amplitude.Mercury.Interop.AI.NarrativeEventsSnapshot",
                    "Amplitude.Mercury.Simulation.BattleRepository",
                    "Amplitude.Mercury.Simulation.World");

                Assert(fp.TryGetValue("Amplitude.Mercury.Interop.BattleState", out var bs) &&
                       bs.Fields.Contains("Start") &&
                       bs.Fields.Contains("Siege") &&
                       bs.Fields.Contains("Confirmation") &&
                       bs.Fields.Contains("Deployment") &&
                       bs.Fields.Contains("ContenderRound") &&
                       bs.Fields.Contains("WaitingSandboxTurnBegin") &&
                       bs.Fields.Contains("Finished") &&
                       bs.Fields.Contains("SiegeContinued"),
                    "BattleState enum fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Interop.TerritoryInfo", out var ti) &&
                       ti.Fields.Contains("TerritoryIndex") &&
                       ti.Fields.Contains("GUID"),
                    "TerritoryInfo fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Interop.DemandGain", out var dg) &&
                       dg.Fields.Contains("GainGuid") &&
                       dg.Fields.Contains("GainParam") &&
                       dg.Fields.Contains("GainParamName"),
                    "DemandGain fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Interop.NarrativeEventInfo", out var nei) &&
                       nei.Fields.Contains("SimulationEntityGUID") &&
                       nei.Fields.Contains("NarrativeEventDefinitionName") &&
                       nei.Fields.Contains("EmpireIndex") &&
                       nei.Fields.Contains("Choice") &&
                       nei.Fields.Contains("PoolAllocationIndex"),
                    "NarrativeEventInfo fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Interop.AI.NarrativeEventsSnapshot", out var nes) &&
                       nes.Fields.Contains("NarrativeEventInfo") &&
                       nes.Fields.Contains("DataPerInfo") &&
                       nes.Fields.Contains("PendingChoiceEmpireBits") &&
                       nes.Methods.Contains("AnyPendingChoice") &&
                       nes.Methods.Contains("SynchronizeData"),
                    "NarrativeEventsSnapshot members missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.BattleRepository", out var br) &&
                       br.Methods.Contains("ReadyForTurnFinishCompletion"),
                    "BattleRepository.ReadyForTurnFinishCompletion missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(fp.TryGetValue("Amplitude.Mercury.Simulation.World", out var world) &&
                       world.Fields.Contains("TerritoryInfo"),
                    "World.TerritoryInfo missing in Amplitude.Mercury.Firstpass.dll.");
            }

            if (File.Exists(DataDllPath))
            {
                var data = ReadPeTypeMembers(
                    DataDllPath,
                    "Amplitude.Mercury.Data.Simulation.NarrativeEventCategoryDefinition",
                    "Amplitude.Mercury.Data.Simulation.NarrativeEventDefinition");

                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.NarrativeEventCategoryDefinition", out var cat) &&
                       cat.Fields.Contains("CivicsCategoryName") &&
                       cat.Fields.Contains("NoUI"),
                    "NarrativeEventCategoryDefinition fields missing in Amplitude.Mercury.Data.dll.");

                Assert(data.TryGetValue("Amplitude.Mercury.Data.Simulation.NarrativeEventDefinition", out var def) &&
                       def.Fields.Contains("Category") &&
                       def.Fields.Contains("Choices"),
                    "NarrativeEventDefinition fields missing in Amplitude.Mercury.Data.dll.");
            }

            if (File.Exists(AssemblyCSharpDllPath))
            {
                var ac = ReadPeTypeMembers(
                    AssemblyCSharpDllPath,
                    "Amplitude.Mercury.Presentation.PresentationBattleStatus",
                    "Amplitude.Mercury.UI.MandatoryNarrativeEventUnread",
                    "Amplitude.Mercury.UI.MandatoryOngoingBattle");

                Assert(ac.TryGetValue("Amplitude.Mercury.Presentation.PresentationBattleStatus", out var pbs) &&
                       pbs.Fields.Contains("WaitForTurnBegin"),
                    "PresentationBattleStatus.WaitForTurnBegin missing in Assembly-CSharp.dll.");

                Assert(ac.TryGetValue("Amplitude.Mercury.UI.MandatoryNarrativeEventUnread", out var mne) &&
                       mne.Methods.Contains("RefreshData"),
                    "MandatoryNarrativeEventUnread.RefreshData missing in Assembly-CSharp.dll.");

                Assert(ac.TryGetValue("Amplitude.Mercury.UI.MandatoryOngoingBattle", out var mob) &&
                       mob.Methods.Contains("RefreshData"),
                    "MandatoryOngoingBattle.RefreshData missing in Assembly-CSharp.dll.");
            }

            // C# 7.3 / net472 hygiene and zero forbidden tokens on Bridge files + <=970-line caps across all 4 owned files.
            string forbiddenLocal = "Local" + "Empire";
            string[] forbiddenBridgeTokens =
            {
                "EffectMapper",
                "DefinitionInspector",
                "inspect_definition",
                "CuriositySnapshot",
                "DistrictCursorSnapshot",
                "ArmyCursorSnapshot",
                "CivilizationSnapshot",
                "DiplomaticSnapshot"
            };
            var fileScopedNs = new Regex(@"^\s*namespace\s+[^\r\n;{]+;", RegexOptions.Multiline | RegexOptions.Compiled);
            var targetTypedNew = new Regex(@"(?<![A-Za-z0-9_\.])new\s*\(\s*\)", RegexOptions.Compiled);

            (string RelPath, int MaxLines, bool IsBridge)[] ownedFiles =
            {
                ("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs", 970, true),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs", 970, false),
                ("src/HumankindLLMBridge/NotificationPayload.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/Round12BlockersAndNotifyL1Tests.cs", 970, false)
            };

            foreach (var (relPath, maxLines, isBridge) in ownedFiles)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 12 Track B owned file: {relPath}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines, $"{relPath} has {lines} lines (cap <= {maxLines}).");

                if (isBridge)
                {
                    string raw = File.ReadAllText(full);
                    string code = StripCSharpComments(raw);
                    Assert(!raw.Contains(forbiddenLocal, StringComparison.OrdinalIgnoreCase),
                        $"{relPath} must never reference desktop-seat cursor token.");
                    foreach (string bad in forbiddenBridgeTokens)
                    {
                        Assert(!code.Contains(bad, StringComparison.Ordinal),
                            $"{relPath} must never reference forbidden token `{bad}`.");
                    }
                    Assert(!fileScopedNs.IsMatch(code) &&
                           !code.Contains("using var ", StringComparison.Ordinal) &&
                           !code.Contains("??=", StringComparison.Ordinal) &&
                           !code.Contains("is not null", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                           !code.Contains("^1", StringComparison.Ordinal) &&
                           !targetTypedNew.IsMatch(code),
                        $"{relPath} must remain strictly C# 7.3 / net472 compatible.");
                }
            }
        });
    }
}
