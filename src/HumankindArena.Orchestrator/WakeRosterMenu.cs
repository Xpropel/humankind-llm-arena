using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Optional current-player read on the one new result-pin reply. The pin selects
// the window only. It says nothing about which armies participated or why a
// route ended. Do not carry a move, a previous position or a battle identity.
internal static class WakeRosterMenu
{
    internal static DynamicToolPaletteSnapshot? For(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView initial,
        EmpireCompleteHumanView current,int seat,int turn,int phase,int round,int limit)
    {
        if(phase<2 || round<=1 || round>=limit || seat<0 || turn<=0 ||
           initial?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} a ||
           current?.Meta is not {IsAlive:true,IsReady:false,BridgeVersion:"0.6.20",WorldSeed:null,EmpireGuid:>0,
               WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} b ||
           b.EmpireIndex!=seat || b.Turn!=turn || seat>=b.NumberOfMajorEmpires ||
           string.IsNullOrWhiteSpace(b.GameId) || string.IsNullOrWhiteSpace(b.LoadId) ||
           !PlayerViewBoundary.SameFrameScope(initial,current) || a.EmpireGuid!=b.EmpireGuid ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.BridgeVersion!=b.BridgeVersion ||
           a.CapturedAtUtc==default || a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           b.CapturedAtUtc<=a.CapturedAtUtc || b.SandboxFrame<=a.SandboxFrame ||
           b.SeatObservationSequence<=a.SeatObservationSequence || initial.UnavailableSections is not {Count:0} ||
           current.UnavailableSections is not {Count:0} || !EmpireTurnToolSession.HasDecisionFrame(current) ||
           current.Military.ActiveBattles.Count!=0 || MandatoryDecisionService.EvaluateSameTurnWakeUpItems(current).Count!=0 ||
           BattlePin.Active(current) is not [var pin] || BattlePin.Active(initial).Any(x=>x.NotificationId==pin.NotificationId) ||
           PlayerMissionReports.Pending(current).Where(x=>x.Action==BattlePin.Action).Take(2).ToArray() is not [var ack] ||
           menu.ActiveToolNames.Count!=menu.OpenAiTools.Count || menu.ActiveToolNames.Any(x=>x is "army_upkeep" or "move_army") ||
           menu.ActiveToolNames.Distinct(StringComparer.Ordinal).Count()!=menu.ActiveToolNames.Count ||
           Function("acknowledge_report",out _)?["parameters"] is not JsonObject pars ||
           pars["properties"] is not JsonObject fields || fields["reportId"] is not JsonObject report ||
           report["enum"] is not JsonArray {Count:1} ids || ids[0]?.ToString()!=ack.ReportId ||
           Function("view_panel",out int index) is not {} panel || panel["description"] is not JsonValue label ||
           !label.TryGetValue<string>(out var prior) || prior!=TurnToolCatalog.AllSpecs["view_panel"].ShortDescription ||
           panel["parameters"] is not JsonObject p || p["properties"] is not JsonObject props ||
           props["tab"] is not JsonObject tab || tab["enum"] is not JsonArray tabs ||
           tabs.Count(x=>x?.ToString()=="military")!=1 || Reading(current) is not {} text)return null;
        var copy=((JsonObject)menu.OpenAiTools[index]).DeepClone();
        copy["function"]!["description"]=prior+text;
        var result=new DynamicToolPaletteSnapshot{OpenAiTools=new(menu.OpenAiTools),ActiveToolNames=new(menu.ActiveToolNames),
            ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
        result.OpenAiTools[index]=copy;
        return result;

        JsonObject? Function(string name,out int at)
        {
            at=menu.ActiveToolNames.IndexOf(name);
            return at>=0 && at==menu.ActiveToolNames.LastIndexOf(name) && !menu.ExcludedToolsWithReason.ContainsKey(name) &&
                menu.OpenAiTools[at] is JsonObject tool && tool["function"] is JsonObject f &&
                f["name"]?.ToString()==name ? f : null;
        }
    }

    private static string? Reading(EmpireCompleteHumanView v)
    {
        var m=v.Military;
        var ids=new HashSet<ulong>();
        bool Duplicate(UnitCompleteState u)=>u?.UnitGuid is not ulong id || id==0 || !ids.Add(id);
        if(m.OwnArmies is not {Count:>0} own || own.Count!=m.OwnArmyCount || own.Count!=m.OwnArmiesTotalCount ||
           m.VisibleForeignArmies==null || own.Any(x=>x?.Units==null || x.OwnerEmpireIndex!=v.Meta.EmpireIndex ||
               x.ArmyGuid==0 || !ids.Add(x.ArmyGuid) || x.UnitsTotalCount!=x.Units.Count || x.Units.Any(Duplicate)) ||
           m.OwnSquadrons?.Any(s=>s?.Units==null || s.OwnerEmpireIndex!=v.Meta.EmpireIndex || s.SquadronGuid==0 ||
               !ids.Add(s.SquadronGuid) || s.UnitCount!=s.Units.Count || s.Units.Any(Duplicate))!=false)return null;
        var listed=new List<string>();
        foreach(var army in own.OrderBy(a=>a.ArmyGuid))
        {
            if(army is not {State:"Idle",IsRetreating:true,IsLocked:false,IsAutoExplore:false,
               ViewerBattleSlot:null,NativeBattleIndex:null,GoToDestinationTileIndex:null,GoToDestinationTurn:null,
               OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:false,CanFurtherGoToAction:false}} ||
               FormationRoster.Select(v,false,army.ArmyGuid)==null ||
               army.Units.Any(u=>u.MovementRatioExact!=0m || u.MovementRatio!=0f) ||
               !RouteDisclosure.CurrentCell(v,army.TileIndex) || FieldIdentity.Visible(v,army.TileIndex) is not {} tile ||
               tile.Column!=army.Column || tile.Row!=army.Row || tile.VisibleArmyGuid!=army.ArmyGuid ||
               v.Map.ExploredHexTiles.Count(h=>h.Column==tile.Column && h.Row==tile.Row)!=1 ||
               v.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==army.ArmyGuid)!=1 ||
               own.Any(x=>x!=army && x.TileIndex==army.TileIndex) ||
               m.VisibleForeignArmies.Any(f=>f==null || f.ArmyGuid==army.ArmyGuid || f.TileIndex==army.TileIndex))continue;
            listed.Add(FormattableString.Invariant($"armyId={army.ArmyGuid} ({army.Column},{army.Row})"));
            if(listed.Count>4)return null;
        }
        if(listed.Count==0)return null;
        var t=v.Meta;
        string text=FormattableString.Invariant($" Own roster T{t.Turn} E{t.EmpireIndex} F{t.SandboxFrame} O{t.SeatObservationSequence} | ")+
            string.Join(", ",listed)+" | Retreating=true, MovementRatio=0, GoTo off. No route to resume. Strategic orders are closed for this reply.";
        return text.Length<=200 ? text : null;
    }
}
