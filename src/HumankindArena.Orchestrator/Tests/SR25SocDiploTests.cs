using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-25b ControlAuditPort &amp; OfferAuditPort gap closure suite (CA-GAP-01/02, OA-GAP-01/03/05):
    /// - SR25-SocDiplo-1: ControlAuditPort flags truthy non-array RoundCapAutoFinalizedEmpires (CA-GAP-01) and rejects empty/null GameId/LoadId/RunId via NonEmptyStrIs (CA-GAP-02).
    /// - SR25-SocDiplo-2: OfferAuditPort rejects int-vs-float metadata drift (OA-GAP-01), checks ancestor-directory symlinks (OA-GAP-03), and strips UTF-8 BOM only on line 0 of JSONL (OA-GAP-05).
    /// - SR25-SocDiplo-3: Line-cap (&lt;=500L ports, &lt;=1000L test), pure-LF, zero-BOM, balanced delimiters, secret-free, and strict purity across SR-25b owned files.
    /// </summary>
    public static class SR25SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR25-SocDiplo-1: ControlAuditPort closes CA-GAP-01 (truthy non-array AutomaticEnd) and CA-GAP-02 (NonEmptyStrIs)", () =>
            {
                string repo = FindRepoRoot();
                string ctrl = ReadRel(repo, "tools/ScenarioBank/Src/ControlAuditPort.cs");

                Assert(ctrl.Contains("private static bool IsTruthyJson(JsonElement e)", StringComparison.Ordinal) &&
                       ctrl.Contains("rce) && IsTruthyJson(rce)", StringComparison.Ordinal) &&
                       ctrl.Contains("JsonValueKind.True => true", StringComparison.Ordinal) &&
                       ctrl.Contains("JsonValueKind.Object => e.EnumerateObject().Any()", StringComparison.Ordinal),
                    "ControlAuditPort must flag truthy non-array RoundCapAutoFinalizedEmpires as AutomaticEnd (CA-GAP-01).");
                Assert(ctrl.Contains("private static bool NonEmptyStrIs(JsonElement e, string key, string? expected)", StringComparison.Ordinal) &&
                       ctrl.Contains("!string.IsNullOrEmpty(expected)", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(proof, \"GameId\"", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(proof, \"LoadId\"", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(proof, \"RunId\"", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(rec, \"GameId\"", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(w, \"GameId\"", StringComparison.Ordinal) &&
                       ctrl.Contains("NonEmptyStrIs(meta, \"GameId\"", StringComparison.Ordinal),
                    "ControlAuditPort must reject empty/null GameId/LoadId/RunId via NonEmptyStrIs (CA-GAP-02).");
            });

            run("SR25-SocDiplo-2: OfferAuditPort closes OA-GAP-01 (int-vs-float), OA-GAP-03 (ancestor symlink), and OA-GAP-05 (line-2+ BOM)", () =>
            {
                string repo = FindRepoRoot();
                string offer = ReadRel(repo, "tools/ScenarioBank/Src/OfferAuditPort.cs");
                string ctrl = ReadRel(repo, "tools/ScenarioBank/Src/ControlAuditPort.cs");

                Assert(offer.Contains("JsonEqualStrictNumbers(metaDoc.RootElement, c), \"metadata_changed\"", StringComparison.Ordinal) &&
                       offer.Contains("if (fa != fb) return false;", StringComparison.Ordinal) &&
                       offer.Contains("BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db)", StringComparison.Ordinal),
                    "OfferAuditPort must distinguish int vs float numbers in metadata_changed (OA-GAP-01).");
                Assert(offer.Contains("private static bool HasSymlinkInChain(string fullPath)", StringComparison.Ordinal) &&
                       offer.Contains("!HasSymlinkInChain(full)", StringComparison.Ordinal) &&
                       offer.Contains("Path.GetDirectoryName(cur)", StringComparison.Ordinal),
                    "OfferAuditPort.Raw must check ancestor directories for symlinks (OA-GAP-03).");
                Assert(ctrl.Contains("internal static JsonDocument ParseStrictExact(ReadOnlySpan<byte> raw, bool allowLeadingBom)", StringComparison.Ordinal) &&
                       offer.Contains("allowLeadingBom: start == 0", StringComparison.Ordinal),
                    "OfferAuditPort.Records must strip UTF-8 BOM only on line 0 (OA-GAP-05).");
            });

            run("SR25-SocDiplo-3: Owned SR-25b files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("tools/ScenarioBank/Src/ControlAuditPort.cs", 500),
                    ("tools/ScenarioBank/Src/OfferAuditPort.cs", 500),
                    ("src/HumankindArena.Orchestrator/Tests/SR25SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "unsafe-getvalue", Rx: new Regex(@"(?<!Try)GetValue<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>\(")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    string negAssign = "= " + "-1";
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static string ReadRel(string repo, string rel) =>
            File.ReadAllText(Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar)), Utf8NoBom);

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
