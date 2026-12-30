using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void InvestorCityShiftControls(Action<bool,string> check){
        var f=InvestorExample(city:true,details:true,alternate:true);
        const string id="23397745664358941234567898762345";
        J View(bool later)=>FlagEdit(later?f.W.After:f.W.Before,v=>{
            v["Economy"]!["MoneyNetExact"]=later?531.628m:529.628m;
            v["Economy"]!["ResearchNetExact"]=later?721.754m:719.422m;
            for(int i=0;i<2;i++){
                var city=v["Settlements"]![i]!;city["Name"]=i==0?"Testford":"Ash";
                var z=city["LiveMeasures"]!;
                z["ExactYields"]!["Industry"]=i==0?(later?141.9m:140.8m):103m;
                z["Growth"]=new JsonObject{{"Net",i==0?2m:later?54.499m:52.399m}};
            }
        });
        const string foot="\n- **Updated this turn** Influence=465.854\n"+
          "  - *Affected City Shifts vs previous observation \u0060[L2.4]\u0060*: Testford: Ind \u0060140.8->141.9/t\u0060; Ash: FoodNet \u0060+52.399->+54.499/t\u0060\n"+
          "  - *Empire Macro Shift vs previous observation \u0060[L2.3]\u0060*: MoneyNet \u0060+529.628->+531.628/t\u0060, SciNet \u0060+719.422->+721.754/t\u0060";
        var receipt=f.W.Primary.S("VerificationMessage");
        InvestorFixture Prepare(string main,string tail=foot){
            string body="SUCCESS: "+main+tail;
            var w=f.W with{ExactReceiver=39,Before=View(false),After=View(true),Body=body,
                Primary=FlagEdit(f.W.Primary,p=>p["VerificationMessage"]=main)};
            return f with{W=w,Order=FlagEdit(f.Order,z=>{z["ReceiptId"]=id;z["VerificationMessage"]=main;}),
                Tool=FlagEdit(f.Tool,z=>{z["ReceiptId"]=id;z["IsEndTurnGate"]=false;
                    z["Delivery"]!["BodyChars"]=body.Length;z["Delivery"]!["BodySha256"]=Digest(body);})};
        }
        var ok=Prepare(receipt);
        void Case(InvestorFixture fixture,string tag,bool want=false,bool postUse=false){
            var t=new Trial(new TransitControl([fixture.Order],[fixture.Tool]));
            var w=fixture.W;var a=fixture.A;var b=fixture.B;
            t.CheckInvestor(w,fixture.Order,fixture.Tool,0,1);
            void Test(bool result,string what)=>check(result,"InvestorShift."+tag+"."+what);
            Test(t.checks.Count(x=>x.Stage=="FeedbackFacts" && x.Status=="Match")== (want?1:0),"Whole");
            Test(t.checks.Count(x=>x.Stage=="InvestorDetail" && x.Status=="Match")== (want?1:0),"Detail");
            Test(t.checks.Count(x=>x.Stage=="InvestorPostUse" && x.Status=="Match")== (postUse?1:0),"PostUse");
            if(!want)return;
            var pre=FlagJson(new{SandboxFrame=a.Frame,Sha256=Digest(w.Before.GetRawText())});
            var post=FlagJson(new{SandboxFrame=b.Frame,Sha256=Digest(w.After.GetRawText())});
            t.directByView[pre.S("Sha256")]=a;t.directByView[post.S("Sha256")]=b;
            t.revisions[(w.T,a.Frame)]=[a.Snapshot];t.revisions[(w.T,b.Frame)]=[b.Snapshot];
            foreach(string k in new[]{"ActionFrames","ExecutionPair","OrderReceipt","OrderReceipt"})
                t.checks.Add(new(k,w.T,w.Seat,w.Round,w.Frame,"fixture","Match","1","1"));
            var direct=t.DirectResult(w,pre,post,t.checks.ToArray());
            Test(direct.State=="Match" && direct.Evidence=="OwnNewExtractorAndNativeBalances","Independent");
            Test(InvestorFeedback(w,ReadInvestor(w)!,fixture.Tool)=="UnboundInvestorNotices","Prior");
        }
        Case(ok,"Complete",true);
        // Authoritative after-action notice. Re-sign mutated text to exercise semantic checks too.
        const string notice=" F254 Power Investor meter 0/2.5 (ActionNotReady). No tile is ready. Recheck before investing again.";
        string With(string note)=>receipt.Insert(receipt.IndexOf('\n'),note);
        var signed=Prepare(With(notice));
        Case(signed,"NewReceipt",true,true);
        var other=InvestorExample(city:true,details:true);
        var alternate=signed with{W=signed.W with{Args=other.W.Args},
            Tool=FlagEdit(signed.Tool,z=>{z["ToolName"]="use_affinity";z["ArgumentsJson"]=other.W.Args.GetRawText();})};
        Case(alternate,"AffinityReceipt",true,true);
        Case(alternate with{W=alternate.W with{ExactReceiver=0}},"AffinityNoReceiver");
        Case(Prepare(With(notice.Replace("F254","F255"))),"AdjacentFrame");
        Case(Prepare(With(notice.Replace("2.5","5"))),"WrongThreshold");
        Case(Prepare(With(notice.Replace("0/2","1/2"))),"WrongMeter");
        Case(Prepare(With(notice.Replace("ActionNotReady","None"))),"InventedReadiness");
        Case(Prepare(With(notice+notice)),"RepeatedNotice");
        Case(Prepare(receipt,foot+notice),"NoticeOutsideMessage");
        Case(signed with{W=signed.W with{ExactReceiver=0}},"NewUnsent");
        Case(signed with{W=signed.W with{After=FlagEdit(signed.W.After,z=>
          z["EraAndCulture"]!["PowerInvestor"]!["Stock"]=1m)}},"ConflictingMirror");
        Case(signed with{W=signed.W with{Before=FlagEdit(signed.W.Before,z=>{
          z["EraAndCulture"]!["PowerInvestor"]!["StockExact"]=2m;
          z["EraAndCulture"]!["PowerInvestor"]!["Stock"]=2m;})}},"NotFullBefore");
        Case(signed with{W=signed.W with{After=FlagEdit(signed.W.After,z=>
          z["EraAndCulture"]!["PowerInvestor"]!["FailureFlags"]="None")}},"ClearedFlag");
        Case(signed with{Tool=FlagEdit(signed.Tool,z=>z["Delivery"]!["ReturnedObservation"]=44)},"WrongReturnClock");
        Case(signed with{Order=FlagEdit(signed.Order,z=>z["VerificationMessage"]=receipt)},"StaleRow");
        Case(Prepare(With(notice),foot.Replace("141.9","140.8")),"NewWrongShift");
        Case(ok with{W=ok.W with{ExactReceiver=0}},"NoReceiver");
        Case(ok with{W=ok.W with{ExactReceiver=33}},"SameCall");
        Case(ok with{W=ok.W with{Delivery="NoFollowingRequest"}},"NoRequest");
        void Tool(string tag,Action<JsonNode> change)=>Case(ok with{Tool=FlagEdit(ok.Tool,change)},tag);
        Tool("Clock",z=>z["Delivery"]!["ReturnedObservation"]=44);
        Tool("WrongSeat",z=>z["EmpireIndex"]=2);
        Tool("Pending",z=>z["PendingVerification"]=true);
        Tool("Hash",z=>z["Delivery"]!["BodySha256"]=Digest("replace"));
        Tool("Extra",z=>z["Delivery"]!["OrderText"]=new JsonObject());
        Tool("NotOne",z=>z["OrderRows"]=2);
        Case(Prepare(receipt.Replace("2097","2098")),"WrongCity");
        Case(Prepare(receipt.Replace("2109","2110")),"WrongFacility");
        Case(Prepare(receipt.Replace("8->11","8->10")),"WrongAccess");
        Case(Prepare(receipt.Replace("475.854","475.884")),"WrongStock");
        Case(Prepare(receipt.Replace("Money change 0.","Money change 2.")),"NetNotBalance");
        Case(Prepare(receipt.Replace("3 -> 4","3 -> 5")),"WrongStars");
        Case(Prepare(InvestorExample(city:true,alternate:true).W.Primary.S("VerificationMessage")),"ShortLegacy");
        Case(Prepare(receipt,foot.Replace("Ash","Town")),"ShiftName");
        Case(Prepare(receipt,foot.Replace("54.499","54.498")),"Growth");
        Case(Prepare(receipt,foot.Replace("141.9","149.9")),"Industry");
        Case(Prepare(receipt,foot.Replace("721.754","719.422")),"Science");
        Case(Prepare(receipt,foot.Replace("531.628","529.628")),"CashRate");
        Case(Prepare(receipt,foot.Split('\n')[1]),"Omitted");
        Case(Prepare(receipt,foot+"\nExtra"),"Surplus");
        void Post(string label,Action<JsonNode> edit)=>Case(ok with{W=ok.W with{After=FlagEdit(ok.W.After,edit)}},label);
        Post("Pop",z=>z["Settlements"]![0]!["LiveMeasures"]!["ExactYields"]!["Population"]=10);
        Post("Missing",z=>z["Settlements"]![1]!["LiveMeasures"]!["Growth"]=null);
        Post("Owner",z=>z["Settlements"]![0]!["OwnerEmpireIndex"]=1);
        Post("Alias",z=>z["Settlements"]![1]!["Name"]="Testford");
        Post("Mirror",z=>z["Economy"]!["MoneyStockExact"]=19);
    }
}
