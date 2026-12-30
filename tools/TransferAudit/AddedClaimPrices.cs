using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string PricedClock="added-links-prices-wallet-and-clock";
    const string PricedExact="added-links-prices-and-wallet";

    // This is only a candidate for the existing menu and clock check.
    // Neither a notice nor the shape of a line is evidence of its figures.
    static bool PriceLineShape(J delivery,string signed)
    {
        if(signed.Length>1800 || VerifiedBody(delivery,signed)!=signed ||
           signed.Split('\n') is not [var vm,var line] ||
           !vm.StartsWith("SUCCESS: E",StringComparison.Ordinal) ||
           !vm.EndsWith(" created, validity=Valid.",StringComparison.Ordinal))return false;
        const string pair=@"Demand#[0-9]{1,10}=[1-9][0-9]{0,9}";
        const string layout=@"\AYour embassy asks E[0-3] to pay Money \(new "+pair+"(?:, "+pair+
            @"){1,6}\)\. Your treasury read [0-9]{1,7}(?:\.[0-9]{1,3})? at F[0-9]{1,10} and F[0-9]{1,10}\."+
            @" Acceptance and payment are unconfirmed\.\z";
        return Regex.IsMatch(line,layout,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    }

    // Called with the reviewed, one-to-one links from ReadMoneyBatch in the
    // selected order. The issued primary ticket remains the old single line.
    static bool PricedClaimBody(ActionWitness w,MoneyBatch f)
    {
        var m=w.Before.P("Meta");
        if(f.Previous.Length==0 || !w.Body.Contains('\n') || w.Delivery!=null ||
           w.Args.P("empireId").ValueKind!=JsonValueKind.Number || w.Args.P("empireId").GetRawText()!=Number(f.Peer) ||
           w.Primary.S("VerificationMessage")!=f.Receipt ||
           new[]{"ValidationStatus","ValidationFrame","ValidationReadings"}
               .Any(k=>w.Primary.P(k).ValueKind!=JsonValueKind.Null) ||
           new[]{"ObservedBuyout","ObservedLicenseChange"}.Any(k=>w.Primary.P(k).Known()) ||
           new[]{"EngagementReceipt","PathResultStatus"}.Any(k=>w.Primary.P(k).Known() &&
               (w.Primary.P(k).ValueKind!=JsonValueKind.String || w.Primary.S(k)!="")) ||
           m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0 ||
           new[]{"WorldWidth","WorldHeight","WorldWrap"}.Any(k=>!SameData(m.P(k),w.After.P("Meta").P(k))))return false;
        foreach(var v in new[]{w.Before,w.After}){
            var meta=v.P("Meta");var e=v.P("Economy");var partner=Peer(v,w.Seat,f.Peer);
            if(!UniqueKeys(meta) || !UniqueKeys(e) || !partner.B("TheirWarSupportKnown") ||
               partner.At("Conflict.EffectiveState").Value()=="PartialyKnown" ||
               partner.At("Conflict.ExternalSubState").Value()=="PartialyKnown" ||
               meta.List("KnownFameStandings").Where(x=>x.I("EmpireIndex")==f.Peer).ToArray() is not [var standing] ||
               !standing.B("IsAlive") || !Price39(e,"MoneyStock",out var cash) || cash!=f.Funds ||
               e.I("MoneyStockRaw") is <0 or int.MaxValue || PlayerCash(v)!=f.Funds ||
               v.P("Diplomacy").List("Grievances").Any(x=>x.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null))return false;
        }
        string slots=string.Join(", ",f.Links.Select(x=>FormattableString.Invariant($"Demand#{x.Slot}={x.Amount}")));
        string extra=FormattableString.Invariant($"Your embassy asks E{f.Peer} to pay Money (new {slots}). ")+
            FormattableString.Invariant($"Your treasury read {f.Funds:G29} at F{f.Frame} and F{w.Frame}. Acceptance and payment are unconfirmed.");
        return w.Body=="SUCCESS: "+f.Receipt+"\n"+extra;
    }

    bool SignedMoneyRecipient(int id)=>id>0 &&
        calls.Where(c=>c.I("CallSequence")==id).ToArray() is [var call] && SignPassage(call);
}
