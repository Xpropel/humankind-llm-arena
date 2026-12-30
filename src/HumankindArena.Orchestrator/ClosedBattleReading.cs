using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Operator-side evidence for an already closed fight. Record only values
// actually printed for the viewer. Never persist the notification payload.
public sealed record ClosedBattleReading(int Viewer,int Turn,int Frame,ulong Id,string Result,string? Resolution,
    int Rounds,bool Siege,int? SideLosses,int SideUnits,int FirstSeen,bool Reinforcement)
{
    internal static ClosedBattleReading? Capture(string? name,string? args,string text,EmpireCompleteHumanView? view,
        int viewer,int turn,int frame)
    {
        const string source="[Source=LiveAftermathNotification;";
        if(name!="view_panel" || !text.Contains(source,StringComparison.Ordinal) || string.IsNullOrEmpty(args) || args.Length>8192 ||
           view?.Meta is not {} m || viewer<0 || viewer!=m.EmpireIndex || turn<1 || m.Turn!=turn || frame<0 || m.SandboxFrame!=frame ||
           string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) || view.UnavailableSections is not {Count:0} ||
           view.Military?.ActiveBattles is not {} active || view.EventsAndNotifications?.RecentNotifications==null)return null;
        string? key;
        try{
            using var doc=JsonDocument.Parse(args);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object ||
                root.EnumerateObject().GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1) ||
                !root.TryGetProperty("tab",out var tab) || tab.ValueKind!=JsonValueKind.String || tab.GetString()!="military" ||
                !root.TryGetProperty("targetId",out var target) || target.ValueKind!=JsonValueKind.String)return null;
            key=target.GetString();
        }catch(JsonException){
            Console.Error.WriteLine("[ClosedBattleReading] Invalid request. Skipping notification evidence.");
            return null;
        }
        if(key==null || !key.StartsWith("battle:",StringComparison.Ordinal) ||
           !ulong.TryParse(key.AsSpan(7),NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
           key!="battle:"+id.ToString(CultureInfo.InvariantCulture) || active.Any(x=>x==null||x.BattleGuid==id))return null;
        string expected=(active.Count>0?"[Player view":"[Panel input")+$" T{turn} E{viewer} F{frame}]";
        var lines=text.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        if(lines[0]!=expected || lines.Count(x=>x.StartsWith("[Player view T",StringComparison.Ordinal) ||
            x.StartsWith("[Panel input T",StringComparison.Ordinal))!=1)return null;
        var entries=ParticipantAftermath.Recent(view).Where(x=>x.Id==id).Take(2).ToArray();
        if(entries is not [var row] || row.Rounds<0 || row.SideUnits<0 || row.Resolution?.Length>64 ||
           lines.Count(x=>x.Contains(source,StringComparison.Ordinal))!=1 ||
           !lines.Any(x=>x.StartsWith(row.Summary+" Source is your battle result notification. No active command. "+source,
               StringComparison.Ordinal)))return null;
        return new(viewer,turn,frame,id,row.Result,row.VerdictNotice.HasValue || row.Result=="Unconfirmed"?null:row.Resolution,
            row.Rounds,row.Siege,row.SideLosses,row.SideUnits,row.FirstSeen,row.IsThirdParty);
    }
}
