using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// The re-query after a move is an optional, read-only forecast. Never
// append its steps to the army's observed position history.
public sealed record SeaRouteForecast(long Observation,DateTimeOffset CapturedAtUtc,string Order,string BannerSha256,
    string PathSha256,RouteReading Preview,int[] DeepTiles)
{
    static string Digest(string text)=>MarchReading.Digest(text);
    static string Commitment(RouteReading preview)=>Digest(JsonSerializer.Serialize(preview));
    private const string Prefix="**[DEEP WATER / LOST_AT_SEA GOTO WARNING:";
    static int[]? Deep(EmpireCompleteHumanView v,RouteReading p)
    {
        if(p.Steps is not {Length:>0 and <=8192} || p.Steps[^1]?.Tile!=p.Destination ||
            p.State!="Confirmed" || p.Width<=0 || p.Height<=0 || !RouteDisclosure.CurrentCell(v,p.Origin))return null;
        var seen=new HashSet<int>();var tiles=new List<int>();
        int turn=1;
        foreach(var step in p.Steps){
            if(step==null || step.Index<turn || !RouteDisclosure.CurrentCell(v,step.Tile) ||
                step.FlagsDigest is not {Length:64} || !step.FlagsDigest.All(char.IsAsciiHexDigit) ||
                step.NativeScale && !step.Cost.HasValue)return null;
            if(LiveMapDatabase.IsDeepWaterHex(FieldIdentity.Visible(v,step.Tile)) && seen.Add(step.Tile))tiles.Add(step.Tile);
            turn=step.Index;
        }
        return tiles.Count==0?null:tiles.ToArray();
    }

    internal static SeaRouteForecast? Read(EmpireCompleteHumanView v,ArmyCompleteState army,RoutePreviewRequestDto q,
        RoutePreviewResponseDto? path,GameActionCommandDto cmd,string? args,string warning)
    {
        // The separate sea-warning proof still requires an observed penultimate leg
        // for a forced ending. A map preview may instead name its origin.
        if(path==null || path.TotalSteps==1 && q?.Options?.ForcedPenultimateTile!=null ||
            string.IsNullOrWhiteSpace(warning) || !warning.TrimStart().StartsWith(Prefix,StringComparison.Ordinal) ||
            v?.Meta is not {SeatObservationSequence:>0} m || m.CapturedAtUtc==default ||
            cmd?.ActionType!="move_army" || string.IsNullOrWhiteSpace(cmd.ActionId) || cmd.Parameters==null || args==null ||
            q==null || !MarchReading.Selected(args,cmd.Parameters,q.ArmyGuid,q.TargetTileIndex,m.WorldWidth,m.WorldHeight) ||
            !ReferenceEquals(FieldIdentity.Army(v,q.ArmyGuid),army) ||
            SimulationOrderToolHandler.RemainingSeaRoute(v,army,q,path)!=warning ||
            RouteReading.Capture(v,q,path,args) is not {} route || Deep(v,route) is not {} water)return null;
        return new(m.SeatObservationSequence.Value,m.CapturedAtUtc,Digest(cmd.ActionId),Digest(warning.TrimStart()),
            Commitment(route),route,water);
    }

    internal bool Matches(MarchReading observed,string text,EmpireCompleteHumanView after)
    {
        if(after?.Meta is not {} m || Preview is not {} path || observed.Positions is not {Length:>=2} ||
            observed.Positions[^1] is not {} last || last.Frame!=m.SandboxFrame || path.Frame!=last.Frame ||
            Observation!=m.SeatObservationSequence || Observation!=last.Observation || CapturedAtUtc!=m.CapturedAtUtc ||
            CapturedAtUtc!=last.CapturedAtUtc || path.Turn!=m.Turn || path.Turn!=observed.Turn || path.Viewer!=m.EmpireIndex ||
            path.Viewer!=observed.Viewer || path.Scope!=MarchReading.ScopeOf(m) || path.Scope!=observed.Scope ||
            path.Width!=m.WorldWidth || path.Height!=m.WorldHeight || path.Army!=observed.Army ||
            path.Origin!=last.Tile || path.Origin==path.Destination || path.Destination!=observed.Target ||
            path.Horizon!=observed.Horizon || path.ArgumentsSha256!=observed.Selection || Order!=observed.Order ||
            FieldIdentity.Army(after,path.Army) is not {CanLostAtSea:true,OwnCondition.HasGoToAction:true} actor ||
            actor.TileIndex!=last.Tile || actor.GoToDestinationTileIndex!=path.Destination ||
            PathSha256!=Commitment(path) || DeepTiles==null || Deep(after,path) is not {} actual ||
            !actual.SequenceEqual(DeepTiles))return false;
        var lines=text.Split('\n').Select(s=>s.TrimEnd('\r')).ToArray();
        int line=Array.IndexOf(lines,observed.Line());
        return line>=0 && line+1<lines.Length && text.Split(Prefix,StringSplitOptions.None).Length==2 &&
            lines[line+1].StartsWith(Prefix,StringComparison.Ordinal) && Digest(lines[line+1])==BannerSha256;
    }
}
