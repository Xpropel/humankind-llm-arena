using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Transient within a single verified call. Keep no message contents and never
    // submit a reconstructed witness, score, clock check or order to the audit.
    sealed record ArrivalLeg(int Slot,int Seq,int Index,string Army,int Goal,int Points,int PointMatches,
        string BeforeHash,string AfterHash,J Before,J After,string BeforeClock,string AfterClock,string ReceiptMarker);
    sealed record ArrivalBatch(int Call,int Received,J[] Group,List<ArrivalLeg> Legs);
    sealed record MoveWindowActor(int Slot,string Army,int Members,int[] Tiles,int Goal,int Points,int ClockedPoints,
        string[] Markers,int MpSpentMembers,string ReceiptMarker);
    sealed record MoveWindow(int Turn,int Seat,int Round,int Call,int Received,int FirstSeq,
        int[] Frames,long[] Observations,int[] Revisions,string MiddleClock,decimal BeginMs,decimal EndMs,
        MoveWindowActor First,MoveWindowActor Second);
    readonly List<MoveWindow> pairedArrivals=[];

    ArrivalBatch? ArrivalContext(J c,J receiver,J[] group,J request,string[] hashes,HashSet<string> menu,HashSet<string> repeated)
    {
        int t=c.I("Turn"),e=c.I("EmpireIndex"),r=c.I("Round"),a=c.I("CallSequence"),b=receiver.I("CallSequence");
        bool Bound(J call,int round)=>Valid(call) && call.I("Turn")==t && call.I("EmpireIndex")==e && call.I("Round")==round &&
            call.I("SubPhaseIndex")==1 && call.S("PhaseKind")=="Interactive" &&
            call.S("RequestSha256") is {Length:64} sha && sha.All(char.IsAsciiHexDigit);
        if(t<1 || e<0 || r<1 || a<1 || b<=a || !Bound(c,r) || !Bound(receiver,r+1) ||
           c.I("CallIndexWithinTurn")<1 || c.I("CallIndexWithinTurn")+1!=receiver.I("CallIndexWithinTurn") ||
           calls.Any(z=>z.I("EmpireIndex")==e && z.I("CallSequence")>a && z.I("CallSequence")<b) ||
           c.S("ServedModel")!=receiver.S("ServedModel") || !OneToOne(group,hashes) ||
           !ContiguousToolResults(request,group,2) || group.Any(u=>u.I("ProviderCallSequence")!=a ||
               repeated.Contains(u.S("ToolCallId")) || !Binds(u,t,e,r,hashes,menu)))return null;
        var echoes=request.List("messages").Where(m=>m.S("role")=="assistant").SelectMany(m=>m.List("tool_calls"))
            .Where(x=>group.Any(u=>u.S("ToolCallId")==x.S("id"))).ToArray();
        if(echoes.Length!=group.Length || group.Where((u,i)=>!TypedEcho(echoes[i],u) ||
           !hashes[i].Same(ToolDigest(u.S("ToolCallId"),u.S("ToolName"),u.S("ArgumentsJson")))).Any())return null;
        return new(a,b,group,[]);
    }

    void KeepArrival(ArrivalBatch batch,ActionWitness w,J tool,J a,J pre,J post,TargetAssessment? result,int start)
    {
        var d=tool.P("Delivery");var obs=tool.P("Observation");var m=d.P("March");
        string id=a.S("ActionId"),receipt=a.S("ReceiptId");
        int k=Array.IndexOf(batch.Group,tool),index=Array.IndexOf(orders,a),seq=pre.I("Seq");
        if(k<0 || index<0 || seq<1 || post.I("Seq")!=seq+1 || pre.S("Stage")!="pre_action" ||
           post.S("Stage")!="post_settle" || views.Count(x=>x.I("Seq")==seq || x.I("Seq")==seq+1)!=2 ||
           views.Count(x=>x.S("ActionId")==id)!=2 || orders.Count(x=>x.S("ActionId")==id || x.S("ToolCallId")==id)!=1 ||
           tools.Count(x=>x.S("ReceiptId")==receipt)!=1 || orders.Count(x=>x.S("ReceiptId")==receipt)!=1 ||
           result is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",Pre:{Length:64},Post:{Length:64},
                          NativeBefore:null,NativeAfter:null} || !pre.S("Sha256").Same(result.Pre) || !post.S("Sha256").Same(result.Post) ||
           pre.I("SandboxFrame")!=d.I("InputFrame") || post.I("SandboxFrame")!=d.I("ReturnedFrame") ||
           !AttemptIds(a,tool,w.Phase,0,1) || !QueueReceiptKey(receipt) || id!=tool.S("ToolCallId") ||
           a.I("SubPhase")!=w.Round || a.S("PhaseKind")!="Interactive" || a.S("Outcome")!="Applied" ||
           tool.I("ProviderCallSequence")!=batch.Call || tool.I("VerifiedActions")!=1 ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.S("ErrorCode")!="" || w.Primary.S("PathResultStatus")!="Success" || w.Primary.I("OutcomeKind")!=1 ||
           obs.I("Turn")!=w.T || obs.I("EmpireIndex")!=w.Seat || obs.S("GameId")!=game || obs.S("LoadId")!=load ||
           obs.I("InputFrame")!=d.I("InputFrame") || obs.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
           obs.List("ActionIds").ToArray() is not [var command] || command.ValueKind!=JsonValueKind.String || command.Value()!=id ||
           !attemptLinks.TryGetValue(a,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
           link.Call!=batch.Call || link.Digest!=Digest(receipt) || !MarchBody(w,tool,m))return;
        var facts=checks.Skip(start).ToArray();
        bool One(string stage,string key,int frame,string state="Match")=>facts.Where(z=>z.Stage==stage && z.Key==key &&
            z.Frame==frame && z.Turn==w.T && z.Seat==w.Seat && z.Round==(stage=="NativeClock"?0:w.Round))
            .ToArray() is [var fact] && fact.Status==state;
        if(!One("ExecutionPair",w.Kind,w.Frame) || !One("ActionFrames",w.Kind,w.Frame) ||
           !One("OrderReceipt",w.Kind,-1) || !One("OrderReceipt",w.Kind+".Execution",w.Frame) ||
           !One("GameEffect","move_army.Intent",w.Frame) || !One("GameEffect","move_army.Position",w.Frame) ||
           new[]{"Army","Position","PositionReadings"}.Any(n=>!One("FeedbackFacts","move_army."+n,w.Frame)) ||
           facts.Any(z=>z.Stage is "GameEffect" or "FeedbackFacts" && z.Status!="Match"))return;
        var points=m.List("Positions").ToArray();
        string Clock(J x)=>facts.Where(z=>z.Stage=="NativeClock" && z.Key=="Movement" && z.Frame==x.I("Frame"))
           .ToArray() is [var f]?f.Status:"";
        if(points.Count(p=>Clock(p)!="Match")!=1 || points[^1].I("Tile")!=m.I("Target") || facts.Count(z=>z.Stage=="MarchToPlayer")!=points.Length ||
           points.Any(p=>!One("NativeClock","Movement",p.I("Frame"),Clock(p)) ||
             Clock(p) is not ("Match" or "SamplingOverlap" or "AfterCapture") ||
             !One("MarchToPlayer","PositionAndRoster",p.I("Frame"),Clock(p)=="Match"?"Match":"NoClockedWitness")))return;
        string message=ArrivalCaution(w) is {} caution && GapOnArrivalLine(w,tool,caution)?"ExactCautionText":"UnverifiedText";
        batch.Legs.Add(new(k,seq,index,w.Parameters.S("armyGuid"),m.I("Target"),points.Length,
            points.Count(p=>Clock(p)=="Match"),result.Pre,result.Post,w.Before,w.After,Clock(points[0]),Clock(points[^1]),message));
    }

    // Select by clocks first. A lone unclocked revision may corroborate a
    // middle snapshot only. It must never become either order's endpoint.
    MoveWindow? PairedWindow(ArrivalBatch batch,ArrivalLeg a,ArrivalLeg b)
    {
        if(a.Slot+1!=b.Slot || a.Seq+2!=b.Seq || a.Index+1!=b.Index || a.Army==b.Army ||
           a.BeforeClock!="Match" || b.AfterClock!="Match" || a.AfterClock is not ("AfterCapture" or "SamplingOverlap") ||
           a.AfterClock!=b.BeforeClock || !a.AfterHash.Same(b.BeforeHash) || directByView.ContainsKey(a.AfterHash) ||
           CivicPanelClock(a.After.P("Meta"),"")!=CivicPanelClock(b.Before.P("Meta"),"") ||
           !directByView.TryGetValue(a.BeforeHash,out var left) || !directByView.TryGetValue(b.AfterHash,out var right))return null;
        J[] shots=[a.Before,a.After,b.After];var root=shots[0].P("Meta");
        int t=root.I("Turn"),e=root.I("EmpireIndex"),width=left.Width,height=left.Height;
        int r=batch.Group[a.Slot].I("Round");
        if(!WitnessPair(left,right,t,e,left.Frame,right.Frame) || (long)width*height>1_000_000 ||
           game=="" || load=="" || !PositiveId(root.P("EmpireGuid").Value()) || !IsReadyFlag(root,"WorldWrap"))return null;
        var clocks=new RetiredStamp[3];var samples=new J[3];var sides=new J[3];
        DateTimeOffset middleBegin=default,middleEnd=default;
        for(int i=0;i<3;i++){
            var v=shots[i];var meta=v.P("Meta");
            if(meta.S("GameId")!=game || meta.S("LoadId")!=load || meta.I("Turn")!=t || meta.I("EmpireIndex")!=e ||
               meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height || !meta.B("IsAlive") ||
               !SameData(meta.P("EmpireGuid"),root.P("EmpireGuid")) || !SameData(meta.P("WorldWrap"),root.P("WorldWrap")) ||
               meta.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               CivicPanelClock(meta,"") is not {} stamp || !revisions.TryGetValue((t,stamp.Frame),out var group) ||
               i>0 && (clocks[i-1].Time>=stamp.Time || clocks[i-1].Frame>=stamp.Frame ||
                  clocks[i-1].Observation>=stamp.Observation))return null;
            clocks[i]=stamp;
            int j=RevisionFor(group,stamp.Time);string basis=ClockBasis(group,stamp.Time,j);
            if(i==1 ? group.Count!=1 || basis!=a.AfterClock || j!=-1 : basis!="AsOf" || j<0)return null;
            var sample=samples[i]=group[i==1?0:j];
            if(sample.I("Revision")!=(i==1?0:j) || sample.S("Game")!=game || sample.S("Load")!=load ||
               sample.I("Turn")!=t || sample.I("Frame")!=stamp.Frame || sample.I("One")!=left.Scale ||
               sample.I("Tiles")!=width*height || TravelVersion(sample)!=1 ||
               Stamp(sample,"BeganUtc") is not {} begin || Stamp(sample,"Utc") is not {} end || begin>end ||
               i>0 && begin<=clocks[i-1].Time || i==2 && begin<=middleEnd ||
               sample.List("Seats").Where(s=>s.I("Seat")==e).ToArray() is not [var side] ||
               side.P("Simulation") is not {ValueKind:JsonValueKind.Object} sim ||
               sim.I("TravelReadback")!=1 || sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),stamp.Frame))return null;
            sides[i]=side;
            if(i==1){middleBegin=begin;middleEnd=end;continue;}
            var endpoint=i==0?left:right;
            if(endpoint.Frame!=stamp.Frame || !endpoint.Snapshot.Equals(sample) ||
               !endpoint.Actual.Equals(sim) || endpoint.NativeSha256!=Digest(sim.GetRawText()))return null;
        }
        MoveWindowActor? Actor(ArrivalLeg leg,int step){
            var cells=new int[3];var markers=new string[3];var mp=new decimal[3][];
            string[]? units=null;string id=leg.Army;
            for(int i=0;i<3;i++){
                var army=shots[i].P("Military");var map=shots[i].P("Map");
                if(army.List("OwnArmies").Where(h=>h.P("ArmyGuid").Value()==id).ToArray() is not [var own] ||
                   !KnownPosition(ArmyMark(own),width,height,e) || own.S("State")!="Idle" ||
                   !own.P("OwnCondition").B("OwnRosterVerified") ||
                   own.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
                   own.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
                   !map.B("HexTilesIncluded") || !HasRows(own,"Units"))return null;
                int tile=cells[i]=own.I("TileIndex");
                if(army.List("OwnArmies").Count(h=>h.I("TileIndex")==tile)!=1 ||
                   !HasRows(army,"VisibleForeignArmies") || army.List("VisibleForeignArmies").Any(h=>
                       h.I("TileIndex")==tile || h.P("ArmyGuid").Value()==id) || !HasRows(army,"OwnSquadrons") ||
                   map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile).ToArray() is not [var hex] ||
                   hex.S("VisibilityState")!="LiveVisible" || !ExactSite(hex,own,width,height) ||
                   hex.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || !hex.P("VisibleArmyGuid").TryGetUInt64(out ulong flag) ||
                   flag!=0 && hex.P("VisibleArmyGuid").Value()!=id || map.List("ExploredHexTiles").Any(h=>
                      h.S("VisibilityState")=="LiveVisible" && h.P("VisibleArmyGuid").Value()==id && h.I("TileIndex")!=tile))return null;
                markers[i]=flag==0?"ExplicitZero":"OwnArmy";
                var side=sides[i];var sim=side.P("Simulation");var entry=Identified(side,"OwnArmies",id);
                var actor=Identified(sim,"Armies",id);var legData=Identified(sim,"Travel",id);
                var members=own.List("Units").OrderBy(z=>z.P("UnitGuid").Value(),StringComparer.Ordinal).ToArray();
                var ids=members.Select(z=>z.P("UnitGuid").Value()).ToArray();units??=ids;
                if(ids.Length==0 || !UniquePositive(ids) || !ids.SequenceEqual(units) || ids.Length!=own.I("UnitsTotalCount") ||
                   entry.I("TileIndex")!=tile || entry.S("State")!="Idle" || actor.S("State")!="Idle" ||
                   !ExactSite(actor,own,width,height) || !TravelStamp(legData,own,e,width,height) ||
                   !ids.SequenceEqual(actor.List("Units").Select(z=>z.Value()).Order(StringComparer.Ordinal)) ||
                   !ids.SequenceEqual(entry.List("Members").Select(z=>z.P("Id").Value()).Order(StringComparer.Ordinal)) ||
                   !ids.SequenceEqual(legData.List("Units").Select(z=>z.P("Id").Value()).Order(StringComparer.Ordinal)))return null;
                foreach(var key in new[]{"ExploredMask","VisibleMask"})
                    if(side.P(key).ValueKind!=JsonValueKind.String || !side.P(key).TryGetBytesFromBase64(out var mask) ||
                       mask.Length!=(width*height+7)/8 || (mask[tile>>3]&(1<<(tile&7)))==0)return null;
                mp[i]=new decimal[ids.Length];
                for(int n=0;n<ids.Length;n++){
                    var unit=members[n];var key=ids[n];
                    if(army.List("OwnArmies").Concat(army.List("OwnSquadrons")).SelectMany(k=>k.List("Units")).Count(x=>x.P("UnitGuid").Value()==key)!=1 ||
                       sim.List("Armies").SelectMany(k=>k.List("Units")).Count(x=>x.Value()==key)!=1 ||
                       sim.List("Travel").SelectMany(k=>k.List("Units")).Count(x=>x.P("Id").Value()==key)!=1 ||
                       side.List("OwnArmies").SelectMany(k=>k.List("Members")).Count(x=>x.P("Id").Value()==key)!=1 ||
                       unit.P("MovementRatioExact").D() is not decimal ratio || ratio<0 || ratio>1 ||
                       unit.P("MovementRatio").ValueKind!=JsonValueKind.Number || !unit.P("MovementRatio").TryGetSingle(out var shown) ||
                       shown!=(float)ratio || NativeDecimal(Identified(legData,"Units",key).P("Movement"),left.Scale)!=ratio ||
                       NativeDecimal(Identified(entry,"Members",key).P("MovementRaw"),left.Scale)!=ratio)return null;
                    mp[i][n]=ratio;
                }
            }
            int still=1-step;
            if(cells[step]==leg.Goal || cells[step+1]!=leg.Goal || cells[still]!=cells[still+1] ||
               !mp[still].SequenceEqual(mp[still+1]) || mp[step].Zip(mp[step+1]).Any(x=>x.First<x.Second))return null;
            int spent=mp[step].Zip(mp[step+1]).Count(x=>x.First>x.Second);
            return spent==0?null:new(leg.Slot,id,mp[0].Length,cells,leg.Goal,leg.Points,leg.PointMatches,markers,spent,leg.ReceiptMarker);
        }
        var first=Actor(a,0);var second=Actor(b,1);
        if(first==null || second==null || first.Tiles.Intersect(second.Tiles).Any())return null;
        decimal Offset(DateTimeOffset value)=>(value-clocks[1].Time).Ticks/(decimal)TimeSpan.TicksPerMillisecond;
        return new(t,e,r,batch.Call,batch.Received,a.Seq,clocks.Select(z=>z.Frame).ToArray(),clocks.Select(z=>z.Observation).ToArray(),
            samples.Select(z=>z.I("Revision")).ToArray(),a.AfterClock,Offset(middleBegin),Offset(middleEnd),first,second);
    }
}
