using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ReinforcementReadout
{
    private static bool Current(EmpireCompleteHumanView view,BattleCompleteState battle) =>
        !battle.IsFinished && battle.BattleGuid!=0 && battle.ViewerTurn?.EmpireIndex==view.Meta.EmpireIndex &&
        battle.ViewerTurn.OwnContenderVerified==true && battle.ViewerTurn.BattleState==battle.BattleState &&
        TacticalGuard.Participant(battle,view.Meta.EmpireIndex);

    // F07 / E24: DirectJoin reports ValidateOrderJoinBattle boolean only on SR-28r2+ snapshots
    // (OwnReinforcementFacts leaves DirectJoinFailure=null; legacy DirectJoinFailure is shown only
    // when present in older snapshots, while PositionCheck carries RequestJoinBattleAvailability).
    public static string Direct(BattleReinforcementDto row)
    {
        string verdict="DirectJoin="+(row.CanJoinHere?.ToString()??"Unknown");
        if (row.CanJoinHere==false && BattleReinforcementDtoExtensions.PublicJoinRefusal(row.DirectJoinFailure))
            verdict+=" "+row.DirectJoinFailure.Names[0];
        return verdict;
    }

    public static string ThreeLevelStatus(BattleReinforcementDto row)
    {
        string orderFrame = row.OrderCheckFrame.HasValue ? $"@F{row.OrderCheckFrame.Value}" : "@F?";
        string orderPart = $"OrderCheck(ValidateOrderJoinBattle)={row.CanJoinHere?.ToString() ?? "Unknown"}{orderFrame}";
        string posFrame = row.PositionJoinCheckFrame.HasValue ? $"@F{row.PositionJoinCheckFrame.Value}" : "@F?";
        bool posPublic = row.PositionJoinAllowed == false && BattleReinforcementDtoExtensions.PublicJoinRefusal(row.PositionJoinFailure);
        string posReason = posPublic ? row.PositionJoinFailure.Names[0] : "Unknown";
        string posVerdict = row.PositionJoinAllowed == true ? "Allowed"
            : posPublic ? $"Blocked:{posReason}"
            : row.PositionJoinAllowed == false ? "Blocked:Unknown" : "Unknown";
        string retreatHint = posPublic && posReason == "CannotIncludeRetreatingArmy"
            ? " (army is retreating; wait until retreat finishes before reinforcing)"
            : string.Empty;
        string posPart = $"PositionCheck(RequestJoinBattleAvailability)={posVerdict}{posFrame}";
        string warn = row.CanJoinHere == true && row.PositionJoinAllowed == false
            ? $" [Note: OrderCheck returned True, but PositionCheck blocked direct join ({posReason}{posFrame}); do NOT repeat reinforce until state changes.{retreatHint}]"
            : retreatHint;
        return $"{orderPart} | {posPart} | Joined=NotConfirmed{warn}";
    }

    public static IEnumerable<int>? Edges(EmpireCompleteHumanView view,BattleCompleteState b)
    {
        var t=b.ViewerTurn;
        if (!Current(view,b) || t.VisibleArenaTiles==null || t.VisibleReinforcementEdges==null)return null;
        return t.VisibleReinforcementEdges.Where(tile=>t.VisibleArenaTiles.Contains(tile) &&
            FieldIdentity.Visible(view,tile)!=null).Distinct().Order();
    }

    public static List<int>? VisibleEdgesForViewer(EmpireCompleteHumanView view,BattleCompleteState b,bool requireHexFlag=true)
    {
        if (b==null || view?.Meta==null || view.Meta.WorldWidth<=0)return null;
        var t=b.ViewerTurn;
        int me=view.Meta.EmpireIndex;
        int width=view.Meta.WorldWidth;
        bool allowed=Current(view,b) ||
            (!b.IsFinished && b.BattleGuid!=0 && t?.EmpireIndex==me && t.BattleState==b.BattleState &&
                TacticalGuard.AllyReinforcementCandidate(b,me));
        if (!allowed || t?.VisibleArenaTiles==null || t.VisibleReinforcementEdges==null)return null;
        bool IsLive(int tile)=>requireHexFlag
            ? FieldIdentity.Visible(view,tile)!=null
            : tile>=0 && (view.Meta.WorldHeight<=0 || tile<(long)width*view.Meta.WorldHeight) &&
                view.Map?.ExploredHexTiles?.Any(h=>h!=null && h.TileIndex==tile && h.VisibilityState=="LiveVisible" &&
                    h.Column==tile%width && h.Row==tile/width)==true;
        return t.VisibleReinforcementEdges.Where(tile=>t.VisibleArenaTiles.Contains(tile) && IsLive(tile))
            .Distinct().Order().ToList();
    }

    public static string FormatVisibleEdgeSummary(EmpireCompleteHumanView view,BattleCompleteState b,int maxShown=12,bool requireHexFlag=true)
    {
        var edges=VisibleEdgesForViewer(view,b,requireHexFlag);
        if (edges==null || view.Map?.ExploredHexTiles==null || (requireHexFlag && !view.Map.HexTilesIncluded))
            return "Visible reinforcement edges unavailable. Refresh the map and battle panel.";
        if (edges.Count==0)return "0 visible reinforcement edges.";
        int width=view.Meta.WorldWidth;
        int cap=maxShown>0 ? maxShown : edges.Count;
        string coords=string.Join(" ",edges.Take(cap).Select(tile=>$"({tile%width},{tile/width})"));
        string more=edges.Count>cap ? $" ... (+{edges.Count-cap} more)" : string.Empty;
        return $"Visible reinforcement edges ({edges.Count}): {coords}{more}.";
    }

    // A visible edge in the player's movement overlay is a possible cursor
    // selection. It proves neither a path to that edge nor battle admission.
    public static string ForRange(EmpireCompleteHumanView v,MovementSelection q,MovementRange range) =>
        ForRange(v,q,range,false);

    public static string ForRange(EmpireCompleteHumanView v,MovementSelection q,MovementRange range,bool replyOnly)
    {
        if (v?.Meta==null || q?.Viewer!=v.Meta.EmpireIndex || !range.Safe(v,q) ||
            v.Military.ActiveBattles==null || v.Meta.WorldWidth<=0)return "";
        var sb=new StringBuilder();
        var visibleStops=range.VisibleStops.ToHashSet();
        foreach (var b in v.Military.ActiveBattles)
        {
            if (b==null || !Current(v,b) || b.Reinforcements==null)continue;
            var rows=b.Reinforcements.Where(r=>r!=null && r.OwnCandidate && r.IsVisibleToViewer &&
                r.EmpireIndex==q.Viewer && r.ArmyGuid==q.Army && r.TileIndex==q.Origin).Take(2).ToList();
            if (rows.Count!=1)continue;
            var r=rows[0];
            sb.AppendLine($"Battle {b.BattleGuid} · {Direct(r)} | {ThreeLevelStatus(r)}");
            bool stale=r.OrderCheckFrame is int check && check!=v.Meta.SandboxFrame ||
                r.PositionJoinCheckFrame is int position && position!=v.Meta.SandboxFrame ||
                range.SandboxFrame!=v.Meta.SandboxFrame;
            bool retreating=r.PositionJoinAllowed==false && BattleReinforcementDtoExtensions.PublicJoinRefusal(r.PositionJoinFailure) &&
                r.PositionJoinFailure.Names[0]=="CannotIncludeRetreatingArmy";
            const string closed = "Reinforcement orders are unavailable in this reply.";
            bool direct=r.CanJoinHere==true && r.PositionJoinAllowed!=false;
            if(stale)sb.AppendLine(replyOnly ? "Refresh the current battle and army together."
                : "Refresh the current battle and army together before choosing a reinforcement order.");
            else if (direct)
                sb.AppendLine(replyOnly ? closed : $"Direct option army_upkeep(op=reinforce, armyId={q.Army}, battleId={b.BattleGuid}).");
            var edges=Edges(v,b);
            if (edges==null) { sb.AppendLine("Reinforcement edge data unavailable.");continue; }
            if (range.PathResultStatus!="Success" && range.NoReachableTiles!=true)
            { sb.AppendLine("No movement result to compare with the battle edges.");continue; }
            int width=v.Meta.WorldWidth;
            var matches=edges.Where(visibleStops.Contains).Select(tile=>$"({tile%width},{tile/width})").ToArray();
            if (matches.Length==0)
            {
                sb.AppendLine(replyOnly
                    ? "No visible battle edge in this movement result. An unlisted edge has no confirmed route here."
                    : "No visible battle edge in this movement result. Direct entry is a separate check. Do not repeat blocked arena-perimeter join attempts; use DirectJoin only when CanJoinHere=true. An unlisted edge has no confirmed route here. A separate path check may return PlayerPathUnavailable.");
                continue;
            }
            sb.AppendLine("Visible edges also in this range "+string.Join(" ",matches));
            if(stale || retreating)continue;
            if(replyOnly) { if(!direct)sb.AppendLine(closed);continue; }
            sb.AppendLine($"For a combined order use army_upkeep(op=move_reinforce, armyId={q.Army}, battleId={b.BattleGuid}, x=…, y=…, maxTurns={q.MaxTurns}). The engine checks the path and admission separately.");
        }
        return sb.ToString().TrimEnd();
    }
}
