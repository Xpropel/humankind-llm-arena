using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Direct catalog infrastructure buyouts may carry a pre-order simultaneous-turn
    // cash notice before SUCCESS: or be framed with Delivery.OrderText (leading and/or
    // trailing). Verify any leading notice against w.Before (never crediting it for
    // post-order payment facts) and return the stripped order reply+trailing notice
    // for BuyoutDetail/PurchaseText verification.
    static string? CatalogBuyoutNotice(ActionWitness w,J row,J tool,int slot,int count,CashPurchase c,int start,out bool noticeConflict)
    {
        noticeConflict=false;
        var d=tool.P("Delivery");var tag=d.P("OrderText");var a=w.Primary;
        var pre=w.Before.P("Meta");var post=w.After.P("Meta");
        if(w.Delivery!=null || w.Kind!="buyout_available_construction" || w.Order!="OrderBuyoutAvailableConstruction" ||
           c.Queued || c.Tile.HasValue || !c.Item.StartsWith("Infrastructure_",StringComparison.Ordinal) ||
           w.Parameters.S("currency")!="Money" || !SuccessfulOrder(a) || !UniqueKeys(row) || !UniqueKeys(a) ||
           a.S("OrderType")!=w.Order || a.S("ActionType")!=w.Kind || a.I("OutcomeKind")!=1 ||
           row.S("VerificationMessage")!=a.S("VerificationMessage") || tool.S("ToolCallId")!=a.S("ActionId") ||
           start!=pre.I("SandboxFrame") || start<0 || post.I("SandboxFrame")!=w.Frame || start>=w.Frame ||
           !OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !UniqueKeys(d) || !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           d.P("MovementAlert").Known() || d.P("PanelAlert").Known() || d.P("March").Known() ||
           w.Body.Any(ch=>ch!='\n' && (char.IsControl(ch) || ch is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2)return null;

        string verified=a.S("VerificationMessage").TrimEnd();
        string exact="SUCCESS: "+verified;
        bool framed=tag.ValueKind!=JsonValueKind.Undefined;
        bool hasLeading=framed?tag.P("Leading").Known():true;
        int lead=hasLeading?(framed?tag.P("Leading").I("Chars"):w.Body.IndexOf("\n\n",StringComparison.Ordinal)+2):0;
        if(verified.Length==0 || lead>=w.Body.Length ||
           (hasLeading && lead is <4 or >8192) || (!hasLeading && (!framed || lead!=0)) ||
           !w.Body.AsSpan(lead).StartsWith(exact,StringComparison.Ordinal) ||
           !exact.StartsWith("SUCCESS: Native completion confirmed for ",StringComparison.Ordinal) ||
           exact.Contains("- **Updated this turn** ",StringComparison.Ordinal))return null;

        string opened=w.Body[lead..],tail=opened[exact.Length..];
        if(tail.Length>0 && (tail[0]!='\n' || !EnvelopeNotice(tail,false)))return null;
        if(framed && BoundOrderBody(w,tool)!=exact)return null;

        if(hasLeading){
            string head=w.Body[..lead];
            if(!EnvelopeNotice(head,true))return null;
            // Reject any purchase/completion tokens or post-order frame estimates inside the leading pre-read notice.
            foreach(string key in new[]{"Native payment ","Native completion confirmed ","Own cityId=","Later cityId=",
                     "Purchased constructionId=","districtId=","Next constructionId=","Treasury ","Treasury=",
                     "District (","Added infrastructure ","produced access ","total access ","Head [","Queue empty",
                     "MoneyPrice=","MoneyAffordable=","Jobs assigned/slots ","ERROR",
                     FormattableString.Invariant($"- Buyout estimates F{w.Frame},")})
                if(head.Contains(key,StringComparison.OrdinalIgnoreCase))return null;

            var headLines=head[..^2].Split('\n');
            if(headLines.Length is not (2 or 3))return null;
            if(headLines[0]!="- **Updated this turn** Money="+Number(c.Before))return null;
            if(DetailedTradeForecast(w with{After=w.Before,Frame=start},c.Before,headLines[1],true)==null)return null;
            if(headLines.Length==3){
                if(!Price39(w.Before.P("Economy"),"MoneyNet",out var beforeNet) ||
                   !TenetMacro(headLines[2],beforeNet))return null;
            }
        }

        if(BuyoutDetail(opened,c,start,w.Frame)!=true || !PurchaseText(opened,c,w.Frame))return null;
        noticeConflict=CashNotices(w,c,tail)=="Conflict";
        return opened;
    }
}
