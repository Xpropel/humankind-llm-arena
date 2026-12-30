using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Offline regression: compare consecutive frames for the same player only.
// Retain scalar measurements rather than the entire previous world or other players' data.
internal sealed class PlayerChangesReplay
{
    private sealed record Frame(int Turn,string? Load,int Tick, PlayerCounters Counters, Dictionary<ulong, decimal?> Population,
        Dictionary<ulong, int> Tiles);

    private readonly Dictionary<(string Game, int Seat), Frame> _last = new();
    private int _pairs, _money, _influence, _fame, _stars, _research, _population, _movements, _checks;

    // A price or option elsewhere in the prompt can coincidentally equal the
    // current treasury. Check the stock line itself, at fixed-point resolution.
    internal static bool ContainsStocks(string prompt,PlayerCounters now)
    {
        const string heading="**Macro Yields & Stocks**";
        int start=prompt.IndexOf(heading,StringComparison.Ordinal);
        if (start<0)return false;
        int end=prompt.IndexOf('\n',start);
        var row=prompt[start..(end<0?prompt.Length:end)];
        bool Matches(string label,decimal? amount)
        {
            string prefix=label+"=`";
            int pos=row.IndexOf(prefix,StringComparison.Ordinal);
            if (pos<0)return false;
            pos+=prefix.Length;
            int last=row.IndexOf('`',pos);
            return last>pos && row[pos..last]==TreasuryReading.Stock(amount) &&
                (!amount.HasValue || decimal.TryParse(row.AsSpan(pos,last-pos),out var shown) && shown==amount);
        }
        return Matches("Money",now.Money) && Matches("Influence",now.Influence);
    }

    internal void Observe(EmpireCompleteHumanView view, string prompt, string empirePanel)
    {
        var m = view.Meta;
        var now = PlayerCounters.Read(view);
        if (now.Missing.Length==0 && !ContainsStocks(prompt,now))
            throw new InvalidDataException("Stock readback does not match the player view.");
        if (now.Missing.Length==0)_checks+=2;
        var key = (m.GameId, m.EmpireIndex);
        var next = new Frame(m.Turn, m.LoadId,m.SandboxFrame, now,
            view.Settlements.Where(c => c.SettlementGuid != 0).ToDictionary(c => c.SettlementGuid, CityReadings.Population),
            view.Military.OwnArmies.Where(a => a.ArmyGuid != 0).ToDictionary(a => a.ArmyGuid, a => a.TileIndex));
        // Reopening consecutive saves preserves GameId but starts an independent clock.
        if (_last.TryGetValue(key, out var before) && before.Turn + 1 == m.Turn &&
            !string.IsNullOrWhiteSpace(next.Load) && before.Load==next.Load && next.Tick>before.Tick)
        {
            _pairs++;
            var old = before.Counters;
            if (now.Money.HasValue && old.Money.HasValue && now.Money != old.Money)_money++;
            if (now.Influence.HasValue && old.Influence.HasValue && now.Influence != old.Influence)_influence++;
            if (now.Fame.HasValue && old.Fame.HasValue && now.Fame != old.Fame)
            {
                _fame++;
                Require(empirePanel, $"Fame {CityReadings.Text(now.Fame)} | rank");
            }
            if (now.Era != old.Era || now.Stars != old.Stars || now.Required != old.Required)
            {
                _stars++;
                if (now.Missing.Length == 0) Require(now.ChangesFrom(old), $"Stars={now.Stars}");
            }
            if (now.Queue != old.Queue || now.Research != old.Research || now.Completed != old.Completed)
            {
                _research++;
                if (now.Missing.Length == 0 && now.Queue != old.Queue) Require(now.ChangesFrom(old), $"Research={now.Queue}");
            }
            _population += next.Population.Count(x => before.Population.TryGetValue(x.Key, out var p) && x.Value.HasValue && p.HasValue && x.Value != p);
            _movements += next.Tiles.Count(x => before.Tiles.TryGetValue(x.Key, out var t) && x.Value != t);
        }
        _last[key] = next;
    }

    private void Require(string rendered, string expected)
    {
        if (!rendered.Contains(expected, StringComparison.Ordinal))
            throw new InvalidDataException("Current value missing from rendered data: " + expected.Split('=')[0]);
        _checks++;
    }

    public override string ToString() =>
        $"Player transitions={_pairs}, money={_money}, influence={_influence}, fame={_fame}, era/stars={_stars}, " +
        $"research={_research}, same-city population changes={_population}, same-army moves={_movements}, verified values={_checks}.";
}
