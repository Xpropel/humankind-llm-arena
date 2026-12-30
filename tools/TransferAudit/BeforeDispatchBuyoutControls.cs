using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // In-memory only. Execution pair and chosen provider are the upstream test inputs.
    // Rehash views after mutation. Use the real native selector, purchase checks and target dispatch.
    static void BeforeDispatchBuyoutControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool ok,string label)=>check(ok,"beforeDispatchCash."+label);
        J D(object v)=>JsonSerializer.SerializeToElement(v);
        const string call="synthetic-only",rid="12345678123456781234567812345678",token="55555555111111113333333377777777";
        const string kind="buyout_construction",native="OrderBuyoutConstructionAt",name="Extension_Synthetic";
        const int write=3900000,seen=10000000,stored=13200000;
        DateTimeOffset At(int ticks)=>DateTimeOffset.UnixEpoch.AddDays(2).AddTicks(ticks);
        (Trial Audit,TargetAssessment Outcome) Run(string mode){
            bool single=mode=="one-post";
            int[] Items(bool last)=>last?[8]:[7,8];
            J View(bool last)=>D(new{Meta=new{GameId="g",LoadId="l",EmpireIndex=1,EmpireGuid=42,Turn=7,
                    NumberOfMajorEmpires=4,WorldWidth=8,WorldHeight=4,WorldWrap=false,IsAlive=true,BridgeVersion="0.6.20",
                    SandboxFrame=last?24:20,SeatObservationSequence=last?10:9,CapturedAtUtc=At(last?seen:0)},
                Economy=new{FixedPointScale=1000,MoneyStockRaw=last?100125:125125,
                    MoneyStockExact=last?100.125m:125.125m,MoneyStock=last?100.125f:125.125f},
                UnavailableSections=Array.Empty<string>(),Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                    new{TileIndex=10,Column=2,Row=1,VisibilityState="LiveVisible",DistrictName=last?name:"",VisibleDistrictGuid=last?70:(int?)null}}},
                Settlements=new[]{new{SettlementGuid=15,Status="City",TileIndex=9,Column=1,Row=1,
                    ObservedConstructionQueueLength=Items(last).Length,ConstructionQueue=Items(last).Select((id,i)=>new{
                        QueueIndex=i,ConstructionId=id,DefinitionName=name,Category="ExtensionDistrict",TargetColumn=id-5,
                        TargetRow=1,TargetTileIndex=id+3,BuyoutMoneyExact=id==7?25:40}),
                    Districts=new[]{new{TileIndex=10,Row=1,Column=2,DistrictGuid=70,ExtractResource=false,
                        DefinitionName=last?name:"Exploitation"}}}}});
            J a=View(false),b=View(true);
            if(mode=="empire")b=edit(b,x=>x["Meta"]!["EmpireGuid"]=43);
            if(mode=="load")a=edit(a,x=>x["Meta"]!["LoadId"]="other");
            if(mode=="gaps")b=edit(b,x=>x["UnavailableSections"]!.AsArray().Add("Map"));
            if(mode=="float")b=edit(b,x=>x["Economy"]!["MoneyStock"]=100.126);
            if(mode=="price")a=edit(a,x=>x["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=26);
            if(mode=="asset")b=edit(b,x=>x["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged");
            var args=D(new{cityId="15",mode="money",index=0});
            var p=D(new{settlementGuid="15",currency="Money",constructionIndex="0",constructionId="7"});
            var ticket=D(new{GameId="g",LoadId="l",ActionId=call,OrderType=native,ViewerEmpireIndex=1,Turn=7,
                SettlementGuid=15,ConstructionId=mode=="wrong-id"?8:7,DefinitionName=name,TileIndex=10,
                HasBeenBuyWith="Money",OrderCurrencyType="Money",Completed=true,HasBeenBoughtOut=true,
                FailureFlags="None",MoneyPaidExact=mode=="paid"?24:25});
            var row=D(new{Turn=7,EmpireIndex=1,Round=3,PhaseKind="Interactive",SubPhaseIndex=1,ReceiptId=rid,
                ToolCallId=call,ActionId=call,ActionType=kind,OrderType=native,Parameters=p,OutcomeKind=1,Outcome="Applied",
                TimestampUtc=At(mode=="ledger-tie"?stored:stored+1000),
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                EngineFailureFlags=Array.Empty<string>(),FailureCode="",ObservedBuyout=ticket});
            var scope=new{UnavailableSections=Array.Empty<string>()};
            var tool=D(new{IsEndTurnGate=mode=="gate",ErrorCode=mode=="error"?"error":"",Turn=7,EmpireIndex=1,Round=3,ProviderCallSequence=11,ToolName="city_buyout",ReceiptId=rid,
                ToolCallId=call,ArgumentsJson=args.GetRawText(),OrderRows=1,VerifiedActions=1,TargetKey="15:queue",
                TimestampUtc=At(mode=="tool-tie"?stored+1000:stored+5000),Succeeded=true,PendingVerification=mode=="pending",
                Observation=new{GameId="g",LoadId="l",Turn=7,EmpireIndex=1,InputFrame=20,ReturnedFrame=24,
                    ActionIds=new[]{call},Input=scope,Returned=scope},
                Delivery=new{Schema=1,InputFrame=20,ReturnedFrame=24,InputObservation=9,ReturnedObservation=mode=="observation"?11:10,
                    InputCapturedAtUtc=At(0),ReturnedCapturedAtUtc=At(seen)}});
            var issuer=D(new{Turn=7,EmpireIndex=1,Round=3,SubPhaseIndex=1,PhaseKind="Interactive",CallSequence=11,
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
                RequestedModel="fixture",ServedModel="fixture",TimestampUtc=At(-100),
                ReturnedToolDigests=new[]{ToolDigest(call,"city_buyout",args.GetRawText())}});
            J Index(J v,bool last)=>D(new{Turn=7,Seat=1,SandboxFrame=last?24:20,Seq=last?(mode=="adjacent"?4:5):3,
                Stage=last?"post_settle":"pre_action",ActionType=kind,ActionId=call,ToolName="city_buyout",
                TimestampUtc=At(last?stored:write),Sha256=Digest(v.GetRawText()),Bytes=Encoding.UTF8.GetByteCount(v.GetRawText())});
            J pre=Index(a,false),post=Index(b,true);
            if(mode=="pre-missing")pre=edit(pre,x=>x.AsObject().Remove("TimestampUtc"));
            if(mode is "tie" or "after-index")pre=edit(pre,x=>x["TimestampUtc"]=At(mode=="tie"?450000:449999));
            if(mode=="post-tie")post=edit(post,x=>x["TimestampUtc"]=At(seen));
            if(mode=="echo")pre=edit(pre,x=>x["CapturedAtUtc"]=At(0));
            if(mode=="hash")post=edit(post,x=>x["Sha256"]=Digest("other page"));
            if(mode=="bytes")post=edit(post,x=>x["Bytes"]=1);
            var other=D(new{Turn=7,Seat=mode=="own"?1:2,SandboxFrame=21,Seq=4,Stage="post_settle",
                TimestampUtc=At(mode=="interleave-clock"?write:5000000),ActionId=mode=="collision"?call:"elsewhere",
                Sha256=mode=="same-page"?pre.S("Sha256"):Digest("other")});
            J[] index=mode is "gap" or "adjacent"?[pre,post]:mode=="repeat"?[pre,other,other,post]:[pre,other,post];
            J[] ledger=mode=="double"?[row,row]:[row];
            var tr=new Trial(new TransitControl(ledger,[tool]),[issuer],index,D(new{Status="Completed",GameId="g",LastLoadId="l"}));
            tr.referenceToken=token;
            if(mode!="provider")tr.transitProviders.Add(11);
            void Sample(bool after,int rev,int begin,int end){
                int f=after?24:20;
                var ids=Items(after);
                var sim=D(new{Seat=1,Frame=f+1,EconomicReadback=1,Balances=new{Money=after?100125:125125},
                    Settlements=new[]{new{Id=15,Column=1,Row=1,Status="City",Construction=new{Updated=f,Count=ids.Length,
                        Items=ids.Select(id=>new{Id=id,Definition=name,Placed=true,Shared=false,Column=id-5,Row=1})}}}});
                if(!after && mode=="input-cash")sim=edit(sim,x=>x["Balances"]!["Money"]=125124);
                if(!after && mode=="cash-type")sim=edit(sim,x=>x["Balances"]!["Money"]="125125");
                if(!after && mode=="id-type")sim=edit(sim,x=>x["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]="7");
                if(!after && mode=="position")sim=edit(sim,x=>x["Settlements"]![0]!["Construction"]!["Items"]![0]!["Column"]=3);
                if(after && rev==0 && mode=="r0-id")sim=edit(sim,x=>x["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]=7);
                if(after && rev==1 && mode=="r1-funds")sim=edit(sim,x=>x["Balances"]!["Money"]=100126);
                if(after && rev==0 && mode=="r0-missing")sim=edit(sim,x=>x["Balances"]=null);
                if(after && rev==0 && mode=="r0-seat")sim=edit(sim,x=>x["Seat"]=2);
                if(after && rev==1 && mode=="r1-inner")sim=edit(sim,x=>x["Frame"]=24);
                J sample=D(new{Version=1,DetailSchema=3,TimingReadback=1,Phase="Update",PriorityPass=after && rev==0,
                    Game="g",Load="l",Token=after && mode=="token"?"other":token,Process=after && mode=="pid"?2:1,
                    Turn=7,Frame=f,Revision=rev,One=1000,Tiles=32,EconomicReadback=1,BeganUtc=At(begin),Utc=At(end),
                    Seats=Enumerable.Range(0,4).Select(i=>new{Seat=i,IsAlive=i<3,Rev=rev,Simulation=i==1?sim:(J?)null})});
                if(!tr.RegisterSample(sample))throw new InvalidDataException("buyout sample fixture");
            }
            if(mode!="missing")Sample(false,0,mode=="as-of"?-30:mode=="overlap"?0:200000,
                mode=="as-of"?-10:mode=="zero"?200000:mode=="slow"?1000001:450000);
            if(mode!="missing-post")Sample(true,0,mode=="early-post"?write:7100000,7300000);
            if(!single && mode!="missing-post")Sample(true,1,7700000,mode=="capture-tie"?seen:7900000);
            if(mode=="extra")Sample(true,2,seen+50,seen+100);
            void Keep(J view,J idx){
                int f=idx.I("SandboxFrame");
                if(tr.ReferenceAt(7,1,f,Stamp(view.P("Meta"),"CapturedAtUtc"),"Synthetic",out var q,out var basis))
                    tr.RegisterDirect(q,q.P("Seats")[1].P("Simulation"),view.P("Meta"),idx.S("Sha256"),7,1,f,1000,basis);
            }
            Keep(a,pre);Keep(b,post);
            var w=new ActionWitness(7,1,1,3,24,kind,native,p,args,a,b,"","LastBatch"){Primary=row};
            tr.CheckValue("OrderReceipt",7,1,3,-1,kind,"1","1");
            tr.CheckValue("OrderReceipt",7,1,3,24,kind+".Execution","1","1");
            tr.CheckValue("ExecutionPair",7,1,3,24,kind,"1",mode=="execution"?"0":"1");
            tr.CheckValue("ActionFrames",7,1,3,24,kind,"pair","pair");
            tr.CheckPurchase(w,tool,row,0,1);
            var facts=tr.checks.ToArray();var clocks=tr.timings.ToArray();
            var direct=tr.directByView.ToArray();var delayed=tr.laterByView.ToArray();
            var result=tr.DirectResult(w,pre,post,facts,row,tool);
            if(!facts.SequenceEqual(tr.checks) || !clocks.SequenceEqual(tr.timings) ||
                !direct.SequenceEqual(tr.directByView) || !delayed.SequenceEqual(tr.laterByView))
                throw new InvalidDataException("buyout diagnostic changed its inputs");
            return (tr,result);
        }

        CashWindow Row(string mode){
            var x=Run(mode);
            if(x.Outcome is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",NativeBefore:null,NativeAfter:null} ||
                x.Audit.cashWindows.Count!=1)throw new InvalidDataException("changed original buyout gap "+mode);
            return x.Audit.cashWindows.Single();
        }
        C(Row("") is {Clock:"AfterCaptureBeforeDispatch",State:"OffClockBalancesAndQueueAgree",SelectedPostRevision:1,
            PostSamples:2,BeginAfterCaptureMs:20m,EndAfterCaptureMs:45m,EndBeforeIndexMs:345m,
            InputCash:"Same",InputQueue:"Same",PostCash:"Same",PostQueue:"Same"},"two-revisions-other-seat");
        C(Row("adjacent").State=="OffClockBalancesAndQueueAgree","adjacent");
        C(Row("one-post") is {State:"OffClockBalancesAndQueueAgree",SelectedPostRevision:0,PostSamples:1},"one-post");
        foreach(string s in new[]{"tie","after-index"})C(Row(s).State=="InputNotBeforeIndex",s);
        foreach(string s in new[]{"gate","error","provider","pending","observation","double","empire","load","gaps","pre-missing","post-tie",
            "ledger-tie","tool-tie","echo","bytes","gap","repeat","own","collision","same-page","interleave-clock","hash","missing",
            "zero","slow","overlap","missing-post","early-post","capture-tie","extra","token","pid","r0-seat","r1-inner",
            "wrong-id","float","paid","asset","price"})
            C(Row(s) is {Clock:"Unverified",InputCash:"Unchecked",PostCash:"Unchecked"},s);
        C(Row("input-cash") is {State:"DifferentReading",InputCash:"Different"},"cash");
        C(Row("position") is {State:"DifferentReading",InputQueue:"Different"},"position");
        C(Row("r0-id") is {State:"DifferentReading",PostQueue:"Different"},"earlier-revision-disagrees");
        C(Row("r1-funds") is {State:"DifferentReading",PostCash:"Different"},"selected-disagrees");
        foreach(string s in new[]{"cash-type","id-type","r0-missing"})C(Row(s).State=="IncompleteReading",s);
        var exact=Run("as-of");var rejected=Run("execution");
        C(exact.Outcome is {State:"Match",Evidence:"NativePaymentAndQueueWithCompletionReceipt"} &&
            exact.Audit.cashWindows.Count==0,"existing-as-of");
        C(rejected.Outcome.State=="Unbound" && rejected.Audit.cashWindows.Count==0,"no-pair");
        var report=D(Run("").Audit.CashWindowReport());
        C(report.B("DiagnosticOnly") && report.I("NewDirectCredit")==0 && report.I("NewReceiptCredit")==0 &&
            report.List("Rows").Count()==1 && !new[]{call,rid,token,name,"TimestampUtc","Sha256","ReceiptId","Body",
                "125125","SettlementGuid","constructionId"}.Any(k=>report.GetRawText().Contains(k,StringComparison.Ordinal)),"no-private-data");
    }
}
