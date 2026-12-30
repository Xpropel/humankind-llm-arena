using J=System.Text.Json.JsonElement;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    void CompareEffects(ActionWitness w,J tool,J pre){
        var (t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Effect(string key,string x,string y,string? state=null)=>CheckValue("GameEffect",t,e,r,frame,kind+"."+key,x,y,state);
        void Feedback(string key,string x,string y,string? state=null)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,x,y,delivery??state);
        if(kind=="attach_territory_to_city"){CheckAttachment(w,tool);return;}
        if(kind=="move_army" && order=="OrderGoTo"){
            string army=p.P("armyGuid").Value();
            var own=f.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==army && a.I("OwnerEmpireIndex")==e).ToArray();
            if(own.Length!=1){Effect("OwnArmy","1",own.Length.ToString(),"NoUniqueSurvivor");return;}
            var a=own[0];string tile=p.P("tileIndex").Value();
            int width=b.At("Meta.WorldWidth").GetInt32(),x=arg.I("x"),y=arg.I("y");
            bool onTile=a.P("TileIndex").Value()==tile;
            var source=b.P("Military").List("OwnArmies").Where(z=>z.P("ArmyGuid").Value()==army).ToArray();
            int height=b.P("Meta").I("WorldHeight");
            bool mapped=source.Length==1 && KnownPosition(ArmyMark(source[0]),width,height,e) && KnownPosition(ArmyMark(a),width,height,e) &&
                f.P("Meta").I("WorldWidth")==width && f.P("Meta").I("WorldHeight")==height;
            bool committed=mapped && int.TryParse(tile,out var claimed) && RouteRecorded(source[0],a,claimed,e,width,height);
            bool intent=MoveSelection(arg,p,width,height);
            Effect("Intent","bound",intent && mapped?"bound":"different");
            Effect("Position",tile,a.P("TileIndex").Value(),!onTile?(committed?"InTransit":"PartialOrBlocked"):null);
            if(committed){
                bool signed=DeferredMessage(body,source[0],a,width,height,e,int.Parse(tile));
                if(!signed && intent && delivery==null)signed=FramedRouteWithInbox(w,tool,pre) || FramedEconomicRedirect(w,tool);
                Feedback("RouteSelected","specific",signed?"specific":"");
            }
            bool partialReported=false;
            if(intent && mapped && !onTile && !committed && int.TryParse(tile,out int goal) &&
               ShortTrip(b,f,e,army,goal) is {} trip){
                string match=StoppedText(trip,body);
                partialReported=match is "Complete" or "PositionOnly";
                CheckValue("StoppedMovement",t,e,r,frame,"PositionAndTarget","verified",partialReported?"verified":"different",delivery);
                CheckValue("StoppedMovement",t,e,r,frame,"RemainingMpAndExploration","verified",match=="Complete"?"verified":"different",
                    delivery??(match=="PositionOnly"?"PositionOnly":null));
                if(partialReported){
                    Feedback("Army",army,trip.Last.Army);
                    Feedback("Position",a.P("Column").Value()+","+a.P("Row").Value(),trip.Last.X+","+trip.Last.Y);
                }
            }
            if(!partialReported){
                bool stationary=committed && source[0].I("TileIndex")==a.I("TileIndex");
                var actual=Match(body,stationary?@"Army `(\d+)` (?:queued|redirected) `MultiTurnGoTo":@"Army `(\d+)` now at `\(");
                Feedback("Army",army,actual);
                string coords=Match(body,stationary?@"Army remains at `\((\d+,\d+)\)`":@"Army `\d+` now at `\((\d+,\d+)\)`");
                Feedback("Position",a.P("Column").Value()+","+a.P("Row").Value(),coords);
            }
            var revealed=f.At("Map.ExploredTileCount").D()-b.At("Map.ExploredTileCount").D();
            string seen=Match(body,@"NewlyRevealedHexes=`\+?(\d+)`");
            if(revealed>0||seen!="")Feedback("ExploredDelta",revealed?.ToString()??"",seen);
            foreach(var (label,key) in new[]{("Fame","Meta.OwnFameExact"),("Influence","Economy.InfluenceStockExact"),("Money","Economy.MoneyStockExact")}){
                var d=f.At(key).D()-b.At(key).D();
                var shown=DecimalOf(Match(body,label+@"=`([+\-.\d]+)`"));
                if(d!=null && (d!=0 || shown.HasValue))Feedback(label+"Delta",Number(d.Value),shown==null?"":Number(shown.Value));
            }
            return;
        }
        if(kind=="choose_narrative_event" && order=="OrderMakeNarrativeEventChoice"){
            string evt=p.P("eventGuid").Value(),choice=p.P("choiceIndex").Value();
            bool selected=arg.P("eventId").Value()==evt && arg.P("choice").Value()==choice;
            bool Has(J view)=>view.P("EventsAndNotifications").List("PendingNarrativeEvents").Count(x=>x.P("EventGuid").Value()==evt)==1;
            Effect("Intent","bound",selected?"bound":"different");
            var narrative=b.P("EventsAndNotifications");
            bool choiceActive=int.TryParse(choice,out int pick) && ActiveEvent(narrative,t,e,b.P("Meta").S("LoadId"),evt,pick);
            Effect("ChoiceOffered","bound",choiceActive?"bound":"other");
            bool read=f.P("EventsAndNotifications").B("NarrativeListComplete");
            Effect("Resolved","resolved",Has(b)&&!Has(f)?"resolved":"unexpected",!read?"ListIncomplete":null);
            Feedback("Event",evt,Match(body,@"Narrative event `(\d+)`"));
            Feedback("Choice",choice,Match(body,@"Choice `(\d+)`"));
            return;
        }
        if(ConfirmedTranscend(w)){CheckTranscend(w,tool);return;}
        if(kind is "evolve_culture" or "adopt_culture" or "confirm_culture_change" or "cancel_culture_change"){
            CheckCulture(w);return;
        }
        if((kind=="found_outpost" && order is "OrderArmySettle" or "OrderArmyConvertToCity") ||
            (kind=="goto_and_settle" && order=="OrderGoToAndSettle")){
            var guid=p.P("armyGuid").Value();
            int x=arg.I("x"),y=arg.I("y"),width=b.At("Meta.WorldWidth").GetInt32(),height=b.At("Meta.WorldHeight").GetInt32();
            string tile=p.P("tileIndex").Value();
            bool direct=kind=="found_outpost";
            bool convert=arg.B("convertIntoCity");
            bool intent=arg.P("armyId").Value()==guid && !string.IsNullOrEmpty(guid) && guid!="0"
                && x>=0 && y>=0 && x<width && y<height && tile==((long)width*y+x).ToString()
                && (arg.S("mode")=="" || arg.S("mode")== (direct?"direct":"move"))
                && bool.TryParse(p.P("convertIntoCity").Value(),out bool conversion) && conversion==convert
                && (!direct || (order=="OrderArmyConvertToCity")==convert);
            Effect("Intent","bound",intent?"bound":"different");
            var actors=b.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==guid).ToArray();
            bool bound=actors.Length==1 && actors[0].I("OwnerEmpireIndex")==e &&
                (!direct || actors[0].P("TileIndex").Value()==tile && actors[0].I("Column")==x && actors[0].I("Row")==y);
            Effect("Founder","bound",bound?"bound":"different");
            var sites=f.List("Settlements").Where(s=>s.P("TileIndex").Value()==tile).ToArray();
            Effect("TargetCount","1",sites.Length.ToString());
            if(sites.Length!=1)return;
            var site=sites[0];string siteId=site.P("SettlementGuid").Value(),status=site.S("Status");
            bool created=!string.IsNullOrEmpty(siteId)&&siteId!="0" && b.P("Settlements").ValueKind==System.Text.Json.JsonValueKind.Array
                && !b.List("Settlements").Any(s=>s.P("TileIndex").Value()==tile||s.P("SettlementGuid").Value()==siteId)
                && f.List("Settlements").Count(s=>s.P("SettlementGuid").Value()==siteId)==1;
            Effect("NewSite","unique",created?"unique":"invalid");
            Effect("Location",$"{x},{y}",$"{site.I("Column")},{site.I("Row")}");
            Effect("SettlementType","valid",(convert?status=="City":status is "Camp" or "BeingSettled")?"valid":"invalid");
            Feedback("Settlement",siteId,Match(body,@"settlementId=(\d+)"));
            Feedback("Destination",$"{site.I("Column")},{site.I("Row")}",Match(body,@"settlementId=\d+ at \((\d+,\d+)\)"));
            Feedback("Territory",site.P("MainTerritoryIndex").Value(),Match(body,@"in territory (\d+)\."));
            Feedback("Founded",status,NewSiteStatus(body));
            Feedback("Status",status,Match(body,@"Status (\w+)\."));
            foreach(string label in new[]{"Money","Influence"}){
                int i=0;
                foreach(var v in new[]{b,f}){
                    var amount=v.At("Economy."+label+"StockExact").D();
                    var shown=DecimalOf(Match(body,label+@" ([+\-.\d]+) -> ([+\-\d]+(?:\.\d+)?)",++i));
                    Feedback(label+(i==1?"Before":"After"),amount!=null?Number(amount.Value):"",shown!=null?Number(shown.Value):"");
                }
            }
            return;
        }
        if((kind=="evolve_outpost_to_city" && order=="OrderSettlementEvolveToCity") ||
           (kind=="split_army" && order=="OrderSplitArmy") || (kind=="transfer_units" && order=="OrderTransferUnits")){
            CheckTransition(w);return;
        }
        CheckValue("UnmappedOrder",t,e,r,frame,kind,order,"","Unhandled");
    }
}
