using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// A cursor may be absent while the player is entitled to input. Report only
// positive sight from this player's filtered battle. A sight-only tile never
// authorizes a strategic map lookup, a movement claim, or a native order.
internal static class BattleCellGuidance
{
    private static BattleCompleteState? Current(EmpireCompleteHumanView v,ulong id,ulong? actor)
    {
        int seat=v.Meta.EmpireIndex;
        if (seat<0 || v.Meta.SandboxFrame<0 || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0 ||
            string.IsNullOrWhiteSpace(v.Meta.GameId) || string.IsNullOrWhiteSpace(v.Meta.LoadId) ||
            v.Map?.HexTilesIncluded!=true || v.Map.ExploredHexTiles==null || v.UnavailableSections is not {Count:0} ||
            TacticalRules.Find(v,id) is not {} b || !TacticalRules.IsOurPhase(b,seat) ||
            !BattleCellVisibility.Current(b,seat) || b.ViewerTurn.VisibleArenaTiles==null || b.Report.Units==null) return null;
        if (actor is {} who)
        {
            var rows=b.Report.Units.Where(x=>x!=null && x.BattleUnitGuid==who).Take(2).ToArray();
            if (rows is not [var u] || !TacticalRules.CanSelect(b,u,seat,"inspect") ||
                TacticalRules.Select(v,id,who,-1,"inspect")==null)return null;
        }
        return b;
    }

    private static bool BoundObservation(EmpireCompleteHumanView v,int seat,int turn) =>
        seat>=0 && turn>0 && v?.Meta is {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,
            SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m && m.EmpireIndex==seat && m.Turn==turn &&
        m.CapturedAtUtc!=default && !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        v.UnavailableSections is {Count:0};

    // No conclusion about a battle's outcome follows from a missing list entry.
    private static bool BoundList(EmpireCompleteHumanView v,int seat,int turn) =>
        BoundObservation(v,seat,turn) && v.Military?.ActiveBattles is {} list &&
        list.All(b=>b!=null && b.BattleGuid!=0) && list.Select(b=>b.BattleGuid).Distinct().Count()==list.Count;

    // Target and move pages already fail during this pause. Preserve that error,
    // and leave single-cell and roster reads on their existing observation paths.
    internal static ToolProcessOutcome? PausedList(EmpireCompleteHumanView v,int seat,int turn,string[] parts,string? page)
    {
        if (parts.Length!=5 || page!=null && page.Trim()!="1" ||
            !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var id) ||
            !ulong.TryParse(parts[3],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var actor) ||
            id==0 || actor==0 || !BoundObservation(v,seat,turn) || TacticalRules.Find(v,id) is not {} b ||
            !HumankindArena.CliHost.BattleTurnPause.Current(v,b) || b.Report.Warnings is not {Count:0} ||
            b.Report.Units is not {} rows || rows.Any(u=>u==null) ||
            rows.Where(u=>u.BattleUnitGuid==actor).Take(2).ToArray() is not [var unit] ||
            unit.EmpireIndex!=seat || unit.UnitGuid==0 || !unit.IsVisibleToViewer || unit.IsDead || unit.IsUndeployed ||
            unit.BattleUnitState!="Deployed" || rows.Count(u=>u.UnitGuid==unit.UnitGuid)!=1)return null;

        bool targets=parts[4].Equals("targets",StringComparison.OrdinalIgnoreCase);
        if (!targets && !parts[4].Equals("moves",StringComparison.OrdinalIgnoreCase))return null;
        string context=targets ? LiveBattleCellPanel.ObservedBattlePhaseContext(v,seat,turn,parts) : "";
        return new(false,$"ERROR [BattleCellUnavailable] (reason=wrong_phase) T{turn} battle {id} paused until next turn."+
            context+" No preview requested. No order sent.",new(),v,"BattleCellUnavailable","military");
    }

