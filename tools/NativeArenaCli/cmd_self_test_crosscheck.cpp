#include "cmd_self_test_crosscheck.hpp"

#include "audit_terminal_crosscheck.hpp"
#include "audit_readiness.hpp"
#include "audit_release.hpp"
#include "audit_request_proof.hpp"
#include "audit_terminal.hpp"
#include "cmd_self_test_signal_clock.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "json_mini.hpp"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <set>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#else
#include <unistd.h>
#endif

namespace native_arena {
namespace {

namespace fs = std::filesystem;

struct TempDirTc {
    fs::path path;
    explicit TempDirTc() {
        const auto now = std::chrono::steady_clock::now().time_since_epoch().count();
#ifdef _WIN32
        const unsigned long pid = static_cast<unsigned long>(GetCurrentProcessId());
#else
        const unsigned long pid = static_cast<unsigned long>(getpid());
#endif
        path = fs::temp_directory_path() / ("native_arena_tc_st_" + std::to_string(pid) + "_" + std::to_string(now));
        std::error_code ec;
        fs::create_directories(path, ec);
    }
    ~TempDirTc() {
        std::error_code ec;
        fs::remove_all(path, ec);
    }
};

void write_tc(const fs::path& p, const std::string& body) {
    std::error_code ec;
    fs::create_directories(p.parent_path(), ec);
    std::ofstream out(p, std::ios::binary | std::ios::trunc);
    out.write(body.data(), static_cast<std::streamsize>(body.size()));
}

bool check_tc(bool cond, const std::string& label, int& passed, int& failed) {
    if (cond) { ++passed; std::cout << "[PASS] " << label << "\n"; return true; }
    ++failed; std::cout << "[FAIL] " << label << "\n"; return false;
}

bool run_one_mode(const std::string& mode, std::vector<AuditExtraFailure>& out) {
    TempDirTc td;
    const std::string prep = "cccccccccccccccccccccccccccccccc";
    const std::string other = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    const std::string obs_t = (mode == "latest_time_wrong_turn") ? "1" : "76";
    const std::string obs_f = (mode == "last_observed_frame") ? "10" : "13617";
    const std::string lat_f0 = (mode == "last_observed_fame") ? "6400" : "6100";
    const std::string lat_a0 = (mode == "latest_alive") ? "false" : "true";
    const std::string lat_s1 = (mode == "latest_repeated_seat") ? "0" : "1";
    const std::string fin_a0 = (mode == "final_alive") ? "false" : "true";
    const std::string fol_f0 = (mode == "last_following_fame") ? "6400" : "6100";
    const std::string fol_a0 = (mode == "last_following_alive") ? "false" : "true";

    std::string latest_arr = "[{\"EmpireIndex\":0,\"FameExact\":" + lat_f0 + ",\"FameRank\":0,\"IsAlive\":" + lat_a0 + "}";
    if (mode != "latest_missing_seat") {
        latest_arr += ",{\"EmpireIndex\":" + lat_s1 + ",\"FameExact\":4600,\"FameRank\":3,\"IsAlive\":true}";
    }
    latest_arr += ",{\"EmpireIndex\":2,\"FameExact\":4900,\"FameRank\":2,\"IsAlive\":true},{\"EmpireIndex\":3,\"FameExact\":5900,\"FameRank\":1,\"IsAlive\":true}]";

    const std::string m_json = "{\"GameId\":\"g\",\"LastLoadId\":\"l\",\"ConfirmedGameEnd\":true,\"StandingsObservedTurn\":" + obs_t +
        ",\"StandingsObservedFrame\":" + obs_f + ",\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"RequireManualBattles\":true},"
        "\"LatestStandings\":" + latest_arr + ",\"FinalStandings\":["
        "{\"EmpireIndex\":0,\"FameExact\":6100,\"FameRank\":1,\"IsAlive\":" + fin_a0 + "},"
        "{\"EmpireIndex\":1,\"FameExact\":4600,\"FameRank\":4,\"IsAlive\":true},"
        "{\"EmpireIndex\":2,\"FameExact\":4900,\"FameRank\":3,\"IsAlive\":true},"
        "{\"EmpireIndex\":3,\"FameExact\":5900,\"FameRank\":2,\"IsAlive\":true}]}";
    const std::string b_json = "{\"Turn\":76,\"SandboxFrame\":13617,\"FinalScoreboard\":{\"RankedEmpireIndexes\":[0,3,2,1],\"FinalFamePerEmpireIndex\":[6100,4600,4900,5900]}}";
    const std::string e0_fol = (mode == "late_following_missing_fame")
        ? "{\"EmpireIndex\":0,\"IsAlive\":true}"
        : "{\"EmpireIndex\":0,\"FameExact\":" + fol_f0 + ",\"IsAlive\":" + fol_a0 + "}";
    const std::string tm_line = "{\"Turn\":75,\"Played\":true,\"Following\":{\"Turn\":76,\"Frame\":13617,\"Empires\":[" + e0_fol +
        ",{\"EmpireIndex\":1,\"FameExact\":4600,\"IsAlive\":true},{\"EmpireIndex\":2,\"FameExact\":4900,\"IsAlive\":true},{\"EmpireIndex\":3,\"FameExact\":5900,\"IsAlive\":true}]}}";

    const std::string ref_players = (mode == "scenario_seats_differ") ? "[0,2,3]" : "[0,1,2,3]";
    const std::string ref_manual = (mode == "scenario_mode_differ") ? "false" : "true";
    const std::string ref_id = (mode == "scenario_prep_differ") ? other : prep;
    write_tc(td.path / "scenario_reference.json",
             "{\"Id\":\"" + ref_id + "\",\"GameId\":\"g\",\"LoadId\":\"l\",\"Players\":" + ref_players + ",\"RequireManualBattles\":" + ref_manual + "}\n");

    const std::string c_hold = (mode == "last_opening_mode") ? "false" : "true";
    const std::string c_sup = (mode == "control_ai_on") ? "false" : "true";
    const std::string c_del = (mode == "control_delegation") ? "true" : "false";
    const std::string c_man = (mode == "control_manual_off") ? "false" : "true";
    write_tc(td.path / "operator_control" / "turn_0074.json",
             "{\"Turn\":74,\"GameId\":\"g\",\"LoadId\":\"l\",\"PreparationId\":\"" + prep + "\",\"Config\":{\"HoldTurnUntilLlmReady\":true,\"SuppressNativeAiBrainOnLlmEmpires\":true,\"AutoDelegateActiveBattlesOnEndTurn\":false,\"RequireManualBattles\":true}}\n");
    if (mode != "control_missing") {
        write_tc(td.path / "operator_control" / "turn_0075.json",
                 "{\"Turn\":75,\"GameId\":\"g\",\"LoadId\":\"l\",\"PreparationId\":\"" + prep + "\",\"Config\":{\"HoldTurnUntilLlmReady\":" + c_hold + ",\"SuppressNativeAiBrainOnLlmEmpires\":" + c_sup + ",\"AutoDelegateActiveBattlesOnEndTurn\":" + c_del + ",\"RequireManualBattles\":" + c_man + "}}\n");
    }

    JsonValue mdoc, bdoc, tmdoc;
    std::string err;
    if (!parse_json_strict(m_json, mdoc, err) || !parse_json_strict(b_json, bdoc, err) || !parse_json_strict(tm_line, tmdoc, err)) return false;
    std::vector<JsonValue> tm_rows;
    tm_rows.push_back(std::move(tmdoc));
    const std::set<int> req_seats = {0, 1, 2, 3};
    const std::set<std::int64_t> ref_turns = {74, 75};
    out.clear();
    audit_terminal_crosscheck(td.path, req_seats, ref_turns, tm_rows, true, &mdoc, true, &bdoc, true, out);
    return true;
}


namespace loss_test {

using release_detail::Bounds;
using release_detail::Rows;
using release_detail::Seats;
using release_detail::Time;

JsonValue literal(const std::string& json) {
    JsonValue doc;
    std::string error;
    if (!parse_json_strict(json, doc, error)) throw std::runtime_error("invalid release self-test constant");
    return doc;
}

JsonValue string_value(const std::string& value) { return literal(json_quote(value)); }

std::string stored_member(const std::string& s) {
    // A single small RFC 1951 stored block. This fixture uses the real archive reader.
    if (s.size() > 65535u) throw std::runtime_error("oversized opening fixture");
    std::string out("\x1f\x8b\x08\x00\x00\x00\x00\x00\x00\xff\x01", 11u);
    const auto append = [&out](std::uint32_t n, unsigned bytes) {
        for (unsigned i = 0u; i < bytes; ++i) {
            out.push_back(static_cast<char>(n & 255u));
            n >>= 8u;
        }
    };
    const auto count = static_cast<std::uint32_t>(s.size());
    append(count, 2u);
    append(count ^ 65535u, 2u);
    out += s;
    append(crc32_ieee(s.data(), s.size()), 4u);
    append(count, 4u);
    return out;
}

std::string upper_hex(std::string s) {
    for (char& c : s) if (c >= 'a' && c <= 'f') c = static_cast<char>(c - 'a' + 'A');
    return s;
}

struct Case {
    JsonValue row = literal(R"({
        "Turn":7,"Played":true,"OpeningFrame":100,"EndGameStatus":"NotEnded","LlmCallCount":2,
        "Empires":[{"EmpireIndex":0,"IsAlive":true},{"EmpireIndex":1,"IsAlive":true}],
        "RoundCapAutoFinalizedSessions":0,"RoundCapAutoFinalizedEmpires":[],
        "BeforeRelease":{"Turn":7,"Frame":109,"Status":"NotEnded",
            "Empires":[{"EmpireIndex":0,"IsAlive":true},{"EmpireIndex":1,"IsAlive":false}]},
        "BeforeReadyWait":{"Turn":7,"BarrierFrame":110,"HookBound":true,"Enabled":true,
            "ReadFailures":0,"ObservedForcedReleases":0,"LastCheckedTurn":7},
        "Following":{"Turn":8,"Frame":115,"Status":"NotEnded",
            "Empires":[{"EmpireIndex":0,"IsAlive":true},{"EmpireIndex":1,"IsAlive":false}]}
    })");
    JsonValue receipt = literal(R"({
        "Schema":1,"Mode":"EliminatedBeforeRelease","RunId":"trial","GameId":"world","LoadId":"load",
        "Turn":7,"OverviewFrame":109,"BarrierFrame":110,
        "Seats":[{"Seat":1,"OverviewAlive":false,"ControlAlive":false,"Controlled":true}]
    })");
    JsonValue opening = literal(R"({
        "Schema":1,"Mode":"IndependentPlayerOpening","RunId":"trial","GameId":"world","LoadId":"load",
        "Turn":7,"SandboxFrame":100,"NumberOfMajorEmpires":2,"BarrierFrame":101,"BarrierEnabled":true,
        "RequireModelDecisions":true,"PreparationId":"seed-trial",
        "Config":{"Enabled":true,"SuppressNativeAiBrainOnLlmEmpires":true,"HoldTurnUntilLlmReady":true,
            "LlmControlledEmpireIndices":[0,1],"EnableTacticalBattles":true,"RequireManualBattles":true,
            "AutoDelegateActiveBattlesOnEndTurn":false},
        "ManualBattleWait":{"HookBound":true,"Enabled":true,"ReadFailures":0,"ObservedForcedReleases":0},
        "MetricOpening":{"Turn":7,"Frame":100,"Status":"NotEnded",
            "Empires":[{"EmpireIndex":0,"IsAlive":true},{"EmpireIndex":1,"IsAlive":true}]},
        "Control":[
            {"EmpireIndex":0,"IsAlive":true,"IsLlmControlled":true,"IsEngineReady":false,"HasSubmittedEndTurnForCurrentTurn":false},
            {"EmpireIndex":1,"IsAlive":true,"IsLlmControlled":true,"IsEngineReady":false,"HasSubmittedEndTurnForCurrentTurn":false}],
        "ArchiveSeatSha256":[{"Seat":0},{"Seat":1}]
    })");
    JsonValue reference = literal(R"({"Id":"seed-trial","GameId":"world","LoadId":"load",
        "RequireManualBattles":true,"Players":[0,1],"Verified":true})");
    JsonValue manifest = literal(R"({
        "RunId":"trial","GameId":"world","LastLoadId":"load","NumberOfMajorEmpires":2,
        "TotalLlmCalls":2,"TotalToolCalls":2,"TotalCommandsExecuted":1,"TurnControlRows":1,
        "LastRecordedTurn":7,"Status":"Completed","ConfirmedGameEnd":true,
        "GameResult":{"Turn":7,"SandboxFrame":115,"GameId":"world","LoadId":"load"},
        "RedactedConfig":{"EmpireCount":2,"RequireModelDecisions":true,"PlayerSeats":[0,1],
            "RequireManualBattles":true,"EnableTacticalBattles":true}
    })");
    Rows calls, tools, orders;
    const Seats all{0, 1};
    const std::set<Time> turns{7};

    void player(const fs::path& root, int seat, bool gate, bool post, const std::string& mode) {
        const auto who = literal(std::to_string(seat));
        const auto seq = literal(std::to_string(seat + 1));
        const auto dir = root / "turns" / "turn_0007" / ("empire_" + std::to_string(seat));
        auto view = literal(R"({"Meta":{"GameId":"world","LoadId":"load","Turn":7,"SandboxFrame":100,
            "NumberOfMajorEmpires":2,"IsAlive":true,"WorldSeed":null},"UnavailableSections":[]})");
        auto& meta = view.obj_val["Meta"].obj_val;
        meta["EmpireIndex"] = who;
        if (seat == 1 && mode == "wrong-player") meta["EmpireIndex"] = literal("0");
        if (seat == 1 && mode == "dead-archive") meta["IsAlive"] = literal("false");
        if (seat == 1 && mode == "late-archive") meta["SandboxFrame"] = literal("101");
        const auto raw = serialize_json_canonical(view);
        const auto digest = upper_hex(Sha256::hash_string(raw));
        opening.obj_val["ArchiveSeatSha256"].arr_val.at(static_cast<std::size_t>(seat)).obj_val["Sha256"] = string_value(digest);
        write_tc(dir / "human_view.json.gz", stored_member(raw + (seat == 1 && mode == "repacked" ? " " : "")));

        const std::string id = "decision-" + std::to_string(seat);
        const std::string tool = gate ? "end_turn" : "view_panel";
        auto c = literal(R"({"Turn":7,"Round":1,"SubPhaseIndex":1,"PhaseKind":"Interactive","HttpStatusCode":200,
            "Succeeded":true,"StreamRequested":false,"ParseSucceeded":true,"WireMatches":true,
            "DecisionView":{"Schema":1,"Turn":7,"Frame":103},"ReturnedToolDigests":[]})");
        c.obj_val["CallSequence"] = seq;
        c.obj_val["EmpireIndex"] = who;
        c.obj_val["DecisionView"].obj_val["Seat"] = who;
        c.obj_val["ReturnedToolDigests"].arr_val.push_back(string_value(compute_tool_call_digest_upper(id, tool, "{}")));
        calls.push_back(c);

        auto item = literal(R"({"Turn":7,"Round":1,"ArgumentsJson":"{}","OrderRows":0,"ReceiptId":null,
            "PendingVerification":false,"VerifiedActions":0,"Succeeded":true,"DegradedSoftGatePass":false,
            "GateBlockingCategories":[],"Delivery":{"Schema":1,"InputFrame":104,"ReturnedFrame":104}})");
        item.obj_val["ToolCallId"] = string_value(id);
        item.obj_val["ToolName"] = string_value(tool);
        item.obj_val["EmpireIndex"] = who;
        item.obj_val["ProviderCallSequence"] = seq;
        item.obj_val["IsEndTurnGate"] = literal(gate ? "true" : "false");
        if (gate) {
            item.obj_val["OrderRows"] = JsonValue{};
            item.obj_val["GateDecision"] = literal(R"({"Schema":1,"Session":"Interactive","Allowed":true,"Blockers":0})");
        }
        tools.push_back(item);
        auto mark = literal(R"({"GameId":"world","LoadId":"load","Turn":7})");
        const std::string guid(32u, seat == 0 ? 'a' : 'b');
        mark.obj_val["Id"] = string_value(guid.substr(0, 8) + "-" + guid.substr(8, 4) + "-" + guid.substr(12, 4) +
                                    "-" + guid.substr(16, 4) + "-" + guid.substr(20));
        mark.obj_val["Seat"] = who;
        mark.obj_val["CallId"] = string_value(mode == "wrong-marker" && seat == 0 ? "another" : id);
        if ((gate && !(mode == "lost-marker" && seat == 1)) || mode == "orphan-marker")
            write_tc(dir / "session_complete.marker", serialize_json_canonical(mark));
        if ((post && mode != "missing-claim") || (seat == 1 && mode == "attempted"))
            write_tc(dir / ("session_complete.marker." + guid + ".attempt"), serialize_json_canonical(mark));
        if (!post) return;
        auto action = literal(R"({"Turn":7,"PhaseKind":"BarrierRelease","SubPhase":99,"Round":-1,"SubPhaseIndex":-1,
            "ToolCallId":null,"ReceiptId":null,"ActionType":"end_turn","OrderType":"OrderEmpireReady",
            "Outcome":"TurnControl","OrderResponse":"Valid","PostOrderResponse":"Valid","PostOrderResponseValue":1,
            "Succeeded":true,"IsTimeout":false})");
        action.obj_val["EmpireIndex"] = who;
        action.obj_val["ActionId"] = string_value(id);
        orders.push_back(action);
    }
};

