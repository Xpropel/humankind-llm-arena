#include "cmd_summarize_run.hpp"

#include "audit_extras.hpp"
#include "audit_readiness.hpp"
#include "audit_strict_evidence.hpp"
#include "json_mini.hpp"
#include "secret_scan.hpp"

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <map>
#include <set>
#include <sstream>
#include <string>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <unistd.h>
#endif

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr const char* kNoneKey = "(none)";

struct SeatTurnObs {
    std::int64_t turn = 0;
    int phase_order = 0;
    bool has_frame = false;
    std::int64_t frame = 0;
    std::size_t seq = 0;
    bool has_era = false;
    std::int64_t era = 0;
    std::string faction;
    bool has_fame = false;
    std::string fame;
};

struct ToolCallsSummary {
    bool present = false;
    std::size_t row_count = 0;
    std::size_t succeeded_count = 0;
    std::size_t pending_count = 0;
    std::size_t catalog_changed_text_count = 0;
    std::size_t placement_unverified_text_count = 0;
    std::map<std::string, std::int64_t> by_tool_name;
    std::map<std::string, std::int64_t> error_code_counts;
};

struct ActionAuditBreakdown {
    bool present = false;
    std::size_t row_count = 0;
    std::size_t n04_engine_accepted = 0;
    std::size_t n04_state_changed = 0;
    std::size_t n04_target_outcome_reached = 0;
    std::size_t n04_player_ack_verified = 0;
    std::map<std::string, std::int64_t> by_outcome;
    std::map<std::string, std::int64_t> by_phase_kind;
    std::map<std::string, std::int64_t> by_seat;
    std::map<std::string, std::int64_t> by_action_type;
    std::map<std::string, std::int64_t> by_order_type;
    std::map<std::string, std::int64_t> by_currency;
    std::map<std::string, std::int64_t> by_action_order_currency;
};

struct TurnMetricsSummary {
    bool present = false;
    std::size_t row_count = 0;
    std::set<std::int64_t> turns;
    std::map<std::int64_t, std::vector<SeatTurnObs>> obs_by_seat;
    std::size_t era_transition_count = 0;
    std::size_t faction_transition_count = 0;
};

std::string key_or_none(const JsonValue* v) {
    if (v == nullptr || !v->is_string() || v->str_val.empty()) {
        return kNoneKey;
    }
    return v->str_val;
}

std::string extract_currency(const JsonValue& row) {
    const JsonValue* params = row.find("Parameters");
    if (params == nullptr || !params->is_object()) {
        return kNoneKey;
    }
    const JsonValue* cur = params->find("currency");
    if (cur == nullptr || cur->is_null()) {
        cur = params->find("Currency");
    }
    return key_or_none(cur);
}

std::string extract_fame_text(const JsonValue& emp) {
    const JsonValue* exact = emp.find("FameExact");
    if (exact != nullptr && !exact->is_null()) {
        if (exact->is_string()) return exact->str_val;
        if (exact->is_number()) return exact->raw_num.empty() ? std::to_string(exact->int_val) : exact->raw_num;
    }
    const JsonValue* fame = emp.find("Fame");
    if (fame != nullptr && !fame->is_null()) {
        if (fame->is_string()) return fame->str_val;
        if (fame->is_number()) return fame->raw_num.empty() ? std::to_string(fame->int_val) : fame->raw_num;
    }
    return "";
}

bool row_contains_tag(const JsonValue& row, const std::string& tag) {
    const char* fields[] = {"ErrorCode", "StateDiffSummary", "Message", "VerificationMessage"};
    for (const char* name : fields) {
        const JsonValue* v = row.find(name);
        if (v != nullptr && v->is_string() && v->str_val.find(tag) != std::string::npos) {
            return true;
        }
    }
    return false;
}

void write_count_map(std::ostream& out, const std::map<std::string, std::int64_t>& counts) {
    out << "{";
    bool first = true;
    for (const auto& kv : counts) {
        if (!first) out << ",";
        first = false;
        out << json_quote(kv.first) << ":" << kv.second;
    }
    out << "}";
}

