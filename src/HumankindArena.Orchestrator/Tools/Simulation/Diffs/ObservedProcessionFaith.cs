using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Show only the paired city readings. No formula, causation or later field refresh is implied.
    private static string ProcessionFaith(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,SettlementCompleteState was,
        SettlementCompleteState now,ActiveStatusDto applied)
    {
        const string effect="Status_Settlement_Procession";
        if(cmd.ActionType!="settlement_procession" || cmd.Parameters is not {Count:1} p ||
           p.GetValueOrDefault("settlementGuid")!=was.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
           !BoundNativeChange(cmd,ticket,"OrderSettlementStartProcession",before,after) || !ConsistentNativeResult(ticket) ||
           before.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SeatObservationSequence:>0,Turn:>0,
               BridgeVersion:"0.6.20"} a || after.Meta is not {IsAlive:true,WorldSeed:null} b ||
           !IdentifiedObservation(before) || a.EmpireGuid!=b.EmpireGuid || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
           a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || a.WorldWidth<1 || a.WorldHeight<1 ||
           (long)a.WorldWidth*a.WorldHeight>int.MaxValue ||
           before.Economy?.FixedPointScale is not int scale || scale<=0 || after.Economy?.FixedPointScale!=scale ||
           was.SettlementGuid==0 || now.SettlementGuid!=was.SettlementGuid || was.TileIndex!=now.TileIndex ||
           was.MainTerritoryIndex!=now.MainTerritoryIndex || was.ProcessionAction is not {ActionName:"Procession",
               StatusDefinitionName:effect,IsAvailable:true,FailureFlags:"None",EffectIsPermanent:false,EffectDurationTurns:>0} offer ||
           offer.RemainingCooldown is not (null or 0) || now.ProcessionAction is not {ActionName:"Procession",StatusDefinitionName:effect,
               IsAvailable:false,FailureFlags:"ActionNotReady",EffectIsPermanent:false,RemainingCooldown:>0} spent ||
           spent.RemainingCooldown!=spent.CooldownDuration || spent.EffectDurationTurns!=offer.EffectDurationTurns ||
           applied.State!="Running" || applied.TurnWhenApplied!=b.Turn || applied.InitialDuration!=offer.EffectDurationTurns ||
           applied.RemainingTurns!=applied.InitialDuration || was.ActiveStatuses==null || now.ActiveStatuses==null ||
           was.ActiveStatuses.Any(s=>s==null || s.DefinitionName==effect) || now.ActiveStatuses.Any(s=>s==null) ||
           now.ActiveStatuses.Where(s=>s.DefinitionName==effect).Take(2).ToArray() is not [var status] || status!=applied)return "";

        bool Rate(decimal n,float? shown)=>n>=0 && n<int.MaxValue && (float)n==shown &&
            n*scale<int.MaxValue && decimal.Truncate(n*scale)==n*scale;
        (decimal Total,decimal Rows,decimal Field)? Read(EmpireCompleteHumanView v,SettlementCompleteState s)
        {
            if(s.Status!="City" || v.Settlements.Any(t=>t==null) ||
               v.Settlements.Where(t=>t.SettlementGuid==s.SettlementGuid || t.MainTerritoryIndex==s.MainTerritoryIndex ||
                   t.Column==s.Column && t.Row==s.Row || t.AttachedTerritoryIndices?.Contains(s.MainTerritoryIndex)==true).Take(2).ToArray() is not [var unique] || unique!=s ||
               v.Map?.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null ||
                   h.Column==s.Column && h.Row==s.Row && h.TileIndex!=s.TileIndex) || !SiteObservation(v,s) ||
               v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==s.MainTerritoryIndex).Take(2).ToArray() is not [var land] ||
               land.OwnerEmpireIndex!=a.EmpireIndex || land.SettlementGuid!=s.SettlementGuid ||
               land.IsOwnedByCity==false || land.Claimed==false ||
               land.SettlementCenterTileIndex!=s.TileIndex || land.SettlementStatus!="City" ||
               s.LiveMeasures?.ExactYields?.Faith is not decimal field || !Rate(field,s.Yields?.Faith) ||
               s.LiveMeasures.SumOfFaithInSettlementExact is not decimal total || !Rate(total,s.LiveMeasures.SumOfFaithInSettlement) ||
               EnginePanelInspector.ListedDistrictFaith(s) is not decimal rows ||
               s.Districts.Any(d=>d.Column>=a.WorldWidth || d.Row>=a.WorldHeight || d.TileIndex!=(long)d.Row*a.WorldWidth+d.Column ||
                   CityReadings.Value(null,d.Yields?.Faith) is not decimal val || !Rate(val,d.Yields?.Faith)))return null;
            return (total,rows,field);
        }
        if(Read(before,was) is not {} x || Read(after,now) is not {} y || x==y ||
           !was.Districts.Select(d=>(d.DistrictGuid,d.TileIndex)).Order().SequenceEqual(
             now.Districts.Select(d=>(d.DistrictGuid,d.TileIndex)).Order()))return "";
        // TimedCityEvidence labels a change of FaithNetFromDistricts as "Faith".
        // Only qualify that field when the same listed rows and total agree at both observations.
        if(x.Field!=x.Rows && y.Field==y.Rows && x.Rows==y.Rows && x.Total==x.Rows && y.Total==y.Rows &&
           a.CapturedAtUtc.Offset==TimeSpan.Zero && b.CapturedAtUtc.Offset==TimeSpan.Zero &&
           a.EmpireIndex<a.NumberOfMajorEmpires && a.NumberOfMajorEmpires==b.NumberOfMajorEmpires &&
           EnginePanelInspector.FaithFieldChangedWithStableRows(before,after,was.SettlementGuid))
            return FormattableString.Invariant($" Faith above is the city's district field. At F{a.SandboxFrame} and F{b.SandboxFrame}, the city total and the sum of {now.Districts.Count} shown district rows were both {y.Total:G29}/t. Cause unconfirmed.");
        if(y.Field==y.Rows)
            return x.Total==x.Rows && x.Rows==x.Field && y.Total==y.Rows &&
                decimal.Round(x.Total,3)==x.Total && decimal.Round(y.Total,3)==y.Total
                ? FormattableString.Invariant($" F{a.SandboxFrame} -> F{b.SandboxFrame} | Faith/t matches the city total, city district field and sum of {now.Districts.Count} shown district rows at both frames.")
                : "";
        return FormattableString.Invariant($" Own cityId={was.SettlementGuid} F{a.SandboxFrame} -> F{b.SandboxFrame} | Faith/t, city total {x.Total:G29} -> {y.Total:G29}, {now.Districts.Count} shown district rows {x.Rows:G29} -> {y.Rows:G29}, city district field {x.Field:G29} -> {y.Field:G29}.")+
            $" The field and rows differ. Recheck view_panel(tab=\"cities\",targetId=\"{now.SettlementGuid}:overview\").";
    }
}