bool accepted(const std::string& mode) {
    TempDirTc td;
    Case a;
    const bool late = mode.find("following-") == 0u;
    const bool terminal = mode.find("terminal") != std::string::npos;
    const bool posted = (late && mode != "following-terminal-no-ready") || mode == "unexpected-ready";
    a.player(td.path, 0, true, true, mode);
    a.player(td.path, 1, posted || late || mode == "unused-gate" || mode == "lost-marker", posted, mode);
    if (posted) {
        a.manifest.obj_val["TurnControlRows"] = literal("2");
        a.manifest.obj_val["TotalCommandsExecuted"] = literal("2");
    }
    auto& before = a.row.obj_val["BeforeRelease"].obj_val;
    auto& after = a.row.obj_val["Following"].obj_val;
    auto& wait = a.row.obj_val["BeforeReadyWait"].obj_val;
    auto& receipt = a.receipt.obj_val;
    auto& loss = receipt["Seats"].arr_val.at(0).obj_val;
    auto& registration = a.opening.obj_val["Control"].arr_val.at(1).obj_val;
    auto& result = a.manifest.obj_val["GameResult"].obj_val;
    if (late || mode == "false-claim") before["Empires"] = a.row.obj_val["Empires"];
    if (terminal) {
        after["Turn"] = literal(mode == "terminal-next" ? "8" : "7");
        result["Turn"] = after["Turn"];
        after["Status"] = string_value("EndGame");
    }
    if (mode == "following-terminal-explicit")
        after["SeatEliminations"] = literal(R"([{"Seat":1,"Turn":7,"Frame":115}])");
    if (mode == "following-terminal-alias")
        after["EliminatedSeats"] = literal(R"([{"EmpireIndex":1,"Turn":7,"Frame":115}])");
    if (mode == "terminal-wrong-load") result["LoadId"] = string_value("changed");
    if (mode == "terminal-wrong-frame") result["SandboxFrame"] = literal("114");
    if (mode == "terminal-wrong-turn") result["Turn"] = literal("8");
    if (mode == "terminal-unconfirmed") a.manifest.obj_val["ConfirmedGameEnd"] = literal("false");
    if (mode == "terminal-not-last") a.manifest.obj_val["LastRecordedTurn"] = literal("8");
    if (mode == "same-turn-live") after["Turn"] = literal("7");
    if (mode == "opening-drift") a.opening.obj_val["SandboxFrame"] = literal("99");
    if (mode == "owner-drift") a.opening.obj_val["RunId"] = string_value("different");
    if (mode == "not-controlled") registration["IsLlmControlled"] = literal("false");
    if (mode == "already-ready") registration["IsEngineReady"] = literal("true");
    if (mode == "incomplete-opening") a.opening.obj_val["ArchiveSeatSha256"].arr_val.pop_back();
    if (mode == "dead-opening") registration["IsAlive"] = literal("false");
    if (mode == "stale-metric") a.opening.obj_val["MetricOpening"].obj_val["Empires"] = before["Empires"];
    if (mode == "wrong-controller") a.opening.obj_val["Config"].obj_val["LlmControlledEmpireIndices"] = literal("[0,0]");
    if (mode == "wrong-players") a.manifest.obj_val["RedactedConfig"].obj_val["PlayerSeats"] = literal("[0]");
    if (mode == "other-preparation") a.reference.obj_val["Id"] = string_value("other");
    if (mode == "other-game") receipt["GameId"] = string_value("other");
    if (mode == "other-run") receipt["RunId"] = string_value("other");
    if (mode == "other-load") receipt["LoadId"] = string_value("other");
    if (mode == "other-turn") receipt["Turn"] = literal("6");
    if (mode == "other-seat") loss["Seat"] = literal("0");
    if (mode == "alias-seat") loss["Seat"] = literal("4294967297");
    if (mode == "no-control") loss.erase("Controlled");
    if (mode == "wrong-type") loss["ControlAlive"] = literal("0");
    if (mode == "register-alive") loss["ControlAlive"] = literal("true");
    if (mode == "overview-alive") loss["OverviewAlive"] = literal("true");
    if (mode == "duplicate-loss") receipt["Seats"].arr_val.push_back(JsonValue{receipt["Seats"].arr_val.front()});
    if (mode == "incorrect-time") receipt["OverviewFrame"] = literal("108");
    if (mode == "different-barrier") receipt["BarrierFrame"] = literal("111");
    if (mode == "regressed-barrier") wait["BarrierFrame"] = receipt["BarrierFrame"] = literal("108");
    if (mode == "same-opening") before["Frame"] = receipt["OverviewFrame"] = literal("100");
    if (mode == "after-before-barrier") after["Frame"] = literal("109");
    if (mode == "alive-again") after["Empires"] = a.row.obj_val["Empires"];
    if (mode == "ambiguous-life") before["Empires"].arr_val.back().obj_val["EmpireIndex"] = literal("0");
    if (mode == "no-before") a.row.obj_val.erase("BeforeRelease");
    if (mode == "hook-missing") wait.erase("HookBound");
    if (mode == "forced") wait["ObservedForcedReleases"] = literal("1");
    if (mode == "auto-finalized") a.row.obj_val["RoundCapAutoFinalizedSessions"] = literal("1");
    if (mode == "stale-request") a.calls.back().obj_val["LoadId"] = string_value("different");
    if (mode == "stale-tool") a.tools.back().obj_val["GameId"] = string_value("different");
    if (mode == "stale-action") a.orders.front().obj_val["RunId"] = string_value("different");
    if (mode == "cross-seat") a.tools.back().obj_val["ProviderCallSequence"] = literal("1");
    if (mode == "tamper-tool") a.tools.back().obj_val["ArgumentsJson"] = string_value("{ }");
    if (mode == "after-loss") a.tools.back().obj_val["Delivery"].obj_val["ReturnedFrame"] = literal("111");
    if (mode == "misbound-clock") a.calls.back().obj_val["DecisionView"].obj_val["Seat"] = literal("0");
    if (mode == "no-wire") a.calls.back().obj_val.erase("WireMatches");
    if (mode == "missing-call") {
        a.calls.pop_back();
        a.tools.pop_back();
        a.row.obj_val["LlmCallCount"] = literal("1");
        a.manifest.obj_val["TotalToolCalls"] = a.manifest.obj_val["TotalLlmCalls"] = literal("1");
    }
    if (mode == "future-call") {
        auto extra = a.calls.back();
        extra.obj_val["Turn"] = literal("8");
        extra.obj_val["CallSequence"] = literal("3");
        extra.obj_val["ReturnedToolDigests"] = literal("[]");
        a.calls.push_back(extra);
        a.manifest.obj_val["TotalLlmCalls"] = literal("3");
    }
    if (mode == "false-gate") a.tools.front().obj_val["GateDecision"].obj_val["Allowed"] = literal("false");
    if (mode == "other-phase") a.tools.front().obj_val["GateDecision"].obj_val["Session"] = string_value("WakeUp");
    if (mode == "failed-gate") a.tools.front().obj_val["Succeeded"] = literal("false");
    if (mode == "late-gate") {
        auto& delivery = a.tools.front().obj_val["Delivery"].obj_val;
        delivery["InputFrame"] = delivery["ReturnedFrame"] = literal("110");
    }
    if (mode == "timeout") a.orders.front().obj_val["IsTimeout"] = literal("true");
    if (mode == "detached-action") a.orders.front().obj_val["ActionId"] = string_value("different");
    if (mode == "bad-post") a.orders.front().obj_val["PostOrderResponseValue"] = literal("2");
    if (mode == "unexplained-action") a.orders.front().obj_val["EmpireIndex"] = literal("1");
    if (mode == "future-order") {
        auto future = a.orders.front();
        future.obj_val["EmpireIndex"] = literal("1");
        future.obj_val["Turn"] = literal("8");
        a.orders.push_back(future);
        a.manifest.obj_val["TotalCommandsExecuted"] = a.manifest.obj_val["TurnControlRows"] = literal("2");
    }
    if (mode == "duplicate-order") {
        a.orders.push_back(JsonValue{a.orders.front()});
        a.manifest.obj_val["TotalCommandsExecuted"] = a.manifest.obj_val["TurnControlRows"] = literal("2");
    }
    const auto seat_dir = td.path / "turns" / "turn_0007" / "empire_1";
    if (mode == "release-file" || mode == "round99") {
        auto execution = literal(R"({"Turn":7,"EmpireIndex":1,"SubPhase":99,"PhaseKind":"Interactive",
            "Round":99,"SubPhaseIndex":1,"Request":{"Commands":[{"ActionType":"move_army"}]},
            "Response":{"EmpireMarkedReady":false,"Results":[{"ActionType":"move_army"}]}})");
        if (mode == "release-file") execution.obj_val["PhaseKind"] = string_value("BarrierRelease");
        write_tc(seat_dir / "execution_subphase_99.json", serialize_json_canonical(execution));
    }
    if (!late && mode != "missing-receipt") {
        const auto line = serialize_json_canonical(a.receipt) + "\n";
        write_tc(td.path / "operator_eliminations.jsonl", mode == "duplicate-journal" ? line + line : line);
    }
    write_tc(td.path / "operator_control" / "turn_0007.json", serialize_json_canonical(a.opening));
    write_tc(td.path / "scenario_reference.json", serialize_json_canonical(a.reference));
    std::string tool_rows;
    for (const auto& item : a.tools) tool_rows += serialize_json_canonical(item) + "\n";
    write_tc(td.path / "tool_calls.jsonl", tool_rows);
    std::string previous;
    for (auto& order : a.orders) {
        order.obj_val["PrevHash"] = string_value(previous);
        previous = Sha256::hash_string(serialize_json_canonical(order));
        if (mode != "broken-chain") order.obj_val["Hash"] = string_value(previous);
    }

    // This fixture exercises the native tool, digest, action-chain and release
    // readers. Provider request/response verification remains a separate gate.
    std::vector<AuditExtraFailure> errors;
    const Rows metrics{a.row};
    Bounds opening;
    extract_verified_eliminations(metrics, opening, &errors);
    ActionAuditSummary actions;
    audit_action_audit_rows(a.orders, a.all, true, actions, errors);
    Rows bound;
    audit_tool_calls_and_ledger_binding(td.path, a.calls, a.orders, true, &a.manifest, true, errors, &bound);
    if (!errors.empty()) return false;
    Bounds release = opening;
    if (release_detail::needs_check(td.path, metrics, a.all, opening)) {
        const bool valid = release_detail::verify(td.path, a.all, metrics, a.manifest,
            {a.calls, bound, a.orders, actions}, opening, release);
        if (!valid) {
            if (release != opening) throw std::runtime_error("partial elimination exemption leaked");
            return false;
        }
    }
    MarkerCoverageSummary markers;
    audit_session_complete_markers(td.path, a.all, 1, "world", "load", true, a.turns, release, markers, errors);
    ParseStats ps;
    std::map<int, std::set<Time>> by_seat;
    for (std::size_t i = 0u; i < a.calls.size(); ++i) {
        const int seat = release_detail::index(a.calls[i], "EmpireIndex");
        record_parse_row(a.calls[i], seat, true, 7, i, ps);
        by_seat[seat].insert(7);
    }
    ManifestSummary summary;
    summary.present = summary.has_status = summary.has_total_turns = summary.has_last_recorded_turn = true;
    summary.has_confirmed_end = summary.confirmed_end_is_bool = summary.confirmed_game_end = true;
    summary.last_recorded_turn_valid = true;
    summary.last_recorded_turn = 7;
    summary.status = "Completed";
    summary.game_id = "world";
    summary.last_load_id = "load";
    summary.total_turns_completed = 1;
    ScoreboardSummary board;
    audit_strict_admission_checks(a.all, 1, by_seat, a.turns, a.turns, ps, actions, board,
                                  summary, opening, release, ps.recovered_seats, errors);
    LlmTerminalStats call_stats;
    TurnMetricsTerminalStats metric_stats;
    inspect_llm_terminal_fields(a.calls, call_stats);
    inspect_turn_metrics_terminal_fields(metrics, metric_stats);
    audit_strict_terminal_and_consistency(a.all, a.turns, a.turns, call_stats, metric_stats, actions,
                                           board, summary, release, errors);
    if (mode == "following-terminal-no-ready") {
        // A genuine model marker cannot cover a missing release at the last
        // turn. Make sure the rejection is from the ready-row check itself.
        for (const auto& error : errors) if (error.code == "MISSING_READY_SEAT") return false;
        return true;
    }
    constexpr int played = 7;
    constexpr int following_turn = played + 1;
    return errors.empty() && opening == Bounds{{1, following_turn}} &&
           release == Bounds{{1, late ? following_turn : played}} &&
           required_turns_for_seat(1, 1, a.turns, opening) == 1 && call_stats.row_count == 2u &&
           markers.markers_found == (posted || mode == "unused-gate" ? 2u : 1u) &&
           actions.turn_control_rows == (posted ? 2u : 1u);
}

