using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void OwnAcknowledgedControls(Action<bool,string> check)
    {
        var sample=FlagFixture(lethal:true,acknowledge:true,historyBefore:65539);
        JsonNode Panel(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
        JsonNode Report(JsonNode n)=>Panel(n)["Report"]!;
        JsonNode Actor(JsonNode n,int i=0)=>Report(n)["Units"]![i]!;
        JsonNode Side(JsonNode n)=>n["Battles"]![0]!;
        JsonNode Soldier(JsonNode n,int i=0)=>Side(n)["Units"]![i]!;
        JsonNode Turn(JsonNode n,int i=0)=>Actor(n,i)["ViewerTurn"]!;
        JsonNode Mask(JsonNode n,int i=0)=>Turn(n,i)["OwnRoundActions"]!;
        FlagSample Local(FlagSample s,Action<JsonNode> edit,bool first=false)=>
            s with {W=first?s.W with{Before=FlagEdit(s.W.Before,edit)}:s.W with{After=FlagEdit(s.W.After,edit)}};
        FlagSample Native(FlagSample s,Action<JsonNode> edit,bool first=false){
            var orig=first?s.First:s.Last;
            var sim=FlagEdit(orig.Actual,edit);
            var shot=orig with{Actual=sim,NativeSha256=Digest(sim.GetRawText()),
                Snapshot=FlagEdit(orig.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(sim.GetRawText()))};
            return first?s with {First=shot}:s with {Last=shot};
        }
        var valid=Native(Local(sample,n=>{
            Panel(n)["EmpirePlayingIndex"]=2;
            Report(n)["OwnEndRoundCount"]=2;
            Turn(n)["OwnRoundActions"]=new JsonObject{{"EnumType","BattleUnitAction"},{"MaskHex","0x10013"},
                {"Names",new JsonArray("HasMoved","HasAttacked","HasKilled","HasEndedRound")}};
            Turn(n,1)["OwnRoundActions"]=new JsonObject{{"EnumType","BattleUnitAction"},{"MaskHex","0x0"},{"Names",new JsonArray()}};
        }),n=>Side(n)["Controls"]!["EndRoundCount"]=2);

        string? Diagnose(FlagSample s,Action<Dictionary<(int,int),List<J>>>? change=null){
            var g=FlagDiagnosis(s,change);
            var history=new Dictionary<(int,int),List<J>>{{(10,33),[s.First.Snapshot]},{(10,36),[s.Last.Snapshot]}};
            change?.Invoke(history);
            return OwnAcknowledgedStrike(s.W,s.First,s.Last,s.Reason,g,history);
        }
        void Verify(bool ok,string id)=>check(ok,"StrikeAck_"+id);
        Verify(Diagnose(valid)==PlayerAckLabel,"CounterWithPhase");
        Verify(ObserveTarget(valid.W,valid.First,valid.Last,default,valid.Rows) is
            {State:"Unavailable",Evidence:"NoSameClockDefender",PeerBefore:null,PeerAfter:null},"NoOpponentCredit");
        Verify(FlagDiagnosis(valid) is {OwnRoundFlags:null,OwnActorOnly:"OwnActorDeployedAtOrigin",
            AcknowledgementBoundary:true,HasSameClockOwnerPair:false},"NoNativeMaskCredit");
        void Reject(FlagSample s,string id)=>Verify(Diagnose(s)==null,id);
        void View(Action<JsonNode> e,string id,bool first=false)=>Reject(Local(valid,e,first),id);
        void Sim(Action<JsonNode> e,string id,bool first=false)=>Reject(Native(valid,e,first),id);
        void Clock(Action<JsonNode> e,string id)=>Reject(valid with{Last=valid.Last with{Snapshot=FlagEdit(valid.Last.Snapshot,e)}},id);
        Reject(sample,"LegacyNull");
        Reject(FlagFixture(),"Contact");
        Reject(FlagFixture(lethal:true),"SamePhase");
        Reject(FlagFixture(moving:true),"Movement");
        Reject(valid with{Reason="NoSameClockContactOwner"},"WrongChannel");
        Reject(valid with{Rows=valid.Rows.Skip(1).ToArray()},"MissingGate");
        Reject(valid with{Rows=valid.Rows.Append(valid.Rows[0]).ToArray()},"RepeatedGate");
        Reject(valid with{Rows=valid.Rows.Select(x=>x with{Status="Mismatch"}).ToArray()},"Mismatch");
        Reject(valid with{W=valid.W with{Args=FlagEdit(valid.W.Args,n=>n["battleUnitId"]="39")}},"OtherActor");
        Reject(valid with{W=valid.W with{Args=FlagEdit(valid.W.Args,n=>n["battleId"]="99")}},"OtherBattle");
        Reject(valid with{W=valid.W with{Parameters=FlagEdit(valid.W.Parameters,n=>n["from"]="23")}},"OtherOrigin");
        Reject(valid with{W=valid.W with{Primary=FlagEdit(valid.W.Primary,n=>n["ObservedTargetDeath"]!["IsDead"]=false)}},"NoReceipt");
        Reject(valid with{W=valid.W with{Primary=FlagEdit(valid.W.Primary,n=>n["ObservedTargetImpact"]=new JsonObject())}},"TwoReceipts");
        Reject(valid with{W=valid.W with{Primary=FlagEdit(valid.W.Primary,n=>n["ObservedTargetDeath"]!["Selection"]!["Viewer"]=1)}},"OtherViewer");
        View(n=>Panel(n)["EmpirePlayingIndex"]=-1,"ActorNotRetained");
        View(n=>Panel(n)["CurrentRound"]=5,"NextRound");
        View(n=>Report(n)["OwnEndRoundCount"]=3,"OwnEndChanged");
        View(n=>Panel(n)["ViewerTurn"]!["OwnContenderVerified"]=false,"UnboundContender");
        View(n=>Panel(n)["ViewerTurn"]!["ForceAIControl"]=true,"AIAssumed");
        View(n=>n["Meta"]!["LoadId"]="L2","OtherLoad");
        View(n=>n["Meta"]!["EmpireIndex"]=3,"OtherSeat");
        View(n=>n["Meta"]!["WorldSeed"]=5,"Privileged");
        View(n=>Actor(n)["UnitsKilled"]=1,"CounterStale");
        View(n=>Turn(n)["AttackCount"]=3,"TwoAttacks");
        View(n=>Turn(n)["MoveAttackCount"]=1,"MoveAttack");
        View(n=>Turn(n)["OwnRoundActions"]=null,"NoPostReport");
        View(n=>Mask(n)["MaskHex"]="0x10003","WrongPostMask");
        View(n=>Mask(n)["Names"]!.AsArray().Add("HasKilled"),"DuplicateBit");
        View(n=>Mask(n)["Names"]!.AsArray().Add("Unknown"),"UnknownBit");
        View(n=>Mask(n)["EnumType"]="Other","ForeignMask");
        View(n=>Mask(n)["Names"]!.AsArray().RemoveAt(1),"DroppedFlag");
        View(n=>Mask(n)["MaskHex"]="0x1","BeforeMismatch",true);
        View(n=>Actor(n,1)["ArmyGuid"]=45,"WrongOtherArmy");
        View(n=>Actor(n,1)["UnitGuid"]=93,"ReusedMember");
        View(n=>Actor(n,1)["UnitsKilled"]=1,"SecondCounter");
        View(n=>Actor(n,1)["IsVisibleToViewer"]=false,"HiddenActor");
        View(n=>Actor(n,1)["IsUndeployed"]=true,"Reserve");
        View(n=>Turn(n,1)["MoveAttackCount"]=1,"OtherMover");
        View(n=>Turn(n,1)["AttackCount"]=1,"OtherAttacker");
        View(n=>Turn(n,1)["OwnRoundActions"]=Mask(n).DeepClone(),"OtherFlags");
        View(n=>Turn(n,1)["OwnRoundActions"]=null,"MissingPeerFlags");
        View(n=>Report(n)["Units"]!.AsArray().Add(Actor(n).DeepClone()),"DuplicateActor");
        View(n=>Actor(n,1)["TileIndex"]=14,"ReportDrift");
        Sim(n=>n["BattleActionReadback"]=0,"Capability");
        Sim(n=>Side(n)["Controls"]!["Acting"]=false,"FalseIsNotNull");
        Sim(n=>Side(n)["Controls"]!.AsObject().Remove("Acting"),"MissingActing");
        Sim(n=>Side(n)["Controls"]!["EndRoundCount"]=3,"OtherSideCounter");
        Sim(n=>Side(n)["Controls"]!["Seat"]=0,"OtherController");
        Sim(n=>Soldier(n,1).AsObject().Remove("Actions"),"MissingActions");
        Sim(n=>Soldier(n)["Actions"]=new JsonObject(),"InventedPostMask");
        Sim(n=>Soldier(n,1)["Actions"]=0,"ZeroPostMask");
        Sim(n=>Soldier(n,1)["Column"]=1,"NativeSiteConflict");
        Sim(n=>Side(n)["Units"]!.AsArray().RemoveAt(1),"LostParticipant");
        Sim(n=>Soldier(n)["Actions"]!["RoundMask"]=1,"BeforeMask",true);
        Sim(n=>Soldier(n)["Actions"]!["BattleMask"]=65555,"BeforeLifetime",true);
        Sim(n=>Soldier(n,1)["Actions"]=null,"UnboundBeforeUnit",true);
        Sim(n=>n["Frame"]=36,"NoPublishedClock");
        Clock(n=>n["Load"]="other","SampleLoad");
        Clock(n=>n["Revision"]=1,"Revision");
        Clock(n=>n["BattleActionReadback"]=0,"FrameCapability");
        Clock(n=>n["Utc"]="1970-01-01T00:03:00Z","AfterCapture");
        Clock(n=>n["BeganUtc"]="1970-01-01T00:00:01Z","NotAfterInput");
        Clock(n=>n["Seats"]![0]!["Simulation"]!["Seat"]=0,"UnboundDigest");
        Clock(n=>n["Seats"]!.AsArray().Add(n["Seats"]![0]!.DeepClone()),"RepeatedSeat");
        Verify(Diagnose(valid,h=>h.Remove((10,33)))==null,"NoPrior");
        Verify(Diagnose(valid,h=>h[(10,36)].Add(FlagEdit(valid.Last.Snapshot,n=>n["Revision"]=1)))==null,"NotSelected");
    }
}
