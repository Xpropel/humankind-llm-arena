using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Pure DTOs, local JSON serialisation, the production budget estimator and existing capture helpers.
// No model, game, notebook storage or file inputs.
public static class R280TwoNoteTests
{
    private static DateTimeOffset At(int s)=>DateTimeOffset.UnixEpoch.AddSeconds(s);
    private static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",
        ReasoningEffort="max",RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
    private static EmpireCompleteHumanView Page(int n)=>new(){
        Meta=new(){EmpireIndex=1,EmpireGuid=79,NumberOfMajorEmpires=4,GameId="game",LoadId="load",WorldWidth=76,
            WorldHeight=43,Turn=n==4?63:62,SandboxFrame=12+3*n,SeatObservationSequence=24+n,
            CapturedAtUtc=At(n*10+1),BridgeVersion="0.6.20",IsAlive=true,IsReady=false},
        Map=new(){HexTilesIncluded=true}};

    private const string Gap=" … [full: view_panel(tab=notes)] … ";
    private static readonly MethodInfo Prepare=typeof(ThreeFragmentOpening).GetMethod("Prepare",
        BindingFlags.NonPublic|BindingFlags.Instance)!;
    private static string Render(EmpireStrategicNotebookDto b,PromptBudgetPolicy p)=>
        StrategicNotebookPromptRenderer.RenderForPrompt(b,PromptVerbosity.Full,p);
    private static string Plain(EmpireStrategicNotebookDto book,EmpireCompleteHumanView current,PromptBudgetPolicy p,string layer)=>
        (string)typeof(StrategicNotebookPromptRenderer).GetMethod("FillPreviousChronicle",
            BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[book,current,p,true,0,layer,90000L])!;

