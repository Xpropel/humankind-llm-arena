using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

internal sealed class SeatConditions
{
    public int Seat { get; set; } = -1;
    public bool? Alive { get; set; }
    public int? Era { get; set; }
    public string? Culture { get; set; }
    public Dictionary<string,int> MinimumAccess { get; set; } = new();
    public Dictionary<string,int> ExactAccess { get; set; } = new();
    public int? MinCities { get; set; }
    public int? MinAircraft { get; set; }
    public bool? Besieging { get; set; }
    public int? MinOwnSquadrons { get; set; }
    // War participants include linked vassal conflicts. Direct wars are counted separately.
    public int? MinWars { get;set; }
    public int? MinDirectWars { get;set; }
    public int? MinLinkedConflicts { get;set; }
    public int? MinOccupiedCities { get;set; }
    public int? MinCapturedCities { get;set; }
    public int? MinControlledCities { get;set; }
    public int? MaxControlledCities { get;set; }
    public int? MinSurrenderDrafts {get;set;}
    public int? MinIncomingSurrenders {get;set;}
    public bool? CanAcceptDemandIntoDebt {get;set;}
    public int? MinActiveBattles { get;set; }
    public int? MinVisibleArmies { get;set; }
    public int? MinCampRequests { get;set; }
    public int? MinMercenaryContracts { get;set; }
    public int? MinIncomingDemands { get;set; }
    public int? MinIncomingProposals { get;set; }
    public int? MinOsmosis { get;set; }
    public int? MinNarrativeEvents { get;set; }
    public Dictionary<int,decimal> MinWarSupport {get;set;}=new();
    public int? MinArmies { get; set; }
    public bool? InBattle { get; set; }
    public bool? UnderSiege { get; set; }
    public int[] AtWarWith { get; set; } = Array.Empty<int>();
    public int[] AtPeaceWith { get; set; } = Array.Empty<int>();
    public Dictionary<int,string> Relations {get;set;}=new();
    public int? MinFame {get;set;}
    public int? MinPopulation {get;set;}
    public int? MinEraStars {get;set;}
    public string[] ActiveCityStatuses {get;set;}=Array.Empty<string>();
    public string[] BuiltDistricts {get;set;}=Array.Empty<string>();
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public OpeningConstruction[]? ConstructionChecks {get;set;}
    public int? MinEra { get; set; }
    public int? MinMoney { get; set; }
    public int? MinInfluence { get; set; }
    public decimal? ExactMoney {get;set;}
    public decimal? ExactInfluence {get;set;}
    public string[] CompletedTechnologies {get;set;}=Array.Empty<string>();
    public string[] QueuedTechnologies {get;set;}=Array.Empty<string>();
    public string[] ActiveCivicChoices {get;set;}=Array.Empty<string>();
    public string? BattlePhase {get;set;}
    public int? BattleRound {get;set;}
    public bool? ActingInBattle {get;set;}
    public string[] RequiredUnitAbilities { get; set; } = Array.Empty<string>();
    public string[] HistoricalCultures { get; set; } = Array.Empty<string>();
}

internal sealed class ScenarioPlan
{
    public string SourceTitle { get; set; } = "";
    public string? SourceFile { get; set; }
    public string? SourceSha256 { get; set; }
    public int SourceTurn { get; set; } = -1;
    public SessionNewGameRequest? NewGame { get; set; }
    public int TargetTurn { get; set; }
    public int SeatCount { get; set; }
    public string? CheckpointTitle { get; set; }
    public int TimeoutSeconds { get; set; } = 21600;
    public List<PreparationOrder> BeforeHandoff { get; set; } = new();
    public List<PreparationOrder> AtHandoff { get; set; } = new();
    public List<ExperimentStock> Stocks { get; set; } = new();
    public List<SeatConditions> Require { get; set; } = new();
    public string? ExpectedFingerprint { get; set; }
    public ScenarioPlayers? Players { get; set; }

