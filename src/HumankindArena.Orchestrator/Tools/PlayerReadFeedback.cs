using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

// Session-local accounting only. No result is cached, dropped or copied to
// another player. A changed argument always has a distinct key.
internal sealed class PlayerReadFeedback
{
    private readonly Dictionary<(string Tool,string Digest),int> _streaks=new();

    // Compare only the data actually displayed by the player panel. Requests still execute normally.
    private readonly Dictionary<(string Game,string Load,int Seat,int Turn,string Query),(string Digest,int Round,int Frame)> _panels=new();

    internal string Recheck(LlmToolCall call,bool success,string text,int round,int seat,int turn,
        EmpireCompleteHumanView? input,EmpireCompleteHumanView? returned)
    {
        if(call.Name!="view_panel" || !ReferenceEquals(input,returned) || input?.Meta is not {} m ||
            seat<0 || turn<1 || round<1 || seat!=m.EmpireIndex || turn!=m.Turn || m.SandboxFrame<0 ||
            input.UnavailableSections is not {Count:0} || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var p) ||
            p.GetValueOrDefault("tab") is not ("empire" or "territories" or "cities" or "cultures" or "events" or "military" or
                "trade" or "diplomacy" or "technology" or "religion" or "civics" or "wonders" or "notifications"))return "";
        string key=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            p.OrderBy(x=>x.Key,StringComparer.Ordinal))));
        var id=(m.GameId,m.LoadId,seat,turn,key);
        if(!success || string.IsNullOrWhiteSpace(text)){_panels.Remove(id);return "";}
        string digest=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        bool same=_panels.TryGetValue(id,out var previous) && previous.Digest==digest &&
            previous.Round<round && previous.Frame<=m.SandboxFrame;
        _panels[id]=(digest,round,m.SandboxFrame);
        return same?$"\n[Rechecked. Same displayed values as response {previous.Round}, F{previous.Frame}.]":"";
    }

    // The old reply crossed the turn boundary before this panel ran. Keep
    // its original local failure receipt, but do not count it as an attempted read.
    internal string ObserveCommitted(LlmToolCall call,ToolProcessOutcome result,
        EmpireCompleteHumanView? input,bool expiredAfterReady,string? localBatchError=null)
    {
        // A rejected envelope records an error for each call before dispatch.
        // Keep those rows; neither increment nor reset a real read streak.
        if(ToolSessionContext.IsRejectedBatch(input,result,expiredAfterReady,localBatchError))return "";
        if(expiredAfterReady && input==null && call.Name=="view_panel" &&
           result is {Succeeded:false,ErrorCode:"TurnAdvancedBeforeDispatch",
               Feedback:ToolSessionContext.OldTurn,AuditedActions.Count:0})return "";
        return Observe(call,result.Succeeded);
    }

    internal string Observe(LlmToolCall call,bool success)
    {
        if(!EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(call.Name))return "";
        string key;
        try
        {
            using var json=JsonDocument.Parse(call.ArgumentsJson);
            if(json.RootElement.ValueKind!=JsonValueKind.Object)return "";
            var args=json.RootElement.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal)
                .Select(p=>new {p.Name,p.Value});
            key=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(args)));
        }
        catch(JsonException){return "";}
        var id=(call.Name,key);
        if(success){_streaks.Remove(id);return "";}
        int count=_streaks.GetValueOrDefault(id)+1;
        _streaks[id]=count;
        return count<2?"":$"\nThis exact read has failed {count} times in this player session. "+
            "Check the named input or refresh the relevant panel before repeating it. No order was sent by this read.";
    }

    // Coordinates are taken only from visible, explicitly linked player-map
    // edges. These are map neighbours, not a computed or recommended route.
    internal static string Approach(EmpireCompleteHumanView v,BattlePreviewRequestDto q)
    {
        if(q.Approach==null || v.Meta?.EmpireIndex is not >=0 || v.Map?.HexTilesIncluded!=true ||
            q.ExpectedGameId!=v.Meta.GameId || q.ExpectedLoadId!=v.Meta.LoadId || q.ExpectedTurn!=v.Meta.Turn ||
            string.IsNullOrEmpty(q.ExpectedGameId) || string.IsNullOrEmpty(q.ExpectedLoadId) ||
            v.UnavailableSections?.Count!=0 || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0 ||
            FieldIdentity.Army(v,q.ArmyGuid) is not {} army)return "";
        if((q.TargetTileIndex>=0?1:0)+(q.TargetDistrictGuid!=0?1:0)+(q.TargetArmyGuid!=0?1:0)!=1 ||
            q.TargetGuid!=0 || q.TargetSettlementGuid!=0)return "";
        var targets=v.Map.ExploredHexTiles.Where(t=>t.VisibilityState=="LiveVisible" &&
            (q.TargetTileIndex>=0 ? t.TileIndex==q.TargetTileIndex :
             q.TargetDistrictGuid!=0 ? t.VisibleDistrictGuid==q.TargetDistrictGuid :
             t.VisibleArmyGuid==q.TargetArmyGuid && FieldIdentity.VisibleForeignArmy(v,t.TileIndex)?.ArmyGuid==q.TargetArmyGuid))
            .Take(2).ToArray();
        if(targets.Length!=1 || targets[0].Neighbors==null || FieldIdentity.Visible(v,targets[0].TileIndex)!=targets[0])return "";
        var target=targets[0];
        string location=$"Data in your frame {v.Meta.SandboxFrame}. Target at ({target.Column},{target.Row}).";
        if(army.OwnCondition?.IsLockedByBattle==true)location+=" Your selected army reports IsLockedByBattle=true.";
        if(q.Approach.ForcedPenultimateTile is not int via)return "\n"+location;
        var linked=new SortedDictionary<int,string>();
        foreach(var edge in target.Neighbors)
        {
            if(edge==null || edge.TileIndex==target.TileIndex || FieldIdentity.Visible(v,edge.TileIndex) is not {} h ||
                h.Column!=edge.Column || h.Row!=edge.Row)continue;
            linked[h.TileIndex]=$"{h.TileIndex} ({h.Column},{h.Row})";
        }
        if(linked.Count>0)location+=" Visible adjacent tile indexes: "+string.Join(", ",linked.Values)+". These are not verified routes.";
        if(!linked.ContainsKey(via))
            location+=$" The requested penultimate tile {via} is not among the observed neighbours.";
        return "\n"+location+" forcedPenultimateTile selects a specific final approach. Leave it out to ask for a player path without that constraint.";
    }
}
