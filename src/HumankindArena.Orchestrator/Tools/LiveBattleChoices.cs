using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Reuse the same player cursor as a single-cell inspection. Both axes of this
// menu are restricted to the current participant report. It never scans fog,
// ranks moves or accesses another player's session.
internal static class LiveBattleChoices
{
    internal const int Size = BattleScopeGuard.MaxBattleCellBatchSize;

    // Missing estimates can also reflect an unavailable or unbound forecast.
    internal const string ForecastSightRule =
        "Unit forecasts require live battle sight on all adjacent arena hexes around the attack origin and target. " +
        "For walls, this check applies only around the origin.";

    // The move and attack lists retain one slot per request even without a complete batch.
    internal static async Task<BattleCellResult?[]> InspectPageAsync(BattleCellRequest[] page,
        Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>> inspect,CancellationToken ct,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? inspectBatch=null) =>
        await TryInspectPageAsync(page,inspect,ct,inspectBatch) ?? new BattleCellResult?[page.Length];

    // Start this page's independent, read-only cursors together. SnapshotSyncHook
    // can publish one immutable capture to simultaneous fresh readers. Each cursor
    // still binds its own seat, target and path at dispatch and after the read.
    // No page, request or result is retained across calls.
    internal static async Task<BattleCellResult?[]?> TryInspectPageAsync(BattleCellRequest[] page,
        Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>> inspect,CancellationToken ct,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? inspectBatch=null)
    {
        ct.ThrowIfCancellationRequested();
        if (page.Length>Size)throw new ArgumentOutOfRangeException(nameof(page));
        if (page.Length==0)return Array.Empty<BattleCellResult?>();
        if (inspectBatch!=null && page.Length>1)
        {
            var batch=await inspectBatch(page,ct);
            ct.ThrowIfCancellationRequested();
            // A complete reply may still have no verifiable individual result.
            if (batch==null || batch.Length!=page.Length)return null;
            var verified=new BattleCellResult?[page.Length];
            for (int i=0;i<page.Length;i++)
            {
                var item=batch[i];
                verified[i]=item!=null && TacticalRules.Same(page[i],item.Selection) ? item : null;
            }
            return verified;
        }
        var answers=await Task.WhenAll(page.Select(async q=>
        {
            ct.ThrowIfCancellationRequested();
            return await inspect(q,ct);
        }));
        ct.ThrowIfCancellationRequested();
        return answers;
    }

    internal static string Value(float? value)=>value?.ToString("R",CultureInfo.InvariantCulture)??"unknown";