void mixed(int& passed, int& failed) {
    Case fixture;
    auto& row = fixture.row.obj_val;
    auto& before = row["BeforeRelease"].obj_val["Empires"].arr_val;
    auto& after = row["Following"].obj_val;
    after["Turn"] = literal("7");
    after["Status"] = string_value("EndGame");
    for (int seat : {2, 3}) {
        auto e = literal(R"({"IsAlive":false})");
        e.obj_val["EmpireIndex"] = literal(std::to_string(seat));
        after["Empires"].arr_val.push_back(e);
        if (seat == 2) e.obj_val["IsAlive"] = literal("true");
        before.push_back(e);
        row["Empires"].arr_val.push_back(e);
    }
    const Seats all{0, 1, 2, 3};
    Bounds original;
    extract_verified_eliminations({fixture.row}, original);
    release_detail::Window window;
    check_tc(original == Bounds{{1, 8}, {2, 8}, {3, 7}} &&
             release_detail::life_window(fixture.row, fixture.receipt, fixture.manifest, all, original, window) &&
             window.alive == Seats{0, 1, 2} && window.due == Seats{0, 2} && window.lost == Seats{1},
             "release-loss separates prior, pre-release and following deaths", passed, failed);
    for (int seat : {2, 3}) {
        auto bad = fixture.receipt;
        auto extra = bad.obj_val["Seats"].arr_val.front();
        extra.obj_val["Seat"] = literal(std::to_string(seat));
        bad.obj_val["Seats"].arr_val.push_back(extra);
        release_detail::Window other;
        check_tc(!release_detail::life_window(fixture.row, bad, fixture.manifest, all, original, other),
                 "release-loss rejects shifted death " + std::to_string(seat), passed, failed);
    }
    before[2].obj_val["IsAlive"] = literal("false");
    release_detail::Window incomplete;
    check_tc(!release_detail::life_window(fixture.row, fixture.receipt, fixture.manifest, all, original, incomplete),
             "release-loss rejects a partial list of deaths", passed, failed);
    auto extra = fixture.receipt.obj_val["Seats"].arr_val.front();
    extra.obj_val["Seat"] = literal("2");
    fixture.receipt.obj_val["Seats"].arr_val.push_back(extra);
    release_detail::Window complete;
    check_tc(release_detail::life_window(fixture.row, fixture.receipt, fixture.manifest, all, original, complete) &&
             complete.due == Seats{0} && complete.lost == Seats{1, 2},
             "release-loss accepts two bound losses with one survivor", passed, failed);
}