    // Acknowledgement has a public report but no unit input. Give the current
    // phase before the model retries a whole list of units on this same frame.
    internal static ToolProcessOutcome? RoundAcknowledgement(EmpireCompleteHumanView v,int seat,int turn,string[] parts)
    {
        if(parts.Length is not (5 or 6) || !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong id) || id==0 ||
            !ulong.TryParse(parts[3],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong actor) || actor==0 ||
            !BoundList(v,seat,turn) || TacticalRules.Find(v,id) is not {BattleState:BattlePhase.StateContenderRoundAcknowledge} b ||
            !BattleCellVisibility.Current(b,seat) || TacticalRules.IsOurPhase(b,seat) ||
            b.Report.Units==null || b.Report.Units.Any(x=>x==null) ||
            b.Report.Units.Where(x=>x.BattleUnitGuid==actor).Take(2).ToArray() is not [var u] ||
            u.EmpireIndex!=seat || !u.IsVisibleToViewer || u.UnitGuid==0 || u.IsDead || u.IsUndeployed || u.ViewerTurn==null)return null;
        static bool Coordinate(string s,int size)=>int.TryParse(s,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out int n) && n<size;
        if(parts.Length==5 ? !parts[4].Equals("targets",StringComparison.OrdinalIgnoreCase) :
            !Coordinate(parts[4],v.Meta.WorldWidth) || !Coordinate(parts[5],v.Meta.WorldHeight))return null;
        return new(false,$"ERROR [BattleCellUnavailable] (reason=wrong_phase) Battle {id} at F{v.Meta.SandboxFrame}."+
            LiveBattleCellPanel.ObservedBattlePhaseContext(v,seat,turn,parts)+
            $" This round is awaiting acknowledgement. Unit previews are closed for this battle on this frame. "+
            $"Recheck view_panel(tab=\"military\",targetId=\"battle:{id}:roster\") after the phase changes. "+
            "Use attack previews only in ContenderRound with input for your side. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    internal static ToolProcessOutcome? MissingTargets(EmpireCompleteHumanView v,int seat,int turn,ulong battle,string[] parts)
    {
        if(parts.Length!=5 || !BoundList(v,seat,turn) || v.Military.ActiveBattles.Any(b=>b.BattleGuid==battle) ||
            !parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) || !parts[4].Equals("targets",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[3],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var unit) ||
            unit==0)return null;
        return new(false,$"ERROR [BattleCellUnavailable] The selected battle is absent from your current list at F{v.Meta.SandboxFrame}. "+
            "(reason=selection_unconfirmed) Check view_panel(tab=\"military\") without targetId for current battles and available reports. "+
            "Use a listed battle's roster before another unit query. No preview requested. No order sent.",new(),v,"BattleCellUnavailable","military");
    }

