using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static class TerritoryResourceNotice
{
    // The AI count classifies access units by the district index. The
    // production ledger records output. They can differ even at one frame,
    // so never replace one amount with the other or infer a site count.
    internal static string Compare(EmpireCompleteHumanView? view,EmpireResourceStateDto? r)
    {
        if(view?.Meta is not {EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            view.UnavailableSections?.Count!=0 || view.Economy?.Resources==null || view.Settlements==null ||
            r is not {IsDiscovered:true,IsExtractionUnlocked:true,ExtractedInOwnTerritories:int cached,
                DepositsInOwnTerritories:int units,ProducedAccessCount:decimal actual,TotalAccessCountExact:decimal total,
                Receipt:{AccessesFromCities:{} cities,AccessesFromOutposts:{} camps} receipt} ||
            !ResourceLedger.Visible(view,r) || string.IsNullOrWhiteSpace(r.MapResourceName) ||
            cached<0 || cached>units || units>=int.MaxValue || actual<=0 || actual==cached || actual>=int.MaxValue ||
            actual>total || ResourceLedger.Access(r)!=total ||
            view.Economy.Resources.Count(x=>x!=null && (x.MapResourceName==r.MapResourceName || x.Name==r.Name))!=1 ||
            !view.Economy.Resources.Any(x=>ReferenceEquals(x,r)) ||
            receipt.Cities<0 || receipt.Outposts<0 || (long)receipt.Cities+receipt.Outposts!=actual)return "";
        var seen=new HashSet<ulong>();
        bool Bound(List<SettlementResourceSourceDto> sources,int worth,string kind){
            long sum=0;
            foreach(var s in sources){
                if(s==null || s.SettlementGuid==0 || s.Frozen || s.Value<=0 || s.LeechedResources!=0 ||
                    !seen.Add(s.SettlementGuid) ||
                    view.Settlements.Where(x=>x!=null && x.SettlementGuid==s.SettlementGuid).Take(2).ToArray() is not [var home] ||
                    home.Status!=kind)return false;
                sum+=s.Value;
            }
            return sum==worth;
        }
        if(!Bound(cities,receipt.Cities,"City") || !Bound(camps,receipt.Outposts,"Camp"))return "";
        return FormattableString.Invariant($" | F{m.SandboxFrame} AI territory count differs from current production. Output from cities={receipt.Cities}, outposts={receipt.Outposts}. These are access units. Refresh before relying on the AI count.");
    }
}
