using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    object[] SeatMetrics()
    {
        var result=new List<object>();
        var cfg=m.P("RedactedConfig");
        foreach(var g in calls.GroupBy(c=>c.I("EmpireIndex")).OrderBy(x=>x.Key)){
            var profile=cfg.P("EmpireModelOverrides").P(g.Key.ToString());
            if(!profile.Known())profile=cfg.P("DefaultModelProfile");
            var exchanges=g.Where(x=>x.I("Attempts")>0).ToArray();
            var delivered=exchanges.Where(Valid).ToArray();
            var observed=exchanges.SelectMany(c=>c.List("PriorRetries")).ToArray();
            int retryCount=exchanges.Sum(x=>Math.Max(0,x.I("Attempts")-1));
            var values=delivered.Where(c=>c.P("TotalElapsedMs").D()>=0).Select(c=>c.P("TotalElapsedMs").D()!.Value).Order().ToArray();
            decimal? Seconds(double percentile)=>values.Length==0?null:Math.Round(
                values[(int)Math.Ceiling(percentile*values.Length)-1]/1000m,3);
            var inputs=delivered.Select(x=>x.I("PromptTokens")).Where(x=>x>=0).ToArray();
            var executed=tools.Where(a=>a.I("EmpireIndex")==g.Key).ToArray();
            var moves=orders.Where(a=>a.I("EmpireIndex")==g.Key &&
                a.S("Outcome") is not ("TurnControl" or "NotGameOrder")).ToArray();
            var issued=moves.Where(Dispatched).ToArray();
            bool codex=CodexProfile(profile),local=codex || profile.S("ProviderName")=="agy-cli";
            result.Add(new{
                Seat=g.Key,Provider=Safe(profile.S("ProviderName")),Model=Safe(profile.S("Model")),
                TimeoutSeconds=profile.I("RequestTimeoutSeconds"),ConfiguredAttemptCap=profile.I("MaxRetries"),
                Started=exchanges.Length,NotSent=g.Count()-exchanges.Length,
                Attempts=exchanges.Sum(x=>x.I("Attempts")),AdditionalAttempts=retryCount,
                PriorAttemptRecords=observed.Length,Untraced=Math.Max(0,retryCount-observed.Length),
                PriorUsageUnknown=observed.Count(x=>x.B("UpstreamUsageUnknown")),
                PriorUsageUncertainIncludingGateways=observed.Count(x=>x.S("Reason") is "TimeoutBeforeHeaders" or "ResetAfterSend" ||
                    x.S("Reason")=="HttpStatus" && x.I("HttpStatus") is 408 or 499 or >=500 and <=599),
                VerifiedAttemptHistories=delivered.Count(x=>codex?LocalCodexReceipt(x):RetriesMatch(x,profile)),
                PriorReasons=observed.GroupBy(x=>Safe(x.S("Reason"))).ToDictionary(x=>x.Key,x=>x.Count()),
                FirstAttempt=Ratio(delivered.Count(x=>x.I("Attempts")==1),exchanges.Length),
                SuccessfulAfterRetry=delivered.Count(x=>x.I("Attempts")>1),
                Successful=Ratio(delivered.Length,exchanges.Length),
                SecondsP50=Seconds(0.50),SecondsP95=Seconds(0.95),SecondsMax=Seconds(1.00),
                MaxActualInput=inputs.Length>0?(int?)inputs.Max():null,
                ActualInputTotal=inputs.Sum(x=>(long)x),
                ActualCompletionTotal=delivered.Where(c=>c.I("CompletionTokens")>=0).Sum(c=>(long)c.I("CompletionTokens")),
                ReportedSuccessfulTotal=delivered.Where(c=>c.I("TotalTokens")>=0).Sum(c=>(long)c.I("TotalTokens")),
                MissingCache=delivered.Count(c=>!c.B("CacheUsageReported")),
                MissingReasoning=delivered.Count(c=>!c.B("ReasoningUsageReported")),
                LocalWriteProof=local?Ratio(checks.Count(x=>x.Seat==g.Key && x.Stage=="ProviderProof" && x.Key==(codex?"CodexInput":"AgyInput") &&
                    x.Status=="Match"),delivered.Length):null,
                Tools=Ratio(executed.Count(x=>x.B("Succeeded")),executed.Length),
                PlayerActions=moves.Length,Preflight=moves.Count(Preflight),
                Posted=issued.Length,PositiveNative=issued.Count(SuccessfulOrder),
                Applied=issued.Count(x=>x.S("Outcome")=="Applied"),
                IssuedUnverified=issued.Count(x=>x.S("Outcome")=="PendingOrUnverified")
            });
        }
        return result.ToArray();
    }
}