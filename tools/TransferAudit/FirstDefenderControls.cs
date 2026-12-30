using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void FirstDefenderControls(Action<bool,string> check,ApproachLeg move,PendingFight q,J view,J sample)
    {
        void Case(bool ok,string label)=>check(ok,"FirstVisibleDefender."+label);
        static J Edit(J data,Action<JsonNode> edit){
            var root=JsonNode.Parse(data.GetRawText())!;edit(root);return Parse(root.ToJsonString());
        }
        static JsonNode Fight(JsonNode p)=>p["Military"]!["ActiveBattles"]![0]!;
        static JsonNode Rival(JsonNode p)=>p["Military"]!["VisibleForeignArmies"]![0]!;
        static JsonNode Actor(JsonNode p)=>p["Military"]!["OwnArmies"]![0]!;
        static JsonNode Cell(JsonNode p)=>p["Map"]!["ExploredHexTiles"]![1]!;
        static JsonNode Seat(JsonNode s)=>s["Seats"]![0]!;
        static JsonNode Native(JsonNode s)=>Seat(s)["Simulation"]!;
        static JsonNode Side(string role,int empire,int id)=>
            JsonSerializer.SerializeToNode(new{Role=role,LeaderEmpireIndex=empire,ArmyGuid=id})!;
        static JsonNode Support()=>JsonSerializer.SerializeToNode(new{
            ArmyGuid=51,EmpireIndex=2,Role="Defender",IsVisibleToViewer=true,OwnCandidate=false})!;
        const string yes="SameVisibleMain",other="DifferentVisibleMain",unknown="Unknown";
        const int alternative=740003;
        move=move with{Scope=move.Scope with{Bridge="0.6.20"}};
        J normal=Edit(view,n=>{
            n["Meta"]!["BridgeVersion"]="0.6.20";
            Actor(n)["ViewerBattleSlot"]=0;
            Rival(n)["IsInvisible"]=null; // current foreign projection withholds this private flag
            var battle=Fight(n);var report=battle["Report"]!;
            battle["ViewerBattleSlot"]=0;battle["BattleType"]="Normal";
            battle["BattleColumn"]=1;battle["BattleRow"]=3;battle["Reinforcements"]=new JsonArray();
            report["AttackerTileIndex"]=25;report["DefenderTileIndex"]=33;
            report["AttackerEmpireIndex"]=1;report["DefenderEmpireIndex"]=2;
            report["Attacker"]=Side("Attacker",1,50);report["Defender"]=Side("Defender",2,51);
        });
        J native=Edit(sample,n=>Seat(n)["IsAlive"]=true);
        J changed=Edit(normal,n=>{
            Fight(n)["DefenderMainArmyGuid"]=alternative;
            Fight(n)["Report"]!["Defender"]=Side("Defender",2,alternative);
            Rival(n)["ArmyGuid"]=alternative;Cell(n)["VisibleArmyGuid"]=alternative;
        });
        J masked=Edit(normal,n=>{
            Fight(n)["DefenderMainArmyGuid"]=0;Fight(n)["Report"]!["Defender"]=Side("Defender",2,0);
            n["Military"]!["VisibleForeignArmies"]=new JsonArray();Cell(n)["VisibleArmyGuid"]=0;
        });
        string Run(J[]? readings=null,J? row=null,ApproachLeg? leg=null,
            J? second=null,J? revision=null,bool omitLeg=false,bool repeatLeg=false,bool repeatTicket=false)
        {
            var t=new Trial(new TransitControl([],[]),"game","load");
            t.marches.Add(q);
            if(repeatTicket)t.marches.Add(q);
            if(!omitLeg)t.approachLegs.Add(leg??move);
            if(repeatLeg)t.approachLegs.Add(move);
            t.revisions[(48,16)]=[row??native];
            if(revision!=null)t.revisions[(48,16)].Add(revision.Value);
            if(second!=null)t.revisions[(48,19)]=[second.Value];
            foreach(var v in readings??[normal])t.NoteEngagements(v,48,1,v.P("Meta").I("SandboxFrame"));
            t.EngagementLinks();
            var output=JsonSerializer.SerializeToElement(t.engagementHistory[0]);
            bool exact=output.B("SameReceipt");
            if(t.checks.Any(k=>k.Stage!="LaterEngagement") || t.directTargets.Count!=0 ||
               output.GetRawText().Contains(q.Receipt,StringComparison.Ordinal) ||
               output.GetRawText().Contains(alternative.ToString(),StringComparison.Ordinal))return "UnexpectedSideEffect";
            if(!repeatTicket && (!exact || t.checks.Count!=2 ||
               t.checks[0] is not {Key:"Receipt",Status:"Match"} ||
               t.checks[1] is not {Key:"BattlePanel",Status:"NoBoundPanel"}))return "ReceiptChanged";
            return output.S("FirstVisibleDefender");
        }
        Case(Run()==yes,"samePlayerAndNativeAttacker");
        Case(Run([changed])==other,"samePeerOtherVisibleMainOldReceiptStillMatches");
        Case(Run([Edit(changed,n=>Fight(n)["Reinforcements"]!.AsArray().Add(Support()))])==other,
            "selectedReinforcementIsNotMain");
        Case(Run([masked])==unknown,"hiddenNotReconstructedFromReceipt");
        Case(Run([normal,normal])==yes,"repeatedIndex");
        Case(Run([normal,changed])==unknown,"mixedSameFrame");
        Case(Run([normal,Edit(normal,n=>Fight(n)["OwnEngagementReceipt"]="c123456789abcdef0123456789abcdef")])==unknown,
            "sameBattleTwoReceipts");
        Case(Run([masked,normal])==unknown && Run([normal,masked])==unknown,"noSameFrameRepair");
        var again=Edit(normal,n=>{
            n["Meta"]!["SeatObservationSequence"]=8;n["Meta"]!["CapturedAtUtc"]="2031-01-01T00:00:26Z";
        });
        Case(Run([normal,again])==yes && Run([again,normal])==yes,"twoObservationsOneWitness");
        Case(Run([normal,Edit(again,n=>n["Meta"]!["SeatObservationSequence"]=7)])==unknown,"reusedObservation");
        var later=Edit(again,n=>{
            n["Meta"]!["SandboxFrame"]=19;n["Meta"]!["CapturedAtUtc"]="2031-01-01T00:00:35Z";
        });
        var laterRow=Edit(native,n=>{
            n["Frame"]=19;Native(n)["Frame"]=20;
            n["BeganUtc"]="2031-01-01T00:00:32Z";n["Utc"]="2031-01-01T00:00:33Z";
        });
        Case(Run([later],second:laterRow)==yes,"independentLaterFixture");
        Case(Run([masked,later],second:laterRow)==unknown && Run([later,masked],second:laterRow)==unknown,
            "noLaterFrameRepair");
        Case(Run([normal,later],second:laterRow)==yes,"firstObservationOnly");
        Case(Run([normal,Edit(later,n=>Fight(n)["DefenderMainArmyGuid"]=alternative)],second:laterRow)==unknown,
            "conflictingVisibleDefenders");
        Case(Run(omitLeg:true)==unknown && Run(repeatLeg:true)==unknown,"uniqueBoundMove");
        Case(Run(repeatTicket:true)==unknown,"duplicateReceipt");
        Case(Run(leg:move with{Pair=move.Pair with{Contact="53"}})==unknown,"wrongSelectedArmy");
        Case(Run(leg:move with{Scope=move.Scope with{Seat=0}})==unknown,"otherIssuer");
        Case(Run(leg:move with{Scope=move.Scope with{Load="second"}})==unknown,"differentLoad");
        Case(Run(leg:move with{Round=2})==unknown,"differentOrder");
        Case(Run(leg:move with{End=move.End with{Observation=7}})==unknown,"noForwardObservation");
        Case(Run(leg:move with{End=move.End with{Captured=Stamp(native,"BeganUtc")!.Value}})==unknown,"notSeparated");
        Case(Run(leg:move with{Start=move.Start with{Members=["63","62"]}})==unknown,"priorReplacement");
        void Reject(string tag,Action<JsonNode> mutate)=>Case(Run([Edit(normal,mutate)])==unknown,tag);
        void OffClock(string tag,Action<JsonNode> mutate)=>Case(Run(row:Edit(native,mutate))==unknown,tag);
        Reject("mixedRoster",n=>Rival(n)["ArmyGuid"]=alternative);
        Reject("otherPeer",n=>Rival(n)["OwnerEmpireIndex"]=3);
        Reject("masked",n=>Rival(n)["IsInvisible"]=true);
        Reject("duplicateContact",n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(Rival(n).DeepClone()));
        Reject("wrongFlag",n=>Cell(n)["VisibleArmyGuid"]=alternative);
        Reject("fog",n=>Cell(n)["VisibilityState"]="ExploredFogged");
        Reject("siege",n=>Fight(n)["BattleType"]="Siege");
        Reject("unknownBattle",n=>Fight(n)["BattleType"]=null);
        Reject("ambush",n=>Fight(n)["IsAmbush"]=true);
        Reject("mixedMainAndCandidate",n=>Fight(n)["Reinforcements"]!.AsArray().Add(Support()));
        Reject("differentDefender",n=>Fight(n)["Report"]!["Defender"]!["ArmyGuid"]=alternative);
        Reject("wrongGroup",n=>Fight(n)["Report"]!["Defender"]!["Role"]="Attacker");
        Reject("wrongContactTile",n=>Fight(n)["Report"]!["DefenderTileIndex"]=32);
        Reject("wrongActorTile",n=>Fight(n)["Report"]!["AttackerTileIndex"]=32);
        Reject("differentViewer",n=>n["Meta"]!["EmpireIndex"]=2);
        Reject("missingSection",n=>n["UnavailableSections"]!.AsArray().Add("Map"));
        Reject("actorNotLocked",n=>Actor(n)["IsLocked"]=false);
        Reject("playerMemberChanged",n=>Actor(n)["Units"]![0]!["UnitGuid"]=60);
        OffClock("nativeActorSeat",n=>Native(n)["Seat"]=2);
        OffClock("nativeActorRole",n=>Native(n)["Battles"]![0]!["Role"]="Defender");
        OffClock("nativeActorRoster",n=>Native(n)["Armies"]![0]!["Units"]![1]=60);
        OffClock("nativeBattle",n=>Native(n)["Battles"]![0]!["Id"]=100);
        OffClock("nativeTargetMask",n=>Seat(n)["VisibleMask"]=Convert.ToBase64String(new byte[8]));
        OffClock("nativeActorMask",n=>Seat(n)["ExploredMask"]=null);
        OffClock("nativeInactive",n=>Seat(n)["IsAlive"]=false);
        OffClock("differentTurn",n=>n["Turn"]=49);
        OffClock("sameFrameTooLate",n=>n["Utc"]="2031-01-01T00:00:26Z");
        OffClock("nativePreviousLoad",n=>n["Load"]="old");
        var overlap=Edit(native,n=>{
            n["Revision"]=1;n["BeganUtc"]="2031-01-01T00:00:24Z";n["Utc"]="2031-01-01T00:00:26Z";
        });
        Case(Run(revision:overlap)==unknown,"ambiguousRevision");
    }
}
