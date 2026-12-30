using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    // Called only after Exploration and ExploreEcho. This is an optional signed
    // sentence about two readings, never a movement or destination witness.
    bool ExploreRouteReceipt(ActionWitness w,J tool,ExploreState a,ExploreState b)
    {
        var first=w.Before.P("Meta");var last=w.After.P("Meta");var d=tool.P("Delivery");
        var id=w.Primary.S("ActionId");var receipt=tool.S("ReceiptId");
        if(w.Phase!=1 || w.Delivery!=null || a.On || !b.On || a.Id!=b.Id ||
           (a.X,a.Y,a.Territory)!=(b.X,b.Y,b.Territory) || w.Args.S("armyId")!=a.Id ||
           first.S("BridgeVersion")!="0.6.20" || JoinedNumber(first.P("EmpireGuid"))=="" ||
           JoinedNumber(first.P("EmpireGuid"))!=JoinedNumber(last.P("EmpireGuid")) ||
           !IsReadyFlag(first,"WorldWrap") || !SameData(first.P("WorldWrap"),last.P("WorldWrap")) ||
           w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(w.Primary) ||
           tool.S("TargetKey")!="auto_explore:"+a.Id+":true" || tool.S("ToolCallId")!=id ||
           !Guid.TryParseExact(receipt,"N",out var guid) || guid==Guid.Empty ||
           !FieldFalse(tool,"IsEndTurnGate") || tool.P("ErrorCode").Known() && tool.P("ErrorCode").Value()!="" ||
           !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           d.EnumerateObject().Any(p=>p.Value.Known() && p.Name is not
               ("Schema" or "BodyChars" or "BodySha256" or "InputFrame" or "ReturnedFrame" or
                "InputObservation" or "ReturnedObservation" or "InputCapturedAtUtc" or "ReturnedCapturedAtUtc")))return false;

        // Keep the existing exact received-body chain. The ordinal is within
        // one tool, not within the possibly multi-tool assistant message.
        bool SameSeat(J entry)=>entry.I("Turn")==w.T && entry.I("EmpireIndex")==w.Seat;
        bool Related(J entry)=>entry.S("ReceiptId")==receipt || SameSeat(entry) && entry.S("ToolCallId")==id;
        if(tools.Where(x=>Related(x) || SameSeat(x) && x.P("Observation").List("ActionIds").Any(s=>s.Value()==id))
               .Take(2).ToArray() is not [var chosen] || !chosen.Equals(tool) ||
           orders.Where(x=>Related(x) || SameSeat(x) && x.S("ActionId")==id).Take(2).ToArray() is not [var row] ||
           row.S("PhaseKind")!="Interactive" || !SuccessfulOrder(row) ||
           !OwnSingleActionBound(w,row,tool,0,1,"auto_explore") ||
           !attemptLinks.TryGetValue(row,out var links) ||
           links is not [{Slot:0,Count:1,State:"ExactToolBody"} link] ||
           link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(receipt) ||
           tool.P("Observation").List("ActionIds").ToArray() is not [{ValueKind:JsonValueKind.String}])return false;

        int width=first.I("WorldWidth");
        if(ReadExploreRoute(w.Before,a,tool,"Input") is not {} initial ||
           ReadExploreRoute(w.After,b,tool,"Returned")!=initial)return false;
        string expected=ExploreBody(a,b,true)+FormattableString.Invariant(
            $" Existing destination ({initial.Tile%width},{initial.Tile/width}) remains active in both readings. Check the route before ordering another move.");
        return w.Body==expected && row.S("VerificationMessage")==expected[9..] &&
            w.Primary.S("VerificationMessage")==expected[9..];
    }

    static (int Tile,int Turns)? ReadExploreRoute(J v,ExploreState state,J tool,string side)
    {
        var m=v.P("Meta");var f=v.P("Military");var d=tool.P("Delivery");
        var o=m.P("SeatObservationSequence");var stamp=d.P(side+"Observation");
        var rows=f.List("OwnArmies").ToArray();var id=state.Id;
        if(o.ValueKind!=JsonValueKind.Number || !o.TryGetInt64(out long n) || n<1 ||
           stamp.ValueKind!=JsonValueKind.Number || !stamp.TryGetInt64(out long received) || n!=received ||
           !HasRows(f,"ActiveBattles") || !HasRows(f,"OwnSquadrons") || !HasRows(f,"VisibleForeignArmies") ||
           rows.Length!=f.I("OwnArmyCount") || rows.Length!=f.I("OwnArmiesTotalCount") ||
           !UniquePositive(rows.Select(x=>JoinedNumber(x.P("ArmyGuid")))) ||
           rows.Any(x=>x.I("OwnerEmpireIndex")!=m.I("EmpireIndex")) ||
           rows.Where(x=>JoinedNumber(x.P("ArmyGuid"))==id).ToArray() is not [var army] ||
           tool.At("Observation."+side).List("Selections").ToArray() is not [var echo] ||
           JoinedNumber(echo.At("OwnExploration.ArmyGuid"))!=id)return null;
        int width=m.I("WorldWidth"),position=army.I("TileIndex"),target=army.I("GoToDestinationTileIndex");
        int turns=army.I("GoToDestinationTurn");var c=army.P("OwnCondition");
        bool Free(string key)=>army.P(key).ValueKind==JsonValueKind.Null ||
            army.P(key).ValueKind==JsonValueKind.Number && army.P(key).TryGetInt32(out int index) && index<0;
        if(army.S("State")!="Idle" || !FieldFalse(army,"IsLocked") || !FieldFalse(army,"IsRetreating") ||
           !Free("NativeBattleIndex") || !Free("ViewerBattleSlot") || !FieldFalse(c,"IsLockedByBattle") ||
           !c.B("OwnRosterVerified") || !c.B("HasGoToAction") || !c.B("CanFurtherGoToAction") ||
           state.Awake is not ("Awake" or "Sleep" or "SleepUntilHealed" or "SkipOneTurn") ||
           !army.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().SequenceEqual(state.Members) ||
           turns<0 || target<0 || target==position || target>=(long)width*m.I("WorldHeight"))return null;

        bool Here(J x)=>x.I("TileIndex")==position || x.I("Column")==state.X && x.I("Row")==state.Y;
        bool ContainsMember(J x)=>state.Members.Contains(x.P("UnitGuid").Value());
        if(rows.Count(Here)!=1 || f.List("VisibleForeignArmies").Any(x=>!x.Known() || Here(x) || x.P("ArmyGuid").Value()==id) ||
           rows.Where(x=>x.P("ArmyGuid").Value()!=id).Concat(f.List("OwnSquadrons"))
               .Any(x=>!HasRows(x,"Units") || x.List("Units").Any(u=>!u.Known() || ContainsMember(u))))return null;
        foreach(var active in f.List("ActiveBattles")){
            var report=active.P("Report");
            if(active.ValueKind!=JsonValueKind.Object || active.P("AttackerMainArmyGuid").Value()==id ||
               active.P("DefenderMainArmyGuid").Value()==id || report.At("Attacker.ArmyGuid").Value()==id ||
               report.At("Defender.ArmyGuid").Value()==id || report.Known() && (!HasRows(report,"Units") ||
               report.List("Units").Any(u=>!u.Known() || u.P("ArmyGuid").Value()==id || ContainsMember(u))))return null;
        }
        var map=v.P("Map").List("ExploredHexTiles");
        if(!ApproachMarker(v,position,id,false,out _) || map.Count(Here)!=1 ||
           map.Any(x=>x.ValueKind!=JsonValueKind.Object) ||
           map.Where(x=>x.I("TileIndex")==target || x.I("Column")==target%width && x.I("Row")==target/width)
               .Take(2).ToArray() is not [var cell] || cell.I("TileIndex")!=target || cell.I("Column")!=target%width ||
           cell.I("Row")!=target/width || cell.S("VisibilityState")!="LiveVisible")return null;
        return (target,turns);
    }
}
