using System.Net;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class BridgeApiClient
{
    public async Task<LobbyChoicesSnapshotDto?> GetLobbyChoicesAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session/lobby-choices");
            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.Conflict || resp.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (!resp.IsSuccessStatusCode)
                return null;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            return JsonSerializer.Deserialize<LobbyChoicesSnapshotDto>(raw, ReadOpts);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            RecordReadError("GetLobbyChoicesAsync", ex);
            return null;
        }
    }
}
