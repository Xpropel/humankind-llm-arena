using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // Created only on an early return before the project/district callback.
    // It is private to this read, not a replacement for a placement result.
    internal sealed record WonderMenuGate(string Game,string Load,int Turn,int Seat,int Frame,long Observation,
        DateTimeOffset At,string City,string Item,int? X,int? Y,string Detail)
    {
        // Only the no-catalog return can set this. Never infer a skipped request from map text.
        private (ulong Viewer,int Width,int Height,int Center,int Territory,long? Sequence,bool Claimable,string Queue)? UnclaimedXY { get; init; }

        internal static WonderMenuGate? Capture(EmpireCompleteHumanView v,string? id,string? name,int? x,int? y,
            bool missingEntry=false)
        {
            if(v.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireIndex:>=0,Turn:>0,
                SandboxFrame:>=0,WorldSeed:null,SeatObservationSequence:long seq} m ||
               seq<=0 || m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default ||
               string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
               v.UnavailableSections is not {Count:0} || v.Map?.HexTilesIncluded!=true ||
               m.WorldWidth<1 || m.WorldHeight<1 || x.HasValue!=y.HasValue || x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight ||
               name is not {Length:>0 and <=160} || !name.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal) ||
               !name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') ||
               !ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out var key) || key==0 ||
               id!=key.ToString(CultureInfo.InvariantCulture) || v.Settlements.Any(s=>s==null) ||
               v.Settlements.Where(s=>s.SettlementGuid==key).Take(2).ToArray() is not [var city] ||
               city.Status!="City" || city.AvailableConstructions==null || city.AvailableConstructions.Any(row=>row==null) ||
               city.ConstructionQueue==null || city.ConstructionQueue.Any(q=>q==null ||
                   string.Equals(q.DefinitionName,name,StringComparison.OrdinalIgnoreCase)))return null;
            var cards=v.WondersAndProjects?.ArtificialWonders;
            if(cards==null || cards.Any(c=>c==null) ||
               cards.Where(c=>string.Equals(c.DefinitionName,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is not [var card] ||
               card.DefinitionName!=name)return null;
            if(missingEntry && card.Status=="Unclaimed")
            {
                if(x is not int col || y is not int line || m.EmpireGuid==0 ||
                   card is not {ClaimCheckKnown:true,IsClaimedByViewer:false,CanUnclaimNow:false,CanPlaceNow:not true,
                       ClaimerEmpireIndex:null,ClaimedByEmpireIndex:null,CurrentEmpireIndex:null,
                       IsInConstruction:false,IsBuilt:false,BuiltTileIndex:-1,PlacementSettlementGuid:0} ||
                   v.WondersAndProjects!.EmpireWideConstructions?.Any(p=>p==null || p.EmpireIndex==m.EmpireIndex &&
                       p.IsAllocated && string.Equals(p.DefinitionName,name,StringComparison.OrdinalIgnoreCase))!=false ||
                   CityPlacement.ResolveDefinition(city,name,out bool many)!=null || many ||
                   v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==city.MainTerritoryIndex).Take(2).ToArray() is not [var land] ||
                   land.SettlementStatus!="City" || land.Claimed!=true || land.IsOwnedByCity!=true || land.OwnerEmpireIndex!=m.EmpireIndex ||
                   land.SettlementGuid!=key || land.SettlementCenterTileIndex!=city.TileIndex ||
                   city.ObservedConstructionQueueLength!=city.ConstructionQueue.Count)return null;
                long tile=(long)line*m.WorldWidth+col;
                if(tile>int.MaxValue || city.ConstructionQueue.Any(q=>q.TargetTileIndex==tile ||
                   q.TargetColumn==col && q.TargetRow==line || !string.IsNullOrEmpty(card.ParticipationDefinitionName) &&
                   string.Equals(q.DefinitionName,card.ParticipationDefinitionName,StringComparison.OrdinalIgnoreCase)))return null;
                var queue=city.ConstructionQueue.Count==0 ? "" : QueueIdentity.For(v,key);
                if(queue==null)return null;
                return new(m.GameId,m.LoadId,m.Turn,m.EmpireIndex,m.SandboxFrame,seq,m.CapturedAtUtc,key.ToString(CultureInfo.InvariantCulture),name,x,y,"")
                {
                    UnclaimedXY=(m.EmpireGuid,m.WorldWidth,m.WorldHeight,city.TileIndex,city.MainTerritoryIndex,
                        m.ObservationSequence,card.CanClaimNow,queue)
                };
            }
            if(card is not {Status:"Claimed",IsClaimedByViewer:true,CanPlaceNow:true,
                   PlacementCheckKnown:true,IsInConstruction:false,IsBuilt:false,BuiltTileIndex:-1,PlacementSettlementGuid:0} ||
               card.ClaimerEmpireIndex!=m.EmpireIndex || card.ClaimedByEmpireIndex!=m.EmpireIndex ||
               card.CurrentEmpireIndex!=m.EmpireIndex ||
               v.WondersAndProjects!.EmpireWideConstructions?.Any(p=>p==null || p.EmpireIndex==m.EmpireIndex &&
                   p.IsAllocated && string.Equals(p.DefinitionName,name,StringComparison.OrdinalIgnoreCase))!=false ||
               PlayerViewBoundary.EmpirePlacementSelection(v,key,name))return null;

            var row=CityPlacement.ResolveDefinition(city,name,out bool duplicate);
            if(duplicate)return null;
            string detail="No matching entry in this city's current catalog.";
            if(row!=null)
            {
                if(row.DefinitionName!=name || row is not {Category:"ArtificialWonder",IsArtificialWonder:true,
                       IsEmpireWideConstruction:true,IsPositionable:true,IsAvailable:false,IsSharedParticipation:false} ||
                   row.ProviderEmpireIndex != -1 && row.ProviderEmpireIndex!=m.EmpireIndex)return null;
                string flags=row.FailureFlags!=row.FullFailureFlags?"":row.FailureFlags switch
                {
                    "NoValidTileInRegion"=>" (NoValidTileInRegion)",
                    "ConstructionInsideBattle"=>" (ConstructionInsideBattle)",
                    "NoValidTileInRegion|ConstructionInsideBattle" or "ConstructionInsideBattle|NoValidTileInRegion"
                        =>" (NoValidTileInRegion, ConstructionInsideBattle)",
                    _=>""
                };
                detail="City IsAvailable=false"+flags+".";
            }
            return new(m.GameId,m.LoadId,m.Turn,m.EmpireIndex,m.SandboxFrame,seq,m.CapturedAtUtc,key.ToString(CultureInfo.InvariantCulture),name,x,y,detail);
        }

        internal static string? Notice(PlacementRead read,EmpireCompleteHumanView view,int seat,int turn,
            string? id,string? item,int? x,int? y,string? queued,ToolSessionContext? context=null)
        {
            if(queued!=null || !ReferenceEquals(read.View,view) ||
               read is not {Placement:null,Failure:null,FirstIssue:null,WonderSite:null,UnsentWonder:{} gate} ||
               gate.Seat!=seat || gate.Turn!=turn || gate!=Capture(view,id,item,x,y,gate.UnclaimedXY.HasValue))return null;
            if(gate.UnclaimedXY.HasValue)
                return read.Context==null && context is {Bridge:not null,InputClosed:false,LastRefreshFailed:false,
                    NeedsFreshViewBeforeNextMutation:false} && context.EmpireIndex==seat && context.Turn==turn
                    ? FormattableString.Invariant($"Coordinates ({x},{y}) untested. No site preview requested. Site count unknown.")
                    : null;
            string stamp=FormattableString.Invariant($"[Wonder menu T{turn} E{seat} F{gate.Frame} O{gate.Observation} cityId={gate.City}]");
            return $"{stamp} Empire CanPlaceNow=true. {gate.Detail} No site preview requested. " +
                (x.HasValue?"Coordinates untested. Site count unknown. ":"Site count unknown. ") +
                $"Check `view_panel(tab=\"cities\",targetId=\"{gate.City}:catalog\")` before retrying.";
        }
    }
}
