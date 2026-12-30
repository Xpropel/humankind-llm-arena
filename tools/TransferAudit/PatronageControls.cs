using System.Globalization;
using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;
internal sealed partial class Trial
{
    sealed record PatronTest;
    Trial(PatronTest _){path=output=game=load=id="";m=default;calls=tools=orders=views=[];live=preparation=false;}
    static J PJ(object v)=>JsonSerializer.SerializeToElement(v);
    static J PE(J old,Action<JsonNode> change){
        var node=JsonNode.Parse(old.GetRawText())!;
        change(node);return Parse(node.ToJsonString());
    }
    sealed record PatronCase(ActionWitness W,J Tool,J Pre,J Post,J Previous,J Historical,J Denied,J Receipt,J Ticket,string Rejection);
    static PatronCase PatronExample(){
        // Fixed projections for a successful recurring investment and a prior dispatch that expired.
        static object Reading(int Frame,int MoneyNetMilli,int InfluenceNetMilli,int Lag100ns,int Revision)
            =>new{Frame,MoneyMilli=444099,InfluenceMilli=1041000,MoneyNetMilli,InfluenceNetMilli,Lag100ns,Revision};
        static object Sample(int Frame,int Observation,int InfluenceLevel,int InfluenceBeginTurn,int MyPatronageNet,int InfluenceNet)
            =>new{Frame,Observation,InfluenceLevel,InfluenceBeginTurn,MyPatronageNet,InfluenceNet};
        var f=PJ(new{
            Quotes=new{MoneyCost=new[]{15,30,60},InfluenceCost=new[]{10,20,40}},
            IndependentClockedReadings=new[]{Reading(28,105560,276000,1563436,1),Reading(151,93200,276000,1602168,1),
             Reading(169,93200,276000,414417090,1),Reading(170,93200,276000,51307728,0),Reading(229,93200,276000,1105825,0),
             Reading(264,93200,276000,120906,0),Reading(278,93200,276000,202281975,1),Reading(281,93200,266000,2233313,0)},
            Attempts=new[]{
                new{BodySha256="BC7F54660C0E630356CC732037082273F5A0288B3899E43B286A444AF2B1B50A",View=new[]{Sample(169,94,1,146,4,276),Sample(170,99,1,146,4,276)}},
                new{BodySha256="556BF476C9E7F549D10EEB02C1AC2A0C19F9BEF72B63EF219C09D9F8C9E7AFCC",View=new[]{Sample(278,115,1,146,4,276),Sample(281,116,2,149,6,266)}}
            }
        });
        var seen=f.List("IndependentClockedReadings").ToArray();
        var denied=f.List("Attempts").First();var ok=f.List("Attempts").Last();
        const int t=149,s=2;
        DateTimeOffset Clock(int frame)=>DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(frame*3);
        const string id="order",kind="patronize_minor",native="OrderPatronizeMinorEmpire";
        var parameters=PJ(new{minorEmpireIndex="4",currency="Influence",investment="Medium"});
        var arg=PJ(new{op="patronize",minorId=4,currency="Influence",level="Medium"});
        var ticket=PJ(new{ActionId=id,ActionType=kind,OrderType=native,Succeeded=true,IsTimeout=false,
            OutcomeKind=1,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        var tiers=new List<object>();
        foreach(string currency in new[]{"Money","Influence"}){
            string[] names={"Low","Medium","High"};
            var costs=f.P("Quotes").List(currency+"Cost").Select(k=>k.GetInt32()).ToArray();
            for(int i=0;i<3;i++)tiers.Add(new{Currency=currency,Tier=names[i],Cost=costs[i],CostExact=costs[i],
                PatronageGain=i+1,PatronageGainExact=i+1});
        }
        // The two relevant formations and the rest of the 23-member roster are
        // projected into a local fixture. Unrelated military identifiers are synthetic.
        object[] Forces(bool previous,bool raw){
            var list=new List<object>();
            void Add(int army,int tile,int strength,int[] members){
                if(raw)list.Add(new{Id=army,TileIndex=tile,Members=members.Select(n=>new{Id=n,Name="sample"+n,StrengthRaw=n==7782?48000:37000})});
                else list.Add(new{ArmyGuid=army,OwnerEmpireIndex=2,TileIndex=tile,CombatStrengthExact=strength,UnitsTotalCount=members.Length,
                    Units=members.Select(n=>new{UnitGuid=n,DefinitionName="sample"+n}),OwnCondition=new{OwnRosterVerified=true}});
            }
            Add(5874,1688,previous?37:85,previous?[5035]:[5035,7782]);
            if(previous)Add(7783,1764,48,[7782]);
            for(int k=0;k<7;k++)Add(8000+k,100+k,k==0?103:100,[9000+k*3,9001+k*3,9002+k*3]);
            return list.ToArray();
        }
        J View(bool after){
            var row=(after?ok.List("View").Last():ok.List("View").First());
            int frame=row.I("Frame"),personal=row.I("MyPatronageNet"),rate=row.I("InfluenceNet");
            var m=new{GameId="fixture",LoadId="local",BridgeVersion="0.6.20",SandboxFrame=frame,
                SeatObservationSequence=row.I("Observation"),EmpireIndex=s,Turn=t,WorldWidth=76,WorldHeight=43,
                NumberOfMajorEmpires=4,IsAlive=true,CapturedAtUtc=Clock(frame)};
            var party=new{MinorEmpireIndex=4,HasActiveViewerPatronage=true,PatronizeFailures="None",EnactedTreatiesKnown=true,
                EnactedTreatiesCount=2,EnactedTreaties=new[]{"OpenContact","ScienceCollaboration"},CurrentPermission="NonAggression, AllowInvestment",
                MyPatronageNet=personal,MyPatronageNetExact=personal,MyPatronageStock=212,MyPatronageStockExact=212,MyPatronageShare=.152m,
                MyPatronageShareExact=.152m,MoneyInvestmentLevel=1,MoneyInvestmentTurnBegin=146,InfluenceInvestmentLevel=row.I("InfluenceLevel"),
                InfluenceInvestmentTurnBegin=row.I("InfluenceBeginTurn"),PatronageLevelApplied=1,PatronageLevelForScore=1,
                InvestmentTiers=tiers,LowMoneyPatronageCost=15,MediumMoneyPatronageCost=30,HighMoneyPatronageCost=60,
                LowInfluencePatronageCost=10,MediumInfluencePatronageCost=20,HighInfluencePatronageCost=40};
            var e=new{FixedPointScale=1000,MoneyStockRaw=444099,MoneyStock=444.099m,MoneyStockExact=444.099m,
                InfluenceStockRaw=1041000,InfluenceStock=1041,InfluenceStockExact=1041,MoneyNet=93.2m,MoneyNetExact=93.2m,
                InfluenceNet=rate,InfluenceNetExact=rate,ResearchNet=612.1m,ResearchNetExact=612.1m,UnitCollectionUpkeepExact=-303};
            return PJ(new{Meta=m,UnavailableSections=Array.Empty<string>(),Diplomacy=new{KnownMinorFactions=new[]{party}},
                Economy=e,Military=new{OwnArmies=Forces(false,false)}});
        }
        J Native(int frame){
            var q=seen.Single(x=>x.I("Frame")==frame);
            var balance=new{Money=q.I("MoneyMilli"),Influence=q.I("InfluenceMilli"),InfluenceRate=q.I("InfluenceNetMilli"),
                EconomyRate=q.I("MoneyNetMilli"),ResearchRate=frame==28?592753:612100};
            var raw=PJ(new{Frame=frame+1,Seat=2,EconomicReadback=1,MinorTreatyReadback=1,Balances=balance,
                Armies=new[]{new{Id=7783,Column=16,Row=23,Units=new[]{7782}}},
                MinorTreaties=new{Viewer=s,Relations=new[]{new{Viewer=s,Minor=4,ActiveMask=9,PermissionMask=40}}}});
            var self=new{Seat=s,MoneyStock=balance.Money,InfluenceStock=balance.Influence,MoneyNet=balance.EconomyRate,
                InfluenceNet=balance.InfluenceRate,ResearchNet=balance.ResearchRate,OwnArmies=Forces(frame==264,true),Simulation=raw};
            var time=Clock(frame).AddTicks(-q.I("Lag100ns"));
            return PJ(new{Game="fixture",Load="local",Turn=t,Frame=frame,Revision=q.I("Revision"),Tiles=76*43,One=1000,DetailSchema=3,
                EconomicReadback=1,MinorTreatyReadback=1,BeganUtc=time.AddMilliseconds(-10),Utc=time,Seats=new[]{self}});
        }
        var trial=new ActionWitness(t,s,1,9,281,kind,native,parameters,arg,View(false),View(true),"",null){Primary=ticket};
        var facts=PatronViews(trial)??throw new InvalidDataException();
        const string prefix="- **[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT]**: Army `7783` @ (16,23) [Str=`48`, Units=`1`] destroyed/removed mid-turn during simultaneous play! Live `OwnArmies=8` (`TotalStrength=788`, `UnitUpkeep=-303.0/t`). All HUD panels and map tools now reflect your live surviving roster.";
        const string macro="  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+105.56->+93.2/t`, SciNet `+592.753->+612.1/t`";
        const string expired="ERROR [DispatchExpired] DispatchExpired. No order sent. Refresh the relevant player panel before deciding.";
        string body=prefix+"\n"+macro+"\n\n"+PatronHeader(facts);
        Require(Digest(body)==ok.S("BodySha256") && Digest(expired)==denied.S("BodySha256"),"approved vocabulary");
        J Tool(bool accepted){
            int start=accepted?278:169,end=accepted?281:170;string text=accepted?body:expired;
            var k=new{UnavailableSections=Array.Empty<string>(),Selections=new object?[]{null}};
            return PJ(new{Turn=t,EmpireIndex=s,Round=accepted?9:7,ToolCallId=accepted?id:"expired",ToolName="minor_action",
                ReceiptId=accepted?"receipt":"prior",OrderRows=1,VerifiedActions=accepted?1:0,PendingVerification=false,
                ArgumentsJson=arg.GetRawText(),Succeeded=accepted,ErrorCode=accepted?null:"DispatchExpired",
                Observation=new{GameId="fixture",LoadId="local",Turn=t,EmpireIndex=s,InputFrame=start,ReturnedFrame=end,
                    ActionIds=new[]{accepted?id:"expired"},Input=k,Returned=k},
                Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=start,ReturnedFrame=end,
                    InputObservation=accepted?115:94,ReturnedObservation=accepted?116:99,
                    InputCapturedAtUtc=Clock(start),ReturnedCapturedAtUtc=Clock(end)}});
        }
        var no=PJ(new{ActionId="expired",ActionType=kind,OrderType="",OrderResponse="DispatchExpired",IsTimeout=false,Succeeded=false,
            PostOrderResponse=(string?)null,PostOrderResponseValue=(int?)null,OutcomeKind=0});
        var record=PE(no,n=>{n["Turn"]=149;n["EmpireIndex"]=2;n["Round"]=7;n["ReceiptId"]="prior";n["Outcome"]="Rejected";
            n["Parameters"]=JsonNode.Parse(parameters.GetRawText());});
        return new(trial with{Body=body},Tool(true),Native(278),Native(281),Native(264),Native(28),record,Tool(false),no,expired);
    }
    static (string Effect,string? Feedback,string Target) PatronRun(PatronCase z){
        var trial=new Trial(new PatronTest());var w=z.W;
        J Register(J snap){
            int n=snap.I("Frame");var sim=snap.List("Seats").Single().P("Simulation");
            var m=PJ(new{WorldWidth=76,WorldHeight=43});
            string h=Digest(n.ToString());
            trial.RegisterDirect(snap,sim,m,h,149,2,n,1000,"AsOf");
            return PJ(new{Sha256=h,SandboxFrame=n});
        }
        Register(z.Historical);Register(z.Previous);
        var pre=Register(z.Pre);var post=Register(z.Post);
        trial.CheckPatronage(w,z.Tool);
        var proof=trial.checks.ToList();
        foreach(var stage in new[]{"ExecutionPair","ActionFrames","OrderReceipt","OrderReceipt"})
            proof.Add(new(stage,149,2,9,281,"fixture","Match","1","1"));
        var result=trial.DirectResult(w,pre,post,proof.ToArray());
        trial.checks.Clear();trial.checks.AddRange(proof);
        var order=PJ(new{Turn=149,EmpireIndex=2,Round=9,ActionId=w.Primary.S("ActionId"),ActionType=w.Kind});
        trial.RecordOutcome(order,z.Tool,0,0,w.Delivery,w.Body,result);
        var recorded=trial.outcomes.Single();
        if(recorded.Returned=="LegacyLossNotice"){
            Require(recorded.Receipt=="FullBody" && !FullyReturned(recorded) && !trial.Specific(recorded) &&
                !trial.AlignedReceipt(recorded) && proof.Single(k=>k.Key=="Patronage.TwoTiersAndNet").Status=="Match","legacy-no-whole-credit");
        }
        return (recorded.State,recorded.Returned,result.State);
    }

    private static void PatronControls(Action<bool,string> check){
        var f=PatronExample();var w=f.W;
        void Check(bool ok,string key)=>check(ok,"Patronage."+key);
        var good=PatronRun(f);
        Check(good==("Match","LegacyLossNotice","ContextOnly"),"legacy-no-full-specific-or-aligned-credit");
        PatronCase Message(string text)=>f with{W=w with{Body=text},Tool=PE(f.Tool,n=>{
            n["Delivery"]!["BodyChars"]=text.Length;n["Delivery"]!["BodySha256"]=Digest(text);})};
        string header=w.Body.Split('\n')[3];
        Check(PatronRun(Message(header))==("Match","Match","ContextOnly"),"unwrapped-result");
        string current="- **[OWN ARMY MEMBERS RELOCATED]** Former armyId=7783 is no longer listed. Your roster still shows "+
            "unitId=7782 now in own armyId=5874 (F264 -> F278).\n\n"+header;
        Check(PatronRun(Message(current))==("Match","Match","ContextOnly"),"current-member-continuity");
        Check(PatronRun(f with{W=w with{Body=current}}).Feedback=="Mismatch","cannot-substitute-old-receipt");
        void Invalid(PatronCase data,string key){
            var x=PatronRun(data);Check(x.Effect!="Match" && x.Feedback!="Match" && x.Target!="Match" && x.Target!="ContextOnly",key);
        }
        static JsonNode Minor(JsonNode n)=>n["Diplomacy"]!["KnownMinorFactions"]![0]!;
        static JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
        static JsonNode Sim(JsonNode n)=>Seat(n)["Simulation"]!;
        static JsonNode Rel(JsonNode n)=>Sim(n)["MinorTreaties"]!["Relations"]![0]!;
        void First(Action<JsonNode> edit,string k)=>Invalid(f with{W=w with{Before=PE(w.Before,edit)}},k);
        void Last(Action<JsonNode> edit,string k)=>Invalid(f with{W=w with{After=PE(w.After,edit)}},k);
        void Tool(Action<JsonNode> edit,string k)=>Invalid(f with{Tool=PE(f.Tool,edit)},k);
        void Raw(Action<JsonNode> edit,string k){
            var x=PatronRun(f with{Post=PE(f.Post,edit)});
            Check(x.Effect=="Match" && x.Feedback=="LegacyLossNotice" && x.Target is "Unavailable" or "Mismatch",k);
        }
        void Wording(string text,string k)=>Check(PatronRun(Message(text))==("Match","Mismatch","ContextOnly"),k);
        Invalid(f with{W=w with{Primary=f.Ticket}},"expired-ticket");
        Invalid(f with{W=w with{Primary=PE(w.Primary,n=>n["OrderType"]="OrderEnactTreatyMinorEmpire")}},"treaty-ticket");
        Invalid(f with{W=w with{Primary=PE(w.Primary,n=>n["PostOrderResponseValue"]=0)}},"invalid-post");
        Invalid(f with{W=w with{Parameters=PE(w.Parameters,n=>n["minorEmpireIndex"]="5")}},"wrong-peer");
        Invalid(f with{W=w with{Args=PE(w.Args,n=>n["currency"]="Money")}},"currency");
        Invalid(f with{W=w with{Args=PE(w.Args,n=>n["level"]="High")}},"tier");
        Invalid(f with{W=w with{Args=PE(w.Args,n=>n["unused"]=1)}},"extra-field");
        First(n=>Minor(n)["InfluenceInvestmentLevel"]=2,"already-medium");
        First(n=>Minor(n)["InfluenceInvestmentTurnBegin"]=149,"same-turn");
        First(n=>Minor(n)["PatronizeFailures"]="Blocked","preflight-failure");
        First(n=>Minor(n)["LowInfluencePatronageCost"]=11,"old-quote");
        First(n=>Minor(n)["InvestmentTiers"]![4]!["Tier"]="Low","duplicate-tier");
        Last(n=>Minor(n)["InfluenceInvestmentLevel"]=1,"no-change");
        Last(n=>Minor(n)["InfluenceInvestmentTurnBegin"]=146,"wrong-effective-turn");
        Last(n=>Minor(n)["PatronageLevelApplied"]=2,"applied-is-different");
        Last(n=>Minor(n)["PatronageLevelForScore"]=2,"score-is-different");
        Last(n=>Minor(n)["HasActiveViewerPatronage"]=false,"inactive");
        Last(n=>Minor(n)["MyPatronageStockExact"]=215,"stock-instead-of-rate");
        Last(n=>Minor(n)["MoneyInvestmentLevel"]=2,"second-currency");
        Last(n=>Minor(n)["MyPatronageNetExact"]=4,"personal-no-change");
        Last(n=>Minor(n)["CurrentPermission"]="None","permission-lost");
        Last(n=>Minor(n)["EnactedTreatiesCount"]=3,"miscount");
        Last(n=>Minor(n)["MinorEmpireIndex"]=5,"wrong-target");
        Last(n=>n["Diplomacy"]!["KnownMinorFactions"]!.AsArray().Add(Minor(n).DeepClone()),"duplicate-target");
        Last(n=>n["Economy"]!["InfluenceStockRaw"]=1040999,"stock-milli");
        Last(n=>{n["Economy"]!["InfluenceNetExact"]=267;n["Economy"]!["InfluenceNet"]=267;},"wrong-delta");
        Last(n=>n["Meta"]!["EmpireIndex"]=3,"other-seat");
        Last(n=>n["Meta"]!["LoadId"]="other","other-load");
        Last(n=>n["Meta"]!["SeatObservationSequence"]=115,"old-clock");
        Last(n=>n["UnavailableSections"]!.AsArray().Add("Diplomacy"),"missing");
        Tool(n=>n["ToolCallId"]="other","other-tool-id");
        Tool(n=>n["Delivery"]!["ReturnedObservation"]=115,"wrong-observation");
        Tool(n=>n["Observation"]!["ActionIds"]![0]="wrong","unbound-action");
        Raw(n=>n["Game"]="other","native-game");
        Raw(n=>n["Load"]="other","native-load");
        Raw(n=>n["Utc"]=w.After.P("Meta").P("CapturedAtUtc").GetDateTimeOffset().AddTicks(1),"future");
        Raw(n=>Sim(n)["Frame"]=283,"inner-plus-two");
        Raw(n=>Rel(n)["Viewer"]=3,"mask-foreign");
        Raw(n=>Rel(n)["ActiveMask"]=40,"mask-not-level");
        Raw(n=>Rel(n)["PermissionMask"]=9,"swapped-mask");
        Raw(n=>Sim(n)["MinorTreaties"]!["Relations"]!.AsArray().Add(Rel(n).DeepClone()),"duplicate-mask");
        Raw(n=>Sim(n)["Balances"]!["InfluenceRate"]=266001,"native-rate");
        Raw(n=>Seat(n)["InfluenceNet"]=266001,"outer-rate");
        Raw(n=>Sim(n)["Balances"]!["Influence"]=1031000,"false-stock-debit");
        Raw(n=>Sim(n)["Balances"]!["Money"]=null,"missing-money");
        Wording(current.Replace("F278","F281"),"alert-at-wrong-obs");
        Wording(current.Replace("F264","F229"),"stale-base");
        Wording(current.Replace("5874","7783"),"wrong-new-owner");
        Wording(current.Replace("7782","5035"),"wrong-unit");
        Wording(current.Replace("7783","7000"),"wrong-old-owner");
        Wording(current.Replace("\n\n","\n"+w.Body.Split('\n')[1]+"\n\n"),"cannot-attach-stale-macro");
        var sample=Message(current);
        Check(PatronRun(sample with{W=sample.W with{After=PE(w.After,n=>n["Military"]!["OwnArmies"]![0]!["Units"]![1]!["DefinitionName"]="other")}}).Feedback=="Mismatch","changed-definition");
        Check(PatronRun(sample with{Previous=PE(f.Previous,n=>Seat(n)["OwnArmies"]![1]!["Members"]![0]!["Name"]="other")}).Feedback=="Mismatch","old-definition");
        Wording(header.Replace("minorId=4","minorId=5"),"wrong-receiver");
        Wording(header.Replace("Influence L1","Influence L0"),"wrong-start");
        Wording(header.Replace("Money L1 -> L1","Money L1 -> L2"),"wrong-other-tier");
        Wording(header.Replace("+6.0","+5.0"),"wrong-personal-rate");
        Wording(header+"\n"+header,"duplicate-claim");
        Wording(header+" Charged 10.","false-payment");
        Wording(w.Body.Replace("7783","7784"),"wrong-army-alert");
        Wording(w.Body.Replace("105.56","109.56"),"wrong-history");
        Wording(w.Body.Replace("612.1","610.1"),"wrong-current-research");
        Wording(w.Body.Replace("788","789"),"wrong-strength");
        Wording(w.Body.Replace("Units=`1`","Units=`2`"),"wrong-count");
        Wording(w.Body.Replace("\n\n","\n"),"missing-blank-line");
        Wording(w.Body.Split('\n')[0]+"\n"+header,"prefix-not-separate");
        Check(PatronRun(f with{Tool=PE(f.Tool,n=>n["Delivery"]!["BodySha256"]=new string('0',64))}).Feedback=="Mismatch","bad-digest");
        Check(PatronRun(f with{W=w with{Body="",Delivery="Pending"}})==("Match","Pending","ContextOnly"),"no-backfill");
        Check(PatronRun(f with{Previous=PE(f.Previous,n=>Seat(n)["OwnArmies"]![1]!["Members"]![0]!["Id"]=9812)}).Feedback=="Mismatch","member-substitution");
        Check(PatronRun(f with{Historical=PE(f.Historical,n=>n["Load"]="other")}).Feedback=="Mismatch","wrong-history-scope");
        Check[] Expire(PatronCase data,string? delivery=null){
            var trial=new Trial(new PatronTest());
            trial.CheckPatronExpiry(data.Denied,data.Receipt,data.Ticket,data.Rejection,delivery);
            return trial.checks.ToArray();
        }
        var first=Expire(f);
        Check(first.Length==2 && first.All(z=>z.Stage=="PatronageNoPost" && z.Status=="Match"),"expiry-receipt");
        Check(!Dispatched(f.Denied)&&!Preflight(f.Denied),"no-denominator");
        Check(Expire(f,"Pending").Last().Status=="Pending","expiry-no-delivery");
        Check(Expire(f with{Rejection=header}).Last().Status!="Match","late-success-not-expiry");
        void NoPost(PatronCase q,string key)=>Check(Expire(q).First().Status=="Mismatch",key);
        NoPost(f with{Ticket=w.Primary},"new-ticket-old-expiry");
        NoPost(f with{Denied=PE(f.Denied,n=>n["PostOrderResponse"]="Valid")},"post-present");
        NoPost(f with{Denied=PE(f.Denied,n=>n["OrderType"]="OrderPatronizeMinorEmpire")},"native-type-present");
        NoPost(f with{Receipt=PE(f.Receipt,n=>n["VerifiedActions"]=1)},"nonzero-verified");
        NoPost(f with{Receipt=PE(f.Receipt,n=>n["ReceiptId"]="receipt")},"wrong-receipt");
        NoPost(f with{Ticket=PE(f.Ticket,n=>n["IsTimeout"]=true)},"timeout-was-not-expiry");
    }
}
