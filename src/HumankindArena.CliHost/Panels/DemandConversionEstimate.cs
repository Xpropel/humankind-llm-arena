using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// The public quote is conditional. The game revalidates each demand when
// AcceptDemands executes. A failed gain is counted once per demand, whereas
// an ordinary money term is counted once per grievance.
public sealed record DemandConversionEstimate(int Terms,decimal Conversion,decimal Money,
    decimal Treasury,decimal Projected,bool OtherTerms)
{
    public decimal Combined=>Money+Conversion;
}

public static partial class EnginePanelInspector
{
    private static bool CurrentMoney(decimal value,int scale)=>scale>0 &&
        value is >int.MinValue and <int.MaxValue && value*scale is >int.MinValue and <int.MaxValue &&
        decimal.Truncate(value*scale)==value*scale;

    public static bool IncludesIncomingConversion(EmpireCompleteHumanView? v,int other)=>
        v?.Meta is {EmpireIndex:>=0} m && other>=0 && other!=m.EmpireIndex &&
        v.Diplomacy?.Demands?.Any(d=>d!=null && d.InitiatorEmpireIndex==other &&
            d.TargetEmpireIndex==m.EmpireIndex && d.Status=="Invalid")==true;

    public static DemandConversionEstimate? AcceptanceEstimate(EmpireCompleteHumanView v,int other)
    {
        if(!IncludesIncomingConversion(v,other) ||
           v.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0} m || !DemandIdentity.ActiveList(m) ||
           v.Diplomacy.GrievanceViewerEmpireIndex!=m.EmpireIndex ||
           v.UnavailableSections is not {Count:0} ||
           v.Diplomacy.MajorRelations?.Where(r=>r?.OtherEmpireIndex==other).Take(2).ToArray()
                is not [{IsFullyKnown:true,OtherIsAlive:true,IsAtWar:false,Conflict:{DemandSourcesRead:true}} peer] ||
           peer.Conflict.ViewerEmpireIndex!=m.EmpireIndex || peer.Conflict.PartnerEmpireIndex!=other ||
           peer.AvailableActions?.Where(a=>a?.Action=="AcceptDemands").Take(2).ToArray() is not [var accept] ||
           !IsDemandActionReady(peer,accept,v) || v.Diplomacy.Demands.Any(d=>d==null) ||
           DemandBundle.Review(m,v.Diplomacy.Demands,other,"AcceptDemands").Length!=64 ||
           v.Economy is not {FixedPointScale:>0,MoneyStockRaw:not null,MoneyStockExact:decimal stock,
              MoneyStock:not null} e || !BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,
                   e.MoneyStockRaw,e.FixedPointScale))return null;
        int scale=e.FixedPointScale.Value,terms=0;
        decimal fallback=0,money=0;bool otherTerms=false;
        foreach(var row in v.Diplomacy.Demands)
        {
            if(row.InitiatorEmpireIndex!=other || row.TargetEmpireIndex!=m.EmpireIndex)continue;
            if(row.GrievanceCount<1)return null;
            if(row.Status=="Invalid"){
                if(row.ConversionGainExact is not decimal n || n<=0 || !CurrentMoney(n,scale) ||
                   row.ConversionGain is not float displayed || (float)n!=displayed ||
                   terms>0 && fallback!=n*terms)return null;
                terms++;fallback+=n;
            }else if(IsLiveDemandTerm(row)){
                if(row.TargetGainType!="Money"){otherTerms=true;continue;}
                if(row.MoneyValueExact is not decimal price || price<0 || row.MoneyValue!=(float)price ||
                   DemandBundle.Amount(row) is not decimal amount || !CurrentMoney(amount,scale))return null;
                money+=amount;
            }else return null;
            if(!CurrentMoney(fallback+money,scale))return null;
        }
        if(terms==0 || !CurrentMoney(stock-(fallback+money),scale))return null;
        return new(terms,fallback,money,stock,stock-(fallback+money),otherTerms);
    }

    // A missing quote must not silently collapse to the cost of the live terms.
    public static string AcceptanceWarning(EmpireCompleteHumanView? view,int other)
    {
        if(view==null || !IncludesIncomingConversion(view,other))return "";
        if(AcceptanceEstimate(view,other) is not {} estimate)
            return "Invalid terms may convert to a Money payment by you on acceptance. Total unknown. Recheck diplomacy before accepting.";
        static string N(decimal d)=>d.ToString("G29",CultureInfo.InvariantCulture);
        var p=estimate;
        string extra=p.Money>0?$" plus {N(p.Money)} in Money terms":"";
        string debt=p.Projected<0?" This could create or increase debt.":"";
        string otherEffects=p.OtherTerms?" Other terms also apply.":"";
        return $"Invalid terms can still cost Money. If all {p.Terms} convert at this quote, you pay {N(p.Conversion)} Money{extra}. "+
            $"Projected stock {N(p.Treasury)} → {N(p.Projected)}. The game rechecks terms on acceptance."+debt+otherEffects;
    }
}
