using System.Globalization;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private readonly SettlementArrivalMenu _arrivalMenu=new();

    // This remains the last choice before FitSeatMenu checks the complete request.
    private DynamicToolPaletteSnapshot? OpeningAdvice(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView start,
        EmpireCompleteHumanView current,List<LlmChatMessage> messages,int round,int limit,RequestBudgetCheck? previous,
        out SettlementArrivalMenu.Proposal? arrival)
    {
        arrival=null;
        return AgreementReplyMenu.For(menu,start,current,messages,_empireIndex,_turn,round,limit,previous) ??
            _arrivalMenu.For(_recorder,menu,start,current,_empireIndex,_turn,round,previous,out arrival);
    }

    // Keep the existing budget checks authoritative. A discarded mark must
    // leave both the caller's accounting and the next attempt unchanged.
    internal static void FitProposedMenu(string system,PromptContextBudgetConfig budget,LlmEndpointProfile profile,
        SessionBudgetResolution limits,List<LlmChatMessage> messages,DynamicToolPaletteSnapshot marked,
        SettlementArrivalMenu.Proposal? arrival,ref DynamicToolPaletteSnapshot palette,ref int chars,ref int tokens)
    {
        var selected=palette;
        int size=chars,cost=tokens;
        FitSeatMenu(system,budget,profile,limits,messages,marked,ref selected,ref size,ref cost);
        if(arrival!=null && !arrival.Accept(palette,selected))return;
        palette=selected;
        chars=size;
        tokens=cost;
    }
}

internal sealed partial class SettlementRoutes
{
    // Eligibility for a short hint only. Keep the archived route and its verdict unchanged.
    private readonly Dictionary<Origin,DateTimeOffset> campOpenings=new();

