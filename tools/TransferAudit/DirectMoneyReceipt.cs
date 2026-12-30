using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool CashSiteClock(ActionWitness w,J tool)
    {
        var obs=tool.P("Observation");var delivery=tool.P("Delivery");
        if(!UniqueKeys(obs) || !UniqueKeys(delivery) || tool.B("PendingVerification") ||
           tool.I("OrderRows")!=1 || tool.S("ToolCallId")!=w.Primary.S("ActionId") ||
           tool.S("TargetKey")!=w.Parameters.S("settlementGuid")+":catalog" ||
           obs.List("ActionIds").ToArray() is not [var chosen] || chosen.Value()!=tool.S("ToolCallId") ||
           obs.I("Turn")!=w.T || obs.I("EmpireIndex")!=w.Seat)return false;
        bool Timed(J v,string phase){
            var m=v.P("Meta");
            return obs.S("GameId")==m.S("GameId") && obs.S("LoadId")==m.S("LoadId") &&
                obs.P(phase+"Frame").D()==m.I("SandboxFrame") &&
                delivery.P(phase+"Frame").D()==m.I("SandboxFrame") &&
                delivery.P(phase+"Observation").D()==m.I("SeatObservationSequence") &&
                Stamp(delivery,phase+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc");
        }
        return Timed(w.Before,"Input") && Timed(w.After,"Returned");
    }

    static string CashSiteText(ActionWitness w,CashSite s,J tool)
    {
        if(w.Delivery!=null)return w.Delivery;
        var c=s.Order;
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body || w.Body.Contains('\r') ||
           BuyoutJobs(c.Last) is not {Length:>0} jobs || BuyoutHead(c) is not {} head ||
           (DirectDistrictStars(w) ?? (s.Luxury!=null?ScopedProgress(w,false,maxedBuilder:true):null)) is not {} stars ||
           c.Tile is not int tile)return "UnboundCashSiteReceipt";
        var updates=s.Luxury!=null?LuxuryUpdates(w,c,tool):DirectMoneyUpdates(w,c.City,c.After);
        bool completeOnly=updates==null;
        if(completeOnly)updates=s.Luxury!=null?LuxuryUpdateBlock(w,c,tool,true):EmptyQueueDirectUpdates(w,s,tool);
        if(updates==null)return "UnboundCashSiteReceipt";
        string lead=$"Native completion confirmed for {c.Item} in settlement {c.City} using Money. "+
            $"Native payment {Number(c.Paid)} Money, {Number(c.Influence!.Value)} Influence. Later cityId={c.City} F{w.Frame} | {jobs}{head}.";
        var meta=w.Before.P("Meta");
        string start=$"\nOwn cityId={c.City} F{meta.I("SandboxFrame")} -> F{w.Frame} | ";
        int width=meta.I("WorldWidth");
        string site=$"District ({tile%width},{tile/width}) now {c.Item}";
        string treasury=$"Treasury {Number(c.Before)} -> {Number(c.After)} Money. Other changes may be included.";
        string ids=$" | Direct constructionId={c.Construction} districtId={s.District} | "+
            (s.Retained?"Former Exploitation on the same tile":"New entry in the city district roster");
        bool Exact(string line){
            string recorded=lead+start+line+treasury+stars;
            return w.Primary.S("VerificationMessage")==recorded && w.Body=="SUCCESS: "+recorded+updates;
        }
        if(s.Luxury is {} luxury)
            return Exact(LuxuryDistrictLine(s,luxury,tile,width)) &&
                LuxuryReceiptProjection(w.Before) && LuxuryReceiptProjection(w.After)?"Identified":
                completeOnly?"UnboundCashSiteReceipt":Exact("")?"LuxuryPaymentOnly":"UnboundLuxuryReceipt";
        if(Exact(site+ids+" | "))return "Identified";
        if(completeOnly)return "UnboundCashSiteReceipt";
        if(s.Retained && Exact(site+" | "))return "SiteAndPayment";
        if(!s.Retained && Exact(""))return "PaymentOnly";
        return "UnboundCashSiteReceipt";
    }

    void CheckDirectMoney(ActionWitness w,J row,J tool,int slot,int count)
    {
        var site=DistrictActionBound(w,row,tool,slot,count) && CashSiteClock(w,tool)?ReadDirectMoney(w):null;
        if(site?.Luxury!=null && (!OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") ||
           !DraftCancellationClock(tool,w.Before,w.After) || !UniqueKeys(row)))site=null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DirectMoneySite",
            "bound",site==null?"":"bound",site==null?"UnboundCashSite":null);
        if(site==null)return;
        string kind=CashSiteText(w,site,tool);
        string? partial=kind=="Identified"?null:kind;
        CheckValue("PurchaseIdentity",w.T,w.Seat,w.Round,w.Frame,w.Kind+".ConstructionAndDistrict",
            "bound",partial==null?"bound":"",partial);
        bool detailed=kind is "Identified" or "SiteAndPayment";
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DirectMoneySiteAndTreasury",
            "bound",detailed?"bound":"",detailed?null:kind);
    }
}
