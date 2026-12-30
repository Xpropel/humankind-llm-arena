using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Use the real fill helper before the real receipt entry points. Full is
    // the old, unguarded counterfactual. No live session or persisted notebook.
    internal static (string Ordinary, string Full, string Next) ChronicleReceipt277(
        EmpireCompleteHumanView v, string note, string summary, FinalToolObservation[]? rows = null)
    {
        var p = PromptBudgetPolicy.HighCapacity1M70;
        int t = v.Meta.Turn - 1;
        var b = new EmpireStrategicNotebookDto
        {
            EmpireIndex = v.Meta.EmpireIndex, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId,
            LastUpdatedTurn = t, FinalBatch = rows?.ToList()
        };
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b, t, note, false);
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b, t, summary, true);
        string raw = b.TurnChronicle.Single();
        const string gap = " … [full: view_panel(tab=notes)] … ";
        string ordinary = StrategicNotebookPromptRenderer.RenderForPrompt(b, PromptVerbosity.Full, p);
        Assert(raw == $"[T{t}] {note} | Summary: {summary}" && raw.Length is > 640 and <= 2400 &&
            ordinary.EndsWith("- " + raw[..302] + gap + raw[^303..], StringComparison.Ordinal),
            "Unexpected ordinary chronicle.");
        var method = typeof(StrategicNotebookPromptRenderer).GetMethod("FillPreviousChronicle",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException("No opening chronicle allocator.");
        string Fill() => (string)method.Invoke(null, new object[] { b, v, p, true, 0, ordinary, 94000L })!;
        string next = Fill();
        Assert(next == Fill() && b.TurnChronicle.Single() == raw &&
            b.CurrentTurnFragments.SequenceEqual(new[] {note, summary}) &&
            StrategicNotebookPromptRenderer.RenderForPrompt(b, PromptVerbosity.Full, p) == ordinary,
            "The allocator changed the source or depended on earlier rendering.");
        return (ordinary, ordinary[..^640] + raw, next);
    }

    private static void RunPreviousChronicle277Tests(Action<string, Action> Run)
    {
        Run("Two saved notes, one summary, no displaced receipt or other seat",()=>
            Assert(R280TwoNoteTests.Run()==87,"Missing two-note controls."));
        Run("Three exact matching source labels, one body per note",()=>
            Assert(R280TwoNoteTests.Tagged()==23,"Missing labelled controls."));
        Run("R281 plans-only save preserves the local chronicle and signed reply boundary",()=>
            Assert(RunPlanWriteReceipt281Controls()==55,"Incomplete plan receipt checks."));
        var p = PromptBudgetPolicy.FromExplicitEffectiveInputTokens(570_784);
        const string gap = " … [full: view_panel(tab=notes)] … ";
        static EmpireCompleteHumanView Viewer(int seat = 0, int turn = 57) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "G", LoadId = "L", EmpireIndex = seat, EmpireGuid = (ulong)(20 + seat),
                IsAlive = true, Turn = turn, SandboxFrame = 12
            }
        };
        static EmpireStrategicNotebookDto Pair(EmpireCompleteHumanView view, string? note = null, string? summary = null)
        {
            int t = view.Meta.Turn - 1;
            var b = new EmpireStrategicNotebookDto
            {
                EmpireIndex = view.Meta.EmpireIndex, GameId = "G", LoadId = "L", LastUpdatedTurn = t,
                GrandStrategyAndEraPlan = "Hold", PinnedMilestones = ["Keep"]
            };
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b, t, note ?? new string('a', 335), false);
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(b, t, summary ?? new string('b', 434), true);
            return b;
        }
        static string Base(EmpireStrategicNotebookDto b, PromptBudgetPolicy policy, int level = 0) =>
            StrategicNotebookPromptRenderer.RenderForPrompt(b, PromptVerbosity.ForLevel(level), policy);
        static string Fill(EmpireStrategicNotebookDto b, EmpireCompleteHumanView v, PromptBudgetPolicy policy,
            string l4, long other = 94000L, int level = 0, bool opening = true)
        {
            var method = typeof(StrategicNotebookPromptRenderer).GetMethod("FillPreviousChronicle",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                ?? throw new InvalidOperationException("No opening chronicle allocator.");
            return (string)method.Invoke(null, new object[] { b, v, policy, opening, level, l4, other })!;
        }

        Run("ChronicleGuard277. Keep the original excerpt around reserved receipt labels", () =>
        {
            var v = Viewer();
            foreach (string tag in new[] { "[Prior buyout T", "[Final batch ", "[Past own attack T",
                "[Expired panel reads]", "[Own moves T", "[Earlier own action T", "[Earlier own counter T",
                "[Earlier agreement result", "[Earlier battle result", "[Earlier queue result" })
            foreach (string mark in new[] { tag, tag.ToUpperInvariant(), tag.ToLowerInvariant() })
            foreach (bool inSummary in new[] { true, false })
            {
                string middle = new string('n', 330) + mark + new string('n', 400);
                var r = ChronicleReceipt277(v, inSummary ? "note" : middle, inSummary ? middle : "end");
                Assert(!r.Ordinary.Contains(mark, StringComparison.OrdinalIgnoreCase) &&
                    r.Full.Contains(mark, StringComparison.Ordinal) && r.Next == r.Ordinary,
                    "A reserved marker became visible only through filling.");
            }
            var neutral = ChronicleReceipt277(v, new string('n', 330) + "[Earlier queue estimate]" +
                new string('n', 400), "end");
            Assert(neutral.Next == neutral.Full, "Ordinary notes lost the available space.");
            var visible = ChronicleReceipt277(v, "[Prior buyout T49] " + new string('n', 760), "end");
            Assert(visible.Next == visible.Ordinary && visible.Next.Contains("[Prior buyout T49]"),
                "Do not erase or exempt an already visible label.");
        });

        Run("Previous chronicle: two turns across four seats, unchanged prefix, exact UTF-16 accounting", () =>
        {
            foreach (int seat in Enumerable.Range(0, 4))
            foreach (var (turn, a, z, count) in new[] { (57, 335, 434, 787), (58, 359, 448, 825) })
            {
                var v = Viewer(seat, turn);
                var b = Pair(v, new string('a', a), new string('b', z));
                var raw = b.TurnChronicle.Single();
                string before = Base(b, p);
                Assert(raw.Length == count && before.EndsWith("- " + raw[..302] + gap + raw[^303..],
                    StringComparison.Ordinal), "Unexpected source dimensions or ordinary excerpt.");
                string previous = "## [L2.4] filled queues\n## [L3.1] letters\n---\n";
                string full = Fill(b, v, p, before, previous.Length + Environment.NewLine.Length);
                Assert(full == before[..^640] + raw && Fill(b, v, p, full) == full &&
                    Base(b, p) == before && b.TurnChronicle.Single() == raw && b.CurrentTurnFragments.Count == 2,
                    "Must be deterministic, anchored and read-only.");
                var old = PromptBudget.Measure(previous + before + Environment.NewLine);
                var now = PromptBudget.Measure(previous + full + Environment.NewLine);
                Assert(now.TotalChars - old.TotalChars == count - 640 &&
                    now.GetSectionChars("L4") - old.GetSectionChars("L4") == count - 640 &&
                    new[] { "L1", "L2.4", "L3.1" }.All(k => old.GetSectionChars(k) == now.GetSectionChars(k)),
                    "The L4 report is the only layer that grows.");
            }
        });

        Run("Previous chronicle: soft and hard exact fits, one queue character too many and L4 cap", () =>
        {
            var v = Viewer();
            var b = Pair(v);
            foreach (var budget in new[] { p, p with { SoftBudgetChars = p.TargetUserPromptChars + 100 } })
            {
                string l4 = Base(b, budget), full = l4[..^640] + b.TurnChronicle.Single();
                long room = Math.Min(budget.SoftBudgetChars, budget.TargetUserPromptChars) - full.Length;
                Assert(Fill(b, v, budget, l4, room) == full && Fill(b, v, budget, l4, room + 1) == l4 &&
                    Fill(b, v, budget, l4, 0) == l4 && Fill(b, v, budget, l4, long.MaxValue) == l4,
                    "Do not take another layer's room or overflow a size check.");
                Assert(Fill(b, v, budget with { MaxL4TotalChars = full.Length }, l4) == full &&
                    Fill(b, v, budget with { MaxL4TotalChars = full.Length - 1 }, l4) == l4,
                    "L4 must independently fit in full.");
            }
        });

        Run("Previous chronicle: reduced policies, later prompts and demotions retain the old presentation", () =>
        {
            var v = Viewer();
            var b = Pair(v);
            foreach (var small in new[] { PromptBudgetPolicy.Legacy80K,
                PromptBudgetPolicy.FromExplicitEffectiveInputTokens(95_000),
                PromptBudgetPolicy.FromExplicitEffectiveInputTokens(400_000) })
            {
                string l4 = Base(b, small);
                Assert(Fill(b, v, small, l4, 50) == l4, "Changed a small budget.");
            }
            for (int level = 0; level <= PromptBudget.MaxGuardLevel; level++)
            {
                string l4 = Base(b, p, level);
                Assert(Fill(b, v, p, l4, level: level, opening: level > 0) == l4,
                    "Changed a non-opening or a demoted prompt.");
            }
        });

        Run("Previous chronicle: prior entries and a matching excerpt inside other sections survive intact", () =>
        {
            var v = Viewer();
            var b = Pair(v);
            string raw = b.TurnChronicle.Single();
            b.TurnChronicle.Insert(0, "[T55] " + new string('q', 800));
            b.GrandStrategyAndEraPlan = raw[..302] + gap + raw[^303..];
            string l4 = Base(b, p);
            Assert(Fill(b, v, p, l4) == l4[..^640] + raw &&
                l4.Split(gap, StringSplitOptions.None).Length == 4, "Only the last excerpt may expand.");
            foreach (string changed in new[] { l4[..^1], "X" + l4[1..], l4 + "\n", l4[..^640], l4 + l4 })
                Assert(Fill(b, v, p, changed) == changed, "A capped, shifted or spliced layer was accepted.");
        });

        Run("Previous chronicle: wrong owner, load, turn or missing fragments never authorizes expansion", () =>
        {
            foreach (var change in new Action<EmpireCompleteHumanView, EmpireStrategicNotebookDto>[] {
                (v,b) => v.Meta.EmpireIndex++, (v,b) => v.Meta.IsAlive = false, (v,b) => v.Meta.EmpireGuid = 0,
                (v,b) => v.Meta.WorldSeed = 7, (v,b) => v.UnavailableSections.Add("Meta"),
                (v,b) => b.GameId = "G2", (v,b) => b.LoadId = "L2", (v,b) => v.Meta.LoadId = b.LoadId = "",
                (v,b) => v.Meta.Turn--, (v,b) => v.Meta.Turn++, (v,b) => b.LastUpdatedTurn--,
                (v,b) => b.FragmentTurn = null, (v,b) => b.FragmentTurn = 57,
                (v,b) => b.CurrentTurnFragments.Clear(), (v,b) => b.CurrentTurnFragments.Add("extra"),
                (v,b) => b.CurrentTurnFragments.Reverse(), (v,b) => b.CurrentTurnFragments[0] += "!",
                (v,b) => b.CurrentTurnFragments[1] = b.CurrentTurnFragments[0],
                (v,b) => b.ShortenedChronicleTurn = b.LastUpdatedTurn,
                (v,b) => b.TurnChronicle.Insert(0, "[t56] duplicate"),
                (v,b) => b.TurnChronicle[0] = b.TurnChronicle[0].Replace(" | Summary: ", "; "),
                (v,b) => b.TurnChronicle[0] = b.TurnChronicle[0].Replace("[T56]", "[T57]"),
                (v,b) => b.TurnChronicle[0] = b.TurnChronicle[0].Insert(365, "one different hidden word")
            })
            {
                var v = Viewer();
                var b = Pair(v);
                change(v, b);
                string l4 = Base(b, p);
                Assert(Fill(b, v, p, l4) == l4, "Unbound fragments or an invalid snapshot passed.");
            }
        });

        Run("Previous chronicle: all-or-excerpt at 640, 641 and the storage ceiling", () =>
        {
            var v = Viewer();
            foreach (int count in new[] { 639, 640, 641, 2399, 2400, 2401 })
            {
                var b = Pair(v, new string('a', count - 18 - 240), new string('b', 240));
                string l4 = Base(b, p);
                bool complete = count > 640 && count <= EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling;
                Assert(Fill(b, v, p, l4) == (complete ? l4[..^640] + b.TurnChronicle.Single() : l4),
                    "Unexpected truncation at the ordinary or storage boundary.");
            }
        });

        Run("Previous chronicle: protect both surrogate boundaries and reject invalid or structural text", () =>
        {
            var v = Viewer();
            string emoji = "\U0001F30A";
            var b = Pair(v, new string('a', 295) + emoji + new string('a', 38),
                new string('b', 130) + emoji + new string('b', 302));
            var raw = b.TurnChronicle.Single();
            string l4 = Base(b, p);
            Assert(raw.Length == 787 && l4.EndsWith("- " + raw[..301] + gap + raw[^302..], StringComparison.Ordinal) &&
                Fill(b, v, p, l4) == l4[..^638] + raw &&
                Fill(b, v, p, l4, p.SoftBudgetChars - l4.Length - 148) == l4,
                "A pair was split or the effective 638-unit excerpt was mismeasured.");
            foreach (var bad in new[] { "\uD800", "\uDE00", "\u2028", "\u2029", "\u0000", "<!-- LAYER 4",
                "## [L4]", "### [L2.3]", "[Storage notice ", "[section truncated", gap })
            {
                b = Pair(v, new string('a', 320) + bad + "more");
                l4 = Base(b, p);
                Assert(Fill(b, v, p, l4) == l4, "Inserted a broken code unit, control or structural marker.");
            }
        });
    }
}
