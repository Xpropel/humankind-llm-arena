using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record StampedFixture;
    Trial(StampedFixture _){
        path=output=id="";game="A";load="B";m=default;calls=tools=orders=views=[];live=preparation=false;
    }

    // Synthetic fixtures exercise ProjectRows and the final hashed-view grouping.
    static void StampedHeadControls(Action<bool,string> check)
    {
        JsonNode City(JsonNode n)=>n["Settlements"]![0]!;
        JsonNode Row(JsonNode n)=>City(n)["ConstructionQueue"]![0]!;
        JsonNode Ui(JsonNode n)=>Row(n)["Presentation"]!;
        JsonNode Pools(JsonNode n)=>n["WondersAndProjects"]!["EmpireWideConstructions"]!;
        JsonNode Agent(JsonNode n)=>n["Seats"]![0]!;
        JsonNode Sim(JsonNode n)=>Agent(n)["Simulation"]!;
        JsonNode Projection(JsonNode n)=>Agent(n)["OwnSites"]![0]!;
        JsonNode Queue(JsonNode n)=>City(Sim(n))["Construction"]!;
        JsonNode Item(JsonNode n)=>Queue(n)["Items"]![0]!;
        JsonNode Offer(JsonNode n)=>Projection(n)["Constructions"]![0]!;
        JsonNode Observed(JsonNode n)=>Sim(n)["Projects"]![0]!["Observed"]!;
        var sample=QEdit(QSample(),n=>{
            n["Tiles"]=144;foreach(string f in new[]{"EconomicReadback","BilateralReadback","CommandReadback","TravelReadback","ProjectReadback"})n[f]=1;
            Agent(n)["IsAlive"]=true;Item(n)["Placed"]=false;Sim(n)["EconomicReadback"]=1;
            City(Sim(n))["Status"]="City";Projection(n)["Status"]="City";
        });
        var v=QEdit(QView(),n=>{
            City(n)["Status"]="City";City(n)["CurrentProductionInvested"]=19;Ui(n)["ConstructionQueueFrame"]=98;
            City(n)["AvailableConstructions"]=new JsonArray(new JsonObject{{"DefinitionName","Contribute"},{"ProductionCostExact",1000}});
        });
        J Index(J snap,J view,string clock="AsOf",bool first=true,Action<Trial>? edit=null){
            var t=new Trial(new StampedFixture());t.revisions[(11,100)]=[snap];
            var owner=snap.List("Seats").First();string hash=Digest(view.GetRawText());
            t.RegisterDirect(snap,owner.P("Simulation"),view.P("Meta"),hash,11,1,100,1000,"AsOf");
            t.ProjectRows(snap,owner,view,11,1,100,1000,clock,hash,first);
            edit?.Invoke(t);
            return QJson(t.ProjectViewIndex());
        }
        J Stamp(J index)=>index.List("Rows").FirstOrDefault().P("HeadAmountsAtQueueStamp");
        void Verify(bool ok,string id)=>check(ok,"HeadStamp_"+id);
        var state=Index(sample,v);var read=Stamp(state);
        Verify(state.B("DiagnosticOnly") && read.S("ConstructionId")=="31" &&
            read.I("QueueUpdated")==98 && read.S("LocalParticipation")=="0" &&
            read.S("CurrentProductionInvested")=="19" && read.S("NativeProjectTotal")=="19","DistinctReadings");
        Verify(Stamp(Index(sample,v,first:false)).GetRawText()==read.GetRawText(),"RepeatedViewIndependentlyBound");
        Verify(Stamp(Index(sample,QEdit(v,n=>City(n).AsObject().Remove("AvailableConstructions")))).Known(),"NoMenu");
        Verify(Stamp(Index(sample,QEdit(v,n=>City(n)["AvailableConstructions"]!.AsArray().Add(
            new JsonObject{{"DefinitionName","Contribute"},{"ProductionInvestedExact",6}})))).Known(),"CatalogNeverSubstitutes");
        Verify(Stamp(Index(QEdit(sample,n=>Queue(n)["Updated"]=101),
            QEdit(v,n=>Ui(n)["ConstructionQueueFrame"]=101))).Known(),"PublishedFrameInclusive");
        Verify(Stamp(Index(QEdit(sample,n=>Queue(n)["Updated"]=0),
            QEdit(v,n=>Ui(n)["ConstructionQueueFrame"]=0))).Known(),"ExplicitZeroStamp");
        var paid=QEdit(sample,n=>{Offer(n)["Invested"]=2200;Item(n)["Invested"]=2200;});
        Verify(Stamp(Index(paid,QEdit(v,n=>Ui(n)["ProductionInvestedExact"]=2.2m))).S("LocalParticipation")=="2.2","NonzeroLocal");
        void Raw(Action<JsonNode> edit,string why)=>Verify(!Stamp(Index(QEdit(sample,edit),v)).Known(),why);
        void View(Action<JsonNode> edit,string why)=>Verify(!Stamp(Index(sample,QEdit(v,edit))).Known(),why);
        void Reject(J x,J y,string why)=>Verify(!Stamp(Index(x,y)).Known(),why);
        foreach(string basis in new[]{"SamplingOverlap","Ambiguous","AfterCapture","NoCaptureClock"})
            Verify(!Stamp(Index(sample,v,basis)).Known(),"Clock"+basis);
        Raw(n=>n["Utc"]="2030-02-02T00:00:05Z","LateRevision");
        Raw(n=>n["Revision"]=1,"WrongRevision");
        Raw(n=>n["Game"]="Other","OtherGame");
        Raw(n=>n["Load"]="Other","OtherLoad");
        Raw(n=>n["Turn"]=12,"OtherTurn");
        Raw(n=>n["Frame"]=99,"OtherFrame");
        Raw(n=>n["Tiles"]=150,"Dimensions");
        Raw(n=>n["Seats"]!.AsArray().Add(Agent(n).DeepClone()),"OtherSeatRow");
        Raw(n=>Sim(n)["Seat"]=2,"OtherSimViewer");
        Raw(n=>Sim(n)["EconomicReadback"]=0,"MissingEconomy");
        Raw(n=>Sim(n)["ProjectReadback"]=0,"MissingProject");
        Raw(n=>Sim(n)["Frame"]=100,"NotPublished");
        Raw(n=>Queue(n).AsObject().Remove("Updated"),"NoUpdate");
        Raw(n=>Queue(n)["Updated"]=97,"StaleUpdate");
        Raw(n=>Queue(n)["Count"]=2,"Count");
        Raw(n=>Queue(n)["Items"]!.AsArray().Add(Item(n).DeepClone()),"RepeatedNative");
        Raw(n=>Item(n)["Id"]=32,"OtherNative");
        Raw(n=>Item(n)["Shared"]=false,"OtherType");
        Raw(n=>Item(n)["Definition"]="Different","OtherConstruction");
        Raw(n=>Item(n)["Placed"]=true,"WrongSite");
        Raw(n=>Item(n)["Row"]=2,"SiteDrift");
        Raw(n=>Item(n)["Invested"]=1000,"OtherLocal");
        Raw(n=>Item(n)["Invested"]=int.MaxValue,"UnknownAmount");
        Raw(n=>Item(n)["Invested"]=-1000,"NegativeLocal");
        Raw(n=>Offer(n)["Invested"]=null,"NoLocalProjection");
        Raw(n=>Offer(n)["Id"]=555,"OtherProjection");
        Raw(n=>Projection(n)["Status"]="Camp","OtherSite");
        Raw(n=>Observed(n)["Seat"]=2,"ForeignOwner");
        Raw(n=>Observed(n)["VerifiedSlot"]=false,"SlotUnknown");
        Raw(n=>Observed(n)["Invested"]=0,"WrongPool");
        Raw(n=>Observed(n)["Cost"]=2000,"RejectedCost");
        Raw(n=>Sim(n)["Projects"]![0]!["Contributors"]![0]=22,"OtherContributor");
        Raw(n=>Sim(n)["Projects"]!.AsArray().Add(Sim(n)["Projects"]![0]!.DeepClone()),"DuplicateParent");
        View(n=>n["Meta"]!["WorldSeed"]=5,"HiddenView");
        View(n=>n["Meta"]!["EmpireIndex"]=2,"Viewer");
        View(n=>n["Meta"]!["SeatObservationSequence"]=0,"Observation");
        View(n=>n["UnavailableSections"]=new JsonArray("Settlements"),"MissingSection");
        View(n=>n["Economy"]!["FixedPointScale"]=100,"WrongScale");
        View(n=>City(n)["ObservedConstructionQueueLength"]=0,"Length");
        View(n=>City(n)["CurrentProductionInvested"]=0,"LocalAsTotal");
        View(n=>City(n).AsObject().Remove("CurrentProductionInvested"),"NoCurrentAmount");
        View(n=>Row(n)["QueueIndex"]=1,"Tail");
        View(n=>Row(n)["ConstructionId"]=32,"RowIdentity");
        View(n=>Row(n)["TargetTileIndex"]=1,"BadTile");
        View(n=>Row(n)["InvestedProductionExact"]=0,"OtherDisplay");
        View(n=>Row(n)["Presentation"]=null,"NoUi");
        View(n=>Ui(n).AsObject().Remove("ProductionInvestedExact"),"MissingUiLocal");
        View(n=>Ui(n)["ProductionInvestedExact"]=19,"PoolAsLocal");
        View(n=>Ui(n)["ConstructionQueueFrame"]=99,"UiStampMismatch");
        View(n=>Pools(n)[0]!["VisibleSiteOnly"]=true,"OnlyVisibleSite");
        View(n=>Pools(n)[0]!["Status"]="Finished","NotActive");
        View(n=>Pools(n)[0]!["IsAllocated"]=false,"NotAllocated");
        View(n=>Pools(n)[0]!["ParticipatingSettlementGuids"]=new JsonArray(21,21),"DuplicateCity");
        View(n=>Pools(n).AsArray().Add(Pools(n)[0]!.DeepClone()),"OtherActive");
        View(n=>{var p=Pools(n)[0]!.DeepClone();p["ParticipationDefinitionName"]="contribute";Pools(n).AsArray().Add(p);},"CaseCollision");
        foreach(int bad in new[]{-1,102,int.MaxValue})Reject(QEdit(sample,n=>Queue(n)["Updated"]=bad),
            QEdit(v,n=>Ui(n)["ConstructionQueueFrame"]=bad),"OutOfRange"+bad);
        var other=QEdit(sample,n=>{
            Queue(n)["Count"]=2;
            foreach(var z in new[]{Projection(n)["Constructions"]!,Queue(n)["Items"]!}){
                var next=z[0]!.DeepClone();next["Id"]=32;next["Definition"]="Barracks";next["Shared"]=false;
                z.AsArray().Add(next);
            }
        });
        var two=QEdit(v,n=>{
            City(n)["ObservedConstructionQueueLength"]=2;
            var next=Row(n).DeepClone();next["ConstructionId"]=32;next["DefinitionName"]="Barracks";next["Category"]="Infrastructure";next["QueueIndex"]=1;
            City(n)["ConstructionQueue"]!.AsArray().Add(next);
        });
        Verify(Stamp(Index(other,two)).Known(),"DifferentTail");
        Reject(other,QEdit(two,n=>City(n)["ConstructionQueue"]![1]!["Presentation"]!["ConstructionQueueFrame"]=99),"MixedQueueStamp");
        Reject(QEdit(other,n=>Queue(n)["Items"]![1]!["Id"]=31),two,"DuplicateTailId");
        Reject(QEdit(other,n=>Queue(n)["Items"]![1]!["Definition"]="Other"),two,"TailNameDrift");
        Reject(QEdit(other,n=>{Queue(n)["Items"]![1]!["Definition"]="Contribute";Projection(n)["Constructions"]![1]!["Definition"]="Contribute";}),
            QEdit(two,n=>City(n)["ConstructionQueue"]![1]!["DefinitionName"]="Contribute"),"SameTokenTwice");
        Verify(!Stamp(Index(sample,v,edit:t=>t.projectViewCells.Add(t.projectViewCells[0]))).Known(),"AmbiguousKey");
        Verify(!Stamp(Index(sample,v,edit:t=>{
            var old=t.projectViewCells[0];t.projectViewCells.Add(old with{View=old.View with{ViewSha256=Digest("view2")}});
        })).Known(),"SameObservationDifferentDigest");
        var unresolved=Index(sample,QEdit(v,n=>Ui(n)["ConstructionQueueFrame"]=99));
        Verify(unresolved.List("Rows").Single().S("Status")=="ProjectTotalsVerified" && !Stamp(unresolved).Known(),"OldComparisonRetained");
    }
}