void summarize_tool_calls(const std::vector<JsonValue>& rows, ToolCallsSummary& out) {
    out.present = true;
    out.row_count = rows.size();
    for (const auto& row : rows) {
        if (!row.is_object()) continue;
        ++out.by_tool_name[key_or_none(row.find("ToolName"))];
        const JsonValue* err = row.find("ErrorCode");
        if (err != nullptr && err->is_string() && !err->str_val.empty()) {
            ++out.error_code_counts[err->str_val];
        }
        const JsonValue* succ = row.find("Succeeded");
        if (succ != nullptr && succ->is_bool() && succ->bool_val) {
            ++out.succeeded_count;
        }
        const JsonValue* pend = row.find("PendingVerification");
        if (pend != nullptr && pend->is_bool() && pend->bool_val) {
            ++out.pending_count;
        }
        if (row_contains_tag(row, "CatalogChanged")) {
            ++out.catalog_changed_text_count;
        }
        if (row_contains_tag(row, "PlacementUnverified")) {
            ++out.placement_unverified_text_count;
        }
    }
}

void summarize_action_audit(const std::vector<JsonValue>& rows, ActionAuditBreakdown& out) {
    out.present = true;
    out.row_count = rows.size();
    for (const auto& row : rows) {
        if (!row.is_object()) continue;
        const std::string outcome = key_or_none(row.find("Outcome"));
        const std::string phase = key_or_none(row.find("PhaseKind"));
        const JsonValue* seat_v = row.find("EmpireIndex");
        const std::string seat = (seat_v != nullptr && seat_v->is_int())
                                     ? std::to_string(seat_v->int_val)
                                     : kNoneKey;
        const std::string action_type = key_or_none(row.find("ActionType"));
        const std::string order_type = key_or_none(row.find("OrderType"));
        const std::string currency = extract_currency(row);

        ++out.by_outcome[outcome];
        ++out.by_phase_kind[phase];
        ++out.by_seat[seat];
        ++out.by_action_type[action_type];
        ++out.by_order_type[order_type];
        ++out.by_currency[currency];
        ++out.by_action_order_currency[action_type + "|" + order_type + "|" + currency];

        const JsonValue* resp_v = row.find("OrderResponse");
        const JsonValue* post_v = row.find("PostOrderResponse");
        const JsonValue* succ_v = row.find("Succeeded");
        const bool resp_valid = (resp_v != nullptr && resp_v->is_string() && resp_v->str_val == "Valid");
        const bool post_valid = (post_v != nullptr && post_v->is_string() && post_v->str_val == "Valid");
        const bool succ_true = (succ_v != nullptr && succ_v->is_bool() && succ_v->bool_val);
        if (resp_valid) ++out.n04_engine_accepted;
        if (outcome == "Applied" || outcome == "VerifiedQueueMember") ++out.n04_state_changed;
        if (succ_true && (outcome == "Applied" || outcome == "VerifiedQueueMember")) ++out.n04_target_outcome_reached;
        const bool has_ack =
            (row.find("ObservedPingAcknowledgement") != nullptr && !row.find("ObservedPingAcknowledgement")->is_null()) ||
            (row.find("ObservedEndRound") != nullptr && !row.find("ObservedEndRound")->is_null()) ||
            (row.find("ObservedEndDeployment") != nullptr && !row.find("ObservedEndDeployment")->is_null()) ||
            (action_type == "acknowledge_battle_result" && outcome == "Applied") ||
            (outcome == "TurnControl" && post_valid);
        if (has_ack) ++out.n04_player_ack_verified;
    }
}

void ingest_empire_array(const JsonValue& empires,
                         std::int64_t turn,
                         int phase_order,
                         bool has_frame,
                         std::int64_t frame,
                         std::size_t& seq,
                         TurnMetricsSummary& out) {
    if (!empires.is_array()) return;
    out.turns.insert(turn);
    for (const auto& emp : empires.arr_val) {
        if (!emp.is_object()) continue;
        const JsonValue* seat_v = emp.find("EmpireIndex");
        if (seat_v == nullptr || !seat_v->is_int()) continue;
        SeatTurnObs obs;
        obs.turn = turn;
        obs.phase_order = phase_order;
        obs.has_frame = has_frame;
        obs.frame = frame;
        obs.seq = seq++;
        const JsonValue* era_v = emp.find("EraIndex");
        if (era_v != nullptr && era_v->is_int()) {
            obs.has_era = true;
            obs.era = era_v->int_val;
        }
        const JsonValue* fac_v = emp.find("CurrentFactionName");
        if (fac_v == nullptr || !fac_v->is_string() || fac_v->str_val.empty()) {
            fac_v = emp.find("FactionName");
        }
        if (fac_v != nullptr && fac_v->is_string()) {
            obs.faction = fac_v->str_val;
        }
        obs.fame = extract_fame_text(emp);
        obs.has_fame = !obs.fame.empty();
        out.obs_by_seat[seat_v->int_val].push_back(std::move(obs));
    }
}

