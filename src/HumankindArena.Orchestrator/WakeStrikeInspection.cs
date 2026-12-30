using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal sealed partial class ExpiredPanelReads
{
    // Compare the first committed row of this wake response against the attack's
    // original input. The panel body is never retained or added to the opening.
    private static bool SameBattleInspection(LlmCallAuditRecord source,LlmToolCall panel,ToolCallAuditLine? first,
        string? text,EmpireCompleteHumanView input,ToolCallAuditLine attack,string battle,DateTimeOffset settled)
    {
        if(first is not {Succeeded:true,ToolName:"view_panel",OrderRows:0,VerifiedActions:0,
               IsEndTurnGate:false,DegradedSoftGatePass:false,PendingVerification:false,Observation:null,
               Delivery:{Schema:1,BodyChars:>0} proof} || !string.IsNullOrEmpty(first.ReceiptId) ||
           !string.IsNullOrEmpty(first.ErrorCode) || source.ActiveTools?.Count(t=>t=="view_panel")!=1 ||
           first.Turn!=source.Turn || first.EmpireIndex!=source.EmpireIndex || first.Round!=source.Round ||
           first.ProviderCallSequence!=source.CallSequence || first.TimestampUtc.Offset!=TimeSpan.Zero ||
           first.TimestampUtc<input.Meta.CapturedAtUtc || first.TimestampUtc>=settled ||
           panel.Name!=first.ToolName || string.IsNullOrWhiteSpace(panel.Id) || panel.Id==attack.ToolCallId ||
           panel.Id!=first.ToolCallId || panel.ArgumentsJson!=first.ArgumentsJson ||
           string.IsNullOrWhiteSpace(text) || text.Length!=proof.BodyChars || !proof.HasFullBody(text) ||
           proof!=ToolDeliveryProof.Capture(text,source.EmpireIndex,source.Turn,input,input,panel.Name,
               panel.ArgumentsJson,action:panel.Id) || panel.ArgumentsJson is not {Length:>0 and <=1024})return false;
        using var doc=JsonDocument.Parse(panel.ArgumentsJson);
        var root=doc.RootElement;
        return root.ValueKind==JsonValueKind.Object && root.EnumerateObject().Count()==2 &&
            root.TryGetProperty("tab",out var tab) && tab.ValueKind==JsonValueKind.String && tab.GetString()=="military" &&
            root.TryGetProperty("targetId",out var id) && id.ValueKind==JsonValueKind.String && id.GetString()=="battle:"+battle &&
            OriginalPanel(input,panel,battle,text);
    }

    private static bool OriginalPanel(EmpireCompleteHumanView input,LlmToolCall call,string battle,string text)
    {
        // Re-render only this local, read-only selector. No network request or cursor probe.
        var body=HumankindArena.CliHost.EnginePanelInspector.InspectPanel(input,"military","battle:"+battle,
            null,null,null,null,highCapacity:true);
        if(string.IsNullOrWhiteSpace(body) || body.StartsWith("ERROR",StringComparison.OrdinalIgnoreCase) ||
           !Tools.PanelPages.ReadSelection(body,null,out var page,false))return false;
        var m=input.Meta;
        return text.StartsWith($"[Player view T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}]\n",StringComparison.Ordinal) &&
            text==EmpireTurnToolSession.FramePlayerPanel(call,input,page).TrimEnd();
    }
}
