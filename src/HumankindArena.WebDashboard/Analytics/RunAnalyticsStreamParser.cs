using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

internal sealed partial class RunAnalyticsIndexer
{
    // ==================== ZERO-DOM STREAMING PARSER ====================
    private static TurnAnalyticsSnapshot? ParseTurnSnapshotFromGz(string gzPath, int fallbackTurn)
    {
        byte[] utf8Bytes = LiveTelemetryService.ReadGzipFileBytesBounded(gzPath, LiveTelemetryService.MaxGzipSummaryBytes);

        var reader = new Utf8JsonReader(utf8Bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        var snap = new TurnAnalyticsSnapshot { Turn = fallbackTurn };

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) break;
            if (reader.TokenType != JsonTokenType.PropertyName) continue;

            if (reader.ValueTextEquals("Overview") || reader.ValueTextEquals("overview"))
            {
                reader.Read();
                ReadOverview(ref reader, snap);
            }
            else if (reader.ValueTextEquals("MajorEmpireViews") || reader.ValueTextEquals("majorEmpireViews"))
            {
                reader.Read();
                ReadMajorEmpireViews(ref reader, snap);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return snap.Turn > 0 ? snap : null;
    }

    private static void ReadOverview(ref Utf8JsonReader reader, TurnAnalyticsSnapshot snap)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("Turn") || reader.ValueTextEquals("turn"))
            {
                reader.Read();
                int t = ReadIntSafe(ref reader, snap.Turn);
                if (t > 0) snap.Turn = t;
            }
            else if (reader.ValueTextEquals("MajorEmpires") || reader.ValueTextEquals("majorEmpires"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    var e = new EmpireAnalyticsSnap { EmpireIndex = -1 };
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("EmpireIndex") || reader.ValueTextEquals("empireIndex")) { reader.Read(); if (ObservedValue.Count(ref reader) is int parsedEmpIdx) e.EmpireIndex = parsedEmpIdx; }
                        else if (reader.ValueTextEquals("EmpireName") || reader.ValueTextEquals("empireName")) { reader.Read(); string s = ReadStrSafe(ref reader); if (string.IsNullOrEmpty(e.FactionName)) e.FactionName = s; }
                        else if (reader.ValueTextEquals("CurrentFactionLocalizedName") || reader.ValueTextEquals("currentFactionLocalizedName")) { reader.Read(); string s = ReadStrSafe(ref reader); if (!string.IsNullOrWhiteSpace(s)) e.FactionName = s; }
                        else if (reader.ValueTextEquals("AffinityOrientation") || reader.ValueTextEquals("affinityOrientation")) { reader.Read(); e.Affinity = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("EraIndex") || reader.ValueTextEquals("eraIndex")) { reader.Read(); e.EraIndex = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("Fame") || reader.ValueTextEquals("fame")) { reader.Read(); e.Fame = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("CityCount") || reader.ValueTextEquals("cityCount")) { reader.Read(); e.CityCount = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("CityCap") || reader.ValueTextEquals("cityCap")) { reader.Read(); e.CityCap = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("TerritoryCount") || reader.ValueTextEquals("territoryCount")) { reader.Read(); e.TerritoryCount = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("CombatStrength") || reader.ValueTextEquals("combatStrength")) { reader.Read(); e.CombatStrength = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("MoneyStock") || reader.ValueTextEquals("moneyStock")) { reader.Read(); e.MoneyStock = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("MoneyNet") || reader.ValueTextEquals("moneyNet")) { reader.Read(); e.MoneyNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("InfluenceStock") || reader.ValueTextEquals("influenceStock")) { reader.Read(); e.InfluenceStock = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("InfluenceNet") || reader.ValueTextEquals("influenceNet")) { reader.Read(); e.InfluenceNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("ResearchNet") || reader.ValueTextEquals("researchNet")) { reader.Read(); e.ResearchNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("Stability") || reader.ValueTextEquals("stability")) { reader.Read(); e.Stability = ObservedValue.Number(ref reader); }
                        else { reader.Read(); reader.Skip(); }
                    }
                    if (e.EmpireIndex >= 0) snap.Empires[e.EmpireIndex] = e;
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
    }

    private static void ReadMajorEmpireViews(ref Utf8JsonReader reader, TurnAnalyticsSnapshot snap)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return; }
        bool wondersLoaded = false;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            int empIdx = -1;
            double? faithTotal = null;
            int extractedLux = 0, completedTechs = 0, urbanDistCount = 0;
            string activeTechName = "";
            int stateRelIdx = -1;
            var distTypeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var axes = new List<IdeologyAxisSnap>();
            var enactedCivics = new Dictionary<string, CivicSnap>(StringComparer.OrdinalIgnoreCase);
            var relations = new List<RelationSnap>();
            var localReligions = new List<ReligionSnap>();
            var localWonders = new List<WonderSnap>();

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("Meta") || reader.ValueTextEquals("meta"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("EmpireIndex") || reader.ValueTextEquals("empireIndex")) { reader.Read(); empIdx = ReadIntSafe(ref reader, -1); }
                        else { reader.Read(); reader.Skip(); }
                    }
                }
                else if (reader.ValueTextEquals("Economy") || reader.ValueTextEquals("economy"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("FaithTotal") || reader.ValueTextEquals("faithTotal")) { reader.Read(); faithTotal = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("ExtractedLuxuriesCount") || reader.ValueTextEquals("extractedLuxuriesCount")) { reader.Read(); extractedLux = ReadIntSafe(ref reader, 0); }
                        else { reader.Read(); reader.Skip(); }
                    }
                }
                else if (reader.ValueTextEquals("Technology") || reader.ValueTextEquals("technology"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("CompletedCount") || reader.ValueTextEquals("completedCount")) { reader.Read(); completedTechs = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("Queue") || reader.ValueTextEquals("queue"))
                        {
                            reader.Read();
                            if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                            bool first = true;
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                if (first && reader.TokenType == JsonTokenType.StartObject)
                                {
                                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                                    {
                                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                                        if (reader.ValueTextEquals("LocalizedName") || reader.ValueTextEquals("localizedName")) { reader.Read(); activeTechName = ReadStrSafe(ref reader); }
                                        else { reader.Read(); reader.Skip(); }
                                    }
                                    first = false;
                                }
                                else reader.Skip();
                            }
                        }
                        else { reader.Read(); reader.Skip(); }
                    }
                }
                else if (reader.ValueTextEquals("CultureAndCivics") || reader.ValueTextEquals("cultureAndCivics"))
                {
                    reader.Read();
                    ReadCultureAndCivics(ref reader, axes, enactedCivics);
                }
                else if (reader.ValueTextEquals("Religion") || reader.ValueTextEquals("religion"))
                {
                    reader.Read();
                    stateRelIdx = ReadReligion(ref reader, localReligions);
                }
                else if (reader.ValueTextEquals("Diplomacy") || reader.ValueTextEquals("diplomacy"))
                {
                    reader.Read();
                    ReadDiplomacy(ref reader, relations);
                }
                else if (!wondersLoaded && (reader.ValueTextEquals("WondersAndProjects") || reader.ValueTextEquals("wondersAndProjects")))
                {
                    reader.Read();
                    ReadWonders(ref reader, localWonders);
                    wondersLoaded = true;
                }
                else if (reader.ValueTextEquals("Settlements") || reader.ValueTextEquals("settlements"))
                {
                    reader.Read();
                    urbanDistCount = ReadSettlementDistrictSummary(ref reader, distTypeCounts);
                }
                else { reader.Read(); reader.Skip(); }
            }

            if (empIdx < 0) continue;
            if (!snap.Empires.TryGetValue(empIdx, out var empSnap))
            {
                empSnap = new EmpireAnalyticsSnap { EmpireIndex = empIdx };
                snap.Empires[empIdx] = empSnap;
            }
            empSnap.FaithTotal = faithTotal;
            empSnap.ExtractedLuxuries = extractedLux;
            empSnap.CompletedTechs = completedTechs;
            empSnap.ActiveTechName = activeTechName;
            empSnap.UrbanDistrictCount = urbanDistCount;
            empSnap.StateReligionIndex = stateRelIdx;
            foreach (var dt in distTypeCounts) empSnap.DistrictTypeCounts[dt.Key] = dt.Value;
            empSnap.IdeologyAxes.AddRange(axes);
            foreach (var ck in enactedCivics) empSnap.EnactedCivics[ck.Key] = ck.Value;
            empSnap.Relations.AddRange(relations);

            if (snap.Religions.Count == 0 && localReligions.Count > 0)
                foreach (var r in localReligions) snap.Religions[r.ReligionIndex] = r;
            if (snap.Wonders.Count == 0 && localWonders.Count > 0)
                snap.Wonders.AddRange(localWonders);
        }
    }

    private static void ReadCultureAndCivics(ref Utf8JsonReader reader, List<IdeologyAxisSnap> axes, Dictionary<string, CivicSnap> enacted)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("IdeologicalAxes") || reader.ValueTextEquals("ideologicalAxes"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    string axName = "", loc = "", orient = "";
                    double val = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("AxisName") || reader.ValueTextEquals("axisName")) { reader.Read(); axName = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("LocalizedAxisName") || reader.ValueTextEquals("localizedAxisName")) { reader.Read(); loc = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("OrientationName") || reader.ValueTextEquals("orientationName")) { reader.Read(); orient = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("Value") || reader.ValueTextEquals("value")) { reader.Read(); val = ReadDoubleSafe(ref reader, 0); }
                        else { reader.Read(); reader.Skip(); }
                    }
                    axes.Add(new IdeologyAxisSnap(axName, loc, orient, val));
                }
            }
            else if (reader.ValueTextEquals("Civics") || reader.ValueTextEquals("civics"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    string def = "", loc = "", status = "", activeChoiceDef = "", activeChoiceLoc = "";
                    var choiceShifts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("DefinitionName") || reader.ValueTextEquals("definitionName")) { reader.Read(); def = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("LocalizedName") || reader.ValueTextEquals("localizedName")) { reader.Read(); loc = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("Status") || reader.ValueTextEquals("status")) { reader.Read(); status = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("ActiveChoiceName") || reader.ValueTextEquals("activeChoiceName")) { reader.Read(); activeChoiceDef = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("LocalizedActiveChoiceName") || reader.ValueTextEquals("localizedActiveChoiceName")) { reader.Read(); activeChoiceLoc = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("Choices") || reader.ValueTextEquals("choices"))
                        {
                            reader.Read();
                            if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                                string cName = "", cShift = "";
                                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                                {
                                    if (reader.TokenType != JsonTokenType.PropertyName) continue;
                                    if (reader.ValueTextEquals("Name") || reader.ValueTextEquals("name")) { reader.Read(); cName = ReadStrSafe(ref reader); }
                                    else if (reader.ValueTextEquals("IdeologicalShift") || reader.ValueTextEquals("ideologicalShift")) { reader.Read(); cShift = ReadStrSafe(ref reader); }
                                    else { reader.Read(); reader.Skip(); }
                                }
                                if (!string.IsNullOrEmpty(cName)) choiceShifts[cName] = cShift;
                            }
                        }
                        else { reader.Read(); reader.Skip(); }
                    }

                    if (string.Equals(status, "Enacted", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(def))
                    {
                        choiceShifts.TryGetValue(activeChoiceDef, out string? shift);
                        enacted[def] = new CivicSnap(def, string.IsNullOrEmpty(loc) ? def : loc, activeChoiceLoc.Trim(), shift ?? "");
                    }
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
    }

    private static int ReadReligion(ref Utf8JsonReader reader, List<ReligionSnap> religions)
    {
        int stateRel = -1;
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return stateRel; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("StateReligionIndex") || reader.ValueTextEquals("stateReligionIndex")) { reader.Read(); stateRel = ReadIntSafe(ref reader, -1); }
            else if (reader.ValueTextEquals("KnownReligions") || reader.ValueTextEquals("knownReligions"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    int rIdx = -1, founder = -1, leader = -1, followers = 0, holy = 0, tier = -1;
                    string rName = "";
                    var tenets = new List<string>();

                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("ReligionIndex") || reader.ValueTextEquals("religionIndex")) { reader.Read(); rIdx = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("Name") || reader.ValueTextEquals("name")) { reader.Read(); rName = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("FounderEmpireIndex") || reader.ValueTextEquals("founderEmpireIndex")) { reader.Read(); founder = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("LeaderEmpireIndex") || reader.ValueTextEquals("leaderEmpireIndex")) { reader.Read(); leader = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("FollowersCount") || reader.ValueTextEquals("followersCount")) { reader.Read(); followers = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("HolySitesCount") || reader.ValueTextEquals("holySitesCount")) { reader.Read(); holy = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("Tier") || reader.ValueTextEquals("tier")) { reader.Read(); tier = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("AdoptedTenetNames") || reader.ValueTextEquals("adoptedTenetNames"))
                        {
                            reader.Read();
                            if (reader.TokenType == JsonTokenType.StartArray)
                            {
                                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                                {
                                    string tn = ReadStrSafe(ref reader);
                                    if (!string.IsNullOrEmpty(tn)) tenets.Add(tn);
                                }
                            }
                            else reader.Skip();
                        }
                        else { reader.Read(); reader.Skip(); }
                    }

                    if (rIdx >= 0 && (!string.IsNullOrEmpty(rName) || followers > 0 || holy > 0 || tenets.Count > 0))
                        religions.Add(new ReligionSnap(rIdx, rName, founder, leader, followers, holy, tier, tenets));
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
        return stateRel;
    }

    private static void ReadDiplomacy(ref Utf8JsonReader reader, List<RelationSnap> relations)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("MajorRelations") || reader.ValueTextEquals("majorRelations"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    int other = -1;
                    int? since = null;
                    string state = "Unknown", agr = "";
                    double? myWs = null, theirWs = null;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("OtherEmpireIndex") || reader.ValueTextEquals("otherEmpireIndex")) { reader.Read(); other = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("DiplomaticState") || reader.ValueTextEquals("diplomaticState")) { reader.Read(); state = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("TurnWhenStateBegun") || reader.ValueTextEquals("turnWhenStateBegun")) { reader.Read(); since = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("ActiveAgreements") || reader.ValueTextEquals("activeAgreements")) { reader.Read(); agr = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("MyWarSupport") || reader.ValueTextEquals("myWarSupport")) { reader.Read(); myWs = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("TheirWarSupport") || reader.ValueTextEquals("theirWarSupport")) { reader.Read(); theirWs = ObservedValue.Number(ref reader); }
                        else { reader.Read(); reader.Skip(); }
                    }
                    if (other >= 0) relations.Add(new RelationSnap(other, state, since, agr, myWs, theirWs));
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
    }

    private static void ReadWonders(ref Utf8JsonReader reader, List<WonderSnap> wonders)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("ArtificialWonders") || reader.ValueTextEquals("artificialWonders"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    string def = "", loc = "", status = "";
                    int era = 0, claimed = -1;
                    double fame = 100;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("DefinitionName") || reader.ValueTextEquals("definitionName")) { reader.Read(); def = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("LocalizedName") || reader.ValueTextEquals("localizedName")) { reader.Read(); loc = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("Status") || reader.ValueTextEquals("status")) { reader.Read(); status = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("EraIndex") || reader.ValueTextEquals("eraIndex")) { reader.Read(); era = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("ClaimedByEmpireIndex") || reader.ValueTextEquals("claimedByEmpireIndex")) { reader.Read(); claimed = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("FameReward") || reader.ValueTextEquals("fameReward")) { reader.Read(); fame = ReadDoubleSafe(ref reader, 100); }
                        else { reader.Read(); reader.Skip(); }
                    }
                    if (!string.IsNullOrEmpty(def)) wonders.Add(new WonderSnap(def, loc, era, status, claimed, fame));
                }
            }
            else { reader.Read(); reader.Skip(); }
        }
    }

    private static int ReadSettlementDistrictSummary(ref Utf8JsonReader reader, Dictionary<string, int> typeCounts)
    {
        int totalUrban = 0;
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return 0; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("Districts") || reader.ValueTextEquals("districts"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                        string dType = "", dDef = "";
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                        {
                            if (reader.TokenType != JsonTokenType.PropertyName) continue;
                            if (reader.ValueTextEquals("DistrictType") || reader.ValueTextEquals("districtType")) { reader.Read(); dType = ReadStrSafe(ref reader); }
                            else if (reader.ValueTextEquals("DefinitionName") || reader.ValueTextEquals("definitionName")) { reader.Read(); dDef = ReadStrSafe(ref reader); }
                            else { reader.Read(); reader.Skip(); }
                        }
                        bool isExp = string.Equals(dType, "Exploitation", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(dDef, "Exploitation", StringComparison.OrdinalIgnoreCase);
                        if (!isExp && !string.IsNullOrEmpty(dDef))
                        {
                            totalUrban++;
                            string cat = ClassifyDistrictCategoryZh(dDef);
                            typeCounts[cat] = typeCounts.TryGetValue(cat, out int cnt) ? cnt + 1 : 1;
                        }
                    }
                }
                else { reader.Read(); reader.Skip(); }
            }
        }
        return totalUrban;
    }
}
