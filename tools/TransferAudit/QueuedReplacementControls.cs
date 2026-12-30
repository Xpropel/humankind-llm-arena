using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reuse the existing order ticket and clocks. This fixture has a synthetic
    // seat, town, district, two same-name queue entries and a separate battle.
    static void ReplacementControls(Action<bool,string> check)
    {
        void C(string key,bool ok)=>check(ok,"QueuedReplacement."+key);
        var raw=TimedFoodExample(false);
        const string bought="Extension_Base_PublicOrder",old="Extension_Base_Industry";
        const string receipt="22223333444455556666777788889999";
        const string battle="7401",marker="\u0060battleId=\"7401\"\u0060 @ (1,1)";
        const string sides="State=\u0060Confirmation\u0060, Attacker=E1 (Example) vs Defender=E0 (You)";
        const string alert=Notice+marker+" ("+sides+") => Call \u0060battle_command(battleId=\"7401\", action=\"confirm\" | \"retreat\")\u0060\n"+
            Detail+marker+" | "+sides+", Round=\u0060unknown/12\u0060, YourConfirmReady=\u0060False\u0060\n"+MajorNotice+"\n\n";
        const string prefix="Native completion confirmed for "+bought+" in settlement 17 using Money. Native payment 20 Money. "+
            "Later cityId=17 F7 | Jobs assigned/slots Food 1/2, Industry 1/2, Money 1/2, Science 1/2 | "+
            "Head [0] "+bought+" Flags=None Frozen=False MoneyPrice=90 MoneyAffordable=False Treasury=80.0.";
        const string line="Own cityId=17 F4 -> F7 | District (2,1) now "+bought+" | Treasury 100 -> 80 Money. Other changes may be included.";
        const string progress="- **[ERA STAR PROGRESS]**: Builder Stars \u00601 -> 2/5\u0060 (need \u0060+3\u0060 L0/3)"+
            " | EraStars=\u00601/7\u0060 (live anytime via \u0060view_panel(tab=\"cultures\")\u0060).";
        const string vm=prefix+"\n"+line+"\n"+progress;
        const string updates="\n- **Updated this turn** Money=80"+
            "\n- Buyout estimates F7, each from 80 Money | cityId=17 constructionId=10 cost 90, short 10"+
            "\n  - *Affected City Shifts vs previous observation \u0060[L2.4]\u0060*: Testtown: FoodNet \u0060-5.0->-1.0/t\u0060";
        const string previous="Earlier\n\n[T12 E0 turn response 5/80] 76 response(s) left including this one.";
        const string footer=MajorBattleMenu+"\n\n[T12 E0 turn response 6/80] 75 response(s) left including this one."+
            " Your observed decisions at frame 7: ActiveBattle "+battle+".";
        J View(bool after)
        {
            string building=after?bought:old;
            return FlagEdit(after?raw.W.After:raw.W.Before,v=>{
                v["Meta"]!["WorldWrap"]=true;v["Meta"]!["NumberOfMajorEmpires"]=4;
                v["Economy"]!["MoneyNetExact"]=7;v["Economy"]!["ResearchNetExact"]=23;
                v["EraAndCulture"]=JsonSerializer.SerializeToNode(new{CurrentEraIndex=3,EraStarsEarned=1,EraStarsRequired=7,
                    EraStars=new[]{new{DefinitionName="Fame_EraStar_Builder",LocalizedName="Builder Stars",Orientation="Builder",
                        UnlockedLevel=0,MaxLevel=3,CurrentScoreExact=after?2:1,NextThresholdExact=5}}});
                v["Military"]=JsonSerializer.SerializeToNode(new{ActiveBattles=new[]{new{BattleGuid=7401,BattleState="Confirmation",
                    IsFinished=false,BattleTileIndex=11,BattleColumn=1,BattleRow=1,AttackerEmpireIndex=1,DefenderEmpireIndex=0,
                    ViewerTurn=new{EmpireIndex=0,OwnContenderVerified=true,OwnConfirmationReady=false,BattleState="Confirmation"}}}});
                var city=v["Settlements"]![0]!;
                city["Districts"]=JsonSerializer.SerializeToNode(new[]{new{DistrictGuid=72,TileIndex=12,Column=2,Row=1,
                    DistrictType="Extension",DefinitionName=building,ExtractResource=false,InactiveFlags="None"}});
                foreach(var entry in city["ConstructionQueue"]!.AsArray()){
                    var q=entry!;bool first=q["ConstructionId"]!.GetValue<int>()==12;
                    q["Category"]="ExtensionDistrict";q["DefinitionName"]=bought;q["TargetRow"]=1;
                    q["TargetColumn"]=first?2:3;q["TargetTileIndex"]=first?12:13;
                    q["BuyoutMoneyExact"]=first?20:90;q["BuyoutMoneyCost"]=first?20:90;
                    q["Presentation"]!["MoneyAffordable"]=!after;
                }
                v["Map"]=JsonSerializer.SerializeToNode(new{HexTilesIncluded=true,
                    ExploredHexTiles=new[]{new{VisibleDistrictGuid=72,DistrictName=building,TileIndex=12,Row=1,Column=2,
                        TerritoryIndex=4,VisibilityState="LiveVisible"}},
                    ExploredTerritories=new[]{new{TerritoryIndex=4,OwnerEmpireIndex=0,SettlementGuid=17,SettlementCenterTileIndex=11}}});
            });
        }
        SimulationWitness Native(bool final)
        {
            var n=final?raw.Last:raw.First;
            var actual=FlagEdit(n.Actual,a=>{
                foreach(var entry in a["Settlements"]![0]!["Construction"]!["Items"]!.AsArray()){
                    var item=entry!;item["Definition"]=bought;item["Placed"]=true;item["Row"]=1;
                    item["Column"]=item["Id"]!.GetValue<int>()==12?2:3;
                }
            });
            var snap=FlagEdit(n.Snapshot,a=>a["Seats"]![0]!["Simulation"]=JsonNode.Parse(actual.GetRawText()));
            return n with{Actual=actual,NativeSha256=Digest(actual.GetRawText()),Snapshot=snap};
        }
        var first=View(false);var last=View(true);
        (ActionWitness W,J R,J Tool) Example(string leading=alert,string message=vm,string extra=updates)
        {
            string main="SUCCESS: "+message,body=leading+main+extra;
            J Update(J key,bool ledger)=>FlagEdit(key,k=>{
                k["VerificationMessage"]=message;k["ObservedBuyout"]!["TileIndex"]=12;
                k["ObservedBuyout"]!["DefinitionName"]=bought;
                if(ledger)k["ReceiptId"]=receipt;
            });
            object Part(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
            J tool=FlagEdit(raw.Tool,t=>{
                t["ReceiptId"]=receipt;t["TargetKey"]="17:queue";t["IsEndTurnGate"]=false;
                t["Delivery"]!["BodyChars"]=body.Length;t["Delivery"]!["BodySha256"]=Digest(body);
                t["Delivery"]!["OrderText"]=JsonSerializer.SerializeToNode(new{Schema=1,Action="buyout_construction",
                    Leading=Part(leading),Reply=Part(main),Trailing=Part(extra)});
            });
            return (raw.W with{Before=first,After=last,Body=body,Primary=Update(raw.W.Primary,false),ExactReceiver=0},
                Update(raw.Row,true),tool);
        }

        var x=Example();
        string[] oldMenu=["city_buyout","map_city"],newMenu=["city_buyout","map_city","battle_command"];
        object[] Menu(string[] list)=>list.Select(name=>(object)new{type="function",function=new{name}}).ToArray();
        J Call(bool next)=>FlagJson(new{Turn=12,EmpireIndex=0,Round=next?6:5,CallIndexWithinTurn=next?6:5,SubPhaseIndex=1,
            SubPhase=1,PhaseKind="Interactive",CallSequence=next?14:11,ServedModel="demo",RequestedModel="demo",Succeeded=true,
            ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,
            ReturnedToolDigests=new[]{next?ToolDigest("x","map_city","{}"):ToolDigest("food","city_buyout",x.W.Args.GetRawText())},
            RequestSha256=Digest(next?"b":"a"),ActiveTools=next?newMenu:oldMenu,ActiveToolCount=next?3:2});
        var a=Call(false);var b=Call(true);
        ReplacementWire? Link(J? source=null,J? receiver=null,J[]? stream=null,string before=previous,
            string tail=footer,bool duplicate=false,J? tool=null,string? signed=null)
        {
            var prev=source??a;var end=receiver??b;var issued=tool??x.Tool;
            var reply=new{role="tool",tool_call_id="food",name="city_buyout",content=(signed??x.W.Body)+tail};
            var parent=new{role="assistant",tool_calls=new[]{new{id="food",type="function",
                function=new{name="city_buyout",arguments=x.W.Args.GetRawText()}}}};
            var sent=FlagJson(new{tools=Menu(oldMenu),messages=new[]{new{role="tool",content=before}}});
            object[] list=duplicate?[reply,parent,reply]:[parent,reply];
            var wire=FlagJson(new{tools=Menu(newMenu),messages=list});
            return ReplacementEnvelope(prev,end,stream??[prev,end],sent,wire,[issued],issued,
                wire.List("messages").Where(m=>m.S("role")=="tool").ToArray(),signed??x.W.Body,80);
        }
        var link=Link();
        C("wire",link is {Battle:battle,Extra:>0,Echo:{Immediate:true,Issued:11,Received:14}});
        if(link==null)return;
        C("core",ReadReplacement(x.W,x.Tool,x.R,link) is {Paid:20,Balance:80,SuccessorQuote:90});
        var t=new Trial(new TransitControl([x.R],[x.Tool]),"example","A");
        var left=Native(false);var right=Native(true);
        J Mark(bool post)=>FlagJson(new{Sha256=Digest(post?"post":"pre"),Seq=post?6:5,Turn=12,Seat=0,
            Stage=post?"post_settle":"pre_action",ToolName="city_buyout",ActionType=x.W.Kind,ActionId="food",SandboxFrame=post?7:4});
        var pre=Mark(false);var post=Mark(true);
        t.directByView.Add(pre.S("Sha256"),left);t.directByView.Add(post.S("Sha256"),right);
        t.replacementWires.Add(x.Tool,link);
        t.checks.AddRange([new("OrderReceipt",12,0,5,-1,x.W.Kind,"Match","",""),new("ExecutionPair",12,0,5,7,x.W.Kind,"Match","",""),
            new("ActionFrames",12,0,5,7,x.W.Kind,"Match","",""),new("OrderReceipt",12,0,5,7,x.W.Kind+".Execution","Match","","")]);
        t.CheckPurchase(x.W,x.Tool,x.R,0,1);
        var facts=t.checks.ToArray();
        var target=t.DirectResultCore(x.W,pre,post,facts);
        C("keep-original",target is {State:"Match",Evidence:"NativePaymentAndQueueWithCompletionReceipt"} &&
            facts.Any(k=>k.Stage=="PurchaseEnvelope" && k.Status=="Unbound") &&
            facts.Any(k=>k.Stage=="FeedbackFacts" && k.Status=="Mismatch"));
        void MarkResult(TargetAssessment result)=>t.NoteReplacement(x.W,x.Tool,x.R,pre,post,result,facts);
        MarkResult(target with{State="Unavailable"});MarkResult(target with{NativeAfter=target.NativeBefore});
        C("no-substitute",t.replacementReads.Count==0);
        MarkResult(target);
        t.transitProviders.Add(11);
        C("before-receiver",t.replacementReads.Count==1 && !FlagJson(t.ReplacementReport()).List("Rows").Any());
        t.transitProviders.Add(14);
        var report=FlagJson(t.ReplacementReport());
        C("no-credit",report.List("Rows").Count()==1 && report.I("FeedbackCredit")==0 && report.I("ScoreCredit")==0 &&
            report.I("TargetCredit")==0 && t.checks.SequenceEqual(facts) && !t.outcomes.Any() && !t.directTargets.Any() &&
            !new[]{bought,"food",battle,receipt,"SUCCESS:",Digest(x.W.Body)}.Any(key=>report.GetRawText().Contains(key,StringComparison.Ordinal)));
        C("other-seat",Link(receiver:FlagEdit(b,z=>z["EmpireIndex"]=1))==null);
        C("other-phase",Link(receiver:FlagEdit(b,z=>z["SubPhaseIndex"]=2))==null);
        C("wrong-menu",Link(receiver:FlagEdit(b,z=>z["ActiveTools"]![2]="battle_preview"))==null);
        C("nonadjacent",Link(stream:[a,FlagEdit(b,z=>z["CallSequence"]=12),b])==null);
        C("missing-prior",Link(before:"earlier")==null);
        C("duplicate",Link(duplicate:true)==null);
        foreach(string bad in new[]{"",footer+"!",footer.Replace("battle_command","battle_preview"),
            footer.Replace("frame 7","frame 8"),footer.Replace("6/80","7/80"),footer.Replace("75 response","74 response")})
            C("footer-"+bad.Length,Link(tail:bad)==null);
        C("other-active-battle",Link(tail:footer.Replace(battle,"7402")) is {} peer && ReadReplacement(x.W,x.Tool,x.R,peer)==null);
        C("unchanged-sha",Link(signed:x.W.Body.Replace("now","Now"))==null);
        bool Bad(ActionWitness w,J? tool=null,J? action=null)=>ReadReplacement(w,tool??x.Tool,action??x.R,link)==null;
        C("wrong-action",Bad(x.W,action:FlagEdit(x.R,z=>z["ActionId"]="new")));
        C("wrong-observation",Bad(x.W,FlagEdit(x.Tool,z=>z["Delivery"]!["InputObservation"]=6)));
        C("wrong-part",Bad(x.W,FlagEdit(x.Tool,z=>z["Delivery"]!["OrderText"]!["Leading"]!["Chars"]=alert.Length-1)));
        C("pending",Bad(x.W,FlagEdit(x.Tool,z=>z["PendingVerification"]=true)));
        C("no-signed-delivery",Bad(x.W with{Delivery="LastBatch"}));
        C("proof",Bad(x.W with{Primary=FlagEdit(x.W.Primary,z=>z["ObservedBuyout"]!["MoneyPaidExact"]=90)}));
        // Reissue each adversarial body with fresh part and body digests.
        void Alter(string key,string lead=alert,string text=vm,string notice=updates)
        {
            var f=Example(lead,text,notice);
            C(key,Link(tool:f.Tool,signed:f.W.Body) is {} issued && ReadReplacement(f.W,f.Tool,f.R,issued)==null);
        }
        Alter("different-battle",lead:alert.Replace(battle,"7412"));
        Alter("injected-price",lead:alert.Replace("YourConfirmReady","MoneyPrice=1 YourConfirmReady"));
        Alter("wrong-coordinate",text:vm.Replace("(2,1)","(3,1)"));
        Alter("wrong-vm-id",text:vm.Replace(" | Treasury "," | Purchased constructionId=10 | Treasury "));
        Alter("same-name-price",text:vm.Replace("payment 20","payment 90"));
        Alter("wrong-next-price",text:vm.Replace("Price=90","Price=20"));
        Alter("wrong-stars",text:vm.Replace("2/5","4/5"));
        Alter("wrong-balance",notice:updates.Replace("Money=80","Money=81"));
        Alter("wrong-estimate",notice:updates.Replace("short 10","short 11"));
        Alter("wrong-change",notice:updates.Replace("-1.0/t","-2.0/t"));
        void Edge(string key,Action<JsonNode> edit,bool before=false)=>C(key,Bad(before?
            x.W with{Before=FlagEdit(first,edit)}:x.W with{After=FlagEdit(last,edit)}));
        Edge("load",n=>n["Meta"]!["LoadId"]="B");
        Edge("empire",n=>n["Meta"]!["EmpireGuid"]=9);
        Edge("stale",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged",true);
        Edge("no-map-id",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=null);
        Edge("other-owner",n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1);
        Edge("wrong-source",n=>n["Settlements"]![0]!["Districts"]![0]!["DefinitionName"]="Exploitation",true);
        Edge("same-id-other-cell",n=>n["Settlements"]![0]!["Districts"]![0]!["TileIndex"]=13);
        Edge("missing-identity",n=>n["Settlements"]![0]!["Districts"]![0]!["DistrictGuid"]=70);
        Edge("extractor",n=>n["Settlements"]![0]!["Districts"]![0]!["ExtractResource"]=true);
        Edge("reused-id",n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["ConstructionId"]=12);
        Edge("wrong-amount",n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=80,true);
        Edge("missing-price",n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=null);
        Edge("retained-in-wrong-place",n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["TargetColumn"]=2);
        Edge("wrong-ready",n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnConfirmationReady"]=true);
        Edge("missing-quote",n=>n["UnavailableSections"]=new JsonArray("Economy"));
    }
}
