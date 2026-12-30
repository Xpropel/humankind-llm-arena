using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// R50: IL proof, parser/routing parity, fail-closed seat/ownership/FoW isolation,
/// and view_panel discoverability tests for RequestPropertyBreakdownEvaluation.
/// </summary>
public static class R50PropertyBreakdownProofTests
{
    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate repository root for R50 tests.");
    }

    private static EmpireCompleteHumanView BuildViewerView(
        int seat = 0,
        ulong empireGuid = 9001UL,
        ulong ownCityGuid = 1001UL,
        int turn = 5,
        int frame = 120,
        string bridgeVersion = "0.6.20") => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion,
            GameId = "game-r50",
            LoadId = "load-r50",
            Turn = turn,
            SandboxFrame = frame,
            EmpireIndex = seat,
            EmpireGuid = empireGuid,
            EmpireName = "TestEmpire",
            NumberOfMajorEmpires = 4,
            WorldWidth = 10,
            WorldHeight = 10,
            IsAlive = true
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyNetExact = 25.5m,
            ResearchNetExact = 14m,
            InfluenceNetExact = 9m,
            FaithTotalExact = 4m,
            CityCap = 3,
            CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = seat,
                Turn = turn,
                SandboxFrame = frame,
                CityCount = 1,
                SettlementCount = 1
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = ownCityGuid,
                Name = "CapitalCity",
                Status = "City",
                IsCapital = true,
                Column = 2,
                Row = 3,
                TileIndex = 32,
                MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1 },
                Fortification = 20f,
                StabilityTarget = 75f,
                Yields = new FimsDto { Food = 10f, Industry = 15f, Money = 8f, Science = 6f },
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    Growth = new CityGrowthDto { Net = 4m },
                    ExactYields = new CityYieldsExactDto
                    {
                        FoodProduced = 12m,
                        Industry = 15m,
                        Money = 8m,
                        Science = 6m
                    }
                },
                Workplaces = new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", GainPerPopulation = 6f }
                }
            }
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, OwnerEmpireIndex = seat, SettlementGuid = ownCityGuid }
            }
        }
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        run("R50-1: BreakdownOptions enum values and native Bridge call sites match IL contract without speculative flags", () =>
        {
            var opts = EmpireNativeBreakdownPanels.VerifiedBreakdownOptions;
            Assert(opts.Count == 6, $"Expected 6 BreakdownOptions flags, got {opts.Count}.");
            Assert(opts["None"] == 0, "None must be 0.");
            Assert(opts["IgnoreGainSignBeforeMerging"] == 1, "IgnoreGainSignBeforeMerging must be 1.");
            Assert(opts["IgnoreCategoryForSorting"] == 2, "IgnoreCategoryForSorting must be 2.");
            Assert(opts["TranslateValueAsPercent"] == 4, "TranslateValueAsPercent must be 4.");
            Assert(opts["TranslateValueWithDecimals"] == 8, "TranslateValueWithDecimals must be 8.");
            Assert(opts["HideCategories"] == 16, "HideCategories must be 16.");

            string root = FindRepoRoot();
            string extSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "EmpireAndSocietyPreviews.Extended.cs"));
            string tipSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxTooltipEvaluators.cs"));

            Assert(extSrc.Contains("Options = catalog.Empire ? BreakdownOptions.TranslateValueWithDecimals : BreakdownOptions.None", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs must keep TranslateValueWithDecimals for Empire and None for Settlement pending UI caller IL proof.");
            Assert(extSrc.Contains("return FailEmpirePreview(q, \"OutOfScope\");", StringComparison.Ordinal) &&
                   extSrc.Contains("RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus", StringComparison.Ordinal),
                "InspectPropertyBreakdown must fail closed with OutOfScope and UnknownPropertyNameStatus.");
            Assert(tipSrc.Contains("Options = Amplitude.Mercury.Simulation.BreakdownOptions.None", StringComparison.Ordinal),
                "SandboxTooltipEvaluators.ReadCityBreakdowns must keep BreakdownOptions.None for Settlement PublicOrderTarget pending UI caller IL proof.");
        });

        run("R50-2: property_breakdown selector parser accepts valid entity/property pairs and rejects malformed or wrong-tab selectors", () =>
        {
            Assert(EmpireNativeBreakdownPanels.TryParsePropertyBreakdownSelector("property_breakdown:9001:MoneyNet", out ulong g1, out string p1, out string? s1) &&
                   g1 == 9001UL && p1 == "MoneyNet" && s1 == null,
                "Expected valid empire property_breakdown selector to parse.");
            Assert(EmpireNativeBreakdownPanels.TryParsePropertyBreakdownSelector("PROPERTY_BREAKDOWN:1001:GrowthNet:FoodProduced", out ulong g2, out string p2, out string? s2) &&
                   g2 == 1001UL && p2 == "GrowthNet" && s2 == "FoodProduced",
                "Expected valid city sub-property selector to parse case-insensitively on prefix.");

            string[] invalid =
            {
                "",
                "property_breakdown:",
                "property_breakdown:0:MoneyNet",
                "property_breakdown:abc:MoneyNet",
                "property_breakdown:9001:",
                "property_breakdown:9001:Money Net",
                "property_breakdown:9001:MoneyNet:Extra:TooMany",
                "property_breakdown:9001:Money-Net",
                "property_breakdown:9001:MoneyNet:",
                "prop:MoneyNet"
            };
            foreach (string bad in invalid)
            {
                Assert(!EmpireNativeBreakdownPanels.TryParsePropertyBreakdownSelector(bad, out _, out _, out _),
                    $"Expected malformed selector '{bad}' to be rejected.");
            }

            Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("empire", "property_breakdown:9001:MoneyNet") != null,
                "empire tab must accept property_breakdown selector.");
            Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("economy", "property_breakdown:9001:InfluenceNet") != null,
                "economy tab must accept property_breakdown selector.");
            Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("resources", "property_breakdown:9001:ResearchNet") != null,
                "resources tab must accept property_breakdown selector.");
            Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("cities", "property_breakdown:1001:PublicOrderTarget") != null,
                "cities tab must accept property_breakdown selector.");
            Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("settlements", "property_breakdown:1001:Fortification") != null,
                "settlements tab must accept property_breakdown selector.");

            foreach (string disallowedTab in new[] { "military", "diplomacy", "trade", "events", "religion", "rules" })
            {
                Assert(EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest(disallowedTab, "property_breakdown:9001:MoneyNet") == null,
                    $"Disallowed tab '{disallowedTab}' must reject property_breakdown selector.");
            }
        });

        run("R50-3: LiveEmpirePreviewPanel routes property_breakdown and reserves malformed city property_breakdown requests", () =>
        {
            Assert(LiveEmpirePreviewPanel.TryParseSelector("economy", "property_breakdown:9001:MoneyNet", out var empReq) &&
                   empReq != null && empReq.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
                   empReq.EntityGuid == 9001UL && empReq.PropertyName == "MoneyNet" && empReq.SubPropertyName == null,
                "LiveEmpirePreviewPanel must parse economy property_breakdown selector.");
            Assert(LiveEmpirePreviewPanel.TryParseSelector("cities", "property_breakdown:1001:GrowthNet:FoodProduced", out var cityReq) &&
                   cityReq != null && cityReq.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
                   cityReq.EntityGuid == 1001UL && cityReq.PropertyName == "GrowthNet" && cityReq.SubPropertyName == "FoodProduced",
                "LiveEmpirePreviewPanel must parse cities property_breakdown sub-property selector.");
            Assert(LiveEmpirePreviewPanel.IsCityRequest("cities", "property_breakdown:bad"),
                "Malformed property_breakdown selector on cities must be reserved so it never dumps the whole cities panel.");
            Assert(EmpireNativeBreakdownPanels.IsReservedPropertyBreakdownSelector("property_breakdown:bad"),
                "IsReservedPropertyBreakdownSelector must match malformed property_breakdown prefixes.");
        });

        run("R50-4: Strict seat, ownership, catalog, and SafeResponse guards fail closed on property_breakdown", () =>
        {
            var view = BuildViewerView();
            bool Can(NativeEmpireQueryRequest q) => EmpirePreviewChecks.CanQuery(view, q);

            var ownEmp = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 9001UL, PropertyName = "MoneyNet"
            };
            var ownCity = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 1001UL, PropertyName = "PublicOrderTarget"
            };
            var ownCityPair = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 1001UL,
                PropertyName = "GrowthNet", SubPropertyName = "FoodProduced"
            };
            Assert(Can(ownEmp), "Own empire property must pass CanQuery.");
            Assert(Can(ownCity), "Own settlement property must pass CanQuery.");
            Assert(Can(ownCityPair), "Own settlement observed sub-property pair must pass CanQuery.");

            var foreignEmp = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 9999UL, PropertyName = "MoneyNet"
            };
            var foreignCity = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 2002UL, PropertyName = "MoneyNet"
            };
            var wrongSeat = new NativeEmpireQueryRequest
            {
                Viewer = 1, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 9001UL, PropertyName = "MoneyNet"
            };
            var bogusPair = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 1001UL,
                PropertyName = "PublicOrderTarget", SubPropertyName = "FoodProduced"
            };
            var districtEntity = new NativeEmpireQueryRequest
            {
                Viewer = 0, GameId = "game-r50", LoadId = "load-r50", Turn = 5,
                Kind = EmpirePreviewChecks.PropertyBreakdownKind, EntityGuid = 5555UL, PropertyName = "FoodNet"
            };
            Assert(!Can(foreignEmp), "Foreign empire GUID must fail CanQuery.");
            Assert(!Can(foreignCity), "Foreign city GUID must fail CanQuery.");
            Assert(!Can(wrongSeat), "Wrong viewer seat must fail CanQuery.");
            Assert(!Can(bogusPair), "Unobserved sub-property pair must fail CanQuery.");
            Assert(!Can(districtEntity), "District/unknown GUID must fail PlayerPropertyCatalog CanQuery.");

            var leakedSuccess = new NativeEmpireQueryResponse
            {
                Selection = ownEmp,
                SandboxFrame = 120,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 9001UL,
                    PropertyName = "MoneyNet",
                    IsEditableStockProperty = false,
                    Lines = new List<NativeBreakdownLineDto>()
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, ownEmp, leakedSuccess),
                "SafeResponse must reject IsEditableStockProperty on Bridge >= 0.6.19.");

            var unknownSuccess = new NativeEmpireQueryResponse
            {
                Selection = ownEmp,
                SandboxFrame = 120,
                Succeeded = true,
                RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 9001UL,
                    PropertyName = "SecretHiddenProperty",
                    Lines = new List<NativeBreakdownLineDto>()
                }
            };
            Assert(!EmpirePreviewChecks.SafeResponse(view, view, ownEmp, unknownSuccess),
                "SafeResponse must reject unobserved property names even when Succeeded=true.");
        });

        run("R50-5: LiveEmpirePreviewPanel.ReadAsync handles own property_breakdown, foreign rejection, and malformed rejection", () =>
        {
            var view = BuildViewerView();
            int queryCalls = 0;

            Task<NativeEmpireQueryResponse?> StubQuery(NativeEmpireQueryRequest req, EmpireCompleteHumanView v, CancellationToken ct)
            {
                queryCalls++;
                if (req.PropertyName == "FakeProp")
                {
                    var cat = PlayerPropertyCatalog.Read(v, req.EntityGuid ?? 0UL);
                    return Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                    {
                        Selection = req,
                        SandboxFrame = v.Meta.SandboxFrame,
                        Succeeded = false,
                        RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus,
                        PropertyBreakdown = new PropertyBreakdownPreviewDto
                        {
                            EntityGuid = req.EntityGuid ?? 0UL,
                            PropertyName = req.PropertyName,
                            AvailablePropertyNames = cat.Options()
                        }
                    });
                }
                return Task.FromResult<NativeEmpireQueryResponse?>(new NativeEmpireQueryResponse
                {
                    Selection = req,
                    SandboxFrame = v.Meta.SandboxFrame,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    PropertyBreakdown = new PropertyBreakdownPreviewDto
                    {
                        EntityGuid = req.EntityGuid ?? 0UL,
                        PropertyName = req.PropertyName,
                        SubPropertyName = req.SubPropertyName,
                        CurrentValueExact = 25.5m,
                        Lines = new List<NativeBreakdownLineDto>
                        {
                            new() { Line = "Cities", GainExact = 25.5m, BaseValue = "None" }
                        }
                    }
                });
            }

            var empOk = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "economy", "property_breakdown:9001:MoneyNet", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(empOk.Succeeded && empOk.Feedback.Contains("MoneyNet", StringComparison.Ordinal) && empOk.Feedback.Contains("25.5", StringComparison.Ordinal),
                $"Expected own empire property_breakdown success:\n{empOk.Feedback}");

            var cityOk = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "cities", "property_breakdown:1001:PublicOrderTarget", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(cityOk.Succeeded && cityOk.Feedback.Contains("PublicOrderTarget", StringComparison.Ordinal),
                $"Expected own city property_breakdown success:\n{cityOk.Feedback}");

            var pairOk = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "cities", "property_breakdown:1001:GrowthNet:FoodProduced", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(pairOk.Succeeded && pairOk.Feedback.Contains("FoodProduced", StringComparison.Ordinal),
                $"Expected own city sub-property breakdown success:\n{pairOk.Feedback}");

            int callsBeforeForeign = queryCalls;
            var foreign = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "cities", "property_breakdown:2002:MoneyNet", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!foreign.Succeeded && foreign.ErrorCode == "EmpirePreviewOutOfScope" && queryCalls == callsBeforeForeign,
                $"Foreign city property_breakdown must fail closed without invoking bridge:\n{foreign.Feedback}");

            var badSyntax = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "cities", "property_breakdown:notanid", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!badSyntax.Succeeded && badSyntax.ErrorCode == "InvalidEmpirePreviewSelector" && queryCalls == callsBeforeForeign,
                $"Malformed city property_breakdown must fail closed without invoking bridge:\n{badSyntax.Feedback}");

            var unknown = LiveEmpirePreviewPanel.ReadAsync(view, 0, 5, "economy", "property_breakdown:9001:FakeProp", null, StubQuery, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!unknown.Succeeded && unknown.ErrorCode == EmpirePreviewChecks.UnknownPropertyNameStatus &&
                   unknown.Feedback.Contains("prop:MoneyNet", StringComparison.Ordinal),
                $"Unknown property must fail closed with catalog options:\n{unknown.Feedback}");
        });

        run("R50-6: view_panel headers expose property_breakdown:<ownGuid>:<Prop> for own Empire and Settlements without leaking foreign IDs", () =>
        {
            var view = BuildViewerView();
            string empirePanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            string economyPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string citiesIndex = EnginePanelInspector.SettlementIndex(view);
            string singleCity = EnginePanelInspector.InspectPanel(view, "cities", "1001");

            Assert(empirePanel.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal),
                $"empire panel must expose property_breakdown:9001:<Prop>:\n{empirePanel}");
            Assert(economyPanel.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal),
                $"economy panel must expose property_breakdown:9001:<Prop>:\n{economyPanel}");
            Assert(citiesIndex.Contains("property_breakdown:<cityId>:<Prop>", StringComparison.Ordinal) &&
                   citiesIndex.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal),
                $"cities index must expose property_breakdown pointers:\n{citiesIndex}");
            Assert(singleCity.Contains("property_breakdown:1001:<Prop>", StringComparison.Ordinal) &&
                   singleCity.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal),
                $"single city panel must expose own city and empire property_breakdown pointers:\n{singleCity}");
        });
    }
}
