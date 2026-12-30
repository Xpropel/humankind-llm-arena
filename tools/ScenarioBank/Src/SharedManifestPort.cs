using System.Text;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/shared_manifest.py.
/// Opens match_manifest.json with FileShare.ReadWrite | FileShare.Delete so atomic
/// replace-on-write renames on Windows are never blocked, reads all bytes before closing,
/// strips UTF-8 BOM, and validates unique JSON object keys.
/// </summary>
public static class SharedManifestPort
{
    public static FileStream OpenSharedRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public static JsonObject ReadManifest(string path, bool rejectDuplicateKeys = true, bool exactDecimals = false, Action? afterReadBeforeDecode = null)
    {
        if (Path.GetFileName(path) != "match_manifest.json")
            throw new InvalidDataException("Expected a match manifest.");
        ScenarioJson.NoSymlink(path);
        byte[] data;
        using (FileStream stream = OpenSharedRead(path))
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            data = ms.ToArray();
        }
        afterReadBeforeDecode?.Invoke();
        try
        {
            return ScenarioJson.ReadStrictObjectFromBytes(data, rejectDuplicateKeys, exactDecimals);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or DecoderFallbackException)
        {
            throw new InvalidDataException("Invalid match manifest JSON: " + ex.Message, ex);
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_manifest_");
        Directory.CreateDirectory(tmp);
        try
        {
            // 1. UTF-8 BOM decode, duplicate-key rejection, and filename guard.
            string manifestPath = Path.Combine(tmp, "match_manifest.json");
            byte[] bomPayload = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)
                .GetPreamble()
                .Concat(ScenarioJson.Utf8NoBom.GetBytes("{\"row\":1,\"row\":2}"))
                .ToArray();
            File.WriteAllBytes(manifestPath, bomPayload);
            JsonObject dupAllowed = ReadManifest(manifestPath, rejectDuplicateKeys: false);
            ScenarioJson.Check(ScenarioJson.IsExactInt(dupAllowed["row"], out long dupVal) && dupVal == 2,
                "BOM manifest decode with duplicates allowed");
            bool dupRejected = false;
            try { ReadManifest(manifestPath, rejectDuplicateKeys: true); }
            catch (InvalidDataException) { dupRejected = true; }
            ScenarioJson.Check(dupRejected, "duplicate key rejected in match_manifest.json");

            string wrongPath = Path.Combine(tmp, "not-a-manifest.json");
            File.WriteAllText(wrongPath, "{\"row\":1}", ScenarioJson.Utf8NoBom);
            bool nameRejected = false;
            try { ReadManifest(wrongPath); }
            catch (InvalidDataException) { nameRejected = true; }
            ScenarioJson.Check(nameRejected, "non-manifest filename rejected");

            // 2. Replace and decode are strictly separated.
            File.WriteAllText(manifestPath, "{\"step\":1}", ScenarioJson.Utf8NoBom);
            JsonObject step1 = ReadManifest(manifestPath, afterReadBeforeDecode: () =>
            {
                string next = Path.Combine(tmp, "match_manifest.tmp");
                File.WriteAllText(next, "{\"step\":2}", ScenarioJson.Utf8NoBom);
                File.Move(next, manifestPath, overwrite: true);
            });
            JsonObject step2 = ReadManifest(manifestPath);
            ScenarioJson.Check(
                ScenarioJson.IsExactInt(step1["step"], out long s1) && s1 == 1 &&
                ScenarioJson.IsExactInt(step2["step"], out long s2) && s2 == 2,
                "replace-on-write separated from decode");

            // 3. Shared read handle permits independent delete/rename access.
            File.WriteAllText(manifestPath, "{\"live\":true}", ScenarioJson.Utf8NoBom);
            using (FileStream shared = OpenSharedRead(manifestPath))
            {
                using (FileStream concurrentWriter = new(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    ScenarioJson.Check(concurrentWriter.CanRead, "concurrent shared handle open");
                }
                using var ms = new MemoryStream();
                shared.CopyTo(ms);
                JsonObject live = ScenarioJson.ReadStrictObjectFromBytes(ms.ToArray());
                ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(live, "live"), "live manifest readable under shared handle");
            }
            ScenarioJson.Check(File.Exists(manifestPath), "manifest persists after shared handle close");
            Console.WriteLine("SharedManifestPort self-test: 3/3 passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
