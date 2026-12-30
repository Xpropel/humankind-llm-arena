using System.Text.Json;

namespace HumankindArena.WebDashboard;

internal sealed record WatchPilot(int Seat,string Model,string Stage="",bool? Reply=null,int? Phase=null,
    int? Round=null,int? Verified=null,int? Age=null);
internal sealed record WatchRuntime(string Mode,bool? Minimized,string Stage,int? Target,WatchPilot[] Players);

internal sealed partial class WatchLibrary
{
    // Only a matching active run can describe this load. Replays in the
    // separate library can carry the same game id, or a saved Running flag.
    private WatchArchive? RelatedRun(string game,string load,int count)
    {
        var rows=List().Where(x=>x.Game==game && x.LastLoad==load && x.Match.Count==count &&
            string.Equals(Path.GetDirectoryName(x.Root),runs.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase));
        return rows.OrderByDescending(x=>x.Match.Date,StringComparer.Ordinal).FirstOrDefault();
    }

    private static (string Stage,int? Target) ObserveStage(JsonElement session,WatchArchive? active,int turn)
    {
        string prep=session.Text("PreparationState");
        var stop=session.Int("PreparationStopTurn");
        if(session.Flag("PreparationResultHeld")==true && stop==turn)return ("Result",turn);
        if(prep=="RunningNative")return ("Native",session.Int("PreparationTurn") is int target && target>=turn?target:null);
        if(prep=="OperatorInput")return ("Setup",null);
        if(prep is "SetupFailed" or "TurnNotHeld")return ("Stopped",null);
        if(active!=null)
        {
            var state=active.Match.State;
            if(state=="Running")return ("Playing",stop>turn?stop:null);
            if(state is "PausedForPlayerInput" or "PausedProviderOutage" or "Paused")return ("Paused",stop>turn?stop:null);
            if(state=="Completed")return ("Completed",null);
            if(state is "Aborted" or "Failed" or "Cancelled")return ("Stopped",null);
        }
        if(prep=="Held")return ("Held",null);
        return ("",null);
    }

    private static WatchPilot Pilot(WatchArchive a,int seat,int turn)
    {
        var baseInfo=new WatchPilot(seat,a.Match.Models.ElementAtOrDefault(seat)??"");
        if(a.Match.State!="Running")return baseInfo;
        var turns=Path.Combine(a.Root,"turns");
        var mark=Path.Combine(turns,$"turn_{turn:D4}");
        var dir=Path.Combine(mark,$"empire_{seat}");
        var file=Path.Combine(dir,"seat_progress.json");
        try
        {
            if(!Folder(a.Root)||!Folder(turns)||!Folder(mark)||!Folder(dir)||!Plain(file)||
                new FileInfo(file).Length>4096)return baseInfo;
            using var d=Small(file);
            var p=d.RootElement;
            if(p.Text("GameId")!=a.Game || p.Text("LoadId")!=a.LastLoad || p.Int("Seat")!=seat ||
                p.Int("Turn")!=turn || p.Int("Round") is not >=1 || p.Int("Phase") is not >=1 ||
                p.Int("Verified") is not >=0 || p.Flag("Reply")==null ||
                !DateTimeOffset.TryParse(p.Text("At"),out var at))return baseInfo;
            double elapsed=(DateTimeOffset.UtcNow-at).TotalSeconds;
            if(elapsed is <0 or >86400)return baseInfo;
            string stage=p.Text("Stage");
            if(stage is not ("Request" or "Executing" or "Submitted" or "Responded" or "Budget"
                or "ProviderFailed" or "Expired" or "Interrupted" or "WaitingForOpponent" or "InputLimit"))return baseInfo;
            return baseInfo with {Stage=stage,Reply=p.Flag("Reply"),Phase=p.Int("Phase"),Round=p.Int("Round"),
                Verified=p.Int("Verified"),Age=(int)elapsed};
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {return baseInfo;}
    }

    private static WatchRuntime Observe(WatchLive live,int seat)
    {
        var a=live.Related;
        var active=a!=null && live.Stage is "Playing" or "Paused";
        WatchPilot[] pilots=active?a!.Match.Players.Where(i=>seat<0 || i==seat)
            .Select(i=>Pilot(a,i,live.Point.Turn)).ToArray():Array.Empty<WatchPilot>();
        return new(live.Mode,live.Minimized,live.Stage,seat<0 ? live.Target : null,pilots);
    }
}
