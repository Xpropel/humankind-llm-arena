using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class InvestmentPanel
{
    public const string Recheck = "Both tools use one empire meter. Wait for the result and refresh before investing again.";
    private static string Number(decimal? value)=>value?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";
    private static string Change(decimal? value)=>(value>0 ? "+" : "")+Number(value);
    private static string Uses(PowerInvestorDto x)=>x.CompletedInvestments is int count && count>=0 ?
        count.ToString(CultureInfo.InvariantCulture) : "unknown";
    private static string Status(string? flags)=>string.IsNullOrWhiteSpace(flags) || flags=="Unknown" ? "unknown" : flags;
    private static string Meter(PowerInvestorDto x)=>
        $"{DiplomacyNumbers.Amount(x.StockExact,x.Stock,true)}/{DiplomacyNumbers.Amount(x.ThresholdExact,x.Threshold)}";
    private static string UnreadyAmount(EmpireCompleteHumanView v,PowerInvestorDto x)
    {
        var status=v.EraAndCulture.AffinityStatus;
        if (x.FailureFlags!="ActionNotReady" || !x.StockExact.HasValue || !x.ThresholdExact.HasValue ||
            status==null || !status.TryGetValue("FailureFlags",out var flags) || flags!=x.FailureFlags ||
            !status.TryGetValue("InvestmentFailureAmount",out var value) ||
            !int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<0 || n==int.MaxValue)
            return "";
        return $" (banner amount {n})";
    }
    private static string GlobalQuote(EmpireCompleteHumanView v,PowerInvestorDto x)=>
        $"cost {Number(PowerInvestorRules.GlobalPrice(x))} Influence, stock {Number(PowerInvestorRules.Balance(v))}, flags {Status(x.FailureFlags)}{UnreadyAmount(v,x)}";

    public static string Unavailable(EmpireCompleteHumanView v,int tile)
    {
        // Both translators stop here before constructing an order.
        const string error="ERROR [InvestmentUnavailable]: No order was sent. ";
        const string panel="view_panel(tab=\"cultures\", targetId=\"investments\")";
        if (v?.Meta is {SandboxFrame:>=0} m && v.UnavailableSections?.Any(s=>s is "Domain2.EraAndCulture" or "Domain3.Economy" or
            "Domain8.Map" or "Map.ViewerIdentity")==false &&
            v.EraAndCulture is {} era && string.Equals(era.AffinityOrientation,"Merchant",StringComparison.OrdinalIgnoreCase) &&
            PowerInvestorRules.Scoped(v))
        {
            var x=era.PowerInvestor;
            string prefix=error+$"F{m.SandboxFrame} ";
            if(x.FailureFlags=="ActionNotReady" && x.Deposits.Count==0)
                return prefix+"Power Investor is unavailable across your empire. Changing tiles cannot clear this flag. "+
                    "Wait for readiness to change before retrying. "+Summary(v);
            var q=x.Deposits.Find(z=>z.TileIndex==tile);
            if (q!=null && !PowerInvestorRules.Ready(v,q))
                return prefix+Format(v,q)+". "+(x.Deposits.Any(row=>PowerInvestorRules.Ready(v,row))
                    ? "Choose a ready develop_deposit entry in "+panel+"."
                    : "No ready quote. Recheck "+panel+" after a change.");
            if (x.FailureFlags!="None")return prefix+Summary(v);
            if (q==null)return prefix+"No quote for this location in this view. "+Summary(v);
        }
        return error+"Check the current Power Investor quotes in "+panel+".";
    }

    public static string Summary(EmpireCompleteHumanView v)
    {
        if (!PowerInvestorRules.Scoped(v))return "Current Power Investor quotes unavailable.";
        var x=v.EraAndCulture.PowerInvestor;
        var ready=x.Deposits.Where(q=>PowerInvestorRules.Ready(v,q)).ToArray();
        int builds=ready.Count(q=>PowerInvestorRules.Builds(q.Outcome));
        int invests=ready.Count(q=>PowerInvestorRules.Invests(q.Outcome));
        int minors=ready.Count(q=>PowerInvestorRules.BenefitsMinor(q.Outcome));
        string breakdown=ready.Length>0 ? $" [build={builds}, invest={invests}, minor={minors}]" : "";
        string topBlock=ready.Length<x.Deposits.Count
            ? x.Deposits.Where(q=>!PowerInvestorRules.Ready(v,q))
                .Select(q=>new[]{x.FailureFlags,q.FailureFlags,q.AffinityFlags}.Select(Status).FirstOrDefault(s=>s!="None" && s!="unknown") ?? "unaffordable/other")
                .GroupBy(s=>s,StringComparer.Ordinal).OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key,StringComparer.Ordinal)
                .Select(g=>$", topBlock={g.Key}({g.Count()})").FirstOrDefault() ?? ""
            : "";
        string figures=$"Power Investor ready={ready.Length}/{x.Deposits.Count}{breakdown}, meter={Meter(x)}, uses={Uses(x)}, {GlobalQuote(v,x)}{topBlock}.";
        if (ready.Length>1)
            return $"{figures} Alternatives share one meter. Recheck view_panel(tab=\"cultures\", targetId=\"investments\") after each result.";
        return $"{figures} See view_panel(tab=\"cultures\", targetId=\"investments\") for all observed quotes.";
    }

    // These are the values of the selected player's native investment tooltip.
    // The resource owner's quoted benefit is not a reading of the owner's account.
    public static string Benefits(InvestmentQuoteDto q)
    {
        if (q.FailureFlags!="None" || q.AffinityFlags!="None")return "";
        if (PowerInvestorRules.PaysMerchant(q.Outcome))
        {
            string own=Change(PowerInvestorRules.QuotedMoney(q));
            string owner=q.Outcome=="InvestInOtherMajorExtractor" ?
                $" · resource owner Money {Change(DiplomacyNumbers.Read(q.OwnerMoneyGainExact,q.OwnerMoneyGain,true))}" : "";
            return $" · own Money {own}{owner} · trade roads {DiplomacyNumbers.Amount(q.TradeRoadsExact,q.TradeRoads)}";
        }
        return PowerInvestorRules.BenefitsMinor(q.Outcome) ?
            $" · Patronage {Change(DiplomacyNumbers.Read(q.PatronageGainExact,q.PatronageGain,true))}"+
            $" · Lifetime {Change(DiplomacyNumbers.Read(q.LifetimeGainExact,q.LifetimeGain,true))}" : "";
    }

    public static string Format(EmpireCompleteHumanView v,InvestmentQuoteDto q)
    {
        var x=v.EraAndCulture.PowerInvestor;
        if (q==null || x?.Deposits==null || !x.Deposits.Contains(q) || x.Turn!=v.Meta.Turn ||
            x.ViewerEmpireIndex!=v.Meta.EmpireIndex || q.ViewerEmpireIndex!=x.ViewerEmpireIndex ||
            !string.Equals(v.EraAndCulture.AffinityOrientation,"Merchant",StringComparison.OrdinalIgnoreCase))return "";
        var d=PowerInvestorRules.Deposit(v,q.TileIndex);
        if (d==null || d.DepositIndex!=q.DepositIndex || d.ResourceName!=q.Resource || d.OwnerEmpireIndex!=q.OwnerEmpireIndex)return "";
        var title=v.Economy.Resources.Find(r=>r.MapResourceName==q.Resource && r.HasAppeared)?.Name;
        string symbol=string.IsNullOrWhiteSpace(title)?q.Resource:title;
        bool ready=PowerInvestorRules.Ready(v,q);
        var why=new[]{x.FailureFlags,q.FailureFlags,q.AffinityFlags}.Select(Status)
            .Where(s=>s!="None" && s!="unknown").Distinct().ToList();
        var cost=PowerInvestorRules.Price(q);
        var balance=PowerInvestorRules.Balance(v);
        if (!ready && !(x.CompletedInvestments>=0))why.Add("use count unknown");
        if (cost>balance)why.Add($"available Influence {Number(balance)}");
        if (cost!=PowerInvestorRules.GlobalPrice(x) && cost.HasValue)why.Add("global price differs");
        if (q.FailureFlags?.Contains("ResourceNotDiscovered",StringComparison.Ordinal)==true)
            why.Add("resource visible, extraction is locked");
        string action=ready?$"develop_deposit(op=\"invest\", x={d.Column}, y={d.Row})":$"({d.Column},{d.Row})";
        string resLabel=string.Equals(symbol,q.Resource,StringComparison.OrdinalIgnoreCase)?symbol:$"{symbol}({q.Resource})";
        string note=ready?"":why.Count>0?" · "+string.Join(", ",why):" · eligibility unknown";
        string outcome=string.IsNullOrWhiteSpace(q.Outcome)?"":$" {q.Outcome}";
        return $"{action} E{q.OwnerEmpireIndex} {resLabel}{outcome} · {Number(cost)} Influence{Benefits(q)}{note}";
    }

    public static string Render(EmpireCompleteHumanView v)
    {
        if (!PowerInvestorRules.Scoped(v))return "No observed Power Investor quotes for this seat.";
        var x=v.EraAndCulture.PowerInvestor;
        var b=new StringBuilder($"## Power Investor · E{v.Meta.EmpireIndex} T{v.Meta.Turn}\n");
        b.AppendLine($"Meter {Meter(x)} · used {Uses(x)} · {GlobalQuote(v,x)}");
        bool hasReady=x.Deposits.Any(q=>PowerInvestorRules.Ready(v,q));
        b.AppendLine(hasReady
            ? "Use x,y from rows marked `develop_deposit(op=\"invest\", x, y)` for that tool or `use_affinity(ability=\"merchant_power_investor\", x, y)`. "+Recheck+" Building a new extractor, investing in a major extractor (own/owner Money + trade roads; no Patronage/Lifetime), and investing for a minor (Patronage + Lifetime only; no direct Money payout) have different effects."
            : "Each order selects one deposit. Building a new extractor, investing in a major extractor (own/owner Money + trade roads; no Patronage/Lifetime), and investing for a minor (Patronage + Lifetime only; no direct Money payout) have different effects.");
        if (x.Deposits.Count==0)
            b.AppendLine(x.FailureFlags!="None" && !string.IsNullOrWhiteSpace(x.FailureFlags)
                ? $"- No per-tile quotes evaluated while global FailureFlags=`{x.FailureFlags}` (meter {Meter(x)})."
                : "- 0 revealed eligible deposits observed for this seat.");
        foreach (var q in x.Deposits.OrderByDescending(q=>PowerInvestorRules.Ready(v,q)).ThenBy(q=>q.Outcome,StringComparer.Ordinal).ThenBy(q=>q.TileIndex))
        {
            string line=Format(v,q);
            if (line.Length>0) b.AppendLine("- "+line);
        }
        return b.ToString();
    }
}
