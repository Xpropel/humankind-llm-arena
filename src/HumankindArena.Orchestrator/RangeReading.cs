using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Hash the distinct, visibility-filtered destinations before pagination.
// No unfiltered counts, undiscovered cells or route-search internals.
public sealed record RangeReading(int Viewer,int Turn,int InputFrame,int SearchFrame,int Width,int Height,
    ulong Army,int Origin,int Horizon,string Scope,string State,int Candidates,string CandidateSha256)
{
    private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static RangeReading? Capture(EmpireCompleteHumanView v,MovementSelection q,MovementRange r)
    {
        if(v?.Meta is not {} m || m.WorldWidth<=0 || m.WorldHeight<=0 || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || r?.RequestStatus!="Completed" || !r.Safe(v,q) ||
            q.MaxTurns is not >0 || r.PathResultStatus!="Success" && r.NoReachableTiles!=true)return null;
        var cells=string.Join(",",r.VisibleStops.Order().Select(x=>x.ToString(CultureInfo.InvariantCulture)));
        return new(q.Viewer,q.Turn,m.SandboxFrame,r.SandboxFrame,m.WorldWidth,m.WorldHeight,q.Army,q.Origin,
            q.MaxTurns.Value,Hash(Hash(m.GameId)+Hash(m.LoadId)),r.PathResultStatus,r.VisibleStops.Count,Hash(cells));
    }

    internal bool Matches(string? tool,string? args,int viewer,int turn,int? frame,EmpireCompleteHumanView? input)
    {
        if(tool!="view_panel" || viewer!=Viewer || turn!=Turn || frame!=InputFrame || input?.Meta is not {} m ||
            m.WorldWidth!=Width || m.WorldHeight!=Height || m.GameId==null || m.LoadId==null ||
            Scope!=Hash(Hash(m.GameId)+Hash(m.LoadId)) || string.IsNullOrWhiteSpace(args) || args.Length>8192)return false;
        try{
            using var d=JsonDocument.Parse(args);
            var root=d.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || root.EnumerateObject().Count(x=>x.Name=="tab")!=1 ||
                root.EnumerateObject().Count(x=>x.Name=="targetId")!=1 || !root.TryGetProperty("tab",out var tab) ||
                tab.ValueKind!=JsonValueKind.String || tab.GetString()!="military" ||
                !root.TryGetProperty("targetId",out var id) || id.ValueKind!=JsonValueKind.String)return false;
            var parts=id.GetString()!.Split(':',StringSplitOptions.TrimEntries);
            return parts.Length==3 && parts[0].Equals("range",StringComparison.OrdinalIgnoreCase) &&
                ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ulong army) && army==Army &&
                int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out int limit) && limit==Horizon;
        }catch(JsonException){
            Console.Error.WriteLine("[RangeReading] Invalid selector JSON. No movement evidence was recorded.");
            return false;
        }
    }
}
