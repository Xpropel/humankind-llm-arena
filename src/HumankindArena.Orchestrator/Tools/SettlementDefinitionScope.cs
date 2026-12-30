using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Snapshot scalar values before the first await. A refreshed view can reuse
// both the original metadata object and the selected settlement object.
internal sealed record SettlementDefinitionScope(
    int Seat,int Turn,int Frame,long Observation,long? Sequence,DateTimeOffset At,
    string Game,string Load,ulong Empire,string Name,string City,int? Lines,
    string? Status,int Tile,int Region,int Founded,bool CanProduce,string Menu,float? Speed)
{
    internal const string Prefix="- Own settlement contextCityId=";
    internal static SettlementDefinitionScope? Capture(DefinitionInspectionRequestDto q,EmpireCompleteHumanView view,int seat,int turn)
    {
        if(q.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeConstructible ||
            !ulong.TryParse(q.ContextCityId,NumberStyles.None,CultureInfo.InvariantCulture,out var city) || city==0 ||
            q.ContextCityId!=city.ToString(CultureInfo.InvariantCulture) || string.IsNullOrWhiteSpace(q.DefinitionName) ||
            q.DefinitionName.Any(char.IsControl) || q.DefinitionName.Trim()!=q.DefinitionName ||
            q.ContextTileIndex!=-1 || q.ContextArmyId!="" || q.ContextUnitId!="" || q.ChoiceName!="" ||
            q.DurationTurns.HasValue || q.MaxLines is <1 or >500 ||
            view?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireIndex:>=0,Turn:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0} m || m.EmpireIndex!=seat || m.Turn!=turn ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || view.Settlements is not {Count:>0} own ||
            own.Any(x=>x==null) || own.Where(x=>x.SettlementGuid==city).Take(2).ToArray() is not [var site])return null;
        // Local availability is quoted independently by MenuOperation and CeremonyMenu.
        // Bind only their own-city inputs. A participation card can return a parent name.
        var menu=site.AvailableConstructions?.Where(r=>r!=null && (r.Category=="Repeatable" ||
            string.Equals(r.DefinitionName,q.DefinitionName,StringComparison.OrdinalIgnoreCase)))
            .Select(r=>new { r.DefinitionName,r.Category,r.IsAvailable,r.FailureFlags,r.FullFailureFlags,
                r.ProviderEmpireIndex,r.IsPositionable,r.IsSharedParticipation,r.IsEmpireWideConstruction,
                known=r.ProviderEmpireIndex>=0 && DiplomaticViewerRules.KnowsMajor(m,r.ProviderEmpireIndex) });
        return new(seat,turn,m.SandboxFrame,m.SeatObservationSequence.Value,m.ObservationSequence,m.CapturedAtUtc,
            m.GameId,m.LoadId,m.EmpireGuid,q.DefinitionName,q.ContextCityId,q.MaxLines,
            site.Status,site.TileIndex,site.MainTerritoryIndex,site.FoundationTurn,site.IsAbleToProduce,
            System.Text.Json.JsonSerializer.Serialize(menu),m.GameSpeedMultiplier);
    }

    internal string? Caption(DefinitionInspectionRequestDto q,EmpireCompleteHumanView view,DefinitionInspectionDto? dto,
        bool panel,string text)
    {
        if(this!=Capture(q,view,Seat,Turn) || text.Contains(Prefix,StringComparison.OrdinalIgnoreCase))return null;
        string origin;
        if(panel){
            string family=FormattableString.Invariant($"National project family {Name} | E{Seat} T{Turn} frame {Frame}");
            if(dto!=null || text.Split('\n',2)[0].TrimEnd('\r')!=family)return null;
            origin="Source=own panel";
        }else{
            if(dto is not {Succeeded:true,CacheHit:false} || dto.ContextCityId!=City ||
                dto.Source!=DefinitionInspectionCodes.SourceEngine || dto.CacheStatus is not ("" or "Bypass") ||
                !string.IsNullOrEmpty(dto.FailureReason) || dto.EffectiveDurationTurns.HasValue ||
                dto.ViewerEmpireIndex!=Seat || dto.GameId!=Game || dto.LoadId!=Load ||
                dto.Turn!=Turn || dto.SandboxFrame<Frame ||
                !DefinitionInspectionSession.MatchesRequest(q,dto,view))return null;
            origin=FormattableString.Invariant($"Definition F{dto.SandboxFrame}");
        }
        return FormattableString.Invariant($"{Prefix}{City} | E{Seat} T{Turn} | Input F{Frame} | {origin}. Context only. Availability, placement and yield changes are not confirmed.");
    }
}
