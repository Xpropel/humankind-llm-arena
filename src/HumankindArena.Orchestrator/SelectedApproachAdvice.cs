using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A path search is executed again on submit. No earlier path authorizes
// that search, reserves a route or carries between players.
internal static class SelectedApproachAdvice
{
    internal static bool Current(EmpireCompleteHumanView? view,ulong id,int target,int via,int horizon,out int start)
    {
        start=-1;
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,
            EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            (long)m.WorldHeight*m.WorldWidth>1000000 || view.UnavailableSections is not {Count:0} ||
            view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null || id==0 || target==via || horizon<=0 ||
            FieldIdentity.Army(view,id) is not {} army || army.TileIndex==target || army.TileIndex==via ||
            army.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false} || army.IsLocked!=false)return false;
        bool Live(int tile)=>tile>=0 && tile<(long)m.WorldWidth*m.WorldHeight &&
            FieldIdentity.Visible(view,tile) is {} cell && cell.Column==tile%m.WorldWidth && cell.Row==tile/m.WorldWidth;
        if(!Live(target) || !Live(via) || !Live(army.TileIndex) || army.Column!=army.TileIndex%m.WorldWidth ||
           army.Row!=army.TileIndex/m.WorldWidth)return false;
        start=army.TileIndex;
        return true;
    }

    internal static string Preview(EmpireCompleteHumanView view,RouteReading? claim,string args,string text)
    {
        if(claim is not {State:"Confirmed",AStar:true,Direct:false,Steps:{Length:>=2},Via:int via} ||
           string.IsNullOrWhiteSpace(text) || text.StartsWith("ERROR",StringComparison.Ordinal) ||
           !claim.SameInput("map_route",args,claim.Viewer,claim.Turn,claim.Frame,view) ||
           !Current(view,claim.Army,claim.Destination,via,claim.Horizon,out int from) || from!=claim.Origin ||
           claim.Steps[^2]?.Tile!=via || claim.Steps[^1]?.Tile!=claim.Destination ||
           claim.Steps.Any(x=>x==null || x.Index<1 || x.Index>claim.Horizon ||
               !RouteDisclosure.CurrentCell(view,x.Tile)))return text;
        return text+FormattableString.Invariant($"\nPlayer input F{claim.Frame}. Final approach via tile {via} ({via%claim.Width},{via/claim.Width}). A move checks the path again. A preview does not reserve it.");
    }

    internal static string Declined(EmpireCompleteHumanView? view,GameActionCommandDto cmd,GameActionResultDto result)
    {
        if(cmd is not {ActionType:"move_army",ActionId:{Length:>0},Parameters:{Count:4} args} ||
           string.IsNullOrWhiteSpace(cmd.ActionId) || result is not {Succeeded:false,IsTimeout:false,ActionType:"move_army",
               PostOrderResponse:null,PostOrderResponseValue:null,PathResultStatus:null,OrderResponse:"PlayerPathUnavailable",
               OutcomeKind:OrderOutcomeKind.Failed,Message:"A complete player route could not be confirmed. No order sent."} ||
           cmd.ActionId!=result.ActionId || !string.IsNullOrEmpty(result.OrderType) ||
           !string.IsNullOrEmpty(result.FailureCode))return "";
        bool Number(string k,out int n)=>int.TryParse(args.GetValueOrDefault(k),NumberStyles.None,CultureInfo.InvariantCulture,out n)
            && n.ToString(CultureInfo.InvariantCulture)==args[k];
        if(!Number("tileIndex",out var tile) || !Number("forcedPenultimateTile",out var via) || !Number("maxTurns",out int horizon) ||
           !ulong.TryParse(args.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
           id.ToString(CultureInfo.InvariantCulture)!=args["armyGuid"] || !Current(view,id,tile,via,horizon,out _))return "";
        int width=view!.Meta.WorldWidth;
        return FormattableString.Invariant($" This checks a specific final approach via tile {via}. To recheck the same selection without moving, use map_route(armyId=\"{id}\",x={tile%width},y={tile/width},maxTurns={horizon},forcedPenultimateTile={via}).");
    }
}
