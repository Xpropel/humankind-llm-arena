using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The operator and the player's ViewerTurn counters both originate in BattleReport.
    // Only OwnRoundFlags samples a different field. Never promote this diagnostic to a
    // second observation of a defender, damage, a victim or the cause of a death.
    internal sealed record SharedAttackIndex(int Issued,int Received,bool OwnHealthUnreported)
    {
        public string Source=>"SharedNativeReport";
        public bool DirectCounterRoseOnce=>true;
        public bool LastOwnActorBound=>true;
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? VisibleArenaTilesAtBothEnds {get;init;}
        public bool BattleSightOnlyAtBothEnds=>VisibleArenaTilesAtBothEnds!=true;
        public bool StrategicSightGranted=>false;
        public bool QualifiedCellReadings=>true;
        public bool OwnKillCountersUnchanged=>true;
        public bool SignedPrimaryLine=>true;
        public bool IndependentDefender=>false;
        public bool DirectCredit=>false;
        // A sender can be checked after the recipient. Keep this dependency off the report.
        [System.Text.Json.Serialization.JsonIgnore]
        internal int? InboxProvider {get;init;}
    }
    static bool ExactOwnEcho(J tool,J message,J call,string body)=>
        message.S("role")=="tool" && message.S("tool_call_id")==tool.S("ToolCallId") &&
        (!message.P("name").Known() || message.S("name")=="battle_command") && TypedEcho(call,tool) &&
        body!="" && message.S("content")==body && VerifiedBody(tool.P("Delivery"),body)==body;

    readonly List<(int Slot,SharedAttackIndex Index,object Expanded)> pendingOwnIndices=[];

    // CompareProvider returns the raw reply match before later calls have been
    // checked. At the end of CompareMessages also require the full passage for
    // each individual call, including a sender processed in another seat.
    bool MilitaryPassage(int sequence) => sequence>0 && transitProviders.Contains(sequence) &&
        calls.Where(c=>c.I("CallSequence")==sequence).Take(2).ToArray() is [var call] && SignPassage(call);

    void CompleteOwnIndices()
    {
        foreach(var (slot,item,expanded) in pendingOwnIndices)
            if(MilitaryPassage(item.Issued) && MilitaryPassage(item.Received) &&
               (item.InboxProvider is not int sender || MilitaryPassage(sender)))
                tacticalGapNotes[slot]=expanded;
        pendingOwnIndices.Clear();
    }

    // Read only the selected seat's already-bound witnesses and visible player facts.
    // WithOwnStrike has already checked both AsOf revisions, the live actor masks, the
    // selection and the combat event ticket. No lookups by target, owner or nearby frame.
    SharedAttackIndex? DeliveredOwnIndex(ActionWitness w,J order,J tool,Check[] rows,TargetAssessment ev,
        TacticalGap gap,SimulationWitness? a,SimulationWitness? b)=>
        ReadDeliveredOwnIndex(w,order,tool,rows,ev,gap,a,b,DecodeVerifiedView);

    SharedAttackIndex? ReadDeliveredOwnIndex(ActionWitness w,J order,J tool,Check[] rows,TargetAssessment ev,
        TacticalGap gap,SimulationWitness? a,SimulationWitness? b,Func<string,int,int,int,string,bool,J> read)
    {
        if(ev.State!="Unavailable" || ev.Evidence!="NoSameClockContactOwner" ||
            gap is not {Category:"OwnerOutsideMajorSeats",ScopedPair:true,OwnCommandPair:true,
                TargetOutsideMajorSeats:true,HasSameClockOwnerPair:false,BeforeVisibleLivingCell:true,
                AcknowledgementBoundary:false,OwnActorOnly:"OwnActorDeployedAtOrigin"} ||
            gap.AfterVisibleLivingCell!=true || gap.OwnRoundFlags!="OwnRoundHasAttackedRaised" ||
            w.Kind!="battle_tactical" || w.Order!="OrderBattleAttack" || w.Parameters.S("operation")!="attack_unit" ||
            w.Delivery!=null || w.Phase!=1 || w.Seat is <0 or >=4 || a==null || b==null ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            ev.NativeBefore!=a.NativeSha256 || ev.NativeAfter!=b.NativeSha256 ||
            ev.Pre?.Length!=64 || ev.Post?.Length!=64 || ev.Pre.Same(ev.Post) ||
            !order.Known() || !tool.Known())return null;
        string battle=w.Parameters.S("battleGuid"),actor=w.Parameters.S("battleUnitGuid");
        var prior=Identified(a.Actual,"Battles",battle);
        var now=Identified(b.Actual,"Battles",battle);
        var before=prior.P("OwnDirectIndex");var after=now.P("OwnDirectIndex");
        if(!WholeObject(before,3) || !WholeObject(after,3) || before.I("Schema")!=1 || after.I("Schema")!=1 ||
            before.I("Direct") is <0 or >=2048 || after.I("Direct")!=before.I("Direct")+1 ||
            after.P("LastOwnActor").Value()!=actor || !int.TryParse(w.Parameters.S("tileIndex"),out int target) ||
            target<0 || target>=(long)a.Width*a.Height)return null;

        // All IDs below are already-owned battle units. No opposing identifiers leave this method.
        bool arena=OneBattle(w.Before,battle).P("ViewerTurn").List("VisibleArenaTiles").Any(t=>t.D()==target);
        Dictionary<string,(string Member,string Army,int Tile,int Direct,int Kills)> roster=new();
        bool OwnOnly(J v,J native,J counter,bool last){
            var panel=OneBattle(v,battle);var turn=panel.P("ViewerTurn");var controls=native.P("Controls");
            if(panel.I("ArenaSize")<=0 || !turn.B("RequireManualBattles") || turn.P("AutoDeploy").ValueKind!=JsonValueKind.False ||
                turn.S("ViewerRole")!=native.S("Role") || !controls.B("Acting") ||
                controls.P("Automatic").ValueKind!=JsonValueKind.False ||
                !HasRows(turn,"BattleSightOnly") || !HasRows(turn,"VisibleArenaTiles") ||
                turn.List("BattleSightOnly").Count(t=>t.D()==target)!=(arena?0:1) ||
                turn.List("VisibleArenaTiles").Count(t=>t.D()==target)!=(arena?1:0))return false;
            // Require the same projection category twice. A live hex alone never
            // establishes sight or detection of the contact in either battle view.
            var local=turn.List("BattleSightOnly").Select(x=>x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out int i)?i:-1).ToArray();
            var world=turn.List("VisibleArenaTiles").Select(x=>x.ValueKind==JsonValueKind.Number && x.TryGetInt32(out int i)?i:-1).ToArray();
            if(local.Length+world.Length>panel.I("ArenaSize") || local.Intersect(world).Any() ||
                world.Distinct().Count()!=world.Length || world.Any(t=>t<0 || t>=(long)a.Width*a.Height) ||
                local.Any(t=>t<0 || t>=(long)a.Width*a.Height) ||
                local.Distinct().Count()!=local.Length ||
                v.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==target).Take(2).ToArray()
                    is not [var label] || !UniqueKeys(label) || label.S("VisibilityState")!=(arena?"LiveVisible":"Detected") ||
                label.I("Column")!=target%a.Width || label.I("Row")!=target/a.Width ||
                panel.List("BattleUnits").Where(u=>u.I("TileIndex")==target).Take(2).ToArray() is not [var visible] ||
                visible.P("BattleSightOnly").ValueKind!=(arena?JsonValueKind.False:JsonValueKind.True) || !visible.B("IsVisibleToViewer") ||
                visible.P("IsDead").ValueKind!=JsonValueKind.False || visible.S("State")!="Deployed" ||
                visible.P("OwnBattleUnitGuid").Known())return false;
            var shown=panel.P("Report").List("Units").ToArray();
            if(shown.Where(u=>u.I("TileIndex")==target).Take(2).ToArray() is not [var contact] ||
                visible.I("EmpireIndex")!=contact.I("EmpireIndex") || visible.I("EmpireIndex")<4 ||
                visible.S("DefinitionName")!=contact.S("DefinitionName") ||
                arena && (visible.P("CombatHealthRatio").D() is not decimal hp || hp!=contact.P("HealthRatio").D()) ||
                contact.P("CanAttack").Known() || contact.P("CanMove").Known() || contact.P("ViewerTurn").Known() ||
                contact.P("UnitGuid").D()!=0 || contact.P("BattleUnitGuid").D()!=0 || contact.P("ArmyGuid").D()!=0)
                return false;
            var own=shown.Where(u=>u.I("EmpireIndex")==w.Seat).ToArray();
            var units=native.List("Units").ToArray();
            var who=counter.P("LastOwnActor");
            if(own.Length==0 || units.Length!=own.Length || last && roster.Count!=own.Length ||
                who.ValueKind!=JsonValueKind.Number || !who.TryGetUInt64(out var id) ||
                (id==0)!=(counter.I("Direct")==0) || !UniquePositive(own.Select(u=>u.P("UnitGuid").Value())) ||
                !UniquePositive(own.Select(u=>u.P("BattleUnitGuid").Value())))return false;
            int sum=0;bool endpoint=id==0;
            foreach(var row in own){
                string key=row.P("BattleUnitGuid").Value(),member=row.P("UnitGuid").Value(),army=row.P("ArmyGuid").Value();
                var found=Identified(native,"Units",key);var status=row.P("ViewerTurn");
                int n=status.I("AttackCount"),kills=row.I("UnitsKilled"),pos=row.I("TileIndex");
                if(n is <0 or >2048 || sum>2048-n || kills<0 || status.I("MoveAttackCount")!=0 ||
                    !PositiveId(army) || !row.B("IsVisibleToViewer") || row.P("IsDead").ValueKind!=JsonValueKind.False ||
                    row.P("IsUndeployed").ValueKind!=JsonValueKind.False || found.S("State")!="Deployed" ||
                    row.S("BattleUnitState")!="Deployed" || pos<0 || pos>=(long)a.Width*a.Height ||
                    row.I("Column")!=pos%a.Width || row.I("Row")!=pos/a.Width || TileOf(found,last?b:a)!=pos)return false;
                if(who.Value()==key && n>0)endpoint=true;
                sum+=n;
                if(!last){
                    if(!roster.TryAdd(key,(member,army,pos,n,kills)))return false;
                }else if(!roster.TryGetValue(key,out var old) || member!=old.Member || army!=old.Army || pos!=old.Tile ||
                    n!=old.Direct+(key==actor?1:0) || kills!=old.Kills)return false;
            }
            return endpoint && sum==counter.I("Direct");
        }
        if(!OwnOnly(w.Before,prior,before,false) || !OwnOnly(w.After,now,after,true))return null;

        string uid=order.S("ActionId");
        if(!AttemptIds(order,tool,w.Phase,0,1) || uid!=tool.S("ToolCallId") || uid!=w.Primary.S("ActionId") ||
            order.I("Turn")!=w.T || order.I("EmpireIndex")!=w.Seat || order.I("Round")!=w.Round ||
            !SuccessfulOrder(order) || order.S("Outcome")!="Applied" || order.S("ActionType")!=w.Kind ||
            order.S("OrderType")!=w.Order || !OrderedPairs(order.P("Parameters"),w.Parameters) ||
            orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("ActionId")==uid)!=1 ||
            orders.Count(x=>x.S("ReceiptId")==order.S("ReceiptId"))!=1 ||
            tools.Count(x=>x.S("ReceiptId")==order.S("ReceiptId"))!=1 ||
            tool.S("ToolName")!="battle_command" || !tool.B("Succeeded") ||
            tool.P("ErrorCode").Known() && (tool.P("ErrorCode").ValueKind!=JsonValueKind.String || tool.S("ErrorCode")!="") ||
            tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || !DraftCancellationClock(tool,w.Before,w.After) ||
            !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} signed] ||
            signed.Call!=tool.I("ProviderCallSequence") || signed.Digest!=Digest(order.S("ReceiptId")) ||
            !deploymentReaders.TryGetValue(tool,out int next) || next<=signed.Call ||
            tool.At("Delivery.OrderText").Known() || tool.At("Delivery.MovementAlert").Known() ||
            VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
            new[]{"VerificationMessage","ObservedTargetDeath","ObservedTargetImpact"}.Any(k=>!SameData(order.P(k),w.Primary.P(k))))
            return null;
        bool Passed(string key)=>rows.Count(c=>c.Stage=="FeedbackFacts" && c.Key==key && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)==1;
        bool MissingHealth(Check c)=>c.Stage=="FeedbackFacts" && c.Status=="NotReported" && c.Key=="attack_unit.HP"+actor &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame;
        if(rows.Count(MissingHealth)>1 || rows.Any(r=>r.Stage is ("OrderReceipt" or "ExecutionPair" or "ActionFrames" or "GameEffect" or "FeedbackFacts")
                && r.Status!="Match" && !MissingHealth(r)) || !Passed("attack_unit.Message") ||
            !Passed("attack_unit.Amount") || !Passed("Impact.CellReadingsQualified") ||
            ContactAtImpact(w,w.Primary) is not {ActorDied:false} h)return null;
        string round=w.Parameters.S("round");
        string line=$"Battle {battle} recorded your attack_unit in round {round}. "+
            $"The selected contact's native damage ratio for this attack was {h.Hit.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)}. "+
            h.Text()+$" Check battle:{battle}:roster for current actions.";
        if(w.Primary.S("VerificationMessage")!=line)return null;
        string reply="SUCCESS: "+line;
        int? sender=null;
        if(w.Body!=reply){
            if(!arena || BoundAttackInbox(w,tool,ev,reply,read) is not int source)return null;
            sender=source;
        }
        return new(signed.Call,next,rows.Any(MissingHealth)){
            VisibleArenaTilesAtBothEnds=arena?true:null,InboxProvider=sender};
    }
}