void summarize_turn_metrics(const std::vector<JsonValue>& rows,
                            TurnMetricsSummary& out,
                            std::vector<AuditExtraFailure>& failures) {
    out.present = true;
    out.row_count = rows.size();
    std::size_t seq = 0;
    for (const auto& row : rows) {
        if (!row.is_object()) continue;
        const JsonValue* turn_v = row.find("Turn");
        if (turn_v == nullptr || !turn_v->is_int()) continue;
        const std::int64_t row_turn = turn_v->int_val;
        const JsonValue* open_frame_v = row.find("OpeningFrame");
        const bool has_open_frame = (open_frame_v != nullptr && open_frame_v->is_int());
        const std::int64_t open_frame = has_open_frame ? open_frame_v->int_val : 0;
        const JsonValue* emps = row.find("Empires");
        if (emps != nullptr && emps->is_array() && !emps->arr_val.empty()) {
            ingest_empire_array(*emps, row_turn, 0, has_open_frame, open_frame, seq, out);
        }
        const JsonValue* before = row.find("BeforeRelease");
        if (before != nullptr && before->is_object()) {
            const JsonValue* bt = before->find("Turn");
            const JsonValue* bf = before->find("Frame");
            const JsonValue* be = before->find("Empires");
            if (bt != nullptr && bt->is_int() && be != nullptr && be->is_array() && !be->arr_val.empty()) {
                ingest_empire_array(*be, bt->int_val, 1, bf != nullptr && bf->is_int(),
                                    (bf != nullptr && bf->is_int()) ? bf->int_val : 0, seq, out);
            }
        }
        const JsonValue* following = row.find("Following");
        if (following != nullptr && following->is_object()) {
            const JsonValue* ft = following->find("Turn");
            const JsonValue* ff = following->find("Frame");
            const JsonValue* fe = following->find("Empires");
            if (ft != nullptr && ft->is_int() && fe != nullptr && fe->is_array() && !fe->arr_val.empty()) {
                ingest_empire_array(*fe, ft->int_val, 2, ff != nullptr && ff->is_int(),
                                    (ff != nullptr && ff->is_int()) ? ff->int_val : 0, seq, out);
            }
        }
    }

    for (auto& kv : out.obs_by_seat) {
        auto& vec = kv.second;
        std::sort(vec.begin(), vec.end(), [](const SeatTurnObs& a, const SeatTurnObs& b) {
            if (a.turn != b.turn) return a.turn < b.turn;
            if (a.has_frame && b.has_frame && a.frame != b.frame) return a.frame < b.frame;
            if (a.phase_order != b.phase_order) return a.phase_order < b.phase_order;
            return a.seq < b.seq;
        });
        std::vector<SeatTurnObs> deduped;
        for (const auto& cur : vec) {
            if (!deduped.empty()) {
                const SeatTurnObs& prev = deduped.back();
                const bool same_turn = (prev.turn == cur.turn);
                const bool same_state =
                    (prev.has_era == cur.has_era && (!cur.has_era || prev.era == cur.era)) &&
                    (prev.faction == cur.faction);
                if (same_turn && same_state &&
                    ((prev.has_frame && cur.has_frame && prev.frame == cur.frame) ||
                     (!prev.has_frame || !cur.has_frame))) {
                    continue;
                }
                if (same_turn && !same_state) {
                    const bool monotonic_frame = (prev.has_frame && cur.has_frame && cur.frame > prev.frame);
                    if (!monotonic_frame) {
                        failures.push_back(AuditExtraFailure{
                            "TURN_METRICS_CONFLICT",
                            "seat=" + std::to_string(kv.first) + " turn=" + std::to_string(cur.turn) +
                                " conflicting EraIndex/FactionName without monotonic frame progression"});
                        continue;
                    }
                }
            }
            deduped.push_back(cur);
        }
        vec = std::move(deduped);
        for (std::size_t i = 1; i < vec.size(); ++i) {
            if (vec[i - 1].has_era && vec[i].has_era && vec[i - 1].era != vec[i].era) {
                ++out.era_transition_count;
            }
            if (!vec[i - 1].faction.empty() && !vec[i].faction.empty() &&
                vec[i - 1].faction != vec[i].faction) {
                ++out.faction_transition_count;
            }
        }
    }
}

