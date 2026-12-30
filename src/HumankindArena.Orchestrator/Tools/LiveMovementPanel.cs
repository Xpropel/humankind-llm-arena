using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveMovementPanel
{
    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view,int seat,int turn,
        string selector,string? page,Func<MovementSelection,CancellationToken,Task<MovementRange?>>? inspect,CancellationToken ct,
        bool replyOnly=false)
    {
        const string key="military";
        ToolProcessOutcome Reject(string detail,string code="MovementRangeUnavailable")=>
            new(false,$"ERROR [{code}] {detail}",new(),view,code,key);
        string[] parts=selector.Split(':',StringSplitOptions.TrimEntries);
        if (parts.Length!=3 || !parts[0].Equals("range",StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out var horizon) || horizon<=0 ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0)
            return Reject("Use range:<armyId>:<turns> with a positive turn horizon.","InvalidRangeSelector");
        if (view.Meta.EmpireIndex!=seat || seat<0 || view.Meta.Turn!=turn)
            return Reject("This observation does not match the current seat and turn. Refresh the military panel.");
        if (inspect==null)return Reject("The live movement reader is unavailable. No request sent.");
        var selected=MovementSearch.TrySelect(view,id,horizon,out var problem);
        if (selected==null)return Reject(Explain(problem)+" No request sent.");
        ct.ThrowIfCancellationRequested();
        var result=await inspect(selected,ct);
        if (result?.RequestStatus=="DispatchUnavailable" && result.Safe(view,selected) &&
            result.PathResultStatus==null && result.VisibleStops.Count==0)
        {
            // A busy synchronization window can prevent dispatch. Recheck the
            // same selection once. A completed path verdict is final.
            await Task.Delay(120,ct);
            result=await inspect(selected,ct);
        }
        ct.ThrowIfCancellationRequested();
        if (result==null)return Reject("No matching range reply. Refresh your own formation before querying again.");
        if (!result.Safe(view,selected))return Reject("The range observation was stale, inconsistent or out of scope. No destinations confirmed.");
        string label=$"armyId={id}, maxTurns={horizon}";
        if (result.RequestStatus is not (null or "Completed"))
        {
            string code=result.RequestStatus switch
            {
                "Timeout" or "DispatchUnavailable" or "Stale" or "Incomplete" or "RequestFailed" => result.RequestStatus,
                _ => "Unavailable"
            };
            return Reject($"Range request {code} for {label}. "+Explain(result.ObservationIssue,result.RequestStatus));
        }
        if (result.PathResultStatus==null)return Reject($"No engine range status for {label}. No destinations confirmed.");
        if (result.PathResultStatus!="Success" && result.NoReachableTiles!=true)
            return Reject($"Range for {label} returned {result.PathResultStatus}. No destinations confirmed."+
                (result.PathResultStatus=="BadContext" ? " The engine did not obtain a usable movement context." : ""),"PathUnavailable");
        int width=view.Meta.WorldWidth;
        string At(int t)=>$"({t%width},{t/width})";
        var sb=new StringBuilder();
        sb.AppendLine($"## Visible movement range · {horizon} turn(s) · armyId={id} at {At(selected.Origin)}");
        sb.AppendLine($"Native range status {result.PathResultStatus}. The current turn counts as turn 1.");
        sb.AppendLine($"Army and battle controls F{view.Meta.SandboxFrame}. Range result F{result.SandboxFrame}."+
            (view.Meta.SandboxFrame==result.SandboxFrame?"":replyOnly
                ? " Different frames." : " Check current controls before joining."));
        if (result.NoReachableTiles==true)
            sb.AppendLine("The completed search returned zero reachable tiles inside the visible area.");
        else if (result.VisibleStops.Count==0)
            sb.AppendLine("No visible movement destinations remain in this result.");
        else
            sb.AppendLine("Search limited to live sight. Use map_route with the same maxTurns for a listed candidate.");
        string reinforcement=ReinforcementReadout.ForRange(view,selected,result,replyOnly);
        if (reinforcement.Length>0)sb.AppendLine(reinforcement);
        sb.AppendLine($"Listed candidates {result.VisibleStops.Count}.");
        var ownArmy = FieldOperationRules.Army(view, id);
        bool canLostAtSea = ownArmy?.CanLostAtSea == true;
        var liveHexByTile = new Dictionary<int, HexTileCompleteState>();
        if (view.Map?.ExploredHexTiles != null)
        {
            foreach (var h in view.Map.ExploredHexTiles)
                if (h != null && string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal))
                    liveHexByTile[h.TileIndex] = h;
        }
        int shallowCount = 0, deepCount = 0, otherWaterCount = 0;
        string TagStop(int t)
        {
            if (!liveHexByTile.TryGetValue(t, out var hex)) return At(t);
            bool isDeep = string.Equals(hex.MovementType, "DeepWater", StringComparison.OrdinalIgnoreCase) ||
                          (hex.TerrainType?.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ?? false);
            if (isDeep)
            {
                deepCount++;
                return canLostAtSea ? $"{At(t)}[DeepWater:AtHighSea/LostAtSea]" : $"{At(t)}[DeepWater]";
            }
            bool isShallow = hex.IsWater && (string.Equals(hex.MovementType, "ShallowWater", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(hex.TerrainType, "TerrainType_CoastalWater", StringComparison.OrdinalIgnoreCase));
            if (isShallow)
            {
                shallowCount++;
                return $"{At(t)}[ShallowWater:Safe]";
            }
            if (hex.IsWater)
            {
                otherWaterCount++;
                return $"{At(t)}[Water]";
            }
            return At(t);
        }
        var rowLines = result.VisibleStops.Order().GroupBy(t => t / width)
            .Select(row => $"- y={row.Key} · " + string.Join(" ", row.Select(TagStop))).ToList();
        if (shallowCount > 0 || deepCount > 0 || otherWaterCount > 0)
        {
            string otherPart = otherWaterCount > 0 ? $", OtherWater={otherWaterCount}" : string.Empty;
            if (canLostAtSea)
            {
                var riskNotes = new List<string>(2);
                if (ownArmy?.TurnsBeforeDyingInDeepWater is int turnsLeft && turnsLeft > 0 && turnsLeft < int.MaxValue)
                    riskNotes.Add($"current DeepWaterTurnsLeft={turnsLeft}");
                if (ownArmy?.LostAtSeaDamageRatio is float dmg && float.IsFinite(dmg) && dmg>=0)
                    riskNotes.Add(dmg>0f ? $"current army attrition={(dmg*100d).ToString("0.##",CultureInfo.InvariantCulture)}%/t" :
                        "current army LostAtSeaDamageRatio=0, crossing risk still applies");
                string riskSuffix = riskNotes.Count > 0 ? $" ({string.Join(", ", riskNotes)}; post-move countdown is engine-evaluated)" : string.Empty;
                sb.AppendLine($"Water safety: ShallowWater (Safe)={shallowCount}, DeepWater (AtHighSea / LostAtSea risk)={deepCount}{otherPart}{riskSuffix}.");
                if(deepCount>0 && OwnSeaReadout.Describe(view,ownArmy,true) is {Length:>0} sea)sb.AppendLine(sea);
            }
            else
            {
                sb.AppendLine($"Water safety: ShallowWater (Safe)={shallowCount}, DeepWater={deepCount}{otherPart} (CanLostAtSea=False).");
            }
        }
        foreach (string line in rowLines) sb.AppendLine(line);
        if (!PanelPages.ReadSelection(sb.ToString().TrimEnd(),page,out string output,false))
            return new(false,output+" In range:<armyId>:<turns>, the final number is the movement horizon. "+
                "Only advance when the result lists a next page.",new(),view,"InvalidPage",key);
        return new(true,output,new(),view,TargetKey:key){Range=RangeReading.Capture(view,selected,result)};
    }

    private static string Explain(string? issue,string? status=null)=>issue switch
    {
        "SnapshotUnavailable"=>"Required map or army observations are incomplete. Refresh the military panel.",
        "FormationUnavailable"=>"Select an army shown in your current own roster.",
        "FormationChanged"=>"The formation or its movement state changed. Refresh its position and roster.",
        "RosterUnavailable"=>"The current unit roster could not be verified. Refresh the formation.",
        "OriginUnavailable"=>"The current army position could not be verified in live sight.",
        "ContextUnavailable"=>"The player's movement context could not be verified.",
        "SightChanged" when status=="Stale"=>"The visible area changed or could not be rechecked. Reachability is unknown. "+
            "Refresh before retrying. For one visible endpoint, check map_route with the same maxTurns.",
        _=>"No range was verified. Refresh the formation or inspect a visible endpoint with map_route."
    };
}
