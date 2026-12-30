using System;
using System.Collections.Generic;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Thread-safe in-memory Diplomatic Telegram Bus (strictly honoring Fog-of-War contact rules)
    /// and persistent per-empire 4-Layer Memory Scratchpad store. Automatically resets when a new
    /// game match (GameId) starts.
    /// </summary>
    internal static class DiplomaticTelegramBus
    {
        private const int MaxTelegramsPerMatch = 500;
        private const int MaxRecentTurnNotes = 10;

        private static readonly object SyncLock = new object();
        private static string _activeGameId = string.Empty;
        private static long _nextTelegramId = 1;
        private static readonly List<DiplomaticTelegramDto> Telegrams = new List<DiplomaticTelegramDto>();
        // A player's history and sequence numbers must not change when two other players talk.
        private static readonly Dictionary<int, PlayerTelegramHistory> Mailboxes = new Dictionary<int, PlayerTelegramHistory>();
        private static readonly Dictionary<int, EmpireMemoryScratchpadDto> Scratchpads = new Dictionary<int, EmpireMemoryScratchpadDto>();

        private static void EnsureMatchContextLocked()
        {
            string currentGameId = SnapshotSyncHook.CacheKey;
            if (!string.Equals(currentGameId, _activeGameId, StringComparison.Ordinal))
            {
                _activeGameId = currentGameId;
                _nextTelegramId = 1;
                Telegrams.Clear();
                Mailboxes.Clear();
                Scratchpads.Clear();
                Plugin.Log?.LogInfo($"[TelegramBus] Reset telegrams & scratchpads after a match change");
            }
        }

        // Full four-seat projections can hold the AI mutex for more than a
        // render frame. Wait only before reading the current contact roster.
        // Never repeat delivery, inherit a different mutex or block a game callback.
        private static int ContactWaitMilliseconds=>MainThreadWork.IsInsideDispatchedWork || OrderExecutor.InsideOrderCheck
            ? 0 : MainThreadWork.DefaultTimeoutMs;

        private static bool HasRoster(Amplitude.Mercury.Interop.AI.GameSnapshot game)
        {
            if (game?.MajorEmpires == null || game.MajorEmpires.Length==0)return false;
            var seats=new HashSet<int>();
            foreach (var seat in game.MajorEmpires)
                if (seat==null || seat.EmpireIndex<0 || seat.EmpireIndex>=game.MajorEmpires.Length ||
                    !seats.Add(seat.EmpireIndex))return false;
            return true;
        }

        public static (bool ok, string error, DiplomaticTelegramDto telegram) SendTelegram(SendTelegramRequest req,int expectedTurn,string expectedLoad) =>
            SendTelegram(req,expectedTurn,expectedLoad,out _);

        internal static (bool ok, string error, DiplomaticTelegramDto telegram) SendTelegram(SendTelegramRequest req,
            int expectedTurn,string expectedLoad,out bool contactBusy)
        {
            contactBusy=false;
            if (req == null)
                return (false, "Request body is null.", null);

            if (string.IsNullOrWhiteSpace(req.Message))
                return (false, "Telegram message cannot be empty.", null);

            if (req.SenderEmpireIndex < 0 || req.RecipientEmpireIndex is not int recipient || recipient < -1 || req.SenderEmpireIndex == recipient)
                return (false, "Select a contacted empire or explicitly use -1 for a broadcast.", null);

            int currentTurn;
            string senderName;
            string gameId,load;
            var recipients = new HashSet<int> { req.SenderEmpireIndex };
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex != null) System.Threading.Monitor.TryEnter(mutex, ContactWaitMilliseconds, ref taken);
                if (mutex!=null && !taken)
                {
                    contactBusy=true;
                    return (false,"Contact list busy. Nothing sent. Refresh your own messages and contacts before trying again.",null);
                }
                if (!taken || !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                    return (false, "Contact data unavailable. Nothing sent.", null);

                var gameSnap = AISnapshots.Game;
                gameId = SnapshotSyncHook.CacheKey;
                load = SnapshotSyncHook.CurrentRulesLoadId;
                if (!HasRoster(gameSnap) || gameSnap.Turn < 0 || string.IsNullOrEmpty(gameId) ||
                    string.IsNullOrEmpty(load) || expectedLoad!=load)
                    return (false, "Match data unavailable. Nothing sent.", null);
                currentTurn = gameSnap.Turn;
                if (currentTurn!=expectedTurn)
                    return (false, "Turn changed. Nothing sent.", null);
                var senders=Array.FindAll(gameSnap.MajorEmpires,e=>e!=null && e.EmpireIndex==req.SenderEmpireIndex);
                if (senders.Length!=1 || !senders[0].IsAlive)
                    return (false, "Sender unavailable. Nothing sent.", null);
                senderName=senders[0].EmpireName??string.Empty;

                // Freeze delivery at send time. A later first contact cannot reveal earlier broadcasts.
                var contacts = ResolveKnownMajorEmpires(gameSnap, req.SenderEmpireIndex);
                foreach (var other in gameSnap.MajorEmpires)
                {
                    if (other==null || other.EmpireIndex<0 || other.EmpireIndex==req.SenderEmpireIndex ||
                        !contacts.Contains(other.EmpireIndex) || recipient>=0 && recipient!=other.EmpireIndex)continue;
                    if (!other.IsAlive || Array.FindAll(gameSnap.MajorEmpires,
                        e=>e!=null && e.EmpireIndex==other.EmpireIndex).Length!=1)continue;
                    if (ResolveKnownMajorEmpires(gameSnap, other.EmpireIndex).Contains(req.SenderEmpireIndex))
                        recipients.Add(other.EmpireIndex);
                }
                if (recipients.Count==1 || recipient >= 0 && !recipients.Contains(recipient))
                    return (false, "Recipient is unavailable. Select a mutually contacted empire.", null);
                lock (SyncLock)
                {
                    EnsureMatchContextLocked();
                    if (_activeGameId!=gameId || !SnapshotSyncHook.MatchesLoad(load) ||
                        !ReferenceEquals(gameSnap,AISnapshots.Game) || currentTurn!=gameSnap.Turn ||
                        !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()))
                        return (false, "Match changed. Nothing sent.", null);

                    // A rewound clock in the same load must fail before either
                    // the global sequence or any individual mailbox is changed.
                    if (_nextTelegramId<=0 || Telegrams.Count>0 && Telegrams[Telegrams.Count-1].Turn>currentTurn)
                        return (false, "Message history is unavailable. Nothing sent.", null);
                    if (Mailboxes.TryGetValue(req.SenderEmpireIndex,out var sent) &&
                        sent.SentThisTurn(currentTurn,recipient,req.Subject,req.Message))
                        return (false, "Identical message already sent to this target this turn. No duplicate delivered.", null);

                    var dto = new DiplomaticTelegramDto
                    {
                        TelegramId = _nextTelegramId++,
                        Turn = currentTurn,
                        CreatedAtUtc = DateTimeOffset.UtcNow,
                        SenderEmpireIndex = req.SenderEmpireIndex,
                        SenderEmpireName = senderName,
                        RecipientEmpireIndex = recipient,
                        IsPublicBroadcast = recipient < 0,
                        Subject = (req.Subject ?? string.Empty).Trim(),
                        Message = req.Message.Trim()
                    };

                    Telegrams.Add(dto);
                    DiplomaticTelegramDto receipt = null;
                    foreach (int viewer in recipients)
                    {
                        if (!Mailboxes.TryGetValue(viewer, out var mailbox))
                            Mailboxes[viewer] = mailbox = new PlayerTelegramHistory(viewer, MaxTelegramsPerMatch,load);
                        var copy = mailbox.Deliver(dto);
                        if (viewer == req.SenderEmpireIndex) receipt = copy;
                    }
                    if (Telegrams.Count > MaxTelegramsPerMatch)
                    {
                        Telegrams.RemoveRange(0, Telegrams.Count - MaxTelegramsPerMatch);
                    }

                    SnapshotSyncHook.InvalidateCache();
                    return (true, "Telegram dispatched.", receipt);
                }
            }
            finally
            {
                if (taken) System.Threading.Monitor.Exit(mutex);
            }
        }

        public static List<DiplomaticTelegramDto> GetTelegramsForEmpire(int empireIndex, HashSet<int> knownEmpireIndices, int sinceTurn = 0)
        {
            lock (SyncLock)
            {
                EnsureMatchContextLocked();
                return Mailboxes.TryGetValue(empireIndex, out var mailbox)
                    ? mailbox.Read(knownEmpireIndices, sinceTurn)
                    : new List<DiplomaticTelegramDto>();
            }
        }

        // A misspelled seat filter cannot widen a mailbox query to the
        // observer channel. The operator may still explicitly omit the filter.
        internal static TelegramFeedDto GetRequestedFeed(IDictionary<string,string> query)
        {
            if (query==null) throw new PlayerInputError("Missing telegram query.");
            var p=StrictInput.Parameters(query);
            StrictInput.Only(p,"empire","sinceTurn");
            int? viewer=p.ContainsKey("empire") ? StrictInput.NonNegative(p,"empire") : (int?)null;
            int since=p.ContainsKey("sinceTurn") ? StrictInput.NonNegative(p,"sinceTurn") : 0;
            return GetFeed(viewer,since);
        }

        public static TelegramFeedDto GetFeed(int? viewerEmpireIndex, int sinceTurn = 0)
        {
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex != null) System.Threading.Monitor.TryEnter(mutex, ContactWaitMilliseconds, ref taken);
                if (!taken || !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                    throw new SnapshotSyncHook.SnapshotUnavailableException();
                string session = SnapshotSyncHook.CacheKey;
                var game = AISnapshots.Game;
                var id = SandboxAccess.GameId;
                var load = SnapshotSyncHook.CurrentRulesLoadId;
                if (string.IsNullOrEmpty(session) || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(load) ||
                    !HasRoster(game) || game.Turn < 0 || sinceTurn < 0)
                    throw new SnapshotSyncHook.SnapshotUnavailableException();
                var majors = game.MajorEmpires;
                int turn = game.Turn;
                if (viewerEmpireIndex<0 || viewerEmpireIndex>=majors.Length)
                    throw new SnapshotSyncHook.SnapshotUnavailableException();
                var messages = viewerEmpireIndex.HasValue
                    ? GetTelegramsForEmpire(viewerEmpireIndex.Value, ResolveKnownMajorEmpires(game, viewerEmpireIndex.Value), sinceTurn)
                    : GetAllTelegrams(sinceTurn);
                if (!ReferenceEquals(game, AISnapshots.Game) || !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()) ||
                    !ReferenceEquals(majors,game.MajorEmpires) || game.Turn!=turn || SandboxAccess.GameId!=id ||
                    messages.Exists(m=>m==null || m.Turn<sinceTurn || m.Turn>turn) ||
                    !SnapshotSyncHook.MatchesLoad(load) || session != SnapshotSyncHook.CacheKey)
                    throw new SnapshotSyncHook.SnapshotUnavailableException();
                return new TelegramFeedDto
                {
                    GameId = id,
                    LoadId = load,
                    Audience = viewerEmpireIndex.HasValue ? "Mailbox" : "Observer",
                    SinceTurn = sinceTurn,
                    NumberOfMajorEmpires = majors.Length,
                    Turn = turn,
                    ViewerEmpireIndex = viewerEmpireIndex,
                    TotalCount = messages.Count,
                    Telegrams = messages
                };
            }
            finally
            {
                if (taken) System.Threading.Monitor.Exit(mutex);
            }
        }

        public static List<DiplomaticTelegramDto> GetAllTelegrams(int sinceTurn = 0)
        {
            lock (SyncLock)
            {
                EnsureMatchContextLocked();
                var result = new List<DiplomaticTelegramDto>();
                for (int i = 0; i < Telegrams.Count; i++)
                {
                    if (Telegrams[i].Turn >= sinceTurn)
                        result.Add(Telegrams[i]);
                }
                return result;
            }
        }

        public static EmpireMemoryScratchpadDto GetScratchpad(int empireIndex)
        {
            lock (SyncLock)
            {
                EnsureMatchContextLocked();
                if (!Scratchpads.TryGetValue(empireIndex, out var pad))
                {
                    pad = new EmpireMemoryScratchpadDto
                    {
                        EmpireIndex = empireIndex,
                        UpdatedTurn = 0,
                        StrategicGoals = string.Empty,
                        GrudgeAndPromiseLedger = string.Empty
                    };
                    Scratchpads[empireIndex] = pad;
                }

                return new EmpireMemoryScratchpadDto
                {
                    EmpireIndex = pad.EmpireIndex,
                    UpdatedTurn = pad.UpdatedTurn,
                    StrategicGoals = pad.StrategicGoals,
                    GrudgeAndPromiseLedger = pad.GrudgeAndPromiseLedger,
                    RecentTurnNotes = new List<string>(pad.RecentTurnNotes)
                };
            }
        }

        public static EmpireMemoryScratchpadDto UpdateScratchpad(int empireIndex, int turn, string strategicGoals, string grudgeAndPromiseLedger, string turnNote)
        {
            lock (SyncLock)
            {
                EnsureMatchContextLocked();
                if (!Scratchpads.TryGetValue(empireIndex, out var pad))
                {
                    pad = new EmpireMemoryScratchpadDto { EmpireIndex = empireIndex };
                    Scratchpads[empireIndex] = pad;
                }

                pad.UpdatedTurn = turn;
                if (strategicGoals != null)
                    pad.StrategicGoals = strategicGoals;
                if (grudgeAndPromiseLedger != null)
                    pad.GrudgeAndPromiseLedger = grudgeAndPromiseLedger;
                if (!string.IsNullOrWhiteSpace(turnNote))
                {
                    pad.RecentTurnNotes.Add($"[T{turn}] {turnNote.Trim()}");
                    if (pad.RecentTurnNotes.Count > MaxRecentTurnNotes)
                    {
                        pad.RecentTurnNotes.RemoveRange(0, pad.RecentTurnNotes.Count - MaxRecentTurnNotes);
                    }
                }

                return new EmpireMemoryScratchpadDto
                {
                    EmpireIndex = pad.EmpireIndex,
                    UpdatedTurn = pad.UpdatedTurn,
                    StrategicGoals = pad.StrategicGoals,
                    GrudgeAndPromiseLedger = pad.GrudgeAndPromiseLedger,
                    RecentTurnNotes = new List<string>(pad.RecentTurnNotes)
                };
            }
        }

        // Call only while holding the API mutex for this game snapshot.
        internal static HashSet<int> ResolveKnownMajorEmpires(Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap, int empireIndex)
        {
            var set = new HashSet<int> { empireIndex };

            for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
            {
                var me = gameSnap.MajorEmpires[i];
                if (me == null || me.EmpireIndex != empireIndex) continue;
                if (me.EmbassiesByEmpireIndex != null)
                {
                    for (int j = 0; j < me.EmbassiesByEmpireIndex.Length; j++)
                    {
                        var emb = me.EmbassiesByEmpireIndex[j];
                        if (emb!=null && (emb.OtherEmpire==null || emb.OtherEmpire.EmpireIndex==j) &&
                            DiplomaticViewerRules.BoundContact(empireIndex,j,
                            emb.OwnerEmpireIndex,emb.OtherEmpireIndex,emb.IsKnown) && DiplomacyRelationFacts.FullyKnown(emb)==true)
                            set.Add(emb.OtherEmpireIndex);
                    }
                }
                break;
            }
            return set;
        }
    }
}
