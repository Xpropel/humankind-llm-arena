using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only after the live translator failed to bind a single resource. Never retarget.
    internal static string SellerResourceReadback(ToolSessionContext ctx,Dictionary<string,string> args,
        EmpireCompleteHumanView view)
    {
        if (ctx.InputClosed || ctx.LastRefreshFailed || ctx.NeedsFreshViewBeforeNextMutation ||
            view?.Meta is not { IsAlive:true, WorldSeed:null, SandboxFrame:>=0, Turn:>0, ObservationSequence:>0 } m ||
            m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !Version.TryParse(m.BridgeVersion,out var version) || version<new Version(0,6,20) ||
            view.UnavailableSections is not { Count:0 } || args.Count!=4 || args.GetValueOrDefault("op")!="buy" ||
            !int.TryParse(args.GetValueOrDefault("count"),NumberStyles.None,CultureInfo.InvariantCulture,out int total) || total<=0 ||
            !int.TryParse(args.GetValueOrDefault("empireId"),NumberStyles.None,CultureInfo.InvariantCulture,out int seller) ||
            args.GetValueOrDefault("resource") is not { Length:>0 } id ||
            !TradeBinding.TryGetKnownTradePartner(view,seller,out var trade,out bool minor) || minor ||
            seller>=m.NumberOfMajorEmpires || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.KnownFameStandings.Count(x=>x?.EmpireIndex==seller)!=1 ||
            view.Diplomacy.KnownMinorFactions?.Any(x=>x==null || x.MinorEmpireIndex==seller)!=false ||
            view.Diplomacy.MajorRelations.FirstOrDefault(x=>x?.OtherEmpireIndex==seller) is not {IsFullyKnown:true,OtherIsAlive:true} peer ||
            DiplomaticViewerRules.PartialContact(peer) ||
            trade is not {RoadStatus:"Suspended", TradeFailureFlags:"TradeLinkSuspended",
                          IsStrategicTradeAllowed:false, Offers:{Count:>0} offers} ||
            offers.Any(x=>x==null || string.IsNullOrWhiteSpace(x.ResourceType) ||
                          id.Equals(x.ResourceType,StringComparison.OrdinalIgnoreCase)) ||
            offers.Select(x=>x.ResourceType).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=offers.Count ||
            view.Economy?.Resources?.Where(x=>x!=null && id.Equals(x.MapResourceName,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [{IsStrategic:true, HaveGodAccess:false} own] ||
            id!=own.MapResourceName || !ResourceLedger.Visible(view,own) ||
            offers.Any(x=>string.IsNullOrWhiteSpace(x.ResourceName) || x.ResourceName==own.Name ||
                id.Equals(x.ResourceName,StringComparison.OrdinalIgnoreCase) || id.Equals(x.LocalizedName,StringComparison.OrdinalIgnoreCase) ||
                id.Equals(OfficialEnglishLocalization.ResolveOfficialTitle(x.ResourceName,x.LocalizedName),StringComparison.OrdinalIgnoreCase)))return "";
        return FormattableString.Invariant($" At T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame}, E{seller} shows no offer with that ID. Your resource list is separate. E{seller} also shows Road=Suspended and Strategic=False. Recheck view_panel(tab=\"trade\",targetId=\"{seller}\") before deciding. No order sent.");
    }
}
