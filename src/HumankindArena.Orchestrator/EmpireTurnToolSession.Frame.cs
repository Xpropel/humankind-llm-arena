using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using System.Globalization;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // The read group may be followed by an order or a change of acting side.
    // Bind the observation at the moment of the read, never to the next prompt's frame.
    internal static string FramePlayerPanel(LlmToolCall call, EmpireCompleteHumanView? input, string body)
    {
        if (input?.Meta is not { SandboxFrame: >= 0,EmpireIndex: >= 0,Turn: >= 1 } m ||
            input.UnavailableSections is not {Count:0} || string.IsNullOrWhiteSpace(m.LoadId) ||
            string.IsNullOrWhiteSpace(m.GameId)) return body;
        bool combat=input.Military?.ActiveBattles?.Count>0;
        string? tab=null;
        if(call.Name=="view_panel" && TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args))
            tab=args.GetValueOrDefault("tab")?.ToLowerInvariant();
        if(combat && (call.Name=="battle_preview" || tab=="military"))
            return $"[Player view T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}]\n{body}";
        if(tab is "military" or "empire" or "cities" or "territories" or "cultures" or "technology" or
            "research" or "economy" or "resources" or "treasury" or
            "diplomacy" or "religion" or "trade" or "civics" or "notifications" or "events" or "wonders")
            return $"[Panel input T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}]\n{body}";
        return body;
    }

    internal static bool SupersedeTacticalPanels(List<LlmChatMessage> messages, EmpireCompleteHumanView current)
        =>SupersedeTacticalPanels(messages,current,out _);

    private static bool SupersedeTacticalPanels(List<LlmChatMessage> messages,EmpireCompleteHumanView current,
        out MilitaryRefresh? retired)
    {
        retired=null;
        int pages=0,source=-1;
        bool mixed=false;
        var meta=current.Meta;
        string prefix=$"[Player view T{meta.Turn} E{meta.EmpireIndex} F";
        bool latestBatch=true, previouslySent=false;
        for (int i=messages.Count-1; i>=0; --i)
        {
            var panel=messages[i];
            if(panel.Role!="tool"){latestBatch=false;continue;}
            if (panel.Name is not ("view_panel" or "battle_preview") || panel.Content is not {} body ||
                !body.StartsWith(prefix,StringComparison.Ordinal)) continue;
            int end=body.IndexOf(']',prefix.Length);
            if (end<0 || !int.TryParse(body.AsSpan(prefix.Length,end-prefix.Length),NumberStyles.None,
                CultureInfo.InvariantCulture,out int old)) continue;
            if(latestBatch && panel.Name=="view_panel")
            {
                if(old>=meta.SandboxFrame || source>=0 && source!=old ||
                   !body.StartsWith(prefix+old+"]\n",StringComparison.Ordinal))mixed=true;
                else {source=old;pages++;}
            }
            if(old>=meta.SandboxFrame)continue;
            // Do not rewrite a prior request. Retire earlier advice in the current response.
            if(!latestBatch){previouslySent=true;break;}
            const string wait="No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.";
            string history=body[(end+1)..].Replace(wait,"[Previous phase]",StringComparison.Ordinal)
                .Replace("No `battle_command` available (","Previous battle command status (",StringComparison.Ordinal)
                .Replace("You can end this side's round directly with","Previous round control was",StringComparison.Ordinal);
            panel.Content=$"[Superseded T{meta.Turn} E{meta.EmpireIndex} F{old}. Historical observation only. "+
                $"Use the current controls at F{meta.SandboxFrame}, or refresh before acting.]"+history;
        }
        if(!previouslySent && !mixed && pages>0 && meta.SeatObservationSequence is >0)
            retired=new(pages,source,meta.SandboxFrame,meta.Turn,meta.EmpireIndex,meta.SeatObservationSequence.Value,
                meta.GameId,meta.LoadId,meta.CapturedAtUtc);
        return previouslySent;
    }

    // Only the immediately following tool menu can use this signal. No transcript is changed.
    internal readonly record struct MilitaryRefresh(int Count,int Source,int Current,int Turn,int Seat,long Observation,
        string Game,string Load,DateTimeOffset Captured)
    {
        internal DynamicToolPaletteSnapshot? For(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView initial,
            EmpireCompleteHumanView view)
        {
            if(Count is <1 or >64 || Source<0 || Source>=Current || Observation<=0 || Captured==default ||
               string.IsNullOrWhiteSpace(Game) || string.IsNullOrWhiteSpace(Load) ||
               view.Meta is not {} m || m.GameId!=Game || m.LoadId!=Load || m.EmpireIndex!=Seat || m.Turn!=Turn ||
               m.SandboxFrame!=Current || m.SeatObservationSequence!=Observation || m.CapturedAtUtc!=Captured ||
               !m.IsAlive || view.UnavailableSections is not {Count:0} ||
               !PlayerViewBoundary.SameFrameScope(initial,view) || initial.Meta.SandboxFrame<0 || initial.Meta.SandboxFrame>Source ||
               initial.Meta.SeatObservationSequence is not >0 || initial.Meta.SeatObservationSequence>=Observation ||
               initial.Meta.CapturedAtUtc==default || initial.Meta.CapturedAtUtc>=Captured ||
               string.IsNullOrWhiteSpace(m.BridgeVersion) || initial.Meta.BridgeVersion!=m.BridgeVersion ||
               menu.ActiveToolNames.Count!=menu.OpenAiTools.Count || menu.ExcludedToolsWithReason.ContainsKey("view_panel"))return null;
            int i=menu.ActiveToolNames.IndexOf("view_panel");
            if(i<0 || i!=menu.ActiveToolNames.LastIndexOf("view_panel") ||
               menu.OpenAiTools[i] is not JsonObject entry || entry["function"] is not JsonObject fn ||
               fn["name"]?.ToString()!="view_panel" || fn["parameters"] is not JsonObject args ||
               args["properties"] is not JsonObject fields || fields["tab"] is not JsonObject tab ||
               tab["enum"] is not JsonArray tabs || tabs.Count(t=>t?.ToString()=="military")!=1 ||
               fn["description"] is not JsonValue d || !d.TryGetValue<string>(out var text) ||
               string.IsNullOrWhiteSpace(text) || text.StartsWith("Earlier military",StringComparison.Ordinal))return null;
            string notice=FormattableString.Invariant($"Earlier military results ({Count}) at F{Source} predate F{Current}. Recheck tab=military before orders. ");
            if(notice.Length>108)return null;
            var copy=entry.DeepClone();
            copy["function"]!["description"]=notice+text;
            var result=new DynamicToolPaletteSnapshot{OpenAiTools=new(menu.OpenAiTools),ActiveToolNames=new(menu.ActiveToolNames),
                ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
            result.OpenAiTools[i]=copy;
            return result;
        }
    }
}
