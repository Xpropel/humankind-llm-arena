using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only for an unverified single CreateDemand after ClaimOrderScope
    // and the unique bilateral grievance checks. The bridge maps TurnWhenObserved
    // to GrievanceDto.TurnCreated. A changed clock leaves identity unproven.
    private static bool VisibleClaimAtNewObservation(GameActionCommandDto cmd,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        GrievanceDto prior, GrievanceDto current,
        MajorDiplomaticRelationDto oldPeer, MajorDiplomaticRelationDto newPeer)
    {
        var a = before.Meta;
        var b = after.Meta;
        int other = prior.OffenderEmpireIndex;
        if (a.BridgeVersion != "0.6.20" || !a.IsAlive || !b.IsAlive || a.EmpireGuid == 0 ||
            a.EmpireGuid != b.EmpireGuid || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
            a.WorldWidth <= 0 || a.WorldHeight <= 0 || a.NumberOfMajorEmpires != b.NumberOfMajorEmpires ||
            a.NumberOfMajorEmpires <= Math.Max(a.EmpireIndex, other) ||
            a.CapturedAtUtc == default || a.CapturedAtUtc.Offset != TimeSpan.Zero ||
            b.CapturedAtUtc.Offset != TimeSpan.Zero || b.CapturedAtUtc <= a.CapturedAtUtc ||
            cmd.Parameters.Keys.Any(k => k is not ("action" or "otherEmpireIndex" or "grievanceIndex")) ||
            cmd.Parameters.GetValueOrDefault("grievanceIndex") != prior.Index.ToString(CultureInfo.InvariantCulture))
            return false;

        bool Known(TurnMetaAndVictoryState meta, MajorDiplomaticRelationDto relation) =>
            relation.IsFullyKnown == true && !DiplomaticViewerRules.PartialContact(relation) &&
            meta.KnownFameStandings?.Where(s => s?.EmpireIndex == other).Take(2).ToArray() is [{ IsAlive: true }];
        if (!Known(a, oldPeer) || !Known(b, newPeer) ||
            prior.TurnCreated >= a.Turn || current.TurnCreated != b.Turn ||
            prior.MaxDuration is not int duration || duration <= 0 || (long)a.Turn - prior.TurnCreated >= duration ||
            !ClaimSelected(prior, current, oldPeer) ||
            !oldPeer.GrievanceOpportunities.Any(x => x.Action == "CreateDemand" && x.GrievanceIndex == prior.Index &&
                x.FailureFlags == "None" && x.MaxDuration == duration) ||
            newPeer.GrievanceOpportunities == null ||
            newPeer.GrievanceOpportunities.Any(x => x == null || x.GrievanceIndex == current.Index))
            return false;

        // Only the link and observation turn may differ. Never infer a hidden
        // entity, a settlement, or a transfer of money from the displayed price.
        if (prior is not { Status: "Active", IsCurrentlyValid: true, TargetGainType: "Money",
                TargetEntityGuid: null, TargetTerritoryIndex: -1, TargetGainParamName: "", RemainingTurns: null } ||
            prior.MoneyValueExact is not decimal amount || amount <= 0 ||
            DemandBundle.Unit(prior.MoneyValue, amount) != amount || prior.MoneyValue != (float)amount ||
            current.Status != prior.Status || current.IsCurrentlyValid != prior.IsCurrentlyValid ||
            current.GrievanceType != prior.GrievanceType || current.TargetGainType != prior.TargetGainType ||
            current.TargetEntityGuid != prior.TargetEntityGuid || current.TargetTerritoryIndex != prior.TargetTerritoryIndex ||
            current.TargetGainParamName != prior.TargetGainParamName || current.MoneyValueExact != amount ||
            current.MoneyValue != prior.MoneyValue || current.RemainingTurns != prior.RemainingTurns ||
            current.ObsoleteGainExact != prior.ObsoleteGainExact ||
            current.OriginalOffenderEmpireIndex != prior.OriginalOffenderEmpireIndex ||
            current.OriginalVictimEmpireIndex != prior.OriginalVictimEmpireIndex ||
            current.TileIndex != prior.TileIndex || current.Column != prior.Column || current.Row != prior.Row)
            return false;
        if (prior.TileIndex is int tile
                ? tile < 0 || tile >= (long)a.WorldWidth * a.WorldHeight ||
                  prior.Column != tile % a.WorldWidth || prior.Row != tile / a.WorldWidth
                : prior.Column.HasValue || prior.Row.HasValue)
            return false;

        if (CreatedTerm(before, after, current) is not { Status: "Valid", GrievanceCount: 1,
                IncomingReference: null, ConversionGain: null, ConversionGainExact: null } added ||
            before.Diplomacy.Grievances.Any(g => g.LinkedDemandIndex == added.Index) ||
            after.Diplomacy.Grievances.Count(g => g.LinkedDemandIndex == added.Index) != 1)
            return false;

        // Different initiators can use the same numeric selector. Compare the
        // complete old terms without relying on presentation order or prices alone.
        var old = before.Diplomacy.Demands;
        var now = after.Diplomacy.Demands;
        if (now.Count - old.Count != 1) return false;
        var kept = new Dictionary<(int Owner, int Index), DemandDto>();
        foreach (var row in old)
            if (!DemandIdentity.Valid(a, row) || !kept.TryAdd((row.InitiatorEmpireIndex, row.Index), row))
                return false;
        foreach (var row in now)
        {
            if (!DemandIdentity.Valid(b, row)) return false;
            if (row.InitiatorEmpireIndex == added.InitiatorEmpireIndex && row.Index == added.Index) continue;
            if (!kept.Remove((row.InitiatorEmpireIndex, row.Index), out var original) ||
                row.TargetEmpireIndex != original.TargetEmpireIndex || row.IncomingReference != original.IncomingReference ||
                row.TurnCreated != original.TurnCreated || row.Status != original.Status ||
                row.GrievanceCount != original.GrievanceCount || row.GrievanceType != original.GrievanceType ||
                row.TargetGainType != original.TargetGainType || row.TargetGainParamName != original.TargetGainParamName ||
                row.TargetTerritoryIndex != original.TargetTerritoryIndex ||
                row.MoneyValue != original.MoneyValue || row.MoneyValueExact != original.MoneyValueExact ||
                row.ConversionGain != original.ConversionGain || row.ConversionGainExact != original.ConversionGainExact ||
                row.WarScoreCost != original.WarScoreCost || row.WarScoreCostExact != original.WarScoreCostExact)
                return false;
        }
        return kept.Count == 0;
    }
}