void write_summary_json(std::ostream& out,
                        const std::string& run_dir,
                        bool passed,
                        const ToolCallsSummary& tools,
                        const ActionAuditBreakdown& actions,
                        const TurnMetricsSummary& metrics,
                        std::int64_t http200_count,
                        const ParseStats& ps,
                        const std::vector<AuditExtraFailure>& failures) {
    out << "{\n  \"schema\": \"NativeArenaCli-SummarizeRun-v1\",\n"
        << "  \"status\": " << json_quote(passed ? "PASS" : "FAIL") << ",\n"
        << "  \"runDir\": " << json_quote(run_dir) << ",\n"
        << "  \"llmStats\": {\"http200Count\":" << http200_count
        << ",\"parseSucceededCount\":" << ps.ok_count
        << ",\"parseFailedCount\":" << ps.fail_count
        << ",\"recoveredParseFailureSeats\":[";
    for (std::size_t i = 0; i < ps.recovered_seats.size(); ++i) { if (i > 0) out << ","; out << ps.recovered_seats[i]; }
    out << "]},\n"
        << "  \"toolCalls\": {\n"
        << "    \"present\": " << (tools.present ? "true" : "false") << ", \"rowCount\": " << tools.row_count
        << ", \"succeededCount\": " << tools.succeeded_count << ", \"pendingCount\": " << tools.pending_count
        << ", \"catalogChangedTextCount\": " << tools.catalog_changed_text_count
        << ", \"placementUnverifiedTextCount\": " << tools.placement_unverified_text_count << ",\n"
        << "    \"byToolName\": "; write_count_map(out, tools.by_tool_name); out << ",\n"
        << "    \"errorCodeCounts\": "; write_count_map(out, tools.error_code_counts); out << "\n  },\n"
        << "  \"actionAudit\": {\n"
        << "    \"present\": " << (actions.present ? "true" : "false") << ", \"rowCount\": " << actions.row_count << ",\n"
        << "    \"n04Funnel\": {\"engineAccepted\":" << actions.n04_engine_accepted
        << ",\"stateChanged\":" << actions.n04_state_changed
        << ",\"targetOutcomeReached\":" << actions.n04_target_outcome_reached
        << ",\"playerAckVerified\":" << actions.n04_player_ack_verified << "},\n"
        << "    \"byOutcome\": "; write_count_map(out, actions.by_outcome); out << ",\n"
        << "    \"byPhaseKind\": "; write_count_map(out, actions.by_phase_kind); out << ",\n"
        << "    \"bySeat\": "; write_count_map(out, actions.by_seat); out << ",\n"
        << "    \"byActionType\": "; write_count_map(out, actions.by_action_type); out << ",\n"
        << "    \"byOrderType\": "; write_count_map(out, actions.by_order_type); out << ",\n"
        << "    \"byCurrency\": "; write_count_map(out, actions.by_currency); out << ",\n"
        << "    \"byActionOrderCurrency\": "; write_count_map(out, actions.by_action_order_currency); out << "\n  },\n"
        << "  \"turnMetrics\": {\n"
        << "    \"present\": " << (metrics.present ? "true" : "false") << ", \"rowCount\": " << metrics.row_count << ", \"turns\": [";
    std::size_t ti = 0;
    for (std::int64_t t : metrics.turns) { if (ti++ > 0) out << ","; out << t; }
    out << "],\n    \"eraTransitionCount\": " << metrics.era_transition_count
        << ", \"factionTransitionCount\": " << metrics.faction_transition_count << ",\n"
        << "    \"eraDeltasBySeat\": {";
    std::size_t si = 0;
    for (const auto& kv : metrics.obs_by_seat) {
        if (kv.second.empty()) continue;
        if (si++ > 0) out << ",";
        const SeatTurnObs& first = kv.second.front();
        const SeatTurnObs& last = kv.second.back();
        const bool has_both_era = first.has_era && last.has_era;
        const bool era_changed = has_both_era && (first.era != last.era);
        const bool faction_changed = (!first.faction.empty() && !last.faction.empty() && first.faction != last.faction);
        out << json_quote(std::to_string(kv.first)) << ":{\"startTurn\":" << first.turn << ",\"endTurn\":" << last.turn
            << ",\"startEra\":" << (first.has_era ? std::to_string(first.era) : "null")
            << ",\"endEra\":" << (last.has_era ? std::to_string(last.era) : "null")
            << ",\"eraDelta\":" << (has_both_era ? std::to_string(last.era - first.era) : "null")
            << ",\"eraChanged\":" << (era_changed ? "true" : "false")
            << ",\"startFaction\":" << json_quote(first.faction) << ",\"endFaction\":" << json_quote(last.faction)
            << ",\"factionChanged\":" << (faction_changed ? "true" : "false")
            << ",\"startFame\":" << (first.has_fame ? json_quote(first.fame) : "null")
            << ",\"endFame\":" << (last.has_fame ? json_quote(last.fame) : "null") << "}";
    }
    out << "}\n  },\n  \"failureCount\": " << failures.size() << ",\n  \"failures\": [";
    for (std::size_t i = 0; i < failures.size(); ++i) {
        if (i > 0) out << ",";
        out << "{\"code\":" << json_quote(failures[i].code) << ",\"detail\":" << json_quote(failures[i].detail) << "}";
    }
    out << "]\n}\n";
}

