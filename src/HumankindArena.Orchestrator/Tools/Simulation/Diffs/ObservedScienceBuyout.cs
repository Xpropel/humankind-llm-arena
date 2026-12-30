using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This supplement describes a city's own rate and a visible timer, independently
    // of empire research, technology progress and the reason for any rate change.
    private static string ObservedScienceBuyout(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState first,SettlementCompleteState last)
    {
        const string item="Repeatable_Science";
        if(cmd?.Parameters is not {Count:4} fields || fields.GetValueOrDefault("currency")!="Money" ||
            ticket is not {IsTimeout:false,PostOrderResponseValue:1} || ticket.ValidationStatus!=null || ticket.ValidationFrame!=null ||
            ticket.ValidationReadings!=null || before?.Meta is not {BridgeVersion:"0.6.20",EmpireGuid:>0,IsReady:false} a ||
            after?.Meta is not {IsReady:false} b || first==null || last==null || ticket.ObservedBuyout is not {} proof ||
            a.EmpireGuid!=b.EmpireGuid || a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            proof.ActionId!=cmd.ActionId || proof.ConstructionId==0 || proof.Turn!=a.Turn || proof.ViewerEmpireIndex!=a.EmpireIndex ||
            proof.GameId!=a.GameId || proof.LoadId!=a.LoadId || !IdentifiedObservation(before) ||
            !SiteObservation(before,first) || !SiteObservation(after,last) ||
            first.MainTerritoryIndex!=last.MainTerritoryIndex ||
            first.ActiveStatuses is not {Count:0} ||
            last.ActiveStatuses is not [{DefinitionName:"Status_City_RepeatableScience",
                CategoryName:"StatusCategory_City_RepeatableScience",State:"Running",InitialDuration:>0 and <int.MaxValue} status] ||
            status.TurnWhenApplied!=b.Turn || status.InitialDuration!=status.RemainingTurns ||
            !BoundRepeatableHead(cmd,ticket,before,after,first,last,item) ||
            !EditableQueueToolHandler.ConstructionLocations(before,after,proof.SettlementGuid) ||
            last.ConstructionQueue is not [{ConstructionId:>0} next,..] ||
            next.ConstructionId==proof.ConstructionId)return "";

        if(!ValidBuyoutWallet(before.Economy) || !ValidBuyoutWallet(after.Economy) ||
            !BuyoutPaymentGuard.Settled(before.Economy.MoneyStockExact,after.Economy.MoneyStockExact,proof.MoneyPaidExact) ||
            before.Economy.InfluenceStockExact!=after.Economy.InfluenceStockExact)return "";

        static decimal? Read(SettlementCompleteState city)
        {
            var live=city.LiveMeasures;
            if(live?.ExactYields?.Science is not decimal value || value<0 || value>=int.MaxValue/1000m ||
                decimal.Truncate(value*1000m)!=value*1000m || live.ScienceNetAfterAffinityBonusesExact!=value ||
                city.Yields?.Science!=(float)value || live.ScienceNetAfterAffinityBonuses!=(float)value)return null;
            return value;
        }
        if(Read(first) is not decimal oldRate || Read(last) is not decimal newRate || newRate<=oldRate)return "";
        string frames=FormattableString.Invariant($"\nCity {first.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame}");
        string paid=FormattableString.Invariant($"Bought [0] {item} (constructionId={proof.ConstructionId})");
        string current=FormattableString.Invariant($"Current [0] constructionId={next.ConstructionId}");
        string delta=FormattableString.Invariant($"City science/t {oldRate:G29} -> {newRate:G29}");
        string timer=FormattableString.Invariant($"{status.DefinitionName} running at F{b.SandboxFrame} ({status.RemainingTurns}/{status.InitialDuration} turns left, applied T{status.TurnWhenApplied}).");
        string detail=$"{frames} | {paid} | {current} | {delta} | {timer} Rates alone do not confirm research progress.";
        return detail.Length<=360?detail:"";
    }
}
