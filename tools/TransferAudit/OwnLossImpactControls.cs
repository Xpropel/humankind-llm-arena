using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Independent synthetic controls. No recorded contacts, messages or battle identifiers.
    internal static void OwnLossImpactControls(Action<bool,string> verify)
    {
        void Check(bool ok,string key)=>verify(ok,"OwnLoss_"+key);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        J Edit(J row,Action<JsonNode> change){
            var node=JsonNode.Parse(row.GetRawText())!;change(node);return D(node);
        }
        ActionWitness Fixture(bool died=true,bool move=false){
            string op=move?"move_attack":"attack_unit",order=move?"OrderBattleMoveAndAttack":"OrderBattleAttack";
            const int origin=15,target=16;int from=move?14:origin;
            const string tag="visible:3:SyntheticUnit";
            var p=D(new{operation=op,battleGuid="45",battleUnitGuid="38",battleTurn="3",round="4",phase="ContenderRound",
                from=from.ToString(),tileIndex="16",target=tag});
            var arg=D(new{action=op,battleId=45,battleUnitId=38,x=2,y=2});
            J View(bool after){
                bool gone=died && after;int tile=after?origin:from;
                var owner=new{ViewerTurn=new{AttackCount=after && !move?1:0,MoveAttackCount=after && move?1:0},
                    ArmyGuid=44,UnitGuid=93,BattleUnitGuid=38,EmpireIndex=2,DefinitionName="SyntheticActor",TileIndex=tile,Column=tile%7,Row=tile/7,
                    IsVisibleToViewer=true,IsDead=gone,IsUndeployed=false,BattleUnitState=gone?"Dead":"Deployed",HealthRatio=gone?0m:after?.4m:.7m};
                var contact=new{ArmyGuid=0,UnitGuid=0,BattleUnitGuid=0,EmpireIndex=3,DefinitionName="SyntheticUnit",TileIndex=target,Column=2,Row=2,
                    IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,BattleUnitState="Deployed",VisibleGroupRole="Defender",HealthRatio=after?.5m:.7m};
                var b=new{BattleGuid=45,CurrentRound=4,ArenaSize=16,BattleState="ContenderRound",IsFinished=false,AttackerEmpireIndex=2,DefenderEmpireIndex=3,
                    BattleUnits=new[]{new{TileIndex=target,Column=2,Row=2,EmpireIndex=3,IsVisibleToViewer=true,IsDead=false}},
                    ViewerTurn=new{CurrentTurn=3,EmpireIndex=2,OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,
                        ViewerRole="Attacker",OwnGroupRole="Attacker",BattleState="ContenderRound",VisibleArenaTiles=Array.Empty<int>(),BattleSightOnly=new[]{target}},
                    Report=new{Available=true,RoundCount=4,SimulationBattleState="ContenderRound",Units=new object[]{owner,contact}}};
                return D(new{Meta=new{WorldWidth=7,WorldHeight=5,SandboxFrame=after?36:33,GameId="G",LoadId="L",Turn=10,EmpireIndex=2},
                    UnavailableSections=Array.Empty<string>(),Military=new{ActiveBattles=new[]{b}},
                    Map=new{HexTilesIncluded=true,ExploredHexTiles=Array.Empty<object>()}});
            }
            var select=new{Viewer=2,GameId="G",LoadId="L",Turn=10,BattleGuid=45,Phase="ContenderRound",BattleTurn=3,Round=4,
                Unit=38,From=from,To=target,Target=tag,ReservePosition=0};
            var impact=new{ActionId="A",OrderType=order,Selection=select,OwnUnitGuid=93,SelectionFrame=33,ObservedAtFrame=34,
                AttackOrigin=origin,PriorAttackCount=0,PriorMoveAttackCount=0,PrimaryAttackDamage=.2m,OwnIsDead=died};
            var ticket=D(new{ActionId="A",ActionType="battle_tactical",OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),ObservedTargetImpact=impact});
            return new ActionWitness(10,2,2,5,36,"battle_tactical",order,p,arg,View(false),View(true),"",null){Primary=ticket};
        }
        SimulationWitness Sim(bool after,bool died=true,bool move=false){
            int frame=after?36:33;bool dead=died && after;
            var actor=new{Id=38,Column=move && !after?0:1,Row=2,UnitHealth=dead?0:after?400:700,State=dead?"Dead":"Deployed"};
            var unit=new{Id=47,Column=2,Row=2,UnitHealth=after?500:700,State="Deployed"};
            var me=D(new{Seat=2,Frame=frame+1,Battles=new[]{new{Id=45,State="ContenderRound",Role="Attacker",Round=4,Units=new[]{actor}}}});
            var peer=new{Seat=3,Simulation=new{Seat=3,Frame=frame+1,Battles=new[]{new{Id=45,State="ContenderRound",Role="Defender",Round=4,Units=new[]{unit}}}}};
            var snapshot=D(new{Turn=10,One=1000,Frame=frame,DetailSchema=3,Seats=new[]{peer}});
            return new SimulationWitness(10,2,frame,7,5,1000,me,Digest(me.GetRawText()),snapshot);
        }
        Check[] Gates(string op)=>new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent","SingleReceipt",
            "Selection","NativeEvent","Counts","Damage","Origin","OwnState"}.Select(k=>new Check("GameEffect",10,2,5,36,op+"."+k,"Match","1","1")).ToArray();
        var w=Fixture();var a=Sim(false);var b=Sim(true);var gates=Gates("attack_unit");
        var ok=VisibleImpact(w,a,b,gates);
        Check(ok is {State:"Match",Evidence:"VisibleContactOwnerAndImpact",PeerBefore:{Length:64},PeerAfter:{Length:64}},"DeadActor");
        Check(VisibleImpact(Fixture(false),Sim(false,false),Sim(true,false),gates).State=="Match","AliveActor");
        Check(VisibleImpact(Fixture(true,true),Sim(false,true,true),Sim(true,true,true),Gates("move_attack")).State=="Match","MoveOrigin");
        void NoContact(ActionWitness bad,string label)=>Check(ContactAtImpact(bad,bad.Primary)==null && VisibleImpact(bad,a,b,gates).State!="Match",label);
        void BadProof(Action<JsonNode> change,string label)=>NoContact(w with{Primary=Edit(w.Primary,x=>change(x["ObservedTargetImpact"]!))},label);
        void BadView(Action<JsonNode> change,string label,bool start=false)=>NoContact(start?w with{Before=Edit(w.Before,change)}:w with{After=Edit(w.After,change)},label);
        JsonNode Battle(JsonNode n)=>n["Military"]!["ActiveBattles"]![0]!;
        JsonNode Report(JsonNode n)=>Battle(n)["Report"]!["Units"]!;
        JsonNode Self(JsonNode n)=>Report(n)[0]!;
        JsonNode Other(JsonNode n)=>Report(n)[1]!;
        BadProof(x=>x["OwnIsDead"]=false,"DeathFlagFalse");
        BadProof(x=>x["OwnIsDead"]=null,"NoDeathFlag");
        BadProof(x=>x["OwnIsDead"]="True","TextDeathFlag");
        BadProof(x=>x["OwnUnitGuid"]=29,"WrongOwnUnit");
        BadProof(x=>x["ActionId"]="B","ReceiptSwap");
        BadProof(x=>x["SelectionFrame"]=32,"Earlier");
        BadProof(x=>x["ObservedAtFrame"]=37,"Future");
        BadProof(x=>x["ObservedAtFrame"]=32,"ReverseClock");
        BadProof(x=>x["AttackOrigin"]=14,"WrongOrigin");
        BadProof(x=>x["Selection"]!["Viewer"]=3,"Viewer");
        BadProof(x=>x["Selection"]!["GameId"]="X","Game");
        BadProof(x=>x["Selection"]!["LoadId"]="X","Load");
        BadProof(x=>x["Selection"]!["BattleGuid"]=41,"Battle");
        BadProof(x=>x["Selection"]!["Turn"]=11,"Turn");
        BadProof(x=>x["Selection"]!["BattleTurn"]=5,"BattleTurn");
        BadProof(x=>x["Selection"]!["Round"]=2,"Round");
        BadProof(x=>x["Selection"]!["To"]=17,"OtherDestination");
        BadProof(x=>x["PriorMoveAttackCount"]=3,"MoveCounter");
        BadProof(x=>x["PriorAttackCount"]=1,"AttackCounter");
        BadProof(x=>x["PrimaryAttackDamage"]=.7m,"LethalBoundary");
        NoContact(w with{Primary=Edit(w.Primary,x=>x["ObservedTargetDeath"]=new JsonObject())},"DoubleProof");
        NoContact(w with{Primary=Edit(w.Primary,x=>x["IsTimeout"]=true)},"Timeout");
        NoContact(w with{Args=Edit(w.Args,x=>x["x"]=4)},"OtherRequest");
        BadView(x=>Self(x)["IsDead"]=false,"NoDeadStatus");
        BadView(x=>Self(x)["BattleUnitState"]="Deployed","ZeroOnly");
        BadView(x=>Self(x)["HealthRatio"]=.01m,"DeathPositive");
        BadView(x=>Self(x)["HealthRatio"]=-1m,"DeathSentinel");
        BadView(x=>Self(x)["HealthRatio"]=null,"DeathNoHealth");
        BadView(x=>Self(x)["HealthRatio"]=0m,"PreZero",true);
        BadView(x=>Self(x)["ArmyGuid"]=45,"Reassigned");
        BadView(x=>Self(x)["UnitGuid"]=89,"OtherMember");
        BadView(x=>Self(x)["DefinitionName"]="Other","Substitute");
        BadView(x=>Self(x)["BattleUnitGuid"]=99,"OtherActor");
        BadView(x=>Self(x)["EmpireIndex"]=3,"PeerAttacker");
        BadView(x=>Self(x)["TileIndex"]=16,"ActorTile");
        BadView(x=>Self(x)["Row"]=0,"ActorRow");
        BadView(x=>Self(x)["IsVisibleToViewer"]=false,"ActorInvisible");
        BadView(x=>Self(x)["IsUndeployed"]=true,"Undeployed");
        BadView(x=>Self(x)["ViewerTurn"]!["AttackCount"]=0,"CounterMissing");
        BadView(x=>Self(x)["ViewerTurn"]!["MoveAttackCount"]=1,"SpuriousMove");
        BadView(x=>Report(x).AsArray().RemoveAt(0),"ActorAbsent");
        BadView(x=>Report(x).AsArray().Add(Self(x).DeepClone()),"ActorDuplicate");
        BadView(x=>x["UnavailableSections"]=new JsonArray("Map"),"MissingMap");
        BadView(x=>Battle(x)["ViewerTurn"]!["BattleSightOnly"]=new JsonArray(),"LostSight");
        BadView(x=>Battle(x)["ViewerTurn"]!["BattleSightOnly"]=new JsonArray(),"MissingPriorSight",true);
        BadView(x=>Battle(x)["ViewerTurn"]!["BattleSightOnly"]=new JsonArray(16,16),"DoubleSight");
        BadView(x=>Battle(x)["ViewerTurn"]!["OwnContenderVerified"]=false,"OwnUnverified");
        BadView(x=>Battle(x)["ViewerTurn"]!["ForceAIControl"]=true,"Automatic");
        BadView(x=>Battle(x)["BattleUnits"]![0]!["IsVisibleToViewer"]=false,"HiddenActive");
        BadView(x=>Other(x)["IsVisibleToViewer"]=false,"HiddenReport");
        BadView(x=>Other(x)["IsDead"]=true,"TargetDead");
        BadView(x=>Other(x)["HealthRatio"]=0m,"TargetZero");
        BadView(x=>Other(x)["DefinitionName"]="Unknown","OtherTag");
        BadView(x=>Other(x)["VisibleGroupRole"]="Attacker","OwnGroup");
        BadView(x=>Other(x)["BattleUnitGuid"]=45,"PrivateId");
        BadView(x=>Other(x)["ViewerTurn"]=new JsonObject(),"PrivateFields");
        BadView(x=>Report(x).AsArray().RemoveAt(1),"Vanished");
        BadView(x=>Report(x).AsArray().Add(Other(x).DeepClone()),"AmbiguousCell");
        BadView(x=>{Battle(x)["ViewerTurn"]!["VisibleArenaTiles"]=new JsonArray(16);
            Battle(x)["ViewerTurn"]!["BattleSightOnly"]=new JsonArray();
            x["Map"]!["ExploredHexTiles"]=new JsonArray(new JsonObject{{"TileIndex",16},{"Column",2},{"Row",2},{"VisibilityState","ExploredFogged"}});
        },"StrategicFog");
        var noOwnState=gates.Where(x=>!x.Key.EndsWith(".OwnState",StringComparison.Ordinal)).ToArray();
        Check(VisibleImpact(w,a,b,noOwnState).State=="Unavailable","NoOwnStateCheck");
        Check(VisibleImpact(w,a,b,gates.Append(gates.Last()).ToArray()).State=="Unavailable","OwnStateDuplicate");
        Check(VisibleImpact(w,a,b,gates.Select(c=>c==gates.Last()?c with{Status="Mismatch"}:c).ToArray()).State=="Unavailable","OwnStateConflict");
        Check(VisibleImpact(w,a,b with{Frame=37},gates).State=="Unavailable","NativePostClock");
        Check(VisibleImpact(w,a with{Viewer=3},b,gates).State=="Unavailable","NativeOtherSeat");
        void Native(Action<JsonNode> change,string label,bool start=false){
            var x=start?a:b;var z=x with{Actual=Edit(x.Actual,change)};
            Check(VisibleImpact(w,start?z:a,start?b:z,gates).State!="Match",label);
        }
        JsonNode Forces(JsonNode x)=>x["Battles"]![0]!["Units"]!;
        JsonNode U(JsonNode x)=>Forces(x)[0]!;
        Native(x=>U(x)["Id"]=54,"NativeWrongSelf");
        Native(x=>U(x)["UnitHealth"]=1,"NativeActorPositive");
        Native(x=>U(x)["UnitHealth"]=-1,"NativeNegative");
        Native(x=>U(x)["UnitHealth"]=null,"NativeNoHealth");
        Native(x=>U(x)["State"]="Deployed","NativeLivingZero");
        Native(x=>U(x)["State"]="Dead","NativeAlreadyDead",true);
        Native(x=>U(x)["Column"]=0,"NativeActorOrigin");
        Native(x=>Forces(x).AsArray().Clear(),"NativeAbsent");
        Native(x=>Forces(x).AsArray().Add(U(x).DeepClone()),"NativeDuplicate");
        Native(x=>{var y=U(x).DeepClone();y["Id"]=99;y["State"]="Deployed";y["UnitHealth"]=900;Forces(x).AsArray().Add(y);},"NativeReplacement");
        void Peer(Action<JsonNode> change,string label){
            var z=b with{Snapshot=Edit(b.Snapshot,x=>change(x["Seats"]![0]!["Simulation"]!))};
            var result=VisibleImpact(w,a,z,gates);
            Check(result.State!="Match" && result.PeerBefore==null && result.PeerAfter==null,label);
        }
        Peer(x=>U(x)["State"]="Dead","PeerDead");
        Peer(x=>U(x)["Id"]=48,"PeerChanged");
        Peer(x=>U(x)["UnitHealth"]=458,"PeerWrongHealth");
        Peer(x=>U(x)["UnitHealth"]=0,"PeerZero");
        Peer(x=>U(x)["Column"]=1,"PeerMoved");
        Peer(x=>x["Frame"]=36,"PeerClock");
        Peer(x=>x["Seat"]=2,"PeerSeat");
        Peer(x=>x["Battles"]![0]!["Round"]=5,"PeerRound");
        Peer(x=>x["Battles"]![0]!["Role"]="Attacker","PeerRole");
        Peer(x=>Forces(x).AsArray().Clear(),"PeerAbsent");
        Peer(x=>Forces(x).AsArray().Add(U(x).DeepClone()),"PeerDuplicate");
        var amount=w with{Primary=Edit(w.Primary,x=>x["ObservedTargetImpact"]!["PrimaryAttackDamage"]=.1m)};
        Check(VisibleImpact(amount,a,b,gates) is {State:"ContextOnly",Evidence:"ImpactAndIntervalDiffer"},"SeparateInterval");
    }
}
