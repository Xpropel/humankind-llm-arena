using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class TransferReviewFeedback
{
    private static int _malformed;
    internal static int MalformedReviews=>System.Threading.Volatile.Read(ref _malformed);
    // Legacy, partial, malformed and unknown responses retain the same unavailable result.
    internal static string? Read(string json, string input, ArmyCursorSelection q, EmpireCompleteHumanView view)
    {
        if(string.IsNullOrWhiteSpace(json) || json.Length>512 || !TransferRosterReview.AtSelection(q,view) ||
            input!=JsonSerializer.Serialize(q))return null;
        try
        {
            using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=2});
            var obj=document.RootElement;
            if(obj.ValueKind!=JsonValueKind.Object || obj.EnumerateObject().Count()!=5 ||
                !obj.TryGetProperty("error",out var e) || e.ValueKind!=JsonValueKind.String ||
                e.GetString()!=TransferRosterReview.Conflict ||
                !obj.TryGetProperty("review",out var r) || r.ValueKind!=JsonValueKind.String ||
                r.GetString() is not {} issue || !TransferRosterReview.Known(issue) ||
                !obj.TryGetProperty("frame",out var f) || f.ValueKind!=JsonValueKind.Number ||
                !f.TryGetInt32(out var frame) || frame<=view.Meta.SandboxFrame ||
                !obj.TryGetProperty("observation",out var o) || o.ValueKind!=JsonValueKind.Number ||
                !o.TryGetInt64(out var obs) || obs<=view.Meta.SeatObservationSequence ||
                !obj.TryGetProperty("binding",out var b) || b.ValueKind!=JsonValueKind.String ||
                b.GetString()!=TransferRosterReview.Digest(input,issue,frame,obs))return null;
            return issue;
        }
        catch(JsonException)
        {
            // Aggregate malformed 409 envelopes without logging request or game data.
            System.Threading.Interlocked.Increment(ref _malformed);
            return null;
        }
    }

    internal static string Advice(EmpireCompleteHumanView view,ArmyCursorSelection q,string? review)
    {
        if(!TransferRosterReview.Known(review))return PreviewReadAdvice.Transfer(view,q);
        if(!TransferRosterReview.AtSelection(q,view))return "";
        static string Panel(ulong id)=>FormattableString.Invariant($"view_panel(tab=\"military\", targetId=\"{id}\")");
        var source=Panel(q.Source.Formation);
        var receiver=Panel(q.Receiver.Formation);
        string which=review switch
        {
            TransferRosterReview.Source=>"the sending army with "+source,
            TransferRosterReview.Receiver=>"the receiving army with "+receiver,
            _=>"both armies with "+source+" and "+receiver
        };
        return " A later player view did not match the selected roster. Review "+which+
            " and reselect the units before previewing again. Transfer remains unverified.";
    }
}
