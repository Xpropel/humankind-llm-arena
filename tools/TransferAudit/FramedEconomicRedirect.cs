using J=System.Text.Json.JsonElement;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    // The host may prepend a prior-observation treasury update to a move.
    // Recognise only its signed boundary. No attribution of the economic
    // change, intermediate path, arrival, or independent native evidence.
    static bool FramedEconomicRedirect(ActionWitness w,J tool)
    {
        var delivery=tool.P("Delivery");var tag=delivery.P("OrderText");
        var before=w.Before;var meta=before.P("Meta");
        if(!delivery.P("MovementAlert").Known() || !tag.P("Leading").Known() || tag.P("Trailing").Known() ||
           BoundOrderBody(w,tool) is not {} core || core!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           core.Split('\n') is not [var first,_,_] || w.Body.Contains('\r') ||
           ReadMovePair(w) is not {Active:true} pair || !MovePairReceipt(w,tool,pair) ||
           !MarchBody(w,tool,delivery.P("March")) || PlayerCash(before) is not decimal cash ||
           before.At("Economy.FixedPointScale").D()!=1000 || before.At("Economy.MoneyNetExact").D() is not decimal net ||
           !HasRows(before,"Settlements") || OwnQueueForecast(before,w.T,w.Seat,meta.I("SandboxFrame"),cash) is not {Length:>0} forecast)
            return false;

        string prefix=w.Body[..^core.Length];
        string treasury="- **Updated this turn** Money="+Number(cash)+"\n"+forecast+"\n"+
            "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `";
        string end="->"+PatronSigned(net)+"/t`\n\n";
        // The previous rate need not come from either endpoint. Only check
        // the numeric syntax of that slot. Do not derive a change from it.
        if(!prefix.StartsWith(treasury,StringComparison.Ordinal) || !prefix.EndsWith(end,StringComparison.Ordinal) ||
           prefix.Length-treasury.Length-end.Length is <3 or >13)return false;
        var old=prefix[treasury.Length..^end.Length];
        if(!decimal.TryParse(old,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var rate) ||
           rate==net || rate!=decimal.Round(rate,3) || rate is <=-2147483.648m or >=2147483.647m || old!=PatronSigned(rate))return false;

        J Actor(J v)=>v.P("Military").List("OwnArmies").Single(x=>x.P("ArmyGuid").Value()==pair.Id);
        var a=Actor(before);var b=Actor(w.After);
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),tile=b.I("GoToDestinationTileIndex");
        if(a.At("OwnCondition.HasGoToAction").ValueKind!=System.Text.Json.JsonValueKind.True ||
           a.I("GoToDestinationTileIndex")==tile || a.I("TileIndex")==b.I("TileIndex") ||
           !DeferredMessage(core,a,b,width,height,w.Seat,tile) ||
           !first.EndsWith(" Destination "+pair.Goal+" remains active. Arrival is unconfirmed. Read your army again before issuing another order.",StringComparison.Ordinal))
            return false;
        return EconomicRedirectHeader(first,w,a,b,pair);
    }

    static bool EconomicRedirectHeader(string line,ActionWitness w,J a,J b,MovePairFact pair)
    {
        float Ratio(J army)=>army.List("Units").Min(u=>u.P("MovementRatio").GetSingle());
        float ratio=Ratio(b);
        if(b.P("MovementSpeed").ValueKind!=System.Text.Json.JsonValueKind.Number || !b.P("MovementSpeed").TryGetSingle(out float speed) || !float.IsFinite(speed) || speed<=0 ||
           a.P("MovementSpeed").D()!=b.P("MovementSpeed").D() || Ratio(a)<=ratio ||
           ratio is >0 && ratio*speed<0.05f)return false;
        string pct=(ratio*100f).ToString("F0",CultureInfo.InvariantCulture);
        if(ratio is >0 and <1 && pct is "0" or "100")pct=(ratio*100f).ToString("G6",CultureInfo.InvariantCulture);
        int explored=w.Before.P("Map").I("ExploredTileCount");
        int now=w.After.P("Map").I("ExploredTileCount");
        if(explored<0 || now<explored)return false;
        string expected=FormattableString.Invariant($"SUCCESS: Army `{pair.Id}` now at `{pair.At}` in Terr#{b.I("TerritoryIndex")} (MP=`{ratio*speed:0.0}/{speed:0.0}` (`{pct}%`) [Observed MP {Ratio(a)*speed:0.###} -> {ratio*speed:0.###}. ")+
            "Base terrain costs alone may differ from the actual path. Check map_route before movement.]"+
            $", MultiTurnGoTo=`{pair.Goal}`, NewlyRevealedHexes=`+{now-explored}`, LiveCuriosityPins=`";
        // A pin count is not a proof of any visible collectible.
        const string close="`) Destination ";
        int index=line.IndexOf(close,StringComparison.Ordinal);
        if(!line.StartsWith(expected,StringComparison.Ordinal) || index<=expected.Length ||
           !int.TryParse(line.AsSpan(expected.Length,index-expected.Length),NumberStyles.None,CultureInfo.InvariantCulture,out int count))return false;
        return line==expected+count.ToString(CultureInfo.InvariantCulture)+close+pair.Goal+
            " remains active. Arrival is unconfirmed. Read your army again before issuing another order.";
    }
}
