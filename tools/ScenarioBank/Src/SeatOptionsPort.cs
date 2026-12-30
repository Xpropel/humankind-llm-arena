using System.Globalization;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/seat_options.py (operator-only search fields from one
/// already-validated player perspective).
/// </summary>
public static partial class SeatOptionsPort
{
    private const long NoneIndex = 0L - 1L;
    private const decimal MaxInt32Dec = 2147483647m;
    private const decimal MinInt32NegDec = -2147483648m;

    private static readonly HashSet<string> DiplomacyActions = new(StringComparer.Ordinal)
    {
        "DeclareFormalWar", "DeclareSurpriseWar", "ProposeAllianceTreaty",
        "ProposeEndWarTreaty", "DeclareEndOfAlliance", "ProposeEconomicalAgreement",
        "ProposeMilitaryAgreement", "ProposeCulturalAgreement", "ProposeInformationAgreement"
    };

    private static readonly HashSet<string> BlockedByBudget = new(StringComparer.Ordinal)
    {
        "None", "NotEnoughMoney", "NotEnoughInfluence", "NotEnoughMinimumMoney"
    };

    public static double? Reading(JsonObject? row, string key, string? exactKey = null)
    {
        if (row == null) return null;
        string firstKey = exactKey ?? (key + "Exact");
        JsonNode? value = ScenarioJson.Prop(row, firstKey);
        if (value == null) value = ScenarioJson.Prop(row, key);
        return ScenarioJson.IsNumber(value, out double dv) ? dv : null;
    }

    public static double? Stock(JsonObject eco, string which) => Reading(eco, which + "Stock");

    public static decimal? Population(IEnumerable<JsonObject> cities)
    {
        decimal total = 0m;
        foreach (JsonObject c in cities)
        {
            JsonObject? live = ScenarioJson.GetObj(c, "LiveMeasures");
            JsonObject? exact = ScenarioJson.GetObj(live, "ExactYields");
            double? value = Reading(exact, "Population") ?? Reading(c, "Population");
            if (!value.HasValue || value.Value < 0d) return null;
            if (!TryToDecimal(value.Value, out decimal dec)) return null;
            try { total = checked(total + dec); }
            catch (OverflowException) { return null; }
        }
        return total;
    }

    public static bool IsDraft(JsonObject p)
    {
        string? status = ScenarioJson.GetStrOrNull(p, "Status");
        string? slot = ScenarioJson.GetStrOrNull(p, "EditorSlot");
        return status == "Draft" ||
               (status == "None" && (slot == "CurrentSurrenderToOtherProposition" || slot == "ForcedOtherToSurrenderProposition"));
    }

    public static long? IncomingSurrenders(JsonArray rows, long seat)
    {
        long count = 0;
        foreach (JsonNode? n in rows)
        {
            if (n is not JsonObject row) continue;
            string? status = ScenarioJson.GetStrOrNull(row, "Status");
            bool hasW = ScenarioJson.IsExactInt(row["WinnerEmpireIndex"], out long w);
            bool hasL = ScenarioJson.IsExactInt(row["LoserEmpireIndex"], out long l);
            if (status is "Proposed" or "Countered" &&
                ((ScenarioJson.Prop(row, "WinnerEmpireIndex") != null && !hasW) ||
                 (ScenarioJson.Prop(row, "LoserEmpireIndex") != null && !hasL)))
                return null;
            if ((status != "Proposed" && status != "Countered") || !((hasW && w == seat) || (hasL && l == seat)))
                continue;
            if (ScenarioJson.Prop(row, "EditorSlot") != null || !ScenarioJson.IsBool(row["IsForced"], out bool forced))
                return null;
            if ((forced && hasL && l == seat) || (!forced && hasW && w == seat)) count++;
        }
        return count;
    }

    public static List<(string Name, double Price)> TreatyOptions(JsonObject p)
    {
        var result = new List<(string, double)>();
        JsonArray? exact = ScenarioJson.GetArr(p, "EnactTreatyCostsExact");
        JsonArray? shown = ScenarioJson.GetArr(p, "EnactTreatyCosts");
        JsonArray? offers = ScenarioJson.GetArr(p, "EnactTreatyFailures");
        if (offers == null) return result;
        if ((exact != null && exact.Count > 0 && exact.Count != offers.Count) ||
            (shown != null && shown.Count > 0 && shown.Count != offers.Count))
            return result;
        var enacted = new HashSet<string>(
            (ScenarioJson.GetArr(p, "EnactedTreaties") ?? new JsonArray())
                .Select(x => ScenarioJson.IsStr(x, out string s) ? s : string.Empty),
            StringComparer.Ordinal);
        for (int i = 0; i < offers.Count; i++)
        {
            if (!ScenarioJson.IsStr(offers[i], out string offer)) continue;
            int eq = offer.IndexOf('=');
            if (eq <= 0) continue;
            string name = offer.Substring(0, eq);
            string flags = offer.Substring(eq + 1);
            if (enacted.Contains(name) || flags != "None") continue;
            var costObj = new JsonObject
            {
                ["CostExact"] = exact != null && exact.Count > 0 ? ScenarioJson.CloneOrNull(exact[i]) : null,
                ["Cost"] = shown != null && shown.Count > 0 ? ScenarioJson.CloneOrNull(shown[i]) : null
            };
            double? price = Reading(costObj, "Cost");
            if (price.HasValue && price.Value >= 0d) result.Add((name, price.Value));
        }
        return result;
    }

    public static JsonObject Actions(JsonObject v)
    {
        JsonObject meta = ScenarioJson.GetObj(v, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject dip = ScenarioJson.GetObj(v, "Diplomacy") ?? throw new InvalidDataException("Missing Diplomacy");
        JsonObject mil = ScenarioJson.GetObj(v, "Military") ?? throw new InvalidDataException("Missing Military");
        JsonObject eco = ScenarioJson.GetObj(v, "Economy") ?? throw new InvalidDataException("Missing Economy");
        if (!ScenarioJson.IsExactInt(meta["EmpireIndex"], out long me) ||
            !ScenarioJson.IsExactInt(meta["NumberOfMajorEmpires"], out long majorCount))
            throw new InvalidDataException("Invalid Meta seat identity");

        var actions = new JsonArray();
        var peers = new JsonArray();
        var rels = (ScenarioJson.GetArr(dip, "MajorRelations") ?? new JsonArray()).OfType<JsonObject>()
            .OrderBy(r => ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long oi) ? oi : NoneIndex).ToList();
        foreach (JsonObject r in rels)
        {
            if (!ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long other) || other == me || other < 0 || other >= majorCount)
                throw new InvalidDataException("invalid embassy");
            long incoming = (ScenarioJson.GetArr(r, "PendingTreatyPropositions") ?? new JsonArray()).OfType<JsonObject>()
                .LongCount(q => ScenarioJson.IsExactInt(q["SignerEmpireIndex"], out long si) && si == me &&
                                ScenarioJson.GetStrOrNull(q, "PropositionStatus") is "Proposed" or "Countered");
            JsonObject? agr = ScenarioJson.GetObj(r, "PendingAgreementProposition");
            if (agr != null && ScenarioJson.IsExactInt(agr["SignerEmpireIndex"], out long asi) && asi == me &&
                ScenarioJson.GetStrOrNull(agr, "Status") is "Proposed" or "Countered") incoming++;
            peers.Add(new JsonArray(other, ScenarioJson.GetStrOrNull(r, "DiplomaticState"),
                ScenarioJson.CloneOrNull(r["MyWarSupport"]), incoming));
            foreach (JsonObject q in (ScenarioJson.GetArr(r, "AvailableActions") ?? new JsonArray()).OfType<JsonObject>())
            {
                string? act = ScenarioJson.GetStrOrNull(q, "Action");
                string? ff = ScenarioJson.GetStrOrNull(q, "FailureFlags");
                if (act != null && DiplomacyActions.Contains(act) && ScenarioJson.GetBoolOrFalse(q, "IsAvailable") &&
                    ScenarioJson.GetBoolOrFalse(q, "CanAfford") && (ff is "None" or ""))
                    actions.Add(new JsonArray("diplomacy", new JsonObject { ["empireId"] = other, ["action"] = act }, NumNode(Reading(q, "InfluenceCost"))));
            }
        }

        foreach (JsonObject civic in (ScenarioJson.GetArr(ScenarioJson.GetObj(v, "CultureAndCivics"), "Civics") ?? new JsonArray()).OfType<JsonObject>())
        {
            if (ScenarioJson.GetStrOrNull(civic, "Status") != "Available" || !ScenarioJson.GetBoolOrFalse(civic, "CanEnactNow")) continue;
            string? cDef = ScenarioJson.GetStrOrNull(civic, "DefinitionName");
            foreach (JsonObject opt in (ScenarioJson.GetArr(civic, "Choices") ?? new JsonArray()).OfType<JsonObject>())
            {
                string? label = ScenarioJson.GetStrOrNull(opt, "LocalizedName");
                if (string.IsNullOrEmpty(label)) label = ScenarioJson.GetStrOrNull(opt, "Name");
                actions.Add(new JsonArray("enact_civic",
                    new JsonObject { ["civic"] = cDef, ["choice"] = ScenarioJson.CloneOrNull(opt["ChoiceIndex"]) }, label));
            }
        }

        var settlements = (ScenarioJson.GetArr(v, "Settlements") ?? new JsonArray()).OfType<JsonObject>().ToList();
        foreach (JsonObject city in settlements)
        {
            string? st = ScenarioJson.GetStrOrNull(city, "Status");
            string cid = GuidKey(city["SettlementGuid"]);
            if (st == "City")
            {
                foreach (JsonObject row in (ScenarioJson.GetArr(city, "AttachableTerritories") ?? new JsonArray()).OfType<JsonObject>())
                {
                    string oid = GuidKey(row["CampSettlementGuid"]);
                    string? ff = ScenarioJson.GetStrOrNull(row, "FailureFlags");
                    if (oid.Length == 0 || ScenarioJson.Prop(row, "CanAttachNow") == null || ff == null || !BlockedByBudget.Contains(ff)) continue;
                    actions.Add(new JsonArray("attach_outpost",
                        new JsonObject { ["cityId"] = cid, ["outpostId"] = oid },
                        new JsonArray(NumNode(Reading(row, "AttachCost")), ScenarioJson.GetStrOrNull(row, "AttachCurrency"))));
                }
                foreach (JsonObject row in (ScenarioJson.GetArr(city, "DetachOptions") ?? new JsonArray()).OfType<JsonObject>())
                    if (ScenarioJson.GetBoolOrFalse(row, "CanDetachNow"))
                        actions.Add(new JsonArray("detach_territory",
                            new JsonObject { ["cityId"] = cid, ["territoryId"] = ScenarioJson.CloneOrNull(row["TerritoryIndex"]) }, null));
            }
            if (st == "Camp")
            {
                JsonObject? opt = ScenarioJson.GetObj(city, "EvolveCityAction");
                double? price = Reading(opt, "Cost");
                string? ff = ScenarioJson.GetStrOrNull(opt, "FailureFlags");
                if (opt != null && ff != null && BlockedByBudget.Contains(ff) && price.HasValue && price.Value >= 0d)
                    actions.Add(new JsonArray("upgrade_outpost", new JsonObject { ["outpostId"] = cid },
                        new JsonArray(NumNode(price), ScenarioJson.GetStrOrNull(opt, "CurrencyType"))));
            }
        }

        JsonArray deposits = DepositOptions(v);
        foreach (JsonNode? dep in deposits) actions.Add(dep?.DeepClone());
        long campReqCount = 0;
        foreach (JsonObject p in (ScenarioJson.GetArr(dip, "KnownMinorFactions") ?? new JsonArray()).OfType<JsonObject>())
        {
            long minorId = ScenarioJson.IsExactInt(p["MinorEmpireIndex"], out long mid) ? mid : NoneIndex;
            foreach (JsonObject row in (ScenarioJson.GetArr(p, "CampRequests") ?? new JsonArray()).OfType<JsonObject>())
            {
                if (!ScenarioJson.GetBoolOrFalse(row, "CanAccept") ||
                    !ScenarioJson.IsExactInt(row["ViewerEmpireIndex"], out long rv) || rv != me ||
                    !ScenarioJson.IsExactInt(row["MinorEmpireIndex"], out long rm) || rm != minorId) continue;
                foreach (JsonObject s in settlements)
                {
                    if (ScenarioJson.GetStrOrNull(s, "Status") != "Camp") continue;
                    string? flags = ScenarioJson.GetStrOrNull(s, "CityFlags");
                    if (flags == null || flags.Split(", ", StringSplitOptions.None).Contains("Besieged")) continue;
                    string camp = GuidKey(s["SettlementGuid"]);
                    if (camp.Length == 0) continue;
                    actions.Add(new JsonArray("minor_action",
                        new JsonObject { ["op"] = "give_camp", ["minorId"] = minorId, ["outpostId"] = camp, ["armyId"] = GuidKey(row["ArmyGuid"]) }, null));
                    campReqCount++;
                }
            }
            if (ScenarioJson.GetBoolOrFalse(p, "LiveTreatyQuotes") && ScenarioJson.GetBoolOrFalse(p, "EnactedTreatiesKnown"))
                foreach (var (name, price) in TreatyOptions(p))
                    actions.Add(new JsonArray("minor_action",
                        new JsonObject { ["op"] = "treaty", ["minorId"] = minorId, ["treaty"] = name }, price));
        }

        long liveDemands = (ScenarioJson.GetArr(dip, "Demands") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(x => ScenarioJson.IsExactInt(x["TargetEmpireIndex"], out long te) && te == me &&
                            ScenarioJson.GetStrOrNull(x, "Status") is "Valid" or "Active" or "Enforced" or "Pending");
        var battles = (ScenarioJson.GetArr(mil, "ActiveBattles") ?? new JsonArray()).OfType<JsonObject>()
            .Where(b => !ScenarioJson.GetBoolOrFalse(b, "IsFinished") &&
                        ScenarioJson.IsExactInt(ScenarioJson.GetObj(b, "ViewerTurn")?["EmpireIndex"], out long ve) && ve == me).ToList();
        var peace = (ScenarioJson.GetArr(dip, "SurrenderPropositions") ?? new JsonArray()).OfType<JsonObject>()
            .Where(p => (ScenarioJson.IsExactInt(p["WinnerEmpireIndex"], out long wi) && wi == me) ||
                        (ScenarioJson.IsExactInt(p["LoserEmpireIndex"], out long li) && li == me)).ToList();
        JsonObject? counts = ScenarioJson.GetObj(eco, "CityCounts");
        long governed = settlements.LongCount(c => ScenarioJson.GetStrOrNull(c, "Status") == "City" &&
            !(ScenarioJson.GetStrOrNull(c, "CityFlags") ?? string.Empty).Contains("Captured", StringComparison.Ordinal));
        bool warKnown = rels.All(r => ScenarioJson.IsBool(r["IsAtWar"], out _));
        var fighting = rels.Where(r => ScenarioJson.IsBool(r["IsAtWar"], out bool aw) && aw).ToList();
        var direct = new JsonArray(fighting.Where(r => ScenarioJson.GetStrOrNull(r, "WarScoreStatus") == "Direct")
            .Select(r => (JsonNode)JsonValue.Create(ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long d) ? d : NoneIndex)).ToArray());
        var linked = new JsonArray(fighting.Where(r => ScenarioJson.GetStrOrNull(r, "WarScoreStatus") == "Linked")
            .Select(r => (JsonNode)JsonValue.Create(ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long l) ? l : NoneIndex)).ToArray());
        double? money = Stock(eco, "Money");
        long declarations = actions.OfType<JsonArray>().LongCount(a => a.Count >= 2 &&
            ScenarioJson.IsStr(a[0], out string k) && k == "diplomacy" &&
            ScenarioJson.GetStrOrNull(a[1] as JsonObject, "action") is "DeclareFormalWar" or "DeclareSurpriseWar");
        long incomingProps = peers.OfType<JsonArray>().Sum(p => p.Count >= 4 && ScenarioJson.IsExactInt(p[3], out long ip) ? ip : 0L);
        long narrative = (ScenarioJson.GetArr(ScenarioJson.GetObj(v, "EventsAndNotifications"), "PendingNarrativeEvents") ?? new JsonArray())
            .OfType<JsonObject>().LongCount(x => (ScenarioJson.GetArr(x, "Choices") ?? new JsonArray()).OfType<JsonObject>().Any(c => ScenarioJson.GetBoolOrFalse(c, "IsAvailable")));
        long osmosis = (ScenarioJson.GetArr(ScenarioJson.GetObj(v, "CultureAndCivics"), "ActiveOsmosisEvents") ?? new JsonArray())
            .OfType<JsonObject>().LongCount(x => ScenarioJson.IsExactInt(x["PoolAllocationIndex"], out long pa) && pa >= 0 &&
                                                 ScenarioJson.IsExactInt(x["InfluencerEmpireIndex"], out long ie) && ie != NoneIndex && ie != me);
        long contracts = (ScenarioJson.GetArr(eco, "MercenaryInfos") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(c => ScenarioJson.IsExactInt(c["RenterEmpireIndex"], out long re) && re == me &&
                            ScenarioJson.IsExactInt(c["NumberOfTurnRemaining"], out long nr) && nr > 0);
        var peaceArr = new JsonArray(peace.Select(p => (JsonNode)p.DeepClone()).ToArray());
        long? incSurr = IncomingSurrenders(peaceArr, me);
        decimal? pop = Population(settlements.Where(c => ScenarioJson.GetStrOrNull(c, "Status") == "City"));
        return new JsonObject
        {
            ["Peers"] = peers, ["Orders"] = actions, ["Controlled"] = governed,
            ["Occupied"] = ScenarioJson.CloneOrNull(counts?["OccupiedCityCount"]),
            ["Captured"] = ScenarioJson.CloneOrNull(counts?["CapturedCityCount"]),
            ["DirectWars"] = direct, ["LinkedWars"] = linked, ["DebtChoices"] = DebtDecisions(v),
            ["IncomingSurrenders"] = incSurr.HasValue ? JsonValue.Create(incSurr.Value) : null,
            ["Developments"] = deposits.Count, ["PeaceOffers"] = peace.Count,
            ["PeaceDrafts"] = peace.LongCount(q => ScenarioJson.IsExactInt(q["EmpireToFill"], out long ef) && ef == me && IsDraft(q)),
            ["Declarations"] = declarations,
            ["VisibleArmies"] = (ScenarioJson.GetArr(mil, "VisibleForeignArmies") ?? new JsonArray()).Count,
            ["WarStatusComplete"] = warKnown,
            ["Skirmish"] = (battles.Count == 0 || fighting.Count > 0) ? (JsonNode?)JsonValue.Create(false) : (warKnown ? JsonValue.Create(true) : null),
            ["MultiBattle"] = battles.Count > 1,
            ["MultipleWars"] = fighting.Count > 1 ? (JsonNode?)JsonValue.Create(true) : (warKnown ? JsonValue.Create(false) : null),
            ["Narrative"] = narrative, ["Osmosis"] = osmosis,
            ["IncomingDemands"] = liveDemands, ["IncomingProposals"] = incomingProps, ["CampRequests"] = campReqCount,
            ["PublicDebt"] = money.HasValue ? (JsonNode?)JsonValue.Create(money.Value < 0d) : null,
            ["Population"] = pop.HasValue ? (JsonNode?)JsonValue.Create(pop.Value) : null,
            ["MoneyNet"] = NumNode(Reading(eco, "MoneyNet")), ["InfluenceNet"] = NumNode(Reading(eco, "InfluenceNet")),
            ["Contracts"] = contracts
        };
    }

    private static string GuidKey(JsonNode? node)
    {
        if (node == null || ScenarioJson.IsBool(node, out _) || node is JsonArray or JsonObject)
            return string.Empty;
        if (ScenarioJson.IsStr(node, out string s)) return s;
        if (ScenarioJson.IsExactInt(node, out long id))
            return id > 0 ? id.ToString(CultureInfo.InvariantCulture) : string.Empty;
        return string.Empty;
    }

    private static JsonNode? NumNode(double? val) => val.HasValue ? JsonValue.Create(val.Value) : null;

    private static bool TryToDecimal(double value, out decimal dec)
    {
        dec = 0m;
        if (!double.IsFinite(value)) return false;
        try { dec = Convert.ToDecimal(value, CultureInfo.InvariantCulture); return true; }
        catch (OverflowException) { return false; }
    }

    public static int RunSelfTest(string repoRoot)
    {
        var view = new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 0, ["NumberOfMajorEmpires"] = 3, ["Turn"] = 12, ["WorldWidth"] = 4, ["WorldHeight"] = 1 },
            ["Economy"] = new JsonObject { ["MoneyStock"] = 50, ["MoneyNetExact"] = 12.5, ["InfluenceStock"] = 20, ["InfluenceNet"] = 3, ["Resources"] = new JsonArray(), ["MercenaryInfos"] = new JsonArray() },
            ["EraAndCulture"] = new JsonObject { ["AffinityOrientation"] = "Merchant" },
            ["CultureAndCivics"] = new JsonObject { ["Civics"] = new JsonArray(), ["ActiveOsmosisEvents"] = new JsonArray() },
            ["EventsAndNotifications"] = new JsonObject { ["PendingNarrativeEvents"] = new JsonArray() },
            ["Map"] = new JsonObject { ["ExploredHexTiles"] = new JsonArray(), ["ExploredTerritories"] = new JsonArray() },
            ["Settlements"] = new JsonArray(new JsonObject { ["Status"] = "City", ["SettlementGuid"] = "c1", ["CityFlags"] = "", ["Population"] = 4 }),
            ["Military"] = new JsonObject { ["ActiveBattles"] = new JsonArray(), ["VisibleForeignArmies"] = new JsonArray() },
            ["Diplomacy"] = new JsonObject
            {
                ["MajorRelations"] = new JsonArray(new JsonObject
                {
                    ["OtherEmpireIndex"] = 1, ["DiplomaticState"] = "Peace", ["IsAtWar"] = false,
                    ["PendingTreatyPropositions"] = new JsonArray(),
                    ["AvailableActions"] = new JsonArray(new JsonObject { ["Action"] = "DeclareFormalWar", ["IsAvailable"] = true, ["CanAfford"] = true, ["FailureFlags"] = "None", ["InfluenceCost"] = 5 })
                }),
                ["KnownMinorFactions"] = new JsonArray(), ["Demands"] = new JsonArray(), ["SurrenderPropositions"] = new JsonArray()
            }
        };
        JsonObject res = Actions(view);
        ScenarioJson.Check(ScenarioJson.IsExactInt(res["Declarations"], out long decl) && decl == 1, "declaration count");
        ScenarioJson.Check(ScenarioJson.IsExactInt(res["Controlled"], out long ctrl) && ctrl == 1, "controlled city count");
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(res, "WarStatusComplete") && !ScenarioJson.GetBoolOrFalse(res, "MultipleWars"), "war status complete");
        var badSurr = new JsonArray(new JsonObject { ["WinnerEmpireIndex"] = 0, ["LoserEmpireIndex"] = 1, ["Status"] = "Proposed", ["IsForced"] = null });
        ScenarioJson.Check(IncomingSurrenders(badSurr, 0) == null, "malformed incoming surrender returns null");
        ScenarioJson.Check(IsDraft(new JsonObject { ["Status"] = "None", ["EditorSlot"] = "ForcedOtherToSurrenderProposition" }), "draft detection");
        Console.WriteLine("SeatOptionsPort self-test: 5/5 passed");
        return 0;
    }
}
