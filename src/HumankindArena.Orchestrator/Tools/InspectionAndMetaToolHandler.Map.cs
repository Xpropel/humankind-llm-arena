using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    private static async Task<ToolProcessOutcome> ReadArmyCursorAsync(ToolSessionContext ctx,
        EmpireCompleteHumanView view,Dictionary<string,string> args,
        List<(GameActionCommandDto Cmd,GameActionResultDto Res)> audited,CancellationToken ct)
    {
        if (view.Meta.EmpireIndex!=ctx.EmpireIndex || view.Meta.Turn!=ctx.Turn)
            return new(false,"ERROR [CursorSelection] Refresh your current turn. No request sent.",audited,view,"CursorSelection");
        var error=ArmyCursorCommands.Read(args,view,false,out var q);
        if(error!=null || q==null || ctx.EmpireIndex!=q.Source.Viewer || ctx.Turn!=q.Source.Turn)
            return new ToolProcessOutcome(false,error??"ERROR [CursorSelection] Refresh your formation.",audited,view,"CursorSelection");
        var moveObservation=view.Meta.SeatObservationSequence;
        var moveCaptured=view.Meta.CapturedAtUtc;
        bool territory=q.Cursor=="StealTerritory";
        var steal=territory ? PreviewReadAdvice.StealInput(ctx,view,q) : null;
        string? rosterReview=null;
        var answer=await ctx.Bridge.TryArmyCursorAsync(q,view,ct,issue=>rosterReview=issue);
        string? line=ArmyCursorCommands.Describe(view,q,answer);
        if(line!=null)
        {
            if(territory && answer!=null && rosterReview==null && !ct.IsCancellationRequested)
                line+=PreviewReadAdvice.StealHint(steal,ctx,view,q,args,answer);
            return new(true,SanitizeWithWarning(line),audited,view,TargetKey:$"{q.Source.Formation}:{q.Cursor}:{q.Target}");
        }
        bool current=ctx.Bridge.IsCurrentCursorScope(q) && view.Meta?.EmpireIndex==ctx.EmpireIndex && view.Meta.Turn==ctx.Turn;
        string hint=territory
            ? (current && answer==null && rosterReview==null && !ct.IsCancellationRequested
                ? PreviewReadAdvice.StealHint(steal,ctx,view,q,args) : "")
            : ArmyCursorFailureHint(view,q,current,moveObservation,moveCaptured,rosterReview);
        return new(false,"ERROR [CursorUnavailable] No verified player cursor result in current sight. No order sent."+hint,
            audited,view,"CursorUnavailable");
    }

    // Text transport budget only. Apply to the sanitized player result, never to
    // the selected territories, pins, radius, world dimensions or map inputs.
    internal const int MapPageCharacters = 4096;

    internal static ToolProcessOutcome ReadMapPage(EmpireCompleteHumanView view, int viewer, int turn,
        ToolSpec spec, Dictionary<string, string> args)
    {
        ToolProcessOutcome Reject(string code, string reason) =>
            new(false, $"ERROR [{code}]: {reason}", new(), view, code);
        if (viewer < 0 || view.Meta.EmpireIndex != viewer || turn != view.Meta.Turn ||
            view.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null ||
            view.Map.ExploredTerritories == null || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
            view.UnavailableSections?.Any(s => s is "Map.ViewerIdentity" or "Domain8.Map" or "Domain1.Meta") == true)
            return Reject("MapUnavailable", "Refresh the current player's map before inspecting a selection.");

        string code = spec.Name switch
        {
            "map_hex" => "InvalidHexQuery",
            "map_atlas" => "InvalidAtlasQuery",
            _ => "InvalidPinsQuery"
        };
        try
        {
            var p = StrictInput.Parameters(args);
            if (p.Keys.Any(k => !spec.ParameterNames.Contains(k, StringComparer.OrdinalIgnoreCase)))
                return Reject(code, "Unexpected map parameter. Check the selected tool and filters.");
            // Only this read-only selector accepts the exact label shown on the player's map.
            // Work on the validated copy, preserving signed tool arguments and all visibility checks.
            if (spec.Name=="map_hex" && p.TryGetValue("territoryId",out string? territory) &&
                territory.StartsWith("Terr#",StringComparison.Ordinal))
            {
                string digits=territory[5..];
                if(!int.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out int idValue) ||
                    idValue.ToString(CultureInfo.InvariantCulture)!=digits)
                    return Reject(code,"Use an explored territory number or its exact Terr# label. Omit radius.");
                p["territoryId"]=digits;
            }
            string? page = p.GetValueOrDefault("page");
            if (page != null && (!int.TryParse(page.Trim(), NumberStyles.None, CultureInfo.InvariantCulture,
                out int pageNumber) || pageNumber < 1))
                return Reject("InvalidPage", "Use a positive integer, starting at page=1.");

            int? Integer(string key) => p.ContainsKey(key) ? StrictInput.NonNegative(p, key) : null;
            ulong? army = p.TryGetValue("armyId", out string? id) ? StrictInput.Guid(id, "armyId") : null;
            string raw = spec.Name switch
            {
                "map_hex" => LiveMapDatabase.ExecuteMapHex(view, Integer("x"), Integer("y"),
                    army, Integer("territoryId"), Integer("radius")),
                "map_atlas" => LiveMapDatabase.ExecuteMapAtlas(view, p.GetValueOrDefault("scope"), Integer("empireId")),
                "map_pins" => LiveMapDatabase.ExecuteMapPins(view, p.GetValueOrDefault("type"), army,
                    Integer("limit"), Integer("offset"), p.GetValueOrDefault("terrainClass"), Integer("territoryId")),
                _ => throw new PlayerInputError("Unsupported map selection.")
            };
            string safe = SanitizeWithWarning(raw);
            if (safe.StartsWith("ERROR:", StringComparison.Ordinal))
                return Reject(code, safe.Substring("ERROR:".Length).Trim());
            if (spec.Name=="map_hex" && army==null && !p.ContainsKey("territoryId"))
                safe=MapOrderNotes.RememberedCenter(safe,view,Integer("x"),Integer("y"),MapPageCharacters);
            string label = $"Map E{viewer} T{turn} frame {view.Meta.SandboxFrame}";
            if (!PanelPages.TryRead(safe, page ?? "1", out string result, MapPageCharacters, label))
                return new(false, result, new(), view, "InvalidPage");
            string target = spec.Name switch
            {
                "map_atlas" => p.GetValueOrDefault("scope") ?? "all",
                "map_pins" => p.GetValueOrDefault("type") ?? "all",
                _ => ""
            };
            return new(true, result, new(), view, TargetKey: target);
        }
        catch (PlayerInputError error)
        {
            return Reject(code, error.Message);
        }
    }
}
