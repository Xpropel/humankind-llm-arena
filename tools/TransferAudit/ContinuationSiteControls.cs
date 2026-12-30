using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ContinuationSiteControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void Case(bool ok,string name)=>check(ok,"continuation-site."+name);
        string Time(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        J Page(bool after)
        {
            int frame=after?14:10;
            int tile=after?12:11;
            var army=new{ArmyGuid=83,TileIndex=tile,Column=tile%8,Row=1,TerritoryIndex=4,OwnerEmpireIndex=1,
                GoToDestinationTileIndex=after?(int?)null:12,GoToDestinationTurn=after?(int?)null:0,UnitsTotalCount=1,
                Units=new[]{new{UnitGuid=84,MovementRatioExact=after?0:1,MovementRatio=after?0:1}},
                OwnCondition=new{HasGoToAction=!after,CanFurtherGoToAction=!after,OwnRosterVerified=true}};
            return Data(new{
                Meta=new{GameId="fixture",LoadId="capture",Turn=6,EmpireIndex=1,EmpireGuid=62,NumberOfMajorEmpires=4,
                    BridgeVersion="0.6.20",IsAlive=true,SandboxFrame=frame,WorldWidth=8,WorldHeight=6,WorldWrap=true,
                    CapturedAtUtc=Time(frame),SeatObservationSequence=after?31:28},
                UnavailableSections=Array.Empty<string>(),Military=new{OwnArmies=new[]{army}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                    new{TileIndex=12,Column=4,Row=1,TerritoryIndex=4,VisibilityState="LiveVisible"}},
                    ExploredTerritories=new[]{new{TerritoryIndex=4,OwnerEmpireIndex=-1,Claimed=false,SettlementGuid=0,
                        SettlementCenterTileIndex=-1,SettlementStatus="",IsOwnedByCity=false}}},
                Settlements=new[]{new{SettlementGuid=700,Column=4,Row=2,TileIndex=20,Status="City"}},
                LateWarTelemetry=new{Turn=6,ViewerEmpireIndex=1,SandboxFrame=frame,
                    OwnSettlementSurveillance=(after?new[]{700,900}:new[]{700}).Select(id=>new{SettlementGuid=id})}});
        }
        var p=Data(new{armyIds="83",origins="11"});
        var args=Data(new{op="continue_routes",armyIds="83"});
        var row=Data(new{Turn=6,EmpireIndex=1,SubPhaseIndex=1,Round=3,ActionId="move",ToolCallId="move",ReceiptId="record",
            ActionType="further_actions",OrderType="OrderFurtherActions",Parameters=p,Succeeded=true,IsTimeout=false,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,EngineFailureFlags=Array.Empty<string>(),
            FailureCode="",Outcome="Applied",OutcomeKind=1});
        var w=new ActionWitness(6,1,1,3,14,"further_actions","OrderFurtherActions",p,args,Page(false),Page(true),"","LastBatch")
            {Primary=row};
        var panel=new{UnavailableSections=Array.Empty<string>()};
        var tool=Data(new{ProviderCallSequence=21,ToolName="army_upkeep",Turn=6,EmpireIndex=1,Round=3,
            ArgumentsJson=args.GetRawText(),ToolCallId="move",ReceiptId="record",OrderRows=1,VerifiedActions=1,
            Succeeded=true,PendingVerification=false,Delivery=new{Schema=1,InputFrame=10,ReturnedFrame=14,
                InputObservation=28,ReturnedObservation=31,InputCapturedAtUtc=Time(10),ReturnedCapturedAtUtc=Time(14)},
            Observation=new{Turn=6,EmpireIndex=1,GameId="fixture",LoadId="capture",ActionIds=new[]{"move"},
                InputFrame=10,ReturnedFrame=14,Input=panel,Returned=panel}});
        var pre=Digest(w.Before.GetRawText());var post=Digest(w.After.GetRawText());
        var without=new TargetAssessment("Unavailable","NoScopedSimulationPair",pre,post);
        J Snapshot(bool after)
        {
            int frame=after?14:10;
            var city=new{Id=700,Column=4,Row=2,Status="City"};
            // The extra ID deliberately occurs elsewhere. No target binding follows from an ID set.
            var extra=new{Id=900,Column=5,Row=1,Status="Camp"};
            return Data(new{Version=1,DetailSchema=3,Revision=0,Turn=6,Frame=frame,Game="fixture",Load="capture",
                One=1000,Tiles=48,BeganUtc=Time(frame-2),Utc=Time(frame-1),EconomicReadback=1,Seats=new[]{
                new{Seat=1,IsAlive=true,OwnSites=new[]{new{Id=700,Column=4,Row=2,TileIndex=20,Status="City"}},
                    Simulation=new{Seat=1,Frame=frame+1,EconomicReadback=1,Settlements=after?new[]{city,extra}:new[]{city}}}}});
        }
        Trial Capture(ActionWitness? witness=null,J? audit=null,J? invocation=null,TargetAssessment? outcome=null,
            bool repeat=false,bool anotherOrder=false,bool native=false,Action<JsonNode>? change=null,bool late=false)
        {
            var x=witness??w;var order=audit??row;var item=invocation??tool;
            var tr=new Trial(new SiteFixture(anotherOrder?new[]{order,order}:new[]{order}));
            var proof=outcome??without;
            if(native){
                var left=Snapshot(false);var right=Snapshot(true);
                if(change!=null)right=edit(right,change);
                var before=left.P("Seats")[0].P("Simulation");var after=right.P("Seats")[0].P("Simulation");
                tr.revisions[(6,10)]=[left];tr.revisions[(6,14)]=[right];
                tr.RegisterDirect(left,before,x.Before.P("Meta"),pre,6,1,10,1000,"AsOf");
                if(!late)tr.RegisterDirect(right,after,x.After.P("Meta"),post,6,1,14,1000,"AsOf");
                proof=outcome??new TargetAssessment("Match","OwnRouteContinuationAndMovement",pre,post,
                    Digest(before.GetRawText()),Digest(after.GetRawText()));
            }
            tr.RememberAttempt(order,item,1,0,1,"","LastBatch");
            tr.NoteSitePlayerStep(order,item,x,proof);
            if(repeat)tr.RememberAttempt(order,item,1,0,1,"","LastBatch");
            return tr;
        }
        J Report(Trial tr)=>Data(tr.ContinuationSiteReport());
        J Gap(Trial tr)=>Report(tr).List("Rows").SingleOrDefault();
        bool Absent(Trial tr)=>Report(tr).I("Count")==0;
        var standalone=Capture();
        var report=Report(standalone);var note=Gap(standalone);
        Case(report.B("DiagnosticOnly") && report.P("DirectCredit").ValueKind==JsonValueKind.False &&
            report.P("FeedbackCredit").ValueKind==JsonValueKind.False && report.I("HistoricalChanges")==0 &&
            standalone.checks.Count==0 && standalone.directTargets.Count==0 && standalone.sitePlayerSteps.Count==0,
            "no-credit");
        Case(report.I("Count")==1 && note.I("InputObservation")==28 && note.I("ReturnedObservation")==31 &&
            note.I("RosterCount")==1 && note.I("SurveillanceBefore")==1 && note.I("SurveillanceAfter")==2 &&
            note.S("ReferenceSimulation")=="NoAsOfPair" && note.S("ReferenceProjection")=="NoAsOfPair","page-only");
        Case(!new[]{"900","700","fixture","record","TileIndex","SettlementGuid","ArmyGuid","SettlementStatus"}
            .Any(s=>report.GetRawText().Contains(s,StringComparison.Ordinal)),"no-private-values-or-location");
        Case(Absent(Capture(repeat:true)) && Absent(Capture(anotherOrder:true)),"duplicate-receipt");
        Case(Absent(Capture(outcome:without with{State="Unbound"})) &&
            Absent(Capture(outcome:without with{Post=pre})),"unbound-pair");
        Case(Absent(Capture(w with{Primary=edit(row,n=>n["OutcomeKind"]=2)})) &&
            Absent(Capture(w with{Primary=edit(row,n=>n["PostOrderResponse"]="Invalid")})),"unverified-order");
        JsonNode Army(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
        JsonNode Contact(JsonNode n)=>n["LateWarTelemetry"]!["OwnSettlementSurveillance"]!;
        JsonNode Territory(JsonNode n)=>n["Map"]!["ExploredTerritories"]![0]!;
        JsonNode Cell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
        foreach(var (name,mutate) in new (string,Action<JsonNode>)[]{
            ("seat",n=>n["Meta"]!["EmpireIndex"]=0),("load",n=>n["Meta"]!["LoadId"]="other"),
            ("turn",n=>n["Meta"]!["Turn"]=7),("empire",n=>n["Meta"]!["EmpireGuid"]=63),
            ("sibling",n=>n["Meta"]!["SeatObservationSequence"]=32),
            ("clock",n=>n["Meta"]!["CapturedAtUtc"]=Time(15)),("missing-section",n=>n["UnavailableSections"]!.AsArray().Add("partial")),
            ("telemetry-seat",n=>n["LateWarTelemetry"]!["ViewerEmpireIndex"]=2),
            ("telemetry-frame",n=>n["LateWarTelemetry"]!["SandboxFrame"]=13),
            ("telemetry-turn",n=>n["LateWarTelemetry"]!["Turn"]=5),
            ("no-array",n=>n["LateWarTelemetry"]!.AsObject().Remove("OwnSettlementSurveillance")),
            ("duplicate",n=>Contact(n).AsArray().Add(Contact(n)[1]!.DeepClone())),
            ("other-extra",n=>Contact(n).AsArray().Add(new JsonObject{["SettlementGuid"]=901})),
            ("no-delta",n=>Contact(n).AsArray().RemoveAt(1)),("lost-member",n=>Contact(n)[0]!["SettlementGuid"]=701),
            ("missing-id",n=>Contact(n)[1]!["SettlementGuid"]=null),("text-id",n=>Contact(n)[1]!["SettlementGuid"]="900"),
            ("listed",n=>n["Settlements"]![0]!["SettlementGuid"]=900),
            ("site-at-goal",n=>{n["Settlements"]![0]!["TileIndex"]=12;n["Settlements"]![0]!["Row"]=1;}),
            ("already-claimed",n=>Territory(n)["Claimed"]=true),("unknown-owner",n=>Territory(n)["OwnerEmpireIndex"]=null),
            ("no-center-field",n=>Territory(n).AsObject().Remove("SettlementCenterTileIndex")),
            ("nonzero-site",n=>Territory(n)["SettlementGuid"]=900),("other-region",n=>Cell(n)["TerritoryIndex"]=5),
            ("duplicate-cell",n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(Cell(n).DeepClone())),
            ("fog",n=>Cell(n)["VisibilityState"]="ExploredFogged"),("bad-x",n=>Cell(n)["Column"]=7),
            ("substitute",n=>Army(n)["Units"]![0]!["UnitGuid"]=90),
            ("stale-estimate",n=>Army(n)["GoToDestinationTurn"]=0),
            ("still-active",n=>Army(n)["OwnCondition"]!["HasGoToAction"]=true),
            ("stopped-short",n=>{Army(n)["TileIndex"]=13;Army(n)["Column"]=5;})})
            Case(Absent(Capture(w with{After=edit(w.After,mutate)})),name);
        Case(Absent(Capture(w with{Before=edit(w.Before,n=>Contact(n).AsArray().Clear())})) &&
            Absent(Capture(w with{Before=edit(w.Before,n=>Cell(n)["VisibilityState"]="Detected")})),"unbound-pre");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("receipt",n=>n["ReceiptId"]="other"),("ambiguous",n=>n["OrderRows"]=2),
            ("tool-pending",n=>n["PendingVerification"]=true),("command",n=>n["ArgumentsJson"]="{}"),
            ("tool-time",n=>n["Delivery"]!["ReturnedObservation"]=32),("excerpt",n=>n["Observation"]!["ActionIds"]![0]="other")})
            Case(Absent(Capture(invocation:edit(tool,change))),key);

        var paired=Gap(Capture(native:true));
        Case(paired.S("ReferenceSimulation")=="PairMatchesSurveillance" &&
            paired.S("ReferenceProjection")=="PairMatchesPlayerRoster","different-native-channels");
        Case(Gap(Capture(native:true,late:true)).S("ReferenceSimulation")=="NoAsOfPair","no-post-witness");
        JsonNode Sim(JsonNode n)=>n["Seats"]![0]!["Simulation"]!;
        // RegisterDirect must not admit a sample on the projection clock as a simulation witness.
        Case(Gap(Capture(native:true,change:n=>Sim(n)["Frame"]=14))
            .S("ReferenceSimulation")=="NoAsOfPair","sim-frame");
        foreach(var (label,mutate) in new (string,Action<JsonNode>)[]{
            ("wrong-scope",n=>n["Load"]="other"),("revision",n=>n["Revision"]=1),
            ("late",n=>n["Utc"]=Time(15)),("overlap",n=>n["BeganUtc"]=Time(10)),
            ("source-seat",n=>n["Seats"]![0]!["Seat"]=0),
            ("mixed-version",n=>n["EconomicReadback"]=0),("sim-owner",n=>Sim(n)["Settlements"]![1]!["EmpireIndex"]=2),
            ("duplicate-site",n=>Sim(n)["Settlements"]![1]!["Id"]=700)})
            Case(Gap(Capture(native:true,change:mutate)).S("ReferenceSimulation")=="Unverified","native-"+label);
        Case(Gap(Capture(native:true,change:n=>Sim(n)["Settlements"]![1]!["Id"]=901))
            .S("ReferenceSimulation")=="DifferentSets","native-other");
        Case(Gap(Capture(native:true,change:n=>n["Seats"]![0]!["OwnSites"]=null))
            .S("ReferenceProjection")=="Unverified","missing-projection");
    }
}
