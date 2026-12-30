using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The event quote and the city's target can differ at a bound. Report
    // the status line and both observations, never an inferred current loss.
    internal static string OsmosisCivicEvidence(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(command.Parameters?.GetValueOrDefault("decision")=="purchase")
            return OsmosisCivicPurchase(command,ticket,before,after);
        var a=before.Meta;var b=after.Meta;
        if(command.ActionType!="resolve_osmosis_event" || command.Parameters?.Count!=2 ||
            command.Parameters.GetValueOrDefault("decision")!="discard" ||
            !BoundNativeChange(command,ticket,"OrderDiscardCulturalOsmosisEvent",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            a.BridgeVersion!=b.BridgeVersion || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            a.SeatObservationSequence is not >0 || b.SeatObservationSequence is not >0 ||
            a.SeatObservationSequence>=b.SeatObservationSequence || a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc ||
            !a.IsAlive || !b.IsAlive || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
            a.WorldWidth<=0 || a.WorldHeight<=0 || a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
            before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
            before.CultureAndCivics?.OsmosisListComplete!=true || after.CultureAndCivics?.OsmosisListComplete!=true ||
            !PlayerEventIdentity.Scoped(before) || !PlayerEventIdentity.Scoped(after) ||
            !EventCleared(command,ticket,before,after))return "";
        string? id=command.Parameters.GetValueOrDefault("playerEventId");
        var items=before.CultureAndCivics.ActiveOsmosisEvents;var rest=after.CultureAndCivics.ActiveOsmosisEvents;
        static bool Key(string? s)=>s is {Length:>0 and <=140} && s.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
        if(items.Count!=rest.Count+1 || !items.Where(q=>q.PlayerEventId!=id).Select(q=>q.PlayerEventId)
                .Order(StringComparer.Ordinal).SequenceEqual(rest.Select(q=>q.PlayerEventId).Order(StringComparer.Ordinal)) ||
            items.SingleOrDefault(q=>q.PlayerEventId==id) is not {OsmosisType:"CivicsShakedown",IsChoice:true,
                DiscardOrderValid:true,DiscardFailureFlags:"None",TerritoryIndex:>=0,SettlementGuid:>0,
                EffectsDefinition:"OsmosisEffectsCivicsShakedown",CivicsPublicOrderPenaltyExact:<0} offer ||
            offer.Receiver!=a.EmpireIndex || !Key(offer.ItemName) || !Key(offer.CivicChoiceName) ||
            offer.CivicsPublicOrderPenaltyExact is not decimal quoted || quoted< -100 ||
            offer.CivicsPublicOrderPenalty!=(float)quoted ||
            !ScienceQuoteValue(offer.DiscardScienceBoost,offer.DiscardScienceBoostExact,out var grant) || grant!=0 ||
            !ScienceQuoteValue(offer.DiscardInfluenceCost,offer.DiscardInfluenceCostExact,out var charge) ||
            before.Economy?.FixedPointScale is not >0 || before.Economy.FixedPointScale!=after.Economy?.FixedPointScale)return "";
        string? Active(EmpireCompleteHumanView v){
            if(v.CultureAndCivics.Civics?.Where(x=>x?.DefinitionName==offer.ItemName).Take(2).ToArray() is not
                [{Status:"Enacted",Choices:{Count:>0} entries} law] || !Key(law.ActiveChoiceName) ||
                law.ActiveChoiceName==offer.CivicChoiceName || entries.Any(x=>x==null || !Key(x.Name) || x.ChoiceIndex<0) ||
                entries.Select(x=>x.ChoiceIndex).Distinct().Count()!=entries.Count ||
                entries.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=entries.Count ||
                entries.Count(x=>x.Name==law.ActiveChoiceName)!=1 || entries.Count(x=>x.Name==offer.CivicChoiceName)!=1)return null;
            return law.ActiveChoiceName;
        }
        SettlementCompleteState? Site(EmpireCompleteHumanView v){
            if(v.Settlements?.Where(s=>s?.SettlementGuid==offer.SettlementGuid).Take(2).ToArray() is not
                [{Status:"City",TileIndex:>=0,StabilityBreakdown:not null} town] ||
                town.MainTerritoryIndex!=offer.TerritoryIndex || town.Column!=town.TileIndex%a.WorldWidth ||
                town.Row!=town.TileIndex/a.WorldWidth || town.Row>=a.WorldHeight || town.StabilityBreakdown.Any(x=>x==null) ||
                town.LiveMeasures?.ExactYields is not {} y || y.StabilityCurrent is not (>=0 and <=100) ||
                y.StabilityTarget is not (>=0 and <=100) || town.StabilityCurrent!=(float)y.StabilityCurrent.Value ||
                town.StabilityTarget!=(float)y.StabilityTarget.Value)return null;
            return town;
        }
        const string effect="Effect_Status_City_Defiant";
        if(Active(before) is not {} retained || Active(after)!=retained || Site(before) is not {} old ||
            Site(after) is not {} current || old.TileIndex!=current.TileIndex ||
            old.StabilityBreakdown.Any(x=>x.DescriptorName==effect) ||
            current.StabilityBreakdown.Where(x=>x.DescriptorName==effect).Take(2).ToArray()
                is not [{SourceType:"Settlement",Operation:"Sub"} row] ||
            row.GainExact!=quoted || row.Gain!=(float)quoted || row.GainRaw!=quoted*before.Economy.FixedPointScale ||
            BalanceReading.Influence(before.Economy) is not decimal stock ||
            stock-BalanceReading.Influence(after.Economy)!=charge)return "";
        string N(decimal? value)=>value!.Value.ToString("G29",CultureInfo.InvariantCulture);
        return $" Kept {retained}. City {offer.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame} | "+
            $"New Defiant stability modifier {N(quoted)} | Current {N(CityReadings.Stability(old))} -> {N(CityReadings.Stability(current))}"+
            $" | Target {N(CityReadings.Target(old))} -> {N(CityReadings.Target(current))}.";
    }
}