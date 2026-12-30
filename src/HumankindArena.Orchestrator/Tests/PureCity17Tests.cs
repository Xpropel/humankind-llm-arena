using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureCity17Tests(Action<string, Action> Run)
    {
        RunPlacementScope54Tests(Run);
        Run("City17. Unknown quotes, genuine zero and timers retain different wire values", () =>
        {
            var offer = new AvailableConstructionDto { DefinitionName = "district", ProductionCost = 80 };
            Assert(offer.ExactTurnsToBuild == null && new TechnologyNodeDto().ExactTurnsRemaining == null &&
                   new QueuedConstructionDto().TurnsRemainingEstimate == null &&
                   new QueuedTechnologyDto().TurnsRemainingEstimate == null, "Absent estimates became zero.");
            Assert(ConstructionQueueTiming.BuildLabel(offer, 4) == "20", "Client estimate missing.");
            offer.NumberOfProductionTurns = offer.ExactTurnsToBuild = 0;
            Assert(ConstructionQueueTiming.BuildLabel(offer, 4) == "0", "Native reserve-covered quote overridden.");
            offer.NumberOfProductionTurns = offer.ExactTurnsToBuild = 2;
            Assert(ConstructionQueueTiming.BuildLabel(offer, 4) == "2", "Native timing did not change with the row.");
            var queue = new QueuedConstructionDto { ProductionCost = 50,
                Presentation = new QueuePresentationDto { ConstructionFrame = 38, RemainingProductionTurns = 0 } };
            Assert(ConstructionQueueTiming.DisplayedTurns(queue) == 0 && queue.Presentation.InfluenceCost == null,
                "Zero from a known frame is a reading. Missing buyout is not free.");
            queue.Presentation.RemainingProductionTurns = int.MaxValue;
            Assert(ConstructionQueueTiming.DisplayedTurns(queue) == null, "Sentinel became a timer.");
            Assert(new EraStarDto().NextThreshold == null && new EraStarDto().FameReward == null &&
                   new FimsDto().Influence == null && new PowerInvestorDto().Threshold == null,
                "Missing optional data must remain unavailable.");
        });

        Run("City19 stale camp and annexation joins cannot disclose new occupants",()=>
        {
            var v=ExplicitQueueView();
            var own=v.Settlements.Single();
            own.MainTerritoryIndex=3;
            own.Status="City";
            own.Districts=[new(){DistrictGuid=51,TileIndex=77}];
            Assert(VisibleSettlementTargets.OwnStealTarget(own,3,77,51) &&
                !VisibleSettlementTargets.OwnStealTarget(own,3,76,51) &&
                !VisibleSettlementTargets.OwnStealTarget(own,3,77,52) &&
                !VisibleSettlementTargets.OwnStealTarget(own,4,77,51),
                "The annexation target must match the exact current district and territory.");
            own.Districts.Add(new(){DistrictGuid=52,TileIndex=77});
            Assert(!VisibleSettlementTargets.OwnStealTarget(own,3,77,51),"Duplicate tile matches a stale identity.");
            var redacted=new ActiveTerritoryStealDto{TerritoryIndex=3,TileIndex=77,DistrictGuid=51,RemainingTurns=0};
            own.ActiveTerritorySteals=[redacted];
            Assert(redacted.StealingArmyGuid==null && redacted.StealerEmpireIndex==null &&
                !EnginePanelInspector.FormatBeingStolenAlert(own).Contains("armyId="),
                "A hidden annexing army gained an identifier.");
            var camp=new SettlementCompleteState{Status="Camp",SettlementGuid=903,MainTerritoryIndex=4};
            v.Settlements.Add(camp);
            own.AttachableTerritories=[new(){CampSettlementGuid=903,TerritoryIndex=4,AttachCostExact=0},
                new(){CampSettlementGuid=904,TerritoryIndex=4},new(){CampSettlementGuid=903,TerritoryIndex=5}];
            VisibleSettlementTargets.Bind(v);
            Assert(own.AttachableTerritories.Single().AttachCostExact==0,"Stale links mixed into the current outpost.");
            camp.Status="City";
            VisibleSettlementTargets.Bind(v);
            Assert(own.AttachableTerritories.Count==0,"An upgraded city stayed available as an outpost.");
        });

        Run("City17. Native tooltip fields and all visible placements round-trip", () =>
        {
            var groups = Enumerable.Range(0, 9).Select(i => new DefinitionEffectGroupDto
            {
                Context = "conditional" + i,
                EffectLines = new() { new string('x', 1001) + i },
                NumericValues = new() { ["CurrentExperience"] = 0m, ["UpperExperienceThreshold"] = null },
                BooleanValues = new() { ["IsMaxLevel"] = false },
                CityGains = new() { new() { Label = "local", BaseValueCode = 0, TerritoryIndex = 2,
                    GainExact = 0.001m, Gain = 0.001f, GainRaw = 1 } }
            }).ToList();
            var payload = JsonSerializer.Serialize(new DefinitionInspectionDto { Groups = groups });
            var copy = JsonSerializer.Deserialize<DefinitionInspectionDto>(payload)!;
            Assert(copy.Groups.Count == 9 && copy.Groups[8].EffectLines.Single().EndsWith("8") &&
                   copy.Groups[8].NumericValues["CurrentExperience"] == 0m &&
                   copy.Groups[8].NumericValues["UpperExperienceThreshold"] == null &&
                   copy.Groups[8].CityGains[0].GainExact == 0.001m && !copy.Groups[8].BooleanValues["IsMaxLevel"],
                "A later group, long line, exact gain or false/null field was lost.");
            Assert(EnginePanelInspector.FormatCompactImmediateGains(copy.Groups[8].CityGains).Contains("Terr#2"),
                "Small native gains disappeared.");
            var offer = new AvailableConstructionDto { ValidPlacementTiles = Enumerable.Range(0, 129)
                .Select(i => new DistrictPlacementOptionDto { TileIndex = i }).ToList() };
            var saved = JsonSerializer.Deserialize<AvailableConstructionDto>(JsonSerializer.Serialize(offer))!;
            Assert(saved.ValidPlacementTiles.Count == 129 && saved.ValidPlacementTiles[128].TileIndex == 128,
                "A valid visible placement beyond the historical cap was omitted.");
        });

        Run("City17. Client projections preserve raw rows and refuse stale or foreign projects", () =>
        {
            var view = Batch2BaseView(3);
            var own = view.Settlements.Single();
            var row = new SettlementActionSummaryDto { OperationName = "cancel_project" };
            own.SettlementActionSummaries = new() { row };
            var project = new EmpireWideConstructionDto { EmpireIndex = view.Meta.EmpireIndex, DefinitionName = "shared",
                Status = "Freezed", IsAllocated = true, IsArtificialWonder = false, CanCancelNow = true };
            view.WondersAndProjects.EmpireWideConstructions = new() { project };
            bool Ready() => SettlementAdminProjection.Read(view, own).Any(x=>x.OperationName=="cancel_project");
            Assert(!Ready() && !row.CanDoNow && row.AvailabilityKnown == null, "An old row enabled a debug-only operation.");
            project.Status = "BoughtOut";
            Assert(!Ready(), "Bought-out project still cancellable.");
            project.Status = "InConstruction";
            project.EmpireIndex++;
            Assert(!Ready(), "Foreign project offered as current player's target.");
            var link = new AttachableTerritoryDto { CanAttachNow = true, AttachCurrency = "Influence" };
            Assert(!ExpansionQuote.CanAttach(view, link) && ExpansionQuote.Format(view, link).Contains("quote unavailable"),
                "Missing attachment price treated as free.");
        });

        Run("City19 selected tooltip binds request failures, refresh scope and placement gains", () =>
        {
            var tile=new DistrictPlacementOptionDto{TileIndex=77,Column=1,Row=1,TerritoryIndex=3,
                BreakdownRequestStatus="Timeout"};
            string Read()=>LiveMapDatabase.FormatPlacementBreakdown(tile,1,1);
            Assert(Read().Contains("status=Timeout") && !Read().Contains("OutpostRelocationLoss") &&
                !LiveMapDatabase.ValidPlacementTooltip(tile,null,null),"A tooltip timeout became a missing relocation quote.");
            tile.BreakdownRequestStatus="Completed";
            tile.BreakdownFailureFlags="InvalidPosition";
            Assert(Read().Contains("Flags=InvalidPosition") && !Read().Contains("DistrictGain=") &&
                !LiveMapDatabase.FormatPlacementBreakdown(tile,2,1).Contains("InvalidPosition"),
                "A placement refusal was hidden or linked to another cell.");
            tile.BreakdownFailureFlags="unrelated private description";
            Assert(!Read().Contains("private") && !LiveMapDatabase.ValidPlacementTooltip(tile,1,1),
                "Unrecognized text was exposed as a native flag.");
            tile.BreakdownFailureFlags="WrongParameters";
            tile.BreakdownDistrictGain=new(){Food=3};
            Assert(!Read().Contains("DistrictGain="),"Contradictory gains survived a refusal.");
            tile.BreakdownFailureFlags="None";
            Assert(Read().Contains("DistrictGain=[F:+3]"),"The matched component was lost.");
        });

        Run("City19 placement audit is scoped to one seat, item and result frame", () =>
        {
            var v=ExplicitQueueView(35);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            var city=v.Settlements.Single();
            var item=city.AvailableConstructions.Single(a=>a.DefinitionName=="Quarter");
            v.Map.ExploredHexTiles.Add(new(){TileIndex=78,Column=2,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"});
            int calls=0;
            bool wrongSeat=false,changed=false;
            Task<DistrictPlacementPreviewResponseDto?> Read(int seat,DistrictPlacementPreviewRequestDto request,CancellationToken token)
            {
                ++calls;
                Assert(seat==0 && request.Scope.Same(PlacementIdentity.For(v.Meta,city)) &&
                    request.SettlementGuid==city.SettlementGuid && request.DistrictDefinitionName=="Quarter",
                    "A different seat, city, project or queue was read.");
                bool selected=request.BreakdownColumn==1 && request.BreakdownRow==1;
                var point=new DistrictPlacementOptionDto{TileIndex=77,Column=1,Row=1,TerritoryIndex=3,
                    BuildTime=0,BuildTimeExact=0m,ExploitationTiles=[new(){TileIndex=78,HasExploitationDistrict=false,
                        TerrainGains=new(){Food=0}}],Synergies=[new(){TileIndex=78,Direction="East",SynergyState="None"}]};
                if(selected)
                {
                    point.BreakdownRequestStatus="Completed";
                    point.BreakdownFailureFlags="None";
                    point.HasExactEngineBreakdown=true;
                    point.BreakdownDistrictGain=new(){Industry=0,StealthDetection=0};
                }
                return Task.FromResult<DistrictPlacementPreviewResponseDto?>(new(){
                    ViewerEmpireIndex=wrongSeat?1:0,SettlementGuid=city.SettlementGuid,Scope=request.Scope,
                    DistrictDefinitionName=item.DefinitionName,RequestStatus="Completed",Succeeded=true,
                    ResultFrame=selected ? (changed?36:38) : 37,BreakdownColumn=request.BreakdownColumn,
                    BreakdownRow=request.BreakdownRow,ValidTiles=[point]});
            }
            LivePlayerAudit.PlacementEvidence Audit(params string[] args)=>LivePlayerAudit.ObservePlacementAsync(
                v,LivePlayerAudit.PlacementChoice.Parse(args),Read,CancellationToken.None).GetAwaiter().GetResult();
            var result=Audit("--seat","0");
            Assert(calls==2 && result.Status=="Completed" && result.ResultFrame==38 &&
                result.SelectionSha256?.Length==64 && result.TooltipStatus=="Completed" &&
                result.Fields is {} fields && fields.Contains("DistrictPlacementOptionDto.BuildTimeExact") &&
                fields.Contains("PlacementExploitationDto.HasExploitationDistrict") &&
                fields.Contains("PlacementSynergyDto.Direction") && fields.Contains("FimsDto.StealthDetection") &&
                !fields.Contains("DistrictPlacementOptionDto.OverallFims") &&
                !fields.Contains("PlacementExploitationDto.PreviousTerrainGains") && item.ValidPlacementTiles.Count==0,
                "On-demand evidence changed the source frame, lost zero/false, or counted unobserved fields.");
            Assert(Audit("--seat","1").Fields==null && calls==2,"Queried a different player.");
            Assert(Audit("--seat","0","--city","791","--definition","Quarter","--x","1","--y","1").Status=="Completed" &&
                calls==3,"The selected tooltip fetched unrelated rows.");
            changed=true;
            Assert(Audit("--seat","0").Fields==null && calls==5,"An older tooltip was merged into the site list.");
            changed=false;wrongSeat=true;
            Assert(Audit("--seat","0").Fields==null && calls==6,"Another player's reply reached placement evidence.");
            wrongSeat=false;
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(Audit("--seat","0").Fields==null && calls==7,"A hidden synergy entered the audit.");
        });

        Run("City17. Native placement components retain direction, tiny values and missing scopes", () =>
        {
            var row = new DistrictPlacementOptionDto
            {
                BuildTime = 0, BuildTimeExact = 0m, OverallFims = new() { Industry = 7 },
                ExploitationTiles = new() { new() { TileIndex = 9, HasExploitationDistrict = true,
                    PreviousTerrainGains = new() { Food = 1 }, TerrainGains = new() { Food = 1.001f } } },
                Synergies = new() { new() { TileIndex = 12, Direction = "NorthEast",
                    SynergyState = "NeighbourToNewDistrict", NewDistrictGains = new() { Money = -0.001f } } }
            };
            var components = LiveMapDatabase.PlacementComponents(row);
            Assert(components.Contains("Exploit #9") && components.Contains("F:+1.001") &&
                   components.Contains("NorthEast #12 NeighbourToNewDistrict") && components.Contains("M:-0.001") &&
                   components.Contains("neighbour [Unknown]") && row.SynergyOnNeighbourGain == null &&
                   row.ExploitationGain == null && row.OverallFims.Industry == 7,
                "A component was lost or collapsed into the independent native net output.");
            var source = V065Code("src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs");
            Assert(source.Contains("IsPositionExploredFor") && source.Contains("IsPositionVisibleFor") &&
                   source.Contains("PlayerPoiName(viewer,world,vt.TileIndex)") &&
                   source.Contains("if (!Visible(index))") && source.Contains("WorldPosition.GetTileIndexNeighbour") &&
                   source.Contains("CanExposeNativePreviewNetDelta(vt, viewer, game, world)") &&
                   source.Contains("IsTileUnrevealedResourceDeposit(viewer, world, vt.TileIndex, out _)") &&
                   source.Contains("IsTileUnrevealedResourceDeposit(viewer, world, expIdx, out _)") &&
                   source.Contains("optDto.NativeNetDelta = MapFimsPublic(vt.OverallFims)") &&
                   !source.Contains("optDto.OverallFims") && !source.Contains("optDto.PreviousFimsOnTile") &&
                   !source.Contains("optDto.SettlementGain") && !source.Contains("vt.FimsTier"),
                "A hidden deposit changed the shape of a result or desktop-only bonus data reached a seat.");
            foreach(string file in new[]{"SettlementAndEconomyOrders","WonderPlacementPreviewOrders"})
                Assert(!V065Code("src/HumankindLLMBridge/Orders/"+file+".cs").Contains(".FimsSortedValidTileIndexes"),
                    "A shared yield ranking still reveals hidden bonuses.");
            var breakdown=V065Code("src/HumankindLLMBridge/Orders/PlacementBreakdown.cs");
            Assert(breakdown.Contains("MapFimsPublic(request.DistrictGain)") &&
                !breakdown.Contains("request.ExploitationGain") && !breakdown.Contains("request.OutpostRelocationLoss"),
                "An unbound terrain component was released, or the independent district quote was lost.");
        });

        Run("City17. A missing pollution report and a real zero do not share a rendering", () =>
        {
            var v = Batch2BaseView(0);
            var e = v.Economy;
            e.PollutionEnabled = true;
            e.EmpirePollutionStock = 0;
            e.EmpirePollutionNet = -0.001f;
            e.GlobalPollutionStock = null;
            e.GlobalEndGamePollutionThreshold = 3200;
            var panel = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(panel.Contains("Empire=`0` (`-0.001/t`)") && panel.Contains("Global=`unknown/3200`"),
                "Threshold, missing global report, or tiny net pollution was rounded away.");
            e.GlobalPollutionStock = 0;
            Assert(EnginePanelInspector.InspectPanel(v, "economy", null).Contains("Global=`0/3200`"),
                "The global report was not refreshed when the stock reached zero.");
        });

        Run("City17. Exact prices, science reserves and matched head timers survive the player path", () =>
        {
            Assert(ExpansionQuote.Price(null, null) == "?" && ExpansionQuote.Price(0m, null) == "0" &&
                ExpansionQuote.Price(0.001m, 0f) == "0.001", "Missing, free and small native prices conflated.");
            var row = new QueuedConstructionDto { QueueIndex = 0, CurrentUiRemainingTurns = 0 };
            Assert(ConstructionQueueTiming.DisplayedTurns(row) == 0, "Zero from a matched UI head disappeared.");
            row.QueueIndex = 1;
            Assert(ConstructionQueueTiming.DisplayedTurns(row) == null, "A tail inherited the head timer.");
            row.QueueIndex=0;
            row.Presentation=new(){RemainingProductionTurns=3,ConstructionFrame=97};
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==3 && row.CurrentUiRemainingTurns==0,
                "The synchronized city snapshot overrode the matched private queue.");
            row.Presentation.RemainingProductionTurns=null;
            row.Presentation.Frozen=true;
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==null,
                "A paused queue inherited the other snapshot’s zero.");

            var a = CivicComparisonView();
            var b = CivicComparisonView();
            a.Technology = new();
            b.Technology = new() { ResearchStockExact = 0m, ResearchStockSource = "EmpireInfo.ResearchStock" };
            float? Delta() => SimulationOrderToolHandler.ObservedScienceStockDelta(a, b);
            Assert(ResearchQueueTiming.Stock(a.Technology) == "?" && ResearchQueueTiming.Stock(b.Technology) == "0" &&
                Delta() == null, "Missing science stock was compared as a zero.");
            a.Technology.ResearchStockExact = 1000000.001m;
            b.Technology.ResearchStockExact = 1000000.002m;
            Assert(Delta() == 0.001f, "Rounded both readings to float before subtracting.");
            b.Meta.LoadId = "reloaded";
            Assert(Delta() == null, "A reload generated a science receipt.");
        });

        Run("City17. Effect cards reject ambiguous rows and foreign or stale participation links", () =>
        {
            var v = CivicComparisonView();
            var city = v.Settlements.Single();
            var item = new AvailableConstructionDto { DefinitionName = "join", IsSharedParticipation = true };
            city.AvailableConstructions.Add(item);
            var list = v.WondersAndProjects.EmpireWideConstructions;
            var project = new EmpireWideConstructionDto { DefinitionName = "own-project", ParticipationDefinitionName = "join",
                IsAllocated = true, Status = "InConstruction", EmpireIndex = 2 };
            list.Add(project);
            v.WondersAndProjects.ArtificialWonders.Add(new() { DefinitionName = "unrelated", ParticipationDefinitionName = "join" });
            v.Meta.SandboxFrame = 4;
            int calls = 0;
            ToolProcessOutcome Card() => LiveEffectPanel.ReadAsync(v, v.Meta.EmpireIndex, "cities",
                $"effects:{city.SettlementGuid}:join", null, (viewer, req, _) =>
                {
                    calls++;
                    Assert(req.DefinitionName == (item.IsSharedParticipation == true ? "own-project" : "join"),
                        "The wrong project was queried.");
                    return Task.FromResult<DefinitionInspectionDto?>(new()
                    {
                        Succeeded = true, DefinitionType = req.DefinitionType, DefinitionName = req.DefinitionName,
                        Source = "Engine", ViewerEmpireIndex = viewer, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, Turn = v.Meta.Turn,
                        ContextCityId = req.ContextCityId, SandboxFrame = v.Meta.SandboxFrame,
                        Groups = { new() { EffectLines = { "same", "same" }, BooleanValues = { ["flag"] = false } } }
                    });
                }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(Card().ErrorCode == "EffectTargetUnavailable" && calls == 0, "A foreign project reached the bridge.");
            project.EmpireIndex = v.Meta.EmpireIndex;
            project.Status = "BoughtOut";
            Assert(!Card().Succeeded && calls == 0, "Finished project accepted.");
            project.Status = "Freezed";
            list.Add(project);
            Assert(!Card().Succeeded && calls == 0, "Duplicate projects accepted.");
            list.Remove(project);
            city.AvailableConstructions.Add(item);
            Assert(!Card().Succeeded && calls == 0, "Duplicate build entries accepted.");
            city.AvailableConstructions.Remove(item);
            v.Settlements.Add(city);
            Assert(!Card().Succeeded && calls == 0, "Duplicate cities accepted.");
            v.Settlements.Remove(city);
            var valid = Card();
            Assert(valid.Succeeded && valid.Feedback.Split("same").Length == 3 && valid.Feedback.Contains("flag: false"),
                "Duplicate engine effects, boolean false or own project missing.");
            item.IsSharedParticipation = false;
            Assert(Card().Succeeded && calls == 2, "Ordinary row followed an unrelated project link.");
            var request = new DefinitionInspectionRequestDto { DefinitionType = "constructible",
                DefinitionName = "EmpireWideConstructionParticipation_Test" };
            var dto = new DefinitionInspectionDto { DefinitionType = "constructible", DefinitionName = "Test",
                Succeeded = true, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, ViewerEmpireIndex = v.Meta.EmpireIndex,
                Turn = v.Meta.Turn, SandboxFrame = 4, Source = "Engine" };
            bool Matches() => DefinitionInspectionSession.MatchesRequest(request, dto, v);
            Assert(!Matches(), "Parent relationship guessed from a definition prefix.");
            dto.ResolvedFromParticipationName = request.DefinitionName;
            Assert(Matches(), "Native participation link was ignored.");
            dto.CacheHit = true;
            Assert(!Matches(), "Cached participation redirect accepted.");
        });

        Run("City17. The player can page complete definition groups, rows and unit flags", () =>
        {
            var v = CivicComparisonView();
            v.Meta.SandboxFrame = 8;
            var dto = new DefinitionInspectionDto { DefinitionType = "unit", DefinitionName = "Unit_Test",
                Succeeded = true, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, ViewerEmpireIndex = v.Meta.EmpireIndex,
                Turn = v.Meta.Turn, SandboxFrame = 8, Source = "Engine" };
            for (int i = 0; i < 9; ++i)
                dto.Groups.Add(new() { Label = $"group {i}", EffectLines = { new string('x', 3010) + "end " + i } });
            dto.Groups[8].BooleanValues.Add("IsNaval", false);
            dto.Groups[8].NumericValues.Add("HitPoints", 0m);
            dto.Groups[8].NumericValues.Add("AttackRange", null);
            dto.Groups[8].SimpleEffectLines.Add("local");
            dto.Groups[8].CityGains.Add(new() { Label = "local", GainExact = 0.001m, BaseValueCode = 0, TerritoryIndex = 7 });
            var script = new ScriptedObservations();
            using var http = new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") };
            using var bridge = new BridgeApiClient(http);
            BindDefinitionTest(bridge, v.Meta);
            var ctx = new ToolSessionContext(v.Meta.Turn, v.Meta.EmpireIndex, new(), bridge, null!, null!);
            ToolProcessOutcome Read(int page)
            {
                string json = JsonSerializer.Serialize(new { definitionType = "unit", definitionName = "Unit_Test", page, maxLines = 9 });
                return new InspectionAndMetaToolHandler().ExecuteAsync(ctx, new() { Id = "read", Name = "inspect_definition", ArgumentsJson = json },
                    TurnToolCatalog.AllSpecs["inspect_definition"], TurnToolCatalog.ParseArgumentsToStringMap("inspect_definition", json),
                    v, CancellationToken.None).GetAwaiter().GetResult();
            }
            Assert(Read(0).ErrorCode == "InvalidPage" && script.Requests.Count == 0, "Invalid page caused a read.");
            var joined = new System.Text.StringBuilder();
            for (int page = 1; page <= 100; ++page)
            {
                script.Add(dto);
                var result = Read(page);
                Assert(result.Succeeded && result.AuditedActions.Count == 0 &&
                       result.Feedback.StartsWith($"[Definition page {page}/") &&
                       result.Feedback.Length <= DefinitionInspectionCodes.MaxFormattedChars, "Wrong page or response budget.");
                joined.Append(result.Feedback[(result.Feedback.IndexOf('\n') + 1)..]);
                if (!result.Feedback.Contains("next page=")) break;
            }
            string card = joined.ToString();
            Assert(card == DefinitionInspectFormatter.FormatResult(dto, v, includeDiagnostics: false) &&
                   card.Contains(new string('x', 3010) + "end 8") && card.Contains("IsNaval: false") &&
                   card.Contains("HitPoints: 0") && card.Contains("AttackRange: Unknown") && card.Contains("Terr#7 local") &&
                   card.Contains("0.001") && !card.Contains("omitted") && !card.Contains("TRUNCATED"),
                "Player output lost a group, long row, exact city gain, unit zero or false flag.");
            script.Add(dto);
            Assert(Read(999).ErrorCode == "InvalidPage", "Out-of-range page fell back to the first page.");
        });

        Run("City17. Reserves and queue investments keep real prices across the HUD, queue and receipt", () =>
        {
            var view = Batch2BaseView(0);
            var city = view.Settlements.Single();
            city.CurrentProductionStock = null;
            city.CurrentProductionInvested = 0;
            Assert(ConstructionQueueTiming.ProductionStocks(city) == "Reserve=`Unknown`, QueueHeadInvested=`0`",
                "A missing reserve and an explicit zero head were conflated.");
            city.CurrentProductionStock = 0;
            city.CurrentProductionInvested = null;
            Assert(ConstructionQueueTiming.ProductionStocks(city) == "Reserve=`0`, QueueHeadInvested=`Unknown`",
                "An empty queue became zero progress or hid the real reserve.");
            // Representative magnitudes observed in the T300 snapshots.
            city.CurrentProductionStock = 137.17f;
            city.CurrentProductionInvested = 319.801m;
            const string expected = "Reserve=`137.17`, QueueHeadInvested=`319.801`";
            var row = new QueuedConstructionDto { DefinitionName = "ordinary", QueueIndex = 0, ConstructionId = 432,
                InvestedProduction = 319.801f, InvestedProductionExact = 319.801m, ProductionCost = 360, ProductionCostExact = 360m };
            city.ConstructionQueue = new() { row };
            Assert(V065Prompt(view).Contains(expected) &&
                EnginePanelInspector.SettlementIndex(view).Contains(expected) &&
                EnginePanelInspector.InspectPanel(view, "cities", city.SettlementGuid.ToString()).Contains(expected),
                "City panel, selector or prompt rounded the live reserve or the current order.");
            var after = new SettlementCompleteState { ConstructionQueue = { new() { DefinitionName = row.DefinitionName,
                QueueIndex = 1, ConstructionId = 432, InvestedProduction = 319.8f, InvestedProductionExact = 319.8m,
                ProductionCost = 360f, ProductionCostExact = 360m } } };
            var echo = EditableQueueToolHandler.FormatMoveInvestedIndustryEcho(row, after, 1);
            Assert(echo.Contains("WARNING") && echo.Contains("319.801 -> 319.8"), "Rounded away a genuine investment drop.");
            var moved = after.ConstructionQueue[0];
            moved.InvestedProductionExact = null;
            moved.InvestedProduction = -1;
            echo = EditableQueueToolHandler.FormatQueueBankedIndustryDeltaEcho(city, after);
            Assert(echo.Contains("unavailable") && !echo.Contains("dropped") && !echo.Contains("verified"),
                "Unknown progress was treated as lost or preserved.");
            city.Yields.Industry = .001f;
            row.ProductionCost = row.InvestedProduction = 1000000f;
            row.ProductionCostExact = 1000000.002m;
            row.InvestedProductionExact = 1000000.001m;
            var timing = ConstructionQueueTiming.For(row, city, view);
            Assert(timing.Progress == "1000000.001/1000000.002" && timing.Turns == 1 &&
                !ConstructionQueueTiming.IsParticipation(row, view), "Float rounding consumed the last production tick.");
            Assert(ConstructionQueueTiming.CatalogCost(new() { ProductionCost = -1f }) == "?" &&
                ConstructionQueueTiming.CatalogCost(new() { ProductionCostExact = .001m }) == "0.001",
                "Unpriced catalog entry or tiny price formatted incorrectly.");
        });

        Run("City17. Luxury resources use one native manufactory link without number or civic inference", () =>
        {
            var view = CivicComparisonView();
            var item = new EmpireResourceStateDto { Name = "Luxury21", LocalizedName = "Example", MapResourceName = "Resource17",
                HasAppeared = true, IsDiscovered = true, TotalAccessCount = 0.125f, WondrousDefinitionName = "Custom_Manufactory",
                ResourceDepositSupremacyRatio = .42f, ProducedAccessCount = 0, WorldTotalDepositsCount = 8, SupremacyRequiredCount = 4 };
            view.Economy.Resources = new() { item };
            string Notes() => EnginePanelInspector.FormatWondrousSupremacyLockNote("Custom_Manufactory", view);
            string Panel() => EnginePanelInspector.InspectPanel(view, "economy", null);
            var text = Panel();
            Assert(Notes().Contains(">=42%") && text.Contains("Custom_Manufactory") &&
                text.Contains("TotalAccess=`0.125`") && !text.Contains("Extension_Wondrous_Resource21") &&
                EnginePanelInspector.FormatWondrousSupremacyLockNote("Extension_Wondrous_Resource17", view).Length == 0,
                "Inferred a manufactory from an unrelated numeric suffix or rounded the access count.");
            view.Economy.Resources.Add(new() { Name = "Luxury19", HasAppeared = true, MapResourceName = "Resource06",
                WondrousDefinitionName = item.WondrousDefinitionName });
            Assert(Notes() == "" && !Panel().Contains("Custom_Manufactory"), "Ambiguous ledger link accepted.");
            view.Economy.Resources.RemoveAt(1);
            item.MapResourceName = "";
            Assert(Notes() == "" && !Panel().Contains("Custom_Manufactory"), "An unbound map resource was used.");
            item.MapResourceName = "Resource17";
            item.WondrousDefinitionName = "";
            Assert(Notes() == "" && !Panel().Contains("Extension_Wondrous_Resource"),
                "Missing district reference fabricated a manufactory.");
        });

        Run("City17. Unavailable production and prerequisite values survive the city page", () =>
        {
            var view = Batch2BaseView(1);
            var city = view.Settlements.Single();
            var blank = new AvailableConstructionDto();
            var need = new ResourceRequirementDto { ResourceName = "Resource17" };
            Assert(blank.ProductionCost == null && blank.MoneyInstantCost == null && blank.InfluenceInstantCost == null &&
                blank.PopulationInstantCost == null && need.MinimalLevelAccess == null && need.OptimalLevelAccess == null,
                "A missing quote or prerequisite became a free offer.");
            var queue = new QueuedConstructionDto { ProductionCost = 500 };
            Assert(ConstructionQueueTiming.For(queue, city, view).Progress == "?/500" &&
                ConstructionQueueTiming.For(queue, city, view).Turns == null &&
                ConstructionQueueTiming.BuildLabel(blank, 20) == "?" && ConstructionQueueTiming.CatalogCost(blank) == "?",
                "Unknown progress became a zero investment or fabricated duration.");
            var ledger = new EmpireResourceStateDto { Name = "Luxury21", MapResourceName = "Resource17",
                HasAppeared = true, IsDiscovered = false, TotalAccessCount = 1 };
            view.Economy.Resources = new() { ledger };
            blank.RequiredResources.Add(need);
            Assert(CatalogQuote.Access(view, blank, true) == "", "Undiscovered resource revealed.");
            ledger.IsDiscovered = true;
            need.MinimalLevelAccess = 0;
            Assert(CatalogQuote.Access(view, blank, true).Contains("min 0, optimal ?"), "Zero minimum or unavailable best lost.");
            var pool = new EmpireWideConstructionDto { EmpireIndex = view.Meta.EmpireIndex, DefinitionName = "project",
                ParticipationDefinitionName = "join", Status = "Freezed", Cost = 100, InvestedPercent = 0.5f };
            view.WondersAndProjects.EmpireWideConstructions = new() { pool };
            queue.DefinitionName = "join";
            Assert(ConstructionQueueTiming.For(queue, city, view).Progress == "?/100",
                "Rounded percentage turned into a false precise investment.");
            pool.InvestedExact = 49.987m;
            Assert(ConstructionQueueTiming.For(queue, city, view).Progress == "49.987/100", "Exact parent stock ignored.");
        });

        Run("City17. Growth loss requires a strictly negative stock with no guessed magnitude cap", () =>
        {
            var view = Batch2BaseView(1);
            var city = view.Settlements.Single();
            city.LiveMeasures = new() { Growth = new() { Stock = 0.002m, Limit = 1000001.125m, Net = 0m,
                Gain = 1000000.001m, Loss = -1000000.002m } };
            string Read() => EnginePanelInspector.InspectPanel(view, "cities", city.SettlementGuid.ToString());
            string text = Read();
            Assert(text.Contains("StockDelta=`-0.001/t`") && text.Contains("~`3`t to `-1` Pop loss") &&
                text.Contains("Box `0.002/1000001.125`"), "Tiny loss or large true stock limit rejected.");
            city.LiveMeasures.Growth.Gain = null;
            city.LiveMeasures.Growth.Stock = null;
            city.LiveMeasures.Growth.Net = null;
            text = Read();
            Assert(text.Contains("stock delta unavailable") && text.Contains("Box `?/1000001.125`") &&
                text.Contains("EngineNetFoodGrowth=`?/t`") && !text.Contains("t to `-1` Pop loss"),
                "An incomplete native measurement inherited a synthetic zero or stale growth forecast.");
            city.LiveMeasures.Growth.GainOrLoss = 0m;
            Assert(Read().Contains("StockDelta=`0/t`"), "The observed aggregate zero was lost.");
        });

        RunPureCity17TestsPart2(Run);
    }
}
