using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.CliHost;

/// <summary>One queue row as displayed on the city panel, map, turn prompt and action receipt.</summary>
public readonly partial record struct ConstructionQueueTiming(
    decimal? Cost, decimal? Invested, bool IsShared, int ActiveCities, bool UsesPool, decimal? Rate, int? Turns)
{
    public const string Legend = "Round each rate estimate up before summing Cumul. Shared heads use project timers or rates. UI = city quote. ? = unavailable.";
    // A missing timer still permits the existing estimates. The game's
    // explicit no-finite-ETA reading must survive a positive city-rate fallback.
    internal bool WithheldProjectEstimate {get;private init;}
    // Keep the previous menu-size choice without publishing its inferred ETA.
    private bool KeepShortLayout {get;init;}
    public bool ProjectTimer {get;init;}
    public bool ProjectRate {get;init;}
    public bool UnconfirmedFunding {get;init;}
    public int? UiTurns {get;init;}
    public string? DisplayedGainBasis {get;init;}
    public bool Blocked {get;init;}
    public bool Besieged {get;init;}
    public bool IsQueuedBehindHead {get;init;}
    public bool QueueFlagBlocked {get;init;}
    public string? QueueBlockFlags {get;init;}
    private (int Project,int Ui)? TailTimers {get;init;}
    internal bool HasTailTimers=>TailTimers.HasValue;
    public string Observation
    {
        get
        {
            if(TailTimers is {} tail)return FormattableString.Invariant($" | project {tail.Project}t · local UI {tail.Ui}t");
            var displayed=UiTurns is int n?$" | UI {n}t":"";
            if(Blocked && !QueueFlagBlocked)return (IsQueuedBehindHead?"":displayed)+" [production paused]";
            if(Besieged)
            {
                if(IsQueuedBehindHead)
                    return UiTurns is int qUi
                        ? $" [besieged — queued behind paused production while under siege; pre-siege UI quote={qUi}t]"
                        : " [besieged — queued behind paused production while under siege]";
                return UiTurns is int uiN
                    ? $" [besieged — city production paused/uncertain while under siege; pre-siege UI quote={uiN}t incl. reserve]"
                    : " [besieged — city production paused/uncertain while under siege]";
            }
            if(QueueFlagBlocked)
            {
                string reason=string.IsNullOrWhiteSpace(QueueBlockFlags)?"blocked":QueueBlockFlags!;
                return UiTurns is int bUi
                    ? $" [queued; blocked by {reason} — raw UI ETA={bUi}t (stale/unverified while blocked)]"
                    : $" [queued; blocked by {reason}]";
            }
            if(WithheldProjectEstimate)return UiTurns is int local?$" | city UI {local}t":"";
            if(ProjectTimer && Turns.HasValue && !UiTurns.HasValue && UnconfirmedFunding)
                return $" [project timer {Turns}t. City ETA unverified]";
            if(ProjectTimer && UiTurns.HasValue && Turns.HasValue && Turns!=UiTurns)
                return displayed+$" [city UI differs from project timer {Turns}t]";
            return UiTurns.HasValue && Turns!=UiTurns?displayed+" [rate estimate differs]":displayed;
        }
    }

    public static int? DisplayedTurns(QueuedConstructionDto row)
    {
        // This private presentation row is matched against the construction id,
        // queue index, definition and tile in the bridge. The engine uses integer
        // extremes for missing estimates. A default zero on a partial row is
        // insufficient evidence of a completed construction.
        if(row.Presentation==null && row.QueueIndex==0 && row.CurrentUiRemainingTurns is >=0 and < int.MaxValue)
            return row.CurrentUiRemainingTurns;
        if(row.Presentation is not { } ui || ui.RemainingProductionTurns is null or <0 or int.MaxValue)
            return null;
        // Older recordings may carry an unwritten row stamp of zero. Trust
        // a real queue stamp (including zero) or a positive legacy row stamp.
        bool stamped = ui.ConstructionQueueFrame is >= 0 ||
            ui.ConstructionQueueFrame is null && ui.ConstructionFrame is > 0;
        if (ui.RemainingProductionTurns == 0 && !stamped)
        {
            var cost = ConstructionDuration.ObservedAmount(row.ProductionCostExact, row.ProductionCost);
            var invested = ConstructionDuration.ObservedAmount(row.InvestedProductionExact, row.InvestedProduction);
            if (!(cost > 0m && invested >= cost)) return null;
        }
        return ui.RemainingProductionTurns;
    }
    public string Progress => $"{Amount(Invested)}/{Amount(Cost)}";
    // A missing presentation/queue buffer can yield an empty list even when
    // production is in progress. Only positive evidence identifies an idle city.
    public static bool Empty(SettlementCompleteState city,EmpireCompleteHumanView? view) =>
        view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)
            ? city.ObservedConstructionQueueLength==0 && city.ConstructionQueue is {Count:0}
            : city.ConstructionQueue==null || city.ConstructionQueue.Count==0;

    public static string ProductionStocks(SettlementCompleteState city,EmpireCompleteHumanView? view=null)
    {
        string reserve = city.CurrentProductionStock is >= 0f and < float.MaxValue
            ? city.CurrentProductionStock.Value.ToString("R", CultureInfo.InvariantCulture) : "Unknown";
        bool queueEmpty = Empty(city,view);
        string invested = city.CurrentProductionInvested is >= 0m
            ? city.CurrentProductionInvested.Value.ToString("0.###", CultureInfo.InvariantCulture)
            : (queueEmpty ? "none (queue empty)" : "Unknown");
        var head=city.ConstructionQueue?.FirstOrDefault();
        bool bound=head is {QueueIndex:0} && BoundProject(view,city,head);
        if(!bound && head?.Category=="EmpireWideConstructionParticipation" &&
            view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
            return $"Reserve=`{reserve}`, QueueHeadInvested=`Unknown` (shared project link unverified)";
        string scope=bound ? " (current shared project total)" : "";
        // A presentation snapshot can supply progress without a bound construction ID.
        if (view?.Meta is {BridgeVersion:"0.6.20",IsAlive:true,EmpireIndex:>=0,EmpireGuid:>0,
                SandboxFrame:>=0,SeatObservationSequence:>0} m &&
            m.EmpireIndex<m.NumberOfMajorEmpires && m.CapturedAtUtc!=default &&
            !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
            view.UnavailableSections is {Count:0} && city is {Status:"City",SettlementGuid:>0,
                CurrentProductionStock:null,CurrentProductionInvested:>=0m,ObservedConstructionQueueLength:null,
                ConstructionQueue:{Count:0}} && view.Settlements?.Where(s=>s?.SettlementGuid==city.SettlementGuid)
                .Take(2).ToArray() is [var own] && ReferenceEquals(own,city))
            scope=" (UI snapshot. Queue entry and project scope unverified.)";
        return $"Reserve=`{reserve}`, QueueHeadInvested=`{invested}`{scope}";
    }

    public static string CatalogCost(AvailableConstructionDto item) =>
        Amount(ConstructionDuration.ObservedAmount(item.ProductionCostExact, item.ProductionCost));

    public static string PopulationCost(AvailableConstructionDto item) =>
        Amount(ConstructionDuration.ObservedAmount(item.PopulationInstantExact, item.PopulationInstantCost));

    public static string Amount(decimal? n) => n?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?";

    public string Duration => Label(Turns);
    public string SharedStatus(string estimate) => HasTailTimers && !string.IsNullOrEmpty(estimate)
        ? " [**PAUSED SHARED** 0/t here]" : IsShared && UnconfirmedFunding && !Blocked && !Besieged ?
        " [SHARED · city funding unverified]" : !IsShared || !Blocked && !Besieged ? estimate :
        Blocked?" [SHARED · local production paused]":" [SHARED · local contribution uncertain]";
    public string PooledTag(bool verbose = false)
    {
        if (!IsShared) return string.Empty;
        if(WithheldProjectEstimate)return " (no finite project ETA)";
        if(HasTailTimers)return " at city rate";
        if(ProjectTimer)return " (native project timer)";
        if(ProjectRate)return " (project rate)";
        if(UnconfirmedFunding)return " (project rate unverified)";
        if(UsesPool && !Rate.HasValue)return " (combined rate unknown)";
        if (!UsesPool || ActiveCities <= 1) return " own-rate";
        return verbose ? $" pooled across {ActiveCities} cities @ {CityReadings.SignedRate(Rate)}/t" : $" pooled {ActiveCities}c @{CityReadings.SignedRate(Rate)}/t";
    }
    public static string Label(long? turns) => turns is >= 0 ? turns.Value.ToString() : "?";

    // The simulator can still report a positive modifier during a
    // ScienceMode interval with zero income for the construction line.
    public static bool ReadingScienceMode(SettlementCompleteState city)=>
        city.LiveMeasures is {} measured &&
        (city.CityFlags?.Split(',',StringSplitOptions.TrimEntries).Contains("ScienceMode",StringComparer.OrdinalIgnoreCase)==true ||
         city.ScienceModeActive && measured.ExactYields?.Industry==0);

    public static decimal? ExactCityRate(SettlementCompleteState city)
    {
        if(ReadingScienceMode(city))
            return city.ScienceModeActive && !city.IndustryModeActive && city.LiveMeasures?.ExactYields?.Industry==0 ? 0m : null;
        if (CityReadings.IndustryAfter(city) is decimal actual) return actual;
        var amount = CityReadings.Industry(city);
        // The current snapshot exposes the observed net even when the optional
        // after-affinity property is unavailable. Only archived rows need the old mode fallback.
        if (!amount.HasValue || city.LiveMeasures?.ExactYields != null) return amount;
        return city.ScienceModeActive || city.CityFlags?.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase) == true
            ? 0m : amount;
    }

    public static float? CityRate(SettlementCompleteState city) => (float?)ExactCityRate(city);
    public static string RateText(SettlementCompleteState city) => CityReadings.SignedRate(ExactCityRate(city));

    public static string BuildLabel(AvailableConstructionDto item, float? rate) =>
        BuildLabelExact(item, CityReadings.Value(null, rate));

    private static bool HasCatalogQuote(AvailableConstructionDto item) =>
        item.NumberOfProductionTurns is >= 0 and < int.MaxValue && item.ExactTurnsToBuild == item.NumberOfProductionTurns;

    public static string CatalogTime(AvailableConstructionDto item, decimal? rate)
    {
        string duration = BuildLabelExact(item, rate);
        return duration == "?" ? duration : HasCatalogQuote(item) ? "UI " + duration : "est. " + duration;
    }

    public static string BuildLabelExact(AvailableConstructionDto item, decimal? rate) =>
        HasCatalogQuote(item)
            ? Label(item.NumberOfProductionTurns) : Label(ConstructionDuration.EstimateExact(
                ConstructionDuration.ObservedAmount(item.ProductionCostExact, item.ProductionCost), 0m, rate));

    public static bool IsParticipation(QueuedConstructionDto row, EmpireCompleteHumanView? view) =>
        row.Category == "EmpireWideConstructionParticipation" ||
        !string.IsNullOrWhiteSpace(row.DefinitionName) && view?.WondersAndProjects.EmpireWideConstructions.Any(p =>
            p.EmpireIndex == view.Meta.EmpireIndex && p.ParticipationDefinitionName == row.DefinitionName &&
            p.Status is "InConstruction" or "Freezed") == true;

    public static ConstructionQueueTiming For(QueuedConstructionDto row, SettlementCompleteState city, EmpireCompleteHumanView? view)
    {
        decimal? cost = ConstructionDuration.ObservedAmount(row.ProductionCostExact, row.ProductionCost);
        decimal? invested = ConstructionDuration.ObservedAmount(row.InvestedProductionExact, row.InvestedProduction);
        bool shared = IsParticipation(row, view);
        decimal? rate = ExactCityRate(city);
        bool pooled = false;
        int active = -1;
        bool sharedFrozen = false;
        int? nativeSharedTurns = null;
        EmpireWideConstructionDto? parent=null;
        bool nativeProjectRate=false,uncertain=false;
        if (shared && view != null)
        {
            var pool = EnginePanelInspector.ResolveSharedProjectPooledProgress(view, row.DefinitionName ?? "");
            cost = pool.RealCost;
            invested = pool.RealInvested;
            active = pool.ActiveCityCount;
            pooled = row.QueueIndex == 0 && active > 0;
            if (pooled) rate = pool.PooledActiveInd;
            if(row.QueueIndex==0 && active<0){uncertain=true;rate=null;}
            var ewc = EnginePanelInspector.FindOwnActiveSharedProject(view, row.DefinitionName ?? "");
            parent=ewc;
            if (ewc != null)
            {
                EnginePanelInspector.ReadNativeSharedProjectTiming(ewc, out sharedFrozen, out nativeSharedTurns);
                if(row.QueueIndex==0 && SharedProjectFunding.HasMembership(view,ewc) &&
                    (active<=0 || ewc.ParticipatingSettlementGuids?.Contains(city.SettlementGuid)!=true)){
                    uncertain=true;rate=pool.PooledActiveInd;
                }
                if (row.QueueIndex == 0 &&
                    ConstructionDuration.ObservedAmount(ewc.ProductionGainPerTurnExact, ewc.ProductionGainPerTurn) is decimal nativeRate)
                {
                    nativeProjectRate=true;rate=nativeRate;
                }
            }
        }

        int? ticks = shared && row.QueueIndex == 0
            ? (sharedFrozen ? null : (nativeSharedTurns ?? ConstructionDuration.EstimateExact(cost, invested, rate)))
            : ConstructionDuration.EstimateExact(cost, invested, rate);
        bool atRisk=row.QueueIndex>=0 && city.CityFlags?.Split(',',StringSplitOptions.TrimEntries)
            .Contains("Besieged",StringComparer.OrdinalIgnoreCase)==true;
        bool isBattleOrSiegeFlag =
            row.FailureFlags?.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) == true ||
            row.FailureFlags?.Contains("SettlementBesieged", StringComparison.OrdinalIgnoreCase) == true;
        bool isStandardPause = sharedFrozen || row.Presentation?.Frozen==true ||
                               OccupationReading.Captured(city) && !city.IsAbleToProduce || isBattleOrSiegeFlag;
        string? rawFlags = row.FailureFlags?.Trim();
        bool hasOtherQueueFlag = !isStandardPause && !string.IsNullOrEmpty(rawFlags) &&
                                 !string.Equals(rawFlags, "None", StringComparison.OrdinalIgnoreCase);
        // Settling camp snapshots may have only an explicit duration and no city yield.
        if (!shared && city.Status == "BeingSettled" && (view == null || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)) &&
            row.TurnsRemainingEstimate is >= 0f and < int.MaxValue)
            ticks = (int)Math.Ceiling(row.TurnsRemainingEstimate.Value);
        bool liveParticipation=shared && row.Category=="EmpireWideConstructionParticipation" &&
            view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        bool showUi=!liveParticipation || CurrentSharedUi(view!,row) && BoundProject(view,city,row);
        return new ConstructionQueueTiming(cost, invested, shared, active, pooled, rate, isStandardPause || hasOtherQueueFlag || atRisk || ticks < 0 ? null : ticks)
        {
            TailTimers=liveParticipation && showUi && row.QueueIndex>0 && active>0 && !isStandardPause &&
                !hasOtherQueueFlag && !atRisk ? TailReadings(view!,city,row,parent,ticks) : null,
            ProjectTimer=shared && row.QueueIndex==0 && nativeSharedTurns.HasValue,
            ProjectRate=nativeProjectRate,UnconfirmedFunding=uncertain,
            UiTurns = showUi && (row.QueueIndex == 0 || atRisk || hasOtherQueueFlag) ? DisplayedTurns(row) : null,
            DisplayedGainBasis = showUi && (!liveParticipation || city.IsAbleToProduce)
                ? SharedGainBasis(row, city, cost, invested, shared, isStandardPause || hasOtherQueueFlag || atRisk) : null,
            Blocked = isStandardPause || hasOtherQueueFlag,
            Besieged = atRisk,
            IsQueuedBehindHead = row.QueueIndex > 0,
            QueueFlagBlocked = hasOtherQueueFlag,
            QueueBlockFlags = hasOtherQueueFlag ? rawFlags : null
        }.RespectHeadClock(view,city,row,parent);
    }
}
