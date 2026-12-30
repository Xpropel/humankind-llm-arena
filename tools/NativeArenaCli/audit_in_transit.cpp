#include "audit_in_transit.hpp"

#include "audit_deferred_settlement.hpp"
#include "audit_scoreboard_manifest.hpp"

#include <cctype>
#include <cstdint>
#include <limits>
#include <map>
#include <string>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

bool parse_strict_uint64_str(const std::string& s, std::uint64_t& out) {
    if (s.empty() || s.size() > 20) return false;
    std::uint64_t v = 0;
    for (char c : s) {
        if (!std::isdigit(static_cast<unsigned char>(c))) return false;
        const std::uint64_t d = static_cast<std::uint64_t>(c - '0');
        if (v > (std::numeric_limits<std::uint64_t>::max() - d) / 10) return false;
        v = v * 10 + d;
    }
    out = v;
    return true;
}

bool is_safe_action_view_rel_path(const std::string& rel) {
    const std::string prefix = "action_views/";
    if (rel.size() <= prefix.size() || rel.compare(0, prefix.size(), prefix) != 0) return false;
    if (rel.find('\\') != std::string::npos || rel.find(':') != std::string::npos) return false;
    if (rel.find('\0') != std::string::npos) return false;
    std::size_t pos = prefix.size();
    while (pos <= rel.size()) {
        const std::size_t slash = rel.find('/', pos);
        const std::string seg = (slash == std::string::npos) ? rel.substr(pos) : rel.substr(pos, slash - pos);
        if (seg.empty() || seg == "." || seg == "..") return false;
        if (slash == std::string::npos) break;
        pos = slash + 1;
    }
    return true;
}

bool read_safe_action_view_obj(const fs::path& run_dir,
                               const std::string& rel,
                               JsonValue& out_doc) {
    if (!is_safe_action_view_rel_path(rel)) return false;
    std::error_code ec;
    const fs::path av_dir = run_dir / "action_views";
    const fs::file_status dir_st = fs::symlink_status(av_dir, ec);
    if (ec || !fs::exists(dir_st) || fs::is_symlink(dir_st) || !fs::is_directory(dir_st)) return false;
    const fs::path full = run_dir / fs::path(rel);
    const fs::file_status st = fs::symlink_status(full, ec);
    if (ec || !fs::exists(st) || fs::is_symlink(st) || !fs::is_regular_file(st)) return false;
    const fs::path canon_dir = fs::weakly_canonical(av_dir, ec);
    if (ec) return false;
    const fs::path canon_file = fs::weakly_canonical(full, ec);
    if (ec) return false;
    const std::string dir_s = canon_dir.generic_string();
    const std::string file_s = canon_file.generic_string();
    if (file_s.size() <= dir_s.size() + 1 || file_s.compare(0, dir_s.size(), dir_s) != 0 || file_s[dir_s.size()] != '/') {
        return false;
    }
    std::string raw;
    std::vector<AuditExtraFailure> ignored;
    if (!read_utf8_no_bom_file(full, "AV", "AV", raw, ignored)) return false;
    std::string err;
    return parse_json_strict(raw, out_doc, err) && out_doc.is_object();
}

bool get_army_goto_state(const JsonValue& view_doc,
                         std::int64_t expected_seat,
                         std::int64_t expected_turn,
                         std::uint64_t army_guid,
                         bool& out_has_goto,
                         std::int64_t& out_dest_tile,
                         std::int64_t& out_dest_turn,
                         bool& out_has_dest_turn) {
    out_has_goto = false;
    out_dest_tile = 0;
    out_dest_turn = 0;
    out_has_dest_turn = false;
    const JsonValue* meta = view_doc.find("Meta");
    if (meta == nullptr || !meta->is_object()) return false;
    const JsonValue* m_seat = meta->find("EmpireIndex");
    const JsonValue* m_turn = meta->find("Turn");
    const JsonValue* m_frame = meta->find("SandboxFrame");
    if (m_seat == nullptr || !m_seat->is_int() || m_seat->int_val != expected_seat) return false;
    if (m_turn == nullptr || !m_turn->is_int() || m_turn->int_val != expected_turn) return false;
    if (m_frame == nullptr || !m_frame->is_int() || m_frame->int_val < 0) return false;

    const JsonValue* mil = view_doc.find("Military");
    if (mil == nullptr || !mil->is_object()) return false;
    const JsonValue* armies = mil->find("OwnArmies");
    if (armies == nullptr || !armies->is_array()) return false;
    const JsonValue* match = nullptr;
    for (const JsonValue& a : armies->arr_val) {
        if (!a.is_object()) continue;
        const JsonValue* g = a.find("ArmyGuid");
        if (g == nullptr || !g->is_int() || g->int_val <= 0) continue;
        if (static_cast<std::uint64_t>(g->int_val) == army_guid) {
            if (match != nullptr) return false;  // Duplicate ArmyGuid fails closed.
            match = &a;
        }
    }
    if (match == nullptr) return false;
    const JsonValue* cond = match->find("OwnCondition");
    if (cond == nullptr || !cond->is_object()) return false;
    const JsonValue* hg = cond->find("HasGoToAction");
    if (hg == nullptr || !hg->is_bool()) return false;
    out_has_goto = hg->bool_val;
    const JsonValue* dt = match->find("GoToDestinationTileIndex");
    if (dt != nullptr && dt->is_int() && dt->int_val >= 0) out_dest_tile = dt->int_val;
    else if (out_has_goto) return false;
    const JsonValue* dturn = match->find("GoToDestinationTurn");
    if (dturn != nullptr && dturn->is_int()) {
        out_has_dest_turn = true;
        out_dest_turn = dturn->int_val;
    }
    return true;
}

