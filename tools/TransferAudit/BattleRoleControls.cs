using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic inputs only. The existing request reader, sample scope and
    // player-page digest verification stand in for disk I/O in these controls.
    static void BattleRoleContextControls(Action<bool,string> check)
    {
        void Test(bool ok,string name)=>check(ok,"R312.battle-role."+name);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        string At(int i)=>DateTimeOffset.UnixEpoch.AddHours(3).AddSeconds(i).ToString("O");
        const string marker="SYNTHETIC_UNPUBLISHED";
        const string groupLine="Original battle group OwnGroup=Defender.";
        const string reversal=" The tactical roles have reversed. Original group labels stay fixed.";
        const int e=2,t=6,f=8;
        var cfg=D(new{GameId="g",LastLoadId="l",RedactedConfig=new{PlayerRoundsPerTurn=40,TacticalWakeUpRounds=7}});
        var menu=new[]{new{type="function",function=new{name="view_panel"}}};
        var sys=D(new{role="system",content="test"});var user=D(new{role="user",content=marker});
        J source=D(new{model=RelayModel,stream=false,tools=menu,messages=new[]{sys,user}});

        (RoleEntry[] Rows,int Raw,bool Stable) Run(string mode="",string page="none",string? ending=null)
        {
            bool third=mode=="reinforcement" || mode=="candidate",two=mode=="two" || mode=="slot-swap" || ending!=null;
            bool opposite=mode=="other-leader";
            int attacker=third?1:opposite?3:2,defender=opposite?2:3;
            string identity=third?"Reinforcement":opposite?"Defender":"Attacker";
            string original=opposite?"Attacker":"Defender",current=opposite?"Defender":"Attacker";
            string body=$"[Player view T{t} E{e} F{f}]\n[Panel page 1/1]\n"+
                "## Battle 91 @ (5,2) | State=ContenderRound | Round=\u00601/9\u0060\r\n"+
                $"Current tactical OwnRole={identity}\r\nCurrent leaders: attacking E{attacker}, defending E{defender}.\r\n"+
                $"Original battle group OwnGroup={original}.\r\nYour group is currently {current}."+reversal+"\r\n"+marker;
            body=mode switch{
                "bad-original"=>body.Replace(groupLine,"Original battle group OwnGroup=Attacker."),
                "missing-original"=>body.Replace(groupLine,""),
                "missing-reversal"=>body.Replace(reversal,""),
                "bad-side"=>body.Replace("currently Attacker.","currently Defender."),
                "repeated"=>body+"\r\n"+groupLine,
                "moved-leaders"=>body.Replace("attacking E2, defending E3","attacking E3, defending E2"),
                "wrong-state"=>body.Replace("State=ContenderRound","State=Deployment"),
                "wrong-round"=>body.Replace("1/9","2/9"),
                "unbound"=>body.Replace("## Battle 91 ","## Battle 92 "),
                "equals"=>body.Replace("OwnRole=Attacker","OwnRole=Attacker=extra"),
                "normal"=>body.Replace("OwnRole=Attacker","OwnRole=Defender")
                    .Replace("attacking E2, defending E3","attacking E3, defending E2")
                    .Replace("currently Attacker."+reversal,"currently Defender."),
                _=>body};
            J Tool(int i)=>D(new{Turn=t,EmpireIndex=e,Round=1,ProviderCallSequence=3,
                ToolName="view_panel",ToolCallId="p"+i,TargetKey="military",Succeeded=true,ErrorCode="",
                ArgumentsJson=D(new{tab="military",targetId=i==0?"battle:91":"battle:91:roster"}).GetRawText(),
                TimestampUtc=At(17),OrderRows=0,VerifiedActions=0,IsEndTurnGate=false,PendingVerification=false,
                Observation=(object?)null,ReceiptId=(string?)null,Delivery=new{Schema=1,InputFrame=f,ReturnedFrame=f,
                    InputObservation=9,ReturnedObservation=mode=="return-clock"?10:9,
                    InputCapturedAtUtc=At(15),ReturnedCapturedAtUtc=At(mode=="return-time"?16:15),BodyChars=body.Length,BodySha256=Digest(body)}});
            J[] group=two?[Tool(0),Tool(1)]:[Tool(0)];
            const string other="[Panel input T6 E2 F8]\n[Panel page 1/1]\nOwn city list";
            if(mode is "other-panel" or "failed-panel"){
                var neighbor=FlagEdit(Tool(2),n=>{
                    n["TargetKey"]="cities";
                    n["ArgumentsJson"]=D(new{tab="cities"}).GetRawText();
                    n["Succeeded"]=mode!="failed-panel";
                    n["Delivery"]!["BodyChars"]=other.Length;
                    n["Delivery"]!["BodySha256"]=Digest(other);
                });
                group=[Tool(0),neighbor,Tool(1)];
            }
            var second=D(new{Turn=t,EmpireIndex=e,Round=2,ProviderCallSequence=7,ToolName="map_hex",ToolCallId="later",
                ArgumentsJson="{}",Delivery=new{Schema=1,InputFrame=f,ReturnedFrame=f,InputObservation=9,ReturnedObservation=9,
                    InputCapturedAtUtc=At(15),ReturnedCapturedAtUtc=At(15)}});
            J[] following=[second];
            var echo=group.Select((tool,i)=>new{index=i,id=tool.S("ToolCallId"),type="function",
                function=new{name="view_panel",arguments=tool.S("ArgumentsJson")}}).ToArray();
            var messages=new List<J>{sys,user,D(new{role="assistant",content="",tool_calls=echo})};
            string OnWire(J tool,int i){
                string raw=tool.S("TargetKey")=="cities"?other:body;
                if(mode=="changed")return raw+"!";
                if(mode=="extra-role")return raw+"\n"+groupLine;
                if(i==group.Length-1)return raw+"\n\n[Next response]";
                if(mode=="altered-interior")raw=raw.Replace("\r\n","\n");
                if(mode=="retired-peer" && i==0)raw="[Superseded T6 E2 F8]\n"+raw;
                return raw+ending;
            }
            messages.AddRange(group.Select((tool,i)=>D(new{role="tool",tool_call_id=tool.S("ToolCallId"),
                content=OnWire(tool,i)})));
            if(mode=="slot-swap")messages.Reverse(3,2);
            J reply=D(new{model=RelayModel,stream=false,tools=menu,messages});
            J Call(bool sent,J packet,J[] items){
                string raw=packet.GetRawText();
                return D(new{CallSequence=sent?3:7,Turn=t,EmpireIndex=e,Round=sent?1:2,
                    SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=sent?1:2,
                    ServedModel=RelayModel,RequestedModel=RelayModel,StreamRequested=false,SseChunkCount=0,
                    Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,FinishReason="tool_calls",
                    PromptTokens=21,CompletionTokens=12,Attempts=!sent && mode=="retry"?2:1,OutputCapExceeded=false,
                    TimestampUtc=At(sent?10:25),TotalElapsedMs=!sent && mode=="elapsed"?8200:1000,
                    RequestSha256=Digest(raw),BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)},
                    ActiveToolCount=1,ActiveTools=new[]{"view_panel"},
                    ReturnedToolDigests=items.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray(),
                    DecisionView=new{Schema=1,Turn=t,Seat=e,Frame=sent?6:f,SeatObservation=sent?5:9,CapturedAtUtc=At(sent?4:15)}});
            }
            J first=Call(true,source,group),next=Call(false,reply,following);
            if(mode=="receiver-seat")next=FlagEdit(next,n=>n["EmpireIndex"]=3);
            J[] series=mode=="interrupted"?[first,FlagEdit(first,n=>n["CallSequence"]=4),next]:[first,next];

            object Original(string name,int leader,int[] thirdParties)=>new{
                Role=name,LeaderEmpireIndex=leader,ThirdPartyReinforcementEmpireIndexes=thirdParties};
            var b=D(new{BattleGuid=91,BattleType="Siege",BattleState="ContenderRound",IsFinished=false,
                CurrentRound=1,MaximumRoundCount=9,AttackerEmpireIndex=attacker,DefenderEmpireIndex=defender,
                ViewerTurn=new{EmpireIndex=e,ViewerRole=identity,OwnGroupRole=original,OwnContenderVerified=true,
                    BattleState="ContenderRound",CurrentTurn=2},
                Report=new{Available=true,Warnings=Array.Empty<string>(),SimulationBattleState="ContenderRound",RoundCount=1,
                    AttackerEmpireIndex=attacker,DefenderEmpireIndex=defender,Attacker=Original("Attacker",defender,[]),
                    Defender=Original("Defender",attacker,mode=="reinforcement"?[e]:[])}});
            if(page=="wrong-slot")b=FlagEdit(b,n=>n["Report"]!["Attacker"]!["LeaderEmpireIndex"]=attacker);
            if(page=="wrong-role")b=FlagEdit(b,n=>n["ViewerTurn"]!["ViewerRole"]="Defender");
            if(page=="third-party")b=FlagEdit(b,n=>n["ViewerTurn"]!["OwnContenderVerified"]=false);
            if(page=="wrong-turn")b=FlagEdit(b,n=>n["ViewerTurn"]!["CurrentTurn"]=3);
            if(page=="warning")b=FlagEdit(b,n=>n["Report"]!["Warnings"]!.AsArray().Add("error"));
            var view=D(new{Meta=new{GameId="g",LoadId="l",BridgeVersion="0.6.20",NumberOfMajorEmpires=4,
                Turn=t,EmpireIndex=e,EmpireGuid=81,IsAlive=true,SandboxFrame=f,
                SeatObservationSequence=page=="later"?10:9,CapturedAtUtc=At(page=="later"?28:15)},
                Military=new{ActiveBattles=page=="ambiguous"?new[]{b,b}:new[]{b}},UnavailableSections=Array.Empty<string>()});
            J[] pages=page=="none"?[]:page=="two-digests"?[view,FlagEdit(view,n=>n["Other"]=1)]:[view];
            var index=pages.Select((x,i)=>D(new{Turn=t,Seat=e,SandboxFrame=f,Seq=i+1,Sha256=Digest(x.GetRawText())})).ToArray();
            var trial=new Trial(new TransitControl([],group.Concat(following).ToArray()),series,index,cfg){referenceToken="test"};
            var sample=D(new{Turn=t,Frame=f,Revision=0,Game="g",Load="l",Token="test",DetailSchema=3,One=1000,
                BeganUtc=At(12),Utc=At(13),CommandReadback=1,Seats=new[]{new{Seat=e,IsAlive=true,
                Simulation=new{Seat=e,Frame=f+1,CommandReadback=1,Battles=new[]{new{Id=91,Role=original,
                    State="ContenderRound",Round=1,MaxRound=9,Controls=new{Seat=e,Automatic=false,Turn=2,
                    Role=mode=="native-role"?"Attacker":original}}}}}}});
            if(mode=="future")sample=FlagEdit(sample,n=>{n["BeganUtc"]=At(16);n["Utc"]=At(17);});
            if(mode=="wrong-load")sample=FlagEdit(sample,n=>n["Load"]="another");
            if(!trial.RegisterSample(sample))throw new InvalidDataException("Invalid role fixture.");
            if(mode=="later-native"){
                var revised=FlagEdit(sample,n=>{
                    n["Revision"]=1;n["BeganUtc"]=At(16);n["Utc"]=At(17);
                    n["Seats"]![0]!["Simulation"]!["Battles"]![0]!["Role"]="Attacker";
                });
                if(!trial.RegisterSample(revised))throw new InvalidDataException("Invalid role revision.");
            }
            trial.transitProviders.UnionWith([3,7]);
            trial.mixedChecks.Add(new(3,e,"RemoteHttp",true,true,true,true,mode!="sender-proof"));
            trial.mixedChecks.Add(new(7,e,"RemoteHttp",true,true,true,true,mode!="receiver-proof"));
            trial.NoteWireSize(first,source);
            trial.NoteWireSize(next,reply);
            foreach(var x in group)trial.CheckTacticalPanel(x,x.S("TargetKey")=="cities"?other:body,null,mode=="historical");
            var previous=trial.checks.ToArray();
            trial.NoteBattleRoleBatch(first,next,source,reply,series,group,new());
            foreach(var v in pages){
                string hash=Digest(v.GetRawText());
                trial.RememberDecisionView(v,hash,false,t,e,f);
                trial.RememberBattleRoleView(v,hash,t,e,f);
            }
            var rows=trial.roleConflicts.Select(pair=>trial.RoleContextRow(pair.Key,pair.Value)).ToArray();
            var export=D(trial.BattleRoleContext());
            return (rows,previous.Count(x=>x.Status=="Mismatch" && x.Stage=="BattleToModel" && x.Key=="B91.Role"),
                trial.checks.SequenceEqual(previous) && !export.GetRawText().Contains(marker,StringComparison.Ordinal) &&
                export.I("ScoreCredit")==0 && export.I("DeliveryCredit")==0);
        }

        Test(Run() is {Rows:[{Status:"SignedGroupOnly",PlayerPage:"NoFrame",CurrentIdentity:"Attacker",
            OriginalGroup:"Defender",CurrentSide:"Attacker"}],Raw:1,Stable:true},"signed-only");
        Test(Run(page:"later") is {Rows:[{Status:"SignedGroupOnly",PlayerPage:"SameFrameOtherRead"}],Raw:1,Stable:true},
            "later-page-no-credit");
        Test(Run(page:"exact") is {Rows:[{Status:"ReversalWithPlayerPage",PlayerPage:"SameRead"}],Raw:1,Stable:true},
            "same-clock");
        Test(Run("other-leader","exact") is {Rows:[{Status:"ReversalWithPlayerPage",OriginalGroup:"Attacker",
            CurrentIdentity:"Defender",CurrentSide:"Defender"}],Raw:1,Stable:true},"opposite-direction");
        Test(Run("two") is {Rows:[{Status:"SignedGroupOnly",Slot:1},{Status:"SignedGroupOnly",Slot:2}],Raw:2,Stable:true},
            "separate-signed-panels");
        Test(Run(ending:"\r\n") is {Rows:[{Status:"SignedGroupOnly",Slot:1},{Status:"SignedGroupOnly",Slot:2}],
            Raw:2,Stable:true},"renderer-first");
        Test(Run("other-panel","later","\r\n") is {Rows:[
            {Status:"SignedGroupOnly",Slot:1,PlayerPage:"SameFrameOtherRead"},
            {Status:"SignedGroupOnly",Slot:3,PlayerPage:"SameFrameOtherRead"}],Raw:2,Stable:true},"renderer-peer");
        foreach(var (label,end) in new[]{("lf","\n"),("cr","\r"),("two-crlf","\r\n\r\n"),
            ("space"," "),("trailing-space","\r\n "),("leading-space"," \r\n"),("extra","\r\nextra")})
            Test(Run(ending:end) is {Rows:[{Status:"UnverifiedPassage"},{Status:"UnverifiedPassage"}],Raw:2,Stable:true},
                "renderer-"+label);
        foreach(string bad in new[]{"failed-panel","altered-interior","retired-peer"})
            Test(Run(bad,ending:"\r\n") is {Rows:[{Status:"UnverifiedPassage"},{Status:"UnverifiedPassage"}],
                Raw:2,Stable:true},"renderer-"+bad);
        var read=D(new{ToolName="view_panel",Succeeded=true,OrderRows=0,VerifiedActions=0,
            PendingVerification=false,IsEndTurnGate=false});
        Test(!RolePanelEnding(FlagEdit(read,n=>n["ToolName"]="battle_preview"),marker,marker+"\r\n"),"renderer-other-tool");
        Test(!RolePanelEnding(read,marker+"\r\n",marker+"\r\n\r\n"),"renderer-signed-space");
        Test(Run("reinforcement","exact") is {Rows:[{Status:"ReinforcementWithPlayerPage"}],Raw:1,Stable:true},
            "verified-reinforcement");
        Test(Run("candidate","exact") is {Rows:[{Status:"PlayerEvidenceUnverified"}],Raw:1,Stable:true},
            "no-contender-membership");
        Test(Run("later-native") is {Rows:[{Status:"SignedGroupOnly",Revision:0}],Raw:1,Stable:true},"as-of-only");
        foreach(string k in new[]{"normal","historical","future"})
            Test(Run(k) is {Rows:[],Raw:0,Stable:true},k);
        foreach(string k in new[]{"return-clock","return-time","extra-role","wrong-load","native-role","bad-original","missing-original","missing-reversal",
            "bad-side","repeated","moved-leaders","wrong-state","wrong-round","unbound","equals","sender-proof","receiver-proof",
            "interrupted","receiver-seat","elapsed","retry","changed","slot-swap"}){
            var o=Run(k);
            Test(o.Raw>0 && o.Stable && o.Rows.Length==o.Raw && o.Rows.All(row=>row.Status is
                "UnverifiedPassage" or "NativeOrClockUnverified" or "SignedRolesUnverified"),k);
        }
        foreach(string k in new[]{"wrong-slot","wrong-role","wrong-turn","third-party","warning","ambiguous","two-digests"}){
            var o=Run(page:k);
            Test(o is {Raw:1,Stable:true,Rows:[{Status:"PlayerEvidenceUnverified" or "UnverifiedPassage"}]},"page-"+k);
        }
    }
}
