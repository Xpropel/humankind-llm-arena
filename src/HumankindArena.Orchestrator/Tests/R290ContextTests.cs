using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class R290ContextTests
{
    private const string Workers = "city_workers";
    private const string Spawn = "change_unit_spawn_position";
    private const string Live = " Live note: ";

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static EmpireCompleteHumanView Seat(int seat = 1) => new()
    {
        Meta = new()
        {
            EmpireIndex = seat, EmpireGuid = 100UL + (ulong)seat, NumberOfMajorEmpires = 4,
            GameId = "synthetic", LoadId = "fixture", Turn = 8, SandboxFrame = 30,
            SeatObservationSequence = 4, CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(2),
            BridgeVersion = "0.6.20", WorldWidth = 40, WorldHeight = 32, IsAlive = true,
            KnownFameStandings = [new() { EmpireIndex = seat, IsSelf = true, IsAlive = true }]
        },
        Diplomacy = new() { GrievanceViewerEmpireIndex = seat, ExpansionActive = true, HasConsulate = true }
    };

    private static SettlementCompleteState City(ulong id, int x) => new()
    {
        SettlementGuid = id, Status = "City", CityFlags = "None",
        Workplaces =
        [
            new() { WorkplaceType = "Food", AssignedPopulation = 2, MaxSlots = 2 },
            new() { WorkplaceType = "Industry", AssignedPopulation = 0, MaxSlots = 1 },
            new() { WorkplaceType = "Money", AssignedPopulation = 0, MaxSlots = 0 },
            new() { WorkplaceType = "Science", AssignedPopulation = 0, MaxSlots = 0 }
        ],
        UnitSpawnSlots = [new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true }],
        AvailableSpawns =
        [
            new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, Column = x, Row = 2, TileIndex = 80 + x },
            new() { UnitSpawnType = UnitSpawnTypeNames.Land, CanSelectNow = true, IsSelected = true, Column = x, Row = 3, TileIndex = 120 + x }
        ]
    };

    private static string Wire(object value) => JsonSerializer.Serialize(value, OpenAiStreamingClient.CompactJsonOptions);

    private static JsonObject Fields(JsonNode tool) => tool["function"]!["parameters"]!["properties"]!.AsObject();
    private static string Text(JsonNode tool, string key) => Fields(tool)[key]!["description"]!.GetValue<string>();
    private static string[] Options(JsonNode tool, string key) =>
        Fields(tool)[key]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();

    private static JsonObject CityTool(string name, EmpireCompleteHumanView view, string? omit = null)
    {
        object original = TurnToolCatalog.AllSpecs[name].OpenAiDefinition;
        string before = Wire(original);
        var tool = JsonSerializer.SerializeToNode(original)!.AsObject();
        if (omit != null) Fields(tool).Remove(omit);
        var palette = new DynamicToolPaletteSnapshot { ActiveToolNames = [name], OpenAiTools = [tool] };
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette, view);
        string once = Wire(palette.OpenAiTools);
        DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette, view);
        Check(once == Wire(palette.OpenAiTools) && before == Wire(original), "Repeated personalization changed the schema or a catalog template.");
        return (JsonObject)palette.OpenAiTools.Single();
    }

    private static void Once(string text, string expected)
    {
        int start = text.IndexOf(expected, StringComparison.Ordinal);
        Check(start >= 0 && text.LastIndexOf(expected, StringComparison.Ordinal) == start, "A required detail was missing or repeated.");
    }

    // Reconstruct the old repeated property only. Keep the same schema, enum values and wire serializer.
    private static void Smaller(JsonObject tool, string key, string previousNote, int minimumSaved)
    {
        string current = Wire(tool);
        var old = tool.DeepClone();
        string value = Text(old, key);
        int marker = value.IndexOf(Live, StringComparison.Ordinal);
        Check(marker >= 0, "Missing field guidance.");
        Fields(old)[key]!["description"] = value[..marker] + Live + previousNote;
        string prior = Wire(old);
        int saved = Encoding.UTF8.GetByteCount(prior) - Encoding.UTF8.GetByteCount(current);
        Check(current.Length < prior.Length && saved >= minimumSaved,
            $"Expected at least {minimumSaved} fewer UTF-8 bytes, observed {saved}.");
    }

    private static void Contact(EmpireCompleteHumanView view, int peer)
    {
        view.Meta.KnownFameStandings.Add(new() { EmpireIndex = peer, IsAlive = true });
        view.Diplomacy.MajorRelations.Add(new()
        {
            OtherEmpireIndex = peer, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace", IsAtWar = false,
            ConsulateOptions = [new() { Viewer = view.Meta.EmpireIndex, Peer = peer, Turn = view.Meta.Turn,
                Agreement = "BuildOtherEmblematicUnit", Action = "Propose", Flags = "None" }]
        });
    }

    private static JsonObject Panel(EmpireCompleteHumanView view)
    {
        var palette = TurnToolCatalog.EvaluateDynamicPalette(view, new HashSet<string>());
        int index = palette.ActiveToolNames.IndexOf("view_panel");
        Check(index >= 0, "Panel missing.");
        return JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!.AsObject();
    }

    internal static void Register(Action<string, Action> run)
    {
        run("R290 context: complete city worker evidence once with distinct source and destination enums", () =>
        {
            var v = Seat();
            v.Settlements = [City(702, 4), City(701, 1)];
            v.Settlements[0].CityFlags = "Captured";
            v.Settlements[0].Workplaces[2].MaxSlots = 2;
            var tool = CityTool(Workers, v);
            const string table = "Global enum describes parameter type across cities; per-city valid moves: " +
                "701(Food 2/2, Industry 0/1, Money 0/0, Science 0/0: food>industry); " +
                "702(Food 2/2, Industry 0/1, Money 0/2, Science 0/0: food>money). " +
                "Per-city occupied/vacant/movable: 701(occ=2/3, vac=1, maxMov=1, food>industry<=1); " +
                "702(occ=2/5, vac=3, maxMov=2, captured:toJob=food|money_only, food>money<=2).";
            Check(Options(tool, "job").SequenceEqual(new[] { "food" }) &&
                  Options(tool, "toJob").SequenceEqual(new[] { "industry", "money" }) &&
                  Text(tool, "job").EndsWith(Live + table, StringComparison.Ordinal) &&
                  Text(tool, "toJob").EndsWith(Live + "See job for transfers and limits by city.", StringComparison.Ordinal),
                  "Worker availability or city-specific transfer bounds changed.");
            Once(Text(tool, "job") + Text(tool, "toJob"), table);
            Smaller(tool, "toJob", table, 250);
            Check(Text(CityTool(Workers, v, "job"), "toJob").EndsWith(Live + table, StringComparison.Ordinal),
                  "An incomplete schema pointed to a missing source field.");
        });

        run("R290 context: zero pairs, missing limits and incomplete data stay distinct", () =>
        {
            var v = Seat();
            var city = City(701, 1);
            v.Settlements.Add(city);
            city.Workplaces[1].MaxSlots = 0;
            var zero = CityTool(Workers, v);
            Once(Text(zero, "job") + Text(zero, "toJob"), "0 valid same-city transfer pairs");
            Check(Options(zero, "job").Length == 4 && Options(zero, "toJob").Length == 4 &&
                  Text(zero, "job").Contains("701(occ=2/2, vac=0, maxMov=0)"), "Zero pairs changed the default choices.");
            city.Workplaces[1].MaxSlots = null;
            var partial = CityTool(Workers, v);
            Check(Options(partial, "job").SequenceEqual(new[] { "food" }) && Options(partial, "toJob").Length == 4 &&
                  Text(partial, "job").Contains("capacity unknown") && !Text(partial, "toJob").Contains(Live),
                  "Unknown capacity must keep the original source-only note.");
            city.Workplaces.RemoveAt(1);
            var missing = CityTool(Workers, v);
            Once(Text(missing, "job") + Text(missing, "toJob"), "701(incomplete: unknown)");
            Check(Text(missing, "job").Contains("701(occ=?, vac=?, maxMov=?)") &&
                  Text(missing, "toJob").Contains("See job") && Options(missing, "job").Length == 4 &&
                  Options(missing, "toJob").Length == 4, "Missing data acquired restrictions or lost context.");
        });

        run("R290 context: every selectable spawn coordinate appears once and selected pins stay excluded", () =>
        {
            var v = Seat();
            v.Settlements = [City(703, 8), City(702, 4), City(701, 1)];
            v.Settlements[0].AvailableSpawns.RemoveAt(0);
            v.Settlements[2].AvailableSpawns.Add(new() { UnitSpawnType = UnitSpawnTypeNames.Land,
                CanSelectNow = true, Column = 3, Row = 2, TileIndex = 83 });
            var tool = CityTool(Spawn, v);
            const string types = "[701: Land]; [702: Land].";
            const string sites = "Executable (cityId, spawnType@x,y): [701: Land@(1,2)/(3,2)]; [702: Land@(4,2)]; [703: none].";
            const string prefix = "Global enum describes parameter type across cities only. Ready spawn types with unselected alternatives: Land. ";
            const string prior = prefix + "Per-city: " + types + " " + sites;
            string city = Text(tool, "cityId"), spawn = Text(tool, "spawnType");
            Once(city + spawn, types);
            Once(city + spawn, sites);
            Check(Options(tool, "spawnType").SequenceEqual(new[] { "Land" }) &&
                  city.EndsWith(types + " " + sites, StringComparison.Ordinal) &&
                  spawn.EndsWith(prefix + "See cityId for types and listed coordinates.", StringComparison.Ordinal) &&
                  !(city + spawn).Contains("(8,3)"), "Spawn information was truncated or a selected pin was advertised.");
            Smaller(tool, "spawnType", prior, 75);
            Check(Text(CityTool(Spawn, v, "cityId"), "spawnType").EndsWith(prior, StringComparison.Ordinal),
                  "A missing cityId field must leave a self-contained spawnType note.");
            v.Settlements[1].AvailableSpawns[0].UnitSpawnType = "";
            Check(!Text(CityTool(Spawn, v), "spawnType").Contains(Live), "Unknown spawn type left stale options.");
        });

        run("R290 context: city tool variants are isolated between seats", () =>
        {
            var a = Seat();
            var b = Seat(0);
            a.Settlements.Add(City(701, 1));
            b.Settlements.Add(City(702, 5));
            foreach (var key in new[] { Workers, Spawn })
            {
                var first = CityTool(key, a);
                string before = Wire(first);
                string other = Wire(CityTool(key, b));
                Check(before.Contains("701") && !before.Contains("702") && other.Contains("702") && !other.Contains("701") &&
                      Wire(first) == before && Wire(CityTool(key, a)) == before, "A city note escaped its seat.");
            }
        });

        run("R290 context: only the menu canonicalizes unordered contacts and agreement groups", () =>
        {
            var v = Seat();
            Contact(v, 2);
            Contact(v, 0);
            v.Diplomacy.AgreementCatalog =
            [
                new() { Category = "Military", Level = 3, Ability = "Armistice" },
                new() { Category = "Cultural", Level = 2, Ability = "Research" },
                new() { Category = "Cultural", Level = 1, Ability = "Exchange" }
            ];
            string original = DiplomaticTargets.Hint(v);
            string prototype = Wire(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition);
            var first = Panel(v);
            string target = Text(first, "targetId");
            Check(original.IndexOf("\"2\"", StringComparison.Ordinal) < original.IndexOf("\"0\"", StringComparison.Ordinal) &&
                  original == DiplomaticTargets.Hint(v) && v.Diplomacy.MajorRelations[0].OtherEmpireIndex == 2 &&
                  v.Diplomacy.AgreementCatalog[0].Category == "Military", "A menu reordered the original player reading.");
            Once(target, "\"0\", \"0:sphere\", \"2\", \"2:sphere\"");
            Once(target, "\"0:morale\", \"0:shared_units\", \"2:morale\", \"2:shared_units\"");
            Once(target, "(Cultural 1-2, Military 3). Effects only.");
            v.Diplomacy.MajorRelations.Reverse();
            Check(target.Contains(DiplomaticTargets.Hint(v), StringComparison.Ordinal) &&
                  Wire(first) == Wire(Panel(v)), "Permuting contacts changed the menu or lost a current selector.");
            v.Diplomacy.AgreementCatalog.Reverse();
            Check(Wire(first) == Wire(Panel(v)) && prototype == Wire(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition),
                  "Permuting groups or levels changed the menu or its template.");
        });

        run("R290 context: permissions still control war score, shared units and contact visibility", () =>
        {
            var v = Seat();
            Contact(v, 2);
            Contact(v, 0);
            string Read() => Text(Panel(v), "targetId");
            string initial = Read();
            Check(initial.Contains("\"2:shared_units\"") && !initial.Contains("\"2:warscore\""), "Unexpected peaceful controls.");
            v.Diplomacy.HasConsulate = false;
            string noOffice = Read();
            Check(!noOffice.Contains(":shared_units") && noOffice.Contains("\"2:morale\""), "Lost consulate kept a shared control or hid an unrelated reading.");
            v.Diplomacy.HasConsulate = true;
            var peer = v.Diplomacy.MajorRelations[0];
            peer.IsAtWar = true;
            peer.DiplomaticState = "War";
            peer.WarScoreStatus = "Direct";
            peer.MyCurrentWarScoreExact = 2m;
            peer.TheirCurrentWarScoreExact = 1m;
            string war = Read();
            Check(war.Contains("\"2:warscore\"") && !war.Contains("\"2:shared_units\"") && war.Contains("\"0:shared_units\""),
                  "The war changed the wrong partner's controls.");
            peer.MyCurrentWarScoreExact = null;
            Check(!Read().Contains("\"2:warscore\""), "An incomplete war reading advertised war score.");
            peer.IsFullyKnown = false;
            string partial = Read();
            Check(!partial.Contains("\"2\"") && !partial.Contains("\"2:") && partial.Contains("\"0:morale\""),
                  "A partial contact obtained a numeric selector.");
            peer.IsFullyKnown = true;
            v.Diplomacy.MajorRelations.Add(peer);
            Check(!Read().Contains("\"2:"), "Sorting hid a duplicate relation.");
        });

        run("R290 context: diplomatic menus never share seat data or synthesize missing levels", () =>
        {
            var v = Seat();
            Contact(v, 2);
            v.Diplomacy.AgreementCatalog =
            [
                new() { Category = "Commerce", Level = 1, Ability = "Transit" },
                new() { Category = "Commerce", Level = 3, Ability = "Shipping" }
            ];
            string Read() => Text(Panel(v), "targetId");
            Check(!Read().Contains("Commerce"), "Noncontiguous agreement levels were filled in.");
            v.Diplomacy.AgreementCatalog[1].Level = 1;
            Check(!Read().Contains("Commerce"), "Duplicate agreement level accepted.");
            v.Diplomacy.AgreementCatalog[1].Level = 2;
            string first = Read();
            Check(first.Contains("Commerce 1-2") && first.Contains("\"2:shared_units\""), "A valid menu did not recover.");
            var other = Seat(2);
            Contact(other, 1);
            string second = Text(Panel(other), "targetId");
            Check(!second.Contains("Commerce") && !second.Contains("\"2:") && second.Contains("\"1:shared_units\"") &&
                  Read() == first, "A selector or agreement crossed seats.");
            v.Diplomacy.GrievanceViewerEmpireIndex = 2;
            string mismatched = Read();
            Check(!mismatched.Contains("\"2:") && !mismatched.Contains("Commerce") &&
                  mismatched.Contains(DiplomaticTargets.StaticFilters), "Mismatched seat received a private menu.");
            v.Meta.BridgeVersion = "0.6.18";
            Check(Read().Contains(DiplomaticTargets.Template), "A legacy menu lost its selector template.");
        });
    }
}