bool has_later_intervening_action(const std::vector<JsonValue>& aa_rows,
                                  std::size_t row_idx,
                                  std::int64_t seat,
                                  std::int64_t start_turn,
                                  std::uint64_t army_guid) {
    const std::string army_s = std::to_string(army_guid);
    for (std::size_t j = row_idx + 1; j < aa_rows.size(); ++j) {
        const JsonValue& r = aa_rows[j];
        const JsonValue* tn = r.find("Turn");
        const JsonValue* sn = r.find("EmpireIndex");
        if (tn == nullptr || !tn->is_int() || tn->int_val <= start_turn) continue;
        if (sn == nullptr || !sn->is_int() || sn->int_val != seat) continue;
        const JsonValue* ot = r.find("OrderType");
        const std::string ots = (ot != nullptr && ot->is_string()) ? ot->str_val : "";
        if (ots.rfind("OrderBattle", 0) == 0 || ots == "OrderJoinBattle" || ots == "OrderArmySettle") {
            return true;
        }
        const JsonValue* params = r.find("Parameters");
        if (params != nullptr && params->is_object()) {
            const JsonValue* ag = params->find("armyGuid");
            if (ag != nullptr && ag->is_string() && ag->str_val == army_s) return true;
        }
    }
    return false;
}

struct AvRef {
    std::int64_t seq = 0;
    std::int64_t frame = 0;
    std::string stage;
    std::string rel_path;
};

