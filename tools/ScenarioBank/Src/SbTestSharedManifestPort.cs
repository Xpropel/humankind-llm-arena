using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_shared_manifest.py exercising SharedManifestPort.
/// Verifies UTF-8 BOM stripping, duplicate-key rejection/allowance, manifest filename guard,
/// replace-on-write separation from decode, concurrent shared-read access, and symlink rejection.
/// </summary>
public static class SbTestSharedManifestPort
{
    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        int passed = 0;

        TestUtf8BomDuplicateKeysAndFilenameGuard();
        passed++;
        TestReplaceAndDecodeAreSeparate();
        passed++;
        TestReadHandlePermitsConcurrentSharedDeleteAccess();
        passed++;
        TestExactDecimalsAndMalformedJsonAndSymlinkRejection();
        passed++;

        Console.WriteLine($"SbTestSharedManifestPort self-test: {passed}/4 passed");
        return 0;
    }

    private static void TestUtf8BomDuplicateKeysAndFilenameGuard()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_sm_bom_");
        Directory.CreateDirectory(tmp);
        try
        {
            string manifestPath = Path.Combine(tmp, "match_manifest.json");
            byte[] bomPayload = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)
                .GetPreamble()
                .Concat(ScenarioJson.Utf8NoBom.GetBytes("{\"row\":1,\"row\":2}"))
                .ToArray();
            File.WriteAllBytes(manifestPath, bomPayload);

            // Mirror Python test_utf8_bom_custom_decoder_and_path: BOM is stripped cleanly.
            // SharedManifestPort exposes rejectDuplicateKeys=false (last value wins) and true (throws).
            JsonObject nonStrict = SharedManifestPort.ReadManifest(manifestPath, rejectDuplicateKeys: false);
            ScenarioJson.Check(ScenarioJson.IsExactInt(nonStrict["row"], out long rowVal) && rowVal == 2,
                "BOM-prefixed manifest must decode with rejectDuplicateKeys=false");

            bool dupRejected = false;
            try { SharedManifestPort.ReadManifest(manifestPath, rejectDuplicateKeys: true); }
            catch (InvalidDataException ex) { dupRejected = ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase); }
            ScenarioJson.Check(dupRejected, "BOM-prefixed manifest with duplicate keys must be rejected in strict mode");

            string wrongPath = Path.Combine(tmp, "not-a-manifest");
            File.WriteAllText(wrongPath, "{\"row\":1}", ScenarioJson.Utf8NoBom);
            bool nameRejected = false;
            try { SharedManifestPort.ReadManifest(wrongPath); }
            catch (InvalidDataException ex) { nameRejected = ex.Message.Contains("manifest", StringComparison.OrdinalIgnoreCase); }
            ScenarioJson.Check(nameRejected, "non-manifest filename must be rejected");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void TestReplaceAndDecodeAreSeparate()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_sm_rep_");
        Directory.CreateDirectory(tmp);
        try
        {
            string manifestPath = Path.Combine(tmp, "match_manifest.json");
            File.WriteAllText(manifestPath, "{\"step\":1}", ScenarioJson.Utf8NoBom);

            JsonObject first = SharedManifestPort.ReadManifest(manifestPath, afterReadBeforeDecode: () =>
            {
                string next = Path.Combine(tmp, "match_manifest.tmp");
                File.WriteAllText(next, "{\"step\":2}", ScenarioJson.Utf8NoBom);
                File.Move(next, manifestPath, overwrite: true);
            });
            JsonObject second = SharedManifestPort.ReadManifest(manifestPath);

            ScenarioJson.Check(ScenarioJson.IsExactInt(first["step"], out long s1) && s1 == 1,
                "first decode must return bytes read before atomic replace");
            ScenarioJson.Check(ScenarioJson.IsExactInt(second["step"], out long s2) && s2 == 2,
                "subsequent read must return replaced manifest");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void TestReadHandlePermitsConcurrentSharedDeleteAccess()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_sm_shr_");
        Directory.CreateDirectory(tmp);
        try
        {
            string manifestPath = Path.Combine(tmp, "match_manifest.json");
            File.WriteAllText(manifestPath, "{\"live\":true}", ScenarioJson.Utf8NoBom);

            using (FileStream shared = SharedManifestPort.OpenSharedRead(manifestPath))
            {
                // Cross-platform equivalent of CreateFileW with DELETE (0x10000) and FILE_SHARE_READ|WRITE|DELETE (7):
                // verify a second handle opened with full sharing succeeds and atomic rename does not fail.
                using (FileStream concurrent = new(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    ScenarioJson.Check(concurrent.CanRead, "concurrent shared read handle must succeed");
                }
                string replacement = Path.Combine(tmp, "match_manifest.next");
                string archived = Path.Combine(tmp, "match_manifest.prev");
                File.WriteAllText(replacement, "{\"live\":false}", ScenarioJson.Utf8NoBom);
                // On Windows, MoveFileEx(MOVEFILE_REPLACE_EXISTING) fails with ERROR_ACCESS_DENIED
                // when the destination has an open handle, whereas renaming the open handle's file
                // succeeds under FileShare.Delete and preserves the original snapshot on `shared`.
                File.Move(manifestPath, archived, overwrite: true);
                File.Move(replacement, manifestPath, overwrite: false);

                using var ms = new MemoryStream();
                shared.CopyTo(ms);
                JsonObject parsed = ScenarioJson.ReadStrictObjectFromBytes(ms.ToArray());
                ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(parsed, "live"),
                    "open shared handle must still read original snapshot after concurrent replace");
            }

            ScenarioJson.Check(File.Exists(manifestPath), "manifest must persist on disk");
            JsonObject latest = SharedManifestPort.ReadManifest(manifestPath);
            ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(latest, "live"),
                "re-reading after replace must see updated content");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void TestExactDecimalsAndMalformedJsonAndSymlinkRejection()
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_test_sm_neg_");
        Directory.CreateDirectory(tmp);
        try
        {
            string manifestPath = Path.Combine(tmp, "match_manifest.json");
            File.WriteAllText(manifestPath, "{\"rate\":0.10000000000000001}", ScenarioJson.Utf8NoBom);
            JsonObject exact = SharedManifestPort.ReadManifest(manifestPath, rejectDuplicateKeys: true, exactDecimals: true);
            ScenarioJson.Check(exact["rate"] is JsonValue rv && rv.TryGetValue<decimal>(out decimal dm) && dm == 0.10000000000000001m,
                "exactDecimals mode must preserve decimal precision");

            File.WriteAllText(manifestPath, "[1,2,3]", ScenarioJson.Utf8NoBom);
            bool arrayRejected = false;
            try { SharedManifestPort.ReadManifest(manifestPath); }
            catch (InvalidDataException) { arrayRejected = true; }
            ScenarioJson.Check(arrayRejected, "JSON array manifest must be rejected");

            File.WriteAllText(manifestPath, "{\"a\":1,}", ScenarioJson.Utf8NoBom);
            bool trailingCommaRejected = false;
            try { SharedManifestPort.ReadManifest(manifestPath); }
            catch (InvalidDataException ex) when (ex.InnerException is JsonException) { trailingCommaRejected = true; }
            ScenarioJson.Check(trailingCommaRejected, "trailing comma must be rejected");

            string target = Path.Combine(tmp, "real_manifest.json");
            string link = Path.Combine(tmp, "symdir", "match_manifest.json");
            Directory.CreateDirectory(Path.Combine(tmp, "symdir"));
            File.WriteAllText(target, "{\"live\":true}", ScenarioJson.Utf8NoBom);
            bool linked = false;
            try
            {
                File.CreateSymbolicLink(link, target);
                linked = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                linked = false;
            }
            if (linked)
            {
                bool symRejected = false;
                try { SharedManifestPort.ReadManifest(link); }
                catch (InvalidDataException) { symRejected = true; }
                ScenarioJson.Check(symRejected, "symlinked match_manifest.json must be rejected");
            }
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
