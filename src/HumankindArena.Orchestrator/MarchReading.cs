using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Positions sampled during the existing OrderGoTo wait. No path query, future
// steps or opponent information goes in the movement receipt.
public sealed record MarchPosition(int Frame,long Observation,DateTimeOffset CapturedAtUtc,int Tile);
public sealed record MarchReading(int Viewer,int Turn,ulong Army,int Width,int Height,int Target,int Horizon,
    string Scope,string Selection,string Order,string Roster,MarchPosition[] Positions)
{
    // Diagnostic only. An earlier position with no visible flag never establishes a second movement.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MarchPosition? MarkerPendingAt {get;init;}
    private bool MarkerClock()
    {
        if(MarkerPendingAt is not {} p)return true;
        var prior=Positions[^2];var last=Positions[^1];
        return p.Tile==Target && last.Tile==Target && prior.Frame<p.Frame && p.Frame<=last.Frame &&
            prior.Observation<p.Observation && p.Observation<last.Observation &&
            prior.CapturedAtUtc<p.CapturedAtUtc && p.CapturedAtUtc<last.CapturedAtUtc;
    }
    internal static string Digest(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static string ScopeOf(TurnMetaAndVictoryState m)=>Digest(Digest(m.GameId)+Digest(m.LoadId));
    internal static string? RosterOf(ArmyCompleteState army)
    {
        if(army.Units is not {Count:>0} || army.Units.Any(u=>u?.UnitGuid is not >0))return null;
        var ids=army.Units.Select(u=>u.UnitGuid!.Value).Order().ToArray();
        return ids.Length==ids.Distinct().Count()?Digest(string.Join(",",ids.Select(i=>i.ToString(CultureInfo.InvariantCulture)))):null;
    }
    internal static bool Selected(string raw,Dictionary<string,string> parameters,ulong id,int target,int width,int height)
    {
        if(raw is not {Length:>0 and <=8192} || width<=0 || height<=0 || target<0 || target>=(long)width*height ||
            parameters.GetValueOrDefault("armyGuid")!=id.ToString(CultureInfo.InvariantCulture) ||
            parameters.GetValueOrDefault("tileIndex")!=target.ToString(CultureInfo.InvariantCulture) ||
            parameters.Keys.Any(k=>k is not ("armyGuid" or "tileIndex") && !PlayerRouteInput.Keys.Contains(k)) ||
            !PlayerRouteInput.Parse(parameters,out _,out _))return false;
        try{
            using var doc=JsonDocument.Parse(raw);
            var json=doc.RootElement;
            if(json.ValueKind!=JsonValueKind.Object)return false;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in json.EnumerateObject()){
                string k=item.Name;var v=item.Value;
                if(!seen.Add(k))return false;
                if(k=="armyId"){
                    if(v.ValueKind!=JsonValueKind.String || v.GetString()!=parameters["armyGuid"])return false;
                }else if(k is "x" or "y" or "maxTurns" or "forcedPenultimateTile"){
                    if(v.ValueKind!=JsonValueKind.Number || !v.TryGetInt32(out int n) || n<0 ||
                        (k=="x"?n!=target%width:k=="y"?n!=target/width:
                            n.ToString(CultureInfo.InvariantCulture)!=parameters.GetValueOrDefault(k)))return false;
                }else if(!PlayerRouteInput.Keys.Contains(k) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    !string.Equals(parameters.GetValueOrDefault(k),v.GetBoolean().ToString(),StringComparison.OrdinalIgnoreCase))return false;
            }
            return seen.IsSupersetOf(new[]{"armyId","x","y","maxTurns"}) &&
                PlayerRouteInput.Keys.All(k=>seen.Contains(k)==parameters.ContainsKey(k));
        }catch(JsonException){
            Console.Error.WriteLine("[MarchReading] The requested move could not be bound to a unique selector.");
            return false;
        }
    }

    internal string Line()=>$"Observed army {Army} positions in T{Turn} (sampled, steps between frames may be missing) "+
        string.Join(" -> ",Positions.Select(p=>$"F{p.Frame} ({p.Tile%Width},{p.Tile/Width})"))+".";

    internal bool Delivered(string? name,string? args,string? action,string body,int seat,int turn,
        EmpireCompleteHumanView? before,EmpireCompleteHumanView? after)
    {
        if(name!="move_army" || string.IsNullOrEmpty(args) || string.IsNullOrEmpty(action) ||
            Digest(args)!=Selection || Digest(action)!=Order || seat!=Viewer || turn!=Turn || Army==0 || Horizon<1 ||
            Width<=0 || Height<=0 || Positions is not {Length:>=2 and <=12} || Target<0 || Target>=(long)Width*Height ||
            before?.Meta is not {} a || after?.Meta is not {} b || !PlayerViewBoundary.SameFrameScope(before,after) ||
            a.WorldWidth!=Width || a.WorldHeight!=Height || a.EmpireIndex!=Viewer || a.Turn!=Turn ||
            string.IsNullOrEmpty(a.GameId) || string.IsNullOrEmpty(a.LoadId) || ScopeOf(a)!=Scope)return false;
        for(int i=0;i<Positions.Length;i++){
            var p=Positions[i];
            if(p==null || p.CapturedAtUtc==default || p.Frame<0 || p.Observation<=0 || p.Tile<0 || p.Tile>=(long)Width*Height ||
                i>0 && (p.Frame<=Positions[i-1].Frame || p.Observation<=Positions[i-1].Observation ||
                    p.CapturedAtUtc<=Positions[i-1].CapturedAtUtc || Positions[i-1].Tile==p.Tile))return false;
        }
        bool At(EmpireCompleteHumanView v,MarchPosition p)=>v.Meta.SandboxFrame==p.Frame &&
            v.Meta.SeatObservationSequence==p.Observation && v.Meta.CapturedAtUtc==p.CapturedAtUtc &&
            v.Military?.OwnArmies?.Where(x=>x?.ArmyGuid==Army).Take(2).ToArray() is [var army] &&
            army.OwnerEmpireIndex==Viewer && army.TileIndex==p.Tile && RosterOf(army)==Roster;
        return MarkerClock() && At(before,Positions[0]) && At(after,Positions[^1]) && body.StartsWith("SUCCESS: ",StringComparison.Ordinal) &&
            body.Split("Observed army ").Length==2 && body.Split('\n').Count(l=>l.TrimEnd('\r')==Line())==1;
    }
}
