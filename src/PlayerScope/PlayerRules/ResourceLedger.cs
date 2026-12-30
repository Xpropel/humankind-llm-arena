using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope;

public static class ResourceLedger
{
    public static bool Revealed(EmpireResourceStateDto? row) =>
        row is { HasAppeared:true, HaveGodAccess:not true } && !string.IsNullOrWhiteSpace(row.Name);

    public static bool Visible(EmpireCompleteHumanView? view,EmpireResourceStateDto? row) =>
        Revealed(row) && (row!.IsDiscovered || !Version.TryParse(view?.Meta?.BridgeVersion,out var version) ||
            version<new Version(0,6,17));

    private static bool IsFinite(float x) => !(float.IsNaN(x) || float.IsInfinity(x));

    public static decimal? Access(EmpireResourceStateDto? row)
    {
        if (!Revealed(row) || row!.TotalAccessCount is not float shown || !IsFinite(shown) ||
            shown<0 || shown==float.MaxValue || row.TotalAccessCountExact is decimal exact && (float)exact!=shown)return null;
        return ReviewNumber.Charge(row.TotalAccessCountExact,shown);
    }

    public static string Text(decimal? count) => count>=0
        ? count.Value.ToString("G29",CultureInfo.InvariantCulture) : "unknown";

    public static string Total(EmpireResourceStateDto? row) => Text(Access(row));

    public static decimal? Ratio(EmpireResourceStateDto row)
    {
        var ratio=ReviewNumber.Charge(row.ResourceDepositSupremacyRatioExact,row.ResourceDepositSupremacyRatio);
        return ratio is >=0 and <=1 ? ratio:null;
    }

    public static int? WorldAccess(EmpireCompleteHumanView? view, EmpireResourceStateDto row)
    {
        if (!Revealed(row) || row.IsStrategic || row.IsWondrous==true || row.WondrousOwnerEmpireIndex>=0 ||
            row.WorldTotalDepositsCount is not int world || world<0 || world==int.MaxValue)return null;
        // A legacy recording can include the historical calculated threshold. For
        // live seats require the same complete contact set as the native read.
        bool live=Version.TryParse(view?.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,17);
        if (!live && row.SupremacyRequiredCount>0)return world;
        if (live)
        {
            var meta=view!.Meta;
            if (row.SupremacyRequiredCount.HasValue || row.HaveGodAccess!=false ||
                meta.NumberOfMajorEmpires<=meta.EmpireIndex || meta.NumberOfMajorEmpires<=0 ||
                meta.KnownFameStandings==null || meta.NumberOfMajorEmpires-1>meta.KnownFameStandings.Count)return null;
            for (int id=0;id<meta.NumberOfMajorEmpires;id++)
                if (!DiplomaticViewerRules.KnowsMajor(meta,id))return null;
        }
        return row.IsDiscovered && row.HasResourceSupremacy==false && row.WondrousTechnologyResearched==true
            ? world:null;
    }

    private static bool HasSupremacySlot(EmpireCompleteHumanView? view) =>
        Version.TryParse(view?.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,19);

    public static int? NativeRequirement(EmpireCompleteHumanView? view,EmpireResourceStateDto row) =>
        HasSupremacySlot(view) && row.NativeSupremacyRequiredCount is int value &&
        ResourceSupremacyScope.VisibleCount(view!.Meta,row)==value ? value : null;

    public static decimal? Required(EmpireCompleteHumanView? view, EmpireResourceStateDto row)
    {
        if (WorldAccess(view,row) is not int world || world<=0)return null;
        // On the current protocol a construction slot is not a fallback
        // threshold. The engine's separate check can enforce a higher minimum.
        if (HasSupremacySlot(view))return NativeRequirement(view,row);
        if (row.SupremacyRequiredCount>0)return row.SupremacyRequiredCount;
        return row.SupremacyConstructionMinimum is >=0 ? row.SupremacyConstructionMinimum : null;
    }

