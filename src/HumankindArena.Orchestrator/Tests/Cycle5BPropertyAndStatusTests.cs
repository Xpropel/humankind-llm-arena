using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle5BPropertyAndStatusTests(Action<string, Action> Run)
    {
        Run("Cycle5B-1: PropertyBreakdownPreviewDto.AvailablePropertyNames defaults strictly to null", () =>
        {
            var fresh = new PropertyBreakdownPreviewDto();
            Assert(fresh.AvailablePropertyNames == null,
                "PropertyBreakdownPreviewDto.AvailablePropertyNames must default strictly to null.");
            Assert(fresh.EntityGuid == 0UL && fresh.PropertyName == null && fresh.SubPropertyName == null &&
                   fresh.Lines != null && fresh.Lines.Count == 0,
                "PropertyBreakdownPreviewDto zero-defaults must remain clean.");
        });

        Run("Cycle5B-2: EmpirePreviewChecks.SafeResponse accepts valid UnknownPropertyName and rejects foreign, stale, malformed, or cross-payload responses", () =>
        {
            const int seat = 1, turn = 356, frame = 900;
            const ulong ownEmpire = 77UL, ownCity = 101UL, foreignCity = 999UL;
            const string gameId = "g-5b", loadId = "l-5b";

            EmpireCompleteHumanView MakeView(int f) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, EmpireGuid = ownEmpire, NumberOfMajorEmpires = 4,
                    GameId = gameId, LoadId = loadId, Turn = turn, SandboxFrame = f, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = ownCity, Name = "Memphis", Status = "City", MainTerritoryIndex = 3 }
                }
            };

            var before = MakeView(frame);
            var after = MakeView(frame + 1);
            var req = new NativeEmpireQueryRequest
            {
                Viewer = seat, GameId = gameId, LoadId = loadId, Turn = turn,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                EntityGuid = ownCity, PropertyName = "Stability"
            };

            NativeEmpireQueryResponse ValidUnknown() => new()
            {
                Selection = req,
                SandboxFrame = frame + 1,
                Succeeded = false,
                RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = ownCity,
                    PropertyName = "Stability",
                    AvailablePropertyNames = new List<string> { "PublicOrderCurrent", "PublicOrderTarget", "Population" }
                }
            };

            Assert(EmpirePreviewChecks.SafeResponse(before, after, req, ValidUnknown()),
                "Valid UnknownPropertyName response with viewer-owned entity and AvailablePropertyNames must pass SafeResponse.");

            // Wrong / foreign EntityGuid rejected
            var badGuid = ValidUnknown();
            badGuid.PropertyBreakdown.EntityGuid = foreignCity;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, badGuid),
                "UnknownPropertyName with foreign EntityGuid must fail SafeResponse.");

            // Cross-seat viewer view rejected
            var otherSeatView = MakeView(frame + 1);
            otherSeatView.Meta.EmpireIndex = 2;
            Assert(!EmpirePreviewChecks.SafeResponse(before, otherSeatView, req, ValidUnknown()),
                "Cross-seat view must fail SafeResponse.");

            // Regressed SandboxFrame rejected
            var staleFrame = ValidUnknown();
            staleFrame.SandboxFrame = frame;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, staleFrame),
                "UnknownPropertyName with SandboxFrame < after.SandboxFrame must fail SafeResponse.");

            // Multi-payload leak rejected
            var multiPayload = ValidUnknown();
            multiPayload.NationalProjectCost = new NationalProjectCostPreviewDto { DefinitionName = "Leak" };
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, multiPayload),
                "UnknownPropertyName carrying an extra payload must fail SafeResponse.");

            // Null or blank/duplicate AvailablePropertyNames or non-empty Lines rejected
            var nullAvail = ValidUnknown();
            nullAvail.PropertyBreakdown.AvailablePropertyNames = null;
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, nullAvail),
                "UnknownPropertyName with null AvailablePropertyNames must fail SafeResponse.");

            var blankAvail = ValidUnknown();
            blankAvail.PropertyBreakdown.AvailablePropertyNames.Add("   ");
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, blankAvail),
                "UnknownPropertyName with blank entry in AvailablePropertyNames must fail SafeResponse.");

            var dupAvail = ValidUnknown();
            dupAvail.PropertyBreakdown.AvailablePropertyNames.Add("publicordertarget");
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, dupAvail),
                "UnknownPropertyName with duplicate property names must fail SafeResponse.");

            var withLines = ValidUnknown();
            withLines.PropertyBreakdown.Lines.Add(new NativeBreakdownLineDto { Line = "Bogus", GainExact = 1m });
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, withLines),
                "UnknownPropertyName carrying non-empty Lines must fail SafeResponse.");

            // Other failed statuses must still fail SafeResponse
            var genericFail = ValidUnknown();
            genericFail.RequestStatus = "Stale";
            Assert(!EmpirePreviewChecks.SafeResponse(before, after, req, genericFail),
                "Non-UnknownPropertyName failed response must still fail SafeResponse.");
        });

        Run("Cycle5B-3: LiveEmpirePreviewPanel and NativeEmpirePreviewPanels render UnknownPropertyName diagnostics cleanly and block tampered payloads", () =>
        {
            const int seat = 1, turn = 356, frame = 900;
            const ulong ownEmpire = 77UL, ownCity = 101UL, foreignCity = 999UL;
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, EmpireGuid = ownEmpire, NumberOfMajorEmpires = 4,
                    GameId = "g-5b", LoadId = "l-5b", Turn = turn, SandboxFrame = frame, IsAlive = true
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new() { SettlementGuid = ownCity, Name = "Memphis", Status = "City", MainTerritoryIndex = 3 }
                }
            };

            var unknownOutcome = LiveEmpirePreviewPanel.ReadAsync(
                view, seat, turn, "cities", "101:prop:Stability", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    SandboxFrame = frame,
                    Succeeded = false,
                    RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = ownCity,
                        PropertyName = "Stability",
                        AvailablePropertyNames = new List<string>
                        {
                            "PublicOrderCurrent", "PublicOrderTarget", "Population", "FoodProduced"
                        }
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(!unknownOutcome.Succeeded &&
                   unknownOutcome.ErrorCode == EmpirePreviewChecks.UnknownPropertyNameStatus &&
                   unknownOutcome.Feedback.Contains("ERROR [UnknownPropertyName]:", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("`Stability`", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("Memphis (`cityId=101`)", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("`PublicOrderTarget`", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("`PublicOrderCurrent`", StringComparison.Ordinal) &&
                   unknownOutcome.Feedback.Contains("`Population`", StringComparison.Ordinal),
                $"UnknownPropertyName diagnostic mismatch:\n{unknownOutcome.Feedback}");

            // Tampered foreign EntityGuid must be rejected without leaking property names.
            var tamperedOutcome = LiveEmpirePreviewPanel.ReadAsync(
                view, seat, turn, "cities", "101:prop:Stability", null,
                (q, _, _) => Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = q,
                    SandboxFrame = frame,
                    Succeeded = false,
                    RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = foreignCity,
                        PropertyName = "Stability",
                        AvailablePropertyNames = new List<string> { "SecretForeignProperty" }
                    }
                }),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(!tamperedOutcome.Succeeded &&
                   tamperedOutcome.ErrorCode == "EmpirePreviewUnavailable" &&
                   !tamperedOutcome.Feedback.Contains("SecretForeignProperty", StringComparison.Ordinal),
                $"Tampered UnknownPropertyName must be blocked cleanly:\n{tamperedOutcome.Feedback}");
        });

        Run("Cycle5B-4: Source contracts for dynamic live property schema check, UIMapper status title resolution, and trimmed DistrictCombatDetails filter", () =>
        {
            string extPreviews = V065Code("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs");
            string lateWar = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");

            Assert(extPreviews.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   extPreviews.Contains("entity.GetPropertyIndex(resolvedPropName)", StringComparison.Ordinal) &&
                   extPreviews.Contains("catalog.Contains(resolvedPropName, subPropName)", StringComparison.Ordinal) &&
                   !extPreviews.Contains("entity.GetPropertyIndex(propName)", StringComparison.Ordinal) &&
                   !extPreviews.Contains("CollectLiveEntityPropertyNames", StringComparison.Ordinal) &&
                   extPreviews.Contains("EmpirePreviewChecks.UnknownPropertyNameStatus", StringComparison.Ordinal) &&
                   extPreviews.Contains("AvailablePropertyNames", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs must validate live entity property existence and return dynamic AvailablePropertyNames.");

            Assert(lateWar.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   lateWar.Contains("Databases.GetDatabase<StatusDefinition>(false)", StringComparison.Ordinal) &&
                   lateWar.Contains("Databases.GetDatabase<UIMapper>(false)", StringComparison.Ordinal) &&
                   lateWar.Contains("statusDef.Category.ElementName", StringComparison.Ordinal) &&
                   lateWar.Contains("mapper.Title", StringComparison.Ordinal) &&
                   lateWar.Contains("TryResolveStatusUiTitle", StringComparison.Ordinal) &&
                   !lateWar.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !lateWar.Contains("EffectMapper", StringComparison.Ordinal) &&
                   !lateWar.Contains("DefinitionInspector", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must resolve status titles via StatusDefinition.Category -> UIMapper.Title without forbidden UI/LocalEmpire refs.");

            Assert(!lateWar.Contains("bombardMultExact.Value != 1m", StringComparison.Ordinal) &&
                   lateWar.Contains("BombardmentDamageMultiplierExact = bombardMultExact", StringComparison.Ordinal) &&
                   lateWar.Contains("fortBonusExact.Value > 0m", StringComparison.Ordinal) &&
                   lateWar.Contains("fortHealthExact.Value < 1m", StringComparison.Ordinal) &&
                   lateWar.Contains("antiAirExact.Value > 0m", StringComparison.Ordinal) &&
                   lateWar.Contains("di.TrainStation", StringComparison.Ordinal) &&
                   lateWar.Contains("di.AllowShipping", StringComparison.Ordinal) &&
                   lateWar.Contains("isHolySite == true", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must drop uniform BombardmentDamageMultiplier noise from DistrictCombatDetails filter while keeping the field on included districts.");

            (string Path, int Cap)[] caps =
            {
                ("src/HumankindArena.Contracts/NativeEmpirePreviewModels.Extended.cs", 900),
                ("src/PlayerScope/BridgeGuard/EmpirePreviewChecks.Extended.cs", 900),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.Extended.cs", 900),
                ("src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.cs", 900),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindArena.Orchestrator/Tests/Cycle5BPropertyAndStatusTests.cs", 250)
            };
            foreach (var (rel, cap) in caps)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