bool is_verified_in_transit_goto_and_settle(const fs::path& run_dir,
                                            const std::vector<JsonValue>& aa_rows,
                                            std::size_t row_idx,
                                            const std::vector<JsonValue>& av_index) {
    const JsonValue& row = aa_rows[row_idx];
    const JsonValue* ot = row.find("OrderType");
    const JsonValue* succ = row.find("Succeeded");
    const JsonValue* to_n = row.find("IsTimeout");
    const JsonValue* resp = row.find("OrderResponse");
    const JsonValue* post = row.find("PostOrderResponse");
    const JsonValue* prs = row.find("PathResultStatus");
    const JsonValue* aid = row.find("ActionId");
    const JsonValue* tn = row.find("Turn");
    const JsonValue* sn = row.find("EmpireIndex");
    const JsonValue* params = row.find("Parameters");
    if (ot == nullptr || !ot->is_string() || ot->str_val != "OrderGoToAndSettle") return false;
    if (succ == nullptr || !succ->is_bool() || !succ->bool_val) return false;
    if (to_n == nullptr || !to_n->is_bool() || to_n->bool_val) return false;
    if (resp == nullptr || !resp->is_string() || resp->str_val != "Valid") return false;
    if (post == nullptr || !post->is_string() || post->str_val != "Valid") return false;
    if (prs == nullptr || !prs->is_string() || prs->str_val != "Success") return false;
    if (aid == nullptr || !aid->is_string() || aid->str_val.empty()) return false;
    if (tn == nullptr || !tn->is_int() || tn->int_val < 0) return false;
    if (sn == nullptr || !sn->is_int() || sn->int_val < 0) return false;
    if (params == nullptr || !params->is_object()) return false;

    const JsonValue* ag_n = params->find("armyGuid");
    const JsonValue* ti_n = params->find("tileIndex");
    if (ag_n == nullptr || !ag_n->is_string() || ti_n == nullptr || !ti_n->is_string()) return false;
    std::uint64_t army_guid = 0;
    std::uint64_t target_tile_u = 0;
    if (!parse_strict_uint64_str(ag_n->str_val, army_guid) || army_guid == 0) return false;
    if (!parse_strict_uint64_str(ti_n->str_val, target_tile_u) ||
        target_tile_u > static_cast<std::uint64_t>(std::numeric_limits<std::int64_t>::max())) return false;
    const std::int64_t target_tile = static_cast<std::int64_t>(target_tile_u);

    bool has_pre = false;
    std::int64_t pre_frame = 0;
    bool has_post = false;
    AvRef best_post;
    std::map<std::int64_t, AvRef> latest_by_turn;

    for (const JsonValue& idx : av_index) {
        if (!idx.is_object()) continue;
        const JsonValue* it = idx.find("Turn");
        const JsonValue* is = idx.find("Seat");
        const JsonValue* iseq = idx.find("Seq");
        const JsonValue* ifr = idx.find("SandboxFrame");
        const JsonValue* ist = idx.find("Stage");
        const JsonValue* iaid = idx.find("ActionId");
        const JsonValue* irel = idx.find("RelativePath");
        if (it == nullptr || !it->is_int() || is == nullptr || !is->is_int()) continue;
        if (is->int_val != sn->int_val) continue;
        if (iseq == nullptr || !iseq->is_int() || ifr == nullptr || !ifr->is_int()) continue;
        if (irel == nullptr || !irel->is_string()) continue;

        const std::string stage = (ist != nullptr && ist->is_string()) ? ist->str_val : "";
        if (it->int_val > tn->int_val) {
            auto cur = latest_by_turn.find(it->int_val);
            if (cur == latest_by_turn.end() || iseq->int_val > cur->second.seq) {
                latest_by_turn[it->int_val] = {iseq->int_val, ifr->int_val, stage, irel->str_val};
            }
        }
        if (it->int_val != tn->int_val || iaid == nullptr || !iaid->is_string() || iaid->str_val != aid->str_val) {
            continue;
        }
        if (stage == "pre_action") {
            if (!has_pre || ifr->int_val < pre_frame) {
                has_pre = true;
                pre_frame = ifr->int_val;
            }
        } else if (stage == "post_verify" || stage == "post_settle") {
            if (!has_post || iseq->int_val > best_post.seq) {
                has_post = true;
                best_post = {iseq->int_val, ifr->int_val, stage, irel->str_val};
            }
        }
    }
    if (!has_post || (has_pre && best_post.frame < pre_frame)) return false;

    JsonValue post_doc;
    if (!read_safe_action_view_obj(run_dir, best_post.rel_path, post_doc)) return false;
    bool has_goto = false;
    std::int64_t dest_tile = 0;
    std::int64_t dest_turn = 0;
    bool has_dest_turn = false;
    if (!get_army_goto_state(post_doc, sn->int_val, tn->int_val, army_guid, has_goto, dest_tile, dest_turn, has_dest_turn)) {
        return false;
    }
    if (!has_goto || dest_tile != target_tile || !has_dest_turn || dest_turn < 1) return false;

    // Cross-turn stall guard: if the run outlived Turn + GoToDestinationTurn without intervening actions,
    // verify the army is not still stuck on the exact same pending GoTo order.
    const std::int64_t due_turn = tn->int_val + dest_turn;
    for (const auto& kv : latest_by_turn) {
        if (kv.first < due_turn) continue;
        if (has_later_intervening_action(aa_rows, row_idx, sn->int_val, tn->int_val, army_guid)) break;
        JsonValue later_doc;
        if (!read_safe_action_view_obj(run_dir, kv.second.rel_path, later_doc)) return false;
        bool l_goto = false;
        std::int64_t l_tile = 0;
        std::int64_t l_turn = 0;
        bool l_has_turn = false;
        if (get_army_goto_state(later_doc, sn->int_val, kv.first, army_guid, l_goto, l_tile, l_turn, l_has_turn) &&
            l_goto && l_tile == target_tile) {
            return false;
        }
    }
    return true;
}

