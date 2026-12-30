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
    private readonly List<FinalToolObservation> facts=[];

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
        if(partialCity){
            if(recorded.QueueChanges==null || recorded.OriginalSlot!=null ||
                rows.Any(pair=>pair.Cmd.ActionType!="enqueue_construction"))return;
            recorded=recorded with{QueueStop=outcome.ErrorCode,NotSubmitted=outcome.UnsubmittedSites};
        }
        facts.Add(recorded);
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
    public FinalToolObservation[] For(long sequence,EmpireCompleteHumanView view) =>
        sequence==current && sequence>0 && view?.Meta is {} m && m.GameId==game && m.LoadId==load
            ? facts.Where(row=>row.Turn==m.Turn && row.Seat==m.EmpireIndex && row.Frame<=m.SandboxFrame).ToArray()
            : [];
}
