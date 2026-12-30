using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class EmpirePreviews17Tests
{
    private const int Seat = 1, KnownPeer = 2, UnmetPeer = 3, KnownMinor = 5, UnknownMinor = 9;
    private const int KnownReligion = 2, UnknownReligion = 7, ExploredTerritory = 7, UnexploredTerritory = 42;
    private const ulong OwnCityA = 101UL, OwnCityB = 102UL, ForeignCity = 999UL;
    private const ulong OwnNarrativeGuid = 5501UL, ForeignNarrativeGuid = 5599UL;
    private const string GameId = "game-emp-prev", LoadId = "load-emp-prev";
    private const int Turn = 48, BaseFrame = 50;

    internal static void RunAll()
    {
        TestSelectorParsing();
        TestCanQueryAndSafeResponseGuards();
        TestNarrativeParameterScope();
        TestFormatAndLiveReadAsyncEndToEnd();
        RunExtendedTests();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static (EmpireCompleteHumanView View, string TechOsmosisId, string CivicOsmosisId, string PassiveOsmosisId, string ForeignOsmosisId)
        BuildView(int frame = BaseFrame)
    {
        string techOsmId = PlayerEventIdentity.Offer(Seat, Turn, 0, KnownPeer, OwnCityA, "TechnologyForSale", "Tech_Era2_Feudalism", "");
        string civicOsmId = PlayerEventIdentity.Offer(Seat, Turn, 1, KnownPeer, OwnCityA, "CivicsShakedown", "Civics_Army01", "Civics_Army01_Choice01");
        string passiveOsmId = PlayerEventIdentity.Offer(Seat, Turn, 2, KnownPeer, OwnCityA, "ScientificOsmosis", "Tech_Era2_Feudalism", "");
        string foreignOsmId = PlayerEventIdentity.Offer(KnownPeer, Turn, 3, Seat, ForeignCity, "TechnologyForSale", "Tech_Era2_Feudalism", "");

        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, NumberOfMajorEmpires = 4, GameId = GameId, LoadId = LoadId,
                Turn = Turn, SandboxFrame = frame, WorldWidth = 64, WorldHeight = 32,
                BridgeVersion = "0.6.17", IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = Seat, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = KnownPeer, IsSelf = false, IsAlive = true }
                }
            }
        };

        v.Settlements.Add(new SettlementCompleteState { SettlementGuid = OwnCityA, Name = "Babylon", Status = "City", MainTerritoryIndex = ExploredTerritory });
        v.Settlements.Add(new SettlementCompleteState { SettlementGuid = OwnCityB, Name = "Ur", Status = "City", MainTerritoryIndex = ExploredTerritory });

        v.Settlements[0].AvailableConstructions.Add(new() { DefinitionName="NationalProject_MarsColony", Category="NationalProject" });
        v.Map.HexTilesIncluded = true;
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = ExploredTerritory, Name = "Mesopotamia", OwnerEmpireIndex = Seat });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 10, Column = 10, Row = 0, TerritoryIndex = ExploredTerritory, VisibilityState = "LiveVisible" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 11, Column = 11, Row = 0, TerritoryIndex = ExploredTerritory, VisibilityState = "ExploredFogged" });

        v.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
        {
            EventGuid = OwnNarrativeGuid, DefinitionName = "NarrativeEvent_Flood", Title = "Great Flood", LocalizationArgs = new() { "Babylon" }
        });

        v.CultureAndCivics.ActiveOsmosisEvents.AddRange(new[]
        {
            new CulturalOsmosisDto { PlayerEventId = techOsmId, PoolAllocationIndex = 0, Receiver = Seat, InfluencerEmpireIndex = KnownPeer, OsmosisType = "TechnologyForSale", ItemName = "Tech_Era2_Feudalism", SettlementGuid = OwnCityA },
            new CulturalOsmosisDto { PlayerEventId = civicOsmId, PoolAllocationIndex = 1, Receiver = Seat, InfluencerEmpireIndex = KnownPeer, OsmosisType = "CivicsShakedown", ItemName = "Civics_Army01", CivicChoiceName = "Civics_Army01_Choice01", SettlementGuid = OwnCityA },
            new CulturalOsmosisDto { PlayerEventId = passiveOsmId, PoolAllocationIndex = 2, Receiver = Seat, InfluencerEmpireIndex = KnownPeer, OsmosisType = "ScientificOsmosis", ItemName = "Tech_Era2_Feudalism", SettlementGuid = OwnCityA },
            new CulturalOsmosisDto { PlayerEventId = foreignOsmId, PoolAllocationIndex = 3, Receiver = KnownPeer, InfluencerEmpireIndex = Seat, OsmosisType = "TechnologyForSale", ItemName = "Tech_Era2_Feudalism", SettlementGuid = ForeignCity }
        });

        v.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = KnownReligion, Name = "Polytheism" });
        v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = KnownPeer,
            OtherIsAlive = true,
            IsFullyKnown = true,
            DiplomaticState = "Peace"
        });
        v.Diplomacy.MinorTreatyNames=["TradingCharter","AdditionalTreaty"];
        v.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto { MinorEmpireIndex = KnownMinor, Name = "Sumer" });

        return (v, techOsmId, civicOsmId, passiveOsmId, foreignOsmId);
    }

    private static NativeEmpireQueryRequest BaseReq(string kind) => new()
    {
        Viewer = Seat, GameId = GameId, LoadId = LoadId, Turn = Turn, Kind = kind
    };

    private static void TestSelectorParsing()
    {
        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:outputs:Food:Science:2", out var r1) &&
              r1 != null && r1.Kind == EmpirePreviewChecks.SettlementOutputsKind &&
              r1.SettlementGuid == 101UL && r1.OriginWorkplace == "Food" &&
              r1.DestinationWorkplace == "Science" && r1.MovedPopulationsCount == 2,
            "cities outputs selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("settlements", "101:outputs:industry:money:0", out var r1b) &&
              r1b != null && r1b.OriginWorkplace == "Industry" &&
              r1b.DestinationWorkplace == "Money" && r1b.MovedPopulationsCount == 0,
            "settlements outputs selector must normalize workplace names and allow 0 count.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "merge_liberate", out var r2) &&
              r2 != null && r2.Kind == EmpirePreviewChecks.CityMergeLiberateKind && !r2.SettlementGuid.HasValue,
            "merge_liberate selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("settlements", "101:merge_liberate", out var r2b) &&
              r2b != null && r2b.Kind == EmpirePreviewChecks.CityMergeLiberateKind && r2b.SettlementGuid == 101UL,
            "city-scoped merge_liberate selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:prereqs:Extension_Base_Food", out var r3) &&
              r3 != null && r3.Kind == EmpirePreviewChecks.ConstructiblePrereqsKind &&
              r3.SettlementGuid == 101UL && r3.DefinitionName == "Extension_Base_Food",
            "constructible prereqs selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("settlements", "101:terraformation:Terraformation_Forest", out var r4) &&
              r4 != null && r4.Kind == EmpirePreviewChecks.TerraformationKind &&
              r4.SettlementGuid == 101UL && r4.DefinitionName == "Terraformation_Forest",
            "terraformation selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("wonders", "project_cost:NationalProject_MarsColony", out var r5a) &&
              r5a != null && r5a.Kind == EmpirePreviewChecks.NationalProjectCostKind &&
              r5a.DefinitionName == "NationalProject_MarsColony" && !r5a.SettlementGuid.HasValue,
            "A shared project selector can omit the city. Dispatch must check its native kind.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("projects", "project_cost:NationalProject_MarsColony:101", out var r5b) &&
              r5b != null && r5b.Kind == EmpirePreviewChecks.NationalProjectCostKind &&
              r5b.DefinitionName == "NationalProject_MarsColony" && r5b.SettlementGuid == 101UL,
            "city-scoped project_cost selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("events", "narrative:5501", out var r6a) &&
              r6a != null && r6a.Kind == EmpirePreviewChecks.NarrativeEventKind &&
              r6a.NarrativeEventGuid == 5501UL && !r6a.ChoiceIndex.HasValue,
            "narrative selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("events", "narrative:5501:1", out var r6b) &&
              r6b != null && r6b.NarrativeEventGuid == 5501UL && r6b.ChoiceIndex == 1,
            "narrative selector with choice index must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("events", "osmosis:deadbeef01234567", out var r7a) &&
              r7a != null && r7a.Kind == EmpirePreviewChecks.CulturalOsmosisKind &&
              r7a.OsmosisEventId == "osmosis:deadbeef01234567",
            "osmosis:<hex> selector must parse to canonical osmosis:<hex>.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("events", "osmosis:osmosis:deadbeef01234567", out var r7b) &&
              r7b != null && r7b.Kind == EmpirePreviewChecks.CulturalOsmosisKind &&
              r7b.OsmosisEventId == "osmosis:deadbeef01234567",
            "osmosis:osmosis:<hex> selector must normalize to canonical osmosis:<hex>.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("religion", "details:2", out var r8a) &&
              r8a != null && r8a.Kind == EmpirePreviewChecks.FaithReligionKind &&
              r8a.ReligionIndex == 2 && !r8a.SettlementGuid.HasValue && !r8a.TerritoryIndex.HasValue,
            "religion details:<id> must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("religion", "details:2:city:101", out var r8b) &&
              r8b != null && r8b.ReligionIndex == 2 && r8b.SettlementGuid == 101UL && !r8b.TerritoryIndex.HasValue,
            "religion details:<id>:city:<cityId> must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("religion", "details:2:territory:7", out var r8c) &&
              r8c != null && r8c.ReligionIndex == 2 && !r8c.SettlementGuid.HasValue && r8c.TerritoryIndex == 7,
            "religion details:<id>:territory:<territoryIndex> must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("diplomacy", "E2:sphere", out var r9a) &&
              r9a != null && r9a.Kind == EmpirePreviewChecks.SphereMinorKind &&
              r9a.PartnerEmpireIndex == 2 && !r9a.MinorEmpireIndex.HasValue,
            "E2:sphere selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("diplomacy", "2:sphere", out var r9b) &&
              r9b != null && r9b.PartnerEmpireIndex == 2 && !r9b.MinorEmpireIndex.HasValue,
            "2:sphere selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("minors", "minor:5:relation", out var r9c) &&
              r9c != null && r9c.Kind == EmpirePreviewChecks.SphereMinorKind &&
              !r9c.PartnerEmpireIndex.HasValue && r9c.MinorEmpireIndex == 5,
            "minor:5:relation selector must parse on minors tab.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("diplomacy", "minor:5:relation", out var r9d) &&
              r9d != null && r9d.MinorEmpireIndex == 5,
            "minor:5:relation selector must parse on diplomacy tab.");

        (string? Tab, string? Target)[] invalid =
        {
            (null, "merge_liberate"), ("cities", null), ("cities", ""),
            ("military", "101:outputs:Food:Science:1"), ("diplomacy", "merge_liberate"), ("cities", "E2:sphere"),
            ("cities", "0:outputs:Food:Science:1"), ("cities", "101:outputs:Faith:Science:1"),
            ("cities", "101:outputs:Food:Science:-1"), ("cities", "101:outputs:Food:Science"),
            ("cities", "101:prereqs:"), ("cities", "0:prereqs:Extension_Base_Food"),
            ("cities", "101:prereqs:Has Space"), ("cities", "101:terraformation:"),
            ("wonders", "project_cost:"), ("wonders", "project_cost:NP_1:0"), ("wonders", "project_cost:NP_1:"),
            ("events", "narrative:0"), ("events", "narrative:notanumber"), ("events", "narrative:5501:-1"),
            ("events", "osmosis:"), ("events", "osmosis:   "), ("events", "osmosis:osmosis:"), ("events", "osmosis:a:b"),
            ("religion", "details:-1"), ("religion", "details:2:city:0"), ("religion", "details:2:territory:-1"),
            ("religion", "details:2:bogus:7"), ("religion", "details:2:city"),
            ("diplomacy", "E2:warscore"), ("diplomacy", "E-1:sphere"), ("diplomacy", ":sphere"),
            ("minors", "minor:-1:relation"), ("minors", "minor:5:other")
        };

        foreach (var (tab, target) in invalid)
        {
            Check(!LiveEmpirePreviewPanel.TryParseSelector(tab, target, out var bad) && bad == null,
                $"Invalid selector ({tab ?? "null"}, {target ?? "null"}) must be rejected.");
        }
    }

    private static void TestNarrativeParameterScope()
    {
        var a=BuildView().View;
        var b=BuildView(BaseFrame+1).View;
        var q=BaseReq(EmpirePreviewChecks.NarrativeEventKind);
        q.NarrativeEventGuid=OwnNarrativeGuid;
        var first=a.EventsAndNotifications.PendingNarrativeEvents.Single();
        var last=b.EventsAndNotifications.PendingNarrativeEvents.Single();
        first.LocalizationArgs=["Babylon","0"];
        last.LocalizationArgs=["Babylon","0"];
        List<NarrativeLocalizedParamDto> Project(params string[] src)=>
            EmpirePreviewChecks.NarrativeParameters(a,q,first.DefinitionName,src.Length,i=>src[i]);
        var p=new NarrativeEventDetailsPreviewDto{NarrativeEventGuid=OwnNarrativeGuid,
            LocalizedParams=Project("Babylon","0"),Choices=[new(){ChoiceIndex=0}]};
        var resp=new NativeEmpireQueryResponse{Selection=q,Succeeded=true,RequestStatus="Completed",
            SandboxFrame=BaseFrame+1,NarrativeEvent=p};
        bool Valid()=>EmpirePreviewChecks.SafeResponse(a,b,q,resp);
        Check(p.LocalizedParams.Count==2 && p.LocalizedParams[1].StringValue=="0" &&
            p.LocalizedParams.All(x=>x.FloatValue==null && x.Prefix==null && x.Suffix==null) && Valid(),
            "An observed string zero must survive without a fabricated float.");
        Check(Project("Babylon").Count==0 && Project("Babylon","private").Count==0 &&
            Project("0","Babylon").Count==0,"A partial or reordered native vector leaked.");
        var item=p.LocalizedParams[0];
        item.FloatValue=0;Check(!Valid(),"Unwritten float accepted.");item.FloatValue=null;
        item.Prefix="other";Check(!Valid(),"Unwritten prefix accepted.");item.Prefix=null;
        item.Suffix="other";Check(!Valid(),"Unwritten suffix accepted.");item.Suffix=null;
        last.LocalizationArgs[0]="changed";Check(!Valid(),"Changed arguments survived.");last.LocalizationArgs[0]="Babylon";
        last.TargetEntityGuid=ForeignCity;Check(!Valid(),"Target changed.");last.TargetEntityGuid=0;
        last.DefinitionName="different";Check(!Valid(),"Definition changed.");last.DefinitionName=first.DefinitionName;
        b.Meta.LoadId="other";Check(!Valid(),"Wrong load accepted.");b.Meta.LoadId=LoadId;
        q.Viewer=KnownPeer;Check(!Valid() && Project("Babylon","0").Count==0,"Other seat accepted.");q.Viewer=Seat;
        a.EventsAndNotifications.PendingNarrativeEvents.Add(first);
        Check(!Valid() && Project("Babylon","0").Count==0,"Duplicate story authorized a preview.");
        a.EventsAndNotifications.PendingNarrativeEvents.RemoveAt(1);
        first.TargetEntityGuid=last.TargetEntityGuid=ForeignCity;
        Check(!Valid() && Project("Babylon","0").Count==0,"Foreign target authorized its own parameters.");
        first.TargetEntityGuid=last.TargetEntityGuid=OwnCityA;
        Check(Valid(),"Own settlement lost its valid parameters.");
        first.LocalizationArgs.Clear();
        Check(!Valid(),"A redacted vector was accepted.");
        p.LocalizedParams=EmpirePreviewChecks.NarrativeParameters(a,q,first.DefinitionName,2,
            _=>throw new InvalidOperationException("Read unapproved argument."));
        Check(p.LocalizedParams.Count==0 && Valid(),"Redacted text blocked the legal choices.");
    }

    private static void TestCanQueryAndSafeResponseGuards()
    {
        var (view, techOsmId, _, passiveOsmId, foreignOsmId) = BuildView(BaseFrame);
        var (afterFrame51, _, _, _, _) = BuildView(BaseFrame + 1);
        var (regressedView, _, _, _, _) = BuildView(BaseFrame - 1);

        // Settlement ownership
        var ownOut = BaseReq(EmpirePreviewChecks.SettlementOutputsKind);
        ownOut.SettlementGuid = OwnCityA; ownOut.OriginWorkplace = "Food"; ownOut.DestinationWorkplace = "Science"; ownOut.MovedPopulationsCount = 1;
        Check(EmpirePreviewChecks.CanQuery(view, ownOut), "Own settlement_outputs must pass CanQuery.");

        var foreignOut = BaseReq(EmpirePreviewChecks.SettlementOutputsKind);
        foreignOut.SettlementGuid = ForeignCity; foreignOut.OriginWorkplace = "Food"; foreignOut.DestinationWorkplace = "Science"; foreignOut.MovedPopulationsCount = 1;
        Check(!EmpirePreviewChecks.CanQuery(view, foreignOut), "Foreign settlement_outputs must fail CanQuery.");

        var wrongSeat = BaseReq(EmpirePreviewChecks.CityMergeLiberateKind);
        wrongSeat.Viewer = KnownPeer;
        Check(!EmpirePreviewChecks.CanQuery(view, wrongSeat), "Wrong viewer must fail CanQuery.");

        // Narrative & osmosis ownership
        var ownNarr = BaseReq(EmpirePreviewChecks.NarrativeEventKind); ownNarr.NarrativeEventGuid = OwnNarrativeGuid;
        Check(EmpirePreviewChecks.CanQuery(view, ownNarr), "Own narrative event must pass CanQuery.");
        var foreignNarr = BaseReq(EmpirePreviewChecks.NarrativeEventKind); foreignNarr.NarrativeEventGuid = ForeignNarrativeGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, foreignNarr), "Foreign narrative event must fail CanQuery.");

        var ownOsm = BaseReq(EmpirePreviewChecks.CulturalOsmosisKind); ownOsm.OsmosisEventId = techOsmId;
        Check(EmpirePreviewChecks.CanQuery(view, ownOsm), "Own TechnologyForSale osmosis must pass CanQuery.");
        var passiveOsm = BaseReq(EmpirePreviewChecks.CulturalOsmosisKind); passiveOsm.OsmosisEventId = passiveOsmId;
        Check(!EmpirePreviewChecks.CanQuery(view, passiveOsm), "Non-sale ScientificOsmosis must fail CanQuery.");
        var foreignOsm = BaseReq(EmpirePreviewChecks.CulturalOsmosisKind); foreignOsm.OsmosisEventId = foreignOsmId;
        Check(!EmpirePreviewChecks.CanQuery(view, foreignOsm), "Foreign-receiver osmosis must fail CanQuery.");

        // Religion / territory / major / minor visibility
        var relReq = BaseReq(EmpirePreviewChecks.FaithReligionKind); relReq.ReligionIndex = KnownReligion; relReq.TerritoryIndex = ExploredTerritory;
        Check(EmpirePreviewChecks.CanQuery(view, relReq), "Known religion + explored territory must pass CanQuery.");
        var badRel = BaseReq(EmpirePreviewChecks.FaithReligionKind); badRel.ReligionIndex = UnknownReligion;
        Check(!EmpirePreviewChecks.CanQuery(view, badRel), "Unknown religion must fail CanQuery.");
        var badTerr = BaseReq(EmpirePreviewChecks.FaithReligionKind); badTerr.ReligionIndex = KnownReligion; badTerr.TerritoryIndex = UnexploredTerritory;
        Check(!EmpirePreviewChecks.CanQuery(view, badTerr), "Unexplored territory must fail CanQuery.");
        var unmetSphere = BaseReq(EmpirePreviewChecks.SphereMinorKind); unmetSphere.PartnerEmpireIndex = UnmetPeer;
        Check(!EmpirePreviewChecks.CanQuery(view, unmetSphere), "Unmet major empire sphere must fail CanQuery.");
        var selfSphere = BaseReq(EmpirePreviewChecks.SphereMinorKind); selfSphere.PartnerEmpireIndex = Seat;
        Check(!EmpirePreviewChecks.CanQuery(view, selfSphere), "Self sphere query must fail CanQuery.");
        var unknownMinorReq = BaseReq(EmpirePreviewChecks.SphereMinorKind); unknownMinorReq.MinorEmpireIndex = UnknownMinor;
        Check(!EmpirePreviewChecks.CanQuery(view, unknownMinorReq), "Unknown minor faction must fail CanQuery.");

        // SafeResponse: KnownEmpireFollowers FoW + duplicate check
        var goodRelResp = new NativeEmpireQueryResponse
        {
            Selection = relReq, SandboxFrame = BaseFrame + 1, Succeeded = true, RequestStatus = "Completed",
            FaithAndReligion = new FaithAndReligionPreviewDto
            {
                ReligionIndex = KnownReligion, TerritoryIndex = ExploredTerritory,
                KnownEmpireFollowers = new List<ReligionEmpireFollowerDto>
                {
                    new() { EmpireIndex = Seat, IsStateReligion = true, HolySitesCount = 1, FollowersCount = 12 },
                    new() { EmpireIndex = KnownPeer, IsStateReligion = false, HolySitesCount = 0, FollowersCount = 3 }
                }
            }
        };
        Check(EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "Known-only followers must pass SafeResponse.");

        goodRelResp.FaithAndReligion.KnownEmpireFollowers.Add(new() { EmpireIndex = UnmetPeer, IsStateReligion = false, HolySitesCount = 0, FollowersCount = 9 });
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "Unmet empire in KnownEmpireFollowers must fail SafeResponse.");
        goodRelResp.FaithAndReligion.KnownEmpireFollowers.RemoveAt(2);

        goodRelResp.FaithAndReligion.KnownEmpireFollowers.Add(new() { EmpireIndex = KnownPeer, IsStateReligion = false, HolySitesCount = 0, FollowersCount = 3 });
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "Duplicate empire in KnownEmpireFollowers must fail SafeResponse.");
        goodRelResp.FaithAndReligion.KnownEmpireFollowers.RemoveAt(2);

        // SafeResponse: KnownEmpirePatronageStocks FoW check
        var minorReq = BaseReq(EmpirePreviewChecks.SphereMinorKind); minorReq.MinorEmpireIndex = KnownMinor;
        var goodMinorResp = new NativeEmpireQueryResponse
        {
            Selection = minorReq, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            SphereAndMinor = new SphereAndMinorPreviewDto
            {
                MinorEmpireIndex = KnownMinor,
                KnownEmpirePatronageStocks = new List<EmpirePatronageStockDto>
                {
                    new() { EmpireIndex = Seat, PatronageStockExact = 45m },
                    new() { EmpireIndex = KnownPeer, PatronageStockExact = 10m }
                }
            }
        };
        Check(EmpirePreviewChecks.SafeResponse(view, view, minorReq, goodMinorResp), "Known-only patronage stocks must pass SafeResponse.");
        goodMinorResp.SphereAndMinor.KnownEmpirePatronageStocks.Add(new() { EmpireIndex = UnmetPeer, PatronageStockExact = 99m });
        Check(!EmpirePreviewChecks.SafeResponse(view, view, minorReq, goodMinorResp), "Unmet empire in KnownEmpirePatronageStocks must fail SafeResponse.");
        goodMinorResp.SphereAndMinor.KnownEmpirePatronageStocks.RemoveAt(2);

        // SafeResponse: Monotonic SandboxFrame checks
        goodRelResp.SandboxFrame = BaseFrame;
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "SandboxFrame < after.SandboxFrame must fail SafeResponse.");
        goodRelResp.SandboxFrame = BaseFrame - 1;
        Check(!EmpirePreviewChecks.SafeResponse(view, view, relReq, goodRelResp), "SandboxFrame < before.SandboxFrame must fail SafeResponse.");
        goodRelResp.SandboxFrame = BaseFrame + 1;
        Check(!EmpirePreviewChecks.SafeResponse(view, regressedView, relReq, goodRelResp), "after.SandboxFrame < before.SandboxFrame must fail SafeResponse.");
        goodRelResp.SandboxFrame = null;
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "Null SandboxFrame must fail SafeResponse.");
        goodRelResp.SandboxFrame = BaseFrame + 1;

        // SafeResponse: Single-kind payload exclusivity
        goodRelResp.NationalProjectCost = new NationalProjectCostPreviewDto { DefinitionName = "Leak" };
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, goodRelResp), "Multi-payload response must fail SafeResponse.");
        goodRelResp.NationalProjectCost = null;

        var emptyPayload = new NativeEmpireQueryResponse { Selection = relReq, SandboxFrame = BaseFrame + 1, Succeeded = true, RequestStatus = "Completed" };
        Check(!EmpirePreviewChecks.SafeResponse(view, afterFrame51, relReq, emptyPayload), "Missing payload for requested kind must fail SafeResponse.");

        // SafeResponse: Terraformation FoW explored tile guard
        var terraReq = BaseReq(EmpirePreviewChecks.TerraformationKind); terraReq.SettlementGuid = OwnCityA; terraReq.DefinitionName = "Terraformation_Forest";
        var terraResp = new NativeEmpireQueryResponse
        {
            Selection = terraReq, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            Terraformation = new TerraformationPreviewDto
            {
                SettlementGuid = OwnCityA, TerraformationName = "Terraformation_Forest",
                ValidTiles = new List<TerraformationValidTileDto> { new() { TileIndex = 10, Column = 10, Row = 0 } }
            }
        };
        Check(EmpirePreviewChecks.SafeResponse(view, view, terraReq, terraResp), "Explored terraformation tile must pass SafeResponse.");
        terraResp.Terraformation.ValidTiles.Add(new() { TileIndex = 999, Column = 1, Row = 1 });
        Check(!EmpirePreviewChecks.SafeResponse(view, view, terraReq, terraResp), "Unexplored terraformation tile must fail SafeResponse.");

        // SafeResponse: CityMergeAndLiberate foreign/self-merge guard
        var mergeReq = BaseReq(EmpirePreviewChecks.CityMergeLiberateKind);
        var badMergeResp = new NativeEmpireQueryResponse
        {
            Selection = mergeReq, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            CityMergeAndLiberate = new CityMergeAndLiberatePreviewDto
            {
                MergeOptions = new List<CityMergeOptionPreviewDto>
                {
                    new() { IntoCityGuid = OwnCityA, ToMergeCityGuid = ForeignCity, CanBeMerge = false }
                }
            }
        };
        Check(!EmpirePreviewChecks.SafeResponse(view, view, mergeReq, badMergeResp), "Foreign city in CityMergeAndLiberate must fail SafeResponse.");
        badMergeResp.CityMergeAndLiberate.MergeOptions[0].ToMergeCityGuid = OwnCityA;
        Check(!EmpirePreviewChecks.SafeResponse(view, view, mergeReq, badMergeResp), "Self-merge in CityMergeAndLiberate must fail SafeResponse.");
    }

    private static void TestFormatAndLiveReadAsyncEndToEnd()
    {
        var (view, techOsmId, civicOsmId, _, _) = BuildView(BaseFrame);

        ToolProcessOutcome RunLive(string tab, string selector, Func<NativeEmpireQueryRequest, NativeEmpireQueryResponse?> builder, string? page = null) =>
            LiveEmpirePreviewPanel.ReadAsync(
                view, Seat, Turn, tab, selector, page,
                (q, _, _) => Task.FromResult(builder(q)),
                CancellationToken.None).GetAwaiter().GetResult();

        // 1. settlement_outputs (exact decimals, 0, negative, explicit null -> unknown)
        var outRes = RunLive("cities", "101:outputs:Food:Science:2", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            SettlementOutputs = new SettlementOutputsPreviewDto
            {
                SettlementGuid = OwnCityA, OriginWorkplace = "Food", DestinationWorkplace = "Science", MovedPopulationsCount = 2,
                GrowthNetExact = -2.5m, ProductionNetExact = 18m, MoneyNetExact = 0m, ScienceNetExact = 24.75m,
                GrowthGainInPercentExact = -12.5m, PublicOrderTargetInPercentExact = 85m, PublicOrderGainInPercentExact = null,
                PopFood = 1, PopIndustry = 3, PopMoney = 0, PopScience = 4
            }
        });
        Check(outRes.Succeeded &&
              outRes.Feedback.Contains("Babylon (`cityId=101`)") &&
              outRes.Feedback.Contains("Origin=`Food` -> Destination=`Science` | MovedPop=`2`") &&
              outRes.Feedback.Contains("Growth=`-2.5`") && outRes.Feedback.Contains("Money=`0`") &&
              outRes.Feedback.Contains("Science=`+24.75`") && outRes.Feedback.Contains("PublicOrderGain%=`unknown`") &&
              outRes.Feedback.Contains("Food=`1`, Industry=`3`, Money=`0`, Science=`4`"),
            $"settlement_outputs formatting mismatch:\n{outRes.Feedback}");

        // 2. city_merge_liberate
        var mergeRes = RunLive("cities", "merge_liberate", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            CityMergeAndLiberate = new CityMergeAndLiberatePreviewDto
            {
                MergeOptions = new() { new() { IntoCityGuid = OwnCityA, ToMergeCityGuid = OwnCityB, CanBeMerge = false, CostExact = 450.5m, FailureFlags = "CitiesNotAdjacent" } },
                LiberateOptions = new()
                {
                    new() { CityGuid = OwnCityA, CanLiberate = true, CanDetachAllTerritories = false },
                    new() { CityGuid = OwnCityB, CanLiberate = null, CanDetachAllTerritories = true }
                }
            }
        });
        Check(mergeRes.Succeeded &&
              mergeRes.Feedback.Contains("Babylon (`cityId=101`) <- Ur (`cityId=102`)") &&
              mergeRes.Feedback.Contains("CanBeMerge=`false`, Cost=`450.5`, FailureFlags=`CitiesNotAdjacent`") &&
              mergeRes.Feedback.Contains("CanLiberate=`true`, CanDetachAllTerritories=`false`") &&
              mergeRes.Feedback.Contains("CanLiberate=`unknown`, CanDetachAllTerritories=`true`"),
            $"city_merge_liberate formatting mismatch:\n{mergeRes.Feedback}");

        // 3. constructible_prereqs. A public unlock can be inspected before
        // it is buildable. Preserve the original formatter assertions below.
        view.Technology.AllTechnologies.Add(new(){DefinitionName="Tech_Knights",
            NativeUnlocks=[new(){UnlockType="Constructible",UnlockElementName="Unit_Era2_Knight"}]});
        view.Economy.Resources.Add(new(){MapResourceName="Horses",Name="Strategic01",
            IsDiscovered=true,HasAppeared=true,HaveGodAccess=false,IsStrategic=true});
        var prereqRes = RunLive("cities", "101:prereqs:Unit_Era2_Knight", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            ConstructiblePrereqs = new ConstructiblePrereqsPreviewDto
            {
                SettlementGuid = OwnCityA, DefinitionName = "Unit_Era2_Knight",
                MissingResourceMalusRatioExact = 0.25m, AnyMissingDistricts = true,
                Resources = new() { new() { Resource = "Horses", ResourceDefinitionName = "Strategic01", MinimalLevelAccessExact = 1m, OptimalLevelAccessExact = 2m } },
                DistrictPrereqs = new() { new() { CurrentDistrictCount = 0, DesiredDistrictCount = 1, IsValid = false, DistrictDescriptorName = "Descriptor_Stables", Text = "Requires Stables" } }
            }
        });
        Check(prereqRes.Succeeded &&
              prereqRes.Feedback.Contains("MissingResourceMalusRatio**: `0.25`") &&
              prereqRes.Feedback.Contains("AnyMissingDistricts**: `true`") &&
              prereqRes.Feedback.Contains("`Horses` (Def=`Strategic01`): Minimal=`1`, Optimal=`2`") &&
              prereqRes.Feedback.Contains("`0/1` | IsValid=`false` | Descriptor=`Descriptor_Stables` | Text=Requires Stables"),
            $"constructible_prereqs formatting mismatch:\n{prereqRes.Feedback}");

        // 4. national_project_cost
        var projRes = RunLive("wonders", "project_cost:NationalProject_MarsColony:101", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            NationalProjectCost = new NationalProjectCostPreviewDto
            {
                DefinitionName = "NationalProject_MarsColony", SettlementGuid = OwnCityA,
                StartingProductionExact = 120m, LeftProductionCostExact = 880.25m
            }
        });
        Check(projRes.Succeeded &&
              projRes.Feedback.Contains("`NationalProject_MarsColony`") &&
              projRes.Feedback.Contains("Babylon (`cityId=101`)") &&
              projRes.Feedback.Contains("StartingProduction**: `120`") &&
              projRes.Feedback.Contains("LeftProductionCost**: `880.25`"),
            $"national_project_cost formatting mismatch:\n{projRes.Feedback}");

        // 5. narrative_event
        var narrRes = RunLive("events", $"narrative:{OwnNarrativeGuid}", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            NarrativeEvent = new NarrativeEventDetailsPreviewDto
            {
                NarrativeEventGuid = OwnNarrativeGuid,
                LocalizedParams = new() { new() { StringValue = "Babylon" } },
                Choices = new()
                {
                    new()
                    {
                        ChoiceIndex = 0, FailureFlags = "None", Failure = null,
                        Effects = new() { new() { EffectType = "ModifyIdeologicalAxis", AxisName = "Order", AxisDelta = 1, Localization = "+1 Authority" } },
                        IdeologyShifts = new()
                        {
                            new() { AxisName = "Order", CurrentOrientation = "Liberty", CurrentSection = 1, CurrentValue = 2, PreviewOrientation = "Authority", PreviewSection = 2, PreviewValue = 3 }
                        },
                        LostEffectLines = new() { "+5 Stability on City" },
                        NewEffectLines = new() { "+10% Industry on City" },
                        LostCostModifierLines = new() { "-5% Civic Cost" },
                        NewCostModifierLines = new() { "+5% Civic Cost" }
                    }
                }
            }
        });
        Check(narrRes.Succeeded &&
              narrRes.Feedback.Contains("NarrativeEvent_Flood") &&
              narrRes.Feedback.Contains("String=`Babylon`") && !narrRes.Feedback.Contains("Float=") &&
              narrRes.Feedback.Contains("Choice #0") &&
              narrRes.Feedback.Contains("Axis=`Order` | AxisDelta=`+1`") &&
              narrRes.Feedback.Contains("Current(`Liberty`, Section=`1`, Value=`2`) -> Preview(`Authority`, Section=`2`, Value=`3`)") &&
              narrRes.Feedback.Contains("+10% Industry on City") &&
              narrRes.Feedback.Contains("+5% Civic Cost"),
            $"narrative_event formatting mismatch:\n{narrRes.Feedback}");

        // 6a. cultural_osmosis (TechnologyForSale via direct `osmosis:<hex>`)
        var osmTechRes = RunLive("events", techOsmId, q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            CulturalOsmosis = new CulturalOsmosisPreviewDto
            {
                OsmosisEventId = techOsmId, EventType = "TechnologyForSale", ItemName = "Tech_Era2_Feudalism",
                TechnologyName = "Tech_Era2_Feudalism", TechnologyState = "Available",
                ResearchCostExact = 300m, ResearchInvestedPercentExact = 25.5m, RemainingTurns = 4, TechnologyEraIndex = 2,
                TechUnlocks = new() { "Unit_Era2_Knight" }, TechPrerequisites = new() { "Tech_Era1_Wheel" }
            }
        });
        Check(osmTechRes.Succeeded &&
              osmTechRes.Feedback.Contains("TechnologyForSale") &&
              osmTechRes.Feedback.Contains("Cost=`300`, Invested%=`25.5`, RemainingTurns=`4`") &&
              osmTechRes.Feedback.Contains("`Unit_Era2_Knight`") &&
              osmTechRes.Feedback.Contains("`Tech_Era1_Wheel`"),
            $"cultural_osmosis (tech) formatting mismatch:\n{osmTechRes.Feedback}");

        // 6b. cultural_osmosis (CivicsShakedown via double-prefixed `osmosis:osmosis:<hex>`)
        var osmCivicRes = RunLive("events", "osmosis:" + civicOsmId, q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            CulturalOsmosis = new CulturalOsmosisPreviewDto
            {
                OsmosisEventId = civicOsmId, EventType = "CivicsShakedown", ItemName = "Civics_Army01",
                ChoiceName = "Civics_Army01_Choice01", CivicName = "Civics_Army01",
                CurrentChoiceIndex = 0, ForcedChoiceIndex = 1,
                ChoiceEffectLines = new() { "+2 Combat Strength" },
                ChoiceCostModifierLines = new() { "-10% Unit Upkeep" },
                DiscardEffectLines = new() { "-15 Stability for 10 Turns" }
            }
        });
        Check(osmCivicRes.Succeeded &&
              osmCivicRes.Feedback.Contains("CivicsShakedown") &&
              osmCivicRes.Feedback.Contains("CurrentChoiceIndex**: `0` | **ForcedChoiceIndex**: `1`") &&
              osmCivicRes.Feedback.Contains("+2 Combat Strength") &&
              osmCivicRes.Feedback.Contains("-10% Unit Upkeep") &&
              osmCivicRes.Feedback.Contains("-15 Stability for 10 Turns"),
            $"cultural_osmosis (civic) formatting mismatch:\n{osmCivicRes.Feedback}");

        // 7. terraformation
        var terraRes = RunLive("cities", "101:terraformation:Terraformation_Forest", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            Terraformation = new TerraformationPreviewDto
            {
                SettlementGuid = OwnCityA, TerraformationName = "Terraformation_Forest",
                ValidTiles = new() { new() { TileIndex = 10, Column = 10, Row = 0 }, new() { TileIndex = 11, Column = 11, Row = 0 } }
            }
        });
        Check(terraRes.Succeeded &&
              terraRes.Feedback.Contains("Valid Explored Tiles**: `2`") &&
              terraRes.Feedback.Contains("`(10,0)` | TileIndex=`10`") &&
              terraRes.Feedback.Contains("`(11,0)` | TileIndex=`11`"),
            $"terraformation formatting mismatch:\n{terraRes.Feedback}");

        // 8. faith_religion (+ raw %Key sanitization)
        var faithRes = RunLive("religion", "details:2:city:101", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            FaithAndReligion = new FaithAndReligionPreviewDto
            {
                ReligionIndex = KnownReligion, SettlementGuid = OwnCityA,
                FaithLines = new()
                {
                    new() { Line = "Holy Site", GainExact = 20m, BaseValue = "Fixed" },
                    new() { Line = "Unresolved %RawMissingKey", GainExact = -2m, BaseValue = "Modifier" }
                },
                KnownEmpireFollowers = new()
                {
                    new() { EmpireIndex = Seat, IsStateReligion = true, HolySitesCount = 1, FollowersCount = 14 },
                    new() { EmpireIndex = KnownPeer, IsStateReligion = false, HolySitesCount = 0, FollowersCount = 0 }
                }
            }
        });
        Check(faithRes.Succeeded &&
              faithRes.Feedback.Contains("Polytheism (`religionId=2`)") &&
              faithRes.Feedback.Contains("`+20` | Base=`Fixed` | Holy Site") &&
              faithRes.Feedback.Contains("`E1 (YOU)`: IsStateReligion=`true`, HolySites=`1`, Followers=`14`") &&
              faithRes.Feedback.Contains("`E2`: IsStateReligion=`false`, HolySites=`0`, Followers=`0`") &&
              !faithRes.Feedback.Contains("%RawMissingKey"),
            $"faith_religion formatting mismatch:\n{faithRes.Feedback}");

        // 9a. sphere_minor (major sphere)
        var sphereRes = RunLive("diplomacy", "E2:sphere", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            SphereAndMinor = new SphereAndMinorPreviewDto { PartnerEmpireIndex = KnownPeer, OtherTerritoriesInMySphere = 3, MyTerritoriesInOtherSphere = 0 }
        });
        Check(sphereRes.Succeeded &&
              sphereRes.Feedback.Contains("OtherInMySphere**: `3`") &&
              sphereRes.Feedback.Contains("MyInOtherSphere**: `0`"),
            $"sphere_minor (sphere) formatting mismatch:\n{sphereRes.Feedback}");

        // 9b. sphere_minor (minor relation)
        var minorRes = RunLive("minors", "minor:5:relation", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            SphereAndMinor = new SphereAndMinorPreviewDto
            {
                MinorEmpireIndex = KnownMinor,
                PatronageNetLines = new() { new() { Line = "Influence Investment", GainExact = 5.5m, BaseValue = "Investment" } },
                KnownEmpirePatronageStocks = new()
                {
                    new() { EmpireIndex = Seat, PatronageStockExact = 60m },
                    new() { EmpireIndex = KnownPeer, PatronageStockExact = 15.25m }
                }
            }
        });
        Check(minorRes.Succeeded &&
              minorRes.Feedback.Contains("Sumer (`minorId=5`)") &&
              minorRes.Feedback.Contains("`+5.5` | Base=`Investment` | Influence Investment") &&
              minorRes.Feedback.Contains("`E1 (YOU)`: Stock=`60`") &&
              minorRes.Feedback.Contains("`E2`: Stock=`15.25`"),
            $"sphere_minor (minor) formatting mismatch:\n{minorRes.Feedback}");

        // Negative paths: pre-query out-of-scope rejection, FoW-leaking bridge rejection, null bridge, DefinitionNotFound, paging
        var blockedRes = LiveEmpirePreviewPanel.ReadAsync(
            view, Seat, Turn, "diplomacy", "E3:sphere", null,
            (_, _, _) => throw new Exception("Out-of-scope selector must never invoke bridge query."),
            CancellationToken.None).GetAwaiter().GetResult();
        Check(!blockedRes.Succeeded && blockedRes.ErrorCode == "EmpirePreviewOutOfScope",
            $"Expected EmpirePreviewOutOfScope, got {blockedRes.ErrorCode}: {blockedRes.Feedback}");

        var leakedRes = RunLive("religion", "details:2", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            FaithAndReligion = new FaithAndReligionPreviewDto
            {
                ReligionIndex = KnownReligion,
                KnownEmpireFollowers = new() { new() { EmpireIndex = UnmetPeer, IsStateReligion = true, HolySitesCount = 2, FollowersCount = 99 } }
            }
        });
        Check(!leakedRes.Succeeded && leakedRes.ErrorCode == "EmpirePreviewUnavailable" &&
              !leakedRes.Feedback.Contains("99") && !leakedRes.Feedback.Contains("E3"),
            $"Leaked response must be rejected cleanly without leaking data: {leakedRes.Feedback}");

        var noBridgeRes = LiveEmpirePreviewPanel.ReadAsync(
            view, Seat, Turn, "cities", "merge_liberate", null, null, CancellationToken.None).GetAwaiter().GetResult();
        Check(!noBridgeRes.Succeeded && noBridgeRes.ErrorCode == "EmpirePreviewUnavailable",
            $"Expected EmpirePreviewUnavailable for null bridge delegate, got {noBridgeRes.ErrorCode}.");

        var noCityRes = RunLive("wonders", "project_cost:NationalProject_MarsColony",
            _ => throw new InvalidOperationException("Guessed a city for a national card."));
        Check(!noCityRes.Succeeded && noCityRes.ErrorCode=="EmpirePreviewOutOfScope", "Missing city allowed.");
        var notFoundRes = RunLive("wonders", "project_cost:NationalProject_MarsColony:101", q => new NativeEmpireQueryResponse
        {
            Selection = q, Succeeded = false, RequestStatus = "DefinitionNotFound"
        });
        Check(!notFoundRes.Succeeded && notFoundRes.ErrorCode == "DefinitionNotFound",
            $"Expected DefinitionNotFound, got {notFoundRes.ErrorCode}.");

        NativeEmpireQueryResponse SphereOk(NativeEmpireQueryRequest q) => new()
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            SphereAndMinor = new SphereAndMinorPreviewDto { PartnerEmpireIndex = KnownPeer, OtherTerritoriesInMySphere = 2, MyTerritoriesInOtherSphere = 1 }
        };
        var page1 = RunLive("diplomacy", "E2:sphere", SphereOk, page: "1");
        Check(page1.Succeeded && page1.Feedback.StartsWith("[Panel page 1/1]", StringComparison.Ordinal),
            $"Expected paginated page 1 header, got:\n{page1.Feedback}");

        var badPage = RunLive("diplomacy", "E2:sphere", SphereOk, page: "0");
        Check(!badPage.Succeeded && badPage.ErrorCode == "InvalidPage",
            $"Expected InvalidPage for page=0, got {badPage.ErrorCode}.");
    }
}
