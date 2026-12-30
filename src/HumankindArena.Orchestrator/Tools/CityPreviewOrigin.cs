using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Bind the player's own position before the preview awaits the bridge. The DTO
// can be reused by a refresh, so keep only scalar values and compare afterwards.
// A withheld approach never supplies a position or a target cell to this note.
internal sealed record CityPreviewOrigin(string Game,string Load,int Seat,int Turn,int Frame,
    long Observation,DateTimeOffset Captured,int Width,int Height,bool Wrap,ulong Army,ulong City,int Tile,
    long? BridgeSequence,(int? Turns,int? Via,bool? Friendly,bool? Hostile,bool? Stop,bool? Coast,bool? Direct) Asked)
{
    private string? ReadKey { get; init; }
    internal static CityPreviewOrigin? Capture(EmpireCompleteHumanView view,BattlePreviewRequestDto q,int seat,int turn)
    {
        if(view?.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",EmpireIndex:>=0,Turn:>0,
            SandboxFrame:>=0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
            q?.Approach is not {MaxTurns:>0} options || q.IncludeInstantForecast ||
            options.ForcedPenultimateTile is <0 || q.TargetSettlementGuid==0 || q.ArmyGuid==0 ||
            q.TargetArmyGuid!=0 || q.TargetDistrictGuid!=0 || q.TargetGuid!=0 || q.TargetTileIndex!=-1 ||
            m.EmpireIndex!=seat || m.Turn!=turn || q.ExpectedTurn!=turn || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            q.ExpectedGameId!=m.GameId || q.ExpectedLoadId!=m.LoadId || (long)m.WorldWidth*m.WorldHeight>1_000_000 ||
            view.UnavailableSections is not {Count:0} || view.Military?.OwnArmies==null ||
            view.Military.VisibleForeignArmies==null || FieldIdentity.Army(view,q.ArmyGuid) is not {} own ||
            view.Military.OwnArmies.Any(a=>a==null || a!=own && a.TileIndex==own.TileIndex) ||
            view.Military.VisibleForeignArmies.Any(a=>a==null || a.ArmyGuid==q.ArmyGuid || a.TileIndex==own.TileIndex) ||
            !RouteDisclosure.CurrentCell(view,own.TileIndex) ||
            FieldIdentity.Visible(view,own.TileIndex) is not {} cell || cell.VisibleArmyGuid!=own.ArmyGuid ||
            own.Column!=cell.Column || own.Row!=cell.Row ||
            view.Map.ExploredHexTiles.Count(h=>h.VisibleArmyGuid==own.ArmyGuid)!=1)return null;
        return new(m.GameId,m.LoadId,seat,turn,m.SandboxFrame,m.SeatObservationSequence.Value,m.CapturedAtUtc,
            m.WorldWidth,m.WorldHeight,m.WorldWrap,q.ArmyGuid,q.TargetSettlementGuid,own.TileIndex,
            // Optional bridge-wide clock is only a mutation guard. SeatObservationSequence remains mandatory.
            m.ObservationSequence,(options.MaxTurns,options.ForcedPenultimateTile,options.AcceptFriendlyAtDestination,
                options.AcceptHostileAtDestination,options.OneStepBeforeDestinationMustBeStoppable,
                options.LastTransitionShouldNotEmbarkOrDisembark,options.AcceptDirectTransition)){
                ReadKey=PreviewReadAdvice.OwnReadKey(view,q.ArmyGuid,own.TileIndex)
            };
    }

    internal static string Advice(CityPreviewOrigin? input,EmpireCompleteHumanView view,
        BattlePreviewRequestDto q,BattlePreviewDto preview,int seat,int turn)
    {
        string help=BattleApproachFeedback.Unconfirmed(q,preview);
        if(input==null || help.Length==0 || q.TargetSettlementGuid==0 ||
            input!=Capture(view,q,seat,turn) || preview.ViewerEmpireIndex!=input.Seat ||
            preview.AttackerArmyGuid!=input.Army || preview.AttackerTileIndex!=input.Tile ||
            preview.AttackerPositionTileIndex.HasValue || preview.ResultFrame is int f && f<input.Frame)return help;
        return help+FormattableString.Invariant(
            $"\nInput T{input.Turn} E{input.Seat} F{input.Frame} | Own army {input.Army} at ({input.Tile%input.Width},{input.Tile/input.Width}). Route remains unconfirmed.")+
            (input.ReadKey!=null && preview.ResultFrame==null ? "\n"+PreviewReadAdvice.RangeRead(input.Army) : "");
    }
}
