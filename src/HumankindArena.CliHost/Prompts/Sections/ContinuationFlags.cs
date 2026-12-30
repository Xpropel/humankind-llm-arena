using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    // One level-zero rendering only. Apply military details after the queue, mailbox
    // and notebook have all received their normal space. No state crosses requests.
    internal sealed class HudDetailPlan(bool opening)
    {
        internal List<(string Before,string After)> Queue {get;} = [];
        internal List<(ArmyCompleteState Army,string Row)>? RouteRows {get;} = opening ? [] : null;
        private (string Before,string After)? route;

        internal void Consider(EmpireCompleteHumanView view,string military,int limit,List<(string Row,string Cue)> checks)
        {
            if(RouteRows is not {Count:>0})return;
            string marked=WithContinuationFlags(view,military,limit,RouteRows,checks);
            if(marked.Length>military.Length)route=(military,marked);
        }

        // The third notebook fragment still needs the final envelope and its wire budget.
        // Keep the original HUD until that decision, without reserving space for unbound notes.
        internal string FinishAfterNotes(string layer,long spare,ThreeFragmentOpening? notes) =>
            notes?.HasPreparedExpansion==true ? layer : Finish(layer,spare);

        internal string Finish(string layer,long spare)
        {
            if(route is not {} plan || plan.After.Length-plan.Before.Length>spare ||
                layer.Contains("CanFurtherGoToAction=",StringComparison.Ordinal))return layer;
            int pos=layer.IndexOf(plan.Before,StringComparison.Ordinal);
            int end=pos+plan.Before.Length;
            if(pos<0 || pos!=layer.LastIndexOf(plan.Before,StringComparison.Ordinal) ||
                pos>0 && layer[pos-1]!='\n' || end<layer.Length && layer[end] is not ('\r' or '\n'))return layer;
            return layer.Remove(pos,plan.Before.Length).Insert(pos,plan.After);
        }
    }

    // Continuation is a current reading, distinct from observed movement and arrival.
    // Both automatic explorers and manually directed armies can carry this flag.
    private static string WithContinuationFlags(EmpireCompleteHumanView view, string text, int limit,
        List<(ArmyCompleteState Army,string Row)> rows, List<(string Row,string Cue)> checks)
    {
        if (rows.Count == 0 || text.Length >= limit || text.Contains("CanFurtherGoToAction=", StringComparison.Ordinal) ||
            view.Meta is not {IsAlive:true, WorldSeed:null, Turn:>0, EmpireIndex:>=0, EmpireGuid:>0,
                SandboxFrame:>=0, SeatObservationSequence:>0, WorldWidth:>0, WorldHeight:>0} m ||
            m.EmpireIndex >= m.NumberOfMajorEmpires || m.CapturedAtUtc == default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            (long)m.WorldWidth*m.WorldHeight > 1000000 || view.UnavailableSections is not {Count:0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            view.Military is not {OwnArmies:{} own,OwnSquadrons:{} air,VisibleForeignArmies:{} others} ||
            view.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles} || tiles.Any(t=>t==null) ||
            own.Count != view.Military.OwnArmiesTotalCount || ArmyReadinessOptions.Continuing(view) is not {Length:>0} group ||
            own.Any(a=>a.OwnCondition.HasGoToAction==false && (a.OwnCondition.CanFurtherGoToAction==true ||
                a.GoToDestinationTileIndex>=0 || a.GoToDestinationTurn>=0)) ||
            rows.Count != own.Count(a=>a.OwnCondition.HasGoToAction==true)) return text;

        var seen=new HashSet<ulong>();
        var additions=new List<(int End,string Label)>();
        string footer=FormattableString.Invariant(
            $"\n- T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} O{m.SeatObservationSequence} | CanFurtherGoToAction marks the current continuation group. Route flags alone do not confirm movement or arrival.");
        int needed=footer.Length;
        foreach(var (army,row) in rows)
        {
            if(army is not {State:"Idle",IsLocked:false,IsRetreating:false,IsAutoExplore:not null,
                NativeBattleIndex:null,ViewerBattleSlot:null,GoToDestinationTileIndex:int goal,GoToDestinationTurn:>=0 and <int.MaxValue,
                OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:bool value,IsLockedByBattle:false,OwnRosterVerified:true}} ||
                FieldIdentity.Army(view,army.ArmyGuid)!=army || !seen.Add(army.ArmyGuid) ||
                group.Contains(army)!=value || goal<0 || goal>=(long)m.WorldWidth*m.WorldHeight || goal==army.TileIndex ||
                FormationRoster.Select(view,false,army.ArmyGuid) is not {} roster || roster.Units.Length!=army.UnitsTotalCount ||
                FieldIdentity.Visible(view,army.TileIndex) is not {} cell || cell.VisibleArmyGuid!=army.ArmyGuid ||
                cell.Column!=army.Column || cell.Row!=army.Row || !RouteDisclosure.CurrentCell(view,army.TileIndex) ||
                tiles.Count(t=>t.Column==army.Column && t.Row==army.Row)!=1 ||
                tiles.Count(t=>t.VisibilityState=="LiveVisible" && t.VisibleArmyGuid==army.ArmyGuid)!=1 ||
                others.Any(a=>a==null || a.TileIndex==army.TileIndex || a.ArmyGuid==army.ArmyGuid)) return text;

            bool Overlap(UnitCompleteState u)=>u?.UnitGuid is not ulong id || id==0 || roster.Units.Contains(id);
            if(own.Any(a=>a!=army && (a.TileIndex==army.TileIndex || a.Units==null ||
                    a.Units.Count!=a.UnitsTotalCount || a.Units.Any(Overlap))) ||
                air.Any(a=>a?.Units==null || a.Units.Count!=a.UnitCount || a.Units.Any(Overlap))) return text;

            // Never label an abbreviated, duplicated or cut row. The argument is the
            // exact line originally built for this army, before full/compact selection.
            string marker=FormattableString.Invariant($"- **Own Army `armyId=\"{army.ArmyGuid}\"`** @ **({army.Column},{army.Row})** ");
            if(!row.StartsWith(marker,StringComparison.Ordinal) || row.Contains('\r') || row.Contains('\n') ||
               !row.Contains(FormattableString.Invariant($", GoTo=`({goal%m.WorldWidth},{goal/m.WorldWidth})` [DestinationTurn={army.GoToDestinationTurn}]"),
                    StringComparison.Ordinal)) return text;
            int at=text.IndexOf(marker,StringComparison.Ordinal);
            if(at<0 || at>0 && text[at-1]!='\n' || at!=text.LastIndexOf(marker,StringComparison.Ordinal) ||
                !text.AsSpan(at).StartsWith(row,StringComparison.Ordinal)) return text;
            int end=at+row.Length;
            if(end<text.Length && text[end] is not ('\n' or '\r') &&
                !text.AsSpan(end).StartsWith(" | Units=",StringComparison.Ordinal) &&
                !checks.Any(c=>c.Row==row && text.AsSpan(end).StartsWith(c.Cue,StringComparison.Ordinal)))
                return text;
            string label=$" [CanFurtherGoToAction={value}]";
            needed+=label.Length;
            if(needed>limit-text.Length || needed>480)return text;
            additions.Add((end,label));
        }
        foreach(var (end,label) in additions.OrderByDescending(x=>x.End))text=text.Insert(end,label);
        return text+footer;
    }
}
