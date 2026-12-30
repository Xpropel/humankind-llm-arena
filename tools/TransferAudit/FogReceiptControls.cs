using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void FogReceiptControls(Action<bool,string> verify)
    {
        string receipt=new string('a',32);
        object[] Empty()=>Array.Empty<object>();
        const string header="Siege verified for army 74 in battleId=109 (Siege). The game linked your accepted order to this battle. "+
            "The selected district is now under fog. Inspect view_panel(tab=\"military\",targetId=\"battle:109\").";
        const string alert="\n- **[NEW ACTIVE BATTLE ALERT]** `battleId=\"109\"` @ (2,1) (State=`Siege`, Attacker=E0 (You) vs Defender=E2 (Peer)). "+
            "Options via `siege_command(battleId=\"109\", action=<continue|assault|abandon>)`.";
        const string text=header+alert,body="SUCCESS: "+text;
        J View(bool next){
            var tile=new {TileIndex=18,Column=2,Row=2,TerritoryIndex=4,VisibilityState=next?"ExploredFogged":"LiveVisible",
                VisibleDistrictGuid=next?(int?)null:82,VisibleArmyGuid=0,DistrictName=next?"":"District_Test"};
            var army=new {ArmyGuid=74,OwnerEmpireIndex=0,TileIndex=10,ViewerBattleSlot=next?0:(int?)null,
                OwnCondition=new{IsLockedByBattle=next,OwnRosterVerified=true}};
            var battle=new {BattleGuid=109,BattleState="Siege",BattleType="Siege",IsFinished=false,IsAmbush=false,
                AttackerMainArmyGuid=74,AttackerEmpireIndex=0,DefenderEmpireIndex=2,BattleTileIndex=10,BattleColumn=2,BattleRow=1,
                ViewerBattleSlot=0,NativeBattleIndex=(int?)null,OwnEngagementReceipt=receipt,
                ViewerTurn=new{EmpireIndex=0,ViewerRole="Attacker",OwnContenderVerified=true,OwnGroupRole="Attacker",BattleState="Siege",
                    CanContinueSiegeNow=true,WantsToContinueSiege=false,CanAbandonSiegeNow=true},
                Report=new{Available=true,SimulationBattleState="Siege",AttackerTileIndex=10,DefenderTileIndex=-1}};
            var siege=new{SiegeGuid=110,BattleGuid=109,ViewerBattleSlot=0,NativeBattleIndex=(int?)null,BesiegingArmyGuids=new[]{98,74},
                MainBesiegerEmpireIndex=0,BesiegerEmpireIndex=0,DefenderEmpireIndex=2,ViewerRole="Besieger",IsVisibleToViewer=true,
                BesiegerArmyGuid=98,SiegeDataStale=false,CanLaunchAssault=true,WaitingForBesiegerFirstAction=true};
            return PJ(new{Meta=new{EmpireIndex=0,EmpireGuid=17,Turn=55,GameId="test",LoadId="now",WorldWrap=true,
                WorldWidth=8,WorldHeight=5,NumberOfMajorEmpires=4,BridgeVersion="0.6.20",IsAlive=true,
                SandboxFrame=next?28:25,WorldSeed=(int?)null,SeatObservationSequence=next?31:25,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(next?28:25)},
                UnavailableSections=Empty(),
                Military=new{OwnArmies=new[]{army},ActiveBattles=next?new object[]{battle}:Empty(),ActiveSieges=next?new object[]{siege}:Empty()},
                Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=2,OtherEmpireName="Peer"}}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{tile},ExploredTerritories=new[]{new{TerritoryIndex=4,OwnerEmpireIndex=2}}}});
        }
        var primary=PJ(new{ActionId="strike",ActionType="create_battle",OrderType="OrderCreateBattle",Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,EngineFailureFlags=Empty(),FailureCode="",
            EngagementReceipt=receipt,SubmittedTargetKind="MainBorough",SubmittedTargetTile=18,SubmittedVisibleSettlement=(int?)null,
            VerificationMessage=text});
        var p=PJ(new{attackerArmyGuid="74",targetGuid="82",useInstantResolve="false"});
        var args=PJ(new{armyId="74",targetId="82",mode="direct",useInstantResolve=false});
        var witness=new ActionWitness(55,0,0,2,28,"create_battle","OrderCreateBattle",p,args,View(false),View(true),body,null){Primary=primary};
        void Check(bool value,string id)=>verify(value,"200.fog."+id);
        Check(FoggedDistrictLink(witness)=="109" && FoggedDistrictReply(witness,"109"),"group-besieger");
        J Alter(J value,Action<JsonNode> edit){
            var n=JsonNode.Parse(value.GetRawText())!;edit(n);return JsonSerializer.SerializeToElement(n);
        }
        void Negative(ActionWitness w,string key)=>Check(FoggedDistrictLink(w)==null,key);
        void Before(Action<JsonNode> edit,string key)=>Negative(witness with {Before=Alter(witness.Before,edit)},key);
        void After(Action<JsonNode> edit,string key)=>Negative(witness with {After=Alter(witness.After,edit)},key);
        void B(Action<JsonNode> edit,string key)=>After(n=>edit(n["Military"]!["ActiveBattles"]![0]!),key);
        void Z(Action<JsonNode> edit,string key)=>After(n=>edit(n["Military"]!["ActiveSieges"]![0]!),key);
        foreach(var field in new[]{"ActionType","ActionId","OrderType","Succeeded","IsTimeout","OrderResponse","PostOrderResponse",
            "PostOrderResponseValue","OutcomeKind","SubmittedTargetKind","SubmittedTargetTile","SubmittedVisibleSettlement",
            "EngagementReceipt","FailureCode","EngineFailureFlags"})
            Negative(witness with{Primary=Alter(primary,n=>n.AsObject().Remove(field))},"missing-"+field);
        foreach(var field in new[]{"Turn","LoadId","GameId","NumberOfMajorEmpires","WorldSeed","WorldWrap","WorldWidth","WorldHeight",
            "EmpireGuid","EmpireIndex","SeatObservationSequence","CapturedAtUtc","BridgeVersion","IsAlive","SandboxFrame"})
            After(n=>n["Meta"]!.AsObject().Remove(field),"missing-meta-"+field);
        Negative(witness with{Args=Alter(args,n=>n["armyId"]="98")},"different-actor");
        Negative(witness with{Args=Alter(args,n=>n["targetId"]="83")},"different-site");
        Negative(witness with{Args=Alter(args,n=>n["useInstantResolve"]=true)},"instant");
        Negative(witness with{Args=Alter(args,n=>n["extra"]=true)},"extra");
        Negative(witness with{Parameters=Alter(p,n=>n["targetGuid"]="83")},"different-order");
        Negative(witness with{Frame=27},"wrong-return");
        Negative(witness with{Seat=1},"other-seat");
        Before(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged","not-visible");
        Before(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=81,"wrong-target");
        Before(n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=3,"wrong-owner");
        Before(n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["IsLockedByBattle"]=true,"prior-lock");
        Before(n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(new JsonObject{{"OwnEngagementReceipt",receipt}}),"old-link");
        After(n=>n["Military"]!["ActiveBattles"]!.AsArray().Add(new JsonObject{{"OwnEngagementReceipt",receipt}}),"repeat-link");
        After(n=>n["Military"]!["OwnArmies"]![0]!["ViewerBattleSlot"]=1,"other-slot");
        After(n=>n["Meta"]!["SeatObservationSequence"]=25,"same-observation");
        After(n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(25),"same-clock");
        After(n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=82,"hidden-id");
        After(n=>n["Map"]!["ExploredHexTiles"]![0]!["DistrictName"]="District_Test","hidden-name");
        After(n=>n["Map"]!["ExploredHexTiles"]![0]!["TerritoryIndex"]=5,"region");
        B(n=>n["OwnEngagementReceipt"]=new string('b',32),"swapped-proof");
        B(n=>n["OwnEngagementReceipt"]=null,"unproven");
        B(n=>n["AttackerMainArmyGuid"]=98,"leader");
        B(n=>n["IsFinished"]=true,"finished");
        B(n=>n["ViewerTurn"]!["OwnContenderVerified"]=false,"participant");
        B(n=>n["Report"]!["Available"]=false,"no-report");
        B(n=>n["Report"]!["DefenderTileIndex"]=18,"hidden-defender");
        B(n=>n["BattleGuid"]=0,"zero-battle");
        Z(n=>n["BattleGuid"]=108,"different-siege-battle");
        Z(n=>n["SiegeGuid"]=0,"zero-siege");
        Z(n=>n["SiegeDataStale"]=true,"stale");
        Z(n=>n["IsVisibleToViewer"]=false,"not-viewable");
        Z(n=>n["BesiegingArmyGuids"]!.AsArray().RemoveAt(1),"missing-member");
        Z(n=>n["BesiegingArmyGuids"]!.AsArray().Add(74),"duplicate");
        int count=0;
        foreach(var altered in new[]{header,body.Replace("74","75"),body.Replace("109","108"),body.Replace("2,1","1,2"),
            body.Replace("Peer","Other"),body.Replace("assault","sortie"),body.Replace("under fog","visible"),body+receipt,
            body+"\nERROR",body+"\nrepeat the attack",body+"\n"+body,body+"\n"+receipt})
            Check(!FoggedDistrictReply(witness with{Body=altered},"109"),"feedback-"+(++count));
        Check(!FoggedDistrictReply(witness with{Primary=Alter(primary,n=>n["VerificationMessage"]=header)},"109"),"different-native-message");
        Check(!FoggedDistrictReply(witness with{After=Alter(witness.After,n=>n["Military"]!["ActiveSieges"]![0]!["CanLaunchAssault"]=false)},"109"),
            "unsupported-command");
    }
}