    // The same validated cursor already contains the primary pair's path
    // and retaliation. Render it in this row without fetching a second cursor.
    internal static void AppendPair(StringBuilder text,BattleCellRequest q,BattleCellResult a,int width)
    {
        string Cell(int pos)=>$"({pos%width},{pos/width})";
        if (a.Path.Count>0)text.Append(" | path ").AppendJoin(" → ",a.Path.Select(Cell));
        if (a.OutOfSight==false)text.Append(" | OutOfSight=false (ranged preview, no melee approach needed)");
        if (a.PenultimateTileIndex is int via && !q.PenultimateTileIndex.HasValue)
            text.Append(" | engine approach ").Append(Cell(via));
        if (a.Forecast is not {} f)
        {
            text.Append(" | no pair estimate");
            return;
        }
        text.Append(" | engine damage ").Append(Value(f.DamageMin)).Append('–').Append(Value(f.DamageMax));
        if (!f.TargetIsFortification)
        {
            text.Append(" | retaliation ");
            if (f.ResponseMin.HasValue)text.Append(Value(f.ResponseMin)).Append('–').Append(Value(f.ResponseMax));
            else text.Append("unknown");
        }
        if (f.OwnStrength.HasValue || f.ContactStrength.HasValue)
            text.Append(" | strength own ").Append(Value(f.OwnStrength))
                .Append(f.TargetIsFortification?" / wall ":" / visible ").Append(Value(f.ContactStrength));
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView v,int seat,int turn,
        string[] parts,string? page,Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>>? inspect,CancellationToken ct,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>>? inspectBatch=null)
    {
        string phaseContext = LiveBattleCellPanel.ObservedBattlePhaseContext(v, seat, turn, parts);
        string ContextReason()=>BattleCellGuidance.OutsideInput(v,seat,turn,parts)
            ? "(reason=wrong_phase)" : "(reason=selection_unconfirmed)";
        ToolProcessOutcome Bad(string code="BattleCellUnavailable")=>new(false,
            $"ERROR [{code}] Select a visible opposing cell or one deployed unit in your current battle round." +
            (code == "BattleCellUnavailable" ? phaseContext + " " + ContextReason() + " Do not repeat this same query on this same frame;" : "") + " No order sent.",
            new(),v,code,"military");
        if (parts.Length!=5 || !parts[0].Equals("battle",StringComparison.OrdinalIgnoreCase) || inspect==null ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id==0 ||
            seat<0 || v.Meta.EmpireIndex!=seat || v.Meta.Turn!=turn)return Bad();
        if (TacticalRules.Find(v,id) is not {} b)
            return BattleCellGuidance.MissingTargets(v,seat,turn,id,parts) ?? Bad();
        if (b.BattleState=="ContenderRoundAcknowledge")
            return BattleCellGuidance.RoundTransition(v,seat,turn,id,parts) ?? Bad();
        if (b.BattleState!="ContenderRound" ||
            !TacticalRules.IsOurPhase(b,seat) || b.Report?.Available!=true || b.Report.RoundCount!=b.CurrentRound ||
            b.Report.Units==null || v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0)return Bad();
        bool byUnit=parts[2].Equals("unit",StringComparison.OrdinalIgnoreCase) &&
            parts[4].Equals("targets",StringComparison.OrdinalIgnoreCase);
        var visible=TacticalRules.VisibleOpponents(v,b).Select(u=>u.TileIndex)
            .Concat(b.ViewerTurn.VisibleFortifications.Where(w=>w.EmpireIndex!=seat && w.HealthRatio>0 && w.Visible(v,b))
                .Select(w=>w.TileIndex)).Distinct().Order().ToArray();
        var actors=b.Report.Units.Where(u=>TacticalRules.CanSelect(b,u,seat,TacticalRules.Attack) ||
            TacticalRules.CanSelect(b,u,seat,TacticalRules.Breach))
            .Select(u=>u.BattleUnitGuid).Distinct().Order().ToArray();
        int width=v.Meta.WorldWidth;
        if(byUnit)
        {
            if(!ulong.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out var who) || who==0)return Bad();
            if(!actors.Contains(who)){
                // A completed unit can be idle during the owner's active round.
                // A failed unit selector alone cannot prove that the phase changed.
                var same=b.Report.Units.Where(x=>x!=null && x.BattleUnitGuid==who).Take(2).ToArray();
                if(same is [var u] && u.EmpireIndex==seat && u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed &&
                    u.ViewerTurn?.IsTurnFinished==true && b.ViewerTurn?.OwnContenderVerified==true &&
                    b.BattleState==b.Report.SimulationBattleState && v.UnavailableSections is {Count:0} &&
                    v.Meta.SandboxFrame>=0 && !string.IsNullOrWhiteSpace(v.Meta.LoadId) && !string.IsNullOrWhiteSpace(v.Meta.GameId) &&
                    BattleObservation.Describe(v,id,who,-1) is {} note)
                    return new(false,"ERROR [BattleCellUnavailable] "+note+
                        " (reason=unit_finished) Do not repeat this same query on this same frame. No order sent.",
                        new(),v,"BattleCellUnavailable","military");
                return BattleCellGuidance.NoTargetMenu(v,seat,turn,id,who) ?? Bad();
            }
            actors=[who];
        }
        else
        {
            if(!parts[2].Equals("attacks",StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out int x) || x>=width ||
                !int.TryParse(parts[4],NumberStyles.None,CultureInfo.InvariantCulture,out int y) || y>=v.Meta.WorldHeight ||
                (long)y*width+x>int.MaxValue)return Bad();
            if(!visible.Contains(y*width+x))
                return BattleCellGuidance.Denied(v,id,null,y*width+x,contactOnly:true) ?? Bad();
            visible=[y*width+x];
        }
        if(!int.TryParse(page?.Trim()??"1",NumberStyles.None,CultureInfo.InvariantCulture,out int index) || index<1)
            return Bad("InvalidPage");
        var options=(from who in actors from tile in visible
                     let q=TacticalRules.Select(v,id,who,tile,"inspect")
                     where q!=null && TacticalRules.VisibleAttackTarget(v,q)
                     select q).ToArray();
        int pages=Math.Max(1,(options.Length+Size-1)/Size);
        if(index>pages)return new(false,$"ERROR [InvalidPage] Current cursor pages 1–{pages}. No preview requested. No order sent.",
            new(),v,"InvalidPage","military");
        var text=new StringBuilder($"Battle {id} | own unit → visible cell | cursor page {index}/{pages}\n");
        int known=0;
        bool anyMissingPair=false;
        var clock=(v.Meta.SandboxFrame,v.Meta.SeatObservationSequence,v.Meta.CapturedAtUtc,b.CurrentRound,b.ViewerTurn.CurrentTurn);
        var selected=options.Skip((index-1)*Size).Take(Size).ToArray();
        var scope=(v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn,v.Meta.EmpireIndex,v.Meta.WorldWidth,v.Meta.WorldHeight);
        var pairs=selected.Select(q=>(q.Unit,q.From,q.To,q.Target)).ToArray();
        var answers=await InspectPageAsync(selected,inspect,ct,inspectBatch);

