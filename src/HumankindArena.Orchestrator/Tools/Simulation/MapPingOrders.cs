using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static bool IsMapPing(string action) =>
        action is "create_map_ping" or "acknowledge_map_ping" or "destroy_map_ping";

    private const string PinChoice="ERROR [PingSelection] Use the current map message panel with one explicit operation. No order sent. ";
    private static bool MapNumber(string? text,out int value) =>
        int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value) &&
        value.ToString(CultureInfo.InvariantCulture)==text;

    private static (string? Error,GameActionCommandDto? Cmd) TranslateMapPing(string callId,
        Dictionary<string,string> args,EmpireCompleteHumanView view)
    {
        const string error=PinChoice+MapPingPanel.Selector;
        if (string.IsNullOrWhiteSpace(callId) || !MapPingPanel.Available(view) ||
            !args.TryGetValue("op",out var op))return (error,null);
        var p=new Dictionary<string,string>(StringComparer.Ordinal);
        string action;
        switch(op)
        {
            case "create":
                if (args.Keys.Any(k=>k is not ("op" or "x" or "y" or "content" or "targetFilter" or "expectedOwner")) ||
                    !MapNumber(args.GetValueOrDefault("x"),out int x) || x>=view.Meta.WorldWidth ||
                    !MapNumber(args.GetValueOrDefault("y"),out int y) || y>=view.Meta.WorldHeight ||
                    (long)y*view.Meta.WorldWidth+x>int.MaxValue)return (error,null);
                action="create_map_ping";
                p.Add("tileIndex",(y*view.Meta.WorldWidth+x).ToString(CultureInfo.InvariantCulture));
                foreach(string key in new[]{"content","targetFilter","expectedOwner"})
                    if(args.TryGetValue(key,out var value))p.Add(key,value);
                break;
            case "withdraw":
            case "acknowledge":
                if (args.Count!=2 || !args.TryGetValue("reference",out var selected))return (error,null);
                action=op=="withdraw" ? "destroy_map_ping" : "acknowledge_map_ping";
                p.Add("reference",selected);
                break;
            default:return (error,null);
        }
        var cmd=new GameActionCommandDto{ActionId=callId,ActionType=action,Parameters=p};
        var failed=CheckMapPing(cmd,view);
        return failed==null ? (null,cmd) : (failed,null);
    }

    internal static string? CheckMapPing(GameActionCommandDto cmd,EmpireCompleteHumanView view)
    {
        const string error=PinChoice+MapPingPanel.Selector;
        if (!MapPingPanel.Available(view) || !IsMapPing(cmd.ActionType) || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            cmd.Parameters is not {} p)return error;
        var board=view.Map.MapPings;
        if (cmd.ActionType!="create_map_ping")
        {
            if (p.Count!=1 || !p.TryGetValue("reference",out var token) || !PlayerPingScope.Opaque(token))return error;
            var pin=board.Items.SingleOrDefault(i=>i.Reference==token);
            return pin!=null && (pin.SourceEmpireIndex==board.ViewerEmpireIndex)==(cmd.ActionType=="destroy_map_ping")
                ? null : error;
        }
        if (p.Keys.Any(k=>k is not ("tileIndex" or "content" or "targetFilter" or "expectedOwner")) ||
            !MapNumber(p.GetValueOrDefault("tileIndex"),out int tile) || !PlayerPingScope.Explored(view,tile) ||
            !p.TryGetValue("content",out var content) || !board.Contents.Contains(content) ||
            !p.TryGetValue("targetFilter",out var target) || !board.TargetFilters.Contains(target) ||
            target is not ("AllMajorEmpires" or "Allies" or "TileOwner"))return error;
        if (target=="Allies" && view.Diplomacy?.MajorRelations?.Any(r=>r!=null && r.OtherIsAlive==true &&
            string.Equals(r.DiplomaticState,"Alliance",StringComparison.OrdinalIgnoreCase))!=true)
            return "ERROR [NoAlliesForPing]: No living Alliance partner is available for an Allies map ping.";
        if (target=="TileOwner")
        {
            if (!MapNumber(p.GetValueOrDefault("expectedOwner"),out int owner) || !PlayerPingScope.Known(view,owner) ||
                FieldIdentity.Visible(view,tile) is not {} cell ||
                view.Map.ExploredTerritories?.Where(t=>t!=null && t.TerritoryIndex==cell.TerritoryIndex).Take(2).ToArray()
                    is not [var territory] || cell.TerritoryIndex<0 || territory.OwnerEmpireIndex!=owner)return error;
        }
        else if (p.ContainsKey("expectedOwner"))return error;
        var older=board.Items.SingleOrDefault(i=>i.SourceEmpireIndex==board.ViewerEmpireIndex && i.Content==content);
        // The in-game menu focuses an existing pin. Opening its creation
        // dialog again requires the player to withdraw that marker first.
        return older==null ? null :
            "ERROR [PingAlreadyActive] You already have a marker of this content. To move it, withdraw it explicitly and inspect your map before a new creation. No order sent. "+MapPingPanel.Selector;
    }

    internal static (OrderOutcomeKind Outcome,string Feedback) PingReceipt(int viewer,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        const string unverified="Map message outcome unverified. Inspect the current pins before retrying. "+MapPingPanel.Selector;
        var unknown=(OrderOutcomeKind.PendingOrUnverified,unverified);
        string? kind=cmd.ActionType switch {
            "create_map_ping"=>"OrderCreatePingAt",
            "destroy_map_ping"=>"OrderDestroyPing",
            "acknowledge_map_ping"=>"OrderAcknowledgePing",
            _=>null
        };
        if (kind==null || !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" ||
            ticket.PostOrderResponse!="Valid" || ticket.OrderType!=kind || ticket.ActionId!=cmd.ActionId ||
            ticket.ActionType!=cmd.ActionType || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.EmpireIndex!=viewer || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            CheckMapPing(cmd,before)!=null || !MapPingPanel.Available(after))return unknown;

        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            (!BoundNativeChange(cmd,ticket,kind,before,after) || !ConsistentNativeResult(ticket) ||
             before.Meta.SeatObservationSequence is not >0 ||
             after.Meta.SeatObservationSequence is not >0 ||
             after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
             before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
             ticket.ObservedDisband!=null || ticket.ObservedBuyout!=null || ticket.EngagementReceipt!=null ||
             ticket.ObservedLicenseChange!=null || ticket.ObservedAirReport!=null))return unknown;

        var p=cmd.Parameters;
        var rows=after.Map.MapPings.Items;
        if (cmd.ActionType=="acknowledge_map_ping")
        {
            string token=p["reference"];
            var selected=before.Map.MapPings.Items.Single(x=>x.Reference==token);
            if (ticket.ObservedPingAcknowledgement!=token || rows.Any(x=>x.Reference==token) ||
                selected.TileIndex is not int tileIndex || !PlayerPingScope.Explored(after,tileIndex) ||
                selected.SourceEmpireIndex is not int source || !PlayerPingScope.Known(after,source))return unknown;
            return (OrderOutcomeKind.Applied,"Your acknowledgement of the selected map message was verified.");
        }
        if(ticket.ObservedPingAcknowledgement!=null)return unknown;
        if(cmd.ActionType=="destroy_map_ping")
        {
            var old=before.Map.MapPings.Items.Single(x=>x.Reference==p["reference"]);
            // Temporary map redaction can hide a live pin. Absence only means
            // removal when the same seat can still observe the original tile.
            if (old.TileIndex is not int tileBefore || !PlayerPingScope.Explored(after,tileBefore) ||
                rows.Any(x=>x.Reference==old.Reference || x.SourceEmpireIndex==viewer && x.Content==old.Content))return unknown;
            return (OrderOutcomeKind.Applied,"The selected marker is no longer on your map.");
        }

        string content=p["content"];
        int tile=int.Parse(p["tileIndex"],CultureInfo.InvariantCulture);
        var now=rows.SingleOrDefault(x=>x.SourceEmpireIndex==viewer && x.Content==content);
        if (now==null || now.TileIndex!=tile ||
            before.Map.MapPings.Items.Any(x=>x.Reference==now.Reference))return unknown;
        return (OrderOutcomeKind.Applied,$"Your new {content} marker is present. Recipient delivery is unverified.");
    }
}
