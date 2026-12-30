using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class BattleRestrictionDetail
{
    // A rejection can tell the player which check failed without identifying
    // a blocking unit, the actual path cost or the cause. Keep visible facts
    // separate and never infer strategic map details from tactical sight.
    internal static string Explain(EmpireCompleteHumanView v,BattleCellRequest q,BattleCellResult? answer)
    {
        string reason=TacticalRules.ExplainRestriction(v,q,answer);
        if (reason.Length==0 || answer?.ActorRestriction is not ("InvalidPath" or "OutOfRoundMovement") ||
            answer.Succeeded || answer.ActionFailureMask==null || v.Meta==null ||
            v.Meta.EmpireIndex!=q.Viewer || string.IsNullOrWhiteSpace(q.GameId) || string.IsNullOrWhiteSpace(q.LoadId) ||
            v.Meta.GameId!=q.GameId || v.Meta.LoadId!=q.LoadId || v.Meta.Turn!=q.Turn ||
            q.To<0 || q.Phase!="ContenderRound" || !TacticalRules.Same(q,answer.Selection) ||
            !TacticalRules.VisibleAttackTarget(v,q) || v.UnavailableSections?.Count!=0 ||
            TacticalRules.Find(v,q.BattleGuid) is not {} b || !BattleCellVisibility.Current(b,q.Viewer) ||
            !TacticalRules.IsOurPhase(b,q.Viewer) || b.Report?.Units==null)return reason;
        if (answer.SandboxFrame!=v.Meta.SandboxFrame)
            return reason+$" Player view F{v.Meta.SandboxFrame}, cursor F{answer.SandboxFrame}. Recheck the current roster.";
        var own=b.Report.Units.Where(t=>t!=null && t.BattleUnitGuid==q.Unit).Take(2).ToArray();
        if (own is not [var unit] || unit.ViewerTurn is not {} turn || unit.EmpireIndex!=q.Viewer || unit.IsDead || unit.IsUndeployed ||
            !unit.IsVisibleToViewer || unit.TileIndex!=q.From || v.Meta.WorldWidth<=0 || q.From<0 ||
            unit.Column!=q.From%v.Meta.WorldWidth || unit.Row!=q.From/v.Meta.WorldWidth ||
            !TacticalRules.LiveCell(v,b,q.From) || !TacticalRules.LiveCell(v,b,q.To))return reason;
        var facts=new List<string>{$"F{v.Meta.SandboxFrame} unit at ({unit.Column},{unit.Row})"};
        if(turn.MovementRatio is >=0 and <=1)
            facts.Add("MovementRatio="+turn.MovementRatio.Value.ToString("R",CultureInfo.InvariantCulture));
        if(turn.LandSpeed is >=0 and <int.MaxValue)facts.Add("LandSpeed="+turn.LandSpeed.Value);
        bool via=q.PenultimateTileIndex.HasValue;
        if(!via && Strategic(v,q.From) is {} source && Strategic(v,q.To) is {} dest &&
            b.ViewerTurn.VisibleArenaTiles.Contains(q.From) && b.ViewerTurn.VisibleArenaTiles.Contains(q.To) &&
            Neighbour(source,dest) && Neighbour(dest,source))
        {
            facts.Add("adjacent");
            if(source.Elevation is >int.MinValue and <int.MaxValue && dest.Elevation is >int.MinValue and <int.MaxValue)
                facts.Add($"elevation {source.Elevation} -> {dest.Elevation}");
            if(b.VisibleTileTerrainTags?.Where(t=>t?.TileIndex==q.To).Take(2).ToArray() is [var terrain] &&
                BattleTacticalExplainability.DecodeTileTypeFlags(terrain.RawTileTypeFlags) is {Count:>0} decoded &&
                terrain.Tags!=null && decoded.SequenceEqual(terrain.Tags))
                facts.Add("target "+string.Join("/",decoded));
            if(b.ViewerTurn.VisibleFortifications?.Where(x=>x?.TileIndex==q.To).Take(2).ToArray() is [var wall] &&
                wall.HealthRatio>0 && wall.Visible(v,b))facts.Add("visible fortification");
        }
        string condition=via?"this approach":"this target";
        return reason+" Observations at "+string.Join(", ",facts)+
            $". The cursor declined {condition}. The exact cost and cause are unknown.";
    }

    static HexTileCompleteState? Strategic(EmpireCompleteHumanView v,int tile)=>
        v.Map?.ExploredHexTiles!=null && v.Map.ExploredHexTiles.Count(h=>h?.TileIndex==tile)==1
            ? FieldIdentity.Visible(v,tile):null;
    static bool Neighbour(HexTileCompleteState h,HexTileCompleteState other)=>
        h.Neighbors?.Where(e=>e?.TileIndex==other.TileIndex).Take(2).ToArray() is [var edge] &&
        edge.Column==other.Column && edge.Row==other.Row;
}
