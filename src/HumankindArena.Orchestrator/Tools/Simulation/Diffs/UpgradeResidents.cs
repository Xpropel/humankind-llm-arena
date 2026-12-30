using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A newly converted city can publish its district rows before the
    // city field changes. Preserve each observation and its own scope.
    private static string ObservedUpgradeFaith(SettlementCompleteState town,int frame,int width,int height,int scale)
        => FormatUpgradeFaith(town,frame,width,height,scale,false);

    private static string FormatUpgradeFaith(SettlementCompleteState town,int frame,int width,int height,int scale,bool splitOnly)
    {
        if(town.LiveMeasures?.ExactYields?.Faith is not decimal field || !Mirrors(field,town.Yields?.Faith))return "";
        bool Mirrors(decimal amount,float? screen)=>amount>=0 && amount<int.MaxValue &&
            (float)amount==screen && amount*scale<int.MaxValue && decimal.Truncate(amount*scale)==amount*scale;
        string label=splitOnly ? "" : FormattableString.Invariant($" This city's net faith from districts at F{frame} is {field:G29}.");
        if(width<1 || height<1 || EnginePanelInspector.ListedDistrictFaith(town) is not decimal sum || sum==field ||
            town.Districts.Any(d=>d.Column>=width || d.Row>=height || d.TileIndex!=(long)d.Row*width+d.Column ||
                CityReadings.Value(null,d.Yields?.Faith) is not decimal v || !Mirrors(v,d.Yields?.Faith)))return label;
        string separate=town.LiveMeasures.SumOfFaithInSettlementExact is decimal total &&
            Mirrors(total,town.LiveMeasures.SumOfFaithInSettlement)
            ? FormattableString.Invariant($" The separate city total is {total:G29}."):"";
        return FormattableString.Invariant($" At F{frame} the city's district faith field is {field:G29}. The {town.Districts.Count} shown district rows sum to {sum:G29}.")+
            separate+" The field and rows differ. Refresh the city before using this rate.";
    }

    // The prior camp was outside the cities-only sum. Reconcile both totals
    // against the complete city rows without adding the army-population field.
    internal static string UpgradeResidents(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState camp,SettlementCompleteState city)
    {
        if(before?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} x ||
           after?.Meta is not {IsAlive:true,WorldSeed:null} y || !PlayerViewBoundary.SameFrameScope(before,after) ||
           !IdentifiedObservation(before) || x.BridgeVersion!=y.BridgeVersion || x.EmpireGuid==0 ||
           x.EmpireGuid!=y.EmpireGuid || x.NumberOfMajorEmpires<=x.EmpireIndex || x.NumberOfMajorEmpires!=y.NumberOfMajorEmpires ||
           x.ObservationSequence is not >0 || !(y.ObservationSequence>x.ObservationSequence) ||
           (long)x.WorldWidth*x.WorldHeight>int.MaxValue ||
           x.SandboxFrame>=y.SandboxFrame || x.CapturedAtUtc==default || x.CapturedAtUtc>=y.CapturedAtUtc ||
           !(y.SeatObservationSequence>x.SeatObservationSequence) || x.WorldWidth!=y.WorldWidth || x.WorldHeight!=y.WorldHeight ||
           x.WorldWrap!=y.WorldWrap || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
           before.UnavailableSections is not {Count:0} || after.UnavailableSections is not {Count:0} ||
           before.Settlements is not {Count:>0} || after.Settlements is not {Count:>0} ||
           before.Economy?.FixedPointScale is not int scale || scale<=0 || after.Economy?.FixedPointScale!=scale ||
           camp is not {Status:"Camp",SettlementGuid:>0} ||
           city?.Status!="City" || city.SettlementGuid!=camp.SettlementGuid || city.MainTerritoryIndex!=camp.MainTerritoryIndex ||
           camp.TileIndex!=city.TileIndex || !SiteObservation(before,camp) || !SiteObservation(after,city))return "";

        // A local discrepancy can be checked even while other cities or the empire
        // population ledger are catching up. Never use a later frame to fill either side.
        bool Owned(EmpireCompleteHumanView v,SettlementCompleteState s)
        {
            if(v.Settlements.Where(c=>c?.SettlementGuid==s.SettlementGuid).Take(2).ToArray() is not [var own] ||
               !ReferenceEquals(s,own) || s.MainTerritoryIndex>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight ||
               s.AttachedTerritoryIndices?.Count(i=>i==s.MainTerritoryIndex)!=1 ||
               v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==s.MainTerritoryIndex).Take(2).ToArray() is not [var region])
                return false;
            return region.OwnerEmpireIndex==v.Meta.EmpireIndex && region.SettlementGuid==s.SettlementGuid &&
                region.SettlementCenterTileIndex==s.TileIndex && region.SettlementStatus==s.Status;
        }
        if(!Owned(before,camp) || !Owned(after,city))return "";
        string LocalSplit()=>FormatUpgradeFaith(city,y.SandboxFrame,y.WorldWidth,y.WorldHeight,scale,true);

        // ExactYields comes from FixedPoint.Raw / FixedPoint.One.Raw. Reject a non-integral raw value or sentinel.
        bool Reading(decimal n,float? shown)=>n>=0 && n<int.MaxValue && shown==(float)n &&
            n*scale<int.MaxValue && decimal.Truncate(n*scale)==n*scale;
        int? Population(SettlementCompleteState s)=>s.LiveMeasures?.ExactYields?.Population is decimal n &&
            decimal.Truncate(n)==n && Reading(n,s.Population) ? (int)n:null;

        Dictionary<ulong,(int Tile,int Territory,int Residents)>? Other(EmpireCompleteHumanView v,SettlementCompleteState selected,out long sum)
        {
            sum=0;
            var m=v.Meta;
            if(v.Economy.CityCounts is not {} counts || counts.ViewerEmpireIndex!=m.EmpireIndex ||
               counts.Turn!=m.Turn || counts.SandboxFrame!=m.SandboxFrame || counts.SettlementCount!=v.Settlements.Count ||
               counts.CityCount!=v.Settlements.Count(s=>s?.Status=="City") ||
               v.Map?.ExploredTerritories is not {} land)return null;
            var seen=new HashSet<ulong>();var areas=new HashSet<int>();
            var values=new Dictionary<ulong,(int,int,int)>();
            bool found=false;
            foreach(var s in v.Settlements){
                if(s==null || s.SettlementGuid==0 || !seen.Add(s.SettlementGuid) || s.Status is not ("City" or "Camp") ||
                   !SiteObservation(v,s) || s.AttachedTerritoryIndices==null)return null;
                // The extractor copies the entire Territories list including the center.
                if(!s.AttachedTerritoryIndices.Contains(s.MainTerritoryIndex) ||
                   land.Count(t=>t!=null && t.SettlementGuid==s.SettlementGuid)!=s.AttachedTerritoryIndices.Count)return null;
                foreach(int area in s.AttachedTerritoryIndices){
                    if(area<0 || area>=(long)m.WorldWidth*m.WorldHeight || !areas.Add(area) ||
                       land.Where(t=>t?.TerritoryIndex==area).Take(2).ToArray() is not [var region] ||
                       region.OwnerEmpireIndex!=m.EmpireIndex || region.SettlementGuid!=s.SettlementGuid ||
                       region.SettlementCenterTileIndex!=s.TileIndex || region.SettlementStatus!=s.Status)return null;
                }
                int residents=-1;
                if(s.Status=="City"){
                    if(Population(s) is not int p)return null;
                    sum+=p;residents=p;
                }
                if(s.SettlementGuid==selected.SettlementGuid){
                    if(!ReferenceEquals(selected,s))return null;
                    found=true;
                }else values.Add(s.SettlementGuid,(s.TileIndex,s.MainTerritoryIndex,residents));
            }
            return found ? values:null;
        }
        if(Population(camp) is not int was || Population(city) is not int now ||
           Other(before,camp,out long prior) is not {} first || prior!=before.Economy.TotalCitiesPopulation ||
           Other(after,city,out long current) is not {} last ||
           first.Count!=last.Count || first.Any(k=>!last.TryGetValue(k.Key,out var p) || p!=k.Value))return LocalSplit();

        // A raw non-nullable integer can default to zero if omitted. In the
        // disagreement branch require a real, positive prior reading and a
        // complete city-by-city sum. State observations, never a causal delta.
        if(current!=after.Economy.TotalCitiesPopulation)
        {
            string faith=LocalSplit();
            if(now<=0 || prior<=0 || current>=int.MaxValue || current!=prior+now ||
               after.Economy.TotalCitiesPopulation!=prior)return faith;
            return faith+FormattableString.Invariant($" At F{y.SandboxFrame} the new city shows population {now}. Your listed city populations sum to {current}, but the empire field shows {prior}. Refresh before using the total.");
        }
        string message=FormattableString.Invariant($" F{x.SandboxFrame} to F{y.SandboxFrame}, settlement {city.SettlementGuid} population {was} (camp) to {now} (city). City population across your empire {before.Economy.TotalCitiesPopulation} to {after.Economy.TotalCitiesPopulation}, excluding camps.");
        message+=ObservedUpgradeFaith(city,y.SandboxFrame,y.WorldWidth,y.WorldHeight,scale);
        return message;
    }
}
