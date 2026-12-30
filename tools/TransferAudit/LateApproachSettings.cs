using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This is an interposed write, never a no-interference chain. Do not keep raw
    // input views or bodies. A candidate row is a check, not a deployed unit.
    sealed record LateSetting(ApproachLeg Move,string Battle,string Toggle,string Receipt,
        string Explorer,int Tile,string[] Members,string View,int Revision,string Native,ApproachPoint First);
    sealed record LateRecheck(LateSetting Setting,string Command,int Sequence,string View,int Revision,string Native);
    readonly List<LateSetting> lateSettings=[];
    readonly List<LateRecheck> lateRechecks=[];

    static bool LateContact(J v,J sim,ApproachScope scope,ApproachPair pair,string battle,
        string explorer,int tile,string[] members,bool ready)
    {
        int seat=scope.Seat,frame=v.P("Meta").I("SandboxFrame");
        var military=v.P("Military");
        var u=JoinedOne(military,"OwnArmies","ArmyGuid",explorer);
        var a=Identified(sim,"Armies",explorer);
        var path=Identified(sim,"Travel",explorer);
        if(!PositiveId(explorer) || explorer==pair.Actor || explorer==pair.Contact || explorer==battle ||
           frame<0 || tile<0 || tile==pair.Target || !UniquePositive(members) || members.Length<1 ||
           SettingAt(v,scope.Turn,seat,explorer) is not {On:true} own || !own.Members.SequenceEqual(members) ||
           !u.P("OwnCondition").B("OwnRosterVerified") || !FieldFalse(u,"IsLocked") ||
           !FieldFalse(u.P("OwnCondition"),"IsLockedByBattle") || !FieldFalse(u.P("OwnCondition"),"HasGoToAction") ||
           u.I("TileIndex")!=tile || u.P("ViewerBattleSlot").ValueKind!=JsonValueKind.Null ||
           u.P("NativeBattleIndex").ValueKind!=JsonValueKind.Null ||
           sim.I("Seat")!=seat || sim.I("ExploreReadback")!=1 || !PublishedAt(sim.I("Frame"),frame) ||
           !ExactSite(a,u,scope.Width,scope.Height) || !a.P("Flags").B("AutoExplore") ||
           !TravelStamp(path,u,seat,scope.Width,scope.Height) ||
           !a.List("Units").Select(JoinedNumber).Order().SequenceEqual(members) ||
           !path.List("Units").Select(j=>JoinedNumber(j.P("Id"))).Order().SequenceEqual(members) ||
           military.List("ActiveBattles").ToArray() is not [var b] || b.S("BattleType")!="Normal" ||
           !CurrentOwnContender(b,seat,pair.Actor) || b.S("OwnEngagementReceipt")!=pair.Token ||
           JoinedNumber(b.P("BattleGuid"))!=battle || JoinedNumber(b.P("DefenderMainArmyGuid"))!=pair.Contact ||
           b.I("DefenderEmpireIndex")!=pair.Peer || b.S("BattleState")!="Confirmation" ||
           b.I("BattleTileIndex")==tile || !FieldFalse(b,"IsFinished") || !FieldFalse(b,"IsAmbush") ||
           b.At("ViewerTurn.OwnConfirmationReady").ValueKind!=(ready?JsonValueKind.True:JsonValueKind.False) ||
           b.At("ViewerTurn.CanConfirmNow").ValueKind!=(ready?JsonValueKind.False:JsonValueKind.True) ||
           !HasRows(b,"BattleUnits") || b.List("BattleUnits").Any() ||
           b.List("Reinforcements").Where(z=>z.P("ArmyGuid").Value()==explorer).ToArray() is not [var candidate])return false;

        var units=b.P("Report").List("Units").ToArray();
        return units.Length>0 && units.All(x=>x.I("EmpireIndex")==seat && JoinedNumber(x.P("ArmyGuid"))==pair.Actor &&
            !members.Contains(x.P("UnitGuid").Value())) &&
            JoinedNumber(candidate.P("ArmyGuid"))==explorer && candidate.I("EmpireIndex")==seat &&
            candidate.S("Role")=="Attacker" && candidate.I("TileIndex")==tile &&
            candidate.B("IsVisibleToViewer") && candidate.B("OwnCandidate") && FieldFalse(candidate,"IsThirdParty") &&
            candidate.I("OrderCheckFrame")==frame && FieldFalse(candidate,"CanJoin") && FieldFalse(candidate,"CanJoinHere");
    }

    // Retain only fields already checked by DirectResultCore. Both outer legs still
    // require the original ApproachOrder and ApproachAt predicates, without altering them.
    void NoteLateSetting(ActionWitness w,J row,J tool,TargetAssessment e)
    {
        bool toggle=w.Kind=="toggle_auto_explore";
        int seq=tool.I("ProviderCallSequence");
        if(w.Phase!=1 || w.T<1 || w.Round<1 || seq<1 || row.S("PhaseKind")!="Interactive" ||
           w.Primary.I("OutcomeKind")!=1 || !SuccessfulOrder(w.Primary) ||
           row.S("ActionId")!=tool.S("ToolCallId") || !FieldFalse(tool,"IsEndTurnGate") ||
           !OwnSingleActionBound(w,row,tool,0,1,toggle?"auto_explore":"battle_command") ||
           !DraftCancellationClock(tool,w.Before,w.After) ||
           e is not {State:"Match",Pre:{Length:64} pre,Post:{Length:64} post} ||
           !directByView.TryGetValue(pre,out var x) || !directByView.TryGetValue(post,out var y) ||
           e.NativeBefore!=x.NativeSha256 || e.NativeAfter!=y.NativeSha256 ||
           !WitnessPair(x,y,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))return;
        if(toggle){
            if(e.Evidence!="ArmyAndExplorationSetting" || Exploration(w) is not {} change ||
               !ExploreEcho(w,tool,change.Before,change.After) || change.Before.On || !change.After.On ||
               change.Before.X!=change.After.X || change.Before.Y!=change.After.Y ||
               w.Primary.P("EngagementReceipt").Known() ||
               approachLegs.Where(a=>a.Scope.Turn==w.T && a.Scope.Seat==w.Seat && a.Sequence==seq &&
                   a.Round==w.Round && a.Battle=="").ToArray() is not [var move] ||
               w.After.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
               !revisions.TryGetValue((w.T,w.Frame),out var frames))return;
            string battle=JoinedNumber(b.P("BattleGuid")),id=change.After.Id;
            var explorer=JoinedOne(w.Before.P("Military"),"OwnArmies","ArmyGuid",id);
            int tile=explorer.I("TileIndex");
            if(battle=="" || !FieldFalse(explorer,"IsLocked") ||
               !FieldFalse(explorer.P("OwnCondition"),"IsLockedByBattle") ||
               !FieldFalse(explorer.P("OwnCondition"),"HasGoToAction") ||
               explorer.P("ViewerBattleSlot").ValueKind!=JsonValueKind.Null ||
               !LateContact(w.After,y.Actual,move.Scope,move.Pair,battle,id,tile,change.After.Members,false) ||
               ApproachAt(w.After,y,frames,move.Scope,move.Pair,battle,false) is not {} first)return;
            lateSettings.Add(new(move,battle,row.S("ActionId"),row.S("ReceiptId"),id,tile,change.After.Members,
                post,y.Snapshot.I("Revision"),y.NativeSha256,first));
            return;
        }
        if(w.Kind!="confirm_battle" || ApproachOrder(w,e) is not {} action ||
           lateSettings.Where(g=>g.Move.Scope.Turn==w.T && g.Move.Scope.Seat==w.Seat &&
               g.Move.Pair==action.Pair && g.Battle==action.Battle).ToArray() is not [var s])return;
        bool Candidate(J v,SimulationWitness sample,bool ready)=>LateContact(v,sample.Actual,s.Move.Scope,
            s.Move.Pair,s.Battle,s.Explorer,s.Tile,s.Members,ready);
        if(Candidate(w.Before,x,false) && Candidate(w.After,y,true))
            lateRechecks.Add(new(s,row.S("ActionId"),seq,pre,x.Snapshot.I("Revision"),x.NativeSha256));
    }

    static bool LateSequence(LateRecheck next,ApproachLeg consent,IEnumerable<PendingFight> pending,
        IEnumerable<OwnFight> sightings)
    {
        var s=next.Setting;var move=s.Move;var scope=move.Scope;var pair=move.Pair;
        var seen=s.First;var before=consent.Start;var after=consent.End;
        if(move.Battle!="" || !PositiveId(s.Battle) || s.Battle!=consent.Battle ||
           new[]{s.Battle,s.Explorer,pair.Actor,pair.Contact}.Distinct().Count()!=4 ||
           move.Entry!=null || consent.Entry!=null || scope!=consent.Scope || pair!=consent.Pair ||
           consent.Action!=next.Command || consent.Sequence!=next.Sequence || move.Sequence>=next.Sequence ||
           move.Round<1 || consent.Round!=move.Round+1 || !Guid.TryParseExact(pair.Token,"N",out var key) ||
           key==Guid.Empty || key.ToString("N")!=pair.Token ||
           !ApproachLater(move.Start,move.End) || !ApproachLater(move.End,seen) || !ApproachLater(before,after) ||
           !move.Start.Marker || !seen.Marker || !before.Marker || !after.Marker ||
           move.End.Site!=seen.Site || seen.Site!=before.Site || before.Site!=after.Site || before.Site==pair.Target ||
           s.Tile==seen.Site || s.Tile==pair.Target || s.Members.Length==0 || !UniquePositive(s.Members) ||
           move.Start.Members.Length==0 || !UniquePositive(move.Start.Members) ||
           move.Start.Members.Intersect(s.Members).Any() ||
           move.Start.Participants.Length!=0 || move.End.Participants.Length!=0 ||
           seen.Participants.Length!=move.Start.Members.Length ||
           !seen.Participants.SequenceEqual(before.Participants) || !before.Participants.SequenceEqual(after.Participants) ||
           new[]{move.End,seen,before,after}.Any(z=>!z.Members.SequenceEqual(move.Start.Members)) ||
           // Distinct observations, exactly one shared native reading. Never treat it as two samples.
           seen.Frame!=before.Frame || seen.Began!=before.Began || seen.Captured>=before.Captured ||
           seen.Observation!=move.End.Observation+1 || before.Observation!=seen.Observation+1 ||
           s.View.Length!=64 || next.View.Length!=64 || s.Native.Length!=64 ||
           s.View.Same(next.View) || s.Native!=next.Native || s.Revision<0 || s.Revision!=next.Revision ||
           pending.Where(z=>z.Seat==scope.Seat && z.Receipt==pair.Token).ToArray() is not [var q] ||
           q.Turn!=scope.Turn || q.Round!=move.Round || q.Frame!=move.End.Frame ||
           q.Army!=pair.Actor || q.Peer!=pair.Peer || q.Target!=pair.Contact)return false;
        var tied=sightings.Where(z=>z.Seat==scope.Seat && (z.Battle==s.Battle || z.Receipt==pair.Token)).ToArray();
        bool Point(int frame)=>tied.Where(z=>z.Frame==frame).ToArray() is [var at] &&
            at.Target==pair.Contact && at.State=="Confirmation";
        return tied.All(z=>LaterFight(q,z) && z.Turn==scope.Turn && z.Battle==s.Battle &&
            z.Frame>=seen.Frame && (z.Target==pair.Contact || z.Frame>after.Frame && z.Target is ("" or "0"))) &&
            Point(seen.Frame) && Point(after.Frame);
    }

    static bool LateLedger(LateRecheck next,ApproachLeg consent,J[] calls,J[] tools,J[] orders,J[] views)
    {
        var s=next.Setting;var move=s.Move;var scope=move.Scope;
        string[] actions=[move.Action,s.Toggle,consent.Action];
        string[] receipts=[move.Receipt,s.Receipt,consent.Receipt];
        string[] kinds=["goto_and_create_battle","toggle_auto_explore","confirm_battle"];
        string[] names=["attack","auto_explore","battle_command"];
        string[] native=["OrderGoToAndCreateBattle","OrderToggleAutoExplore","OrderBattleConfirmation"];
        ApproachPoint[] points=[move.Start,move.End,move.End,s.First,consent.Start,consent.End];
        bool Own(J v)=>v.I("Turn")==scope.Turn && v.I("EmpireIndex")==scope.Seat;
        bool Within(J v)=>Own(v) && v.I("Round")>=move.Round && v.I("Round")<=consent.Round;
        var reads=calls.Where(x=>Own(x) && x.I("CallSequence")>=move.Sequence &&
            x.I("CallSequence")<=consent.Sequence).ToArray();
        if(reads is not [var left,var right] || reads.Any(x=>!Valid(x) || x.I("SubPhaseIndex")!=1 ||
           x.S("PhaseKind")!="Interactive") || left.I("Round")!=move.Round || right.I("Round")!=consent.Round ||
           left.I("CallSequence")!=move.Sequence || right.I("CallSequence")!=consent.Sequence ||
           left.I("CallIndexWithinTurn")<=0 || right.I("CallIndexWithinTurn")!=left.I("CallIndexWithinTurn")+1 ||
           left.I("CommandCount")!=2 || right.I("CommandCount")!=1 ||
           actions.Any(string.IsNullOrWhiteSpace) || receipts.Any(string.IsNullOrWhiteSpace) ||
           actions.Distinct().Count()!=3 || receipts.Distinct().Count()!=3 ||
           orders.Count(Within)!=3 || tools.Count(Within)!=3 ||
           tools.Count(t=>t.I("ProviderCallSequence")==move.Sequence)!=2 ||
           tools.Count(t=>t.I("ProviderCallSequence")==consent.Sequence)!=1 ||
           orders.Count(x=>x.S("EngagementReceipt")==move.Pair.Token)!=1)return false;
        var tx=orders.Where(Within).ToArray();var batch=tools.Where(Within).ToArray();
        var seat=views.Where(v=>v.I("Turn")==scope.Turn && v.I("Seat")==scope.Seat).OrderBy(v=>v.I("Seq")).ToArray();
        int first=Array.FindIndex(seat,v=>v.S("ActionId")==move.Action);
        if(first<0 || seat.Length-first<6)return false;
        var pages=seat.Skip(first).Take(6).ToArray();
        for(int i=0;i<3;i++){
            var row=tx[i];var tool=batch[i];int call=i==2?consent.Sequence:move.Sequence;
            if(row.S("ActionId")!=actions[i] || row.S("ToolCallId")!=actions[i] || row.S("ReceiptId")!=receipts[i] ||
               row.S("PhaseKind")!="Interactive" || row.I("Round")!=(i==2?consent.Round:move.Round) ||
               row.S("ActionType")!=kinds[i] || row.S("OrderType")!=native[i] || row.S("Outcome")!="Applied" ||
               !SuccessfulOrder(row) || !AttemptIds(row,tool,1,0,1) ||
               (i==0?row.S("EngagementReceipt")!=move.Pair.Token:row.P("EngagementReceipt").Known()) ||
               tool.S("ToolName")!=names[i] || !tool.B("Succeeded") || !FieldFalse(tool,"PendingVerification") ||
               !FieldFalse(tool,"IsEndTurnGate") || tool.I("VerifiedActions")!=1 || tool.I("ProviderCallSequence")!=call ||
               orders.Count(z=>z.S("ActionId")==actions[i] || z.S("ToolCallId")==actions[i] ||
                   z.S("ReceiptId")==receipts[i])!=1 ||
               tools.Count(z=>z.S("ToolCallId")==actions[i] || z.S("ReceiptId")==receipts[i])!=1 ||
               views.Count(z=>z.S("ActionId")==actions[i])!=2)return false;
            for(int k=i*2;k<i*2+2;k++){
                var v=pages[k];string edge=k%2==0?"Input":"Returned";var d=tool.P("Delivery");
                if(v.S("ActionId")!=actions[i] || v.S("ActionType")!=kinds[i] || v.S("ToolName")!=names[i] ||
                   v.S("Stage")!=(k%2==0?"pre_action":"post_settle") || v.I("SandboxFrame")!=points[k].Frame ||
                   v.I("Seq")<0 || k>0 && v.I("Seq")<=pages[k-1].I("Seq") ||
                   v.S("Sha256").Length!=64 || !v.S("Sha256").All(char.IsAsciiHexDigit) ||
                   d.I("Schema")!=1 || d.I(edge+"Frame")!=points[k].Frame ||
                   d.I(edge+"Observation")!=points[k].Observation || Stamp(d,edge+"CapturedAtUtc")!=points[k].Captured)
                    return false;
            }
        }
        return pages[1].S("Sha256").Same(pages[2].S("Sha256")) &&
            pages[3].S("Sha256").Same(s.View) && pages[4].S("Sha256").Same(next.View) &&
            pages.Select(x=>x.S("Sha256")).Distinct(StringComparer.OrdinalIgnoreCase).Count()==5;
    }

    object LateApproachSettings()
    {
        var rows=new List<object>();
        foreach(var pair in directTargets.Where(d=>d.Order.Action=="goto_and_create_battle" &&
            d.Evidence is {State:"InTransit",Evidence:"ApproachRouteNoCombat"})){
            var a=pair.Order;
            bool Same(Outcome o)=>o.Turn==a.Turn && o.Seat==a.Seat && o.Sequence==a.Sequence && o.Round==a.Round;
            if(!directTargets.Any(x=>Same(x.Order) && x.Order.Action=="toggle_auto_explore"))continue;
            LateSetting? observed=null;ApproachLeg? consent=null;
            string Review(){
                if(directTargets.Where(x=>Same(x.Order)).ToArray() is not [var go,var set] ||
                   go.Order!=a || set.Order.Action!="toggle_auto_explore" ||
                   set.Evidence is not {State:"Match",Evidence:"ArmyAndExplorationSetting"} ||
                   !ConfirmedTarget(set) || !a.NativePaired || a.Acknowledged!="Match" || a.State!="Match" ||
                   a.Before is not {SimulationAligned:true} || a.After is not {SimulationAligned:true} ||
                   pair.Evidence.Post==null || !pair.Evidence.Post.Same(set.Evidence.Pre??"") ||
                   pair.Evidence.NativeAfter!=set.Evidence.NativeBefore)return "UnboundSetting";
                if(lateSettings.Where(z=>z.Move.Sequence==a.Sequence).ToArray() is not [var s] ||
                   s.Move.Scope.Turn!=a.Turn || s.Move.Scope.Seat!=a.Seat || s.Move.Round!=a.Round ||
                   s.Move.Start.Frame!=a.InputFrame || s.Move.End.Frame!=a.Frame || s.First.Frame!=set.Order.Frame ||
                   s.View!=set.Evidence.Post || s.Native!=set.Evidence.NativeAfter)return "UnboundLaterObservation";
                if(lateRechecks.Where(x=>x.Setting==s).ToArray() is not [var r])return "UnboundCandidateRecheck";
                if(approachLegs.Where(z=>z.Scope.Seat==a.Seat && z.Pair.Token==s.Move.Pair.Token &&
                       z.Battle!="").ToArray() is not [var end] ||
                   directTargets.Where(x=>x.Order.Sequence==r.Sequence).ToArray() is not [var target] ||
                   target.Order.Action!="confirm_battle" || target.Evidence.Evidence!="OwnBattleConfirmation" ||
                   target.Evidence.Pre!=r.View || target.Evidence.NativeBefore!=r.Native || !ConfirmedTarget(target))
                    return "UnboundOwnConfirmation";
                if(!transitProviders.Contains(a.Sequence) || !transitProviders.Contains(r.Sequence) ||
                   !LateLedger(r,end,calls,tools,orders,views))return "UnboundActionWindow";
                if(!LateSequence(r,end,marches,sightings))return "UnboundIdentityOrClocks";
                // Never remove the setting to satisfy the two-command rule.
                if(ApproachNoInterference(s.Move,end,tools) ||
                   ApproachMatched(s.Move,end,marches,sightings,orders))return "UnexpectedUninterruptedWindow";
                observed=s;consent=end;
                return "SameSiteBattleObservedAcrossSeparateSetting";
            }
            string status=Review();
            rows.Add(new{a.Turn,a.Seat,a.Round,a.Sequence,a.InputFrame,a.Frame,
                Immediate=pair.Evidence.State,ImmediateEvidence=pair.Evidence.Evidence,Diagnostic=status,
                SettingPostFrame=observed?.First.Frame,SettingPostObservation=observed?.First.Observation,
                OwnConfirmationCall=consent?.Sequence,OwnConfirmationInputObservation=consent?.Start.Observation,
                OwnReadyFrame=consent?.End.Frame,SharedNativeReading=observed==null?(bool?)null:true,
                CandidateListedWithoutJoinPermission=observed==null?(bool?)null:true,
                SettingInterposed=observed==null?(bool?)null:true,
                ApproachMarker=observed==null?null:observed.Move.End.Marker?"Present":"ExplicitZero",
                InitialDisplacementObserved=observed==null?(bool?)null:observed.Move.Start.Site!=observed.Move.End.Site,
                CausationClaimed=false,ArrivalClaimed=false,CombatOutcomeClaimed=false});
        }
        return new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,HistoricalChanges=0,
            Scope="Only a bound row shows a separate exploration setting and a later own readiness change. "+
                "Two player observations on one frame use one sample. A candidate listing does not establish participation or independence. "+
                "No attack attribution, delivery, arrival or result credit.",Rows=rows};
    }
}
