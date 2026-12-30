#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>One in-memory mailbox. The bridge holds its match lock during delivery and reads.</summary>
    public sealed class PlayerTelegramHistory
    {
        private readonly int _viewer;
        private readonly int _capacity;
        private readonly Queue<DiplomaticTelegramDto> _messages = new Queue<DiplomaticTelegramDto>();
        private long _sequence;
        private int? _deliveredThrough;
        private readonly string _load;
        private readonly HashSet<(int,string,string)> _sent = new HashSet<(int,string,string)>();
        private int? _sentTurn;

        public PlayerTelegramHistory(int viewer, int capacity,string load=null)
        {
            if (viewer < 0) throw new ArgumentOutOfRangeException(nameof(viewer));
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _viewer = viewer;
            _load = load;
            _capacity = capacity;
        }

        // The bridge resolves mutual contact at send time. Never put a third-party letter in this queue.
        public DiplomaticTelegramDto Deliver(DiplomaticTelegramDto source)
        {
            if (source == null || source.Turn < 0 || source.Turn < _deliveredThrough ||
                source.SenderEmpireIndex < 0 || source.RecipientEmpireIndex < -1 ||
                source.MailboxEmpireIndex.HasValue || source.MailboxLoadId!=null ||
                source.SenderEmpireIndex==source.RecipientEmpireIndex ||
                source.IsPublicBroadcast != (source.RecipientEmpireIndex == -1) ||
                (!source.IsPublicBroadcast && source.RecipientEmpireIndex != _viewer && source.SenderEmpireIndex != _viewer))
                return null;
            if (source.SenderEmpireIndex==_viewer)
            {
                if (_sentTurn!=source.Turn)
                {
                    _sent.Clear();
                    _sentTurn=source.Turn;
                }
                _sent.Add((source.RecipientEmpireIndex,(source.Subject??"").Trim(),(source.Message??"").Trim()));
            }
            _deliveredThrough = source.Turn;
            var message = Copy(source, ++_sequence);
            _messages.Enqueue(message);
            if (_messages.Count > _capacity) _messages.Dequeue();
            return Copy(message, message.TelegramId);
        }

        public List<DiplomaticTelegramDto> Read(HashSet<int> contacts, int sinceTurn)
        {
            var rows = new List<DiplomaticTelegramDto>();
            foreach (var message in _messages)
            {
                if (message.Turn < sinceTurn) continue;
                int peer = message.SenderEmpireIndex == _viewer ? message.RecipientEmpireIndex : message.SenderEmpireIndex;
                if (peer >= 0 && (contacts == null || !contacts.Contains(peer))) continue;
                rows.Add(Copy(message, message.TelegramId));
            }
            return rows;
        }

        // Consult only the sender's own history. Do not consume a different
        // recipient's ability to receive a letter or reveal their inbox contents.
        public bool SentThisTurn(int turn,int to,string subject,string body)
        {
            // An unrelated inbound flood can evict a displayed line, but must
            // not make the sender's duplicate available again on the same turn.
            return _sentTurn==turn && _sent.Contains((to,(subject??"").Trim(),(body??"").Trim()));
        }

        private DiplomaticTelegramDto Copy(DiplomaticTelegramDto message, long id) =>
            new DiplomaticTelegramDto
            {
                MailboxEmpireIndex=_viewer,MailboxLoadId=_load,
                TelegramId = id, Turn = message.Turn, CreatedAtUtc = message.CreatedAtUtc,
                SenderEmpireIndex = message.SenderEmpireIndex, SenderEmpireName = message.SenderEmpireName,
                RecipientEmpireIndex = message.RecipientEmpireIndex, IsPublicBroadcast = message.IsPublicBroadcast,
                Subject = message.Subject, Message = message.Message
            };
    }
}
