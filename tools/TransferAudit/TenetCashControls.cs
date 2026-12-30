using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TenetCashControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,ActionWitness seed)
    {
        static J Data(object x)=>JsonSerializer.SerializeToElement(x);
        const string choice="HarnessBelief";
        const string title="- Before pick_tenet at F196 O36, your treasury was 400.116 Money. The following changes were already visible before this order.";
        const string macro="  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+295.12->+300.37/t`";
        foreach(bool validCounts in new[]{false,true}){
            string kind=validCounts?"Within.":"NoCap.";
            void C(bool ok,string id)=>check(ok,"TenetCash."+kind+id);
            static DateTimeOffset When(bool later)=>DateTimeOffset.UnixEpoch.AddSeconds(later?2:1);
            J View(bool post){
                int level=post?3:2,remaining=post?4:5;
                object Town(int i){
                    int cost=40+120*i;
                    return new{OwnerEmpireIndex=1,SettlementGuid=1000+i,Status="City",IsAbleToProduce=true,Name="Test"+i,TileIndex=130+i,
                      ObservedConstructionQueueLength=1,ConstructionQueue=new[]{new{QueueIndex=0,ConstructionId=20+i,DefinitionName="Improvement_"+i,
                        Category="SettlementImprovement",TargetTileIndex=-1,TargetRow=-1,TargetColumn=-1,FailureFlags="None",BuyoutMoneyExact=cost,
                        BuyoutMoneyCost=cost,Presentation=new{MoneyAllowed=true,MoneyAffordable=cost<=400,Frozen=false,FailureFlags="None"}}}};
                }
                return Data(new{Meta=new{Turn=36,EmpireIndex=1,SandboxFrame=post?199:196,SeatObservationSequence=post?37:36,BridgeVersion="0.6.20",
                        GameId="g",LoadId="l",IsAlive=true,CapturedAtUtc=When(post),WorldWidth=76,WorldHeight=43,WorldWrap=true},
                    UnavailableSections=Array.Empty<int>(),Settlements=Enumerable.Range(0,5).Select(Town),
                    Economy=new{FixedPointScale=1000,MoneyStock=400.116m,MoneyStockExact=400.116m,MoneyStockRaw=400116,MoneyNet=300.37m,MoneyNetExact=300.37m,
                        ResearchNet=874.994m,ResearchNetExact=874.994m,FaithTotalExact=132m},
                    Religion=new{StateReligionIndex=1,FollowersCount=88,StateReligionTotalFollowersCount=88,TenetsExclusive=true,CurrentTierIndex=level,
                        StateReligionHolySiteCap=post || validCounts?4:3,StateReligionHolySiteCount=4,MaxTenetTierIndex=4,NextTierFailureFlags=post?"NotEnoughFollowers":"None",
                        KnownReligions=new[]{new{ReligionIndex=1,ReligionStatus="Active",LeaderEmpireIndex=1,Tier=level,
                            AdoptedTenetNames=post?new[]{"a","b","c",choice}:new[]{"a","b","c"},FollowersCount=88,ViewerFollowers=88}},
                        Tenets=new[]{new{DefinitionName=choice,IsAvailable=!post,OwnerReligionIndex=post?1:(int?)null,TierIndex=3,FollowersThreshold=85,
                            RemainingTenets=remaining}},TenetTiers=new[]{new{TierIndex=3,CanChoose=!post,FailureFlags="None",FollowersThreshold=85,NumberOfRemainingTenets=remaining},
                            new{TierIndex=4,CanChoose=false,FailureFlags="NotEnoughFollowers",FollowersThreshold=145,NumberOfRemainingTenets=4}}}});
            }
            var before=View(false);var after=View(true);
            string[] prices=Enumerable.Range(0,5).Select(i=>{
                int cost=40+120*i;
                return $"cityId={1000+i} constructionId={20+i} cost {cost}, "+(cost<=400?Number(400.116m-cost)+" left":"short "+Number(cost-400.116m));
            }).ToArray();
            string line="- Buyout estimates F196, each from 400.116 Money | "+string.Join(" | ",prices)+" | 5/5 estimates shown.";
            string alert="- **Updated this turn** Money=400.116\n"+line+"\n"+macro+"\n\n";
            string main="SUCCESS: Adopted Religious Tenet `HarnessBelief` (StateReligionIndex=`1`, Tier=`3`)! Tier 2 -> 3. Worldwide followers 88 at choice, threshold 85."+
                " F199 followers 88 local, 88 worldwide."+(validCounts?" Holy sites 4/4 -> 4/4.":"")+" Tier 4 requires 145 worldwide followers. Short by 57.";
            string prefix=title+"\n"+alert;
            string body=prefix+main;
            var args=Data(new{tenet=choice});
            var action=seed with{Seat=1,T=36,Phase=1,Frame=199,Round=4,ExactReceiver=42,Args=args,
                Parameters=Data(new{tenetName=choice,orderKind="OrderChooseNextTenet",expectedReligion="1",expectedTier="3"}),
                Before=before,After=after,Body=body,Primary=edit(seed.Primary,j=>{j["VerificationMessage"]=main[9..];j["OutcomeKind"]=1;})};
            J Tool(string text,string? lead){
                var t=Data(new{ToolName="pick_tenet",Turn=36,EmpireIndex=1,Round=4,ToolCallId="action",ReceiptId="receipt",ProviderCallSequence=35,
                    OrderRows=1,VerifiedActions=1,PendingVerification=false,IsEndTurnGate=false,ErrorCode="",Succeeded=true,ArgumentsJson=args.GetRawText(),
                    Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=196,InputObservation=36,InputCapturedAtUtc=When(false),
                        ReturnedFrame=199,ReturnedObservation=37,ReturnedCapturedAtUtc=When(true)}});
                if(lead==null)return t;
                object Part(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
                return edit(t,x=>x["Delivery"]!["OrderText"]=JsonSerializer.SerializeToNode(new{
                    Schema=1,Action=seed.Kind,Leading=Part(lead),Reply=Part(text[lead.Length..]),Trailing=(object?)null}));
            }
            var issued=Tool(body,prefix);
            var reader=ChosenTier(action);
            C(reader!=null && PromotionText(main,reader)==true && PromotionText(body,reader)==false && TenetSites(reader)==validCounts,"Expected");
            bool Run(ActionWitness w,J tool,bool framed,bool diagnostic,bool otherFirst=false){
                var earlier=edit(tool,j=>j["ToolCallId"]="other");
                var trial=new Trial(new TransitControl([],otherFirst?[earlier,tool]:[tool]));
                trial.CheckNextFaith(w,tool);
                var notes=trial.checks.Where(k=>k.Stage=="TenetNotice").ToArray();
                return trial.checks.Any(k=>k.Stage=="FeedbackFacts" && k.Status==(framed?"Match":"Mismatch")) &&
                    trial.checks.Any(k=>k.Stage=="TenetDetail" && k.Status==(!framed?"Mismatch":validCounts?"Match":"HolySitesNotReported")) &&
                    notes.Length==(diagnostic?(validCounts?3:4):0) && notes.All(k=>k.Status=="DiagnosticOnly") &&
                    (!diagnostic || notes.Any(k=>k.Key=="PriorMoneyNet" && k.Seen=="ReportedOnlyNoPriorViewBinding"));
            }
            C(Run(action,issued,true,true),"Framed");
            string legacy=alert+main;
            C(Run(action with{Body=legacy},Tool(legacy,null),false,true),"HistoricalOnly");
            C(Run(action,Tool(body,null),false,false),"NoUnboundUpgrade");
            C(Run(action,issued,false,false,true),"NotFirst");
            C(Run(action with{ExactReceiver=0},issued,false,false),"Unverified");
            C(Run(action with{ExactReceiver=35},issued,false,false),"Same");
            C(Run(action with{Primary=edit(action.Primary,j=>j["VerificationMessage"]="different")},issued,false,false),"ChangedVerification");
            int i=0;
            foreach(var mutation in new Action<JsonNode>[]{
                j=>j["ToolName"]="other",j=>j["ToolCallId"]="other",j=>j["SubPhaseIndex"]=2,j=>j["VerifiedActions"]=0,
                j=>j["OrderRows"]=2,j=>j["PendingVerification"]=true,j=>j["IsEndTurnGate"]=true,j=>j["Succeeded"]=false,
                j=>j["Turn"]=37,j=>j["EmpireIndex"]=0,j=>j["Round"]=3,j=>j["ProviderCallSequence"]=42,
                j=>j["Delivery"]!["BodyChars"]=1,j=>j["Delivery"]!["BodySha256"]=Digest("unbound"),
                j=>j["Delivery"]!["InputObservation"]=35,j=>j["Delivery"]!["ReturnedFrame"]=200,
                j=>j["Delivery"]!["InputCapturedAtUtc"]=When(true),j=>j["Delivery"]!["OrderText"]!["Schema"]=2,
                j=>j["Delivery"]!["OrderText"]!["Action"]="move_army",j=>j["Delivery"]!["OrderText"]!["Leading"]!["Chars"]=2,
                j=>j["Delivery"]!["OrderText"]!["Reply"]!["Sha256"]=Digest("alias"),
                j=>j["Delivery"]!["OrderText"]!["Trailing"]=new JsonObject(),j=>j["Delivery"]!["MovementAlert"]=new JsonObject()
            })C(Run(action,edit(issued,mutation),false,false),"Invalid"+ ++i);
            foreach(var bad in new[]{prefix.Replace("F196","F199"),prefix.Replace("O36","O37"),prefix.Replace("400.116","310.116"),prefix.Replace("5/5","4/5"),
                prefix.Replace(prices[0],prices[1]),prefix.Replace("300.37","301.37"),prefix.Replace("295.12","300.37"),
                prefix.Replace("295.12","295.1200"),prefix.Replace("MoneyNet","SciNet"),prefix.Replace("previ","wrong"),
                prefix+"ERROR\n",prefix+"\n",prefix.Replace("\n","\r\n"),prefix.Replace("before this order","after this order")})
                C(Run(action with{Body=bad+main},Tool(bad+main,bad),false,false),"ChangedLead"+ ++i);
            foreach(var bad in new[]{"threshold 85","88 local","2 -> 3","F199","requires 145","Short by 57","HarnessBelief"}){
                string wrong=main.Replace(bad,"wrong");
                C(Run(action with{Body=prefix+wrong,Primary=edit(action.Primary,j=>j["VerificationMessage"]=wrong[9..])},
                    Tool(prefix+wrong,prefix),false,false),"ChangedCore"+ ++i);
            }
            var changed=action with{After=edit(after,j=>j["Economy"]!["MoneyStockExact"]=401)};
            C(Run(changed,issued,false,false),"AfterMismatch");
            var shifted=action with{Before=edit(before,j=>j["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=99)};
            C(Run(shifted,issued,false,false),"WrongInputPrice");
        }
    }
}
