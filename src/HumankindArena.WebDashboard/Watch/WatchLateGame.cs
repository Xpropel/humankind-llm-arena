using System.Text.Json;

namespace HumankindArena.WebDashboard;

internal sealed record WatchNuclearStrike(
    int? Instigator,
    int? Target,
    int? At,
    int? Radius,
    int? TurnLaunched,
    int? TurnToTrigger,
    bool? Canceled,
    int? TurnsUntilDetonation = null)
{
    public bool? IsCanceled => Canceled;
}

internal sealed record WatchCongressSummary(
    bool? SnapshotKnown,
    bool? CivicVoteUnlocked,
    bool? AnyActiveCivicVote,
    string ActiveCivicName,
    string ActiveCivicState,
    int? CivicBallotCount,
    bool? CrisisVoteUnlocked,
    int? ActiveCrisisCount,
    bool? ConsensusUnlocked,
    int? ConsensusCount);

internal sealed record WatchStealthSummary(
    int? OwnStealthArmies,
    int? OwnStealthDetails,
    int? AnonymousStealthSightings,
    double? OwnAgentHardCap,
    double? OwnAgentCount,
    double? OwnStealthDetectionBonus);

internal sealed record WatchAirMissileSummary(
    int? OwnSquadrons,
    int? VisibleForeignSquadrons,
    int? VisibleAirports,
    int? VisibleMissileSilos);

internal sealed record WatchLateGame(
    WatchNuclearStrike[]? NuclearStrikes,
    WatchCongressSummary? Congress,
    WatchStealthSummary? Stealth,
    WatchAirMissileSummary? AirAndMissiles);

