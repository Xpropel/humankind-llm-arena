using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 tests covering:
/// - R26 FoW-strict move_army (PlayerPathUnavailable) and battle_preview (maxTurns/ApproachFail) schema notes.
/// - T147 4-turn war-to-recovery acknowledge_report live schema enum &amp; RetainedBattleResults prompt visibility.
/// - Line caps, pure LF, zero BOM, and strict hygiene.
/// </summary>
public static class SR09PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR09-1 (R26): EnrichMoveArmy and EnrichBattlePreview surface FoW-strict guidance idempotently without leaking hidden causes", () =>
        {
            var view = BuildBaseView();
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 0, IsLocked = true
            });

            var moveParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["armyId"] = new JsonObject { ["type"] = "string", ["description"] = "Numeric armyId." },
                    ["maxTurns"] = new JsonObject { ["type"] = "integer", ["description"] = "Positive turn horizon." }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("move_army", moveParams, view);
            DynamicActionSchemaPersonalizer.Enrich("move_army", moveParams, view);

            string moveMaxDesc = moveParams["properties"]!["maxTurns"]!["description"]!.GetValue<string>();
            string moveArmyDesc = moveParams["properties"]!["armyId"]!["description"]!.GetValue<string>();
            Assert(moveMaxDesc.Contains("PlayerPathUnavailable", StringComparison.Ordinal) &&
                   moveMaxDesc.Contains("hidden causes unconfirmed", StringComparison.Ordinal) &&
                   !moveMaxDesc.Contains("FoggedStep", StringComparison.Ordinal) &&
                   !moveMaxDesc.Contains("OccupiedByHiddenUnit", StringComparison.Ordinal) &&
                   moveMaxDesc.Split(" Live note:").Length == 2,
                $"move_army maxTurns guidance invalid or leaks hidden cause: {moveMaxDesc}");
            Assert(moveArmyDesc.Contains("Locked=True", StringComparison.Ordinal) &&
                   moveArmyDesc.Split(" Live note:").Length == 2,
                $"move_army armyId should note all-locked armies idempotently: {moveArmyDesc}");

            var bpParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["armyId"] = new JsonObject { ["type"] = "string", ["description"] = "Own attacking armyId." },
                    ["targetArmyId"] = new JsonObject { ["type"] = "string", ["description"] = "Visible foreign armyId." },
                    ["maxTurns"] = new JsonObject { ["type"] = "integer", ["description"] = "Positive travel horizon." }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("battle_preview", bpParams, view);
            DynamicActionSchemaPersonalizer.Enrich("battle_preview", bpParams, view);

            string bpMaxDesc = bpParams["properties"]!["maxTurns"]!["description"]!.GetValue<string>();
            Assert(bpMaxDesc.Contains("ApproachFail", StringComparison.Ordinal) &&
                   bpMaxDesc.Contains("BattlePreviewUnavailable", StringComparison.Ordinal) &&
                   bpMaxDesc.Split(" Live note:").Length == 2,
                $"battle_preview maxTurns guidance invalid or duplicated: {bpMaxDesc}");
        });

        run("R279 route tools separate a movement attempt, a visible preview and a deferred end_turn", () =>
        {
            var view=BuildBaseView();
            view.Military.OwnArmies.Add(new ArmyCompleteState{ArmyGuid=45,OwnerEmpireIndex=0,IsLocked=false});
            static JsonObject Parameters(string name)=>System.Text.Json.JsonSerializer
                .SerializeToNode(TurnToolCatalog.AllSpecs[name].OpenAiDefinition)!["function"]!["parameters"]!.AsObject();
            static string Description(JsonObject p,string key)=>p["properties"]![key]!["description"]!.GetValue<string>();
            var move=TurnToolCatalog.AllSpecs["move_army"];var route=TurnToolCatalog.AllSpecs["map_route"];
            var p=Parameters("move_army");var raw=p.DeepClone();var q=Parameters("map_route");
            var fromRoute=q.DeepClone();
            Assert(move.Cardinality==ToolCardinalityKind.RepeatableEditable &&
                route.Cardinality==ToolCardinalityKind.ReadOnlyInspection &&
                move.RequiredParameters.SequenceEqual(new[]{"armyId","x","y","maxTurns"}) &&
                route.RequiredParameters.SequenceEqual(move.RequiredParameters),"Cardinality or selection changed.");
            foreach(var node in new[]{p,q}){
                Assert(Description(node,"forcedPenultimateTile").Contains("LiveVisible tile index just before goal") &&
                    Description(node,"acceptHostileAtDestination").Contains("No attack") &&
                    node["properties"]!["acceptHostileAtDestination"]!["type"]!.GetValue<string>()=="boolean" &&
                    Description(node,"maxTurns").Contains("Arrival can be later"),"Occupancy, approach or horizon conflated.");
            }
            Assert(route.ShortDescription.Contains("Read-only preview in live sight") &&
                route.ShortDescription.Contains("move_army rechecks") && route.ShortDescription.Contains("Step T1 is now") &&
                Description(p,"armyId").Contains("MP and menu access do not prove a route"),"Menu access was treated as route evidence.");
            DynamicActionSchemaPersonalizer.Enrich("move_army",p,view);
            var once=p.DeepClone();
            DynamicActionSchemaPersonalizer.Enrich("move_army",p,view);
            DynamicActionSchemaPersonalizer.Enrich("map_route",q,view);
            string horizon=Description(p,"maxTurns");
            Assert(horizon.Contains("Positive search limit.") && horizon.Contains("hidden causes unconfirmed") &&
                horizon.Contains("range:<armyId>:1") && horizon.Contains("then map_route") &&
                horizon.Contains("Review a deferred end_turn. No move retry required.") &&
                !horizon.Contains("if approaching fogged") && !horizon.Contains("45") &&
                JsonNode.DeepEquals(once,p) && JsonNode.DeepEquals(fromRoute,q) &&
                JsonNode.DeepEquals(Parameters("move_army"),raw),"Unsafe retry advice or modified global schema.");
        });

        run("SR09-2 (T147 war-to-recovery): EnrichAcknowledgeReport enumerates exact own 64-hex pending reportIds and excludes foreign rows", () =>
        {
            string ownId = new string('a', 64);
            string foreignId = new string('b', 64);
            var view = BuildBaseView();
            view.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = 0,
                Turn = 147,
                Action = "ack_artillery_strike_start",
                Phase = "Start",
                OwnParticipationVerified = true,
                ReportId = ownId
            });
            view.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                Viewer = 1,
                Turn = 147,
                Action = "ack_artillery_strike_start",
                Phase = "Start",
                OwnParticipationVerified = true,
                ReportId = foreignId
            });

            var ackParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["reportId"] = new JsonObject { ["type"] = "string", ["description"] = "Exact reportId." }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("acknowledge_report", ackParams, view);
            var enumArr = ackParams["properties"]!["reportId"]!["enum"] as JsonArray;
            string desc = ackParams["properties"]!["reportId"]!["description"]!.GetValue<string>();
            Assert(enumArr != null && enumArr.Count == 1 &&
                   enumArr[0]!.GetValue<string>() == ownId &&
                   !desc.Contains("bbbb", StringComparison.Ordinal) &&
                   desc.Contains("1 total", StringComparison.Ordinal),
                $"acknowledge_report enum must contain only own 64-hex ID: {ackParams.ToJsonString()}");
        });

        run("SR09-3 (T147): Interactive prompt and TacticalReplyPrompt expose battle report ack / summary wiring", () =>
        {
            string root = FindRepoRoot();
            string milSec = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs"), Encoding.UTF8);
            string wake = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/TacticalReplyPrompt.cs"), Encoding.UTF8);
            Assert(milSec.Contains("RetainedBattleResults.Append(sb,view,true);", StringComparison.Ordinal) &&
                   milSec.Contains("PlayerMissionReports.Summary(view)", StringComparison.Ordinal) &&
                   wake.Contains("acknowledge_report(reportId=", StringComparison.Ordinal) &&
                   wake.Contains("Battle Result Summaries (`acknowledge_report`)", StringComparison.Ordinal),
                "Interactive and wake-up prompts must preserve battle report ack/summary visibility for T147.");
        });

        run("SR09-4: SR-09 prompt/schema files stay within line caps, pure LF, and zero BOM", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, maxLines) in new (string Path, int Max)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR09PromptSchemaTests.cs", 1_000)
            })
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                Assert(!raw.Contains((byte)'\r'), $"{rel} must use pure LF.");
                string text = Encoding.UTF8.GetString(raw);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 147,
            SandboxFrame = 1500,
            WorldWidth = 20,
            WorldHeight = 10,
            IsAlive = true,
            LoadId = "sr09-test-load",
            BridgeVersion = "0.6.20",
            NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
