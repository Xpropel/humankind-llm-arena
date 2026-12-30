using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/bank.py (save archive validation, fingerprint checks,
/// player observation fact extraction incl. all 8 R20 diplomacy filters, and index search).
/// </summary>
public static partial class BankPort
{
    public const int FingerprintVersion = 14;
    private const long Int32Max = 2147483647L;
    private const long NoneIndex = 0L - 1L;
    private static readonly Regex SemverRegex = new(@"^[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.Compiled);
    private static readonly string[] RequiredSaveEntries = { "AI.bin", "Meta.xml", "Sandbox.bin", "SaveDescriptor.bin" };

    public sealed class FindOptions
    {
        public int? Turn { get; set; }
        public int? Seat { get; set; }
        public int? Era { get; set; }
        public int? Opponent { get; set; }
        public int Squadrons { get; set; }
        public int Aircraft { get; set; }
        public int MinWars { get; set; }
        public int MinBattles { get; set; }
        public string? Culture { get; set; }
        public string? Ability { get; set; }
        public string? Access { get; set; }
        public bool War { get; set; }
        public bool Battle { get; set; }
        public bool Siege { get; set; }
        public bool Verified { get; set; }
        public bool NoWar { get; set; }
        public bool Declaration { get; set; }
        public bool Narrative { get; set; }
        public bool Osmosis { get; set; }
        public bool Surrender { get; set; }
        public bool PendingTreaty { get; set; }
        public bool Gift { get; set; }
        public bool Grievance { get; set; }
        public bool Demand { get; set; }
        public bool Vassal { get; set; }
        public bool MinorPatronage { get; set; }
        public bool DlcExpansion { get; set; }
        public int Limit { get; set; } = 12;
    }

    public static bool ReadableFingerprint(JsonNode? value, int minimum = 4) =>
        ScenarioJson.IsExactInt(value, out long fv) && fv >= minimum && fv <= FingerprintVersion;

    public static string ReadReleaseVersion(string repoRoot)
    {
        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        XDocument doc = XDocument.Load(propsPath);
        string? rel = doc.Root?.Element("PropertyGroup")?.Element("ArenaReleaseVersion")?.Value;
        if (string.IsNullOrEmpty(rel) || !SemverRegex.IsMatch(rel))
            throw new InvalidDataException("ArenaReleaseVersion unavailable");
        return rel;
    }

    public static bool SeedHidden(JsonObject meta)
    {
        if (!meta.ContainsKey("WorldSeed")) return false;
        if (meta["WorldSeed"] == null) return true;
        if (meta.TryGetPropertyValue("BridgeVersion", out JsonNode? verNode) && verNode != null)
        {
            if (!ScenarioJson.IsStr(verNode, out string version) || !SemverRegex.IsMatch(version)) return false;
            string[] parts = version.Split('.');
            int maj = int.Parse(parts[0]), min = int.Parse(parts[1]), pat = int.Parse(parts[2]);
            if (maj > 0 || (maj == 0 && (min > 6 || (min == 6 && pat >= 17)))) return false;
        }
        return ScenarioJson.IsExactInt(meta["WorldSeed"], out long ws) && ws == 0;
    }

    public static bool SameBalance(float? a, float? b) =>
        a.HasValue && b.HasValue && BitConverter.SingleToInt32Bits(a.Value) == BitConverter.SingleToInt32Bits(b.Value);

    public static (int Turn, string Title, string Sha256Lower) ArchiveInfo(string path)
    {
        ScenarioJson.NoSymlink(path);
        byte[] allBytes = File.ReadAllBytes(path);
        string stem = Path.GetFileNameWithoutExtension(path);
        using var ms = new MemoryStream(allBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var names = new HashSet<string>(zip.Entries.Select(e => e.FullName), StringComparer.Ordinal);
        if (!RequiredSaveEntries.All(names.Contains))
            throw new InvalidDataException("missing save data");
        byte[] crcBuf = new byte[81920];
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            uint crc = 0xFFFFFFFFu;
            long totalRead = 0L;
            using Stream verifyStream = entry.Open();
            int read;
            while ((read = verifyStream.Read(crcBuf, 0, crcBuf.Length)) > 0)
            {
                totalRead += read;
                for (int i = 0; i < read; i++)
                {
                    crc ^= crcBuf[i];
                    for (int b = 0; b < 8; b++)
                        crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
                }
            }
            if (totalRead != entry.Length || (crc ^ 0xFFFFFFFFu) != entry.Crc32)
                throw new InvalidDataException("corrupt archive entry CRC or length: " + entry.FullName);
        }
        ZipArchiveEntry metaEntry = zip.GetEntry("Meta.xml") ?? throw new InvalidDataException("missing Meta.xml");
        if (metaEntry.Length > 4194304L)
            throw new InvalidDataException("invalid archive");
        XDocument doc;
        using (Stream es = metaEntry.Open())
            doc = XDocument.Load(es);
        var keys = doc.Descendants("Key").Select(e => e.Value).ToList();
        var values = doc.Descendants("Value").Select(e => e.Value).ToList();
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < Math.Min(keys.Count, values.Count); i++)
        {
            int sep = keys[i].LastIndexOf("::", StringComparison.Ordinal);
            string k = sep >= 0 ? keys[i].Substring(sep + 2) : keys[i];
            props[k] = values[i];
        }
        if (!props.TryGetValue("Title", out string? title) || title != stem ||
            !props.TryGetValue("IsSoloSave", out string? solo) || solo != "True" ||
            stem.Equals("quick-save", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("title or mode");
        if (!props.TryGetValue("Turn", out string? turnStr) || !int.TryParse(turnStr, out int turn))
            throw new InvalidDataException("invalid Turn metadata");
        return (turn, title, ScenarioJson.Sha256HexLower(allBytes));
    }

    public static JsonNode? Received(JsonObject offer)
    {
        JsonNode? valid = ScenarioJson.Prop(offer, "ValidAccesses");
        JsonNode? frozen = ScenarioJson.Prop(offer, "FrozenAccesses");
        if (valid == null && frozen == null)
            return ScenarioJson.CloneOrNull(ScenarioJson.Prop(offer, "ReceivedCount"));
        if (valid is not JsonArray va || frozen is not JsonArray fa || va.Count + fa.Count != 1)
            return null;
        if ((va.Count > 0 ? va[0] : fa[0]) is not JsonObject row) return null;
        if (!ScenarioJson.IsExactInt(offer["PurchasedCount"], out long purchased) || purchased < 0 || purchased > Int32Max ||
            !ScenarioJson.IsExactInt(offer["SharedCount"], out long shared) || shared < 0 || shared > Int32Max ||
            !ScenarioJson.IsExactInt(row["Value"], out long val) || val < 0 || val > Int32Max ||
            !ScenarioJson.IsExactInt(row["ShortSupply"], out long shortSup) || shortSup < 0 || shortSup > Int32Max ||
            !ScenarioJson.IsExactInt(row["LeechedResources"], out long leeched) || leeched < 0 || leeched > Int32Max)
            return null;
        if (val != purchased || purchased == 0 || shared != 0 || shortSup + leeched > val) return null;
        return JsonValue.Create(fa.Count > 0 ? 0L : val - shortSup - leeched);
    }

    public static JsonObject Facts(JsonObject view)
    {
        JsonObject meta = ScenarioJson.GetObj(view, "Meta") ?? throw new InvalidDataException("Missing Meta");
        JsonObject mil = ScenarioJson.GetObj(view, "Military") ?? throw new InvalidDataException("Missing Military");
        JsonObject eco = ScenarioJson.GetObj(view, "Economy") ?? throw new InvalidDataException("Missing Economy");
        JsonObject tech = ScenarioJson.GetObj(view, "Technology") ?? throw new InvalidDataException("Missing Technology");
        JsonObject era = ScenarioJson.GetObj(view, "EraAndCulture") ?? throw new InvalidDataException("Missing EraAndCulture");
        JsonObject dip = ScenarioJson.GetObj(view, "Diplomacy") ?? throw new InvalidDataException("Missing Diplomacy");
        if (!ScenarioJson.IsExactInt(meta["EmpireIndex"], out long seat))
            throw new InvalidDataException("Missing Meta.EmpireIndex");

        var ownArmies = (ScenarioJson.GetArr(mil, "OwnArmies") ?? new JsonArray()).OfType<JsonObject>().ToList();
        var ownSquads = (ScenarioJson.GetArr(mil, "OwnSquadrons") ?? new JsonArray()).OfType<JsonObject>().ToList();
        if (ownArmies.Concat(ownSquads).Any(r => !ScenarioJson.IsExactInt(r["OwnerEmpireIndex"], out long oe) || oe != seat))
            throw new InvalidDataException("seat mismatch");
        var resources = (ScenarioJson.GetArr(eco, "Resources") ?? new JsonArray()).OfType<JsonObject>().ToList();
        if (resources.Any(r => ScenarioJson.GetBoolOrFalse(r, "HaveGodAccess")))
            throw new InvalidDataException("observer resources in a player snapshot");

        var abilitySet = new SortedSet<string>(StringComparer.Ordinal);
        foreach (JsonObject c in ownArmies.Concat(ownSquads))
            foreach (JsonObject u in (ScenarioJson.GetArr(c, "Units") ?? new JsonArray()).OfType<JsonObject>())
                foreach (JsonNode? tn in ScenarioJson.GetArr(u, "OwnAbilityTags") ?? new JsonArray())
                    if (ScenarioJson.IsStr(tn, out string tag) && tag.Length > 0) abilitySet.Add(tag);

        var known = new HashSet<string>(StringComparer.Ordinal);
        var resLabels = new JsonObject();
        var access = new JsonObject();
        foreach (JsonObject r in resources)
        {
            if (!ScenarioJson.GetBoolOrFalse(r, "IsDiscovered")) continue;
            string? rName = ScenarioJson.GetStrOrNull(r, "Name");
            if (string.IsNullOrEmpty(rName)) continue;
            known.Add(rName);
            access[rName] = ScenarioJson.CloneOrNull(r["TotalAccessCount"]);
            string? lbl = ScenarioJson.GetStrOrNull(r, "LocalizedName");
            if (!string.IsNullOrEmpty(lbl)) resLabels[rName] = lbl;
        }

        var trades = new JsonArray();
        var reductions = new JsonArray();
        long pendingTreaties = 0, giftDrafts = 0;
        var rels = (ScenarioJson.GetArr(dip, "MajorRelations") ?? new JsonArray()).OfType<JsonObject>().ToList();
        foreach (JsonObject partner in rels)
        {
            long other = ScenarioJson.IsExactInt(partner["OtherEmpireIndex"], out long oi) ? oi : NoneIndex;
            foreach (JsonObject tp in (ScenarioJson.GetArr(partner, "PendingTreatyPropositions") ?? new JsonArray()).OfType<JsonObject>())
                if (ScenarioJson.GetStrOrNull(tp, "PropositionStatus") is "Proposed" or "Countered") pendingTreaties++;
            if (ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(partner, "PendingAgreementProposition"), "Status") is "Proposed" or "Countered")
                pendingTreaties++;
            if (ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(partner, "PendingConsulateProposition"), "Status") is "Proposed" or "Countered")
                pendingTreaties++;
            if (ScenarioJson.Prop(partner, "GiftDraft") != null) giftDrafts++;
            foreach (JsonObject offer in (ScenarioJson.GetArr(ScenarioJson.GetObj(partner, "ExternalTrade"), "Offers") ?? new JsonArray()).OfType<JsonObject>())
            {
                string? rn = ScenarioJson.GetStrOrNull(offer, "ResourceName");
                if (!ScenarioJson.IsExactInt(offer["PurchasedCount"], out long owned) || owned < 0 || rn == null || !known.Contains(rn))
                    continue;
                if (owned > 0 && ScenarioJson.GetStrOrNull(offer, "DecreaseTradeFailures") == "None")
                {
                    JsonNode? rec = Received(offer);
                    if (rec != null && (!ScenarioJson.IsExactInt(rec, out long recVal) || recVal < 0 || recVal > owned))
                        throw new InvalidDataException("inconsistent trade receipt");
                    reductions.Add(new JsonArray(other, rn, owned, rec));
                }
                if (!ScenarioJson.IsExactInt(offer["AvailableCount"], out long cap)) continue;
                long left = cap - owned;
                string? incFail = ScenarioJson.GetStrOrNull(offer, "IncreaseTradeFailures");
                if (left > 0 && incFail is "None" or "NotEnoughMoney" or "NotEnoughMinimumMoney")
                {
                    double? mc = SeatOptionsPort.Reading(offer, "MoneyCost");
                    trades.Add(new JsonArray(other, rn, left, mc.HasValue ? JsonValue.Create(mc.Value) : null, owned,
                        ScenarioJson.CloneOrNull(offer["AffordableCount"]), incFail));
                }
            }
        }

        long pendingGifts = (ScenarioJson.GetArr(dip, "PendingGifts") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(g => ScenarioJson.GetStrOrNull(g, "Status") is not ("None" or "Accepted" or "Refused" or "Canceled")) + giftDrafts;
        long grievances = (ScenarioJson.GetArr(dip, "Grievances") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(g => ((ScenarioJson.IsExactInt(g["AggrievedEmpireIndex"], out long ag) && ag == seat) ||
                             (ScenarioJson.IsExactInt(g["OffenderEmpireIndex"], out long ofe) && ofe == seat)) &&
                            ScenarioJson.GetStrOrNull(g, "Status") is "Active" or "Valid" or "Pending" or "Enforced");
        long liveDemands = (ScenarioJson.GetArr(dip, "Demands") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(x => ((ScenarioJson.IsExactInt(x["InitiatorEmpireIndex"], out long ini) && ini == seat) ||
                             (ScenarioJson.IsExactInt(x["TargetEmpireIndex"], out long tgt) && tgt == seat)) &&
                            ScenarioJson.GetStrOrNull(x, "Status") is "Valid" or "Active" or "Enforced" or "Pending");
        bool isVassal = ScenarioJson.IsExactInt(dip["LiegeEmpireIndex"], out long liege) && liege >= 0 && liege != seat;
        var vassalIds = new JsonArray((ScenarioJson.GetArr(dip, "VassalEmpireIndices") ?? new JsonArray())
            .Where(x => ScenarioJson.IsExactInt(x, out long vi) && vi >= 0 && vi != seat)
            .Select(x => (JsonNode)x!.DeepClone()).ToArray());
        long minorPatronage = (ScenarioJson.GetArr(dip, "KnownMinorFactions") ?? new JsonArray()).OfType<JsonObject>()
            .LongCount(mf => (SeatOptionsPort.Reading(mf, "MyPatronageStock") is double ps && ps > 0d) ||
                             (SeatOptionsPort.Reading(mf, "MyPatronageNet") is double pn && pn > 0d) ||
                             (ScenarioJson.IsExactInt(mf["PatronageLevel"], out long pl) && pl > 0));
        bool expansionActive = ScenarioJson.IsBool(dip["ExpansionActive"], out bool exp) && exp;

        JsonObject outObj = SeatOptionsPort.Actions(view);
        outObj["Seat"] = seat;
        outObj["FixedPointScale"] = ScenarioJson.CloneOrNull(eco["FixedPointScale"]);
        outObj["Alive"] = ScenarioJson.CloneOrNull(meta["IsAlive"]);
        outObj["Era"] = ScenarioJson.CloneOrNull(era["CurrentEraIndex"]);
        outObj["Culture"] = ScenarioJson.CloneOrNull(era["CurrentFactionName"]);
        outObj["CultureHistory"] = ScenarioJson.CloneOrNull(era["HistoricalFactionNames"]) ?? new JsonArray();
        outObj["CultureLabel"] = ScenarioJson.GetStrOrNull(era, "CurrentFactionLocalizedName") ?? string.Empty;
        outObj["Choices"] = new JsonArray((ScenarioJson.GetArr(era, "NextEraCultureOptions") ?? new JsonArray()).OfType<JsonObject>()
            .Where(x => ScenarioJson.GetBoolOrFalse(x, "IsAvailable"))
            .Select(x => (JsonNode)JsonValue.Create(ScenarioJson.GetStrOrNull(x, "FactionName") ?? string.Empty)).ToArray());
        double? fame = SeatOptionsPort.Reading(meta, "OwnFame");
        outObj["Fame"] = fame.HasValue ? JsonValue.Create(fame.Value) : null;
        outObj["Trade"] = trades;
        outObj["Reductions"] = reductions;
        outObj["ResourceLabels"] = resLabels;
        outObj["EraStars"] = ScenarioJson.CloneOrNull(era["EraStarsEarned"]);
        outObj["NextEraUnlocked"] = ScenarioJson.CloneOrNull(era["IsNextEraUnlocked"]);
        outObj["PendingCulture"] = ScenarioJson.CloneOrNull(era["NextFactionName"]);
        double? money = SeatOptionsPort.Stock(eco, "Money");
        double? influence = SeatOptionsPort.Stock(eco, "Influence");
        outObj["Money"] = money.HasValue ? JsonValue.Create(money.Value) : null;
        outObj["Influence"] = influence.HasValue ? JsonValue.Create(influence.Value) : null;
        outObj["Cities"] = ScenarioJson.CloneOrNull(eco["CityCountingTowardCap"]);
        outObj["Armies"] = ownArmies.Count;
        outObj["Access"] = access;
        outObj["Wars"] = new JsonArray(rels.Where(r => ScenarioJson.IsBool(r["IsAtWar"], out bool aw) && aw)
            .Select(r => ScenarioJson.IsExactInt(r["OtherEmpireIndex"], out long w) ? w : NoneIndex).OrderBy(x => x)
            .Select(x => (JsonNode)JsonValue.Create(x)).ToArray());
        outObj["Battles"] = new JsonArray((ScenarioJson.GetArr(mil, "ActiveBattles") ?? new JsonArray()).OfType<JsonObject>()
            .Where(b => !ScenarioJson.GetBoolOrFalse(b, "IsFinished") &&
                        ScenarioJson.IsExactInt(ScenarioJson.GetObj(b, "ViewerTurn")?["EmpireIndex"], out long ve) && ve == seat)
            .Select(b => ScenarioJson.CloneOrNull(b["BattleState"])).ToArray());
        outObj["Sieges"] = new JsonArray((ScenarioJson.GetArr(mil, "ActiveSieges") ?? new JsonArray()).OfType<JsonObject>()
            .Where(s => (ScenarioJson.IsExactInt(s["BesiegerEmpireIndex"], out long b) && b == seat) ||
                        (ScenarioJson.IsExactInt(s["DefenderEmpireIndex"], out long d) && d == seat))
            .Select(s => ScenarioJson.CloneOrNull(s["ViewerRole"])).ToArray());
        outObj["Abilities"] = new JsonArray(abilitySet.Select(a => (JsonNode)JsonValue.Create(a)).ToArray());
        outObj["Airfields"] = (ScenarioJson.GetArr(mil, "AirportTileIndices") ?? new JsonArray()).Count;
        outObj["Squadrons"] = ownSquads.Count;
        outObj["Aircraft"] = ownSquads.Sum(f => ScenarioJson.IsExactInt(f["UnitCount"], out long uc) ? uc : 0L);
        outObj["Researched"] = ScenarioJson.CloneOrNull(tech["CompletedCount"]);
        var builds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (JsonObject c in (ScenarioJson.GetArr(view, "Settlements") ?? new JsonArray()).OfType<JsonObject>())
            foreach (JsonObject b in (ScenarioJson.GetArr(c, "AvailableConstructions") ?? new JsonArray()).OfType<JsonObject>())
                if (ScenarioJson.GetBoolOrFalse(b, "IsAvailable") && ScenarioJson.GetStrOrNull(b, "DefinitionName") is string dn && dn.Length > 0)
                    builds.Add(dn);
        outObj["KnownBuilds"] = new JsonArray(builds.Select(b => (JsonNode)JsonValue.Create(b)).ToArray());
        outObj["PendingTreaties"] = pendingTreaties;
        outObj["PendingGifts"] = pendingGifts;
        outObj["Grievances"] = grievances;
        outObj["Demands"] = liveDemands;
        outObj["IsVassal"] = isVassal;
        outObj["Vassals"] = vassalIds;
        outObj["MinorPatronage"] = minorPatronage;
        outObj["ExpansionActive"] = expansionActive;
        return outObj;
    }

    public static void CheckPayload(byte[] raw, JsonObject record, long seat)
    {
        JsonArray? hashes = ScenarioJson.GetArr(record, "ArchiveSeatSha256");
        JsonObject? plan = ScenarioJson.GetObj(record, "Plan");
        if (!ScenarioJson.IsExactInt(record["FingerprintVersion"], out long fpv) || fpv != FingerprintVersion ||
            seat < 0 || hashes == null || seat >= hashes.Count ||
            !ScenarioJson.IsExactInt(plan?["SeatCount"], out long sc) || hashes.Count != sc)
            throw new InvalidDataException("changed or unbound player capture");
        string? expected = ScenarioJson.IsStr(hashes[(int)seat], out string hs) ? hs : null;
        if (ScenarioJson.Sha256HexUpper(raw) != expected)
            throw new InvalidDataException("changed or unbound player capture");
    }

    public static List<(JsonObject Row, JsonObject Seat)> FindCandidates(JsonObject db, FindOptions opt)
    {
        if (opt.NoWar && (opt.War || opt.MinWars > 0 || opt.Opponent.HasValue))
            throw new InvalidDataException("Conflicting war filters");
        if (opt.MinWars < 0 || opt.MinBattles < 0 || opt.Aircraft < 0 || opt.Squadrons < 0)
            throw new InvalidDataException("Negative minimum");
        if (!ScenarioJson.IsExactInt(db["Schema"], out long schema) || schema != 1 ||
            ScenarioJson.GetStrOrNull(db, "Scope") != "operator")
            throw new InvalidDataException("unrecognized index");

        var eligible = new List<(JsonObject, JsonObject)>();
        foreach (JsonObject row in (ScenarioJson.GetArr(db, "Rows") ?? new JsonArray()).OfType<JsonObject>())
        {
            if (opt.Verified && !ScenarioJson.GetBoolOrFalse(row, "Verified")) continue;
            if (opt.Turn.HasValue && (!ScenarioJson.IsExactInt(row["SourceTurn"], out long st) || st != opt.Turn.Value)) continue;
            foreach (JsonObject s in (ScenarioJson.GetArr(row, "Seats") ?? new JsonArray()).OfType<JsonObject>())
            {
                if (!MatchesSeat(s, opt)) continue;
                eligible.Add((row, s));
            }
        }
        if (eligible.Count == 0) throw new InvalidDataException("no candidate matches the observed conditions");
        return eligible;
    }

    private static bool MatchesSeat(JsonObject s, FindOptions opt)
    {
        if (opt.Seat.HasValue && (!ScenarioJson.IsExactInt(s["Seat"], out long seat) || seat != opt.Seat.Value)) return false;
        if (!string.IsNullOrEmpty(opt.Culture) && ScenarioJson.GetStrOrNull(s, "Culture") != opt.Culture) return false;
        if (opt.Era.HasValue && (!ScenarioJson.IsExactInt(s["Era"], out long era) || era != opt.Era.Value)) return false;
        if (!string.IsNullOrEmpty(opt.Ability) && !(ScenarioJson.GetArr(s, "Abilities") ?? new JsonArray()).Any(a => ScenarioJson.IsStr(a, out string astr) && astr == opt.Ability)) return false;
        JsonArray rawWars = ScenarioJson.GetArr(s, "Wars") ?? new JsonArray();
        if (opt.NoWar && rawWars.Count > 0) return false;
        var wars = rawWars.Where(x => ScenarioJson.IsExactInt(x, out _)).Select(x => ScenarioJson.IsExactInt(x, out long w) ? w : NoneIndex).ToList();
        var battles = ScenarioJson.GetArr(s, "Battles") ?? new JsonArray();
        var sieges = ScenarioJson.GetArr(s, "Sieges") ?? new JsonArray();
        if ((opt.War && wars.Count == 0) || (opt.Battle && battles.Count == 0) || (opt.Siege && sieges.Count == 0)) return false;
        if (opt.Declaration && !Pos(s["Declarations"])) return false;
        if (opt.NoWar && (wars.Count > 0 || (ScenarioJson.IsBool(s["WarStatusComplete"], out bool wsc) && !wsc))) return false;
        if (opt.MinWars > wars.Count || opt.MinBattles > battles.Count) return false;
        if ((opt.Narrative && !Pos(s["Narrative"])) || (opt.Osmosis && !Pos(s["Osmosis"]))) return false;
        if (opt.Surrender && !(Pos(s["PeaceOffers"]) || Pos(s["IncomingSurrenders"]) || Pos(s["PeaceDrafts"]))) return false;
        if (opt.PendingTreaty && !(Pos(s["PendingTreaties"]) || Pos(s["IncomingProposals"]))) return false;
        if (opt.Gift && !Pos(s["PendingGifts"])) return false;
        if (opt.Grievance && !Pos(s["Grievances"])) return false;
        if (opt.Demand && !(Pos(s["Demands"]) || Pos(s["IncomingDemands"]))) return false;
        if (opt.Vassal && !(ScenarioJson.GetBoolOrFalse(s, "IsVassal") || (ScenarioJson.GetArr(s, "Vassals") ?? new JsonArray()).Count > 0)) return false;
        if (opt.MinorPatronage && !Pos(s["MinorPatronage"])) return false;
        if (opt.DlcExpansion && !ScenarioJson.GetBoolOrFalse(s, "ExpansionActive")) return false;
        if (opt.Opponent.HasValue && !wars.Contains(opt.Opponent.Value)) return false;
        long squads = ScenarioJson.IsExactInt(s["Squadrons"], out long sq) ? sq : 0L;
        long air = ScenarioJson.IsExactInt(s["Aircraft"], out long ac) ? ac : 0L;
        if (squads < opt.Squadrons || air < opt.Aircraft) return false;
        if (!string.IsNullOrEmpty(opt.Access))
        {
            int eq = opt.Access.IndexOf('=');
            if (eq <= 0 || !int.TryParse(opt.Access.Substring(eq + 1), out int minAcc)) return false;
            string accName = opt.Access.Substring(0, eq);
            JsonObject? accObj = ScenarioJson.GetObj(s, "Access");
            if (accObj == null || !ScenarioJson.IsExactInt(accObj[accName], out long accVal) || accVal < minAcc) return false;
        }
        return true;
    }

    private static bool Pos(JsonNode? node) => ScenarioJson.IsExactInt(node, out long v) && v > 0;
}
