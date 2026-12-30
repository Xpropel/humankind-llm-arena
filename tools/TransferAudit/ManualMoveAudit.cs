using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A receipt-only exception. Never expose an auto-exploration endpoint to
    // ReadMovePair, TransitMotion, historical route hand-offs or native scoring.
    static bool ManualMoveClaim(ActionWitness w)
    {
        if(w.Delivery!=null)return false;
        string vm=w.Primary.S("VerificationMessage");
        bool Either(string token)=>vm.Contains(token,StringComparison.Ordinal) || w.Body.Contains(token,StringComparison.Ordinal);
        return Either("AutoExplore changed ") && (Either("Own order ") || Either("Map marker unconfirmed at the reported position."));
    }

    bool ManualMoveBound(ActionWitness w,J tool,MovePairFact pair)
    {
        var ticket=w.Primary;var d=tool.P("Delivery");
        string id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId"),vm=ticket.S("VerificationMessage");
        if(!pair.Active || w.Phase!=1 || w.Delivery!=null || !WholeObject(w.Args,4) || !WholeObject(w.Parameters,3) ||
           w.Args.I("maxTurns")<=0 || w.Parameters.S("maxTurns")!=w.Args.I("maxTurns").ToString(CultureInfo.InvariantCulture) ||
           ticket.S("PathResultStatus")!="Success" || !PlainOfferTicket(ticket) || !QueueReceiptKey(receipt) ||
           !FieldFalse(tool,"IsEndTurnGate") || tool.P("ErrorCode").Known() &&
           (tool.P("ErrorCode").ValueKind!=JsonValueKind.String || tool.S("ErrorCode")!="") ||
           d.P("March").Known() || d.P("SeaForecast").Known() || !BoundOrderScope(w,tool) ||
           orders.Where(x=>x.S("ReceiptId")==receipt).Take(2).ToArray() is not [var row] ||
           tools.Count(x=>x.S("ReceiptId")==receipt)!=1 || !OwnSingleActionBound(w,row,tool,0,1,"move_army") ||
           row.S("PhaseKind")!="Interactive" || row.S("PathResultStatus")!="Success" ||
           row.S("VerificationMessage")!=vm || !SuccessfulOrder(row) ||
           !transitEchoes.TryGetValue(tool,out var echo) || !echo.Immediate || echo.Tools<1 ||
           echo.Issued!=tool.I("ProviderCallSequence") || echo.Received<=echo.Issued || echo.Round!=w.Round+1 ||
           echo.ActionSha!=Digest(id) || echo.ReceiptSha!=Digest(receipt))return false;

        string? core=d.P("OrderText").ValueKind==JsonValueKind.Undefined
            ?MovementReply(d.P("MovementAlert"),w.Body,vm):BoundOrderBody(w,tool);
        if(core!="SUCCESS: "+vm || vm.Contains('\r') || vm.Split('\n') is not [var head,var summary] ||
           summary!=pair.Text || w.Body.Split("AutoExplore changed ").Length!=2 ||
           w.Body.Split("Army `").Length!=2 || w.Body.Split("MultiTurnGoTo=").Length!=2 ||
           w.Body.Split("Destination (").Length!=2)return false;

        var a=JoinedOne(w.Before.P("Military"),"OwnArmies","ArmyGuid",pair.Id);
        var b=JoinedOne(w.After.P("Military"),"OwnArmies","ArmyGuid",pair.Id);
        var leg=new TransitLeg(pair.Id,a.I("TileIndex"),b.I("TileIndex"),b.I("GoToDestinationTileIndex"),a.I("UnitsTotalCount"),"Selected");
        if(leg.From==leg.To || !ManualEndpoint(w.Before,tool,leg,false,out _) ||
           !ManualEndpoint(w.After,tool,leg,true,out bool missing))return false;
        // A present own flag needs no warning. An explicit zero requires the
        // entire original warning. Missing/null and other flags never qualify.
        return missing==summary.EndsWith(TransitMapNote,StringComparison.Ordinal) &&
            (!missing || TransitMapGap(w,a,b)) && ManualMainLine(w,pair,a,b,head);
    }

    static bool ManualEndpoint(J view,J tool,TransitLeg leg,bool last,out bool missing)
    {
        missing=false;
        var m=view.P("Meta");var side=view.P("Military");var army=OfferArmy(tool,leg,view,last);
        int width=m.I("WorldWidth"),tile=army.I("TileIndex");
        var roster=side.List("OwnArmies").ToArray();
        if(!army.Known() || m.S("BridgeVersion")!="0.6.20" || JoinedNumber(m.P("EmpireGuid"))=="" ||
           width<1 || tile<0 || leg.Target<0 || army.I("TerritoryIndex")<0 ||
           roster.Length!=side.I("OwnArmyCount") || roster.Length!=side.I("OwnArmiesTotalCount") ||
           roster.Count(x=>x.I("TileIndex")==tile)!=1 || army.S("State")!="Idle" ||
           !FieldFalse(army,"IsLocked") || !FieldFalse(army,"IsRetreating") || !IsReadyFlag(army,"IsOnWater") ||
           army.P("ViewerBattleSlot").ValueKind!=JsonValueKind.Null || army.P("NativeBattleIndex").ValueKind!=JsonValueKind.Null ||
           !FieldFalse(army.P("OwnCondition"),"CanFurtherGoToAction") || last && army.I("GoToDestinationTurn")<0 ||
           !HasRows(side,"VisibleForeignArmies") || !HasRows(side,"OwnSquadrons") || !HasRows(side,"ActiveBattles") ||
           side.List("VisibleForeignArmies").Any(x=>!x.Known() || x.I("TileIndex")==tile || x.P("ArmyGuid").Value()==leg.Army))return false;
        var ids=army.List("Units").Select(x=>JoinedNumber(x.P("UnitGuid"))).ToHashSet();
        if(ids.Count!=leg.Members || ids.Contains("") ||
           side.List("OwnSquadrons").Any(x=>!HasRows(x,"Units") ||
              x.List("Units").Any(u=>JoinedNumber(u.P("UnitGuid"))=="" || ids.Contains(u.P("UnitGuid").Value()))))return false;
        // An own Reinforcements candidate alone is NOT a participant.
        foreach(var fight in side.List("ActiveBattles")){
            var report=fight.P("Report");
            if(fight.ValueKind!=JsonValueKind.Object || report.Known() && report.ValueKind!=JsonValueKind.Object ||
               report.P("Units").Known() && !HasRows(report,"Units") ||
               fight.P("AttackerMainArmyGuid").Value()==leg.Army || fight.P("DefenderMainArmyGuid").Value()==leg.Army ||
               report.At("Attacker.ArmyGuid").Value()==leg.Army || report.At("Defender.ArmyGuid").Value()==leg.Army ||
               report.List("Units").Any(u=>!u.Known() || u.P("ArmyGuid").Value()==leg.Army || ids.Contains(u.P("UnitGuid").Value())))return false;
        }

        var cells=view.P("Map").List("ExploredHexTiles");
        J Live(int i)=>cells.Where(x=>x.I("TileIndex")==i || x.I("Column")==i%width && x.I("Row")==i/width)
            .Take(2).ToArray() is [var h] && h.I("TileIndex")==i && h.I("Column")==i%width &&
            h.I("Row")==i/width && h.S("VisibilityState")=="LiveVisible"?h:default;
        var here=Live(tile);var flag=here.P("VisibleArmyGuid");
        if(!Live(leg.Target).Known() || here.I("TerritoryIndex")!=army.I("TerritoryIndex") ||
           flag.ValueKind!=JsonValueKind.Number || !flag.TryGetUInt64(out ulong n) ||
           (n==0?!last:JoinedNumber(flag)!=leg.Army))return false;
        missing=n==0;
        return cells.Count(h=>h.S("VisibilityState")=="LiveVisible" && h.P("VisibleArmyGuid").Value()==leg.Army)==(missing?0:1);
    }

    // Compare the entire ordinary head, not just an AutoExplore suffix.
    // Do not infer implicit path steps, sight beyond the map or a collection.
    static bool ManualMainLine(ActionWitness w,MovePairFact pair,J a,J b,string head)
    {
        int first=w.Before.P("Map").I("ExploredTileCount"),last=w.After.P("Map").I("ExploredTileCount");
        if(first<0 || last<first || a.P("MovementSpeed").ValueKind!=JsonValueKind.Number ||
           b.P("MovementSpeed").ValueKind!=JsonValueKind.Number || !a.P("MovementSpeed").TryGetSingle(out float old) ||
           !b.P("MovementSpeed").TryGetSingle(out float speed) || old<=0 || speed<=0 ||
           b.B("IsOnWater") && !FieldFalse(b,"CanLostAtSea"))return false;
        float Ratio(J actor)=>actor.List("Units").Min(u=>u.P("MovementRatio").GetSingle());
        float prior=Ratio(a),now=Ratio(b),left=now*speed;
        var ci=CultureInfo.InvariantCulture;
        string share=(now*100f).ToString("F0",ci);
        if(now is >0 and <1 && share is "0" or "100")share=(now*100f).ToString("G6",ci);
        string mp=left is >0f and <0.05f?
            FormattableString.Invariant($"`<0.1/{speed:0.0}` (`>0%`, {left:G6} MP. Check map_route to see whether there is 1 final step left this turn.)"):
            FormattableString.Invariant($"`{left:0.0}/{speed:0.0}` (`{share}%`)");
        if(old==speed && prior>now)
            mp+=FormattableString.Invariant($" [Observed MP {prior*speed:0.###} -> {left:0.###}. ")+
                "Base terrain costs alone may differ from the actual path. Check map_route before movement.]";
        if(a.B("IsOnWater")!=b.B("IsOnWater") && now<=0.0001f)
            mp+=b.B("IsOnWater")?", Embarked Land->Water (non-Harbor embark consumes remaining turn MP)":
                ", Disembarked Water->Land (non-Harbor disembark consumes remaining turn MP)";
        string start=FormattableString.Invariant($"Army `{pair.Id}` now at `{pair.At}` in Terr#{b.I("TerritoryIndex")} (MP={mp}, MultiTurnGoTo=`{pair.Goal}`, NewlyRevealedHexes=`+{last-first}`, LiveCuriosityPins=`");
        string end="`) Destination "+pair.Goal+" remains active. Arrival is unconfirmed. Read your army again before issuing another order."+
            FormattableString.Invariant($" AutoExplore changed True -> False for army {pair.Id} (F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame}). It is already off. No disable order needed.");
        int pins=ManualVisiblePins(w.After);
        return pins>=0 && head==start+pins.ToString(ci)+end;
    }

    // Count only the public DTO's actionable entries, including the separate
    // detected-through-fog case. This is neither a live contact nor a pickup.
    static int ManualVisiblePins(J view)
    {
        var map=view.P("Map");int era=view.P("EraAndCulture").I("CurrentEraIndex");
        if(!HasRows(map,"VisibleCollectibles") || era<0)return -1;
        int width=view.P("Meta").I("WorldWidth"),height=view.P("Meta").I("WorldHeight"),pins=0;
        const string prefix="Curiosity_Era";
        foreach(var c in map.List("VisibleCollectibles")){
            if(!c.B("IsAvailableToCollect") || c.B("IsCollected"))continue;
            string kind=c.S("CollectibleType");
            if(kind.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && kind.Length>prefix.Length &&
               char.IsDigit(kind[prefix.Length]) && kind[prefix.Length]-'0'!=era)continue;
            int tile=c.I("TileIndex"),key=c.I("CollectibleIndex");
            if(!FieldFalse(c,"IsCollected") || key<0 || tile<0 || tile>=(long)width*height ||
               c.I("Column")!=tile%width || c.I("Row")!=tile/width ||
               map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var h] ||
               h.I("Column")!=c.I("Column") || h.I("Row")!=c.I("Row") || h.I("TerritoryIndex")!=c.I("TerritoryIndex"))return -1;
            if(h.S("VisibilityState") is "LiveVisible" or "Visible"){
                if(c.B("IsVisible") && h.I("CollectibleIndex")==key)pins++;
            }else if(h.S("VisibilityState") is "ExploredFogged" or "Detected"){
                if(c.B("DetectedThroughFog"))pins++;
            }else return -1;
        }
        return pins;
    }
}
