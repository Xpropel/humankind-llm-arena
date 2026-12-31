using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class PlayerEventReadings
{
    public static bool? Narrative(EmpireCompleteHumanView v)
    {
        var e=v.EventsAndNotifications;
        if(e?.PendingNarrativeEvents==null || !NarrativeScope.Scoped(v) || v.UnavailableSections.Contains("Domain12.EventsAndNotifications") ||
            e.HasPendingNarrativeChoice==true && e.PendingNarrativeEvents.Count==0)return false;
        return e.NarrativeListComplete;
    }

    // NarrativeEventInfo.GetFailureFlags reads the native UInt16 masks. The UI can
    // omit discarded choices, so valid native indices need not be consecutive.
    public static bool NarrativeIndex(int index) => index>=0 && index<sizeof(ushort)*8;
    public static bool CanNarrative(EmpireCompleteHumanView v,ulong guid,int? choice=null)
    {
        var rows=v.EventsAndNotifications?.PendingNarrativeEvents;
        if (guid==0 || rows==null || !NarrativeScope.Scoped(v) || v.UnavailableSections.Contains("Domain12.EventsAndNotifications"))return false;
        var matching=rows.Where(x=>x.EventGuid==guid).Take(2).ToArray();
        if (matching.Length!=1 || matching[0].Choices is not { Count: >0 } options)return false;
        return options.Any(c=>c.IsAvailable && c.FailureFlags=="None" && NarrativeIndex(c.ChoiceIndex) &&
            (!choice.HasValue || choice==c.ChoiceIndex) && options.Count(y=>y.ChoiceIndex==c.ChoiceIndex)==1);
    }

    // IsAChoice covers a time-limited technology offer as well as the civic
    // intervention. Only the latter is collected by MandatoryCivicsShakedown.
    public static bool MandatoryOsmosis(EmpireCompleteHumanView v,CulturalOsmosisDto row) =>
        !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) || row.OsmosisType=="CivicsShakedown";

    public static bool CanOsmosis(EmpireCompleteHumanView v,CulturalOsmosisDto row,bool? purchase=null)
    {
        if (!ActionAvailabilityEvaluator.IsActionableOsmosis(row,v.Meta.EmpireIndex,true) ||
            !PlayerEventIdentity.Scoped(v) || Osmosis(v)!=true ||
            !v.CultureAndCivics.ActiveOsmosisEvents.Contains(row))return false;
        return purchase is bool button ? Button(row,button)==true : Button(row,true)==true || Button(row,false)==true;
    }

    // Wake again only when the same prompt admits a different set of responses.
    // A tick, an explanation/localization change or a resource total alone is not a new choice.
    public static string? Enabled(EmpireCompleteHumanView v,MandatoryDecisionItem item)
    {
        if (item.Category=="CultureConfirmation")
        {
            var c=v.EraAndCulture.NextFactionChoice;
            return string.Join(",",new[]{c?.CanConfirm==true?"confirm":"",c?.CanCancel==true?"cancel":""}
                .Where(x=>x.Length>0));
        }
        if (item.Category=="CulturalOsmosis")
        {
            var row=v.CultureAndCivics.ActiveOsmosisEvents?.FirstOrDefault(x=>x.PlayerEventId==item.ReferenceId);
            return row==null ? "" : string.Join(",",new[]{CanOsmosis(v,row,true)?"purchase":"",
                CanOsmosis(v,row,false)?"discard":""}.Where(x=>x.Length>0));
        }
        if (item.Category=="NarrativeEvent" && ulong.TryParse(item.ReferenceId,out ulong id))
        {
            var row=v.EventsAndNotifications.PendingNarrativeEvents?.FirstOrDefault(x=>x.EventGuid==id);
            return row?.Choices==null ? "" : string.Join(",",row.Choices.Where(x=>CanNarrative(v,id,x.ChoiceIndex))
                .Select(x=>x.ChoiceIndex).OrderBy(x=>x));
        }
        return null;
    }

    // Only older recordings use the raw masks as a proxy for these buttons.
    // CivicsShakedown deliberately initializes AcceptFailureFlags to Undefined.
    public static bool? Button(CulturalOsmosisDto os,bool purchase)
    {
        if (os.IsChoice==false)return false;
        var read=purchase ? os.PurchaseOrderValid : os.DiscardOrderValid;
        if (read.HasValue || os.Receiver.HasValue && !os.PoolAllocationIndex.HasValue)return read;
        var flags=purchase ? os.AcceptFailureFlags : os.DiscardFailureFlags;
        if (string.IsNullOrWhiteSpace(flags))return os.Receiver.HasValue ? null : true;
        return string.Equals(flags.Trim(),"None",StringComparison.OrdinalIgnoreCase);
    }

    // The published name belongs to the osmosis rules. The events preview
    // takes the current player event ID, even when both buttons are blocked.
    internal static string OsmosisPreviewHint(EmpireCompleteHumanView v, CulturalOsmosisDto row)
    {
        if (row.IsChoice != true || string.IsNullOrWhiteSpace(row.EffectsDefinition) ||
            v.Meta == null || row.Receiver != v.Meta.EmpireIndex || v.UnavailableSections is not { Count: 0 } ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v, 0, 6, 20) ||
            Osmosis(v) != true || !PlayerEventIdentity.Scoped(v) ||
            !v.CultureAndCivics.ActiveOsmosisEvents.Contains(row) ||
            !EmpirePreviewChecks.OwnsSaleOsmosisEvent(v, row.PlayerEventId)) return "";
        return " [Event rule. Preview via view_panel(tab=\"events\", targetId=eventId).]";
    }

    public static bool? Osmosis(EmpireCompleteHumanView v) =>
        v.CultureAndCivics?.ActiveOsmosisEvents==null || v.UnavailableSections.Contains("Domain6.CultureAndCivics")
            ? false : v.CultureAndCivics.OsmosisListComplete;
}

public static partial class EnginePanelInspector
{
    internal static string RenderEventChoices(EmpireCompleteHumanView view)
    {
        var events = new List<MandatoryDecisionItem>();
        MandatoryDecisionService.AppendEventChoices(view, events);
        string footer = EmpireNativeBreakdownPanels.FormatEventsNativePreviewPointer(view);
        string osmosisNote = events.Any(e => e.Category == "CulturalOsmosis") || view.CultureAndCivics?.ActiveOsmosisEvents is { Count: > 0 }
            ? "\n- *Order Routing*: `OrderPurchaseCulturalOsmosisEvent` applies strictly to `{3=TechnologyForSale, 5=CivicsShakedown}` (not `2=ScientificOsmosis`)."
            : "";
        if (events.Count!=0)
            return "### Event observations\n"+string.Join("\n", events.Select(e => "- " + e.DetailedGatePrompt))+osmosisNote+"\n"+footer;
        return (PlayerEventReadings.Narrative(view)==true && PlayerEventReadings.Osmosis(view)==true
            ? "No active narrative or cultural osmosis choices."
            : "No choices listed. This recording does not establish that both event lists were complete.")+osmosisNote+"\n"+footer;
    }
}
