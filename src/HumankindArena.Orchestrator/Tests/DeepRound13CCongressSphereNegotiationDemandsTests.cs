using System;
using System.Collections.Generic;
using System.IO;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound13CCongressSphereNegotiationDemandsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 356, bool? expansionActive = false)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r13c",
                LoadId = "load-r13c",
                SandboxFrame = 777,
                Turn = turn,
                WorldWidth = 50,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Turks", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Japanese", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Carthaginians", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Egyptians", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Japanese",
                CurrentFactionLocalizedName = "Japanese"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 12000f,
                MoneyStockExact = 12000m,
                InfluenceStock = 5000f,
                InfluenceStockExact = 5000m
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = expansionActive,
                HasConsulate = expansionActive == true,
                GrievanceViewerEmpireIndex = seat
            }
        };
    }

    private static MajorDiplomaticRelationDto MakeMajorRelation(int viewer, int partner, bool atWar)
    {
        return new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = partner,
            OtherEmpireName = partner == 2 ? "Carthaginians" : $"Empire{partner}",
            OtherFactionName = "Faction_Test",
            OtherEraIndex = 6,
            OtherIsAlive = true,
            IsFullyKnown = true,
            DiplomaticState = atWar ? "War" : "Peace",
            IsAtWar = atWar,
            WarScoreStatus = atWar ? "Direct" : "None",
            MyWarSupport = 82f,
            TheirWarSupport = 24f,
            TheirWarSupportKnown = true,
            MyCurrentWarScoreExact = atWar ? 65m : null,
            TheirCurrentWarScoreExact = atWar ? 10m : null,
            MyLeverageStock = 0f,
            MyLeverageStockExact = 0m,
            Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = viewer,
                PartnerEmpireIndex = partner,
                RelationState = atWar ? "War" : "Peace",
                EffectiveState = atWar ? "War" : "Peace"
            }
        };
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR13C-1: diplomacy/congress splits ExpansionActive=false (permanently disabled) vs true (not yet unlocked/formed) vs null (unobserved) and preserves active Congress", () =>
        {
            // (a) ExpansionActive == false -> permanently disabled even when SnapshotKnown is true
            var disabledView = BuildBaseView(seat: 1, turn: 356, expansionActive: false);
            disabledView.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = false
            };
            string disabledText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(disabledView);
            Assert(disabledText.Contains("## International Congress | T356 | E1", StringComparison.Ordinal) &&
                   disabledText.Contains("- Congress of Humankind is **permanently disabled** in this match (*Together We Rule* Diplomacy expansion is not active).", StringComparison.Ordinal) &&
                   !disabledText.Contains("not yet unlocked/formed", StringComparison.Ordinal) &&
                   !disabledText.Contains("expansion status unobserved", StringComparison.Ordinal),
                $"ExpansionActive=false must state Congress is permanently disabled:\n{disabledText}");

            // (b) ExpansionActive == true & not yet unlocked / empty -> not yet unlocked/formed
            var unlockedPendingView = BuildBaseView(seat: 1, turn: 120, expansionActive: true);
            unlockedPendingView.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = false,
                IsCrisisVoteUnlocked = false,
                IsIdeologicalConsensusUnlocked = false
            };
            string pendingText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(unlockedPendingView);
            Assert(pendingText.Contains("## International Congress | T120 | E1", StringComparison.Ordinal) &&
                   pendingText.Contains("- Congress of Humankind is not yet unlocked/formed in this match (Diplomacy expansion is active; unlocks once all major empires are met / Congress conditions are satisfied).", StringComparison.Ordinal) &&
                   !pendingText.Contains("permanently disabled", StringComparison.Ordinal),
                $"ExpansionActive=true with locked/unformed Congress must state not yet unlocked/formed:\n{pendingText}");

            // Also verify SnapshotKnown=false with ExpansionActive=true emits the same active-expansion pending text
            unlockedPendingView.Diplomacy.InternationalCongress.SnapshotKnown = false;
            string pendingUnknownSnap = LateSocietyEconomyPanels.FormatInternationalCongressPanel(unlockedPendingView);
            Assert(pendingUnknownSnap.Contains("not yet unlocked/formed in this match (Diplomacy expansion is active", StringComparison.Ordinal),
                $"ExpansionActive=true with SnapshotKnown=false must report not yet unlocked/formed:\n{pendingUnknownSnap}");

            // (c) ExpansionActive == null -> unobserved / not yet unlocked
            var nullExpView = BuildBaseView(seat: 1, turn: 356, expansionActive: null);
            nullExpView.Diplomacy.InternationalCongress = new InternationalVoteStateDto { SnapshotKnown = false };
            string nullExpText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(nullExpView);
            Assert(nullExpText.Contains("## International Congress | T356 | E1", StringComparison.Ordinal) &&
                   nullExpText.Contains("- Congress of Humankind is not active in this match (expansion status unobserved or Congress not yet unlocked).", StringComparison.Ordinal) &&
                   !nullExpText.Contains("permanently disabled", StringComparison.Ordinal) &&
                   !nullExpText.Contains("Diplomacy expansion is active", StringComparison.Ordinal),
                $"ExpansionActive=null must emit unobserved status message:\n{nullExpText}");

            // (d) Null view fails closed with unobserved wording
            string nullViewText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(null);
            Assert(nullViewText.Contains("expansion status unobserved or Congress not yet unlocked", StringComparison.Ordinal),
                $"Null view must emit unobserved status message:\n{nullViewText}");

            // (e) Active Congress when ExpansionActive == true still renders CongressPanel body
            var activeView = BuildBaseView(seat: 1, turn: 210, expansionActive: true);
            activeView.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = true,
                AnyActiveCivicVote = true,
                ActiveCivicVoteIndex = 0,
                ActiveCivicVote = new InternationalCivicVoteDto
                {
                    CivicName = "Civic_GlobalTrade",
                    State = "Active",
                    TurnBegin = 208,
                    TurnEnd = 213,
                    SessionLeaderEmpireIndex = 1,
                    MyBallotKnown = true,
                    MyChoiceIndex = 0
                }
            };
            string activeText = LateSocietyEconomyPanels.FormatInternationalCongressPanel(activeView);
            Assert(activeText.Contains("Active Civic Vote", StringComparison.Ordinal) &&
                   activeText.Contains("Civic_GlobalTrade", StringComparison.Ordinal) &&
                   !activeText.Contains("not active in this match", StringComparison.Ordinal) &&
                   !activeText.Contains("permanently disabled", StringComparison.Ordinal),
                $"Active Congress must still render CongressPanel body:\n{activeText}");
        });

        runTest("DeepR13C-2: diplomacy/<id>:sphere explains base-game Cultural Sphere of Influence and lists matching explored territories only when count > 0", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 356, expansionActive: false);
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                // Partner E2 territory dominated by viewer E1 -> matches OtherInMySphere
                new() { TerritoryIndex = 14, Name = "Carthago", OwnerEmpireIndex = 2, DominantCultureEmpireIndex = 1 },
                // Partner E2 territory dominated by E2 -> must NOT match OtherInMySphere
                new() { TerritoryIndex = 20, Name = "Utica", OwnerEmpireIndex = 2, DominantCultureEmpireIndex = 2 },
                // Third-party E3 territory dominated by E1 -> must NOT match E2's sphere preview
                new() { TerritoryIndex = 21, Name = "Memphis", OwnerEmpireIndex = 3, DominantCultureEmpireIndex = 1 },
                // Viewer E1 territory dominated by partner E2 -> matches MyInOtherSphere
                new() { TerritoryIndex = 5, Name = "Kyoto", OwnerEmpireIndex = 1, DominantCultureEmpireIndex = 2 }
            };

            var resp = new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest
                {
                    Viewer = 1,
                    GameId = "game-r13c",
                    LoadId = "load-r13c",
                    Turn = 356,
                    Kind = EmpirePreviewChecks.SphereMinorKind,
                    PartnerEmpireIndex = 2
                },
                SandboxFrame = 777,
                Succeeded = true,
                RequestStatus = "Completed",
                SphereAndMinor = new SphereAndMinorPreviewDto
                {
                    PartnerEmpireIndex = 2,
                    OtherTerritoriesInMySphere = 2,
                    MyTerritoriesInOtherSphere = 1
                }
            };

            string panel = NativeEmpirePreviewPanels.Format(view, resp);
            Assert(panel.Contains("Base-game Cultural Sphere of Influence (independent of Diplomacy expansion/Consulates): counts partner territories culturally dominated by you (OtherInMySphere) and your territories culturally dominated by them (MyInOtherSphere).", StringComparison.Ordinal) &&
                   panel.Contains("- **OtherInMySphere**: `2` — Explored matching territories: Carthago (Terr#14)", StringComparison.Ordinal) &&
                   panel.Contains("- **MyInOtherSphere**: `1` — Explored matching territories: Kyoto (Terr#5)", StringComparison.Ordinal) &&
                   !panel.Contains("Terr#20", StringComparison.Ordinal) &&
                   !panel.Contains("Terr#21", StringComparison.Ordinal),
                $"Sphere preview must explain base-game Cultural Sphere and list only matching explored territories:\n{panel}");

            // Zero & null counts must preserve native 0 / unknown without appending territory matches
            resp.SphereAndMinor.OtherTerritoriesInMySphere = 0;
            resp.SphereAndMinor.MyTerritoriesInOtherSphere = null;
            string zeroNullPanel = NativeEmpirePreviewPanels.Format(view, resp);
            Assert(zeroNullPanel.Contains("- **OtherInMySphere**: `0`", StringComparison.Ordinal) &&
                   zeroNullPanel.Contains("- **MyInOtherSphere**: `unknown`", StringComparison.Ordinal) &&
                   !zeroNullPanel.Contains("Explored matching territories", StringComparison.Ordinal),
                $"Zero/null sphere counts must preserve native 0/unknown and omit territory matches:\n{zeroNullPanel}");
        });

        runTest("DeepR13C-3: WrongSurrenderToOtherState gloss clarifies loser-side voluntary surrender on Locked Wartime Actions and ConflictLine without leaking hidden editor info", () =>
        {
            const string expectedGloss = "(loser-side voluntary surrender only; normal when winning — use surrender_terms(op=\"force\") once enemy War Support reaches 0)";

            // (a) Direct helper checks
            Assert(WarNegotiations.FormatLockedActionGloss("ProposeToSurrender", "WrongSurrenderToOtherState") == " " + expectedGloss,
                "ProposeToSurrender + WrongSurrenderToOtherState must return exact loser-side surrender gloss.");
            Assert(WarNegotiations.FormatLockedActionGloss("ProposeToSurrender", "WrongForceOtherToSurrenderState, WrongSurrenderToOtherState") == " " + expectedGloss,
                "Compound flags containing WrongSurrenderToOtherState must still attach gloss to ProposeToSurrender.");
            Assert(WarNegotiations.FormatLockedActionGloss("ProposeEndWarTreaty", "WrongSurrenderToOtherState") == string.Empty,
                "ProposeEndWarTreaty must NOT receive loser-side voluntary surrender gloss.");
            Assert(WarNegotiations.FormatLockedActionGloss("ProposeToSurrender", "WrongDiplomaticAction") == string.Empty &&
                   WarNegotiations.FormatLockedActionGloss(null, null) == string.Empty,
                "Non-matching actions/flags must return empty gloss.");

            // (b) End-to-end diplomacy panel + ConflictLine
            var view = BuildBaseView(seat: 1, turn: 356, expansionActive: false);
            var rel = MakeMajorRelation(viewer: 1, partner: 2, atWar: true);
            rel.AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "ProposeEndWarTreaty", IsAvailable = false, CanAfford = true, FailureFlags = "WrongDiplomaticAction", InfluenceCostExact = 0m },
                new() { Action = "ProposeToSurrender", IsAvailable = false, CanAfford = true, FailureFlags = "WrongSurrenderToOtherState", InfluenceCostExact = 0m }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            string conflict = EnginePanelInspector.ConflictLine(view, rel, detail: true);

            Assert(panel.Contains("Locked Wartime Actions (Greyed Tooltip)", StringComparison.Ordinal) &&
                   panel.Contains("`ProposeToSurrender`(InfCost=`0`, YourInf=`5000`, Flags=`WrongSurrenderToOtherState`) " + expectedGloss, StringComparison.Ordinal) &&
                   !panel.Contains("`ProposeEndWarTreaty`(InfCost=`0`, YourInf=`5000`, Flags=`WrongDiplomaticAction`) " + expectedGloss, StringComparison.Ordinal),
                $"Locked Wartime Actions must gloss ProposeToSurrender(WrongSurrenderToOtherState) cleanly:\n{panel}");

            Assert(conflict.Contains("WrongSurrenderToOtherState · ProposeToSurrender needs your open surrender editor " + expectedGloss, StringComparison.Ordinal) &&
                   !conflict.Contains("already open", StringComparison.Ordinal) &&
                   !conflict.Contains("sender E2", StringComparison.Ordinal) &&
                   !conflict.Contains("EmpireToFill", StringComparison.Ordinal),
                $"ConflictLine must clarify ProposeToSurrender while preserving WarDiplomacyReaudit17Tests invariants:\n{conflict}");
        });

        runTest("DeepR13C-4: Unlinked Grievance#6 (Money=6000, T354) vs active Demand#0 (Money=3000, T229) emits distinct-claim note and skips linked/same-money/inactive/reversed rows", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 356, expansionActive: false);
            var rel = MakeMajorRelation(viewer: 1, partner: 2, atWar: false);
            view.Diplomacy.MajorRelations.Add(rel);

            var demand0 = new DemandDto
            {
                Index = 0,
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 2,
                GrievanceType = "StoleMyPopulation",
                Status = "Valid",
                TargetGainType = "Money",
                MoneyValue = 3000f,
                MoneyValueExact = 3000m,
                GrievanceCount = 1,
                TurnCreated = 229
            };
            var grievance6 = new GrievanceDto
            {
                Index = 6,
                LinkedDemandIndex = -1,
                AggrievedEmpireIndex = 1,
                OffenderEmpireIndex = 2,
                GrievanceType = "StoleMyPopulation",
                Status = "Active",
                TargetGainType = "Money",
                MoneyValue = 6000f,
                MoneyValueExact = 6000m,
                TurnCreated = 354,
                MaxDuration = 15
            };
            view.Diplomacy.Demands.Add(demand0);
            view.Diplomacy.Grievances.Add(grievance6);

            // (a) Direct helper check
            string note = DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, grievance6);
            Assert(note == " (separate unlinked claim — distinct from Demand#0 created T229 with era-locked Money=3000)",
                $"Expected exact separate-claim overlap note; got: '{note}'");

            // (b) End-to-end diplomacy panel check
            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(panel.Contains("`grievanceId=6`", StringComparison.Ordinal) &&
                   panel.Contains("Money=`6000`", StringComparison.Ordinal) &&
                   panel.Contains("(separate unlinked claim — distinct from Demand#0 created T229 with era-locked Money=3000)", StringComparison.Ordinal) &&
                   panel.Contains("Demand#0", StringComparison.Ordinal) &&
                   panel.Contains("Money=`3000`", StringComparison.Ordinal) &&
                   panel.Contains("Created=T229", StringComparison.Ordinal),
                $"Diplomacy panel must explain Grievance#6 (6000) vs Demand#0 (3000, T229) as separate unlinked claims:\n{panel}");

            // (c) Negative cases must stay silent
            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, new GrievanceDto
            {
                Index = 7, LinkedDemandIndex = 0, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2,
                GrievanceType = "StoleMyPopulation", Status = "Active", TargetGainType = "Money", MoneyValueExact = 6000m, TurnCreated = 354
            }) == string.Empty, "Linked grievance (LinkedDemandIndex >= 0) must not emit unlinked overlap note.");

            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, new GrievanceDto
            {
                Index = 8, LinkedDemandIndex = -1, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2,
                GrievanceType = "StoleMyPopulation", Status = "Active", TargetGainType = "Money", MoneyValueExact = 3000m, TurnCreated = 354
            }) == string.Empty, "Same money value must not emit different-money overlap note.");

            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, new GrievanceDto
            {
                Index = 9, LinkedDemandIndex = -1, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2,
                GrievanceType = "OppressingMyPeople", Status = "Active", TargetGainType = "Money", MoneyValueExact = 6000m, TurnCreated = 354
            }) == string.Empty, "Different GrievanceType must not match.");

            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, new GrievanceDto
            {
                Index = 10, LinkedDemandIndex = -1, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 3,
                GrievanceType = "StoleMyPopulation", Status = "Active", TargetGainType = "Money", MoneyValueExact = 6000m, TurnCreated = 354
            }) == string.Empty, "Different OffenderEmpireIndex must not match.");

            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(view.Diplomacy, new GrievanceDto
            {
                Index = 11, LinkedDemandIndex = -1, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2,
                GrievanceType = "StoleMyPopulation", Status = "Active", TargetGainType = "Money", MoneyValueExact = null, MoneyValue = null
            }) == string.Empty, "Null money value must fail closed.");

            // Expired demand, reversed-direction incoming demand, and Territory demand must not match
            var negDip = new DiplomacyCompleteState
            {
                Demands = new List<DemandDto>
                {
                    new() { Index = 1, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, GrievanceType = "StoleMyPopulation", Status = "Expired", TargetGainType = "Money", MoneyValueExact = 3000m, TurnCreated = 200 },
                    new() { Index = 2, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, GrievanceType = "StoleMyPopulation", Status = "Valid", TargetGainType = "Money", MoneyValueExact = 3000m, TurnCreated = 210 },
                    new() { Index = 3, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, GrievanceType = "StoleMyPopulation", Status = "Valid", TargetGainType = "Territory", TargetTerritoryIndex = 14, MoneyValueExact = 0m, TurnCreated = 220 }
                }
            };
            Assert(DemandResponses.FormatUnlinkedGrievanceOverlapNote(negDip, grievance6) == string.Empty,
                "Expired, incoming-reversed, and Territory demands must not trigger Money overlap note.");
        });

        runTest("DeepR13C-5: MilitaryAndDiplomacyPanels suppresses Leverage/consulate_action when ExpansionActive==false and labels cityless rebel minors cleanly", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 356, expansionActive: false);
            var rel = MakeMajorRelation(viewer: 1, partner: 2, atWar: false);
            rel.BribeCosts = new List<BribeCostDto>
            {
                new() { CostKind = "TreatyType", Name = "Alliance", Index = 0, Cost = 1500f, CostExact = 1500m }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            // Cityless rebel minor (PatronizeFailures == "NoCity" and TerritoryIndices.Count == 0)
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 7,
                Name = "Rebels from the Brazilians",
                Status = "Young",
                EraIndex = 6,
                IsPeaceful = false,
                RemainingLifeTurns = 0f,
                RemainingLifeTurnsExact = 0m,
                MyPatronageStock = 0f,
                MyPatronageStockExact = 0m,
                TotalPatronage = 0f,
                TotalPatronageExact = 0m,
                MyPatronageNet = 0f,
                MyPatronageNetExact = 0m,
                MyPatronageShare = 0f,
                MyPatronageShareExact = 0m,
                CurrentPermission = "None",
                PatronizeFailures = "NoCity",
                TerritoryIndices = new List<int>()
            });

            // Normal city-owning minor
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 8,
                Name = "Nok",
                Status = "Zenith",
                EraIndex = 6,
                IsPeaceful = true,
                RemainingLifeTurns = 24f,
                RemainingLifeTurnsExact = 24m,
                MyPatronageStock = 40f,
                MyPatronageStockExact = 40m,
                TotalPatronage = 40f,
                TotalPatronageExact = 40m,
                MyPatronageNet = 4f,
                MyPatronageNetExact = 4m,
                MyPatronageShare = 1f,
                MyPatronageShareExact = 1m,
                CurrentPermission = "OpenContact",
                PatronizeFailures = "None",
                TerritoryIndices = new List<int> { 12 }
            });

            // (a) ExpansionActive == false suppresses Leverage `0` and consulate_action(op="leverage")
            string disabledPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(!disabledPanel.Contains("Leverage `0`", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("consulate_action(op=\"leverage\")", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("Embassy Leverage", StringComparison.Ordinal) &&
                   disabledPanel.Contains("- **Embassy Bribe / Grievance Options** (check current proposals for payment terms): Bribes=[TreatyType:Alliance=1500 Money]", StringComparison.Ordinal),
                $"ExpansionActive=false must suppress Leverage `0` and consulate_action(op=\"leverage\"):\n{disabledPanel}");

            // (b) Cityless rebel minor shows [Cityless Rebel — Patronage/Treaties unavailable] instead of Status=`Young`, RemainingLife=`0`, while preserving NoCity hint & normal minor lifecycle
            Assert(disabledPanel.Contains("**`minorId=7` Rebels from the Brazilians** | Peaceful=`False`, [Cityless Rebel — Patronage/Treaties unavailable], Era=`6`, Terrs=[]", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("Rebels from the Brazilians** | Peaceful=`False`, Status=`Young`", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("RemainingLife=`0`", StringComparison.Ordinal) &&
                   disabledPanel.Contains("City-less hostile Rebels/Raiders (`NoCity`)", StringComparison.Ordinal) &&
                   disabledPanel.Contains("**`minorId=8` Nok** | Peaceful=`True`, Status=`Zenith`, Era=`6`, RemainingLife=`24` turns, Terrs=[12]", StringComparison.Ordinal) &&
                   !disabledPanel.Contains("Nok** | Peaceful=`True`, [Cityless Rebel", StringComparison.Ordinal),
                $"Cityless rebel header must show [Cityless Rebel — Patronage/Treaties unavailable] while normal minor keeps Status/RemainingLife:\n{disabledPanel}");

            // Non-empty territories with NoCity must NOT be misclassified as cityless rebel
            Assert(!DemandResponses.IsCitylessRebelMinor(new MinorFactionRelationDto
            {
                PatronizeFailures = "NoCity",
                TerritoryIndices = new List<int> { 9 }
            }), "Minor owning territories must not be classified as cityless rebel.");

            // (c) ExpansionActive == true and ExpansionActive == null preserve Leverage & consulate_action pointer
            view.Diplomacy.ExpansionActive = true;
            string enabledPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(enabledPanel.Contains("Leverage `0`", StringComparison.Ordinal) &&
                   enabledPanel.Contains("consulate_action(op=\"leverage\")", StringComparison.Ordinal) &&
                   enabledPanel.Contains("Embassy Leverage / Bribe / Grievance Options", StringComparison.Ordinal),
                $"ExpansionActive=true must preserve Leverage and consulate_action(op=\"leverage\"):\n{enabledPanel}");

            view.Diplomacy.ExpansionActive = null;
            string unobservedPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(unobservedPanel.Contains("Leverage `0`", StringComparison.Ordinal) &&
                   unobservedPanel.Contains("consulate_action(op=\"leverage\")", StringComparison.Ordinal),
                $"ExpansionActive=null must preserve Leverage and consulate_action(op=\"leverage\"):\n{unobservedPanel}");
        });

        runTest("DeepR13C-6: Source hygiene and strict line caps across all Round 13C owned files (LateSocietyEconomyPanels<=600, MilitaryAndDiplomacyPanels<=975, zero LocalEmpire/EffectMapper)", () =>
        {
            string root = FindRepoRoot();
            var ownedLimits = new (string RelPath, int MaxLines, bool CheckSourceHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600, true),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/WarNegotiations.cs", 250, true),
                ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 975, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound02BSelectorsAndCompactPanelsTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound13CCongressSphereNegotiationDemandsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in ownedLimits)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Round 13C owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 13C owned file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                        $"Round 13C production file {relPath} must contain zero LocalEmpire references.");
                    Assert(!raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 13C production file {relPath} must contain zero EffectMapper references.");
                }
            }
        });
    }
}
