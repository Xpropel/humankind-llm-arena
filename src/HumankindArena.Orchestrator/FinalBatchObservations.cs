using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>A seat can issue a verified action alongside end_turn. In that case there
/// is no following completion in this turn. Bind its receipt to that exact call.</summary>
internal sealed class FinalBatchObservations
{
    long current;
    string? game,load;
    private readonly List<(FinalToolObservation Row,ulong Owner,long? Observation,DateTimeOffset At)> facts=[];

    public void Observe(long sequence,int seat,int turn,string? name,EmpireCompleteHumanView? input,ToolProcessOutcome outcome)
    {
        if(sequence<=0 || sequence<current)return;
        if(sequence!=current){current=sequence;facts.Clear();game=null;load=null;}
        var before=input?.Meta;var v=outcome.UpdatedView;var after=v?.Meta;
        bool partialCity=!outcome.Succeeded && name=="city_queue" && outcome.ErrorCode=="PlacementUnverified" &&
            outcome.UnsubmittedSites is {Length:>0};
        if((!outcome.Succeeded && !partialCity) || before==null || after==null || !PlayerViewBoundary.SameFrameScope(input,v) ||
            before.Turn!=turn || before.EmpireIndex!=seat || before.SandboxFrame<0 ||
            after.SandboxFrame<=before.SandboxFrame || before.BridgeVersion!=after.BridgeVersion ||
            string.IsNullOrWhiteSpace(before.GameId) || string.IsNullOrWhiteSpace(before.LoadId) ||
            input?.UnavailableSections?.Count!=0 || v?.UnavailableSections?.Count!=0 ||
            name==null || !TurnToolCatalog.AllSpecs.TryGetValue(name,out var spec) ||
            spec.Cardinality is ToolCardinalityKind.ReadOnlyInspection or ToolCardinalityKind.OncePerTurnTerminal ||
            spec.Name is "save_notes" or "send_message" or "send_feedback" or "read_manual")return;
        var rows=outcome.AuditedActions;
        if(rows.Count==0 || rows.Any(x=>string.IsNullOrWhiteSpace(x.Cmd?.ActionId) || x.Res?.ActionId!=x.Cmd.ActionId ||
            x.Cmd.ActionType!=x.Res.ActionType || OrderAudit.Kind(x.Res)!=OrderAudit.Applied || !x.Res.Succeeded ||
            x.Res.IsTimeout || x.Res.PostOrderResponseValue!=1 || x.Res.PostOrderResponse!="Valid" ||
            x.Res.OrderResponse!="Valid" || x.Res.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(x.Res.FailureCode)) ||
            rows.Select(x=>x.Cmd.ActionId).Distinct(StringComparer.Ordinal).Count()!=rows.Count)return;
        ulong? evt=null;int? choice=null;
        if(spec.Name=="resolve_event" && rows.Count==1 && rows[0].Cmd.ActionType=="choose_narrative_event" &&
           rows[0].Res.OrderType=="OrderMakeNarrativeEventChoice" && rows[0].Cmd.Parameters is {} p &&
           ulong.TryParse(p.GetValueOrDefault("eventGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var eventGuid) &&
           int.TryParse(p.GetValueOrDefault("choiceIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var selected) &&
           eventGuid!=0 && selected>=0){evt=eventGuid;choice=selected;}
        if(facts.Count>0 && (game!=after.GameId || load!=after.LoadId))return;
        game=after.GameId;load=after.LoadId;
        var fact=new FinalToolObservation(turn,seat,after.SandboxFrame,spec.Name,rows.Count,evt,choice);
        var recorded=spec.Name is "city_queue" or "research_queue"
            ?LastQueueChanges.From(fact,rows,input!,v!)
            :AddResult(fact,rows[0].Cmd,rows[0].Res,input!,v!);
        if(spec.Name=="diplomacy" && rows.Count==1 && string.IsNullOrEmpty(outcome.ErrorCode) &&
            outcome.Feedback=="SUCCESS: "+rows[0].Res.VerificationMessage)
            recorded=InformationOffer(recorded,rows[0].Cmd,rows[0].Res,input!,v!);
        if(spec.Name=="auto_explore" && rows.Count==1 && string.IsNullOrEmpty(outcome.ErrorCode))
            recorded=ExploreChange(recorded,rows[0].Cmd,rows[0].Res,input!,v!,outcome);
        if(partialCity){
            if(recorded.QueueChanges==null || recorded.OriginalSlot!=null ||
                rows.Any(pair=>pair.Cmd.ActionType!="enqueue_construction"))return;
            recorded=recorded with{QueueStop=outcome.ErrorCode,NotSubmitted=outcome.UnsubmittedSites};
        }
        facts.Add((recorded,after.EmpireGuid,after.SeatObservationSequence,after.CapturedAtUtc));
    }

    // The shared checks above bind the action ID, native verdict, player, load, turn and advancing frame.
    // Only a plain, stationary toggle qualifies. Wake-only effects and extra warnings keep the old summary.
    private static FinalToolObservation ExploreChange(FinalToolObservation row,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView input,EmpireCompleteHumanView result,ToolProcessOutcome outcome)
    {
        var a=input.Meta;var b=result.Meta;
        if(a.BridgeVersion!="0.6.20" || !a.IsAlive || !b.IsAlive || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
           a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid || row.Turn<=0 || row.Seat>=a.NumberOfMajorEmpires ||
           a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || a.SeatObservationSequence is not >0 ||
           !(b.SeatObservationSequence>a.SeatObservationSequence) || a.CapturedAtUtc==default ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc<=a.CapturedAtUtc ||
           cmd.ActionType!="toggle_auto_explore" || ticket.OrderType!="OrderToggleAutoExplore" ||
           outcome.ReadAlert!=null || outcome.TurnAlert!=null || ticket.ValidationReadings is {Count:>0} ||
           ticket.ValidationFrame.HasValue || !string.IsNullOrEmpty(ticket.ValidationStatus) ||
           cmd.Parameters is not {Count:2} p || p.Keys.Any(k=>k is not ("armyGuid" or "enabled")) ||
           !ulong.TryParse(p["armyGuid"],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           id==0 || p["armyGuid"]!=id.ToString(CultureInfo.InvariantCulture) || p["enabled"] is not ("true" or "false") ||
           outcome.TargetKey!=$"auto_explore:{p["armyGuid"]}:{p["enabled"]}" ||
           FieldIdentity.Army(input,id) is not {IsAutoExplore:bool was} first ||
           FieldIdentity.Army(result,id) is not {IsAutoExplore:bool now} last ||
           was==now || now!=(p["enabled"]=="true") || first.TileIndex!=last.TileIndex ||
           first.TerritoryIndex!=last.TerritoryIndex || Members(input,first) is not {} old ||
           Members(result,last) is not {} current || !old.SequenceEqual(current))return row;

        string expected=$"Army `{id}` AutoExplore=`{now}` @ `({last.Column},{last.Row})` Terr#{last.TerritoryIndex}. "+
            $"Setting {was} -> {now} (F{a.SandboxFrame} -> F{b.SandboxFrame}). "+
            "No displacement observed between these readings. This confirms the setting only. Check movement separately.";
        if(ticket.VerificationMessage!=expected || outcome.Feedback!="SUCCESS: "+expected)return row;
        return row with{ArmyId=id,Exploration=new(row.Turn,row.Seat,row.Frame,id,was,now)};

        static ulong[]? Members(EmpireCompleteHumanView view,ArmyCompleteState army)
        {
            var side=view.Military;int w=view.Meta.WorldWidth;
            if(w<=0 || view.Meta.WorldHeight<=0 || army.TerritoryIndex<0 || army.OwnCondition?.OwnRosterVerified!=true ||
               army.Units is not {Count:>0} || army.Units.Count!=army.UnitsTotalCount ||
               side.OwnArmyCount!=side.OwnArmies.Count || side.OwnArmiesTotalCount!=side.OwnArmies.Count ||
               FormationRoster.Select(view,false,army.ArmyGuid) is not {} formation ||
               army.Column!=army.TileIndex%w || army.Row!=army.TileIndex/w ||
               view.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} ||
               view.Map.TotalWorldTiles!=(long)w*view.Meta.WorldHeight || view.Map.ExploredTileCount!=cells.Count)return null;
            // Require a single tile, coordinate and army marker to identify the same visible cell.
            int found=0;
            foreach(var cell in cells){
                if(cell==null)return null;
                bool here=cell.TileIndex==army.TileIndex;
                if(here!=(cell.Column==army.Column && cell.Row==army.Row) || here!=(cell.VisibleArmyGuid==army.ArmyGuid))return null;
                if(!here)continue;
                if(++found>1 || cell.VisibilityState!="LiveVisible" || cell.TerritoryIndex!=army.TerritoryIndex)return null;
            }
            if(found!=1 || side.VisibleForeignArmies?.Any(x=>x==null || x.ArmyGuid==army.ArmyGuid ||
                   x.TileIndex==army.TileIndex || x.Column==army.Column && x.Row==army.Row)!=false ||
               side.OwnArmies.Any(x=>x==null || x.OwnerEmpireIndex!=view.Meta.EmpireIndex || x.ArmyGuid==0 ||
                   x!=army && (x.TileIndex==army.TileIndex || x.Column==army.Column && x.Row==army.Row || x.Units==null ||
                   x.Units.Any(u=>u?.UnitGuid is not >0 || formation.Units.Contains(u.UnitGuid.Value)))) ||
               side.OwnSquadrons?.Any(s=>s?.Units==null || s.SquadronGuid==army.ArmyGuid ||
                   s.Units.Any(u=>u?.UnitGuid is not >0 || formation.Units.Contains(u.UnitGuid.Value)))!=false)return null;
            return formation.Units;
        }
    }
    // The same approved human-facing pending terms must still be available.
    // Retain only the peer and levels from the observation. Never replay text.
    private static FinalToolObservation InformationOffer(FinalToolObservation fact,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView input,EmpireCompleteHumanView result)
    {
        const string op="ProposeInformationAgreement";
        var a=input.Meta;var b=result.Meta;
        if(fact.Verified!=1 || fact.Tool!="diplomacy" || fact.Turn!=a.Turn || fact.Seat!=a.EmpireIndex || fact.Frame!=b.SandboxFrame ||
            a.WorldSeed.HasValue || b.WorldSeed.HasValue || a.EmpireGuid is not >0 || b.EmpireGuid!=a.EmpireGuid ||
            a.SeatObservationSequence is not >0 || !(b.SeatObservationSequence>a.SeatObservationSequence) ||
            a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
            cmd.ActionType!="diplomatic_action" || ticket.OrderType!="OrderDiplomaticAction" ||
            cmd.Parameters is not {Count:2} p || p.Keys.Any(k=>k is not ("action" or "otherEmpireIndex")) ||
            p.GetValueOrDefault("action")!=op ||
            !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
            p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
            PendingAgreementLevel.SentTerms(input,result,peer,op) is not {Length:>0} terms)return fact;
        var relation=input.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==peer);
        string state=relation.DiplomaticState;
        string message=$"Confirmed {op} with E{peer}. State {state} -> {state}. Your proposal is awaiting their reply."+terms;
        if(message!=ticket.VerificationMessage)return fact;
        var pending=new PriorInformationOffer(fact.Turn,fact.Seat,fact.Frame,a.NumberOfMajorEmpires,peer,
            relation.CurrentLevels.Information,relation.NextLevels.Information);
        return pending.Detail(fact).Length>0 ? fact with{InformationOffer=pending} : fact;
    }
    private static FinalToolObservation AddResult(FinalToolObservation row,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView input,EmpireCompleteHumanView result)
    {
        if(row.Verified!=1 || cmd.Parameters==null || row.Tool is not ("advance_era" or "culture_transition" or "move_army" or "city_workers" or "city_admin") ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(input,0,6,20))return row;
        if(row.Tool=="city_workers")return PriorWorkers.Observe(row,cmd,ticket,input,result);
        if(row.Tool=="city_admin")
            return SimulationOrderToolHandler.ClosingExpert(row,cmd,ticket,input,result);
        if(row.Tool=="move_army"){
            if(cmd.ActionType!="move_army" || ticket.OrderType!="OrderGoTo" ||
                !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile))return row;
            var start=FieldOperationRules.Army(input,id);var finish=FieldOperationRules.Army(result,id);
            int width=result.Meta.WorldWidth;
            if(id==0 || start==null || finish==null || width<=0 || !SimulationOrderToolHandler.MovementCellsMatch(
                input.Meta,result.Meta,start,finish,tile) ||
                finish.TileIndex!=tile && (finish.GoToDestinationTileIndex!=tile || finish.OwnCondition?.HasGoToAction!=true))
                return row;
            return row with {ArmyId=id,ObservedX=finish.Column,ObservedY=finish.Row,TargetX=tile%width,TargetY=tile/width};
        }
        bool adjust=row.Tool=="culture_transition";
        if(adjust ? cmd.ActionType is not ("confirm_culture_change" or "cancel_culture_change"):
            cmd.ActionType is not ("evolve_culture" or "adopt_culture" or "transcend_culture"))return row;
        string? target=cmd.Parameters.GetValueOrDefault(adjust?"expectedCulture":"factionName");
        if(target is not {Length:>16 and <=96} || !target.StartsWith("Civilization_Era",StringComparison.Ordinal) ||
            !target.All(c=>c=='_' || char.IsAsciiLetterOrDigit(c)))return row;
        var before=input.EraAndCulture;var now=result.EraAndCulture;
        if(before==null || now==null || before.CurrentEraIndex!=now.CurrentEraIndex ||
            before.CurrentFactionName!=now.CurrentFactionName || string.IsNullOrEmpty(before.CurrentFactionName))return row;
        bool Matches(EraAndCultureState x,string name,bool selected,bool confirmed)=>x.NextFactionName==name &&
            x.HasChosenNextFaction==selected && x.IsNextFactionConfirmed==confirmed && x.NextFactionChoice is {} card &&
            card.NextFactionName==name && card.IsChosen==selected && card.IsConfirmed==confirmed;
        if(!Matches(before,adjust?target:"",adjust,false))return row;
        if(cmd.ActionType=="cancel_culture_change")
            return ticket.OrderType=="OrderCancelChangeFaction" && Matches(now,"",false,false)
                ? row with{NextCulture=target,Selection="cleared"}:row;
        bool confirm=true;
        if(adjust ? ticket.OrderType!="OrderConfirmChangeFaction":
            ticket.OrderType!="OrderChangeFaction" || !bool.TryParse(cmd.Parameters.GetValueOrDefault("confirm"),out confirm))return row;
        return Matches(now,target,true,confirm)?row with {NextCulture=target,Selection=confirm?"confirmed":"reserved"}:row;
    }
    public FinalToolObservation[] For(long sequence,EmpireCompleteHumanView view)
    {
        if(sequence!=current || sequence<=0 || view?.Meta is not {} m || m.GameId!=game || m.LoadId!=load)return [];
        // A closing view must be the same reading or a later one. Never borrow its setting.
        return facts.Where(x=>x.Row.Turn==m.Turn && x.Row.Seat==m.EmpireIndex && x.Row.Frame<=m.SandboxFrame)
            .Select(x=>x.Row.Exploration==null || m.IsAlive && m.WorldSeed==null && m.EmpireGuid==x.Owner &&
                m.BridgeVersion=="0.6.20" && m.CapturedAtUtc.Offset==TimeSpan.Zero && view.UnavailableSections is {Count:0} &&
                (m.SandboxFrame==x.Row.Frame && m.SeatObservationSequence==x.Observation && m.CapturedAtUtc==x.At ||
                 m.SeatObservationSequence>x.Observation && m.CapturedAtUtc>x.At)
                ? x.Row : x.Row with{ArmyId=null,Exploration=null}).ToArray();
    }
}
