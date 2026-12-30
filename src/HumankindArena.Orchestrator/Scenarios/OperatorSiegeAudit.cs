using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Only the operator's isolated RecordOpening client can invite a witness.
// The normal client, commands and response bodies are unchanged.
internal sealed class OperatorSiegeAudit : DelegatingHandler
{
    private readonly string preparation,game,load,action,decision;
    private readonly int actor,turn,first;
    private readonly ulong battle;
    private int used;
    private ExperimentSiege? observed;

    private OperatorSiegeAudit(string id,GameOverviewDto frame,int step,int seat,string mode,ulong guid)
    {
        preparation=id;game=frame.GameId;load=frame.LoadId;turn=frame.ReadTurn();first=frame.SandboxFrame!.Value;
        action="operator-"+step.ToString(System.Globalization.CultureInfo.InvariantCulture);
        actor=seat;decision=mode;battle=guid;
    }

    internal static OperatorSiegeAudit? ForRecording(bool isolated,string id,ScenarioPlan p,GameOverviewDto frame)
    {
        if (!isolated || !ExperimentFiles.ValidId(id) || p.Players!=null || p.NewGame!=null ||
            p.CheckpointTitle!=null || p.SourceTurn!=p.TargetTurn || p.Stocks.Count!=0 || p.BeforeHandoff.Count!=0 ||
            p.AtHandoff.Count==0 || p.AtHandoff.Count(s=>s.Tool=="siege_command")!=1 ||
            !frame.IsInGame || frame.Turn!=p.TargetTurn || frame.SandboxFrame is not >=0 || frame.Session?.PreparationId!=id ||
            frame.Session.PreparationState!="Held" || frame.Session.PreparationTurn!=p.TargetTurn ||
            frame.Session.PreparationStopTurn!=-1 || frame.Session.PreparationResultHeld ||
            frame.NumberOfMajorEmpires!=p.SeatCount || string.IsNullOrWhiteSpace(frame.GameId) ||
            string.IsNullOrWhiteSpace(frame.LoadId))return null;
        var step=p.AtHandoff[^1];
        if (step.Tool!="siege_command" || step.Seat<0 || step.Seat>=p.SeatCount || step.Args.Count!=2 ||
            !step.Args.TryGetValue("action",out var mode) || mode is not ("surrender" or "abandon") ||
            !step.Args.TryGetValue("battleId",out var raw) || !ulong.TryParse(raw,out var guid) || guid==0 ||
            guid.ToString(System.Globalization.CultureInfo.InvariantCulture)!=raw)return null;
        return new OperatorSiegeAudit(id,frame,p.AtHandoff.Count,step.Seat,mode,guid);
    }

