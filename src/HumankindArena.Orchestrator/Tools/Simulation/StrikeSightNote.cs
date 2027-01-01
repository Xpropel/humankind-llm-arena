using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    public sealed partial class BridgeApiClient
    {
        internal bool MatchesStrikeRead(FormationSelection q) =>
            q.Air && q.GameId==_gameId && q.LoadId==_loadId && q.Turn==_playerTurn;
    }
}

namespace HumankindArena.Orchestrator.Tools
{
    public sealed partial class SimulationOrderToolHandler
    {
        // The refusal also covers missing coordinates. Bind the exact submitted
        // selection and its preflight page before adding a rule reminder.
        internal static string StrikeSightNote(ToolSessionContext ctx,LlmToolCall call,Dictionary<string,string> args,
            GameActionCommandDto cmd,EmpireCompleteHumanView view,string refusal)
        {
            if (refusal!="ERROR [OperationUnavailable]: Choose a currently visible destination or a visible target from your own map." ||
                ctx.InputClosed || ctx.AfterReady || ctx.ReplyOnlyGuidance || ctx.LastRefreshFailed || ctx.NeedsFreshViewBeforeNextMutation ||
                call.Name!="air_command" || string.IsNullOrWhiteSpace(call.Id) || call.Id!=cmd.ActionId ||
                call.ArgumentsJson is not {Length:>0 and <=8192} raw || raw.Contains('\\') ||
                args.Count!=5 || cmd.Parameters is not {Count:3} p ||
                cmd.ActionType is not ("air_strike" or "missile_strike" or "nuclear_strike") ||
                view?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,IsReady:false,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,
                    Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0,ObservationSequence:>0} m ||
                m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn || m.CapturedAtUtc==default ||
                m.CapturedAtUtc.Offset!=TimeSpan.Zero || view.UnavailableSections is not {Count:0} ||
                view.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} ||
                !ValidOwnSquadronRosters(view,m.EmpireIndex))return "";

            var culture=CultureInfo.InvariantCulture;
            string unitKey=cmd.ActionType=="air_strike"?"unitGuids":"unitGuid";
            if (!ulong.TryParse(p.GetValueOrDefault("squadronGuid"),NumberStyles.None,culture,out var squad) ||
                p["squadronGuid"]!=squad.ToString(culture) ||
                FormationRoster.Select(view,true,squad) is not {} roster || ctx.Bridge?.MatchesStrikeRead(roster)!=true ||
                !FieldOperationRules.TryUnits(p.GetValueOrDefault(unitKey),out var units) ||
                unitKey=="unitGuid" && units.Length!=1 || !units.All(roster.Units.Contains) ||
                p[unitKey]!=string.Join(",",units.Select(u=>u.ToString(culture))))return "";
            try
            {
                using var doc=JsonDocument.Parse(raw);
                var root=doc.RootElement;
                bool Text(string key,string value)=>root.TryGetProperty(key,out var e) &&
                    e.ValueKind==JsonValueKind.String && e.ValueEquals(value) && args.GetValueOrDefault(key)==value;
                bool Axis(string key,int limit,out int n)
                {
                    n=-1;
                    return root.TryGetProperty(key,out var e) && e.ValueKind==JsonValueKind.Number &&
                        e.TryGetInt32(out n) && n>=0 && n<limit && e.GetRawText()==n.ToString(culture) &&
                        args.GetValueOrDefault(key)==e.GetRawText();
                }
                if (root.ValueKind!=JsonValueKind.Object || root.EnumerateObject().Count()!=5 ||
                    !Text("op",cmd.ActionType) || !Text("squadronId",p["squadronGuid"]) || !Text("units",p[unitKey]) ||
                    !Axis("x",m.WorldWidth,out var x) || !Axis("y",m.WorldHeight,out var y))return "";
                long tile=(long)y*m.WorldWidth+x;
                if (tile>int.MaxValue || p.GetValueOrDefault("tileIndex")!=tile.ToString(culture) ||
                    cells.Where(h=>h==null || h.TileIndex==tile || h.Column==x && h.Row==y).Take(2).ToArray()
                        is not [{VisibilityState:"ExploredFogged" or "Detected"} cell] ||
                    cell.TileIndex!=tile || cell.Column!=x || cell.Row!=y)return "";
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException) { return ""; }
            // Keep the original first line in the rejection history.
            return "\nNo order sent. Check map_hex(x,y) for LiveVisible before striking.";
        }
    }
}
