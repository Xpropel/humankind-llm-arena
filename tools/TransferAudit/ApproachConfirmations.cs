using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Separate history for a player's observed approach and a later, independently
    // confirmed own readiness change. No opponent sample or result is consulted.
    sealed record ApproachScope(int Turn,int Seat,string Game,string Load,string Empire,string Bridge,
        int Width,int Height,int Scale,bool Wrap);
    sealed record ApproachPair(string Actor,string Contact,int Peer,int Target,string Token);
    sealed record ApproachPoint(int Frame,int Observation,DateTimeOffset Began,DateTimeOffset Captured,
        int Site,bool Marker,string[] Members,string[] Participants);
    sealed record ApproachLeg(ApproachScope Scope,ApproachPair Pair,string Battle,int Sequence,int Round,
        int Receiver,string Action,string Receipt,ApproachPoint Start,ApproachPoint End){
        public ApproachEntry? Entry {get;init;}
    }
    readonly List<ApproachLeg> approachLegs=[];

    static bool ApproachLater(ApproachPoint x,ApproachPoint y)=>
        x.Frame>=0 && x.Frame<y.Frame && x.Observation>0 && x.Observation<y.Observation &&
        x.Began<=x.Captured && x.Captured<y.Began && y.Began<=y.Captured;

    static bool ApproachMarker(J view,int tile,string id,bool canBeAbsent,out bool visible)
    {
        visible=false;
        var meta=view.P("Meta");int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
        if(width<=0 || height<=0 || tile<0 || tile>=(long)width*height || !PositiveId(id) ||
           !view.P("Map").B("HexTilesIncluded") ||
           view.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile ||
               h.P("VisibleArmyGuid").Value()==id).Take(2).ToArray() is not [var cell] ||
           !UniqueKeys(cell) || cell.I("TileIndex")!=tile || cell.I("Column")!=tile%width ||
           cell.I("Row")!=tile/width || cell.S("VisibilityState")!="LiveVisible")return false;
        visible=JoinedNumber(cell.P("VisibleArmyGuid"))==id;
        return visible || canBeAbsent && cell.P("VisibleArmyGuid").D()==0;
    }

    static bool ApproachCurrentContact(J view,ApproachPair link,int viewer)
    {
        var arms=view.P("Military");int peer=link.Peer;
        return PositiveId(link.Actor) && PositiveId(link.Contact) && link.Actor!=link.Contact &&
            peer>=0 && peer!=viewer && peer<view.P("Meta").I("NumberOfMajorEmpires") &&
            !arms.List("OwnArmies").Any(x=>x.P("ArmyGuid").Value()==link.Contact) &&
            !arms.List("VisibleForeignArmies").Any(x=>x.P("ArmyGuid").Value()==link.Actor) &&
            arms.List("VisibleForeignArmies").Where(x=>x.P("ArmyGuid").Value()==link.Contact ||
                x.I("TileIndex")==link.Target).Take(2).ToArray() is [var contact] && UniqueKeys(contact) &&
            JoinedNumber(contact.P("ArmyGuid"))==link.Contact && contact.I("OwnerEmpireIndex")==peer &&
            contact.I("TileIndex")==link.Target && !contact.B("IsInvisible") &&
            ApproachMarker(view,link.Target,link.Contact,false,out _) &&
            contact.I("Column")==link.Target%view.P("Meta").I("WorldWidth") &&
            contact.I("Row")==link.Target/view.P("Meta").I("WorldWidth");
    }

    static bool ApproachSight(J person,ApproachScope scope,int actor,int target)
    {
        long count=(long)scope.Width*scope.Height;
        if(scope.Width<=0 || scope.Height<=0 || count>int.MaxValue || actor<0 || target<0 ||
           actor>=count || target>=count || actor==target || person.I("Seat")!=scope.Seat)return false;
        foreach(string kind in new[]{"ExploredMask","VisibleMask"}){
            var v=person.P(kind);
            if(v.ValueKind!=JsonValueKind.String || !v.TryGetBytesFromBase64(out var bits) ||
               bits.Length!=(count+7)/8 || (bits[actor>>3]&(1<<(actor&7)))==0 ||
               (bits[target>>3]&(1<<(target&7)))==0)return false;
        }
        return true;
    }

    static string[]? ApproachParticipants(J view,J sim,ApproachScope scope,ApproachPair pair,string battle,
        string[] members,bool ready,ApproachEntry? entry=null)
    {
        var f=view.P("Military");
        if(entry!=null && (!ready || entry.Deployed<1 || entry.Reserve<1))return null;
        string phase=entry==null?"Confirmation":"Deployment";
        bool Allowed(string state)=>entry==null?state=="BeforeBattle":state is "Deployed" or "Reserve";
        if(f.List("ActiveBattles").ToArray() is not [var b] || !UniqueKeys(b) ||
           !CurrentOwnContender(b,scope.Seat,pair.Actor) || b.I("DefenderEmpireIndex")!=pair.Peer ||
           b.S("OwnEngagementReceipt")!=pair.Token || JoinedNumber(b.P("DefenderMainArmyGuid"))!=pair.Contact ||
           JoinedNumber(b.P("BattleGuid"))!=battle || b.S("BattleState")!=phase ||
           !FieldFalse(b,"IsFinished") || !FieldFalse(b,"IsAmbush") || b.P("CurrentRound").D()!=-1 ||
           !IsReadyFlag(b,"AttackerConfirmationReady") || b.B("AttackerConfirmationReady")!=ready ||
           sim.List("Battles").ToArray() is not [var native] || !UniqueKeys(native) ||
           JoinedNumber(native.P("Id"))!=battle || native.S("Role")!="Attacker" ||
           native.S("State")!=phase || native.P("Round").D()!=-1)return null;
        var turn=b.P("ViewerTurn");var control=native.P("Controls");var report=b.P("Report");
        if(turn.S("OwnGroupRole")!="Attacker" || turn.S("ViewerRole")!="Attacker" || turn.I("CurrentTurn")!=0 ||
           !turn.B("PlayerControlEnabled") || !turn.B("RequireManualBattles") || !FieldFalse(turn,"ForceAIControl") ||
           !FieldFalse(turn,"AutoDeploy") || !IsReadyFlag(turn,"OwnConfirmationReady") ||
           turn.B("OwnConfirmationReady")!=ready || !OwnCommandState(native,control,scope.Seat) ||
           !FieldFalse(control,"Automatic") || control.I("Turn")!=0 || !IsReadyFlag(control,"Confirmation") ||
           control.B("Confirmation")!=ready || !report.B("Available") ||
           report.S("SimulationBattleState")!=phase || report.P("RoundCount").D()!=-1)return null;
        var all=report.List("Units").ToArray();var own=all.Where(x=>x.I("EmpireIndex")==scope.Seat).ToArray();
        var main=all.Where(x=>x.P("ArmyGuid").Value()==pair.Actor || members.Contains(x.P("UnitGuid").Value())).ToArray();
        var ids=own.Select(x=>JoinedNumber(x.P("BattleUnitGuid"))).Order().ToArray();
        if(members.Length==0 || ids.Length<members.Length || !UniquePositive(ids) ||
           own.Any(u=>JoinedNumber(u.P("ArmyGuid"))=="") || !UniquePositive(own.Select(u=>JoinedNumber(u.P("UnitGuid")))) ||
           !main.Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().SequenceEqual(members) ||
           main.Any(u=>JoinedNumber(u.P("ArmyGuid"))!=pair.Actor || u.I("EmpireIndex")!=scope.Seat) ||
           ids.Any(k=>all.Count(u=>u.P("BattleUnitGuid").Value()==k)!=1) ||
           own.Any(u=>!u.B("IsVisibleToViewer") || !FieldFalse(u,"IsDead") || !Allowed(u.S("BattleUnitState"))) ||
           !native.List("Units").Select(u=>JoinedNumber(u.P("Id"))).Order().SequenceEqual(ids) ||
           native.List("Units").Any(u=>!Allowed(u.S("State"))) ||
           entry!=null && (own.Count(u=>u.S("BattleUnitState")=="Deployed")!=entry.Deployed ||
               own.Count(u=>u.S("BattleUnitState")=="Reserve")!=entry.Reserve))return null;
        // Bind the own battle IDs to the same own member/formation on both reads.
        return own.Select(u=>string.Join("/",u.P("BattleUnitGuid").Value(),u.P("ArmyGuid").Value(),
            u.P("UnitGuid").Value())).Order(StringComparer.Ordinal).ToArray();
    }

    static ApproachPoint? ApproachAt(J view,SimulationWitness s,IReadOnlyList<J> group,ApproachScope scope,
        ApproachPair pair,string battle,bool post,ApproachEntry? entry=null)
    {
        var m=view.P("Meta");var f=view.P("Military");var sim=s.Actual;
        if(!UniqueKeys(m) || !UniqueKeys(sim) || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           m.I("Turn")!=scope.Turn || m.I("EmpireIndex")!=scope.Seat || !m.B("IsAlive") ||
           m.S("GameId")!=scope.Game || m.S("LoadId")!=scope.Load || JoinedNumber(m.P("EmpireGuid"))!=scope.Empire ||
           m.S("BridgeVersion")!=scope.Bridge || !IsReadyFlag(m,"WorldWrap") || m.B("WorldWrap")!=scope.Wrap ||
           m.I("WorldWidth")!=scope.Width || m.I("WorldHeight")!=scope.Height || m.I("SeatObservationSequence")<=0 ||
           m.I("SandboxFrame")!=s.Frame || s.Frame<0 || s.Width!=scope.Width || s.Height!=scope.Height ||
           s.Scale!=scope.Scale || s.Turn!=scope.Turn || s.Viewer!=scope.Seat || sim.I("Seat")!=scope.Seat ||
           !PublishedAt(sim.I("Frame"),s.Frame) || sim.I("CommandReadback")!=1 || sim.I("TravelReadback")!=1 ||
           !HasRows(f,"ActiveBattles") || !HasRows(sim,"Battles") || !ApproachCurrentContact(view,pair,scope.Seat) ||
           Stamp(m,"CapturedAtUtc") is not {} captured)return null;
        int rev=RevisionFor(group,captured);
        if(rev<0 || rev!=s.Snapshot.I("Revision"))return null;
        var raw=group[rev];
        if(raw.I("Revision")!=rev || raw.I("DetailSchema")!=3 || raw.I("One")!=scope.Scale ||
           raw.S("Game")!=scope.Game || raw.S("Load")!=scope.Load || raw.I("Turn")!=scope.Turn ||
           raw.I("Frame")!=s.Frame || raw.I("Tiles")!=(long)scope.Width*scope.Height ||
           Stamp(raw,"BeganUtc") is not {} began || Stamp(raw,"Utc") is not {} ended ||
           began>ended || ended>captured || raw.List("Seats").Where(x=>x.I("Seat")==scope.Seat).ToArray() is not [var person] ||
           !person.P("Simulation").Known() || Digest(person.P("Simulation").GetRawText())!=s.NativeSha256 ||
           Digest(sim.GetRawText())!=s.NativeSha256)return null;
        bool locked=battle!="",moving=!locked && post;
        var own=JoinedOne(f,"OwnArmies","ArmyGuid",pair.Actor);var c=own.P("OwnCondition");
        var army=JoinedOne(sim,"Armies","Id",pair.Actor);var leg=JoinedOne(sim,"Travel","Id",pair.Actor);
        int tile=own.I("TileIndex");
        if(!UniqueKeys(own) || !UniqueKeys(army) || !UniqueKeys(leg) || !c.B("OwnRosterVerified") ||
           !IsReadyFlag(own,"IsLocked") || !IsReadyFlag(c,"IsLockedByBattle") ||
           own.B("IsLocked")!=locked || c.B("IsLockedByBattle")!=locked || c.B("HasGoToAction")!=moving ||
           moving && own.I("GoToDestinationTileIndex")!=pair.Target ||
           !ExactSite(army,own,s.Width,s.Height) || !TravelStamp(leg,own,scope.Seat,s.Width,s.Height) ||
           !ApproachSight(person,scope,tile,pair.Target) ||
           !ApproachMarker(view,tile,pair.Actor,moving,out bool marked))return null;
        var members=own.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().ToArray();
        if(members.Length==0 || own.I("UnitsTotalCount")!=members.Length || !UniquePositive(members) ||
           members.Intersect(new[]{pair.Actor,pair.Contact,battle}).Any() ||
           !army.List("Units").Select(JoinedNumber).Order().SequenceEqual(members) ||
           !leg.List("Units").Select(x=>JoinedNumber(x.P("Id"))).Order().SequenceEqual(members) ||
           members.Any(k=>f.List("OwnArmies").SelectMany(g=>g.List("Units")).Count(u=>u.P("UnitGuid").Value()==k)!=1 ||
               sim.List("Armies").SelectMany(g=>g.List("Units")).Count(u=>u.Value()==k)!=1 ||
               sim.List("Travel").SelectMany(g=>g.List("Units")).Count(u=>u.P("Id").Value()==k)!=1))return null;
        string[] participants=[];
        if(locked){
            if(f.List("ActiveBattles").ToArray() is not [var only] || only.I("BattleTileIndex")!=tile ||
               ApproachParticipants(view,sim,scope,pair,battle,members,post,entry) is not {} found)return null;
            participants=found;
        }else if(f.List("ActiveBattles").Any() || sim.List("Battles").Any())return null;
        return new(s.Frame,m.I("SeatObservationSequence"),began,captured,tile,marked,members,participants);
    }

    static (ApproachPair Pair,string Battle)? ApproachOrder(ActionWitness w,TargetAssessment evidence)
    {
        var a=w.Args;var p=w.Parameters;var ticket=w.Primary;
        string Id(string key)=>a.P(key).ValueKind==JsonValueKind.String?a.S(key):JoinedNumber(a.P(key));
        if(!UniqueKeys(ticket) || !SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 ||
           ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind)return null;
        if(w.Kind=="goto_and_create_battle"){
            string actor=p.S("attackerArmyGuid"),target=p.S("targetGuid");int tile=ticket.I("SubmittedTargetTile");
            if(evidence is not {State:"InTransit",Evidence:"ApproachRouteNoCombat"} ||
               w.Order!="OrderGoToAndCreateBattle" || !WholeObject(a,5) || !WholeObject(p,4) ||
               !PositiveId(actor) || !PositiveId(target) || actor==target || Id("armyId")!=actor ||
               Id("targetId")!=target || !a.B("acceptHostileAtDestination") ||
               !ApproachOptions(a,p) || ApproachPath(ticket)!="Match" || ticket.S("SubmittedTargetKind")!="Army" ||
               tile<0 || SelectedArmyCell(w.Before,a,p,w.Seat)!=tile)return null;
            int peer=JoinedOne(w.Before.P("Military"),"VisibleForeignArmies","ArmyGuid",target).I("OwnerEmpireIndex");
            return (new ApproachPair(actor,target,peer,tile,ticket.S("EngagementReceipt")),"");
        }
        string id=p.S("battleGuid");
        if(w.Kind!="confirm_battle" || evidence is not {State:"Match",Evidence:"OwnBattleConfirmation"} ||
           w.Order!="OrderBattleConfirmation" || !WholeObject(a,2) || !WholeObject(p,1) ||
           a.S("action")!="confirm" || Id("battleId")!=id || !PositiveId(id) ||
           w.Before.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
           JoinedNumber(b.P("BattleGuid"))!=id)return null;
        string src=JoinedNumber(b.P("AttackerMainArmyGuid")),dst=JoinedNumber(b.P("DefenderMainArmyGuid"));
        if(!PositiveId(src) || !PositiveId(dst))return null;
        var contact=JoinedOne(w.Before.P("Military"),"VisibleForeignArmies","ArmyGuid",dst);
        return (new ApproachPair(src,dst,b.I("DefenderEmpireIndex"),contact.I("TileIndex"),b.S("OwnEngagementReceipt")),id);
    }

    void NoteApproachLeg(ActionWitness w,J row,J tool,TargetAssessment evidence,int receiver)
    {
        int call=tool.I("ProviderCallSequence");
        string name=w.Kind=="goto_and_create_battle"?"attack":"battle_command";
        if(w.Phase!=1 || row.S("PhaseKind")!="Interactive" || w.T<1 || w.Round<1 || w.Seat is <0 or >3 ||
           tool.S("ToolName")!=name || w.Primary.ValueKind!=JsonValueKind.Object ||
           !OwnSingleActionBound(w,row,tool,0,1,name) || row.S("ActionId")!=tool.S("ToolCallId") ||
           !DraftCancellationClock(tool,w.Before,w.After) || ApproachOrder(w,evidence) is not {} action ||
           !Guid.TryParseExact(action.Pair.Token,"N",out var token) || token==Guid.Empty || token.ToString("N")!=action.Pair.Token ||
           evidence.Pre is not {Length:64} pre || evidence.Post is not {Length:64} post ||
           !directByView.TryGetValue(pre,out var x) || !directByView.TryGetValue(post,out var y) ||
           evidence.NativeBefore!=x.NativeSha256 || evidence.NativeAfter!=y.NativeSha256 ||
           !WitnessPair(x,y,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           !revisions.TryGetValue((w.T,x.Frame),out var first) || !revisions.TryGetValue((w.T,y.Frame),out var last))return;
        var m=w.Before.P("Meta");
        var scope=new ApproachScope(w.T,w.Seat,m.S("GameId"),m.S("LoadId"),JoinedNumber(m.P("EmpireGuid")),
            m.S("BridgeVersion"),x.Width,x.Height,x.Scale,m.B("WorldWrap"));
        var entry=action.Battle!="" && w.After.P("Military").List("ActiveBattles").Any(active=>active.S("BattleState")=="Deployment")
            ?EnteredOwnDeployment(w.Before,w.After,x,y,scope,action.Battle):null;
        if(scope.Game=="" || scope.Load=="" || scope.Empire=="" || scope.Bridge=="" ||
           w.Before.At("Meta.NumberOfMajorEmpires").D()!=w.After.At("Meta.NumberOfMajorEmpires").D() ||
           ApproachAt(w.Before,x,first,scope,action.Pair,action.Battle,false) is not {} a ||
           ApproachAt(w.After,y,last,scope,action.Pair,action.Battle,true,entry) is not {} b ||
           !ApproachLater(a,b) || !a.Members.SequenceEqual(b.Members) || !a.Participants.SequenceEqual(b.Participants))return;
        bool received=receiver>call && w.Delivery==null && w.Body.Length>0 &&
            attemptLinks.TryGetValue(row,out var roles) && roles is [{Slot:0,Count:1,State:"ExactToolBody"} match] &&
            match.Call==call && VerifiedBody(tool.P("Delivery"),w.Body)==w.Body;
        approachLegs.Add(new(scope,action.Pair,action.Battle,call,w.Round,received?receiver:0,
            row.S("ActionId"),row.S("ReceiptId"),a,b){Entry=entry});
    }

    static bool ApproachNoInterference(ApproachLeg move,ApproachLeg confirm,IEnumerable<J> all)
    {
        var issued=all.Where(x=>x.I("Turn")==move.Scope.Turn && x.I("EmpireIndex")==move.Scope.Seat &&
            x.I("ProviderCallSequence")>=move.Sequence && x.I("ProviderCallSequence")<=confirm.Sequence &&
            (x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.B("PendingVerification"))).ToArray();
        bool Found(ApproachLeg l)=>issued.Count(x=>x.I("ProviderCallSequence")==l.Sequence &&
            x.S("ToolCallId")==l.Action && x.S("ReceiptId")==l.Receipt && x.I("OrderRows")==1)==1;
        return issued.Length==2 && Found(move) && Found(confirm);
    }

    static bool ApproachMatched(ApproachLeg move,ApproachLeg confirm,IEnumerable<PendingFight> pending,
        IEnumerable<OwnFight> observations,IEnumerable<J> submitted)
    {
        var scope=move.Scope;var pair=move.Pair;
        if(move.Battle!="" || !PositiveId(confirm.Battle) || confirm.Scope!=scope || confirm.Pair!=pair ||
           move.Sequence<1 || confirm.Sequence<=move.Sequence || move.Round>=confirm.Round ||
           move.Receipt==confirm.Receipt || move.Action==confirm.Action ||
           !ApproachLater(move.Start,move.End) || !ApproachLater(move.End,confirm.Start) ||
           !ApproachLater(confirm.Start,confirm.End) || !move.Start.Marker ||
           !confirm.Start.Marker || !confirm.End.Marker || move.Start.Site==move.End.Site ||
           move.End.Site==confirm.Start.Site || confirm.Start.Site!=confirm.End.Site ||
           move.Start.Members.Length==0 || !UniquePositive(move.Start.Members) ||
           !move.Start.Members.SequenceEqual(move.End.Members) || !move.End.Members.SequenceEqual(confirm.Start.Members) ||
           !confirm.Start.Members.SequenceEqual(confirm.End.Members) || move.Start.Participants.Length!=0 ||
           move.End.Participants.Length!=0 || confirm.Start.Participants.Length<move.Start.Members.Length ||
           !confirm.Start.Participants.SequenceEqual(confirm.End.Participants))return false;
        var window=submitted.Where(a=>a.I("Turn")==scope.Turn && a.I("EmpireIndex")==scope.Seat &&
            a.I("SubPhaseIndex")==1 && a.I("Round")>=move.Round && a.I("Round")<=confirm.Round &&
            a.S("Outcome") is not ("TurnControl" or "NotGameOrder")).ToArray();
        bool Bound(J a,ApproachLeg l)=>a.S("ActionId")==l.Action && a.S("ReceiptId")==l.Receipt && a.I("Round")==l.Round;
        if(window.Length!=2 || window.Count(a=>Bound(a,move))!=1 || window.Count(a=>Bound(a,confirm))!=1 ||
           pending.Where(x=>x.Seat==scope.Seat && x.Receipt==pair.Token).ToArray() is not [var q] ||
           q.Turn!=scope.Turn || q.Round!=move.Round || q.Frame!=move.End.Frame || q.Army!=pair.Actor ||
           q.Target!=pair.Contact || q.Peer!=pair.Peer)return false;
        var tied=observations.Where(x=>x.Seat==scope.Seat && (x.Receipt==pair.Token || x.Battle==confirm.Battle)).ToArray();
        if(tied.Length<2 || tied.Any(x=>!LaterFight(q,x) || x.Turn!=scope.Turn || x.Battle!=confirm.Battle ||
            x.Frame<confirm.Start.Frame || x.Target is not ("" or "0") && x.Target!=pair.Contact))return false;
        bool Point(int frame,string state)=>tied.Where(x=>x.Frame==frame).ToArray() is [var at] &&
            at.Target==pair.Contact && at.State==state;
        if(move.Entry!=null || confirm.Entry is {} edge &&
            (edge.Deployed<=0 || edge.Reserve<=0 || (long)edge.Deployed+edge.Reserve!=confirm.End.Participants.Length))return false;
        return Point(confirm.Start.Frame,"Confirmation") &&
            Point(confirm.End.Frame,confirm.Entry==null?"Confirmation":"Deployment");
    }

    // Never use this relation for DirectResult, CheckValue, or message attribution.
    object ApproachConfirmations()
    {
        var rows=new List<object>();var entries=new List<object>();
        foreach(var x in directTargets.Where(z=>z.Order.Action=="goto_and_create_battle" &&
            z.Evidence is {State:"InTransit",Evidence:"ApproachRouteNoCombat"})){
            var a=x.Order;
            ApproachLeg? accepted=null,linked=null;
            if(approachLegs.Where(m=>m.Battle=="" && m.Sequence==a.Sequence && m.Round==a.Round &&
               m.Scope.Turn==a.Turn && m.Scope.Seat==a.Seat && m.End.Frame==a.Frame &&
               m.Start.Frame==a.InputFrame).ToArray() is [var start]){
                accepted=start;
                if(approachLegs.Where(c=>c.Battle!="" && c.Pair.Token==start.Pair.Token &&
                   c.Scope.Seat==a.Seat).ToArray() is [var later] &&
                   ApproachNoInterference(start,later,tools) &&
                   ApproachMatched(start,later,marches,sightings,orders))linked=later;
            }
            if(linked?.Entry is {} edge)entries.Add(new{a.Turn,a.Seat,a.Sequence,ConfirmationCall=linked.Sequence,
                edge.Deployed,edge.Reserve,DeploymentReady=false});
            rows.Add(new{a.Turn,a.Seat,a.Round,a.Sequence,a.Ordinal,a.InputFrame,a.Frame,
                Immediate=x.Evidence.State,ImmediateEvidence=x.Evidence.Evidence,
                Relation=accepted==null?"UnboundApproach":linked==null?"NoUniqueObservedConfirmation":
                    linked.Entry==null?"LaterOwnConfirmationObserved":"LaterOwnConfirmationEnteredDeployment",
                ApproachReceiver=accepted is {Receiver:>0}?accepted.Receiver:(int?)null,
                ApproachMarker=accepted==null?null:accepted.End.Marker?"Present":"ExplicitZero",
                ConfirmationCall=linked?.Sequence,ConfirmationReceiver=linked is {Receiver:>0}?linked.Receiver:(int?)null,
                FirstObservedFrame=linked?.Start.Frame,OwnReadyFrame=linked?.End.Frame,
                Battle=linked?.Battle,MainMembers=linked?.Start.Members.Length,
                OwnParticipants=linked?.Start.Participants.Length});
        }
        return new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
            Scope="Same-seat observations only. A separate later command changed own confirmation. No immediate battle, destination arrival, combat outcome or independent opponent observation inferred. Receivers cover the signed body only.",
            Rows=rows,DeploymentEntries=entries};
    }
}
