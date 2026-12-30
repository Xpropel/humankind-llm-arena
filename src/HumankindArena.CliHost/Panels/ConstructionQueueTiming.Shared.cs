using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.CliHost;

public readonly partial record struct ConstructionQueueTiming
{
    // PoolAllocationIndex is deliberately absent after player serialization.
    // Verify the published allocation and the viewer's actual participation.
    private static bool BoundProject(EmpireCompleteHumanView? view,SettlementCompleteState city,QueuedConstructionDto row)
    {
        if(row.Category!="EmpireWideConstructionParticipation" || row.ProductionCostExact is not >=0 ||
            row.InvestedProductionExact is not >=0 || row.QueueIndex==0 && city.CurrentProductionInvested!=row.InvestedProductionExact ||
            view?.Meta is not {IsAlive:true,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.EmpireIndex>=m.NumberOfMajorEmpires || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc==default || view.UnavailableSections is not {Count:0} ||
            city.SettlementGuid==0 || view.Settlements?.Any(s=>ReferenceEquals(s,city))!=true ||
            city.ConstructionQueue==null || row.QueueIndex<0 || row.QueueIndex>=city.ConstructionQueue.Count ||
            !ReferenceEquals(city.ConstructionQueue[row.QueueIndex],row))return false;
        var project=EnginePanelInspector.FindOwnActiveSharedProject(view,row.DefinitionName);
        return project is {VisibleSiteOnly:false,IsAllocated:true,ParticipantsObserved:true} &&
            !string.IsNullOrWhiteSpace(project.DefinitionName) && project.ParticipationDefinitionName==row.DefinitionName &&
            project.InvestedExact==row.InvestedProductionExact && project.CostExact==row.ProductionCostExact &&
            project.ParticipatingSettlementGuids?.Contains(city.SettlementGuid)==true &&
            SharedProjectFunding.Read(view,project).Count>=0;
    }

    // The project timer and the city's own queue UI have independent sources.
    internal static bool CurrentSharedUi(EmpireCompleteHumanView view,QueuedConstructionDto row) =>
        row.Presentation is {ConstructionQueueFrame:>=0 and <int.MaxValue} ui &&
        ui.ConstructionQueueFrame<=(long)view.Meta.SandboxFrame+1 && view.Economy?.FixedPointScale is >0;

    internal string ParticipationNote(EmpireCompleteHumanView view,SettlementCompleteState city,QueuedConstructionDto row)
        => ParticipationScope(view,city,row,out _);

    internal string ParticipationScope(EmpireCompleteHumanView view,SettlementCompleteState city,QueuedConstructionDto row,out bool linked)
    {
        linked=false;
        if(!IsShared || row.Category!="EmpireWideConstructionParticipation")return "";
        if(!BoundProject(view,city,row) || Cost!=row.ProductionCostExact || Invested!=row.InvestedProductionExact)
            return " [Shared project link unverified. City UI unavailable.]";
        linked=true;
        // The simulation can be one frame ahead of the published view.
        int? scale=CurrentSharedUi(view,row) ? view.Economy.FixedPointScale : null;
        return TurnPromptAssembler.ParticipationContext(row,this,scale);
    }

    internal bool UseShortQueueLayout=>KeepShortLayout || Turns is >=0 and <=2;

    internal static bool NoFiniteProjectClock(EmpireCompleteHumanView? view,
        EmpireWideConstructionDto? project,string? participation)=>
        view?.Meta is {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0,EmpireIndex:>=0,
            Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m && m.EmpireIndex<m.NumberOfMajorEmpires &&
        m.CapturedAtUtc!=default && !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        view.UnavailableSections is {Count:0} && view.Economy?.FixedPointScale==1000 &&
        project is {Status:"InConstruction",IsFrozen:false,RawProductionTimer:int.MaxValue,
            RemainingTurns:null or int.MaxValue,NumberOfRemainingProductionTurns:null or int.MaxValue,
            CostExact:>0,InvestedExact:>=0} && project.InvestedExact<project.CostExact &&
        !string.IsNullOrWhiteSpace(participation) && project.ParticipationDefinitionName==participation &&
        SharedQueueRead.SingleParent(view,project);

    private ConstructionQueueTiming RespectHeadClock(EmpireCompleteHumanView? view,
        SettlementCompleteState city,QueuedConstructionDto row,EmpireWideConstructionDto? project)
    {
        // Tail durations describe the city's own rate if promoted. A paused
        // row, a local UI quote and a genuine zero timer keep their own meaning.
        if(!IsShared || row.QueueIndex!=0 || ProjectTimer || Turns is not >0 ||
            !NoFiniteProjectClock(view,project,row.DefinitionName) || !BoundProject(view,city,row))return this;
        return this with {Turns=null,WithheldProjectEstimate=true,KeepShortLayout=Turns is 1 or 2};
    }

    // The queue presentation may allocate a one-off reserve as well as ordinary
    // income. Pool income and a city's own UI allocation are separate observations.
    private static string? SharedGainBasis(QueuedConstructionDto row, SettlementCompleteState city,
        decimal? cost, decimal? invested, bool shared, bool paused)
    {
        if (!shared || row.QueueIndex != 0 || row.Presentation?.ProductionGainExact is not decimal displayed)
            return null;
        const string label=" · UI allocation for this step";
        if (paused || row.Presentation.ConstructionQueueFrame is not >= 0 ||
            cost is not > 0 || invested is not >= 0 || cost <= invested || displayed <= 0 ||
            city.CurrentProductionStock is not float value || !float.IsFinite(value) || value <= 0 ||
            !decimal.TryParse(value.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out var reserve) ||
            ExactCityRate(city) is not decimal rate || rate < 0 || rate > decimal.MaxValue-reserve)
            return label;
        decimal remaining = cost.Value-invested.Value;
        if (displayed != Math.Min(remaining,rate+reserve))return label;
        string eq = FormattableString.Invariant($"city rate {rate:G29} + one-time reserve {reserve:G29}");
        return label+(displayed==rate+reserve ? $" (= {eq})" : $" (remaining cost caps {eq})");
    }

    // A queued contribution has three distinct durations. Its project timer belongs
    // to the current funding plan. The city-rate estimate still feeds Cumul.
    // The UI quote is observed, never predicted. Three-digit timers keep the
    // replaced opening labels within the old character budget.
    private static (int Project,int Ui)? TailReadings(EmpireCompleteHumanView v,SettlementCompleteState city,
        QueuedConstructionDto row,EmpireWideConstructionDto? project,int? estimate)
    {
        if(v.Meta is not {BridgeVersion:"0.6.20",EmpireGuid:>0,Turn:>0,WorldSeed:null} || v.Economy?.FixedPointScale!=1000 ||
            !city.IsAbleToProduce || OccupationReading.Captured(city) ||
            row is not {QueueIndex:>0,FailureFlags:"None",Presentation:{Frozen:false,FailureFlags:"None",
                RemainingProductionTurns:int ui}} || ui is <=0 or >999 || row.TurnsRemainingEstimate!=ui ||
            project is not {Status:"InConstruction",IsFrozen:false,FailureFlags:"None",ProductionGainPerTurnExact:>0,
                RawProductionTimer:int timer} || timer is <=0 or >999 || timer!=project.RemainingTurns ||
            timer!=project.NumberOfRemainingProductionTurns || estimate is not >0 || estimate==timer ||
            estimate==ui || timer==ui || !SharedQueueRead.SingleParent(v,project))return null;
        // The caller already required BoundProject, which checks the membership list.
        string token=project.ParticipationDefinitionName;
        foreach(ulong id in project.ParticipatingSettlementGuids)
        {
            if(v.Settlements.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [var member] ||
                member.ConstructionQueue.Where(x=>string.Equals(x?.DefinitionName,token,StringComparison.OrdinalIgnoreCase))
                    .Take(2).ToArray() is not [{Category:"EmpireWideConstructionParticipation"} q] ||
                q.DefinitionName!=token || q.ProductionCostExact!=project.CostExact ||
                q.InvestedProductionExact!=project.InvestedExact)return null;
        }
        return (timer,ui);
    }
}
