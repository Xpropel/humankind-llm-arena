using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Reject ambiguous plans before opening the save. Current catalogs, visibility
    // and eligibility are checked again from the selected seat before dispatch.
    private bool ExplicitSelection(int count)
    {
        bool HasId(string key) => ulong.TryParse(Args.GetValueOrDefault(key),NumberStyles.None,
            CultureInfo.InvariantCulture,out var id) && id!=0;
        bool Number(string key) => int.TryParse(Args.GetValueOrDefault(key),NumberStyles.None,
            CultureInfo.InvariantCulture,out _);
        bool Coordinates() => Number("x") && Number("y");
        bool Only(params string[] keys) => keys.Length==Args.Count && keys.All(Args.ContainsKey);
        switch (Tool)
        {
            case "advance_era":
                if (!bool.TryParse(Args.GetValueOrDefault("defer"),out bool defer) || defer)return false;
                return Only("culture","defer") || Only("transcend","defer") &&
                    bool.TryParse(Args["transcend"],out bool keep) && keep;
            case "battle_command":
                return (Only("battleId","action") && HasId("battleId") &&
                    Args["action"] is "confirm" or "end_deployment" or "end_round" or "retreat" or "instant") ||
                    IsStage3BattleCommandSelection();
            case "siege_command":
                return Only("battleId","action") && HasId("battleId") &&
                    Args["action"] is "continue" or "assault" or "sortie" or "abandon" or "surrender";
            case "move_army":
                return HasId("armyId") && Coordinates() && PlayerRouteInput.Parse(Args,out _,out _);
            case "attack":
                if (!HasId("armyId") || !HasId("targetId") || !Coordinates())return false;
                return Args.GetValueOrDefault("mode") switch
                {
                    "direct"=>Only("armyId","x","y","mode","targetId","useInstantResolve") &&
                        bool.TryParse(Args["useInstantResolve"],out _),
                    "move"=>!Args.ContainsKey("useInstantResolve") && PlayerRouteInput.Parse(Args,out _,out _),
                    _=>false
                };
            case "trade_buy":
                return int.TryParse(Args.GetValueOrDefault("empireId"),out int seller) &&
                    seller>=0 && seller<count && seller!=Seat &&
                    LiveOrderIntent.Trade(Args,Args.GetValueOrDefault("op")??"")==null;
            case "develop_deposit":
                return Coordinates() && Args.GetValueOrDefault("op") switch
                {
                    "invest"=>Only("op","x","y"),
                    "buyout"=>Only("op","x","y","cityId","item","currency") && HasId("cityId") &&
                        Args["currency"] is "Money" or "Influence" or "Population",
                    _=>false
                };
            default:return true;
        }
    }

    internal bool SameBattleChoice(GameActionCommandDto command)
    {
        if (command.Parameters.GetValueOrDefault("battleGuid")!=Args.GetValueOrDefault("battleId"))return false;
        string? action=Args.GetValueOrDefault("action");
        if (string.IsNullOrEmpty(action))return false;
        if (Tool=="siege_command")
            return command.ActionType=="manage_siege" && command.Parameters.GetValueOrDefault("decision")==action;
        if (Tool!="battle_command")return false;
        if (action=="confirm")return command.ActionType=="confirm_battle";
        if (action is "retreat" or "instant")return command.Parameters.Count==1 &&
            command.ActionType==(action=="retreat"?"retreat_battle":"instant_resolve_battle");
        return (action is "end_deployment" or "end_round" && command.ActionType=="battle_tactical" &&
            command.Parameters.GetValueOrDefault("operation")==action) ||
            SameStage3BattleChoice(command, action);
    }

    // A second human input may follow native animation acknowledgement. During
    // that interval read only the selected participant. Never retry an order.
    private async Task<EmpireCompleteHumanView> WaitForAutomaticPhaseAsync(EmpireCompleteHumanView first,
        BridgeApiClient bridge,CancellationToken ct)
    {
        var v=first;
        ulong id=ulong.Parse(Args["battleId"],CultureInfo.InvariantCulture);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            var b=HumankindArena.PlayerScope.TacticalGuard.Find(v,id);
            if (b?.ViewerTurn?.EmpireIndex!=Seat || b.IsFinished ||
                !HumankindArena.CliHost.BattleActionPolicy.IsPresentationTransition(b))
                break;
            await Task.Delay(250,ct);
            var next=await bridge.GetEmpireHumanViewAsync(Seat,true,true,ct);
            if (next==null || !PlayerViewBoundary.SameFrameScope(first,next) || next.Meta.SandboxFrame<v.Meta.SandboxFrame)
                throw new InvalidDataException("Battle observation changed during handoff.");
            PlayerViewBoundary.Check(next,Seat,first.Meta.GameId,first.Meta.Turn);
            v=next;
        }
        return v;
    }

    private async Task BindOpeningTargetAsync(BridgeApiClient bridge, EmpireCompleteHumanView v, int tile, CancellationToken ct)
    {
        RouteOptions? approach=null;
        if (Args["mode"]=="move" && !PlayerRouteInput.Parse(Args,out approach,out var error))
            throw new InvalidDataException(error);
        var request=new BattlePreviewRequestDto
        {
            ExpectedGameId=v.Meta.GameId,ExpectedLoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn,
            ArmyGuid=ulong.Parse(Args["armyId"],CultureInfo.InvariantCulture),
            TargetGuid=ulong.Parse(Args["targetId"],CultureInfo.InvariantCulture),Approach=approach
        };
        var preview=await bridge.TryPreviewBattleAsync(Seat,request,ct);
        if (preview==null || !PlayerViewBoundary.VisibleBattlePreview(v,request,preview) ||
            preview.BattleTileIndex!=tile || preview.DirectOrderAllowed==false ||
            FieldChoice!=null && preview.DefenderKind!="Army" ||
            preview.DefenderKind=="Army" && (FieldIdentity.VisibleForeignArmy(v,tile)?.ArmyGuid!=request.TargetGuid ||
                request.Approach==null && preview.DirectOrderAllowed!=true))
            throw new InvalidDataException("The selected opening target, position or direct order was not confirmed by this seat. No order sent.");
    }

    // A visible GoTo can briefly be Idle on an intermediate tile. This final handoff check
    // is read-only. Never try this with a missing, rejected, timed-out or ambiguous receipt.
    internal static async Task<bool> ObserveArrivalAsync(EmpireCompleteHumanView before,
        EmpireCompleteHumanView current, ulong actor, int goal,
        Func<CancellationToken,Task<EmpireCompleteHumanView?>> observe, CancellationToken ct)
    {
        if (goal<0 || actor==0 || FieldOperationRules.Army(before,actor) is not { } start ||
            start.TileIndex==goal)return false;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        int frame=before.Meta.SandboxFrame;
        bool gap=false;
        // The simulation can move a formation before the AI roster reaches
        // the same tile. The bridge omits that row until both agree. Only
        // resume tracking it if all of the original unit IDs still match.
        static ulong[]? Roster(ArmyCompleteState army)
        {
            if (army.Units is not {Count:>0} || army.Units.Any(u=>u?.UnitGuid is null or 0))return null;
            var units=army.Units.Select(u=>u.UnitGuid!.Value).Order().ToArray();
            return units.Distinct().Count()==units.Length?units:null;
        }
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!PlayerViewBoundary.SameFrameScope(before,current) || current.Meta.SandboxFrame<frame ||
                current.UnavailableSections is not { Count:0 } || current.Military?.OwnArmies==null)return false;
            frame=current.Meta.SandboxFrame;
            var own=FieldOperationRules.Army(current,actor);
            if (own==null)
            {
                if (current.Military.OwnArmies.Any(a=>a==null || a.ArmyGuid==actor) || Roster(start)==null)
                    return false;
                gap=true;
            }
            else
            {
                if (gap && (Roster(start) is not {} ids || Roster(own) is not {} now || !ids.SequenceEqual(now)))
                    return false;
                if (own.ViewerBattleSlot is >=0)return false;
                if (frame>before.Meta.SandboxFrame && own.TileIndex==goal &&
                    own.GoToDestinationTileIndex is null or <0)return true;
                // A lock or the path's turn estimate cannot establish arrival
                // or failure. A different route cannot complete this handoff.
                if (own.GoToDestinationTileIndex!=goal)return false;
            }
            if (clock.Elapsed>=TimeSpan.FromSeconds(15))return false;
            await Task.Delay(150,ct);
            if (await observe(ct) is not { } next)return false;
            current=next;
        }
    }
}
