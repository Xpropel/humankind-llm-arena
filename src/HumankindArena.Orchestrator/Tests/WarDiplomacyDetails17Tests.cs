using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWarDiplomacyDetails17Tests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView DiplomacyView(
            int viewer = 3,
            int partner = 1,
            string state = "War",
            bool atWar = true,
            string warScoreStatus = "Direct",
            bool fullyKnown = true,
            bool partnerAlive = true)
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = viewer;
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.GameId = "game-war";
            v.Meta.LoadId = "load-war";
            v.Meta.Turn = 351;
            v.Meta.SandboxFrame = 50;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = viewer, IsSelf = true },
                new() { EmpireIndex = partner, IsSelf = false }
            };
            v.Diplomacy.GrievanceViewerEmpireIndex = viewer;
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = partner,
                OtherIsAlive = partnerAlive,
                IsFullyKnown = fullyKnown,
                DiplomaticState = state,
                IsAtWar = atWar,
                WarScoreStatus = warScoreStatus,
                MyCurrentWarScoreExact = warScoreStatus == "Direct" ? 60m : null,
                TheirCurrentWarScoreExact = warScoreStatus == "Direct" ? 25m : null,
                MyWarSupport = 75f,
                TheirWarSupport = 40f,
                TheirWarSupportKnown = fullyKnown
            });
            return v;
        }

        static DiplomaticDetailRequest Req(int viewer, int partner, string kind) => new()
        {
            Viewer = viewer,
            Partner = partner,
            GameId = "game-war",
            LoadId = "load-war",
            Turn = 351,
            Kind = kind
        };

        Run("Audit19 Diplomacy selectors are exact, current and private across zero contacts, E0 and unknown seats",()=>
        {
            static EmpireCompleteHumanView Frame(int viewer,int peer)
            {
                var v=DiplomacyView(viewer,peer);
                v.Meta.IsAlive=true;
                v.Meta.BridgeVersion="0.6.19";
                foreach(var x in v.Meta.KnownFameStandings)x.IsAlive=true;
                return v;
            }
            static string Description(EmpireCompleteHumanView v)
            {
                var palette=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                var panel=palette.OpenAiTools[palette.ActiveToolNames.IndexOf("view_panel")];
                return System.Text.Json.JsonSerializer.SerializeToElement(panel).GetProperty("function")
                    .GetProperty("parameters").GetProperty("properties").GetProperty("targetId")
                    .GetProperty("description").GetString()!;
            }
            static ToolProcessOutcome Panel(EmpireCompleteHumanView v,string value,int? seat=null) =>
                new InspectionAndMetaToolHandler().ExecuteAsync(
                    new ToolSessionContext(v.Meta.Turn,seat??v.Meta.EmpireIndex,new(),null!,null!,null!),
                    new(),TurnToolCatalog.AllSpecs["view_panel"],new(){{"tab","diplomacy"},{"targetId",value}},
                    v,default).GetAwaiter().GetResult();
            const string copied="empireId:warscore";
            var opening=Frame(0,3);
            opening.Diplomacy.MajorRelations.Clear();
            opening.Meta.KnownFameStandings.RemoveAll(x=>!x.IsSelf);
            string zero=Description(opening);
            var denied=Panel(opening,copied);
            Assert(zero.Contains(DiplomaticTargets.Overview) && !zero.Contains(":warscore") &&
                !zero.Contains(":morale") && !denied.Succeeded && denied.ErrorCode=="UnknownDiplomacySelector" &&
                denied.Feedback.EndsWith(DiplomaticTargets.Overview) && !denied.Feedback.Contains(copied),
                "Opening with no contacts advertised an unusable target or echoed a literal placeholder.");
            var war=Frame(3,0);
            string active=Description(war);
            Assert(active.Contains("0:warscore") && active.Contains("0:morale") && !active.Contains(copied) &&
                Panel(war,copied).Feedback.Contains("0:warscore") && Panel(war,"0:warscore").ErrorCode=="DiplomacyDetailUnavailable" &&
                Description(opening)==zero,"A valid zero index was dropped or escaped into another seat's tool catalog.");
            Assert(!Panel(war,copied,2).Feedback.Contains("0:warscore") &&
                !Panel(war,"1:warscore").Feedback.Contains("1:morale") &&
                Panel(war,"1").ErrorCode=="UnknownDiplomacySelector" &&
                Panel(war,"1:sphere").ErrorCode=="UnknownDiplomacySelector" &&
                Panel(war,"E1:exhaustion").ErrorCode=="UnknownDiplomacySelector",
                "A mismatched seat or unseen numeric id obtained a suggested detail.");
            var rel=war.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==0);
            rel.MyCurrentWarScoreExact=null;
            Assert(!Description(war).Contains("0:warscore") && Description(war).Contains("0:morale"),
                "A missing direct score must suppress only that detail.");
            rel.IsFullyKnown=false;
            Assert(Description(war)==zero && Panel(war,"0:morale").ErrorCode=="MoraleDetailsUnavailable",
                "One-way contact became a suggested target.");
            rel.IsFullyKnown=true;
            rel.OtherIsAlive=false;
            Assert(Description(war)==zero,"Eliminated contact remained selectable.");
            rel.OtherIsAlive=true;
            rel.Conflict=new(){ ViewerEmpireIndex=2, PartnerEmpireIndex=0 };
            Assert(Description(war)==zero,"Another player's embassy advertised a target.");
            rel.Conflict=null;
            war.Meta.KnownFameStandings.RemoveAll(x=>!x.IsSelf);
            Assert(Description(war)==zero && !Panel(war,"0:warscore").Feedback.Contains("0:morale"),
                "A stale relation survived loss of the known-fame entry.");
        });

        Run("WarDiplomacyDetails17: WarScore requires direct bilateral war and rejects linked vassal war, peace, partial contact and third-party pairs", () =>
        {
            var direct = DiplomacyView(3, 1, "War", atWar: true, warScoreStatus: "Direct");
            Assert(WarDiplomacyDetailChecks.CanQueryWarScore(direct, Req(3, 1, "warscore"), out _),
                "Direct war must allow warscore query.");

            // Linked vassal proxy war must be rejected with clear domain code.
            var linked = DiplomacyView(2, 1, "VassalToExternal", atWar: true, warScoreStatus: "Linked");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(linked, Req(2, 1, "warscore"), out _),
                "Linked vassal war must not allow bilateral warscore query.");
            var linkedRes = LiveDiplomacyDetailsPanel.ReadAsync(linked, 2, 351, "1:warscore", null,
                (_, _, _) => throw new Exception("Linked war should be rejected before calling bridge."), default).GetAwaiter().GetResult();
            Assert(!linkedRes.Succeeded && linkedRes.ErrorCode == "LinkedWarHasNoBilateralWarScore",
                $"Expected LinkedWarHasNoBilateralWarScore, got {linkedRes.ErrorCode}: {linkedRes.Feedback}");

            // Peace, PartialyKnown, dead partner, self-pair, third-party pair all rejected.
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(DiplomacyView(3, 1, "Peace", atWar: false, warScoreStatus: "None"), Req(3, 1, "warscore"), out _),
                "Peace must not allow warscore query.");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(DiplomacyView(3, 1, "PartialyKnown", atWar: false, warScoreStatus: "None", fullyKnown: false), Req(3, 1, "warscore"), out _),
                "PartialyKnown must not allow warscore query.");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(DiplomacyView(3, 1, "War", atWar: true, warScoreStatus: "Direct", partnerAlive: false), Req(3, 1, "warscore"), out _),
                "Dead partner must not allow warscore query.");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(direct, Req(3, 3, "warscore"), out _), "Self pair must be rejected.");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(direct, Req(2, 1, "warscore"), out _), "Wrong viewer must be rejected.");
            Assert(!WarDiplomacyDetailChecks.CanQueryWarScore(direct, Req(3, 0, "warscore"), out _), "Unknown partner must be rejected.");

            // DTO intentionally omits WarScoreGlobalMultiplier.
            Assert(typeof(WarScoreSideBreakdownDto).GetProperty("WarScoreGlobalMultiplier") == null,
                "WarScoreSideBreakdownDto must never expose private WarScoreGlobalMultiplier.");
        });

        Run("WarDiplomacyDetails17: Morale requires confirmed mutual full contact, accepts vassal bilateral view, and blocks one-way contact leaks", () =>
        {
            var peace = DiplomacyView(3, 1, "Peace", atWar: false, warScoreStatus: "None", fullyKnown: true);
            Assert(WarDiplomacyDetailChecks.CanQueryMorale(peace, Req(3, 1, "morale"), out _),
                "Full-contact Peace must allow morale breakdown.");

            var vassal = DiplomacyView(2, 1, "VassalToExternal", atWar: true, warScoreStatus: "Linked", fullyKnown: true);
            Assert(WarDiplomacyDetailChecks.CanQueryMorale(vassal, Req(2, 1, "morale"), out _),
                "Full-contact VassalToExternal keeps its own bilateral morale gauge.");

            // One-way contact (PartialyKnown / IsFullyKnown=false) MUST be blocked so opponent affinity/stability never leak.
            var oneWay = DiplomacyView(3, 1, "PartialyKnown", atWar: false, warScoreStatus: "None", fullyKnown: false);
            Assert(!WarDiplomacyDetailChecks.CanQueryMorale(oneWay, Req(3, 1, "morale"), out _),
                "One-way contact must block RequestDiplomaticMoraleDetails.");
            var oneWayFlag = DiplomacyView(3, 1, "Peace", atWar: false, warScoreStatus: "None", fullyKnown: false);
            Assert(!WarDiplomacyDetailChecks.CanQueryMorale(oneWayFlag, Req(3, 1, "morale"), out _),
                "IsFullyKnown=false must block RequestDiplomaticMoraleDetails.");
        });

        Run("Audit19 Missing direct war detail keeps the dated seat total and never borrows a stale reply",()=>
        {
            var v=DiplomacyView(0,3);var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==3);
            r.MyCurrentWarScoreExact=0;r.TheirCurrentWarScoreExact=0;
            v.Diplomacy.SurrenderPropositions=[new(){WinnerEmpireIndex=0,LoserEmpireIndex=3,EmpireToFill=0,
                Status="None",EditorSlot="ForcedOtherToSurrenderProposition",ReceivesEdits=true}];
            ToolProcessOutcome Query(DiplomaticDetailResponse? answer)=>
                LiveDiplomacyDetailsPanel.ReadAsync(v,0,351,"3:warscore",null,(_,_,_)=>Task.FromResult(answer),
                    default).GetAwaiter().GetResult();
            var failed=Query(null);
            Assert(!failed.Succeeded && failed.ErrorCode=="DiplomacyDetailUnavailable" &&
                failed.Feedback.Contains("T351 frame 50") && failed.Feedback.Contains("0/0") &&
                failed.Feedback.Contains("unsubmitted") && failed.Feedback.Contains("targetId=\"3\"") &&
                failed.AuditedActions.Count==0,"A missing detail erased known zero totals or misrepresented a draft.");
            var foreign=Query(new(){Selection=Req(2,1,"warscore"),SandboxFrame=9876,
                MyWarScore=new(){TotalWarScoreExact=4928}});
            Assert(failed.Feedback==foreign.Feedback,"The fallback used values from another seat.");
            v.Diplomacy.SurrenderPropositions.Clear();
            Assert(!Query(null).Feedback.Contains("unsubmitted"),"A closed draft was presented as open.");
            var bridge=V065Source("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");
            Assert(bridge.Contains("catch (SnapshotSyncHook.SnapshotUnavailableException) { throw; }") &&
                bridge.Contains("busy && status == \"DispatchUnavailable\""),
                "Temporary read failures must reach HTTP 503 without treating stale selections as retryable.");
        });

        Run("WarDiplomacyDetails17: validates response binding, sums, frame freshness and panel rendering", () =>
        {
            var v = DiplomacyView(3, 1, "War", atWar: true, warScoreStatus: "Direct");
            var wq = Req(3, 1, "warscore");
            var goodWar = new DiplomaticDetailResponse
            {
                Selection = wq,
                SandboxFrame = 50,
                MyWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 3, OpponentEmpireIndex = 1, TotalWarScoreExact = 60m,
                    FromDemandsExact = 10m, DemandsCount = 1, FromCapturedCitiesExact = 50m, CapturedCityTerritoriesCount = 2
                },
                TheirWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 3, TotalWarScoreExact = 25m,
                    FromCapturedCitiesExact = 25m, CapturedCityTerritoriesCount = 1
                }
            };
            Assert(WarDiplomacyDetailChecks.Safe(v, wq, goodWar), "Valid warscore response must pass Safe.");

            // Mismatched total or regressed frame fails Safe.
            goodWar.MyWarScore.TotalWarScoreExact = 99m;
            Assert(!WarDiplomacyDetailChecks.Safe(v, wq, goodWar), "Mismatched TotalWarScoreExact must fail Safe.");
            goodWar.MyWarScore.TotalWarScoreExact = 60m;
            goodWar.SandboxFrame = 49;
            Assert(!WarDiplomacyDetailChecks.Safe(v, wq, goodWar), "Regressed SandboxFrame must fail Safe.");
            goodWar.SandboxFrame = 50;

            var warPanelRes = LiveDiplomacyDetailsPanel.ReadAsync(v, 3, 351, "E1:warscore", null,
                (q, _, _) => Task.FromResult<DiplomaticDetailResponse?>(goodWar), default).GetAwaiter().GetResult();
            Assert(warPanelRes.Succeeded && warPanelRes.Feedback.Contains("Captured Enemy City Territories: `50` (`2` territory(ies))"),
                $"War score panel formatting mismatch:\n{warPanelRes.Feedback}");

            var mq = Req(3, 1, "morale");
            var goodMorale = new DiplomaticDetailResponse
            {
                Selection = mq,
                SandboxFrame = 51,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 3, OpponentEmpireIndex = 1, MoraleExact = 75m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 80m, BonusDefaultMoraleFromAffinityExact = 30m,
                    DeltaOverTimeTotalExact = 2m,
                    OverTimeLines = new List<MoraleDeltaLineDto> { new() { InfluenceCode = "Demands", Occurrences = 1, ValueExact = 2m, Label = "+2 from 1 Demands" } },
                    DeltaInstantTotalExact = 10m,
                    InstantLines = new List<MoraleDeltaLineDto> { new() { InfluenceCode = "BattleWon", Occurrences = 1, ValueExact = 10m, Label = "+10 from Battle Won" } }
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 3, MoraleExact = 40m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m, BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = -4m,
                    OverTimeLines = new List<MoraleDeltaLineDto> { new() { InfluenceCode = "OurCityOccupiedByThem", Occurrences = 2, ValueExact = -4m, Label = "-4 from 2 occupied cities" } },
                    DeltaInstantTotalExact = 0m
                }
            };
            Assert(WarDiplomacyDetailChecks.Safe(v, mq, goodMorale), "Valid morale response must pass Safe.");
            goodMorale.MyMorale.DeltaOverTimeTotalExact = 99m;
            Assert(!WarDiplomacyDetailChecks.Safe(v, mq, goodMorale), "Mismatched overtime sum must fail Safe.");
            goodMorale.MyMorale.DeltaOverTimeTotalExact = 2m;

            var moralePanelRes = LiveDiplomacyDetailsPanel.ReadAsync(v, 3, 351, "1:morale", null,
                (q, _, _) => Task.FromResult<DiplomaticDetailResponse?>(goodMorale), default).GetAwaiter().GetResult();
            Assert(moralePanelRes.Succeeded && moralePanelRes.Feedback.Contains("AffinityBonus=`+30`") &&
                   moralePanelRes.Feedback.Contains("OurCityOccupiedByThem"),
                $"Morale panel formatting mismatch:\n{moralePanelRes.Feedback}");
        });
    }
}
