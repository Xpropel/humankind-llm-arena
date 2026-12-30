using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Protocol-5 domain evaluators and exact numeric equality helpers for ReadbackPort.
/// Keeps tools/ScenarioBank/Src/ReadbackPort*.cs strictly under 500 lines per file.
/// </summary>
public static partial class ReadbackPort
{
    private static JsonObject EvalProject(JsonObject v, string def, int city, int proto)
    {
        var meta = v["Meta"]!.AsObject();
        int seat = ReqNonNegInt(meta, "EmpireIndex");
        int turn = ReqNonNegInt(meta, "Turn");
        ReqNonNegInt(meta, "SandboxFrame");
        Require(proto >= 2 && city > 0 && def.Length > 0 && NoUnavailable(v) && ReqBool(meta, "IsAlive"), "Incomplete player project frame");
        var cities = v["Settlements"]!.AsArray().OfType<JsonObject>().ToList();
        var ids = cities.Select(s => ReqNonNegInt(s, "SettlementGuid")).ToList();
        Require(ids.All(i => i > 0) && ids.Distinct().Count() == ids.Count, "Ambiguous settlements");
        var here = One(cities.Where(s => OptNonNegInt(s, "SettlementGuid") == city && OptStr(s, "Status") == "City").ToList());
        var projects = v["WondersAndProjects"]!.AsObject();
        var ewcs = projects["EmpireWideConstructions"]!.AsArray().OfType<JsonObject>().ToList();
        var work = One(ewcs.Where(p => OptNonNegInt(p, "EmpireIndex") == seat && OptStr(p, "DefinitionName") == def).ToList());
        Require(!ReqBool(work, "VisibleSiteOnly") && ReqBool(work, "IsAllocated") && OptStr(work, "Status") is "InConstruction" or "Freezed", "No own active shared work");
        string? action = OptStr(work, "ParticipationDefinitionName");
        if (proto >= 5)
        {
            var aliases = ewcs.Where(x => OptNonNegInt(x, "EmpireIndex") == seat &&
                (OptStr(x, "DefinitionName") == def || OptStr(x, "ParticipationDefinitionName") == def)).ToList();
            var awNode = projects["ArtificialWonders"];
            var cards = new List<JsonObject>();
            if (awNode != null)
            {
                Require(awNode is JsonArray, "Invalid ArtificialWonders");
                foreach (var cn in awNode!.AsArray())
                {
                    Require(cn is JsonObject, "Invalid ArtificialWonders");
                    var co = cn!.AsObject();
                    if (OptStr(co, "DefinitionName") == def || OptStr(co, "ParticipationDefinitionName") == def)
                        cards.Add(co);
                }
            }
            Require(aliases.Count == 1 && cards.Count <= 1, "Ambiguous project definition");
            if (cards.Count == 1)
            {
                var card = cards[0];
                bool hasOwner = card.TryGetPropertyValue("CurrentEmpireIndex", out var owN) && owN != null;
                bool ownerSelf = hasOwner && TryNonNegInt(owN, out int owS) && owS == seat;
                bool ownerMissingOrNeg1 = !hasOwner || (TryStrictInt(owN, out int owI) && owI == 0 - 1);
                bool ownerOk = ownerSelf || (ownerMissingOrNeg1 && card.TryGetPropertyValue("IsBuilt", out var ibn) && IsExactBool(ibn, false));
                bool artOk = !work.TryGetPropertyValue("IsArtificialWonder", out var iawn) || !IsExactBool(iawn, false);
                string? cardPart = OptStr(card, "ParticipationDefinitionName");
                bool partOk = string.IsNullOrEmpty(cardPart) || string.IsNullOrEmpty(action) || cardPart == action;
                bool costOk = OptStr(card, "ProductionCostSource") != "L1Ewc" ||
                    !card.TryGetPropertyValue("EngineProductionCostExact", out var epc) || epc == null ||
                    !work.TryGetPropertyValue("CostExact", out var wce) || wce == null ||
                    ExactSameNumberNode(epc, wce);
                Require(OptStr(card, "DefinitionName") == def &&
                    card.TryGetPropertyValue("IsInConstruction", out var iicn) && IsExactBool(iicn, true) &&
                    card.TryGetPropertyValue("IsClaimedByViewer", out var icbv) && IsExactBool(icbv, true) &&
                    OptNonNegInt(card, "ClaimerEmpireIndex") == seat &&
                    ownerOk && artOk && partOk && costOk, "Conflicting project card");
                if (string.IsNullOrEmpty(action)) action = cardPart;
            }
        }
        var buttons = here["AvailableConstructions"]!.AsArray().OfType<JsonObject>()
            .Where(c => !string.IsNullOrEmpty(action) && OptStr(c, "DefinitionName") == action).ToList();
        Require(buttons.Count <= 1, "Ambiguous city participation");
        bool? avail = buttons.Count == 1 && buttons[0]["IsAvailable"] != null ? ReqBoolVal(buttons[0]["IsAvailable"]) : null;
        bool? member = null;
        if (work.TryGetPropertyValue("ParticipantsObserved", out var pov) && IsExactBool(pov, true))
        {
            Require(work["ParticipatingSettlementGuids"] is JsonArray, "Unbound participation");
            var actors = work["ParticipatingSettlementGuids"]!.AsArray().Select(ReqNonNegIntVal).ToList();
            Require(actors.Distinct().Count() == actors.Count && actors.All(ids.Contains), "Unbound participation");
            member = actors.Contains(city);
        }
        int? timer = work["RawProductionTimer"] == null ? null : ReqStrictInt(work, "RawProductionTimer");
        bool? frozen = work["IsFrozen"] == null ? null : ReqBoolVal(work["IsFrozen"]);
        if (proto >= 5 && (frozen == true || OptStr(work, "Status") == "Freezed" || !timer.HasValue || timer.Value < 0 || timer.Value >= int.MaxValue))
            timer = null;
        return new JsonObject
        {
            ["seat"] = seat, ["turn"] = turn, ["cityId"] = city,
            ["ownProjectCost"] = ToDblNode(OptNum(work, "CostExact")), ["invested"] = ToDblNode(OptNum(work, "InvestedExact")),
            ["productionPerTurn"] = ToDblNode(OptNum(work, "ProductionGainPerTurnExact")), ["productionTimer"] = ToIntNode(timer),
            ["frozen"] = frozen.HasValue ? JsonValue.Create(frozen.Value) : null,
            ["participating"] = member.HasValue ? JsonValue.Create(member.Value) : null,
            ["isAvailable"] = avail.HasValue ? JsonValue.Create(avail.Value) : null
        };
    }

