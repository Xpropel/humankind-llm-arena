using System.Text;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Purely synthetic verified source, ledger and envelope. No data-loading functions.
    static void ProcessionOpeningControls(Action<bool,string> check)
    {
        string At(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
        var source=new ProcessionOrigin(12,0,11,3,"17",11,3,"5",10,8,false,7,8,
            new RetiredStamp(10,9,DateTimeOffset.UnixEpoch.AddSeconds(10)),DateTimeOffset.UnixEpoch.AddSeconds(11),60,100,40,2);
        const string line="[Prior procession T12 E0 F7 O8] City 17 showed a running procession (2/2t). Quote 60 Money. Treasury then 100 -> 40. T13 F13 O10: T12 status still listed (1/2t). Do not resubmit.";
        const string end="- _Soft target: \u0060~2000\u0060 chars per section (omitted fields stay intact). Same-turn \u0060save_notes.note\u0060 and "+
            "\u0060end_turn.summary\u0060 automatically merge into one deduplicated \u0060[T{turn}]\u0060 chronicle entry; full notebook incl. every pin & chronicle entry: \u0060view_panel(tab=\"notes\")\u0060._";
        const string layer="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->\n"+
            "## [L4] Persistent Cross-Turn Strategic Memory Notebook (\u0060save_notes\u0060 — Last Updated Turn \u006012\u0060)\n"+
            "- [Final batch T12 E0] city_admin verified=1 F7. Prior observations only. Check the current state for arrival and completion.\n"+
            end+"\n\n### [L4.1] Synthetic";
        string text="Earlier\n"+line+"\n"+layer;
        J Base()=>FlagJson(new{Meta=new{Turn=13,EmpireIndex=0,EmpireGuid=5,GameId="g",LoadId="l",NumberOfMajorEmpires=4,
            WorldWidth=10,WorldHeight=8,WorldWrap=false,BridgeVersion="0.6.20",IsAlive=true,IsReady=false,
            SandboxFrame=13,SeatObservationSequence=10,CapturedAtUtc=At(12)},UnavailableSections=Array.Empty<string>(),
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=11,Column=1,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"}},
                ExploredTerritories=new[]{new{TerritoryIndex=3,OwnerEmpireIndex=0,IsOwnedByCity=true,Claimed=true,SettlementGuid=17,
                    SettlementCenterTileIndex=11,SettlementStatus="City"}}},
            Settlements=new[]{new{Status="City",SettlementGuid=17,TileIndex=11,Column=1,Row=1,MainTerritoryIndex=3,
                AttachedTerritoryIndices=new[]{3},ActiveStatuses=new[]{new{DefinitionName="Status_Settlement_Procession",State="Running",
                    TurnWhenApplied=12,InitialDuration=2,RemainingTurns=1}}}}});
        var manifest=FlagJson(new{GameId="g",LastLoadId="l",Status="Completed",RedactedConfig=new{
            DefaultModelProfile=new{ProviderName="XS",Model=RelayModel,Stream=false,ParallelToolCalls=true,RequireServedModelMatch=true}}});
        void Case(string code,string? content=null,Action<JsonNode>? mutate=null)
        {
            var v=Base();if(mutate!=null)v=FlagEdit(v,mutate);
            J Document(string user)=>FlagJson(new{model=RelayModel,stream=false,messages=new object[]{
                new{role="system",content=code=="system"?line:"synthetic"},new{role="user",content=user}}});
            var old=Document("first");var next=Document(content??text);
            J Call(J doc,bool later)
            {
                int r=later?1:3;string raw=doc.GetRawText();
                return FlagJson(new{Turn=later?13:12,EmpireIndex=0,CallSequence=later?15:11,Round=r,CallIndexWithinTurn=r,
                    SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",TimestampUtc=At(later?13:1),ParseSucceeded=true,
                    Succeeded=true,WireMatches=true,HttpStatusCode=200,FinishReason="tool_calls",SseChunkCount=0,StreamRequested=false,
                    ServedModel=RelayModel,RequestedModel=RelayModel,PromptTokens=10,CompletionTokens=2,ReturnedToolDigests=new[]{Digest("tool")},
                    PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),PriorConnectionFailures=new Dictionary<string,string>(),
                    TotalElapsedMs=10,Attempts=1,CompactionApplied=code=="compressed",ContinuationChars=0,RequestSha256=Digest(raw),
                    BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)}});
            }
            var a=Call(old,false);var b=Call(next,true);
            J[] stream=code=="missing"?[a]:code=="skip"?[a,FlagJson(new{Turn=12,EmpireIndex=0,CallSequence=13}),b]:[a,b];
            var trial=new Trial(new TransitControl([],[]),stream,manifest);
            foreach(var call in new[]{a,b}){
                int s=call.I("CallSequence");
                trial.transitProviders.Add(s);trial.mixedChecks.Add(new(s,0,"RemoteHttp",true,true,true,true,code!="unverified"));
                trial.NoteWireSize(call,s==11?old:next);
            }
            trial.expectedPlayers.Add((12,0));trial.expectedPlayers.Add((13,0));
            trial.openings[(13,0)]=13;trial.signOpeningHashes[(13,0)]=Digest(v.GetRawText());
            if(code!="unreleased")trial.gateProofs.Add(new(12,0,1,1,1,"Linked",[new(11,1,"Interactive",3,10,9,
                "FrameAndObservation",0,"GateDecision","a","b")]));
            foreach(string key in new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"})
                trial.CheckValue("TurnRelease",12,0,0,1,key,"1","1");
            foreach(string key in new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"})
                trial.CheckValue("TurnTransition",12,-1,0,1,key,"1","1");
            foreach(string key in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
                    "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                trial.CheckValue("SeatToPrompt",13,0,1,13,key,"1","1");
            var x=new Outcome(12,0,3,11,0,"settlement_procession","city_admin",7,"Match","Unverified","LastBatch","LastBatch",
                true,0,0,0,4,null,null);
            trial.outcomes.Add(x);
            if(code!="unsigned")trial.processionOrigins.Add(source);
            if(code=="ambiguous")trial.processionOrigins.Add(source);
            var prior=trial.checks.ToArray();
            var report=FlagJson(trial.ProcessionOpenings(_=>next,(_,_,_,_,_,_)=>v,()=>code=="resumed"));
            var state=report.List("Rows").Single().S("State");
            check(state==(code=="good"?"FirstRequestAndOpeningAgree":code=="missing"?"NoFollowingSeatRequest":"Unknown") &&
                report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && trial.checks.SequenceEqual(prior) &&
                !trial.Specific(x) && !trial.DetailedNext(x) && !report.GetRawText().Contains(line,StringComparison.Ordinal),
                "ProcessionOpening."+code);
        }
        foreach(string key in new[]{"good","missing","system","skip","compressed","unverified","unreleased","resumed","unsigned","ambiguous"})Case(key);
        Case("no-tag","Earlier\n"+layer);
        Case("in-notes","Earlier\n"+layer+"\n"+line);
        Case("duplicate",text+"\n"+line);
        Case("changed",text.Replace("100 -> 40","100 -> 41"));
        Case("count",text.Replace("verified=1 F7","verified=2 F7"));
        Case("source-clock",text.Replace(" O8]"," O7]"));
        Case("missing-observation",text.Replace(" O10:",":"));
        Case("same-frame",mutate:n=>n["Meta"]!["SeatObservationSequence"]=11);
        Case("load",mutate:n=>n["Meta"]!["LoadId"]="different");
        Case("seat",mutate:n=>n["Meta"]!["EmpireIndex"]=1);
        Case("epoch",mutate:n=>n["Meta"]!["EmpireGuid"]=6);
        Case("utc",mutate:n=>n["Meta"]!["CapturedAtUtc"]=At(11));
        Case("fog",mutate:n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
        Case("new-city",mutate:n=>n["Settlements"]![0]!["SettlementGuid"]=19);
        Case("renewal",mutate:n=>n["Settlements"]![0]!["ActiveStatuses"]![0]!["TurnWhenApplied"]=13);
        Case("ended",mutate:n=>n["Settlements"]![0]!["ActiveStatuses"]![0]!["State"]="TimedOut");
    }
}
