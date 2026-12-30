using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Independent synthetic inputs only. No trial files, target identity or player text.
    sealed record FlagSample(ActionWitness W,SimulationWitness First,SimulationWitness Last,Check[] Rows,string Reason);
    static J FlagJson(object o)=>JsonSerializer.SerializeToElement(o);
    static J FlagEdit(J old,Action<JsonNode> edit){
        var n=JsonNode.Parse(old.GetRawText())!;edit(n);return FlagJson(n);
    }
    static FlagSample FlagFixture(bool moving=false,bool lethal=false,bool via=false,bool acknowledge=false,
        int roundBefore=0,int historyBefore=0,bool localApproach=false)
    {
        const int home=14,fire=15,target=16;int from=moving?home:fire;
        const string tag="visible:6:SyntheticContact",actor="38";
        string op=moving?"move_attack":"attack_unit",order=moving?"OrderBattleMoveAndAttack":"OrderBattleAttack";
        int afterR=lethal?65555:65539,afterB=afterR|historyBefore;
        string State(bool last)=>last&&acknowledge?"ContenderRoundAcknowledge":"ContenderRound";
        string[] Names(int bits)=>new (int Flag,string Name)[]{(1,"HasMoved"),(2,"HasAttacked"),(4,"HasMovedTwice"),(8,"HasAttackedTwice"),
            (16,"HasKilled"),(32,"CannotRetaliate"),(65536,"HasEndedRound")}.Where(x=>(bits&x.Flag)!=0).Select(x=>x.Name).ToArray();
        string History(int n)=>n==0?"HasNotPlayed":string.Join("|",Names(n));
        int Ended(bool last)=>last&&acknowledge?3:2;
        DateTimeOffset Time(bool later,int step)=>DateTimeOffset.UnixEpoch.AddMinutes(later?2:1).AddMilliseconds(step);
        J Selection=FlagJson(new{Viewer=2,GameId="G",LoadId="L",Turn=10,BattleGuid=45,Phase="ContenderRound",BattleTurn=3,Round=4,
            Unit=38,From=from,To=target,Target=tag,ReservePosition=0,PenultimateTileIndex=via?(int?)fire:null});
        J Parameters=FlagJson(new{operation=op,battleGuid="45",battleUnitGuid=actor,battleTurn="3",round="4",phase="ContenderRound",
            from=from.ToString(),tileIndex=target.ToString(),target=tag});
        J Arguments=FlagJson(new{action=op,battleId="45",battleUnitId=actor,x=2,y=2});
        if(via){Parameters=FlagEdit(Parameters,n=>n["penultimateTileIndex"]="15");Arguments=FlagEdit(Arguments,n=>n["penultimateTileIndex"]=15);}
        object death=new {ActionId="A",OrderType=order,Selection,ObservedAtFrame=34,OwnUnitGuid=93,AttackOrigin=fire,IsDead=true};
        object hit=new{ActionId="A",OrderType=order,Selection,OwnUnitGuid=93,SelectionFrame=33,ObservedAtFrame=34,
            AttackOrigin=fire,PriorAttackCount=1,PriorMoveAttackCount=0,PrimaryAttackDamage=.2m,OwnIsDead=false};
        var ticket=FlagJson(new{ActionId="A",ActionType="battle_tactical",OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),OutcomeKind=1,
            ObservedTargetImpact=lethal?null:hit,ObservedTargetDeath=lethal?death:null});
        J Player(bool last){
            string phase=State(last);int tile=last?fire:from;
            object Actor(int id,int site,bool main){
                int n=main?(last?afterR:roundBefore):0;
                return new{BattleUnitGuid=id,UnitGuid=main?93:94,ArmyGuid=44,EmpireIndex=2,DefinitionName="SyntheticActor",
                    TileIndex=site,Column=site%7,Row=site/7,BattleUnitState="Deployed",IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,
                    HealthRatio=main&&last?.4m:.7m,UnitsKilled=main?(lethal&&last?2:1):0,
                    ViewerTurn=new{AttackCount=main?(last&&!moving?2:1):0,MoveAttackCount=main&&moving&&last?1:0,
                        OwnRoundActions=last&&acknowledge?null:new{EnumType="BattleUnitAction",MaskHex="0x"+n.ToString("X"),Names=Names(n)}}};
            }
            object Active(int id,int site,bool main)=>new{OwnBattleUnitGuid=id,EmpireIndex=2,TileIndex=site,Column=site%7,Row=site/7,
                State="Deployed",CombatHealthRatio=main&&last?.4m:.7m,IsVisibleToViewer=true,IsDead=false,
                OwnActionDoneInBattleFlags=History(main?(last?afterB:historyBefore):0)};
            var report=new List<object>{Actor(38,tile,true),Actor(39,13,false)};
            var actors=new List<object>{Active(38,tile,true),Active(39,13,false)};
            if(!lethal||!last){
                report.Add(new{ArmyGuid=0,UnitGuid=0,BattleUnitGuid=0,EmpireIndex=6,DefinitionName="SyntheticContact",TileIndex=target,Column=2,Row=2,
                    IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,BattleUnitState="Deployed",VisibleGroupRole="Defender",HealthRatio=last?.5m:.7m});
                actors.Add(new{TileIndex=target,Column=2,Row=2,EmpireIndex=6,IsVisibleToViewer=true,IsDead=false});
            }
            var visible=new List<int>{13,14,16};if(!localApproach)visible.Add(15);
            var panel=new{BattleGuid=45,CurrentRound=4,ArenaSize=16,BattleState=phase,IsFinished=false,AttackerEmpireIndex=2,DefenderEmpireIndex=6,
                EmpirePlayingIndex=last&&acknowledge?-1:2,ViewerBattleSlot=0,BattleUnits=actors,
                ViewerTurn=new{CurrentTurn=3,EmpireIndex=2,OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,AutoDeploy=false,
                    RequireManualBattles=true,ViewerRole="Attacker",OwnGroupRole="Attacker",BattleState=phase,VisibleArenaTiles=visible,
                    BattleSightOnly=localApproach?new[]{15}:Array.Empty<int>()},
                Report=new{Available=true,RoundCount=4,SimulationBattleState=phase,Units=report,OwnEndRoundCount=Ended(last)}};
            return FlagJson(new{Meta=new{WorldWidth=7,WorldHeight=5,SandboxFrame=last?36:33,GameId="G",LoadId="L",Turn=10,EmpireIndex=2,IsAlive=true,
                    NumberOfMajorEmpires=4,EmpireGuid=47,BridgeVersion="0.6.20",SeatObservationSequence=last?71:70,CapturedAtUtc=Time(last,3)},
                UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{panel}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=visible.Union(new[]{15}).Select(pos=>new{TileIndex=pos,Column=pos%7,Row=pos/7,VisibilityState=localApproach&&pos==15?"Detected":"LiveVisible"})}});
        }
        SimulationWitness Native(bool last){
            int f=last?36:33;
            object Unit(int id,int site,bool main)=>new{Id=id,Column=site%7,Row=site/7,UnitHealth=main&&last?400:700,State="Deployed",
                Actions=last&&acknowledge?null:new{Viewer=2,Battle=45,Unit=id,Round=4,
                    RoundMask=main?(last?afterR:roundBefore):0,BattleMask=main?(last?afterB:historyBefore):0}};
            var own=FlagJson(new{Seat=2,Frame=f+1,BattleActionReadback=1,CommandReadback=1,
                Battles=new[]{new{Id=45,State=State(last),Role="Attacker",Round=4,
                  Controls=new{Seat=2,Role="Attacker",Turn=3,Automatic=false,Acting=last&&acknowledge?(bool?)null:true,EndRoundCount=Ended(last)},
                  Units=new[]{Unit(38,last?fire:from,true),Unit(39,13,false)}}}});
            var sample=FlagJson(new{DetailSchema=3,Game="G",Load="L",Turn=10,Frame=f,One=1000,Tiles=35,Revision=0,
                BeganUtc=Time(last,1),Utc=Time(last,2),BattleActionReadback=1,Seats=new[]{new{Seat=2,IsAlive=true,Simulation=own}}});
            return new(10,2,f,7,5,1000,own,Digest(own.GetRawText()),sample);
        }
        var w=new ActionWitness(10,2,1,8,36,"battle_tactical",order,Parameters,Arguments,Player(false),Player(true),"",null){Primary=ticket};
        var gates=new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent","SingleReceipt","Selection","NativeEvent"}
            .Concat(lethal?new[]{"Death"}:new[]{"Counts","Damage","Origin","OwnState"})
            .Select(k=>new Check("GameEffect",10,2,8,36,op+"."+k,"Match","1","1")).ToArray();
        return new(w,Native(false),Native(true),gates,lethal?"NoSameClockDefender":"NoSameClockContactOwner");
    }
    static TacticalGap FlagDiagnosis(FlagSample s,Action<Dictionary<(int,int),List<J>>>? change=null)
    {
        var w=s.W;var a=s.First;var b=s.Last;
        var facts=ExplainTactical(true,s.Reason,w.T,w.Seat,w.Parameters,w.Before,w.After,w.Primary,a,b);
        var history=new Dictionary<(int,int),List<J>>{{(10,33),[a.Snapshot]},{(10,36),[b.Snapshot]}};
        change?.Invoke(history);
        return WithOwnStrike(w,s.Rows,a,b,s.Reason,facts,history);
    }
    internal static void OwnStrikeFlagControls(Action<bool,string> check)
    {
        OwnAcknowledgedControls(check);
        var direct=FlagFixture();var killed=FlagFixture(lethal:true);var moving=FlagFixture(moving:true,via:true,historyBefore:65555);
        var waited=FlagFixture(lethal:true,acknowledge:true);
        void Expect(bool pass,string topic)=>check(pass,"StrikeSelf_"+topic);
        foreach(var sample in new[]{direct,killed,moving,waited}){
            var result=ObserveTarget(sample.W,sample.First,sample.Last,default,sample.Rows);
            Expect(result.State=="Unavailable" && result.Evidence==sample.Reason && result.PeerBefore==null && result.PeerAfter==null,"OwnerRemainsAbsent");
            var facts=FlagDiagnosis(sample);
            Expect(facts.Category=="OwnerOutsideMajorSeats" && facts.TargetOutsideMajorSeats==true &&
                facts.HasSameClockOwnerPair==false&&facts.ScopedPair&&facts.OwnCommandPair,"OwnerClassification");
        }
        Expect(new[]{direct,killed,waited}.All(sample=>FlagDiagnosis(sample).OwnActorOnly=="OwnActorDeployedAtOrigin"),"LegacyActor");
        const string Attack="OwnRoundHasAttackedRaised",Kill="OwnRoundHasAttackedAndHasKilledRaised";
        Expect(FlagDiagnosis(direct).OwnRoundFlags==Attack,"Attack");
        Expect(FlagDiagnosis(killed).OwnRoundFlags==Kill,"KillBit");
        Expect(FlagDiagnosis(moving) is {OwnActorOnly:"OwnActorDeployedAtNewAttackOrigin",OwnRoundFlags:Attack},"Moved");
        Expect(FlagDiagnosis(waited).OwnRoundFlags==null,"NoAcknowledgeMask");
        Expect(FlagDiagnosis(FlagFixture(moving:true)).OwnRoundFlags==Attack,"DefaultVia");
        Expect(FlagDiagnosis(FlagFixture(moving:true,via:true,localApproach:true)).OwnRoundFlags==Attack,"TacticalOnly");
        Expect(FlagDiagnosis(FlagFixture(roundBefore:1,historyBefore:65539)).OwnRoundFlags==Attack,"AlreadyMoved");
        Expect(FlagDiagnosis(FlagFixture(lethal:true,historyBefore:65539)).OwnRoundFlags==Kill,"EarlierAttack");
        Expect(FlagDiagnosis(FlagFixture(historyBefore:65555)).OwnRoundFlags==Attack,"HistoricalKillOnly");

        void Reject(FlagSample sample,string why,bool actorBlocked=false){
            var fact=FlagDiagnosis(sample);
            bool moved=sample.W.Order=="OrderBattleMoveAndAttack";
            Expect(fact.OwnRoundFlags==null && (!(actorBlocked || moved) || fact.OwnActorOnly==null),why);
        }
        FlagSample View(FlagSample sample,bool start,Action<JsonNode> edit){
            var w=sample.W;
            return sample with{W=start?w with{Before=FlagEdit(w.Before,edit)}:w with{After=FlagEdit(w.After,edit)}};
        }
        FlagSample Direct(FlagSample sample,bool start,Action<JsonNode> edit){
            var original=start?sample.First:sample.Last;
            var next=FlagEdit(original.Actual,edit);
            var changed=original with{Actual=next,NativeSha256=Digest(next.GetRawText()),
                Snapshot=FlagEdit(original.Snapshot,x=>x["Seats"]![0]!["Simulation"]=JsonNode.Parse(next.GetRawText()))};
            return start?sample with{First=changed}:sample with{Last=changed};
        }
        JsonNode Group(JsonNode v)=>v["Military"]!["ActiveBattles"]![0]!;
        JsonNode Unit(JsonNode v)=>Group(v)["Report"]!["Units"]![0]!;
        JsonNode Own(JsonNode v)=>Group(v)["BattleUnits"]![0]!;
        JsonNode Turn(JsonNode v)=>Unit(v)["ViewerTurn"]!;
        JsonNode Troops(JsonNode sim)=>sim["Battles"]![0]!["Units"]!;
        JsonNode Masks(JsonNode sim)=>Troops(sim)[0]!["Actions"]!;
        void ChangeInput(Action<JsonNode> edit,string why)=>Reject(moving with{W=moving.W with{Args=FlagEdit(moving.W.Args,edit)}},why,true);
        void ChangeOrder(Action<JsonNode> edit,string why)=>Reject(moving with{W=moving.W with{Parameters=FlagEdit(moving.W.Parameters,edit)}},why,true);
        void ChangeProof(Action<JsonNode> edit,string why)=>Reject(moving with{W=moving.W with{Primary=FlagEdit(moving.W.Primary,n=>edit(n["ObservedTargetImpact"]!))}},why,true);
        ChangeInput(n=>n["penultimateTileIndex"]=14,"ArgWrongVia");
        ChangeInput(n=>n["penultimateTileIndex"]="15","ArgStringVia");
        ChangeInput(n=>n.AsObject().Remove("penultimateTileIndex"),"ArgLostVia");
        ChangeInput(n=>n["battleId"]=45,"ArgIdType");
        ChangeInput(n=>n["battleUnitId"]="39","ArgWrongActor");
        ChangeInput(n=>n["y"]=3,"ArgWrongRow");
        ChangeInput(n=>n["enabled"]=false,"ArgExtra");
        ChangeOrder(n=>n["penultimateTileIndex"]="14","CommandVia");
        ChangeOrder(n=>n["target"]="visible:8:SyntheticContact","OtherContact");
        ChangeOrder(n=>n["battleTurn"]="4","WrongLocalTurn");
        ChangeOrder(n=>n["operation"]="attack_unit","Operation");
        ChangeProof(n=>n["Selection"]!["PenultimateTileIndex"]=14,"SelectionVia");
        ChangeProof(n=>n["Selection"]!["From"]=15,"StaticSource");
        ChangeProof(n=>n["Selection"]!["Unit"]=39,"SelectionActor");
        ChangeProof(n=>n["Selection"]!["Phase"]="Deployment","WrongPhase");
        ChangeProof(n=>n["AttackOrigin"]=14,"NoDisplacement");
        ChangeProof(n=>n["AttackOrigin"]=16,"ContactNotOrigin");
        ChangeProof(n=>n["OwnUnitGuid"]=94,"ProofMember");
        ChangeProof(n=>n["OwnIsDead"]=true,"ProofDead");
        ChangeProof(n=>n["ActionId"]="B","ForeignTicket");
        ChangeProof(n=>n["PriorAttackCount"]=0,"WrongPreviousDirect");
        ChangeProof(n=>n["PriorMoveAttackCount"]=1,"WrongPreviousMoving");
        ChangeProof(n=>n["ObservedAtFrame"]=37,"Future");
        ChangeProof(n=>n["PrimaryAttackDamage"]=.7m,"LethalAmount");
        Reject(moving with{W=moving.W with{Primary=FlagEdit(moving.W.Primary,n=>n["ObservedTargetDeath"]=new JsonObject())}},"BothReceipts",true);
        Reject(moving with{W=moving.W with{Primary=FlagEdit(moving.W.Primary,n=>n["IsTimeout"]=true)}},"Timeout",true);
        Reject(moving with{Rows=moving.Rows.Skip(1).ToArray()},"GateMissing",true);
        Reject(moving with{Rows=moving.Rows.Append(moving.Rows[0]).ToArray()},"GateDuplicate",true);
        Reject(moving with{Rows=moving.Rows.Select(x=>x with{Seat=1}).ToArray()},"GateSeat",true);
        Reject(moving with{Rows=moving.Rows.Select(x=>x with{Status="Mismatch"}).ToArray()},"GateMismatch",true);
        void BadView(Action<JsonNode> edit,string why,bool prior=false)=>Reject(View(moving,prior,edit),why,true);
        BadView(n=>n["Meta"]!["LoadId"]="other","Load");
        BadView(n=>n["Meta"]!["WorldSeed"]=1,"WorldSeed");
        BadView(n=>n["Meta"]!["SeatObservationSequence"]=70,"Sequence");
        BadView(n=>n["Meta"]!["EmpireGuid"]=19,"EmpireIdentity");
        BadView(n=>n["Meta"]!["CapturedAtUtc"]="1970-01-01T00:00:58Z","Backwards");
        BadView(n=>n["UnavailableSections"]=new JsonArray("Military"),"Unavailable");
        BadView(n=>Group(n)["ViewerTurn"]!["OwnContenderVerified"]=false,"Participant");
        BadView(n=>Group(n)["ViewerTurn"]!["ForceAIControl"]=true,"SeatChanged");
        BadView(n=>Group(n)["ViewerTurn"]!["VisibleArenaTiles"]!.AsArray().RemoveAt(3),"NoApproachSight",true);
        BadView(n=>Group(n)["ViewerTurn"]!["BattleSightOnly"]=new JsonArray(15),"AmbiguousApproach",true);
        BadView(n=>n["Map"]!["ExploredHexTiles"]![3]!["VisibilityState"]="Detected","NotBattleSight",true);
        BadView(n=>Group(n)["Report"]!["Units"]![2]!["IsVisibleToViewer"]=false,"LostContact");
        BadView(n=>Group(n)["Report"]!["Units"]![2]!["UnitGuid"]=313,"WrongDisclosure");
        BadView(n=>Unit(n)["ArmyGuid"]=45,"Army");
        BadView(n=>Unit(n)["UnitGuid"]=94,"Member");
        BadView(n=>Unit(n)["TileIndex"]=14,"Unchanged");
        BadView(n=>Turn(n)["MoveAttackCount"]=0,"NotRecorded");
        BadView(n=>Turn(n)["AttackCount"]=2,"TwoEvents");
        BadView(n=>Unit(n)["IsDead"]=true,"ActorDead");
        Reject(Direct(moving,false,n=>Troops(n)[0]!["Column"]=0),"NativeStays",true);
        Reject(Direct(moving,false,n=>Troops(n)[0]!["UnitHealth"]=401),"NativeHealth",true);
        Reject(Direct(moving,false,n=>Troops(n).AsArray().Add(Troops(n)[0]!.DeepClone())),"TwoNativeActors",true);
        Reject(Direct(moving,false,n=>n["Battles"]![0]!["Controls"]!["Seat"]=3),"OtherContender",true);
        Reject(Direct(moving,true,n=>n["Frame"]=33),"ClockOffset",true);
        Reject(direct with{Last=direct.Last with{NativeSha256="bad"}},"NativeDigest",true);
        Reject(Direct(direct,false,n=>n["BattleActionReadback"]=0),"Channel");
        Reject(Direct(direct,false,n=>Masks(n)["Viewer"]=3),"Viewer");
        Reject(Direct(direct,false,n=>Masks(n)["Battle"]=46),"OtherBattle");
        Reject(Direct(direct,false,n=>Masks(n)["Unit"]=39),"OtherUnit");
        Reject(Direct(direct,false,n=>Masks(n)["Round"]=5),"Round");
        Reject(Direct(direct,false,n=>Masks(n)["RoundMask"]=null),"NoRoundMask");
        Reject(Direct(direct,false,n=>Masks(n)["RoundMask"]="65539"),"TypedRound");
        Reject(Direct(direct,false,n=>Masks(n)["RoundMask"]=65555),"NativeKillMismatch");
        Reject(Direct(direct,false,n=>Masks(n)["BattleMask"]=1),"LifetimeMissing");
        Reject(Direct(direct,false,n=>n["Battles"]![0]!["Controls"]!["Acting"]=false),"NoInput");
        Reject(Direct(direct,false,n=>n["Battles"]![0]!["Controls"]!["EndRoundCount"]=3),"EndCounter");
        Reject(Direct(direct,false,n=>Troops(n).AsArray().RemoveAt(1)),"MissingFriendly");
        Reject(View(direct,false,n=>Own(n)["OwnActionDoneInBattleFlags"]="HasKilled"),"LifetimeMismatch");
        Reject(View(direct,false,n=>Turn(n)["OwnRoundActions"]!["MaskHex"]="0x10013"),"RoundMismatch");
        Reject(View(direct,false,n=>Unit(n)["UnitsKilled"]=2),"NoLethal");
        Reject(View(killed,false,n=>Unit(n)["UnitsKilled"]=1),"HistoricalKill");
        Reject(View(moving,false,n=>Unit(n)["UnitsKilled"]=2),"NoKillOnMove");
        Reject(FlagFixture(roundBefore:2,historyBefore:65539),"PriorAttack");
        Reject(direct with{W=direct.W with{Args=FlagEdit(direct.W.Args,n=>n["battleUnitId"]=38)}},"WrongIdType");
        Reject(direct with{W=direct.W with{Args=FlagEdit(direct.W.Args,n=>n["field"]=false)}},"AdditionalArgs");
        Reject(direct with{W=direct.W with{Parameters=FlagEdit(direct.W.Parameters,n=>n["other"]="1")}},"AdditionalWire");
        Reject(Direct(moving,false,n=>Masks(n)["BattleMask"]=65539),"DroppedOldKill",true);
        Reject(FlagFixture(roundBefore:1,historyBefore:0),"InconsistentHistory");
        var two=View(direct,false,n=>{
            var item=Group(n)["Report"]!["Units"]![1]!["ViewerTurn"]!;
            item["OwnRoundActions"]=new JsonObject{{"EnumType","BattleUnitAction"},{"Names",new JsonArray("HasMoved")},{"MaskHex","0x1"}};
            Group(n)["BattleUnits"]![1]!["OwnActionDoneInBattleFlags"]="HasMoved";});
        Reject(Direct(two,false,n=>{Troops(n)[1]!["Actions"]!["RoundMask"]=1;Troops(n)[1]!["Actions"]!["BattleMask"]=1;}),"OtherMaskMoved");
        void OutOfClock(Action<Dictionary<(int,int),List<J>>> edit,string why)=>Expect(FlagDiagnosis(moving,edit) is {OwnRoundFlags:null,OwnActorOnly:null},why);
        OutOfClock(set=>set.Remove((10,33)),"NoOriginalClock");
        OutOfClock(set=>set[(10,36)].Clear(),"NoPostClock");
        OutOfClock(set=>set[(10,36)].Add(FlagEdit(moving.Last.Snapshot,n=>n["Revision"]=1)),"NewerSelected");
        OutOfClock(set=>set[(10,36)].Add(FlagEdit(moving.Last.Snapshot,n=>{n["Revision"]=1;n["Utc"]="1970-01-01T00:02:01Z";})),"Overlap");
        void BadSample(Action<JsonNode> edit,string why)=>Reject(moving with{Last=moving.Last with{Snapshot=FlagEdit(moving.Last.Snapshot,edit)}},why);
        BadSample(n=>n["Seats"]![0]!["Seat"]=3,"OtherSampleSeat");
        BadSample(n=>n["Seats"]![0]!["Simulation"]!["Frame"]=36,"OtherSampleClock");
        BadSample(n=>n["Game"]="different","WrongGame");
        BadSample(n=>n["Load"]="different","WrongLoad");
        BadSample(n=>n["Revision"]=1,"WrongRevision");
        BadSample(n=>n["Utc"]="1970-01-01T00:03:01Z","SampleTooLate");
        BadSample(n=>n["BeganUtc"]="1970-01-01T00:00:02Z","OverlapPreviousView");
        BadSample(n=>n["Seats"]!.AsArray().Add(n["Seats"]![0]!.DeepClone()),"RepeatedOwnSample");
    }
}