    // Target lists require a combat input window. A roster can still list own units
    // during the automatic transition. Never inspect the requested unit or any cell here.
    internal static ToolProcessOutcome? RoundTransition(EmpireCompleteHumanView v,int seat,int turn,ulong id,string[] parts)
    {
        if (parts is not [_,_,var kind,var actor,var query] || !kind.Equals("unit",StringComparison.OrdinalIgnoreCase) ||
            !query.Equals("targets",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(actor,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var who) ||
            who==0 || !BoundObservation(v,seat,turn) || !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion) ||
            v.Map?.HexTilesIncluded!=true || TacticalRules.Find(v,id) is not {BattleState:BattlePhase.StateContenderRoundAcknowledge,
                NativeBattleIndex:null,ViewerBattleSlot:int slot,ViewerTurn:{PlayerControlEnabled:true,ForceAIControl:false}} b ||
            slot<0 || slot>=v.Military.ActiveBattles.Count || !ReferenceEquals(v.Military.ActiveBattles[slot],b) ||
            b.AttackerEmpireIndex==b.DefenderEmpireIndex || !BattleCellVisibility.Current(b,seat))return null;
        return new(false,$"ERROR [BattleCellUnavailable] Battle {id} F{v.Meta.SandboxFrame} is in ContenderRoundAcknowledge. "+
            "(reason=wrong_phase) No ack is needed. Skip all unit target previews for this battle until a fresh "+
            $"battle:{id}:roster shows ContenderRound and ActingSide=own. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    // Only combat selectors that already fail without a cursor belong here.
    // A bare unit or a single cell can still have a read-only observation.
    internal static ToolProcessOutcome? WaitingForInput(EmpireCompleteHumanView v,int seat,int turn,string[] parts,string? page)
    {
        if(parts.Length is not (5 or 7 or 9) ||
            page!=null && (!int.TryParse(page.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n<1) ||
            !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
            !BoundList(v,seat,turn) || v.Meta.BridgeVersion!="0.6.20" ||
            TacticalRules.Find(v,id) is not {NativeBattleIndex:null,ViewerBattleSlot:int slot,
                ViewerTurn:{PlayerControlEnabled:true,ForceAIControl:false}} b ||
            slot<0 || slot>=v.Military.ActiveBattles.Count || !ReferenceEquals(v.Military.ActiveBattles[slot],b) ||
            v.Military.ActiveBattles.Count(row=>row.ViewerBattleSlot==slot)!=1 ||
            b.AttackerEmpireIndex==b.DefenderEmpireIndex || !BattleCellVisibility.Current(b,seat) ||
            TacticalRules.IsOurPhase(b,seat))return null;

        bool transition=b.BattleState==BattlePhase.StateContenderRoundAcknowledge;
        if(!transition && (b.BattleState!=BattlePhase.StateContenderRound || b.EmpirePlayingIndex<0 ||
            b.EmpirePlayingIndex==seat || b.EmpirePlayingIndex!=b.AttackerEmpireIndex &&
            b.EmpirePlayingIndex!=b.DefenderEmpireIndex))return null;

        // Check only syntax. The phase says nothing about the selected unit or the cell.
        bool Is(int i,string word)=>parts[i].Equals(word,StringComparison.OrdinalIgnoreCase);
        bool Cell(int i)=>int.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out int x) &&
            int.TryParse(parts[i+1],NumberStyles.None,CultureInfo.InvariantCulture,out int y) &&
            x<v.Meta.WorldWidth && y<v.Meta.WorldHeight && (long)y*v.Meta.WorldWidth+x<=int.MaxValue;
        bool valid=Is(2,"attacks") ? parts.Length==5 && Cell(3) :
            Is(2,"unit") && ulong.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out var actor) &&
            actor>0 && (parts.Length switch
            {
                5 => Is(4,"moves") || !transition && Is(4,"targets"),
                7 => Is(6,"approaches") && Cell(4),
                9 => Is(6,"via") && Cell(4) && Cell(7),
                _ => false
            });
        if(!valid)return null;
        string phase=transition ? "The game is advancing the round. No ack is needed." : "Another participant is acting.";
        return new(false,$"ERROR [BattleCellUnavailable] (reason=wrong_phase) F{v.Meta.SandboxFrame}."+
            LiveBattleCellPanel.ObservedBattlePhaseContext(v,seat,turn,parts)+
            $" {phase} No unit input now. Check battle:{id}:roster after control changes. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    private static BattleReportUnitDto? OwnUnit(BattleCompleteState b,int seat,ulong who,int width)
    {
        if(b.Report.Units.Where(u=>u?.BattleUnitGuid==who).Take(2).ToArray() is not [var actor] ||
            actor.UnitGuid==0 || actor.BattleUnitState!="Deployed" || actor.EmpireIndex!=seat ||
            actor.Column!=actor.TileIndex%width || actor.Row!=actor.TileIndex/width ||
            TacticalRules.UnitAt(b,actor.TileIndex)!=actor ||
            b.Report.Units.Count(u=>u?.EmpireIndex==seat && u.UnitGuid==actor.UnitGuid)!=1 ||
            b.BattleUnits?.Where(u=>u!=null && u.IsVisibleToViewer && !u.IsDead &&
                (u.TileIndex==actor.TileIndex || u.OwnBattleUnitGuid==who)).Take(2).ToArray() is not [var marker] ||
            marker.EmpireIndex!=seat || marker.OwnBattleUnitGuid!=who || marker.TileIndex!=actor.TileIndex ||
            marker.Column!=actor.Column || marker.Row!=actor.Row)return null;
        return actor;
    }

    internal static ToolProcessOutcome? NoTargetMenu(EmpireCompleteHumanView v,int seat,int turn,ulong id,ulong who)
    {
        if(!BoundList(v,seat,turn) || Current(v,id,who) is not {BattleState:"ContenderRound"} b ||
            OwnUnit(b,seat,who,v.Meta.WorldWidth) is not {} actor || actor.ViewerTurn?.IsBreachUnit!=false ||
            (actor.CanAttack!=false && actor.ViewerTurn.CannotAttackUnits!=true))return null;
        return new(false,$"ERROR [BattleCellUnavailable] This unit has no attack preview in :targets at F{v.Meta.SandboxFrame}. "+
            $"(reason=selection_unconfirmed) Check battle:{id}:roster for current options. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    // Capture the same read-only choice and actor on each side of the await.
    internal static (BattleCellRequest Selection,ulong Unit,ulong Army)? ViaChoice(
        EmpireCompleteHumanView v,int seat,int turn,ulong id,ulong who,int tile,int via,BattleCellRequest sent)
    {
        bool SingleSight(BattleCompleteState b,int pos)
        {
            if(b.ViewerTurn.BattleSightOnly is not {} battleSight || b.ViewerTurn.VisibleArenaTiles==null)return false;
            int local=battleSight.Count(t=>t==pos);
            var rows=v.Map.ExploredHexTiles.Where(h=>h?.TileIndex==pos).Take(2).ToArray();
            return b.ViewerTurn.VisibleArenaTiles.Count(t=>t==pos)+local==1 && rows.Length<=1 &&
                rows.All(h=>h.Column==pos%v.Meta.WorldWidth && h.Row==pos/v.Meta.WorldWidth) &&
                (local==1 ? !rows.Any(h=>h.VisibilityState=="LiveVisible") : rows is [{VisibilityState:"LiveVisible"}]);
        }
        if(BoundList(v,seat,turn) && Current(v,id,who) is {BattleState:"ContenderRound"} b &&
            b.ViewerTurn.BattleSightOnly!=null && SingleSight(b,tile) && SingleSight(b,via) &&
            b.BattleUnits?.Where(u=>u?.TileIndex==tile && u.IsVisibleToViewer && !u.IsDead).Take(2).ToArray() is [var contact] &&
            contact.Column==tile%v.Meta.WorldWidth && contact.Row==tile/v.Meta.WorldWidth &&
            TacticalRules.Select(v,id,who,tile,"inspect",0,via) is {} linked && TacticalRules.Same(sent,linked) &&
            TacticalRules.Select(v,id,who,tile,"inspect") is {} open && TacticalRules.VisibleAttackTarget(v,open) &&
            OwnUnit(b,seat,who,v.Meta.WorldWidth) is {} own && own.ViewerTurn?.CannotAttackUnits==false &&
            TacticalRules.CanSelect(b,own,seat,TacticalRules.MoveAttack) && open.Target.StartsWith("visible:",StringComparison.Ordinal))
            return (linked,own.UnitGuid,own.ArmyGuid);
        return null;
    }

    // An unusable answer cannot identify a hidden obstacle or path failure.
    internal static ToolProcessOutcome ViaUnavailable(EmpireCompleteHumanView v,int seat,int turn,ulong id,ulong who,
        int tile,int via,BattleCellRequest sent,(BattleCellRequest Selection,ulong Unit,ulong Army)? before,bool stable)
    {
        string next="Refresh view_panel(tab=\"military\") for current battles.";
        if(stable && before is {} prior && ViaChoice(v,seat,turn,id,who,tile,via,sent) is {} now &&
            (prior.Unit,prior.Army)==(now.Unit,now.Army) && TacticalRules.Same(prior.Selection,now.Selection))
        {
            int width=v.Meta.WorldWidth;
            string target=$"battle:{id}:unit:{who}:{tile%width}:{tile/width}";
            next=$"Read {target} without :via to request the default cursor. "+
                $"Use {target}:approaches to check observed edges for melee options.";
        }
        return new(false,"ERROR [BattleCellUnavailable] (reason=no_usable_cursor) No verified preview returned for this :via selection. "+
            "The path and cause are unknown. "+next+" Do not repeat the same :via selection on this frame. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    // Order by world y, then x. Never fill gaps, merge across a wrap or
    // infer cells from the outline of the arena. Do not print partial bands.
    private static string Bands(EmpireCompleteHumanView v,BattleCompleteState b)
    {
        int width=v.Meta.WorldWidth;
        var tiles=b.ViewerTurn.VisibleArenaTiles.Concat(b.ViewerTurn.BattleSightOnly ?? [])
            .Distinct().Where(t=>TacticalRules.LiveCell(v,b,t)).Order().GroupBy(t=>t/width);
        var rows=new List<string>();
        foreach(var group in tiles)
        {
            var bands=new List<string>();
            int first=-1,last=-1;
            void Flush(){if(first>=0)bands.Add(first==last?$"{first}":$"{first}-{last}");}
            foreach(int cell in group)
            {
                int x=cell%width;
                if(first<0 || x!=last+1){Flush();first=x;}
                last=x;
            }
            Flush();
            rows.Add($"y{group.Key} x{string.Join(",",bands)}");
        }
        string cells=string.Join(" | ",rows);
        if (cells.Length==0 || cells.Length>510)return $"Refresh battle:{b.BattleGuid}:terrain for observed cells.";
        return $"Sight only F{v.Meta.SandboxFrame}, inclusive x per y (world map or battlefield). Check contacts and moves separately. {cells}";
    }

    // Rejecting a single cursor request says nothing by itself about whose
    // turn it is. Only an identified participant with a current, explicit
    // phase observation can receive a phase-specific reason.
    internal static bool OutsideInput(EmpireCompleteHumanView v,int seat,int turn,string[] parts)
    {
        if(v?.Meta is not {} m || seat<0 || m.Turn!=turn || m.EmpireIndex!=seat || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || parts is not {Length:>=2} ||
            !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(parts[1],System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out ulong id) || id==0 ||
            TacticalRules.Find(v,id) is not {} b || !TacticalGuard.Participant(b,seat) ||
            b.ViewerTurn is not {OwnContenderVerified:true} t || t.EmpireIndex!=seat || t.BattleState!=b.BattleState ||
            TacticalRules.IsOurPhase(b,seat))return false;
        if(b.BattleState is "Confirmation" or "Result" or "Siege")return true;
        if(!BattleCellVisibility.Current(b,seat))return false;
        return b.BattleState=="Deployment" && t.DeploymentReady==true ||
            b.BattleState=="ContenderRound" && b.EmpirePlayingIndex>=0 && b.EmpirePlayingIndex!=seat;
    }

    // Both callers already verified the battle, participant phase and active seat.
    // Require a bound player projection before specializing the existing refusal.
    internal static bool BoundDeployment(EmpireCompleteHumanView v,BattleCompleteState b) =>
        b.BattleState=="Deployment" && v.Meta.BridgeVersion=="0.6.20" &&
        BoundObservation(v,v.Meta.EmpireIndex,v.Meta.Turn) && v.Meta.EmpireIndex<v.Meta.NumberOfMajorEmpires &&
        b.ViewerTurn.AutoDeploy==false && DeploymentEndChecks.OwnParticipant(b,v.Meta.EmpireIndex) &&
        !b.NativeBattleIndex.HasValue && b.ViewerBattleSlot is int slot && slot>=0 &&
        slot<v.Military.ActiveBattles.Count && ReferenceEquals(v.Military.ActiveBattles[slot],b) &&
        b.Report?.Warnings is {Count:0} && b.Report.Units is {Count:>0} && !b.Report.Units.Any(u=>u==null) &&
        v.Map?.HexTilesIncluded==true && v.Map.ExploredHexTiles!=null && !v.Map.ExploredHexTiles.Any(h=>h==null);

    internal static ToolProcessOutcome? Unconfirmed(EmpireCompleteHumanView v,ulong id,ulong actor,int tile,
        int? via,bool needOpponent)
    {
        if(tile<0 || Current(v,id,actor) is not {} b || !TacticalRules.LiveCell(v,b,tile) ||
            via is int other && !TacticalRules.LiveCell(v,b,other))return null;
        // Do not diagnose occupancy from partial or contradictory views. The
        // player can see the terrain without detecting a unit on that cell.
        string hint=BoundDeployment(v,b)
            ? (DeploymentMenu.Missing(v,b,b.Report.Units.First(u=>u.BattleUnitGuid==actor).TileIndex)
                ?? $"Check battle:{id}:roster for placement.")+" Attack previews require your combat round."
            : needOpponent
            ? $"A visible attack or approach target could not be confirmed. Check battle:{id}:targets."
            : $"Terrain alone cannot confirm a target or a move. Check battle:{id}:unit:{actor} for move candidates or battle:{id}:targets for visible contacts.";
        int width=v.Meta.WorldWidth;
        return new(false,$"ERROR [BattleCellUnavailable] Battle {id} {b.BattleState} F{v.Meta.SandboxFrame}. "+
            $"Your side has input. Unit {actor}, selected cell ({tile%width},{tile/width}). {hint} "+
            "(reason=selection_unconfirmed) Do not repeat the same selector until the view changes. No preview requested. No order sent.",
            new(),v,"BattleCellUnavailable","military");
    }

    internal static string Preview(EmpireCompleteHumanView v,ulong id,ulong actor)=>
        Current(v,id,actor) is {} b?Bands(v,b):"";

    internal static ToolProcessOutcome? Denied(EmpireCompleteHumanView v,ulong id,ulong? actor,int tile,
        int? via=null,bool contactOnly=false)
    {
        if (tile<0 || Current(v,id,actor) is not {} b)return null;
        int width=v.Meta.WorldWidth;
        bool target=TacticalRules.LiveCell(v,b,tile);
        bool approach=target && via is int other && !TacticalRules.LiveCell(v,b,other);
        if (target && !approach && !contactOnly)return null;
        int pos=approach ? via!.Value : tile;
        string problem=target && !approach
            ? "No visible opposing contact confirmed here. (reason=no_visible_contact)"
            : "Outside currently confirmed battlefield sight (OutOfSight/not LiveVisible). (reason=cell_not_visible)";
        if ((!target || approach) && TacticalRules.SightScope(v,b,pos) is {Length:>0} scope)
            problem=scope+" (reason=cell_not_visible)";
        else if (!target && actor.HasValue && !contactOnly && !via.HasValue &&
                 b.BattleState=="ContenderRound" && BoundObservation(v,v.Meta.EmpireIndex,v.Meta.Turn))
            problem="Outside currently confirmed battlefield sight. (reason=cell_not_visible) "+
                "An earlier preview, including deployment, cannot confirm this cell now. Attack line of sight was not checked.";
        string tag=approach?"approach":"target";
        string seq=v.Meta.SeatObservationSequence is {} obs?$" SeatObsSeq={obs}.":"";
        string prefix=$"ERROR [BattleCellUnavailable] Battle {id} {b.BattleState} F{v.Meta.SandboxFrame}.{seq} "+
            $"Selected {tag} ({pos%width},{pos/width}). {problem} ";
        const string stop="Do not repeat the same selector until the view changes. No preview requested. No order sent.";
        // The unqualified unit selector reads the group's area. Sight bands are not placement options.
        if (!target && via==null && !contactOnly && actor is {} unit && BoundDeployment(v,b) &&
            b.Report.Units.FirstOrDefault(u=>u.BattleUnitGuid==unit) is {} own)
        {
            if (DeploymentMenu.Missing(v,b,own.TileIndex) is {} reason)
                return new(false,prefix+reason+" "+stop+"\n"+Bands(v,b),new(),v,"BattleCellUnavailable","military");
            if (b.ViewerTurn.ViewerDeploymentTiles is {Count:>0} && own is {BattleUnitState:"Deployed",UnitGuid:>0} &&
                own.Column==own.TileIndex%width && own.Row==own.TileIndex/width &&
                TacticalRules.LiveCell(v,b,own.TileIndex) && TacticalRules.UnitAt(b,own.TileIndex)==own &&
                b.Report.Units.Count(u=>u.UnitGuid==own.UnitGuid)==1)
                return new(false,prefix+$"Check battle:{id}:unit:{unit} for your visible deployment area. "+
                    "Inspect a listed cell for a move or swap. Sight alone does not confirm placement. "+stop,
                    new(),v,"BattleCellUnavailable","military");
        }
        string choice=actor.HasValue?$"battle:{id}:unit:{actor} for move candidates":$"battle:{id}:targets for visible contacts";
        return new(false,prefix+$"Check {choice}. "+stop+"\n"+
            Bands(v,b),new(),v,"BattleCellUnavailable","military");
    }
}
