using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class OccupationReading
{
    public static bool Captured(SettlementCompleteState c)=>c?.Status=="City" &&
        !string.IsNullOrWhiteSpace(c.CityFlags) &&
        (int.TryParse(c.CityFlags.Trim(),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int raw)
            ? raw>=0 && (raw & 2)!=0
            : c.CityFlags.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Contains("Captured",StringComparer.OrdinalIgnoreCase));

    internal const string CaptureMechanicsNote =
        "[Reference only] Check the city panel for current stability and the diplomacy panel for available war terms. " +
        "See the settlements manual for liberate_settlement eligibility.";

    public static string City(EmpireCompleteHumanView v,SettlementCompleteState city)
    {
        if (!Captured(city))return "";
        string owner=city.OriginalEmpireIndex!=v.Meta.EmpireIndex && DiplomaticViewerRules.KnowsMajor(v.Meta,city.OriginalEmpireIndex)?
            $" · original owner E{city.OriginalEmpireIndex}":"";
        string available;
        if (city.IsAbleToProduce)
        {
            string extraFlags = FormatNonCapturedFlags(city);
            available = extraFlags.Length > 0 ? $"Production enabled ({extraFlags})" : "Production enabled";
        }
        else
        {
            string details = FormatRecoveryDiagnostics(v, city, captured: true);
            available = $"Production unavailable (captured-city lock; {details}; recheck production after a change in occupation). [Reference only] Blocked while captured: city_queue add/top/start_shared/shared, direct Money/Population buyout, city_workers toJob=Industry|Science. Allowed if natively valid: city_workers toJob=Food|Money, Influence buyout only when CanBuyWithInfluence=yes. An empty queue here needs no production order";
        }
        return $"[Captured city{owner}] {available}. {CaptureMechanicsNote}";
    }

    public static string FormatProductionUnavailableBrief(EmpireCompleteHumanView v, SettlementCompleteState city)
    {
        if (Captured(city))
        {
            string details = FormatRecoveryDiagnostics(v, city, captured: true);
            return $"Production unavailable (captured-city lock; {details})";
        }
        if (!string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase))
            return $"Production unavailable (Status={city.Status})";
        string nonCap = FormatRecoveryDiagnostics(v, city, captured: false);
        return $"Production unavailable (IsAbleToProduce=False; {nonCap})";
    }

    private static string FormatNonCapturedFlags(SettlementCompleteState city)
    {
        if (string.IsNullOrWhiteSpace(city.CityFlags) || city.CityFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var extra = city.CityFlags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(f => !f.Equals("Captured", StringComparison.OrdinalIgnoreCase) && !f.Equals("None", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return extra.Length > 0 ? "CityFlags=" + string.Join(", ", extra) : string.Empty;
    }

    private static string FormatRecoveryDiagnostics(EmpireCompleteHumanView v, SettlementCompleteState city, bool captured)
    {
        var parts = new List<string>(5);
        string flags = string.IsNullOrWhiteSpace(city.CityFlags) ? string.Empty : city.CityFlags.Trim();
        if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"CityFlags={flags}");
        if (city.ActiveSiege != null && !EnginePanelInspector.IsBridgeV063ZombieSiege(city.ActiveSiege, v))
            parts.Add($"ActiveSiege(siegeId={city.ActiveSiege.SiegeGuid})");
        if (v?.Military?.ActiveRansacks != null && city.Districts != null)
        {
            var cityTiles = city.Districts.Where(d => d != null && d.TileIndex >= 0).Select(d => d.TileIndex).ToHashSet();
            if (city.TileIndex >= 0) cityTiles.Add(city.TileIndex);
            var hit = v.Military.ActiveRansacks
                .Where(r => r != null && ActionAvailabilityEvaluator.IsAllocatedRansack(r) && cityTiles.Contains(r.TileIndex))
                .Select(r => $"Ransack@({r.Column},{r.Row}) {r.RemainingTurns}/{r.InitialDuration}t")
                .ToList();
            if (hit.Count > 0) parts.Add(string.Join(", ", hit));
        }
        if (city.Districts != null)
        {
            int ransackedDistricts = city.Districts.Count(d => d != null &&
                ((d.RansackHealthRatio is >= 0 and < 1) ||
                 (!string.IsNullOrWhiteSpace(d.InactiveFlags) && !d.InactiveFlags.Equals("None", StringComparison.OrdinalIgnoreCase))));
            if (ransackedDistricts > 0) parts.Add($"DamagedOrInactiveDistricts={ransackedDistricts}");
        }
        string statusNotes = FormatCapturedStatusTimers(city, includeLockKeywords: true);
        if (statusNotes.Length > 0) parts.Add(statusNotes);
        else if (captured) parts.Add("no explicit countdown timer reported");
        else if (parts.Count == 0) parts.Add("engine did not report a specific lock flag or timer");
        return string.Join("; ", parts);
    }

    public static string FormatProductionUnavailableLine(EmpireCompleteHumanView v, SettlementCompleteState city) =>
        $"- **Production Unavailable**: {FormatProductionUnavailableBrief(v, city)}. An empty queue here needs no production order.";

    private static string FormatCapturedStatusTimers(SettlementCompleteState city, bool includeLockKeywords = false)
    {
        if (city.ActiveStatuses == null || city.ActiveStatuses.Count == 0)
            return string.Empty;
        var notes = new List<string>(2);
        foreach (var st in city.ActiveStatuses)
        {
            if (st == null) continue;
            string def = st.DefinitionName ?? string.Empty;
            string cat = st.CategoryName ?? string.Empty;
            bool relevant = def.Contains("Capture", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Occup", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Resist", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Ransack", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Raze", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Pillage", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Revolt", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Mutin", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Anarch", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("Siege", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Capture", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Occup", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Resist", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Ransack", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Raze", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Pillage", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Revolt", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Mutin", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Anarch", StringComparison.OrdinalIgnoreCase) ||
                            cat.Contains("Siege", StringComparison.OrdinalIgnoreCase) ||
                            (includeLockKeywords &&
                             (def.Contains("Lock", StringComparison.OrdinalIgnoreCase) ||
                              def.Contains("Freeze", StringComparison.OrdinalIgnoreCase) ||
                              def.Contains("Suspend", StringComparison.OrdinalIgnoreCase) ||
                              cat.Contains("Lock", StringComparison.OrdinalIgnoreCase) ||
                              cat.Contains("Freeze", StringComparison.OrdinalIgnoreCase) ||
                              cat.Contains("Suspend", StringComparison.OrdinalIgnoreCase)));
            if (!relevant) continue;
            string label = !string.IsNullOrWhiteSpace(st.LocalizedName) ? st.LocalizedName.Trim() : def;
            if (label.Length == 0) continue;
            string timer = st.RemainingTurns == int.MaxValue ? "permanent"
                : (st.RemainingTurns >= 0 ? $"{st.RemainingTurns}t remaining" : "duration unknown");
            notes.Add($"{label} ({timer})");
        }
        return string.Join(", ", notes);
    }

    private static EmpireCityCountsDto? Counts(EmpireCompleteHumanView v) =>
        CityControlVisibility.Bound(v) ? v.Economy?.CityCounts : null;

    private static string Number(decimal? n)=>n?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)??"unknown";

    public static string Status(EmpireCompleteHumanView v)
    {
        var c=Counts(v);
        if (c==null || !(c.CapturedCityCount>0 || c.OccupiedCityCount>0))return "";
        return $"Your cities under occupation={Number(c.OccupiedCityCount)}. "+
            $"Foreign cities captured by you={Number(c.CapturedCityCount)}. "+
            "Only settlements in your current roster can receive city orders.";
    }

    private static string Control(EmpireCompleteHumanView v)
    {
        var c=Counts(v);
        return $"ControlledSettlements={Number(c?.SettlementCount)} | ControlledCities={Number(c?.CityCount)} "+
            $"(excludes captured cities) | OwnArmies={Number(c?.ArmyCount)}";
    }

    private static bool CountdownActive(TurnMetaAndVictoryState m) =>
        m.IsEliminationCountdownActive == true;

    private static string CountdownFacts(TurnMetaAndVictoryState m)
    {
        var parts = new List<string>(5);
        if (m.EliminationCountdownDuration is int dur) parts.Add($"EliminationCountdownDuration={dur}");
        if (m.IsEliminationCountdownActive is bool active) parts.Add($"IsEliminationCountdownActive={active}");
        if (m.IsEliminationCountdownAllowed is bool allowed) parts.Add($"IsEliminationCountdownAllowed={allowed}");
        if (m.HasAlreadyFoundACity is bool founded) parts.Add($"HasAlreadyFoundACity={founded}");
        if (m.IsAtAllOutWar is bool allOut) parts.Add($"IsAtAllOutWar={allOut}");
        return parts.Count == 0 ? "" : string.Join(" | ", parts);
    }

    private static string FormatCountdownReading(TurnMetaAndVictoryState m, bool includeActivityTag)
    {
        if (m.EliminationCountdown is not int n) return "unknown";
        if (m.IsEliminationCountdownActive == false && n < 0) return "inactive";
        string num = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!includeActivityTag) return num;
        return num + (m.IsEliminationCountdownActive == false ? " (inactive)" : " (activity unknown)");
    }

    public static string Alert(EmpireCompleteHumanView v)
    {
        var m=v.Meta;
        string facts=CountdownFacts(m);
        string factSuffix=facts.Length==0 ? "" : $" [{facts}]";
        if (!m.IsAlive)return "**[EMPIRE ELIMINATED]** IsAlive=False. EliminationCountdown = "+
            FormatCountdownReading(m, includeActivityTag: false)+factSuffix+".";
        if (!CountdownActive(m))return "";
        return $"**[ELIMINATION COUNTDOWN ACTIVE]** EliminationCountdown = {m.EliminationCountdown?.ToString()??"unknown"}{factSuffix}. "+
            Control(v)+". Active per engine IsEliminationCountdownActive=True. "+
            "CheckEliminationCountdownFor considers scenario permission and city history. Having zero settlements alone does not always start it. "+
            "The last unit cannot be disbanded, and surviving armies do not pause an active timer. "+
            "Depending on conditions, regaining a controlled/occupied/captured city or clearing the evaluated all-out-war/active-battle conditions may pause or clear the timer on re-check. "+
            "By rule, reaching 0 eliminates the empire. This reading confirms neither a camp reset nor the next decrement time. "+
            "Recheck IsAlive, IsEliminationCountdownActive and EliminationCountdown.";
    }

    public static void AppendPanel(StringBuilder text,EmpireCompleteHumanView v)
    {
        string warning=Alert(v);
        if (warning.Length!=0)text.AppendLine("- "+warning);
        else
        {
            string facts=CountdownFacts(v.Meta);
            string factSuffix=facts.Length==0 ? "" : " | "+facts;
            text.AppendLine("- IsAlive=True | EliminationCountdown = "+
                FormatCountdownReading(v.Meta, includeActivityTag: true)+factSuffix);
        }
        if (!v.Meta.IsAlive || !CountdownActive(v.Meta))text.AppendLine("- "+Control(v));
        var c=Counts(v);
        if (c==null)
        {
            text.AppendLine("- OccupiedCityCount=unknown | CapturedCityCount=unknown | VisibleOccupiedCenterTiles=unknown");
            return;
        }
        text.AppendLine("- "+EnginePanelInspector.FormatCityCounts(c));
        if (c.SettlementCount==0)text.AppendLine("- [0 Controlled Settlements] No city orders are available from this roster.");
        string control=Status(v);
        if (control.Length!=0)text.AppendLine("- "+control);
        if (c.CapturedCityCount>0 || c.OccupiedCityCount>0)text.AppendLine("- "+CaptureMechanicsNote);
        var visible=CityControlVisibility.Safe(v) ? v.Map?.VisibleOccupiedCities : null;
        string centers=visible==null ? "unknown" : "["+string.Join(",",visible.Select(x=>x.CenterTileIndex))+"]";
        text.AppendLine($"- OccupiedCityCount={Number(c.OccupiedCityCount)} | CapturedCityCount={Number(c.CapturedCityCount)} | "+
            $"VisibleOccupiedCenterTiles={centers}");
        if (!(c.OccupiedCityCount>0))return;
        if (visible==null)
        {
            text.AppendLine("- Current occupied-city locations unavailable.");
            return;
        }
        if (visible.Count == 0)
            text.AppendLine("- Occupied home cities with a confirmed visible center=0 (all occupied home city centers are currently hidden in Fog of War — move a unit into sight to observe them; details require current map visibility).");
        else
            text.AppendLine($"- Occupied home cities with a confirmed visible center={visible.Count}. "+
                "Details require current map visibility.");
        foreach (var row in visible)
        {
            var area=CityControlVisibility.Center(v,row);
            int tile=area.SettlementCenterTileIndex;
            string name=MapIdentity.Name(area.SettlementName,"City");
            text.AppendLine($"  - {name} @ ({tile%v.Meta.WorldWidth},{tile/v.Meta.WorldWidth}) | "+
                $"original E{row.OriginalEmpireIndex} | occupied by E{row.ControllerEmpireIndex} | observation only");
        }
    }
}
