using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round19FairnessAndNotifications20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round19FairnessAndNotifications20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inLine = false, inBlock = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char next = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && next == '/') { inBlock = false; i++; } else if (c == '\n') sb.Append(c); continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && next == '"') { sb.Append(next); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inString) { sb.Append(c); if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; } else if (c == '"') inString = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && i + 1 < src.Length) { sb.Append(next); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inString = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string CaseSlice(string code, string caseLabel)
    {
        string needle = $"case \"{caseLabel}\":";
        int start = code.IndexOf(needle, StringComparison.Ordinal);
        Assert(start >= 0, $"Could not find {needle} in NotificationPayload.cs.");
        int breakIdx = code.IndexOf("break;", start, StringComparison.Ordinal);
        Assert(breakIdx > start, $"Could not find break; after {needle}.");
        return code.Substring(start, breakIdx + "break;".Length - start);
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion, int me = 1, int peer = 2, int turn = 80) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion,
            GameId = "r19-fairness-notifications",
            LoadId = "load-r19-eng3",
            Turn = turn,
            SandboxFrame = 420,
            WorldWidth = 20,
            WorldHeight = 12,
            WorldWrap = true,
            EmpireIndex = me,
            NumberOfMajorEmpires = 4,
            EmpireName = $"Empire_{me}",
            IsAlive = true,
            FameLeaderboardEnabled = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = me, IsSelf = true, IsAlive = true, EmpireName = $"Empire_{me}" },
                new() { EmpireIndex = peer, IsSelf = false, IsAlive = true, EmpireName = $"Empire_{peer}" }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 500f,
            MoneyStockExact = 500m,
            InfluenceStock = 200f,
            InfluenceStockExact = 200m
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 901UL,
                Name = "Babylon",
                Status = "City",
                IsCapital = true,
                MainTerritoryIndex = 1,
                TileIndex = 25,
                Column = 5,
                Row = 1
            }
        },
        Diplomacy = new DiplomacyCompleteState
        {
            GrievanceViewerEmpireIndex = me,
            ExpansionActive = true,
            HasConsulate = true
        }
    };

    private static MajorDiplomaticRelationDto CleanPartialRelation(int peer = 2) => new()
    {
        OtherEmpireIndex = peer,
        OtherEmpireName = $"Empire_{peer}",
        OtherIsAlive = true,
        IsFullyKnown = false,
        DiplomaticState = "PartialyKnown",
        TurnWhenStateBegun = 79,
        IsAtWar = false,
        WarScoreStatus = "None",
        MyWarSupport = 50f,
        ActiveAgreements = string.Empty,
        HighestAllowedAgreements = string.Empty,
        AvailableActions = new List<DiplomaticActionOptionDto>
        {
            new() { Action = "IntroduceYourself", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
        }
    };

    private static void AssertRejected(EmpireCompleteHumanView view, int seat, string label)
    {
        Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(view),
            $"Expected HasPrivateDiplomacyRows=true for {label}.");
        bool threw = false;
        try { PlayerViewBoundary.Check(view, seat, view.Meta.GameId, view.Meta.Turn); }
        catch (InvalidDataException) { threw = true; }
        Assert(threw, $"Expected PlayerViewBoundary.Check to throw InvalidDataException for {label}.");
    }

    internal static void Register(Action<string, Action> run)
    {
        run("R19-F01: PurchasableTerritories enforces ExploredByEmpires + met contact guard in MapAndSettlementExtractor and VisibleSettlementTargets.Bind", () =>
        {
            string root = FindRepoRoot();
            string mapExt = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MapAndSettlementExtractor.cs")));

            int buyStart = mapExt.IndexOf("SandboxAccess.TryCheckBuyNeighbourTerritory", StringComparison.Ordinal);
            Assert(buyStart > 0, "Could not locate TryCheckBuyNeighbourTerritory call in MapAndSettlementExtractor.cs.");
            string buyWindow = mapExt.Substring(Math.Max(0, buyStart - 600), 650);
            Assert(buyWindow.Contains("WorldL1Pools.TryGetTerritoryInfo(adj.TerritoryIndex", StringComparison.Ordinal) &&
                   buyWindow.Contains("ExploredByEmpires & me.EmpireBits) != 0", StringComparison.Ordinal) &&
                   buyWindow.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, buyTarget)", StringComparison.Ordinal) &&
                   buyWindow.Contains("knownBuyTargets.Contains(buyTarget)", StringComparison.Ordinal) &&
                   buyWindow.Contains("buyTerr.Claimed && buyTerr.SettlementGUID != 0UL && buyTerr.EmpireIndex == buyTarget", StringComparison.Ordinal),
                $"MapAndSettlementExtractor.cs must gate PurchasableTerritories on ExploredByEmpires, Claimed/owner match, and KnowsMajor/met-minor BEFORE calling TryCheckBuyNeighbourTerritory:\n{buyWindow}");

            // Positive & negative behavior of VisibleSettlementTargets.Bind
            var view = BuildBaseView("0.6.20", me: 1, peer: 2);
            // Terr 10: explored & owned by met E2 -> KEEP
            // Terr 11: explored & owned by UNMET E3 -> STRIP
            // Terr 12: NOT in ExploredTerritories (fogged) owned by E2 -> STRIP
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, Claimed = true, OwnerEmpireIndex = 2 });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 11, Claimed = true, OwnerEmpireIndex = 3 });
            var city = view.Settlements[0];
            city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 10, TargetEmpireIndex = 2, CanBuyNow = true, Cost = 300f, CostExact = 300m, FailureFlags = "None" });
            city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 11, TargetEmpireIndex = 3, CanBuyNow = true, Cost = 250f, CostExact = 250m, FailureFlags = "None" });
            city.PurchasableTerritories.Add(new BuyTerritoryOptionDto { TerritoryIndex = 12, TargetEmpireIndex = 2, CanBuyNow = true, Cost = 400f, CostExact = 400m, FailureFlags = "None" });

            VisibleSettlementTargets.Bind(view);
            Assert(city.PurchasableTerritories.Count == 1 &&
                   city.PurchasableTerritories[0].TerritoryIndex == 10 &&
                   city.PurchasableTerritories[0].TargetEmpireIndex == 2,
                $"VisibleSettlementTargets.Bind must retain only explored+met territory #10 (got {city.PurchasableTerritories.Count}).");
        });

        run("R19-F02: TerritoryFaithDetails emits only FaithDefence for foreign territories and all 6 L1 fields for own territories", () =>
        {
            string root = FindRepoRoot();
            string lse = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateSocietyEconomyExtractor.cs")));
            int start = lse.IndexOf("private static ReligionBarriersAndTerritoriesDto ExtractReligionBarriersAndTerritories(", StringComparison.Ordinal);
            int end = lse.IndexOf("private static void ExtractNationalProjectLiveBonuses(", start, StringComparison.Ordinal);
            Assert(start > 0 && end > start, "Could not locate ExtractReligionBarriersAndTerritories.");
            string body = lse.Substring(start, end - start);

            Assert(body.Contains("bool isOwn = ownedTerritories[tIdx];", StringComparison.Ordinal) &&
                   body.Contains("FaithDefenceExact = ReadFp(simTerr, FpTerrFaithDef)", StringComparison.Ordinal) &&
                   body.Contains("if (isOwn)", StringComparison.Ordinal),
                "ExtractReligionBarriersAndTerritories must gate the 5 non-UI foreign territory fields behind if (isOwn).");

            int ownGuardIdx = body.IndexOf("if (isOwn)", StringComparison.Ordinal);
            string foreignPrefix = body.Substring(0, ownGuardIdx);
            string ownSuffix = body.Substring(ownGuardIdx);
            foreach (string privateField in new[]
            {
                "CultureConversionExtraTurnsExact",
                "ReligionConversionExtraTurnsExact",
                "LastPollutionLevelApplied",
                "CultureProducedByPollutionExact",
                "FaithProducedByPollutionExact"
            })
            {
                Assert(!foreignPrefix.Contains(privateField, StringComparison.Ordinal) &&
                       ownSuffix.Contains(privateField, StringComparison.Ordinal),
                    $"Foreign territory faith detail must never populate {privateField}; only own territories may populate it.");
            }

            // Panel rendering test: own territory has all 6 fields, foreign territory has FaithDefenceExact only (5 fields null -> unknown, zero fake 0s)
            var view = BuildBaseView("0.6.20");
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, Name = "OwnCore", OwnerEmpireIndex = 1, Claimed = true });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 2, Name = "ForeignBorder", OwnerEmpireIndex = 2, Claimed = true });
            var relDto = new ReligionBarriersAndTerritoriesDto
            {
                TerritoryFaithDetails = new List<TerritoryFaithDetailDto>
                {
                    new()
                    {
                        TerritoryIndex = 1, FaithDefenceExact = 15m,
                        CultureConversionExtraTurns = 2, CultureConversionExtraTurnsExact = 2m,
                        ReligionConversionExtraTurns = 1, ReligionConversionExtraTurnsExact = 1m,
                        LastPollutionLevelApplied = 1, CultureProducedByPollutionExact = -2m, FaithProducedByPollutionExact = -1m
                    },
                    new()
                    {
                        TerritoryIndex = 2, FaithDefenceExact = 8m
                    }
                }
            };
            string rendered = LateSocietyEconomyPanels.FormatReligionBarriersAndTerritories(view, relDto);
            Assert(rendered.Contains("OwnCore", StringComparison.Ordinal) &&
                   rendered.Contains("FaithDefence=`15`", StringComparison.Ordinal) &&
                   rendered.Contains("LastPollLevel=`1`", StringComparison.Ordinal) &&
                   rendered.Contains("ForeignBorder", StringComparison.Ordinal) &&
                   rendered.Contains("FaithDefence=`8`", StringComparison.Ordinal) &&
                   rendered.Contains("CultConvExtraTurns=`unknown`[unknown]", StringComparison.Ordinal) &&
                   rendered.Contains("LastPollLevel=`unknown`", StringComparison.Ordinal),
                $"Foreign territory faith detail must render FaithDefence and keep withheld fields unknown:\n{rendered}");
        });

        run("R19-F04: PartialContact gates ViewerAccess, GrievanceOpportunities, KnownThirdPartyRelations, CulturalProximity, DiplomaticExhaustion, unmet CrisisMinor, and resolved Congress crisis moral fallback", () =>
        {
            // (a) Boundary enforcement for 0.6.20 PartialContact
            var clean = BuildBaseView("0.6.20");
            clean.Diplomacy.MajorRelations.Add(CleanPartialRelation(2));
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(clean), "Clean PartialContact must pass.");
            PlayerViewBoundary.Check(clean, 1, clean.Meta.GameId, clean.Meta.Turn);

            var leakViewerAccess = BuildBaseView("0.6.20");
            var r1 = CleanPartialRelation(2);
            r1.ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, BaseWarSupport = 50, OwnedTradeRoadsCount = 0 };
            leakViewerAccess.Diplomacy.MajorRelations.Add(r1);
            AssertRejected(leakViewerAccess, 1, "PartialContact ViewerAccess");

            var leakGrievances = BuildBaseView("0.6.20");
            var r2 = CleanPartialRelation(2);
            r2.GrievanceOpportunities.Add(new GrievanceOpportunityDto { GrievanceIndex = 0, Action = "DemandGrievance", IsAvailable = false, FailureFlags = "WrongDiplomaticState" });
            leakGrievances.Diplomacy.MajorRelations.Add(r2);
            AssertRejected(leakGrievances, 1, "PartialContact GrievanceOpportunities");

            var leakThirdParty = BuildBaseView("0.6.20");
            leakThirdParty.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 3, IsSelf = false, IsAlive = true, EmpireName = "Empire_3" });
            var r3 = CleanPartialRelation(2);
            r3.Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, RelationState = "PartialyKnown", EffectiveState = "PartialyKnown", CrisisStatus = "None",
                KnownThirdPartyRelations = new List<ThirdPartyRelationDto> { new() { ThirdPartyEmpireIndex = 3, DiplomaticState = "Alliance", EffectiveState = "Alliance" } }
            };
            leakThirdParty.Diplomacy.MajorRelations.Add(r3);
            AssertRejected(leakThirdParty, 1, "PartialContact KnownThirdPartyRelations");

            // Full contact with ViewerAccess, GrievanceOpportunities, and KnownThirdPartyRelations still passes!
            var fullView = BuildBaseView("0.6.20");
            fullView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 3, IsSelf = false, IsAlive = true, EmpireName = "Empire_3" });
            fullView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Empire_2", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "Peace", IsAtWar = false, WarScoreStatus = "None",
                ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, BaseWarSupport = 50, OwnedTradeRoadsCount = 2 },
                GrievanceOpportunities = new List<GrievanceOpportunityDto> { new() { GrievanceIndex = 0, Action = "DemandGrievance", IsAvailable = true, FailureFlags = "None" } },
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, RelationState = "Peace", EffectiveState = "Peace", CrisisStatus = "None",
                    KnownThirdPartyRelations = new List<ThirdPartyRelationDto> { new() { ThirdPartyEmpireIndex = 3, DiplomaticState = "Alliance", EffectiveState = "Alliance" } }
                }
            });
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(fullView), "Full contact with ViewerAccess/Grievances/ThirdParty must pass.");
            PlayerViewBoundary.Check(fullView, 1, fullView.Meta.GameId, fullView.Meta.Turn);

            // Legacy 0.6.19 archive with ViewerAccess on PartialyKnown remains accepted
            var legacy = BuildBaseView("0.6.19");
            var rLeg = CleanPartialRelation(2);
            rLeg.ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, BaseWarSupport = 50 };
            legacy.Diplomacy.MajorRelations.Add(rLeg);
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(legacy), "Legacy 0.6.19 archive must remain compatible.");
            PlayerViewBoundary.Check(legacy, 1, legacy.Meta.GameId, legacy.Meta.Turn);

            // (b) Source-level verification of all 4 Bridge files
            string root = FindRepoRoot();
            string relFacts = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyRelationFacts.cs")));
            int fillStart = relFacts.IndexOf("public static void FillViewerEmbassyFacts(", StringComparison.Ordinal);
            int fillEnd = relFacts.IndexOf("private static void FillLeverageActions(", fillStart, StringComparison.Ordinal);
            Assert(fillStart > 0 && fillEnd > fillStart, "Could not locate FillViewerEmbassyFacts.");
            string fillBody = relFacts.Substring(fillStart, fillEnd - fillStart);
            int fullKnownIdx = fillBody.IndexOf("if (dto.IsFullyKnown == true)", StringComparison.Ordinal);
            int accessIdx = fillBody.IndexOf("dto.ViewerAccess = new EmbassyAccessDto", StringComparison.Ordinal);
            int grievIdx = fillBody.IndexOf("FillGrievanceOpportunities(dto, emb);", StringComparison.Ordinal);
            Assert(fullKnownIdx > 0 && accessIdx > fullKnownIdx && grievIdx > fullKnownIdx,
                "FillViewerEmbassyFacts must gate BOTH dto.ViewerAccess and FillGrievanceOpportunities inside if (dto.IsFullyKnown == true).");
            Assert(relFacts.Contains("dto.IsFullyKnown!=true", StringComparison.Ordinal),
                "FillViewerEmbassyGrievanceMetadata must also clear grievance metadata when dto.IsFullyKnown != true.");

            string lse = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateSocietyEconomyExtractor.cs")));
            int proxStart = lse.IndexOf("private static void ExtractCulturalProximity(", StringComparison.Ordinal);
            int proxEnd = lse.IndexOf("private static void ExtractOwnSettlementCultureAndTrade(", proxStart, StringComparison.Ordinal);
            string proxBody = lse.Substring(proxStart, proxEnd - proxStart);
            Assert(proxBody.Contains("!FullyKnowsMajor(me, gameSnap, viewerIndex, other)", StringComparison.Ordinal) &&
                   !proxBody.Contains("!KnowsMajor(", StringComparison.Ordinal) &&
                   lse.Contains("DiplomacyRelationFacts.FullyKnown(emb) == true", StringComparison.Ordinal),
                "ExtractCulturalProximity must require FullyKnowsMajor (DiplomacyRelationFacts.FullyKnown(emb) == true).");

            string lateWarDip = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.Diplomacy.cs")));
            Assert(lateWarDip.Contains("BuildKnownMinors(", StringComparison.Ordinal) &&
                   lateWarDip.Contains("MajorEmpireMet & me.EmpireBits) != 0", StringComparison.Ordinal) &&
                   lateWarDip.Contains("knownMinors.Contains(ci.MinorEmpireIndex)", StringComparison.Ordinal) &&
                   lateWarDip.Contains("DiplomacyRelationFacts.FullyKnown(emb) != true", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.Diplomacy.cs must gate CrisisMinorEmpireIndex on met minors and DiplomaticExhaustionAndLogs on FullyKnown.");

            string congress = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "CongressFacts.cs")));
            Assert(congress.Contains("ReadCrisisMoral(c.DeclaratorMoralInfo,c.DeclaratorEmpireIndex,c.TargetedEmpireIndex,isActive || waitingForResult)", StringComparison.Ordinal) &&
                   congress.Contains("ReadCrisisMoral(c.TargetedMoralInfo,c.TargetedEmpireIndex,c.DeclaratorEmpireIndex,isActive || waitingForResult)", StringComparison.Ordinal) &&
                   congress.Contains("if (allowLiveFallback && DiplomacyL1Access.TryGetRelationContext(", StringComparison.Ordinal),
                "CongressFacts.ReadCrisisMoral must guard its L1 fallback on allowLiveFallback (isActive || waitingForResult) so resolved historical crises never read live bilateral morale.");
        });

        run("R19-F03A/B/C/E: NotificationPayload gates all ~35 sibling fields, neutralizes WarAllOutWarReminder bug, gates OtherFactionEvolution previous culture, and restores Space-Launch notices", () =>
        {
            string root = FindRepoRoot();
            string payloadCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "NotificationPayload.cs")));

            // Helper return types must all be bool so callers gate siblings on visibility
            Assert(payloadCode.Contains("bool Empire(string name)", StringComparison.Ordinal) &&
                   payloadCode.Contains("bool Asset(string name)", StringComparison.Ordinal) &&
                   payloadCode.Contains("bool Tile(string name)", StringComparison.Ordinal) &&
                   payloadCode.Contains("bool Site(string name)", StringComparison.Ordinal) &&
                   payloadCode.Contains("bool Special(string name)", StringComparison.Ordinal) &&
                   payloadCode.Contains("private bool Place(string name,WorldPosition p)", StringComparison.Ordinal),
                "NotificationPayload helpers Empire/Asset/Tile/Site/Special/Place must all return bool.");

            // Sub-issue A: verify critical gated sibling cases
            Assert(CaseSlice(payloadCode, "UnsanctionedWarDeclared").Contains("if (Empire(\"OtherEmpireIndex\")) { Value(\"LeverageGain\"); Value(\"EmpireMoral\"); Value(\"OtherEmpireMoral\"); }", StringComparison.Ordinal),
                "UnsanctionedWarDeclared must move LeverageGain inside if (Empire(\"OtherEmpireIndex\")).");
            Assert(CaseSlice(payloadCode, "UnsanctionedWarDeclaredBetweenThirdParties").Contains("if (Empire(\"InitiatorEmpireIndex\") & Empire(\"OtherEmpireIndex\")) Value(\"LeverageGain\");", StringComparison.Ordinal),
                "UnsanctionedWarDeclaredBetweenThirdParties must gate LeverageGain on both known empires.");
            Assert(CaseSlice(payloadCode, "TenetChosen").Contains("if (Empire(\"LeaderIndex\")) { Value(\"TenetName\"); ReceivedName(); }", StringComparison.Ordinal),
                "TenetChosen must gate TenetName and ReceivedName() inside if (Empire(\"LeaderIndex\")).");
            Assert(CaseSlice(payloadCode, "BattleLost").Contains("if (Empire(\"OtherEmpireIndex\")) Value(\"MoralLoss\");", StringComparison.Ordinal) &&
                   CaseSlice(payloadCode, "BattleLost").Contains("Value(\"IsSiege\")", StringComparison.Ordinal) &&
                   CaseSlice(payloadCode, "BattleWon").Contains("if (Empire(\"OtherEmpireIndex\")) Value(\"MoralGain\");", StringComparison.Ordinal) &&
                   CaseSlice(payloadCode, "BattleWon").Contains("Value(\"IsAmbush\")", StringComparison.Ordinal),
                "BattleWon/BattleLost must gate MoralGain/MoralLoss on Empire(\"OtherEmpireIndex\") while keeping own battle flags.");

            // Fogged-tile/territory & unmet-empire sibling gates
            foreach (var (category, mustContain) in new[]
            {
                ("ArmyKilledBySpyHunt", "if (Tile(\"TileIndex\")) Value(\"NumberOfUnits\");"),
                ("CultureConversionStarted", "if (Special(\"TerritoryIndex\")) Value(\"NumberOfTurnBeforeConversion\");"),
                ("ReligiousConversionStarted", "if (Special(\"TerritoryIndex\")) { Value(\"ConversionTime\"); ReceivedName(); }"),
                ("PollutionTerritoryIncreased", "if (Special(\"TerritoryIndex\")) { Value(\"PollutionLevel\"); Value(\"StatusApplied\"); }"),
                ("StealthActivity", "if (Special(\"TerritoryIndex\")) Value(\"TurnCountdown\");"),
                ("TerritoryOwnerChanged", "if (Special(\"TerritoryIndex\") & Empire(\"NewEmpireIndex\")) { Value(\"MoneyCost\"); Value(\"TransactionNature\"); }"),
                ("DistrictDisruptedByThem", "if (Tile(\"TileIndex\")) Value(\"DistrictDefinitionName\");"),
                ("FiredNuclearStrike", "Value(\"UnitDefinitionName\")"),
                ("ConsulatAgreementRefused", "if (Empire(\"InitiatorEmpireIndex\")) Value(\"Agreement\");"),
                ("ConsulatAgreementFreezed", "if (Empire(\"InitiatorEmpireIndex\") & Empire(\"AgressorEmpireIndex\")) Value(\"NumberOfAgreements\");"),
                ("ConsulatAgreementUnfreezed", "if (Empire(\"InitiatorEmpireIndex\")) Value(\"NumberOfAgreements\");"),
                ("ConsulatLeverageAction", "if (Empire(\"InitiatorEmpireIndex\") & Empire(\"OtherEmpireIndex\")) { Value(\"LeverageActionType\"); Value(\"NumberOfAffectedTargets\"); }"),
                ("CulturalAgreementsDowngraded", "if (Empire(\"OtherEmpireIndex\")) { Value(\"NewCulturalAgreementsLevel\"); Value(\"OldCulturalAgreementsLevel\"); }"),
                ("EconomicalAgreementsDowngraded", "if (Empire(\"OtherEmpireIndex\")) { Value(\"NewEconomicalAgreementsLevel\"); Value(\"OldEconomicalAgreementsLevel\"); }"),
                ("InformationAgreementsDowngraded", "if (Empire(\"OtherEmpireIndex\")) { Value(\"NewInformationAgreementsLevel\"); Value(\"OldInformationAgreementsLevel\"); }"),
                ("MilitaryAgreementsDowngraded", "if (Empire(\"OtherEmpireIndex\")) { Value(\"NewMilitaryAgreementsLevel\"); Value(\"OldMilitaryAgreementsLevel\"); }"),
                ("DiplomaticAgreementRefused", "if (Empire(\"InitiatorEmpireIndex\") & Empire(\"OtherEmpireIndex\")) { Value(\"AgreementCategory\"); Value(\"CurrentAgreementsLevel\"); }"),
                ("DiplomaticAgreementSigned", "if (Empire(\"InitiatorEmpireIndex\") & Empire(\"OtherEmpireIndex\")) { Value(\"SignedAgreementCategory\"); Value(\"SignedAgreementsLevel\"); }"),
                ("DiplomaticReaction", "if (Empire(\"InitiatorEmpireIndex\") & Empire(\"OtherEmpireIndex\")) Value(\"DiplomaticAction\");"),
                ("DiplomaticStateChanged", "if (Empire(\"OtherEmpireIndex\")) { Value(\"PreviousState\"); Value(\"CurrentState\"); }"),
                ("DemandsWithdrawn", "if (Empire(\"OtherEmpireIndex\")) Value(\"DemandsCount\");"),
                ("DemandsReceived", "if (Empire(\"OtherEmpireIndex\")) { Value(\"DemandGainType\"); Special(\"DemandGain\"); }"),
                ("GrievanceAvailable", "if (Empire(\"OtherEmpireIndex\")) { Value(\"GrievanceType\"); Value(\"GrievanceIndex\"); Tile(\"TileIndex\"); }"),
                ("GrievanceForgiven", "if (Empire(\"OtherEmpireIndex\")) { Value(\"GrievanceType\"); Tile(\"TileIndex\"); }"),
                ("GrievanceRenounced", "if (Empire(\"OtherEmpireIndex\")) { Value(\"GrievanceCount\"); Value(\"GrievanceType\"); }"),
                ("OtherEmpireInvestedInYourResource", "if (Empire(\"OtherEmpireIndex\")) { Value(\"MoneyGained\"); Special(\"ResourceType\"); Tile(\"TileIndex\"); }"),
                ("ResourceTraded", "if (Empire(\"BuyerEmpireIndex\")) Value(\"SellerGain\");"),
                ("Trade", "if (tradePeer)"),
                ("TradeRansackGained", "if (ransackKnown) Value(\"RansackValue\");"),
                ("PopulationGain", "if (Site(\"SettlementPosition\")) { Value(\"PopulationGain\"); ReceivedName(); }"),
                ("PopulationLossStarvation", "if (Site(\"SettlementPosition\")) { Value(\"PopulationLoss\"); ReceivedName(); }"),
                ("PopulationStolen", "if (Asset(\"StealingSettlement\") | Asset(\"VictimSettlement\")) Value(\"PopulationStolen\");")
            })
            {
                string slice = CaseSlice(payloadCode, category);
                Assert(slice.Contains(mustContain, StringComparison.Ordinal),
                    $"NotificationPayload case {category} missing expected gate '{mustContain}':\n{slice}");
            }

            // Sub-issue B: WarAllOutWarReminder must NEVER emit engine-bugged raw StabilityPenalty
            string allOutSlice = CaseSlice(payloadCode, "WarAllOutWarReminder");
            Assert(allOutSlice.Contains("Empire(\"OtherEmpireIndex\");", StringComparison.Ordinal) &&
                   allOutSlice.Contains("Partial();", StringComparison.Ordinal) &&
                   !allOutSlice.Contains("Value(\"StabilityPenalty\")", StringComparison.Ordinal),
                $"WarAllOutWarReminder must omit engine-bugged raw StabilityPenalty:\n{allOutSlice}");

            // Sub-issue C: OtherFactionEvolution keeps OtherFactionDefinitionName and gates PreviousOtherFactionDefinitionName
            string evoSlice = CaseSlice(payloadCode, "OtherFactionEvolution");
            Assert(evoSlice.Contains("Value(\"OtherFactionDefinitionName\");", StringComparison.Ordinal) &&
                   evoSlice.Contains("if (Empire(\"OtherEmpireIndex\")) Value(\"PreviousOtherFactionDefinitionName\");", StringComparison.Ordinal),
                $"OtherFactionEvolution must gate PreviousOtherFactionDefinitionName on Empire(\"OtherEmpireIndex\") while keeping OtherFactionDefinitionName:\n{evoSlice}");

            // Sub-issue E / G-05: Space-Launch Success & Failure restored with FoW Tile gate
            string slSuccess = CaseSlice(payloadCode, "NationalProject_SpaceLaunch_Success");
            string slFailure = CaseSlice(payloadCode, "NationalProject_SpaceLaunch_Failure");
            Assert(slSuccess.Contains("if (Tile(\"TileIndex\")) { Value(\"SpaceLaunchProbabilityState\"); Value(\"NotFirstSuccess\"); }", StringComparison.Ordinal) &&
                   slFailure.Contains("if (Tile(\"TileIndex\")) Value(\"SpaceLaunchProbabilityState\");", StringComparison.Ordinal),
                $"SpaceLaunch cases must gate sibling fields on Tile(\"TileIndex\"):\n{slSuccess}\n{slFailure}");

            // End-to-end DTO boundary + panel rendering for WarAllOutWarReminder, OtherFactionEvolution, and Space-Launch notices
            var view = BuildBaseView("0.6.20", me: 1, peer: 2, turn: 80);
            view.EventsAndNotifications.NotificationCount = 5;
            view.EventsAndNotifications.NotificationsTruncated = false;
            view.EventsAndNotifications.UnreadableNotificationCount = 0;
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 1, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                    Priority = "High", Status = "None", Flags = "None", PayloadComplete = false,
                    DataType = "WarAllOutWarReminderNotificationData", Category = "WarAllOutWarReminder",
                    Fields = new Dictionary<string, string> { ["OtherEmpireIndex"] = "2" },
                    Payload = new Dictionary<string, object> { ["OtherEmpireIndex"] = 2 }
                },
                new()
                {
                    NotificationId = 2, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                    Priority = "Medium", Status = "None", Flags = "None", PayloadComplete = false,
                    DataType = "OtherFactionEvolutionNotification", Category = "OtherFactionEvolution",
                    Fields = new Dictionary<string, string> { ["OtherFactionDefinitionName"] = "Civilization_Era4_Joseon" },
                    Payload = new Dictionary<string, object> { ["OtherFactionDefinitionName"] = "Civilization_Era4_Joseon" }
                },
                new()
                {
                    NotificationId = 3, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                    Priority = "High", Status = "None", Flags = "None", PayloadComplete = true,
                    DataType = "NationalProject_SpaceLaunch_Success_Data", Category = "NationalProject_SpaceLaunch_Success",
                    Fields = new Dictionary<string, string> { ["TileIndex"] = "25", ["SpaceLaunchProbabilityState"] = "Easy", ["NotFirstSuccess"] = "False" },
                    Payload = new Dictionary<string, object> { ["TileIndex"] = 25, ["SpaceLaunchProbabilityState"] = "Easy", ["NotFirstSuccess"] = false }
                },
                new()
                {
                    NotificationId = 4, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                    Priority = "High", Status = "None", Flags = "None", PayloadComplete = true,
                    DataType = "NationalProject_SpaceLaunch_Failure_Data", Category = "NationalProject_SpaceLaunch_Failure",
                    Fields = new Dictionary<string, string> { ["TileIndex"] = "25", ["SpaceLaunchProbabilityState"] = "Hard" },
                    Payload = new Dictionary<string, object> { ["TileIndex"] = 25, ["SpaceLaunchProbabilityState"] = "Hard" }
                },
                new()
                {
                    NotificationId = 5, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                    Priority = "High", Status = "None", Flags = "None", PayloadComplete = true,
                    DataType = "BattleWonNotificationData", Category = "BattleWon",
                    Fields = new Dictionary<string, string> { ["OtherEmpireIndex"] = "2", ["MoralGain"] = "10", ["IsSiege"] = "False", ["IsAmbush"] = "True" },
                    Payload = new Dictionary<string, object> { ["OtherEmpireIndex"] = 2, ["MoralGain"] = 10, ["IsSiege"] = false, ["IsAmbush"] = true }
                }
            };
            PlayerViewBoundary.Check(view, 1, view.Meta.GameId, view.Meta.Turn);
            string panel = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(panel.Contains("WarAllOutWarReminder", StringComparison.Ordinal) &&
                   !panel.Contains("StabilityPenalty=", StringComparison.Ordinal) &&
                   panel.Contains("OtherFactionEvolution", StringComparison.Ordinal) &&
                   panel.Contains("Joseon", StringComparison.Ordinal) &&
                   !panel.Contains("PreviousOtherFactionDefinitionName", StringComparison.Ordinal) &&
                   panel.Contains("NationalProject_SpaceLaunch_Success", StringComparison.Ordinal) &&
                   panel.Contains("NationalProject_SpaceLaunch_Failure", StringComparison.Ordinal),
                $"Notifications panel must cleanly render hardened notices and restored Space-Launch notices:\n{panel}");

            // Verify BattleNoticeBinding remains 100% compatible with gated BattleWon/BattleLost
            var aftermath = new TurnNotificationDto
            {
                NotificationId = 6, ViewerEmpireIndex = 1, ObservedAtTurn = 80, FirstSeenTurn = 80, IsNewThisTurn = true,
                Priority = "High", Status = "None", Flags = "None", PayloadComplete = false,
                DataType = "BattleAftermathNotificationData", Category = "BattleAftermath",
                Fields = new Dictionary<string, string>
                {
                    ["BattleGUID"] = "777", ["AttackerEmpireIndex"] = "1", ["DefenderEmpireIndex"] = "2",
                    ["WasSiege"] = "False", ["WasAmbush"] = "True"
                }
            };
            var rows = new List<TurnNotificationDto> { view.EventsAndNotifications.RecentNotifications[4], aftermath };
            BattleNoticeBinding.Attach(view.Meta, rows, new List<BattleNoticeBinding.Evidence> { new(1, 2, 5, 777UL) });
            Assert(aftermath.ParticipantVerdictNotificationId == 5 && BattleNoticeBinding.Consistent(view.Meta, rows),
                "BattleNoticeBinding must still match BattleWon/BattleAftermath after MoralGain gating.");
        });

        run("R19-F03D & G-05: TurnNotificationExtractor parses _Data Space-Launch types, mirrors all 8 native UI ShouldIgnore predicates, and keeps BattlePin/BattleVerdict lockstep", () =>
        {
            string root = FindRepoRoot();
            string extCode = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "TurnNotificationExtractor.cs")));

            // _Data suffix parsing
            Assert(extCode.Contains("TryParseNotificationCategory(", StringComparison.Ordinal) &&
                   extCode.Contains("name.EndsWith(\"NotificationData\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   extCode.Contains("name.EndsWith(\"Notification\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   extCode.Contains("name.EndsWith(\"_Data\", StringComparison.Ordinal)", StringComparison.Ordinal),
                "TurnNotificationExtractor must parse NotificationData, Notification, and _Data suffixes.");

            // All 8 gameplay ShouldIgnore predicates mirrored viewer-scoped & fail-open
            foreach (string required in new[]
            {
                "case DiplomaticAgreementSignedNotificationData signed:",
                "return signed.InitiatorEmpireIndex == viewerIndex;",
                "case DiplomaticAgreementRefusedNotificationData refused:",
                "return refused.InitiatorEmpireIndex == viewerIndex;",
                "case CuriosityCollectedNotificationData curiosity:",
                "return curiosity.PoolAllocationIndex < 0;",
                "case CityManipulatedByThemNotificationData manipThem:",
                "return IsSettlementMissing((ulong)manipThem.CityGuid);",
                "case CityManipulatedByUsNotificationData manipUs:",
                "return IsSettlementMissing((ulong)manipUs.CityGuid);",
                "case ArmyDisorganizedByThemNotificationData disorg:",
                "return IsArmyMissing((ulong)disorg.ArmyGuid);",
                "case BattleWonNotificationData battleWon:",
                "return battleWon.IsSiege && IsSiegeSettlementMissing(battleWon.BattlePosition);",
                "case BattleLostNotificationData battleLost:",
                "return battleLost.IsSiege && IsSiegeSettlementMissing(battleLost.BattlePosition);"
            })
            {
                Assert(extCode.Contains(required, StringComparison.Ordinal),
                    $"TurnNotificationExtractor.ShouldIgnore missing required native predicate clause: {required}");
            }

            // L1 pool usage + BattlePin / BattleVerdictNotice lockstep
            Assert(extCode.Contains("WorldL1Pools.TryGetSettlementInfoPool(", StringComparison.Ordinal) &&
                   extCode.Contains("WorldL1Pools.TryGetArmyInfoPool(", StringComparison.Ordinal) &&
                   extCode.Contains("WorldL1Pools.TryGetTerritoryInfo(", StringComparison.Ordinal) &&
                   extCode.Contains("keptRaw.Add(notice);", StringComparison.Ordinal) &&
                   extCode.Contains("events.NotificationCount=events.RecentNotifications.Count+missing;", StringComparison.Ordinal) &&
                   extCode.Contains("SandboxAccess.PublishBattlePins(view,rawList);", StringComparison.Ordinal) &&
                   extCode.Contains("BattleVerdictNotice.Bind(view.Meta,load,keptRaw,events.RecentNotifications);", StringComparison.Ordinal),
                "TurnNotificationExtractor must use L1 pools fail-open and maintain keptRaw/NotificationCount lockstep for BattlePins and BattleVerdictNotice.");
        });

        run("R19-Eng3-Hygiene: All modified Bridge/PlayerScope files satisfy C# 7.3 / net472, line caps, zero LocalEmpire/EffectMapper, and zero new native constructors", () =>
        {
            string root = FindRepoRoot();
            var files = new (string RelPath, int MaxLines, bool CheckRawForbidden)[]
            {
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 960, true),
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs", 980, true),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800, true),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs", 800, true),
                ("src/HumankindLLMBridge/Extractors/CongressFacts.cs", 980, true),
                ("src/HumankindLLMBridge/NotificationPayload.cs", 980, true),
                ("src/HumankindLLMBridge/TurnNotificationExtractor.cs", 980, true),
                ("src/PlayerScope/PlayerRules/DiplomaticEstimates.cs", 980, true)
            };

            var fileScopedNsRx = new Regex(@"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline);
            var indexFromEndRx = new Regex(@"\[\s*\^\d+\s*\]");
            var newOrderReqRx = new Regex(@"\bnew\s+(?:Order|Request)[A-Z][A-Za-z0-9_]*\b");

            foreach (var (rel, maxLines, checkForbidden) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string raw = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= maxLines, $"{rel} has {lines} lines (cap <= {maxLines}).");

                string code = StripComments(raw);
                Assert(!code.Contains(" is not ", StringComparison.Ordinal), $"{rel} uses C# 9 'is not' pattern.");
                Assert(!fileScopedNsRx.IsMatch(code), $"{rel} uses C# 10 file-scoped namespace.");
                Assert(!indexFromEndRx.IsMatch(code), $"{rel} uses C# 8 index-from-end '^'.");
                Assert(!code.Contains(" switch {", StringComparison.Ordinal), $"{rel} uses C# 8 switch expression.");
                Assert(!newOrderReqRx.IsMatch(code), $"{rel} must not construct any native Order/Request types.");

                if (checkForbidden)
                {
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} contains forbidden LocalEmpire reference.");
                    Assert(!raw.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} contains forbidden EffectMapper reference.");
                }
            }
        });
    }
}
