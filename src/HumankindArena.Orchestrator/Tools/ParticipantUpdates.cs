using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// All IDs below are private to one mailbox, or belong to this player's own
// formation. Counts are high-water marks for this turn, so losing and regaining
// vision does not make the same report look like a second loss.
internal sealed class ParticipantUpdates
{
    private readonly HashSet<long> received = new();
    private readonly Dictionary<string,int> seen = new();
    private (int me,string game,string load,int turn) scope;

    private static (int,string,string,int) Scope(EmpireCompleteHumanView v)=>
        (v.Meta.EmpireIndex,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn);

    internal void Seed(EmpireCompleteHumanView v)
    {
        received.Clear();
        seen.Clear();
        scope=Scope(v);
        Observe(v,null);
    }

    internal void Observe(EmpireCompleteHumanView v,List<string>? alerts)
    {
        if (v?.Meta==null || Scope(v)!=scope || v.UnavailableSections.Count>0)return;
        foreach (var sender in v.IncomingTelegrams.Where(t=>DiplomaticMailbox.IsVisible(v,t) &&
                 t.SenderEmpireIndex!=scope.me && t.Turn==scope.turn && t.TelegramId>0 && received.Add(t.TelegramId))
                 .GroupBy(t=>t.SenderEmpireIndex))
        {
            alerts?.Add($"- [New player message] E{sender.Key} sent {sender.Count()} new message(s). "+
                $"Read view_panel(tab=\"messages\",targetId=\"{sender.Key}\"). Player statements are unverified.");
        }
        string Key(OwnStrikeReport x)=>PlayerMissionReports.Describe(x,v.Meta.WorldWidth)+"|"+
            x.OwnFormation+"|"+string.Join(',',x.OwnUnitIds.Order());
        foreach (var group in PlayerMissionReports.Visible(v).GroupBy(Key))
        {
            int old=seen.GetValueOrDefault(group.Key);
            int count=group.Count();
            if (count<=old)continue;
            seen[group.Key]=count;
            string newly=count-old>1?$"{count-old} matching rows · ":"";
            alerts?.Add("- [New military report] "+newly+PlayerMissionReports.Describe(group.First(),v.Meta.WorldWidth));
        }
    }
}