struct ScopedTempDir {
    fs::path path;
    explicit ScopedTempDir(const std::string& tag) {
        const auto now = std::chrono::steady_clock::now().time_since_epoch().count();
#ifdef _WIN32
        const unsigned long pid = static_cast<unsigned long>(GetCurrentProcessId());
#else
        const unsigned long pid = static_cast<unsigned long>(getpid());
#endif
        path = fs::temp_directory_path() /
               ("native_arena_cli_sum_" + tag + "_" + std::to_string(pid) + "_" + std::to_string(now));
        std::error_code ec;
        fs::create_directories(path, ec);
    }
    ~ScopedTempDir() {
        std::error_code ec;
        fs::remove_all(path, ec);
    }
};

void write_text(const fs::path& p, const std::string& body) {
    std::error_code ec;
    fs::create_directories(p.parent_path(), ec);
    std::ofstream out(p, std::ios::binary | std::ios::trunc);
    out.write(body.data(), static_cast<std::streamsize>(body.size()));
}

bool check_st(bool cond, const std::string& label, int& passed, int& failed) {
    if (cond) {
        ++passed;
        std::cout << "[PASS] " << label << "\n";
        return true;
    }
    ++failed;
    std::cout << "[FAIL] " << label << "\n";
    return false;
}

}  // namespace

int run_summarize_to_stream(const std::string& run_dir, std::ostream& out_json) {
    const fs::path root = utf8_to_path_portable(run_dir);
    ToolCallsSummary tools;
    ActionAuditBreakdown actions;
    TurnMetricsSummary metrics;
    std::vector<AuditExtraFailure> failures;

    std::error_code ec;
    const fs::file_status st = fs::symlink_status(root, ec);
    std::int64_t http200_count = 0; ParseStats ps;
    if (ec || fs::is_symlink(st) || !fs::is_directory(st)) {
        failures.push_back(AuditExtraFailure{"RUN_DIR_INVALID", "run directory missing, unreadable, or symlink"});
        write_summary_json(out_json, run_dir, false, tools, actions, metrics, http200_count, ps, failures);
        return 1;
    }

    const fs::path tool_path = root / "tool_calls.jsonl";
    const fs::path action_path = root / "action_audit.jsonl";
    const fs::path metric_path = root / "turn_metrics.jsonl";

    std::error_code ec1, ec2, ec3;
    const bool has_tool = fs::exists(fs::symlink_status(tool_path, ec1));
    const bool has_action = fs::exists(fs::symlink_status(action_path, ec2));
    const bool has_metric = fs::exists(fs::symlink_status(metric_path, ec3));
    if (!has_tool && !has_action) failures.push_back(AuditExtraFailure{"NO_RUN_JOURNALS", "neither tool_calls.jsonl nor action_audit.jsonl found"});
    std::vector<JsonValue> aa_rows;
    bool aa_loaded = false;
    if (has_tool) { std::vector<JsonValue> rows; if (parse_jsonl_strict_file(tool_path, "TOOL_CALLS", rows, failures)) summarize_tool_calls(rows, tools); }
    if (has_action && parse_jsonl_strict_file(action_path, "ACTION_AUDIT", aa_rows, failures)) { aa_loaded = true; summarize_action_audit(aa_rows, actions); }
    if (has_metric) { std::vector<JsonValue> rows; if (parse_jsonl_strict_file(metric_path, "TURN_METRICS", rows, failures)) summarize_turn_metrics(rows, metrics, failures); }

    std::set<std::int64_t> invalid_batch_seqs;
    collect_invalid_tool_batch_seqs(root, aa_rows, aa_loaded, invalid_batch_seqs);
    scan_llm_calls_summary_stats(root, http200_count, ps, &invalid_batch_seqs);
    const bool passed = failures.empty();
    write_summary_json(out_json, run_dir, passed, tools, actions, metrics, http200_count, ps, failures);
    return passed ? 0 : 1;
}

