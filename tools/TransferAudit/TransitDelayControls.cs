using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TransitDelayControls(Action<bool,string> check,ActionWitness w,J order,J ticket,Check[] facts,
        DeliveryLink link,TransitEcho echo,SimulationWitness a,SimulationWitness b,Outcome observed)
    {
        void Verify(bool ok,string id)=>check(ok,"AsyncTransit_"+id);
        string Utc(int ms)=>DateTimeOffset.UnixEpoch.AddMilliseconds(ms).ToString("O");
        JsonNode Military(JsonNode n)=>n["Military"]!;
        JsonNode Army(JsonNode n)=>Military(n)["OwnArmies"]![0]!;
        JsonNode Hex(JsonNode n,int i)=>n["Map"]!["ExploredHexTiles"]![i]!;
        JsonNode Meta(JsonNode n)=>n["Meta"]!;
        JsonNode Raw(JsonNode n)=>n["Seats"]![0]!["Simulation"]!;
        JsonNode Routes(JsonNode n)=>Raw(n)["Travel"]!;
        JsonNode Route(JsonNode n)=>Routes(n)[0]!;
        JsonNode End(JsonNode n)=>Raw(n)["Armies"]![0]!;
        J View(J old,bool last)=>QEdit(old,n=>{
            n["Economy"]=new JsonObject{{"FixedPointScale",1000}};
            Army(n)["IsLocked"]=false;Army(n)["IsRetreating"]=false;Army(n)["State"]="Idle";
            Military(n)["VisibleForeignArmies"]=new JsonArray();
            Military(n)["OwnSquadrons"]=new JsonArray();
            Hex(n,0)["VisibleArmyGuid"]=last?0:44;Hex(n,1)["VisibleArmyGuid"]=0;Hex(n,2)["VisibleArmyGuid"]=0;
            if(last){
                Army(n)["TileIndex"]=12;Army(n)["Column"]=2;
                Army(n)["Units"]![0]!["MovementRatio"]=0;Army(n)["Units"]![0]!["MovementRatioExact"]=0;
            }
        });
        var view=w with{Before=View(w.Before,false),After=View(w.After,true)};
        var left=a with{Snapshot=QEdit(a.Snapshot,n=>n["Seats"]![0]!["IsAlive"]=true)};
        var late=QEdit(b.Snapshot,n=>{
            n["Seats"]![0]!["IsAlive"]=true;
            n["BeganUtc"]=Utc(24990);n["Utc"]=Utc(25004);
            Route(n)["Column"]=2;Route(n)["Units"]![0]!["Movement"]=0;
            End(n)["Column"]=2;
        });
        var proof=new TargetAssessment("Unavailable","NoScopedSimulationPair",Digest("a"),Digest("b"));
        Check Gate(string item,string value)=>new("GameEffect",8,1,4,25,"move_army."+item,value,"1","1");
        Check[] gates=[..facts,Gate("Intent","Match"),Gate("Position","InTransit")];
        const string lead="Army `44` now at `(2,1)` in Terr#3 (MP=0, MultiTurnGoTo=`(8,1)`). Destination (8,1) remains active. Arrival is unconfirmed.";
        const string points="Observed army 44 positions in T8 (sampled, steps between frames may be missing) F20 (1,1) -> F25 (2,1).";
        string summary=ReadMovePair(view)!.Text;
        var o=observed with{NativePaired=false,After=observed.After! with{Clock="SamplingOverlap",Missing=7}};
        J Probe(string? suffix=null,bool structured=false,Action<JsonNode>? changeInput=null,Action<JsonNode>? changeOutput=null,
             Action<JsonNode>? changeSample=null,Action<JsonNode>? changeDelivery=null,Action<Trial>? adjust=null,
             Outcome? verdict=null,TransitEcho? received=null,Check[]? verify=null,bool delayed=false,string? otherLead=null){
            var pre=changeInput==null?view.Before:QEdit(view.Before,changeInput);
            var post=changeOutput==null?view.After:QEdit(view.After,changeOutput);
            string text=(otherLead??lead)+(structured?"\n"+points:"")+"\n"+summary+(suffix??TransitMapNote);
            string body="SUCCESS: "+text;
            var action=view with{Before=pre,After=post,Primary=QEdit(order,n=>n["VerificationMessage"]=text),Body=body};
            var tool=QEdit(ticket,n=>{
                var d=n["Delivery"]!;
                d["BodyChars"]=body.Length;d["BodySha256"]=Digest(body);
                if(structured)d["March"]=JsonSerializer.SerializeToNode(new{Viewer=1,Turn=8,Army=44,Width=10,Height=6,
                    Target=18,Horizon=2,Scope=Digest(Digest("g")+Digest("l")),Selection=Digest(w.Args.GetRawText()),Order=Digest("m"),Roster=Digest("45"),
                    Positions=new[]{new{Frame=20,Observation=20,CapturedAtUtc=Utc(20000),Tile=11},new{Frame=25,Observation=25,CapturedAtUtc=Utc(25000),Tile=12}}});
                changeDelivery?.Invoke(d);
            });
            var shot=QEdit(late,n=>{
                if(delayed)n["BeganUtc"]=Utc(25001);
                changeSample?.Invoke(n);
            });
            var trial=new Trial(new TransitControl([order],[tool]));
            trial.directByView[proof.Pre!]=left;
            trial.revisions[(8,20)]=[left.Snapshot];trial.revisions[(8,25)]=[shot];
            trial.attemptLinks[order]=[link];trial.transitEchoes[tool]=received??echo;
            trial.transitProviders.UnionWith([41,46]);
            trial.checks.AddRange(verify??gates);
            if(structured)trial.checks.Add(new("FeedbackFacts",8,1,4,25,"move_army.PositionReadings","Match","1","1"));
            adjust?.Invoke(trial);
            var outcome=verdict??(delayed?o with{After=o.After! with{Clock="AfterCapture"}}:o);
            trial.RecordTransit(action,order,tool,proof,0);trial.directTargets.Add((outcome,proof));
            if(ConfirmedTarget((outcome,proof)) || trial.Specific(outcome) || trial.directByView.ContainsKey(proof.Post!) && adjust==null)
                throw new InvalidDataException("FollowupCase:AsyncTransit_FalseCredit");
            return QJson(trial.TransitSummary(default)).List("Rows").Single();
        }

        bool Own(J r)=>r.P("OwnOutsideClock").Known();
        var good=Probe();var fact=good.P("OwnOutsideClock");
        Verify(Own(good) && fact.S("Army")=="44" && fact.I("From")==11 && fact.I("To")==12 && fact.I("Target")==18 &&
            fact.S("EndClock")=="SamplingOverlap" && fact.P("BeganMs").D()==-10 && fact.P("CompletedMs").D()==4 &&
            fact.B("MapCautionInReceipt") && !fact.B("DirectCredit"),"Overlap");
        Verify(good.B("ExplicitUnarrivedReceipt") && !good.B("ActiveUnarrived") && !good.P("Leg").Known() &&
            !good.B("ConfirmedNewOrChangedWithNextReceipt") && !good.P("LaterObservation").Known(),"NoTerminalCredit");
        var previous=Probe("");var previousMarch=Probe("",true);
        Verify(Own(previous) && !previous.P("OwnOutsideClock").B("MapCautionInReceipt") && Own(previousMarch),"LegacyExact");
        Verify(Own(Probe(structured:true)) && Own(Probe(structured:true,delayed:true)) &&
            Probe(delayed:true).P("OwnOutsideClock").S("EndClock")=="AfterCapture","Structured");
        Verify(Own(Probe(verdict:o with{Issues=1,After=o.After! with{ProjectionDifferences=1}})),"UnrelatedProjectionStillUnclean");
        void Out(Action<JsonNode> mutate,string name)=>Verify(!Own(Probe(changeOutput:mutate)),name);
        void In(Action<JsonNode> mutate,string name)=>Verify(!Own(Probe(changeInput:mutate)),name);
        void RawEdit(Action<JsonNode> mutate,string name)=>Verify(!Own(Probe(changeSample:mutate)),name);
        void Delivery(Action<JsonNode> mutate,string name)=>Verify(!Own(Probe(structured:true,changeDelivery:mutate)),name);
        void TrialEdit(Action<Trial> change,string name)=>Verify(!Own(Probe(adjust:change)),name);
        Out(n=>Army(n)["ArmyGuid"]=50,"ForeignArmy");
        Out(n=>Army(n)["Units"]![0]!["UnitGuid"]=50,"ForeignMember");
        Out(n=>Army(n)["State"]="Ransacking","DifferentOrder");
        Out(n=>Army(n)["IsRetreating"]=true,"Retreat");
        Out(n=>Army(n)["IsLocked"]=true,"Locked");
        Out(n=>Army(n)["IsAutoExplore"]=true,"Auto");
        Out(n=>Army(n)["OwnCondition"]!["OwnRosterVerified"]=false,"Unverified");
        Out(n=>Army(n)["OwnCondition"]!["CanFurtherGoToAction"]=true,"CanContinue");
        Out(n=>Army(n)["OwnCondition"]!["HasGoToAction"]=false,"Inactive");
        Out(n=>Army(n)["GoToDestinationTileIndex"]=19,"ChangedGoal");
        Out(n=>Army(n)["GoToDestinationTileIndex"]=12,"AtGoal");
        Out(n=>Meta(n)["SandboxFrame"]=24,"OtherFrame");
        Out(n=>Meta(n)["SeatObservationSequence"]=26,"OtherObservation");
        Out(n=>Meta(n)["LoadId"]="k","OtherLoad");
        Out(n=>Meta(n)["WorldSeed"]=567,"Seed");
        Out(n=>Meta(n)["EmpireIndex"]=2,"OtherSeat");
        Out(n=>Military(n)["OwnArmies"]!.AsArray().Add(Army(n).DeepClone()),"DuplicateArmy");
        Out(n=>Military(n)["OwnSquadrons"]!.AsArray().Add(new JsonObject{{"Units",Army(n)["Units"]!.DeepClone()}}),"DuplicateRoster");
        Out(n=>Military(n)["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{{"ArmyGuid",47},{"TileIndex",12}}),"ForeignStack");
        Out(n=>Hex(n,1)["VisibilityState"]="ExploredFogged","Fog");
        Out(n=>Hex(n,1)["VisibleArmyGuid"]=44,"Present");
        Out(n=>Hex(n,1)["VisibleArmyGuid"]=55,"Conflict");
        Out(n=>Hex(n,1)["VisibleArmyGuid"]="0","StringZero");
        Out(n=>Hex(n,1).AsObject().Remove("VisibleArmyGuid"),"Missing");
        Out(n=>Hex(n,0)["VisibleArmyGuid"]=44,"OldCellStillFlagged");
        In(n=>Hex(n,0)["VisibleArmyGuid"]=0,"NoInitialMarker");
        In(n=>Army(n)["OwnCondition"]!.AsObject().Remove("CanFurtherGoToAction"),"MissingContinuation");
        RawEdit(n=>n["Revision"]=1,"WrongRevision");
        RawEdit(n=>n["Frame"]=26,"OtherNativeFrame");
        RawEdit(n=>n["Game"]="P","WrongGame");
        RawEdit(n=>n["Load"]="M","WrongLoad");
        RawEdit(n=>n["One"]=100,"WrongScale");
        RawEdit(n=>n["TravelReadback"]=0,"MissingTravel");
        RawEdit(n=>n["Utc"]=Utc(24999),"AlreadyAsOf");
        RawEdit(n=>n["BeganUtc"]=Utc(0),"OverlapInput");
        RawEdit(n=>n["Utc"]=Utc(25101),"TooLate");
        RawEdit(n=>n["BeganUtc"]=Utc(25006),"Reversed");
        RawEdit(n=>Raw(n)["Frame"]=25,"NotPublished");
        RawEdit(n=>Raw(n)["Seat"]=2,"OtherPeer");
        RawEdit(n=>Route(n)["Active"]=false,"Stopped");
        RawEdit(n=>Route(n)["Destination"]=null,"NoDestination");
        RawEdit(n=>Route(n)["Units"]![0]!["Movement"]=5,"OtherMp");
        RawEdit(n=>End(n)["Units"]![0]=65,"OtherRoster");
        RawEdit(n=>End(n)["Row"]=2,"OtherRow");
        RawEdit(n=>Routes(n).AsArray().Add(Route(n).DeepClone()),"TwoLegs");
        Delivery(n=>n["ReturnedFrame"]=26,"ReturnFrame");
        Delivery(n=>n["InputObservation"]=21,"OldObservation");
        Delivery(n=>n["March"]!["Positions"]![1]!["Observation"]=26,"LatestObservation");
        Delivery(n=>n["March"]!["Positions"]![1]!["CapturedAtUtc"]=Utc(24999),"LatestCapture");
        Delivery(n=>n["March"]!["Positions"]![1]!["Tile"]=13,"LatestPosition");
        Delivery(n=>n["March"]!["Target"]=14,"LatestTarget");
        Delivery(n=>n["March"]!["MarkerPendingAt"]=new JsonObject(),"ArrivalOnlyField");
        TrialEdit(t=>t.revisions.Remove((8,20)),"PreAbsent");
        TrialEdit(t=>t.revisions[(8,25)].Add(late),"TwoPostRevisions");
        TrialEdit(t=>t.directByView.Remove(proof.Pre!),"MissingPrior");
        TrialEdit(t=>t.directByView[proof.Post!]=b,"DifferentRule");
        TrialEdit(t=>t.transitProviders.Remove(46),"MissingReceiver");
        Verify(!Own(Probe(received:echo with{Immediate=false})) && !Own(Probe(received:echo with{ReceiptSha=Digest("other")})),"DifferentReceipt");
        Verify(!Own(Probe(verify:gates[..^1])) && !Own(Probe(verify:[..gates,Gate("Position","InTransit")])),"PositionGate");
        Verify(!Own(Probe(verdict:o with{Returned="LastBatch",Receipt="LastBatch"})) &&
               !Own(Probe(verdict:o with{After=o.After! with{Clock="AsOf"}})),"Outcome");
        foreach(var changed in new[]{TransitMapNote+" additional",TransitMapNote+TransitMapNote,TransitMapNote.TrimEnd('.')," "+TransitMapNote})
            Verify(!Probe(changed).B("ExplicitUnarrivedReceipt"),"ExactText"+changed.Length);
        Verify(!Probe(otherLead:lead.Replace("(8,1)","(9,1)")).B("ExplicitUnarrivedReceipt"),"OriginalDestination");
    }
}
