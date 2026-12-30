using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Called only from the chosen, one-to-one, typed echo path. Do not retain text.
    readonly Dictionary<J,(J Source,J Receiver)> effectPanelLinks=[];
    void MarkCulturePanel(J panel,J source,J receiver,J[] stream,J envelope,J[] issued)
    {
        bool immediate=stream.FirstOrDefault(x=>x.I("CallSequence")>source.I("CallSequence")).I("CallSequence")==receiver.I("CallSequence");
        if(source.S("PhaseKind")!="Interactive" || source.S("ServedModel")=="" ||
           source.S("ServedModel")!=receiver.S("ServedModel") ||
           !DefNext(source,receiver,panel,true,ContiguousToolResults(envelope,issued,1),immediate))return;
        if(!effectPanelLinks.TryAdd(panel,(source,receiver)))effectPanelLinks[panel]=default;
    }

    static bool EffectSelector(string id,string[] lines)=>
        id.Trim().StartsWith("effects:",StringComparison.OrdinalIgnoreCase) ||
        lines.Any(x=>x.TrimStart().StartsWith("## Culture effects",StringComparison.OrdinalIgnoreCase));

    // The choice lifecycle only bounds a read. No claim about the menu or its numeric effects
    // at the intervening frame, no new observation of the turn, and no pending-state credit.
    string? ChoiceCardOnly(J panel,J receiver,J first,J last,string pending,string text)
    {
        if(!effectPanelLinks.TryGetValue(panel,out var link) || !link.Receiver.Equals(receiver) ||
           !transitProviders.Contains(link.Source.I("CallSequence")) || !transitProviders.Contains(receiver.I("CallSequence")) ||
           !SignPassage(link.Source) || !SignPassage(receiver))return null;
        return CultureCardRole(panel,first,last,pending,text);
    }

    static string? CultureCardRole(J panel,J first,J last,string pending,string text)
    {
        int t=panel.I("Turn"),e=panel.I("EmpireIndex");
        var d=panel.P("Delivery");
        if(t<1 || e<0 || panel.S("ToolName")!="view_panel" || panel.S("TargetKey")!="cultures" ||
           panel.P("Succeeded").ValueKind!=JsonValueKind.True || panel.S("ErrorCode")!="" ||
           panel.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || panel.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           panel.P("OrderRows").D()!=0 || panel.P("VerifiedActions").D()!=0 ||
           !UniqueKeys(panel) || CivicPanelClock(d,"Input") is not {} at || CivicPanelClock(d,"Returned")!=at ||
           CivicPanelClock(first.P("Meta"),"") is not {} a || CivicPanelClock(last.P("Meta"),"") is not {} b ||
           a.Frame>=at.Frame || at.Frame>=b.Frame || a.Observation>=at.Observation || at.Observation>=b.Observation ||
           a.Time>=at.Time || at.Time>=b.Time || first.At("Meta.GameId").Value()=="" || first.At("Meta.LoadId").Value()=="" ||
           first.At("Meta.GameId").Value()!=last.At("Meta.GameId").Value() || first.At("Meta.LoadId").Value()!=last.At("Meta.LoadId").Value() ||
           text.Length is <1 or >32128 || text.Replace("\r\n","\n").Contains('\r') || VerifiedBody(d,text)!=text)return null;
        J args;
        try{args=Parse(panel.S("ArgumentsJson"));}catch(JsonException){return null;}
        if(args.ValueKind!=JsonValueKind.Object || !UniqueKeys(args) || args.EnumerateObject().Count()!=2 ||
           args.S("tab")!="cultures" || args.S("targetId").Split(':') is not ["effects",var id])return null;
        bool Faction(string name)=>DefLine(name,@"Civilization_Era[0-9]{1,2}_[A-Za-z0-9_]{1,128}").Success;
        if(!Faction(id) || !Faction(pending))return null;
        bool own=id==pending;
        foreach(var view in new[]{first,last}){
            var v=view.P("Meta");var c=view.P("EraAndCulture");var next=c.P("NextFactionChoice");
            bool Card(string key,string status)=>c.List("NextEraCultureOptions").Where(x=>
                x.S("FactionName").Equals(key,StringComparison.OrdinalIgnoreCase)).ToArray() is [var row] &&
                row.S("FactionName")==key && row.S("Status")==status && row.P("IsAvailable").ValueKind==JsonValueKind.False;
            if(v.I("Turn")!=t || v.I("EmpireIndex")!=e || !v.B("IsAlive") ||
               !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               next.S("NextFactionName")!=pending || next.P("IsChosen").ValueKind!=JsonValueKind.True ||
               next.P("IsConfirmed").ValueKind!=JsonValueKind.False || next.P("FirstObservedPendingTurn").D()!=t ||
               !c.B("HasNextFactionCatalog") || !Card(pending,"LockedByYou") || !own && !Card(id,"LockedByEra") ||
               c.S("CurrentFactionName")=="" || !HasRows(c,"HistoricalFactionNames") ||
               c.List("HistoricalFactionNames").Select(x=>x.Value()).Append(c.S("CurrentFactionName")).Any(x=>
                   x.Equals(id,StringComparison.OrdinalIgnoreCase) || x.Equals(pending,StringComparison.OrdinalIgnoreCase)))return null;
        }
        string[] lines=text.Replace("\r\n","\n").Split('\n');
        const string reserved="Your unconfirmed culture reservation.";
        const string gallery="Next-era gallery. Availability and reservation are shown in the culture panel. Menu status LockedByEra.";
        if(lines.Length<8 || lines[0]!=$"[Panel input T{t} E{e} F{at.Frame}]" || lines[1]!="[Panel page 1/1]" ||
           lines[2]!=$"## Culture effects | {id} | E{e} T{t}" || lines[3]!=(own?reserved:gallery) ||
           lines[4]!="## Definition Inspection (READ-ONLY, no order dispatched)" ||
           !DefLine(lines[5],$@"- Type=\x60faction\x60 \| Definition=\x60{id}\x60 \| Localized=\x60[^\x60\r\n|]{{1,240}}\x60").Success ||
           !DefLine(lines[6],$@"- Viewer=E{e} \| Turn={t} \| Source=\x60Engine\x60 \| Lines=[0-9]{{1,6}}").Success ||
           !lines.Skip(7).Any(x=>!string.IsNullOrWhiteSpace(x)))return null;
        foreach(var key in new[]{"[Panel input ","[Panel page ","## Culture effects","## Definition Inspection","- Type=",
            "- Viewer=","Your unconfirmed culture reservation.","Next-era gallery."}){
            int expected=key==reserved&&!own || key=="Next-era gallery."&&own?0:1;
            if(text.Split(key,StringSplitOptions.None).Length!=expected+1)return null;
        }
        if(new[]{"IsChosen","IsConfirmed","FirstObservedPendingTurn","PendingSinceTurn","- **State**:","- Reserved ",
            "[Superseded ","[Compacted ","[Player view ","TRUNCATED:","Your confirmed next culture."}
            .Any(key=>text.Contains(key,StringComparison.OrdinalIgnoreCase)))return null;
        return own?"ReservedEffect":"GalleryEffect";
    }
}
