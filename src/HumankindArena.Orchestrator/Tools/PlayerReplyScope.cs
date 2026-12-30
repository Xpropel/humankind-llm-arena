using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class PlayerReplyScope
{
    private static bool CanReply(string name, string category) => (name,category) switch
    {
        ("battle_command","ActiveBattle") => true,
        ("resolve_event","NarrativeEvent" or "CulturalOsmosis")=>true,
        ("culture_transition","CultureConfirmation")=>true,
        ("surrender_terms","ForcedSurrender" or "SurrenderProposal" or "SurrenderDraft")=>true,
        ("consulate_action","ConsulateProposal")=>true,
        ("diplomacy","DiplomaticProposal" or "EnforcedDemand" or "DiplomaticGift")=>true,
        _=>false
    };

    private static bool InspectOrFinish(ToolSpec spec) => spec.IsFixedPanelTool &&
        (spec.Cardinality==ToolCardinalityKind.ReadOnlyInspection || spec.Name is "end_turn" or "send_feedback" or "save_notes");

    internal static DynamicToolPaletteSnapshot Filter(DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView v)
    {
        var items=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
        bool hasBattlePin=PlayerMissionReports.Pending(v).Any(a=>a.Action==BattlePin.Action);
        bool Available(string name,MandatoryDecisionItem item) => CanReply(name,item.Category) &&
            (name!="resolve_event" || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) ||
             !string.IsNullOrEmpty(PlayerEventReadings.Enabled(v,item)));
        for (int i=palette.ActiveToolNames.Count-1;i>=0;i--)
        {
            string name=palette.ActiveToolNames[i];
            if (TurnToolCatalog.TryGetSpec(name,out var spec) &&
                (InspectOrFinish(spec) || (name=="acknowledge_report" && hasBattlePin) || items.Any(d=>Available(name,d)))) continue;
            palette.ExcludedToolsWithReason[name]="StrategicInputClosed";
            palette.ActiveToolNames.RemoveAt(i);
            palette.OpenAiTools.RemoveAt(i);
        }
        DiplomacyAgreementOptions.SingleReply(palette,v,items);
        return palette;
    }

    // A tool can be requested even when the model was never sent its schema. Verify the current
    // category and the exact participant again, including on calls grouped with an earlier reply.
    internal static bool Allows(ToolSpec spec,Dictionary<string,string> p,EmpireCompleteHumanView v)
    {
        if (InspectOrFinish(spec)) return true;
        if (spec.Name=="acknowledge_report")
        {
            if (p.Count!=1 || !p.TryGetValue("reportId",out var raw)) return false;
            string key=raw?.Trim()??"";
            var rows=PlayerMissionReports.Pending(v)
                .Where(a=>a.Action==BattlePin.Action && a.ReportId==key)
                .Take(2).ToArray();
            return rows.Length==1 && BattlePin.Current(v,rows[0]);
        }
        string Read(string name)=>p.GetValueOrDefault(name)?.Trim()??"";
        string action=Read("action");
        string op=Read("op").ToLowerInvariant();
        bool live=ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19);
        foreach (var item in MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v))
        {
            if (!CanReply(spec.Name,item.Category)) continue;
            var parts=item.ReferenceId.Split(':');
            switch (spec.Name)
            {
                case "battle_command":
                    if (item.ReferenceId==Read("battleId")) return true;
                    break;
                case "resolve_event":
                    if (item.ReferenceId!=Read("eventId"))break;
                    if (!live)return true;
                    if (p.Count!=2)return false;
                    string choice=Read("choice").ToLowerInvariant();
                    if (item.Category=="CulturalOsmosis")
                        return choice is "purchase" or "discard" && v.CultureAndCivics.ActiveOsmosisEvents.Any(x=>
                            x.PlayerEventId==item.ReferenceId && PlayerEventReadings.CanOsmosis(v,x,choice=="purchase"));
                    return ulong.TryParse(item.ReferenceId,out ulong id) &&
                        int.TryParse(choice,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int index) &&
                        PlayerEventReadings.CanNarrative(v,id,index);
                case "culture_transition":
                    if (!live)return op is "confirm" or "cancel";
                    var pending=v.EraAndCulture.NextFactionChoice;
                    return p.Count==2 && item.ReferenceId==Read("target") &&
                        (op=="confirm" && pending?.CanConfirm==true || op=="cancel" && pending?.CanCancel==true);
                case "surrender_terms":
                    if (item.Category=="SurrenderDraft")
                    {
                        if (parts[0]==Read("empireId") && parts.Length==3 && (op==parts[2] || op=="cancel")) return true;
                        break;
                    }
                    if (parts[0]==Read("empireId") && op is "accept" or "refuse") return true;
                    break;
                case "consulate_action":
                    if (op!="agreement" || parts.Length!=3 || parts[0]!=Read("empireId") ||
                        parts[1]!=Read("agreement") || parts[2]!="Proposed" || !int.TryParse(parts[0],out int peer) ||
                        p.Keys.Any(k=>k is not ("op" or "empireId" or "agreement" or "action")))break;
                    var embassy=v.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==peer);
                    if (embassy!=null && EnginePanelInspector.IncomingConsulate(v,embassy) &&
                        embassy.ConsulateOptions.Any(x=>x.Agreement==parts[1] &&
                            action.Equals(x.Action,StringComparison.OrdinalIgnoreCase) && ConsulateChoice.Offered(v.Meta,embassy,x)))
                        return true;
                    break;
                case "diplomacy":
                    if (item.DiplomaticPeer is not int other || other<0 || other==v.Meta.EmpireIndex ||
                        other.ToString(System.Globalization.CultureInfo.InvariantCulture)!=Read("empireId") ||
                        p.Keys.Any(k=>k is not ("empireId" or "action")) ||
                        !DiplomaticViewerRules.KnowsMajor(v.Meta,other))break;
                    var relations=v.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==other).Take(2).ToArray();
                    if (relations is not [var rel] || rel.OtherIsAlive==false ||
                        ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) &&
                            (!v.Meta.IsAlive || rel.OtherIsAlive!=true || DiplomaticViewerRules.PartialContact(rel)))break;
                    if (item.Category=="DiplomaticGift")
                    {
                        string reply=action.ToLowerInvariant() switch
                        {
                            "acceptgift"=>"AcceptGift",
                            "refusegift"=>"RefuseGift",
                            _=>""
                        };
                        if (reply!="" && EnginePanelInspector.GiftReplyOffered(v,other,reply))return true;
                        break;
                    }
                    if (item.Category=="DiplomaticProposal" && parts.Length>1 &&
                        action.EndsWith(parts[1],StringComparison.OrdinalIgnoreCase) &&
                        EnginePanelInspector.CanAnswerProposal(v.Meta.EmpireIndex,rel,action))return true;
                    if (item.Category=="EnforcedDemand" &&
                        rel.AvailableActions.Where(a=>string.Equals(a.Action,action,StringComparison.OrdinalIgnoreCase))
                            .Take(2).ToArray() is [var option] && option.Action is "AcceptDemands" or "RefuseDemands" &&
                        EnginePanelInspector.IsDemandActionReady(rel,option,v) &&
                        DemandBinding.Review(v.Meta,v.Diplomacy.Demands,other,option.Action)!="")return true;
                    break;
            }
        }
        return false;
    }
}