void run(int& passed, int& failed) {
    mixed(passed, failed);
    for (const char* mode : {"before", "terminal", "terminal-next", "unused-gate", "round99",
                              "following-next", "following-terminal", "following-terminal-explicit", "following-terminal-alias"})
        check_tc(accepted(mode), std::string("release-loss accepts ") + mode, passed, failed);
    for (const char* mode : {"following-terminal-no-ready", "false-claim", "same-turn-live", "terminal-wrong-load",
            "terminal-wrong-frame", "terminal-wrong-turn", "terminal-unconfirmed", "terminal-not-last",
            "owner-drift", "wrong-player", "dead-archive", "late-archive", "repacked", "incomplete-opening",
            "opening-drift", "not-controlled", "already-ready", "dead-opening", "stale-metric", "wrong-controller",
            "wrong-players", "other-preparation", "other-game", "other-run", "other-load", "other-turn",
            "other-seat", "alias-seat", "no-control", "wrong-type", "register-alive", "overview-alive", "duplicate-loss",
            "incorrect-time", "different-barrier", "regressed-barrier", "same-opening", "after-before-barrier",
            "alive-again", "ambiguous-life", "no-before", "hook-missing", "forced", "auto-finalized", "cross-seat",
            "tamper-tool", "after-loss", "misbound-clock", "no-wire", "missing-call", "future-call", "false-gate",
            "timeout", "detached-action", "bad-post", "unexplained-action", "duplicate-order", "release-file",
            "future-order", "other-phase", "failed-gate", "late-gate",
            "missing-receipt", "duplicate-journal", "lost-marker", "orphan-marker", "wrong-marker", "missing-claim",
            "broken-chain", "stale-request", "stale-tool", "stale-action", "attempted", "unexpected-ready"})
        check_tc(!accepted(mode), std::string("release-loss rejects ") + mode, passed, failed);
}

}  // namespace loss_test

}  // namespace

