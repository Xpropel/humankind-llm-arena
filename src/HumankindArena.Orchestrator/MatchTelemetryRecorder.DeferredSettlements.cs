using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed class DeferredSettlementReceiptLine
{
    public int Schema { get; set; } = 1;
    public string EventKind { get; set; } = string.Empty;
    public string ActionAuditHash { get; set; } = string.Empty;
    public string ActionId { get; set; } = string.Empty;
    public string OrderType { get; set; } = string.Empty;
    public string GameId { get; set; } = string.Empty;
    public string LoadId { get; set; } = string.Empty;
    public int Seat { get; set; }
    public int OriginTurn { get; set; }
    public int? OriginPreFrame { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? OriginPreObsSeq { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginPreSha256 { get; set; }
    public int? OriginPostFrame { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? OriginPostObsSeq { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginPostSha256 { get; set; }
    public ulong ArmyGuid { get; set; }
    public int TileIndex { get; set; }
    public int? TerritoryIndex { get; set; }
    public bool ConvertIntoCity { get; set; }
    public string Status { get; set; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ObservedTurn { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ObservedFrame { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ObservedRelativePath { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ObservedObsSeq { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ObservedBytes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ObservedSha256 { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ulong? SettlementGuid { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SettlementStatus { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ObservedTerritoryIndex { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ArmyStillPresent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    private readonly Dictionary<string, DeferredSettlementReceiptLine> _deferredOpenedByHash = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _deferredResolvedHashes = new(StringComparer.OrdinalIgnoreCase);

    internal (int Opened, int Settled, int Unresolved) GetDeferredSettlementCounts()
    {
        lock (_fileLock)
        {
            int settled = 0;
            int unresolved = 0;
            foreach (string hash in _deferredOpenedByHash.Keys)
            {
                if (_deferredResolvedHashes.Contains(hash)) settled++;
                else unresolved++;
            }
            return (_deferredOpenedByHash.Count, settled, unresolved);
        }
    }

    private void RestoreDeferredSettlements()
    {
        RestoreRoutes();
        _deferredOpenedByHash.Clear();
        _deferredResolvedHashes.Clear();
        if (!File.Exists(_deferredSettlementsPath))
            return;
        foreach (string line in File.ReadLines(_deferredSettlementsPath, Utf8NoBom))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var rec = JsonSerializer.Deserialize<DeferredSettlementReceiptLine>(line, ReadJson);
            if (rec == null || string.IsNullOrWhiteSpace(rec.ActionAuditHash)) continue;
            if (string.Equals(rec.EventKind, "Opened", StringComparison.OrdinalIgnoreCase))
                _deferredOpenedByHash.TryAdd(rec.ActionAuditHash, rec);
            else if (string.Equals(rec.EventKind, "Resolved", StringComparison.OrdinalIgnoreCase))
                _deferredResolvedHashes.Add(rec.ActionAuditHash);
        }
    }

    // D15: strictly separate from OrderGoToAndSettle (audit_in_transit.cpp).
    // Never mutates action_audit.jsonl; appends to deferred_settlement_receipts.jsonl only.
    private void OpenDeferredSettlementLocked(ActionAuditLine audit, GameActionCommandDto? origCmd)
    {
        foreach (var reading in _routes.Accept(audit,_manifest.GameId,_manifest.LastLoadId))
            AppendJsonLineLocked(RouteObservationsPath,reading);
        if (audit.Outcome != OrderAudit.Pending) return;
        if (audit.OrderType is not ("OrderArmySettle" or "OrderArmyConvertToCity")) return;
        string tag = "[" + SimulationOrderToolHandler.SettleTurnPendingTag + "]";
        bool pendingTag =
            (audit.VerificationMessage != null && audit.VerificationMessage.Contains(tag, StringComparison.Ordinal)) ||
            (audit.Message != null && audit.Message.Contains(tag, StringComparison.Ordinal));
        if (!pendingTag) return;
        if (string.IsNullOrWhiteSpace(audit.Hash) || _deferredOpenedByHash.ContainsKey(audit.Hash)) return;

        var parameters = origCmd?.Parameters ?? audit.Parameters;
        if (parameters == null) return;
        if (!parameters.TryGetValue("armyGuid", out string? armyRaw) ||
            !ulong.TryParse(armyRaw, NumberStyles.None, CultureInfo.InvariantCulture, out ulong armyGuid) ||
            armyGuid == 0UL)
            return;
        if (!parameters.TryGetValue("tileIndex", out string? tileRaw) ||
            !int.TryParse(tileRaw, NumberStyles.None, CultureInfo.InvariantCulture, out int tileIndex) ||
            tileIndex < 0)
            return;

        int? territoryIndex = null;
        if (parameters.TryGetValue("territoryIndex", out string? terrRaw) &&
            int.TryParse(terrRaw, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedTerr) &&
            parsedTerr >= 0)
            territoryIndex = parsedTerr;

        bool convertIntoCity = audit.OrderType == "OrderArmyConvertToCity";
        if (parameters.TryGetValue("convertIntoCity", out string? convRaw) &&
            bool.TryParse(convRaw, out bool parsedConv))
            convertIntoCity = parsedConv;

        ActionViewRef? preRef = null;
        ActionViewRef? postRef = null;
        if (!string.IsNullOrEmpty(audit.ActionId))
        {
            if (_actionViewRefsByActionStage.TryGetValue((audit.ActionId, "pre_action"), out var pr) &&
                pr.Turn == audit.Turn && pr.Seat == audit.EmpireIndex)
                preRef = pr;
            if ((_actionViewRefsByActionStage.TryGetValue((audit.ActionId, "post_verify"), out var po) ||
                 _actionViewRefsByActionStage.TryGetValue((audit.ActionId, "post_accept"), out po)) &&
                po.Turn == audit.Turn && po.Seat == audit.EmpireIndex)
                postRef = po;
        }

        var opened = new DeferredSettlementReceiptLine
        {
            Schema = 1,
            EventKind = "Opened",
            ActionAuditHash = audit.Hash.ToLowerInvariant(),
            ActionId = audit.ActionId ?? string.Empty,
            OrderType = audit.OrderType,
            GameId = _manifest.GameId ?? string.Empty,
            LoadId = _manifest.LastLoadId ?? string.Empty,
            Seat = audit.EmpireIndex,
            OriginTurn = audit.Turn,
            OriginPreFrame = preRef?.SandboxFrame,
            OriginPreObsSeq = preRef?.ObsSeq,
            OriginPreSha256 = preRef?.Sha256,
            OriginPostFrame = audit.ValidationFrame ?? postRef?.SandboxFrame,
            OriginPostObsSeq = postRef?.ObsSeq,
            OriginPostSha256 = postRef?.Sha256,
            ArmyGuid = armyGuid,
            TileIndex = tileIndex,
            TerritoryIndex = territoryIndex,
            ConvertIntoCity = convertIntoCity,
            Status = "PendingNextTurn"
        };
        AppendJsonLineLocked(_deferredSettlementsPath, opened);
        _deferredOpenedByHash[opened.ActionAuditHash] = opened;
    }

    private void TryResolveDeferredSettlementsLocked(int turn, int seat, EmpireCompleteHumanView view)
    {
        if (view?.Meta==null || turn!=view.Meta.Turn || seat!=view.Meta.EmpireIndex) return;
        foreach (var reading in _routes.Advance(view))
            AppendJsonLineLocked(RouteObservationsPath,reading);
        if (_deferredOpenedByHash.Count == 0 || view.Settlements == null) return;
        if (view.UnavailableSections != null && view.UnavailableSections.Count != 0) return;
        if (view.Meta.Turn != turn || view.Meta.EmpireIndex != seat) return;

        foreach (var pair in _deferredOpenedByHash.ToArray())
        {
            string hash = pair.Key;
            var opened = pair.Value;
            if (_deferredResolvedHashes.Contains(hash) || opened.Seat != seat) continue;
            if (!string.IsNullOrEmpty(opened.GameId) && view.Meta.GameId != opened.GameId) continue;
            if (!string.IsNullOrEmpty(opened.LoadId) && view.Meta.LoadId != opened.LoadId) continue;
            if (view.Meta.Turn < opened.OriginTurn) continue;
            if (view.Meta.Turn == opened.OriginTurn &&
                opened.OriginPostFrame.HasValue &&
                view.Meta.SandboxFrame <= opened.OriginPostFrame.Value)
                continue;

            var matches = view.Settlements
                .Where(s => s != null && s.TileIndex == opened.TileIndex && s.SettlementGuid > 0UL)
                .Take(2)
                .ToArray();
            if (matches.Length == 1)
            {
                var s = matches[0];
                bool terrOk = !opened.TerritoryIndex.HasValue || s.MainTerritoryIndex == opened.TerritoryIndex.Value;
                bool statusOk = opened.ConvertIntoCity
                    ? s.Status == "City"
                    : s.Status is "BeingSettled" or "Camp" or "City";
                var founder = FieldIdentity.Army(view, opened.ArmyGuid);
                bool armyOk = view.Meta.Turn > opened.OriginTurn || founder == null || founder.TileIndex == opened.TileIndex;
                if (terrOk && statusOk && armyOk)
                {
                    byte[] obsRaw = JsonSerializer.SerializeToUtf8Bytes(view, PlayerArchiveJson.Write);
                    string obsSha = Convert.ToHexString(SHA256.HashData(obsRaw)).ToLowerInvariant();
                    if ((!string.IsNullOrEmpty(opened.OriginPreSha256) && string.Equals(obsSha, opened.OriginPreSha256, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(opened.OriginPostSha256) && string.Equals(obsSha, opened.OriginPostSha256, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    _actionViewPathsByHash.TryGetValue((seat, obsSha), out string? obsRel);
                    var resolved = new DeferredSettlementReceiptLine
                    {
                        Schema = 1,
                        EventKind = "Resolved",
                        ActionAuditHash = opened.ActionAuditHash,
                        ActionId = opened.ActionId,
                        OrderType = opened.OrderType,
                        GameId = opened.GameId,
                        LoadId = opened.LoadId,
                        Seat = opened.Seat,
                        OriginTurn = opened.OriginTurn,
                        OriginPreFrame = opened.OriginPreFrame,
                        OriginPreObsSeq = opened.OriginPreObsSeq,
                        OriginPreSha256 = opened.OriginPreSha256,
                        OriginPostFrame = opened.OriginPostFrame,
                        OriginPostObsSeq = opened.OriginPostObsSeq,
                        OriginPostSha256 = opened.OriginPostSha256,
                        ArmyGuid = opened.ArmyGuid,
                        TileIndex = opened.TileIndex,
                        TerritoryIndex = opened.TerritoryIndex,
                        ConvertIntoCity = opened.ConvertIntoCity,
                        Status = "SettledObserved",
                        ObservedTurn = turn,
                        ObservedFrame = view.Meta.SandboxFrame,
                        ObservedRelativePath = obsRel,
                        ObservedObsSeq = view.Meta.ObservationSequence ?? view.Meta.SeatObservationSequence,
                        ObservedBytes = obsRaw.Length,
                        ObservedSha256 = obsSha,
                        SettlementGuid = s.SettlementGuid,
                        SettlementStatus = s.Status,
                        ObservedTerritoryIndex = s.MainTerritoryIndex,
                        ArmyStillPresent = founder != null
                    };
                    AppendJsonLineLocked(_deferredSettlementsPath, resolved);
                    _deferredResolvedHashes.Add(hash);
                    continue;
                }
            }

            // Emit UnsettledAtNextTurn strictly after turn roll AND only when the target hex is LiveVisible.
            if (view.Meta.Turn >= opened.OriginTurn + 1 &&
                matches.Length == 0 &&
                view.Map?.ExploredHexTiles != null &&
                view.Map.ExploredHexTiles.Count(h => h != null && h.TileIndex == opened.TileIndex && h.VisibilityState == "LiveVisible") == 1)
            {
                var unsettled = new DeferredSettlementReceiptLine
                {
                    Schema = 1,
                    EventKind = "Resolved",
                    ActionAuditHash = opened.ActionAuditHash,
                    ActionId = opened.ActionId,
                    OrderType = opened.OrderType,
                    GameId = opened.GameId,
                    LoadId = opened.LoadId,
                    Seat = opened.Seat,
                    OriginTurn = opened.OriginTurn,
                    OriginPreFrame = opened.OriginPreFrame,
                    OriginPreObsSeq = opened.OriginPreObsSeq,
                    OriginPreSha256 = opened.OriginPreSha256,
                    OriginPostFrame = opened.OriginPostFrame,
                    OriginPostObsSeq = opened.OriginPostObsSeq,
                    OriginPostSha256 = opened.OriginPostSha256,
                    ArmyGuid = opened.ArmyGuid,
                    TileIndex = opened.TileIndex,
                    TerritoryIndex = opened.TerritoryIndex,
                    ConvertIntoCity = opened.ConvertIntoCity,
                    Status = "UnsettledAtNextTurn",
                    ObservedTurn = turn,
                    ObservedFrame = view.Meta.SandboxFrame,
                    Reason = "NoSettlementVisibleAtNextTurn"
                };
                AppendJsonLineLocked(_deferredSettlementsPath, unsettled);
                _deferredResolvedHashes.Add(hash);
            }
        }
    }
}
