using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A second view must not contradict the seat-local clock. Older records may
    // lack both copies of a field. Their missing stamps cannot prove freshness.
    private static bool EventStampConflict(TurnMetaAndVictoryState a,TurnMetaAndVictoryState b)
    {
        if (!HumankindArena.PlayerScope.NarrativeScope.Current(a))return false;
        if (!a.IsAlive || !b.IsAlive || a.EmpireGuid!=b.EmpireGuid ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires)return true;
        if (a.SeatObservationSequence.HasValue || b.SeatObservationSequence.HasValue)
            return a.EmpireGuid==0 || a.SeatObservationSequence is not >0 ||
                b.SeatObservationSequence is not >0 || b.SeatObservationSequence<=a.SeatObservationSequence ||
                a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc;
        return (a.CapturedAtUtc!=default || b.CapturedAtUtc!=default) &&
               (a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc);
    }

    // Report the original rejection unchanged. Any later choices are a separate
    // player observation, never a fallback order or a reason to mark one applied.
    internal static string DecisionReadback(string tool,EmpireCompleteHumanView before,
        EmpireCompleteHumanView? next=null,bool failed=false)
    {
        if (tool is not ("resolve_event" or "advance_era" or "culture_transition") ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19))return "";
        bool events=tool=="resolve_event";
        string panel=events?"events":"cultures";
        string inspect=$" Review view_panel(tab=\"{panel}\") before another choice.";
        if (failed || next!=null && (!PlayerViewBoundary.SameFrameScope(before,next) ||
            next.Meta.BridgeVersion!=before.Meta.BridgeVersion || next.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            events && EventStampConflict(before.Meta,next.Meta) || next.UnavailableSections.Count!=0))return " No reliable new decision frame."+inspect;
        var view=next??before;
        string stamp=$" {(next==null?"Last observed":"Later")} player frame {view.Meta.SandboxFrame}. ";
        if (!events)
            return stamp+(ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view)
                ? LiveSocietyReadout.CultureActions(view)+inspect : inspect.TrimStart());
        var enabled=MandatoryDecisionService.EvaluateAll(view)
            .Where(x=>x.Category is "NarrativeEvent" or "CulturalOsmosis")
            .Select(x=>(Item:x,Choices:PlayerEventReadings.Enabled(view,x)))
            .Where(x=>!string.IsNullOrEmpty(x.Choices))
            .Select(x=>$"{(x.Item.IsHardEngineLock?"Required":"Optional")} eventId=\"{x.Item.ReferenceId}\" choices={x.Choices}.");
        string list=string.Join(" ",enabled);
        return stamp+(list.Length>0 ? list : "No enabled response verified.")+inspect;
    }

    private static (string? Error,GameActionCommandDto? Cmd) TranslatePlayerEvent(string call,string id,string choice,
        EmpireCompleteHumanView v)
    {
        if (id.StartsWith("osmosis:",StringComparison.OrdinalIgnoreCase))
        {
            if (v.CultureAndCivics.ActiveOsmosisEvents==null)
                return ("ERROR [EventListIncomplete]: Refresh your events. No option submitted.",null);
            bool scoped=ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19);
            var options=v.CultureAndCivics.ActiveOsmosisEvents.Where(x=>x.PlayerEventId==id).Take(2).ToArray();
            if (options.Length!=1 || !ActionAvailabilityEvaluator.IsActionableOsmosis(options[0],v.Meta.EmpireIndex,true) ||
                scoped && (!PlayerEventIdentity.Scoped(v) || PlayerEventReadings.Osmosis(v)!=true))
                return ("ERROR [StaleEvent]: Copy a current incoming osmosis eventId from your choices. No option was submitted.",null);
            var offer=options[0];
            string action=choice.ToLowerInvariant();
            if (action is not ("purchase" or "discard"))
                return ("ERROR [InvalidEventChoice]: Explicitly select purchase or discard.",null);
            // CulturalOsmosisEventInfo.Type: only {3=TechnologyForSale, 5=CivicsShakedown} are actionable;
            // passive 2=ScientificOsmosis cannot be purchased or discarded.
            if (offer.OsmosisType is not ("TechnologyForSale" or "CivicsShakedown"))
                return ($"ERROR [EventChoiceUnavailable]: {offer.OsmosisType ?? "unknown"} is not an actionable TechnologyForSale or CivicsShakedown offer.",null);
            string flags=action=="purchase"?offer.AcceptFailureFlags:offer.DiscardFailureFlags;
            if (PlayerEventReadings.Button(offer,action=="purchase")!=true)
                return ($"ERROR [EventChoiceUnavailable]: {action} is unavailable or unverified ({flags}).",null);
            var cmd=new GameActionCommandDto{ActionId=call,ActionType="resolve_osmosis_event",Parameters=new(){
                ["playerEventId"]=offer.PlayerEventId,["decision"]=action}};
            if (!scoped && offer.PoolAllocationIndex is int oldIndex)
                cmd.Parameters["eventIndex"]=oldIndex.ToString(CultureInfo.InvariantCulture);
            return (null,cmd);
        }
        if (!ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out ulong guid) || guid==0 ||
            !int.TryParse(choice,NumberStyles.None,CultureInfo.InvariantCulture,out int index) || !PlayerEventReadings.NarrativeIndex(index))
            return ("ERROR [InvalidEventChoice]: Supply the pending eventId and numeric choice shown to your seat.",null);
        if (v.EventsAndNotifications.PendingNarrativeEvents==null)
            return ("ERROR [EventListIncomplete]: Refresh your events. No option submitted.",null);
        var events=v.EventsAndNotifications.PendingNarrativeEvents.Where(x=>x.EventGuid==guid).Take(2).ToArray();
        if (events.Length!=1)return ("ERROR [StaleEvent]: No matching pending choice for this seat. Recheck your current events.",null);
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19)
            ? !PlayerEventReadings.CanNarrative(v,guid,index)
            : events[0].Choices?.Count(x=>x.IsAvailable && x.ChoiceIndex==index)!=1)
            return ("ERROR [EventChoiceUnavailable]: Choose one of the enabled options on this event.",null);
        return (null,new GameActionCommandDto{ActionId=call,ActionType="choose_narrative_event",Parameters=new(){
            ["eventGuid"]=guid.ToString(CultureInfo.InvariantCulture),["choiceIndex"]=index.ToString(CultureInfo.InvariantCulture)}});
    }

    private static bool EventCleared(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if (!ticket.Succeeded || after.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            before.UnavailableSections.Count!=0 || after.UnavailableSections.Count!=0)return false;
        var p=cmd.Parameters;
        if (cmd.ActionType=="choose_narrative_event")
        {
            if (EventStampConflict(before.Meta,after.Meta) ||
                HumankindArena.PlayerScope.NarrativeScope.Current(before.Meta) &&
                (ticket.PostOrderResponseValue is not (null or 1) ||
                 before.Meta.SeatObservationSequence.HasValue && ticket.PostOrderResponseValue!=1))return false;
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) &&
                (!BoundNativeChange(cmd,ticket,"OrderMakeNarrativeEventChoice",before,after) || p.Count!=2 ||
                 !ulong.TryParse(p.GetValueOrDefault("eventGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var expected) ||
                 !int.TryParse(p.GetValueOrDefault("choiceIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int selected) ||
                 !PlayerEventReadings.CanNarrative(before,expected,selected)))return false;
            return PlayerEventReadings.Narrative(before)==true && PlayerEventReadings.Narrative(after)==true &&
                ticket.OrderType=="OrderMakeNarrativeEventChoice" &&
                ulong.TryParse(p.GetValueOrDefault("eventGuid"),out var guid) && guid!=0 &&
                int.TryParse(p.GetValueOrDefault("choiceIndex"),out int index) &&
                before.EventsAndNotifications.PendingNarrativeEvents.Count(x=>x.EventGuid==guid &&
                    x.Choices.Any(c=>c.ChoiceIndex==index && c.IsAvailable))==1 &&
                after.EventsAndNotifications.PendingNarrativeEvents.All(x=>x.EventGuid!=guid);
        }
        string order=p.GetValueOrDefault("decision") switch
        {
            "purchase"=>"OrderPurchaseCulturalOsmosisEvent",
            "discard"=>"OrderDiscardCulturalOsmosisEvent",
            _=>""
        };
        string? id=p.GetValueOrDefault("playerEventId");
        if (PlayerEventReadings.Osmosis(before)!=true || PlayerEventReadings.Osmosis(after)!=true ||
            order.Length==0 || order!=ticket.OrderType || string.IsNullOrWhiteSpace(id) ||
            !PlayerViewBoundary.SameFrameScope(before,after) ||
            after.CultureAndCivics.ActiveOsmosisEvents.Any(x=>x.PlayerEventId==id))return false;
        var rows=before.CultureAndCivics.ActiveOsmosisEvents.Where(x=>x.PlayerEventId==id).Take(2).ToArray();
        if (rows.Length!=1 || !ActionAvailabilityEvaluator.IsActionableOsmosis(rows[0],before.Meta.EmpireIndex,true))return false;
        var item=rows[0];
        if (item.OsmosisType is not ("TechnologyForSale" or "CivicsShakedown"))return false;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19))
            return int.TryParse(p.GetValueOrDefault("eventIndex"),out int slot) && slot>=0 && item.PoolAllocationIndex==slot;
        if (!BoundNativeChange(cmd,ticket,order,before,after) || p.Count!=2 || !PlayerEventIdentity.Scoped(after) ||
            !PlayerEventReadings.CanOsmosis(before,item,p["decision"]=="purchase"))return false;
        // A refreshed price or token alone is not evidence of a consumed offer.
        int Equivalent(EmpireCompleteHumanView v)=>v.CultureAndCivics.ActiveOsmosisEvents.Count(x=>
            x.Receiver==item.Receiver && x.IsChoice==true && x.SettlementGuid==item.SettlementGuid &&
            x.OsmosisType==item.OsmosisType && x.ItemName==item.ItemName && x.CivicChoiceName==item.CivicChoiceName);
        return Equivalent(before)==Equivalent(after)+1;
    }
}
