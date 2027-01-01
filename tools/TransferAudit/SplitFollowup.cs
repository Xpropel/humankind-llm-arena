using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ArrivalRead(int Frame,int Observation,int Sequence,string ViewSha,string Marker,string NativeStatus);
    readonly List<object> splitReports=[];
    sealed record SplitFollowupOrigin(int T,int Seat,int Frame,int PostSeq,int ProviderCall,string ActionSha,
        string State,string Evidence,SplitLeg Leg,string Receipt,J Meta,J Army);
    readonly List<SplitFollowupOrigin> splitFollowups=[];
    // The first later own view at the goal, and the first one with its map flag, are
    // separate points. Neither can alter the state or the result of an earlier order.
    static ArrivalRead? AtSplitGoal(J v,SplitLeg leg,int t,int seat,int seq,string hash,SimulationWitness? read){
        if(!SplitScope(v,t,seat) || !SplitGrid(v,leg.Target,leg.NewArmy,true) ||
            v.P("Military").List("OwnArmies").Where(x=>x.I("TileIndex")==leg.Target).ToArray() is not [var one] ||
            ArmyNumber(one)!=leg.NewArmy || !SplitIdle(one) ||
            one.List("Units").Select(SoldierNumber).ToArray() is not [var only] || only!=leg.Unit ||
            v.P("Military").List("VisibleForeignArmies").Any(x=>x.I("TileIndex")==leg.Target || ArmyNumber(x)==leg.NewArmy))
            return null;
        string flag=SplitGrid(v,leg.Target,leg.NewArmy)?"Matched":"ExplicitZero";
        bool? status=read==null?null:SplitSimulation(read,v,leg.Target,leg.Target);
        var m=v.P("Meta");
        return new(m.I("SandboxFrame"),m.I("SeatObservationSequence"),seq,hash,flag,
            status==null?"NotAvailable":status==true?"SameSimulationRosterAndPosition":"ConflictingSimulation");
    }
    // Only the immutable source-side checks can run now. Native comparisons
    // against later observations still run after all orders have been audited.
    void QueueSplitObservations(ActionWitness w,J order,J tool,J post,TargetAssessment proof)
    {
        if(proof.State!="InTransit" || proof.Evidence is not ("ConfirmedSplitAndMarch" or "ConfirmedSplitAndMarchWithoutMapFlag") ||
            proof.Post!=post.S("Sha256") || post.S("Stage")!="post_settle" || post.I("Seq")<1 ||
            ReadSplitLeg(w) is not {} leg || tools.Count(t=>t.S("ReceiptId")==tool.S("ReceiptId"))!=1 ||
            orders.Count(o=>o.S("ActionId")==order.S("ActionId") || o.S("ReceiptId")==order.S("ReceiptId"))!=1)return;
        string receipt=SplitBody(w,tool,leg)??"NoBoundFeedback";
        var army=w.After.P("Military").List("OwnArmies").Single(x=>ArmyNumber(x)==leg.NewArmy);
        // A child of an already detached JsonElement can still retain its entire
        // document. Reparse the exact two subtrees, including unknown army fields.
        splitFollowups.Add(new(w.T,w.Seat,w.Frame,post.I("Seq"),tool.I("ProviderCallSequence"),Digest(order.S("ActionId")),
            proof.State,proof.Evidence,leg,receipt,Parse(w.After.P("Meta").GetRawText()),Parse(army.GetRawText())));
    }

    void RecordSplitObservations(SplitFollowupOrigin w,Func<string,int,int,int,string,bool,J> read)
    {
        var leg=w.Leg;
        var later=views.Where(v=>v.I("Turn")==w.T && v.I("Seat")==w.Seat && v.I("Seq")>w.PostSeq)
            .OrderBy(v=>v.I("Seq")).Take(12).ToArray();
        ArrivalRead? arrival=null,marker=null;
        int examined=0;string stop="NoLaterGoalInWindow";
        var current=w.Meta;var prior=w.Army;
        foreach(var row in later){
            string hash=row.S("Sha256");int frame=row.I("SandboxFrame");
            if(views.Count(r=>r.I("Seq")==row.I("Seq"))!=1 || row.S("Stage") is not ("pre_action" or "post_settle") ||
                frame<current.I("SandboxFrame")){stop="BrokenFrameChain";break;}
            // A new command mentioning this formation or member ends the trace, even on a repeated frame.
            var related=orders.Where(x=>x.S("ActionId")==row.S("ActionId") && x.I("EmpireIndex")==w.Seat &&
                x.I("Turn")==w.T).Take(2).ToArray();
            if(related is not [var action] || action.P("Parameters").ValueKind!=System.Text.Json.JsonValueKind.Object ||
                action.S("ActionType") is "further_actions" or "end_turn" or "turn_control" ||
                action.P("Parameters").EnumerateObject().Any(p=>System.Text.RegularExpressions.Regex
                    .Matches(p.Value.Value(),"[0-9]+").Any(d=>d.Value==leg.NewArmy || d.Value==leg.Unit)))
                {stop="AmbiguousOrNewOrder";break;}
            var v=read(row.S("RelativePath"),w.T,w.Seat,frame,hash,false);
            var meta=v.P("Meta");
            bool repeat=frame==current.I("SandboxFrame");
            if(!SplitScope(v,w.T,w.Seat) || (!repeat && !SplitMetaClocks(current,meta)) ||
                (repeat && (meta.S("GameId")!=current.S("GameId") ||
                  meta.S("LoadId")!=current.S("LoadId") ||
                  meta.I("SeatObservationSequence")<current.I("SeatObservationSequence") ||
                  Stamp(meta,"CapturedAtUtc")<Stamp(current,"CapturedAtUtc"))))
                {stop="ClockOrScopeChanged";break;}
            var who=v.P("Military").List("OwnArmies").Where(x=>ArmyNumber(x)==leg.NewArmy).Take(2).ToArray();
            if(who is not [var army] || army.List("Units").Select(SoldierNumber).ToArray() is not [var id] || id!=leg.Unit ||
                !SplitGrid(v,army.I("TileIndex"),leg.NewArmy,true) ||
                !SplitGrid(v,leg.Target,army.I("TileIndex")==leg.Target?leg.NewArmy:"0",true))
                {stop="MembershipOrVisibilityChanged";break;}
            if(repeat){
                if(!SameData(prior,army)){stop="OtherViewAtFrame";break;}
                continue;
            }
            examined++;current=meta;prior=army;
            if(army.I("TileIndex")!=leg.Target){
                if(arrival!=null || !SplitIdle(army,leg.Target)){stop="RouteChanged";break;}
                continue;
            }
            directByView.TryGetValue(hash,out var native);
            if(AtSplitGoal(v,leg,w.T,w.Seat,row.I("Seq"),hash,native) is not {} now){stop="UnboundGoal";break;}
            arrival??=now;
            if(now.NativeStatus=="ConflictingSimulation"){stop="ConflictingSimulation";break;}
            if(now.Marker=="Matched"){marker=now;stop="LaterMarkerAtGoal";break;}
            stop="LaterRosterAtGoal";
        }
        splitReports.Add(new{Turn=w.T,Seat=w.Seat,Sequence=w.ProviderCall,ActionSha=w.ActionSha,
            PostedFrame=w.Frame,Unit=leg.Unit,Parent=leg.Source,Army=leg.NewArmy,Origin=leg.Start,ObservedTile=leg.Present,
            Target=leg.Target,InitialFlag=leg.Marker?"Matched":"ExplicitZero",w.State,w.Evidence,
            Feedback=w.Receipt,GoalRead=arrival,FlagRead=marker,Examined=examined,Stop=stop,ArrivalCreditedAtReceipt=false});
    }
    object SplitReport(){
        foreach(var p in splitFollowups)RecordSplitObservations(p,DecodeVerifiedView);
        splitFollowups.Clear();
        return new{DiagnosticOnly=true,Count=splitReports.Count,
        Scope="Single-unit splits initially in transit. Later observations do not establish causation, reward, or delivery at order time.",
        Rows=splitReports};
    }
}
