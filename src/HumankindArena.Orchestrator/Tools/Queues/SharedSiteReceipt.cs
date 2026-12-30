using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;
public sealed partial class EditableQueueToolHandler
{
    // Starting a site can leave every city queue unchanged. Participation is
    // a separate decision, and participation behind the head supplies no
    // evidence of current output. Read the project's own rate and timer.
    internal static string? SharedSiteReceipt(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,ulong city)
    {
        var m=before.Meta;var n=after.Meta;var p=cmd.Parameters;
        bool start=cmd.ActionType=="start_empire_wide_construction";
        if(!start && cmd.ActionType!="participate_shared_project" || city==0 || p==null ||
            p.Count!=(start?3:2) || p.GetValueOrDefault("settlementGuid")!=city.ToString(CultureInfo.InvariantCulture) ||
            m.GameId!=n.GameId || string.IsNullOrWhiteSpace(n.GameId) || m.LoadId!=n.LoadId || string.IsNullOrWhiteSpace(n.LoadId) ||
            m.Turn!=n.Turn || m.Turn<1 || m.EmpireIndex<0 || n.EmpireIndex!=m.EmpireIndex ||
            !m.IsAlive || !n.IsAlive || m.WorldSeed.HasValue || n.WorldSeed.HasValue ||
            m.SandboxFrame<0 || n.SandboxFrame<=m.SandboxFrame || m.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence is not >0 || n.SeatObservationSequence<=m.SeatObservationSequence ||
            m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            m.WorldWidth!=n.WorldWidth || m.WorldHeight!=n.WorldHeight ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            !ReadQueue(before,city,false,out var prior) || !ReadQueue(after,city,false,out var final) ||
            !MatchesQueueEdit(before,after,[cmd],false))return null;
        string name=p.GetValueOrDefault("constructibleName")??"";
        var sites=after.WondersAndProjects?.EmpireWideConstructions;
        bool Label(string? value)=>value is {Length:>0 and <=180} && value.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c));
        if(!Label(name) || sites==null ||
            sites.Where(x=>x!=null && x.EmpireIndex==n.EmpireIndex && x.IsAllocated &&
                (start?x.DefinitionName:x.ParticipationDefinitionName)==name).Take(2).ToArray() is not [var site] ||
            site.VisibleSiteOnly!=false || SharedProjectExit.Identity(site)==null || !Label(site.DefinitionName) || !Label(site.ParticipationDefinitionName) ||
            site.DefinitionName==site.ParticipationDefinitionName || site.TileIndex<0 || site.TileIndex>=(long)n.WorldWidth*n.WorldHeight ||
            site.Status is not ("InConstruction" or "Freezed") || site.IsFrozen.HasValue && site.IsFrozen!=(site.Status=="Freezed") ||
            site.ParticipantsObserved!=true || site.ParticipatingSettlementGuids is not {} members ||
            members.Any(x=>x==0) || members.Distinct().Count()!=members.Count ||
            sites.Any(x=>x!=null && x!=site && x.IsAllocated && x.EmpireIndex==n.EmpireIndex &&
                (x.ParticipationDefinitionName==site.ParticipationDefinitionName || x.DefinitionName==site.DefinitionName || x.TileIndex==site.TileIndex)))
            return null;
        if(start && p.GetValueOrDefault("tileIndex")!=site.TileIndex.ToString(CultureInfo.InvariantCulture))return null;
        if(!start){
            var origin=SharedProjectExit.Find(before,city,name,false);
            if(origin==null || origin.VisibleSiteOnly!=false || SharedProjectExit.Identity(origin)!=SharedProjectExit.Identity(site) ||
                origin.TileIndex!=site.TileIndex || origin.DefinitionName!=site.DefinitionName)return null;
        }
        var town=after.Settlements.Single(x=>x!=null && x.SettlementGuid==city);
        var rows=town.ConstructionQueue.Where(x=>x.DefinitionName==site.ParticipationDefinitionName).ToArray();
        if(town.Status!="City" || town.ObservedConstructionQueueLength!=final.Count ||
            rows.Length!=(members.Contains(city)?1:0) || rows.Length==1 &&
            (rows[0].Category!="EmpireWideConstructionParticipation" || rows[0].ConstructionId==0 ||
                rows[0].QueueIndex<0 || rows[0].QueueIndex>=final.Count || prior.Any(x=>x.Id==rows[0].ConstructionId)) ||
            rows.Length==0 && (!start || !prior.SequenceEqual(final)))return null;
        foreach(var actor in members){
            if(after.Settlements.Where(x=>x?.SettlementGuid==actor).Take(2).ToArray() is not [var owned] ||
                owned.Status!="City" || owned.ConstructionQueue?.Count(x=>x?.DefinitionName==site.ParticipationDefinitionName &&
                    x.Category=="EmpireWideConstructionParticipation")!=1)return null;
        }
        string queue=rows.Length==0?"Queue unchanged":$"city row {rows[0].ConstructionId} at [{rows[0].QueueIndex}]";
        string text=$"Shared site | F{m.SandboxFrame} -> F{n.SandboxFrame} | E{n.EmpireIndex} | city {city} | "+
            $"{site.DefinitionName} at ({site.TileIndex%n.WorldWidth},{site.TileIndex/n.WorldWidth}) | {site.Status} | ";
        if(site.CostExact is <=0 || site.InvestedExact<0 || site.ProductionGainPerTurnExact<0 ||
            members.Count==0 && site.ProductionGainPerTurnExact>0)return null;
        if(!site.CostExact.HasValue || !site.InvestedExact.HasValue || !site.ProductionGainPerTurnExact.HasValue){
            return $"Site observed at F{n.SandboxFrame} | {site.DefinitionName} at ({site.TileIndex%n.WorldWidth},{site.TileIndex/n.WorldWidth}) | "+
                $"participants {members.Count} | {queue}. Project amounts unavailable. Check the current city catalog before continuing.";
        }
        string Number(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        var timer=site.NumberOfRemainingProductionTurns;
        string turns=timer is >0 and <int.MaxValue && timer==site.RemainingTurns && site.IsFrozen==false &&
            site.ProductionGainPerTurnExact>0?$"{timer}t":"unavailable";
        text+=$"invested {Number(site.InvestedExact.Value)}/{Number(site.CostExact.Value)} | participants {members.Count} | "+
            $"rate {Number(site.ProductionGainPerTurnExact.Value)}/t | timer {turns} | {queue}.";
        if(rows.Length==0){
            text+=" Placement confirmed. This city has no participation row.";
            if(site.Status=="InConstruction" && site.IsFrozen==false &&
                town.AvailableConstructions?.Where(x=>x?.DefinitionName==site.ParticipationDefinitionName).Take(2).ToArray()
                    is [{IsAvailable:true,IsSharedParticipation:true}]){
                text+=$" To contribute here use city_queue(cityId=\"{city}\",op=\"shared\",item=\"{site.ParticipationDefinitionName}\").";
            }else text+=" Check the city's current project catalog before contributing.";
        }
        return text;
    }
}