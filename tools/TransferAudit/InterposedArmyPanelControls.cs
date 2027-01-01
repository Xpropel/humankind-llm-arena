using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void InterposedArmyPanelControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool valid,string scenario)=>verify(valid,"interposed-army."+scenario);
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        RetiredStamp At(int frame,int n)=>new(frame,n,DateTimeOffset.UnixEpoch.AddDays(7).AddSeconds(n));
        var first=At(501,21);var release=At(508,25);var reading=At(508,28);var final=At(513,32);
        const int t=42,e=2,r=7,limit=30;
        const string tag="[Panel page 1/1]";
        string label=$"[Player view T{t} E{e} F{reading.Frame}]\n";
        string historical=$"[Superseded T{t} E{e} F{reading.Frame}. Historical observation only. "+
            $"Use the current controls at F{final.Frame}, or refresh before acting.]\n";
        object Army(int id,int x)=>new{ArmyGuid=id,OwnerEmpireIndex=e,Column=x,Row=1,TileIndex=x+13,TerritoryIndex=9};
        var view=D(new{Meta=new{Turn=t,EmpireIndex=e,SandboxFrame=reading.Frame,SeatObservationSequence=reading.Observation,
            CapturedAtUtc=reading.Time,WorldWidth=13,WorldHeight=6,IsAlive=true},UnavailableSections=Array.Empty<string>(),
            Military=new{ActiveBattles=new[]{new{BattleGuid=50001}},OwnArmies=new[]{Army(41001,2),Army(41002,3)}}});
        string Card(int n)=>tag+"\n- **Own Army \u0060armyId="+(41001+n)+"\u0060** @ ("+(2+n)+",1) Terr#9\r\nUnit \u03a9.";
        J Item(int slot,string name,RetiredStamp a,RetiredStamp b,string signed,int card=-1){
            bool panel=card>=0;
            var proof=panel?D(new{Viewer=e,Turn=t,Frame=a.Frame,Requested=1,Ambiguous=0,
                Rows=new[]{new{Id=41001+card,Column=2+card,Row=1,Territory=9}}}):D(new{});
            return D(new{Turn=t,EmpireIndex=e,Round=r,ProviderCallSequence=17,ToolCallId="synthetic-"+slot,ToolName=name,
                TargetKey=panel?"military":"",IsEndTurnGate=false,Succeeded=true,VerifiedActions=panel?0:1,OrderRows=panel?0:1,
                TimestampUtc=b.Time.AddMilliseconds(10),PendingVerification=false,StateDiffSummary=panel?tag:"",
                ArgumentsJson=panel?D(new{tab="military",targetId=(41001+card).ToString()}).GetRawText():"{}",
                Delivery=new{Schema=1,BodyChars=signed.Length,BodySha256=Digest(signed),ArmyPanel=proof,
                    InputFrame=a.Frame,InputObservation=a.Observation,InputCapturedAtUtc=a.Time,
                    ReturnedFrame=b.Frame,ReturnedObservation=b.Observation,ReturnedCapturedAtUtc=b.Time}});
        }
        J Panel(int n,string text)=>Item(n+1,"view_panel",reading,reading,label+text,n);
        const string drop="Synthetic release",move="Synthetic move";
        J[] batch=[Item(0,"army_upkeep",first,release,drop),Panel(0,Card(0)),Panel(1,Card(1)),Item(3,"move_army",reading,final,move)];
        bool Read(J item,string wire,J doc)=>InterposedCard(item,wire,doc,reading,final.Frame) is not null;
        string displayed=historical+Card(0);
        Test(Read(batch[1],displayed,view) && Read(batch[2],historical+Card(1),view) &&
            !Read(batch[1],historical+Card(1),view),"distinct-selectors");
        Test(!Read(batch[1],displayed+"\r\n",view) && !Read(batch[1],displayed.Replace("\r\n","\n"),view) &&
            !Read(batch[1],displayed.Replace("Unit","Troop"),view) && !Read(batch[1],label+Card(0),view),"literal-body");
        Test(!Read(batch[1],displayed.Replace(" E2 "," E3 "),view) &&
            !Read(batch[1],displayed.Replace("F513","F514"),view) && !Read(batch[1],displayed.Replace("F508","F507"),view),
            "wrong-retirement");
        Test(!Read(edit(batch[1],n=>n["Delivery"]!["ArmyPanel"]!["Rows"]![0]!["Id"]=41002),displayed,view) &&
            !Read(edit(batch[1],n=>n["Delivery"]!["ArmyPanel"]!["Viewer"]=1),displayed,view) &&
            !Read(edit(batch[1],n=>n["Delivery"]!["BodyChars"]=1),displayed,view) &&
            !Read(edit(batch[1],n=>n["Delivery"]!["BodySha256"]=Digest(displayed)),displayed,view),"wrong-proof");
        Test(!Read(batch[1],displayed,edit(view,n=>n["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"]=0)) &&
            !Read(batch[1],displayed,edit(view,n=>n["Military"]!["OwnArmies"]![0]!["TileIndex"]=16)) &&
            !Read(batch[1],displayed,edit(view,n=>n["Meta"]!["SeatObservationSequence"]=release.Observation)),
            "wrong-owner-or-read");
        int altered=0;
        foreach(string wrong in new[]{Card(1),Card(0)+"\n"+tag,Card(0)+"\n"+Card(1),Card(0)+"\n[Previous phase]",
            Card(0).Replace("(2,1)","(3,1)"),Card(0).Replace("page 1/1","page 2/2"),Card(0)+"\n"+label+"stale"})
            Test(!Read(Panel(0,wrong),historical+wrong,view),"resigned-wrong-page."+(++altered));
        Test(InterposedClocks(batch,first,final,out var picked) && picked==reading &&
            !InterposedClocks(batch,first,At(513,33),out _) &&
            !InterposedClocks([batch[0],batch[1],edit(batch[2],n=>n["Delivery"]!["ReturnedObservation"]=29),batch[3]],first,final,out _) &&
            !InterposedClocks([Item(0,"army_upkeep",first,reading,drop),batch[1],batch[2],batch[3]],first,final,out _),"same-frame-other-read");

        // Exercise the provider-order and footer checks without manufacturing
        // provider approvals, executed orders or a successful archive join.
        var echoes=batch.Select((x,i)=>D(new{index=i,type="function",id=x.S("ToolCallId"),
            function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}})).ToArray();
        string footer=MoneyNoticeClock(t,e,r+1,limit,final.Frame);
        var names=batch.Select(x=>x.S("ToolName")).Distinct().Append("end_turn").ToArray();
        var sent=D(new{parallel_tool_calls=true,messages=Array.Empty<object>()});
        J Call(bool following,J doc)=>D(new{Turn=t,EmpireIndex=e,Round=following?r+1:r,CallIndexWithinTurn=following?r+1:r,
            SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",CallSequence=following?19:17,CompactionApplied=false,
            CompactionTruncatedChars=0,WireMatches=true,HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,
            FinishReason="tool_calls",Succeeded=true,ParseSucceeded=true,ServedModel="test",RequestedModel="test",
            TimestampUtc=following?final.Time.AddSeconds(5):first.Time.AddSeconds(-1),TotalElapsedMs=300,ActiveTools=names,
            ParallelToolCallsWireSent=true,RequestSha256=Digest(doc.GetRawText()),
            ReturnedToolDigests=batch.Select(k=>ToolDigest(k.S("ToolCallId"),k.S("ToolName"),k.S("ArgumentsJson"))).ToArray()});
        bool Delivered(string tail,bool swap=false){
            string[] texts=[drop,displayed,historical+Card(1),move+tail];
            var replies=batch.Select((k,i)=>D(new{role="tool",tool_call_id=k.S("ToolCallId"),content=texts[i]})).ToArray();
            if(swap)(replies[1],replies[2])=(replies[2],replies[1]);
            var messages=replies.Prepend(D(new{role="assistant",tool_calls=echoes})).ToArray();
            var received=D(new{parallel_tool_calls=true,messages});
            var audit=new Trial(new TransitControl([],batch));
            for(int i=0;i<4;i++){
                var proof=batch[i].P("Delivery");
                string seen=VerifiedBody(proof,texts[i])==null?"altered":"complete";
                audit.CheckValue("WholeFeedbackBody",t,e,r,proof.I("ReturnedFrame"),batch[i].S("ToolName"),"complete",seen);
            }
            return InterposedWire(Call(false,sent),Call(true,received),sent,received,batch,echoes,messages,[],
                audit.checks.ToArray(),reading,final,limit);
        }
        Test(Delivered(footer) && !Delivered(footer,true) && !Delivered(footer+" ") &&
            !Delivered(MoneyNoticeClock(t,e,r+1,limit+1,final.Frame)) &&
            !Delivered(MoneyNoticeClock(t,e,r+1,limit,reading.Frame)),"wire-and-signed-boundary");
        var blank=new Trial(new TransitControl([],batch));
        var original=blank.SupersededReport();
        Test(ReferenceEquals(blank.WithInterposedCards(original,[]),original) && blank.checks.Count==0 &&
            !D(original).P("InterposedArmyPanels").Known(),"no-evidence-no-field");
    }
}
