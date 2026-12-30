using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // This is an operator's assertion about the displayed quote. It is never
    // sent as an argument, injected into balances, or exposed to the players.
    public decimal? ExpectedClaimInfluence { get; set; }
    private bool IsWonderStep => Tool=="claim_wonder" || Tool=="city_admin" && Args.GetValueOrDefault("op")=="unclaim_wonder";
    private sealed record WonderStep(int Seat,string Name,bool Release,decimal? Quote);

    private WonderStep? ReadWonder()
    {
        bool release=Tool=="city_admin";
        if (!IsWonderStep || Args.Count!=(release?2:1) ||
            (release ? ExpectedClaimInfluence.HasValue : ExpectedClaimInfluence is not >=0))return null;
        var id=Args.GetValueOrDefault(release?"item":"wonder");
        if (string.IsNullOrWhiteSpace(id) || id!=id.Trim() || id.Any(char.IsControl))return null;
        return new(Seat,id,release,ExpectedClaimInfluence);
    }

    internal static void ValidateWonderSteps(ScenarioPlan plan)
    {
        var created=new Dictionary<int,string>();
        // A release must close this plan's current outstanding claim before another can start.
        foreach (var order in plan.AtHandoff.Where(x=>x.IsWonderStep))
        {
            if (string.IsNullOrWhiteSpace(plan.SourceFile) || plan.SourceSha256 is not {Length:64} ||
                !plan.SourceSha256.All(Uri.IsHexDigit) || plan.NewGame!=null ||
                !order.IsValid(plan.SeatCount,plan.TargetTurn) || order.ReadWonder() is not {} step ||
                (step.Release ? created.GetValueOrDefault(step.Seat)!=step.Name || !created.Remove(step.Seat)
                    : !created.TryAdd(step.Seat,step.Name)))
                throw new InvalidDataException("Pin a save and the exact wonder quote. Release only this trial's own new, unplaced claim.");
        }
    }

    internal sealed class PreparedWonders
    {
        internal sealed record Check(int Seat,string Name,bool Release,string CallId,int Frame,decimal Stock,decimal? Quote);
        private readonly GameOverviewDto game;
        private readonly Dictionary<int,Check> created=new();
        private readonly Dictionary<int,Check> released=new();
        private readonly HashSet<string> verifiedIds=new(StringComparer.Ordinal);

        internal PreparedWonders(GameOverviewDto frame,ScenarioPlan plan)
        {
            ValidateWonderSteps(plan);
            game=frame;
        }

        private static InvalidDataException Invalid() =>
            new("Wonder selection, ownership, price or balance could not be confirmed. No further steps will be submitted.");

        private (ArtificialWonderDto Row,decimal Stock) Read(EmpireCompleteHumanView view,int seat,string name)
        {
            var m=view.Meta;
            if (string.IsNullOrWhiteSpace(game.GameId) || string.IsNullOrWhiteSpace(game.LoadId) ||
                m.GameId!=game.GameId || m.LoadId!=game.LoadId || m.Turn!=game.Turn || !m.IsAlive ||
                m.EmpireIndex!=seat || m.NumberOfMajorEmpires!=game.NumberOfMajorEmpires ||
                game.SandboxFrame is not >=0 || m.SandboxFrame<game.SandboxFrame ||
                m.BridgeVersion!=game.PluginVersion || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) ||
                view.UnavailableSections?.Count!=0 || view.Economy?.InfluenceStockExact is not decimal stock ||
                !BalanceReading.Matches(view.Economy.InfluenceStock,view.Economy.InfluenceStockExact,stock) ||
                view.WondersAndProjects?.ArtificialWonders?.Where(w=>w?.DefinitionName==name).Take(2).ToList() is not [var row] ||
                row.IsBuilt || row.IsInConstruction || row.BuiltTileIndex>=0 || row.PlacementSettlementGuid!=0 ||
                view.WondersAndProjects.EmpireWideConstructions?.Any(p=>p.EmpireIndex==seat && p.DefinitionName==name)!=false)
                throw Invalid();
            return (row,stock);
        }

        private static bool Open(ArtificialWonderDto w) => w.Status=="Unclaimed" && !w.IsClaimedByViewer &&
            w.ClaimedByEmpireIndex is not >=0 && w.ClaimerEmpireIndex is not >=0 && w.CurrentEmpireIndex is not >=0;
        private static bool Owned(ArtificialWonderDto w,int seat)=>w.Status=="Claimed" && w.IsClaimedByViewer &&
            w.ClaimedByEmpireIndex==seat && w.ClaimerEmpireIndex==seat && w.CurrentEmpireIndex==seat;
        private static bool Same(Check c,GameActionCommandDto cmd)=>cmd.ActionId==c.CallId &&
            cmd.ActionType==(c.Release?"unclaim_wonder":"claim_wonder") && cmd.Parameters.Count==1 &&
            cmd.Parameters.GetValueOrDefault("wonderName")==c.Name;

        internal Check? Review(PreparationOrder order,EmpireCompleteHumanView view,string id)
        {
            if (!order.IsWonderStep)return null;
            var step=order.ReadWonder() ?? throw Invalid();
            var (w,stock)=Read(view,step.Seat,step.Name);
            var first=created.GetValueOrDefault(step.Seat);
            if (released.TryGetValue(step.Seat,out var prior) &&
                (view.Meta.SandboxFrame<prior.Frame || !Open(Read(view,step.Seat,prior.Name).Row)))throw Invalid();
            if (string.IsNullOrWhiteSpace(id) || verifiedIds.Contains(id) ||
                (step.Release ? first==null || first.Name!=step.Name || first.CallId==id || first.Frame>view.Meta.SandboxFrame ||
                    !Owned(w,step.Seat) || !w.UnclaimAvailabilityKnown || !w.CanUnclaimNow || w.UnclaimFailureFlags!="None"
                    : first!=null || !Open(w) || w.ClaimCheckKnown!=true || !w.CanClaimNow || w.ClaimFailureFlags!="None" ||
                    view.WondersAndProjects.ClaimInfluenceExact!=step.Quote || stock<step.Quote))
                throw Invalid();
            var check=new Check(step.Seat,step.Name,step.Release,id,view.Meta.SandboxFrame,stock,step.Quote);
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(id,order.Tool,new(order.Args),view);
            if (error!=null || cmd==null || !Same(check,cmd))throw Invalid();
            return check;
        }

        internal void Confirm(Check check,ToolProcessOutcome outcome)
        {
            if (!outcome.Succeeded || outcome.ErrorCode=="PendingOrUnverified" || outcome.AuditedActions.Count!=1)
                throw Invalid();
            var (cmd,ticket)=outcome.AuditedActions[0];
            var current=outcome.UpdatedView;
            var (w,stock)=Read(current,check.Seat,check.Name);
            if (!Same(check,cmd) || !ticket.Succeeded || ticket.IsTimeout || ticket.OutcomeKind!=OrderOutcomeKind.Applied ||
                ticket.ActionId!=check.CallId || ticket.ActionType!=cmd.ActionType || ticket.OrderResponse!="Valid" ||
                ticket.PostOrderResponse!="Valid" || current.Meta.SandboxFrame<=check.Frame ||
                ticket.OrderType!=(check.Release?"OrderUnclaimArtificialWonder":"OrderClaimArtificialWonder") ||
                verifiedIds.Contains(check.CallId) || released.TryGetValue(check.Seat,out var prior) &&
                (check.Frame<prior.Frame || prior.Name!=check.Name && !Open(Read(current,check.Seat,prior.Name).Row)))
                throw Invalid();
            if (check.Release)
            {
                // UnclaimArtificialWonder updates claim counts without an Influence payment.
                if (!Open(w) || stock!=check.Stock || created.GetValueOrDefault(check.Seat)?.Name!=check.Name)
                    throw Invalid();
                created.Remove(check.Seat);
                released[check.Seat]=check with {Frame=current.Meta.SandboxFrame};
            }
            else if (!Owned(w,check.Seat) || check.Stock-stock!=check.Quote ||
                !created.TryAdd(check.Seat,check with {Frame=current.Meta.SandboxFrame}))throw Invalid();
            else released.Remove(check.Seat);
            verifiedIds.Add(check.CallId);
        }
    }
}
