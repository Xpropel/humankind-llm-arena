using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No hidden city or district is read from the second map. The only link to
    // the selected object is the opaque per-order receipt on the new battle.
    // A participant's slot, a lock or the name of the siege alone is insufficient.
    static string? FoggedDistrictLink(ActionWitness w)
    {
        var ticket=w.Primary;var arg=w.Args;var p=w.Parameters;
        var left=w.Before;var right=w.After;var a=left.P("Meta");var b=right.P("Meta");
        static bool Is(J row,string key,bool value)=>row.P(key).ValueKind==(value?JsonValueKind.True:JsonValueKind.False);
        static bool Null(J row,string key)=>row.P(key).ValueKind==JsonValueKind.Null;
        static bool Id(J j,string key,string id)=>j.P(key).ValueKind==JsonValueKind.Number &&
            j.P(key).TryGetUInt64(out ulong n) && n!=0 && n.ToString(CultureInfo.InvariantCulture)==id;
        static bool Num(J j,string name,int n)=>j.P(name).ValueKind==JsonValueKind.Number &&
            j.P(name).TryGetInt32(out int read) && read==n;
        static bool Set(J j,int count)=>j.ValueKind==JsonValueKind.Object && UniqueKeys(j) && j.EnumerateObject().Count()==count;
        static bool ArrayOfObjects(J v,string key)=>HasRows(v,key) &&
            v.List(key).All(x=>x.ValueKind==JsonValueKind.Object && UniqueKeys(x));

        string army=p.S("attackerArmyGuid"),target=p.S("targetGuid"),receipt=ticket.S("EngagementReceipt");
        int tile=ticket.I("SubmittedTargetTile");
        if(w.Kind!="create_battle" || w.Order!="OrderCreateBattle" || !SuccessfulOrder(ticket) ||
            !UniqueKeys(ticket) || ticket.S("ActionId")=="" || ticket.S("ActionType")!=w.Kind ||
            ticket.S("OrderType")!=w.Order || !Num(ticket,"OutcomeKind",1) ||
            ticket.S("SubmittedTargetKind")!="MainBorough" || !Null(ticket,"SubmittedVisibleSettlement") ||
            !Guid.TryParseExact(receipt,"N",out var token) || token==Guid.Empty ||
            !Set(p,3) || !PositiveId(army) || !PositiveId(target) || army==target || p.S("useInstantResolve")!="false" ||
            !Set(arg,4) || arg.S("mode")!="direct" || arg.S("armyId")!=army ||
            arg.S("targetId")!=target || !Is(arg,"useInstantResolve",false))return null;
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),count=a.I("NumberOfMajorEmpires");
        if(w.T<1 || w.Seat<0 || w.Seat>=count || count<2 || width<1 || height<1 ||
            tile<0 || !Num(ticket,"SubmittedTargetTile",tile) || tile>=(long)width*height ||
            !Num(b,"SandboxFrame",w.Frame) || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame ||
            a.P("SeatObservationSequence").D() is not >0 || b.P("SeatObservationSequence").D() is not decimal end ||
            end<=a.P("SeatObservationSequence").D() || Stamp(a,"CapturedAtUtc") is not {} started ||
            Stamp(b,"CapturedAtUtc") is not {} finished || started==default || finished<=started ||
            a.S("GameId")=="" || a.S("LoadId")=="" || !PositiveId(a.P("EmpireGuid").Value()) ||
            a.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        foreach(var v in new[]{left,right}){
            var m=v.P("Meta");var force=v.P("Military");var map=v.P("Map");
            if(!UniqueKeys(m) || !Is(m,"IsAlive",true) || !Null(m,"WorldSeed") || m.S("BridgeVersion")!="0.6.20" ||
                !Num(m,"Turn",w.T) || !Num(m,"EmpireIndex",w.Seat) || !Num(m,"NumberOfMajorEmpires",count) ||
                !Num(m,"WorldWidth",width) || !Num(m,"WorldHeight",height) ||
                m.P("WorldWrap").ValueKind!=a.P("WorldWrap").ValueKind ||
                !Id(m,"EmpireGuid",a.P("EmpireGuid").Value()) ||
                m.S("GameId")!=a.S("GameId") || m.S("LoadId")!=a.S("LoadId") ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !Is(map,"HexTilesIncluded",true) || !HasRows(map,"ExploredHexTiles") ||
                !HasRows(map,"ExploredTerritories") || !ArrayOfObjects(force,"ActiveBattles") ||
                !ArrayOfObjects(force,"OwnArmies") || !ArrayOfObjects(force,"ActiveSieges"))return null;
        }

        var cells=left.P("Map").List("ExploredHexTiles").ToArray();
        var fogged=right.P("Map").List("ExploredHexTiles").ToArray();
        if(cells.Where(x=>x.I("TileIndex")==tile).ToArray() is not [var site] ||
            !UniqueKeys(site) || site.S("VisibilityState")!="LiveVisible" || !Num(site,"TileIndex",tile) ||
            !Id(site,"VisibleDistrictGuid",target) || string.IsNullOrWhiteSpace(site.S("DistrictName")) ||
            cells.Count(x=>x.P("VisibleDistrictGuid").Value()==target)!=1 ||
            fogged.Where(x=>x.I("TileIndex")==tile).ToArray() is not [var fog] ||
            !UniqueKeys(fog) || !Num(fog,"TileIndex",tile) || fog.S("VisibilityState")!="ExploredFogged" ||
            !Null(fog,"VisibleDistrictGuid") || !Num(fog,"VisibleArmyGuid",0) ||
            fog.P("DistrictName").ValueKind!=JsonValueKind.String || fog.S("DistrictName")!="" ||
            fogged.Any(x=>x.P("VisibleDistrictGuid").Value()==target))return null;
        int territory=site.I("TerritoryIndex");
        foreach(var hex in new[]{site,fog})
            if(territory<0 || !Num(hex,"Column",tile%width) || !Num(hex,"Row",tile/width) ||
                !Num(hex,"TerritoryIndex",territory))return null;
        var x=left.P("Military");var y=right.P("Military");
        J[] Actors(J row)=>row.List("OwnArmies").Where(q=>q.P("ArmyGuid").Value()==army).ToArray();
        if(Actors(x) is not [var prior] || Actors(y) is not [var current] ||
            !Null(prior,"ViewerBattleSlot") || !Is(prior.P("OwnCondition"),"IsLockedByBattle",false) ||
            !Is(current.P("OwnCondition"),"IsLockedByBattle",true))return null;
        int pos=current.I("TileIndex"),slot=current.I("ViewerBattleSlot");
        foreach(var actor in new[]{prior,current})
            if(!Id(actor,"ArmyGuid",army) || !Num(actor,"OwnerEmpireIndex",w.Seat) || !Num(actor,"TileIndex",pos) ||
                pos<0 || pos==tile || pos>=(long)width*height || !Is(actor.P("OwnCondition"),"OwnRosterVerified",true))return null;
        var rows=y.List("ActiveBattles").ToArray();
        if(slot<0 || slot>=rows.Length || !Num(current,"ViewerBattleSlot",slot))return null;
        var battle=rows[slot];var own=battle.P("ViewerTurn");var report=battle.P("Report");
        string id=battle.P("BattleGuid").Value();int peer=battle.I("DefenderEmpireIndex");
        if(!Id(battle,"BattleGuid",id) || id==army || id==target || peer<0 || peer>=count ||
            !CurrentOwnContender(battle,w.Seat,army) || !Id(battle,"AttackerMainArmyGuid",army) ||
            !Num(battle,"AttackerEmpireIndex",w.Seat) || !Num(battle,"DefenderEmpireIndex",peer) ||
            !Num(battle,"ViewerBattleSlot",slot) || !Null(battle,"NativeBattleIndex") ||
            !Is(battle,"IsFinished",false) || !Is(battle,"IsAmbush",false) ||
            battle.S("BattleType")!="Siege" || battle.S("BattleState")!="Siege" ||
            !Num(battle,"BattleTileIndex",pos) || !Num(own,"EmpireIndex",w.Seat) ||
            own.S("OwnGroupRole")!="Attacker" || own.S("ViewerRole")!="Attacker" ||
            !Is(report,"Available",true) || report.S("SimulationBattleState")!="Siege" ||
            !Num(report,"AttackerTileIndex",pos) || !Num(report,"DefenderTileIndex",-1) ||
            battle.S("OwnEngagementReceipt")!=receipt ||
            rows.Count(z=>z.P("BattleGuid").Value()==id || z.P("AttackerMainArmyGuid").Value()==army ||
                z.S("OwnEngagementReceipt")==receipt || z.I("ViewerBattleSlot")==slot)!=1 ||
            x.List("ActiveBattles").Any(z=>z.P("BattleGuid").Value()==id || z.P("AttackerMainArmyGuid").Value()==army ||
                z.S("OwnEngagementReceipt")==receipt))return null;
        foreach(var v in new[]{left,right})
            if(v.P("Map").List("ExploredTerritories").Where(q=>q.I("TerritoryIndex")==territory).ToArray() is not [var region] ||
                !UniqueKeys(region) || !Num(region,"OwnerEmpireIndex",peer))return null;
        bool Participant(J r)=>r.List("BesiegingArmyGuids").Any(z=>z.Value()==army);
        if(y.List("ActiveSieges").Where(z=>z.P("BattleGuid").Value()==id || z.I("ViewerBattleSlot")==slot ||
                Participant(z)).ToArray() is not [var siege] || !Id(siege,"SiegeGuid",siege.P("SiegeGuid").Value()) ||
            !Id(siege,"BattleGuid",id) || !Num(siege,"ViewerBattleSlot",slot) || !Null(siege,"NativeBattleIndex") ||
            !Is(siege,"SiegeDataStale",false) || !Is(siege,"IsVisibleToViewer",true) ||
            siege.S("ViewerRole")!="Besieger" || !Num(siege,"BesiegerEmpireIndex",w.Seat) ||
            !Num(siege,"MainBesiegerEmpireIndex",w.Seat) || !Num(siege,"DefenderEmpireIndex",peer) ||
            !Participant(siege) || x.List("ActiveSieges").Any(z=>z.P("BattleGuid").Value()==id ||
                z.P("SiegeGuid").Value()==siege.P("SiegeGuid").Value() || Participant(z)))return null;
        var members=siege.List("BesiegingArmyGuids").ToArray();
        if(members.Any(z=>z.ValueKind!=JsonValueKind.Number || !z.TryGetUInt64(out ulong n) || n==0) ||
            members.Select(z=>z.GetUInt64()).Distinct().Count()!=members.Length)return null;
        return id;
    }

    static bool FoggedDistrictReply(ActionWitness w,string id)
    {
        string text=$"Siege verified for army {w.Parameters.S("attackerArmyGuid")} in battleId={id} (Siege). "+
            "The game linked your accepted order to this battle. The selected district is now under fog. "+
            $"Inspect view_panel(tab=\"military\",targetId=\"battle:{id}\").";
        var previous=w.Before.P("Military").List("ActiveBattles").Select(q=>q.P("BattleGuid").Value()).ToHashSet();
        var active=w.After.P("Military").List("ActiveBattles").Where(z=>!previous.Contains(z.P("BattleGuid").Value()) &&
            z.P("IsFinished").ValueKind==JsonValueKind.False && (z.I("AttackerEmpireIndex")==w.Seat ||
            z.I("DefenderEmpireIndex")==w.Seat)).Take(2).ToArray();
        if(active is not [var battle] || battle.P("BattleGuid").Value()!=id ||
            w.After.P("Military").List("ActiveSieges").Where(z=>z.P("BattleGuid").Value()==id).ToArray() is not [var siege])
            return false;
        int peer=battle.I("DefenderEmpireIndex"),col=battle.I("BattleColumn"),row=battle.I("BattleRow");
        int width=w.After.At("Meta.WorldWidth").GetInt32();
        if(col<0 || col>=width || row<0 || (long)row*width+col!=battle.I("BattleTileIndex") ||
            w.After.P("Diplomacy").List("MajorRelations").Where(z=>z.I("OtherEmpireIndex")==peer).ToArray() is not [var other] ||
            !System.Text.RegularExpressions.Regex.IsMatch(other.S("OtherEmpireName"),@"\A[A-Za-z0-9 _'-]{1,96}\z"))return false;
        // The native banner lists the current legal siege options in a fixed order.
        // A changed banner or an unsupported localized label receives no credit.
        var turn=battle.P("ViewerTurn");var commands=new List<string>();
        if(turn.B("CanContinueSiegeNow") && !turn.B("WantsToContinueSiege") &&
            siege.B("WaitingForBesiegerFirstAction"))commands.Add("continue");
        if(siege.B("CanLaunchAssault"))commands.Add("assault");
        if(turn.B("CanAbandonSiegeNow"))commands.Add("abandon");
        if(!commands.Contains("continue"))return false;
        text+=$"\n- **[NEW ACTIVE BATTLE ALERT]** `battleId=\"{id}\"` @ ({col},{row}) "+
            $"(State=`Siege`, Attacker=E{w.Seat} (You) vs Defender=E{peer} ({other.S("OtherEmpireName")})). "+
            $"Options via `siege_command(battleId=\"{id}\", action=<{string.Join("|",commands)}>)`.";
        var expected="SUCCESS: "+text;
        var body=w.Body.Replace("\r\n","\n");
        if(w.Primary.S("VerificationMessage")!=text || !body.StartsWith(expected,StringComparison.Ordinal) ||
            body.Contains('\0') || body.Contains('\r') || body.Contains(w.Primary.S("EngagementReceipt"),StringComparison.OrdinalIgnoreCase))return false;
        string suffix=body[expected.Length..];
        return suffix=="" || suffix.StartsWith("\n",StringComparison.Ordinal) &&
            !new[]{"SUCCESS:","ERROR","WARNING","Siege verified","battleId=","your accepted order","unverified","repeat the attack","[NEW ACTIVE BATTLE ALERT]"}
                .Any(q=>suffix.Contains(q,StringComparison.OrdinalIgnoreCase));
    }
}
