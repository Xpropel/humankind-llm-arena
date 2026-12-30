using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class R47DynamicActionSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static JsonObject CloneSpec(string toolName) =>
            (JsonObject)JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;

        static EmpireCompleteHumanView BuildBaseView() => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 10,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true },
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                HasConsulate = true,
                ExpansionActive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true }
        };

        run("R47-1: Diplomacy dynamic schema includes live native actions, strips forbidden cheats, and never mutates static AllSpecs", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherIsAlive = true,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "DeclareFormalWar", IsAvailable = true },
                    new() { Action = "ForceWhitePeace", IsAvailable = true },
                    new() { Action = "StartToFillGiftProposition", IsAvailable = true },
                    new() { Action = "ProposeAllianceTreaty", IsAvailable = false }
                }
            });

            var cloned = CloneSpec("diplomacy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { cloned }, view);
            var actionEnum = cloned["function"]!["parameters"]!["properties"]!["action"]!["enum"]!
                .AsArray().Select(n => n!.GetValue<string>()).ToList();

            Assert(actionEnum.Contains("DeclareFormalWar"), "Live available DeclareFormalWar must appear.");
            Assert(!actionEnum.Contains("ForceWhitePeace"), "Forbidden cheat ForceWhitePeace must be stripped.");
            Assert(!actionEnum.Contains("StartToFillGiftProposition"), "UI multi-step internal must be excluded.");
            Assert(!actionEnum.Contains("ProposeAllianceTreaty"), "Unavailable action must not be added.");

            var staticEnum = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs["diplomacy"].OpenAiDefinition)
                .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("action")
                .GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert(staticEnum.Count > 10 && staticEnum.Contains("ProposeAllianceTreaty"),
                "TurnToolCatalog.AllSpecs['diplomacy'] static schema must never be mutated.");
        });

        run("R47-2: Minor, consulate, and congress dynamic schemas reflect live options and preserve minor_action.treaty string contract", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Status = "Alive",
                PatronizeFailures = "None",
                EnactTreatyFailures = new List<string> { "OpenBorders=None", "BlockedTreaty=InsufficientInfluence" },
                RentableArmies = new List<RentableMercenaryArmyDto> { new() { ArmyGuid = 777, CanRentNow = true } }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherIsAlive = true,
                MyLeverageStockExact = 50m,
                LeverageActions = new List<LeverageActionDto>
                {
                    new()
                    {
                        Name = "LeverageReduceWarSupport",
                        IsAvailable = true,
                        FailureFlags = "None",
                        LeveragePointCostExact = 10m
                    }
                }
            });
            view.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 0,
                IsCivicVoteUnlocked = true,
                NextSessionLeaderEmpireIndex = 0,
                NextSessionTurnBegin = 5,
                Options = new List<CongressOptionDto>
                {
                    new()
                    {
                        ViewerEmpireIndex = 0,
                        Action = "start_civic_vote",
                        Definition = "Civics_Era2_Example",
                        Flags = "None"
                    }
                }
            };

            var minorTool = CloneSpec("minor_action");
            var consulateTool = CloneSpec("consulate_action");
            var congressTool = CloneSpec("congress_action");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(
                new List<JsonObject> { minorTool, consulateTool, congressTool }, view);

            var minorProps = minorTool["function"]!["parameters"]!["properties"]!;
            var minorOps = minorProps["op"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            Assert(minorOps.Contains("patronize") && minorOps.Contains("treaty") && minorOps.Contains("rent_army"),
                "minor_action live ops mismatch.");
            Assert(minorProps["treaty"]!["type"]!.GetValue<string>() == "string" && minorProps["treaty"]!["enum"] == null,
                "minor_action.treaty must stay an unconstrained string without enum.");

            var consulateOps = consulateTool["function"]!["parameters"]!["properties"]!["op"]!["enum"]!
                .AsArray().Select(x => x!.GetValue<string>()).ToList();
            Assert(consulateOps.Contains("leverage"), "consulate_action must expose leverage when stock >= cost.");

            var congressOps = congressTool["function"]!["parameters"]!["properties"]!["op"]!["enum"]!
                .AsArray().Select(x => x!.GetValue<string>()).ToList();
            Assert(congressOps.SequenceEqual(new[] { "start_civic_vote" }),
                "congress_action must expose only verified CongressRules.Available ops.");
        });

        run("R47-3: Static extensible op fields in DiplomacyAndSocietyToolDefs are documented strings without rigid enums", () =>
        {
            foreach (string tool in new[] { "minor_action", "surrender_terms", "consulate_action", "congress_action" })
            {
                var opElem = JsonSerializer.SerializeToElement(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)
                    .GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("op");
                Assert(opElem.GetProperty("type").GetString() == "string" &&
                       !opElem.TryGetProperty("enum", out _) &&
                       !string.IsNullOrWhiteSpace(opElem.GetProperty("description").GetString()),
                    $"{tool}.op must be a documented string without a rigid static enum.");
            }
        });
    }
}
