using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class ArchivePort
{
    private sealed record PreparedOperatorReport(
        string SourceFileName,
        byte[] Bytes,
        string Sha256Upper,
        string DestFilePath,
        string DestShaPath,
        bool DestFileExists,
        bool DestShaExists);

    private static string ResolvePreparationIdentity(JsonObject refDoc, JsonObject? manDoc)
    {
        string? refPrep = ScenarioJson.GetStrOrNull(refDoc, "PreparationId");
        string? refId = ScenarioJson.GetStrOrNull(refDoc, "Id");
        if (!string.IsNullOrWhiteSpace(refPrep) && !string.IsNullOrWhiteSpace(refId) &&
            !string.Equals(refPrep, refId, StringComparison.Ordinal))
            throw new InvalidDataException("IdentityMismatch");

        string? manPrep = manDoc != null ? ScenarioJson.GetStrOrNull(manDoc, "PreparationId") : null;
        string? manId = manDoc != null ? ScenarioJson.GetStrOrNull(manDoc, "Id") : null;
        if (!string.IsNullOrWhiteSpace(manPrep) && !string.IsNullOrWhiteSpace(manId) &&
            !string.Equals(manPrep, manId, StringComparison.Ordinal))
            throw new InvalidDataException("IdentityMismatch");

        string? refEffective = !string.IsNullOrWhiteSpace(refPrep) ? refPrep : refId;
        string? manEffective = !string.IsNullOrWhiteSpace(manPrep) ? manPrep : manId;
        if (!string.IsNullOrWhiteSpace(refEffective) && !string.IsNullOrWhiteSpace(manEffective) &&
            !string.Equals(refEffective, manEffective, StringComparison.Ordinal))
            throw new InvalidDataException("IdentityMismatch");

        return !string.IsNullOrWhiteSpace(refEffective) ? refEffective : (manEffective ?? string.Empty);
    }

    private static long? TryReadFirstOpeningFrame(string sourceRun)
    {
        string tmPath = Path.Combine(sourceRun, "turn_metrics.jsonl");
        if (!File.Exists(tmPath)) return null;
        List<JsonObject> rows = ReadStrictJsonlStrict(tmPath);
        foreach (JsonObject row in rows)
        {
            if (row.TryGetPropertyValue("Played", out JsonNode? pn) && pn is JsonValue pjv && pjv.TryGetValue(out bool played) && !played)
                continue;
            if (ScenarioJson.IsExactInt(row["OpeningFrame"], out long openFrame) && openFrame >= 0)
                return openFrame;
            break;
        }
        return null;
    }

    private static PreparedOperatorReport? PrepareOperatorReport(
        string sourceRun,
        string destParent,
        string? explicitPath,
        string prepId,
        JsonObject refDoc,
        JsonObject manDoc)
    {
        string? candidate = null;
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string trimmed = explicitPath.Trim();
            if (!File.Exists(trimmed))
                throw new InvalidDataException("MissingOperatorReport");
            candidate = trimmed;
        }
        else if (!string.IsNullOrWhiteSpace(prepId) && prepId.Length == 32 && prepId.All(Uri.IsHexDigit))
        {
            string srcParent = Path.GetDirectoryName(sourceRun) ?? sourceRun;
            string opDir = Path.Combine(srcParent, "operator_reports");
            if (Directory.Exists(opDir))
            {
                ResolveDirectoryNoSymlink(opDir, createIfMissing: false);
                string[] matches = Directory.EnumerateFiles(opDir, "*" + prepId + ".operator.json")
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToArray();
                if (matches.Length > 1)
                    throw new InvalidDataException("AmbiguousOperatorReport");
                if (matches.Length == 1)
                    candidate = matches[0];
            }
        }

        if (candidate == null) return null;

        var fi = new FileInfo(candidate);
        if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint) || fi.LinkTarget != null)
            throw new InvalidDataException("ReparsePoint");
        if (fi.DirectoryName != null)
            ResolveDirectoryNoSymlink(fi.DirectoryName, createIfMissing: false);

        byte[] bytes = File.ReadAllBytes(candidate);
        JsonObject opDoc = ParseStrictObjectBytes(bytes, "InvalidJsonContent");
        long? firstOpeningFrame = TryReadFirstOpeningFrame(sourceRun);
        ValidateOperatorReportIdentity(opDoc, prepId, refDoc, manDoc, firstOpeningFrame);

        string sha = Convert.ToHexString(SHA256.HashData(bytes));
        string fileName = Path.GetFileName(candidate);
        string dstOpDir = Path.Combine(destParent, "operator_reports");
        string dstFile = Path.Combine(dstOpDir, fileName);
        string shaFile = dstFile + ".sha256";
        bool dstFileExists = false;
        bool dstShaExists = false;

        if (Directory.Exists(dstOpDir))
        {
            ResolveDirectoryNoSymlink(dstOpDir, createIfMissing: false);
            if (File.Exists(dstFile))
            {
                var dfi = new FileInfo(dstFile);
                if (dfi.Attributes.HasFlag(FileAttributes.ReparsePoint) || dfi.LinkTarget != null)
                    throw new InvalidDataException("ReparsePoint");
                string existingSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dstFile)));
                if (!string.Equals(existingSha, sha, StringComparison.Ordinal))
                    throw new InvalidDataException("ContentMismatch");
                dstFileExists = true;
            }
            if (File.Exists(shaFile))
            {
                var sfi = new FileInfo(shaFile);
                if (sfi.Attributes.HasFlag(FileAttributes.ReparsePoint) || sfi.LinkTarget != null)
                    throw new InvalidDataException("ReparsePoint");
                byte[] sideRaw = File.ReadAllBytes(shaFile);
                if (sideRaw.Length >= 3 && sideRaw[0] == 0xEF && sideRaw[1] == 0xBB && sideRaw[2] == 0xBF)
                    throw new InvalidDataException("ContentMismatch");
                string sideText;
                try { sideText = ScenarioJson.Utf8NoBom.GetString(sideRaw); }
                catch (System.Text.DecoderFallbackException) { throw new InvalidDataException("ContentMismatch"); }
                string[] parts = sideText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 1 || !ScenarioJson.IsHex64(parts[0], upperOnly: false) ||
                    !string.Equals(parts[0], sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("ContentMismatch");
                dstShaExists = true;
            }
        }

        return new PreparedOperatorReport(fileName, bytes, sha, dstFile, shaFile, dstFileExists, dstShaExists);
    }

    private static void ValidateOperatorReportIdentity(
        JsonObject opDoc,
        string prepId,
        JsonObject refDoc,
        JsonObject manDoc,
        long? firstOpeningFrame = null)
    {
        if (string.IsNullOrWhiteSpace(prepId) || prepId.Length != 32 || !prepId.All(Uri.IsHexDigit))
            throw new InvalidDataException("IdentityMismatch");

        if (!opDoc.TryGetPropertyValue("ConditionsMet", out JsonNode? cmNode) ||
            cmNode is not JsonValue cmVal || !cmVal.TryGetValue(out bool cmBool) || !cmBool)
            throw new InvalidDataException("IdentityMismatch");

        if (opDoc.TryGetPropertyValue("Failures", out JsonNode? fNode) && fNode != null)
        {
            if (fNode is not JsonArray fArr || fArr.Count != 0)
                throw new InvalidDataException("IdentityMismatch");
        }

        string? opPrep = ScenarioJson.GetStrOrNull(opDoc, "PreparationId");
        if (string.IsNullOrWhiteSpace(opPrep) || !string.Equals(opPrep, prepId, StringComparison.Ordinal))
            throw new InvalidDataException("IdentityMismatch");

        string? refGid = ScenarioJson.GetStrOrNull(refDoc, "GameId");
        string? manGid = ScenarioJson.GetStrOrNull(manDoc, "GameId");
        string? expGid = !string.IsNullOrWhiteSpace(refGid) ? refGid : manGid;
        if (!string.IsNullOrWhiteSpace(expGid))
        {
            string? opGid = ScenarioJson.GetStrOrNull(opDoc, "GameId");
            if (string.IsNullOrWhiteSpace(opGid) || !string.Equals(opGid, expGid, StringComparison.Ordinal))
                throw new InvalidDataException("IdentityMismatch");
        }

        string? refLid = ScenarioJson.GetStrOrNull(refDoc, "LoadId");
        string? manLid = ScenarioJson.GetStrOrNull(manDoc, "LastLoadId");
        string? expLid = !string.IsNullOrWhiteSpace(refLid) ? refLid : manLid;
        if (!string.IsNullOrWhiteSpace(expLid))
        {
            string? opLid = ScenarioJson.GetStrOrNull(opDoc, "LoadId");
            if (string.IsNullOrWhiteSpace(opLid) || !string.Equals(opLid, expLid, StringComparison.Ordinal))
                throw new InvalidDataException("IdentityMismatch");
        }

        string? refFp = ScenarioJson.GetStrOrNull(refDoc, "Fingerprint");
        if (!string.IsNullOrWhiteSpace(refFp))
        {
            string? opFp = ScenarioJson.GetStrOrNull(opDoc, "Fingerprint");
            if (string.IsNullOrWhiteSpace(opFp) ||
                !ScenarioJson.IsHex64(opFp, upperOnly: false) ||
                !string.Equals(opFp, refFp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("IdentityMismatch");
        }

        bool hasRefTurn = ScenarioJson.IsExactInt(refDoc["Turn"], out long refTurn);
        if (hasRefTurn && (!ScenarioJson.IsExactInt(opDoc["Turn"], out long opTurn) || opTurn != refTurn))
            throw new InvalidDataException("IdentityMismatch");

        var refSet = new HashSet<long>();
        if (refDoc["Players"] is JsonArray refPlayers)
        {
            foreach (JsonNode? n in refPlayers)
                if (ScenarioJson.IsExactInt(n, out long s)) refSet.Add(s);
        }

        // F18: strict full-schema checks whenever report carries Schema>=1/Plan/FingerprintVersion or reference carries FingerprintVersion.
        bool requireFullV2 = opDoc.ContainsKey("Plan") ||
                             opDoc.ContainsKey("FingerprintVersion") ||
                             refDoc.ContainsKey("FingerprintVersion") ||
                             (ScenarioJson.IsExactInt(opDoc["Schema"], out long opSchema) && opSchema >= 1);
        if (requireFullV2)
        {
            if (opDoc["Plan"] is not JsonObject planObj || planObj["Players"] is not JsonObject planPlayers ||
                planPlayers["Seats"] is not JsonArray opSeats || opSeats.Count == 0)
                throw new InvalidDataException("IdentityMismatch");

            var opSeatSet = new HashSet<long>();
            foreach (JsonNode? n in opSeats)
            {
                if (!ScenarioJson.IsExactInt(n, out long s) || !opSeatSet.Add(s))
                    throw new InvalidDataException("IdentityMismatch");
            }
            if (refSet.Count > 0 && !refSet.SetEquals(opSeatSet))
                throw new InvalidDataException("IdentityMismatch");

            if (hasRefTurn && (!ScenarioJson.IsExactInt(planObj["TargetTurn"], out long planTarget) || planTarget != refTurn))
                throw new InvalidDataException("IdentityMismatch");

            if (refDoc.TryGetPropertyValue("RequireManualBattles", out JsonNode? rmb) && rmb is JsonValue rmbVal && rmbVal.TryGetValue(out bool refMan))
            {
                if (!planPlayers.TryGetPropertyValue("ManualBattles", out JsonNode? pmb) ||
                    pmb is not JsonValue pmbVal || !pmbVal.TryGetValue(out bool planMan) || planMan != refMan)
                    throw new InvalidDataException("IdentityMismatch");
            }
            if (hasRefTurn && ScenarioJson.IsExactInt(refDoc["StopTurn"], out long stopTurn) && planPlayers.ContainsKey("Turns"))
            {
                if (!ScenarioJson.IsExactInt(planPlayers["Turns"], out long planTurns) || planTurns != (stopTurn - refTurn))
                    throw new InvalidDataException("IdentityMismatch");
            }
            if (ScenarioJson.IsExactInt(refDoc["FingerprintVersion"], out long refFpv))
            {
                if (!ScenarioJson.IsExactInt(opDoc["FingerprintVersion"], out long opFpv) || opFpv != refFpv)
                    throw new InvalidDataException("IdentityMismatch");
            }
            if (ScenarioJson.IsExactInt(refDoc["SandboxFrame"], out long refFrame))
            {
                if (!ScenarioJson.IsExactInt(opDoc["EndFrame"], out long endFrame) || endFrame != refFrame)
                    throw new InvalidDataException("IdentityMismatch");
            }
            else if (firstOpeningFrame.HasValue && opDoc.ContainsKey("EndFrame"))
            {
                if (!ScenarioJson.IsExactInt(opDoc["EndFrame"], out long endFrame) || endFrame != firstOpeningFrame.Value)
                    throw new InvalidDataException("IdentityMismatch");
            }

            if (opDoc["Seats"] is not JsonArray snapSeats || snapSeats.Count == 0)
                throw new InvalidDataException("IdentityMismatch");
            var seenSnap = new Dictionary<long, JsonObject>();
            foreach (JsonNode? sn in snapSeats)
            {
                if (sn is not JsonObject so || !ScenarioJson.IsExactInt(so["Seat"], out long seat) || !seenSnap.TryAdd(seat, so))
                    throw new InvalidDataException("IdentityMismatch");
                if (hasRefTurn && (!ScenarioJson.IsExactInt(so["Turn"], out long st) || st != refTurn))
                    throw new InvalidDataException("IdentityMismatch");
            }
            foreach (long reqSeat in refSet)
            {
                if (!seenSnap.TryGetValue(reqSeat, out JsonObject? so) ||
                    !so.TryGetPropertyValue("IsAlive", out JsonNode? al) ||
                    al is not JsonValue ajv || !ajv.TryGetValue(out bool alive) || !alive)
                    throw new InvalidDataException("IdentityMismatch");
            }
        }
    }

    private static (string Path, string Sha256) CommitPreparedOperatorReport(string destParent, PreparedOperatorReport? report)
    {
        if (report == null) return (string.Empty, string.Empty);
        string dstOpDir = ResolveDirectoryNoSymlink(Path.Combine(destParent, "operator_reports"), createIfMissing: true);
        string dstFile = Path.Combine(dstOpDir, report.SourceFileName);
        string shaFile = dstFile + ".sha256";
        if (!report.DestFileExists)
            WriteFileAtomic(dstFile, report.Bytes);
        if (!report.DestShaExists)
            WriteFileAtomic(shaFile, ScenarioJson.Utf8NoBom.GetBytes(report.Sha256Upper + "  " + report.SourceFileName + "\n"));
        return (dstFile, report.Sha256Upper);
    }

    private static void WriteFileAtomic(string targetPath, byte[] bytes)
    {
        string dir = Path.GetDirectoryName(targetPath) ?? ".";
        string tmp = Path.Combine(dir, "." + Path.GetFileName(targetPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, targetPath, overwrite: false);
        }
        catch
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); }
                catch (IOException ex) { Console.Error.WriteLine($"[ArchivePort] temp cleanup failed for '{tmp}': {ex.Message}"); }
            }
            throw;
        }
    }
}
