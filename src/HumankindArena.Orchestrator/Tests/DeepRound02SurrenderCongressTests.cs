using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound02SurrenderCongressTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView BuildSurrenderDraftView(
            decimal winnerWarScore,
            decimal overallDemandCost,
            bool moneyRetributionIncluded,
            bool laterFrame = false,
            bool blockSubmitWithWarScore = false)
        {
            var v = FieldView(1);
            if (laterFrame) v.Meta.SandboxFrame++;
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Empire 2",
                OtherIsAlive = true,
                IsAtWar = true,
                DiplomaticState = "War",
                WarScoreStatus = "Direct",
                WarStartingTurn = 120,
                WarInitiatorEmpireIndex = 2,
                MyWarSupport = 30f,
                TheirWarSupport = 80f,
                TheirWarSupportKnown = true,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    RelationState = "War",
                    EffectiveState = "War",
                    SurrenderSlotsRead = true
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new()
                    {
                        Action = "ProposeToSurrender",
                        IsAvailable = !blockSubmitWithWarScore,
                        CanAfford = !blockSubmitWithWarScore,
                        FailureFlags = blockSubmitWithWarScore ? "NotEnoughWarScore" : "None"
                    },
                    new()
                    {
                        Action = "CancelSurrenderProposition",
                        IsAvailable = true,
                        CanAfford = true,
                        FailureFlags = "None"
                    }
                }
            };
            v.Diplomacy.MajorRelations.Add(rel);
            v.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 7,
                WinnerEmpireIndex = 2,
                LoserEmpireIndex = 1,
                EmpireToFill = 1,
                EditorSlot = "CurrentSurrenderToOtherProposition",
                ReceivesEdits = true,
                IncludedTermsComplete = true,
                Status = "None",
                WinnerWarScore = (float)winnerWarScore,
                WinnerWarScoreExact = winnerWarScore,
                OverallDemandCost = (float)overallDemandCost,
                OverallDemandCostExact = overallDemandCost,
                IncludedDemandCost = (float)overallDemandCost,
                IncludedDemandCostExact = overallDemandCost,
                IncludedTerritoriesCost = 0f,
                IncludedTerritoriesCostExact = 0m,
                MustIncludeDemands = winnerWarScore >= overallDemandCost,
                MoneyRetributionIncluded = moneyRetributionIncluded,
                MoneyRetributionCount = moneyRetributionIncluded ? 3 : 0,
                MoneyRetributionGainPer = 100f,
                MoneyRetributionGainPerExact = 100m,
                MoneyRetributionWarCostPer = 10f,
                MoneyRetributionWarCostPerExact = 10m,
                SubmissionIncluded = false,
                SubmissionWarCost = 80f,
                SubmissionWarCostExact = 80m,
                SubmissionFailureFlags = "None"
            });
            return v;
        }

        Run("Audit18.04 Separate reparations are observations, not player-provided draft switches", () =>
        {
            var v=BuildSurrenderDraftView(50m,20m,true,blockSubmitWithWarScore:true);
            var draft=v.Diplomacy.SurrenderPropositions.Single();
            var text=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(text.Contains("Money Reparations: Included=`True`") && !text.Contains("moneyRetribution="),
                "Preserve the actual bill without offering private switches.");
            var next=BuildSurrenderDraftView(50m,20m,false,true).Diplomacy.SurrenderPropositions.Single();
            Assert(SurrenderBinding.Review(draft)!=SurrenderBinding.Review(next),"A change in native compensation must invalidate old review.");
            foreach(string key in new[]{"moneyRetribution","includeMoney"})
            {
                Assert(!TurnToolCatalog.AllSpecs["surrender_terms"].ParameterNames.Contains(key),"Retired parameter advertised.");
                foreach(var op in new[]{"force","propose","accept","cancel"})
                foreach(var value in new[]{"true","false","", "nonsense"})
                {
                    var a=new Dictionary<string,string>{{"op",op},{"empireId","2"},{"submit","false"},{key,value}};
                    Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("no","surrender_terms",a,v).Cmd==null,
                        "An unrecognized money switch became another order.");
                    a.Remove("empireId");a["otherEmpireIndex"]="2";
                    Assert(SurrenderBinding.ParsePlayerInput<SurrenderBinding>(a)==null,"Private switch accepted by plugin.");
                }
            }
        });
        Run("Audit18.04 Surrender drafts require explicit submission state, one selection, and a fresh bill",()=>{
            var v=BuildSurrenderDraftView(50m,20m,true);
            var p=new Dictionary<string,string>{{"op","propose"},{"otherEmpireIndex","2"}};
            bool Valid()=>SurrenderBinding.ParsePlayerInput<SurrenderBinding>(p)!=null;
            Assert(!Valid(),"An omitted submit chose a draft action.");
            p["submit"]="false";Assert(Valid(),"Cannot inspect draft.");
            p["vassalize"]="false";Assert(Valid(),"Cannot edit vassalization.");
            p["demandIndices"]="3";Assert(!Valid(),"Multiple changes in one submission.");
            p.Remove("demandIndices");p["submit"]="true";Assert(!Valid(),"Combined edit and submit.");
            p.Remove("vassalize");Assert(Valid(),"Reviewed submission denied.");
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("bad","surrender_terms",
                new(){{"op","propose"},{"empireId","2"}},v).Cmd==null,"Missing submit should not reach the bridge.");
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("draft","surrender_terms",
                new(){{"op","propose"},{"empireId","2"},{"submit","false"}},v).Cmd?.Parameters.ContainsKey("review")==true,
                "Explicit review lost the receipt.");
        });

        Run("Round02-2: Congress civic & crisis tallies, sway equilibrium, FoW voter masking and ideological consensus fields", () =>
        {
            // (a) Pure DTO fail-closed defaults.
            var defaultCivic = new InternationalCivicVoteDto();
            var defaultCrisis = new InternationalCrisisVoteDto();
            var defaultConsensus = new IdeologicalConsensusDto();
            var defaultTally = new CongressBallotTallyDto();
            var defaultBallot = new CongressKnownBallotDto();
            Assert(defaultCivic.TotalSwayEquilibriumExact == null && defaultCivic.ChoiceTallies.Count == 0 && defaultCivic.KnownBallots.Count == 0 &&
                   defaultCrisis.TotalSwayEquilibriumExact == null && defaultCrisis.IsWaitingForResult == null &&
                   defaultCrisis.IsWaitingForResultFromViewer == null && defaultCrisis.LoserActionChosen == null &&
                   defaultCrisis.WinnerEmpireIndex == null && defaultCrisis.LoserEmpireIndex == null &&
                   defaultCrisis.DeclaratorMoralExact == null && defaultCrisis.TargetedMoralExact == null &&
                   defaultCrisis.SideTallies.Count == 0 && defaultCrisis.KnownBallots.Count == 0 && defaultCrisis.DemandSummaries.Count == 0 &&
                   defaultConsensus.ActiveGlobalConsensusExact == null && defaultConsensus.ActiveSectionIndex == null && defaultConsensus.UnlockTurn == null &&
                   defaultTally.ChoiceIndex == -1 && defaultTally.TotalSwayExact == null && defaultTally.KnownVoterEmpireIndices.Count == 0 &&
                   defaultBallot.EmpireIndex == -1 && defaultBallot.ChoiceIndex == -1 && defaultBallot.SwayContributionExact == null,
                "New Congress DTO fields must default fail-closed (null scalars, -1 indices, empty lists).");

            // (b) Active civic + active crisis + ideological consensus rendering with FoW masking for unmet E3.
            var v = FieldView(1); // E1=self, E2=met, E0 & E3=unmet
            var ic = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = true,
                IsCrisisVoteUnlocked = true,
                IsIdeologicalConsensusUnlocked = true,
                AnyActiveCivicVote = true,
                ActiveCivicVoteIndex = 2,
                ActiveCivicVote = new InternationalCivicVoteDto
                {
                    CivicName = "Civic_PressFreedom",
                    State = "Active",
                    TurnBegin = 125,
                    TurnEnd = 130,
                    SessionLeaderEmpireIndex = 2,
                    MyBallotKnown = true,
                    MyChoiceIndex = 0,
                    TotalSwayEquilibriumExact = -7.5m,
                    ChoiceTallies =
                    {
                        new CongressBallotTallyDto
                        {
                            ChoiceIndex = 0,
                            TotalSwayExact = 12.5m,
                            VoterCount = 2,
                            KnownVoterEmpireIndices = { 1, 3 } // E3 unmet: panel must still mask!
                        },
                        new CongressBallotTallyDto
                        {
                            ChoiceIndex = 1,
                            TotalSwayExact = 5m,
                            VoterCount = 1,
                            KnownVoterEmpireIndices = { 2 }
                        }
                    },
                    KnownBallots =
                    {
                        new CongressKnownBallotDto { EmpireIndex = 1, ChoiceIndex = 0, SwayContributionExact = 6.5m },
                        new CongressKnownBallotDto { EmpireIndex = 3, ChoiceIndex = 0, SwayContributionExact = 6m }, // unmet E3
                        new CongressKnownBallotDto { EmpireIndex = 2, ChoiceIndex = 1, SwayContributionExact = 5m }
                    }
                },
                ActiveCrisisVotesCount = 1,
                ActiveCrisisVotes =
                {
                    new InternationalCrisisVoteDto
                    {
                        PoolAllocationIndex = 0,
                        State = "Active",
                        DeclaratorEmpireIndex = 2,
                        TargetedEmpireIndex = 1,
                        TurnBegin = 126,
                        TurnEnd = 131,
                        MyBallotKnown = true,
                        MySidedEmpireIndex = 1,
                        MySwayContributionExact = 4.5m,
                        TotalSwayEquilibriumExact = 3.25m,
                        IsWaitingForResult = true,
                        IsWaitingForResultFromViewer = false,
                        LoserActionChosen = "None",
                        DeclaratorMoralExact = 62.5m,
                        TargetedMoralExact = 45m,
                        SideTallies =
                        {
                            new CongressBallotTallyDto
                            {
                                ChoiceIndex = 2,
                                TotalSwayExact = 4.25m,
                                VoterCount = 1,
                                KnownVoterEmpireIndices = { 2 }
                            },
                            new CongressBallotTallyDto
                            {
                                ChoiceIndex = 1,
                                TotalSwayExact = 7.5m,
                                VoterCount = 2,
                                KnownVoterEmpireIndices = { 1 } // 1 unmet voter kept in VoterCount/TotalSwayExact only
                            }
                        },
                        KnownBallots =
                        {
                            new CongressKnownBallotDto { EmpireIndex = 1, ChoiceIndex = 1, SwayContributionExact = 4.5m },
                            new CongressKnownBallotDto { EmpireIndex = 2, ChoiceIndex = 2, SwayContributionExact = 4.25m }
                        },
                        DemandSummaries =
                        {
                            "E2->E1: BorderTension (Territory Terr#5)",
                            "E1->E2: OppressingFaith (Territory (unexplored))"
                        }
                    }
                },
                IdeologicalConsensuses =
                {
                    new IdeologicalConsensusDto
                    {
                        ConsensusIndex = 0,
                        DefinitionName = "IdeologyAxis_Economy",
                        ContributionCount = 3f,
                        ContributionCountExact = 3m,
                        ContributionRequired = 5f,
                        ContributionRequiredExact = 5m,
                        MyContributionCount = 1,
                        GlobalConsensus = -0.5f,
                        GlobalConsensusExact = -0.5m,
                        ActiveOrientationName = "Individualism",
                        ActiveGlobalConsensusExact = -0.375m,
                        ActiveSectionIndex = 0, // true zero must render!
                        UnlockTurn = 112
                    }
                }
            };
            v.Diplomacy.InternationalCongress = ic;

            string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(panel.Contains("Equilibrium=-7.5") &&
                   panel.Contains("Choice 0=12.5 sway (2 voter(s): E1, +1 unmet)") &&
                   panel.Contains("Choice 1=5 sway (1 voter(s): E2)") &&
                   panel.Contains("Known ballots: E1->Choice 0 (6.5 sway), E2->Choice 1 (5 sway)") &&
                   !panel.Contains("E3"),
                $"Civic tallies/equilibrium/FoW masking mismatch:\n{panel}");

            Assert(panel.Contains("MySway=4.5") &&
                   panel.Contains("Equilibrium=3.25") &&
                   panel.Contains("War Support: E2=62.5, E1=45") &&
                   panel.Contains("E2 (Declarator)=4.25 sway (1 voter(s): E2)") &&
                   panel.Contains("E1 (Targeted)=7.5 sway (2 voter(s): E1, +1 unmet)") &&
                   panel.Contains("Demands: E2->E1: BorderTension (Territory Terr#5); E1->E2: OppressingFaith (Territory (unexplored))"),
                $"Crisis tallies/moral/demands rendering mismatch:\n{panel}");

            Assert(panel.Contains("ActiveGlobal=-0.375") &&
                   panel.Contains("Section=0") &&
                   panel.Contains("Unlocked=T112"),
                $"Ideological consensus ActiveGlobal/Section=0/UnlockTurn rendering mismatch:\n{panel}");

            // Null optional consensus fields must not emit synthetic zeros.
            var axis = ic.IdeologicalConsensuses[0];
            axis.ActiveGlobalConsensusExact = null;
            axis.ActiveSectionIndex = null;
            axis.UnlockTurn = null;
            string panelNulls = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(!panelNulls.Contains("ActiveGlobal=") && !panelNulls.Contains("Section=") && !panelNulls.Contains("Unlocked="),
                "Unobserved consensus fields must remain omitted instead of rendering zeros.");
        });

        Run("Round02-3: Congress WaitingForResult crisis renders winner, loser, LoserActionChosen and viewer action flag cleanly", () =>
        {
            var v = FieldView(1);
            var crisis = new InternationalCrisisVoteDto
            {
                PoolAllocationIndex = 4,
                State = "EndedByAllEmpireVotes",
                DeclaratorEmpireIndex = 2,
                TargetedEmpireIndex = 1,
                TurnBegin = 120,
                TurnEnd = 126,
                MyBallotKnown = true,
                MySidedEmpireIndex = 1,
                MySwayContributionExact = 3m,
                TotalSwayEquilibriumExact = -4m,
                IsWaitingForResult = true,
                IsWaitingForResultFromViewer = true,
                LoserActionChosen = "None",
                WinnerEmpireIndex = 2,
                LoserEmpireIndex = 1,
                DeclaratorMoralExact = 80m,
                TargetedMoralExact = 30m,
                DemandSummaries = { "E2->E1: BorderTension (Money 400)" }
            };
            var ic = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCrisisVoteUnlocked = true,
                ActiveCrisisVotesCount = 1,
                ActiveCrisisVotes = { crisis },
                Options =
                {
                    new CongressOptionDto
                    {
                        Action = "SideWithCrisisTargeted",
                        ViewerEmpireIndex = 1,
                        CrisisId = 4,
                        Flags = "None"
                    }
                }
            };
            v.Diplomacy.InternationalCongress = ic;

            Assert(CongressRules.Scoped(v.Meta, ic),
                "WaitingForResult crisis (EndedByAllEmpireVotes) must pass CongressRules.Scoped.");
            Assert(!CongressRules.Available(v.Meta, ic, ic.Options[0]),
                "Ended WaitingForResult crisis must not treat SideWith voting options as available.");

            string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(panel.Contains("WaitingForResult: `EndedByAllEmpireVotes`") &&
                   panel.Contains("Winner=E2, Loser=E1") &&
                   panel.Contains("LoserAction=None") &&
                   panel.Contains("WaitingForResultFromViewer=True") &&
                   panel.Contains("Equilibrium=-4") &&
                   panel.Contains("War Support: E2=80, E1=30") &&
                   panel.Contains("E2->E1: BorderTension (Money 400)"),
                $"WaitingForResult crisis panel rendering mismatch:\n{panel}");

            crisis.IsWaitingForResultFromViewer = false;
            string winnerOrObserverPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", null);
            Assert(!winnerOrObserverPanel.Contains("WaitingForResultFromViewer=True") &&
                   winnerOrObserverPanel.Contains("Winner=E2, Loser=E1"),
                "Non-loser viewers must not see WaitingForResultFromViewer=True.");
        });

        Run("Round02-4: CongressFacts.cs native bindings, strict FoW gating, zero LocalEmpire leaks and <=980-line modularity guard", () =>
        {
            string cf = V065Code("src/HumankindLLMBridge/Extractors/CongressFacts.cs");
            Assert(cf.Contains("ComputeTotalSwayEquilibrium()") &&
                   cf.Contains("IsWaitingForResult()") &&
                   cf.Contains("IsWaitingForResultFromEmpire(") &&
                   cf.Contains("ComputeVoteResults(") &&
                   cf.Contains("LoserActionChosen") &&
                   cf.Contains("DeclaratorDemandsInfo") &&
                   cf.Contains("TargetedDemandsInfo") &&
                   cf.Contains("DeclaratorOnGoingDemands") &&
                   cf.Contains("TargetedOnGoingDemands") &&
                   cf.Contains("DeclaratorMoralInfo") &&
                   cf.Contains("TargetedMoralInfo") &&
                   cf.Contains("ActiveGlobalConsensus") &&
                   cf.Contains("ActiveSectionIndex") &&
                   cf.Contains("UnlockTurn"),
                "CongressFacts.cs must forward all Round 2 native Congress vote, crisis result, moral, demand, and consensus fields.");

            Assert(cf.Contains("DiplomaticViewerRules.KnowsMajor(meta,") &&
                   cf.Contains("SocietyVisibility.Explored(view,") &&
                   cf.Contains("ComputeTerritoryExploredPercentage(") &&
                   cf.Contains("Territory (unexplored)"),
                "CongressFacts.cs must enforce KnowsMajor voter gating and explored-territory demand masking.");

            Assert(!cf.Contains("LocalEmpire") &&
                   !cf.Contains(".TargetedInitialSwayStock") &&
                   !cf.Contains("Snapshots.InternationalSnapshot"),
                "CongressFacts.cs must never read LocalEmpire, private initial sway, or E0 UI InternationalSnapshot.");

            string[] round02Files =
            {
                "src/HumankindArena.Contracts/CongressVoteModels.cs",
                "src/PlayerScope/BridgeGuard/SurrenderBinding.cs",
                "src/PlayerScope/PlayerRules/SurrenderSelection.cs",
                "src/HumankindLLMBridge/Orders/SurrenderOrders.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SurrenderEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs",
                "src/HumankindLLMBridge/Extractors/CongressFacts.cs",
                "src/HumankindArena.CliHost/Panels/CongressPanel.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderReadout.cs",
                "src/HumankindArena.CliHost/Panels/SurrenderBalance.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound02SurrenderCongressTests.cs"
            };
            foreach (string relPath in round02Files)
            {
                Assert(V065FileExists(relPath), $"Expected Round 2 file missing: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines <= 980, $"Round 2 file {relPath} exceeds 980-line modular cap ({lines} lines).");
            }
        });
    }
}
