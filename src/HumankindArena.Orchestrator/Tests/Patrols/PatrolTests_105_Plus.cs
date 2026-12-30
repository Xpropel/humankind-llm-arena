using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_105_Plus(Action<string, Action> Run)
    {
        Run("105. Patrol #69 (#636-#639): NarrativeEvent Regular266 MyOtherCities Scope Filter, OtherEmpireModifiers Money Ledger Clarification, Great Zimbabwe Distinct ResourceTypeAccessCount, & Pre-Claim Wonder Queued/Overbuild Parity + Explicit EngineNetDelta Stab:0", () =>
        {
            // (a) #636: NarrativeEvent_Regular266 MyOtherCities variable has ElementPrerequisites=Effect_Extension_Base_Food (includes anchor city!) -> must NOT say misleading "All Other Cities"
            string? sc266 = OfficialEnglishLocalization.ResolveNarrativeStatusScope("NarrativeEvent_Regular266", "Status_City_Overproduction23");
            string expanded266 = MandatoryDecisionService.ExpandNarrativeEffectToken("Status:Status_City_Overproduction23 for 10t", "NarrativeEvent_Regular266");
            Assert(sc266 == "All Matching Cities (with Farmers Quarter)" &&
                   !expanded266.Contains("All Other Cities") &&
                   expanded266.Contains("[Scope: All Matching Cities (with Farmers Quarter)]") &&
                   expanded266.Contains("[base per affected City — scaled by City % modifiers]"),
                $"#636 Regular266 MyOtherCities scope must resolve to All Matching Cities (with Farmers Quarter). Got sc266='{sc266}', expanded='{expanded266}'");

            // (b) #637: Empire Money Ledger Breakdown clarifies OtherEmpireModifiers adds to SettlementsIncome - Upkeeps = MoneyNet (NOT inside SettlementsIncome)
            var moneyView = BuildBaseEra1View();
            moneyView.Economy.MoneyNet = 2307.2f;
            moneyView.Economy.TradeUpkeep = 313.3f;
            moneyView.Economy.UnitCollectionUpkeep = 0f;
            moneyView.Economy.MoneyBreakdown = new()
            {
                new() { Label = "Settlement", SourceType="Settlement", Operation="Add", Gain = 1878.0f },
                new() { Label = "Effect_ArtificialWonder_Era5_StatueOfLiberty", Gain = 210.0f },
                new() { Label = "Effect_ArtificialWonder_Era3_GreatZimbabwe", Gain = 532.4f },
                new() { Label = "Tag_Empire_Major", Gain = -313.3f }
            };
            string econPanel = EnginePanelInspector.InspectPanel(moneyView, "economy", null);
            Assert(econPanel.Contains("UnitemizedDifference=`+742.5/t`") &&
                   econPanel.Contains("SettlementsIncome=`+1878.0/t`") &&
                   !econPanel.Contains("OtherEmpireModifiers="),
                "#637 Display arithmetic cannot be relabelled as an observed modifier.");
            moneyView.Economy.UnitCollectionUpkeep=null;
            Assert(!EnginePanelInspector.InspectPanel(moneyView,"economy",null).Contains("UnitemizedDifference="),
                "Missing costs must suppress the difference.");

            // (c) #638: AssetBundleParser humanizes ResourceTypeAccessCount accurately as Distinct Resource Type (NOT stacked copies)
            string? gzDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_ArtificialWonder_Era3_GreatZimbabwe", 500);
            Assert(!string.IsNullOrWhiteSpace(gzDesc) &&
                   gzDesc.Contains("Distinct Resource Type (types with >=1 access, NOT stacked copies)"),
                $"#638 Great Zimbabwe description must clarify ResourceTypeAccessCount = Distinct Resource Type (not stacked copies). Got: '{gzDesc}'");

            // (d) #639: Pre-claim Wonder terrain check returns HasMatchingOwnHex=True when empty hexes are merely queued or built with replaceable Quarters (never false negative on fully-developed cities!), AND map_city EngineNetDelta always shows explicit Stab:0 when net stability delta is 0
            var wView = BuildBaseEra1View();
            int w = wView.Meta.WorldWidth > 0 ? wView.Meta.WorldWidth : 76;
            wView.Meta.WorldWidth = w;
            wView.Meta.WorldHeight = 40;
            wView.Settlements[0].SettlementGuid = 2184;
            wView.Settlements[0].Name = "Lakamha'";
            wView.Settlements[0].MainTerritoryIndex = 37;
            wView.Settlements[0].AttachedTerritoryIndices = new() { 37 };
            wView.Settlements[0].TileIndex = 19 * w + 40;
            wView.Settlements[0].Column = 40;
            wView.Settlements[0].Row = 19;
            wView.Settlements[0].Districts = new()
            {
                new() { DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", DistrictType = "Extension", TileIndex = 20 * w + 34, Column = 34, Row = 20, Yields = new() { Industry = 20f } }
            };
            wView.Settlements[0].ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Industry", TargetTileIndex = 28 * w + 43, TargetColumn = 43, TargetRow = 28, ProductionCost = 1000f }
            };
            wView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Base_Science", LocalizedName = "Research Quarter", IsAvailable = true, ProductionCost = 1462f,
                    ValidPlacementTiles = new()
                    {
                        new()
                        {
                            TileIndex = 20 * w + 34, Column = 34, Row = 20, TerritoryIndex = 37, HasExactEngineBreakdown = true,
                            SettlementGain = new() { Industry = -31f, Science = 13f, Stability = 0f },
                            ExploitationGain = new() { Science = 4f },
                            SynergyOnDistrictGain = new() { Science = 9f, Stability = -50f },
                            SynergyOnNeighbourGain = new()
                        }
                    }
                }
            };
            wView.Map.ExploredTerritories = new()
            {
                new() { TerritoryIndex = 37, OwnerEmpireIndex = 0, Name = "Terr37", TotalTileCount = 10 }
            };
            wView.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = 19 * w + 40, Column = 40, Row = 19, TerritoryIndex = 37, IsWater = false, TerrainType = "TerrainType_Plains", NodeFlags = "CanGoThrough, Stoppable", VisibilityState = "LiveVisible" },
                new() { TileIndex = 20 * w + 34, Column = 34, Row = 20, TerritoryIndex = 37, IsWater = false, TerrainType = "TerrainType_Plains", NodeFlags = "CanGoThrough, Stoppable", VisibilityState = "LiveVisible" },
                new() { TileIndex = 28 * w + 43, Column = 43, Row = 28, TerritoryIndex = 37, IsWater = false, TerrainType = "TerrainType_WoodLand", NodeFlags = "CanGoThrough, Stoppable", VisibilityState = "LiveVisible" }
            };
            wView.WondersAndProjects.ArtificialWonders = new()
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era6_EmpireStateBuilding", LocalizedName = "Empire State Building", EraIndex = 6, ClaimedByEmpireIndex = -1, Status = "Unclaimed", ClaimFailureFlags = "ArtificialWonderLockedByEra" }
            };

            string esbPreview = LiveMapDatabase.ExecuteMapCity(wView, "2184", "Extension_ArtificialWonder_Era6_EmpireStateBuilding");
            Assert(esbPreview.Contains("HasMatchingOwnHex=True") &&
                   esbPreview.Contains("`1` currently occupied by removable queued build(s)") &&
                   esbPreview.Contains("`1` replaceable built Quarter hex(es)"),
                $"#639 Empire State Building pre-claim check must report HasMatchingOwnHex=True when queued/replaceable built land hexes exist. Got:\n{esbPreview}");

            string rqPreview = LiveMapDatabase.ExecuteMapCity(wView, "2184", "Extension_Base_Science");
            Assert(rqPreview.Contains("EngineNetDelta: [I:-31, S:+13, Stab:0]"),
                $"#639 map_city EngineNetDelta must explicitly display Stab:0 when net Stability delta is zero. Got:\n{rqPreview}");
        });

        Run("106. Patrol #70 (#640-#641): Builder Star Excludes Repeatable_* Ceremonies & Same-Type Overbuilds + Neutral Unmaxed NextFame Wording (No Hidden EraBase/Delta)", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;

            // (a) #640: [L1.2] & Ch.02 explicitly state Repeatable_* Public Ceremonies add +0 to Builder and same-type overbuilds are forbidden
            Assert(m00.Contains("same-type overbuilds are forbidden by vanilla HUMANKIND [`SameDistrictAlreadyBuilt`]") &&
                   m00.Contains("Public Ceremonies [`Repeatable_*`], Infrastructures & Units add `+0`") &&
                   m02.Contains("add **`+0`** to the `Builder` Era Star"),
                "#640 Builder Era Star manual rules must explicitly exclude Repeatable_* Public Ceremonies and same-type overbuilds.");

            // (b) #641: [L2.3] Era Star Categories softens blanket 'earnable now' phrasing to neutral active current-Era tier wording without exposing hidden EraBase/EraDelta
            var v70 = BuildBaseEra1View();
            v70.EraAndCulture.CurrentEraIndex = 5;
            v70.EraAndCulture.EraStars = new()
            {
                new() { DefinitionName = "Deed_EraStar_Merchant", Orientation = "Merchant", UnlockedLevel = 0, MaxLevel = 3, CurrentScore = 14144f, NextThreshold = 74255f, FameReward = 110f }
            };
            var (prompt70, _) = TurnPromptAssembler.Assemble(v70, manuals);
            Assert(prompt70.Contains("every unmaxed `NextFame` is an active current-Era tier reward (not a placeholder — actual reachability depends on your empire's progress before match end)") &&
                   !prompt70.Contains("every unmaxed `NextFame` is real & earnable now"),
                $"#641 [L2.3] Era Star Categories header must replace blanket 'earnable now' claim with neutral wording.\nPrompt:\n{prompt70}");
        });

        Run("107. Patrol #71 (#642-#646): Same-Turn Repeal->Re-Enact Civic Target Unlock, State Atheism Auto-Cancel & Reversed Ideology Shift Warning + Additive FameGainBonus, Buyout Fame/Influence Reward Echo & research_queue(op='move')", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #642: Calling repeal_civic clears enact_civic:<civic> from SucceededOnceTargets so same-turn enact->repeal->re-enact works
            var ctx = new ToolSessionContext(0, 325, null!, null!, null!, null!);
            var enactSpec = TurnToolCatalog.AllSpecs["enact_civic"];
            var repealSpec = TurnToolCatalog.AllSpecs["repeal_civic"];
            string enKey = ToolSessionContext.BuildTargetScopeKey(enactSpec, new() { ["civic"] = "Civics_Economy04", ["choice"] = "0" });
            string rpKey = ToolSessionContext.BuildTargetScopeKey(repealSpec, new() { ["civic"] = "Civics_Economy04" });
            ctx.MarkCardinalitySuccess(enactSpec, enKey, "enact_civic");
            Assert(ctx.SucceededOnceTargets.Contains("enact_civic:Civics_Economy04"), "#642 enact_civic key should be recorded initially.");
            ctx.MarkCardinalitySuccess(repealSpec, rpKey, "cancel_civic");
            Assert(!ctx.SucceededOnceTargets.Contains("enact_civic:Civics_Economy04") &&
                   ctx.SucceededOnceTargets.Contains("repeal_civic:Civics_Economy04"),
                "#642 repeal_civic must clear enact_civic:Civics_Economy04 so same-turn alternative choice enactment is allowed.");

            // (b) #643: Civics_Religion06_Choice02 (State Atheism) warns about auto-cancelling enacted Civics_Religion01..05 and reversing their ideology shifts, and FameGainBonus clarifies additive stacking
            var civView = BuildBaseEra1View();
            civView.Economy.InfluenceStock = 5000f;
            civView.CultureAndCivics.EnactCivicInfluenceCost = 1388f;
            civView.CultureAndCivics.CanAffordEnactCivic = true;
            civView.CultureAndCivics.Civics = new()
            {
                new()
                {
                    DefinitionName = "Civics_Religion01", LocalizedName = "Religious Rites", Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion01_Choice01", LocalizedActiveChoiceName = "Communal Rites",
                    Choices = new() { new() { ChoiceIndex = 0, Name = "Civics_Religion01_Choice01", LocalizedName = "Communal Rites", IdeologicalShift = "Economic -3" } }
                },
                new()
                {
                    DefinitionName = "Civics_Religion04", LocalizedName = "Religious Minorities", Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion04_Choice02", LocalizedActiveChoiceName = "Untaxed Minorities",
                    Choices = new() { new() { ChoiceIndex = 1, Name = "Civics_Religion04_Choice02", LocalizedName = "Untaxed Minorities", IdeologicalShift = "Order -5" } }
                },
                new()
                {
                    DefinitionName = "Civics_Religion06", LocalizedName = "Irreligion", Status = "Available", CanEnactNow = true,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism", IdeologicalShift = "Social +6" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism", IdeologicalShift = "Order +6" }
                    }
                }
            };
            string civPanel = EnginePanelInspector.InspectPanel(civView, "civics", null);
            var (civPrompt, _) = TurnPromptAssembler.Assemble(civView, manuals);
            string m05 = manuals.ReadChapter("05")?.MarkdownContent ?? string.Empty;
            Assert(civPanel.Contains("AUTO-CANCELS 2 ENACTED RELIGIOUS CIVIC(S)") &&
                   civPanel.Contains("reverses `Economic -3` -> **`Economic +3`**") &&
                   civPanel.Contains("reverses `Order -5` -> **`Order +5`**") &&
                   civPanel.Contains("FameGainBonus (additive percentage points") &&
                   civPrompt.Contains("AUTO-CANCELS 2 ENACTED RELIGIOUS CIVIC(S)") &&
                   m05.Contains("auto-cancels all enacted `Civics_Religion01..05`") &&
                   m05.Contains("additive percentage points"),
                $"#643 State Atheism auto-cancel warning & additive FameGainBonus missing.\nCivicsPanel:\n{civPanel}");

            // (c) #644: buyout_construction diff echoes immediate Fame, Influence & City Yield rewards (e.g. Wondrous Luxury Manufactory +50 Fame, +5 Inf, +30 Stab)
            var bBefore = BuildBaseEra1View();
            bBefore.Meta.OwnFame = 9110f;
            bBefore.Economy.MoneyStock = 4000f;
            bBefore.Economy.InfluenceNet = 400f;
            bBefore.Settlements[0].SettlementGuid = 2184;
            bBefore.Settlements[0].Name = "Lakamha'";
            bBefore.Settlements[0].StabilityTarget = 70f;
            bBefore.Settlements[0].Yields = new() { Industry = 700f, Money = 120f, Science = 730f, Influence = 100f };
            bBefore.Settlements[0].ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Wondrous_Resource17", LocalizedName = "Ebony Manufactory", BuyoutMoneyCost = 1200f, TargetTileIndex = 33 * 76 + 43, TargetColumn = 43, TargetRow = 33 }
            };
            var bAfter = BuildBaseEra1View();
            bAfter.Meta.OwnFame = 9160f;
            bAfter.Economy.MoneyStock = 2800f;
            bAfter.Economy.InfluenceNet = 405f;
            bAfter.Settlements[0].SettlementGuid = 2184;
            bAfter.Settlements[0].Name = "Lakamha'";
            bAfter.Settlements[0].StabilityTarget = 100f;
            bAfter.Settlements[0].Yields = new() { Industry = 740f, Money = 120f, Science = 730f, Influence = 105f };
            bAfter.Settlements[0].ConstructionQueue = new();
            var (bOk, bMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2,
                new GameActionCommandDto { ActionId = "b644", ActionType = "buyout_construction", Parameters = new() { ["settlementGuid"] = "2184", ["constructionIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                bBefore,
                bAfter);
            Assert(bOk &&
                   bMsg.Contains("EmpireRewards: [Fame=`9110 -> 9160` (`+50`), InfNet=`+400.0 -> +405.0/t`]") &&
                   bMsg.Contains("Inf=`100 -> 105/t`") &&
                   bMsg.Contains("StabilityTarget=`70% -> 100%`"),
                $"#644 buyout_construction diff must echo Empire Fame/Influence and City Influence/Stability rewards. Got: {bMsg}");

            // (d) #646. One native move must respect all its prerequisites.
            string rqSchema = System.Text.Json.JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["research_queue"].OpenAiDefinition);
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            var rqView = BuildBaseEra1View();
            rqView.Technology.Queue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Tech_A", LocalizedName = "Tech A", Cost = 1000f },
                new() { QueueIndex = 1, DefinitionName = "Tech_B", LocalizedName = "Tech B", Cost = 1200f },
                new() { QueueIndex = 2, DefinitionName = "Tech_C", LocalizedName = "Tech C", Cost = 800f }
            };
            rqView.Technology.AllTechnologies = new()
            {
                new() { DefinitionName = "Tech_A", LocalizedName = "Tech A", State = "Available", Prerequisites = new() },
                new() { DefinitionName = "Tech_B", LocalizedName = "Tech B", State = "Locked", Prerequisites = new() { "Tech_A" } },
                new() { DefinitionName = "Tech_C", LocalizedName = "Tech C", State = "Available", Prerequisites = new() }
            };
            string? badOrderErr = EditableQueueToolHandler.ValidateResearchQueueMove(rqView, 1, 0);
            string? goodOrderErr = EditableQueueToolHandler.ValidateResearchQueueMove(rqView, 2, 0);
            Assert(rqSchema.Contains("\"move\"") &&
                   !rqSchema.Contains("\"order\"") && !rqSchema.Contains("\"reorder\"") &&
                   m00.Contains("`move`") &&
                   badOrderErr != null && badOrderErr.Contains("PrerequisiteOrderBlocked") &&
                   goodOrderErr == null,
                $"#646 research_queue op='move' schema or prerequisite validation failed. bad='{badOrderErr}', good='{goodOrderErr}'");
        });

        Run("108. Patrol #72 (#647-#648): [L1.5] Native OrderMoveConstructionInConstructionQueue Clarity & [L2.3]/[L1.2]/Ch.01 Pre-Multiplied NextFame = TierBase * (1 + FameGainBonus)", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m00 = manuals.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty;

            var v72 = BuildBaseEra1View();
            v72.EraAndCulture.CurrentEraIndex = 5;
            v72.Meta.FameGainBonus = 0.2f;
            v72.EraAndCulture.EraStars = new()
            {
                new() { DefinitionName = "Deed_EraStar_Scientist", Orientation = "Scientist", UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 44f, NextThreshold = 52f, FameReward = 240f }
            };
            var (prompt72, _) = TurnPromptAssembler.Assemble(v72, manuals);

            Assert(m00.Contains("via native `OrderMoveConstructionInConstructionQueue`") &&
                   m00.Contains("already multiplied by `(1 + FameGainBonus)`") &&
                   m01.Contains("already pre-multiplied by `(1 + FameGainBonus)`") &&
                   prompt72.Contains("already multiplied by `(1 + FameGainBonus)`") &&
                   prompt72.Contains("then `x (1 + FameGainBonus)`"),
                $"#647/#648 native reorder clarity or pre-multiplied NextFame legend missing.\nPrompt:\n{prompt72}");
        });

        Run("109. Patrol #73 (#649-#653): No-Overflow Queue ETA Labels, Exact PopCap Workplace Sum Legend, Humanized Effect_Civics_* Breakdowns + Scope Manual, PopulationGain Turn-Start Deficit Reconciliation & Starvation Shed Order", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var v73 = BuildBaseEra1View();
            v73.Settlements[0].SettlementGuid = 1930;
            v73.Settlements[0].Name = "Carthage";
            v73.Settlements[0].Column = 67;
            v73.Settlements[0].Row = 3;
            v73.Settlements[0].Population = 42f;
            v73.Settlements[0].PopulationLimit = 35f;
            v73.Settlements[0].GrowthNet = -7.9f;
            v73.Settlements[0].Yields = new() { Industry = 299.3f };
            v73.Settlements[0].ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", ProductionCost = 344f, InvestedProduction = 170f, TurnsRemainingEstimate = 1f }
            };
            v73.Settlements[0].StabilityBreakdown = new()
            {
                new() { Label = "Effect_Civics_Government02_Choice02", Gain = 25f },
                new() { Label = "Effect_Civics_Economy03_Choice02", Gain = -47f }
            };
            v73.Meta.Turn = 330; // Match the notification's observation turn.
            v73.EventsAndNotifications.RecentNotifications = new()
            {
                new()
                {
                    Turn = 330, Category = "PopulationGain",
                    Summary = "PopulationGain [PopulationGain=1, EntityName={UniqueName=Settlement 1930}, SettlementPosition=(67,3#295)]"
                }
            };

            var (p73, _) = TurnPromptAssembler.Assemble(v73, manuals);
            string timeline73 = EditableQueueToolHandler.FormatLiveCityQueueTimeline(v73.Settlements[0], v73);
            string m02 = manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            string m05 = manuals.ReadChapter("05")?.MarkdownContent ?? string.Empty;

            // (a) #649: No-overflow ETA disclosure in [L2.4] legend & FormatLiveCityQueueTimeline
            Assert(p73.Contains("independent **no-overflow** estimates") &&
                   timeline73.Contains("independent no-overflow estimates"),
                $"#649 no-overflow queue ETA label missing.\nTimeline:\n{timeline73}");

            // (b) #650 & #653: [L2.4] PopCap exact FIMS Workplace MaxSlots sum & starvation shed order (over-cap first, then lowest-priority specialist)
            Assert(p73.Contains("exact sum of FIMS specialist Workplace `MaxSlots`") &&
                   p73.Contains("shedding **over-cap citizens first** [`0` specialist loss], then lowest-priority specialist") &&
                   m02.Contains("**Starvation shed order**: over-cap citizens (`Pop > PopCap`) are always shed **first**"),
                $"#650/#653 PopCap workplace sum or starvation shed order missing.\nPrompt:\n{p73}");

            // (c) #651: Breakdown humanizes Effect_Civics_* to official choice title + Ch.05 documents civic path-scope convention
            string lblGov = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Civics_Government02_Choice02");
            string lblEco = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Civics_Economy03_Choice02");
            Assert(lblGov.Contains("(Effect_Civics_Government02_Choice02)") &&
                   lblGov != "Effect_Civics_Government02_Choice02" &&
                   lblEco.Contains("(Effect_Civics_Economy03_Choice02)") &&
                   lblEco != "Effect_Civics_Economy03_Choice02" &&
                   m05.Contains("Civic Effect Path-Scope Convention"),
                $"#651 Effect_Civics_* humanization or Ch.05 scope convention failed. lblGov='{lblGov}', lblEco='{lblEco}'");

            // (d) #652: PopulationGain with UniqueName=Settlement 1930 resolves Carthage @ (67,3) AND explains turn-start spawn + live negative GrowthNet
            Assert(p73.Contains("UniqueName=Settlement 1930 (Carthage @ (67,3))") &&
                   p73.Contains("Turn-Start Spawn + Live Deficit") &&
                   p73.Contains("-7.9/t"),
                $"#652 PopulationGain turn-start spawn + live deficit enrichment failed.\nPrompt:\n{p73}");
        });

        Run("110. Patrol #74 (#654-#655): Single/Anchor City EventAnchor Suppresses Contradictory Multi-City Note & resolve_event Diff Echoes cityId + Per-City Science/Money/GrowthNet Deltas", () =>
        {
            // (a) #655: Event 4691 (NarrativeEvent_Regular82, Single/Anchor City) suppresses contradictory "may apply to all matching/empire Cities" warning
            var evSingle = BuildBaseEra1View();
            evSingle.Settlements[0].SettlementGuid = 790;
            evSingle.Settlements[0].Name = "Harappa";
            evSingle.Settlements[0].Column = 34;
            evSingle.Settlements[0].Row = 16;
            evSingle.Settlements[0].Yields = new() { Industry = 375.8f, Science = 439.5f };
            evSingle.EventsAndNotifications.PendingNarrativeEvents = new()
            {
                new()
                {
                    EventGuid = 4691, DefinitionName = "NarrativeEvent_Regular82", Title = "In the Land of the Blind",
                    TargetEntityGuid = 790, TargetColumn = 34, TargetRow = 16, LocalizationArgs = new() { "Harappa" },
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Title = "Found", IsAvailable = true, EffectLines = new() { "Status:Status_City_PublicWorks03 for 10t" } },
                        new() { ChoiceIndex = 1, Title = "Refuse", IsAvailable = true, EffectLines = new() }
                    }
                }
            };
            var singleItems = MandatoryDecisionService.EvaluateAll(evSingle);
            var neSingle = singleItems.FirstOrDefault(x => x.Category == "NarrativeEvent");
            Assert(neSingle != null &&
                   neSingle.ShortPromptLine.Contains("[Scope: Single/Anchor City]") &&
                   neSingle.ShortPromptLine.Contains("see exact `[Scope: Single/Anchor City]` per option below") &&
                   !neSingle.ShortPromptLine.Contains("may apply to all matching/empire Cities"),
                $"#655 Single/Anchor City event must suppress contradictory multi-city boilerplate. Got:\n{neSingle?.ShortPromptLine}");

            // (b) #655: resolve_event diff includes explicit cityId + per-city Industry/Science/Stability deltas
            var evSingleAfter = BuildBaseEra1View();
            evSingleAfter.Settlements[0].SettlementGuid = 790;
            evSingleAfter.Settlements[0].Name = "Harappa";
            evSingleAfter.Settlements[0].Column = 34;
            evSingleAfter.Settlements[0].Row = 16;
            evSingleAfter.Settlements[0].Yields = new() { Industry = 404.6f, Science = 469.5f };
            evSingleAfter.Settlements[0].ActiveStatuses = new()
            {
                new() { DefinitionName = "Status_City_PublicWorks03", RemainingTurns = 10 }
            };
            var (ok, msg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                3,
                new GameActionCommandDto { ActionId = "ev655", ActionType = "choose_narrative_event", Parameters = new() { ["eventGuid"] = "4691", ["choiceIndex"] = "0" } },
                new GameActionResultDto { Succeeded = true },
                evSingle,
                evSingleAfter);
            Assert(ok &&
                   msg.Contains("Harappa(cityId=790).Industry=`+375.8 -> +404.6/t`") &&
                   msg.Contains("Harappa(cityId=790).Science=`+439.5 -> +469.5/t`") &&
                   msg.Contains("`Status_City_PublicWorks03` (10t) on [Harappa(cityId=790)"),
                $"#655 resolve_event diff must include cityId & per-city yield deltas. Got: {msg}");
        });

        Run("111. Patrol #75 (#656-#661): [L2.8]/[L1.5] ActiveWonderSlot, save_notes FIFO 40/40 Eviction Docs, Civics_Culture05 Territory Scope, Slow-Drain FOOD DEFICIT (>25t) vs STARVING & Live Catch-Up Status", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #657: ActiveWonderSlot=1/1 free vs 0/1 free in [L2.8] + [L1.5] max-1-active-Wonder note
            var wFree = BuildBaseEra1View();
            var (pFree, _) = TurnPromptAssembler.Assemble(wFree, manuals);
            Assert(pFree.Contains("ActiveWonderSlot=`1/1 free`") &&
                   pFree.Contains("1 active (`Claimed` or `InConstruction`) Cultural Wonder at a time"),
                $"#657 [L2.8] ActiveWonderSlot=1/1 free or [L1.5] rule missing.\nPrompt:\n{pFree}");

            var wBusy = BuildBaseEra1View();
            wBusy.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era5_BigBen",
                LocalizedName = "Big Ben",
                ClaimedByEmpireIndex = wBusy.Meta.EmpireIndex,
                Status = "InConstruction"
            });
            var (pBusy, _) = TurnPromptAssembler.Assemble(wBusy, manuals);
            Assert(pBusy.Contains("ActiveWonderSlot=`0/1 free` (occupied by `Big Ben` [`InConstruction`]"),
                $"#657 [L2.8] ActiveWonderSlot=0/1 free failed.\nPrompt:\n{pBusy}");

            // (b) #658: save_notes pinMilestone 40/40 FIFO auto-eviction documented in [L4.5] + schema & verified behaviorally
            string tmpRunDir = Path.Combine(Path.GetTempPath(), $"hk_patrol75_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpRunDir);
            EmpireStrategicNotebookDto nb = new();
            try
            {
                for (int i = 1; i <= 41; i++)
                    nb = EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                        tmpRunDir, wFree, turn: 300 + i, pinMilestone: $"Milestone #{i}").Notebook;
            }
            finally
            {
                string memSub = Path.Combine(tmpRunDir, "memory");
                if (Directory.Exists(memSub))
                {
                    foreach (var f in Directory.GetFiles(memSub)) File.Delete(f);
                    Directory.Delete(memSub);
                }
                foreach (var f in Directory.GetFiles(tmpRunDir)) File.Delete(f);
                if (Directory.Exists(tmpRunDir)) Directory.Delete(tmpRunDir);
            }
            string renderedNb = EmpireStrategicMemoryStore.RenderForPrompt(nb);
            TurnToolCatalog.TryGetSpec("save_notes", out var saveNotesSpec);
            string saveNotesSchema = saveNotesSpec != null ? System.Text.Json.JsonSerializer.Serialize(saveNotesSpec.OpenAiDefinition) : "";
            Assert(nb.PinnedMilestones.Count == 40 &&
                   !nb.PinnedMilestones.Any(p => p.EndsWith("Milestone #1")) &&
                   nb.PinnedMilestones.Last().Contains("Milestone #41") &&
                   renderedNb.Contains("FIFO rolling cap: adding a new pin at `40/40` automatically evicts the oldest entry") &&
                   saveNotesSchema.Contains("40-slot FIFO rolling cap; adding at 40/40 auto-evicts oldest"),
                $"#658 FIFO pinMilestone eviction or documentation failed.\nSchema: {saveNotesSchema}\nNb:\n{renderedNb}");

            // (c) #659: Civics_Culture05 humanizes Settlements/Region/Territories -> each City Territory (Main + Attached) & TerritoryCount
            string? c05Choice1 = OfficialEnglishLocalization.ResolveOfficialDescription("Effect_Civics_Culture05_Choice02", 300);
            string? c05Choice0 = OfficialEnglishLocalization.ResolveOfficialDescription("Effect_Civics_Culture05_Choice01", 300);
            Assert(!string.IsNullOrWhiteSpace(c05Choice1) &&
                   c05Choice1.Contains("each City Territory (Main + Attached)") &&
                   c05Choice1.Contains("City TerritoryCount (Main + Attached)") &&
                   !c05Choice1.Contains("Settlements/Region/Territories") &&
                   !string.IsNullOrWhiteSpace(c05Choice0) &&
                   c05Choice0.Contains("Culturally Controlled Territory"),
                $"#659 Civics_Culture05 territory scope humanization failed.\nChoice0: {c05Choice0}\nChoice1: {c05Choice1}");

            // (d) #660: Slow-drain city (GrowthStock=99.2/100, GrowthNet=-0.1/t => ~993t) uses FOOD DEFICIT instead of STARVING / LOSING POP
            var slowDrain = BuildBaseEra1View();
            slowDrain.Settlements[0].SettlementGuid = 4141;
            slowDrain.Settlements[0].Name = "Agra";
            slowDrain.Settlements[0].Population = 11;
            slowDrain.Settlements[0].PopulationLimit = 16;
            slowDrain.Settlements[0].GrowthStock = 99.2f;
            slowDrain.Settlements[0].GrowthLimit = 100f;
            slowDrain.Settlements[0].GrowthNet = -0.1f;
            var (pSlow, _) = TurnPromptAssembler.Assemble(slowDrain, manuals);
            string panelSlow = EnginePanelInspector.InspectPanel(slowDrain, "cities", "4141");
            Assert(pSlow.Contains("**FOOD DEFICIT** (~`993`t to `-1` Pop loss; wraps GrowthStock `+100`)") &&
                   !pSlow.Contains("**STARVING / LOSING POP**") &&
                   panelSlow.Contains("[**FOOD DEFICIT (~993t)**]") &&
                   !panelSlow.Contains("[**STARVING / LOSING POP**]"),
                $"#660 slow-drain FOOD DEFICIT label failed.\nPrompt:\n{pSlow}\nPanel:\n{panelSlow}");

            // (e) #661: Competitive Spirit live inactive vs active status when 0 catch-up stars held
            var cuView = BuildBaseEra1View();
            cuView.EraAndCulture.CurrentEraIndex = 5;
            cuView.EraAndCulture.EraStarsEarned = 5;
            cuView.EraAndCulture.EraStarsRequired = 7;
            cuView.EraAndCulture.IsNextEraUnlocked = false;
            cuView.EraAndCulture.EraStars = new()
            {
                new() { DefinitionName = "Fame_EraStar_Builder", Orientation = "Builder", UnlockedLevel = 3, MaxLevel = 3, CurrentScore = 174f, IsLocked = true },
                new() { DefinitionName = "Fame_EraStar_Scientist", Orientation = "Scientist", UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 46f, NextThreshold = 50f, FameReward = 240f },
                new() { DefinitionName = "Fame_EraStar_Cultural", Orientation = "Cultural", UnlockedLevel = 1, MaxLevel = 3, CurrentScore = 72018f, NextThreshold = 105140f, FameReward = 240f }
            };
            cuView.Meta.KnownFameStandings = new()
            {
                new() { EmpireIndex = 0, EmpireName = "Ming", EraIndex = 5, Fame = 13828f, IsAlive = true, IsSelf = false, Rank = 0 },
                new() { EmpireIndex = 2, EmpireName = "Khmer", EraIndex = 5, Fame = 9410f, IsAlive = true, IsSelf = true, Rank = 1 }
            };
            cuView.Meta.EmpireInfo.EraStarCatchupInfos = new();
            Assert(EnginePanelInspector.InspectPanel(cuView, "cultures", null).Contains("rate unknown"),
                "Partial standings cannot establish the global catch-up rate.");
            var bar = new EraStarCatchupInfoDto { Level = 0, Score = 7, Threshold = 31, PointsPerTurn = 0 };
            cuView.Meta.EmpireInfo.EraStarCatchupInfos.Add(bar);
            var (pCuInactive, _) = TurnPromptAssembler.Assemble(cuView, manuals);
            var cPanelInactive = EnginePanelInspector.InspectPanel(cuView, "cultures", null);
            Assert(pCuInactive.Contains("CatchUp=`0` held — inactive, points=0/t") &&
                   cPanelInactive.Contains("inactive, points=0/t, score=7/31"), "#661 show a measured zero.");

            cuView.Meta.KnownFameStandings[0].EraIndex = 6;
            Assert(EnginePanelInspector.InspectPanel(cuView, "cultures", null).Contains("inactive, points=0/t"),
                "A known higher era alone cannot change an observed zero.");
            bar.PointsPerTurn = 2.75f;
            var (pCuActive, _) = TurnPromptAssembler.Assemble(cuView, manuals);
            string cPanelActive = EnginePanelInspector.InspectPanel(cuView, "cultures", null);
            Assert(pCuActive.Contains("CatchUp=`0` held — active, points=2.75/t") &&
                   cPanelActive.Contains("active, points=2.75/t, score=7/31"), "#661 show current catch-up progress.");
        });

        Run("112. Patrol #76 (#662-#667): [L2.9] OneTimePrice Trade Clarity, v0.5.10 Luxury Supremacy & Infrastructure EngineGain Parity, Buildable Wondrous Manufactories Fix, Civics_Society04 Scope & Repeatable_* Status/Duration", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #662: [L2.9] External Trade uses OneTimePrice= + explicit one-time vs per-distinct-type link upkeep legend
            var trView = BuildBaseEra1View();
            trView.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Ming", DiplomaticState = "Alliance",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None", IsLuxuryTradeAllowed = true, CurrentUpkeep = 117.1f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource12", ResourceName = "Luxury12", LocalizedName = "Sage", AvailableCount = 4, PurchasedCount = 4, MoneyCost = 34f, IncreaseTradeFailures = "NoMoreResourcesToBuy" }
                        }
                    }
                }
            };
            var (trPrompt, _) = TurnPromptAssembler.Assemble(trView, manuals);
            Assert(trPrompt.Contains("OneTimePrice=34") &&
                   trPrompt.Contains("OneTimePrice=instant per-copy fee") &&
                   trPrompt.Contains("CurrentUpkeep=partner link upkeep per turn") &&
                   trPrompt.Contains("op=buy") && trPrompt.Contains("TOTAL count") &&
                   trPrompt.Contains("Bought and Received can differ") &&
                   trPrompt.Contains("ForecastLinkUpkeep"),
                $"#662 [L2.9] OneTimePrice trade clarity failed.\nPrompt:\n{trPrompt}");

            // (b) #663: view_panel(economy) displays Luxury Supremacy ratio (Own/Needed of Global) + Wondrous Manufactory effects
            var ecoView = BuildBaseEra1View();
            ecoView.Economy.Resources = new()
            {
                new()
                {
                    Name = "Luxury13", LocalizedName = "Coffee", IsStrategic = false, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true,
                    TotalAccessCount = 3f, DepositsInOwnTerritories = 2, ExtractedInOwnTerritories = 2,
                    MapResourceName = "Resource13", WondrousDefinitionName = "Extension_Wondrous_Resource13",
                    ProducedAccessCount = 2, WorldTotalDepositsCount = 5, SupremacyRequiredCount = 3,
                    WondrousOwnerEmpireIndex = -1, WondrousTechnologyResearched = true
                },
                new()
                {
                    Name = "Luxury25", LocalizedName = "Gold", IsStrategic = false, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true,
                    TotalAccessCount = 4f, DepositsInOwnTerritories = 3, ExtractedInOwnTerritories = 3,
                    MapResourceName = "Resource25", WondrousDefinitionName = "Extension_Wondrous_Resource25",
                    ProducedAccessCount = 3, WorldTotalDepositsCount = 4, SupremacyRequiredCount = 2,
                    WondrousOwnerEmpireIndex = ecoView.Meta.EmpireIndex, WondrousTechnologyResearched = true
                }
            };
            string ecoPanel = EnginePanelInspector.InspectPanel(ecoView, "economy", null);
            Assert(ecoPanel.Contains("Supremacy=`2/3` (recorded, world access units=`5`)") &&
                   ecoPanel.Contains("Manufactory (`Extension_Wondrous_Resource13`):") &&
                   ecoPanel.Contains("WondrousManufactory=`OWNED BY YOU` (`Extension_Wondrous_Resource25`)"),
                $"#663 Economy panel Luxury Supremacy & Wondrous effect failed.\nPanel:\n{ecoPanel}");

            // (c) #664 + #665 + #667: Infrastructure EngineGain, buildable Extension_Wondrous_Resource13 with empty ValidPlacementTiles, and Repeatable_* effects/durations
            var cityView = BuildBaseEra1View();
            cityView.Meta.WorldWidth = 76;
            cityView.Settlements[0].SettlementGuid = 815;
            cityView.Settlements[0].Name = "Memphis";
            cityView.Settlements[0].MainTerritoryIndex = 36;
            cityView.Settlements[0].AttachedTerritoryIndices = new() { 36 };
            cityView.Settlements[0].IsAbleToProduce = true;
            int coffeeTile = 21 * 76 + 33;
            cityView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury13", HasAppeared = true });
            cityView.Settlements[0].Districts = new()
            {
                new() { DefinitionName = "Extension_Base_Luxury", LocalizedName = "Artisans Quarter", DistrictType = "Extension", TileIndex = coffeeTile, Column = 33, Row = 21 }
            };
            cityView.Map.ExploredTerritories = new()
            {
                new()
                {
                    TerritoryIndex = 36, Name = "MemphisTerr", OwnerEmpireIndex = cityView.Meta.EmpireIndex,
                    ExploredResourceDeposits = new()
                    {
                        new() { DepositIndex = 1, ResourceName = "Resource13", LocalizedResourceName = "Coffee", TileIndex = coffeeTile, Column = 33, Row = 21, TerritoryIndex = 36, HasExtractor = true }
                    }
                }
            };
            cityView.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = coffeeTile, Column = 33, Row = 21, TerritoryIndex = 36, VisibilityState = "LiveVisible", ResourceDepositName = "Resource13", DistrictName = "Extension_Base_Luxury" }
            };
            cityView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Wondrous_Resource13", LocalizedName = "Coffee Manufactory", Category = "ExtensionDistrict",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 135f, ExactTurnsToBuild = 1,
                    ValidPlacementTiles = new() // Empty because Artisans Quarter already sits on deposit hex!
                },
                new()
                {
                    DefinitionName = "Infrastructure_Food_Family03_01", LocalizedName = "Flood Irrigation", Category = "SettlementImprovement",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 240f, ExactTurnsToBuild = 1,
                    ImmediateCityGainLines = new()
                    {
                        new() { Label = "GrowthNet", Gain = 6f },
                        new() { Label = "StabilityTarget", Gain = 10f }
                    }
                },
                new()
                {
                    DefinitionName = "Repeatable_Culture", LocalizedName = "Festival", Category = "Repeatable",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 2000f, ExactTurnsToBuild = 2
                },
                new()
                {
                    DefinitionName = "Repeatable_Food", LocalizedName = "Feast", Category = "Repeatable",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 1000f, ExactTurnsToBuild = 1
                },
                new()
                {
                    DefinitionName = "Repeatable_PublicOrder", LocalizedName = "Games", Category = "Repeatable",
                    IsAvailable = true, FailureFlags = "None", ProductionCost = 1000f, ExactTurnsToBuild = 1
                }
            };

            string cPanel = EnginePanelInspector.InspectPanel(cityView, "cities", "815");
            string mcWondrous = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Extension_Wondrous_Resource13");
            string mcInfra = LiveMapDatabase.ExecuteMapCity(cityView, "815", "Infrastructure_Food_Family03_01");
            Assert(cPanel.Contains("Extension_Wondrous_Resource13") &&
                   cPanel.Contains("(33,21)[Terr#36") &&
                   mcWondrous.Contains("(33,21)") &&
                   mcWondrous.Contains("ReplacesBuilt:Artisans Quarter"),
                $"#665 buildable Wondrous Luxury Manufactory must appear in cities panel & map_city.\nPanel:\n{cPanel}\nMapCity:\n{mcWondrous}");
            Assert(cPanel.Contains("EngineGain=`+6 Food, +10 Stability`") &&
                   mcInfra.Contains("EngineGain=`+6 Food, +10 Stability`"),
                $"#664 Infrastructure EngineGain preview failed.\nPanel:\n{cPanel}\nMapCity:\n{mcInfra}");
            Assert(cPanel.Contains("Status_City_RepeatableCulture") &&
                   cPanel.Contains("(10t)") &&
                   cPanel.Contains("Status_City_RepeatableFood") &&
                   cPanel.Contains("Status_City_RepeatablePublicOrder") &&
                   cPanel.Contains("+0` Builder Era Star"),
                $"#667 Public Ceremonies (Repeatable_*) status/duration/effect display failed.\nPanel:\n{cPanel}");

            // (d) #666: Civics_Society04 workplace slot & per-district path humanization
            string? soc04c1 = OfficialEnglishLocalization.ResolveOfficialDescription("Effect_Civics_Society04_Choice02", 260);
            Assert(!string.IsNullOrWhiteSpace(soc04c1) &&
                   soc04c1.Contains("Industry Workplace Slot (Worker slot)") &&
                   soc04c1.Contains("each matching District in each City") &&
                   !soc04c1.Contains("Cities/Districts/Settlement"),
                $"#666 Civics_Society04 scope humanization failed. Got: {soc04c1}");
        });

        Run("113. Patrol #77 (#668-#673): ActiveMode CityEligibility SlotHeldByOtherCity, Diplomacy PurchaseCost per copy, Wondrous Supremacy WorldTotal Clarity, map_city CatalogReason=TechLocked/Unknown & Cities Panel Overbuild Exclusion Notice", () =>
        {
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));

            // (a) #668: Builder Land Raiser active on city 3754 clarifies 805:ActionAlreadyPerformed -> SlotHeldByOtherCity
            var affView = BuildBaseEra1View();
            affView.EraAndCulture.AffinityOrientation = "Builder";
            affView.Settlements[0].SettlementGuid = 805;
            affView.Settlements[0].Name = "Babylon";
            affView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City", IsAbleToProduce = true, IndustryModeActive = true, CityFlags = "IndustryMode"
            });
            affView.EraAndCulture.AffinityStatus = new()
            {
                ["IsToggledOn"] = "True",
                ["ActiveTurnsRemaining"] = "4",
                ["CooldownTurns"] = "10",
                ["CooldownDuration"] = "10",
                ["CityEligibility"] = "805:ActionAlreadyPerformed; 3754:Ready"
            };
            var (affPrompt, _) = TurnPromptAssembler.Assemble(affView, manuals);
            Assert(affPrompt.Contains("805:SlotHeldByOtherCity(active=cityId:3754; raw=ActionAlreadyPerformed)") &&
                   affPrompt.Contains("3754:Ready[ActiveModeCity—ToggleOFF]"),
                $"#668 CityEligibility SlotHeldByOtherCity failed.\nPrompt:\n{affPrompt}");

            // (b) #669: view_panel(diplomacy) prints 'PurchaseCost=`112` Money (one-time) per copy'
            var dip669 = BuildBaseEra1View();
            dip669.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Ming", DiplomaticState = "Alliance",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", IsStrategicTradeAllowed = true,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource05", ResourceName = "Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, AvailableCount = 12, PurchasedCount = 1, AffordableCount = 11, MoneyCost = 112f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                        }
                    }
                }
            };
            string dipPanel669 = EnginePanelInspector.InspectPanel(dip669, "diplomacy", "0");
            Assert(dipPanel669.Contains("PurchaseCost=`112` Money (one-time) per copy"),
                $"#669 PurchaseCost per copy label failed.\nPanel:\n{dipPanel669}");

            // (c) #670/#672: Wondrous Supremacy lock note prints exact OwnProduced / Required (>=50% of WorldTotal global deposits) and warns cancelling imports never unlocks Supremacy
            var supView = BuildBaseEra1View();
            supView.Economy.Resources = new()
            {
                new() { Name = "Luxury21", LocalizedName = "Incense", IsStrategic = false, ExtractedInOwnTerritories = 3, ProducedAccessCount = 3, TotalAccessCount = 3f, WorldTotalDepositsCount = 7, SupremacyRequiredCount = 4,
                    MapResourceName = "Resource21", WondrousDefinitionName = "Extension_Wondrous_Resource21",
                    HasAppeared = true, ResourceDepositSupremacyRatio = .5f }
            };
            string lockNote = EnginePanelInspector.FormatWondrousSupremacyLockNote("Extension_Wondrous_Resource21", supView);
            Assert(lockNote.Contains("OwnProduced=`3` / Required=`4` (>=50% of `7` world access units") &&
                   lockNote.Contains("cancelling imports never unlocks Supremacy"),
                $"#670/#672 Wondrous Supremacy world-total lock note failed. Got: {lockNote}");

            // (d) #671: map_city(previewItem=...) distinguishes TechLocked vs UnknownDefinition
            var tcView = BuildBaseEra1View();
            tcView.Settlements[0].SettlementGuid = 790;
            tcView.Settlements[0].Name = "Harappa";
            tcView.Technology.AllTechnologies = new()
            {
                new() { DefinitionName = "Technology_Era5_03", LocalizedName = "Steam Engine", EraIndex = 5, State = "InProgress", ExactUnlocks = new() { "Extension_Base_Strategic04" } }
            };
            string mcTechLocked = LiveMapDatabase.ExecuteMapCity(tcView, "790", "Extension_Base_Strategic04", compact: true);
            string mcUnknown = LiveMapDatabase.ExecuteMapCity(tcView, "790", "Extension_NonExistent_Typo999", compact: true);
            Assert(mcTechLocked.Contains("CatalogReason=TechLocked(Steam Engine [Technology_Era5_03], Era 5, State=InProgress)") &&
                   mcUnknown.Contains("CatalogReason=UnknownDefinition"),
                $"#671 map_city CatalogReason classification failed.\nTechLocked:\n{mcTechLocked}\nUnknown:\n{mcUnknown}");

            // (e) #673: view_panel(cities) states free snapshot hexes exclude ReplacesBuilt overbuilds and points to map_city(..., compact=true)
            var obView = BuildBaseEra1View();
            obView.Settlements[0].SettlementGuid = 805;
            obView.Settlements[0].Name = "Babylon";
            obView.Settlements[0].IsAbleToProduce = true;
            obView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "ExtensionDistrict",
                    IsAvailable = true, ProductionCost = 200f, ExactTurnsToBuild = 1,
                    ValidPlacementTiles = new() { new() { TileIndex = 100, Column = 68, Row = 13, TerritoryIndex = 1 } }
                }
            };
            string obPanel = EnginePanelInspector.InspectPanel(obView, "cities", "805");
            Assert(obPanel.Contains("free snapshot hexes only, excludes `ReplacesBuilt` overbuilds; call `map_city(cityId=\"805\", previewItem=\"Extension_Base_Food\", compact=true)`"),
                $"#673 cities panel overbuild exclusion note failed.\nPanel:\n{obPanel}");
        });

        Run("114. Patrol #78 (#674-#675): Wondrous Manufactory [Fame on Build] Priority in [L2.4]/Cities Panel & Research Reorder Per-Index Mismatch Verification + Ahead-Prereq Diagnostics", () =>
        {
            // (a) #674: Buildable Wondrous Luxury Manufactory prioritizes to top of [L2.4] compact summary & shows the engine Fame flag in both [L2.4] and view_panel(cities)
            var wView = BuildBaseEra1View();
            wView.Meta.WorldWidth = 76;
            wView.Settlements[0].SettlementGuid = 805;
            wView.Settlements[0].Name = "Babylon";
            wView.Settlements[0].MainTerritoryIndex = 10;
            wView.Settlements[0].AttachedTerritoryIndices = new() { 10 };
            wView.Settlements[0].IsAbleToProduce = true;
            int sageTile = 12 * 76 + 20;
            wView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury12", HasAppeared = true });
            wView.Map.ExploredTerritories = new()
            {
                new()
                {
                    TerritoryIndex = 10, Name = "BabylonTerr", OwnerEmpireIndex = wView.Meta.EmpireIndex,
                    ExploredResourceDeposits = new()
                    {
                        new() { DepositIndex = 1, ResourceName = "Resource12", LocalizedResourceName = "Sage", TileIndex = sageTile, Column = 20, Row = 12, TerritoryIndex = 10, HasExtractor = true }
                    }
                }
            };
            wView.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = sageTile, Column = 20, Row = 12, TerritoryIndex = 10, VisibilityState = "LiveVisible", ResourceDepositName = "Resource12" }
            };
            // Push 9 standard districts before Sage Manufactory to verify Wondrous prioritizes ahead of Take(8)
            wView.Settlements[0].AvailableConstructions = new();
            for (int i = 0; i < 9; i++)
            {
                wView.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = i % 2 == 0 ? "Extension_Base_Food" : "Extension_Base_Industry",
                    LocalizedName = i % 2 == 0 ? "Farmers Quarter" : "Makers Quarter",
                    Category = "ExtensionDistrict", IsAvailable = true, ProductionCost = 200f, ExactTurnsToBuild = 1,
                    ValidPlacementTiles = new() { new() { TileIndex = 100 + i, Column = 10 + i, Row = 5, TerritoryIndex = 10 } }
                });
            }
            wView.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Wondrous_Resource12", LocalizedName = "Sage Manufactory", Category = "ExtensionDistrict",
                IsProvidingFameOnBuild = true, IsAvailable = true, ProductionCost = 135f, ExactTurnsToBuild = 1, ValidPlacementTiles = new()
            });
            string compactSummary = EnginePanelInspector.FormatCityCompactBuildSummary(wView.Settlements[0], wView);
            string fullMenu = EnginePanelInspector.FormatCitySelectableBuildMenu(wView.Settlements[0], wView, 6);
            Assert(compactSummary.Contains("Extension_Wondrous_Resource12") &&
                   compactSummary.Contains("[Fame on Build, amount unknown]") &&
                   fullMenu.Contains("**Fame on Build** (amount unknown)") &&
                   !compactSummary.Contains("+50 Fame") && !fullMenu.Contains("`+50` Fame"),
                $"#674 Wondrous Manufactory Fame on Build surface failed.\nCompact:\n{compactSummary}\nFull:\n{fullMenu}");

            // (b) #675: Research reorder exact per-index mismatch report & non-misleading ahead-prereq diagnostic
            var rqView = BuildBaseEra1View();
            rqView.Technology.AllTechnologies = new()
            {
                new() { DefinitionName = "Technology_Era4_11", LocalizedName = "Flintlock", EraIndex = 4, State = "LockedByTechnology" },
                new() { DefinitionName = "Technology_Era5_02", LocalizedName = "Carbine", EraIndex = 5, State = "LockedByTechnology", Prerequisites = new() { "Technology_Era4_11" } },
                new() { DefinitionName = "Technology_Era5_04", LocalizedName = "Military Coordination", EraIndex = 5, State = "LockedByTechnology", Prerequisites = new() { "Technology_Era4_11" } },
                new() { DefinitionName = "Technology_Era5_05", LocalizedName = "Scientific Method", EraIndex = 5, State = "Available" }
            };
            rqView.Technology.Queue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Era4_11", LocalizedName = "Flintlock", Cost = 10756f },
                new() { QueueIndex = 1, DefinitionName = "Technology_Era5_02", LocalizedName = "Carbine", Cost = 13746f },
                new() { QueueIndex = 2, DefinitionName = "Technology_Era5_05", LocalizedName = "Scientific Method", Cost = 17389f },
                new() { QueueIndex = 3, DefinitionName = "Technology_Era5_04", LocalizedName = "Military Coordination", Cost = 13746f }
            };
            // A local queue sketch cannot establish a move or a native dependency.
            string aheadDiag = EditableQueueToolHandler.FormatTechPrerequisiteDiagnostics(rqView, "Technology_Era5_04", targetQueueIndex: 2);
            Assert(EditableQueueToolHandler.ObservedResearchMove(rqView,rqView,
                   new(){ActionType="move_technology",Parameters=new(){{"fromIndex","3"},{"toIndex","2"}}})==null &&
                   aheadDiag.Contains("ALREADY AHEAD at `[0]` < target `[2]`"),
                $"#675 research selection or ahead-prerequisite diagnostic failed. {aheadDiag}");
        });

        Run("115. Patrol #79 (#676-#679): Strategic Trade Notice, trade_buy buyAllAffordable, Over-Cap Slot Rule & Secularism AbandonReligion Warning", () =>
        {
            var tView = BuildBaseEra1View();
            tView.Economy.MoneyStock = 1158.2f;
            tView.Economy.Resources = new()
            {
                new() { Name = "Strategic06", LocalizedName = "Oil", IsStrategic = true, HasAppeared = true, IsExtractionUnlocked = true, TotalAccessCount = 1f },
                new() { Name = "Luxury15", LocalizedName = "Saffron", IsStrategic = false, HasAppeared = true, IsExtractionUnlocked = true, TotalAccessCount = 2f }
            };
            tView.Diplomacy.MajorRelations = new()
            {
                new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Germans", DiplomaticState = "Peace", ActiveAgreements = "AllResourceTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Valid", TradeFailureFlags = "None", IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 42.7f, IncreaseResourceUpkeep = 47.3f, DecreaseResourceUpkeep = 38.1f,
                        Offers = new()
                        {
                            new() { ResourceType = "Resource06", ResourceName = "Strategic06", LocalizedName = "Oil", IsStrategic = true, AvailableCount = 24, PurchasedCount = 1, AffordableCount = 9, MoneyCost = 108f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" },
                            new() { ResourceType = "Resource01", ResourceName = "Strategic01", LocalizedName = "Copper", IsStrategic = true, AvailableCount = 29, PurchasedCount = 2, AffordableCount = 27, MoneyCost = 20f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" },
                            new() { ResourceType = "Resource03", ResourceName = "Strategic03", LocalizedName = "Iron", IsStrategic = true, AvailableCount = 5, PurchasedCount = 5, AffordableCount = 0, MoneyCost = 50f, IncreaseTradeFailures = "NoMoreResourcesToBuy", DecreaseTradeFailures = "None" },
                            new() { ResourceType = "Resource05", ResourceName = "Strategic05", LocalizedName = "Saltpetre", IsStrategic = true, AvailableCount = 10, PurchasedCount = 0, AffordableCount = 0, MoneyCost = 5000f, IncreaseTradeFailures = "NotEnoughMoney", DecreaseTradeFailures = "InvalidAmountSelected" },
                            new() { ResourceType = "Resource15", ResourceName = "Luxury15", LocalizedName = "Saffron", IsStrategic = false, AvailableCount = 3, PurchasedCount = 1, AffordableCount = 2, MoneyCost = 46f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                        }
                    }
                }
            };

            // Only describe observed access. Static strategic yield assumptions have no backing quote.
            string dipPanel = EnginePanelInspector.InspectPanel(tView, "diplomacy", "0");
            string ecoPanel = EnginePanelInspector.InspectPanel(tView, "economy", null);
            string oilLine = dipPanel.Split('\n').FirstOrDefault(l => l.Contains("Trade `Resource06`")) ?? string.Empty;
            string saffronLine = dipPanel.Split('\n').FirstOrDefault(l => l.Contains("Trade `Resource15`")) ?? string.Empty;
            Assert(oilLine.Contains("Strategic Access (`Strategic06`)") && !oilLine.Contains("0 base per-copy") &&
                   !oilLine.Contains("Per-Copy Bonus:") &&
                   oilLine.Contains("excludes Strategic prerequisite access") &&
                   saffronLine.Contains("Per-Copy Bonus:") &&
                   saffronLine.Contains("excludes lost stacking Per-Copy Bonuses") &&
                   ecoPanel.Contains("ResourceId=`Strategic06`") && !ecoPanel.Contains("0 base per-copy"),
                $"#676 Strategic vs Luxury trade/economy panel formatting failed.\nOilLine: {oilLine}\nSaffronLine: {saffronLine}");

            // (b) trade_buy(buyAllAffordable=true) computes exact Purchased + Affordable (capped at Avail), including >24 late-game stacks, and rejects cleanly when 0 affordable
            var (errOil, cmdOil) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb_oil", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "0", ["op"] = "buy", ["resource"] = "Oil", ["buyAllAffordable"] = "true" }, tView);
            var (errCopper, cmdCopper) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb_cu", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "0", ["op"] = "buy", ["resource"] = "Strategic01", ["buyAllAffordable"] = "true" }, tView);
            var (errMaxed, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb_fe", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "0", ["op"] = "buy", ["resource"] = "Iron", ["buyAllAffordable"] = "true" }, tView);
            var (errPoor, _) = SimulationOrderToolHandler.TranslateToBridgeCommand("tb_salt", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "0", ["op"] = "buy", ["resource"] = "Saltpetre", ["buyAllAffordable"] = "true" }, tView);
            var tbSpec = TurnToolCatalog.AllSpecs["trade_buy"];
            Assert(errOil == null && cmdOil?.ActionType == "trade_resource" && cmdOil.Parameters.GetValueOrDefault("count") == "10" &&
                   errCopper == null && cmdCopper?.Parameters.GetValueOrDefault("count") == "29" &&
                   errMaxed != null && errMaxed.Contains("TradeAlreadyMaxed") &&
                   errPoor != null && errPoor.Contains("TradeOfferBlocked") &&
                   tbSpec.ParameterNames.Contains("buyAllAffordable"),
                $"#676 trade_buy(buyAllAffordable=true) failed: oil=({errOil},{cmdOil?.Parameters.GetValueOrDefault("count")}), copper=({errCopper},{cmdCopper?.Parameters.GetValueOrDefault("count")}), maxed={errMaxed}, poor={errPoor}");

            // (c) #678: manuals/02 documents IL-verified over-cap -> new-slot auto-assignment, -16 Food relief & immediate specialist output
            var manuals79 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m02 = manuals79.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m02.Contains("Opening New Workplace Slots in an Over-Cap City") &&
                   m02.Contains("auto-assigns up to `K` over-cap citizens") &&
                   m02.Contains("immediately removing each absorbed citizen's `GameEffect_City_Overpopulated` Food upkeep"),
                "#678 manuals/02 must document over-cap citizen auto-assignment and GameEffect_City_Overpopulated Food relief when opening new Workplace slots.");

            // (d) #679: view_panel(civics) warns on Secularism (choice=0) that AbandonReligion zeroes Follower/NonFollower counters & flags enacted Taxed Minorities; manuals/05 documents AbandonReligion()
            var secView = BuildBaseEra1View();
            secView.CultureAndCivics.Civics = new()
            {
                new()
                {
                    DefinitionName = "Civics_Religion04", LocalizedName = "Religious Minorities", Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion04_Choice01", LocalizedActiveChoiceName = "Taxed Minorities"
                },
                new()
                {
                    DefinitionName = "Civics_Religion06", LocalizedName = "Irreligion", Status = "Available", CanEnactNow = true,
                    Choices = new()
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism" }
                    }
                }
            };
            string civPanelSec = EnginePanelInspector.InspectPanel(secView, "civics", null);
            string secLine = civPanelSec.Split('\n').FirstOrDefault(l => l.Contains("Civics_Religion06_Choice01")) ?? string.Empty;
            string m05 = manuals79.ReadChapter("05")?.MarkdownContent ?? string.Empty;
            Assert(secLine.Contains("ABANDONS CURRENT STATE RELIGION (`AbandonReligion`)") &&
                   secLine.Contains("`NonFollowerCount`") &&
                   secLine.Contains("Civics_Religion04") &&
                   secLine.Contains("Taxed Minorities") &&
                   m05.Contains("Calls `AbandonReligion()`") &&
                   m05.Contains("`NonFollowerCount` (e.g. `Taxed Minorities`)"),
                $"#679 Secularism AbandonReligion warning / manual failed.\nSecLine: {secLine}");
        });
    }
}
