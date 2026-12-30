using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The separately metered old partner contributes no delivered access.
    // Validate both sellers in the buyer's own simulation ledger.
    static TargetAssessment SuspendedImportTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,IncreasedPurchase data)
    {
        var r=data.Terms;
        if(r.Strategic || data.Previous!=0 || r.Own!=0 || r.Incoming!=0 || r.OwnAfter!=data.Target ||
           ReadSuspendedSource(w,data.Target,r.Type,r.Name) is not {} frozen ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")) ||
           r.All-r.Upkeep!=r.AllAfter-r.LinkAfter)return Unread("NoScopedSuspendedImport");
        var selected=CheckImportBalances(w,a,b,r,0,data.Target);
        if(selected.State!="Match")return selected;
        foreach(var (z,v,post) in new[]{(a,w.Before,false),(b,w.After,true)}){
            var raw=z.Snapshot;var s=z.Actual;var own=post?r.OwnAfter:r.Own;
            if(raw.I("Version")!=1 || z.Frame+1L!=s.I("Frame") || raw.I("Tiles")!=(long)z.Width*z.Height ||
               new[]{"BuyerReadback","MaintenanceReadback","EconomicReadback"}.Any(k=>raw.I(k)!=1 || s.I(k)!=1) ||
               NativeDecimal(s.At("Balances.ResearchRate"),z.Scale) is not decimal science ||
               science!=v.At("Economy.ResearchNetExact").D())return Unread("NoScopedSuspendedImport");
            var ledger=s.List("BuyerLedger").ToArray();
            if(ledger.Length<2 || ledger.Any(x=>x.I("Buyer")!=w.Seat || x.I("Seller")<0 || x.I("Seller")==w.Seat || !HasRows(x,"Items")) ||
               ledger.Select(x=>x.I("Seller")).Distinct().Count()!=ledger.Length)return Unread("UnboundSupplierLedger");
            foreach(var peer in ledger){
                int seller=peer.I("Seller");
                var items=peer.List("Items").Where(x=>SuspendedAlias(x,r.Type,r.Name,"Code","Name")).ToArray();
                bool chosen=seller==r.Seller,prior=seller==frozen.Seller;
                if(!chosen && !prior && items.Length==0)continue;
                if(items is not [var item] || item.S("Code")!=r.Type || item.S("Name")!=r.Name ||
                   NativeDecimal(item.P("Licensed"),z.Scale) is not decimal licenses ||
                   NativeDecimal(item.P("Delivered"),z.Scale) is not decimal delivered ||
                   NativeDecimal(item.P("Own"),z.Scale) is not decimal amount)return Unread("MissingSupplierItem");
                decimal received=chosen && post?data.Target:0;
                if(licenses!=(prior?frozen.Units:received) || delivered!=received || amount!=own)
                    return Observed(false,"BuyerSuspendedSupplyConflict");
                if(chosen || prior){
                    var link=Peer(v,w.Seat,seller).P("ExternalTrade");
                    if(!peer.P("BaseMaintenance").Known() || LinkCost(peer,link,z.Scale,false) is not bool basis ||
                       LinkCost(peer,link,z.Scale,true) is not bool current)return Unread("NoBoundSupplierMaintenance");
                    if(!basis || !current)return Observed(false,"SupplierLinkCostConflict");
                }
            }
            if(ledger.Count(x=>x.I("Seller")==frozen.Seller)!=1)return Unread("MissingSuspendedSupplier");
        }
        return Observed(true,"InitialLuxuryBatchSeparateSuspendedLicense");
    }

    // No loose suffix match for this new variant. Keep the order, all estimates
    // and the concurrent empire changes under the existing exact receipt.
    static bool SuspendedReceipt(ActionWitness w,J tool,IncreasedPurchase data,string core)
    {
        var d=tool.P("Delivery");var r=data.Terms;
        if(w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           r.Strategic || data.Previous!=0 || data.Target<2 || tool.S("ErrorCode")!="" ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || !UniqueKeys(d) ||
           tool.P("SubPhaseIndex").Known() && tool.I("SubPhaseIndex")!=w.Phase ||
           !DraftCancellationClock(tool,w.Before,w.After) || !UpperDigest(d.S("BodySha256")) ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           !HasRows(w.Before.P("Economy"),"MoneyBreakdown") || !HasRows(w.After.P("Economy"),"MoneyBreakdown") ||
           !StableTradeCities(w) || core!="SUCCESS: "+w.Primary.S("VerificationMessage") ||
           w.Body.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')) ||
           w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2)return false;
        string[] lines=w.Body.Split('\n');
        if(lines.Length is <3 or >5 || lines[0]!=core || lines[1]!="- **Updated this turn** Money="+Number(r.CashAfter) ||
           DetailedTradeForecast(w,r.CashAfter,lines[2],true) is not {} prices)return false;
        return EconomicUpdateLines(w,[core,lines[1],prices],r.Net,r.NetAfter,true)==w.Body;
    }
}
