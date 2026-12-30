#include "audit_readiness.hpp"

#include "audit_eliminations.hpp"

#include <algorithm>
#include <string>

namespace native_arena {
namespace {

bool is_valid_str(const JsonValue* node, const char* expected) {
    return node != nullptr && node->is_string() && node->str_val == expected;
}

struct RecoveryTupleKey {
    int seat = 0;
    std::int64_t turn = 0;
    std::string phase_kind;
    std::int64_t sub_phase_index = 0;

    bool operator<(const RecoveryTupleKey& other) const {
        if (seat != other.seat) return seat < other.seat;
        if (turn != other.turn) return turn < other.turn;
        if (phase_kind != other.phase_kind) return phase_kind < other.phase_kind;
        return sub_phase_index < other.sub_phase_index;
    }
};

struct RecoveryTupleState {
    bool pending_any_bad = false;
    bool pending_parse_fail = false;
    bool saw_http200_parse_fail = false;
};

void evaluate_chronological_recovery(const ParseStats& ps,
                                     const std::set<int>& required_seats,
                                     const std::set<std::int64_t>& ref_turns,
                                     const std::map<int, std::int64_t>& elim_from_turn,
                                     std::vector<int>& out_recovered_seats,
                                     std::vector<AuditExtraFailure>* out_unrecovered,
                                     bool require_recovery_phase = false,
                                     const std::set<std::int64_t>* invalid_tool_batch_seqs = nullptr) {
    out_recovered_seats.clear();
    std::vector<std::size_t> order(ps.recovery_rows.size());
    for (std::size_t i = 0; i < order.size(); ++i) order[i] = i;
    std::sort(order.begin(), order.end(), [&](std::size_t a, std::size_t b) {
        const ParseRecoveryRow& ra = ps.recovery_rows[a];
        const ParseRecoveryRow& rb = ps.recovery_rows[b];
        if (ra.has_seq != rb.has_seq) return ra.has_seq;
        if (ra.has_seq && ra.call_seq != rb.call_seq) return ra.call_seq < rb.call_seq;
        return ra.file_index < rb.file_index;
    });

    std::map<RecoveryTupleKey, RecoveryTupleState> states;
    std::map<RecoveryTupleKey, std::vector<std::size_t>> tuple_rows;
    std::map<int, bool> seat_saw_http200_parse_fail;
    std::set<RecoveryTupleKey> missing_phase_tuples;
    std::set<RecoveryTupleKey> tool_emitted_on_parse_fail;
    std::set<RecoveryTupleKey> seq_order_conflict;
    for (std::size_t idx : order) {
        const ParseRecoveryRow& r = ps.recovery_rows[idx];
        if (!r.has_turn) continue;
        RecoveryTupleKey key{r.seat, r.turn, r.phase_kind, r.sub_phase_index};
        tuple_rows[key].push_back(idx);
        RecoveryTupleState& st = states[key];
        const bool is_http200_parse_fail = r.http_200 && r.has_parse && !r.parse_ok;
        const bool is_clean_recovery = r.succeeded && r.http_200 && r.has_parse && r.parse_ok && r.stream_false;
        if (is_http200_parse_fail) {
            st.pending_any_bad = true;
            st.pending_parse_fail = true;
            st.saw_http200_parse_fail = true;
            seat_saw_http200_parse_fail[r.seat] = true;
            if (require_recovery_phase && !r.has_phase_kind) missing_phase_tuples.insert(key);
            const bool only_invalid_batch = r.has_seq && invalid_tool_batch_seqs != nullptr &&
                                            invalid_tool_batch_seqs->count(r.call_seq) > 0;
            if (!only_invalid_batch && (r.command_count > 0 || r.returned_tool_digest_count > 0)) {
                tool_emitted_on_parse_fail.insert(key);
            }
        } else if (!r.http_200 || !r.succeeded || !r.has_parse || !r.parse_ok || !r.stream_false) {
            st.pending_any_bad = true;
        } else if (is_clean_recovery) {
            if (require_recovery_phase && st.saw_http200_parse_fail && !r.has_phase_kind) missing_phase_tuples.insert(key);
            st.pending_any_bad = false;
            st.pending_parse_fail = false;
        }
    }

    for (const auto& kv : tuple_rows) {
        bool prev_ok = false;
        std::int64_t prev_round = 0;
        std::int64_t prev_seq = 0;
        for (std::size_t idx : kv.second) {
            const ParseRecoveryRow& r = ps.recovery_rows[idx];
            if (!r.has_seq || !r.has_round) continue;
            if (prev_ok && r.round < prev_round && r.call_seq > prev_seq) {
                seq_order_conflict.insert(kv.first);
            }
            prev_ok = true;
            prev_round = r.round;
            prev_seq = r.call_seq;
        }
    }

    std::set<int> blocked_seats;
    for (const auto& key : missing_phase_tuples) {
        blocked_seats.insert(key.seat);
        if (out_unrecovered != nullptr) {
            out_unrecovered->push_back({"STRICT_ADMISSION_RECOVERY_PHASE_MISSING",
                                        "T" + std::to_string(key.turn) + " seat=" + std::to_string(key.seat)});
        }
    }
    for (const auto& key : tool_emitted_on_parse_fail) {
        blocked_seats.insert(key.seat);
        if (out_unrecovered != nullptr) {
            out_unrecovered->push_back({"STRICT_ADMISSION_PARSE_FAIL_WITH_TOOLS",
                                        "T" + std::to_string(key.turn) + " seat=" + std::to_string(key.seat)});
        }
    }
    for (const auto& key : seq_order_conflict) {
        blocked_seats.insert(key.seat);
        if (out_unrecovered != nullptr) {
            out_unrecovered->push_back({"LLM_CALL_SEQUENCE_ORDER_CONFLICT",
                                        "T" + std::to_string(key.turn) + " seat=" + std::to_string(key.seat)});
        }
    }
    for (const auto& kv : states) {
        if (kv.second.pending_any_bad) blocked_seats.insert(kv.first.seat);
        if (kv.second.pending_parse_fail && out_unrecovered != nullptr) {
            out_unrecovered->push_back({
                "STRICT_ADMISSION_UNRECOVERED_PARSE_FAILURE",
                "T" + std::to_string(kv.first.turn) + " seat=" + std::to_string(kv.first.seat) +
                    " phase=" + kv.first.phase_kind + " sub=" + std::to_string(kv.first.sub_phase_index)
            });
        }
    }

    for (int seat : required_seats) {
        if (!seat_saw_http200_parse_fail[seat]) continue;
        if (blocked_seats.find(seat) != blocked_seats.end()) continue;
        bool all_turns_ok = true;
        for (std::int64_t t : ref_turns) {
            if (!is_seat_active_at_turn(seat, t, elim_from_turn)) continue;
            const auto tit = ps.turn_seat_ok.find(t);
            if (tit == ps.turn_seat_ok.end()) {
                all_turns_ok = false;
                break;
            }
            const auto sit = tit->second.find(seat);
            if (sit == tit->second.end() || sit->second == 0) {
                all_turns_ok = false;
                break;
            }
        }
        if (all_turns_ok) out_recovered_seats.push_back(seat);
    }
}

}  // namespace

void record_parse_row(const JsonValue& row,
                      int seat,
                      bool has_turn,
                      std::int64_t turn,
                      std::size_t file_index,
                      ParseStats& out_ps) {
    const JsonValue* ps = row.find("ParseSucceeded");
    if (ps == nullptr) ps = row.find("parseSucceeded");
    const bool has_parse = (ps != nullptr && ps->is_bool());
    const bool parse_ok = has_parse && ps->bool_val;
    if (!has_parse) {
        ++out_ps.missing_rows;
    } else {
        ++out_ps.field_seen;
        ++out_ps.seat_seen[seat];
        if (parse_ok) {
            ++out_ps.ok_count;
            ++out_ps.seat_ok[seat];
            if (has_turn) ++out_ps.turn_seat_ok[turn][seat];
        } else {
            ++out_ps.fail_count;
            ++out_ps.seat_fail[seat];
            if (has_turn) ++out_ps.turn_seat_fail[turn][seat];
        }
    }

    ParseRecoveryRow rec;
    rec.seat = seat;
    rec.has_turn = has_turn;
    rec.turn = has_turn ? turn : 0;
    const JsonValue* ph = row.find("PhaseKind");
    if (ph != nullptr && ph->is_string() && !ph->str_val.empty()) {
        rec.has_phase_kind = true;
        rec.phase_kind = ph->str_val;
    }
    const JsonValue* sp = row.find("SubPhaseIndex");
    if (sp != nullptr && sp->is_int()) rec.sub_phase_index = sp->int_val;
    const JsonValue* rd = row.find("Round");
    if (rd != nullptr && rd->is_int()) {
        rec.has_round = true;
        rec.round = rd->int_val;
    }
    const JsonValue* seq = row.find("CallSequence");
    if (seq != nullptr && seq->is_int() && seq->int_val >= 1) {
        rec.has_seq = true;
        rec.call_seq = seq->int_val;
    }
    const JsonValue* cc = row.find("CommandCount");
    if (cc != nullptr && cc->is_int() && cc->int_val > 0) rec.command_count = cc->int_val;
    const JsonValue* rtd = row.find("ReturnedToolDigests");
    if (rtd != nullptr && rtd->is_array()) rec.returned_tool_digest_count = rtd->arr_val.size();
    rec.file_index = file_index;
    const JsonValue* http = row.find("HttpStatusCode");
    rec.http_200 = (http != nullptr && http->is_int() && http->int_val == 200);
    const JsonValue* succ = row.find("Succeeded");
    rec.succeeded = (succ != nullptr && succ->is_bool() && succ->bool_val);
    rec.has_parse = has_parse;
    rec.parse_ok = parse_ok;
    const JsonValue* st = row.find("StreamRequested");
    rec.stream_false = (st != nullptr && st->is_bool() && !st->bool_val);
    out_ps.recovery_rows.push_back(std::move(rec));
}

bool evaluate_ready_row(const JsonValue& row,
                        bool strict_admission,
                        std::size_t line_num,
                        ActionAuditSummary& out_summary,
                        std::vector<AuditExtraFailure>& out_failures) {
    const JsonValue* at_node = row.find("ActionType");
    const JsonValue* ot_node = row.find("OrderType");
    const JsonValue* phase_node = row.find("PhaseKind");
    const JsonValue* turn_node = row.find("Turn");
    const JsonValue* seat_node = row.find("EmpireIndex");

    const std::string at = (at_node != nullptr && at_node->is_string()) ? at_node->str_val : "";
    const std::string ot = (ot_node != nullptr && ot_node->is_string()) ? ot_node->str_val : "";
    const std::string phase = (phase_node != nullptr && phase_node->is_string()) ? phase_node->str_val : "";

    const bool is_live_action = (at == "end_turn");
    const bool is_legacy_action = (at == "EndTurnReady");
    const bool is_live_order = (ot == "OrderEmpireReady");
    const bool is_legacy_order = (ot == "OrderEndTurn");
    const bool is_barrier = (phase == "BarrierRelease");
    const bool is_ready_row = is_live_action || is_legacy_action || is_live_order || is_legacy_order || is_barrier;
    if (!is_ready_row) return false;

    const bool is_live_pair = is_live_action && is_live_order;
    const bool is_legacy_pair = is_legacy_action && is_legacy_order;
    const std::string loc = "action_audit.jsonl:" + std::to_string(line_num);
    const JsonValue* succ = row.find("Succeeded");
    const JsonValue* outcome = row.find("Outcome");
    const JsonValue* resp = row.find("OrderResponse");
    const JsonValue* post = row.find("PostOrderResponse");
    const JsonValue* timeout_node = row.find("IsTimeout");

    const bool succ_ok = (succ != nullptr && succ->is_bool() && succ->bool_val);
    if (!strict_admission) {
        const bool outcome_ok = (outcome == nullptr) ||
                                (outcome->is_string() &&
                                 (outcome->str_val == "TurnControl" || outcome->str_val == "Applied" || outcome->str_val == "EndTurnReady"));
        const bool resp_ok = (resp == nullptr) ||
                             (resp->is_string() && resp->str_val != "Invalid" && resp->str_val != "Rejected");
        const bool post_ok = (post == nullptr) ||
                             (post->is_string() && post->str_val != "Invalid" && post->str_val != "Rejected");
        if (!succ_ok || !outcome_ok || !resp_ok || !post_ok) {
            ++out_summary.failed_ready_count;
        } else if (turn_node != nullptr && turn_node->is_int() && seat_node != nullptr && seat_node->is_int() &&
                   (phase.empty() || is_barrier)) {
            if (is_legacy_pair) ++out_summary.legacy_ready_count;
            ++out_summary.valid_ready_counts_by_turn_seat[turn_node->int_val][static_cast<int>(seat_node->int_val)];
        }
        return true;
    }

    ++out_summary.turn_control_rows;
    bool row_ok = true;
    if (!is_live_pair && !is_legacy_pair) {
        out_failures.push_back({"READY_PAIR_MISMATCH", loc + " ActionType=" + at + " OrderType=" + ot});
        row_ok = false;
    }
    if (!is_barrier) {
        out_failures.push_back({"READY_WRONG_PHASE", loc + " PhaseKind=" + phase});
        row_ok = false;
    }
    if (timeout_node == nullptr) {
        ++out_summary.ready_timeout_missing;
    } else if (!timeout_node->is_bool()) {
        ++out_summary.ready_timeout_invalid;
        out_failures.push_back({"READY_TIMEOUT_INVALID", loc});
        row_ok = false;
    } else {
        ++out_summary.ready_timeout_seen;
        if (timeout_node->bool_val) {
            out_failures.push_back({"READY_TIMEOUT", loc});
            row_ok = false;
        }
    }
    const bool outcome_ok = is_live_pair
                                ? is_valid_str(outcome, "TurnControl")
                                : (is_legacy_pair && outcome != nullptr && outcome->is_string() &&
                                   (outcome->str_val == "TurnControl" || outcome->str_val == "Applied" ||
                                    outcome->str_val == "EndTurnReady"));
    if (!outcome_ok && (is_live_pair || is_legacy_pair)) {
        out_failures.push_back({"READY_OUTCOME_INVALID", loc});
        row_ok = false;
    }
    if (!is_valid_str(resp, "Valid") || !is_valid_str(post, "Valid")) {
        out_failures.push_back({"READY_RESPONSE_NOT_VALID", loc});
        row_ok = false;
    }
    if (!succ_ok || !row_ok) {
        ++out_summary.failed_ready_count;
        return true;
    }
    if (turn_node != nullptr && turn_node->is_int() && seat_node != nullptr && seat_node->is_int()) {
        if (is_legacy_pair) ++out_summary.legacy_ready_count;
        ++out_summary.valid_ready_counts_by_turn_seat[turn_node->int_val][static_cast<int>(seat_node->int_val)];
    }
    return true;
}

void compute_recovered_parse_seats(const ParseStats& ps,
                                   const std::set<int>& required_seats,
                                   const std::set<std::int64_t>& ref_turns,
                                   const std::map<int, std::int64_t>& elim_from_turn,
                                   std::vector<int>& out_recovered_seats,
                                   const std::set<std::int64_t>* invalid_tool_batch_seqs) {
    evaluate_chronological_recovery(ps, required_seats, ref_turns, elim_from_turn, out_recovered_seats, nullptr, false, invalid_tool_batch_seqs);
}

void finalize_parse_checks(const ParseStats& ps,
                           const std::set<int>& required_seats,
                           const std::set<std::int64_t>& common_turns,
                           const std::map<int, std::int64_t>& elim_from_turn,
                           std::vector<int>& out_recovered_seats,
                           std::vector<AuditExtraFailure>& out_failures,
                           bool require_recovery_phase,
                           const std::set<std::int64_t>* invalid_tool_batch_seqs) {
    evaluate_chronological_recovery(ps, required_seats, common_turns, elim_from_turn, out_recovered_seats, &out_failures, require_recovery_phase, invalid_tool_batch_seqs);
    if (ps.field_seen == 0 || ps.missing_rows > 0) {
        out_failures.push_back({"STRICT_ADMISSION_PARSE_MISSING",
                                ps.field_seen == 0 ? "llm_calls.jsonl lacks ParseSucceeded field"
                                                   : "missingRows=" + std::to_string(ps.missing_rows)});
    }
    if (ps.field_seen > 0 && ps.ok_count == 0) {
        out_failures.push_back({"LLM_ALL_RESPONSES_UNPARSED", "all LLM rows reported ParseSucceeded=false"});
        return;
    }
    if (ps.field_seen == 0) return;
    for (int seat : required_seats) {
        const auto s_it = ps.seat_seen.find(seat);
        const auto o_it = ps.seat_ok.find(seat);
        if (s_it == ps.seat_seen.end() || s_it->second == 0) {
            out_failures.push_back({"STRICT_ADMISSION_PARSE_MISSING", "seat=" + std::to_string(seat)});
        } else if (o_it == ps.seat_ok.end() || o_it->second == 0) {
            out_failures.push_back({"LLM_ALL_RESPONSES_UNPARSED", "seat=" + std::to_string(seat)});
        }
    }
    for (std::int64_t t : common_turns) {
        const auto tit = ps.turn_seat_ok.find(t);
        for (int seat : active_seats_at_turn(required_seats, t, elim_from_turn)) {
            const bool ok = (tit != ps.turn_seat_ok.end()) &&
                            (tit->second.find(seat) != tit->second.end()) &&
                            (tit->second.at(seat) > 0);
            if (!ok) {
                out_failures.push_back({"STRICT_ADMISSION_PARSE_FAILED",
                                        "T" + std::to_string(t) + " seat=" + std::to_string(seat)});
            }
        }
    }
}

void scan_llm_calls_summary_stats(const std::filesystem::path& run_dir,
                                  std::int64_t& out_http200,
                                  ParseStats& out_ps,
                                  const std::set<std::int64_t>* invalid_tool_batch_seqs) {
    out_http200 = 0;
    out_ps = ParseStats{};
    const std::filesystem::path llm_path = run_dir / "llm_calls.jsonl";
    std::error_code ec;
    if (!std::filesystem::exists(llm_path, ec)) return;
    std::vector<JsonValue> rows;
    std::vector<AuditExtraFailure> ignored;
    if (!parse_jsonl_strict_file(llm_path, "LLM_CALLS", rows, ignored)) return;
    std::set<int> seats;
    std::set<std::int64_t> turns;
    for (std::size_t i = 0; i < rows.size(); ++i) {
        const auto& row = rows[i];
        if (!row.is_object()) continue;
        const JsonValue* h = row.find("HttpStatusCode");
        if (h != nullptr && h->is_int() && h->int_val == 200) ++out_http200;
        const JsonValue* s_node = row.find("EmpireIndex");
        const JsonValue* t_node = row.find("Turn");
        const bool has_s = (s_node != nullptr && s_node->is_int() && s_node->int_val >= 0);
        const bool has_t = (t_node != nullptr && t_node->is_int() && t_node->int_val >= 0);
        const int seat = has_s ? static_cast<int>(s_node->int_val) : 0;
        if (has_s) seats.insert(seat);
        if (has_t) turns.insert(t_node->int_val);
        record_parse_row(row, seat, has_t, has_t ? t_node->int_val : 0, i, out_ps);
    }
    compute_recovered_parse_seats(out_ps, seats, turns, {}, out_ps.recovered_seats, invalid_tool_batch_seqs);
}

}  // namespace native_arena