internal sealed partial class WatchProjection
{
    private WatchLateGame? ReadLateGame()
    {
        var strikes = new List<WatchNuclearStrike>();
        var seenStrikeKeys = new HashSet<(int?, int?, int?, int?)>();
        int? ownSquadrons = null;
        bool ownSquadronsMissingInGod = false;
        int? foreignSquadrons = null;
        var visibleAirports = new HashSet<int>();
        var visibleSilos = new HashSet<int>();
        bool hasAirMissileData = false;
        WatchCongressSummary? congress = null;
        WatchStealthSummary? stealth = null;

        IEnumerable<KeyValuePair<int, JsonElement>> sources = God
            ? views
            : (views.TryGetValue(seat, out var selfView)
                ? new[] { new KeyValuePair<int, JsonElement>(seat, selfView) }
                : Array.Empty<KeyValuePair<int, JsonElement>>());

        foreach (var (viewer, v) in sources)
        {
            var m = v.Get("Military");
            if (m.ValueKind == JsonValueKind.Object)
            {
                if (m.Get("ActiveNuclearStrikes").ValueKind == JsonValueKind.Array)
                {
                    foreach (var st in m.Rows("ActiveNuclearStrikes"))
                    {
                        int? rawInst = st.Int("InstigatorEmpireIndex");
                        int? rawTgt = st.Int("TargetEmpireIndex");
                        int? at = st.Int("TargetTileIndex");
                        bool allowed = God || rawInst == seat || rawTgt == seat || (at is int atTile && Valid(atTile) && visible.Contains(atTile));
                        if (!allowed) continue;
                        int? inst = (rawInst is int ri && ri >= 0 && known.Contains(ri)) ? ri : null;
                        int? tgt = (rawTgt is int rt && rt >= 0 && known.Contains(rt)) ? rt : null;
                        int? tile = (at is int tv && Valid(tv) && (God || visible.Contains(tv))) ? tv : null;
                        int? turnToTrigger = WatchJson.NonNegative(st.Int("TurnToTrigger"));
                        var metaTurnEl = v.Get("Meta").Get("Turn");
                        int? currentTurn = metaTurnEl.ValueKind == JsonValueKind.Undefined
                            ? (turn >= 0 ? turn : (int?)null)
                            : WatchJson.NonNegative(metaTurnEl.ValueKind == JsonValueKind.Number && metaTurnEl.TryGetInt32(out int mt) ? mt : (int?)null);
                        int? turnsUntilDetonation = (turnToTrigger is int trigger && currentTurn is int now)
                            ? trigger - now
                            : (int?)null;
                        var key = (inst, tgt, tile, st.Int("TurnToTrigger"));
                        if (!seenStrikeKeys.Add(key)) continue;
                        strikes.Add(new WatchNuclearStrike(
                            inst,
                            tgt,
                            tile,
                            WatchJson.NonNegative(st.Int("Radius")),
                            WatchJson.NonNegative(st.Int("TurnLaunched")),
                            turnToTrigger,
                            st.Flag("IsCanceled"),
                            turnsUntilDetonation));
                    }
                }

                if (m.Get("AirportTileIndices").ValueKind == JsonValueKind.Array)
                {
                    hasAirMissileData = true;
                    foreach (var elem in m.Rows("AirportTileIndices"))
                    {
                        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int tile) && Valid(tile) && (God || visible.Contains(tile)))
                            visibleAirports.Add(tile);
                    }
                }

                if (m.Get("MissileSiloTileIndices").ValueKind == JsonValueKind.Array)
                {
                    hasAirMissileData = true;
                    foreach (var elem in m.Rows("MissileSiloTileIndices"))
                    {
                        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int tile) && Valid(tile) && (God || visible.Contains(tile)))
                            visibleSilos.Add(tile);
                    }
                }

                if (!God)
                {
                    if (m.Count("OwnSquadrons") is int oq) { hasAirMissileData = true; ownSquadrons = oq; }
                    if (m.Count("VisibleForeignSquadrons") is int fq) { hasAirMissileData = true; foreignSquadrons = fq; }
                }
                else
                {
                    if (m.Count("OwnSquadrons") is int oq)
                    {
                        hasAirMissileData = true;
                        ownSquadrons = ownSquadrons.HasValue ? ownSquadrons.Value + oq : oq;
                    }
                    else
                    {
                        ownSquadronsMissingInGod = true;
                    }
                }

                if (!God && stealth == null)
                    stealth = ProjectStealthSummary(v, m);
            }
            else if (God)
            {
                ownSquadronsMissingInGod = true;
            }

            if (congress == null && (!God || viewer == 0))
                congress = ProjectCongressSummary(v.Get("Diplomacy").Get("InternationalCongress"));
        }

        if (God && congress == null)
        {
            foreach (var v in views.Values)
            {
                congress = ProjectCongressSummary(v.Get("Diplomacy").Get("InternationalCongress"));
                if (congress != null) break;
            }
        }

        int? resolvedOwnSquadrons = (God && ownSquadronsMissingInGod) ? null : ownSquadrons;
        var airAndMissiles = hasAirMissileData
            ? new WatchAirMissileSummary(
                resolvedOwnSquadrons,
                foreignSquadrons,
                visibleAirports.Count,
                visibleSilos.Count)
            : null;

        if (strikes.Count == 0 && congress == null && stealth == null && airAndMissiles == null)
            return null;

        return new WatchLateGame(
            strikes.Count > 0 ? strikes.ToArray() : null,
            congress,
            stealth,
            airAndMissiles);
    }

    private static WatchCongressSummary? ProjectCongressSummary(JsonElement cong)
    {
        if (cong.ValueKind != JsonValueKind.Object) return null;
        var civic = cong.Get("ActiveCivicVote");
        int? ballotCount = null;
        if (civic.ValueKind == JsonValueKind.Object && civic.Get("ChoiceTallies").ValueKind == JsonValueKind.Array)
        {
            int sum = 0;
            bool allTalliesKnown = true;
            foreach (var tally in civic.Rows("ChoiceTallies"))
            {
                if (tally.Int("VoterCount") is int voters && voters >= 0)
                {
                    sum += voters;
                }
                else
                {
                    allTalliesKnown = false;
                    break;
                }
            }
            ballotCount = allTalliesKnown ? sum : null;
        }
        return new WatchCongressSummary(
            cong.Flag("SnapshotKnown"),
            cong.Flag("IsCivicVoteUnlocked"),
            cong.Flag("AnyActiveCivicVote"),
            civic.ValueKind == JsonValueKind.Object ? civic.Label("CivicName") : "",
            civic.ValueKind == JsonValueKind.Object ? civic.Label("State") : "",
            ballotCount,
            cong.Flag("IsCrisisVoteUnlocked"),
            WatchJson.NonNegative(cong.Int("ActiveCrisisVotesCount")) ?? cong.Count("ActiveCrisisVotes"),
            cong.Flag("IsIdeologicalConsensusUnlocked"),
            cong.Count("IdeologicalConsensuses"));
    }

    private static WatchStealthSummary? ProjectStealthSummary(JsonElement view, JsonElement military)
    {
        var late = view.Get("LateWarTelemetry");
        var prior = military.Get("StealthSummary");
        if (late.ValueKind != JsonValueKind.Object && prior.ValueKind != JsonValueKind.Object)
            return null;

        int? ownStealthArmies = prior.ValueKind == JsonValueKind.Object
            ? WatchJson.NonNegative(prior.Int("OwnStealthArmyCount"))
            : (military.Get("OwnArmies").ValueKind == JsonValueKind.Array
                ? military.Rows("OwnArmies").Count(a => a.Flag("IsInvisible") == true)
                : null);

        int? ownStealthDetails = late.ValueKind == JsonValueKind.Object
            ? late.Count("OwnArmyStealthDetails")
            : WatchJson.NonNegative(prior.Int("OwnStealthDetailCount"));

        // Anonymous aggregate count only: never expose sighting coordinates or foreign empire indices.
        int? anonymousSightings = late.ValueKind == JsonValueKind.Object
            ? late.Count("OwnStealthIntelSightings")
            : WatchJson.NonNegative(prior.Int("StealthIntelSightingCount"));

        var cap = late.ValueKind == JsonValueKind.Object ? late.Get("OwnAgentCap") : prior.Get("OwnAgentCap");
        double? hardCap = cap.ValueKind == JsonValueKind.Object ? cap.Value("AgentHardCap") : null;
        double? count = cap.ValueKind == JsonValueKind.Object ? cap.Value("AgentCountingTowardHardCap") : null;
        double? bonus = cap.ValueKind == JsonValueKind.Object ? cap.Value("StealthDetectionGlobalBonusExact") : null;

        if (ownStealthArmies == null && ownStealthDetails == null && anonymousSightings == null &&
            hardCap == null && count == null && bonus == null)
            return null;

        return new WatchStealthSummary(ownStealthArmies, ownStealthDetails, anonymousSightings, hardCap, count, bonus);
    }
}
