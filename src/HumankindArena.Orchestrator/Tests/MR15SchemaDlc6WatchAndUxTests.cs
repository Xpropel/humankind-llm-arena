using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-15 Beta verification suite:
/// - HasAgent excludes base-game StealthMax &gt; 0 combat units lacking agent/diplomat/intel/DLC6 tags.
/// - DynamicActionSchemaPersonalizer gates DLC6 agent ops, congress_action, and crisis diplomacy actions on ExpansionActive == true.
/// - WatchLateGame computes signed TurnsUntilDetonation (fail-closed on null/negative) and exposes IsCanceled on WatchNuclearStrike.
/// - MR14 P2-1 UX clarity: battle:&lt;battleGuid&gt;, Airfield BuildableSites vs MissileSilo separation, canonical topic 03 hint,
///   own-only NoAirDefenseInTerritory clarity, and offline bombard: PreviewUnavailable bridge-vs-sidecar hint.
/// </summary>
public static class MR15SchemaDlc6WatchAndUxTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR15-Beta-1: HasAgent rejects bare StealthMax > 0 combat units and accepts real Agent/Diplomat/IntelGatherer/DLC6 tags", () =>
        {
            var stealthCombat = new ArmyCompleteState
            {
                ArmyGuid = 1001UL, OwnerEmpireIndex = 0, IsLocked = false,
                StealthMax = 20f, StealthValue = 20f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 1002UL, DefinitionName = "LandUnit_Era6_Common_Commandos", OwnAbilityTags = new List<string> { "Stealth" } }
                }
            };
            Assert(!FieldOperationRules.HasAgent(stealthCombat), "Bare StealthMax > 0 combat unit must not qualify as DLC6 agent.");
            Assert(!FieldOperationRules.HasAgent(null!), "Null army must return false.");

            Assert(FieldOperationRules.HasAgent(new ArmyCompleteState { ArmyGuid = 2UL, IsLocked = false, IsIntelGatherer = true }), "IsIntelGatherer must qualify.");
            Assert(FieldOperationRules.HasAgent(new ArmyCompleteState { ArmyGuid = 3UL, IsLocked = false, IsDiplomat = true }), "IsDiplomat must qualify.");
            Assert(FieldOperationRules.HasAgent(new ArmyCompleteState { ArmyGuid = 4UL, IsLocked = false, HasDiplomat = true }), "HasDiplomat must qualify.");
            Assert(!FieldOperationRules.HasAgent(new ArmyCompleteState { ArmyGuid = 5UL, IsLocked = true, IsDiplomat = true }), "Locked diplomat must return false.");

            foreach (string tag in new[] { "Agent", "WatchCity", "TrackArmy", "ExploitDistrict", "ManipulateCity", "DisorganizeArmy", "ArmyDecoy", "DisruptDistrict" })
            {
                var tagged = new ArmyCompleteState
                {
                    ArmyGuid = 10UL, IsLocked = false,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 11UL, OwnAbilityTags = new List<string> { tag } } }
                };
                Assert(FieldOperationRules.HasAgent(tagged), $"Tag '{tag}' must qualify as agent.");
            }
        });

        run("MR15-Beta-2: DynamicActionSchemaPersonalizer gates 7 DLC6 agent ops, congress_action, and crisis diplomacy actions on ExpansionActive == true", () =>
        {
            string[] dlc6AgentOps = { "watch_city", "manipulate_city", "disrupt_district", "exploit_district", "decoy", "track_army", "disorganize_army" };

            static EmpireCompleteHumanView BuildDlcView(bool? expansionActive, bool realAgent = true)
            {
                var v = BuildBaseView(seat: 0, width: 20, height: 10, turn: 50, frame: 200);
                v.Diplomacy.ExpansionActive = expansionActive;
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 6, Column = 6, Row = 0, VisibilityState = "LiveVisible" });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 501UL, OwnerEmpireIndex = 0, TileIndex = 5, IsLocked = false, StealthMax = 20f,
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = 502UL,
                            OwnAbilityTags = realAgent ? new List<string> { "Agent" } : new List<string> { "Stealth" }
                        }
                    }
                });
                v.Military.VisibleForeignArmies.Add(new ArmyCompleteState { ArmyGuid = 777UL, OwnerEmpireIndex = 1, TileIndex = 6 });
                v.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
                {
                    ArmyEmpireIndex = 0, ArmyGuid = 501UL, TileIndex = 5, IsFinished = false, InfiltrationType = "WatchCity"
                });
                v.Diplomacy.InternationalCongress = new InternationalVoteStateDto
                {
                    SnapshotKnown = true, ViewerEmpireIndex = 0, IsCivicVoteUnlocked = true,
                    NextSessionLeaderEmpireIndex = 0, NextSessionTurnBegin = 5,
                    Options = new List<CongressOptionDto>
                    {
                        new() { ViewerEmpireIndex = 0, Action = "start_civic_vote", Definition = "Civics_Era2_Example", Flags = "None" }
                    }
                };
                return v;
            }

            foreach (bool? inactive in new bool?[] { false, null })
            {
                var view = BuildDlcView(inactive, realAgent: true);
                var agentParams = CloneParams("agent_action");
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", agentParams, view);
                var agentExamples = ReadStringArray(agentParams["properties"]!.AsObject(), "op", "examples");
                foreach (string op in dlc6AgentOps)
                    Assert(!agentExamples.Contains(op), $"ExpansionActive={inactive} must omit DLC6 op '{op}'.");
                Assert(agentExamples.Contains("steal_trade"), $"ExpansionActive={inactive} keeps steal_trade eligible for real agent.");

                var stealthView = BuildDlcView(inactive, realAgent: false);
                var stealthAgentParams = CloneParams("agent_action");
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", stealthAgentParams, stealthView);
                Assert(ReadStringArray(stealthAgentParams["properties"]!.AsObject(), "op", "examples").Length == 0,
                    $"Bare stealth unit with ExpansionActive={inactive} must advertise zero agent ops.");

                var congParams = CloneParams("congress_action");
                DynamicActionSchemaPersonalizer.Enrich("congress_action", congParams, view);
                Assert(congParams["properties"]!["op"]!["enum"] == null,
                    $"congress_action must short-circuit when ExpansionActive={inactive}.");

                view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 1, OtherIsAlive = true,
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "DeclareFormalWar", IsAvailable = true },
                        new() { Action = "DeclareInternationalCrisis", IsAvailable = true },
                        new() { Action = "ProposeInternationalCrisisCompliance", IsAvailable = true },
                        new() { Action = "DeclareCrisis", IsAvailable = true }
                    }
                });
                var dipParams = CloneParams("diplomacy");
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, view);
                var dipEnum = ReadStringArray(dipParams["properties"]!.AsObject(), "action", "enum");
                Assert(dipEnum.Contains("DeclareFormalWar") &&
                       !dipEnum.Contains("DeclareInternationalCrisis") &&
                       !dipEnum.Contains("ProposeInternationalCrisisCompliance") &&
                       !dipEnum.Contains("DeclareCrisis"),
                    $"diplomacy must omit crisis ops when ExpansionActive={inactive}, got [{string.Join(", ", dipEnum)}].");

                var emptyDipView = BuildDlcView(inactive);
                var emptyDipParams = CloneParams("diplomacy");
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", emptyDipParams, emptyDipView);
                var emptyDipEnum = ReadStringArray(emptyDipParams["properties"]!.AsObject(), "action", "enum");
                Assert(!emptyDipEnum.Contains("DeclareInternationalCrisis") &&
                       !emptyDipEnum.Contains("ProposeInternationalCrisisCompliance") &&
                       emptyDipEnum.Contains("DeclareFormalWar"),
                    $"diplomacy static fallback enum must omit crisis ops when ExpansionActive={inactive}.");
            }

            // ExpansionActive == true preserves full DLC6 agent ops, congress enrichment, and crisis diplomacy actions.
            var activeView = BuildDlcView(true, realAgent: true);
            activeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherIsAlive = true,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "DeclareInternationalCrisis", IsAvailable = true },
                    new() { Action = "ProposeInternationalCrisisCompliance", IsAvailable = true }
                }
            });
            var activeAgent = CloneParams("agent_action");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", activeAgent, activeView);
            var activeOps = ReadStringArray(activeAgent["properties"]!.AsObject(), "op", "examples");
            foreach (string op in dlc6AgentOps)
                Assert(activeOps.Contains(op), $"ExpansionActive=true must keep DLC6 op '{op}'.");

            var activeCong = CloneParams("congress_action");
            DynamicActionSchemaPersonalizer.Enrich("congress_action", activeCong, activeView);
            Assert(ReadStringArray(activeCong["properties"]!.AsObject(), "op", "enum").SequenceEqual(new[] { "start_civic_vote" }),
                "ExpansionActive=true must enrich congress_action.");

            var activeDip = CloneParams("diplomacy");
            DynamicActionSchemaPersonalizer.Enrich("diplomacy", activeDip, activeView);
            var activeDipEnum = ReadStringArray(activeDip["properties"]!.AsObject(), "action", "enum");
            Assert(activeDipEnum.Contains("DeclareInternationalCrisis") && activeDipEnum.Contains("ProposeInternationalCrisisCompliance"),
                "ExpansionActive=true must keep offered crisis diplomacy actions.");

            var staticDipEnum = ReadStringArray(CloneParams("diplomacy")["properties"]!.AsObject(), "action", "enum");
            Assert(staticDipEnum.Contains("DeclareInternationalCrisis") && staticDipEnum.Contains("ProposeInternationalCrisisCompliance"),
                "Static TurnToolCatalog.AllSpecs['diplomacy'] must never be mutated.");
        });

        run("MR15-Beta-3: WatchLateGame computes signed TurnsUntilDetonation and IsCanceled on visible ActiveNuclearStrikes without fallbacks", () =>
        {
            string repo = FindRepoRoot();
            string src = File.ReadAllText(Path.Combine(repo, "src", "HumankindArena.WebDashboard", "Watch", "WatchLateGame.cs"));
            Assert(!src.Contains("?? 0", StringComparison.Ordinal) &&
                   !src.Contains("KnownBallots", StringComparison.Ordinal) &&
                   !src.Contains("DetectionPerMajorEmpireIndex", StringComparison.Ordinal) &&
                   src.Contains("TurnsUntilDetonation", StringComparison.Ordinal) &&
                   src.Contains("IsCanceled", StringComparison.Ordinal),
                "WatchLateGame.cs hygiene/feature check failed.");

            string webDll = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
            if (!File.Exists(webDll))
                webDll = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
            if (!File.Exists(webDll))
                return;

            var asm = Assembly.LoadFrom(webDll);
            var projType = asm.GetType("HumankindArena.WebDashboard.WatchProjection", throwOnError: true)!;
            var readLate = projType.GetMethod("ReadLateGame", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var ctor = projType.GetConstructor(BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(JsonElement), typeof(int) }, null)!;
            var viewsField = projType.GetField("views", BindingFlags.NonPublic | BindingFlags.Instance)!;

            static Array ReadStrikes(ConstructorInfo c, FieldInfo vf, MethodInfo rl, string view0Json, int viewer = 0)
            {
                using var rootDoc = JsonDocument.Parse("""{"Meta":{"NumberOfMajorEmpires":2,"WorldWidth":4,"WorldHeight":4,"Turn":12,"SandboxFrame":50,"GameId":"g"}}""");
                using var v0 = JsonDocument.Parse(view0Json);
                object proj = c.Invoke(new object[] { rootDoc.RootElement, viewer });
                var dict = (Dictionary<int, JsonElement>)vf.GetValue(proj)!;
                dict[0] = v0.RootElement.Clone();
                object? late = rl.Invoke(proj, null);
                Assert(late != null, "Expected non-null WatchLateGame.");
                return (Array)late!.GetType().GetProperty("NuclearStrikes")!.GetValue(late)!;
            }

            string json = """
                {
                  "Meta": {"Turn": 12},
                  "Military": {
                    "ActiveNuclearStrikes": [
                      {"InstigatorEmpireIndex":0,"TargetEmpireIndex":1,"TargetTileIndex":5,"Radius":2,"TurnLaunched":10,"TurnToTrigger":15,"IsCanceled":false},
                      {"InstigatorEmpireIndex":0,"TargetEmpireIndex":1,"TargetTileIndex":6,"Radius":2,"TurnLaunched":8,"TurnToTrigger":10,"IsCanceled":true},
                      {"InstigatorEmpireIndex":0,"TargetEmpireIndex":1,"TargetTileIndex":7,"Radius":2,"TurnLaunched":10,"TurnToTrigger":null,"IsCanceled":false},
                      {"InstigatorEmpireIndex":1,"TargetEmpireIndex":1,"TargetTileIndex":9,"Radius":2,"TurnLaunched":10,"TurnToTrigger":14,"IsCanceled":false}
                    ]
                  }
                }
                """;
            var strikes = ReadStrikes(ctor, viewsField, readLate, json, viewer: 0);
            Assert(strikes.Length == 3, $"Fogged foreign strike must stay hidden; expected 3, got {strikes.Length}.");

            object s0 = strikes.GetValue(0)!, s1 = strikes.GetValue(1)!, s2 = strikes.GetValue(2)!;
            Assert((int?)s0.GetType().GetProperty("TurnsUntilDetonation")!.GetValue(s0) == 3 &&
                   (bool?)s0.GetType().GetProperty("IsCanceled")!.GetValue(s0) == false,
                "Future strike must yield TurnsUntilDetonation=3 and IsCanceled=false.");
            Assert((int?)s1.GetType().GetProperty("TurnsUntilDetonation")!.GetValue(s1) == -2 &&
                   (bool?)s1.GetType().GetProperty("IsCanceled")!.GetValue(s1) == true,
                "Overdue canceled strike must yield signed TurnsUntilDetonation=-2 and IsCanceled=true.");
            Assert((int?)s2.GetType().GetProperty("TurnsUntilDetonation")!.GetValue(s2) == null,
                "Null TurnToTrigger must yield null TurnsUntilDetonation.");

            var badTurn = ReadStrikes(ctor, viewsField, readLate,
                """{"Meta":{"Turn":null},"Military":{"ActiveNuclearStrikes":[{"InstigatorEmpireIndex":0,"TargetEmpireIndex":1,"TargetTileIndex":5,"TurnToTrigger":15,"IsCanceled":false}]}}""",
                viewer: 0);
            object sb0 = badTurn.GetValue(0)!;
            Assert((int?)sb0.GetType().GetProperty("TurnsUntilDetonation")!.GetValue(sb0) == null,
                "Explicit null Meta.Turn must fail closed to null TurnsUntilDetonation.");
        });

        run("MR15-Beta-4: MilitaryNativeBreakdownPanel unifies battle:<battleGuid> and separates Airfield BuildableSites from MissileSilo zero-site checks", () =>
        {
            var view = BuildBaseView(seat: 0, width: 30, height: 20, turn: 200, frame: 900);
            string previews = EnginePanelInspector.InspectPanel(view, "military", "previews");
            Assert(previews.Contains("battle:<battleGuid>:roster|retreat|instant[:assault|:sortie]", StringComparison.Ordinal) &&
                   previews.Contains("battle:<battleGuid>:join:<armyId>:<tile|x,y>", StringComparison.Ordinal) &&
                   !previews.Contains("battle:<battleId>", StringComparison.Ordinal),
                $"MilitaryNativeBreakdownPanel must unify battle:<battleGuid>:\n{previews}");

            view.Military.AirportTileIndices.Add(4 * 30 + 5);
            for (int c = 0; c < 4; c++)
            {
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(1000 + c), Name = $"C{c}", Status = "City", MainTerritoryIndex = c + 1,
                    Districts = c == 0 ? new List<DistrictCompleteState> { new() { DistrictGuid = 501UL, DefinitionName = "Extension_Base_Airfield", TileIndex = 4 * 30 + 5, Status = "Normal" } } : new List<DistrictCompleteState>(),
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false }
                    }
                });
            }
            string hoisted = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(hoisted.Contains("Airfield BuildableSites", StringComparison.Ordinal) &&
                   hoisted.Contains("MissileSilo", StringComparison.Ordinal) &&
                   hoisted.Contains("separate per-city check", StringComparison.Ordinal),
                $"Hoisted air panel must separate Airfield BuildableSites from MissileSilo zero-site check:\n{hoisted}");

            view.Settlements.RemoveRange(2, 2);
            string inline = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(inline.Contains("Airfield BuildableSites", StringComparison.Ordinal) &&
                   inline.Contains("MissileSilo", StringComparison.Ordinal) &&
                   inline.Contains("separate per-city checks", StringComparison.Ordinal),
                $"Inline air panel must separate Airfield BuildableSites from MissileSilo zero-site checks:\n{inline}");
        });

        run("MR15-Beta-5: CurrentRulesPanel <=890L canonical topic 03 hint, own-only NoAirDefenseInTerritory clarity, and offline bombard PreviewUnavailable hint", () =>
        {
            string repo = FindRepoRoot();
            string rulesPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            int rulesLines = File.ReadAllLines(rulesPath).Length;
            Assert(rulesLines <= 890, $"CurrentRulesPanel.Sections.cs must stay <= 890L, got {rulesLines}L.");

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 150, frame: 600);
            string rulesOffline = CurrentRulesPanel.Format(view, null, null, "combat_siege_air");
            Assert(rulesOffline.Contains("read_manual(topic=\"03_military_movement_and_combat_commander\")", StringComparison.Ordinal) &&
                   new ManualRepository(Path.Combine(repo, "manuals")).ReadChapter("03_military_movement_and_combat_commander") != null,
                $"combat_siege_air must point to canonical topic 03 manual:\n{rulesOffline}");

            // Own attached territory AA zero vs foreign opaque error
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 3, Claimed = true, OwnerEmpireIndex = 0, SettlementGuid = 101UL, SettlementStatus = "City",
                SettlementCenterTileIndex = 21, AdminCenterTileIndex = 21, TotalTileCount = 1
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 4, Claimed = true, OwnerEmpireIndex = 0, SettlementGuid = 101UL, SettlementStatus = "City",
                SettlementCenterTileIndex = 21, AdminCenterTileIndex = 24, TotalTileCount = 1
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TerritoryIndex = 3, TileIndex = 21, Column = 1, Row = 1, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TerritoryIndex = 4, TileIndex = 24, Column = 4, Row = 1, VisibilityState = "LiveVisible", DistrictName = "Center" });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 101UL, TileIndex = 21, Status = "City", MainTerritoryIndex = 3, AttachedTerritoryIndices = new List<int> { 4 },
                Districts = new List<DistrictCompleteState> { new() { DistrictGuid = 201UL, TileIndex = 24, Column = 4, Row = 1, DefinitionName = "Center", IsAdministrative = true } }
            });

            var ownReq = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.AntiAirKind, Viewer = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 150, TerritoryIndex = 4 };
            var ownErrResp = new NativeCombatQueryResponse { Selection = ownReq, Succeeded = false, RequestStatus = "Unavailable", Error = "NoAirDefenseInTerritory: no air defense strength reported for this territory." };
            string ownFormatted = NativeCombatPreviewPanels.Format(view, ownErrResp);
            Assert(ownFormatted.Contains("NoAirDefenseInTerritory", StringComparison.Ordinal) &&
                   ownFormatted.Contains("<= 0 air defense strength", StringComparison.Ordinal) &&
                   ownFormatted.Contains("foreign territory air-defense errors remain uniformly opaque", StringComparison.Ordinal),
                $"Own NoAirDefenseInTerritory must clarify <= 0 own AA:\n{ownFormatted}");

            var ownOutcome = LiveCombatPreviewPanel.ReadAsync(view, 0, 150, "military", "anti_air:4", null,
                (_, _, _) => Task.FromResult<NativeCombatQueryResponse?>(ownErrResp), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!ownOutcome.Succeeded && ownOutcome.ErrorCode == "CombatPreviewUnavailable" &&
                   ownOutcome.Feedback.Contains("NoAirDefenseInTerritory", StringComparison.Ordinal) &&
                   ownOutcome.Feedback.Contains("<= 0 air defense strength", StringComparison.Ordinal),
                $"LiveCombatPreviewPanel must surface own NoAirDefenseInTerritory hint:\n{ownOutcome.Feedback}");

            var foreignReq = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.AntiAirKind, Viewer = 0, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 150, EmpireIndex = 1, TerritoryIndex = 4 };
            var foreignErrResp = new NativeCombatQueryResponse { Selection = foreignReq, Succeeded = false, RequestStatus = "Unavailable", Error = "NoAirDefenseInTerritory: leaked" };
            Assert(NativeCombatPreviewPanels.FormatAntiAirUnavailableHint(view, foreignErrResp) == null &&
                   !NativeCombatPreviewPanels.Format(view, foreignErrResp).Contains("NoAirDefenseInTerritory", StringComparison.Ordinal),
                "Foreign territory anti_air failure must never disclose NoAirDefenseInTerritory.");

            var ownZeroOk = new NativeCombatQueryResponse
            {
                Selection = ownReq, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 601,
                AntiAir = new AntiAirStrengthPreviewDto { EmpireIndex = 0, TerritoryIndex = 4, TotalAntiAirStrengthExact = 0m, Lines = new List<CombatBreakdownLineDto>() }
            };
            Assert(NativeCombatPreviewPanels.Format(view, ownZeroOk).Contains("<= 0` air defense strength", StringComparison.Ordinal),
                "Succeeded own AA=0 panel must clarify <= 0 strength.");

            // Offline bombard: PreviewUnavailable distinguishes live Bridge requirement from offline sidecars
            var offlineBombard = LiveStrikePanel.ReadAsync(view, 0, 150, "bombard:air_strike:1:2:4:1", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!offlineBombard.Succeeded &&
                   offlineBombard.ErrorCode == "PreviewUnavailable" &&
                   offlineBombard.Feedback.Contains("Live connected Bridge session", StringComparison.Ordinal) &&
                   offlineBombard.Feedback.Contains(EnginePanelInspector.LiveRulesSidecarFileName, StringComparison.Ordinal) &&
                   offlineBombard.Feedback.Contains(EnginePanelInspector.TechTreeSidecarFileName, StringComparison.Ordinal) &&
                   offlineBombard.Feedback.Contains("no offline preview data is fabricated", StringComparison.Ordinal),
                $"Offline bombard PreviewUnavailable must distinguish live Bridge from sidecars:\n{offlineBombard.Feedback}");
        });
    }

    private static JsonObject CloneParams(string toolName)
    {
        var node = JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;
        return node["function"]!["parameters"]!.AsObject();
    }

    private static string[] ReadStringArray(JsonObject props, string propName, string keyword)
    {
        var prop = props[propName]?.AsObject();
        if (prop == null || !prop.TryGetPropertyValue(keyword, out var node) || node is not JsonArray arr)
            return Array.Empty<string>();
        return arr.Select(x => x?.GetValue<string>() ?? string.Empty).ToArray();
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr15-beta-test", LoadId = "mr15-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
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
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln above AppContext.BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR15-Beta assertion failed: " + message);
    }
}
