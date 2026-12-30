using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // A read can be productive while a different empire is playing a battle.
    // A city catalog page, route, manual, diplomacy response or unit selector
    // must not be held for the opponent's inactivity interval.
    private static bool PassiveStatusRead(LlmToolCall? call,out ulong battle)
    {
        battle=0;
        if(call==null)return false;
        string name=call.Name?.Trim()??"";
        if(name.Equals("save_notes",StringComparison.OrdinalIgnoreCase) ||
            name.Equals("send_feedback",StringComparison.OrdinalIgnoreCase))return true;
        if(!name.Equals("view_panel",StringComparison.OrdinalIgnoreCase) ||
            !TurnToolCatalog.TryParseArguments(name,call.ArgumentsJson,out var args))return false;
        // Retain the unqualified refresh used by older hosts. A rejected
        // tool batch is excluded by RoundWasPassiveWait before reaching here.
        if(args.Count==0)return true;
        if(!string.Equals(args.GetValueOrDefault("tab"),"military",StringComparison.OrdinalIgnoreCase) ||
            args.Keys.Any(k=>k is not ("tab" or "targetId" or "page")) ||
            (args.TryGetValue("page",out var page) && page!="1") ||
            !args.TryGetValue("targetId",out var key) || !key.StartsWith("battle:",StringComparison.OrdinalIgnoreCase))return false;
        return ulong.TryParse(key.AsSpan(7),NumberStyles.None,CultureInfo.InvariantCulture,out battle) && battle!=0;
    }

    internal static bool OnlyWaitingBattles(LlmStreamCallResult response,EmpireCompleteHumanView view,int seat)
    {
        if(response.ToolCalls==null || response.ToolCalls.Count==0)return true;
        if(view.Meta.EmpireIndex!=seat)return false;
        foreach(var tc in response.ToolCalls){
            if(!PassiveStatusRead(tc,out var id))return false;
            if(id==0)continue;
            var active=view.Military?.ActiveBattles;
            if(active==null || active.Where(x=>x!=null && x.BattleGuid==id).Take(2).ToArray() is not [var b] ||
                b.IsFinished || b.ViewerTurn is not {RequireManualBattles:true,PlayerControlEnabled:true,ForceAIControl:false} ||
                !TacticalGuard.Participant(b,seat) || TacticalRules.IsOurPhase(b,seat) ||
                !IsPassiveOpponentBattleWait(b,seat))return false;
        }
        return true;
    }
}
