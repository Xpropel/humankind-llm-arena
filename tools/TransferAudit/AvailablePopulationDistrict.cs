using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A direct purchase has its own construction id. It must not consume the
    // queue head. This branch is limited to a visible, retained Exploitation.
    static bool IsAvailablePopulationDistrict(ActionWitness w)=>w.Kind=="buyout_available_construction" &&
        w.Order=="OrderBuyoutAvailableConstructionWithPopulation" && w.Parameters.S("currency")=="Population" &&
        w.Parameters.S("constructibleName").StartsWith("Extension_",StringComparison.Ordinal) &&
        w.Primary.At("ObservedBuyout.Project").ValueKind==JsonValueKind.Null;

    static PeopleExtension? ReadAvailablePopulationDistrict(ActionWitness w)
    {
        var a=w.Args;var cmd=w.Parameters;var t=w.Primary;var proof=t.P("ObservedBuyout");
        string city=cmd.S("settlementGuid"),item=cmd.S("constructibleName"),key=proof.P("ConstructionId").Value();
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        int tile=proof.I("TileIndex"),x=a.I("x"),y=a.I("y"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        int paid=proof.I("PopulationInvested"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(!IsAvailablePopulationDistrict(w) || w.T<1 || w.Seat<0 || w.Round<1 || w.Phase<0 ||
            !WholeObject(a,6) || !WholeObject(cmd,4) || !a.B("available") || a.S("mode")!="pop" ||
            !PositiveId(city) || a.P("cityId").Value()!=city || !MemoryName(item) || a.S("item")!=item ||
            width<=0 || height<=0 || (long)width*height>int.MaxValue || x<0 || x>=width || y<0 || y>=height ||
            tile!=x+(long)y*width || cmd.S("tileIndex")!=tile.ToString() ||
            !UniqueKeys(t) || !SuccessfulOrder(t) || t.I("OutcomeKind")!=1 || string.IsNullOrWhiteSpace(t.S("ActionId")) ||
            t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || proof.S("OrderType")!=w.Order ||
            t.S("ActionId")!=proof.S("ActionId") || proof.S("DefinitionName")!=item ||
            proof.P("SettlementGuid").ValueKind!=JsonValueKind.Number || proof.P("SettlementGuid").Value()!=city ||
            proof.P("ConstructionId").ValueKind!=JsonValueKind.Number || !PositiveId(key) ||
            proof.I("ViewerEmpireIndex")!=w.Seat || proof.I("Turn")!=w.T || proof.S("HasBeenBuyWith")!="Population" ||
            paid<=0 || paid>16777215 || !proof.B("Completed") || !proof.B("HasBeenBoughtOut") || proof.S("FailureFlags")!="None" ||
            new[]{"OrderCurrencyType","MoneyPaidExact","InfluencePaidExact","CompletionMoneyPaidExact","CompletionPopulationInvestedExact"}
                .Any(k=>proof.P(k).ValueKind!=JsonValueKind.Null) ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
            m.I("SeatObservationSequence")<1 || n.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
            m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            m.P("WorldWrap").ValueKind!=n.P("WorldWrap").ValueKind ||
            Stamp(m,"CapturedAtUtc") is not {} earlier || !(Stamp(n,"CapturedAtUtc")>earlier) ||
            !PositiveId(m.P("EmpireGuid").Value()) || m.P("EmpireGuid").Value()!=n.P("EmpireGuid").Value())return null;
        var left=OrderedState(w.Before,w.T,w.Seat,city);var right=OrderedState(w.After,w.T,w.Seat,city);
        if(left==null || right==null || left.Binding!=right.Binding || left.Rows.Length!=right.Rows.Length ||
            left.Rows.Any(r=>r.P("ConstructionId").Value()==key || r.I("TargetTileIndex")==tile) ||
            !left.Rows.Zip(right.Rows).All(z=>SameQueueItem(z.First,z.Second,false) &&
                z.First.S("Category")==z.Second.S("Category")))return null;
        bool Captured(J c){
            string flags=c.S("CityFlags");
            return int.TryParse(flags,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int bits)
                ? bits>=0 && (bits&2)!=0 : flags.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
                    .Contains("Captured",StringComparer.OrdinalIgnoreCase);
        }
        bool Read(J view,out J town,out int count,out decimal funds,out decimal influence){
            count=-1;town=default;funds=influence=0;
            var meta=view.P("Meta");var e=view.P("Economy");
            if(meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height || !meta.B("IsAlive") ||
                meta.S("BridgeVersion")!="0.6.20" || meta.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                meta.S("GameId")!=proof.S("GameId") || meta.S("LoadId")!=proof.S("LoadId") ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                view.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==city).ToArray() is not [var own] ||
                own.S("Status")!="City" || Captured(own) || !ExactSite(own,own,width,height) || own.I("TileIndex")==tile ||
                view.List("Settlements").Count(c=>c.I("TileIndex")==own.I("TileIndex") ||
                    c.I("Column")==own.I("Column") && c.I("Row")==own.I("Row"))!=1 ||
                view.List("Settlements").Any(c=>c.I("TileIndex")==tile || c.I("Column")==x && c.I("Row")==y ||
                    !HasRows(c,"Districts") || c.List("Districts").Any(d=>d.ValueKind!=JsonValueKind.Object)) ||
                !UniqueKeys(own) || !view.P("Map").B("HexTilesIncluded") ||
                own.P("Population").D() is not decimal total || total<0 || total>16777215 || decimal.Truncate(total)!=total ||
                own.At("LiveMeasures.ExactYields.Population").D()!=total || own.P("QueuedPopulation").D()!=0 ||
                own.At("LiveMeasures.QueuedPopulation").D()!=0 || own.At("LiveMeasures.InvestedPopulation").D()!=0 ||
                e.I("FixedPointScale")!=scale || PlayerCash(view) is not decimal cash ||
                NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal inf || e.P("InfluenceStockExact").D()!=inf)return false;
            count=(int)total;town=own;funds=cash;influence=inf;return true;
        }
        if(!Read(w.Before,out var start,out int from,out var money,out var influence) ||
            !Read(w.After,out var end,out int to,out var cash,out var inf) || to<1 || from-to!=paid || cash!=money || inf!=influence ||
            start.I("TileIndex")!=end.I("TileIndex") ||
            start.List("AvailableConstructions").Any(c=>c.ValueKind!=JsonValueKind.Object) ||
            start.List("AvailableConstructions").Where(c=>c.S("DefinitionName").Equals(item,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var choice] || choice.S("DefinitionName")!=item ||
            !choice.B("IsAvailable") || choice.S("Category")!="ExtensionDistrict" || !choice.B("IsPositionable") ||
            choice.P("IsSharedParticipation").ValueKind!=JsonValueKind.False || choice.P("ProviderEmpireIndex").D()!=-1 ||
            choice.P("PopulationInstantCost").D()!=0 || choice.S("FailureFlags")!="None" || choice.S("FullFailureFlags")!="None" ||
            choice.P("CanBeBoughtOutWithPopulation").ValueKind==JsonValueKind.False ||
            !choice.B("CanAffordPopulationBuyout") || !choice.B("CanAffordOrderPopulationBuyout") ||
            choice.P("PopulationInstantExact").D()!=0 || choice.P("BuyoutPopulationExact").D()!=paid ||
            choice.P("ValidPlacementTilesTruncated").ValueKind!=JsonValueKind.False ||
            choice.I("ValidPlacementTilesTotalCount")!=choice.List("ValidPlacementTiles").Count() ||
            choice.List("ValidPlacementTiles").Select(v=>v.I("TileIndex")).Distinct().Count()!=choice.I("ValidPlacementTilesTotalCount") ||
            choice.List("ValidPlacementTiles").Where(p=>p.I("TileIndex")==tile || p.I("Column")==x && p.I("Row")==y)
                .Take(2).ToArray() is not [var selected] || !ExactSite(selected,selected,width,height) ||
            selected.I("TileIndex")!=tile || selected.I("TerritoryIndex")<0 || selected.P("Showable").ValueKind==JsonValueKind.False ||
            selected.P("OverbuiltDistrictDefinitionName").ValueKind!=JsonValueKind.Null)return null;
        // A null marker is compatible with an Exploitation on the city roster.
        // A vacant site, a different id or a hidden marker needs a different rule.
        if(start.List("Districts").Where(q=>q.I("TileIndex")==tile).ToArray() is not [var old])return null;
        string id=old.P("DistrictGuid").Value();int area=selected.I("TerritoryIndex");
        if(!PositiveId(id) || old.P("DistrictGuid").ValueKind!=JsonValueKind.Number)return null;
        bool Visible(J view,J own,bool done){
            var map=view.P("Map");
            bool Placed(J z)=>z.I("TileIndex")==tile || z.I("Column")==x && z.I("Row")==y;
            if(own.List("Districts").Where(d=>Placed(d) || d.P("DistrictGuid").Value()==id).Take(2).ToArray() is not [var row] ||
                !ExactSite(row,selected,width,height) || row.I("TileIndex")!=tile || row.P("DistrictGuid").ValueKind!=JsonValueKind.Number ||
                row.P("DistrictGuid").Value()!=id || row.S("Status")!="None" || row.S("InactiveFlags")!="None" ||
                !done && row.P("IsMainBorough").ValueKind!=JsonValueKind.False ||
                row.S("DistrictType")!=(done?"Extension":"Exploitation") ||
                row.S("DefinitionName")!=(done?item:"Exploitation") ||
                row.S("ConstructibleType")!=(done?"ExtensionDistrict":"ExploitationDistrict") ||
                row.P("ExtractResource").ValueKind!=(done?JsonValueKind.False:JsonValueKind.Null) ||
                view.List("Settlements").SelectMany(s=>s.List("Districts")).Count(d=>Placed(d)||d.P("DistrictGuid").Value()==id)!=1 ||
                map.List("ExploredTerritories").Where(r=>r.I("TerritoryIndex")==area).ToArray() is not [var territory] ||
                !territory.B("IsOwnedByCity") || territory.S("SettlementStatus")!="City" ||
                territory.I("OwnerEmpireIndex")!=w.Seat || territory.P("SettlementGuid").Value()!=city ||
                territory.I("SettlementCenterTileIndex")!=own.I("TileIndex") ||
                map.List("ExploredHexTiles").Where(h=>Placed(h) || h.P("VisibleDistrictGuid").Value()==id).Take(2).ToArray() is not [var cell] ||
                cell.I("TileIndex")!=tile || !ExactSite(cell,selected,width,height) || cell.I("TerritoryIndex")!=area ||
                cell.S("VisibilityState")!="LiveVisible" || cell.P("DistrictName").ValueKind!=JsonValueKind.String ||
                cell.S("DistrictName")!=(done?item:""))return false;
            return done?cell.P("VisibleDistrictGuid").ValueKind==JsonValueKind.Number && cell.P("VisibleDistrictGuid").Value()==id:
                cell.P("VisibleDistrictGuid").ValueKind==JsonValueKind.Null;
        }
        return Visible(w.Before,start,false) && Visible(w.After,end,true)?
            new(city,item,key,tile,id,true,paid,from,to,money,influence,start,end):null;
    }
    // Keep delivery independent from the effect. Match both the engine message
    // and the exact tool body before considering any optional session updates.
    static string? AvailableDistrictLead(ActionWitness w,PeopleExtension p)
    {
        if(BuyoutJobs(p.Last) is not {Length:>0} jobs || BuyoutHeadAt(p.Last,p.Money) is not {} head)return null;
        return $"Native completion confirmed for {p.Item} in settlement {p.City} using Population. "+
            $"Native payment {p.Paid} Population. Later cityId={p.City} F{w.Frame} | {jobs}{head}.";
    }
    static string AvailableDistrictLine(ActionWitness w,PeopleExtension p)
    {
        int width=w.Before.P("Meta").I("WorldWidth");
        return $"Own cityId={p.City} F{w.Before.P("Meta").I("SandboxFrame")} -> F{w.Frame} | "+
            $"Direct purchase #{p.Key} {p.Item} at ({p.Tile%width},{p.Tile/width}) | "+
            $"District {p.District} Exploitation -> {p.Item} | Observed population {p.Before} -> {p.After} | "+
            $"Queue order unchanged ({p.Last.List("ConstructionQueue").Count()} items).";
    }
    static string AvailableDistrictDelivery(ActionWitness w,PeopleExtension p,J tool)
    {
        if(w.Delivery!=null)return w.Delivery;
        var d=tool.P("Delivery");var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(!UniqueKeys(d) || VerifiedBody(d,w.Body)!=w.Body || d.I("InputFrame")!=m.I("SandboxFrame") ||
            d.I("ReturnedFrame")!=w.Frame || d.I("InputObservation")!=m.I("SeatObservationSequence") ||
            d.I("ReturnedObservation")!=n.I("SeatObservationSequence") || Stamp(d,"InputCapturedAtUtc")!=Stamp(m,"CapturedAtUtc") ||
            Stamp(d,"ReturnedCapturedAtUtc")!=Stamp(n,"CapturedAtUtc"))return "UnboundBody";
        if(AvailableDistrictLead(w,p) is not {} first)return "NoPopulationHeader";
        var text=w.Body.Replace("\r\n","\n");var native=w.Primary.S("VerificationMessage").Replace("\r\n","\n");
        if(text.IndexOfAny(['\r','\u2028','\u2029'])>=0)return "Mismatch";
        if(DirectDistrictStars(w) is not {} tail)return "NoBoundStarSuffix";
        string old=first+tail,full=first+"\n"+AvailableDistrictLine(w,p)+tail;
        if(text!="SUCCESS: "+native)return "Mismatch";
        return native==full?"Match":native==old?"Partial":"Mismatch";
    }
    // Match only score changes for the two known orientations in the order
    // of the final public panel. No progress line can stand in for payment.
    static string? DirectDistrictStars(ActionWitness w)=>ScopedProgress(w,false);
    static string? ScopedProgress(ActionWitness w,bool scientistOnly,bool expansionistOnly=false,bool maxedBuilder=false,
        bool finalBuyout=false)
    {
        var a=w.Before.P("EraAndCulture");var b=w.After.P("EraAndCulture");
        // Only the separately bound, zero-price final-era purchase uses the
        // explicit no-threshold format. Other receipt types still require a goal.
        if(finalBuyout && (!maxedBuilder || scientistOnly || expansionistOnly || a.I("CurrentEraIndex")!=6 ||
           a.I("EraStarsRequired")!=0 || !DecisionKeys(a) || !DecisionKeys(b)))return null;
        if(a.I("CurrentEraIndex")<=0 || a.I("CurrentEraIndex")!=b.I("CurrentEraIndex") ||
            a.I("EraStarsEarned")<0 || a.I("EraStarsEarned")!=b.I("EraStarsEarned") ||
            (!finalBuyout && a.I("EraStarsRequired")<=0) || a.I("EraStarsRequired")!=b.I("EraStarsRequired") ||
            !HasRows(a,"EraStars") || !HasRows(b,"EraStars"))return null;
        var old=a.List("EraStars").ToArray();var now=b.List("EraStars").ToArray();
        if(now.Length is 0 or >128 || old.Length!=now.Length ||
            new[]{old,now}.Any(set=>set.Any(x=>!UniqueKeys(x) || !MemoryName(x.S("DefinitionName"))) ||
                set.Select(x=>x.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=set.Length))return null;
        var changes=new List<string>();
        foreach(var cur in now){
            string id=cur.S("DefinitionName"),label=cur.S("LocalizedName"),orientation=cur.S("Orientation");
            int tier=cur.I("UnlockedLevel"),max=cur.I("MaxLevel");
            if(old.Where(q=>q.S("DefinitionName")==id).ToArray() is not [var prev] ||
                prev.S("Orientation")!=orientation || tier<0 || max<=0 || tier>max ||
                prev.I("UnlockedLevel")!=tier || prev.I("MaxLevel")!=max ||
                prev.P("CurrentScoreExact").D() is not decimal left || cur.P("CurrentScoreExact").D() is not decimal right)return null;
            if(finalBuyout && (!DecisionKeys(prev) || !DecisionKeys(cur) ||
               cur.P("NextThresholdExact").ValueKind is not (JsonValueKind.Null or JsonValueKind.Number) ||
               prev.P("NextThresholdExact").ValueKind!=cur.P("NextThresholdExact").ValueKind ||
               !SameData(prev.P("NextThresholdExact"),cur.P("NextThresholdExact")) ||
               (orientation=="Builder")!=(id=="Fame_EraStar_Builder")))return null;
            if(left==right)continue;
            if((maxedBuilder ? orientation!="Builder" : expansionistOnly ? orientation!="Expansionist" : scientistOnly ? orientation!="Scientist" : orientation is not ("Builder" or "Farmer")) || id!="Fame_EraStar_"+orientation ||
                label.Length is <1 or >80 || label!=label.Trim() || label!=prev.S("LocalizedName") ||
                label.Any(k=>!char.IsLetter(k) && k!=' ') || left<0 || right<0 ||
                decimal.Round(left,3)!=left || decimal.Round(right,3)!=right)return null;
            string suffix=label.Contains(orientation,StringComparison.OrdinalIgnoreCase)?"":" ("+orientation+")";
            if(expansionistOnly || maxedBuilder){
                if(maxedBuilder && (expansionistOnly || scientistOnly || max!=3 ||
                    prev.P("NextThresholdExact").ValueKind!=JsonValueKind.Null || cur.P("NextThresholdExact").ValueKind!=JsonValueKind.Null))return null;
                // A capped star may still accumulate score. It grants no new tier.
                if(tier!=max || prev.P("NextThresholdExact").Known() || cur.P("NextThresholdExact").Known() ||
                    left!=decimal.Truncate(left) || right-left!=1m || changes.Count!=0)return null;
                changes.Add($"{label}{suffix} `{Number(left)} -> {Number(right)}` [MAXED L{tier}/{max}]");
                continue;
            }
            if(tier==max || prev.P("NextThresholdExact").D() is not decimal goal || cur.P("NextThresholdExact").D()!=goal ||
                left>=goal || right>=goal || decimal.Round(goal,3)!=goal)return null;
            changes.Add($"{label}{suffix} `{Number(left)} -> {Number(right)}/{Number(goal)}` (need `+{Number(goal-right)}` L{tier}/{max})");
        }
        string stars=finalBuyout?$"{b.I("EraStarsEarned")} earned (no threshold listed)":$"{b.I("EraStarsEarned")}/{b.I("EraStarsRequired")}";
        return changes.Count==0?"":"\n- **[ERA STAR PROGRESS]**: "+string.Join("; ",changes)+
            $" | EraStars=`{stars}` (live anytime via `view_panel(tab=\"cultures\")`).";
    }
    static bool DistrictActionBound(ActionWitness w,J row,J tool,int slot,int count)=>
        slot==0 && count==1 && AttemptIds(row,tool,w.Phase,slot,count) && tool.S("ToolName")=="city_buyout" &&
        tool.B("Succeeded") && tool.I("VerifiedActions")==1 && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() &&
        row.S("ActionId")==w.Primary.S("ActionId") && row.S("OrderType")==w.Order && row.S("ActionType")==w.Kind &&
        row.S("Outcome")=="Applied" && row.I("Turn")==w.T && row.I("EmpireIndex")==w.Seat && row.I("Round")==w.Round &&
        OrderedPairs(row.P("Parameters"),w.Parameters);

    void CheckAvailablePopulationDistrict(ActionWitness w,J row,J tool,int slot,int count)
    {
        var p=DistrictActionBound(w,row,tool,slot,count)?ReadAvailablePopulationDistrict(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DirectPopulationDistrict",
            "bound",p==null?"":"bound",p==null?"UnboundPopulationDistrict":null);
        if(p==null)return;
        string state=AvailableDistrictDelivery(w,p,tool);
        CheckValue("PurchaseIdentity",w.T,w.Seat,w.Round,w.Frame,w.Kind+".PopulationHead",
            "bound",state is "Match" or "Partial"?"bound":"",state=="Partial"?"Match":state);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".PopulationSiteAndQueue",
            "bound",state=="Match"?"bound":"",state);
    }
    // The passive sample independently verifies the population, queue and
    // balances. The processor and the owner's view establish the district.
    static TargetAssessment AvailablePopulationDistrictTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Where(x=>x.Stage=="GameEffect" && x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round &&
            x.Frame==w.Frame && x.Key==w.Kind+".DirectPopulationDistrict").ToArray() is not [{Status:"Match"}] ||
            ReadAvailablePopulationDistrict(w) is not {} p)return Unread("UnboundPopulationDistrict");
        bool Bound(SimulationWitness s,J v){
            var m=v.P("Meta");var sample=s.Snapshot;var sim=s.Actual;
            return s.Width==m.I("WorldWidth") && s.Height==m.I("WorldHeight") && s.Scale==v.P("Economy").I("FixedPointScale") &&
                sample.I("One")==s.Scale && sample.I("Tiles")==s.Width*s.Height && sample.I("DetailSchema")==3 &&
                sample.I("Turn")==w.T && sample.I("Frame")==s.Frame && sample.I("Revision")>=0 &&
                sample.S("Game")==m.S("GameId") && sample.S("Load")==m.S("LoadId") &&
                Stamp(sample,"BeganUtc") is {} start && Stamp(sample,"Utc") is {} stop && start<=stop &&
                stop<=Stamp(m,"CapturedAtUtc") && sim.I("PopulationReadback")==1 && sim.I("EconomicReadback")==1 &&
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is [var own] &&
                own.P("Simulation").ValueKind==JsonValueKind.Object && Digest(own.P("Simulation").GetRawText())==s.NativeSha256 &&
                Digest(sim.GetRawText())==s.NativeSha256;
        }
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !Bound(a,w.Before) || !Bound(b,w.After) ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))
            return Unread("NoDirectPopulationPair");
        if(!NativePeopleOrder(w,p,a,b))return Unread("UncorroboratedPopulationQueueOrBalances");
        return Observed(true,"NativeCensusQueueBalancesWithDirectExtensionReceipt");
    }
}
