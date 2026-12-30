#include "cmd_self_test_crosscheck.hpp"

#include "audit_terminal_crosscheck.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "json_mini.hpp"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <set>
#include <sstream>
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

}  // namespace

void run_terminal_crosscheck_selftest(int& passed, int& failed) {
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