    internal BridgeApiClient Open()
    {
        InnerHandler=new HttpClientHandler
        {
            AllowAutoRedirect=false,UseProxy=false,
            AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        return new BridgeApiClient(new HttpClient(this)
        {
            BaseAddress=new Uri(ScenarioRunner.Local),Timeout=TimeSpan.FromSeconds(45)
        });
    }

    private bool Header(HttpRequestMessage request,string name,string value) =>
        request.Headers.TryGetValues(name,out var values) && values.SequenceEqual([value]);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        string? key=null;
        if (request.Method==HttpMethod.Post && request.Content!=null &&
            request.RequestUri?.AbsoluteUri==ScenarioRunner.Local+"/api/v1/empires/"+actor+"/actions" &&
            Header(request,"X-Arena-Game",game) && Header(request,"X-Arena-Session",load) &&
            !request.Headers.Contains(SiegeExperimentFiles.Header))
        {
            string raw=await request.Content.ReadAsStringAsync(ct);
            try
            {
                var batch=JsonSerializer.Deserialize<GameActionBatchRequest>(raw);
                if (SiegeExperimentFiles.Selection(batch,turn,out var selected,out var mode,out var id) &&
                    selected==action && mode==decision && id==battle && Interlocked.Exchange(ref used,1)==0)
                {
                    var challenge=SiegeExperimentFiles.FreshChallenge();
                    SiegeExperimentFiles.Invite(preparation,challenge,game,load,actor,raw);
                    request.Headers.Add(SiegeExperimentFiles.Header,challenge);
                    key=challenge;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[OperatorSiegeAudit] Evidence challenge unavailable: {ex.GetType().Name}: {ex.Message}");
            }
        }
        var result=await base.SendAsync(request,ct);
        if (key!=null && result.IsSuccessStatusCode && !ct.IsCancellationRequested)
        {
            try
            {
                string payload=SiegeExperimentFiles.Authenticate(preparation,key);
                if (payload!=null)observed=JsonSerializer.Deserialize<ExperimentSiege>(payload,ScenarioPlan.Options);
            }
            catch (Exception) { observed=null; }
        }
        return result;
    }

    internal bool Bound(ExperimentSiege? r,EmpireCompleteHumanView v)
    {
        string type=decision=="abandon"?"OrderBattleAbandonSiege":"OrderBattleSurrender";
        string role=decision=="abandon"?"Attacker":"Defender";
        var m=v.Meta;
        var inbox=v.EventsAndNotifications;
        if (r==null || r.PreparationId!=preparation || r.GameId!=game || r.LoadId!=load || r.Turn!=turn ||
            r.EmpireIndex!=actor || r.ActionId!=action || r.OrderType!=type || r.BattleGuid!=battle ||
            r.OwnGroupRole!=role || r.OwnResult!="Defeat" || r.VictoryType!="Surrender" ||
            r.BattleState!="Finished" || r.EntryFrame is not >=0 || r.FinishFrame is not >=0 ||
            r.EntryFrame<first || r.EntryFrame>r.FinishFrame || r.FinishFrame>m.SandboxFrame || r.NotificationId is not >=0 ||
            m.EmpireIndex!=actor || !m.IsAlive || m.Turn!=turn || m.GameId!=game || m.LoadId!=load ||
            v.UnavailableSections is not {Count:0} || v.Military.ActiveBattles.Any(b=>b.BattleGuid==battle) ||
            v.Military.ActiveSieges.Any(s=>s.BattleGuid==battle) ||
            v.Military.RetainedBattleResults.Any(b=>b.BattleGuid==battle) ||
            inbox?.RecentNotifications==null || inbox.NotificationCount!=inbox.RecentNotifications.Count ||
            inbox.NotificationsTruncated!=false || inbox.UnreadableNotificationCount!=0)return false;
        var lost=inbox.RecentNotifications.Where(n=>n?.NotificationId==r.NotificationId).Take(2).ToArray();
        if (lost.Length!=1)return false;
        var n=lost[0];
        bool Flag(string name,bool expected) => n.Fields?.GetValueOrDefault(name)==expected.ToString() &&
            n.Payload?.GetValueOrDefault(name) is JsonElement value &&
            value.ValueKind==(expected?JsonValueKind.True:JsonValueKind.False);
        return n.Category=="BattleLost" && n.DataType=="BattleLostNotificationData" &&
            n.ViewerEmpireIndex==actor && n.ObservedAtTurn==turn && n.FirstSeenTurn==turn && n.IsNewThisTurn &&
            (!n.Turn.HasValue || n.Turn==turn) &&
            Flag("IsSiege",true) && Flag("IsRetreat",true) && Flag("IsAmbush",false);
    }

    internal byte[] Attach(byte[] data,IReadOnlyDictionary<int,EmpireCompleteHumanView> seats)
    {
        try
        {
            if (observed==null || !seats.TryGetValue(actor,out var own) || !Bound(observed,own))return data;
            var report=JsonNode.Parse(data)!.AsObject();
            report.Add("ObservedSiegeResolution",JsonSerializer.SerializeToNode(observed));
            return JsonSerializer.SerializeToUtf8Bytes(report,ScenarioPlan.Options);
        }
        catch (Exception) {return data;}
    }
}
