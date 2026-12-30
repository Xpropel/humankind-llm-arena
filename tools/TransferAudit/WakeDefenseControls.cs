using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic observations only, one assertion per independent case.
    static void DefensePhaseControls(bool single,Action<bool,string> check)
    {
        string phaseKind=single?"Interactive":"WakeUp";
        int phase=single?1:2;
        static J Row<T>(T v)=>JsonSerializer.SerializeToElement(v);
        static J Edit(J v,Action<JsonNode> mutate){
            var n=JsonNode.Parse(v.GetRawText())!;mutate(n);return Parse(n.ToJsonString());
        }
        const string action="retreat_battle",order="OrderBattleRetreat",key="own-1",receipt="r-1";
        const int seat=2,t=50,battle=6001,notice=121,loss=120;
        const int main=41,other=42,origin=22,stationary=23,destination=46;
        const string signed="Your new battle report confirms withdrawal from battle 6001. "+
            "Own group Defender. Native result Defeat, Retreat. Reported rounds 0. "+
            "[Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]";
        const string issued="SUCCESS: "+signed;
        var when=DateTimeOffset.UnixEpoch.AddDays(2);
        var args=Row(new {action="retreat",battleId="6001"});
        var p=Row(new {battleGuid="6001"});
        int[] Members(int army)=>single ? new[]{301,302,303,304} :
            army==main ? new[]{301,302,303,304,305,306} : new[]{401,402,403,404};
        var armies=single?new[]{main}:new[]{main,other};
        var people=armies.SelectMany(g=>Members(g).Select(u=>new{EmpireIndex=seat,ArmyGuid=g,
            UnitGuid=u,BattleUnitGuid=1000+u,HealthRatio=.87m,IsVisibleToViewer=true,IsDead=false,
            BattleUnitState="BeforeBattle"})).ToArray();
        var viewer=new{EmpireIndex=seat,ViewerRole="Defender",OwnGroupRole="Defender",BattleState="Confirmation",
            OwnContenderVerified=true,CurrentTurn=0,PlayerControlEnabled=true,RequireManualBattles=true,
            ForceAIControl=false,AutoDeploy=false,OwnConfirmationReady=false,CanRetreatNow=true,
            OwnRetreatInProgress=(bool?)null};
        var old=Row(new{BattleGuid=battle,BattleType="Normal",BattleState="Confirmation",CurrentRound=-1,
            AttackerEmpireIndex=0,DefenderEmpireIndex=seat,IsAmbush=false,IsFinished=false,DefenderMainArmyGuid=main,
            DefenderConfirmationReady=false,ViewerTurn=viewer,
            Report=new{Available=true,SimulationBattleState="Confirmation",RoundCount=-1,Units=people}});
        var first=Edit(Row(viewer),x=>{x["BattleGuid"]=battle;x["CurrentRound"]=-1;x["IsFinished"]=false;});
        var end=new{BattleGuid=battle,NotificationId=notice,ObservedAtTurn=t,SeenInFrame=103,OwnGroupRole="Defender",
            VictoryType="Retreat",GroupResult="Defeat",NumberOfRounds=0};
        var ticket=Row(new{ActionType=action,OrderType=order,ActionId=key,Succeeded=true,OutcomeKind=1,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,
            EngineFailureFlags=(string[]?)null,VerificationMessage=signed});
        var row=Edit(ticket,x=>{
            x["Turn"]=t;x["EmpireIndex"]=seat;x["SubPhaseIndex"]=phase;x["PhaseKind"]=phaseKind;x["Round"]=1;
            x["ToolCallId"]=key;x["ReceiptId"]=receipt;x["Outcome"]="Applied";x["Parameters"]=JsonNode.Parse(p.GetRawText());
        });
        var tool=Row(new{ToolName="battle_command",Succeeded=true,OrderRows=1,VerifiedActions=1,PendingVerification=false,
            ProviderCallSequence=19,SubPhaseIndex=phase,Turn=t,EmpireIndex=seat,Round=1,ToolCallId=key,ReceiptId=receipt,
            ArgumentsJson=args.GetRawText(),Delivery=new{Schema=1,InputFrame=101,ReturnedFrame=103,
                InputObservation=11,ReturnedObservation=13,InputCapturedAtUtc=when,ReturnedCapturedAtUtc=when.AddSeconds(5),
                BodyChars=issued.Length,BodySha256=Digest(issued)},
            Observation=new{Turn=t,EmpireIndex=seat,GameId="synthetic",LoadId="one",InputFrame=101,ReturnedFrame=103,
                ActionIds=new[]{key},Input=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{OwnBattle=first}}},
                Returned=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{new{OwnRetreatResult=end}}}}});
        J Notice(int n,string category,object information,int? link=null){
            var payload=Row(information);
            return Row(new{NotificationId=n,Category=category,DataType=category+"NotificationData",
                ViewerEmpireIndex=seat,FirstSeenTurn=t,ObservedAtTurn=t,IsNewThisTurn=true,Turn=(int?)null,
                ParticipantVerdictNotificationId=link,Status="None",PayloadComplete=false,Payload=payload,
                Fields=payload.EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.Value())});
        }
        var lost=Notice(loss,"BattleLost",new{OtherEmpireIndex=0,IsSiege=false,IsAmbush=false,IsRetreat=true,MoralLoss=2});
        var result=Notice(notice,"BattleAftermath",new{BattleGUID=battle,AttackerEmpireIndex=0,DefenderEmpireIndex=seat,
            OwnGroupRole="Defender",VictoryType="Retreat",DefenderResult="Defeat",NumberOfRounds=0,DefenderUnits=people.Length,
            DefenderDeadUnits=0,WasSiege=false,WasAmbush=false},loss);
        var history=single ? Enumerable.Range(20,4).Select(i=>Edit(lost,n=>{
            n["NotificationId"]=i;n["FirstSeenTurn"]=t-1;n["IsNewThisTurn"]=false;
        })).ToArray() : Array.Empty<J>();
        var pin=Row(new{ResultBattleGuid=battle,ReportId="pin",Action="ack_battle_aftermath",Turn=t,Viewer=seat,
            OwnParticipationVerified=true,Phase="None"});
        int At(int id,bool after)=>id==main?(after?destination:origin):stationary;
        J View(bool after){
            var roster=armies.Select(g=>new{ArmyGuid=g,OwnerEmpireIndex=seat,TileIndex=At(g,after),Column=At(g,after)%10,
                Row=At(g,after)/10,TerritoryIndex=7,State="Idle",UnitsTotalCount=Members(g).Length,
                IsRetreating=after && g==main,IsLocked=!after,IsAutoExplore=false,GoToDestinationTileIndex=(int?)null,
                GoToDestinationTurn=(int?)null,OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=!after,
                    CanFurtherGoToAction=false,HasGoToAction=false},
                Units=Members(g).Select(u=>new{UnitGuid=u,MovementRatioExact=0m,HealthRatio=.87m})});
            return Row(new{Meta=new{GameId="synthetic",LoadId="one",EmpireGuid=55,EmpireIndex=seat,Turn=t,
                    BridgeVersion="0.6.20",NumberOfMajorEmpires=4,IsAlive=true,WorldSeed=(int?)null,
                    WorldWidth=10,WorldHeight=8,WorldWrap=true,SandboxFrame=after?103:101,
                    SeatObservationSequence=after?13:11,CapturedAtUtc=when.AddSeconds(after?5:0),
                    KnownFameStandings=new[]{new{EmpireIndex=0,IsSelf=false}}},
                UnavailableSections=Array.Empty<string>(),
                Military=new{ActiveBattles=after?Array.Empty<J>():new[]{old},RetainedBattleResults=Array.Empty<J>(),
                    OwnArmies=roster,OwnSquadrons=Array.Empty<J>(),VisibleForeignArmies=Array.Empty<J>(),
                    ReportAcknowledgements=after?new[]{pin}:Array.Empty<J>()},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=armies.Select(g=>new{TileIndex=At(g,after),
                    Column=At(g,after)%10,Row=At(g,after)/10,VisibilityState="LiveVisible",TerritoryIndex=7,
                    VisibleArmyGuid=after && g==main?0:g})},
                EventsAndNotifications=new{NotificationCount=history.Length+(after?2:0),UnreadableNotificationCount=0,NotificationsTruncated=false,
                    RecentNotifications=after?new[]{lost,result}.Concat(history).ToArray():history}});
        }
        J Sample(bool after){
            int frame=after?103:101;
            var control=Row(new{Id=battle,State="Confirmation",Round=-1,Role="Defender",
                Controls=new{Seat=seat,Role="Defender",Turn=0,Automatic=false,Confirmation=false},
                Units=people.Select(x=>new{Id=x.BattleUnitGuid,State="BeforeBattle",UnitHealth=870})});
            var verdict=Row(new{Viewer=seat,Contender=true,Battle=battle,Notice=notice,Rounds=0,State="None",Obsolete=false});
            var simulation=new{Frame=frame+1,Seat=seat,PersonalReadback=1,CommandReadback=1,TravelReadback=1,
                Battles=after?Array.Empty<J>():new[]{control},Aftermath=after?new[]{verdict}:Array.Empty<J>(),
                Armies=armies.Select(g=>new{Id=g,Column=At(g,after)%10,Row=At(g,after)/10,State="Idle",Units=Members(g)}),
                Travel=armies.Select(g=>new{Id=g,Viewer=seat,Active=false,Destination=(int?)null,
                    Column=At(g,after)%10,Row=At(g,after)/10,Units=Members(g).Select(u=>new{Id=u,Health=870,Movement=0})})};
            byte[] bits=new byte[10];foreach(int g in armies)bits[At(g,after)>>3]|=(byte)(1<<(At(g,after)&7));
            string mask=Convert.ToBase64String(bits);
            var copy=new{Seat=seat,IsAlive=true,ExploredMask=mask,VisibleMask=mask,Simulation=simulation,
                OwnArmies=armies.Select(g=>new{Id=g,TileIndex=At(g,after),State="Idle",
                    Members=Members(g).Select(u=>new{Id=u,HealthRaw=870,MovementRaw=0})})};
            return Row(new{Token="synthetic-observation",Process=77,Game="synthetic",Load="one",Turn=t,Frame=frame,Tiles=80,
                DetailSchema=3,One=1000,PersonalReadback=1,CommandReadback=1,TravelReadback=1,Revision=0,
                BeganUtc=when.AddSeconds(after?2:-2),Utc=when.AddSeconds(after?3:-1),Seats=new[]{copy}});
        }
        var input=new ActionWitness(t,seat,phase,1,103,action,order,p,args,View(false),View(true),issued,null){Primary=ticket};
        var early=Sample(false);var late=Sample(true);
        static SimulationWitness Bind(J sample){
            var copy=sample.List("Seats").First().P("Simulation");
            return new(50,2,sample.I("Frame"),10,8,1000,copy,Digest(copy.GetRawText()),sample);
        }
        void Expect(string label,bool expected=false,ActionWitness? change=null,J? actionRow=null,J? toolRow=null,
            J? start=null,J? finish=null,bool gap=true,bool overlap=false,bool staleHash=false)
        {
            var a=Bind(start??early);var b=Bind(finish??late);
            var windows=new Dictionary<(int,int),List<J>>{[(t,101)]=[a.Snapshot],[(t,103)]=[b.Snapshot]};
            if(overlap)windows[(t,103)].Add(Row(new{BeganUtc=when.AddSeconds(4),Utc=when.AddSeconds(6)}));
            var prior=new TargetAssessment("Unavailable","NoRetainedContender","p","q",a.NativeSha256,b.NativeSha256);
            if(staleHash)b=b with{NativeSha256=Digest("wrong")};
            var value=WakeDefenseNote(prior,change??input,actionRow??row,toolRow??tool,a,b,windows);
            string marker=gap?"MissingOnLiveTile":"PresentOnLiveTile";
            bool present=single ?
                value.OwnWithdrawalObservation=="InteractiveSingleDefenderArmyMoved" && value.WakeDefenseReadback==null &&
                value.SingleDefenseReadback is {ReportedDefenders:4,MainArmyMembers:4,NativeOrderAttribution:"NotEstablished"} sole &&
                sole.DestinationMarker==marker && sole.RosterNotice==((change??input).Body==issued?null:"ExactOwnRosterAndMarker") :
                value.OwnWithdrawalObservation=="WakeDefenderMainMovedSupportStationary" && value.SingleDefenseReadback==null &&
                value.WakeDefenseReadback is {ReportedDefenders:10,MainArmyMembers:6,OtherArmyMembers:4,
                    NativeOrderAttribution:"NotEstablished"} z && z.DestinationMarker==marker;
            check(value.State==prior.State && value.Evidence==prior.Evidence && value.NativeBefore==prior.NativeBefore &&
                value.NativeAfter==prior.NativeAfter && present==expected && (expected || value==prior),
                (single?"SingleDefense.":"WakeDefense.")+label);
        }
        Expect(single?"four-only":"six-plus-four",true);
        Expect("fresh-flag",true,input with{After=Edit(input.After,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=main)},gap:false);
        int opposite=single?2:1;
        string different=single?"WakeUp":"Interactive";
        Expect("phase",change:input with{Phase=opposite});
        Expect("kind",actionRow:Edit(row,n=>n["PhaseKind"]=different));
        Expect("wrong-roster-shape",change:input with{Phase=opposite},
            actionRow:Edit(row,n=>{n["PhaseKind"]=different;n["SubPhaseIndex"]=opposite;}),
            toolRow:Edit(tool,n=>n["SubPhaseIndex"]=opposite));
        Expect("unsigned",change:input with{Body=issued+" "});
        Expect("unreceived",change:input with{Delivery="LastBatch"});
        Expect("another-action",change:input with{Primary=Edit(ticket,n=>n["ActionId"]="other")});
        Expect("receipt",toolRow:Edit(tool,n=>n["ReceiptId"]="different"));
        Expect("argument",change:input with{Args=Edit(args,n=>n["battleId"]="6999")});
        Expect("observation",toolRow:Edit(tool,n=>n["Delivery"]!["InputObservation"]=12));
        Expect("clock",toolRow:Edit(tool,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=when.AddTicks(1)));
        Expect("selection",toolRow:Edit(tool,n=>n["Observation"]!["Input"]!["Selections"]![0]!["OwnBattle"]!["CanRetreatNow"]=false));
        Expect("result",toolRow:Edit(tool,n=>n["Observation"]!["Returned"]!["Selections"]![0]!["OwnRetreatResult"]!["BattleGuid"]=6999));
        Expect("overlap",overlap:true);
        Expect("hash",staleHash:true);
        Expect("sample-after",finish:Edit(late,n=>n["Utc"]=when.AddSeconds(6)));
        Expect("sample-crosses-input",finish:Edit(late,n=>n["BeganUtc"]=when));
        Expect("other-load",finish:Edit(late,n=>n["Load"]="different"));
        Expect("other-process",finish:Edit(late,n=>n["Process"]=42));
        Expect("rebind",finish:Edit(late,n=>n["Token"]="new"));
        static JsonNode Formation(JsonNode n,int i=0)=>n["Military"]!["OwnArmies"]![i]!;
        static JsonNode OldBattle(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
        static JsonNode NoticeAt(JsonNode n,int i=1)=>n["EventsAndNotifications"]!["RecentNotifications"]![i]!;
        static JsonNode Cell(JsonNode n,int i=0)=>n["Map"]!["ExploredHexTiles"]![i]!;
        static JsonNode Slot(JsonNode n)=>n["Seats"]![0]!;
        static JsonNode Raw(JsonNode n)=>Slot(n)["Simulation"]!;
        void Before(string name,Action<JsonNode> edit)=>Expect(name,change:input with{Before=Edit(input.Before,edit)});
        void After(string name,Action<JsonNode> edit)=>Expect(name,change:input with{After=Edit(input.After,edit)});
        void Opening(string name,Action<JsonNode> edit)=>Expect(name,start:Edit(early,edit));
        void Closing(string name,Action<JsonNode> edit)=>Expect(name,finish:Edit(late,edit));
        Before("not-locked",n=>Formation(n)["IsLocked"]=false);
        Before("already-retreating",n=>Formation(n)["IsRetreating"]=true);
        Before("previous-confirmation",n=>OldBattle(n)["DefenderConfirmationReady"]=true);
        Before("withdrawal-active",n=>OldBattle(n)["ViewerTurn"]!["OwnRetreatInProgress"]=true);
        Before("non-manual",n=>OldBattle(n)["ViewerTurn"]!["RequireManualBattles"]=false);
        Before("different-battle",n=>OldBattle(n)["BattleGuid"]=6999);
        Before("wrong-main",n=>OldBattle(n)["DefenderMainArmyGuid"]=other);
        Before("other-roster",n=>OldBattle(n)["Report"]!["Units"]![1]!["UnitGuid"]=301);
        Before("actor-reused",n=>OldBattle(n)["Report"]!["Units"]![0]!["BattleUnitGuid"]=1302);
        Before("unseen-support",n=>OldBattle(n)["Report"]!["Units"]![people.Length-1]!["IsVisibleToViewer"]=false);
        Before("foreign-included",n=>OldBattle(n)["Report"]!["Units"]![people.Length-1]!["EmpireIndex"]=0);
        Before("wrong-roster-group",n=>OldBattle(n)["Report"]!["Units"]![single?2:6]!["ArmyGuid"]=single?other:main);
        Before("stale-battle-health",n=>OldBattle(n)["Report"]!["Units"]![0]!["HealthRatio"]=.86m);
        After("different-viewer",n=>n["Meta"]!["EmpireIndex"]=0);
        After("another-empire",n=>n["Meta"]!["EmpireGuid"]=99);
        After("missing-section",n=>n["UnavailableSections"]!.AsArray().Add("Military"));
        After("active-still-present",n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(JsonNode.Parse(old.GetRawText())));
        After("retained",n=>n["Military"]!["RetainedBattleResults"]!.AsArray().Add(new JsonObject()));
        After("unreadable",n=>n["EventsAndNotifications"]!["UnreadableNotificationCount"]=1);
        After("no-link",n=>NoticeAt(n).AsObject().Remove("ParticipantVerdictNotificationId"));
        After("other-battle-loss",n=>{NoticeAt(n,0)["Fields"]!["BattleGUID"]="8001";NoticeAt(n,0)["Payload"]!["BattleGUID"]=8001;});
        After("artificial-direct-link",n=>{NoticeAt(n,0)["Fields"]!["BattleGUID"]="6001";NoticeAt(n,0)["Payload"]!["BattleGUID"]=battle;});
        if(single){
            After("history-modified",n=>NoticeAt(n,2)["Fields"]!["MoralLoss"]="7");
            After("history-id-reused",n=>NoticeAt(n,3)["NotificationId"]=notice);
            After("history-missing",n=>{
                n["EventsAndNotifications"]!["RecentNotifications"]!.AsArray().RemoveAt(3);
                n["EventsAndNotifications"]!["NotificationCount"]=5;
            });
        }
        After("wrong-loss",n=>NoticeAt(n,0)["Payload"]!["IsRetreat"]=false);
        After("wrong-verdict",n=>NoticeAt(n)["Fields"]!["DefenderResult"]="Victory");
        After("primary-as-total",n=>{NoticeAt(n)["Fields"]!["DefenderUnits"]="6";NoticeAt(n)["Payload"]!["DefenderUnits"]=6;});
        After("dead",n=>{NoticeAt(n)["Fields"]!["DefenderDeadUnits"]="1";NoticeAt(n)["Payload"]!["DefenderDeadUnits"]=1;});
        After("wrong-pin",n=>n["Military"]!["ReportAcknowledgements"]![0]!["ResultBattleGuid"]=6999);
        After("still-locked",n=>Formation(n)["OwnCondition"]!["IsLockedByBattle"]=true);
        if(!single){
            After("support-locked",n=>Formation(n,1)["IsLocked"]=true);
            After("support-retreat",n=>Formation(n,1)["IsRetreating"]=true);
        }else{
            After("main-locked",n=>Formation(n)["IsLocked"]=true);
            After("main-auto",n=>Formation(n)["IsAutoExplore"]=true);
        }
        After("no-main-retreat",n=>Formation(n)["IsRetreating"]=false);
        After("changed-member",n=>Formation(n)["Units"]![0]!["UnitGuid"]=307);
        After("other-member",n=>Formation(n,single?0:1)["Units"]![1]!["UnitGuid"]=301);
        After("bad-movement",n=>Formation(n,single?0:1)["Units"]![0]!["MovementRatioExact"]=.5m);
        if(single)After("origin-flag-residue",n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(new JsonObject{
            ["TileIndex"]=origin,["Column"]=origin%10,["Row"]=origin/10,["VisibleArmyGuid"]=main}));
        else After("origin-flag-on-other",n=>Cell(n,1)["VisibleArmyGuid"]=main);
        After("unknown-not-zero",n=>Cell(n).AsObject().Remove("VisibleArmyGuid"));
        After("hidden",n=>Cell(n)["VisibilityState"]="ExploredFogged");
        After("different-flag",n=>Cell(n)["VisibleArmyGuid"]=456);
        After("shared-cell",n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject {["TileIndex"]=destination}));
        Opening("other-actor",n=>Raw(n)["Battles"]![0]!["Units"]![single?2:4]!["Id"]=1012);
        Opening("control-seat",n=>Raw(n)["Battles"]![0]!["Controls"]!["Seat"]=1);
        Opening("native-confirmed",n=>Raw(n)["Battles"]![0]!["Controls"]!["Confirmation"]=true);
        Opening("native-health",n=>Raw(n)["Battles"]![0]!["Units"]![single?3:7]!["UnitHealth"]=0);
        Opening("support-in-fog",n=>Slot(n)["ExploredMask"]=Convert.ToBase64String(new byte[10]));
        Closing("stale-native",n=>Raw(n)["Frame"]=103);
        Closing("null-seat-mask",n=>Slot(n)["VisibleMask"]=null);
        Closing("different-seat",n=>Slot(n)["Seat"]=0);
        Closing("after-battle",n=>Raw(n)["Battles"]!.AsArray().Add(new JsonObject()));
        Closing("no-actor-evidence",n=>Raw(n)["Aftermath"]![0]!["Contender"]=false);
        Closing("other-notice",n=>Raw(n)["Aftermath"]![0]!["Notice"]=151);
        Closing("different-identity",n=>Raw(n)["Aftermath"]![0]!["Battle"]=6002);
        Closing("obsolete",n=>Raw(n)["Aftermath"]![0]!["Obsolete"]=true);
        Closing("unexpected-source",n=>Raw(n)["Aftermath"]![0]!["OwnWithdrawal"]=new JsonObject());
        if(single)
        {
            const string gapText=" No matching map marker reported there.";
            const string markerText=" Matching map marker.";
            const string suffix=" Own roster | armyId=41, same 4 members | F101 O11 (2,2) battle-locked | "+
                "F103 O13 (6,4) retreating, battle lock clear."+gapText+
                " Cause of position change unverified. Recheck military before acting.";
            J Player(bool after)=>Edit(after?input.After:input.Before,n=>
            {
                var m=n["Military"]!;
                m["OwnArmyCount"]=1;m["OwnArmiesTotalCount"]=1;
                m["VisibleForeignArmyCount"]=0;m["VisibleForeignArmiesTotalCount"]=0;
                if(after)
                {
                    m["ReportAcknowledgements"]![0]!["ReportId"]=new string('a',64);
                    NoticeAt(n)["Flags"]="None";
                    return;
                }
                Formation(n)["ViewerBattleSlot"]=0;
                OldBattle(n)["ViewerBattleSlot"]=0;
                var report=OldBattle(n)["Report"]!;
                report["DefenderEmpireIndex"]=seat;
                report["Defender"]=new JsonObject{["LeaderEmpireIndex"]=seat,["Role"]="Defender",["ArmyGuid"]=main};
            });
            J Native(bool after)=>Edit(after?late:early,n=>
            {
                var copy=Slot(n)["OwnArmies"]![0]!;
                copy["IsLocked"]=!after;copy["AutoExplore"]=false;copy["TerritoryIndex"]=7;
                var raw=Raw(n)["Armies"]![0]!;
                raw["OwnerEmpireIndex"]=seat;raw["Flags"]=new JsonObject{["AutoExplore"]=false};
            });
            var left=Player(false);var right=Player(true);var pre=Native(false);var post=Native(true);
            void Line(string tag,bool expected=false,string added=suffix,bool gap=true,J? before=null,J? after=null,
                J? source=null,J? finish=null,bool stale=false,bool changedTicket=false)
            {
                string message=signed+added;
                var candidate=input with {Before=before??left,After=after??right,Body="SUCCESS: "+message,
                    Primary=Edit(ticket,n=>n["VerificationMessage"]=changedTicket?signed:message)};
                var ledger=Edit(row,n=>n["VerificationMessage"]=message);
                var wire=Edit(tool,n=>{
                    n["Delivery"]!["BodyChars"]=candidate.Body.Length;
                    n["Delivery"]!["BodySha256"]=Digest(stale?issued:candidate.Body);
                });
                Expect("roster-"+tag,expected,candidate,ledger,wire,source??pre,finish??post,gap);
            }
            Line("matching",true);
            Line("positive-marker",true,suffix.Replace(gapText,markerText),false,after:Edit(right,n=>Cell(n)["VisibleArmyGuid"]=main));
            Line("unchanged-old",true,added:"");
            Line("stale-commitment",stale:true);Line("stale-ticket",changedTicket:true);
            Line("wrong-main",added:suffix.Replace("armyId=41","armyId=42"));
            Line("wrong-count",added:suffix.Replace("same 4","same 3"));
            Line("wrong-time",added:suffix.Replace("O13","O12"));
            Line("wrong-site",added:suffix.Replace("(6,4)","(6,3)"));
            Line("wrong-flag",added:suffix.Replace(gapText,markerText));
            Line("assumed-cause",added:suffix.Replace("unverified","confirmed"));
            Line("unexpected-extra",added:suffix+"\nSUCCESS: extra");
            Line("stale-army",before:Edit(left,n=>Formation(n)["ViewerBattleSlot"]=1));
            Line("other-leader",before:Edit(left,n=>OldBattle(n)["Report"]!["Defender"]!["LeaderEmpireIndex"]=1));
            Line("borrowed-unit",before:Edit(left,n=>OldBattle(n)["Report"]!["Units"]!.AsArray()
                .Add(new JsonObject{["EmpireIndex"]=1,["UnitGuid"]=301})));
            Line("army-reappeared",after:Edit(right,n=>Formation(n)["ViewerBattleSlot"]=0));
            Line("wrong-report",after:Edit(right,n=>n["Military"]!["ReportAcknowledgements"]![0]!["ReportId"]="unknown"));
            Line("stale-flag",after:Edit(right,n=>NoticeAt(n)["Flags"]="Obsolete"));
            Line("partial-roster",after:Edit(right,n=>n["Military"]!["OwnArmiesTotalCount"]=2));
            Line("native-viewer",source:Edit(pre,n=>Raw(n)["Armies"]![0]!["OwnerEmpireIndex"]=1));
            Line("native-mode",finish:Edit(post,n=>Raw(n)["Armies"]![0]!["Flags"]!["AutoExplore"]=true));
            Line("native-member",finish:Edit(post,n=>Raw(n)["Travel"]![0]!["Units"]![1]!["Id"]=333));
            Line("published-lock",finish:Edit(post,n=>Slot(n)["OwnArmies"]![0]!["IsLocked"]=true));
            Line("published-territory",finish:Edit(post,n=>Slot(n)["OwnArmies"]![0]!["TerritoryIndex"]=3));
            Line("different-mask",finish:Edit(post,n=>Slot(n)["VisibleMask"]=Convert.ToBase64String(new byte[10])));
        }
        Closing("active-move",n=>Raw(n)["Travel"]![0]!["Active"]=true);
        Closing("native-position",n=>Raw(n)["Armies"]![0]!["Column"]=2);
        Closing("native-support",n=>Raw(n)["Armies"]![single?0:1]!["Units"]![1]=403);
        Closing("native-movement",n=>Raw(n)["Travel"]![0]!["Units"]![1]!["Movement"]=300);
        Closing("native-support-health",n=>Raw(n)["Travel"]![single?0:1]!["Units"]![3]!["Health"]=900);
        Closing("projection-only",n=>Slot(n)["OwnArmies"]![0]!["Members"]![0]!["Id"]=302);
        if(single)ExitControls(input,row,tool,early,late,check);
    }
}