    public static bool ScopedPrerequisites(EmpireCompleteHumanView view, EmpireResourceStateDto row)
    {
        if (HasSupremacySlot(view) && row.NativeSupremacyRequiredCount.HasValue && NativeRequirement(view,row)==null)
            return false;
        if (row.SupremacyConstructionMinimum==null && row.SupremacyConstructionOptimal==null)return true;
        return WorldAccess(view,row)>0 && !string.IsNullOrWhiteSpace(row.WondrousDefinitionName) &&
            row.SupremacyConstructionMinimum is not <0 && row.SupremacyConstructionOptimal is not <0;
    }

    // A client subtotal over visible offers. Supplier budget limits share the
    // same wallet, so summing AffordableCount would overstate buying power.
    public static (int? Bought,int? Shared,int? OpenCapacity) Offers(EmpireCompleteHumanView view,EmpireResourceStateDto row)
    {
        if (!Visible(view,row) || view?.Meta==null || view.Diplomacy?.MajorRelations==null ||
            view.UnavailableSections?.Contains("Domain10.Diplomacy")==true)return default;
        bool current=Version.TryParse(view.Meta.BridgeVersion,out var version) && version>=new Version(0,6,19);
        long bought=0, shared=0, remaining=0;
        bool any=false, allowed=true, grants=true;
        // Never turn a partial list of known counterparties into a complete budget-independent capacity.
        if(current)
        {
            if(view.Meta.KnownFameStandings==null)return default;
            foreach(var contact in view.Meta.KnownFameStandings)
            {
                if(contact==null || contact.EmpireIndex==view.Meta.EmpireIndex ||
                    !DiplomaticViewerRules.KnowsMajor(view.Meta,contact.EmpireIndex))continue;
                var rows=view.Diplomacy.MajorRelations.Where(x=>x!=null && x.OtherEmpireIndex==contact.EmpireIndex)
                    .Take(2).ToArray();
                if(rows.Length!=1 || rows[0].OtherIsAlive!=false && rows[0].ExternalTrade?.Offers==null)
                    allowed=false;
            }
        }
        var seen=new HashSet<int>();
        bool AccumulatePartner(int partnerId, TradePartnerStateDto? link)
        {
            if (link?.Offers == null) return true;
            foreach (var offer in link.Offers)
            {
                if (offer==null || offer.ResourceName!=row.Name ||
                    !string.IsNullOrWhiteSpace(row.MapResourceName) && offer.ResourceType!=row.MapResourceName)continue;
                if (!seen.Add(partnerId) || offer.PurchasedCount<0)return false;
                any=true;
                bought+=offer.PurchasedCount;
                if (offer.SharedCount>=0)shared+=offer.SharedCount;
                else grants=false;
                if (offer.AvailableCount<0 || string.IsNullOrWhiteSpace(offer.IncreaseTradeFailures) ||
                    current && (string.IsNullOrWhiteSpace(link.TradeFailureFlags) || offer.IsStrategic!=row.IsStrategic))
                    allowed=false;
                else if (current && (link.TradeFailureFlags!="None" ||
                    !(offer.IsStrategic?link.IsStrategicTradeAllowed:link.IsLuxuryTradeAllowed)))continue;
                else if (offer.IncreaseTradeFailures=="None" && offer.AvailableCount>offer.PurchasedCount)
                    remaining+=(long)offer.AvailableCount-offer.PurchasedCount;
            }
            return true;
        }
        foreach (var peer in view.Diplomacy.MajorRelations)
        {
            if (peer?.ExternalTrade?.Offers==null || peer.OtherEmpireIndex==view.Meta.EmpireIndex ||
                !DiplomaticViewerRules.KnowsMajor(view.Meta,peer.OtherEmpireIndex))continue;
            if (!AccumulatePartner(peer.OtherEmpireIndex, peer.ExternalTrade)) return default;
        }
        if (view.Diplomacy.KnownMinorFactions != null)
        {
            foreach (var minor in view.Diplomacy.KnownMinorFactions)
            {
                if (minor?.ExternalTrade?.Offers==null || minor.MinorEmpireIndex==view.Meta.EmpireIndex ||
                    !DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex))continue;
                if (!AccumulatePartner(minor.MinorEmpireIndex, minor.ExternalTrade)) return default;
            }
        }
        return (any && bought<int.MaxValue?(int)bought:null,any && grants && shared<int.MaxValue?(int)shared:null,
            any && allowed && remaining<int.MaxValue?(int)remaining:null);
    }
}
