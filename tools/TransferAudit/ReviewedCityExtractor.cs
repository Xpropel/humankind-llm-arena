using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string CityExtractorKey="CityBuyout.ReviewedExtractor";
    // city_buyout can attach a deposit review. Do not reinterpret its fields
    // as develop_deposit. A numeric city ID does not repair the schema check.
    static bool ReviewedCityChoice(J arg,string city,string currency){
        var id=arg.P("cityId");
        return currency=="Money" && arg.S("mode")=="money" && arg.B("available") &&
            (arg.S("cityId")==city || id.ValueKind==JsonValueKind.Number && id.TryGetUInt64(out var n) &&
             n>0 && id.GetRawText()==city);
    }

    static AppliedSite? ReviewedCitySite(ActionWitness w){
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var order=w.Primary;var buy=order.P("ObservedBuyout");
        if(!UniqueKeys(order) || order.I("OutcomeKind")!=1 || buy.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
           buy.P("ConstructionId").ValueKind!=JsonValueKind.Number || w.Round<=0 || w.Phase<0 ||
           ExtractorOrder(w,true) is not {} c || c.Item!="Extension_Base_Luxury" ||
           c.PaidCash<=0 || c.PaidCash>int.MaxValue || c.PaidInfluence!=0 ||
           c.Initial.Money-c.Last.Money!=c.PaidCash || c.Initial.Influence!=c.Last.Influence ||
           c.Last.Own<=c.Initial.Own || c.Last.Own-c.Initial.Own!=c.Last.Total-c.Initial.Total ||
           Stamp(a,"CapturedAtUtc") is not {} start || !(start<Stamp(b,"CapturedAtUtc")) ||
           a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
           !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
           !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")))return null;

        var first=c.Initial.Home;var last=c.Last.Home;var site=c.Initial.Deposit;var q=site.P("PurchaseChecks");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),land=site.I("TerritoryIndex");
        string key=buy.P("ConstructionId").Value();
        if((long)width*height>int.MaxValue || first.I("MainTerritoryIndex")!=last.I("MainTerritoryIndex") ||
           site.P("IsStrategic").ValueKind!=JsonValueKind.False || site.P("MoneyTotalExact").D()!=c.PaidCash ||
           site.P("MoneyTotalCost").D()!=c.PaidCash ||
           q.S("SettlementStatus")!="City" || q.P("Captured").ValueKind!=JsonValueKind.False ||
           !q.B("MoneyChannel") || !q.B("MoneyOrder") ||
           w.Parameters.S("review")!=DepositReview(site,w.Seat,w.T,c.Place,c.Currency) ||
           OrderedState(w.Before,w.T,w.Seat,c.Place) is not {} left ||
           OrderedState(w.After,w.T,w.Seat,c.Place) is not {} right || left.Binding!=right.Binding ||
           left.Rows.Any(x=>x.P("ConstructionId").Value()==key || x.I("TargetTileIndex")==c.Tile) ||
           first.List("AvailableConstructions").Where(x=>x.S("DefinitionName").Same(c.Item)).ToArray() is not [var menu] ||
           menu.S("DefinitionName")!=c.Item || menu.S("Category")!="ExtensionDistrict" || !menu.B("IsPositionable") ||
           !menu.B("IsAvailable") || menu.S("FailureFlags")!="None" || menu.S("FullFailureFlags")!="None" ||
           menu.P("OrderMoneyBuyoutExact").D()!=c.PaidCash || menu.P("MoneyInstantExact").D()!=0 ||
           menu.B("IsSharedParticipation") || menu.P("CanAffordOrderMoneyBuyout").ValueKind==JsonValueKind.False ||
           menu.P("ValidPlacementTilesTruncated").ValueKind!=JsonValueKind.False ||
           menu.I("ValidPlacementTilesTotalCount")!=menu.List("ValidPlacementTiles").Count() ||
           menu.List("ValidPlacementTiles").Where(At).ToArray() is not [var pick] ||
           !ExactSite(pick,pick,width,height) || pick.I("TileIndex")!=c.Tile || pick.I("TerritoryIndex")!=land ||
           pick.P("OverbuiltDistrictDefinitionName").Known() || pick.P("Showable").ValueKind==JsonValueKind.False)return null;
        bool At(J r)=>r.I("TileIndex")==c.Tile || r.I("Column")==c.X && r.I("Row")==c.Y;
        bool Visible(J v,ResourceSite s,bool done){
            var m=v.P("Meta");var map=v.P("Map");var town=s.Home;int center=town.I("TileIndex");
            var towns=v.List("Settlements").ToArray();int deposit=site.I("DepositIndex");
            if(!UniqueKeys(v) || !m.B("IsAlive") || m.I("NumberOfMajorEmpires")<=w.Seat || m.P("WorldSeed").Known() ||
               m.S("BridgeVersion")!="0.6.20" || town.S("Status")!="City" || town.S("CityFlags")!="None" ||
               !ExactSite(town,town,width,height) || center==c.Tile ||
               land!=town.I("MainTerritoryIndex") && !town.List("AttachedTerritoryIndices").Any(z=>z.D()==land) ||
               towns.Any(t=>!HasRows(t,"Districts") || !HasRows(t,"DepositDevelopmentOptions") || At(t)) ||
               towns.Count(t=>t.I("TileIndex")==center || t.I("Column")==town.I("Column") && t.I("Row")==town.I("Row"))!=1 ||
               towns.SelectMany(t=>t.List("DepositDevelopmentOptions")).Count(d=>At(d) || d.I("DepositIndex")==deposit)!=1 ||
               s.Deposit.P("IsStrategic").ValueKind!=JsonValueKind.False ||
               map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==land).ToArray() is not [var area] ||
               !area.B("IsOwnedByCity") || area.S("SettlementStatus")!="City" ||
               map.List("ExploredHexTiles").Where(h=>At(h) || h.I("ResourceDepositIndex")==deposit ||
                   h.P("VisibleDistrictGuid").Value()==c.Last.Facility).ToArray() is not [var tile] ||
               tile.S("VisibilityState")!="LiveVisible" || tile.P("DistrictName").ValueKind!=JsonValueKind.String ||
               tile.S("DistrictName")!=(done?c.Item:"") ||
               tile.P("VisibleDistrictGuid").ValueKind!=(done?JsonValueKind.Number:JsonValueKind.Null) ||
               towns.SelectMany(t=>t.List("Districts")).Count(d=>At(d) || d.P("DistrictGuid").Value()==c.Last.Facility)!=1 ||
               town.List("Districts").Where(At).ToArray() is not [var d] ||
               !ExactSite(d,pick,width,height) || d.I("TileIndex")!=c.Tile || d.P("DistrictGuid").ValueKind!=JsonValueKind.Number ||
               d.P("DistrictGuid").Value()!=c.Last.Facility || d.S("Status")!="None" || d.S("InactiveFlags")!="None" ||
               d.S("DistrictType")!=(done?"Extension":"Exploitation") || d.S("DefinitionName")!=(done?c.Item:"Exploitation") ||
               d.S("ConstructibleType")!=(done?"ExtensionDistrict":"ExploitationDistrict") ||
               !done && d.B("IsMainBorough") || d.P("ExtractResource").ValueKind!=(done?JsonValueKind.True:JsonValueKind.Null))return false;
            return true;
        }
        return Visible(w.Before,c.Initial,false) && Visible(w.After,c.Last,true)?c:null;
    }

    string ReviewedCityFeedback(ActionWitness w,AppliedSite c,J tool){
        if(w.Delivery!=null)return w.Delivery;
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body)return "UnboundBody";
        if(DirectDistrictStars(w) is not {} stars || DirectMoneyUpdates(w,c.Place,c.Last.Money) is not {} tail)
            return "UnboundUpdates";
        string primary="SUCCESS: "+w.Primary.S("VerificationMessage");
        string[] lines=primary.Split('\n',3);
        if(lines.Length<2 || primary!=lines[0]+"\n"+lines[1]+stars || w.Body!=primary+tail ||
           w.Body.IndexOfAny(['\r','\u2028','\u2029'])>=0)return "Mismatch";
        return CityExtractorReceipt(c,w.Primary.At("ObservedBuyout.ConstructionId").Value(),w.Body,
            w.Before.P("Meta").I("SandboxFrame"),w.Frame)?"Match":"Mismatch";
    }

    void CheckReviewedCityExtractor(ActionWitness w,J row,J tool,int slot,int count){
        var bound=OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") &&
            row.S("ActionId")==tool.S("ToolCallId") && tool.S("TargetKey")==w.Parameters.S("settlementGuid")+":catalog";
        var c=bound?ReviewedCitySite(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,CityExtractorKey,"bound",c==null?"":"bound",
            c==null?"UnboundReviewedExtractor":null);
        if(c==null)return;
        string outcome=ReviewedCityFeedback(w,c,tool);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"CityExtractor.PaymentSiteAndAccess",
            "exact",outcome=="Match"?"exact":"",outcome);
    }
}
