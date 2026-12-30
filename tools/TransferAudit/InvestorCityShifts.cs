using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
  static string InvestorBuildLine(InvestorChange c){
    var a=c.Before;var b=c.After;
    return $"Extractor now visible at ({b.X},{b.Y}) · BuildExtractorForMe · use #{b.Uses} · "+
      $"quoted {Number(a.Price)} Influence. Observed net Money change {Number(b.Money-a.Money)}.";
  }

  // Receipt evidence only. The adjacent city and empire counters are readings at two
  // observations. This does not establish which changes the extractor caused.
  static bool InvestorCityShifts(ActionWitness w,InvestorChange c,J row,J tool,string notice){
    var a=c.Before;var b=c.After;var d=tool.P("Delivery");
    int sequence=tool.I("ProviderCallSequence");
    if(w.Delivery!=null || w.Phase!=1 || sequence<1 || w.ExactReceiver<=sequence ||
       tool.S("ToolName")!="develop_deposit" && (notice=="" || tool.S("ToolName")!="use_affinity") ||
       !QueueReceiptKey(tool.S("ReceiptId")) || !CampListingPosted(w,row,tool) || !UniqueKeys(tool) ||
       new[]{"OrderText","ReadAlert","PanelAlert","MovementAlert"}.Any(k=>d.P(k).Known()) ||
       w.Body.IndexOfAny(['\r','\u2028','\u2029'])>=0 || VerifiedBody(d,w.Body)!=w.Body ||
       a.Home.S("Status")!="City" || b.Home.S("Status")!="City" || a.Money!=b.Money ||
       a.Price<=0 || a.Influence-b.Influence!=a.Price || a.Produced>=b.Produced ||
       b.Produced-a.Produced!=b.Access-a.Access || InvestorReadingsText(w,c) is not {Length:>0} detail ||
       DirectDistrictStars(w) is not {Length:>0} stars)return false;
    string verified=InvestorBuildLine(c)+detail+notice+stars;
    if(w.Primary.S("VerificationMessage")!=verified)return false;

    var old=w.Before.List("Settlements").ToArray();var latest=w.After.List("Settlements").ToArray();
    var meta=w.Before.P("Meta");int scale=w.Before.P("Economy").I("FixedPointScale");
    bool Fixed(decimal value)=>scale>0 && value>int.MinValue/(decimal)scale && value<int.MaxValue/(decimal)scale &&
      decimal.Truncate(value*scale)==value*scale;
    bool Pair(J left,J right,string key,out decimal x,out decimal y){
      x=y=0;
      if(left.At(key).D() is not decimal l || right.At(key).D() is not decimal r || !Fixed(l) || !Fixed(r))return false;
      x=l;y=r;return true;
    }
    if(old.Length==0 || old.Length!=latest.Length ||
       !Pair(w.Before,w.After,"Economy.MoneyNetExact",out var cash,out var nextCash) || cash==nextCash ||
       !Pair(w.Before,w.After,"Economy.ResearchNetExact",out var sci,out var nextSci) || sci==nextSci)return false;
    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var ids=new HashSet<string>();
    var cells=new HashSet<int>();bool food=false,industry=false;
    foreach(var y in latest){
      string id=y.P("SettlementGuid").Value(),name=y.S("Name");
      if(!PositiveId(id) || !ids.Add(id) || !cells.Add(y.I("TileIndex")) ||
         old.Where(v=>v.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var x] ||
         x.S("Status")!="City" || y.S("Status")!="City" || x.S("Name")!=name ||
         !names.Add(name) || name.Length>64 || ShiftCityName(name)==null ||
         !ExactSite(x,y,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
         new[]{x,y}.Any(z=>z.P("OwnerEmpireIndex").Known() && z.I("OwnerEmpireIndex")!=w.Seat) ||
         !Pair(x,y,"LiveMeasures.ExactYields.Population",out var pop,out var pop2) ||
         pop!=pop2 || pop<0 || pop!=decimal.Truncate(pop) ||
         !Pair(x,y,"LiveMeasures.ExactYields.StabilityTarget",out var stability,out var stability2) ||
         stability!=stability2 || stability is <0 or >100 ||
         !Pair(x,y,"LiveMeasures.Growth.Net",out var g,out var g2) ||
         !Pair(x,y,"LiveMeasures.ExactYields.Industry",out var work,out var work2) || work<0 || work2<0)return false;
      food|=g!=g2;industry|=work!=work2;
    }
    return food && industry && EconomicUpdateLines(w,["SUCCESS: "+verified,
      "- **Updated this turn** Influence="+Number(b.Influence)],cash,nextCash,true)==w.Body;
  }
}
