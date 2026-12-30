using System.Text.Json.Nodes;
using System.Text.Json;
using HumankindArena.Audit;

namespace HumankindArena.ScenarioBank;

public static partial class ClassifyPort
{
    private static void CheckOpeningIdentity(JsonObject control, JsonObject proof, JsonObject manifest,
        JsonObject? reference, List<string> issues)
    {
        string? id = ScenarioJson.GetStrOrNull(reference, "Id");
        if (!Guid.TryParseExact(id, "N", out var prep) || prep == Guid.Empty ||
            id != ScenarioJson.GetStrOrNull(proof, "PreparationId") ||
            id != ScenarioJson.GetStrOrNull(control, "PreparationId"))
            issues.Add("T1_PROOF_PREPARATION_MISMATCH");

        bool Bound(string field, string key)
        {
            string? value = ScenarioJson.GetStrOrNull(control, field);
            return !string.IsNullOrWhiteSpace(value) && value == ScenarioJson.GetStrOrNull(reference, field) &&
                   value == ScenarioJson.GetStrOrNull(manifest, key);
        }
        var build = ContinuationRules.ReadBuild(JsonSerializer.SerializeToElement(manifest["Build"]));
        if (build == null || build != ContinuationRules.ReadBuild(JsonSerializer.SerializeToElement(reference?["Build"])) ||
            !ScenarioJson.SameJson(control["Modules"],ScenarioJson.GetObj(manifest,"Build")?["Game"]))
            issues.Add("T1_PROOF_BUILD_MISMATCH");
        string? run = ScenarioJson.GetStrOrNull(manifest, "RunId");
        if (string.IsNullOrWhiteSpace(run) || run != ScenarioJson.GetStrOrNull(control, "RunId") ||
            !Bound("GameId","GameId") || !Bound("LoadId","LastLoadId") || !ScenarioJson.GetBoolOrFalse(reference,"Verified"))
            issues.Add("T1_PROOF_IDENTITY_MISMATCH");
        if (!IsOne(manifest["FirstRecordedTurn"]) || !IsOne(reference?["Turn"]) ||
            !ScenarioJson.IsExactInt(reference?["SandboxFrame"], out long firstFrame) ||
            !ScenarioJson.IsExactInt(control["SandboxFrame"], out long frame) || frame != firstFrame)
            issues.Add("T1_PROOF_FIRST_TURN_MISMATCH");
    }


    private static void CheckOpeningRoster(JsonObject control, JsonObject manifest, JsonObject? reference,
        HashSet<int> expected, int count, List<string> issues)
    {
        if (!ScenarioJson.IsExactInt(manifest["NumberOfMajorEmpires"], out long total) || total is < 2 or > 10 ||
            !ScenarioJson.IsExactInt(control["NumberOfMajorEmpires"], out long majors) || total != majors ||
            count == 0 || count != expected.Count || expected.Any(i => i < 0 || i >= total))
            issues.Add("T1_PROOF_INVALID_EXPECTED_SEATS");

        bool SameSeats(JsonNode? node, bool archives = false)
        {
            if (node is not JsonArray array || array.Count != expected.Count) return false;
            var found = new HashSet<int>();
            foreach (JsonNode? item in array)
            {
                JsonNode? seat = item;
                if (archives)
                {
                    if (item is not JsonObject row || !ScenarioJson.IsHex64(ScenarioJson.GetStrOrNull(row,"Sha256")))
                        return false;
                    seat = row["Seat"];
                }
                if (!ScenarioJson.IsExactInt(seat, out long id) || id < 0 || id >= total ||
                    !found.Add((int)id) || !expected.Contains((int)id)) return false;
            }
            return true;
        }

        var config = ScenarioJson.GetObj(control,"Config");
        var modelConfig = ScenarioJson.GetObj(manifest,"RedactedConfig");
        if (!SameSeats(reference?["Players"]) || !SameSeats(config?["LlmControlledEmpireIndices"]) ||
            !SameSeats(modelConfig?["PlayerSeats"]) || !SameSeats(control["ArchiveSeatSha256"], archives: true))
            issues.Add("T1_PROOF_ROSTER_MISMATCH");
        if (!ScenarioJson.GetBoolOrFalse(control,"BarrierEnabled") || !ScenarioJson.GetBoolOrFalse(control,"RequireModelDecisions") ||
            !ScenarioJson.GetBoolOrFalse(config,"Enabled") || !ScenarioJson.GetBoolOrFalse(config,"HoldTurnUntilLlmReady") ||
            !ScenarioJson.GetBoolOrFalse(config,"SuppressNativeAiBrainOnLlmEmpires"))
            issues.Add("T1_PROOF_BARRIER_NOT_HELD");

        var empires = new HashSet<int>();
        if (control["Control"] is not JsonArray controls || controls.Count != total ||
            controls.Any(item => item is not JsonObject row ||
                !ScenarioJson.IsExactInt(row["EmpireIndex"], out long id) || id < 0 || id >= total || id > int.MaxValue ||
                !empires.Add((int)id) || !ScenarioJson.IsBool(row["IsLlmControlled"], out bool controlled) ||
                controlled != expected.Contains((int)id) || controlled && !ScenarioJson.GetBoolOrFalse(row,"IsAlive")))
            issues.Add("T1_PROOF_CONTROL_MISMATCH");
    }
}
