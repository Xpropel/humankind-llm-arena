using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A response to an existing civic offer, not a purchase of technology.
    // Keep the original receipt when any of these optional readings is missing.
    internal static string OsmosisCivicPurchase(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(command?.ActionType!="resolve_osmosis_event" || command.Parameters?.Count!=2 ||
            command.Parameters.GetValueOrDefault("decision")!="purchase" || ticket==null ||
            before?.Meta is not {} a || after?.Meta is not {} b || before.UnavailableSections is not {Count:0} ||
            after.UnavailableSections is not {Count:0} || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            !BoundNativeChange(command,ticket,"OrderPurchaseCulturalOsmosisEvent",before,after) || !ConsistentNativeResult(ticket) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || a.Turn<=0 || !a.IsAlive || !b.IsAlive ||
            a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || a.EmpireIndex>=a.NumberOfMajorEmpires ||
            a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
            a.WorldWidth<=0 || a.WorldHeight<=0 || (long)a.WorldWidth*a.WorldHeight>int.MaxValue ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            a.SeatObservationSequence>=b.SeatObservationSequence || a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            before.CultureAndCivics?.OsmosisListComplete!=true || after.CultureAndCivics?.OsmosisListComplete!=true ||
            !PlayerEventIdentity.Scoped(before) || !PlayerEventIdentity.Scoped(after) || !EventCleared(command,ticket,before,after))return "";
        var id=command.Parameters.GetValueOrDefault("playerEventId");
        var cards=before.CultureAndCivics.ActiveOsmosisEvents;var remaining=after.CultureAndCivics.ActiveOsmosisEvents;
        if(cards.Count!=remaining.Count+1 || !cards.Where(x=>x.PlayerEventId!=id).Select(x=>x.PlayerEventId).Order(StringComparer.Ordinal)
                .SequenceEqual(remaining.Select(x=>x.PlayerEventId).Order(StringComparer.Ordinal)) ||
            cards.SingleOrDefault(x=>x.PlayerEventId==id) is not {OsmosisType:"CivicsShakedown",IsChoice:true,
                PurchaseOrderValid:true,AcceptFailureFlags:"Undefined" or "None",EffectsDefinition:"OsmosisEffectsCivicsShakedown",
                SettlementGuid:>0,TerritoryIndex:>=0} q || q.Receiver!=a.EmpireIndex ||
            !ScienceQuoteValue(q.AcceptMoneyCost,q.AcceptMoneyCostExact,out var price) || price!=0 ||
            !Key(q.ItemName) || !q.ItemName.StartsWith("Civics_",StringComparison.Ordinal) || !Choice(q.CivicChoiceName,q.ItemName) ||
            cards.Count(x=>SameProposal(x,q))!=1 || remaining.Any(x=>SameProposal(x,q)))return "";
        static bool Key(string? s)=>s is {Length:>0 and <=100} && char.IsAsciiLetter(s[0]) &&
            s.All(k=>char.IsAsciiLetterOrDigit(k) || k=='_');
        static bool Choice(string? key,string civic)=>Key(key) && key!.StartsWith(civic+"_Choice",StringComparison.Ordinal) &&
            key.Length>civic.Length+7 && key[(civic.Length+7)..].All(char.IsAsciiDigit);
        static bool SameProposal(CulturalOsmosisDto x,CulturalOsmosisDto q)=>x.SettlementGuid==q.SettlementGuid &&
            string.Equals(x.ItemName,q.ItemName,StringComparison.OrdinalIgnoreCase);
        CivicStateDto? Law(EmpireCompleteHumanView view){
            if(view.CultureAndCivics.Civics?.Where(x=>string.Equals(x?.DefinitionName,q.ItemName,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [{Status:"Enacted",Choices:{Count:>=2} choices} law] || law.DefinitionName!=q.ItemName ||
                !Choice(law.ActiveChoiceName,q.ItemName) || choices.Any(x=>x==null || x.ChoiceIndex<0 || !Choice(x.Name,q.ItemName)) ||
                choices.Select(x=>x.ChoiceIndex).Distinct().Count()!=choices.Count ||
                choices.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=choices.Count ||
                !choices.Any(x=>x.Name==q.CivicChoiceName) || !choices.Any(x=>x.Name==law.ActiveChoiceName))return null;
            return law;
        }
        SettlementCompleteState? City(EmpireCompleteHumanView view){
            if(view.Settlements?.Where(x=>x?.SettlementGuid==q.SettlementGuid).Take(2).ToArray() is not
                [{Status:"City",TileIndex:>=0} town] || town.MainTerritoryIndex!=q.TerritoryIndex ||
                town.Column!=town.TileIndex%a.WorldWidth || town.Row!=town.TileIndex/a.WorldWidth || town.Row>=a.WorldHeight ||
                town.LiveMeasures?.ExactYields is not {} y || y.StabilityCurrent is not (>=0 and <=100) ||
                y.StabilityTarget is not (>=0 and <=100) || town.StabilityCurrent!=(float)y.StabilityCurrent.Value ||
                town.StabilityTarget!=(float)y.StabilityTarget.Value)return null;
            return town;
        }
        static bool Balance(EmpireCompleteHumanView v)=>v.Economy is {FixedPointScale:>0,MoneyStockExact:>=0,InfluenceStockExact:>=0} e &&
            BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale) &&
            BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale);
        if(!Balance(before) || !Balance(after) || before.Economy.FixedPointScale!=after.Economy.FixedPointScale ||
            before.Economy.MoneyStockExact!=after.Economy.MoneyStockExact || before.Economy.InfluenceStockExact!=after.Economy.InfluenceStockExact ||
            Law(before) is not {} old || Law(after) is not {} latest || old.ActiveChoiceName==q.CivicChoiceName ||
            latest.ActiveChoiceName!=q.CivicChoiceName || old.Choices.Count!=latest.Choices.Count ||
            old.Choices.Any(x=>!latest.Choices.Any(y=>x.Name==y.Name && x.ChoiceIndex==y.ChoiceIndex)) ||
            City(before) is not {} first || City(after) is not {} last || first.TileIndex!=last.TileIndex)return "";
        static string N(decimal? n)=>n!.Value.ToString("G29",CultureInfo.InvariantCulture);
        return FormattableString.Invariant($" Active civic choice F{a.SandboxFrame} -> F{b.SandboxFrame} | {old.ActiveChoiceName} -> {latest.ActiveChoiceName}. Purchase quote {N(price)} Money. City {q.SettlementGuid} stability | Current {N(CityReadings.Stability(first))} -> {N(CityReadings.Stability(last))} | Target {N(CityReadings.Target(first))} -> {N(CityReadings.Target(last))}.");
    }
}
