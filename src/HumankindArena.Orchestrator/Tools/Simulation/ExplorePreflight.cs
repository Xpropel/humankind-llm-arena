using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A matching setting is a read. Never invent a native receipt or
    // register an action. Enabling a sleeping army can still wake it.
    private static ToolProcessOutcome? BeforeExplore(ToolSessionContext ctx,GameActionCommandDto cmd,
        EmpireCompleteHumanView v,string target)
    {
        if(cmd.ActionType!="toggle_auto_explore" || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20))return null;
        var m=v.Meta;
        ToolProcessOutcome Stale(){
            ctx.NeedsFreshViewBeforeNextMutation=true;
            return new(false,"ERROR [ExploreObservation] Refresh the current military panel and select an owned army with a known exploration setting. No order sent.",
                new(),v,"ExploreObservation",target);
        }
        if(ctx.InputClosed || ctx.NeedsFreshViewBeforeNextMutation || ctx.LastRefreshFailed ||
            ctx.Turn<=0 || ctx.Turn!=m.Turn || ctx.EmpireIndex<0 || ctx.EmpireIndex!=m.EmpireIndex ||
            !IdentifiedObservation(v) || !m.IsAlive || m.WorldSeed.HasValue || v.UnavailableSections?.Count!=0 ||
            m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
            cmd.Parameters is not {Count:2} p || p.GetValueOrDefault("enabled") is not ("true" or "false") ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || id.ToString(CultureInfo.InvariantCulture)!=p["armyGuid"] ||
            FieldIdentity.Army(v,id) is not {IsAutoExplore:bool setting} army || !ExploreLocation(v,army))return Stale();
        bool desired=p["enabled"]=="true";
        if(desired!=setting)return null;
        if(desired){
            var awake=army.OwnCondition?.AwakeState;
            if(!ArmyReadinessOptions.Known(awake))return Stale();
            if(awake!="Awake")return null;
        }
        return new(true,$"Read only. Army {id} at ({army.Column},{army.Row}) already has AutoExplore={setting} on F{m.SandboxFrame}. "+
            "No order sent. No setting change or movement was performed.",new(),v,TargetKey:target);
    }
}