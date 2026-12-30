using J=System.Text.Json.JsonElement;
using static Source;
using System.Globalization;
using System.Text.Json;

internal sealed partial class Trial {
    // A command-specific event and an independent army sample answer different questions.
    // Keep this rule limited to a one-member army removed with a single explicit unit id.
    sealed record SingleRemoval(string Army,string Unit,int Tile,int Territory,J Source,J Member);
    static bool IsSingleDisband(ActionWitness w)=>w.Kind=="disband_units" && w.Order=="OrderDisbandUnits" &&
        w.Args.S("op")=="disband" && w.Primary.P("ObservedDisband").I("UnitsBefore")==1;
    static bool DecimalId(string id)=>ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out ulong n) &&
        n!=0 && id==n.ToString(CultureInfo.InvariantCulture);
    static SingleRemoval? SingleSelection(ActionWitness w){
        var p=w.Parameters;var args=w.Args;var ticket=w.Primary;var claim=ticket.P("ObservedDisband");
        string id=p.S("entityGuid"),uid=p.S("unitGuids");
        if(!IsSingleDisband(w) || w.T<1 || w.Seat<0 || !DecimalId(id) || !DecimalId(uid) || id==uid ||
           !UniqueKeys(p) || !UniqueKeys(args) || !UniqueKeys(ticket) || p.EnumerateObject().Count()!=2 ||
           args.EnumerateObject().Count()!=3 || args.S("armyId")!=id || args.S("units")!=uid ||
           !SuccessfulOrder(ticket) || ticket.I("OutcomeKind")!=1 || ticket.S("ActionId")=="" ||
           ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
           claim.S("ActionId")!=ticket.S("ActionId") || claim.S("OrderType")!=w.Order ||
           claim.I("ViewerEmpireIndex")!=w.Seat || claim.I("Turn")!=w.T ||
           claim.P("ArmyGuid").ValueKind!=JsonValueKind.Number || claim.P("ArmyGuid").Value()!=id ||
           claim.P("SquadronGuid").ValueKind!=JsonValueKind.Null || claim.P("SquadronEvent").ValueKind!=JsonValueKind.Null ||
           claim.P("UnitsRemaining").ValueKind!=JsonValueKind.Null || claim.S("ReleaseType")!="Disbanded" ||
           claim.List("RemovedUnitGuids").ToArray() is not [var removed] ||
           removed.ValueKind!=JsonValueKind.Number || removed.Value()!=uid ||
           new[]{"ObservedBuyout","ObservedEndRound","ObservedTargetDeath","ObservedBattleMove","ObservedWallBreach"}
               .Any(k=>ticket.P(k).Known()))return null;
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        int tile=claim.I("TileIndex"),width=first.I("WorldWidth"),height=first.I("WorldHeight");
        if(tile<0 || width<1 || height<1 || tile>=(long)width*height || first.I("SandboxFrame")<0 ||
           last.I("SandboxFrame")!=w.Frame || w.Frame<=first.I("SandboxFrame") ||
           first.I("SeatObservationSequence")<=0 || first.I("SeatObservationSequence")>=last.I("SeatObservationSequence") ||
           first.S("BridgeVersion")=="" || first.S("BridgeVersion")!=last.S("BridgeVersion") ||
           claim.S("GameId")=="" || claim.S("LoadId")=="")return null;
        J source=default,member=default;
        bool Roster(J v,bool before){
            var m=v.P("Meta");var military=v.P("Military");
            if(m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T || !m.B("IsAlive") ||
                m.S("GameId")!=claim.S("GameId") || m.S("LoadId")!=claim.S("LoadId") || m.P("WorldSeed").Known() ||
                m.I("WorldWidth")!=width || m.I("WorldHeight")!=height ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !HasRows(military,"OwnArmies") || !HasRows(military,"OwnSquadrons"))return false;
            var armies=military.List("OwnArmies").ToArray();
            if(military.I("OwnArmyCount")!=armies.Length || military.I("OwnArmiesTotalCount")!=armies.Length)return false;
            var actors=new HashSet<string>();var units=new HashSet<string>();
            foreach(var army in armies){
                string key=army.P("ArmyGuid").Value();
                if(army.I("OwnerEmpireIndex")!=w.Seat || !DecimalId(key) || !actors.Add(key) || !HasRows(army,"Units") ||
                    army.I("UnitsTotalCount")!=army.List("Units").Count())return false;
                foreach(var unit in army.List("Units")){
                    string selected=unit.P("UnitGuid").Value();
                    if(!DecimalId(selected) || !units.Add(selected))return false;
                    if(selected==uid){
                        if(!before || key!=id || army.I("UnitsTotalCount")!=1 || army.I("TileIndex")!=tile ||
                           army.I("Row")!=tile/width || army.I("Column")!=tile%width ||
                           army.P("IsMercenary").ValueKind!=JsonValueKind.False ||
                           army.P("IsLocked").ValueKind!=JsonValueKind.False)return false;
                        source=army;member=unit;
                    }
                }
            }
            foreach(var squadron in military.List("OwnSquadrons"))
                if(squadron.I("OwnerEmpireIndex")!=w.Seat || !HasRows(squadron,"Units") ||
                    squadron.List("Units").Any(x=>!DecimalId(x.P("UnitGuid").Value()) || x.P("UnitGuid").Value()==uid))
                    return false;
            return actors.Contains(id)==before && units.Contains(uid)==before;
        }
        return Roster(w.Before,true) && Roster(w.After,false) && source.Known() && member.Known()?
            new(id,uid,tile,source.I("TerritoryIndex"),source,member):null;
    }
    static bool SingleClock(ActionWitness w,J tool){
        var d=tool.P("Delivery");
        bool ObservedAt(J v,string side){
            var m=v.P("Meta");
            return d.I(side+"Observation")==m.I("SeatObservationSequence") && d.I(side+"Frame")==m.I("SandboxFrame") &&
                DateTimeOffset.TryParse(d.S(side+"CapturedAtUtc"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var a) &&
                DateTimeOffset.TryParse(m.S("CapturedAtUtc"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var b) &&
                a==b;
        }
        return tool.S("ToolName")=="army_upkeep" && tool.I("Turn")==w.T && tool.I("EmpireIndex")==w.Seat &&
            tool.I("Round")==w.Round && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 && tool.B("Succeeded") &&
            tool.P("PendingVerification").ValueKind==JsonValueKind.False && d.I("Schema")==1 &&
            ObservedAt(w.Before,"Input") && ObservedAt(w.After,"Returned");
    }

    static string ObservedDisbandDetail(ActionWitness w,SingleRemoval selected){
        static decimal? NumberRead(J row,string key)=>row.P(key+"Exact").D() is decimal exact &&
            row.P(key).D() is decimal shown && (float)shown==(float)exact?exact:null;
        var start=w.Before.P("Economy");var end=w.After.P("Economy");
        int pop=selected.Member.I("PopCost");
        if(pop is <0 or >10000 || NumberRead(selected.Member,"Upkeep") is not decimal fee || fee<0 || fee>int.MaxValue ||
           NumberRead(selected.Source,"Upkeep")!=fee || start.I("FixedPointScale")<=0 ||
           start.I("FixedPointScale")!=end.I("FixedPointScale") ||
           NumberRead(start,"UnitCollectionUpkeep") is not decimal cost || NumberRead(end,"UnitCollectionUpkeep") is not decimal current ||
           cost is <int.MinValue or >0 || current is <int.MinValue or >0 ||
           NumberRead(start,"MoneyNet") is not decimal previous || NumberRead(end,"MoneyNet") is not decimal net)return "";
        string text=$" Unit {selected.Unit} had upkeep {Number(fee)} per turn and population cost {pop}."+
            $" F{w.Before.P("Meta").I("SandboxFrame")} to F{w.Frame} observations. Unit upkeep expense {Number(-cost)} to {Number(-current)} per turn. Net money {Number(previous)} to {Number(net)} per turn.";
        J[] City(J v)=>v.List("Settlements").Where(x=>x.I("MainTerritoryIndex")==selected.Territory).Take(2).ToArray();
        if(selected.Territory>=0 && City(w.Before) is [var old] && City(w.After) is [var now] &&
            DecimalId(old.P("SettlementGuid").Value()) && old.P("SettlementGuid").Value()==now.P("SettlementGuid").Value() &&
            old.S("Status")=="City" && now.S("Status")=="City" && old.S("CityFlags")=="None" && now.S("CityFlags")=="None" &&
            old.I("TileIndex")>=0 && old.I("TileIndex")==now.I("TileIndex") &&
            old.P("Population").D() is decimal a && now.P("Population").D() is decimal b &&
            a>=0 && b>=0 && a<=int.MaxValue && b<=int.MaxValue && decimal.Truncate(a)==a && decimal.Truncate(b)==b)
            text+=$" City {old.P("SettlementGuid").Value()} population {Number(a)} to {Number(b)}.";
        return text+" Other changes during these frames can affect the totals.";
    }
    static (bool Confirmed,bool Detailed) SingleDisbandReply(ActionWitness w,SingleRemoval selected){
        string basic=$"Verified removal of 1 unit(s). Army {selected.Army} was disbanded.";
        string suffix=ObservedDisbandDetail(w,selected);
        string delivered=ActionBody(w.Body,w.Before,w.After,w.Seat);
        string recorded=w.Primary.S("VerificationMessage").Replace("\r\n","\n");
        if(delivered!="SUCCESS: "+recorded || delivered.Split("SUCCESS: ",StringSplitOptions.None).Length!=2)
            return (false,false);
        string original=recorded.Split('\n',2)[0].TrimEnd('\r');
        bool detail=suffix!="" && original==basic+suffix;
        return (original==basic || detail,detail);
    }
    // The matched event proves the selected member, not a refund or the
    // cause of a city population change. Reject unsupported extra claims.
    static bool BoundSingleRemoval(ActionWitness w,J tool,J row,int slot,int count)
    {
        var d=tool.P("Delivery");
        return w.Delivery==null && row.S("ActionId")==tool.S("ToolCallId") &&
            OwnSingleActionBound(w,row,tool,slot,count,"army_upkeep") &&
            DraftCancellationClock(tool,w.Before,w.After) &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") &&
            VerifiedBody(d,w.Body)==w.Body && tool.S("ErrorCode")=="" &&
            !d.P("MovementAlert").Known() && !d.P("PanelAlert").Known() && !d.P("ReadAlert").Known();
    }
    void CheckSingleDisband(ActionWitness w,J tool,J row,int slot,int count){
        var proof=SingleClock(w,tool)?SingleSelection(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"disband_units.SelectedMemberReleased","verified",
            proof!=null?"verified":"",proof==null?"Unverified":null);
        if(proof==null)return;
        bool wrapped=tool.At("Delivery.OrderText").ValueKind!=JsonValueKind.Undefined ||
            w.Body.StartsWith(DisbandFame,StringComparison.Ordinal);
        (bool Confirmed,bool Detailed) shown=wrapped
            ? (DisbandNoticeReply(w,tool,proof)?(true,true):(false,false))
            : SingleDisbandReply(w,proof);
        string? state=w.Delivery;
        if(!wrapped && state==null && shown.Confirmed){
            if(!BoundSingleRemoval(w,tool,row,slot,count))state="UnboundRemovalReceipt";
            else{
                string message=w.Primary.S("VerificationMessage").Replace("\r\n","\n");
                int split=message.IndexOf('\n');
                if(message.Contains('\r') || split>=0 && (ScopedProgress(w,false) is not {Length:>0} tail ||
                   message[split..]!=tail))state="UnverifiedRemovalNotices";
            }
            if(state!=null)shown=(false,false);
        }
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"disband_units.RemovalCountAndArmy","shown",
            shown.Confirmed?"shown":"",state);
        CheckValue("DisbandDetail",w.T,w.Seat,w.Round,w.Frame,"disband_units.MemberAndObservations","shown",
            shown.Detailed?"shown":"",state??(shown.Confirmed && !shown.Detailed?"HistoricalSummaryOnly":null));
    }

    static TargetAssessment SingleDisbandTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows){
        if(rows.Count(c=>c.Stage=="GameEffect" && c.Key=="disband_units.SelectedMemberReleased" && c.Status=="Match" &&
            c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)!=1 ||
            SingleSelection(w) is not {} chosen || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight"))
            return Unread("UnboundSingleRemoval");
        bool? Check(SimulationWitness sample,bool before){
            if(!HasRows(sample.Actual,"Armies") || sample.Snapshot.I("DetailSchema")!=3 ||
                sample.Snapshot.I("Turn")!=w.T || sample.Snapshot.I("Frame")!=sample.Frame ||
                sample.Snapshot.I("One")!=sample.Scale || sample.Scale!=w.Before.At("Economy.FixedPointScale").D() ||
                !Digest(sample.Actual.GetRawText()).Same(sample.NativeSha256))return null;
            var seenArmies=new HashSet<string>();var members=new HashSet<string>();
            foreach(var army in sample.Actual.List("Armies")){
                string key=army.P("Id").Value();
                if(army.P("Id").ValueKind!=JsonValueKind.Number || !DecimalId(key) ||
                    !seenArmies.Add(key) || !HasRows(army,"Units"))return null;
                foreach(var u in army.List("Units")){
                    if(u.ValueKind!=JsonValueKind.Number || !DecimalId(u.Value()) || !members.Add(u.Value()))return null;
                    if(u.Value()==chosen.Unit && (!before || key!=chosen.Army))return false;
                }
                if(key==chosen.Army && (!before || army.I("Column")!=chosen.Tile%sample.Width ||
                    army.I("Row")!=chosen.Tile/sample.Width || army.List("Units").ToArray() is not [var only] ||
                    only.Value()!=chosen.Unit))return false;
            }
            var projected=(before?w.Before:w.After).P("Military").List("OwnArmies").ToArray();
            if(!seenArmies.SetEquals(projected.Select(x=>x.P("ArmyGuid").Value())) ||
               !members.SetEquals(projected.SelectMany(x=>x.List("Units")).Select(u=>u.P("UnitGuid").Value())))return null;
            return seenArmies.Contains(chosen.Army)==before && members.Contains(chosen.Unit)==before;
        }
        var initial=Check(a,true);var final=Check(b,false);
        if(initial==null || final==null)return Unread("IncompleteDisbandRosters");
        // Covers only the named army and member. No attribution of population, income or expenses.
        return Observed(initial==true && final==true,"SelectedMemberAndArmyRemoved");
    }
}
