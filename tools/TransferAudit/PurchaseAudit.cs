using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool PurchaseText(string body,CashPurchase purchase,int frame)
    {
        var x=purchase;
        string also=x.Influence.HasValue?", "+Number(x.Influence.Value)+" Influence":"";
        string lead=$"SUCCESS: Native completion confirmed for {x.Item} in settlement {x.City} using Money. "+
            $"Native payment {Number(x.Paid)} Money{also}. Later cityId={x.City} F{frame} | ";
        var first=body.Split('\n')[0];
        if(!first.StartsWith(lead,StringComparison.Ordinal) || body.Split("Native payment ").Length!=2 ||
            body.Split("Native completion confirmed ").Length!=2)return false;
        var jobs=BuyoutJobs(x.Last);
        var head=BuyoutHead(x);
        if(jobs==null || head==null || first!=lead+jobs+head+"." ||
            new[]{"Later cityId=","Jobs assigned/slots ","Head [","Queue empty","MoneyPrice=","MoneyAffordable=",
                "PopulationPrice=","PopulationAffordable=","InfluencePrice=","InfluenceAffordable=","Treasury=",
                " Flags="," Frozen="}.Any(t=>body.Split(t).Length!=first.Split(t).Length))return false;
        if(x.Before==x.After && !body.Contains("- **Updated this turn** ",StringComparison.Ordinal))return true;
        var rows=body.Split('\n').Where(t=>t.StartsWith("- **Updated this turn** ",StringComparison.Ordinal)).ToArray();
        if(rows is not [var update])return false;
        var found=Regex.Matches(update,@"(?<!\w)Money=([+-]?[0-9]+(?:\.[0-9]+)?)(?=\s|,|$)");
        return found.Count==1 && found[0].Groups[1].Value==Number(x.After);
    }
    void CheckPurchase(ActionWitness w,J tool,J row,int slot,int count)=>
        CheckPurchaseEvidence(w,tool,row,slot,count,Request);

    void CheckPurchaseEvidence(ActionWitness w,J tool,J row,int slot,int count,Func<J,J> request)
    {
        if(IsPopulationProject(w)){CheckPopulationProject(w);return;}
        if(InfluenceExtension(w)){CheckCampPurchase(w);return;}
        if(PaidWithPeople(w)){CheckPeopleExtension(w);return;}
        if(PeopleBuildingOrder(w)){CheckPeopleBuilding(w);return;}
        if(IsUnitRecruitment(w)){CheckUnitRecruitment(w);return;}
        string kind=w.Kind;
        void Fact(string label,bool ok)=>CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,kind+"."+label,"yes",ok?"yes":"no");
        var tag=w.Primary.P("ObservedBuyout");
        if(w.Parameters.S("currency")!="Money" || tag.P("Project").Known() || tag.P("CompletionMoneyPaidExact").Known() ||
            tag.P("CompletionPopulationInvestedExact").Known() || kind!="buyout_construction" && (w.Args.P("x").Known() || w.Args.P("y").Known())){
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,kind+".Coverage","","","UnsupportedPayment");return;
        }
        // A direct food purchase can establish its own charge and an unchanged queue.
        // Keep the unsupported asset exit below and the independent target rules intact.
        var c=kind=="buyout_available_construction" && tag.S("DefinitionName")=="Repeatable_Food"
            ?DirectFoodPayment(w,tool,row,slot,count,request):CashEvidence(w,w.Primary);
        Fact("SelectedPaymentAndQueue",c!=null);
        if(c==null)return;
        if(FoodBuyout(w)){CheckFoodPurchase(w,c,row,tool,slot,count);return;}
        if(c.Tile==null && !c.Item.StartsWith("Infrastructure_",StringComparison.Ordinal)){
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,kind+".Asset","","","UnsupportedAsset");return;
        }
        Fact("Asset",VisiblePurchase(c,w.After,w.Before));
        decimal? quote=c.Queued?c.First.List("ConstructionQueue").First().P("BuyoutMoneyExact").D():
            c.First.List("AvailableConstructions").Single(x=>x.S("DefinitionName")==c.Item).P("OrderMoneyBuyoutExact").D();
        CheckValue("PurchasePrice",w.T,w.Seat,w.Round,w.Frame,kind+".PreOrderQuote",Number(c.Paid),quote.HasValue?Number(quote.Value):"",
            !quote.HasValue?"NotQuoted":quote.Value!=c.Paid?"QuoteChanged":null);
        CheckValue("PurchasePrice",w.T,w.Seat,w.Round,w.Frame,kind+".NetChange",Number(c.Paid),Number(c.Before-c.After),
            c.Before-c.After!=c.Paid?"SeparateNetChange":null);
        bool empty=Vacant(c);
        var m=w.Before.P("Meta");int start=m.I("SandboxFrame");
        var asset=c.Last.List("Districts").FirstOrDefault(x=>x.I("TileIndex")==c.Tile);
        bool retained=!empty && ConvertedPurchase(c,w.Before,w.After);
        var suffix=empty || retained?PlacementSuffix(c,asset,m.I("WorldWidth"),m.I("WorldHeight"),PurchasedDeposit(c,w)):null;
        bool plainId=kind=="buyout_construction" && w.Delivery==null && c.Tile is >=0 &&
            tool.At("Delivery.OrderText").ValueKind==JsonValueKind.Undefined && !w.Body.StartsWith(Notice,StringComparison.Ordinal) &&
            (w.Primary.S("VerificationMessage").Contains("Purchased constructionId=",StringComparison.Ordinal) ||
             w.Body.Contains("Purchased constructionId=",StringComparison.Ordinal));
        bool conflict=false;
        if(kind=="buyout_construction" && (tool.At("Delivery.OrderText").ValueKind!=JsonValueKind.Undefined ||
            w.Body.StartsWith(Notice,StringComparison.Ordinal))){
            var opened=BoundBuyoutNotice(w,tool,c,start,suffix,row,slot,count,this);
            string source=tool.At("Delivery.OrderText").ValueKind==JsonValueKind.Undefined?"LegacyMinorBattle":"OrderText";
            CheckValue("PurchaseEnvelope",w.T,w.Seat,w.Round,w.Frame,source,"bound",
                opened==null?"":"bound",w.Delivery??(opened==null?"Unbound":"Match"));
            if(opened!=null){
                // Only the already-bound order reply may supply purchase facts.
                // A leading alert may describe an earlier frame, never a second post-price.
                string main="SUCCESS: "+w.Primary.S("VerificationMessage").TrimEnd();
                string leading=w.Body[..(w.Body.Length-opened.Length)];
                bool repeated=leading.Split('\n').Any(line=>line.TrimStart().StartsWith(
                    $"- Buyout estimates F{w.Frame},",StringComparison.OrdinalIgnoreCase));
                bool preReadLead=tool.At("Delivery.OrderText.Leading").Known() &&
                    w.ExactReceiver>tool.I("ProviderCallSequence") && tool.I("ProviderCallSequence")>0 &&
                    PreReadCashLeading(w,c.Before,start,leading);
                string extraState=repeated?"Conflict":CashNotices(w,c,opened[main.Length..]);
                if(extraState!="Conflict" && (!OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") ||
                    !DraftCancellationClock(tool,w.Before,w.After) || !UniqueKeys(row) || !UniqueKeys(w.Primary) ||
                    row.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
                    (!preReadLead && new[]{"- Buyout estimates ","Affected City Shifts","Empire Macro Shift"}
                      .Any(k=>leading.Contains(k,StringComparison.OrdinalIgnoreCase)))))
                    extraState="Unverified";
                conflict=extraState=="Conflict";
                CheckValue("CashNotices",w.T,w.Seat,w.Round,w.Frame,kind+".EnvelopeSideLines","same",
                    extraState=="EndpointsReproduced"?"same":"",conflict?"Mismatch":extraState=="EndpointsReproduced"?null:extraState);
            }
            w=w with{Body=opened??""};
        }
        string? blocked=null;
        bool catalogFramed=false;
        if(kind=="buyout_available_construction" && !c.Queued && c.Tile==null &&
           c.Item.StartsWith("Infrastructure_",StringComparison.Ordinal) &&
           (tool.At("Delivery.OrderText").ValueKind!=JsonValueKind.Undefined ||
            w.Body.StartsWith("- **Updated this turn** ",StringComparison.Ordinal))){
            var opened=CatalogBuyoutNotice(w,row,tool,slot,count,c,start,out var catConflict);
            string envSource=tool.At("Delivery.OrderText").ValueKind==JsonValueKind.Undefined?"LegacyPreReadCash":"OrderText";
            CheckValue("PurchaseEnvelope",w.T,w.Seat,w.Round,w.Frame,envSource,"bound",
                opened==null?"":"bound",w.Delivery??(opened==null?"Unbound":"Match"));
            if(opened!=null){
                catalogFramed=true;
                conflict|=catConflict;
                w=w with{Body=opened};
            }else{
                blocked="UnboundPurchase";
                w=w with{Body=""};
            }
        }
        if(plainId){
            bool valid=CashPacket(w,row,tool,slot,count,c,start,suffix,out var supplement);
            if(!valid)blocked="UnboundPurchase";
            conflict=supplement=="Conflict";
            CheckValue("CashPacket",w.T,w.Seat,w.Round,w.Frame,kind+".ClockAndMain","bound",valid?"bound":"",blocked);
            CheckValue("CashNotices",w.T,w.Seat,w.Round,w.Frame,kind+".ObservedSideLines","same",
                supplement=="EndpointsReproduced"?"same":"",conflict?"Mismatch":supplement=="EndpointsReproduced"?null:supplement);
        }
        var extra=BuyoutDetail(w.Body,c,start,w.Frame,suffix);
        if(retained){
            bool exact=suffix!=null && extra==true;
            // Preserve historical credit for a verified position. Absent IDs
            // earn no credit here, and an incorrect ID cannot use this branch.
            bool legacy=!exact && BuyoutDetail(w.Body,c,start,w.Frame)==true;
            if(legacy)extra=true;
            CheckValue("PurchaseIdentity",w.T,w.Seat,w.Round,w.Frame,kind+".RetainedDistrictAndQueue","yes",
                exact?"yes":"no",w.Delivery??blocked??(legacy?"LocationOnly":suffix==null?"InsufficientQueueDetail":null));
        }
        if(empty && suffix==null)extra=false;
        bool header=PurchaseText(w.Body,c,w.Frame);
        // A catalog infrastructure has no tile. Bind its existing payment
        // sentence to the issued ticket before accepting a reported balance.
        if(!catalogFramed && header && w.Delivery==null && !c.Queued && c.Tile==null &&
           c.Item.StartsWith("Infrastructure_",StringComparison.Ordinal)){
            string message=w.Primary.S("VerificationMessage");
            string packet="SUCCESS: "+message.TrimEnd();
            if(string.IsNullOrWhiteSpace(message) || !UniqueKeys(row) || !UniqueKeys(w.Primary) ||
               message!=row.S("VerificationMessage") || tool.S("ToolCallId")!=w.Primary.S("ActionId") ||
               !OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") ||
               !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
               !w.Body.StartsWith(packet,StringComparison.Ordinal) ||
               w.Body.Length>packet.Length && w.Body[packet.Length]!='\n' ||
               w.Body.IndexOf("SUCCESS:",8,StringComparison.OrdinalIgnoreCase)>=0)
                blocked="UnboundPurchase";
            else conflict|=CashNotices(w,c,w.Body[packet.Length..])=="Conflict";
        }
        bool partial=empty && header && OnlyTreasury(w.Body,c,start,w.Frame);
        string? delivery=w.Delivery??blocked??(partial?"BalanceOnly":null);
        bool sent=header && !conflict && blocked==null && (empty?extra==true:extra!=false);
        CheckValue("PurchaseDetail",w.T,w.Seat,w.Round,w.Frame,kind+".LocationItemFramesAndTreasury","yes",
            extra==true?"yes":"no",delivery??(extra==null?"NoAssetLine":null));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,kind+".CityItemPaymentHeadAndBalance","yes",sent?"yes":"no",delivery);
    }

    static TargetAssessment PurchaseResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(DirectMoneyCandidate(w))return DirectMoneyResult(w,a,b,checks);
        if(IsDirectPeopleBuilding(w))return DirectPeopleBuildingTarget(w,a,b,checks);
        if(IsAvailablePopulationDistrict(w))return AvailablePopulationDistrictTarget(w,a,b,checks);
        if(IsPopulationProject(w))return PopulationProjectResult(w,a,b,checks);
        if(InfluenceExtension(w))return CampResult(w,a,b,checks);
        if(PaidWithPeople(w))return PeopleTarget(w,a,b,checks);
        if(PeopleBuildingOrder(w))return PeopleBuildingTarget(w,a,b,checks);
        if(IsUnitRecruitment(w))return UnitRecruitmentTarget(w,a,b,checks);
        if(FoodBuyout(w))return FoodPurchaseTarget(w,a,b,checks);
        if(checks.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Seat==w.Seat && x.Turn==w.T &&
            x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+".Asset")!=1 ||
            CashEvidence(w,w.Primary) is not {} c || !VisiblePurchase(c,w.After,w.Before))return Unread("NoBoundCashPurchase");
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)return Unread("NoEconomyChannel");
        bool Aligned(SimulationWitness s,J site,decimal money)
        {
            var town=Identified(s.Actual,"Settlements",c.City);
            if(!town.Known() || town.S("Status")!="City" || !ExactSite(town,site,s.Width,s.Height) ||
                NativeDecimal(s.Actual.At("Balances.Money"),s.Scale)!=money)return false;
            var entries=town.P("Construction");
            var rows=entries.List("Items").ToArray();
            var actual=site.List("ConstructionQueue").ToArray();
            if(!HasRows(entries,"Items") || entries.I("Count")!=rows.Length || actual.Length!=rows.Length)return false;
            return rows.Select((q,i)=>q.P("Id").Value()==actual[i].P("ConstructionId").Value() && q.S("Definition")==actual[i].S("DefinitionName") &&
                ExactQueueSite(q,actual[i],s.Width,s.Height)).All(ok=>ok);
        }
        if(!Aligned(a,c.First,c.Before) || !Aligned(b,c.Last,c.After))return Observed(false,"NativeCityQueueOrFunds");
        if(c.Before-c.After!=c.Paid)return new("ContextOnly","NetAndProcessorAmountsDiffer");
        if(c.Queued && c.Tile is int tile && c.Last.List("Districts").Any(x=>x.I("TileIndex")==tile && x.B("ExtractResource"))){
            if(PurchasedDeposit(c,w) is not {} purchase)return Unread("IncompleteQueueExtractor");
            return ConfirmExtractor(a,b,purchase,w.Before,w.After);
        }
        // The asset itself is corroborated by the processor, city and player map.
        // The passive simulation sample independently covers cash and queue only.
        return Observed(true,"NativePaymentAndQueueWithCompletionReceipt");
    }
}
