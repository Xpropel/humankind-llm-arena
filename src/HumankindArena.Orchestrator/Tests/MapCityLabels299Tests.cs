using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapCityLabels299Tests(Action<string, Action> run)
    {
        const string key = "- Net=EngineNetDelta, Old=ExistingSite, Raw=TileRawEndowment, t=EngineBuildTime. Do not add components.";
        const string item = "Extension_Base_Industry";
        const string cityLabel = "Test Net[F:+1] Old[0] Raw[I:+3] | t=4";

        static FimsDto Values(float food = 0, float industry = 0, float stability = 0) => new()
        {
            Food = food, Industry = industry, Money = 0, Science = 0, Faith = 0, Influence = 0, Stability = stability
        };

        static (EmpireCompleteHumanView View, CityPlacement Live) Make(int count, string? selected = null,
            Action<AvailableConstructionDto>? configure = null)
        {
            var v = ExplicitQueueView(51);
            var m = v.Meta;
            m.BridgeVersion = "0.6.20";
            m.SeatObservationSequence = 9;
            m.NumberOfMajorEmpires = 4;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(5);
            var city = v.Settlements.Single();
            city.Name = cityLabel;
            city.ConstructionQueue.Clear();
            city.Districts.Clear();
            var offer = new AvailableConstructionDto
            {
                Category = "ExtensionDistrict", DefinitionName = item, IsAvailable = true, FailureFlags = "None",
                IsPositionable = true, IsEmpireWideConstruction = false, IsSharedParticipation = false,
                IsArtificialWonder = false, IsHolySite = false, ExtractResource = false, IsWondrous = false,
                ProviderEmpireIndex = -1, AllowsBoroughExtension = true, Unicity = "Any", VisibilityConstraint = "Any"
            };
            configure?.Invoke(offer);
            city.AvailableConstructions = [offer];
            var answer = new DistrictPlacementPreviewResponseDto
            {
                Succeeded = true, RequestStatus = "Completed", Scope = PlacementIdentity.For(m, city),
                ViewerEmpireIndex = m.EmpireIndex, SettlementGuid = city.SettlementGuid, DistrictDefinitionName = item,
                ResultFrame = m.SandboxFrame, BreakdownColumn = selected == null ? null : 1,
                BreakdownRow = selected == null ? null : 1
            };
            v.Map.ExploredHexTiles.Clear();
            for (int x = 1; x <= count + 1; x++)
            {
                int at = m.WorldWidth + x;
                v.Map.ExploredHexTiles.Add(new() { TileIndex = at, Column = x, Row = 1, TerritoryIndex = 3,
                    VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", BaseFims = Values(1, 3) });
                if (x > count) continue;
                var row = new DistrictPlacementOptionDto
                {
                    TileIndex = at, Column = x, Row = 1, TerritoryIndex = 3, RawTileFims = Values(1, 3),
                    NativeNetDelta = Values(x % 3, -2.125f, x % 2 == 0 ? -1 : 0),
                    NativeExistingSiteFims = Values(x % 2), BuildTime = x - 1, BuildTimeExact = x - 1,
                    ExploitationTiles = [new() { TileIndex = at + 1, RawTerrain = Values(1, 3) }]
                };
                if (x == 1 && selected != null)
                {
                    row.BreakdownRequestStatus = selected;
                    if (selected == "Completed")
                    {
                        row.BreakdownDistrictGain = Values(5);
                        row.HasExactEngineBreakdown = true;
                    }
                }
                answer.ValidTiles.Add(row);
            }
            var live = InspectionAndMetaToolHandler.ReadCityPreview(v, city, offer,
                (_, _, _) => Task.FromResult<DistrictPlacementPreviewResponseDto?>(answer), default,
                answer.BreakdownColumn, answer.BreakdownRow).GetAwaiter().GetResult()
                ?? throw new InvalidOperationException("Expected a scoped placement evaluation.");
            return (v, live);
        }

        static string Show((EmpireCompleteHumanView View, CityPlacement Live) s, bool high = true,
            bool compact = false, bool free = false, int page = 1, int? size = null, bool snapshot = false) =>
            LiveMapDatabase.ExecuteMapCity(s.View, "791", item, compact, free, snapshot ? null : s.Live, page,
                size ?? (high ? (int?)null : s.Live.Build.ValidPlacementTiles.Count), high);

        // Only invert a native value group on a candidate line. Do not transform names, tips or warnings.
        static string Expand(string text, int expected)
        {
            var lines = text.Split(Environment.NewLine, StringSplitOptions.None);
            var restored = new List<string>();
            int legends = 0, rows = 0;
            foreach (var line in lines)
            {
                if (line == key) { legends++; continue; }
                if (!line.StartsWith("- `(", StringComparison.Ordinal) || !line.Contains("] => Net["))
                {
                    restored.Add(line);
                    continue;
                }
                var m = Regex.Match(line, @"^(- `\(\d+,\d+\)` \[Terr#\d+, .*?\] => )Net(\[[^\]]+\]) Old(\[[^\]]+\]) Raw(\[[^\]]+\])(.*?) \| t=([^ |]+)(.*)$",
                    RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                Assert(m.Success, "A short label no longer identifies all four native values.");
                var g = m.Groups;
                restored.Add($"{g[1].Value}EngineNetDelta: {g[2].Value} (ExistingSite:{g[3].Value}) | " +
                    $"TileRawEndowment: {g[4].Value}{g[5].Value} | EngineBuildTime:{g[6].Value}{g[7].Value}");
                rows++;
            }
            Assert(rows == expected && legends == (expected > 0 ? 1 : 0), "Unexpected short labels or key count.");
            return string.Join(Environment.NewLine, restored);
        }

        static void Unchanged((EmpireCompleteHumanView View, CityPlacement Live) s)
        {
            string actual = Show(s);
            Assert(Expand(actual, 0) == Show(s, high: false), "A fallback preview changed.");
        }

        // The in-memory handler must not fetch a translation, issue a game order or rewrite player names.
        static ToolProcessOutcome ReadLocal(EmpireCompleteHumanView view, Dictionary<string, string> args)
        {
            var requests = new ScriptedObservations();
            using var http = new HttpClient(requests) { BaseAddress = new Uri("http://offline.invalid") };
            using var bridge = new BridgeApiClient(http);
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), bridge, null!, null!);
            var result = new InspectionAndMetaToolHandler().ExecuteAsync(ctx, new() { Name = "map_city", Id = "local" },
                TurnToolCatalog.AllSpecs["map_city"], args, view, default).GetAwaiter().GetResult();
            Assert(requests.Requests.Count == 0 && result.AuditedActions.Count == 0 && ReferenceEquals(view, result.UpdatedView),
                "A local label lookup acquired a new view or issued an order.");
            return result;
        }

        const string foreignTitle = "\u6837\u4f8b\u5b57\u6bb5-R300";
        run("R300 map_city keeps a literal player name but uses the exact district key on a menu miss", () =>
        {
            var v = Make(2).View;
            var city = v.Settlements.Single();
            city.Name = foreignTitle + " | *";
            city.IsAbleToProduce = true;
            var offer = city.AvailableConstructions.Single();
            offer.DefinitionName = "Extension_TestLabel300";
            offer.LocalizedName = foreignTitle;
            string quoted = MapIdentity.Name(city.Name);
            var footprint = ReadLocal(v, new() { ["cityId"] = quoted });
            Assert(footprint.Succeeded && footprint.Feedback.Contains(quoted) && quoted.Contains(foreignTitle),
                "A player name lost its exact literal or stopped selecting the city.");
            var args = new Dictionary<string, string> { ["cityId"] = "791", ["previewItem"] = "MissingLabel300" };
            var result = ReadLocal(v, args);
            Assert(!result.Succeeded && result.ErrorCode == "PlacementUnverified" && result.Feedback.Contains("NoCatalogMatch") &&
                result.Feedback.Contains(offer.DefinitionName) && !result.Feedback.Contains(foreignTitle) &&
                offer.LocalizedName == foreignTitle && CityPlacement.ResolveDefinition(city, foreignTitle, out _) == offer,
                "The menu exposed a localized title, changed an alias or lost the exact key.");
            offer.LocalizedName = "Test Quarter";
            Assert(ReadLocal(v, args).Feedback.Contains("Test Quarter (`Extension_TestLabel300`)"),
                "An English catalog title changed.");
            offer.IsAvailable = false;
            Assert(!LiveMapDatabase.DistrictMenu(v, city).Contains(offer.DefinitionName), "A hidden option was added.");
        });

        run("R300 map_city preserves deposit keys, positions and prices on both deposit paths", () =>
        {
            var v = Make(3).View;
            var city = v.Settlements.Single();
            var option = new DepositDevelopmentOptionDto
            {
                DepositIndex = 3, TileIndex = v.Meta.WorldWidth + 1, Column = 1, Row = 1, TerritoryIndex = 3,
                ResourceName = "MapOre300", NormalizedResourceId = "TestOre300", LocalizedResourceName = foreignTitle,
                ExtractorDefinitionName = "Extension_TestMine300", ExtractorLocalizedName = foreignTitle,
                ExtractionUnlocked = true, IsStrategic = true, AlreadyExtracted = false, MoneyTotalExact = 17.625m,
                MoneyTotalCost = 17.625f, CanAffordMoney = false, FailureFlags = "MissingTechnology"
            };
            city.DepositDevelopmentOptions = [option];
            string Deposit()
            {
                var result = ReadLocal(v, new() { ["cityId"] = "791" });
                Assert(result.Succeeded, "A local deposit preview failed.");
                return result.Feedback.Split('\n').Single(l => l.StartsWith("- (1,1) ") && l.Contains("MapOre300"));
            }
            string open = Deposit();
            Assert(open.Contains("TestOre300") && open.Contains("`Extension_TestMine300`") &&
                open.Contains("total=17.625") && open.Contains("afford=no") && open.Contains("MissingTechnology") &&
                !open.Contains(foreignTitle), "A localized deposit changed the visible quote or leaked a system title.");
            option.LocalizedResourceName = "Test Ore";
            option.ExtractorLocalizedName = "Test Mine";
            Assert(Deposit().Contains("Test Ore [TestOre300, MapOre300, Strategic] · Test Mine (`Extension_TestMine300`)"),
                "The existing English extractor and resource labels changed.");
            option.LocalizedResourceName = foreignTitle;
            option.AlreadyExtracted = true;
            city.Districts.Add(new() { DistrictGuid = 42, DistrictType = "Extension", Column = 1, Row = 1,
                TileIndex = option.TileIndex, DefinitionName = option.ExtractorDefinitionName, LocalizedName = foreignTitle });
            var built = Deposit();
            Assert(built.Contains("Already extracted") && built.Contains("TestOre300") && built.Contains("`Extension_TestMine300`") &&
                !built.Contains(foreignTitle) && !built.Contains("Test Mine") && !built.Contains("total="),
                "The built extractor inherited a menu title, purchase quote or untranslated name.");
            var district = city.Districts.Single();
            district.LocalizedName = "";
            Assert(Deposit().Contains("Test Mine (`Extension_TestMine300`)"), "A matching extractor lost its English title.");
            district.DefinitionName = "Extension_TestUpgrade300";
            district.ExtractResource = true;
            string upgraded = Deposit();
            Assert(upgraded.Contains("`Extension_TestUpgrade300`") && !upgraded.Contains("Test Mine"),
                "A different built extractor inherited the menu item's name.");
            city.Districts.Clear();
            option.ResourceName = option.NormalizedResourceId = option.ExtractorDefinitionName = "";
            option.ExtractorLocalizedName = foreignTitle;
            var unknown = ReadLocal(v, new() { ["cityId"] = "791" }).Feedback;
            Assert(unknown.Contains("UnknownResource") && unknown.Contains("· Extractor · Already extracted") &&
                !unknown.Contains(foreignTitle), "A missing resource or extractor key gained a guessed title.");
        });

        run("R300 map_city prerequisites translate only an already matched resource", () =>
        {
            var v = new EmpireCompleteHumanView();
            var ledger = v.Economy.Resources;
            ledger.Add(new() { Name = "TestOre300", MapResourceName = "MapOre300", LocalizedName = foreignTitle,
                IsDiscovered = true, HasAppeared = true, HaveGodAccess = false, TotalAccessCount = 0 });
            var offer = new AvailableConstructionDto { RequiredResources = [new() { ResourceName = "MapOre300",
                ResourceDefinitionName = "TestOre300", MinimalLevelAccess = 2, OptimalLevelAccess = 5 }] };
            var row = ledger.Single();
            string Preview() => CatalogQuote.Preview(v, offer);
            string compact = CatalogQuote.Access(v, offer);
            string full = Preview();
            Assert(!full.Contains(foreignTitle) && full.Contains("TestOre300") && full.Contains("access 0, min 2, optimal 5") &&
                !compact.Contains(foreignTitle) && compact.Contains("TestOre300 0/2/5"), "A prerequisite lost its amount or key.");
            row.LocalizedName = "Visible Ore";
            Assert(Preview().Contains("Visible Ore (TestOre300)") && CatalogQuote.Access(v, offer).Contains("Visible Ore 0/2/5"),
                "English resource labels changed.");
            row.LocalizedName = foreignTitle;
            row.HasAppeared = false;
            Assert(CatalogQuote.Access(v, offer, true) == "", "An undisclosed prerequisite became visible.");
            row.HasAppeared = true;
            ledger.Add(new() { Name = "OtherOre300", MapResourceName = "MapOre300", IsDiscovered = true, HasAppeared = true });
            Assert(CatalogQuote.Access(v, offer) == "", "A duplicate map key received a resource title.");
        });

        run("R300 map_city page help requires a preview and keeps the plain footprint callable", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["map_city"];
            var schema = System.Text.Json.JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!;
            var page = schema["function"]!["parameters"]!["properties"]!["page"]!;
            var v = Make(2).View;
            Assert(page["description"]!.GetValue<string>() == "1-based for previewItem. Same filters." &&
                page["type"]!.GetValue<string>() == "integer" && spec.RequiredParameters.SequenceEqual(new[] { "cityId" }) &&
                ReadLocal(v, new() { ["cityId"] = "791" }).Succeeded &&
                ReadLocal(v, new() { ["cityId"] = "791", ["page"] = "1" }).ErrorCode == "InvalidPage",
                "The published page contract no longer matches the dispatcher.");
        });

        const string battle = "ConstructionInsideBattle";
        const string caution = " Sites and prices do not authorize queuing or direct buyout. Recheck this item when the battle flag clears.";
        static (EmpireCompleteHumanView View, CityPlacement Live) Priced(string flags, string full, bool available = false) =>
            Make(48, configure: row =>
            {
                row.IsAvailable = available;
                row.FailureFlags = flags;
                row.FullFailureFlags = full;
                row.BuyoutInputs = new()
                {
                    SettlementStatus = "City", Captured = false, DefinitionAllowsBuyout = true, BuyoutWithMoney = true,
                    MoneyOnly = false, InfluenceOnly = false, MoneyActionEnabledByScenario = true, MoneyActionRequiresUnlock = false
                };
                row.UiBuyoutPrices = new() { TotalBuyoutWithMoneyCost = 7m, InfluenceInstantCost = 0m, PopulationInstantCost = 0m };
                row.CanAffordMoneyBuyout = true;
            });

        run("R299 map_city battle flag separates live sites and affordable prices from order permission", () =>
        {
            var s = Priced(battle, battle);
            var v = s.View;
            var other = Priced("TestRestriction", "TestRestriction");
            const string prefix = "- Catalog unavailable (ConstructionInsideBattle). Preview only.";
            Assert(BuyoutLedger.Selected(v, "791:buyout:item:" + item)?.StartsWith("ERROR:", StringComparison.Ordinal) == true &&
                v.Settlements.Single().AvailableConstructions.Single().ValidPlacementTiles.Count == 0,
                "An affordable preview must not enable direct selection or populate the shared city catalog.");
            foreach (bool compact in new[] { false, true })
            {
                string page = Show(s, compact: compact);
                string prior = Show(other, compact: compact).Replace("- Catalog unavailable (TestRestriction). Preview only.", prefix);
                Assert(prior.Contains(prefix) && page == prior.Replace(prefix, prefix + caution) &&
                    page.Split(caution, StringSplitOptions.None).Length == 2 && !page.Contains(key) &&
                    page.Contains("Money eligible") && page.Contains("MoneyQuote=7") && page.Contains("CatalogMoneyAffordable=True") &&
                    page.Contains("### Engine Valid Placement Hexes for ") && page.Contains("TotalValidHexes=`48`") &&
                    page.Split('\n').Count(line => line.StartsWith("- `(", StringComparison.Ordinal) &&
                        line.Contains("EngineNetDelta:") && line.Contains("TileRawEndowment:") && line.Contains("EngineBuildTime:")) == 48,
                    "Preserve the original prefix, prices, heading and all current placement rows with one warning.");
                var old = ToolDeliveryProof.Capture(prior, 0, v.Meta.Turn, v, v, "map_city");
                var current = ToolDeliveryProof.Capture(page, 0, v.Meta.Turn, v, v, "map_city");
                Assert(old?.HasFullBody(prior) == true && current?.HasFullBody(page) == true &&
                    !old.HasFullBody(page) && !current.HasFullBody(prior), "Historical and updated signed bodies must remain distinct.");
            }
        });

        run("R299 map_city battle flag requires the exact unavailable item and a current placement preview", () =>
        {
            var mixed = Priced("SettlementBesieged|" + battle, "");
            Assert(Show(mixed).Contains("Catalog unavailable (SettlementBesieged|ConstructionInsideBattle). Preview only." + caution) &&
                Show(Priced("TestRestriction", "TestRestriction," + battle)).Contains(caution),
                "Keep combined flags and recognize a battle flag present only in the full mask.");
            var s = Priced(battle + "Extra", "None");
            s.View.Settlements.Single().AvailableConstructions.Add(new() { DefinitionName = "Other", IsAvailable = false,
                FailureFlags = battle, FullFailureFlags = battle });
            var page = Show(s);
            Assert(page.Contains("Catalog unavailable (ConstructionInsideBattleExtra). Preview only.") &&
                !page.Contains(caution) && !Show(Priced(battle, battle, available: true)).Contains(caution) &&
                !Show(mixed, snapshot: true).Contains(caution), "A partial match, another item or a snapshot supplied the warning.");
            mixed.Live.Scope.Frame++;
            Assert(Show(mixed) == Show(mixed, snapshot: true), "An expired placement produced a current warning.");
        });

        run("R299 map_city battle flag on a queued copy does not lock a fresh copy", () =>
        {
            var (v, live) = Priced("None", "None", available: true);
            var city = v.Settlements.Single();
            city.ConstructionQueue.Add(new() { ConstructionId = 12, QueueIndex = 0, Category = "ExtensionDistrict",
                DefinitionName = item, TargetTileIndex = v.Meta.WorldWidth + 1, TargetColumn = 1, TargetRow = 1, FailureFlags = battle });
            city.ObservedConstructionQueueLength = 1;
            var current = live with { Scope = PlacementIdentity.For(v.Meta, city) };
            string page = Show((v, current));
            Assert(page.Contains("Queue Paused") && page.Contains("New copy (0 Ind invested") &&
                page.Contains("TotalValidHexes=`47`") && !page.Contains(caution) &&
                BuyoutLedger.Selected(v, "791:buyout:item:" + item)?.Contains("[map x,y required]") == true,
                "The queued copy must keep its warning without changing the current item or its selectable price.");
        });

        run("R299 map_city large native rows expand exactly in full and compact mode", () =>
        {
            var s = Make(48);
            foreach (bool compact in new[] { false, true })
            {
                string page = Show(s, compact: compact), old = Show(s, high: false, compact: compact);
                Assert(Expand(page, 48) == old && page == Show(s, compact: compact) &&
                    old.Length - page.Length == 48 * 56 - key.Length - Environment.NewLine.Length &&
                    page.Length + 2048 < old.Length, "Old row order, precision, components or net savings changed.");
                Assert(page.Contains(MapIdentity.Name(cityLabel)) && page.Contains("Old[0]") && page.Contains(" | t=0") &&
                    page.Contains("Stab:0") && page.Contains("Stab:-1") && page.Contains("E#") == !compact,
                    "A player label, zero, negative value or component changed.");
                var v = s.View;
                var a = ToolDeliveryProof.Capture(old, 0, v.Meta.Turn, v, v, "map_city");
                var b = ToolDeliveryProof.Capture(page, 0, v.Meta.Turn, v, v, "map_city");
                Assert(a?.HasFullBody(old) == true && b?.HasFullBody(page) == true &&
                    !a.HasFullBody(page) && !b.HasFullBody(old) && b.MapPage == null,
                    "Abbreviation must not make historical receipts interchangeable.");
            }
        });

        run("R299 map_city charges only eligible rows on this page after filters", () =>
        {
            Unchanged(Make(47));
            var s = Make(50);
            string first = Show(s, size: 48), last = Show(s, size: 48, page: 2);
            Assert(first.Contains("Placement page 1/2") && Expand(first, 48) == Show(s, false, size: 48) &&
                last.Contains("Placement page 2/2") && Expand(last, 0) == Show(s, false, page: 2, size: 48),
                "Another page supplied the label budget.");
            var rows = s.Live.Build.ValidPlacementTiles;
            rows[0].BuildTime = null;
            rows[1].NativeNetDelta = rows[1].NativeExistingSiteFims = null;
            s.View.Settlements.Single().Districts.Add(new() { DistrictType = "Extension",
                DefinitionName = "Extension_Base_Food", TileIndex = rows[2].TileIndex, Column = 3, Row = 1 });
            Unchanged(s);
            Assert(Expand(Show(s, free: true), 0) == Show(s, false, free: true) &&
                !Show(s, free: true).Contains("ReplacesBuilt:"), "A filtered site funded a label.");
        });

        run("R299 map_city preserves selected, missing, fogged and replacement evidence verbatim", () =>
        {
            foreach (var status in new[] { "Completed", "Timeout" })
            {
                var s = Make(64, status);
                var rows = s.Live.Build.ValidPlacementTiles;
                rows[1].BuildTimeExact = null;
                rows[2].NativeExistingSiteFims = null;
                rows[3].NativeNetDelta.Stability = null;
                rows[4].RawTileFims = null;
                rows[5].BuildTimeExact = 77;
                rows[6].Showable = false;
                rows[7].OverbuiltDistrictDefinitionName = "Extension_Base_Food";
                rows[7].OverbuiltDistrictLostPublicOrderNetExact = -3;
                var city = s.View.Settlements.Single();
                city.Districts.Add(new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Food",
                    TileIndex = rows[7].TileIndex, Column = 8, Row = 1, Yields = Values(3) });
                city.Districts.Add(new() { DistrictType = "Ruin", DefinitionName = "Ruin",
                    TileIndex = rows[8].TileIndex, Column = 9, Row = 1 });
                s.View.Map.ExploredHexTiles[9].VisibilityState = "ExploredFogged";
                s.View.Map.ExploredHexTiles[10].VisibilityState = "Detected";
                rows[11].NativeNetDelta = rows[11].NativeExistingSiteFims = null;
                foreach (bool compact in new[] { false, true })
                {
                    string page = Show(s, compact: compact), old = Show(s, high: false, compact: compact);
                    string[] Rows(string text) => text.Split('\n').Where(line => line.Contains("] => ")).ToArray();
                    Assert(Expand(page, 52) == old && Rows(page).Take(12).SequenceEqual(Rows(old).Take(12)) &&
                        Rows(page).Length == 64 && page.Contains("ReplacesBuilt:") && page.Contains("Overbuild note") &&
                        page.Contains("Stab:Unknown") && page.Contains("Ruin") &&
                        Rows(page).Skip(9).Take(2).All(r => r.Contains("ExploredFogged") && !r.Contains("LiveVisible")),
                        "A selected, uncertain or risky site was abbreviated or dropped.");
                }
            }
        });

        run("R299 map_city keeps ordinary, current and owner-bound previews separate", () =>
        {
            foreach (Action<EmpireCompleteHumanView, CityPlacement> change in new Action<EmpireCompleteHumanView, CityPlacement>[]
            {
                (v, _) => v.Meta.BridgeVersion = "0.6.19", (v, _) => v.Meta.SeatObservationSequence = null,
                (v, _) => v.Meta.IsAlive = false, (v, _) => v.Meta.WorldSeed = 7,
                (v, _) => v.UnavailableSections.Add("Domain4.Settlements"),
                (v, _) => v.Map.ExploredTerritories.Single().OwnerEmpireIndex = 1,
                (v, _) => v.Map.ExploredTerritories.Single().SettlementGuid = 792,
                (v, _) => v.Map.ExploredHexTiles[3].Row = 5,
                (_, p) => p.Build.ValidPlacementTiles[1] = p.Build.ValidPlacementTiles[0],
                (_, p) => p.Build.ValidPlacementTilesTruncated = true,
                (_, p) => p.Build.ValidPlacementTilesTotalCount = 99,
                (_, p) => p.Build.ValidPlacementTileOrder = "EngineTerritoryOrder",
                (_, p) => p.Build.IsHolySite = true, (_, p) => p.Build.ExtractResource = true,
                (_, p) => p.Build.IsArtificialWonder = true, (_, p) => p.Build.IsSharedParticipation = true,
                (_, p) => p.Build.IsEmpireWideConstruction = true, (_, p) => p.Build.ProviderEmpireIndex = 1,
                (_, p) => p.Build.IsWondrous = null, (_, p) => p.Build.IsAvailable = false,
                (_, p) => p.Build.FailureFlags = "ConstructionInsideBattle",
                (v, _) => v.Settlements.Single().AvailableConstructions.Single().IsHolySite = true
            })
            {
                var s = Make(52);
                change(s.View, s.Live);
                Unchanged(s);
            }
            foreach (Action<PlacementScope> change in new Action<PlacementScope>[]
            {
                q => q.Game = "another", q => q.Load = "another", q => q.Seat = 1,
                q => q.Frame++, q => q.Turn++, q => q.Queue = [9UL]
            })
            {
                var s = Make(52);
                s.View.Settlements.Single().AvailableConstructions = [s.Live.Build];
                change(s.Live.Scope);
                Assert(!Show(s).Contains(key) && Show(s) == Show(s, snapshot: true) &&
                    Show(s).Contains("EngineBuildTime:"), "An unbound preview borrowed the current scope.");
            }
        });

        run("R299 map_city sends one player-scoped preview and preserves the exact selected tooltip", () =>
        {
            foreach (string? status in new string?[] { null, "Completed", "Timeout" })
            {
                var (view, live) = Make(50, status);
                var script = new ScriptedObservations();
                script.Add(new DistrictPlacementPreviewResponseDto
                {
                    Succeeded = true, RequestStatus = "Completed", Scope = live.Scope,
                    ViewerEmpireIndex = 0, SettlementGuid = live.City, DistrictDefinitionName = item,
                    ResultFrame = view.Meta.SandboxFrame, BreakdownColumn = live.Selected?.Column,
                    BreakdownRow = live.Selected?.Row, ValidTiles = live.Build.ValidPlacementTiles
                });
                using var http = new HttpClient(script) { BaseAddress = new Uri("http://offline.invalid") };
                using var bridge = new BridgeApiClient(http);
                var ctx = new ToolSessionContext(view.Meta.Turn, 0, new(), bridge, null!, null!);
                var args = new Dictionary<string, string> { ["cityId"] = "791", ["previewItem"] = item };
                if (status != null) args["x"] = args["y"] = "1";
                var outcome = new InspectionAndMetaToolHandler().ExecuteAsync(ctx, new() { Name = "map_city", Id = "sites" },
                    TurnToolCatalog.AllSpecs["map_city"], args, view, default).GetAwaiter().GetResult();
                Assert(outcome.Succeeded && outcome.AuditedActions.Count == 0 && script.Requests.Count == 1 &&
                    ReferenceEquals(outcome.UpdatedView, view) && outcome.Feedback.Contains(key) &&
                    view.Settlements.Single().AvailableConstructions.Single().ValidPlacementTiles.Count == 0,
                    "A live preview issued an extra request, altered player data or missed the high-capacity path.");
                if (status != null)
                {
                    string tip = LiveMapDatabase.FormatPlacementBreakdown(live.Selected, 1, 1);
                    Assert(outcome.Feedback.StartsWith(tip + "\n", StringComparison.Ordinal) &&
                        !tip.Contains("Net[") && (status == "Completed" ? tip.Contains("DistrictGain=") :
                            tip.Contains("status=Timeout")), "The selected tooltip was relabeled or fabricated.");
                }
            }
        });
    }
}