        // The bridge can review a stable pair at a later frame. Keep that separate from a
        // caller changing the player page or replacing a selected actor during the read.
        bool Current(BattleCellRequest q,int index) => q!=null &&
            pairs[index]==(q.Unit,q.From,q.To,q.Target) &&
            TacticalRules.Same(q,TacticalRules.Select(v,id,q.Unit,q.To,"inspect")) &&
            TacticalRules.VisibleAttackTarget(v,q);
        if(v.Meta==null || scope!=(v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn,v.Meta.EmpireIndex,v.Meta.WorldWidth,v.Meta.WorldHeight) ||
            !ReferenceEquals(b,TacticalRules.Find(v,id)) || b.ViewerTurn==null ||
            clock!=(v.Meta.SandboxFrame,v.Meta.SeatObservationSequence,v.Meta.CapturedAtUtc,b.CurrentRound,b.ViewerTurn.CurrentTurn) ||
            !TacticalRules.IsOurPhase(b,seat) || b.Report?.Available!=true || b.Report.RoundCount!=b.CurrentRound ||
            selected.Where((q,i)=>!Current(q,i)).Any())
            return new(false,"ERROR [BattleCellUnavailable] The battle or selection changed. Refresh the roster. No order sent.",
                new(),v,"BattleCellUnavailable","military");

        bool offered=false,sightDenied=false;
        void LabelTarget(BattleCellRequest request)
        {
            if(byUnit || selected.Length<2)return;
            if(request.Target.StartsWith("fort:",StringComparison.Ordinal))text.Append(" | target=wall");
            if(request.Target.StartsWith("visible:",StringComparison.Ordinal))text.Append(" | target=unit");
        }
        foreach(var (q,a) in selected.Zip(answers))
        {
            text.Append($"{q.Unit} → ({q.To%width},{q.To/width}) ");
            if (a!=null && TacticalRules.AttackAction(a.Action) && TacticalRules.SafeAnswer(v,q,a))
            {
                text.Append(a.Action);
                if(a.Ranged)text.Append(" ranged");
                AppendPair(text,q,a,width);
                offered=true;
                LabelTarget(q);
                if(a.Forecast==null)anyMissingPair=true;
                text.AppendLine();
                known++;
            }
            else if(BattleRestrictionDetail.Explain(v,q,a) is {Length:>0} reason)
            {
                text.Append(reason);
                sightDenied|=a is {OutOfSight:true};
                LabelTarget(q);
                text.AppendLine();
                known++;
            }
            else text.AppendLine("unconfirmed");
        }
        string quality=HumankindArena.CliHost.EnginePanelInspector.BattleContactQuality(v,b);
        if (quality.Length!=0)text.AppendLine(quality);
        if (options.Length==0)text.AppendLine("No known actor and contact pair available for inspection. "+
            "An empty preview list does not show whether enemy units remain deployed. Refresh the current roster when control changes.");
        // Offer only a different page. Recheck its first candidate against this
        // participant's observation without requesting another engine cursor.
        if (known==0 && index<pages && options[index*Size] is {} next &&
            v.Meta.EmpireIndex==seat && v.Meta.Turn==turn && v.UnavailableSections is {Count:0} &&
            ReferenceEquals(TacticalRules.Find(v,id),b) && TacticalRules.IsOurPhase(b,seat) &&
            clock==(v.Meta.SandboxFrame,v.Meta.SeatObservationSequence,v.Meta.CapturedAtUtc,b.CurrentRound,b.ViewerTurn.CurrentTurn) &&
            b.Report?.Units?.Where(u=>u?.BattleUnitGuid==next.Unit).Take(2).ToArray() is [var actor] &&
            (TacticalRules.CanSelect(b,actor,seat,TacticalRules.Attack) || TacticalRules.CanSelect(b,actor,seat,TacticalRules.Breach)) &&
            TacticalRules.Same(next,TacticalRules.Select(v,id,next.Unit,next.To,"inspect")) &&
            TacticalRules.VisibleAttackTarget(v,next))
            return new(false,$"ERROR [BattleCellUnavailable] frame=F{clock.SandboxFrame} No cursor result confirmed on page {index}/{pages}. "+
                $"(reason=no_usable_cursor) Do not repeat this page on this frame. Check other candidates with page={index+1}. No order sent.",
                new(),v,"BattleCellUnavailable","military");
        if (known==0 && options.Length!=0)
            return new(false,$"ERROR [BattleCellUnavailable] frame=F{v.Meta.SandboxFrame} No cursor result confirmed. (reason=no_usable_cursor) Do not repeat this same query on this same frame; refresh battle:"+id+
                ":roster before selecting again. No order sent.",new(),v,"BattleCellUnavailable","military");
        if(!byUnit && offered && sightDenied)
            text.AppendLine("Each check covers one unit and target. OutOfSight blocks that pair. Recheck it after movement.");
        if(index<pages)text.AppendLine($"More with page={index+1}.");
        if(anyMissingPair)text.AppendLine("The reason for 'no pair estimate' is unknown. "+ForecastSightRule);
        text.Append("Read only. For strength breakdowns use battle:"+id+":unit:<id>:<x>:<y>. Refresh after any change.");
        return new(true,text.ToString(),new(),v,TargetKey:"military");
    }
}