void run_terminal_crosscheck_selftest(int& passed, int& failed) {
    loss_test::run(passed, failed);
    signal_clock_test::run(TempDirTc{}.path, write_tc, check_tc, passed, failed);
    std::vector<AuditExtraFailure> errs;
    const bool base_ok = run_one_mode("ok", errs) && errs.empty();
    check_tc(base_ok, "terminal-crosscheck passes aligned 4-way standings + ref + operator_control", passed, failed);

    static const char* kGapModes[] = {
        "last_following_fame", "last_following_alive", "late_following_missing_fame",
        "last_observed_fame", "last_observed_frame", "latest_alive", "final_alive",
        "latest_time_wrong_turn", "latest_repeated_seat", "latest_missing_seat",
        "scenario_seats_differ", "scenario_mode_differ", "scenario_prep_differ",
        "control_manual_off", "control_delegation", "control_ai_on",
        "control_missing", "last_opening_mode"
    };
    std::size_t caught = 0u;
    std::string missed;
    for (const char* m : kGapModes) {
        if (run_one_mode(m, errs) && !errs.empty()) ++caught;
        else { if (!missed.empty()) missed += ","; missed += m; }
    }
    check_tc(caught == 18u, "terminal-crosscheck intercepts all 18 F01 gaps" + (missed.empty() ? "" : " missed=" + missed), passed, failed);
}

}  // namespace native_arena
