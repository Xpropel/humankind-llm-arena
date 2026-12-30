using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    private bool IsCultureStep => Tool is "advance_era" or "culture_transition";
    private sealed record Selection(int Seat,string Target,bool Cancel);

    // The opening may reserve one explicit choice, never confirm a transition,
    // replace an existing reservation, or consume a cancellation from a save.
    private Selection? HeldCulture()
    {
        bool cancel=Tool=="culture_transition";
        if (!IsCultureStep || Args.Count!=2 ||
            (cancel ? Args.GetValueOrDefault("op")!="cancel" : Args.GetValueOrDefault("defer")!="true"))return null;
        var name=Args.GetValueOrDefault(cancel?"target":"culture");
        return string.IsNullOrWhiteSpace(name) || name!=name.Trim() || name.Any(char.IsControl)
            ? null : new(Seat,name,cancel);
    }

    internal static void ValidateCultureSteps(ScenarioPlan plan)
    {
        var opened=new Dictionary<int,string>();
        var closed=new HashSet<int>();
        foreach (var order in plan.AtHandoff.Where(x=>x.IsCultureStep))
        {
            if (string.IsNullOrWhiteSpace(plan.SourceFile) || plan.SourceSha256 is not {Length:64} ||
                !plan.SourceSha256.All(Uri.IsHexDigit) || plan.NewGame!=null ||
                !order.IsValid(plan.SeatCount,plan.TargetTurn) || order.HeldCulture() is not {} step ||
                (step.Cancel ? opened.GetValueOrDefault(step.Seat)!=step.Target || !closed.Add(step.Seat)
                             : !opened.TryAdd(step.Seat,step.Target)))
                throw new InvalidDataException("Use a hash-verified save, one explicit deferred culture per seat and optionally cancel only that reservation.");
        }
    }

    private static bool Empty(EraAndCultureState e) =>
        !e.HasChosenNextFaction && e.NextFactionName=="" && e.IsNextFactionConfirmed==false &&
        e.NextFactionChoice is { IsChosen:false, NextFactionName:"", IsConfirmed:false, CanConfirm:false,
            CanCancel:false, FirstObservedPendingTurn:null };

    private static bool Selectable(EraAndCultureState e,string target) =>
        e.HasNextFactionCatalog==true && e.IsNextEraUnlocked==true &&
        e.NextEraCultureOptions?.Where(x=>x?.FactionName==target).Take(2).ToList() is
            [{IsAvailable:true,Status:"Unlocked"}];

    private static bool Reserved(EraAndCultureState e,string target,int turn) =>
        e.HasChosenNextFaction && e.NextFactionName==target && e.IsNextFactionConfirmed==false &&
        e.NextFactionChoice is { IsChosen:true, IsConfirmed:false, CanConfirm:true, CanCancel:true } c &&
        c.NextFactionName==target && c.FirstObservedPendingTurn==turn;

    // Check the captured group before any step and again on the stable handoff.
    // The operator's ledger and the other seats' state never enter player views.
    internal static IEnumerable<string> CheckCultures(ScenarioPlan plan,
        IReadOnlyDictionary<int,EmpireCompleteHumanView> views,bool before)
    {
        foreach (var group in plan.AtHandoff.Where(x=>x.IsCultureStep).GroupBy(x=>x.Seat))
        {
            var step=group.Last().HeldCulture();
            if (step==null || !views.TryGetValue(group.Key,out var v) || !v.Meta.IsAlive ||
                v.Meta.EmpireIndex!=group.Key || v.Meta.Turn!=plan.TargetTurn || v.EraAndCulture is not {} e ||
                (before ? !Empty(e) || !Selectable(e,step.Target)
                        : step.Cancel ? !Empty(e) : !Reserved(e,step.Target,plan.TargetTurn)))
                yield return $"E{group.Key} culture reservation";
        }
    }

    internal sealed class PreparedCultures
    {
        internal sealed record Check(int Seat,string Target,bool Cancel,string CallId,int Frame,int Era,string Current);
        private readonly GameOverviewDto game;
        private readonly Dictionary<int,Check> created=new();
        private readonly HashSet<int> closed=new();

        internal PreparedCultures(GameOverviewDto game,ScenarioPlan plan)
        {
            ValidateCultureSteps(plan);
            this.game=game;
        }

        private static InvalidDataException Invalid() =>
            new("Could not verify this held turn's exact culture reservation. No other culture order will be submitted.");

        private EraAndCultureState Read(EmpireCompleteHumanView v,int seat)
        {
            var m=v.Meta;
            if (string.IsNullOrWhiteSpace(game.GameId) || string.IsNullOrWhiteSpace(game.LoadId) ||
                m.GameId!=game.GameId || m.LoadId!=game.LoadId || m.Turn!=game.Turn || !m.IsAlive ||
                m.EmpireIndex!=seat || m.NumberOfMajorEmpires!=game.NumberOfMajorEmpires ||
                game.SandboxFrame is not >=0 || m.SandboxFrame<game.SandboxFrame ||
                !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || m.BridgeVersion!=game.PluginVersion ||
                v.UnavailableSections?.Count!=0 || v.EraAndCulture is not {} e || e.CurrentEraIndex<0 ||
                string.IsNullOrWhiteSpace(e.CurrentFactionName))throw Invalid();
            return e;
        }

        private static bool Matches(Check c,GameActionCommandDto cmd) =>
            cmd.ActionId==c.CallId && (c.Cancel ? cmd.ActionType=="cancel_culture_change" && cmd.Parameters.Count==1 &&
                cmd.Parameters.GetValueOrDefault("expectedCulture")==c.Target :
                cmd.ActionType=="adopt_culture" && cmd.Parameters.Count==2 &&
                cmd.Parameters.GetValueOrDefault("factionName")==c.Target && cmd.Parameters.GetValueOrDefault("confirm")=="false");

        internal Check? Review(PreparationOrder order,EmpireCompleteHumanView actor,string callId)
        {
            if (!order.IsCultureStep)return null;
            var step=order.HeldCulture() ?? throw Invalid();
            var e=Read(actor,step.Seat);
            var first=created.GetValueOrDefault(step.Seat);
            if (string.IsNullOrWhiteSpace(callId) || closed.Contains(step.Seat) ||
                (step.Cancel ? first==null || first.Target!=step.Target || first.Frame>actor.Meta.SandboxFrame ||
                    first.Era!=e.CurrentEraIndex || first.Current!=e.CurrentFactionName || first.CallId==callId ||
                    !Reserved(e,step.Target,actor.Meta.Turn)
                    : first!=null || !Empty(e) || !Selectable(e,step.Target)))throw Invalid();
            var check=new Check(step.Seat,step.Target,step.Cancel,callId,actor.Meta.SandboxFrame,e.CurrentEraIndex,e.CurrentFactionName);
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(callId,order.Tool,new(order.Args),actor);
            if (error!=null || cmd==null || !Matches(check,cmd))throw Invalid();
            return check;
        }

        internal void Confirm(Check check,ToolProcessOutcome result)
        {
            if (!result.Succeeded || result.ErrorCode=="PendingOrUnverified" || result.AuditedActions.Count!=1)throw Invalid();
            var (cmd,ticket)=result.AuditedActions[0];
            var actor=result.UpdatedView;
            var e=Read(actor,check.Seat);
            if (!Matches(check,cmd) || !ticket.Succeeded || ticket.IsTimeout || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
                ticket.ActionId!=check.CallId || ticket.ActionType!=cmd.ActionType || ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid" || ticket.OrderType!=(check.Cancel?"OrderCancelChangeFaction":"OrderChangeFaction") ||
                actor.Meta.SandboxFrame<=check.Frame || e.CurrentEraIndex!=check.Era || e.CurrentFactionName!=check.Current ||
                closed.Contains(check.Seat))throw Invalid();
            if (check.Cancel)
            {
                if (!Empty(e) || created.GetValueOrDefault(check.Seat)?.Target!=check.Target)throw Invalid();
                closed.Add(check.Seat);
            }
            else if (!Reserved(e,check.Target,actor.Meta.Turn) ||
                !created.TryAdd(check.Seat,check with {Frame=actor.Meta.SandboxFrame}))throw Invalid();
        }
    }
}