void load_deferred_settled_map(const fs::path& run_dir,
                               const std::vector<JsonValue>& av_index,
                               bool has_av_index,
                               std::map<std::string, VerifiedDeferredSettlement>& out_map,
                               DeferredSettlementSummary& out_summary,
                               std::vector<AuditExtraFailure>& out_failures) {
    out_map.clear();
    out_summary = DeferredSettlementSummary{};
    std::error_code ec;
    const fs::path p = run_dir / "deferred_settlement_receipts.jsonl";
    if (!fs::exists(fs::symlink_status(p, ec))) return;

    std::string exp_gid;
    std::string exp_lid;
    const fs::path m_path = run_dir / "match_manifest.json";
    if (fs::exists(fs::symlink_status(m_path, ec))) {
        std::string mraw;
        std::vector<AuditExtraFailure> ignored;
        JsonValue mdoc;
        std::string merr;
        if (read_utf8_no_bom_file(m_path, "M", "M", mraw, ignored) && parse_json_strict(mraw, mdoc, merr) && mdoc.is_object()) {
            const JsonValue* g = mdoc.find("GameId");
            const JsonValue* l = mdoc.find("LastLoadId");
            if (g != nullptr && g->is_string()) exp_gid = g->str_val;
            if (l != nullptr && l->is_string()) exp_lid = l->str_val;
        }
    }
    bool has_max_turn = false;
    std::int64_t max_turn = 0;
    const fs::path tm_path = run_dir / "turn_metrics.jsonl";
    if (fs::exists(fs::symlink_status(tm_path, ec))) {
        std::vector<JsonValue> tm_rows;
        std::vector<AuditExtraFailure> ignored;
        if (parse_jsonl_strict_file(tm_path, "TM", tm_rows, ignored)) {
            for (const auto& r : tm_rows) {
                if (!r.is_object()) continue;
                const JsonValue* tn = r.find("Turn");
                if (tn != nullptr && tn->is_int() && (!has_max_turn || tn->int_val > max_turn)) {
                    has_max_turn = true;
                    max_turn = tn->int_val;
                }
                const JsonValue* fol = r.find("Following");
                if (fol != nullptr && fol->is_object()) {
                    const JsonValue* ft = fol->find("Turn");
                    if (ft != nullptr && ft->is_int() && (!has_max_turn || ft->int_val > max_turn)) {
                        has_max_turn = true;
                        max_turn = ft->int_val;
                    }
                }
            }
        }
    }
    std::map<std::string, VerifiedDeferredSettlement> verified;
    load_and_verify_deferred_settlements(run_dir, exp_gid, exp_lid, av_index, has_av_index,
                                         has_max_turn, max_turn, verified, out_summary, &out_failures);
    // Preserve D15 SettledObserved / SettlementGuid scoping in audit_in_transit.cpp.
    for (const auto& kv : verified) {
        const std::string* ot_ptr = &kv.second.order_type;
        struct OtWrap { const std::string& str_val; } ot_obj{*ot_ptr};
        const OtWrap* ot = &ot_obj;
        if (ot->str_val != "OrderArmySettle") continue;
        if (kv.second.status == "SettledObserved" && kv.second.settlement_guid > 0u) {
            out_map.emplace(kv.first, kv.second);
        }
    }
}

bool is_verified_deferred_settled(const JsonValue& row,
                                  const std::map<std::string, VerifiedDeferredSettlement>& settled_map) {
    const JsonValue* ot = row.find("OrderType");
    if (ot == nullptr || !ot->is_string() || ot->str_val != "OrderArmySettle") return false;
    return row_matches_verified_deferred(row, settled_map);
}

}  // namespace

void audit_classify_in_transit_pending(const fs::path& run_dir,
                                       const std::vector<JsonValue>& aa_rows,
                                       ActionAuditSummary& actions) {
    actions.verified_in_transit_count = 0;
    actions.verified_deferred_settled_count = 0;
    actions.unresolved_pending_count = actions.pending_order_count;
    actions.deferred_present = false;
    actions.deferred_opened_count = 0;
    actions.deferred_settled_count = 0;
    actions.deferred_unresolved_count = 0;
    actions.deferred_failures.clear();

    bool has_av_index = false;
    std::vector<JsonValue> av_index;
    std::error_code ec;
    const fs::path idx_path = run_dir / "action_view_index.jsonl";
    const fs::file_status idx_st = fs::symlink_status(idx_path, ec);
    if (!ec && fs::exists(idx_st) && !fs::is_symlink(idx_st) && fs::is_regular_file(idx_st)) {
        std::vector<AuditExtraFailure> ignored;
        has_av_index = parse_jsonl_strict_file(idx_path, "AV_INDEX", av_index, ignored);
    }

    std::map<std::string, VerifiedDeferredSettlement> deferred_settled;
    DeferredSettlementSummary ds;
    load_deferred_settled_map(run_dir, av_index, has_av_index, deferred_settled, ds, actions.deferred_failures);
    actions.deferred_present = ds.present;
    actions.deferred_opened_count = ds.opened_count;
    actions.deferred_settled_count = ds.settled_count;
    actions.deferred_unresolved_count = ds.unresolved_count;
    if (actions.pending_order_count == 0) return;
    if (!has_av_index && deferred_settled.empty()) return;

    std::size_t verified_transit = 0;
    std::size_t verified_deferred = 0;
    std::size_t unresolved = 0;
    for (std::size_t i = 0; i < aa_rows.size(); ++i) {
        const JsonValue* out_n = aa_rows[i].find("Outcome");
        if (out_n == nullptr || !out_n->is_string() || out_n->str_val != "PendingOrUnverified") continue;
        if (has_av_index && is_verified_in_transit_goto_and_settle(run_dir, aa_rows, i, av_index)) ++verified_transit;
        else if (is_verified_deferred_settled(aa_rows[i], deferred_settled)) ++verified_deferred;
        else ++unresolved;
    }
    actions.verified_in_transit_count = verified_transit;
    actions.verified_deferred_settled_count = verified_deferred;
    actions.unresolved_pending_count = unresolved;
}

}  // namespace native_arena