int cmd_summarize_run(const std::vector<std::string>& args) {
    if (args.size() != 1 || args[0].empty() || args[0][0] == '-') {
        std::cerr << "Usage: native_arena_cli summarize-run <run_dir>\n";
        return 2;
    }
    return run_summarize_to_stream(args[0], std::cout);
}

bool run_summarize_selftest(int& passed, int& failed) {
    ScopedTempDir tmp("r27");
    write_text(
        tmp.path / "tool_calls.jsonl",
        "{\"ToolName\":\"city_buyout\",\"Succeeded\":true,\"PendingVerification\":false,"
        "\"ErrorCode\":\"\",\"StateDiffSummary\":\"CatalogChanged before apply\"}\n"
        "{\"ToolName\":\"army_order\",\"Succeeded\":false,\"PendingVerification\":true,"
        "\"ErrorCode\":\"PlacementUnverified\",\"StateDiffSummary\":\"pending\"}\n");
    write_text(
        tmp.path / "action_audit.jsonl",
        "{\"EmpireIndex\":0,\"PhaseKind\":\"Interactive\",\"Outcome\":\"Applied\","
        "\"ActionType\":\"evolve_outpost_to_city\",\"OrderType\":\"OrderCreateSettlement\","
        "\"Parameters\":{\"currency\":\"Influence\"}}\n"
        "{\"EmpireIndex\":1,\"PhaseKind\":\"Interactive\",\"Outcome\":\"Applied\","
        "\"ActionType\":\"evolve_culture\",\"OrderType\":\"OrderPickNextEra\","
        "\"Parameters\":{}}\n"
        "{\"EmpireIndex\":2,\"PhaseKind\":\"Interactive\",\"Outcome\":\"Rejected\","
        "\"ActionType\":\"develop_deposit\",\"OrderType\":\"OrderDevelopDeposit\","
        "\"Parameters\":{\"currency\":\"Money\"}}\n");
    write_text(
        tmp.path / "turn_metrics.jsonl",
        "{\"Turn\":93,\"Empires\":["
        "{\"EmpireIndex\":0,\"EraIndex\":3,\"CurrentFactionName\":\"Medieval\",\"FameExact\":100.5},"
        "{\"EmpireIndex\":1,\"EraIndex\":3,\"CurrentFactionName\":\"Medieval\",\"FameExact\":80}]}\n"
        "{\"Turn\":94,\"Empires\":["
        "{\"EmpireIndex\":0,\"EraIndex\":4,\"CurrentFactionName\":\"EarlyModern\",\"FameExact\":155.25},"
        "{\"EmpireIndex\":1,\"EraIndex\":3,\"CurrentFactionName\":\"Medieval\",\"FameExact\":92}]}\n");

    std::ostringstream out;
    const int rc = run_summarize_to_stream(path_to_utf8_portable(tmp.path), out);
    const std::string body = out.str();
    const bool ok_main = check_st(
        rc == 0 &&
            body.find("\"catalogChangedTextCount\": 1") != std::string::npos &&
            body.find("\"placementUnverifiedTextCount\": 1") != std::string::npos &&
            body.find("\"evolve_outpost_to_city\":1") != std::string::npos &&
            body.find("\"evolve_culture\":1") != std::string::npos &&
            body.find("\"develop_deposit\":1") != std::string::npos &&
            body.find("\"evolve_outpost_to_city|OrderCreateSettlement|Influence\":1") != std::string::npos &&
            body.find("\"evolve_culture|OrderPickNextEra|(none)\":1") != std::string::npos &&
            body.find("\"develop_deposit|OrderDevelopDeposit|Money\":1") != std::string::npos &&
            body.find("\"eraTransitionCount\": 1") != std::string::npos &&
            body.find("\"factionTransitionCount\": 1") != std::string::npos &&
            body.find("\"eraDelta\":1,\"eraChanged\":true") != std::string::npos &&
            body.find("\"startFame\":\"100.5\",\"endFame\":\"155.25\"") != std::string::npos,
        "summarize-run R27 exact primary-key counts, separate tool tags, and era deltas", passed, failed);

    std::ostringstream miss_out;
    const int rc_miss = run_summarize_to_stream(path_to_utf8_portable(tmp.path / "missing"), miss_out);
    const bool ok_miss = check_st(
        rc_miss == 1 && miss_out.str().find("RUN_DIR_INVALID") != std::string::npos,
        "summarize-run fails closed on missing run directory", passed, failed);

    ScopedTempDir tmp_fol("r27_following");
    write_text(
        tmp_fol.path / "action_audit.jsonl",
        "{\"EmpireIndex\":1,\"PhaseKind\":\"Interactive\",\"Outcome\":\"Applied\","
        "\"ActionType\":\"evolve_culture\",\"OrderType\":\"OrderChangeFaction\",\"Parameters\":{}}\n");
    write_text(
        tmp_fol.path / "turn_metrics.jsonl",
        "{\"Turn\":94,\"Empires\":["
        "{\"EmpireIndex\":1,\"EraIndex\":3,\"CurrentFactionName\":\"FrankishKingdom\",\"FameExact\":200}],"
        "\"BeforeRelease\":{\"Turn\":94,\"Empires\":["
        "{\"EmpireIndex\":1,\"EraIndex\":3,\"CurrentFactionName\":\"FrankishKingdom\",\"FameExact\":205}]},"
        "\"Following\":{\"Turn\":95,\"Empires\":["
        "{\"EmpireIndex\":1,\"EraIndex\":4,\"CurrentFactionName\":\"MingChina\",\"FameExact\":250}]}}\n");
    std::ostringstream fol_out;
    const int rc_fol = run_summarize_to_stream(path_to_utf8_portable(tmp_fol.path), fol_out);
    const std::string fol_body = fol_out.str();
    const bool ok_fol = check_st(
        rc_fol == 0 &&
            fol_body.find("\"eraTransitionCount\": 1") != std::string::npos &&
            fol_body.find("\"factionTransitionCount\": 1") != std::string::npos &&
            fol_body.find("\"startEra\":3,\"endEra\":4,\"eraDelta\":1,\"eraChanged\":true") != std::string::npos &&
            fol_body.find("\"startFaction\":\"FrankishKingdom\",\"endFaction\":\"MingChina\",\"factionChanged\":true") != std::string::npos,
        "summarize-run SR04-P2-1 captures mid-turn Following era/faction transition", passed, failed);

    write_text(
        tmp_fol.path / "turn_metrics.jsonl",
        "{\"Turn\":94,\"Empires\":[{\"EmpireIndex\":1,\"EraIndex\":3,\"CurrentFactionName\":\"A\",\"FameExact\":10}]}\n"
        "{\"Turn\":94,\"Empires\":[{\"EmpireIndex\":1,\"EraIndex\":4,\"CurrentFactionName\":\"B\",\"FameExact\":12}]}\n");
    std::ostringstream conf_out;
    const int rc_conf = run_summarize_to_stream(path_to_utf8_portable(tmp_fol.path), conf_out);
    const bool ok_conf = check_st(
        rc_conf == 1 && conf_out.str().find("TURN_METRICS_CONFLICT") != std::string::npos,
        "summarize-run R27 rejects same_turn_conflict without monotonic frame", passed, failed);
    return ok_main && ok_miss && ok_fol && ok_conf;
}

}  // namespace native_arena
