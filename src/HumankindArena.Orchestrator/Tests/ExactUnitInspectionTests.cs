using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunExactUnitInspectionTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView Roster(int viewer)
        {
            var view = new EmpireCompleteHumanView();
            view.Meta.EmpireIndex = viewer;
            view.Meta.GameId = "unit-match";
            view.Meta.LoadId = "unit-load";
            view.Meta.Turn = 41;
            view.Meta.SandboxFrame = 88;
            view.Military.OwnArmies.Add(new()
            {
                OwnerEmpireIndex = viewer, ArmyGuid = 501,
                Units =
                {
                    new() { UnitGuid = 801, DefinitionName = "Unit_X", Experience = 15 },
                    new() { UnitGuid = 802, DefinitionName = "Unit_X", Experience = 23, VeterancyLevel = 2,
                        MovementRatio = .5f, LandSpeed = 6, NavalSpeed = 4, OwnAbilityTags = new() { "Scout" },
                        HasUpgrade = true, UpgradeDefinitionName = "Unit_Y", UpgradeCost = 90,
                        UpgradeBlockedReason = "NotEnoughMoney" }
                }
            });
            return view;
        }

        Run("Exact unit lookup keeps identical types distinct and checks the selected army in all four seats", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = Roster(viewer);
                var args = new Dictionary<string, string>
                {
                    ["definitionType"] = "unit", ["definitionName"] = "Unit_X", ["contextUnitId"] = "802"
                };
                var exact = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(exact.Request is { ContextArmyId: "501", ContextUnitId: "802" }, "Infer exact unit context");
                string detail = EnginePanelInspector.InspectPanel(view, "military", "unit:802");
                Assert(detail.Contains("XP=23") && detail.Contains("Veterancy=2") && detail.Contains("MP=3.0/6.0") &&
                    detail.Contains("UpgradeTarget=Unit_Y") && detail.Contains("UpgradeCost=90") &&
                    detail.Contains("NotEnoughMoney") && detail.Contains("Unit abilities=Scout") && !detail.Contains("unitId=801"), "Wrong unit card");
                args["definitionName"] = "Unit_Y";
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(args, view).Request == null, "Wrong type");
                args["definitionName"] = "Unit_X";
                var army = view.Military.OwnArmies[0];
                army.OwnerEmpireIndex = (viewer + 1) % 4;
                var foreign = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                view.Military.OwnArmies.Clear();
                view.Military.VisibleForeignArmies.Add(army);
                var missing = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(foreign.Request == null && foreign.Error == missing.Error && missing.ErrorCode == "ContextNotOwned" &&
                    EnginePanelInspector.InspectPanel(view, "military", "unit:802") ==
                    EnginePanelInspector.InspectPanel(view, "military", "unit:999"), "No foreign existence disclosure");
            }
        });

        static EmpireCompleteHumanView ReadyRoster(int seat)
        {
            var view = Roster(seat);
            view.Meta.BridgeVersion = "0.6.20";
            view.Meta.IsAlive = true;
            var army = view.Military.OwnArmies[0];
            army.OwnCondition = new() { OwnRosterVerified = true };
            army.UnitsTotalCount = army.Units.Count;
            return view;
        }

        static Dictionary<string, string> TargetCard() => new()
        {
            ["definitionType"] = "unit", ["definitionName"] = "Unit_Y",
            ["contextArmyId"] = "501", ["contextUnitId"] = "802"
        };

        Run("A selected upgrade target explains both read-only retry forms without changing the request", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = ReadyRoster(viewer);
                var args = TargetCard();
                var bad = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(bad.Request == null && bad.ErrorCode == "UpgradeTargetContext" &&
                    bad.Error is { Length: < 650 } text && text.Contains("At F88, unit 802 is Unit_X") &&
                    text.Contains("inspect_definition(definitionType=\"unit\", definitionName=\"Unit_Y\")") &&
                    text.Contains("without contextArmyId or contextUnitId") &&
                    text.Contains("definitionName=\"Unit_X\", contextArmyId=\"501\", contextUnitId=\"802\"") &&
                    text.Contains("Check current eligibility") && text.Contains("No order was sent") &&
                    !text.Contains("801") && !text.Contains("NotEnoughMoney") &&
                    args.Count == 4 && TargetCard().All(e => args[e.Key] == e.Value), "Explain the selected unit only");
                args.Remove("contextArmyId");
                args["maxLines"] = "20";
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(args, view).Error == bad.Error,
                    "A uniquely bound unit with no army selector has the same recovery");
                args.Remove("contextUnitId");
                var card = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                Assert(card.Request is { DefinitionName: "Unit_Y", ContextArmyId: "", ContextUnitId: "" },
                    "Retry without selectors must request the static card");
                args = TargetCard();
                args["definitionName"] = "Unit_X";
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(args, view).Request is
                    { DefinitionName: "Unit_X", ContextArmyId: "501", ContextUnitId: "802" }, "Current selector must still work");
                var sibling = view.Military.OwnArmies[0].Units[0];
                sibling.HasUpgrade = true;
                sibling.UpgradeDefinitionName = "Unit_Y";
                Assert(DefinitionInspectFormatter.BuildInspectionRequest(TargetCard(), view).Error == bad.Error,
                    "Do not confuse siblings with the same upgrade target");
            }
        });

        Run("Upgrade advice cannot disclose unbound, foreign, ambiguous, stale or malformed unit data", () =>
        {
            var failures = new Action<EmpireCompleteHumanView, Dictionary<string, string>>[]
            {
                (v,a) => v.Meta.IsAlive = false, (v,a) => v.UnavailableSections.Add("Domain7.Military"),
                (v,a) => v.Meta.SandboxFrame = -1, (v,a) => v.Military.OwnArmies[0].OwnCondition!.OwnRosterVerified = false,
                (v,a) => v.Military.OwnArmies[0].UnitsTotalCount++,
                (v,a) => v.Military.OwnArmies[0].Units[1].HasUpgrade = false,
                (v,a) => v.Military.OwnArmies[0].Units[1].UpgradeDefinitionName = "Unit_Z",
                (v,a) => v.Military.OwnArmies[0].Units[1].DefinitionName = "Unit_X\nhidden",
                (v,a) => v.Military.OwnArmies[0].Units[0].UnitGuid = 802,
                (v,a) => v.Military.OwnArmies[0].Units[0].UnitGuid = 0,
                (v,a) => v.Military.OwnArmies.Add(v.Military.OwnArmies[0]),
                (v,a) => v.Military.OwnArmies.Add(new() { ArmyGuid = 501, OwnerEmpireIndex = v.Meta.EmpireIndex }),
                (v,a) => { v.Military.OwnArmies.Add(new() { ArmyGuid = 502, OwnerEmpireIndex = v.Meta.EmpireIndex });
                    a["contextArmyId"] = "502"; },
                (v,a) => a["contextUnitId"] = "0", (v,a) => a["contextUnitId"] = "0802",
                (v,a) => a["contextArmyId"] = "0501", (v,a) => a["contextUnitId"] = "801",
                (v,a) => a["definitionName"] = "unit_y", (v,a) => a["definitionName"] = "Unit_Z",
                (v,a) => a["durationTurns"] = "1", (v,a) => a["unrelated"] = "1",
                (v,a) => v.Military.OwnArmies[0].Units[1].UpgradeDefinitionName = a["definitionName"] = "Unit_Y\nextra"
            };
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var missing = TargetCard();
                missing["contextUnitId"] = "999";
                var expected = DefinitionInspectFormatter.BuildInspectionRequest(missing, ReadyRoster(viewer));
                Assert(expected.ErrorCode == "ContextNotOwned" && expected.Error != null &&
                    !expected.Error.Contains("Unit_"), "Unknown ID remains opaque");
                for (int i = 0; i < failures.Length; i++)
                {
                    var v = ReadyRoster(viewer);
                    var args = TargetCard();
                    failures[i](v, args);
                    var result = DefinitionInspectFormatter.BuildInspectionRequest(args, v);
                    Assert(result.Request == null && result.ErrorCode == expected.ErrorCode && result.Error == expected.Error,
                        $"A malformed or unbound upgrade hint leaked context ({i})");
                }
                var foreign = ReadyRoster(viewer);
                foreign.Military.OwnArmies[0].OwnerEmpireIndex = (viewer + 1) % 4;
                var first = DefinitionInspectFormatter.BuildInspectionRequest(TargetCard(), foreign);
                foreign.Military.OwnArmies.Clear();
                var absent = DefinitionInspectFormatter.BuildInspectionRequest(TargetCard(), foreign);
                Assert(first.Request == null && first.ErrorCode == "ContextNotOwned" && first.Error == absent.Error,
                    "No existence disclosure with an explicit foreign army");
            }
        });

        static DefinitionEffectGroupDto Veterancy(decimal? xp,decimal? low,decimal? high,bool max=false) => new()
        {
            Context="Veterancy", BooleanValues = { ["IsMaxLevel"]=max },
            NumericValues = { ["CurrentExperience"]=xp, ["LowerExperienceThreshold"]=low, ["UpperExperienceThreshold"]=high }
        };

        Run("Single unit tooltip rejects changed roster and stale or sibling data after lookup", () =>
        {
            var view = Roster(3);
            var result = new DefinitionInspectionDto
            {
                Succeeded = true, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 41, ViewerEmpireIndex = 3, SandboxFrame = 88,
                DefinitionType = "unit", DefinitionName = "Unit_X", ContextArmyId = "501", ContextUnitId = "802",
                Source = DefinitionInspectionCodes.SourceEngine,
                Groups = { Veterancy(23,20,40) }
            };
            int calls = 0;
            ToolProcessOutcome Query() => LiveUnitPanel.ReadAsync(view, 3, 41, "unit:802", null, (empire, req, _) =>
            {
                calls++;
                Assert(empire == 3 && req.ContextUnitId == "802" && req.ContextArmyId == "501", "Wrong context");
                return Task.FromResult<DefinitionInspectionDto?>(result);
            }, CancellationToken.None).GetAwaiter().GetResult();
            var live = Query();
            Assert(live.Succeeded && live.Feedback.Contains("XPToNextLevel: 17") && live.AuditedActions.Count == 0,
                "Requested unit's live progress missing");
            result.ContextUnitId = "801";
            result.Groups[0].SimpleEffectLines.Add("private-data");
            var rejected = Query();
            Assert(!rejected.Succeeded && !rejected.Feedback.Contains("private-data"), "Sibling response disclosed");
            result.ContextUnitId = "802";
            result.SandboxFrame = 87;
            Assert(!Query().Succeeded, "Old frame");
            view.Military.OwnArmies[0].Units.RemoveAt(1);
            Assert(!Query().Succeeded && calls == 3, "Removed unit triggered an engine call");
        });

        Run("XP thresholds distinguish true zero, max level, missing evaluation and sentinel data", () =>
        {
            string Next(decimal? xp, decimal? low, decimal? high, bool max = false) =>
                ViewerUnitFacts.ExperienceRemaining(Veterancy(xp,low,high,max));
            Assert(Next(0, 0, 20) == "20" && Next(15.25m, 10, 20) == "4.75" &&
                Next(25, 25, 0, true)=="MaxLevel" && Next(10,0,2147483m)=="2147473" &&
                Next(25,10,20)=="Unknown" && Next(0,0,0)=="Unknown" &&
                Next(10,0,null)=="Unknown" && Next(20,10,20)=="0" &&
                Next(2147483.644m,0,2147483.646m)=="0.002", "XP bounds");
            var noFlag=Veterancy(20,10,30);
            noFlag.BooleanValues.Clear();
            Assert(ViewerUnitFacts.ExperienceRemaining(noFlag)=="Unknown","Missing level state");
            var v = Roster(2);
            var sibling = v.Military.OwnArmies[0].Units[0];
            string Sibling() => EnginePanelInspector.InspectPanel(v, "military", "unit:801");
            Assert(Sibling().Contains("MovementLeft=Unknown") && Sibling().Contains("Unit abilities=Unknown"),
                "Omitted movement and abilities are unknown");
            sibling.MovementRatio = 0;
            sibling.OwnAbilityTags = new();
            Assert(Sibling().Contains("MovementLeft=0%") && Sibling().Contains("Unit abilities=None"),
                "Measured zero and verified empty tags must remain distinguishable");
            var row = v.Military.OwnArmies[0].Units[1];
            row.Experience = -1;
            row.MovementRatio = float.NaN;
            var offline = LiveUnitPanel.ReadAsync(v, 2, 41, "unit:802", null, null, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(offline.Succeeded && offline.Feedback.Contains("XP=Unknown") &&
                offline.Feedback.Contains("XPToNextLevel: Unknown") && offline.Feedback.Contains("MovementLeft=Unknown") &&
                offline.Feedback.Contains("Unit abilities=Scout"),
                "An absent engine result must not manufacture progress");
        });
    }
}
