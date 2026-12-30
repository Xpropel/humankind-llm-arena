using static Source;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    static void ChoiceEffectControls(Action<bool,string> check)
    {
        void C(bool ok,string name)=>check(ok,"ChoiceEffect."+name);
        const string chosen="Civilization_Era3_One",other="Civilization_Era3_Two";
        const string reserved="Your unconfirmed culture reservation.";
        const string gallery="Next-era gallery. Availability and reservation are shown in the culture panel. Menu status LockedByEra.";
        string Utc(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
        J View(int n)=>FlagJson(new{Meta=new{Turn=8,EmpireIndex=0,IsAlive=true,SandboxFrame=n,SeatObservationSequence=n-10,
            CapturedAtUtc=Utc(n),GameId="G",LoadId="L"},UnavailableSections=Array.Empty<string>(),
            EraAndCulture=new{HasNextFactionCatalog=true,CurrentFactionName="Civilization_Era2_Current",
                HistoricalFactionNames=new[]{"Civilization_Era1_Old"},
                NextFactionChoice=new{NextFactionName=chosen,IsChosen=true,IsConfirmed=false,FirstObservedPendingTurn=8},
                NextEraCultureOptions=new[]{new{FactionName=chosen,Status="LockedByYou",IsAvailable=false},
                    new{FactionName=other,Status="LockedByEra",IsAvailable=false}}}});
        J a=View(100),b=View(120);
        string Body(string id,string help)=>$"[Panel input T8 E0 F110]\n[Panel page 1/1]\n## Culture effects | {id} | E0 T8\n"+help+
            "\n## Definition Inspection (READ-ONLY, no order dispatched)\r\n"+
            $"- Type=`faction` | Definition=`{id}` | Localized=`Synthetic`\r\n- Viewer=E0 | Turn=8 | Source=`Engine` | Lines=2\r\n### Section\r\n- Example";
        string left=Body(chosen,reserved),right=Body(other,gallery);
        J Tool(string id,string body,string? args=null)=>FlagJson(new{Turn=8,EmpireIndex=0,Round=4,ProviderCallSequence=12,
            ToolName="view_panel",ToolCallId=id,TargetKey="cultures",ArgumentsJson=args??FlagJson(new{tab="cultures",targetId="effects:"+id}).GetRawText(),
            OrderRows=0,VerifiedActions=0,IsEndTurnGate=false,PendingVerification=false,Succeeded=true,ErrorCode="",
            Delivery=new{Schema=1,InputFrame=110,ReturnedFrame=110,InputObservation=100,ReturnedObservation=100,
                InputCapturedAtUtc=Utc(110),ReturnedCapturedAtUtc=Utc(110),BodyChars=body.Length,BodySha256=Digest(body)}});
        var l=Tool(chosen,left);var r=Tool(other,right);
        C(CultureCardRole(l,a,b,chosen,left)=="ReservedEffect","Reservation");
        C(CultureCardRole(r,a,b,chosen,right)=="GalleryEffect","Gallery");
        C(EffectSelector(" effects:"+chosen,[]) && EffectSelector("options",left.Split('\n')) &&
          !EffectSelector("options",["- Reserved Example","- **State**: data"]),"StateSeparation");
        int i=0;
        void Bad(J t,string text)=>C(CultureCardRole(t,a,b,chosen,text)==null,"Invalid"+(++i));
        Bad(l,right);Bad(r,left);Bad(Tool(chosen,right),right);Bad(Tool(other,left),left);
        foreach(var bad in new[]{left.Replace(reserved,gallery),left.Replace(chosen,other),left.Replace("E0","E1"),
            left.Replace("T8","T7"),left.Replace("F110","F109"),left.Replace("1/1","1/2"),
            left.Replace("## Culture","## Other"),left.Replace("faction","unit"),left.Replace("`Engine`","`Unknown`"),
            left.Replace("Definition=`"+chosen,"Definition=`"+other),left.Replace("Viewer=E0","Viewer=E2"),
            left.Replace("Lines=2","Lines=?"),left.Replace("Turn=8","Turn=9"),left.Replace(reserved,"Your confirmed next culture."),
            left+"\n"+right,left+"\n"+gallery,left+"\n- **State**: FirstObservedPendingTurn=`8`",
            left+"\n- Reserved Any (`"+chosen+"`) | IsChosen=True, IsConfirmed=False",left+"\n[Compacted T8]",
            left+"\nTRUNCATED:",left+"\n[Superseded T8]",left+"\n[Panel input T8 E0 F110]"})
            Bad(Tool(chosen,bad),bad);
        var swapped=right.Replace(gallery,reserved);Bad(Tool(other,swapped),swapped);
        var mislabeled=right.Replace("LockedByEra","Unlocked");Bad(Tool(other,mislabeled),mislabeled);
        foreach(string args in new[]{FlagJson(new{tab="cultures",targetId="options"}).GetRawText(),
            FlagJson(new{tab="cultures",targetId="effects:"+chosen,page=1}).GetRawText(),
            FlagJson(new{tab="cities",targetId="effects:"+chosen}).GetRawText(),
            FlagJson(new{tab="cultures",targetId="effects:"+chosen+":"+chosen}).GetRawText(),
            l.S("ArgumentsJson").Replace("{","{\"tab\":\"cultures\","),"{","[]"})
            Bad(Tool(chosen,left,args),left);
        foreach(var field in new[]{"OrderRows","VerifiedActions"})Bad(FlagEdit(l,n=>n[field]=1),left);
        foreach(var field in new[]{"PendingVerification","IsEndTurnGate"})Bad(FlagEdit(l,n=>n[field]=true),left);
        foreach(var field in new[]{"Succeeded","TargetKey","IsEndTurnGate","PendingVerification","OrderRows","VerifiedActions"})
            Bad(FlagEdit(l,n=>n.AsObject().Remove(field)),left);
        foreach(var field in new[]{"InputFrame","InputObservation","ReturnedCapturedAtUtc","BodyChars","BodySha256","Schema"})
            Bad(FlagEdit(l,n=>n["Delivery"]![field]=null),left);
        Bad(FlagEdit(l,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=Utc(111)),left);
        Bad(FlagEdit(l,n=>n["Delivery"]!["ReturnedFrame"]=111),left);
        Bad(FlagEdit(l,n=>n["Delivery"]!["ReturnedObservation"]=101),left);
        Bad(FlagEdit(l,n=>n["ErrorCode"]="InvalidPage"),left);Bad(l,left+"\n");
        foreach(var bad in new[]{View(110),View(111),FlagEdit(a,n=>n["Meta"]!["LoadId"]="Other"),
            FlagEdit(a,n=>n["Meta"]!["EmpireIndex"]=1),FlagEdit(a,n=>n["Meta"]!["Turn"]=7),
            FlagEdit(a,n=>n["Meta"]!["SeatObservationSequence"]=101),FlagEdit(a,n=>n["Meta"]!["CapturedAtUtc"]=Utc(111)),
            FlagEdit(a,n=>n["EraAndCulture"]!["HasNextFactionCatalog"]=false),
            FlagEdit(a,n=>n["EraAndCulture"]!["HistoricalFactionNames"]![0]=other),
            FlagEdit(a,n=>n["EraAndCulture"]!["CurrentFactionName"]=chosen),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextFactionChoice"]!["NextFactionName"]=other),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextFactionChoice"]!["IsConfirmed"]=true),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextFactionChoice"]!["FirstObservedPendingTurn"]=7),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextEraCultureOptions"]![1]!["Status"]="Unlocked"),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextEraCultureOptions"]![1]!["IsAvailable"]=true),
            FlagEdit(a,n=>n["EraAndCulture"]!["NextEraCultureOptions"]![1]!["FactionName"]=chosen)})
            C(CultureCardRole(r,bad,b,chosen,right)==null,"View"+(++i));
        var dup=FlagEdit(b,n=>{var rows=n["EraAndCulture"]!["NextEraCultureOptions"]!.AsArray();rows.Add(rows[1]!.DeepClone());});
        C(CultureCardRole(r,a,dup,chosen,right)==null,"DuplicateOption");
        J Call(int s,int round)=>FlagJson(new{CallSequence=s,Turn=8,EmpireIndex=0,Round=round,CallIndexWithinTurn=round,SubPhaseIndex=1,
            SubPhase=1,PhaseKind="Interactive",ServedModel="fixture",RequestedModel="fixture",ReturnedToolDigests=new[]{Digest("ok")},
            OutputCapExceeded=false,PromptTokens=1,CompletionTokens=1,FinishReason="tool_calls",Succeeded=true,
            ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0});
        J x=Call(12,4),y=Call(17,5);
        J doc=FlagJson(new{messages=new object[]{new{role="assistant",tool_calls=new[]{new{id=chosen},new{id=other}}},
            new{role="tool",tool_call_id=chosen},new{role="tool",tool_call_id=other}}});
        bool Routed(bool gap=false,bool repeat=false,bool incomplete=false,bool failed=false,bool provider=true,J? candidate=null){
            var result=candidate??y;
            J[] steps=gap?[x,Call(14,8),result]:[x,result];
            var trial=new Trial(new TransitControl([],[l,r]),steps);
            foreach(int seq in new[]{12,17}){
                if(provider || seq==12)trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,0,"Fixture",true,true,true,true,!failed || seq==12));
            }
            void Link()=>trial.MarkCulturePanel(l,x,result,steps,doc,incomplete?[l]:[l,r]);
            Link();if(repeat)Link();
            return trial.ChoiceCardOnly(l,result,a,b,chosen,left)=="ReservedEffect";
        }
        C(Routed(),"TwoPages");C(!Routed(gap:true),"Gap");C(!Routed(repeat:true),"Replay");
        C(!Routed(incomplete:true),"PartialBatch");C(!Routed(failed:true),"Receipt");C(!Routed(provider:false),"Provider");
        foreach(var field in new[]{"Turn","EmpireIndex","CallIndexWithinTurn","Round","SubPhaseIndex","SubPhase"})
            C(!Routed(candidate:FlagEdit(y,n=>n[field]=99)),"Next"+field);
        C(!Routed(candidate:FlagEdit(y,n=>n["ServedModel"]="different")),"ReceiverMismatch");
    }
}
