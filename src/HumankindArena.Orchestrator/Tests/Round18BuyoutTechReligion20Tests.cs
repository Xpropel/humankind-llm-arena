using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

internal static class Round18BuyoutTechReligion20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            if (Directory.Exists(Path.Combine(dir, "src", "HumankindLLMBridge")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName ?? string.Empty;
        }
        return Directory.GetCurrentDirectory();
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new System.Text.StringBuilder(source.Length);
        bool inLine = false, inBlock = false, inString = false, inChar = false, escape = false;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (escape) { escape = false; continue; }
                if (c == '\\') escape = true;
                else if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (escape) { escape = false; continue; }
                if (c == '\\') escape = true;
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '"') inString = true;
            else if (c == '\'') inChar = true;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static CatalogBuyoutInputs FullCityInputs() => new()
    {
        SettlementStatus = "City",
        Captured = false,
        BuyConstructionWithInfluence = true,
        BuyoutWithMoney = true,
        BuyoutWithInfluence = true,
        BuyoutWithPopulation = true,
        MoneyActionEnabledByScenario = true,
        MoneyActionRequiresUnlock = false,
        InfluenceActionEnabledByScenario = true,
        InfluenceActionRequiresUnlock = false,
        PopulationActionEnabledByScenario = true,
        PopulationActionRequiresUnlock = false,
        DefinitionAllowsBuyout = true,
        DefinitionAllowsPopulation = true,
        MoneyOnly = false,
        InfluenceOnly = false
    };

    private static EmpireCompleteHumanView BuildDirectBuyoutView(
        string settlementStatus,
        CatalogBuyoutInputs inputs,
        string itemName = "Unit_Era2_Swordsmen",
        bool isPositionable = false)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "r18-game",
                LoadId = "r18-load",
                BridgeVersion = ArenaRelease.Current,
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 40,
                SandboxFrame = 1000,
                IsAlive = true,
                WorldWidth = 76,
                WorldHeight = 43
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 5000f,
                MoneyStockExact = 5000m,
                InfluenceStock = 5000f,
                InfluenceStockExact = 5000m
            },
            Map = new()
            {
                ExploredTerritories =
                [
                    new TerritoryCompleteState
                    {
                        TerritoryIndex = 1,
                        OwnerEmpireIndex = 0,
                        SettlementGuid = 500UL
                    }
                ]
            },
            Settlements =
            [
                new SettlementCompleteState
                {
                    SettlementGuid = 500UL,
                    Name = "TestSettlement",
                    Status = settlementStatus,
                    Population = 8f,
                    QueuedPopulation = 2,
                    MainTerritoryIndex = 1,
                    AttachedTerritoryIndices = [1],
                    AvailableConstructions =
                    [
                        new AvailableConstructionDto
                        {
                            DefinitionName = itemName,
                            LocalizedName = itemName,
                            Category = isPositionable ? "ExtensionDistrict" : "Unit",
                            IsPositionable = isPositionable,
                            IsAvailable = true,
                            FailureFlags = "None",
                            FullFailureFlags = "None",
                            BuyoutInputs = inputs,
                            UiBuyoutPrices = new CatalogBuyoutPrices
                            {
                                MoneyCost = 0m,
                                InfluenceInstantCost = 0m,
                                PopulationInstantCost = 1m,
                                TotalBuyoutWithMoneyCost = 500m,
                                TotalBuyoutWithInfluenceCost = 300m,
                                TotalBuyoutWithPopulationCost = 3m
                            },
                            OrderMoneyBuyoutExact = 560m,
                            OrderInfluenceBuyoutExact = 340m,
                            CanAffordMoneyBuyout = true,
                            CanAffordInfluenceBuyout = true,
                            CanAffordPopulationBuyout = true,
                            CanAffordOrderPopulationBuyout = true
                        }
                    ]
                }
            ]
        };
    }

    private static EmpireCompleteHumanView BuildResearchMoveView(
        int frame,
        string[] order,
        ResearchQueueLink[] constraints,
        Dictionary<string, string[]> prereqsByChild)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "r18-tech-game",
                LoadId = "r18-tech-load",
                BridgeVersion = ArenaRelease.Current,
                EmpireIndex = 2,
                NumberOfMajorEmpires = 4,
                Turn = 65,
                SeatObservationSequence=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame),
                SandboxFrame = frame,
                IsAlive = true
            },
            Technology = new TechnologyCompleteState
            {
                QueueObserved = true,
                QueueViewerEmpireIndex = 2,
                QueueSource = ResearchVisibility.Department,
                ResearchStockSource = ResearchVisibility.Department + ".CurrentResourceStock",
                QueueConstraints = constraints.Select(l => new ResearchQueueLink { Parent = l.Parent, Child = l.Child }).ToList(),
                Queue = order.Select((id, idx) => new QueuedTechnologyDto { QueueIndex = idx, DefinitionName = id }).ToList(),
                AllTechnologies = order.Select(id =>
                {
                    bool locked = prereqsByChild.TryGetValue(id, out var parents);
                    return new TechnologyNodeDto
                    {
                        DefinitionName = id,
                        IsInQueue = true,
                        State = locked ? "LockedByTechnology" : "Available",
                        PrerequisiteSatisfied = !locked,
                        Prerequisites = locked ? parents!.ToList() : new List<string>()
                    };
                }).ToList()
            }
        };
    }

    internal static void Run(Action<string, Action> run)
    {
        // =========================================================================
        // A-01: 6-Layer Buyout Separation + Uniform Scenario/Unlock Gates + Bridge Null
        // =========================================================================
        run("R18-A01: CatalogBuyoutRules separates buildability, channel, affordability, derived flags, and clickability with uniform scenario/unlock gates", () =>
        {
            var inputs = FullCityInputs();
            var row = new AvailableConstructionDto
            {
                DefinitionName = "Unit_Test",
                Category = "Unit",
                IsPositionable = false,
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = inputs,
                CanAffordMoneyBuyout = true,
                CanAffordInfluenceBuyout = true,
                CanAffordPopulationBuyout = true,
                CanAffordOrderPopulationBuyout = true
            };

            // Positive: all 3 clickable when buildable + eligible + affordable.
            foreach (string c in new[] { "Money", "Influence", "Population" })
            {
                Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, c) == true, $"Expected {c} channel eligible.");
                Assert(CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, c).Count == 0, $"Expected no derived flags for {c}.");
                Assert(CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, c), $"Expected {c} clickable.");
            }

            // Uniform scenario gate blocks Money and Influence just like Population.
            inputs.MoneyActionEnabledByScenario = false;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == false &&
                   CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, "Money").Contains("CannotBeBoughtOutWithMoney") &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money") &&
                   CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Influence"),
                "MoneyActionEnabledByScenario=false must deny Money channel without affecting Influence.");

            inputs.MoneyActionEnabledByScenario = true;
            inputs.InfluenceActionEnabledByScenario = false;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Influence") == false &&
                   CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, "Influence").Contains("CannotBeBoughtOutWithInfluence") &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Influence"),
                "InfluenceActionEnabledByScenario=false must deny Influence channel.");

            // Uniform unlock gate: RequiresUnlock=true stays unknown (fail-closed) when UnlockVisible is null,
            // becomes eligible when seat-scoped UnlockVisible=true, and denied when UnlockVisible=false.
            inputs.InfluenceActionEnabledByScenario = true;
            inputs.MoneyActionRequiresUnlock = true;
            inputs.MoneyActionUnlockVisible = null;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == null &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "MoneyActionRequiresUnlock=true with UnlockVisible=null must stay unknown (fail-closed) when BuyoutWithMoney=true.");
            inputs.MoneyActionUnlockVisible = true;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == true &&
                   CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "MoneyActionRequiresUnlock=true with seat-scoped UnlockVisible=true must allow Money buyout.");
            inputs.MoneyActionUnlockVisible = false;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == false &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "MoneyActionRequiresUnlock=true with seat-scoped UnlockVisible=false must deny Money buyout.");
            inputs.MoneyActionUnlockVisible = null;
            inputs.BuyoutWithMoney = false;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == false,
                "BuyoutWithMoney=false must still return false even when MoneyActionRequiresUnlock=true.");
            inputs.BuyoutWithMoney = true;
            inputs.MoneyActionRequiresUnlock = false;

            // Population unlock gate on shared participation (e.g. Great Zimbabwe / Todai-Ji with Civic-unlocked Pop buyout):
            inputs.PopulationActionRequiresUnlock = true;
            inputs.PopulationActionUnlockVisible = true;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Population") == true &&
                   CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Population"),
                "PopulationActionRequiresUnlock=true with seat-scoped PopulationActionUnlockVisible=true must allow Population buyout.");
            inputs.PopulationActionUnlockVisible = false;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Population") == false &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Population"),
                "PopulationActionRequiresUnlock=true with seat-scoped PopulationActionUnlockVisible=false must deny Population buyout.");
            inputs.PopulationActionRequiresUnlock = false;
            inputs.PopulationActionUnlockVisible = null;

            // Buildability strictly separate from channel: unbuildable row keeps channel=true, derived flags carry raw build flag, clickable=false.
            row.IsAvailable = false;
            row.FullFailureFlags = "UniqueConstructibleInConstruction";
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(row, "Money") == true &&
                   CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, "Money").Contains("UniqueConstructibleInConstruction") &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "Buildability failure must not corrupt channel eligibility but must surface in derived flags and block clickability.");

            // Buyout-only item (CanOnlyBeBoughtOut): IsAvailable=false for Industry production, STILL clickable for buyout!
            row.FullFailureFlags = "CanOnlyBeBoughtOut";
            Assert(CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, "Money").Count == 0 &&
                   CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "CanOnlyBeBoughtOut is production-only and must allow derived buyout clickability.");

            // All 3 channels denied -> CanNeverBeBoughtOut (mirroring AvailableConstructionInfo.ComputeBuyoutFailureFlags).
            row.IsAvailable = true;
            row.FullFailureFlags = "None";
            inputs.DefinitionAllowsBuyout = false;
            inputs.DefinitionAllowsPopulation = false;
            var neverFlags = CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(row, "Money");
            Assert(neverFlags.Count == 1 && neverFlags[0] == "CanNeverBeBoughtOut" &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(row, "Money"),
                "When all 3 channels are ineligible, ComputeDerivedBuyoutFailureFlags must emit CanNeverBeBoughtOut.");

            // Shared participation: no hardcoded currency!="Population" denial; Money/Influence denied via DefinitionAllowsBuyout=false only.
            var part = new AvailableConstructionDto
            {
                DefinitionName = "Participation_Wonder",
                Category = "EmpireWideConstructionParticipation",
                IsSharedParticipation = true,
                IsPositionable = false,
                IsAvailable = false,
                FailureFlags = "UniqueConstructibleInConstruction",
                FullFailureFlags = "UniqueConstructibleInConstruction",
                BuyoutInputs = FullCityInputs(),
                CanAffordPopulationBuyout = true,
                CanAffordOrderPopulationBuyout = true
            };
            part.BuyoutInputs.DefinitionAllowsBuyout = false;
            Assert(!CatalogBuyoutInputs.IsCurrencyDenied(part, "Money") &&
                   !CatalogBuyoutInputs.IsCurrencyDenied(part, "Population") &&
                   CatalogBuyoutRules.EvaluateChannelEligible(part, "Money") == false &&
                   CatalogBuyoutRules.EvaluateChannelEligible(part, "Population") == true &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(part, "Population"),
                "Shared participation IsCurrencyDenied must not hardcode Money denial or conflate buildability.");
            // If a ruleset ever allowed Money on a shared participation, EvaluateChannelEligible obeys native inputs.
            part.BuyoutInputs.DefinitionAllowsBuyout = true;
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(part, "Money") == true,
                "Removed hardcoded currency!=Population restriction on shared participation.");

            // Legacy archived snapshot fallback when BuyoutInputs == null.
            var legacy = new AvailableConstructionDto
            {
                DefinitionName = "Legacy_District",
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = null,
                CanBeBoughtOutWithMoney = true,
                CanBeBoughtOutWithInfluence = false,
                CanBeBoughtOutWithPopulation = null,
                CanAffordMoneyBuyout = false
            };
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(legacy, "Money") == true &&
                   CatalogBuyoutRules.EvaluateChannelEligible(legacy, "Influence") == false &&
                   CatalogBuyoutRules.EvaluateChannelEligible(legacy, "Population") == null &&
                   CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(legacy, "Money").Contains("NotEnoughMoney") &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(legacy, "Money"),
                "Legacy archived fallback must preserve CanBeBoughtOutWith* and affordability flags.");
        });

        // =========================================================================
        // A-02: Dual Native GetBuyoutCost Overloads + QueuedPopulation + Order Pop Affordability
        // =========================================================================
        run("R18-A02: Dual GetBuyoutCost quotes, QueuedPopulation, and order-vs-UI population affordability divergence", () =>
        {
            // Unit buyout divergence: City Pop=2, QueuedPop=0, PopInstant=1, BuyoutPop=2.
            // UI catalog check: (Pop - QueuedPop) >= BuyoutPop => (2 - 0) >= 2 => true.
            // Order validator check: Pop >= PopInstant + BuyoutPop => 2 >= 3 => false!
            var unitRow = new AvailableConstructionDto
            {
                DefinitionName = "Unit_Era3_Pikemen",
                Category = "Unit",
                IsPositionable = false,
                IsAvailable = true,
                FailureFlags = "None",
                FullFailureFlags = "None",
                BuyoutInputs = FullCityInputs(),
                PopulationInstantExact = 1m,
                BuyoutPopulationExact = 2m,
                UiBuyoutPrices = new CatalogBuyoutPrices
                {
                    MoneyCost = 0m,
                    PopulationInstantCost = 1m,
                    TotalBuyoutWithMoneyCost = 410m,
                    TotalBuyoutWithInfluenceCost = 290m,
                    TotalBuyoutWithPopulationCost = 3m
                },
                OrderMoneyBuyoutExact = 465m,
                OrderInfluenceBuyoutExact = 330m,
                CanAffordMoneyBuyout = true,
                CanAffordInfluenceBuyout = true,
                CanAffordPopulationBuyout = true,
                CanAffordOrderPopulationBuyout = false
            };

            var roundTrip = JsonSerializer.Deserialize<AvailableConstructionDto>(JsonSerializer.Serialize(unitRow))!;
            Assert(roundTrip.UiBuyoutPrices!.TotalBuyoutWithMoneyCost == 410m &&
                   roundTrip.OrderMoneyBuyoutExact == 465m &&
                   roundTrip.UiBuyoutPrices.TotalBuyoutWithInfluenceCost == 290m &&
                   roundTrip.OrderInfluenceBuyoutExact == 330m &&
                   roundTrip.CanAffordPopulationBuyout == true &&
                   roundTrip.CanAffordOrderPopulationBuyout == false,
                "Dual GetBuyoutCost quotes and order population affordability must serialize intact without overwriting UiBuyoutPrices.");

            var popFlags = CatalogBuyoutRules.ComputeDerivedBuyoutFailureFlags(roundTrip, "Population");
            Assert(popFlags.Contains("NotEnoughPopulation") &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(roundTrip, "Population"),
                "When CanAffordOrderPopulationBuyout == false, Population buyout must flag NotEnoughPopulation and not be clickable.");

            var city = new SettlementCompleteState { SettlementGuid = 100UL, Population = 2f, QueuedPopulation = 0 };
            var cityCopy = JsonSerializer.Deserialize<SettlementCompleteState>(JsonSerializer.Serialize(city))!;
            Assert(cityCopy.QueuedPopulation == 0 && new SettlementCompleteState().QueuedPopulation == null,
                "SettlementCompleteState.QueuedPopulation must preserve genuine zero and default to null.");

            // Verify Bridge wiring in SandboxLegalityAccess + SettlementLegalityFacts.
            string root = FindRepoRoot();
            string access = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.cs")));
            string popAccess = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs")));
            string legality = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.cs")));
            Assert(access.Contains("facts.OrderMoneyBuyoutExact", StringComparison.Ordinal) &&
                   access.Contains("facts.OrderInfluenceBuyoutExact", StringComparison.Ordinal) &&
                   access.Contains("facts.CanAffordOrderPopulationBuyout", StringComparison.Ordinal) &&
                   access.Contains("facts.QueuedPopulation = ReadSettlementQueuedPopulation(simSettlement);", StringComparison.Ordinal) &&
                   popAccess.Contains("AccessTools.Field(SettlementSimType, \"QueuedPopulation\")", StringComparison.Ordinal) &&
                   popAccess.Contains("ComputeCanAffordOrderPopulationBuyout", StringComparison.Ordinal) &&
                   legality.Contains("dto.QueuedPopulation = l1Facts.QueuedPopulation;", StringComparison.Ordinal) &&
                   legality.Contains("acDto.OrderMoneyBuyoutExact=facts.OrderMoneyBuyoutExact;", StringComparison.Ordinal) &&
                   legality.Contains("acDto.OrderInfluenceBuyoutExact=facts.OrderInfluenceBuyoutExact;", StringComparison.Ordinal) &&
                   legality.Contains("acDto.CanAffordOrderPopulationBuyout=facts.CanAffordOrderPopulationBuyout;", StringComparison.Ordinal),
                "Bridge must wire dual GetBuyoutCost overloads, QueuedPopulation, and CanAffordOrderPopulationBuyout.");
        });

        // =========================================================================
        // A-03: Close Human-UI Direct Buyout Exploit (Validator + Bridge DepositOrders)
        // =========================================================================
        run("R18-A03: Direct buyout UI channel gate blocks Camp/Captured/no-Influence-unlock/MoneyOnly exploits in validator and Bridge", () =>
        {
            static string? ValidateDirect(EmpireCompleteHumanView view, string currency, string item = "Unit_Era2_Swordsmen")
            {
                var cmd = new GameActionCommandDto
                {
                    ActionId = "r18-buy",
                    ActionType = "buyout_available_construction",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["settlementGuid"] = "500",
                        ["constructibleName"] = item,
                        ["currency"] = currency
                    }
                };
                return SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            }

            // 1) Normal City WITHOUT BuyConstructionWithInfluence attempting direct Influence buyout -> BLOCKED!
            var noInfCity = FullCityInputs();
            noInfCity.BuyConstructionWithInfluence = false;
            var viewNoInf = BuildDirectBuyoutView("City", noInfCity);
            string? errNoInf = ValidateDirect(viewNoInf, "Influence");
            Assert(errNoInf != null && errNoInf.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal),
                $"Expected normal City without BuyConstructionWithInfluence to block Influence buyout; got: {errNoInf}");
            Assert(ValidateDirect(viewNoInf, "Money") == null,
                "Legal Money buyout on uncaptured City must remain allowed.");

            // 2) Camp attempting direct Money or Population buyout -> BLOCKED; Influence allowed!
            var campInputs = FullCityInputs();
            campInputs.SettlementStatus = "Camp";
            campInputs.BuyConstructionWithInfluence = false;
            var viewCamp = BuildDirectBuyoutView("Camp", campInputs);
            string? errCampMoney = ValidateDirect(viewCamp, "Money");
            string? errCampPop = ValidateDirect(viewCamp, "Population");
            Assert(errCampMoney != null && errCampMoney.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal) &&
                   errCampPop != null && errCampPop.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal) &&
                   ValidateDirect(viewCamp, "Influence") == null,
                "Camp must block Money and Population direct buyout while allowing Influence.");

            // 3) Captured City attempting Money or Population buyout -> BLOCKED!
            var capturedInputs = FullCityInputs();
            capturedInputs.Captured = true;
            var viewCaptured = BuildDirectBuyoutView("City", capturedInputs);
            string? errCapMoney = ValidateDirect(viewCaptured, "Money");
            string? errCapPop = ValidateDirect(viewCaptured, "Population");
            Assert(errCapMoney != null && errCapMoney.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal) &&
                   errCapPop != null && errCapPop.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal),
                "Captured City must block Money and Population direct buyout.");

            // 4) BuyoutWithMoney=false (unlocked/prohibited action) -> BLOCKED!
            var lockedMoney = FullCityInputs();
            lockedMoney.BuyoutWithMoney = false;
            string? errLockedMoney = ValidateDirect(BuildDirectBuyoutView("City", lockedMoney), "Money");
            Assert(errLockedMoney != null && errLockedMoney.Contains("DirectBuyoutChannelBlocked", StringComparison.Ordinal),
                "Locked BuyoutWithMoney must block direct Money buyout.");

            // 5) MoneyOnly=true blocks Influence and Population; InfluenceOnly=true blocks Money and Population!
            var moneyOnly = FullCityInputs();
            moneyOnly.MoneyOnly = true;
            Assert(ValidateDirect(BuildDirectBuyoutView("City", moneyOnly), "Influence")?.Contains("DirectBuyoutChannelBlocked") == true &&
                   ValidateDirect(BuildDirectBuyoutView("City", moneyOnly), "Population")?.Contains("DirectBuyoutChannelBlocked") == true &&
                   ValidateDirect(BuildDirectBuyoutView("City", moneyOnly), "Money") == null,
                "MoneyOnly must block Influence/Population while permitting Money.");

            var infOnly = FullCityInputs();
            infOnly.InfluenceOnly = true;
            Assert(ValidateDirect(BuildDirectBuyoutView("City", infOnly), "Money")?.Contains("DirectBuyoutChannelBlocked") == true &&
                   ValidateDirect(BuildDirectBuyoutView("City", infOnly), "Population")?.Contains("DirectBuyoutChannelBlocked") == true &&
                   ValidateDirect(BuildDirectBuyoutView("City", infOnly), "Influence") == null,
                "InfluenceOnly must block Money/Population while permitting Influence.");

            // 6) Unknown channel on live v0.6.20+ (RequiresUnlock=true): client rules stay unknown/non-clickable,
            //    and Bridge DepositOrders.cs enforces exact EvaluateCurrency(...) == true (fail-closed on null!).
            var unknownUnlock = FullCityInputs();
            unknownUnlock.MoneyActionRequiresUnlock = true;
            var unknownView = BuildDirectBuyoutView("City", unknownUnlock);
            var unknownRow = unknownView.Settlements[0].AvailableConstructions[0];
            Assert(CatalogBuyoutRules.EvaluateChannelEligible(unknownRow, "Money") == null &&
                   !CatalogBuyoutRules.IsDerivedBuyoutClickableNow(unknownRow, "Money"),
                "Unknown BuyoutInputs channel (RequiresUnlock=true) must stay fail-closed unknown and non-clickable.");

            // 7) Bridge DepositOrders.cs enforces IsDirectBuyoutChannelAllowedOnLiveSettlement BEFORE posting OrderBuyoutAvailableConstruction*.
            string root = FindRepoRoot();
            string depositOrders = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "DepositOrders.cs")));
            int gateIdx = depositOrders.IndexOf("IsDirectBuyoutChannelAllowedOnLiveSettlement", StringComparison.Ordinal);
            int postIdx = depositOrders.IndexOf("PostBuyout(", StringComparison.Ordinal);
            Assert(gateIdx > 0 && postIdx > gateIdx &&
                   depositOrders.Contains("upfrontChannelError", StringComparison.Ordinal) &&
                   !depositOrders.Contains("OrderBuyoutConstructionByGuid", StringComparison.Ordinal),
                "DepositOrders.cs must enforce IsDirectBuyoutChannelAllowedOnLiveSettlement before posting and must not add unreviewed OrderBuyoutConstructionByGuid.");
        });

        // =========================================================================
        // A-06: OwnBuyoutObserver Completion-Time Payments
        // =========================================================================
        run("R18-A06: Completion-time payments (unit Pop + shared Money completion) validate cleanly without disturbing instant receipts", () =>
        {
            var before = BuildDirectBuyoutView("City", FullCityInputs(), "LandUnit_Era6_MainBattleTanks");
            var after = BuildDirectBuyoutView("City", FullCityInputs(), "LandUnit_Era6_MainBattleTanks");
            after.Meta.SandboxFrame = 1001;

            var cmd = new GameActionCommandDto
            {
                ActionId = "buy-unit",
                ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["settlementGuid"] = "500",
                    ["constructibleName"] = "LandUnit_Era6_MainBattleTanks",
                    ["currency"] = "Money"
                }
            };
            var receipt = new OwnBuyoutCompletionDto
            {
                ActionId = cmd.ActionId,
                GameId = before.Meta.GameId,
                LoadId = before.Meta.LoadId,
                ViewerEmpireIndex = 0,
                Turn = before.Meta.Turn,
                SettlementGuid = 500UL,
                ConstructionId = 9001UL,
                DefinitionName = "LandUnit_Era6_MainBattleTanks",
                OrderType = "OrderBuyoutAvailableConstruction",
                OrderCurrencyType = "Money",
                HasBeenBuyWith = "Money",
                MoneyPaidExact = 560m,
                InfluencePaidExact = 0m,
                CompletionPopulationInvestedExact = 3m,
                CompletionMoneyPaidExact = 25.5m,
                HasBeenBoughtOut = true,
                Completed = true,
                FailureFlags = "None"
            };
            var ticket = new GameActionResultDto
            {
                ActionId = cmd.ActionId,
                ActionType = cmd.ActionType,
                Succeeded = true,
                OrderType = "OrderBuyoutAvailableConstruction",
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                ObservedBuyout = receipt
            };

            Assert(BuyoutPaymentGuard.Bound(cmd, receipt), "Valid instant + completion payments must pass BuyoutPaymentGuard.Bound.");
            var verified = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
            Assert(verified.Outcome == OrderOutcomeKind.Applied &&
                   verified.Feedback.Contains("Native payment 560 Money, 0 Influence.", StringComparison.Ordinal) &&
                   verified.Feedback.Contains("Completion payment 25.5 Money, 3 Population.", StringComparison.Ordinal),
                $"Expected Applied with instant and completion payments; got: {verified.Outcome} / {verified.Feedback}");

            // Negative/corrupt completion payments fail closed.
            foreach (Action<OwnBuyoutCompletionDto> corrupt in new Action<OwnBuyoutCompletionDto>[]
            {
                r => r.CompletionMoneyPaidExact = -0.5m,
                r => r.CompletionPopulationInvestedExact = -1m,
                r => r.CompletionPopulationInvestedExact = 1.5m,
                r => r.CompletionPopulationInvestedExact = int.MaxValue,
                r => { r.MoneyPaidExact = null; r.InfluencePaidExact = null; } // orphaned completion without instant payment
            })
            {
                var copy = JsonSerializer.Deserialize<OwnBuyoutCompletionDto>(JsonSerializer.Serialize(receipt))!;
                corrupt(copy);
                Assert(!BuyoutPaymentGuard.Bound(cmd, copy), "Corrupt or orphaned completion payment must fail BuyoutPaymentGuard.Bound.");
            }

            // Bridge OwnBuyoutObserver.Payments.cs must stay active after w.Marks != 0 until !w.Finished.
            string root = FindRepoRoot();
            string payments = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OwnBuyoutObserver.Payments.cs")));
            Assert(!payments.Contains("w.Marks==0", StringComparison.Ordinal) &&
                   payments.Contains("!w.Finished", StringComparison.Ordinal) &&
                   payments.Contains("w.CompletionMoneyPaid", StringComparison.Ordinal) &&
                   payments.Contains("w.CompletionPopulationPaid", StringComparison.Ordinal),
                "OwnBuyoutObserver.Payments.cs must capture post-mark completion payments until !w.Finished.");
        });

        // =========================================================================
        // A-05: Technology Queue Dependency Mirror (Pull-Back No-Op, Multi-Hop, Multi-Child, 0 Wasted Retries)
        // =========================================================================
        run("R18-A05: Deterministic MoveTechnologyInQueue mirror handles pull-back no-op in 1 refresh, multi-hop chains, and multi-child fans", () =>
        {
            // 1) T65 E2 pull-back no-op (move 4 -> 3) with exact refresh counter == 1 (0 wasted retries!).
            const string t0 = "Tech_0", t1 = "Tech_1", t2 = "Tech_2", parent = "Tech_Parent", child = "Tech_Child", t5 = "Tech_5";
            var order6 = new[] { t0, t1, t2, parent, child, t5 };
            var linkPC = new[] { new ResearchQueueLink { Parent = parent, Child = child } };
            var prereqsPC = new Dictionary<string, string[]> { [child] = [parent] };
            var vBefore = BuildResearchMoveView(9977, order6, linkPC, prereqsPC);
            var vAfter = BuildResearchMoveView(9980, order6, linkPC, prereqsPC);

            var plan = Editor.MakeQueuePlan(vBefore, "r18-noop", new() { ["op"] = "move", ["from"] = "4", ["to"] = "3" }, true);
            int refreshes = 0;
            var outcome = Editor.ExecuteSteps(vBefore, plan, (_, _) => Task.CompletedTask, cmd => Task.FromResult(
                new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = true,
                    OrderType = "OrderMoveTechnologyInQueue",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                }), _ => { refreshes++; return Task.FromResult<EmpireCompleteHumanView?>(vAfter); }, default).GetAwaiter().GetResult();

            Assert(refreshes == 1 && outcome.Succeeded &&
                   outcome.AuditedActions[0].Res.OutcomeKind == OrderOutcomeKind.Applied &&
                   outcome.Feedback.Contains($"OK (no-op: dependency constraint kept {parent} ahead of {child})", StringComparison.Ordinal) &&
                   outcome.Feedback.Contains("Observations=1", StringComparison.Ordinal),
                $"Expected verified no-op in 1 refresh; refreshes={refreshes}, ok={outcome.Succeeded}, feedback={outcome.Feedback}");

            // 2) Multi-hop chain A -> B -> C: moving C from [3] to [0] pulls B and A ahead of C!
            var chainOrder = new[] { "Tech_X", "Tech_A", "Tech_B", "Tech_C", "Tech_Y" };
            var chainLinks = new[]
            {
                new ResearchQueueLink { Parent = "Tech_A", Child = "Tech_B" },
                new ResearchQueueLink { Parent = "Tech_B", Child = "Tech_C" }
            };
            var chainPrereqs = new Dictionary<string, string[]>
            {
                ["Tech_B"] = ["Tech_A"],
                ["Tech_C"] = ["Tech_B"]
            };
            var predictedChain = Editor.SimulateMoveTechnologyInQueue(chainOrder, chainLinks, 3, 0);
            Assert(predictedChain.SequenceEqual(new[] { "Tech_A", "Tech_B", "Tech_C", "Tech_X", "Tech_Y" }),
                $"Multi-hop move 3->0 predicted [{string.Join(",", predictedChain)}].");

            // Multi-hop verification + ObservedResearchMove reports BOTH links!
            var chainBefore = BuildResearchMoveView(100, chainOrder, chainLinks, chainPrereqs);
            var chainAfter = BuildResearchMoveView(101, predictedChain.ToArray(), chainLinks, chainPrereqs);
            var chainPlan = Editor.MakeQueuePlan(chainBefore, "r18-chain", new() { ["op"] = "move", ["from"] = "3", ["to"] = "0" }, true);
            string? chainObserved = Editor.ObservedResearchMove(chainBefore, chainAfter, chainPlan.Orders[0]);
            Assert(chainObserved != null &&
                   chainObserved.Contains("parent Tech_B [2] to [1] and child Tech_C [3] to [2]", StringComparison.Ordinal) &&
                   chainObserved.Contains("parent Tech_A [1] to [0] and child Tech_B [2] to [1]", StringComparison.Ordinal),
                $"ObservedResearchMove failed to report multi-hop links: {chainObserved}");

            // 3) Multi-child fan A -> B, A -> C: moving A from [1] to [4] pulls BOTH B and C behind A!
            var fanOrder = new[] { "Tech_X", "Tech_A", "Tech_B", "Tech_C", "Tech_Y" };
            var fanLinks = new[]
            {
                new ResearchQueueLink { Parent = "Tech_A", Child = "Tech_B" },
                new ResearchQueueLink { Parent = "Tech_A", Child = "Tech_C" }
            };
            var fanPrereqs = new Dictionary<string, string[]>
            {
                ["Tech_B"] = ["Tech_A"],
                ["Tech_C"] = ["Tech_A"]
            };
            var predictedFan = Editor.SimulateMoveTechnologyInQueue(fanOrder, fanLinks, 1, 4);
            Assert(predictedFan.SequenceEqual(new[] { "Tech_X", "Tech_Y", "Tech_A", "Tech_B", "Tech_C" }),
                $"Multi-child move 1->4 predicted [{string.Join(",", predictedFan)}].");

            // Multi-child pull-back no-op: moving A from [1] to [3] (just past B and C) stays unchanged!
            var predictedFanNoOp = Editor.SimulateMoveTechnologyInQueue(fanOrder, fanLinks, 1, 3);
            Assert(predictedFanNoOp.SequenceEqual(fanOrder),
                $"Multi-child pull-back 1->3 should remain unchanged; got [{string.Join(",", predictedFanNoOp)}].");
            var fanBefore = BuildResearchMoveView(200, fanOrder, fanLinks, fanPrereqs);
            var fanAfter = BuildResearchMoveView(201, fanOrder, fanLinks, fanPrereqs);
            var fanPlan = Editor.MakeQueuePlan(fanBefore, "r18-fan-noop", new() { ["op"] = "move", ["from"] = "1", ["to"] = "3" }, true);
            int fanRefreshes = 0;
            var fanOutcome = Editor.ExecuteSteps(fanBefore, fanPlan, (_, _) => Task.CompletedTask, cmd => Task.FromResult(
                new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = true,
                    OrderType = "OrderMoveTechnologyInQueue",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                }), _ => { fanRefreshes++; return Task.FromResult<EmpireCompleteHumanView?>(fanAfter); }, default).GetAwaiter().GetResult();
            Assert(fanRefreshes == 1 && fanOutcome.Succeeded &&
                   fanOutcome.Feedback.Contains("OK (no-op: dependency constraints kept", StringComparison.Ordinal) &&
                   fanOutcome.Feedback.Contains("Tech_A ahead of Tech_B", StringComparison.Ordinal) &&
                   fanOutcome.Feedback.Contains("Tech_A ahead of Tech_C", StringComparison.Ordinal),
                $"Expected multi-child no-op verified in 1 refresh; got refreshes={fanRefreshes}, feedback={fanOutcome.Feedback}");

            // 4) Unconstrained unchanged queue MUST still return PendingOrUnverified (never false no-op!).
            var noLinkBefore = BuildResearchMoveView(300, order6, Array.Empty<ResearchQueueLink>(), new Dictionary<string, string[]>());
            var noLinkAfter = BuildResearchMoveView(301, order6, Array.Empty<ResearchQueueLink>(), new Dictionary<string, string[]>());
            var noLinkPlan = Editor.MakeQueuePlan(noLinkBefore, "r18-unconstrained", new() { ["op"] = "move", ["from"] = "4", ["to"] = "3" }, true);
            var noLinkOutcome = Editor.ExecuteSteps(noLinkBefore, noLinkPlan, (_, _) => Task.CompletedTask, cmd => Task.FromResult(
                new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = true,
                    OrderType = "OrderMoveTechnologyInQueue",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                }), _ => Task.FromResult<EmpireCompleteHumanView?>(noLinkAfter), default).GetAwaiter().GetResult();
            Assert(!noLinkOutcome.Succeeded && noLinkOutcome.ErrorCode == "PendingOrUnverified",
                "Unconstrained unchanged research queue must still fail verification as PendingOrUnverified.");
        });

        // =========================================================================
        // A-09: Fail-Closed L1 Tech Reflection & Independent AllTechnologiesResearched
        // =========================================================================
        run("R18-A09: TryReadL1TechnologiesAndEras is fail-closed and AllTechnologiesResearched works on AI-queue fallback", () =>
        {
            string root = FindRepoRoot();
            string prereqs = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SciencePrerequisites.cs")));
            string empireFacts = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EmpireInfoFacts.cs")));
            string census = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "ScienceCensusFacts.cs")));

            Assert(!prereqs.Contains("is int ei ? ei : 0", StringComparison.Ordinal) &&
                   !prereqs.Contains("default(FixedPoint)", StringComparison.Ordinal) &&
                   prereqs.Contains("!(ScienceAccess.EraIndex.GetValue(item) is int eraIdx)", StringComparison.Ordinal) &&
                   prereqs.Contains("!(ScienceAccess.Cost.GetValue(item) is FixedPoint cost)", StringComparison.Ordinal) &&
                   prereqs.Contains("!(ScienceAccess.InvestedResource.GetValue(item) is FixedPoint invested)", StringComparison.Ordinal),
                "TryReadL1TechnologiesAndEras must fail-closed instead of substituting 0 / default(FixedPoint).");

            Assert(empireFacts.Contains("ReadTechnologyCompletion(view, me.EmpireIndex, simOwner, simScience);", StringComparison.Ordinal) &&
                   census.Contains("private static void ReadTechnologyCompletion(EmpireCompleteHumanView view, int seat, object owner, object science)", StringComparison.Ordinal),
                "FillTechnologyEngineFactsFromL1 must call ReadTechnologyCompletion(view, seat, owner, science) independently of ReadDepartmentQueue.");

            // Genuine AI-queue fallback view with native AllTechnologiesResearched=true passes CompletionMatches & Scoped!
            var aiFallback = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "r18-ai-tech",
                    LoadId = "r18-ai-load",
                    BridgeVersion = ArenaRelease.Current,
                    EmpireIndex = 1,
                    NumberOfMajorEmpires = 4,
                    Turn = 200,
                    SandboxFrame = 5000,
                    IsAlive = true
                },
                Technology = new TechnologyCompleteState
                {
                    QueueObserved = true,
                    QueueViewerEmpireIndex = 1,
                    QueueSource = ResearchVisibility.Ai,
                    ResearchStockSource = ResearchVisibility.Ai + ".CurrentResourceStock",
                    QueueConstraints = null,
                    Queue = new List<QueuedTechnologyDto>(),
                    CompletedCount = 1,
                    AvailableCount = 0,
                    AllTechnologiesResearched = true,
                    AllTechnologies =
                    [
                        new TechnologyNodeDto
                        {
                            DefinitionName = "Technology_Era6_A",
                            EraIndex = 6,
                            State = "Completed",
                            IsInQueue = null,
                            DefinitionEffects = null,
                            PublicEffects = new()
                        }
                    ]
                }
            };
            Assert(ResearchVisibility.CompletionMatches(aiFallback, true) && ResearchVisibility.Scoped(aiFallback),
                "Genuine AI-queue fallback view with native AllTechnologiesResearched=true must pass CompletionMatches and Scoped.");

            // Corrupt AI-queue view with leftover Department QueueConstraints or IsInQueue MUST STILL FAIL!
            aiFallback.Technology.QueueConstraints = new List<ResearchQueueLink>();
            Assert(!ResearchVisibility.CompletionMatches(aiFallback, true),
                "Mismatched AI-queue with non-null QueueConstraints must still fail CompletionMatches.");
        });

        // =========================================================================
        // A-10 & A-12b & A-11: Religion Scope/Tier-0, ActionUnlockInfo, Overbuildable & Hardcoding Removal
        // =========================================================================
        run("R18-A10-A11-A12b: Religion global followers + Tier-0 skip, ActionUnlockInfo forwarding, native Overbuildable & hardcoding purge", () =>
        {
            string root = FindRepoRoot();
            string religionFacts = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "ReligionTenetFacts.cs")));
            string legality = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementLegalityFacts.cs")));
            string mapExt = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs")));
            string ledger = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "BuyoutLedger.cs")));
            string relPanel = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ReligionAndCivicsPanels.cs")));

            // A-10: StateReligionTotalFollowersCount populated + Tier-0 skips ReadFlags.
            Assert(religionFacts.Contains("rel.StateReligionTotalFollowersCount = SocietyRead.Count(relSnap.ReligionInfo[religionIndex].FollowerCount);", StringComparison.Ordinal) &&
                   religionFacts.Contains("if (tierIndex == 0)", StringComparison.Ordinal) &&
                   religionFacts.Contains("dto.ChooseFailureFlags = null;", StringComparison.Ordinal) &&
                   religionFacts.Contains("dto.NextTenetCheckKnown = false;", StringComparison.Ordinal),
                "ReligionTenetFacts must populate StateReligionTotalFollowersCount and skip ReadFlags for Tier-0 Pantheon tenets.");

            var relState = new ReligionCompleteState
            {
                StateReligionIndex = 1,
                FollowersCount = 14,
                StateReligionTotalFollowersCount = 42,
                InfluencedTerritoryCount = 3,
                NumberOfEmpires = 2
            };
            string scaleTag = V065FollowupRenderFacts.FormatReligionScaleTag(relState);
            var progressLines = V065FollowupRenderFacts.BuildReligionProgressLines(relState);
            Assert(scaleTag.Contains("EmpireFollowers=`14`", StringComparison.Ordinal) &&
                   scaleTag.Contains("GlobalReligionFollowers=`42`", StringComparison.Ordinal) &&
                   progressLines.Any(l => l.Contains("EmpireFollowers=14") && l.Contains("GlobalReligionFollowers=42")),
                $"Religion scale output must distinguish local vs global followers; scaleTag={scaleTag}");

            // A-12b: MapSettlementActionInfoSummary forwards ActionUnlockInfo + native DepartmentOfScience.ActionUnlockInfo fallback.
            Assert(legality.Contains("ActionType.SettlementProcession", StringComparison.Ordinal) &&
                   legality.Contains("ActionType.InquisitionOnSettlement", StringComparison.Ordinal) &&
                   legality.Contains("ActionType.BanishPopulationFromSettlement", StringComparison.Ordinal) &&
                   legality.Contains("SandboxLegalityAccess.TryGetActionUnlockInfo", StringComparison.Ordinal) &&
                   legality.Contains("summary.UnlockRequirement = elementName;", StringComparison.Ordinal),
                "SettlementLegalityFacts.MapSettlementActionInfoSummary must forward ActionUnlockInfo into UnlockRequirement.");

            // A-11: Native Overbuildable evaluated via ConstructibleHelper.CheckTilePrerequisite over settlement's
            // replaceable Extension districts (NOT AI heuristic DistrictDefinition.CanReplaceDistrict!) and preferred over hardcoded names.
            string projPop = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs"));
            Assert(!mapExt.Contains("Overbuildable=district?.CanReplaceDistrict", StringComparison.Ordinal) &&
                   projPop.Contains("CheckTilePrerequisite", StringComparison.Ordinal) &&
                   projPop.Contains("IsReplaceableOrDestroyable", StringComparison.Ordinal) &&
                   legality.Contains("acDto.Overbuildable=facts.Overbuildable;", StringComparison.Ordinal),
                "Overbuildable must be computed from native ConstructibleHelper.CheckTilePrerequisite over replaceable Extension districts, not AI heuristic CanReplaceDistrict.");

            var foodDisallowed = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                IsPositionable = true,
                Overbuildable = false
            };
            var customOverbuildable = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Custom_ModdedDistrict",
                IsPositionable = true,
                Overbuildable = true
            };
            var legacyFallbackFood = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                IsPositionable = true,
                Overbuildable = null
            };
            var legacyFallbackHarbour = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Harbour",
                IsPositionable = true,
                Overbuildable = null
            };
            Assert(!EnginePanelInspector.CanOverbuildDistrictInMapCity(foodDisallowed) &&
                   EnginePanelInspector.CanOverbuildDistrictInMapCity(customOverbuildable) &&
                   EnginePanelInspector.CanOverbuildDistrictInMapCity(legacyFallbackFood) &&
                   !EnginePanelInspector.CanOverbuildDistrictInMapCity(legacyFallbackHarbour),
                "CanOverbuildDistrictInMapCity must obey native Overbuildable first and retain legacy list only when Overbuildable == null.");

            // A-11: BuyoutLedger uses CatalogBuyoutInputs.IsSharedParticipation (no Contains("Participation")).
            Assert(!ledger.Contains("Contains(\"Participation\"", StringComparison.Ordinal) &&
                   ledger.Contains("!CatalogBuyoutInputs.IsSharedParticipation(row)", StringComparison.Ordinal),
                "BuyoutLedger.HasMoneyPrice must use CatalogBuyoutInputs.IsSharedParticipation instead of string Contains(\"Participation\").");
            var queuedPart = new QueuedConstructionDto { DefinitionName = "Some_Item", Category = "EmpireWideConstructionParticipation", BuyoutMoneyExact = 100m };
            var queuedNamedPart = new QueuedConstructionDto { DefinitionName = "Custom_Participation_Building", Category = "SettlementImprovement", BuyoutMoneyExact = 100m };
            Assert(!BuyoutLedger.HasMoneyPrice(queuedPart) && BuyoutLedger.HasMoneyPrice(queuedNamedPart),
                "HasMoneyPrice must classify shared participation by native Category rather than substring match on DefinitionName.");

            // A-11: ReligionAndCivicsPanels guards raw.EndsWith("/10") with !LiveSocietyReadout.Current(view).
            Assert(relPanel.Contains("!LiveSocietyReadout.Current(view) && totalEmpirePop.HasValue && raw.EndsWith(\"/10\"", StringComparison.Ordinal),
                "ReligionAndCivicsPanels must guard legacy /10 founding suffix check with !LiveSocietyReadout.Current(view).");
        });
    }
}
