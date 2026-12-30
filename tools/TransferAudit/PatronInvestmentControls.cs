using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static JsonNode DS(JsonNode n)=>n["Seats"]![0]!;
    static JsonNode DN(JsonNode n)=>DS(n)["Simulation"]!;
    static JsonNode DB(JsonNode n)=>DN(n)["MinorTreaties"]!;
    static JsonNode DR(JsonNode n)=>DB(n)["Relations"]![0]!;
    static JsonNode DP(JsonNode n)=>DR(n)["Patronage"]!;
    static JsonNode PlayerMinor(JsonNode n)=>n["Diplomacy"]!["KnownMinorFactions"]![0]!;
    static J AddInvestment(J prior,bool after)=>PE(prior,n=>{
        DS(n)["IsAlive"]=true;
        DB(n)["PatronageReadback"]=1;
        DR(n)["Patronage"]=new JsonObject{
            ["MoneyInvestmentLevel"]=1,["InfluenceInvestmentLevel"]=after?2:1,
            ["MoneyInvestmentTurnBegin"]=146,["InfluenceInvestmentTurnBegin"]=after?149:146,
            ["PatronageLevelApplied"]=1
        };
        n["Revision"]=0;
    });
    static PatronCase BodyOf(PatronCase x,string s)=>x with{
        W=x.W with{Body=s},Tool=PE(x.Tool,n=>{n["Delivery"]!["BodyChars"]=s.Length;n["Delivery"]!["BodySha256"]=Digest(s);})};
    sealed record InvestmentRun(string State,string Rule,string Effect,string Feedback,bool Specific);
    static InvestmentRun RunDirect(PatronCase sample,string op="")
    {
        var w=sample.W;var trial=new Trial(new PatronTest());
        J Register(J native,bool end){
            var m=(end?w.After:w.Before).P("Meta");int frame=m.I("SandboxFrame");string view=Digest((end?w.After:w.Before).GetRawText());
            if(end && op=="select-new"){
                trial.RegisterSample(PE(native,n=>DP(n)["InfluenceInvestmentLevel"]=1));
                native=PE(native,n=>{n["Revision"]=1;
                    n["BeganUtc"]=Stamp(m,"CapturedAtUtc")!.Value.AddMilliseconds(-3);
                    n["Utc"]=Stamp(m,"CapturedAtUtc")!.Value.AddMilliseconds(-2);});
            }
            if(op!="unregistered" && native.I("Revision")>=0)
                trial.RegisterSample(native);
            if(end && op is "later-overlap" or "stale-previous" or "later-after"){
                var next=PE(native,n=>{
                    var capture=Stamp(m,"CapturedAtUtc")!.Value;
                    n["Revision"]=1;
                    n["BeganUtc"]=op=="later-after"?capture.AddTicks(2):capture.AddMilliseconds(-1);
                    n["Utc"]=op=="stale-previous"?capture.AddTicks(-1):capture.AddMilliseconds(2);
                    DP(n)["InfluenceInvestmentLevel"]=1;
                });
                Require(trial.RegisterSample(next),"bad revision fixture");
            }
            var actual=native.List("Seats").Single(s=>s.I("Seat")==w.Seat).P("Simulation");
            if(op!="missing-post" || !end)
                trial.RegisterDirect(native,actual,m,view,w.T,w.Seat,frame,1000,"AsOf");
            if(end && op=="corrupt-digest"){
                var original=trial.directByView[view];
                trial.directByView[view]=original with{NativeSha256=new string('A',64)};
            }
            if(end && op=="swapped-record"){
                var original=trial.directByView[view];
                trial.directByView[view]=original with {Snapshot=PE(original.Snapshot,n=>n["Untracked"]=1)};
            }
            return PJ(new{Sha256=view,SandboxFrame=frame});
        }
        var first=Register(sample.Pre,false);var last=Register(sample.Post,true);
        trial.CheckPatronage(w,sample.Tool);
        foreach(var name in new[]{"OrderReceipt","OrderReceipt","ExecutionPair","ActionFrames"})
            trial.checks.Add(new(name,w.T,w.Seat,w.Round,w.Frame,"test",op=="no-ticket" && name=="ExecutionPair"?"Missing":"Match","1","1"));
        if(op=="duplicate-effect")trial.checks.Add(trial.checks.Single(k=>k.Stage=="GameEffect"));
        var target=trial.DirectResult(w,first,last,trial.checks.ToArray());
        var row=PJ(new{Turn=w.T,EmpireIndex=w.Seat,Round=w.Round,ActionId=w.Primary.S("ActionId"),ActionType=w.Kind});
        trial.RecordOutcome(row,sample.Tool,0,0,w.Delivery,w.Body,target);
        var result=trial.outcomes.Single();
        return new(target.State,target.Evidence,result.State,result.Returned,trial.Specific(result));
    }

    private static void PatronInvestmentControls(Action<bool,string> check)
    {
        void Check(bool ok,string key){
            check(ok,"Patron.Investment."+key);
        }
        var baseFixture=PatronExample();
        var old=BodyOf(baseFixture,baseFixture.W.Body.Split('\n')[3]);
        var f=old with{Pre=AddInvestment(old.Pre,false),Post=AddInvestment(old.Post,true),
            W=old.W with{Before=PE(old.W.Before,n=>n["Meta"]!["WorldWrap"]=true),After=PE(old.W.After,n=>n["Meta"]!["WorldWrap"]=true)}};
        var good=RunDirect(f);
        Check(good==new InvestmentRun("Match","OwnInfluenceInvestmentTierEffectiveTurnAndEmpireNet","Match","Match",true),
            "simulated-new-protocol");
        const string prior="WalletRatesAndTreatyMasksWithoutInvestmentTier";
        const string detail=" Influence investment active from T149. Cost per turn 10 -> 20. Observed empire net 276 -> 266 per turn, stock 1041 -> 1041. Applied patronage tier 1 -> 1.";
        var withContext=BodyOf(f,f.W.Body+detail);
        Check(RunDirect(withContext)==good,"detailed");
        foreach(var bad in new[]{detail.Replace("10 -> 20","20 -> 10"),detail.Replace("1041","1042"),
            detail.Replace("276","275"),detail.Replace("T149","T148"),detail.Replace("tier 1","tier 0"),
            detail+" Extra expense.",detail+detail}){
            var q=RunDirect(BodyOf(f,f.W.Body+bad));
            Check(q is {State:"Match",Feedback:"Mismatch",Specific:false},"reject-context-"+Digest(bad)[..7]);
        }
        var legacy=RunDirect(old);
        Check(legacy.State=="ContextOnly" && legacy.Rule==prior,"old-unchanged");
        void No(PatronCase x,string tag,string op=""){
            var q=RunDirect(x,op);Check(q.State!="Match",tag);
        }
        void Before(Action<JsonNode> edit,string tag)=>No(f with{Pre=PE(f.Pre,edit)},tag);
        void Last(Action<JsonNode> edit,string tag)=>No(f with{Post=PE(f.Post,edit)},tag);
        void Claim(Action<JsonNode> edit,string tag)=>No(f with{W=f.W with{After=PE(f.W.After,edit)}},tag);
        void Ticket(Action<JsonNode> edit,string tag)=>No(f with{W=f.W with{Primary=PE(f.W.Primary,edit)}},tag);
        void RejectAmount(string key,decimal v,string tag)=>Claim(n=>{
            n["Economy"]![key]=v;n["Economy"]![key+"Exact"]=v;},tag);
        No(f with{Pre=old.Pre},"earlier-protocol-pre");
        No(f with{Post=old.Post},"earlier-protocol-post");
        No(f with{Pre=PE(old.Pre,n=>DB(n)["PatronageReadback"]=1)},"marker-no-payload");
        No(f with{Post=PE(old.Post,n=>n["PatronageReadback"]=1)},"wrong-marker-location");
        foreach(string option in new[]{"unregistered","missing-post","stale-previous","later-overlap","corrupt-digest","swapped-record",
            "no-ticket","duplicate-effect"})No(f,option,option);
        Check(RunDirect(f,"select-new").State=="Match","exact-latest-revision");
        Check(RunDirect(f,"later-after").State=="Match","later-after-capture-not-borrowed");
        var unknown=RunDirect(f with{W=f.W with{Delivery="Pending",Body=""}});
        Check(unknown.State=="Match" && unknown.Feedback=="Pending" && !unknown.Specific,"delivery-never-implied");
        var none=f with{Pre=PE(f.Pre,n=>{DP(n)["MoneyInvestmentLevel"]=0;DP(n)["MoneyInvestmentTurnBegin"]=null;}),
            Post=PE(f.Post,n=>{DP(n)["MoneyInvestmentLevel"]=0;DP(n)["MoneyInvestmentTurnBegin"]=null;}),
            W=f.W with{
                Before=PE(f.W.Before,n=>{PlayerMinor(n)["MoneyInvestmentLevel"]=0;PlayerMinor(n)["MoneyInvestmentTurnBegin"]=null;}),
                After=PE(f.W.After,n=>{PlayerMinor(n)["MoneyInvestmentLevel"]=0;PlayerMinor(n)["MoneyInvestmentTurnBegin"]=null;})}};
        none=BodyOf(none,none.W.Body.Replace("Money L1 -> L1","Money L0 -> L0"));
        StoppedPatronControls(check,none);
        Check(RunDirect(none).State=="Match","unselected-money-none-both-absent-starts");
        No(none with{Post=PE(none.Post,n=>DP(n)["MoneyInvestmentTurnBegin"]=149)},"inactive-money-date-disagreement");
        No(none with{Post=PE(none.Post,n=>DP(n).AsObject().Remove("MoneyInvestmentTurnBegin"))},"missing-key-not-null");
        No(none with{W=none.W with{Before=PE(none.W.Before,n=>PlayerMinor(n)["MoneyInvestmentTurnBegin"]=-1)}},"negative-view-date");
        Last(n=>DB(n).AsObject().Remove("PatronageReadback"),"no-marker");
        Last(n=>DB(n)["PatronageReadback"]=0,"marker-zero");
        Last(n=>DB(n)["PatronageReadback"]=2,"unknown-protocol");
        Last(n=>DB(n)["PatronageReadback"]="1","marker-string");
        Last(n=>DB(n)["PatronageReadback"]=null,"marker-null");
        Last(n=>DR(n)["Patronage"]=null,"unknown-target-link");
        Last(n=>DR(n)["Patronage"]=false,"boolean-link");
        Last(n=>DP(n)["PersonalNet"]=6,"injected-unpublished-total");
        Last(n=>DS(n)["IsAlive"]=false,"native-dead");
        Last(n=>DS(n).AsObject().Remove("IsAlive"),"native-life-unknown");
        Claim(n=>n["Meta"]!["WorldWrap"]=false,"world-wrap-changed");
        Last(n=>DB(n)["Viewer"]=1,"other-viewer");
        Last(n=>DR(n)["Viewer"]=3,"wrong-major-link");
        Last(n=>DR(n)["Minor"]=5,"wrong-minor-link");
        Last(n=>DB(n)["Relations"]!.AsArray().Add(DR(n).DeepClone()),"duplicate-target");
        Last(n=>{var copy=DR(n).DeepClone();copy["Viewer"]=0;copy["Minor"]=5;DB(n)["Relations"]!.AsArray().Add(copy);},"foreign-other-link");
        Last(n=>{var copy=DR(n).DeepClone();copy["Minor"]=3;DB(n)["Relations"]!.AsArray().Add(copy);},"major-as-peer");
        var nullPeer=f with{Post=PE(f.Post,n=>{var peer=DR(n).DeepClone();peer["Minor"]=6;peer["Patronage"]=null;
            DB(n)["Relations"]!.AsArray().Add(peer);})};
        Check(RunDirect(nullPeer).State=="Match","unselected-minor-null");
        foreach(string name in new[]{"MoneyInvestmentLevel","InfluenceInvestmentLevel"}){
            Last(n=>DP(n)[name]=-1,name+"-negative");
            Last(n=>DP(n)[name]=4,name+"-Count");
            Last(n=>DP(n)[name]="2",name+"-string");
            Last(n=>DP(n)[name]=2.3,name+"-noninteger");
            Last(n=>DP(n)[name]=null,name+"-null");
        }
        foreach(string name in new[]{"MoneyInvestmentTurnBegin","InfluenceInvestmentTurnBegin"}){
            Before(n=>DP(n)[name]=null,name+"-null-active");
            Last(n=>DP(n)[name]=150,name+"-future");
            Last(n=>DP(n)[name]=-1,name+"-negative");
            Last(n=>DP(n)[name]="149",name+"-string");
        }
        Last(n=>DP(n)["PatronageLevelApplied"]=int.MaxValue,"applied-sentinel");
        Last(n=>DP(n)["PatronageLevelApplied"]=-1,"applied-invalid");
        Last(n=>DP(n)["PatronageLevelApplied"]=null,"applied-unknown");
        Last(n=>DP(n)["PatronageLevelApplied"]=2,"applied-is-not-investment");
        var applied=f with{Pre=PE(f.Pre,n=>DP(n)["PatronageLevelApplied"]=5),Post=PE(f.Post,n=>DP(n)["PatronageLevelApplied"]=5),
            W=f.W with{
                Before=PE(f.W.Before,n=>PlayerMinor(n)["PatronageLevelApplied"]=5),
                After=PE(f.W.After,n=>PlayerMinor(n)["PatronageLevelApplied"]=5)}};
        Check(RunDirect(applied).State=="Match","applied-five-independent-of-enum");
        Last(n=>DP(n)["InfluenceInvestmentLevel"]=1,"investment-did-not-change");
        Before(n=>DP(n)["InfluenceInvestmentLevel"]=2,"already-medium");
        Last(n=>DP(n)["MoneyInvestmentLevel"]=2,"wrong-currency");
        Before(n=>DP(n)["MoneyInvestmentTurnBegin"]=131,"money-start-disagrees");
        Last(n=>DP(n)["InfluenceInvestmentTurnBegin"]=148,"wrong-effective-turn");
        Before(n=>DP(n)["InfluenceInvestmentTurnBegin"]=149,"already-current-turn");
        Before(n=>DP(n)["InfluenceInvestmentTurnBegin"]=0,"zero-still-must-match");
        Last(n=>DN(n)["Frame"]=283,"inner-ahead-two");
        Last(n=>DN(n)["Frame"]=281,"inner-same");
        Before(n=>DN(n)["Frame"]=278,"before-no-plus-one");
        Last(n=>n["Frame"]=280,"outer-previous-frame");
        Last(n=>n["Frame"]=282,"outer-next-frame");
        Last(n=>n["Turn"]=150,"next-turn");
        Last(n=>n["Load"]="other","other-save");
        Last(n=>n["Game"]="other","other-game");
        Last(n=>n["One"]=100,"different-scale");
        Last(n=>n["MinorTreatyReadback"]=0,"treaty-absent");
        Last(n=>DN(n)["EconomicReadback"]=0,"economic-absent");
        var seen=Stamp(f.W.After.P("Meta"),"CapturedAtUtc")!.Value;
        var start=Stamp(f.W.Before.P("Meta"),"CapturedAtUtc")!.Value;
        Last(n=>n["Utc"]=seen.AddTicks(1),"one-tick-late");
        Last(n=>n["BeganUtc"]=start,"began-at-input");
        Last(n=>n["BeganUtc"]=start.AddTicks(-1),"began-before-input");
        Last(n=>n["BeganUtc"]=seen.AddTicks(1),"begin-after-end");
        Last(n=>n.AsObject().Remove("Utc"),"no-end");
        Last(n=>n.AsObject().Remove("BeganUtc"),"no-begin");
        Check(RunDirect(f with{Post=PE(f.Post,n=>n["Utc"]=seen)}).State=="Match","finished-exactly-at-capture");
        Last(n=>DN(n)["Balances"]!["InfluenceRate"]=266001,"rate-one-milli");
        Last(n=>DN(n)["Balances"]!["Influence"]=1031000,"false-instant-payment");
        Last(n=>DS(n)["InfluenceNet"]=266001,"visible-net-milli");
        Last(n=>DS(n)["MoneyStock"]=444100,"cash-stock-milli");
        Last(n=>DR(n)["ActiveMask"]=40,"mask-substitution");
        Last(n=>DR(n)["PermissionMask"]=8,"missing-permission");
        Claim(n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=148,"wrong-view-effective-turn");
        Claim(n=>PlayerMinor(n)["HasActiveViewerPatronage"]=false,"inactive-view");
        Claim(n=>PlayerMinor(n)["MyPatronageNetExact"]=4,"no-personal-net-rise");
        Claim(n=>n["Economy"]!["InfluenceStockRaw"]=1040000,"unexpected-deduction");
        RejectAmount("InfluenceNet",276m,"no-rate-change");
        RejectAmount("InfluenceNet",265.999m,"view-rate-one-milli");
        Claim(n=>PlayerMinor(n)["MediumInfluencePatronageCost"]=21,"wrong-target-charge");
        Claim(n=>PlayerMinor(n)["InvestmentTiers"]![4]!["CostExact"]=21,"old-new-price-disagree");
        var fraction=f with{W=f.W with{After=PE(f.W.After,n=>{
            PlayerMinor(n)["MyPatronageNet"]=6.0005m;PlayerMinor(n)["MyPatronageNetExact"]=6.0005m;})}};
        No(fraction,"below-one-native-fixed-unit");
        Ticket(n=>n["OutcomeKind"]=2,"unconfirmed-execution");
        Ticket(n=>n["OrderType"]="OrderEnactTreatyMinorEmpire","treaty-not-investment");
        Ticket(n=>n["PostOrderResponseValue"]=0,"post-invalid");
        No(f with{Tool=PE(f.Tool,n=>n["Observation"]!["ActionIds"]![0]="other")},"unbound-tool");
        No(f with{W=f.W with{Args=PE(f.W.Args,n=>n["level"]="Low")}},"selection-mismatch");
        var conflict=RunDirect(f with{Post=PE(f.Post,n=>DP(n)["InfluenceInvestmentLevel"]=3)});
        Check(conflict.State=="Mismatch" && conflict.Rule=="PatronInvestmentTierOrTurnConflict","comparable-conflict");
        foreach(int major in Enumerable.Range(0,4)){
            foreach(int peer in new[]{4,12}){
                J View(J src)=>PE(src,n=>{n["Meta"]!["EmpireIndex"]=major;PlayerMinor(n)["MinorEmpireIndex"]=peer;});
                J Raw(J src)=>PE(src,n=>{
                    DS(n)["Seat"]=major;DN(n)["Seat"]=major;DB(n)["Viewer"]=major;DR(n)["Viewer"]=major;DR(n)["Minor"]=peer;
                });
                var args=PE(f.W.Args,n=>n["minorId"]=peer);
                var other=f with{
                    W=f.W with{Seat=major,Args=args,Before=View(f.W.Before),After=View(f.W.After),
                        Parameters=PE(f.W.Parameters,n=>n["minorEmpireIndex"]=peer.ToString())},
                    Pre=Raw(f.Pre),Post=Raw(f.Post),Tool=PE(f.Tool,n=>{
                        n["EmpireIndex"]=major;n["Observation"]!["EmpireIndex"]=major;n["ArgumentsJson"]=args.GetRawText();
                    })};
                other=BodyOf(other,f.W.Body.Replace("minorId=4","minorId="+peer));
                Check(RunDirect(other)==good,"bound-seat-"+major+"-minor-"+peer);
                No(other with{Post=PE(other.Post,n=>DR(n)["Viewer"]=(major+1)%4)},"confused-deputy-"+major+"-minor-"+peer);
            }
        }
        var nonselected=f with{Post=PE(f.Post,n=>{
            var extra=DR(n).DeepClone();extra["Minor"]=12;extra["ActiveMask"]=4;extra["PermissionMask"]=32;
            extra["Patronage"]=new JsonObject{["MoneyInvestmentLevel"]=2,["InfluenceInvestmentLevel"]=3,
                ["MoneyInvestmentTurnBegin"]=131,["InfluenceInvestmentTurnBegin"]=138,["PatronageLevelApplied"]=5};
            DB(n)["Relations"]!.AsArray().Insert(0,extra);
        })};
        Check(RunDirect(nonselected)==good,"other-peer-not-target");
        var duplicateJson=Parse(f.Post.GetRawText().Replace("\"PatronageReadback\":1","\"PatronageReadback\":1,\"PatronageReadback\":1"));
        No(f with{Post=duplicateJson},"duplicate-version-key");
        var zero=f with{Pre=PE(f.Pre,n=>DP(n)["InfluenceInvestmentTurnBegin"]=0),
            W=f.W with{Before=PE(f.W.Before,n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=0)}};
        Check(RunDirect(zero)==good,"matched-zero-start");
        var stale=f with{Pre=PE(f.Pre,n=>DP(n)["InfluenceInvestmentTurnBegin"]=149),
            W=f.W with{Before=PE(f.W.Before,n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=149)}};
        No(stale,"both-already-effective-before");
        var coincident=f with{Post=PE(f.Post,n=>DP(n)["InfluenceInvestmentTurnBegin"]=148),
            W=f.W with{After=PE(f.W.After,n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=148)}};
        No(coincident,"both-predate-order");
        foreach(int delta in new[]{-1,1,10000}){
            var modified=f with{Post=PE(f.Post,n=>{
                DS(n)["InfluenceNet"]=266000+delta;DN(n)["Balances"]!["InfluenceRate"]=266000+delta;
            }),W=f.W with{After=PE(f.W.After,n=>{
                n["Economy"]!["InfluenceNet"]=266m+delta/1000m;
                n["Economy"]!["InfluenceNetExact"]=266m+delta/1000m;
            })}};
            No(modified,"both-wrong-charge-"+delta);
        }
        var debit=f with{Post=PE(f.Post,n=>{
            DS(n)["InfluenceStock"]=1031000;DN(n)["Balances"]!["Influence"]=1031000;
        }),W=f.W with{After=PE(f.W.After,n=>{
            n["Economy"]!["InfluenceStock"]=1031;n["Economy"]!["InfluenceStockExact"]=1031;
            n["Economy"]!["InfluenceStockRaw"]=1031000;
        })}};
        No(debit,"both-show-immediate-debit");
    }
    // Stopping an existing investment with negative net gold. A missing
    // activation date is different from the explicit null of an inactive level.
    private static void StoppedPatronControls(Action<bool,string> test,PatronCase neutral)
    {
        void Check(bool ok,string tag)=>test(ok,"Patron.Stop."+tag);
        void Bad(PatronCase example,string tag)=>Check(RunDirect(example).State!="Match",tag);
        J View(J raw,bool after)=>PE(raw,n=>{
            void Value(JsonNode e,string key,decimal value){e[key]=value;e[key+"Exact"]=value;}
            var r=PlayerMinor(n);
            r["InfluenceInvestmentLevel"]=after?0:2;
            if(after)r["InfluenceInvestmentTurnBegin"]=null;else r["InfluenceInvestmentTurnBegin"]=146;
            Value(r,"MyPatronageNet",after?0m:4m);
            foreach(var item in r["InvestmentTiers"]!.AsArray()){
                string currency=item!["Currency"]!.GetValue<string>(),tier=item["Tier"]!.GetValue<string>();
                int cost=(currency=="Money"?12:8)*(tier=="Low"?1:tier=="Medium"?2:4);
                Value(item,"Cost",cost);r[tier+currency+"PatronageCost"]=cost;
            }
            var e=n["Economy"]!;
            Value(e,"MoneyNet",-16.75m);Value(e,"InfluenceNet",after?26:10);
        });
        J Observe(J raw,bool after)=>PE(raw,n=>{
            var r=DP(n);r["InfluenceInvestmentLevel"]=after?0:2;
            if(after)r["InfluenceInvestmentTurnBegin"]=null;else r["InfluenceInvestmentTurnBegin"]=146;
            DS(n)["MoneyNet"]=-16750;DN(n)["Balances"]!["EconomyRate"]=-16750;
            DS(n)["InfluenceNet"]=after?26000:10000;DN(n)["Balances"]!["InfluenceRate"]=after?26000:10000;
        });
        var arg=PE(neutral.W.Args,n=>n["level"]="None");
        var w=neutral.W with{Args=arg,Parameters=PE(neutral.W.Parameters,n=>n["investment"]="None"),
            Before=View(neutral.W.Before,false),After=View(neutral.W.After,true)};
        const string core="SUCCESS: Patronage minorId=4 | Money L0 -> L0, Influence L2 -> L0, MyPatronageNet=+4.0 -> 0.0/t.";
        var f=BodyOf(neutral with{W=w,Tool=PE(neutral.Tool,n=>n["ArgumentsJson"]=arg.GetRawText()),
            Pre=Observe(neutral.Pre,false),Post=Observe(neutral.Post,true)},core);
        var x=RunDirect(f);
        Check(x==new InvestmentRun("Match","OwnInfluenceStoppedNoStartAndEmpireNet","Match","Match",true),"exact");
        const string release=" Influence investment stopped. Cost per turn 16 -> 0. Observed empire net 10 -> 26 per turn, stock 1041 -> 1041. Applied patronage tier 1 -> 1.";
        Check(RunDirect(BodyOf(f,core+release))==x,"with-context");
        foreach(var wrong in new[]{release.Replace("stopped","active from T149"),release.Replace("16 -> 0","0 -> 16"),
            release.Replace("1041 -> 1041","1041 -> 1057"),release.Replace("10 -> 26","10 -> 10"),
            release.Replace("1 -> 1.","1 -> 0."),release+release}){
            Check(RunDirect(BodyOf(f,core+wrong)) is {State:"Match",Specific:false,Feedback:"Mismatch"},
                "wrong-stop-"+Digest(wrong)[..7]);
        }
        var historical=f with{Pre=PE(f.Pre,n=>{
            DB(n).AsObject().Remove("PatronageReadback");DR(n).AsObject().Remove("Patronage");})};
        Check(RunDirect(historical).State=="ContextOnly","old-reader");
        void RejectView(Action<JsonNode> edit,string reason)=>Bad(f with{W=f.W with{After=PE(f.W.After,edit)}},reason);
        void RejectRead(Action<JsonNode> edit,string reason)=>Bad(f with{Post=PE(f.Post,edit)},reason);
        RejectView(n=>PlayerMinor(n).AsObject().Remove("InfluenceInvestmentTurnBegin"),"no-date-key");
        RejectView(n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=0,"zero-date");
        RejectView(n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=-1,"sentinel-date");
        RejectView(n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=149,"new-start");
        RejectView(n=>PlayerMinor(n)["InfluenceInvestmentLevel"]=1,"retained");
        RejectView(n=>PlayerMinor(n)["MoneyInvestmentLevel"]=1,"currency-shift");
        RejectView(n=>PlayerMinor(n)["PatronageLevelApplied"]=0,"changed-relationship");
        RejectView(n=>PlayerMinor(n)["MyPatronageStockExact"]=0,"lost-balance");
        RejectView(n=>PlayerMinor(n)["MyPatronageShareExact"]=0m,"changed-share");
        RejectView(n=>PlayerMinor(n)["MyPatronageNetExact"]=1m,"wrong-net");
        RejectView(n=>{PlayerMinor(n)["MyPatronageNetExact"]=1m;PlayerMinor(n)["MyPatronageNet"]=1m;},"future-rate");
        RejectView(n=>n["Economy"]!["InfluenceNet"]=25,"wrong-income");
        RejectView(n=>n["Economy"]!["InfluenceStockRaw"]=1045000,"wrong-wallet");
        RejectView(n=>n["Economy"]!["MoneyNet"]=16.75m,"wrong-sign");
        RejectView(n=>n["Economy"]!["MoneyNetExact"]=-16.7501m,"fractional-cent");
        RejectView(n=>n["Economy"]!.AsObject().Remove("MoneyNetExact"),"unknown-rate");
        RejectRead(n=>DP(n).AsObject().Remove("InfluenceInvestmentTurnBegin"),"missing-target-date");
        RejectRead(n=>DP(n)["InfluenceInvestmentTurnBegin"]=0,"stray-native-time");
        RejectRead(n=>DP(n)["InfluenceInvestmentLevel"]=2,"old-native-level");
        RejectRead(n=>DP(n)["MoneyInvestmentLevel"]=1,"native-other-currency");
        RejectRead(n=>DP(n)["PatronageLevelApplied"]=0,"native-applied");
        RejectRead(n=>DN(n)["Balances"]!["EconomyRate"]=16750,"native-income-sign");
        RejectRead(n=>DS(n)["InfluenceNet"]=10000,"native-rate");
        Bad(f with{W=f.W with{Parameters=PE(f.W.Parameters,n=>n["investment"]="Low")}},"wrong-command");
        Bad(f with{W=f.W with{Before=PE(f.W.Before,n=>PlayerMinor(n)["InfluenceInvestmentLevel"]=0)}},"stopped-already");
        Bad(f with{W=f.W with{Before=PE(f.W.Before,n=>PlayerMinor(n)["InfluenceInvestmentTurnBegin"]=149)}},"same-turn");
        var falseText=RunDirect(BodyOf(f,core.Replace("L2 -> L0","L2 -> L1")));
        Check(falseText.State=="Match" && !falseText.Specific && falseText.Feedback=="Mismatch","wrong-confirmation");
        foreach(string mode in new[]{"unregistered","missing-post","stale-previous","later-overlap","corrupt-digest","swapped-record"})
            Check(RunDirect(f,mode).State!="Match","timing-"+mode);
    }
}
