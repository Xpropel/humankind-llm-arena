using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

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
        history.Clear();
        uncertain.Clear();
        targets.Clear();
        watermark=null;
        previous=null;
        ObserveInbox(v,scope.me,scope.turn);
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

    // A notification belongs to one seat and one load. Never attach its claim
    // to a weapon, a last hit, an event time or an inferred cause.
    private sealed record Source(ulong Empire,int Seats,int Width,int Height,bool Wrap);
    private sealed record Stamp(Source Owner,int Frame,long Sequence,DateTimeOffset Time);
    private sealed record Elimination(int Id,int Target,int Initiator,int FirstSeen);
    private sealed record Reading(Stamp Stamp,HashSet<int> Enemies,Dictionary<int,Elimination?> Rows);
    private readonly Dictionary<int,Elimination?> history=new();
    private readonly HashSet<int> uncertain=new();
    private readonly HashSet<int> targets=new();
    private Stamp? watermark;
    private Reading? previous;

    private static bool Standing(TurnMetaAndVictoryState m,int id,bool self,bool alive) =>
        id>=0 && id<m.NumberOfMajorEmpires && DiplomaticViewerRules.KnowsMajor(m,id) &&
        m.KnownFameStandings?.Where(x=>x?.EmpireIndex==id).Take(2).ToArray() is [var single] &&
        single.IsSelf==self && single.IsAlive==alive;

    private Stamp? Clock(EmpireCompleteHumanView? v)
    {
        if(v?.Meta is not {} m || Scope(v)!=scope || !m.IsAlive || m.Turn<1 || m.BridgeVersion!="0.6.20" ||
           m.EmpireGuid==0 || m.WorldSeed.HasValue || m.WorldWidth<1 || m.WorldHeight<1 ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           m.SandboxFrame<0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
           m.CapturedAtUtc.Offset!=TimeSpan.Zero)return null;
        return new(new(m.EmpireGuid,m.NumberOfMajorEmpires,m.WorldWidth,m.WorldHeight,m.WorldWrap),
            m.SandboxFrame,m.SeatObservationSequence.Value,m.CapturedAtUtc);
    }

    private static bool Agrees(TurnNotificationDto row,string key,int seats,out int id)
    {
        id=-1;
        return row.Fields.TryGetValue(key,out var value) &&
            int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out id) &&
            id>=0 && id<seats && value==id.ToString(CultureInfo.InvariantCulture) &&
            row.Payload.TryGetValue(key,out var raw) && (raw is int n && n==id ||
            raw is JsonElement {ValueKind:JsonValueKind.Number} number && number.GetRawText()==value);
    }

    private Reading? Capture(EmpireCompleteHumanView v,Stamp stamp)
    {
        var m=v.Meta;
        if(v.UnavailableSections is not {Count:0} || !Standing(m,scope.me,true,true) ||
           v.Diplomacy?.MajorRelations is not {} relations || !BattlePin.Ready(v.EventsAndNotifications))return null;
        var enemies=new HashSet<int>();
        var peers=new HashSet<int>();
        foreach(var r in relations)
        {
            if(r==null || !peers.Add(r.OtherEmpireIndex) || r.OtherEmpireIndex==scope.me)return null;
            if(r is {IsFullyKnown:true,OtherIsAlive:true,IsAtWar:true,DiplomaticState:"War"} &&
               !DiplomaticViewerRules.PartialContact(r) && Standing(m,r.OtherEmpireIndex,false,true))
                enemies.Add(r.OtherEmpireIndex);
        }
        var rows=new Dictionary<int,Elimination?>();
        var eliminated=new HashSet<int>();
        foreach(var n in v.EventsAndNotifications.RecentNotifications)
        {
            if(!SocietyVisibility.BoundNotice(m,n) || !NoticeNameScope.Valid(v,n))return null;
            rows.Add(n.NotificationId,null);
            if(n.Category is not ("EmpireHasBeenEliminated" or "YourEmpireHasBeenEliminated") &&
               n.DataType is not ("EmpireHasBeenEliminatedNotificationData" or "YourEmpireHasBeenEliminatedNotificationData"))continue;
            if(n is not {Category:"EmpireHasBeenEliminated",DataType:"EmpireHasBeenEliminatedNotificationData",
               Channel:"Empire",Status:"None" or "Read" or "Dismissed",
               Flags:"None" or "NarratorRead" or "Obsolete" or "Obsolete|NarratorRead" or "NarratorRead|Obsolete",
               Turn:null,TurnSource:null,PayloadComplete:true,Fields:{Count:2},Payload:{Count:2},
               ParticipantVerdictNotificationId:null,EngagementReceipt:null} ||
               n.Fields.Keys.Concat(n.Payload.Keys).Any(k=>k is not ("EliminatedEmpireIndex" or "EliminationInitiator")) ||
               !Agrees(n,"EliminatedEmpireIndex",m.NumberOfMajorEmpires,out int target) ||
               !Agrees(n,"EliminationInitiator",m.NumberOfMajorEmpires,out int actor) ||
               !eliminated.Add(target))return null;
            rows[n.NotificationId]=new(n.NotificationId,target,actor,n.FirstSeenTurn);
        }
        return new(stamp,enemies,rows);
    }

    private static bool Same(Reading a,Reading b) =>
        a.Stamp==b.Stamp && a.Enemies.SetEquals(b.Enemies) && a.Rows.Count==b.Rows.Count &&
        a.Rows.All(pair=>b.Rows.TryGetValue(pair.Key,out var row) && row==pair.Value);

    // A partial list cannot prove delivery, but an ID in it is not new later.
    private void RememberPartial(EmpireCompleteHumanView v)
    {
        if(v.EventsAndNotifications?.RecentNotifications is not {} rows)return;
        foreach(var row in rows)
            if(row is {NotificationId:>=0} && row.ViewerEmpireIndex==scope.me && row.ObservedAtTurn==scope.turn &&
               !history.ContainsKey(row.NotificationId))uncertain.Add(row.NotificationId);
    }

    // Consume each observation once, including silent polls. A gap invalidates
    // the previous comparison, but keeps the last clock and identities pinned.
    private (Reading Prior,Elimination Event)? Advance(EmpireCompleteHumanView? v,int seat,int turn)
    {
        var prior=previous;
        previous=null;
        if(v==null || seat!=scope.me || turn!=scope.turn || Clock(v) is not {} stamp)return null;
        if(watermark is {} last)
        {
            if(stamp==last)
            {
                if(prior!=null && Capture(v,stamp) is {} repeat && Same(prior,repeat))previous=prior;
                else RememberPartial(v);
                return null;
            }
            if(stamp.Owner!=last.Owner || stamp.Frame<last.Frame ||
               stamp.Sequence<=last.Sequence || stamp.Time<=last.Time)return null;
        }
        watermark=stamp;
        if(Capture(v,stamp) is not {} next)
        {
            RememberPartial(v);
            return null;
        }
        Elimination? fresh=null;
        bool conflict=false;
        foreach(var (id,row) in next.Rows)
        {
            if(history.TryGetValue(id,out var old))
            {
                if(old!=row)conflict=true;
                continue;
            }
            history.Add(id,row);
            if(row==null)continue;
            if(!targets.Add(row.Target))conflict=true;
            if(uncertain.Remove(id))continue;
            if(prior!=null && fresh!=null)conflict=true;
            fresh=row;
        }
        if(conflict)return null;
        previous=next;
        if(prior==null || stamp.Frame<=prior.Stamp.Frame || fresh==null || fresh.FirstSeen!=turn)return null;
        // A retained notice may have been dismissed. Only credit an active new one.
        if(v.EventsAndNotifications.RecentNotifications.Find(n=>n.NotificationId==fresh.Id) is not
           {Status:"None" or "Read",Flags:"None" or "NarratorRead"})return null;
        return (prior,fresh);
    }

    internal void ObserveInbox(EmpireCompleteHumanView? view,int seat,int turn) =>
        Advance(view,seat,turn);

    internal void AppendElimination(EmpireCompleteHumanView v,int seat,int turn,int? withdrawn,
        TurnEconomicChanges.Completed? order,List<string> alerts)
    {
        if(Advance(v,seat,turn) is not {} change || withdrawn is not int peer ||
           change.Event.Initiator!=seat || change.Event.Target!=peer || !change.Prior.Enemies.Contains(peer) ||
           !Standing(v.Meta,peer,false,false) ||
           v.Diplomacy.MajorRelations.Find(r=>r.OtherEmpireIndex==peer) is not
               {IsFullyKnown:true,OtherIsAlive:false,IsAtWar:false,DiplomaticState:"PartialyEliminated"} current ||
           DiplomaticViewerRules.PartialContact(current))return;

        string line=$"- [Game notification] E{seat} eliminated E{peer}.";
        string suffix=string.Join("\n",alerts.Append(line));
        if(order is {} tool)
        {
            if(!ReferenceEquals(tool.Result.UpdatedView,v) || tool.Result.TurnAlert!=null ||
               tool.Result.Feedback is not {Length:>0} feedback || (long)feedback.Length+1+suffix.Length>8192 ||
               Clock(tool.Input) is not {} stamp || Capture(tool.Input,stamp) is not {} source ||
               !Same(change.Prior,source))return;
        }
        else if(!ToolDeliveryProof.NoticePart(suffix+"\n\n",true))return;
        if(ToolDeliveryProof.NoticePart("\n"+suffix,false))alerts.Add(line);
    }
}