    internal static JsonDocument Read(string file)
    {
        var doc=JsonDocument.Parse(File.ReadAllText(file));
        static void CheckUnique(JsonElement element)
        {
            if (element.ValueKind==JsonValueKind.Object)
            {
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var pair in element.EnumerateObject())
                {
                    if (!names.Add(pair.Name))throw new InvalidDataException("Duplicate JSON property in the experiment.");
                    CheckUnique(pair.Value);
                }
            }
            if (element.ValueKind==JsonValueKind.Array)
                foreach(var value in element.EnumerateArray())CheckUnique(value);
        }
        try {CheckUnique(doc.RootElement);return doc;}
        catch {doc.Dispose();throw;}
    }
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    public ExperimentSetup Setup(string id, long now) => new()
    {
        Id = id, SourceTitle = SourceTitle, SourceTurn = SourceTurn, TargetTurn = TargetTurn,
        InputTurns = BeforeHandoff.Select(s=>s.Turn).Distinct().ToList(),
        SeatCount = SeatCount, ExpiresUtcTicks = now + TimeSpan.TicksPerMinute*5, Stocks = Stocks
    };

    internal void Validate()
    {
        if (SeatCount<2 || SeatCount>10)throw new InvalidDataException("Supply the number of major seats in this save.");
        if (Players!=null && !Players.Valid(SeatCount,TargetTurn))
            throw new InvalidDataException("Players requires distinct seat indices and a positive Turns count.");
        if (AtHandoff==null || AtHandoff.Any(s=>s==null || !s.IsValid(SeatCount,TargetTurn,this)))
            throw new InvalidDataException("Use a supported opening order. Confirmed culture changes must precede the target turn.");
        PreparationOrder.ValidateCultureSteps(this);
        PreparationOrder.ValidateWonderSteps(this);
        PreparationOrder.ValidateGiftSteps(AtHandoff,SeatCount);
        PreparationOrder.ValidateOfferSteps(AtHandoff,SeatCount);
        PreparationOrder.ValidateSettlementSteps(AtHandoff,SeatCount);
        PreparationOrder.ValidateFieldSteps(this);
        PreparationOrder.ValidateAirSteps(this);
        PreparationOrder.ValidateFieldChoices(this);
        if (BeforeHandoff==null || BeforeHandoff.Any(s=>s==null || !s.IsValid(SeatCount)) ||
            !BeforeHandoff.Select(s=>s.Turn).SequenceEqual(BeforeHandoff.Select(s=>s.Turn).Order()))
            throw new InvalidDataException("Check the preparation order list, seat, allowed tools and chronological order.");
        long now = DateTime.UtcNow.Ticks;
        string id = Guid.NewGuid().ToString("N");
        if ((SourceFile==null)!=(SourceSha256==null) ||
            SourceFile!=null && (SourceTitle=="" || string.IsNullOrWhiteSpace(SourceFile) ||
                SourceSha256!.Length!=64 || !SourceSha256.All(Uri.IsHexDigit) ||
                Path.GetFileName(SourceFile)!=SourceTitle+".ctr" || SourceTitle.Equals("quick-save",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Use the original .ctr filename and matching SHA-256.");
        if (!Setup(id,now).Matches(id,SourceTitle,SourceTurn,now) || (SourceTitle == "") != (NewGame != null) ||
            NewGame != null && (NewGame.SlotCount != SeatCount || NewGame.EnableAllAi!=true || !string.IsNullOrEmpty(NewGame.LocalSetupId)) ||
            TimeoutSeconds <= 0 || Require == null || Require.Count > SeatCount ||
            CheckpointTitle != null && (!ExperimentFiles.IsNewSaveTitle(CheckpointTitle) ||
                CheckpointTitle.Equals(SourceTitle,StringComparison.OrdinalIgnoreCase)) ||
            ExpectedFingerprint != null && (ExpectedFingerprint.Length != 64 || !ExpectedFingerprint.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Check source type, exact turn, seat count, stocks, fingerprint and unused checkpoint title.");
        bool reentry = TrialReentry.Declared(this);
        var seats = new HashSet<int>();
        foreach (var r in Require)
        {
            if (r == null || !OpeningDecisions.Valid(r,SeatCount) || !seats.Add(r.Seat) || r.Seat < 0 || r.Seat >= SeatCount || r.Era < 0 || r.MinEra < 0 ||
                r.Alive == false && Players != null && Players.Seats.Contains(r.Seat) && !reentry ||
                r.MinEra > r.Era || r.MinCities < 0 || r.MinAircraft < 0 || r.MinOwnSquadrons < 0 || r.MinArmies < 0 ||
                r.Culture != null && string.IsNullOrWhiteSpace(r.Culture) ||
                r.ConstructionChecks?.Any(c=>c==null || !c.Valid())==true ||
                r.AtWarWith == null || r.AtPeaceWith == null || r.ExactAccess == null || r.MinimumAccess == null ||
                r.RequiredUnitAbilities == null || r.RequiredUnitAbilities.Any(string.IsNullOrWhiteSpace) ||
                r.MinFame<0 || r.MinEraStars<0 || r.MinPopulation<0 ||
                r.Relations==null || r.Relations.Any(pair=>pair.Key<0 || pair.Key>=SeatCount || pair.Key==r.Seat ||
                    string.IsNullOrWhiteSpace(pair.Value) || r.AtPeaceWith.Contains(pair.Key) && pair.Value!="Peace" ||
                    r.AtWarWith.Contains(pair.Key) && pair.Value=="Peace") ||
                new[]{r.HistoricalCultures,r.CompletedTechnologies,r.QueuedTechnologies,r.ActiveCivicChoices,r.ActiveCityStatuses,r.BuiltDistricts}
                    .Any(list=>list==null || list.Any(string.IsNullOrWhiteSpace) || list.Length!=list.Distinct().Count()) ||
                r.BattleRound<0 || r.BattlePhase!=null && string.IsNullOrWhiteSpace(r.BattlePhase) ||
                r.InBattle==false && (r.BattlePhase!=null || r.BattleRound.HasValue || r.ActingInBattle==true) ||
                r.AtWarWith.Concat(r.AtPeaceWith).Any(n => n<0 || n>=SeatCount || n==r.Seat) ||
                r.AtWarWith.Intersect(r.AtPeaceWith).Any() ||
                r.ExactAccess.Concat(r.MinimumAccess).Any(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Value<0))
                throw new InvalidDataException("Invalid seat condition or duplicate seat.");
        }
    }

    internal IEnumerable<string> Check(IReadOnlyDictionary<int, EmpireCompleteHumanView> views,bool beforeOrders=false)
    {
        if (views.Count != SeatCount || Enumerable.Range(0,SeatCount).Any(i =>
            !views.TryGetValue(i,out var v) || v.Meta.EmpireIndex != i || v.Meta.Turn != TargetTurn ||
            v.Meta.IsAlive && v.UnavailableSections.Count > 0))
        {
            yield return "Incomplete or mismatched group.";
            yield break;
        }
        foreach (var missing in PreparationOrder.CheckCultures(this,views,beforeOrders))yield return missing;
        if (beforeOrders || AtHandoff.Count==0)
        foreach (var s in Stocks)
        {
            var e = views[s.Seat].Economy;
            if (s.Money.HasValue && !BalanceReading.Matches(e.MoneyStock,e.MoneyStockExact,s.Money.Value)) yield return $"E{s.Seat} money readback";
            if (s.Influence.HasValue && !BalanceReading.Matches(e.InfluenceStock,e.InfluenceStockExact,s.Influence.Value)) yield return $"E{s.Seat} influence readback";
        }
        if (beforeOrders)yield break;
        if (Players?.Seats != null)
        {
            foreach (int pSeat in Players.Seats)
            {
                if (pSeat >= 0 && pSeat < SeatCount && !views[pSeat].Meta.IsAlive &&
                    Require.All(r => r.Seat != pSeat || !r.Alive.HasValue))
                    yield return $"E{pSeat} alive";
            }
        }
        foreach (var r in Require)
        {
            var v = views[r.Seat];
            string who = $"E{r.Seat} ";
            foreach (string missing in OpeningDecisions.Check(r,v))yield return who+missing;
            if (r.ConstructionChecks!=null)
                foreach (var check in r.ConstructionChecks)
                    if (!check.Matches(v,r.Seat))yield return who+"construction "+check.Kind;
            var culture = v.EraAndCulture;
            var mil = v.Military;
            if (r.Alive.HasValue && r.Alive.Value != v.Meta.IsAlive) yield return who+"alive";
            if (r.Era.HasValue && r.Era != culture.CurrentEraIndex || r.MinEra > culture.CurrentEraIndex)
                yield return who+"era";
            if (r.Culture != null && r.Culture != culture.CurrentFactionName) yield return who+"culture";
            if (r.HistoricalCultures.Except(culture.HistoricalFactionNames).Any()) yield return who+"past cultures";
            if (r.MinMoney.HasValue && !(BalanceReading.Money(v.Economy) >= r.MinMoney.Value) ||
                r.MinInfluence.HasValue && !(BalanceReading.Influence(v.Economy) >= r.MinInfluence.Value)) yield return who+"stock";
            if (r.ExactMoney.HasValue && !BalanceReading.Matches(v.Economy.MoneyStock,v.Economy.MoneyStockExact,r.ExactMoney.Value))yield return who+"final money";
            if (r.ExactInfluence.HasValue && !BalanceReading.Matches(v.Economy.InfluenceStock,v.Economy.InfluenceStockExact,r.ExactInfluence.Value))yield return who+"final influence";
            if (r.CompletedTechnologies.Except(v.Technology.AllTechnologies.Where(t=>t.State=="Completed").Select(t=>t.DefinitionName)).Any())
                yield return who+"completed technologies";
            if (r.QueuedTechnologies.Except(v.Technology.Queue.Select(t=>t.DefinitionName)).Any())yield return who+"research queue";
            if (r.ActiveCivicChoices.Except(v.CultureAndCivics.Civics.Select(t=>t.ActiveChoiceName)).Any())yield return who+"civic choice";
            var battles=mil.ActiveBattles.Where(b=>b.ViewerTurn?.EmpireIndex==r.Seat && !b.IsFinished &&
                (r.BattlePhase==null || b.BattleState==r.BattlePhase) && (!r.BattleRound.HasValue || r.BattleRound==b.CurrentRound));
            if ((r.BattlePhase!=null || r.BattleRound.HasValue) && !battles.Any())yield return who+"battle phase or round";
            if (r.ActingInBattle.HasValue && r.ActingInBattle!=battles.Any(b=>TacticalRules.IsOurPhase(b,r.Seat)))
                yield return who+"tactical input";
            if (r.MinFame.HasValue && !(TreasuryReading.Amount(v.Meta.OwnFame,v.Meta.OwnFameExact)>=r.MinFame.Value))
                yield return who+"fame";
            if (r.MinEraStars>culture.EraStarsEarned) yield return who+"era stars";
            var cities=v.Settlements.Where(s=>s.Status=="City").ToArray();
            if (r.MinPopulation.HasValue && (cities.Any(city=>CityReadings.Population(city)==null) ||
                cities.Sum(city=>CityReadings.Population(city)) < r.MinPopulation.Value)) yield return who+"city population";
            if (r.ActiveCityStatuses.Except(cities.SelectMany(c=>c.ActiveStatuses).Where(
                HumankindArena.CliHost.EnginePanelInspector.IsStatusCurrentlyActive).Select(a=>a.DefinitionName)).Any())
                yield return who+"city status";
            if (r.BuiltDistricts.Except(cities.SelectMany(c=>c.Districts).Select(a=>a.DefinitionName)).Any())yield return who+"districts";
            if (r.MinCities > v.Economy.CityCountingTowardCap) yield return who+"cities";
            if (r.MinOwnSquadrons > mil.OwnSquadrons.Count(s => s.OwnerEmpireIndex == r.Seat && s.OwnRosterVerified == true))
                yield return who+"air force";
            if (r.MinAircraft > mil.OwnSquadrons.Where(s=>s.OwnerEmpireIndex==r.Seat && s.OwnRosterVerified==true).Sum(s=>s.UnitCount))
                yield return who+"aircraft";
            if (r.Besieging.HasValue && r.Besieging!=mil.ActiveSieges.Any(s=>s.BesiegerEmpireIndex==r.Seat))
                yield return who+"besieging";
            if (r.MinArmies > mil.OwnArmies.Count) yield return who+"armies";
            if (r.InBattle.HasValue && r.InBattle != mil.ActiveBattles.Any(b => !b.IsFinished && b.ViewerTurn?.EmpireIndex == r.Seat))
                yield return who+"battle";
            if (r.UnderSiege.HasValue && r.UnderSiege != mil.ActiveSieges.Any(s => s.DefenderEmpireIndex == r.Seat))
                yield return who+"siege";
            foreach (int n in r.AtWarWith.Concat(r.AtPeaceWith))
                if (!v.Diplomacy.MajorRelations.Any(rel=>rel.OtherEmpireIndex==n &&
                    (r.AtWarWith.Contains(n)?rel.IsAtWar==true:rel.IsAtWar==false && rel.DiplomaticState=="Peace")))
                    yield return who+"relation to E"+n;
            foreach (var pair in r.Relations)
                if (!v.Diplomacy.MajorRelations.Any(rel=>rel.OtherEmpireIndex==pair.Key && rel.DiplomaticState==pair.Value))
                    yield return who+"diplomatic state with E"+pair.Key;
            foreach (var name in r.ExactAccess.Keys.Union(r.MinimumAccess.Keys))
            {
                var found = v.Economy.Resources.Where(x => x.Name == name && x.IsDiscovered).ToArray();
                if (found.Length != 1 || ResourceLedger.Access(found[0]) is not decimal access ||
                    r.ExactAccess.TryGetValue(name,out int n) && access != n ||
                    r.MinimumAccess.TryGetValue(name,out int k) && access < k) yield return who+"access "+name;
            }
            var tags = mil.OwnArmies.SelectMany(a => a.Units).Concat(mil.OwnSquadrons.SelectMany(s => s.Units))
                .Where(u => u.OwnAbilityTags != null).SelectMany(u => u.OwnAbilityTags);
            if (r.RequiredUnitAbilities.Except(tags).Any()) yield return who+"unit ability";
        }
        if (ExpectedFingerprint != null && !ExpectedFingerprint.Equals(Fingerprint(views),StringComparison.OrdinalIgnoreCase))
            yield return "Starting state fingerprint differs.";
    }

    // A comparison of meaningful initial conditions, not a claim of bitwise deterministic future play.
    internal static object[] Describe(IReadOnlyDictionary<int, EmpireCompleteHumanView> views) =>
        views.OrderBy(p=>p.Key).Select(p =>
        {
            var v = p.Value;
            var m = v.Military;
            var e = v.Economy;
            var a = v.EraAndCulture;
            return (object)new
            {
                Seat=p.Key,v.Meta.Turn,v.Meta.IsAlive,OwnFame=TreasuryReading.Amount(v.Meta.OwnFame,v.Meta.OwnFameExact),a.CurrentEraIndex,a.CurrentFactionName,
                a.HistoricalFactionNames,a.EraStarsEarned,a.NextFactionName,a.IsNextFactionConfirmed,
                Rules=new {FingerprintVersion=OpeningDecisions.Version,v.Meta.FameLeaderboardEnabled,v.Meta.GameSpeedMultiplier,v.Meta.GlobalEndGameStatus,EndRule=v.Meta.EndGame?.ActiveDefinitionName,
                    v.Meta.WorldWidth,v.Meta.WorldHeight,v.Meta.WorldWrap,DiplomacyExpansionActive=v.Diplomacy.ExpansionActive},
                Stars=a.EraStars.OrderBy(x=>x.DefinitionName,StringComparer.Ordinal)
                    .Select(x=>new{x.DefinitionName,CurrentScore=CityReadings.Value(x.CurrentScoreExact,x.CurrentScore),
                        x.UnlockedLevel,x.MaxLevel,NextThreshold=CityReadings.Value(x.NextThresholdExact,x.NextThreshold),
                        ExtraThreshold=CityReadings.Value(x.ExtraThresholdExact,x.ExtraThreshold),x.AllThresholdsExact}),
                SwayStock=TreasuryReading.Amount(e.SwayStock,e.SwayStockExact),e.RevolutionPointStock,
                EmpirePollutionStock=TreasuryReading.Amount(e.EmpirePollutionStock,e.EmpirePollutionStockExact),
                GlobalPollutionStock=TreasuryReading.Amount(e.GlobalPollutionStock,e.GlobalPollutionStockExact),
                MoneyStock=BalanceReading.Money(e),InfluenceStock=BalanceReading.Influence(e),
                MoneyNet=TreasuryReading.MoneyNet(e),InfluenceNet=TreasuryReading.InfluenceNet(e),ResearchNet=TreasuryReading.Science(e),
                e.CityCountingTowardCap,v.Meta.EliminationCountdown,
                // The reader verifies the actor, turn and frame before the projection.
                // A frame number belongs in the source record, never the experiment key.
                CityCounts=e.CityCounts is not {} counts ? null : new {
                    counts.ArmyCount,counts.SettlementCount,counts.CityCount,counts.CityInConstructionCount,
                    counts.OccupiedCityCount,counts.CapturedCityCount },
                OccupiedCenters=v.Map.VisibleOccupiedCities?.OrderBy(row=>row.CenterTileIndex).Select(row=>new{
                    row.SettlementGuid,row.TerritoryIndex,row.CenterTileIndex,row.OriginalEmpireIndex,
                    row.ControllerEmpireIndex,row.IsCaptured}),
                Access=e.Resources.Where(r=>r.IsDiscovered).OrderBy(r=>r.Name,StringComparer.Ordinal)
                    .Select(r=>new { r.Name,r.MapResourceName,r.HasAppeared,
                        TotalAccessCount=TreasuryReading.Amount(r.TotalAccessCount,r.TotalAccessCountExact),
                        r.ProducedAccessCount,r.ExtractedInOwnTerritories,r.DepositsInOwnTerritories }),
                Cities=v.Settlements.OrderBy(c=>c.SettlementGuid).Select(c=>new{
                    c.SettlementGuid,c.TileIndex,c.Status,c.OriginalEmpireIndex,c.CityFlags,c.Population,c.StabilityCurrent,c.StabilityTarget,
                    c.GrowthStock,c.GrowthNet,c.IsCapital,c.Yields,ExactYields=c.LiveMeasures?.ExactYields,Growth=c.LiveMeasures?.Growth,
                    c.CurrentProductionStock,c.CurrentProductionInvested,c.PopulationAssignmentPolicyName,
                    c.InfluenceBreakdownAvailable,
                    InfluenceSources=c.InfluenceBreakdown.Select(x=>new{x.BaseValueCode,x.GainRaw,x.TerritoryIndex}),
                    Workplaces=c.Workplaces.OrderBy(x=>x.WorkplaceType,StringComparer.Ordinal)
                        .Select(x=>new{x.WorkplaceType,x.AssignedPopulation,x.MaxSlots}),
                    Statuses=c.ActiveStatuses.Where(HumankindArena.CliHost.EnginePanelInspector.IsStatusCurrentlyActive)
                        .OrderBy(x=>x.DefinitionName,StringComparer.Ordinal).ThenBy(x=>x.TurnWhenApplied)
                        .Select(x=>new{x.DefinitionName,x.TurnWhenApplied,x.RemainingTurns,x.State}),
                    Queue=c.ConstructionQueue.OrderBy(q=>q.QueueIndex).Select(q=>new{q.DefinitionName,q.TargetTileIndex,q.InvestedProduction,q.InvestedProductionExact}),
                    Districts=c.Districts.OrderBy(d=>d.TileIndex).Select(d=>new{d.TileIndex,d.DefinitionName,d.Status,d.HealthRatio,d.InactiveFlags}),
                    Built=c.BuiltInfrastructures.Select(t=>t.DefinitionName).OrderBy(n=>n,StringComparer.Ordinal)}),
                Science=new {v.Technology.QueueObserved,
                    CurrentResearchStock=TreasuryReading.Amount(v.Technology.CurrentResearchStock,v.Technology.ResearchStockExact),
                    Completed=v.Technology.AllTechnologies.Where(t=>t.State=="Completed").Select(t=>t.DefinitionName).OrderBy(n=>n,StringComparer.Ordinal),
                    Queue=v.Technology.Queue.OrderBy(q=>q.QueueIndex).Select(q=>new{q.DefinitionName,q.CostExact,q.ExactTurnsRemaining,InvestedScience=CityReadings.Value(q.InvestedScienceExact,q.InvestedScience)}),
                    Eligibility=v.Technology.AllTechnologies.OrderBy(n=>n.DefinitionName,StringComparer.Ordinal)
                        .Select(n=>new {n.DefinitionName,n.State,n.IsInQueue,n.PrerequisiteSatisfied}),
                    Links=v.Technology.QueueConstraints?.OrderBy(x=>x.Parent,StringComparer.Ordinal)
                        .ThenBy(x=>x.Child,StringComparer.Ordinal).Select(x=>new{x.Parent,x.Child})},
                Civics=v.CultureAndCivics.Civics.Where(c=>!string.IsNullOrWhiteSpace(c.ActiveChoiceName))
                    .OrderBy(c=>c.DefinitionName,StringComparer.Ordinal).Select(c=>new{c.DefinitionName,c.ActiveChoiceName,c.Status}),
                Faith=new {v.Religion.StateReligionIndex,v.Religion.IsAtheist,v.Religion.IsSecular,v.Religion.FollowersCount},
                v.Diplomacy.LiegeEmpireIndex,Vassals=v.Diplomacy.VassalEmpireIndices.Order(),
                Grievances=v.Diplomacy.Grievances.OrderBy(x=>x.AggrievedEmpireIndex).ThenBy(x=>x.OffenderEmpireIndex)
                    .ThenBy(x=>x.Index).Select(x=>new{x.Index,x.AggrievedEmpireIndex,x.OffenderEmpireIndex,x.GrievanceType,
                        x.TurnCreated,x.Status,x.LinkedDemandIndex,x.TargetTerritoryIndex,MoneyValue=TreasuryReading.Amount(x.MoneyValue,x.MoneyValueExact)}),
                Demands=v.Diplomacy.Demands.Select(x=>new{
                        Index=x.InitiatorEmpireIndex==v.Meta.EmpireIndex?(int?)x.Index:null,
                        x.InitiatorEmpireIndex,x.TargetEmpireIndex,x.TurnCreated,x.GrievanceType,x.Status,
                        MoneyValue=TreasuryReading.Amount(x.MoneyValue,x.MoneyValueExact),x.TargetTerritoryIndex,x.TargetGainParamName,
                        WarScoreCost=TreasuryReading.Amount(x.WarScoreCost,x.WarScoreCostExact),x.GrievanceCount,x.TargetGainType,
                        Conversion=TreasuryReading.Amount(x.ConversionGain,x.ConversionGainExact)})
                    .OrderBy(row=>JsonSerializer.Serialize(row),StringComparer.Ordinal),
                PeaceOffers=v.Diplomacy.SurrenderPropositions.OrderBy(x=>x.WinnerEmpireIndex).ThenBy(x=>x.LoserEmpireIndex)
                    .Select(x=>new{x.WinnerEmpireIndex,x.LoserEmpireIndex,x.EmpireToFill,
                        ProposedAtTurn=SurrenderBinding.IsDraft(x)?null:x.ProposedAtTurn,
                        IsForced=SurrenderBinding.IsDraft(x)?null:x.IsForced,
                        x.Status,x.EditorSlot,x.ReceivesEdits,x.MustIncludeDemands,x.IncludedTermsComplete,
                        x.SubmissionIncluded,x.MoneyRetributionIncluded,x.MoneyRetributionCount,
                        OverallDemandCost=TreasuryReading.Amount(x.OverallDemandCost,x.OverallDemandCostExact),
                        IncludedDemandCost=TreasuryReading.Amount(x.IncludedDemandCost,x.IncludedDemandCostExact),
                        MoneyRetributionGainPer=TreasuryReading.Amount(x.MoneyRetributionGainPer,x.MoneyRetributionGainPerExact),
                        SubmissionWarCost=TreasuryReading.Amount(x.SubmissionWarCost,x.SubmissionWarCostExact),
                        WinnerWarScore=TreasuryReading.Amount(x.WinnerWarScore,x.WinnerWarScoreExact),
                        IncludedTerritoriesCost=TreasuryReading.Amount(x.IncludedTerritoriesCost,x.IncludedTerritoriesCostExact),
                        Demands=x.DemandTerms.Where(t=>t.Included).Select(t=>new{
                            DemandIndex=x.WinnerEmpireIndex==v.Meta.EmpireIndex?(int?)t.DemandIndex:null,
                            t.ClaimCreated,t.GrievanceType,t.NumberOfGrievances,t.DemandGainType,t.CurrentStatus,t.CurrentValidity,
                            t.TargetTerritoryIndex,t.TargetGainParamName,t.MoneyPerGrievance,t.MoneyPerGrievanceExact,t.MoneyAmount,
                            t.WarCostPerGrievanceExact,
                            MoneyGainedForObsolescence=DemandIdentity.ActiveList(v.Meta)?null:t.MoneyGainedForObsolescence,
                            t.ConversionGainExact})
                            .OrderBy(term=>JsonSerializer.Serialize(term),StringComparer.Ordinal),
                        Territories=x.IncludedTerritoryIndices.Order()}),
                Relations=v.Diplomacy.MajorRelations.OrderBy(r=>r.OtherEmpireIndex)
                    .Select(r=>new{r.OtherEmpireIndex,r.OtherEraIndex,r.OtherIsAlive,r.IsFullyKnown,r.IsAtWar,r.DiplomaticState,r.ActiveAgreements,
                        MyLeverageStock=v.Diplomacy.ExpansionActive==true ? TreasuryReading.Amount(r.MyLeverageStock,r.MyLeverageStockExact) : null,
                        r.TurnWhenStateBegun,r.MyWarSupport,r.TheirWarSupportKnown,
                        r.TheirWarSupport,Licenses=r.ExternalTrade?.Offers?
                        .Where(x=>x.PurchasedCount>0 || x.SharedCount>0 || x.ValidAccesses?.Count>0 || x.FrozenAccesses?.Count>0)
                        .OrderBy(x=>x.ResourceType,StringComparer.Ordinal).ThenBy(x=>x.ResourceName,StringComparer.Ordinal)
                        .Select(x=>new{x.ResourceType,x.ResourceName,x.PurchasedCount,x.SharedCount,
                            Active=x.ValidAccesses?.OrderBy(r=>r.Value).ThenBy(r=>r.ShortSupply).ThenBy(r=>r.LeechedResources),
                            Frozen=x.FrozenAccesses?.OrderBy(r=>r.Value).ThenBy(r=>r.ShortSupply).ThenBy(r=>r.LeechedResources)})}),
                Discovered=v.Map.ExploredTileCount,Visible=v.Map.VisibleTileCount,
                MapDigest=PlayerMapDigest(v),
                Projects=OpeningProjectEvidence.Describe(v.WondersAndProjects,p.Key),
                Decisions=OpeningDecisions.Describe(v),
                Wars=v.Diplomacy.MajorRelations.Where(r=>r.IsAtWar==true).OrderBy(r=>r.OtherEmpireIndex)
                    .Select(r=>new {r.OtherEmpireIndex,r.WarInitiatorEmpireIndex,r.WarStartingTurn,r.MyWarSupport,r.TheirWarSupport,
                        r.WarScoreStatus,r.MyWarScore,r.TheirWarScore,r.MyCurrentWarScoreExact,r.TheirCurrentWarScoreExact}),
                Armies=m.OwnArmies.OrderBy(x=>x.ArmyGuid).Select(x=>new {x.ArmyGuid,x.TileIndex,x.State,x.IsLocked,x.IsRetreating,x.IsAutoExplore,
                    x.GoToDestinationTileIndex,x.GoToDestinationTurn,Units=x.Units.OrderBy(u=>u.UnitGuid).Select(u=>new {u.UnitGuid,u.DefinitionName,u.HealthRatio,MovementRatio=TreasuryReading.Amount(u.MovementRatio,u.MovementRatioExact)})}),
                Squadrons=m.OwnSquadrons.OrderBy(x=>x.SquadronGuid).Select(x=>new {x.SquadronGuid,x.TileIndex,x.UnitCount,x.SquadronState,
                    Units=x.Units.OrderBy(u=>u.UnitGuid).Select(u=>new{u.UnitGuid,u.DefinitionName,u.HealthRatio,MovementRatio=TreasuryReading.Amount(u.MovementRatio,u.MovementRatioExact),u.IsPatrolling})}),
                Battles=m.ActiveBattles.Where(x => x.ViewerTurn?.EmpireIndex == p.Key)
                    .OrderBy(x=>x.BattleGuid).Select(x=>new {x.BattleGuid,x.BattleState,x.CurrentRound,x.EmpirePlayingIndex,
                        x.AttackerEmpireIndex,x.DefenderEmpireIndex,x.ViewerTurn.DeploymentReady,x.ViewerTurn.ForceAIControl,
                        x.IsFinished,x.MaximumRoundCount,Input=OpeningDecisions.BattleInputs(x.ViewerTurn),
                        Participants=x.Report?.Units?.OrderBy(u=>u.EmpireIndex).ThenBy(u=>u.TileIndex).ThenBy(u=>u.BattleUnitGuid)
                            .Select(u=>new{u.EmpireIndex,u.BattleUnitGuid,u.BattleUnitState,u.TileIndex,u.DefinitionName,u.HealthRatio,u.CanAttack,u.CanMove,
                                Input=u.EmpireIndex==p.Key ? OpeningDecisions.UnitInput(u.ViewerTurn) : null})}),
                Sieges=m.ActiveSieges.OrderBy(x=>x.BattleGuid).ThenBy(x=>x.SiegeGuid).Select(x=>new{
                    x.BattleGuid,x.SiegeState,x.SiegeGuid,x.SettlementGuid,x.ViewerRole,x.SiegeDataStale,
                    x.BesiegerEmpireIndex,x.DefenderEmpireIndex,x.WaitingForBesiegerFirstAction,
                    x.CanLaunchAssault,x.CanLaunchSortie,x.SiegeWorksStock,x.SiegeWorksNet,x.SiegeWorksMax,
                    x.SiegeEnginesCount,x.CurrentMilitiaCount,x.MilitiaFatigueStock,x.MilitiaFatigueNet,
                    Fortification=TreasuryReading.Amount(x.SettlementFortification,x.SettlementFortificationExact)})
            };
        }).ToArray();

    // Include actual explored and visible positions. Two maps with equal counts can
    // present different decisions. Never put the digest in the player's own tools.
    private static string PlayerMapDigest(EmpireCompleteHumanView v)
    {
        var cells=v.Map.ExploredHexTiles.OrderBy(x=>x.TileIndex).Select(x=>new{x.TileIndex,x.VisibilityState,
            x.TerritoryIndex,x.DistrictName,x.ResourceDepositName,x.VisibleArmyGuid,x.VisibleSquadronGuid});
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cells)));
    }

    internal static string Fingerprint(IReadOnlyDictionary<int, EmpireCompleteHumanView> views) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Describe(views))));
}
