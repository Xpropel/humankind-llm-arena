using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // SiteFailure uses the original selection and the native failure. Pair a
    // price with the wallet published at the actual validation frame only.
    internal static string CampRejectionDetail(GameActionCommandDto cmd,GameActionResultDto reply,
        EmpireCompleteHumanView before,EmpireCompleteHumanView? after,bool refreshFailed)
    {
        if(refreshFailed || cmd==null || reply==null || cmd.Parameters==null || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before?.Meta is not {SeatObservationSequence:>0,IsAlive:true,SandboxFrame:>=0} a ||
            after?.Meta is not {SeatObservationSequence:>0,IsAlive:true} b ||
            string.IsNullOrWhiteSpace(a.LoadId) || string.IsNullOrWhiteSpace(a.GameId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || a.BridgeVersion!=b.BridgeVersion ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.EmpireIndex>=a.NumberOfMajorEmpires || a.Turn<1 ||
            a.SeatObservationSequence>=b.SeatObservationSequence || b.SandboxFrame<a.SandboxFrame ||
            b.SandboxFrame!=reply.ValidationFrame || before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            before.Map?.HexTilesIncluded!=true || after.Map?.HexTilesIncluded!=true ||
            reply.OrderResponse!="Invalid" || reply.PostOrderResponse!="Invalid" || reply.PostOrderResponseValue!=2 ||
            reply.OutcomeKind!=OrderOutcomeKind.Failed || !string.IsNullOrEmpty(reply.FailureCode) ||
            reply.ValidationReadings is not [var reading] || reading==null || reply.EngineFailureFlags is not [var reason] ||
            !string.Equals(cmd.Parameters.GetValueOrDefault("convertIntoCity"),"false",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            SiteFailure(cmd,reply,before).Length==0 || !SettlementSiteScope.Visible(after,tile) ||
            !reading.Masks.SelectMany(m=>m.Names).SequenceEqual([reason]) ||
            FieldIdentity.Visible(before,tile) is not {} first || FieldIdentity.Visible(after,tile) is not {} last ||
            first.TerritoryIndex<0 || first.TerritoryIndex!=last.TerritoryIndex || first.Column!=last.Column || first.Row!=last.Row ||
            first.Column!=tile%a.WorldWidth || first.Row!=tile/a.WorldWidth || first.Row>=a.WorldHeight ||
            FieldIdentity.Army(before,id) is not {} old || FieldIdentity.Army(after,id) is not {} army ||
            army.TileIndex!=old.TileIndex || army.Column!=old.Column || army.Row!=old.Row ||
            !SettlementSiteScope.Visible(after,army.TileIndex) || !SettlementSiteScope.Visible(before,army.TileIndex))return "";
        // A rejected direct placement can produce two seat observations on one
        // frame. Only report the rechecked price and the matching wallet here.
        bool sameFrame=a.SandboxFrame==b.SandboxFrame;
        if(sameFrame && (cmd.ActionType!="found_outpost" || reply.OrderType!="OrderArmySettle" ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            b.SeatObservationSequence-a.SeatObservationSequence!=1 ||
            a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight || a.EmpireIndex<0 ||
            army.TileIndex!=tile || army.Column!=first.Column || army.Row!=first.Row ||
            old.OwnerEmpireIndex!=a.EmpireIndex || army.OwnerEmpireIndex!=b.EmpireIndex ||
            old.TerritoryIndex!=first.TerritoryIndex || army.TerritoryIndex!=last.TerritoryIndex))return "";
        if(reason=="TrespassingStatus" && cmd.ActionType=="goto_and_settle" && tile!=army.TileIndex &&
            FieldIdentity.Visible(before,army.TileIndex) is {} from && FieldIdentity.Visible(after,army.TileIndex) is {} current &&
            from.TerritoryIndex>=0 && from.TerritoryIndex==current.TerritoryIndex && from.TerritoryIndex!=first.TerritoryIndex &&
            current.Row==army.Row && current.Column==army.Column)
            return $" At F{b.SandboxFrame} army {id} remained at ({army.Column},{army.Row}) in territory {current.TerritoryIndex}. "+
                $"The selected site ({last.Column},{last.Row}) is in territory {last.TerritoryIndex}. "+
                "Check the army's current access status separately from the destination.";
        if(reading.CampPrice is not {} price || !SettlementSiteScope.SameCampPrice(price,b.GameId,b.LoadId,b.EmpireIndex,
            b.Turn,b.SandboxFrame,id,tile,reading.Masks) || before.Economy is not {} left || after.Economy is not {} right ||
            left.FixedPointScale is not >0 || left.FixedPointScale!=right.FixedPointScale)return "";
        bool influence=reason=="NotEnoughInfluence";
        if(!influence && reason!="NotEnoughMoney")return "";
        decimal? Stock(EmpireCompleteHumanView snapshot){
            var e=snapshot.Economy;
            int? raw=influence?e.InfluenceStockRaw:e.MoneyStockRaw;
            float? displayed=influence?e.InfluenceStock:e.MoneyStock;
            decimal? value=influence?e.InfluenceStockExact:e.MoneyStockExact;
            return value.HasValue && displayed.HasValue && raw.HasValue &&
                BalanceReading.Consistent(displayed,value,raw,e.FixedPointScale) ? value:null;
        }
        if((influence?price.InstantInfluenceCostExact:price.InstantMoneyCostExact) is not decimal cost ||
            cost<=0 || cost>int.MaxValue || Stock(before) is not decimal initial || Stock(after) is not decimal stock || stock>=cost)return "";
        string currency=influence?"Influence":"Money";
        if(sameFrame)
        {
            if(initial!=stock)return "";
            return FormattableString.Invariant($" Same-frame check F{b.SandboxFrame}. {currency} balance {stock:G29}, shortfall {cost-stock:G29}.")+
                " Recheck the site and price before retrying.";
        }
        string change=initial==stock?"unchanged":$"observed {initial.ToString("G29",CultureInfo.InvariantCulture)} -> {stock.ToString("G29",CultureInfo.InvariantCulture)}";
        return FormattableString.Invariant($" At F{b.SandboxFrame} site ({last.Column},{last.Row}) required {cost:G29} {currency}, balance {stock:G29}, shortfall {cost-stock:G29} ({change} since F{a.SandboxFrame}).")+
            " Recheck price and eligibility before retrying.";
    }
}
