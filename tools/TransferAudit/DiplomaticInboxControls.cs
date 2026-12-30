using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DiplomaticInboxControls(Action<bool,string> check)
    {
        const string op="ProposeInformationAgreement",kind="diplomatic_action",native="OrderDiplomaticAction",id="order9";
        string Time(int index)=>DateTimeOffset.UnixEpoch.AddMinutes(index+1).ToString("O");
        var proposal=new{Status="Proposed",Category="Information",InitiatorEmpireIndex=0,SignerEmpireIndex=2,TurnProposed=30};
        object Letter(int slot)=>new{TelegramId=41+slot,MailboxEmpireIndex=0,MailboxLoadId="one",SenderEmpireIndex=2,
            RecipientEmpireIndex=0,IsPublicBroadcast=false,Turn=30,CreatedAtUtc=Time(slot+1)};
        var levels=new{Military="JoinBattle",Economical="CheapTrade",Information="ShareVision",Cultural="EnterCity"};
        J View(int step){
            bool posted=step==2;
            return FlagJson(new{
                Meta=new{Turn=30,EmpireIndex=0,EmpireGuid=42,GameId="test",LoadId="one",BridgeVersion="0.6.20",IsAlive=true,
                    NumberOfMajorEmpires=4,SandboxFrame=500+step*3,SeatObservationSequence=30+step,CapturedAtUtc=Time(1+step),
                    KnownFameStandings=new[]{new{EmpireIndex=2}}},
                UnavailableSections=Array.Empty<string>(),IncomingTelegrams=Enumerable.Range(0,step==0?1:2).Select(Letter),
                Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,
                    DiplomaticState="Alliance",PendingAgreementProposition=posted?proposal:null,
                    Conflict=new{ViewerEmpireIndex=0,PartnerEmpireIndex=2,EffectiveState="Alliance",Agreement=posted?proposal:null},
                    CurrentLevels=levels,NextLevels=new{Information="ScientificAgreement"},MaximumLevels=new{Information="ScientificAgreement"},
                    ActiveAgreements="'JoinBattle, CheapTrade, ShareVision, EnterCity'",
                    AvailableActions=new[]{new{Action=op,IsAvailable=!posted,CanAfford=!posted,FailureFlags=posted?"WrongTreatyStatus":"None",
                        DestinationState="Alliance",DestinationAgreements="'JoinBattle, CheapTrade, ScientificAgreement, EnterCity'"}}}}}});
        }
        const string message="Confirmed ProposeInformationAgreement with E2. State Alliance -> Alliance. Your proposal is awaiting their reply. "+
            "Active Information level ShareVision. Proposed level ScientificAgreement awaits acceptance.";
        string prefix=PlayerInboxLine(2)+"\n\n",line="SUCCESS: "+message,body=prefix+line;
        var args=FlagJson(new{action=op,empireId=2});var p=FlagJson(new{action=op,otherEmpireIndex="2"});
        var primary=FlagJson(new{ActionId=id,ActionType=kind,OrderType=native,Succeeded=true,OutcomeKind=1,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode="",EngineFailureFlags=Array.Empty<string>(),VerificationMessage=message});
        var prev=View(0);var w=new ActionWitness(30,0,1,10,506,kind,native,p,args,View(1),View(2),body,null){Primary=primary,ExactReceiver=16};
        var row=FlagEdit(primary,n=>{n["Turn"]=30;n["EmpireIndex"]=0;n["Round"]=10;n["SubPhaseIndex"]=1;n["Outcome"]="Applied";
            n["ToolCallId"]=id;n["ReceiptId"]="receipt";n["Parameters"]=JsonNode.Parse(p.GetRawText());});
        var tool=FlagJson(new{ToolName="diplomacy",Turn=30,EmpireIndex=0,Round=10,SubPhaseIndex=1,ProviderCallSequence=12,
            Succeeded=true,PendingVerification=false,OrderRows=1,VerifiedActions=1,ReceiptId="receipt",ToolCallId=id,
            ArgumentsJson=args.GetRawText(),Observation=new{GameId="test",LoadId="one",EmpireIndex=0,Turn=30,ActionIds=new[]{id},
                InputFrame=503,ReturnedFrame=506,Input=new{UnavailableSections=Array.Empty<string>()},
                Returned=new{UnavailableSections=Array.Empty<string>()}},
            Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=503,ReturnedFrame=506,InputObservation=31,
                ReturnedObservation=32,InputCapturedAtUtc=Time(2),ReturnedCapturedAtUtc=Time(3)}});
        void C(bool result,string name)=>check(result,"DiplomaticInbox."+name);
        bool Bound(ActionWitness? act=null,J? order=null,J? ticket=null,J? previous=null)=>
            DiplomaticInboxLine(act??w,order??row,ticket??tool,previous??prev)==line;
        ClosingInformationControls(w,row,tool,check);
        C(Bound() && prefix.Length==130 && message.Length==205 && body.Length==344,"IssuedReply");
        C(!Bound(w with{Delivery="LastBatch"}) && !Bound(w with{Delivery="UnboundBody"}),"NoReceiver");
        C(!Bound(w with{Seat=1}) && !Bound(w with{T=31}) && !Bound(w with{Phase=9}),"Clock");
        C(!Bound(w with{Args=FlagEdit(args,n=>n["empireId"]="2")}) &&
            !Bound(w with{Parameters=FlagEdit(p,n=>n["otherEmpireIndex"]="1")}),"Target");
        C(!Bound(previous:default(J)) && !Bound(previous:w.Before),"NoPrior");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("Sender",z=>z["IncomingTelegrams"]![1]!["SenderEmpireIndex"]=1),
            ("Public",z=>z["IncomingTelegrams"]![1]!["IsPublicBroadcast"]=true),
            ("Recipient",z=>z["IncomingTelegrams"]![1]!["RecipientEmpireIndex"]=1),
            ("WrongMailbox",z=>z["IncomingTelegrams"]![1]!["MailboxLoadId"]="two"),
            ("Stale",z=>z["IncomingTelegrams"]![1]!["CreatedAtUtc"]=Time(1)),
            ("Future",z=>z["IncomingTelegrams"]![1]!["CreatedAtUtc"]=Time(3)),
            ("RepeatedId",z=>z["IncomingTelegrams"]![1]!["TelegramId"]=41),
            ("UnknownContact",z=>z["Diplomacy"]!["MajorRelations"]![0]!["IsFullyKnown"]=false),
            ("UnknownLevel",z=>z["Diplomacy"]!["MajorRelations"]![0]!["NextLevels"]!["Information"]="Unknown"),
            ("NoAgenda",z=>z["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["IsAvailable"]=false)}){
            C(!Bound(w with{Before=FlagEdit(w.Before,change)}),label);
        }
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("Counter",z=>z["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["Agreement"]!["Status"]="Countered"),
            ("Signer",z=>z["Diplomacy"]!["MajorRelations"]![0]!["PendingAgreementProposition"]!["SignerEmpireIndex"]=0),
            ("Category",z=>z["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["Agreement"]!["Category"]="Military"),
            ("Immediate",z=>z["Diplomacy"]!["MajorRelations"]![0]!["CurrentLevels"]!["Information"]="ScientificAgreement"),
            ("Newer",z=>z["IncomingTelegrams"]!.AsArray().RemoveAt(0)),
            ("WrongLoad",z=>z["Meta"]!["LoadId"]="different")}){
            C(!Bound(w with{After=FlagEdit(w.After,change)}),label);
        }
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("Proof",n=>n["Delivery"]!["BodySha256"]=Digest(line)),
            ("Framed",n=>n["Delivery"]!["OrderText"]=new JsonObject()),
            ("OtherOrder",n=>n["Observation"]!["ActionIds"]![0]="other"),
            ("StaleObservation",n=>n["Delivery"]!["ReturnedObservation"]=31),
            ("StaleTime",n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=Time(1)),
            ("Pending",n=>n["PendingVerification"]=true),("Batch",n=>n["OrderRows"]=2)}){
            C(!Bound(ticket:FlagEdit(tool,change)),label);
        }
        foreach(var (name,other) in new[]{("ExtraPrefix","other\n"+body),("ExtraLine",body+"\n- extra"),
            ("Duplicate",prefix+body),("DifferentSender",PlayerInboxLine(1)+"\n\n"+line),
            ("Paid",body.Replace("awaits acceptance","accepted")),("Shift",body.Replace("ShareVision","Other")),
            ("OneLf",prefix.TrimEnd()+"\n"+line),("Crlf",body.Replace("\n","\r\n"))}){
            var changed=FlagEdit(tool,n=>{n["Delivery"]!["BodySha256"]=Digest(other);n["Delivery"]!["BodyChars"]=other.Length;});
            C(!Bound(w with{Body=other},ticket:changed),name);
        }
        var wrong=message.Replace("ScientificAgreement","Other");string changedBody=prefix+"SUCCESS: "+wrong;
        C(!Bound(w with{Body=changedBody,Primary=FlagEdit(primary,n=>n["VerificationMessage"]=wrong)},
            FlagEdit(row,n=>n["VerificationMessage"]=wrong),FlagEdit(tool,n=>{
                n["Delivery"]!["BodySha256"]=Digest(changedBody);n["Delivery"]!["BodyChars"]=changedBody.Length;})),"WrongSignedTerm");

        // First action, one new partner, one direct alert, one simultaneous science delta.
        const string sign="SignTreaty",firstTech="Technology_Era2_09",nextTech="Technology_Era2_11";
        var offer=FlagJson(new{TreatyType="Alliance",PropositionStatus="Proposed",TurnProposed=30,InitiatorEmpireIndex=2,
            SignerEmpireIndex=0,Bribe=0,BribeExact=0});
        var pact=FlagJson(new{Category="Alliance",Status="Proposed",TurnProposed=30,InitiatorEmpireIndex=2,
            SignerEmpireIndex=0,Bribe=0,BribeExact=0});
        var sarg=FlagJson(new{empireId=2,action=sign});
        var sp=FlagJson(new{otherEmpireIndex="2",action=sign,review=TermReview(offer,false,0,2)});
        J PactPage(bool done){
            int score=done?21:20;
            var tech=new{QueueObserved=true,QueueViewerEmpireIndex=0,CompletedCount=score,
                Queue=new[]{new{QueueIndex=0,DefinitionName=done?nextTech:firstTech}},
                AllTechnologies=new[]{new{DefinitionName=firstTech,State=done?"Completed":"Available"},new{DefinitionName=nextTech,State="Available"}}};
            var culture=new{CurrentEraIndex=2,EraStarsEarned=7,EraStarsRequired=7,EraStars=new[]{
                new{DefinitionName="Fame_EraStar_Scientist",Orientation="Scientist",LocalizedName="Scientist Stars",UnlockedLevel=2,MaxLevel=3,
                    CurrentScoreExact=score,NextThresholdExact=22}}};
            var relation=new{OtherEmpireIndex=2,OtherIsAlive=true,IsFullyKnown=true,IsAtWar=false,
                DiplomaticState=done?"Alliance":"Peace",TurnWhenStateBegun=done?30:20,
                PendingTreatyPropositions=done?Array.Empty<J>():new[]{offer},
                CurrentLevels=done?levels:new{Military="NonAggression",Economical="LuxuryTrade",Information="ShareCapitalPosition",Cultural="OpenBorder"},
                Conflict=new{EffectiveState=done?"Alliance":"Peace",ViewerEmpireIndex=0,PartnerEmpireIndex=2,Treaty=done?(J?)null:pact},
                AvailableActions=new[]{new{Action=sign,IsAvailable=!done,CanAfford=true,DestinationState="Alliance",FailureFlags="None"}}};
            return FlagEdit(View(done?2:1),n=>{
                n["IncomingTelegrams"]!.AsArray().RemoveAt(0);
                n["Diplomacy"]=JsonSerializer.SerializeToNode(new{MajorRelations=new[]{relation}});
                n["Technology"]=JsonSerializer.SerializeToNode(tech);n["EraAndCulture"]=JsonSerializer.SerializeToNode(culture);});
        }
        var opening=FlagEdit(prev,n=>{
            n["IncomingTelegrams"]=new JsonArray();n["Meta"]!["KnownFameStandings"]=new JsonArray();
            n["Diplomacy"]!["MajorRelations"]=new JsonArray();});
        const string signed="Confirmed SignTreaty with E2. State Peace -> Alliance. Alliance active since T30 (F503 -> F506)."+
            " Agreement changes | Military NonAggression -> JoinBattle | Economical LuxuryTrade -> CheapTrade | "+
            "Cultural OpenBorder -> EnterCity | Information ShareCapitalPosition -> ShareVision.";
        const string star="\n- **[ERA STAR PROGRESS]**: Scientist Stars \u006020 -> 21/22\u0060 (need \u0060+1\u0060 L2/3) | "+
            "EraStars=\u00607/7\u0060 (live anytime via \u0060view_panel(tab=\"cultures\")\u0060).";
        const string footer="\n- **Updated this turn** TechsCompleted=21, Research="+nextTech;
        string report=prefix+"SUCCESS: "+signed+star+footer;
        J LetterTool(string text)=>FlagEdit(tool,n=>{n["ArgumentsJson"]=sarg.GetRawText();n["Delivery"]!["BodySha256"]=Digest(text);
            n["Delivery"]!["BodyChars"]=text.Length;});
        var signedOrder=FlagEdit(row,n=>{n["Parameters"]=JsonNode.Parse(sp.GetRawText());n["VerificationMessage"]=signed+star;});
        var pw=w with{Parameters=sp,Args=sarg,Before=PactPage(false),After=PactPage(true),Body=report,
            Primary=FlagEdit(primary,n=>n["VerificationMessage"]=signed+star)};
        bool Alliance(ActionWitness? act=null,J? prior=null,J? orderRow=null){
            var chosen=act??pw;
            return DiplomaticInboxLine(chosen,orderRow??signedOrder,LetterTool(chosen.Body),prior??opening,true)=="SUCCESS: "+signed;
        }
        C(Alliance() && star.Length==140 && footer.Length==71,"SignedWithContemporaneousScience");
        C(!MoveInboxStep(opening,pw.Before,pw.After,0,30,out _) && DirectDistrictStars(pw)==null &&
            ScopedProgress(pw,true)==star,"PriorRulesUntouched");
        C(!Bound(w with{ExactReceiver=0}) && !Alliance(pw with{ExactReceiver=0}),"RequireImmediate");
        C(DiplomaticInboxLine(pw,signedOrder,LetterTool(report),opening)==null &&
            DiplomaticInboxLine(w,row,tool,prev,true)==null,"NoFallback");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("NoOrigin",n=>n.AsObject().Remove("IncomingTelegrams")),
            ("OriginalContact",n=>n["Diplomacy"]!["MajorRelations"]=JsonNode.Parse(w.Before.At("Diplomacy.MajorRelations").GetRawText())),
            ("Scoreboard",n=>n["Meta"]!["KnownFameStandings"]=JsonNode.Parse(w.Before.At("Meta.KnownFameStandings").GetRawText())),
            ("EarlierMail",n=>n["IncomingTelegrams"]=JsonNode.Parse(prev.P("IncomingTelegrams").GetRawText())),
            ("WrongGame",n=>n["Meta"]!["GameId"]="other"),("WrongLoad",n=>n["Meta"]!["LoadId"]="other"),
            ("WrongSeat",n=>n["Meta"]!["EmpireIndex"]=3),("OldTurn",n=>n["Meta"]!["Turn"]=29),
            ("DifferentEmpire",n=>n["Meta"]!["EmpireGuid"]=99),("FrameCollision",n=>n["Meta"]!["SandboxFrame"]=503),
            ("ObservationCollision",n=>n["Meta"]!["SeatObservationSequence"]=31),
            ("Timing",n=>n["Meta"]!["CapturedAtUtc"]=Time(2))})C(!Alliance(prior:FlagEdit(opening,change)),"Opening"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("Mail",n=>n["IncomingTelegrams"]![0]!["SenderEmpireIndex"]=1),
            ("Id",n=>n["IncomingTelegrams"]![0]!["TelegramId"]=53),
            ("Counter",n=>n["Technology"]!["CompletedCount"]=22),("Queue",n=>n["Technology"]!["QueueObserved"]=false),
            ("Catalog",n=>n["Technology"]!["AllTechnologies"]![0]!["State"]="Available"),
            ("QueueOwner",n=>n["Technology"]!["QueueViewerEmpireIndex"]=2),
            ("Retained",n=>n["Technology"]!["Queue"]![0]!["DefinitionName"]=firstTech),
            ("Eras",n=>n["EraAndCulture"]!["CurrentEraIndex"]=3),
            ("Star",n=>n["EraAndCulture"]!["EraStars"]![0]!["CurrentScoreExact"]=22),
            ("Stage",n=>n["EraAndCulture"]!["EraStars"]![0]!["UnlockedLevel"]=3),
            ("Peer",n=>n["Diplomacy"]!["MajorRelations"]![0]!["OtherEmpireIndex"]=3)})
            C(!Alliance(pw with{After=FlagEdit(pw.After,change)}),"Signed"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("Broadcast",n=>n["IsPublicBroadcast"]=true),("WrongRecipient",n=>n["RecipientEmpireIndex"]=2),
            ("Unknown",n=>n["SenderEmpireIndex"]=1),("MissingId",n=>n["TelegramId"]=0),
            ("BeforeOpening",n=>n["CreatedAtUtc"]=Time(1)),("AfterInput",n=>n["CreatedAtUtc"]=Time(3))}){
            J Patch(J v)=>FlagEdit(v,n=>change(n["IncomingTelegrams"]![0]!));
            C(!Alliance(pw with{Before=Patch(pw.Before),After=Patch(pw.After)}),"Metadata"+label);
        }
        foreach(var (label,from,to) in new[]{("Annex","TechsCompleted=21","TechsCompleted=22"),("Offered",nextTech,firstTech),
            ("Echo","20 -> 21","20 -> 19"),("Level","ShareVision","ScientificAgreement"),("Target","E2","E1"),
            ("Foot",footer,""),("Star",star,""),("Repeated",prefix,prefix+prefix),("Tail",footer,footer+"\nEXTRA")}){
            var txt=report.Replace(from,to);var verification=(signed+star).Replace(from,to);
            C(txt!=report && !Alliance(pw with{Body=txt,Primary=FlagEdit(pw.Primary,n=>n["VerificationMessage"]=verification)},
                orderRow:FlagEdit(signedOrder,n=>n["VerificationMessage"]=verification)),"Changed"+label);
        }
    }
}
