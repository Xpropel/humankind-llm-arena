using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Export only. Neither a later view nor an earlier one can fill a missing tool view.
    sealed record EraEntryRow(int Call,int Seat,int Turn,int Round,int Slot,int Frame,long Observation,
        int? Receiver=null,string Envelope="Unbound",string Card="Unverified",int? RuleFrame=null,
        string Comparison="NotExamined",EraEntryView[]? Views=null);
    sealed record EraEntryView(string Source,long Observation,string Relation,string PlayerLine,
        string Level,string Score,string NextGoal,string Thresholds,string EarnedAwards,string NextAward);
    sealed record EraEntryParts(string Level,string Score,string Next,string Goals,string Earned,string Award);
    sealed record EraEntryClaim(string Owner,string Orientation,int Tiers,RetiredStamp At,EraEntryParts Player);
    sealed record EraEntrySource(J Stars,RetiredStamp At,string Source);

    static bool EraEntrySha(string s)=>UpperDigest(s) || s==s.ToLowerInvariant() && UpperDigest(s.ToUpperInvariant());

    static bool EraEntryQuery(J tool)
    {
        if(!tool.B("Succeeded") || tool.S("ToolName")!="inspect_definition")return false;
        try{
            var a=Parse(tool.S("ArgumentsJson"));
            return WholeObject(a,2) && a.S("definitionType")=="era" && DefLine(a.S("definitionName"),EraReceiptId).Success;
        }catch(Exception ex) when(ex is JsonException or RegexMatchTimeoutException){return false;}
    }

    object EraEntryReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var rows=new List<EraEntryRow>();
        string scope=preparation || live || m.S("Status")!="Completed"?"NotClosed":"Closed";
        if(scope=="Closed"){
            try{if(resumed())scope="Resumed";}
            catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException){
                scope="UnknownContinuity";
            }
        }
        foreach(var group in tools.Where(EraEntryQuery).GroupBy(x=>x.I("ProviderCallSequence"))){
            // Limit the lifetime of the two verified envelopes and the compact view projections to this batch.
            var packets=new Dictionary<int,J>();
            J Envelope(J call){
                int n=call.I("CallSequence");
                if(!packets.TryGetValue(n,out var doc))packets[n]=doc=request(call);
                return doc;
            }
            var cache=new Dictionary<(int,int,int),EraEntrySource[]?>();
            var batch=tools.Where(x=>x.I("ProviderCallSequence")==group.Key).ToArray();
            foreach(var tool in group){
                var d=tool.P("Delivery");
                var row=new EraEntryRow(group.Key,tool.I("EmpireIndex"),tool.I("Turn"),tool.I("Round"),
                    Array.IndexOf(batch,tool),d.I("InputFrame"),d.I("InputObservation"));
                try{
                    if(scope=="Closed" && EraEntryWire(tool,batch,Envelope,ref row) is {} claim){
                        var key=(row.Turn,row.Seat,row.Frame);
                        if(!cache.TryGetValue(key,out var points))cache[key]=points=EraEntrySources(row,read);
                        row=CompareEraEntry(row,claim,points);
                    }
                }catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or
                    UnauthorizedAccessException or ArgumentException or InvalidOperationException or FormatException or
                    RegexMatchTimeoutException or OverflowException){
                    row=row with{Comparison="InvalidEvidence",Views=null};
                }
                rows.Add(row);
            }
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,OrderCredit=0,ToolBodyCredit=0,FeedbackCredit=0,Scope=scope,
            Limit="Only the signed player line in two-argument era star queries. ExactClock binds a player view. Other observations provide context. Formulas, decision references and payouts are outside scope.",
            Rows=rows};
    }

    EraEntryClaim? EraEntryWire(J tool,J[] batch,Func<J,J> request,ref EraEntryRow row)
    {
        var key=row;
        int t=key.Turn,e=key.Seat,seq=key.Call,slot=key.Slot;
        var d=tool.P("Delivery");
        string id=tool.S("ToolCallId"),ticket=ToolDigest(id,tool.S("ToolName"),tool.S("ArgumentsJson"));
        if(t<=0 || e is <0 or >3 || seq<=0 || slot<0 || !UniqueKeys(tool) ||
            tool.P("ReceiptId").Known() || tool.P("Observation").Known() ||
            !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
            !EraEntrySha(d.S("BodySha256")) || CivicPanelClock(d,"Input") is not {} at ||
            CivicPanelClock(d,"Returned")!=at || at.Observation!=key.Observation ||
            d.EnumerateObject().Any(x=>x.Value.Known() && x.Name is not ("Schema" or "BodyChars" or "BodySha256" or
                "InputFrame" or "ReturnedFrame" or "InputObservation" or "ReturnedObservation" or "InputCapturedAtUtc" or "ReturnedCapturedAtUtc")) ||
            orders.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.S("ToolCallId")==id) ||
            definitionTraces.Where(q=>q.Call==seq && q.Ticket==ticket).ToArray() is not [var trace] ||
            trace.Seat!=e || trace.Turn!=t || trace.Round!=key.Round || trace.Frame!=key.Frame ||
            trace.Observation!=key.Observation || trace.Result is not {Kind:"era",Object:"EraRuleHeader" or "FormulaAndOwner",MorePages:false})return null;

        var stream=calls.Where(x=>x.I("EmpireIndex")==e).OrderBy(x=>x.I("CallSequence")).ToArray();
        bool Bound(J c){
            int n=c.I("CallSequence");
            return n>0 && calls.Count(x=>x.I("CallSequence")==n)==1 && c.I("SubPhaseIndex")==1 && c.I("CallIndexWithinTurn")==c.I("Round") &&
                c.I("Attempts")==1 && RetriesMatch(c,AuditProfile(m.P("RedactedConfig"),e)) &&
                !c.At("BudgetCheck.PreflightViolation").Known() && !c.At("BudgetCheck.PostflightViolation").Known() &&
                c.S("ServedModel")==RelayModel && SignPassage(c) && transitProviders.Contains(n) &&
                wireMeasures.TryGetValue(n,out var w) && w.Binding=="Bound" && FieldFalse(c,"CompactionApplied") &&
                c.At("BudgetCheck.WireCompaction.Applied").ValueKind is K.False or K.Null or K.Undefined;
        }
        if(stream.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var from] || !Bound(from) ||
           stream.FirstOrDefault(x=>x.I("CallSequence")>seq) is not {ValueKind:K.Object} to ||
           to.I("CallSequence")!=trace.Receiver || !Bound(to) || Stamp(from,"TimestampUtc") is not {} sent ||
           sent>=at.Time || Stamp(tool,"TimestampUtc") is not {} done || done<at.Time ||
           Stamp(to,"TimestampUtc") is not {} got || got<=done || !NewReadIds(from,batch))return null;
        var a=request(from);var b=request(to);
        var duplicates=tools.Where(x=>x.I("EmpireIndex")==e && x.I("Turn")==t).GroupBy(x=>x.S("ToolCallId"))
            .Where(g=>g.Count()!=1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        if(!UniqueKeys(a) || !UniqueKeys(b) || Digest(a.GetRawText())!=from.S("RequestSha256") ||
           Digest(b.GetRawText())!=to.S("RequestSha256") || !CivicPanelMenu(from,a,out var old) ||
           !CivicPanelMenu(to,b,out var current) || !WonderBatch(from,to,stream,b,batch,old,duplicates,out int start))return null;
        var messages=b.List("messages").ToArray();
        if(start<3 || start+batch.Length!=messages.Length)return null;
        var msg=messages[start+slot];
        string wire=msg.S("content");
        if(!PlainWireMessage(msg,"tool") || VerifiedBody(d,wire) is not {} body ||
           IdentifyDefinition(tool,body)!=trace.Result || body.Length>2500 || body!=body.TrimEnd() ||
           !body.StartsWith("[Definition page 1/1]\n",StringComparison.Ordinal) || body.Contains('\r'))return null;
        row=row with{Envelope="SignedBody",Receiver=trace.Receiver,Card=trace.Result.Object};
        if(wire.Length!=body.Length){
            int r=to.I("Round"),limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
            string tick=$"\n\n[T{t} E{e} turn response {r}/{limit}] {limit-r+1} response(s) left including this one.";
            if(slot!=batch.Length-1 || limit is <2 or >100 || r>limit ||
               RetirementPalette(from,to,old,current) is not {} palette ||
               !wire.StartsWith(body+palette+tick,StringComparison.Ordinal)){
                row=row with{Envelope="SignedBodyOnly",Comparison="UnverifiedTail"};return null;
            }
            string extra=wire[(body.Length+palette.Length+tick.Length)..];
            if(extra=="")row=row with{Envelope="SignedBodyAndClock"};
            else{
                // The unsigned decision reference is a shape check only. Do not use it as a fact.
                var tail=DefLine(extra," Your observed decisions at frame "+at.Frame+@": NarrativeEvent ([1-9][0-9]{0,19})\.");
                if(!tail.Success || !PositiveId(tail.Groups[1].Value)){
                    row=row with{Envelope="SignedBodyOnly",Comparison="UnverifiedTail"};return null;
                }
                row=row with{Envelope="SignedBodyClockAndDecisionShape"};
            }
        }
        // IdentifyDefinition already required EraCardReceipt, including the exact formula slot-to-owner link.
        var lines=body.Split('\n');int p=trace.Result.Object=="FormulaAndOwner"?4:1;
        string owner=lines[p].Split(' ')[3],orientation=lines[p+1].Split(' ')[1];
        int rule=int.Parse(lines[p][(lines[p].LastIndexOf('F')+1)..^1],CultureInfo.InvariantCulture);
        int tiers=lines[p+2].Split(" | ").Length-1;
        string prefix=$"Player E{e} T{t} F{at.Frame} | ";
        row=row with{RuleFrame=rule};
        if(!lines[p+4].StartsWith(prefix,StringComparison.Ordinal) || lines[p+4][prefix.Length..]==EraReceiptEmpty ||
           lines.Count(x=>x.StartsWith("Player ",StringComparison.Ordinal))!=1){
            row=row with{Comparison="NoUniqueProgress"};return null;
        }
        return new(owner,orientation,tiers,at,EraEntrySplit(lines[p+4][prefix.Length..]));
    }


    // DecodeVerifiedView verifies the received bytes without the ReadView timing / scoring hooks.
    // Keep one local culture projection per distinct view, never use another player's card.
    EraEntrySource[]? EraEntrySources(EraEntryRow row,Func<string,int,int,int,string,bool,J> read)
    {
        int t=row.Turn,e=row.Seat,f=row.Frame;
        if(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || !expectedPlayers.Contains((t,e)) ||
           !openings.TryGetValue((t,e),out int first) || first<0 || first>f ||
           !signOpeningHashes.TryGetValue((t,e),out var seal) || !EraEntrySha(seal) ||
           checks.Where(x=>x.Stage=="SeatCoverage" && x.Key=="Declared" && x.Turn==t).ToArray()
               is not [{Status:"Match"} proof] || proof.Frame!=first)return null;
        var snapshots=new Dictionary<string,EraEntrySource>(StringComparer.OrdinalIgnoreCase);
        string? empire=null;
        bool Add(string file,int frame,string hash,bool opening,J index)
        {
            var v=read(file,t,e,frame,hash,opening);
            var meta=v.P("Meta");var key=JoinedNumber(meta.P("EmpireGuid"));
            if(!UniqueKeys(v) || !hash.Same(Digest(v.GetRawText())) || key=="" || empire!=null && key!=empire ||
                meta.I("Turn")!=t || meta.I("EmpireIndex")!=e || meta.S("GameId")!=game || meta.S("LoadId")!=load ||
                meta.I("NumberOfMajorEmpires")!=4 || meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") ||
                meta.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                CivicPanelClock(meta,"") is not {} at || at.Frame!=frame ||
                !opening && (Stamp(index,"TimestampUtc") is not {} stored || stored<at.Time ||
                    index.I("Bytes")!=Encoding.UTF8.GetByteCount(v.GetRawText())))return false;
            empire??=key;
            if(!snapshots.ContainsKey(hash)){
                var era=v.P("EraAndCulture");
                snapshots.Add(hash,new(HasRows(era,"EraStars")?Parse(era.P("EraStars").GetRawText()):default,
                    at,opening?"Opening":"ActionView"));
            }
            return true;
        }
        if(!Add($"turns/turn_{t:D4}/empire_{e}/human_view.json.gz",first,seal,true,default))return null;
        var owners=new Dictionary<string,J>(StringComparer.OrdinalIgnoreCase);
        foreach(var x in views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.I("SandboxFrame")==f)
            .OrderBy(x=>x.I("Seq"))){
            int n=x.I("Seq");string hash=x.S("Sha256"),file=x.S("RelativePath"),stage=x.S("Stage");
            if(n<1 || views.Count(y=>y.I("Seq")==n)!=1 || !UniqueKeys(x) ||
               !EraEntrySha(hash) ||
               !DefLine(stage,"[a-zA-Z0-9_]{1,64}").Success)return null;
            if(x.B("Deduplicated")){
                if(!owners.TryGetValue(hash,out var prior) || prior.S("RelativePath")!=file ||
                    prior.I("Bytes")!=x.I("Bytes") || !(Stamp(x,"TimestampUtc")>=Stamp(prior,"TimestampUtc")))return null;
                continue;
            }
            if(!FieldFalse(x,"Deduplicated") || !owners.TryAdd(hash,x) ||
               file!=$"action_views/T{t:D4}_E{e}_seq{n:D4}_{stage}.json" || !Add(file,f,hash,false,x))return null;
        }
        var points=snapshots.Values.OrderBy(x=>x.At.Observation).ToArray();
        if(points.Length==0 || points[0].Source!="Opening")return null;
        for(int i=1;i<points.Length;i++)
            if(points[i].At.Observation<=points[i-1].At.Observation || points[i].At.Time<=points[i-1].At.Time)return null;
        return points;
    }

    static EraEntryRow CompareEraEntry(EraEntryRow row,EraEntryClaim claim,EraEntrySource[]? evidence)
    {
        if(evidence==null)return row with{Comparison="InvalidViewIndex"};
        var result=new List<EraEntryView>();
        string state="NoSameFrameView";
        foreach(var point in evidence){
            var a=point.At;var wanted=claim.At;
            if(point.Source=="Opening" && a.Time>wanted.Time || a!=wanted && !(a.Observation<wanted.Observation && a.Time<wanted.Time) &&
                !(a.Observation>wanted.Observation && a.Time>wanted.Time))return row with{Comparison="ClockConflict"};
            if(a.Frame!=wanted.Frame)continue;
            if(state=="NoSameFrameView")state="SameFrameOnly";
            string when=a==wanted?"ExactClock":a.Observation<wanted.Observation?"EarlierSameFrame":"LaterSameFrame";
            var expected=EraEntryVisible(point.Stars,claim,row.Turn);
            if(expected==null){
                result.Add(new(point.Source,a.Observation,when,"Unavailable","Unknown","Unknown","Unknown","Unknown","Unknown","Unknown"));
                if(a==wanted)state="NoExactStar";
                continue;
            }
            var sent=claim.Player;
            string Field(string x,string y)=>x!=y?"Different":x==""?"NotShown":x.Contains("unknown",StringComparison.Ordinal)?"IncludesUnknown":"Same";
            string compare=expected!=sent?"Different":new[]{sent.Score,sent.Next,sent.Goals,sent.Earned,sent.Award}
                .Any(s=>s.Contains("unknown",StringComparison.Ordinal)) || sent.Goals==""?"SameWithGaps":"Same";
            result.Add(new(point.Source,a.Observation,when,compare,Field(sent.Level,expected.Level),Field(sent.Score,expected.Score),
                sent.Next=="Next complete" && expected.Next==sent.Next?"Complete":Field(sent.Next,expected.Next),Field(sent.Goals,expected.Goals),Field(sent.Earned,expected.Earned),Field(sent.Award,expected.Award)));
            if(a==wanted)state=compare switch{"Same"=>"ExactPlayerLine","SameWithGaps"=>"ExactLineWithGaps",_=>"ExactLineDiffers"};
        }
        return row with{Comparison=state,Views=result.ToArray()};
    }

    // EraReceiptPlayer has already checked the literal delimiters, tier order and numeric grammar.
    static EraEntryParts EraEntrySplit(string text)
    {
        var parts=text.Split(" | ",StringSplitOptions.None);
        return new(parts[0],parts[1],parts[2],parts.FirstOrDefault(x=>x.StartsWith("Goals ",StringComparison.Ordinal))??"",
            string.Join(" | ",parts.Where(x=>x.StartsWith("Earned ",StringComparison.Ordinal))),
            parts.FirstOrDefault(x=>x.StartsWith("Current ",StringComparison.Ordinal))??"");
    }


    // Only the values used by CurrentRulesPanel.StarObservations are relevant. No formula evaluation.
    static EraEntryParts? EraEntryVisible(J rows,EraEntryClaim claim,int turn)
    {
        if(rows.ValueKind!=K.Array || rows.GetArrayLength()==0 || rows.GetArrayLength()>256 ||
            rows.EnumerateArray().Any(x=>string.IsNullOrWhiteSpace(x.S("DefinitionName"))) ||
            rows.EnumerateArray().Where(x=>x.S("DefinitionName").Same(claim.Owner)).Take(2).ToArray() is not [var star] ||
            star.S("DefinitionName")!=claim.Owner || star.S("Orientation")!=claim.Orientation ||
            claim.Orientation=="unknown" || star.I("MaxLevel")!=claim.Tiers ||
            !HasRows(star,"AllThresholdsExact") || !HasRows(star,"EarnedTiers") ||
            star.P("FameRewardKnown").ValueKind is not (K.True or K.False))return null;
        int level=star.I("UnlockedLevel"),total=claim.Tiers;
        if(level<0 || level>total || total is <1 or >32)return null;
        bool complete=level==total;
        static string? Amount(J value,bool signed=false){
            if(value.ValueKind==K.Null)return "unknown";
            if(value.D() is not decimal n || !signed && n<0 || n is <-2147483.648m or >2147483.647m ||
               decimal.Truncate(n*1000)!=n*1000 || !DefLine(value.GetRawText(),@"-?(?:0|[1-9][0-9]*)(?:\.[0-9]{1,3}0*)?").Success)return null;
            return Number(n);
        }
        var goals=star.List("AllThresholdsExact").Select(x=>Amount(x)).ToArray();
        if(Amount(star.P("CurrentScoreExact"),true) is not {} score ||
            Amount(star.P("NextThresholdExact")) is not {} next || Amount(star.P("FameRewardExact")) is not {} award ||
            star.B("FameRewardKnown")!=(award!="unknown") || complete && (next!="unknown" || award!="unknown") ||
            goals.Length!=0 && goals.Length!=total || goals.Any(x=>x==null) ||
            !complete && goals.Length==total && next!="unknown" && goals[level]!="unknown" && goals[level]!=next)return null;
        string thresholds=goals.Any(x=>x!="unknown")?
            "Goals "+string.Join(", ",goals.Select((x,i)=>$"L{i+1} {x}")):"";
        var earned=new Dictionary<int,string>();
        foreach(var tier in star.List("EarnedTiers")){
            int n=tier.I("Level");string when="";
            if(tier.P("UnlockTurn").ValueKind!=K.Null){
                int u=tier.I("UnlockTurn");if(u<0 || u>turn)return null;when=$" T{u}";
            }
            if(n<1 || n>level || Amount(tier.P("UnlockedRewardExact")) is not {} amount ||
                !earned.TryAdd(n,$"Earned L{n}{when} Fame {amount}"))return null;
        }
        return new($"Exact star level {level}/{total}","Score "+score,"Next "+(complete?"complete":next),thresholds,
            string.Join(" | ",Enumerable.Range(1,level).Select(i=>earned.GetValueOrDefault(i,$"Earned L{i} Fame unknown"))),
            complete?"":$"Current L{level+1} Fame {award}");
    }
}
