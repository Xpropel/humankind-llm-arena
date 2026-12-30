using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueueTimingAndEndGameTests(Action<string, Action> Run)
    {
        RunCityQueueContext19Tests(Run);
        RunInfrastructureBattleMenuTests(Run);
        RunSiteRecheck274(Run);
        Run("FB35. Queue duration uses separate whole production ticks across every city surface", () =>
        {
            Assert(ConstructionDuration.WholeTurns(500, 0, 499.3f) == 2 &&
                   ConstructionDuration.WholeTurns(638, 0, 363.7f) == 2 &&
                   ConstructionDuration.WholeTurns(794, 0, 363.7f) == 3 &&
                   ConstructionDuration.WholeTurns(500.1f, 500f, 0.1f) == 1 &&
                   ConstructionDuration.WholeTurns(500, 500, 0) == 0, "Round remaining Industry up on each row.");
            var view = Batch2BaseView(3);
            var city = view.Settlements.Single();
            city.Yields.Industry = 499.32f;
            city.CurrentProductionStock = 45;
            city.ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Repeatable_Food", InvestedProduction = 0, ProductionCost = 500, TargetTileIndex = -1 },
                new() { QueueIndex = 1, DefinitionName = "Unit_Era1_Warrior", InvestedProduction = 0, ProductionCost = 100, TargetTileIndex = -1 }
            };
            string turn = Batch2Prompt(view);
            string panel = EnginePanelInspector.InspectPanel(view, "cities", "791:queue");
            string map = LiveMapDatabase.ExecuteMapCity(view, "791", null);
            string receipt = EditableQueueToolHandler.FormatLiveCityQueueTimeline(city, view);
            foreach (var text in new[] { turn, panel, map, receipt })
            {
                Batch2AssertContains(text, ConstructionQueueTiming.Legend, "Every surface explains the same rounding rule.");
                Batch2AssertContains(text, "0/500", "Preserve invested Industry separately from reserves.");
            }
            Batch2AssertContains(turn, "Cumul ~`3`t", "HUD includes both rounded rows.");
            Batch2AssertContains(panel, "Cumul `~3`t", "City panel includes both rounded rows.");
            Batch2AssertContains(receipt, "499.32", "Preserve visible production precision near the tick boundary.");
            Batch2AssertContains(receipt, "Cumul ~`3`t", "Action receipt includes both rounded rows.");
            Batch2AssertContains(map, "`2` turns for this row", "Map duration refers to the individual row.");
        });

        Run("R291 shared queue legend separates identical project and city UI amounts from contributions", () =>
        {
            var legend = ConstructionQueueTiming.Legend;
            Assert(System.Text.Encoding.UTF8.GetByteCount(legend) < 125 && legend.Contains("Round each ETA up for Cumul.") &&
                   legend.Contains("Shared heads use project progress and ETA.") &&
                   legend.Contains("City UI cannot prove contributions.") && legend.EndsWith("? = unknown.", StringComparison.Ordinal),
                "Give the project and city UI distinct scopes within the original legend budget.");

            // Keep the same numbers while changing their source. Amount equality alone proves no attribution.
            var v = Batch2BaseView(2);
            var city = v.Settlements.Single();
            v.Meta.BridgeVersion = "0.6.20";
            v.Meta.GameId = "synthetic"; v.Meta.LoadId = "only"; v.Meta.EmpireGuid = 12;
            v.Meta.SandboxFrame = 23; v.Meta.SeatObservationSequence = 8;
            v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(23);
            v.Economy.FixedPointScale = 1000;
            city.CurrentProductionStock = 17; city.CurrentProductionInvested = 37.5m;
            city.ObservedConstructionQueueLength = 1;
            var row = new QueuedConstructionDto
            {
                QueueIndex = 0, ConstructionId = 71, Category = "Unit", DefinitionName = "Unit_Era1_Warrior",
                TargetTileIndex = -1, TargetColumn = -1, TargetRow = -1, FailureFlags = "None",
                InvestedProductionExact = 37.5m, InvestedProduction = 37.5f, ProductionCostExact = 150, ProductionCost = 150,
                Presentation = new() { ConstructionQueueFrame = 7, ProductionInvestedExact = 37.5m, ProductionCostExact = 150,
                    RemainingProductionTurns = 3, FailureFlags = "None" }
            };
            city.ConstructionQueue = [row];
            string Receipt() => EditableQueueToolHandler.FormatLiveCityQueueTimeline(city, v);
            string Stocks() => ConstructionQueueTiming.ProductionStocks(city, v);
            const string ordinary = "Reserve=`17`, QueueHeadInvested=`37.5`";
            string direct = Receipt();
            Assert(Stocks() == ordinary && direct.Contains("UI progress 37.5/150 Ind") && !direct.Contains("shared project total"),
                "Ordinary progress became pooled.");

            row.ConstructionId = 72;
            row.Presentation.ProductionInvestedExact = 0;
            row.Presentation.ProductionCostExact = null;
            row.Category = "EmpireWideConstructionParticipation";
            row.DefinitionName = "Demo_Participation";
            var project = new EmpireWideConstructionDto
            {
                EmpireIndex = 2, DefinitionName = "Demo_Project", ParticipationDefinitionName = row.DefinitionName,
                Status = "InConstruction", IsAllocated = true, VisibleSiteOnly = false, IsFrozen = false,
                ParticipantsObserved = true, ParticipatingSettlementGuids = [city.SettlementGuid], TileIndex = 7,
                CostExact = 150, Cost = 150, InvestedExact = 37.5m, Invested = 37.5f, InvestedResource = 37.5f,
                ProductionGainPerTurnExact = 60, ProductionGainPerTurn = 60,
                RemainingTurns = 2, RawProductionTimer = 2, NumberOfRemainingProductionTurns = 2
            };
            v.WondersAndProjects.EmpireWideConstructions.Add(project);
            var timing = ConstructionQueueTiming.For(row, city, v);
            const string local = "local participation UI 0/? Ind";
            string first = Receipt();
            Assert(Stocks() == ordinary + " (current shared project total)" &&
                   timing is { ProjectTimer: true, Turns: 2, UiTurns: 3 } &&
                   first.Contains("shared project total 37.5/150 Ind") && first.Contains(local) &&
                   first.Contains("Cumul ~`2`t") && first.Split(legend, StringSplitOptions.None).Length == 2,
                "Shared ETA, UI timer and explicit zero must remain separate.");
            row.Presentation.ProductionInvestedExact = 37.5m;
            row.Presentation.ProductionCostExact = 150;
            Assert(Receipt() == first.Replace(local, "local participation UI 37.5/150 Ind", StringComparison.Ordinal),
                "Matching city UI amounts must change only the UI quote, never the project total or timing.");

            project.ParticipantsObserved = null;
            string unbound = Receipt();
            Assert(Stocks().Contains("QueueHeadInvested=`Unknown` (shared project link unverified)") &&
                   unbound.Contains("Shared project link unverified. City UI unavailable.") &&
                   !unbound.Contains("local participation UI") && !unbound.Contains("shared project total"),
                "Matching values cannot establish participation without a verified member list.");
        });

        Run("FB35. Missing or blocked production cannot turn into a fictitious one-turn completion", () =>
        {
            var view = Batch2BaseView(1);
            var city = view.Settlements.Single();
            city.Yields.Industry = 0;
            var head = city.ConstructionQueue[0];
            head.TurnsRemainingEstimate = 6000;
            Assert(ConstructionDuration.WholeTurns(60, 0, 0) < 0 &&
                   ConstructionDuration.WholeTurns(-1, 0, 42) < 0 &&
                   ConstructionDuration.WholeTurns(float.MaxValue, 0, 42) < 0 &&
                   ConstructionDuration.WholeTurns(2147484, 0, 42) == (int)Math.Ceiling(2147484m/42m) &&
                   ConstructionQueueTiming.For(head, city, view).Turns == null, "Unknown duration must stay unknown.");
            Assert(ConstructionQueueTiming.BuildLabel(new() { ProductionCost = 60, ExactTurnsToBuild = 6000 }, 0f) == "?",
                "A legacy zero-rate construction estimate cannot be displayed as real.");
            city.Yields.Industry = 100;
            head.FailureFlags = "ConstructionInsideBattle";
            city.ConstructionQueue.Add(new() { QueueIndex = 1, DefinitionName = "Repeatable_Food", InvestedProduction = 0, ProductionCost = 150 });
            string receipt = EditableQueueToolHandler.FormatLiveCityQueueTimeline(city, view);
            Batch2AssertContains(receipt, "**`2`t** (Cumul ~`?`t)", "A blocked head prevents a cumulative ETA for later rows.");
        });

        Run("T71 UI estimate and a longer whole-turn calculation stay distinct across player surfaces",()=>
        {
            var v=Batch2BaseView(3);
            var city=v.Settlements.Single();
            city.Yields.Industry=115.56f;
            var head=city.ConstructionQueue[0];
            head.ProductionCost=285;
            head.InvestedProduction=169.42f;
            head.Presentation=new(){RemainingProductionTurns=1,ProductionTurns=3,ProductionGain=115.56f,Started=true};
            var result=ConstructionQueueTiming.For(head,city,v);
            Assert(result.UiTurns==1 && result.Turns==2,"Rate rounding replaced by an optimistic UI quote.");
            string[] Surfaces()=>[Batch2Prompt(v), EnginePanelInspector.InspectPanel(v,"cities","791:queue"),
                LiveMapDatabase.ExecuteMapCity(v,"791",null),EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,v)];
            foreach(var text in Surfaces())Batch2AssertContains(text,"UI 1t [rate estimate differs]","Different estimate hidden.");
            city.CityFlags="Capital, Besieged";
            Assert(ConstructionQueueTiming.For(head,city,v).Turns==null,"Siege forecasts completion without qualification.");
            foreach(var text in Surfaces())Batch2AssertContains(text,"besieged — city production paused/uncertain while under siege","Siege risk missing.");
            city.CityFlags="None";
            head.Presentation.Frozen=true;
            head.Presentation.RemainingProductionTurns=int.MaxValue;
            head.Presentation.ProductionTurns=int.MinValue;
            Assert(ConstructionQueueTiming.For(head,city,v).Turns==null &&
                !BuyoutLedger.NativeProgress(head).Contains("214748"),"Timer sentinel or paused completion leaked.");
            head.Presentation.Frozen=false;
            head.Presentation.RemainingProductionTurns=0;
            Assert(ConstructionQueueTiming.For(head,city,v).UiTurns==null,"A zero default looks like a completion.");
            head.ProductionCost=169.42f;
            Assert(ConstructionQueueTiming.For(head,city,v).UiTurns==0,"Real zero was lost.");
        });

        Run("FB37. Elimination, vassalage and pollution are separate public end-game rules", () =>
        {
            var view = Batch2BaseView(3);
            var end = view.Meta.EndGame;
            end.ActiveDefinitionName = "EndGameDefinition_LastHumanStanding";
            end.EndGameStatus = "NotEnded";
            end.Conditions.Add(new() { TypeName = "EmpireEliminated", IsEnabled = true });
            end.Conditions.Add(new() { TypeName = "AllEmpireVassalized", IsEnabled = true, NumberOfConcurentTurnBeforeEnd = 10 });
            end.Conditions.Add(new() { TypeName = "Pollution", IsEnabled = true });
            var prompt = Batch2Prompt(view);
            Batch2AssertContains(prompt, "EndGameRules=`Last Human Standing`", "Use active engine rules when config is absent.");
            foreach (string rendered in new[] { Batch2LineContaining(prompt, "- **End-Game Rules (engine truth)**"),
                         EnginePanelInspector.FormatEndGameStatusLine(view) })
            {
                Batch2AssertContains(rendered, "at most one living Major, counting vassals as alive", "Default EmpireEliminated scope.");
                Batch2AssertContains(rendered, "direct vassals, with no holding period", "No fake ten-turn wait.");
                Batch2AssertContains(rendered, "Pollution requires global stock", "Show the pollution threshold check.");
                Batch2AssertContains(rendered, "no human-controlled Major alive", "Engine elimination exception.");
                Batch2AssertNotContains(rendered, "TurnsBeforeEnd=10", "An unused definition field is not a countdown.");
            }
            end.Conditions[0].ParameterNotes.Add("OptionalEmpireIndexes=2,3");
            Batch2AssertContains(EnginePanelInspector.FormatEndGameStatusLine(view), "zero survivors in its scenario group",
                "A scoped scenario must not inherit normal EmpireEliminated semantics.");
            end.Conditions[0].IsEnabled = false;
            Batch2AssertNotContains(EnginePanelInspector.FormatEndGameStatusLine(view), "zero survivors", "Skip disabled semantics.");
        });

        Run("End game only exposes current personal ties and identified eliminations",()=>
        {
            var view=Batch2BaseView(0);
            view.Meta.BridgeVersion="0.6.17";
            view.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true,IsAlive=true},
                new(){EmpireIndex=1,IsAlive=true},new(){EmpireIndex=2,IsAlive=false}];
            var end=view.Meta.EndGame;
            end.DefinitionName="EndGameDefinition_LastHumanStanding";
            end.ActiveDefinitionName="EndGameDefinition_TurnLimit";
            end.Conditions=[new(){TypeName="Pollution",IsEnabled=true}];
            end.LastHumanStanding=new(){SovereignMajorEmpireCount=1,OnlyOneSovereignRemains=true,
                VassalizedEmpireIndices=[3],EliminatedEmpireIndices=[3],PollutionTriggerEnabled=true,
                GlobalPollutionStock=98765,GlobalPollutionThreshold=98766};
            view.Economy.PollutionEnabled=true;
            view.Economy.GlobalPollutionStockExact=12.001m;
            view.Economy.GlobalEndGamePollutionThresholdExact=400m;
            string[] Shows()=>[EnginePanelInspector.FormatEndGameStatusLine(view),
                Batch2LineContaining(Batch2Prompt(view),"- **End-Game Rules (engine truth)**")];
            Assert(EndGameViewerProgress.Standing(view)==null && Shows().All(s=>s.Contains("12.001/400") &&
                !s.Contains("LHSProgress") && !s.Contains("Last-Human-Standing") && !s.Contains("9876") &&
                !s.Contains("E3") && !s.Contains("Sovereign")),"A stale summary or incorrect ruleset reached the player.");
            end.ActiveDefinitionName=end.DefinitionName;
            end.Conditions=[new(){TypeName="AllEmpireVassalized",IsEnabled=true},new(){TypeName="EmpireEliminated",IsEnabled=true}];
            view.Diplomacy.VassalEmpireIndices=[1,3];
            Assert(Shows().All(s=>s.Contains("direct diplomatic ties=[E1]") && s.Contains("standings=[E2]") &&
                !s.Contains("E3") && !s.Contains("Sovereign")),"Visible contacts and personal links were not scoped.");
            view.UnavailableSections.Add("Domain10.Diplomacy");
            Assert(Shows().All(s=>!s.Contains("direct diplomatic ties") && s.Contains("standings=[E2]")),
                "Missing diplomacy must not invent relationships or erase the public standings.");
            view.Meta.KnownFameStandings.Add(new(){EmpireIndex=2,IsAlive=true});
            Assert(Shows().All(s=>!s.Contains("standings=[")),"Contradictory standings were used as elimination evidence.");
        });

        Run("Viewer parity. Last Human Standing progress uses known standings and personal diplomatic ties only", () =>
        {
            for (int i = 0; i < 4; i++)
            {
                var view = Batch2BaseView(i);
                int vassal = (i + 1) % 4, eliminated = (i + 2) % 4, absent = (i + 3) % 4;
                view.Meta.KnownFameStandings.Add(new() { EmpireIndex = i, IsAlive = true, IsSelf = true });
                view.Meta.KnownFameStandings.Add(new() { EmpireIndex = vassal, IsAlive = true });
                view.Meta.KnownFameStandings.Add(new() { EmpireIndex = eliminated, IsAlive = false });
                view.Diplomacy.VassalEmpireIndices.Add(vassal);
                view.Diplomacy.VassalEmpireIndices.Add(absent);
                var partial = EndGameViewerProgress.FromView(view);
                Assert(partial.SovereignMajorEmpireCount == null && partial.OnlyOneSovereignRemains == null &&
                       partial.EliminatedEmpireIndices.SequenceEqual(new[] { eliminated }) &&
                       partial.VassalizedEmpireIndices.SequenceEqual(new[] { vassal }),
                    "Unknown players must affect neither named progress nor aggregate sovereign count.");
                view.Meta.KnownFameStandings.Add(new() { EmpireIndex = absent, IsAlive = true });
                var complete = EndGameViewerProgress.FromView(view);
                Assert(complete.SovereignMajorEmpireCount==null && complete.OnlyOneSovereignRemains==null &&
                    complete.VassalizedEmpireIndices.SequenceEqual(new[]{vassal,absent}),
                    "Direct links must never become a global sovereign count.");
                view.Diplomacy.VassalEmpireIndices.Clear();
                Assert(EndGameViewerProgress.FromView(view).SovereignMajorEmpireCount == null,
                    "Meeting all empires does not grant their private diplomatic graph.");
            }
        });
    }
}