    private void RememberPendingCamp(Origin o,ActionAuditLine a)
    {
        if(o.City || o.Target<0 || a is not {OrderResponse:"Valid",PostOrderResponseValue:1,PathResultStatus:"Success",
               PhaseKind:"Interactive",SubPhaseIndex:1,Round:>0,VerificationMessage:string message} ||
           a.ActionId!=a.ToolCallId || !Guid.TryParseExact(a.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
           a.TimestampUtc==default || a.TimestampUtc.Offset!=TimeSpan.Zero || !string.IsNullOrEmpty(a.FailureCode) ||
           !int.TryParse(a.Parameters.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<=0 ||
           !message.StartsWith(FormattableString.Invariant($"[{SimulationOrderToolHandler.RouteCommittedInTransitTag}] Army {o.Army} has a route to tile {o.Target}. "),StringComparison.Ordinal))return;
        campOpenings[o]=a.TimestampUtc;
    }

    internal Reading? CampOpening(EmpireCompleteHumanView start,int seat,int turn)
    {
        if(campOpenings.Count==0)return null;
        var m=start.Meta;
        bool Here(Origin o)=>o.Seat==seat && o.Game==m.GameId && o.Load==m.LoadId;
        if(active.Where(x=>Here(x) && x.Turn==turn-1 && campOpenings.ContainsKey(x)).Take(2).ToArray() is not [var source] ||
           active.Any(x=>x!=source && Here(x) && (x.Army==source.Army || x.Target==source.Target)) ||
           !campOpenings.TryGetValue(source,out var issued) || issued>=m.CapturedAtUtc ||
           !last.TryGetValue(source,out var opening) || opening.State is not ("InTransit" or "ArrivedWithoutSite") ||
           opening.Turn!=turn || opening.Frame!=m.SandboxFrame ||
           last.Values.Any(x=>x.Order!=source && Here(x.Order) && x.Turn==turn &&
              (x.Order.Army==source.Army || x.Order.Target==source.Target)))return null;
        return opening;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal SettlementRoutes.Reading? CampOpening(EmpireCompleteHumanView start,int seat,int turn)
    {
        lock(_fileLock)return _routes.CampOpening(start,seat,turn);
    }
}

// The previous request selects a tile. Only this decision's player view describes it.
// A completed route, an influence change or an auxiliary index cannot certify a camp.
internal sealed class SettlementArrivalMenu
{
    private readonly HashSet<string> offered=new(StringComparer.Ordinal);
    private (int Frame,long Observation,DateTimeOffset At)? last;
    private const string Marker=" Outpost check T";

    // A proposal belongs to this selection alone. Only its stage and clock
    // survive a successful budget check. Provider delivery and settlement
    // evidence have separate verification paths.
    internal sealed class Proposal(SettlementArrivalMenu owner,DynamicToolPaletteSnapshot original,
        DynamicToolPaletteSnapshot marked,string stage,(int Frame,long Observation,DateTimeOffset At) clock)
    {
        internal bool Accept(DynamicToolPaletteSnapshot source,DynamicToolPaletteSnapshot selected)
        {
            if(!ReferenceEquals(source,original) || !ReferenceEquals(selected,marked))return false;
            lock(owner.offered)
            {
                if(!owner.Eligible(stage,clock))return false;
                owner.offered.Add(stage);
                owner.last=clock;
                return true;
            }
        }
    }

    private bool Eligible(string stage,(int Frame,long Observation,DateTimeOffset At) clock) =>
        !offered.Contains("Camp") && !offered.Contains(stage) && (!offered.Contains("BeingSettled") || stage=="Camp") &&
        (last is not {} old || clock.Frame>=old.Frame && clock.Observation>old.Observation && clock.At>old.At);

    // A standalone preview does not reserve an observation or consume its stage.
    internal DynamicToolPaletteSnapshot? For(MatchTelemetryRecorder recorder,DynamicToolPaletteSnapshot menu,
        EmpireCompleteHumanView start,EmpireCompleteHumanView current,int seat,int turn,int round,RequestBudgetCheck? previous) =>
        For(recorder,menu,start,current,seat,turn,round,previous,out _);

    internal DynamicToolPaletteSnapshot? For(MatchTelemetryRecorder recorder,DynamicToolPaletteSnapshot menu,
        EmpireCompleteHumanView start,EmpireCompleteHumanView current,int seat,int turn,int round,RequestBudgetCheck? previous,
        out Proposal? arrival)
    {
        arrival=null;
        try
        {
            lock(offered)
                if(offered.Contains("Camp"))return null;
            if(round<1 || round>1 && previous is not {Enforced:true,PreflightViolation:null,PostflightViolation:null} ||
               recorder.CampOpening(start,seat,turn) is not {} opening ||
               Note(opening,start,current,seat,turn,round) is not {} note || note.Line.Length>180)return null;
            var m=current.Meta;
            var clock=(m.SandboxFrame,m.SeatObservationSequence!.Value,m.CapturedAtUtc);
            lock(offered)
                if(!Eligible(note.Stage,clock))return null;
            int i=menu.ActiveToolNames.IndexOf("view_panel");
            if(i<0 || i!=menu.ActiveToolNames.LastIndexOf("view_panel") || menu.ExcludedToolsWithReason.ContainsKey("view_panel") ||
               menu.OpenAiTools.Count!=menu.ActiveToolNames.Count || menu.OpenAiTools[i] is not JsonObject tool ||
               tool["function"] is not JsonObject fn || fn["name"]?.ToString()!="view_panel" ||
               fn["description"] is not JsonValue description || !description.TryGetValue<string>(out var text) ||
               string.IsNullOrWhiteSpace(text) || text.Contains(Marker,StringComparison.Ordinal) ||
               fn["parameters"]?["properties"] is not JsonObject props || props["tab"]?["enum"] is not JsonArray tabs ||
               tabs.Count(t=>t?.ToString()=="cities")!=1 || props["targetId"] is not JsonObject target ||
               target["type"]?.ToString()!="string" || target.ContainsKey("enum"))return null;
            var copy=tool.DeepClone();
            copy["function"]!["description"]=text+note.Line;
            var result=new DynamicToolPaletteSnapshot { ActiveToolNames=new(menu.ActiveToolNames),OpenAiTools=new(menu.OpenAiTools),
                ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer) };
            result.OpenAiTools[i]=copy;
            arrival=new(this,menu,result,note.Stage,clock);
            return result;
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Skipped an optional outpost check ({0}).",ex.GetType().Name);
            return null;
        }
    }

    private static (string Stage,string Line)? Note(SettlementRoutes.Reading opening,EmpireCompleteHumanView start,
        EmpireCompleteHumanView v,int seat,int turn,int round)
    {
        var o=opening.Order;
        if(start.Meta is not {IsAlive:true,WorldSeed:null,BridgeVersion:"0.6.20",SandboxFrame:>=0,SeatObservationSequence:>0} a ||
           v.Meta is not {IsAlive:true,IsReady:false,WorldSeed:null,EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,
               SeatObservationSequence:>0} m || m.EmpireIndex!=seat || seat<0 || seat>=m.NumberOfMajorEmpires ||
           m.Turn!=turn || a.EmpireGuid!=m.EmpireGuid || a.BridgeVersion!=m.BridgeVersion ||
           a.NumberOfMajorEmpires!=m.NumberOfMajorEmpires || !PlayerViewBoundary.SameFrameScope(start,v) ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           (round==1 ? !ReferenceEquals(start,v) : a.SandboxFrame>=m.SandboxFrame ||
               a.SeatObservationSequence>=m.SeatObservationSequence || a.CapturedAtUtc>=m.CapturedAtUtc) ||
           SettlementRoutes.Evaluate(o,start)!=opening ||
           SettlementRoutes.Evaluate(o,v) is not {CurrentTile:int pos} shown || pos!=o.Target ||
           FieldIdentity.Army(v,o.Army) is not {State:"Idle",IsLocked:false,IsAutoExplore:false,IsRetreating:false,
               ViewerBattleSlot:null,NativeBattleIndex:null,
               OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:bool active,CanFurtherGoToAction:false}} army ||
           FieldIdentity.Army(start,o.Army) is not {OwnCondition.OwnRosterVerified:true} prior ||
           FormationRoster.Select(start,false,o.Army) is not {} first || FormationRoster.Select(v,false,o.Army) is not {} now ||
           first.Units.Length!=prior.UnitsTotalCount || now.Units.Length!=army.UnitsTotalCount ||
           !first.Units.SequenceEqual(now.Units) || !RouteDisclosure.CurrentCell(v,pos) ||
           v.Military.OwnSquadrons?.Any(s=>s==null || s.SquadronGuid==o.Army || s.Units==null ||
               s.Units.Any(u=>u?.UnitGuid is ulong id && now.Units.Contains(id)))!=false ||
           v.Military.OwnArmyCount!=v.Military.OwnArmies.Count || v.Military.OwnArmiesTotalCount!=v.Military.OwnArmies.Count ||
           FieldIdentity.Visible(v,pos) is not {} h || h.VisibleArmyGuid!=o.Army || h.TerritoryIndex<0 ||
           h.TerritoryIndex!=army.TerritoryIndex || army.Column!=h.Column || army.Row!=h.Row ||
           v.Map.ExploredHexTiles.Any(x=>x!=h && (x.Column==h.Column && x.Row==h.Row ||
               x.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==o.Army)) ||
           v.Military.OwnArmies.Any(x=>x!=army && (x.TileIndex==pos || x.Units==null ||
               x.Units.Any(u=>u?.UnitGuid is ulong id && now.Units.Contains(id)))) ||
           v.Map.ExploredTerritories==null || v.Map.ExploredTerritories.Any(x=>x==null) ||
           v.Map.ExploredTerritories.Where(x=>x.TerritoryIndex==h.TerritoryIndex ||
               x.SettlementCenterTileIndex==pos).Take(2).ToArray() is not [var land] || land.TerritoryIndex!=h.TerritoryIndex ||
           (active ? army.GoToDestinationTileIndex!=pos || army.GoToDestinationTurn is not >=0 :
               army.GoToDestinationTileIndex!=null || army.GoToDestinationTurn!=null))return null;
        string head=FormattableString.Invariant($" Outpost check T{turn} F{m.SandboxFrame} O{m.SeatObservationSequence}: army {o.Army} at ({h.Column},{h.Row}). ");
        var sites=v.Settlements.Where(x=>x.TileIndex==pos || x.Column==h.Column && x.Row==h.Row).Take(2).ToArray();
        if(shown.State=="ArrivedWithoutSite")
        {
            if(sites.Length!=0 || land.SettlementGuid!=0 || land.SettlementCenterTileIndex!=-1 || land.Claimed!=false ||
               land.IsOwnedByCity==true || v.Settlements.Any(x=>x.MainTerritoryIndex==land.TerritoryIndex ||
                   x.AttachedTerritoryIndices?.Contains(land.TerritoryIndex)==true) ||
               MapIdentity.OwnCity(v,"outposts",out var ambiguous)!=null || ambiguous)return null;
            string route=active?"GoTo active. Do not repeat found_outpost.":"GoTo inactive. Founding unconfirmed.";
            return (active?"Active":"Inactive",head+route+" Recheck view_panel(tab=\"cities\",targetId=\"outposts\") before any site order.");
        }
        if(active || shown.State is not ("SettlementStarted" or "SiteObserved") ||
           sites is not [{Status:"Camp" or "BeingSettled",SettlementGuid:>0,CityFlags:"None"} site] ||
           site.TileIndex!=pos || site.Column!=h.Column || site.Row!=h.Row || site.FoundationTurn!=turn ||
           site.OriginalEmpireIndex!=-1 && site.OriginalEmpireIndex!=seat ||
           site.MainTerritoryIndex!=land.TerritoryIndex || land.SettlementGuid!=site.SettlementGuid ||
           v.Settlements.Any(s=>s!=site && (s.MainTerritoryIndex==land.TerritoryIndex ||
               s.AttachedTerritoryIndices?.Contains(land.TerritoryIndex)==true)) ||
           v.Map.ExploredTerritories.Any(x=>x!=land && x.SettlementGuid==site.SettlementGuid) ||
           land.SettlementCenterTileIndex!=pos || land.OwnerEmpireIndex!=seat || land.SettlementStatus!=site.Status ||
           land.Claimed!=true || land.IsOwnedByCity!=false || h.VisibleDistrictGuid is not >0 ||
           v.Map.ExploredHexTiles.Any(x=>x!=h && x.VisibilityState=="LiveVisible" &&
               x.VisibleDistrictGuid==h.VisibleDistrictGuid))return null;
        string observed=site.Status=="Camp"?"Own Camp":"Own BeingSettled (in progress)";
        return (site.Status,head+FormattableString.Invariant($"{observed}, cityId={site.SettlementGuid}. Cause unknown. Do not repeat found_outpost."));
    }
}