    private static bool Example(string edit)
    {
        string one=new('a',273),two=new('b',337),end=new('s',296);
        switch(edit){
            case "Duplicate":two=one;break;
            case "Prefix":end="[T62] "+end;break;
            case "RawBreak":end=end[..100]+"\n"+end[100..];break;
            case "Surrogates":
                two=two[..20]+"\U0001F642"+two[22..291]+"\U0001F642"+two[293..];
                end=end[..246];break;
            case "Punctuation":two=two[..120]+"; own | Summary: literal "+two[120..];break;
            case "Boundary":two=two[..52];break;
            case "Fits":two=two[..51];break;
            case "Storage":end=new string('s',1770);break;
            case "Overflow":end=new string('s',1771);break;
        }
        if(edit.StartsWith("Marker:",StringComparison.Ordinal))two=two[..100]+edit[7..]+two[100..];
        bool tagged=edit.StartsWith("Label/",StringComparison.Ordinal);
        if(tagged){
            const string label="T62: ";
            one=label+one[5..];two=label+two[5..];end=label+end[5..];
            switch(edit){
                case "Label/MissingFirst":one=one[5..];break;
                case "Label/MissingSecond":two=two[5..];break;
                case "Label/MissingEnd":end=end[5..];break;
                case "Label/WrongTurn":two="T61: "+two[5..];break;
                case "Label/WrongAll":one="T63: "+one[5..];two="T63: "+two[5..];end="T63: "+end[5..];break;
                case "Label/Nested":two=label+two;break;
                case "Label/NestedForeign":two=label+"[T61] "+two[5..];break;
                case "Label/Bracket":two="[T62] "+two[5..];break;
                case "Label/Lower":two="t62: "+two[5..];break;
                case "Label/Space":two=label+" "+two[5..];break;
                case "Label/Ordinal":two="T062: "+two[5..];break;
                case "Label/NoSpace":two="T62:"+two[5..];break;
                case "Label/EndBreak":end=end[..45]+"\n"+end[45..];break;
                case "Label/EndRetag":end=label+end;break;
                case "Label/WrongEnd":end="T61: "+end[5..];break;
                case "Label/Quoted":two=two[..100]+"[Earlier queue result"+two[121..];break;
                case "Label/Literal":two=two[..101]+"T62: "+two[106..];break;
                case "Label/PlainSource":one=one[5..];two=two[5..];end=end[5..];break;
            }
        }
        var v=Page(4);
        var b=new EmpireStrategicNotebookDto{EmpireIndex=1,GameId="game",LoadId="load",LastUpdatedTurn=62,
            CityAndEconomyPlan="Build",DiplomacyAndMilitaryLedger="Current",PinnedMilestones=["[T62] milestone"]};
        foreach(string text in new[]{one,two})EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b,62,text,false);
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b,62,end,true);
        v.MemoryScratchpad=new(){EmpireIndex=1,UpdatedTurn=62,StrategicGoals="[CITIES] Build",
            GrudgeAndPromiseLedger="Current",RecentTurnNotes=["[T62] "+one,"[T62] "+two]};
        if(edit=="Label/MirrorMissing")v.MemoryScratchpad.RecentTurnNotes[1]="[T62] "+two[5..];
        if(edit=="Label/MirrorWrong")v.MemoryScratchpad.RecentTurnNotes[1]="[T62] T63: "+two[5..];
        if(edit=="Label/MirrorTwice")v.MemoryScratchpad.RecentTurnNotes[0]="[T62] T62: "+one;
        if(edit=="Label/NoLabelsInPad")v.MemoryScratchpad.RecentTurnNotes=["[T62] "+one[5..],"[T62] "+two[5..]];
        if(edit=="Label/PlainSource")v.MemoryScratchpad.RecentTurnNotes=["[T62] T62: "+one,"[T62] T62: "+two];
        var bank=new NoteWindowHistory();var profile=Profile();
        var writer=bank.Begin(true,1,62,profile,Page(0))!;
        static LlmToolCall Save(string note,string id)=>new(){Name="save_notes",Id=id,
            ArgumentsJson=JsonSerializer.Serialize(new{note})};
        var gate=new LlmToolCall{Name="end_turn",Id="exit",ArgumentsJson=JsonSerializer.Serialize(new{summary=end})};
        for(int i=1;i<=2;i++){
            bool final=i==2;
            var page=Page(i);
            int round=final?20:9;
            var note=Save(final?two:one,final?"two":"one");
            var reply=new LlmStreamCallResult{Succeeded=true,ToolCalls=final ? [note,gate] :
                [new(){Name="city_queue",Id="earlier"},note]};
            var hashes=ProviderToolReceipt.Digests(reply);
            if(edit=="WrongDigest" && final)hashes[0]=new string('F',64);
            var audit=new LlmCallAuditRecord{EmpireIndex=1,Turn=62,Round=round,CallIndexWithinTurn=edit=="WrongIndex"?round+1:round,SubPhase=1,SubPhaseIndex=1,
                PhaseKind=edit=="WakeSource"?"WakeUp":"Interactive",Attempts=edit=="Retry"?2:1,Succeeded=true,
                ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,StreamRequested=edit=="Stream",FinishReason="tool_calls",CallSequence=i*10,
                TimestampUtc=At(i*10),RequestSha256=new string('A',64),RequestedModel=profile.Model,
                ServedModel=profile.Model,ReturnedToolDigests=hashes,ActiveTools=["city_queue","save_notes","end_turn"],
                BudgetCheck=new("EqualBudgetResearch",570784,393216,1000000,250,null,100,null)};
            writer.Bind(audit,reply);
            const string action="update_strategic_scratchpad";
            var cmd=new GameActionCommandDto{ActionId=note.Id,ActionType=action,
                Parameters=new(){{"turnNote",edit=="WrongArgument"?"unrelated":final?two:one}}};
            var mirror=new GameActionResultDto{ActionId=note.Id,ActionType=action,Succeeded=edit!="FailedMirror",
                OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder"};
            var result=new ToolProcessOutcome(true,"ok",[(cmd,mirror)],page);
            var row=new ToolCallAuditLine{Turn=62,EmpireIndex=1,Round=round,ProviderCallSequence=i*10,
                TimestampUtc=At(i*10+2),ToolName=note.Name,ToolCallId=note.Id,ArgumentsJson=note.ArgumentsJson,
                Succeeded=true,OrderRows=1,PendingVerification=edit=="Pending",
                ReceiptId=final && edit!="DuplicateReceipt"?new string('1',32):new string('2',32),
                Delivery=ToolDeliveryProof.Capture("ok",1,62,page,page),
                Observation=PlayerOrderObservation.Capture(1,62,page,result)};
            if(edit=="NoSlot" && final)continue;
            writer.Save(row,page,result);
        }
        var release=Page(edit=="StaleGate"?2:3);
        var close=new ToolCallAuditLine{Turn=62,EmpireIndex=1,Round=20,ProviderCallSequence=20,
            TimestampUtc=At(32),ToolName=gate.Name,ToolCallId=gate.Id,ArgumentsJson=gate.ArgumentsJson,
            Succeeded=true,IsEndTurnGate=true,GateDecision=new(1,"Interactive",true,0,[]),
            DegradedSoftGatePass=edit=="Soft",Delivery=ToolDeliveryProof.Capture("ok",1,62,release,release)};
        if(edit=="OtherGate")close.ToolCallId="different";
        if(edit=="ClockConflict")release.Meta.SeatObservationSequence=28;
        if(edit=="Overtaken")bank.Begin(true,1,62,profile,Page(0));
        if(edit!="NoGate")writer.Close(close,release,edit=="OtherSummary"?"different":end);
        switch(edit){
            case "Profile":profile=Profile();break;
            case "OtherRun":bank=new();break;
            case "OtherGame":v.Meta.GameId="other";break;
            case "OtherLoad":v.Meta.LoadId="other";break;
            case "Guid":v.Meta.EmpireGuid++;break;
            case "Seat":v.Meta.EmpireIndex++;break;
            case "Old":v.Meta.Turn++;break;
            case "Stale":v.Meta.CapturedAtUtc=At(32);break;
            case "SameObservation":v.Meta.SeatObservationSequence=release.Meta.SeatObservationSequence;break;
            case "AlreadyReady":v.Meta.IsReady=true;break;
            case "Dead":v.Meta.IsAlive=false;break;
            case "Missing":v.UnavailableSections.Add("Memory");break;
            case "PriorChronicle":b.TurnChronicle.Insert(0,"[T61] previous");break;
            case "PriorPad":v.MemoryScratchpad.RecentTurnNotes.Insert(0,"[T61] previous");break;
            case "OtherBook":b.LoadId="wrong";break;
            case "OtherBookSeat":b.EmpireIndex=0;break;
            case "OtherPad":v.MemoryScratchpad.EmpireIndex=0;break;
            case "OldPad":v.MemoryScratchpad.UpdatedTurn--;break;
            case "DifferentGoals":v.MemoryScratchpad.StrategicGoals="wrong";break;
            case "HiddenMirror":v.MemoryScratchpad.RecentTurnNotes[1]=v.MemoryScratchpad.RecentTurnNotes[1].Replace("bbb","ZZZ");break;
            case "HiddenRow":b.TurnChronicle[0]=b.TurnChronicle[0][..400]+"X"+b.TurnChronicle[0][401..];break;
            case "ForgedTriple":
                b.CurrentTurnFragments[1]=two[..100]+"X"+two[101..];
                v.MemoryScratchpad.RecentTurnNotes[1]="[T62] "+b.CurrentTurnFragments[1];
                b.TurnChronicle[0]=b.TurnChronicle[0].Replace(two,b.CurrentTurnFragments[1]);break;
            case "Mixed":b.CurrentTurnFragments.Reverse();break;
            case "Cut":b.ShortenedChronicleTurn=62;break;
            case "EarlierBatch":b.FinalBatch=[new(62,1,19,"city_queue",1)];break;
            case "SecondUse":bank.Begin(true,1,63,profile,v);break;
        }
        var p=PromptBudgetPolicy.FromExplicitEffectiveInputTokens(570784);
        if(edit=="Small")p=PromptBudgetPolicy.Legacy80K;
        if(edit=="LayerBudget")p=p with {MaxL4TotalChars=120};
        string layer=Render(b,p),raw=b.TurnChronicle[^1];
        if(edit=="" && (raw.Length!=926 || !layer.EndsWith("- "+raw[..302]+Gap+raw[^303..],StringComparison.Ordinal)
            || Plain(b,v,p,layer)!=layer))throw new InvalidOperationException("Ordinary triple changed");
        if(edit=="Surrogates" && !layer.EndsWith(raw[..301]+Gap+raw[^302..],StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid surrogate fixture");
        var pass=bank.Begin(edit!="Wake",1,63,profile,v);
        if(pass?.Offer is not {} offer || !pass.Fresh(v))return false;
        long outside=edit=="NoRoom"?long.MaxValue:90000;
        Prepare.Invoke(offer,[b,v,p,true,edit=="Guard"?1:0,edit=="LayerTamper"?layer+" ":layer,outside]);
        if(edit=="LateLoad")v.Meta.LoadId="replaced";
        if(edit=="LateClock")v.Meta.SeatObservationSequence++;
        if(edit=="LateMirror")v.MemoryScratchpad.RecentTurnNotes.Reverse();
        string nl=Environment.NewLine;
        string prefix="## [L2.4] all queues"+nl+"## [L3.1] all messages"+nl;
        if(edit=="Title")prefix="## [L4] "+prefix;
        string suffix=tagged?"\n[Own moves T62, checked at T63 E1 F24]\nArmy 7 at (1,2). At the selected tile. GoTo inactive.\nDo not repeat move_army to check progress.\n":nl+"unchanged footer";
        string assembled=prefix+layer+nl,user=assembled+suffix;
        string old=assembled,sent=user;
        int offset=edit=="Receipt"?assembled.Length:user.Length;
        int oldOffset=offset;
        var tokens=new PromptTokenBreakdownDto{Turn=63,EmpireIndex=1,TotalChars=assembled.Length};
        var report=PromptBudget.Measure(assembled);
        report.TargetUserPromptCharsOverride=p.TargetUserPromptChars;
        report.SoftBudgetCharsOverride=edit=="FooterFit"?user.Length+286:
            edit=="FooterOver"?user.Length+285:p.SoftBudgetChars;
        var before=report;
        var messages=new List<LlmChatMessage>{new(){Role="system",Content="S"},new(){Role="user",Content=user}};
        var policy=new EmpireTurnToolSession.SessionBudgetResolution(p,393216,edit=="Wire"?5:570784,"EqualBudgetResearch");
        bool applied=EmpireTurnToolSession.AcceptNotes(offer,v,profile,policy,1000000,
            [new{type="function",function=new{name="view_panel"}}],messages,ref assembled,ref user,ref offset,tokens,ref report);
        if(Render(b,p)!=layer || messages[1].Content!=user || messages[0].Content!="S")throw new InvalidOperationException("Mutation");
        if(!applied){
            if(old!=assembled || user!=sent || offset!=oldOffset || !ReferenceEquals(report,before) ||
                tokens.TotalChars!=old.Length)throw new InvalidOperationException("Partial commit");
            return false;
        }
        if(!assembled.EndsWith("- "+raw+nl,StringComparison.Ordinal) || !assembled.StartsWith(prefix,StringComparison.Ordinal) ||
           user!=assembled+suffix || offset!=user.Length || tokens.TotalChars!=assembled.Length ||
           tokens.TotalEstimatedTokens!=ManualRepository.EstimateTokens(assembled) || report.TotalChars!=assembled.Length ||
           report.GetSectionChars("L4")-before.GetSectionChars("L4")!=assembled.Length-old.Length ||
           report.GetSectionChars("L2.4")!=before.GetSectionChars("L2.4") ||
           report.GetSectionChars("L3.1")!=before.GetSectionChars("L3.1") ||
           (edit=="" && assembled.Length-old.Length!=286))throw new InvalidOperationException("Accounting");
        if(tagged && (raw.Length!=911 || !layer.EndsWith(raw[..302]+Gap+raw[^303..],StringComparison.Ordinal) ||
            assembled.Length-old.Length!=271 || raw!="[T62] "+one[5..]+"; "+two[5..]+" | Summary: "+end[5..]))
            throw new InvalidOperationException("Label accounting");
        return true;
    }
    public static int Tagged()
    {
        int n=0;
        foreach(string edit in new[]{"Exact","Literal","MissingFirst","MissingSecond","MissingEnd",
            "WrongTurn","WrongAll","Nested","NestedForeign","Bracket","Lower","Space","Ordinal","NoSpace",
            "EndBreak","EndRetag","WrongEnd","Quoted","MirrorMissing","MirrorWrong","MirrorTwice",
            "NoLabelsInPad","PlainSource"}){
            n++;
            if(Example("Label/"+edit)!=(edit is "Exact" or "Literal"))
                throw new InvalidOperationException("TaggedNotes280 #"+n);
        }
        return n;
    }
    public static int Run()
    {
        int n=0;
        void Check(string key,bool expected=false){
            if(Example(key)!=expected)throw new InvalidOperationException("TwoNotes280 #"+(n+1)+" "+key);
            n++;
        }
        foreach(string yes in new[]{"","Surrogates","Punctuation","Boundary","Storage","FooterFit"})Check(yes,true);
        foreach(string no in new[]{"Duplicate","Fits","Overflow","WrongDigest","WakeSource","Retry","WrongArgument",
            "FailedMirror","Pending","DuplicateReceipt","NoSlot","OtherGate","ClockConflict","Overtaken","NoGate",
            "OtherSummary","Profile","OtherRun","OtherGame","OtherLoad","Guid","Seat","Old","Stale","SameObservation",
            "AlreadyReady","Dead","Missing","OtherBook","OtherBookSeat","OtherPad","OldPad","DifferentGoals",
            "HiddenMirror","HiddenRow","ForgedTriple","Mixed","Cut","EarlierBatch","SecondUse","Small","LayerBudget",
            "NoRoom","Guard","LayerTamper","Receipt","FooterOver","Wire","LateLoad","LateClock","LateMirror",
            "StaleGate","Stream","Prefix","RawBreak","WrongIndex","Title","PriorChronicle","PriorPad"})Check(no);
        foreach(string marker in new[]{"[Prior buyout T","[Prior procession T","[Past own attack T","[Final batch ",
            "[Expired panel reads]","[Own moves T","[Earlier own action T","[Earlier own counter T",
            "[Earlier agreement result","[Earlier battle result","[Earlier queue result","[Storage notice ",
            "[section truncated",Gap,"## [L4]","<!-- LAYER","\u2028","\u2029","\u0001",
            "InvalidToolBatch","Previous Turn Unresolved Tool Errors","Your previous action receipts"})Check("Marker:"+marker);
        return n;
    }
}
