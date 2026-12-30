using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // Reordering a city leaves the project roster intact. Only the head
    // can contribute industry. Use the project's published total, which
    // may include other members, not the city's gross industry.
    internal static string? ProjectFundingAfterMove(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto edit,ulong city)
    {
        if(edit.ActionType!="reorder_construction" || city==0 || edit.Parameters?.Count!=4 ||
            edit.Parameters.GetValueOrDefault("settlementGuid")!=city.ToString(CultureInfo.InvariantCulture) ||
            before?.Meta==null || after?.Meta==null || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
            before.Meta.WorldWidth<=0 || before.Meta.WorldHeight<=0 ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            ObservedCityEdit(before,after,edit)==null)return null;
        var old=before.Settlements.Single(s=>s?.SettlementGuid==city).ConstructionQueue;
        var live=after.Settlements.Single(s=>s?.SettlementGuid==city).ConstructionQueue;
        var details=new List<string>();
        var meta=after.Meta;
        string Timer(EmpireWideConstructionDto site)=>site.NumberOfRemainingProductionTurns is >0 and <int.MaxValue &&
            site.NumberOfRemainingProductionTurns==site.RemainingTurns && site.IsFrozen==false && site.ProductionGainPerTurnExact>0
            ?site.RemainingTurns.Value.ToString(CultureInfo.InvariantCulture)+"t":"unavailable";
        bool Clear(EmpireWideConstructionDto? p,EmpireCompleteHumanView v)
        {
            if(p==null || p.VisibleSiteOnly!=false || p.IsFrozen!=(p.Status=="Freezed") ||
                p.TileIndex<0 || p.TileIndex>=(long)meta.WorldWidth*meta.WorldHeight ||
                p.ProductionGainPerTurnExact is not >=0 || p.CostExact is not >0 || p.InvestedExact is not >=0 ||
                p.DefinitionName is not {Length:>0 and <=180} || !p.DefinitionName.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c)) ||
                v.WondersAndProjects.EmpireWideConstructions.Count(x=>x!=null && x.IsAllocated && x.EmpireIndex==meta.EmpireIndex &&
                    (x.DefinitionName==p.DefinitionName || x.ParticipationDefinitionName==p.ParticipationDefinitionName || x.TileIndex==p.TileIndex))!=1)
                return false;
            int heads=0;
            foreach(var member in p.ParticipatingSettlementGuids){
                if(v.Settlements.Where(s=>s?.SettlementGuid==member).Take(2).ToArray() is not [var found] ||
                    found.Status!="City" || !ReadQueue(v,member,false,out var items) ||
                    found.ObservedConstructionQueueLength!=items.Count ||
                    found.ConstructionQueue.Where(q=>q.DefinitionName==p.ParticipationDefinitionName).Take(2).ToArray() is not [var item] ||
                    item.Category!="EmpireWideConstructionParticipation" || item.TargetTileIndex!=-1 ||
                    item.ProductionCostExact!=p.CostExact || item.InvestedProductionExact!=p.InvestedExact)return false;
                if(item.QueueIndex==0)heads++;
            }
            return heads!=0 || p.ProductionGainPerTurnExact==0;
        }
        string Rate(EmpireWideConstructionDto p)=>p.ProductionGainPerTurnExact!.Value.ToString("G29",CultureInfo.InvariantCulture)+"/t";
        foreach(var prior in old.Where(x=>x.Category=="EmpireWideConstructionParticipation"))
        {
            var row=live.SingleOrDefault(x=>x.ConstructionId==prior.ConstructionId);
            if(row==null || row.DefinitionName!=prior.DefinitionName || row.Category!=prior.Category ||
                (prior.QueueIndex==0)==(row.QueueIndex==0))continue;
            var a=SharedProjectExit.Find(before,city,row.DefinitionName,true);
            var b=SharedProjectExit.Find(after,city,row.DefinitionName,true);
            if(a==null || b==null || !Clear(a,before) || !Clear(b,after) ||
                SharedProjectExit.Identity(a)!=SharedProjectExit.Identity(b) || a.DefinitionName!=b.DefinitionName ||
                a.TileIndex!=b.TileIndex || a.Status!=b.Status || a.CostExact!=b.CostExact || a.InvestedExact!=b.InvestedExact ||
                !a.ParticipatingSettlementGuids.Order().SequenceEqual(b.ParticipatingSettlementGuids.Order()))continue;
            string slot=row.QueueIndex==0?"at the head":"behind the head";
            details.Add($"Project funding | F{before.Meta.SandboxFrame} -> F{meta.SandboxFrame} | E{meta.EmpireIndex} | city {city} | "+
                $"{b.DefinitionName} at ({b.TileIndex%meta.WorldWidth},{b.TileIndex/meta.WorldWidth}) | row {row.ConstructionId} "+
                $"[{prior.QueueIndex}] -> [{row.QueueIndex}] | participants {a.ParticipatingSettlementGuids.Count} -> {b.ParticipatingSettlementGuids.Count} | "+
                $"project rate {Rate(a)} -> {Rate(b)} | timer {Timer(a)} -> {Timer(b)}. City still enrolled, {slot}.");
        }
        return details.Count==0?null:string.Join("\n",details);
    }
}