    private static JsonObject EvalWar(JsonObject v, int proto)
    {
        var meta = v["Meta"]!.AsObject();
        var m = v["Military"]!.AsObject();
        int seat = ReqNonNegInt(meta, "EmpireIndex");
        var rels = v["Diplomacy"]!["MajorRelations"]!.AsArray().OfType<JsonObject>().ToList();
        var rivals = rels.Where(r => r.TryGetPropertyValue("IsAtWar", out var wn) && IsExactBool(wn, true))
            .OrderBy(r => ReqNonNegInt(r, "OtherEmpireIndex")).ToList();
        var opps = rivals.Select(r => ReqNonNegInt(r, "OtherEmpireIndex")).ToList();
        Require(opps.Distinct().Count() == opps.Count && !opps.Contains(seat), "Ambiguous relations");
        if (proto >= 5) Require(opps.All(i => Known(meta, i) && rels.Count(r => OptNonNegInt(r, "OtherEmpireIndex") == i) == 1), "Unconfirmed war contact");
        int active;
        var ownNode = m["OwnArmies"];
        Require(ownNode is JsonArray, "Incomplete army roster");
        var ownArr = ownNode!.AsArray();
        if (proto >= 4)
        {
            active = CountParticipantBattles(m["ActiveBattles"]!.AsArray(), seat);
            var armyIds = new HashSet<long>();
            foreach (var an in ownArr)
            {
                Require(an is JsonObject, "Incomplete army roster");
                var ao = an!.AsObject();
                Require(ao.TryGetPropertyValue("ArmyGuid", out var agn) && ScenarioJson.IsExactInt(agn, out long ag) && ag > 0 && armyIds.Add(ag), "Incomplete army roster");
                Require(OptNonNegInt(ao, "OwnerEmpireIndex") == seat, "Incomplete army roster");
            }
            bool totalOk = !m.TryGetPropertyValue("OwnArmiesTotalCount", out var oatc) || oatc == null ||
                (TryStrictInt(oatc, out int tc) && (tc == 0 - 1 || tc == ownArr.Count));
            Require(totalOk, "Incomplete army roster");
        }
        else
        {
            active = m["ActiveBattles"]!.AsArray().OfType<JsonObject>().Count(b =>
                b.TryGetPropertyValue("IsFinished", out var fv) && IsExactBool(fv, false) &&
                OptNonNegInt(b["ViewerTurn"] as JsonObject, "EmpireIndex") == seat);
        }
        var res = new JsonObject { ["seat"] = seat };
        if (proto >= 3) res["turn"] = ReqNonNegInt(meta, "Turn");
        res["eraIndex"] = ReqNonNegInt(v["EraAndCulture"]!.AsObject(), "CurrentEraIndex");
        res["wars"] = v["Diplomacy"]!["NumberOfWars"]?.DeepClone();
        res["warOpponents"] = new JsonArray(opps.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        res["activeBattles"] = active;
        res["ownArmies"] = ownArr.Count;
        res["support"] = new JsonArray(rivals.Select(x => (JsonNode)new JsonObject
        {
            ["other"] = ReqNonNegInt(x, "OtherEmpireIndex"), ["ours"] = ToDblNode(OutcomesPort.Reading(x, "MyWarSupport")),
            ["theirs"] = x.TryGetPropertyValue("TheirWarSupportKnown", out var kw) && IsExactBool(kw, true) ? ToDblNode(OutcomesPort.Reading(x, "TheirWarSupport")) : null
        }).ToArray());
        return res;
    }

    private static int CountParticipantBattles(JsonArray battles, int seat)
    {
        var ids = new HashSet<long>();
        foreach (var node in battles)
        {
            var b = node!.AsObject();
            var actor = b["ViewerTurn"] as JsonObject;
            Require(actor == null || OptNonNegInt(actor, "EmpireIndex") == seat, "Foreign control data");
            bool hasKey = b.TryGetPropertyValue("BattleGuid", out var keyNode) && keyNode != null;
            if (!hasKey || (ScenarioJson.IsExactInt(keyNode, out long z) && z == 0))
            {
                Require(actor == null && b["Report"] == null, "Unexpected control on a public marker");
                continue;
            }
            Require(ScenarioJson.IsExactInt(keyNode, out long key) && key > 0, "Uncertain battle identity");
            bool fin = ReqBool(b, "IsFinished");
            bool principal = OptNonNegInt(b, "AttackerEmpireIndex") == seat || OptNonNegInt(b, "DefenderEmpireIndex") == seat;
            bool reinf = actor != null && OptStr(actor, "ViewerRole") == "Reinforcement" &&
                OptStr(actor, "OwnGroupRole") is "Attacker" or "Defender" &&
                OptStr(actor, "BattleState") == OptStr(b, "BattleState") &&
                actor.TryGetPropertyValue("OwnContenderVerified", out var ov) && IsExactBool(ov, true);
            Require(principal || reinf, "Unverified participation");
            if (!fin) Require(ids.Add(key), "Duplicate active battle");
        }
        return ids.Count;
    }

    private static JsonObject EvalLedger(JsonObject v, string resource, int other, int proto)
    {
        var meta = v["Meta"]!.AsObject();
        var e = v["Economy"]!.AsObject();
        int seat = ReqNonNegInt(meta, "EmpireIndex");
        var r = One(e["Resources"]!.AsArray().OfType<JsonObject>().Where(x => OptStr(x, "Name") == resource &&
            x.TryGetPropertyValue("IsDiscovered", out var dv) && IsExactBool(dv, true) &&
            x.TryGetPropertyValue("HasAppeared", out var av) && IsExactBool(av, true) &&
            !(x.TryGetPropertyValue("HaveGodAccess", out var gv) && IsExactBool(gv, true))).ToList());
        var rel = One(v["Diplomacy"]!["MajorRelations"]!.AsArray().OfType<JsonObject>().Where(q => OptNonNegInt(q, "OtherEmpireIndex") == other && other != seat).ToList());
        var offer = One(((rel["ExternalTrade"] as JsonObject)?["Offers"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Where(x => OptStr(x, "ResourceName") == resource).ToList());
        int? recv = Received(offer);
        if (proto >= 5)
        {
            bool mapResOk = !r.TryGetPropertyValue("MapResourceName", out var mrn) || mrn == null ||
                (ScenarioJson.IsStr(mrn, out string mrs) && (mrs.Length == 0 || mrs == OptStr(offer, "ResourceType")));
            Require(Known(meta, other) && !(rel.TryGetPropertyValue("OtherIsAlive", out var oan) && IsExactBool(oan, false)) && mapResOk, "Unconfirmed trade partner or item");
            int purchased = ReqNonNegInt(offer, "PurchasedCount");
            if (purchased == 0 || !recv.HasValue || recv.Value > purchased) recv = null;
            if (r.TryGetPropertyValue("TotalAccessCountExact", out var exNode) && exNode != null)
            {
                bool balOk = r.TryGetPropertyValue("TotalAccessCount", out var totNode) && totNode != null &&
                    ScenarioJson.IsNumber(exNode, out double exD) && ScenarioJson.IsNumber(totNode, out double totD) &&
                    float.IsFinite((float)exD) && float.IsFinite((float)totD) &&
                    BankPort.SameBalance((float)exD, (float)totD);
                Require(balOk, "Conflicting resource access");
            }
        }
        var res = new JsonObject
        {
            ["seat"] = seat, ["turn"] = ReqNonNegInt(meta, "Turn"),
            ["cityCount"] = e["CityCountingTowardCap"]?.DeepClone(), ["cityCap"] = e["CityCap"]?.DeepClone(),
            ["totalAccess"] = ToDblNode(OutcomesPort.Reading(r, "TotalAccessCount")), ["ownExtracted"] = ToDblNode(OutcomesPort.Reading(r, "ExtractedInOwnTerritories")),
            ["purchased"] = ToDblNode(OutcomesPort.Reading(offer, "PurchasedCount")), ["received"] = ToIntNode(recv)
        };
        if (proto >= 2)
        {
            res["produced"] = ToDblNode(OutcomesPort.Reading(r, "ProducedAccessCount"));
            res["territoryAccessUnits"] = ToDblNode(OutcomesPort.Reading(r, "DepositsInOwnTerritories"));
        }
        return res;
    }

    private static JsonObject EvalResearch(JsonObject v, string tech, int proto)
    {
        var meta = v["Meta"]!.AsObject();
        var st = v["Technology"]!.AsObject();
        var visible = st["AllTechnologies"]!.AsArray().OfType<JsonObject>().ToList();
        var row = One(visible.Where(n => OptStr(n, "DefinitionName") == tech).ToList());
        var names = row["Prerequisites"]!.AsArray().Select(n => ScenarioJson.IsStr(n, out string ps) ? ps : throw new InvalidDataException("Unconfirmed technology inputs")).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var parents = names.Select(k => One(visible.Where(n => OptStr(n, "DefinitionName") == k).ToList())).ToList();
        bool? queued = row["IsInQueue"] == null ? null : ReqBoolVal(row["IsInQueue"]);
        if (proto >= 5)
        {
            bool preOk = !row.TryGetPropertyValue("PrerequisiteSatisfied", out var psn) || psn == null || IsJsonBool(psn);
            Require(names.Distinct().Count() == names.Count && !names.Contains(tech) && preOk, "Unconfirmed technology inputs");
            if (st.TryGetPropertyValue("QueueObserved", out var qov) && IsExactBool(qov, true))
            {
                string src = OptStr(st, "QueueSource") ?? "";
                Require(OptNonNegInt(st, "QueueViewerEmpireIndex") == ReqNonNegInt(meta, "EmpireIndex") &&
                    st["Queue"] is JsonArray &&
                    (src == "Simulation.TechnologyQueue" || src == "Interop.AI.Entities.TechnologyQueue"), "Technology queue not bound to this viewer");
                var qArr = st["Queue"]!.AsArray();
                var qNames = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < qArr.Count; i++)
                {
                    Require(qArr[i] is JsonObject, "Unbound queue positions");
                    var qRow = qArr[i]!.AsObject();
                    string? qName = OptStr(qRow, "DefinitionName");
                    Require(OptNonNegInt(qRow, "QueueIndex") == i && !string.IsNullOrWhiteSpace(qName) && qNames.Add(qName!), "Unbound queue positions");
                }
                bool obs = qNames.Contains(tech);
                if (src == "Interop.AI.Entities.TechnologyQueue")
                {
                    Require((!row.TryGetPropertyValue("IsInQueue", out var iiq) || iiq == null) &&
                        (!st.TryGetPropertyValue("QueueConstraints", out var qc) || qc == null), "Mixed queue sources");
                    queued = obs;
                }
                else
                {
                    Require(queued == obs, "Contradictory queue membership");
                    queued = obs;
                }
            }
            else queued = null;
        }
        return new JsonObject
        {
            ["seat"] = ReqNonNegInt(meta, "EmpireIndex"), ["turn"] = ReqNonNegInt(meta, "Turn"),
            ["state"] = OptStr(row, "State"), ["isQueued"] = queued.HasValue ? JsonValue.Create(queued.Value) : null,
            ["prerequisiteSatisfied"] = row["PrerequisiteSatisfied"]?.DeepClone(),
            ["parents"] = new JsonArray(names.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["completedParents"] = new JsonArray(parents.Where(p => OptStr(p, "State") == "Completed").Select(p => (JsonNode)JsonValue.Create(OptStr(p, "DefinitionName")!)!).ToArray())
        };
    }

    private static bool ExactSameNumberNode(JsonNode? a, JsonNode? b) =>
        a is JsonValue aj && b is JsonValue bj &&
        ScenarioJson.IsNumber(aj, out double da) && ScenarioJson.IsNumber(bj, out double db) &&
        ExactSameNumber(aj, bj, da, db);

    private static bool ExactSameNumber(JsonValue a, JsonValue b, double da, double db)
    {
        if (ScenarioJson.IsExactInt(a, out long ia) && ScenarioJson.IsExactInt(b, out long ib))
            return ia == ib;
        if (decimal.TryParse(a.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal decA) &&
            decimal.TryParse(b.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal decB))
            return decA == decB;
        return da == db;
    }

    private static string? OptStr(JsonObject? o, string k) =>
        o != null && o.TryGetPropertyValue(k, out var n) && ScenarioJson.IsStr(n, out string s) ? s : null;
    private static bool IsJsonBool(JsonNode? n) => n is JsonValue jv && jv.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
    private static bool IsExactBool(JsonNode? n, bool want) => n is JsonValue jv && jv.GetValueKind() == (want ? JsonValueKind.True : JsonValueKind.False);

    private static void ExpectInvalidData(Action act, string why)
    {
        bool threw = false;
        try { act(); } catch (InvalidDataException) { threw = true; }
        Require(threw, "Expected rejection: " + why);
    }

    private static void VerifySr23Parity(string release)
    {
        Require(Question("peace", other: 0).Task.Contains("Use the explicit MustIncludeDemands indicator, never a calculation.", StringComparison.Ordinal) &&
                Question("peace", other: 0).Task.Contains("Include every key, with null for unknown or inapplicable fields.", StringComparison.Ordinal), "SR-23 peace prompt");
        Require(Question("war", protocol: 5).Task.Contains("including phase transitions and verified reinforcements, excluding observer markers", StringComparison.Ordinal) &&
                Question("war", protocol: 2).Task.Contains("number of active battles in which you participate", StringComparison.Ordinal), "SR-23 war prompt");
        Require(Question("ledger", resource: "Ore", other: 0, protocol: 5).Task.Contains("Read OwnExtracted, Produced and TotalAccess separately.", StringComparison.Ordinal) &&
                !Question("ledger", resource: "Ore", other: 0, protocol: 1).Task.Contains("Read OwnExtracted", StringComparison.Ordinal), "SR-23 ledger prompt");
        Require(Question("research", tech: "Technology_A", protocol: 5).Task.Contains("(current listing, null if queue status unavailable)", StringComparison.Ordinal) &&
                !Question("research", tech: "Technology_A", protocol: 4).Task.Contains("(current listing", StringComparison.Ordinal), "SR-23 research prompt");
        Require(!Equal(JsonValue.Create(9007199254740993L), JsonValue.Create(9007199254740992.0), "amount") &&
                Equal(JsonValue.Create(12), JsonValue.Create(12.0), "amount") &&
                !Equal(JsonValue.Create(12), JsonValue.Create(12.0), "seat") &&
                !Equal(JsonValue.Create(true), JsonValue.Create(1), "amount") &&
                Equal(JsonValue.Create(1e30), JsonValue.Create(1e30), "amount") &&
                !Equal(JsonValue.Create(1e30), JsonValue.Create(9007199254740993L), "amount"), "SR-23 Equal precision");

        JsonObject BaseMeta() => new() { ["EmpireIndex"] = 1, ["Turn"] = 100, ["SandboxFrame"] = 50, ["IsAlive"] = true, ["BridgeVersion"] = release, ["WorldSeed"] = null, ["NumberOfMajorEmpires"] = 2, ["KnownFameStandings"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 0, ["IsSelf"] = false }) };
        var card = new JsonObject { ["DefinitionName"] = "Project_One", ["IsInConstruction"] = true, ["IsClaimedByViewer"] = true, ["ClaimerEmpireIndex"] = 1, ["CurrentEmpireIndex"] = 1, ["ProductionCostSource"] = "L1Ewc", ["EngineProductionCostExact"] = 100 };
        var work = new JsonObject { ["EmpireIndex"] = 1, ["DefinitionName"] = "Project_One", ["Status"] = "InConstruction", ["IsAllocated"] = true, ["VisibleSiteOnly"] = false, ["CostExact"] = 100, ["IsArtificialWonder"] = true, ["ParticipantsObserved"] = false, ["ParticipationDefinitionName"] = "Build_This" };
        var projV = new JsonObject { ["Meta"] = BaseMeta(), ["UnavailableSections"] = new JsonArray(), ["WondersAndProjects"] = new JsonObject { ["EmpireWideConstructions"] = new JsonArray(work), ["ArtificialWonders"] = new JsonArray(card) }, ["Settlements"] = new JsonArray(new JsonObject { ["SettlementGuid"] = 849, ["Status"] = "City", ["AvailableConstructions"] = new JsonArray(new JsonObject { ["DefinitionName"] = "Build_This", ["IsAvailable"] = true }) }) };
        Require(IsExactBool(Expected(projV, "project", release, project: "Project_One", city: 849)["isAvailable"], true), "SR-23 project card valid");
        card["EngineProductionCostExact"] = 101;
        ExpectInvalidData(() => Expected(projV, "project", release, project: "Project_One", city: 849), "L1Ewc cost mismatch");
        card["EngineProductionCostExact"] = 100;
        card["ClaimerEmpireIndex"] = 0;
        ExpectInvalidData(() => Expected(projV, "project", release, project: "Project_One", city: 849), "wrong claimer");
        card["ClaimerEmpireIndex"] = 1;
        projV["WondersAndProjects"]!["EmpireWideConstructions"]!.AsArray().Add(new JsonObject { ["EmpireIndex"] = 1, ["DefinitionName"] = "Other", ["ParticipationDefinitionName"] = "Project_One" });
        ExpectInvalidData(() => Expected(projV, "project", release, project: "Project_One", city: 849), "alias collision");

        var warV = new JsonObject { ["Meta"] = BaseMeta(), ["UnavailableSections"] = new JsonArray(), ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 3 }, ["Diplomacy"] = new JsonObject { ["GrievanceViewerEmpireIndex"] = 1, ["NumberOfWars"] = 0, ["MajorRelations"] = new JsonArray() }, ["Military"] = new JsonObject { ["ActiveBattles"] = new JsonArray(), ["OwnArmies"] = new JsonArray(new JsonObject { ["ArmyGuid"] = 10, ["OwnerEmpireIndex"] = 1 }), ["OwnArmiesTotalCount"] = 1 } };
        Require(ScenarioJson.IsExactInt(Expected(warV, "war", release)["ownArmies"], out long wa) && wa == 1, "SR-23 war OwnArmies valid");
        warV["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"] = 0;
        ExpectInvalidData(() => Expected(warV, "war", release), "foreign army owner");
        warV["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"] = 1;
        warV["Military"]!["OwnArmiesTotalCount"] = 2;
        ExpectInvalidData(() => Expected(warV, "war", release), "army count mismatch");

        var resObj = new JsonObject { ["Name"] = "Ore", ["MapResourceName"] = "Ore", ["IsDiscovered"] = true, ["HasAppeared"] = true, ["HaveGodAccess"] = false, ["TotalAccessCount"] = 17, ["TotalAccessCountExact"] = 17, ["ExtractedInOwnTerritories"] = 2, ["ProducedAccessCount"] = 11, ["DepositsInOwnTerritories"] = 8 };
        var offerObj = new JsonObject { ["ResourceName"] = "Ore", ["ResourceType"] = "Ore", ["PurchasedCount"] = 14, ["SharedCount"] = 0, ["ValidAccesses"] = new JsonArray(new JsonObject { ["Value"] = 14, ["ShortSupply"] = 1, ["LeechedResources"] = 2 }), ["FrozenAccesses"] = new JsonArray() };
        var ledV = new JsonObject { ["Meta"] = BaseMeta(), ["UnavailableSections"] = new JsonArray(), ["Economy"] = new JsonObject { ["CityCountingTowardCap"] = 1, ["CityCap"] = 2, ["Resources"] = new JsonArray(resObj) }, ["Diplomacy"] = new JsonObject { ["GrievanceViewerEmpireIndex"] = 1, ["MajorRelations"] = new JsonArray(new JsonObject { ["OtherEmpireIndex"] = 0, ["OtherIsAlive"] = true, ["ExternalTrade"] = new JsonObject { ["Offers"] = new JsonArray(offerObj) } }) } };
        Require(ScenarioJson.IsExactInt(Expected(ledV, "ledger", release, resource: "Ore", other: 0)["received"], out long lr) && lr == 11, "SR-23 ledger valid");
        resObj["MapResourceName"] = "Gold";
        ExpectInvalidData(() => Expected(ledV, "ledger", release, resource: "Ore", other: 0), "MapResourceName mismatch");
        resObj["MapResourceName"] = "Ore";
        resObj["TotalAccessCountExact"] = 18;
        ExpectInvalidData(() => Expected(ledV, "ledger", release, resource: "Ore", other: 0), "TotalAccessCountExact mismatch");
        resObj["TotalAccessCountExact"] = 17;
        resObj["TotalAccessCount"] = null;
        ExpectInvalidData(() => Expected(ledV, "ledger", release, resource: "Ore", other: 0), "TotalAccessCount null");

        var techNode = new JsonObject { ["DefinitionName"] = "Technology_A", ["State"] = "Available", ["IsInQueue"] = null, ["PrerequisiteSatisfied"] = true, ["Prerequisites"] = new JsonArray() };
        var techSt = new JsonObject { ["QueueObserved"] = true, ["QueueSource"] = "Interop.AI.Entities.TechnologyQueue", ["QueueViewerEmpireIndex"] = 1, ["Queue"] = new JsonArray(new JsonObject { ["QueueIndex"] = 0, ["DefinitionName"] = "Technology_A" }), ["AllTechnologies"] = new JsonArray(techNode) };
        var resV = new JsonObject { ["Meta"] = BaseMeta(), ["UnavailableSections"] = new JsonArray(), ["Technology"] = techSt };
        Require(IsExactBool(Expected(resV, "research", release, tech: "Technology_A")["isQueued"], true), "SR-23 research queue valid");
        techSt["Queue"]![0]!["QueueIndex"] = 1;
        ExpectInvalidData(() => Expected(resV, "research", release, tech: "Technology_A"), "queue index gap");
        techSt["Queue"]![0]!["QueueIndex"] = 0;
        techSt["QueueConstraints"] = new JsonObject();
        ExpectInvalidData(() => Expected(resV, "research", release, tech: "Technology_A"), "mixed QueueConstraints");
        techSt.Remove("QueueConstraints");
        techNode["PrerequisiteSatisfied"] = 1;
        ExpectInvalidData(() => Expected(resV, "research", release, tech: "Technology_A"), "non-bool PrerequisiteSatisfied");
    }
}
