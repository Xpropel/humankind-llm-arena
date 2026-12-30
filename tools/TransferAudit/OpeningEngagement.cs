using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    private sealed record PendingFight(int Turn,int Seat,int Round,int Frame,string Army,int Peer,string Receipt,string Target="");
    private sealed record OwnFight(int Turn,int Seat,int Frame,string Battle,string Army,int Peer,string Receipt,string State,bool Bound,string Target="");
    private readonly List<PendingFight> marches=[];
    private readonly HashSet<OwnFight> sightings=[];
    private readonly List<object> engagementHistory=[];
    static bool PositiveId(string s)=>ulong.TryParse(s,System.Globalization.NumberStyles.None,
        System.Globalization.CultureInfo.InvariantCulture,out ulong id) && id>0 && s==id.ToString();
    static bool CurrentOwnContender(J battle,int owner,string actor) =>
        battle.I("AttackerEmpireIndex")==owner && battle.I("DefenderEmpireIndex")>=0 && battle.I("DefenderEmpireIndex")!=owner &&
        battle.P("AttackerMainArmyGuid").Value()==actor && battle.At("ViewerTurn.OwnContenderVerified").ValueKind==JsonValueKind.True &&
        battle.At("ViewerTurn.EmpireIndex").D()==owner && battle.At("ViewerTurn.BattleState").Value()==battle.S("BattleState") &&
        battle.S("BattleState")!="" && PositiveId(battle.P("BattleGuid").Value());

    void NoteEngagements(J view,int t,int e,int frame)
    {
        var active=view.P("Military").List("ActiveBattles").ToArray();
        foreach(var row in active.Where(v=>v.S("OwnEngagementReceipt")!="")){
            string ticket=row.S("OwnEngagementReceipt"),actor=row.P("AttackerMainArmyGuid").Value();
            bool valid=PositiveId(actor) && CurrentOwnContender(row,e,actor) &&
                active.Count(b=>b.S("OwnEngagementReceipt")==ticket)==1;
            var sight=new OwnFight(t,e,frame,row.P("BattleGuid").Value(),actor,row.I("DefenderEmpireIndex"),ticket,row.S("BattleState"),valid,row.P("DefenderMainArmyGuid").Value());
            sightings.Add(sight);
            NoteFirstDefender(view,row,sight);
        }
    }

    static bool LaterFight(PendingFight q,OwnFight z)=>z.Bound && z.Turn>=q.Turn && z.Seat==q.Seat && z.Frame>q.Frame &&
        z.Army==q.Army && z.Peer==q.Peer && z.Receipt==q.Receipt && Guid.TryParseExact(q.Receipt,"N",out var guid) && guid!=Guid.Empty;

    void EngagementLinks()
    {
        foreach(var q in marches){
            var hit=sightings.Where(x=>x.Receipt==q.Receipt && x.Seat==q.Seat).OrderBy(x=>x.Frame).ToArray();
            bool exact=hit.Length>0 && hit.All(x=>LaterFight(q,x)) && hit.Select(x=>x.Battle).Distinct().Count()==1 &&
                marches.Count(m=>m.Receipt==q.Receipt && m.Seat==q.Seat)==1;
            var first=exact?hit[0]:null;
            string? status=hit.Length==0?live?"Pending":"NoLaterObservation":!exact?"Mismatch":null;
            CheckValue("LaterEngagement",q.Turn,q.Seat,q.Round,q.Frame,"Receipt","one",exact?"one":"",status);
            var panels=first==null?Array.Empty<Check>():checks.Where(c=>c.Stage=="BattleToModel" && c.Seat==q.Seat &&
                c.Turn>=q.Turn && c.Frame>q.Frame && c.Key=="B"+first.Battle+".Identity" && c.Status=="Match" &&
                hit.Any(x=>x.Turn==c.Turn && x.Frame==c.Frame && x.Battle==first.Battle && checks.Any(k=>
                    k.Stage=="BattleToModel" && k.Turn==c.Turn && k.Seat==c.Seat && k.Round==c.Round && k.Frame==c.Frame &&
                    k.Key=="B"+x.Battle+".Phase" && k.Status=="Match" && k.Seen==x.State))).OrderBy(c=>c.Frame).ToArray();
            if(exact)CheckValue("LaterEngagement",q.Turn,q.Seat,q.Round,q.Frame,"BattlePanel","seen",
                panels.Length>0?"seen":"",panels.Length>0?null:live?"Pending":"NoBoundPanel");
            var early=first==null?null:verifiedAlerts.Where(x=>SameAlert(q,first,x)).OrderBy(x=>x.Frame).FirstOrDefault();
            var between=exact?currentBattlePages.Where(p=>Enclosed(q,hit,p))
                .OrderBy(p=>p.Frame).ThenBy(p=>p.Round).FirstOrDefault():null;
            var notice=exact?returnedNotices.Where(p=>BoundNotice(q,hit,p)).OrderBy(p=>p.Frame).FirstOrDefault():null;
            if(between!=null)CheckValue("LaterEngagement",q.Turn,q.Seat,q.Round,q.Frame,"PanelBetweenReceipts","seen","seen");
            if(notice!=null)CheckValue("LaterEngagement",q.Turn,q.Seat,q.Round,q.Frame,"ReturnedQueueAlert","seen","seen");
            engagementHistory.Add(new{q.Turn,q.Seat,q.Round,q.Frame,q.Army,q.Peer,ApproachOnlyAtSubmit=true,SameReceipt=exact,
                Battle=first?.Battle,FirstObservedFrame=first?.Frame,FirstState=first?.State,EarlierAlertFrame=early?.Frame,EarlierAlertRound=early?.Round,ModelPanelFrame=panels.FirstOrDefault()?.Frame,
                ModelPanelRound=panels.FirstOrDefault()?.Round,Observations=hit.Length,
                ReturnedQueueAlertFrame=notice?.Frame,ReturnedQueueAlertRound=notice?.Round,QueueAlertSha256=notice?.Digest,
                PanelBetweenReceiptsFrame=between?.Frame,PanelBetweenReceiptsRound=between?.Round,PanelBetweenReceiptsSha256=between?.Digest,
                PriorReceiptFrame=between==null?(int?)null:hit.Where(z=>z.Frame<between.Frame).Max(z=>z.Frame),
                LaterReceiptFrame=between==null?(int?)null:hit.Where(z=>z.Frame>between.Frame).Min(z=>z.Frame),
                FirstVisibleDefender=FirstVisibleDefender(q,first,hit)});
        }
    }

    void CheckBattleCreation(ActionWitness w,J ticket,J posted,J tool)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        bool approach=kind=="goto_and_create_battle";
        void Fact(string key,bool ok)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,"yes",ok?"yes":"no");
        void Reply(string key,bool ok)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,"shown",ok?"shown":"",delivery);
        string actor=p.S("attackerArmyGuid"),target=p.S("targetGuid");
        bool linked=ticket.Known() && SuccessfulOrder(ticket) && ticket.S("OrderType")==order &&
            order==(approach?"OrderGoToAndCreateBattle":"OrderCreateBattle");
        Fact("Intent",linked && PositiveId(actor) && PositiveId(target) && arg.P("armyId").Value()==actor &&
            arg.P("targetId").Value()==target && arg.S("mode")== (approach?"move":"direct"));
        if(!linked)return;
        J[] Army(J x)=>x.P("Military").List("OwnArmies").Where(v=>v.P("ArmyGuid").Value()==actor).ToArray();
        if(Army(b) is not [var src] || Army(f) is not [var dst]){Fact("Actor",false);return;}
        Fact("Actor",src.I("OwnerEmpireIndex")==e && dst.I("OwnerEmpireIndex")==e);
        if(!approach && MajorFieldBound(w,posted,tool) is {} major){
            Fact("VisibleMajorPairToConfirmation",true);
            bool seen=major.Receiver.HasValue;
            CheckValue("FeedbackFacts",t,e,r,frame,kind+".VisibleArmiesAndPendingConfirmation","shown",
                seen?"shown":"",delivery??(seen?null:"Unverified"));
            return;
        }
        if(!approach && FieldLink(posted,tool,w) is {} link){
            Fact("VisibleSelectionToConfirmation",true);
            bool sent=link.Receiver.HasValue;
            CheckValue("FeedbackFacts",t,e,r,frame,kind+".OwnArmyBattleIdConfirmationAndOptions","shown",sent?"shown":"",
                delivery??(sent?null:"Unverified"));
            return;
        }
        int tile=ticket.I("SubmittedTargetTile");
        J[] Active(J x)=>x.P("Military").List("ActiveBattles").ToArray();
        var previous=Active(b);
        bool haveRosters=b.At("Military.ActiveBattles").ValueKind==JsonValueKind.Array && f.At("Military.ActiveBattles").ValueKind==JsonValueKind.Array;
        if(approach && ticket.S("SubmittedTargetKind")=="Army" && dst.I("GoToDestinationTileIndex")==tile){
            var rivals=b.P("Military").List("VisibleForeignArmies").Where(row=>row.P("ArmyGuid").Value()==target).ToArray();
            string trace=ticket.S("EngagementReceipt");
            bool known=tile>=0 && SelectedArmyCell(b,arg,p,e)==tile;
            Fact("VisibleTarget",known);
            string status=ApproachPath(ticket);
            CheckValue("NativeApproach",t,e,r,frame,"DisclosedResult","Success",ticket.S("PathResultStatus"),status);
            bool options=ApproachOptions(arg,p) && status!="Mismatch";
            Fact("Route",options);
            bool started=src.P("GoToDestinationTileIndex").Value()!=tile.ToString() && dst.At("OwnCondition.HasGoToAction").ValueKind==JsonValueKind.True &&
                haveRosters && Guid.TryParseExact(trace,"N",out var guid) && guid!=Guid.Empty &&
                !previous.Concat(Active(f)).Any(row=>row.S("OwnEngagementReceipt")==trace);
            Fact("NewApproach",started);
            bool shortNotice=body==QueuedNotice(actor);
            Reply("QueuedOnly",body.Split('\n',2)[0].TrimEnd('\r')==QueuedNotice(actor));
            bool accurate=started && known && options && ApproachFeedback(body,actor,src,dst,b.P("Meta"),f.P("Meta"),e,tile);
            CheckValue("FeedbackFacts",t,e,r,frame,kind+".Position","shown",accurate?"shown":"",
                delivery??(shortNotice?"NotReported":null));
            if(started && known && options)marches.Add(new(t,e,r,frame,actor,rivals[0].I("OwnerEmpireIndex"),trace,target));
            return;
        }
        if(!approach && ticket.S("SubmittedTargetKind")=="MainBorough" &&
            ticket.P("SubmittedVisibleSettlement").ValueKind==JsonValueKind.Null){
            string? id=FoggedDistrictLink(w);
            Fact("BoundFoggedSite",id!=null);
            Reply("BoundFoggedBattle",id!=null && FoggedDistrictReply(w,id));
            return;
        }
        if(!approach && ticket.S("SubmittedTargetKind") is "District" or "MainBorough" && ticket.P("SubmittedVisibleSettlement").D()>0){
            string city=ticket.P("SubmittedVisibleSettlement").Value();
            bool toggle=arg.P("useInstantResolve").ValueKind==JsonValueKind.False && p.S("useInstantResolve")=="false";
            Fact("Manual",toggle);
            var tiles=b.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).ToArray();
            bool district=tile>=0 && tiles.Length==1 && tiles[0].S("VisibilityState")=="LiveVisible" &&
                tiles[0].P("VisibleDistrictGuid").Value()==target && tiles[0].S("DistrictName")!="";
            Fact("District",district);
            if(!district)return;
            var owners=b.P("Map").List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==tiles[0].I("TerritoryIndex")).ToArray();
            bool owned=owners.Length==1 && owners[0].P("SettlementGuid").Value()==city && owners[0].I("OwnerEmpireIndex")>=0 &&
                owners[0].I("OwnerEmpireIndex")!=e;
            Fact("TargetCity",owned);
            if(!owned)return;
            int peer=owners[0].I("OwnerEmpireIndex");
            var matches=Active(f).Where(row=>CurrentOwnContender(row,e,actor) && row.I("DefenderEmpireIndex")==peer &&
                !previous.Any(z=>z.P("BattleGuid").Value()==row.P("BattleGuid").Value()) &&
                row.S("BattleState")=="Siege" && row.S("BattleType")=="Siege" &&
                row.P("IsFinished").ValueKind==JsonValueKind.False).ToArray();
            Fact("NewBattle",haveRosters && matches.Length==1);
            if(matches.Length!=1)return;
            var battle=matches[0];string id=battle.P("BattleGuid").Value();
            Fact("OwnAttacker",dst.At("OwnCondition.IsLockedByBattle").ValueKind==JsonValueKind.True &&
                dst.I("TileIndex")==battle.I("BattleTileIndex") && battle.At("Report.AttackerTileIndex").D()==dst.I("TileIndex"));
            Fact("LiveSiege",f.P("Military").List("ActiveSieges").Count(x=>x.P("BattleGuid").Value()==id &&
                x.P("SettlementGuid").Value()==city && x.I("BesiegerEmpireIndex")==e && x.I("DefenderEmpireIndex")==peer &&
                x.S("ViewerRole")=="Besieger" && x.P("SiegeDataStale").ValueKind==JsonValueKind.False)==1);
            Reply("Battle",body.StartsWith($"SUCCESS: Siege verified for army {actor} in battleId={id} (Siege).",StringComparison.Ordinal));
            return;
        }
        CheckValue("GameEffect",t,e,r,frame,kind+".Variant","","","Unhandled");
    }
}
