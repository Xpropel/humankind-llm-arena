using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapCityComponents296Tests(Action<string, Action> run)
    {
        RunMapCityLabels299Tests(run);
        const string key = "- E#tile 1/0[raw terrain] = existing exploitation district yes/no. " +
            "Link D/N = synergy on district/neighbour with live sight. " +
            "Terrain estimates use explored tiles and provider masks before city/empire modifiers.";
        const string mapped = "Terrain inputs can include explored tiles outside current sight. Synergy links require live sight.";
        const string scope = " from visible tiles and provider masks, before city and empire modifiers";
        const string item = "Extension_Base_Industry";
        static EngineFlags Mask(string name) => new()
            { EnumType = "FIMSFlags", MaskHex = name == "Food" ? "0x1" : "0x2", Names = [name] };

        // Synthetic player-local observations. Route them through the same seat and map boundary as a live preview.
        static (EmpireCompleteHumanView View, CityPlacement Live) Make(int count, bool rich = true,
            string? selected = null, int selectedX = 1, string? lastSight = null)
        {
            var v = ExplicitQueueView(50);
            v.Meta.BridgeVersion = "0.6.20";
            v.Meta.SeatObservationSequence = 8;
            var city = v.Settlements.Single();
            city.ConstructionQueue.Clear();
            city.Districts.Clear();
            var offer = city.AvailableConstructions.Single(c => c.DefinitionName == "Quarter");
            offer.DefinitionName = item;
            offer.Category = "ExtensionDistrict";
            offer.IsEmpireWideConstruction = offer.IsArtificialWonder = offer.IsSharedParticipation = false;
            offer.AllowsBoroughExtension = true;
            offer.VisibilityConstraint = "True";
            offer.VisibilityStatus = "Visible";
            v.Map.ExploredHexTiles.Clear();
            int width = v.Meta.WorldWidth;
            static FimsDto Raw() => new() { Food = 2, Industry = 3 };
            for (int x = 0; x <= count + 1; x++)
                v.Map.ExploredHexTiles.Add(new() { TileIndex = width + x, Column = x, Row = 1,
                    TerritoryIndex = 3, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Prairie", BaseFims = Raw() });
            var reply = new DistrictPlacementPreviewResponseDto
            {
                Succeeded = true, RequestStatus = "Completed", Scope = PlacementIdentity.For(v.Meta, city),
                ViewerEmpireIndex = 0, SettlementGuid = city.SettlementGuid, DistrictDefinitionName = item,
                ResultFrame = v.Meta.SandboxFrame, BreakdownColumn = selected != null ? selectedX : null,
                BreakdownRow = selected != null ? 1 : null
            };
            for (int x = 1; x <= count; x++)
            {
                int at = width + x;
                bool existing = x % 2 == 1;
                var source = new PlacementExploitationDto { TileIndex = at + 1, HasExploitationDistrict = existing, RawTerrain = Raw() };
                if (existing)
                {
                    source.CurrentExploitFims = Mask("Food");
                    source.Providers = [new() { TileIndex = at, ExploitedFims = Mask("Food") }];
                }
                var row = new DistrictPlacementOptionDto
                {
                    TileIndex = at, Column = x, Row = 1, TerritoryIndex = 3, RawTileFims = Raw(),
                    BuildTime = x, ExploitationTiles = [source],
                    Synergies = [new() { Direction = "East", TileIndex = at + 1, SynergyState = "None" }]
                };
                if (rich)
                {
                    row.NativeNetDelta = new() { Food = 4, Stability = 0 };
                    row.NativeExistingSiteFims = new() { Food = 1 };
                    row.ExploitationRuleFims = Mask("Industry");
                    row.Synergies.Add(new() { TileIndex = at - 1, Direction = "West", SynergyState = "NeighbourToNewDistrict",
                        NewDistrictGains = new() { Money = -0.001f } });
                }
                if (x == selectedX && selected != null)
                {
                    row.BreakdownRequestStatus = selected;
                    if (selected == "Completed")
                    {
                        row.HasExactEngineBreakdown = true;
                        row.BreakdownDistrictGain = new() { Food = 5 };
                    }
                }
                reply.ValidTiles.Add(row);
            }
            if (lastSight != null)
            {
                // The last terrain source is outside the list of build sites and supplies no synergy.
                int source = width + count + 1;
                v.Map.ExploredHexTiles.Single(h => h.TileIndex == source).VisibilityState = lastSight;
                reply.ValidTiles.Last().Synergies.RemoveAll(s => s.TileIndex == source);
            }
            var live = InspectionAndMetaToolHandler.ReadCityPreview(v, city, offer,
                (_, _, _) => Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply),
                default, reply.BreakdownColumn, reply.BreakdownRow).GetAwaiter().GetResult()
                ?? throw new InvalidOperationException("Expected a player-scoped placement preview.");
            // Use the same rows and list order to compare with the unshortened snapshot formatter.
            city.AvailableConstructions = [live.Build];
            return (v, live);
        }

        static string Show((EmpireCompleteHumanView View, CityPlacement Live) sample, bool plain = false,
            bool compact = false, bool free = false, int page = 1, int? size = null, bool high = true) =>
            LiveMapDatabase.ExecuteMapCity(sample.View, "791", item, compact, free, plain ? null : sample.Live, page, size, high);
        static string[] Rows(string text) => text.Split('\n').Where(s =>
            s.StartsWith("- `(", StringComparison.Ordinal) && s.Contains("] => ")).Select(s => s.TrimEnd('\r')).ToArray();

        static string CompactSelection((EmpireCompleteHumanView View, CityPlacement Live) sample)
        {
            var (view, live) = sample;
            var site = live.Selected!;
            var replies = new ScriptedObservations();
            replies.Add(new DistrictPlacementPreviewResponseDto
            {
                Succeeded = true, RequestStatus = "Completed", Scope = live.Scope,
                ViewerEmpireIndex = view.Meta.EmpireIndex, SettlementGuid = live.City, DistrictDefinitionName = item,
                ResultFrame = view.Meta.SandboxFrame, BreakdownColumn = site.Column, BreakdownRow = site.Row,
                ValidTiles = live.Build.ValidPlacementTiles
            });
            using var http = new HttpClient(replies) { BaseAddress = new Uri("http://offline.invalid") };
            using var bridge = new BridgeApiClient(http);
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), bridge, null!, null!);
            var outcome = new InspectionAndMetaToolHandler().ExecuteAsync(ctx, new() { Id = "preview", Name = "map_city" },
                TurnToolCatalog.AllSpecs["map_city"], new() { ["cityId"] = "791", ["previewItem"] = item,
                    ["compact"] = "true", ["x"] = site.Column.ToString(), ["y"] = site.Row.ToString() },
                view, default).GetAwaiter().GetResult();
            Assert(outcome.Succeeded && outcome.AuditedActions.Count == 0 && replies.Requests.Count == 1,
                "A selected read must require exactly one synthetic preview and no orders.");
            return outcome.Feedback;
        }

        run("R296 map_city short labels expand to every displayed placement component in order", () =>
        {
            var sample = Make(30);
            string plain = Show(sample, plain: true), page = Show(sample);
            string expanded = page.Replace(key + Environment.NewLine, "");
            Assert(page.Split(key).Length == 2 && Rows(page).Length == 30 && !page.Contains("Placement page ") &&
                !page.Contains("Synergy East") && !page.Contains("Link East"), "Unexpected page or suppressed link.");
            foreach (var t in sample.Live.Build.ValidPlacementTiles)
            {
                var cell = t.ExploitationTiles.Single();
                string gains = LiveMapDatabase.FormatFimsWithStability(t.Synergies.Last().NewDistrictGains);
                string estimate = cell.HasExploitationDistrict ? "Food=-2, Industry=+3" : "Industry=+3";
                string shortRow = $"E#{cell.TileIndex} {(cell.HasExploitationDistrict ? 1 : 0)}[F:+2, I:+3] | " +
                    $"Client terrain estimate [{estimate}] | Link West #{t.TileIndex - 1} NeighbourToNewDistrict D[{gains}] N[Unknown]";
                string oldRow = $"Exploit #{cell.TileIndex} existing={cell.HasExploitationDistrict} raw terrain [F:+2, I:+3] | " +
                    $"Client terrain estimate [{estimate}]{scope} | Synergy West #{t.TileIndex - 1} NeighbourToNewDistrict " +
                    $"district [{gains}], neighbour [Unknown]";
                Assert(page.Contains(shortRow) && LiveMapDatabase.PlacementComponents(t).EndsWith(oldRow, StringComparison.Ordinal),
                    "Missing, rounded or misattributed placement facts.");
                expanded = expanded.Replace(shortRow, oldRow);
            }
            Assert(expanded == plain && page.Length + 3400 < plain.Length &&
                page.Contains("EngineNetDelta: [F:+4, Stab:0] (ExistingSite:[F:+1]) | TileRawEndowment: [F:+2, I:+3]") &&
                page.Contains("EngineBuildTime:30") && page == Show(sample), "Unexpected value, ordering or size change.");
            var v = sample.View;
            var original = ToolDeliveryProof.Capture(plain, 0, v.Meta.Turn, v, v, "map_city");
            var current = ToolDeliveryProof.Capture(page, 0, v.Meta.Turn, v, v, "map_city");
            Assert(original?.HasFullBody(plain) == true && !original.HasFullBody(page) &&
                current?.HasFullBody(page) == true && !current.HasFullBody(plain) && current.MapPage == null,
                "The two byte sequences must remain distinct receipts.");
        });

        run("R296 map_city counts only displayed rows on each filtered page and preserves old modes", () =>
        {
            var sample = Make(30, rich: false);
            string first = Show(sample, high: false), last = Show(sample, high: false, page: 2);
            Assert(first.Contains("Placement page 1/2 | next page=2") && first.Contains(key) && Rows(first).Length == 24 &&
                !first.Contains("Client terrain estimate") && !first.Contains("EngineNetDelta: [") &&
                last.Contains("Placement page 2/2") && !last.Contains(key) && Rows(last).Length == 6 &&
                last == Show(sample, true, high: false, page: 2), "Other pages paid for a legend or missing values appeared.");
            Assert(!Show(sample, size: 6).Contains(key) && Show(sample, size: 7).Contains(key) &&
                Show(sample, high: false, page: 3).StartsWith("ERROR [InvalidPage]"), "Page break or minimum savings changed.");
            Assert(Show(sample, compact: true) == Show(sample, true, compact: true) &&
                !Show(sample, compact: true).Contains(key), "The compact preview acquired full details.");
            sample.View.Meta.BridgeVersion = "0.6.19";
            Assert(Show(sample) == Show(sample, true) && Show(sample).Contains("Exploit #") &&
                !Show(sample).Contains(key), "The earlier protocol was reformatted.");
        });

        run("R296 map_city keeps the long labels on a tie including the exact line ending", () =>
        {
            var sample = Make(4);
            foreach (var row in sample.Live.Build.ValidPlacementTiles)
            {
                row.ExploitationRuleFims = null;
                var raw = row.ExploitationTiles.Single();
                raw.HasExploitationDistrict = true;
                raw.CurrentExploitFims = Mask("Food");
                raw.Providers = [new() { TileIndex = row.TileIndex, ExploitedFims = Mask("Food") }];
            }
            string verbose = Show(sample, true), displayed = Show(sample);
            int net = 4 * (32 + 21) - key.Length - Environment.NewLine.Length;
            Assert(net > 0 ? displayed.Contains(key) && verbose.Length - displayed.Length == net :
                displayed == verbose, "The page paid more for the key than the repeated labels saved.");
        });

        run("R296 map_city charges only eligible rows on the page containing a selection", () =>
        {
            var sample = Make(14, rich: false, selected: "Timeout", selectedX: 8);
            string first = Show(sample, size: 7), next = Show(sample, page: 2, size: 7);
            Assert(first.Contains(key) && Rows(first).Length == 7 && !next.Contains(key) &&
                Rows(next).Length == 7 && Rows(next)[0].Contains("Exploit #") &&
                next == Show(sample, plain: true, page: 2, size: 7),
                "A selected row paid for a legend, or a selection on another page suppressed it.");
        });

        run("R296 map_city scopes explored terrain separately from current synergy sight", () =>
        {
            foreach (string sight in new[] { "ExploredFogged", "Detected" })
            {
                var sample = Make(8, lastSight: sight);
                var site = sample.Live.Build.ValidPlacementTiles.Last();
                var v = sample.View;
                var source = site.ExploitationTiles.Single();
                var cell = v.Map.ExploredHexTiles.Single(h => h.TileIndex == source.TileIndex);
                bool Allowed() => InspectionAndMetaToolHandler.ProjectLivePlacementTiles(v, [site], sample.Live.City).Count == 1;
                string detailed = Show(sample, page: 8, size: 1);
                Assert(Allowed() && Show(sample).Contains(key) && !Show(sample).Contains(mapped) &&
                    detailed.Contains(mapped) && !detailed.Contains(key) && detailed.Contains("Industry=+3]" + scope) &&
                    !Show(sample, size: 1).Contains(mapped) && !Show(sample, page: 8, size: 1, compact: true).Contains(mapped),
                    "Only rendered terrain inputs should qualify a long label.");
                site.Synergies.Add(new() { TileIndex = cell.TileIndex, Direction = "East", SynergyState = "None" });
                Assert(!Allowed(), "Explored terrain was reused as a visible synergy.");
                site.Synergies.RemoveAt(site.Synergies.Count - 1);
                cell.VisibilityState = "Unexplored";
                Assert(!Allowed(), "Unexplored terrain was accepted.");
                cell.VisibilityState = sight;
                cell.TerritoryIndex = 99;
                Assert(!Allowed(), "A source outside the city's known territories was accepted.");
            }
        });

        run("R296 map_city accounts for explored providers without changing the shared long labels", () =>
        {
            var sample = Make(1);
            var v = sample.View;
            var site = sample.Live.Build.ValidPlacementTiles.Single();
            var provider = site.ExploitationTiles.Single().Providers.Single();
            var at = v.Meta.WorldWidth + 3;
            provider.TileIndex = at;
            v.Map.ExploredHexTiles.Add(new() { TileIndex = at, Column = 3, Row = 1,
                TerritoryIndex = 3, VisibilityState = "Detected" });
            var shared = LiveMapDatabase.PlacementComponents(site);
            Assert(InspectionAndMetaToolHandler.ProjectLivePlacementTiles(v, [site], sample.Live.City).Count == 1 &&
                Show(sample).Contains(mapped) && shared.Contains("Food=0, Industry=+3]" + scope) &&
                Rows(Show(sample)).Single().Contains(shared), "Provider scope was lost or the long label was rewritten.");
            v.Meta.BridgeVersion = "0.6.19";
            Assert(!Show(sample).Contains(mapped) && Show(sample) == Show(sample, plain: true),
                "A current scope hint was retrofitted to an earlier protocol.");
        });

        run("R296 map_city keeps the selected tooltip separate from a compact placement list", () =>
        {
            foreach (string state in new[] { "Completed", "Timeout" })
            {
                var sample = Make(8, selected: state, selectedX: 8, lastSight: "ExploredFogged");
                string tooltip = LiveMapDatabase.FormatPlacementBreakdown(sample.Live.Selected, 8, 1);
                string text = CompactSelection(sample);
                var rows = Rows(text);
                Assert(text.StartsWith(tooltip + "\n", StringComparison.Ordinal) && rows.Length == 8 &&
                    !text.Contains(key) && !text.Contains("E#") && rows.All(r => !r.Contains("Exploit #")) &&
                    (state == "Completed"
                        ? tooltip.Contains("DistrictGain=[F:+5]") && tooltip.Contains("Industry=+3]" + scope) &&
                          text.Contains(mapped)
                        : tooltip.Contains("status=Timeout") && !text.Contains("Client terrain estimate") &&
                          !text.Contains(mapped)), "Compact mode lost a selected reading or promoted an unavailable one.");
            }
        });

        run("R296 map_city keeps the selected tooltip, timeouts, signed values and hidden neighbours separate", () =>
        {
            foreach (string state in new[] { "Completed", "Timeout" })
            {
                var sample = Make(10, selected: state);
                var site = sample.Live.Selected!;
                string Tip() => LiveMapDatabase.FormatPlacementBreakdown(site, 1, 1);
                string tip = Tip();
                var page = Show(sample);
                Assert(page.Contains(key) && Rows(page)[0] == Rows(Show(sample, true))[0] &&
                    !Rows(page)[0].Contains("E#") && tip == Tip() && !tip.Contains("E#") &&
                    (state == "Completed" ? tip.Contains("Exploit #") && tip.Contains("DistrictGain=[F:+5]") &&
                        tip.Contains("EngineNetDelta=[F:+4, Stab:0]") : tip.Contains("status=Timeout")),
                    "A tooltip was shortened or a failed selection gained a breakdown.");
                var v = sample.View;
                var selectedNeighbour = v.Map.ExploredHexTiles.Single(h => h.TileIndex == site.TileIndex - 1);
                selectedNeighbour.VisibilityState = "ExploredFogged";
                Assert(InspectionAndMetaToolHandler.ProjectLivePlacementTiles(v, [site],
                    v.Settlements.Single().SettlementGuid).Count == 0, "A hidden synergy became eligible.");
            }
        });

        run("R296 map_city replacement slots follow the current city and freeOnly removes the whole overbuild row", () =>
        {
            var sample = Make(7, rich: false);
            var city = sample.View.Settlements.Single();
            city.OwnDistrictsTotalCount = 1;
            city.Districts.Add(new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Food",
                Column = 1, Row = 1, TileIndex = sample.Live.Build.ValidPlacementTiles[0].TileIndex });
            var offer = new AvailableConstructionDto { DefinitionName = "Extension_Base_Food",
                ImmediateCityGainLines = [new() { Label = "FoodWorkplaceNumberOfSlots", Gain = 3 }] };
            city.AvailableConstructions.Add(offer);
            string target = Rows(Show(sample))[0];
            Assert(target.Contains("ReplacesBuilt:") && target.Contains("[Slots:+3 Food]") &&
                !target.Contains("[Slots:+1 Food]"), "The generic slot count overrode a city reading.");
            Assert(Show(sample).Contains(key), "Unfiltered control lost its legend.");
            var filtered = Show(sample, free: true);
            Assert(!filtered.Contains(key) && Rows(filtered).Length == 6 && Rows(filtered).All(s => !s.Contains("ReplacesBuilt:")),
                "A removed overbuild reached a filtered page.");
            city.AvailableConstructions.Add(new() { DefinitionName = offer.DefinitionName,
                ImmediateCityGainLines = [new() { Label = "FoodWorkplaceNumberOfSlots", Gain = 8 }] });
            Assert(!Rows(Show(sample))[0].Contains("[Slots:"), "Duplicate offers chose a slot count by order.");
            city.AvailableConstructions.RemoveAt(city.AvailableConstructions.Count - 1);
            offer.ImmediateCityGainLines.Clear();
            Assert(!Rows(Show(sample))[0].Contains("[Slots:"), "Missing city data manufactured a slot count.");
            city.AvailableConstructions.Remove(offer);
            Assert(!Rows(Show(sample))[0].Contains("[Slots:"), "The current catalog has no such replacement.");
            sample.View.Meta.BridgeVersion = "0.6.16";
            Assert(Rows(Show(sample))[0].Contains("[Slots:+1 Food]"), "Historical fallback changed.");
        });

        run("R296 map_city requires the same unique district offer for slots and worker displacement", () =>
        {
            var sample = Make(1);
            var city = sample.View.Settlements.Single();
            const string old = "Extension_Base_Food";
            city.OwnDistrictsTotalCount = 1;
            city.Districts.Add(new() { DistrictType = "Extension", DefinitionName = old,
                Column = 1, Row = 1, TileIndex = sample.Live.Build.ValidPlacementTiles.Single().TileIndex });
            city.Workplaces = [new() { WorkplaceType = "Food", AssignedPopulation = 2, MaxSlots = 2 }];
            var farmer = new AvailableConstructionDto { DefinitionName = old, Category = "ExtensionDistrict",
                EffectLines = ["+1 Farmer Slot"] };
            var worker = new AvailableConstructionDto { DefinitionName = old, Category = "ExtensionDistrict",
                EffectLines = ["+1 Worker Slot"] };
            string Row() => Rows(Show(sample)).Single();
            static bool Unconfirmed(string row) => row.Contains("ReplacesBuilt:") &&
                !row.Contains("[Slots:") && !row.Contains("[DisplacesFullSlotWorker:");
            city.AvailableConstructions.Add(farmer);
            Assert(Row().Contains("[Slots:+1 Farmer Slot]") && Row().Contains("[DisplacesFullSlotWorker: Food 2/2 FULL"),
                "A unique district effect and the matching full workplace were ignored.");
            city.Workplaces.Single().AssignedPopulation = 1;
            Assert(Row().Contains("[Slots:+1 Farmer Slot]") && !Row().Contains("[DisplacesFullSlotWorker:"),
                "An unfilled workplace was reported as full.");
            city.Workplaces.Single().AssignedPopulation = 2;
            city.AvailableConstructions.Add(worker);
            Assert(Unconfirmed(Row()), "The first matching offer invented displacement.");
            city.AvailableConstructions.Reverse();
            Assert(Unconfirmed(Row()), "Reordering duplicate offers selected a source.");
            city.AvailableConstructions.Remove(farmer);
            Assert(Row().Contains("[Slots:+1 Worker Slot]") && !Row().Contains("[DisplacesFullSlotWorker:"),
                "A full food workplace was attributed to an industry effect.");
            city.AvailableConstructions.Remove(worker);
            Assert(Unconfirmed(Row()), "A missing offer supplied a slot.");
            city.OwnDistrictsTotalCount = null;
            city.BuiltInfrastructuresObserved = null;
            city.CurrentProductionInvested = null;
            city.Districts.Single().AllowsBoroughExtension = null;
            Assert(Unconfirmed(Row()), "Missing current metadata enabled a historical assumption.");
            sample.View.Meta.BridgeVersion = "0.6.16";
            Assert(Row().Contains("[Slots:+1 Food]") && Row().Contains("[DisplacesFullSlotWorker: Food 2/2 FULL"),
                "Legacy workplace fallback changed.");
        });
    }
}
