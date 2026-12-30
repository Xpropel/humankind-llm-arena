#include "audit_deferred_settlement.hpp"

#include "audit_deferred_views.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "secret_scan.hpp"

#include <limits>
#include <set>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

struct OpenedRecord {
    std::string action_id;
    std::string order_type;
    std::string game_id;
    std::string load_id;
    std::int64_t seat = 0;
    std::int64_t origin_turn = 0;
    bool has_origin_pre_frame = false;
    std::int64_t origin_pre_frame = 0;
    bool has_origin_pre_obs_seq = false;
    std::int64_t origin_pre_obs_seq = 0;
    bool has_origin_pre_sha = false;
    std::string origin_pre_sha;
    bool has_origin_post_frame = false;
    std::int64_t origin_post_frame = 0;
    bool has_origin_post_obs_seq = false;
    std::int64_t origin_post_obs_seq = 0;
    bool has_origin_post_sha = false;
    std::string origin_post_sha;
    std::uint64_t army_guid = 0u;
    std::int64_t tile_index = 0;
    bool has_territory = false;
    std::int64_t territory_index = 0;
    bool convert_into_city = false;
};

bool same_opened(const OpenedRecord& a, const OpenedRecord& b) {
    return a.action_id == b.action_id && a.order_type == b.order_type &&
           a.game_id == b.game_id && a.load_id == b.load_id &&
           a.seat == b.seat && a.origin_turn == b.origin_turn &&
           a.has_origin_pre_frame == b.has_origin_pre_frame && a.origin_pre_frame == b.origin_pre_frame &&
           a.has_origin_pre_obs_seq == b.has_origin_pre_obs_seq && a.origin_pre_obs_seq == b.origin_pre_obs_seq &&
           a.has_origin_pre_sha == b.has_origin_pre_sha && a.origin_pre_sha == b.origin_pre_sha &&
           a.has_origin_post_frame == b.has_origin_post_frame && a.origin_post_frame == b.origin_post_frame &&
           a.has_origin_post_obs_seq == b.has_origin_post_obs_seq && a.origin_post_obs_seq == b.origin_post_obs_seq &&
           a.has_origin_post_sha == b.has_origin_post_sha && a.origin_post_sha == b.origin_post_sha &&
           a.army_guid == b.army_guid && a.tile_index == b.tile_index &&
           a.has_territory == b.has_territory && a.territory_index == b.territory_index &&
           a.convert_into_city == b.convert_into_city;
}

bool same_resolved(const VerifiedDeferredSettlement& a, const VerifiedDeferredSettlement& b) {
    return a.status == b.status && a.observed_turn == b.observed_turn &&
           a.observed_frame == b.observed_frame && a.settlement_guid == b.settlement_guid &&
           a.settlement_status == b.settlement_status &&
           a.observed_territory_index == b.observed_territory_index &&
           a.convert_into_city == b.convert_into_city &&
           a.action_id == b.action_id && a.order_type == b.order_type &&
           a.game_id == b.game_id && a.load_id == b.load_id &&
           a.seat == b.seat && a.origin_turn == b.origin_turn &&
           a.army_guid == b.army_guid && a.tile_index == b.tile_index;
}

bool status_allowed_for_mode(const std::string& st, bool convert_into_city) {
    if (convert_into_city) return st == "City";
    return st == "BeingSettled" || st == "Camp" || st == "City";
}

bool check_resolved_origin_match(const JsonValue& r, const OpenedRecord& o, std::string& out_err) {
    bool h = false;
    std::int64_t iv = 0;
    std::string sv;
    if (!parse_opt_nonneg_int_ds(r, "OriginPreFrame", h, iv) || (h && (!o.has_origin_pre_frame || iv != o.origin_pre_frame))) {
        out_err = "Resolved OriginPreFrame disagrees with Opened";
        return false;
    }
    if (!parse_opt_pos_int_ds(r, "OriginPreObsSeq", h, iv) || (h && (!o.has_origin_pre_obs_seq || iv != o.origin_pre_obs_seq))) {
        out_err = "Resolved OriginPreObsSeq disagrees with Opened";
        return false;
    }
    if (!parse_opt_hex64_ds(r, "OriginPreSha256", h, sv) || (h && (!o.has_origin_pre_sha || sv != o.origin_pre_sha))) {
        out_err = "Resolved OriginPreSha256 disagrees with Opened";
        return false;
    }
    if (!parse_opt_nonneg_int_ds(r, "OriginPostFrame", h, iv) || (h && (!o.has_origin_post_frame || iv != o.origin_post_frame))) {
        out_err = "Resolved OriginPostFrame disagrees with Opened";
        return false;
    }
    if (!parse_opt_pos_int_ds(r, "OriginPostObsSeq", h, iv) || (h && (!o.has_origin_post_obs_seq || iv != o.origin_post_obs_seq))) {
        out_err = "Resolved OriginPostObsSeq disagrees with Opened";
        return false;
    }
    if (!parse_opt_hex64_ds(r, "OriginPostSha256", h, sv) || (h && (!o.has_origin_post_sha || sv != o.origin_post_sha))) {
        out_err = "Resolved OriginPostSha256 disagrees with Opened";
        return false;
    }
    return true;
}

}  // namespace

void load_and_verify_deferred_settlements(const fs::path& run_dir,
                                          const std::string& expected_game_id,
                                          const std::string& expected_load_id,
                                          const std::vector<JsonValue>& av_index,
                                          bool has_av_index,
                                          bool has_max_turn,
                                          std::int64_t max_allowed_turn,
                                          std::map<std::string, VerifiedDeferredSettlement>& out_settled_map,
                                          DeferredSettlementSummary& out_summary,
                                          std::vector<AuditExtraFailure>* out_failures) {
    out_settled_map.clear();
    out_summary = DeferredSettlementSummary{};
    std::error_code ec;
    const fs::path p = run_dir / "deferred_settlement_receipts.jsonl";
    const fs::file_status st = fs::symlink_status(p, ec);
    if (ec || !fs::exists(st)) return;
    if (fs::is_symlink(st) || !fs::is_regular_file(st)) {
        fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", "deferred_settlement_receipts.jsonl is symlink or non-file");
        return;
    }
    std::vector<JsonValue> rows;
    std::vector<AuditExtraFailure> parse_errs;
    if (!parse_jsonl_strict_file(p, "DEFERRED_SETTLEMENT", rows, parse_errs)) {
        for (const auto& e : parse_errs) fail_deferred_ds(out_failures, e.code, e.detail);
        return;
    }
    out_summary.present = true;

    std::map<std::string, OpenedRecord> opened;
    std::map<std::string, VerifiedDeferredSettlement> resolved;
    std::set<std::string> tainted;
    std::map<ViewKey, CachedViewSet> view_cache;

    for (std::size_t i = 0u; i < rows.size(); ++i) {
        const JsonValue& r = rows[i];
        const std::string loc = "deferred_settlement_receipts.jsonl:" + std::to_string(i + 1u);
        if (!r.is_object()) { fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " row must be an object"); continue; }
        const JsonValue* sc = r.find("Schema");
        if (sc == nullptr || !sc->is_int() || sc->int_val != 1) { fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " Schema must be 1"); continue; }
        const JsonValue* ek = r.find("EventKind");
        const JsonValue* h = r.find("ActionAuditHash");
        if (!is_non_empty_ds(ek) || !is_non_empty_ds(h) || !is_hex64_ds(h->str_val)) {
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid EventKind or ActionAuditHash");
            continue;
        }
        const std::string hkey = to_lower_ascii(h->str_val);
        const JsonValue* aid = r.find("ActionId");
        const JsonValue* ot = r.find("OrderType");
        const JsonValue* gid = r.find("GameId");
        const JsonValue* lid = r.find("LoadId");
        const JsonValue* sn = r.find("Seat");
        const JsonValue* tn = r.find("OriginTurn");
        const JsonValue* ti = r.find("TileIndex");
        const JsonValue* cic = r.find("ConvertIntoCity");
        std::uint64_t ag = 0u;
        const bool ot_ok = is_non_empty_ds(ot) && (ot->str_val == "OrderArmySettle" || ot->str_val == "OrderArmyConvertToCity");
        if (!is_non_empty_ds(aid) || !ot_ok || !is_non_empty_ds(gid) || !is_non_empty_ds(lid) ||
            sn == nullptr || !sn->is_int() || sn->int_val < 0 ||
            tn == nullptr || !tn->is_int() || tn->int_val < 0 ||
            ti == nullptr || !ti->is_int() || ti->int_val < 0 ||
            cic == nullptr || !cic->is_bool() || !get_pos_u64_ds(r.find("ArmyGuid"), ag)) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " missing or invalid required receipt fields");
            continue;
        }
        if ((!expected_game_id.empty() && gid->str_val != expected_game_id) ||
            (!expected_load_id.empty() && lid->str_val != expected_load_id)) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " GameId/LoadId disagrees with manifest");
            continue;
        }

        if (ek->str_val == "Opened") {
            OpenedRecord rec;
            rec.action_id = aid->str_val; rec.order_type = ot->str_val;
            rec.game_id = gid->str_val; rec.load_id = lid->str_val;
            rec.seat = sn->int_val; rec.origin_turn = tn->int_val;
            rec.army_guid = ag; rec.tile_index = ti->int_val; rec.convert_into_city = cic->bool_val;
            if (!parse_opt_nonneg_int_ds(r, "OriginPreFrame", rec.has_origin_pre_frame, rec.origin_pre_frame) ||
                !parse_opt_pos_int_ds(r, "OriginPreObsSeq", rec.has_origin_pre_obs_seq, rec.origin_pre_obs_seq) ||
                !parse_opt_hex64_ds(r, "OriginPreSha256", rec.has_origin_pre_sha, rec.origin_pre_sha) ||
                !parse_opt_nonneg_int_ds(r, "OriginPostFrame", rec.has_origin_post_frame, rec.origin_post_frame) ||
                !parse_opt_pos_int_ds(r, "OriginPostObsSeq", rec.has_origin_post_obs_seq, rec.origin_post_obs_seq) ||
                !parse_opt_hex64_ds(r, "OriginPostSha256", rec.has_origin_post_sha, rec.origin_post_sha) ||
                (rec.has_origin_pre_obs_seq && rec.has_origin_post_obs_seq && rec.origin_post_obs_seq < rec.origin_pre_obs_seq)) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid Origin* binding fields");
                continue;
            }
            const JsonValue* terr = r.find("TerritoryIndex");
            if (terr != nullptr && terr->is_int() && terr->int_val >= 0) {
                rec.has_territory = true;
                rec.territory_index = terr->int_val;
            }
            const auto oit = opened.find(hkey);
            if (oit == opened.end()) opened.emplace(hkey, std::move(rec));
            else if (!same_opened(oit->second, rec)) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " conflicting duplicate Opened receipt");
            }
            continue;
        }

        if (ek->str_val != "Resolved") {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " unknown EventKind=" + ek->str_val);
            continue;
        }
        const auto oit = opened.find(hkey);
        if (oit == opened.end()) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " Resolved precedes or lacks matching Opened");
            continue;
        }
        const OpenedRecord& o = oit->second;
        if (o.action_id != aid->str_val || o.order_type != ot->str_val ||
            o.game_id != gid->str_val || o.load_id != lid->str_val ||
            o.seat != sn->int_val || o.origin_turn != tn->int_val ||
            o.army_guid != ag || o.tile_index != ti->int_val ||
            o.convert_into_city != cic->bool_val) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " Resolved identity disagrees with Opened");
            continue;
        }
        std::string orig_err;
        if (!check_resolved_origin_match(r, o, orig_err)) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " " + orig_err);
            continue;
        }
        const JsonValue* stat = r.find("Status");
        const JsonValue* ot_obs = r.find("ObservedTurn");
        const JsonValue* of_obs = r.find("ObservedFrame");
        if (!is_non_empty_ds(stat) || ot_obs == nullptr || !ot_obs->is_int() ||
            of_obs == nullptr || !of_obs->is_int() || of_obs->int_val < 0) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid Status/ObservedTurn/ObservedFrame");
            continue;
        }
        if (ot_obs->int_val < o.origin_turn || (has_max_turn && ot_obs->int_val > max_allowed_turn)) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " ObservedTurn out of bounds");
            continue;
        }
        if (ot_obs->int_val == o.origin_turn && o.has_origin_pre_frame && of_obs->int_val < o.origin_pre_frame) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " ObservedFrame precedes OriginPreFrame");
            continue;
        }
        if (ot_obs->int_val == o.origin_turn && o.has_origin_post_frame && of_obs->int_val <= o.origin_post_frame) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " ObservedFrame does not follow OriginPostFrame");
            continue;
        }

        VerifiedDeferredSettlement vds;
        vds.action_id = o.action_id; vds.order_type = o.order_type;
        vds.game_id = o.game_id; vds.load_id = o.load_id;
        vds.seat = o.seat; vds.origin_turn = o.origin_turn;
        vds.army_guid = o.army_guid; vds.tile_index = o.tile_index;
        vds.has_territory = o.has_territory; vds.territory_index = o.territory_index;
        vds.convert_into_city = o.convert_into_city;
        vds.status = stat->str_val; vds.observed_turn = ot_obs->int_val; vds.observed_frame = of_obs->int_val;

        if (vds.status == "SettledObserved") {
            std::uint64_t sg = 0u;
            const JsonValue* sst = r.find("SettlementStatus");
            const JsonValue* obs_terr = r.find("ObservedTerritoryIndex");
            if (!get_pos_u64_ds(r.find("SettlementGuid"), sg) || !is_non_empty_ds(sst) ||
                obs_terr == nullptr || !obs_terr->is_int() || obs_terr->int_val < 0 ||
                !status_allowed_for_mode(sst->str_val, o.convert_into_city) ||
                (o.has_territory && obs_terr->int_val != o.territory_index)) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid SettledObserved fields or status");
                continue;
            }
            vds.settlement_guid = sg; vds.settlement_status = sst->str_val; vds.observed_territory_index = obs_terr->int_val;

            const bool bound_schema = o.has_origin_pre_sha || o.has_origin_post_sha ||
                                      o.has_origin_pre_obs_seq || o.has_origin_post_obs_seq;
            const JsonValue* obs_seq_n = r.find("ObservedObsSeq");
            bool has_obs_seq = false;
            std::int64_t obs_seq = 0;
            if (obs_seq_n != nullptr) {
                if (!obs_seq_n->is_int() || obs_seq_n->int_val <= 0) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid or null ObservedObsSeq");
                    continue;
                }
                has_obs_seq = true;
                obs_seq = obs_seq_n->int_val;
            } else if (o.has_origin_pre_obs_seq || o.has_origin_post_obs_seq) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " missing ObservedObsSeq on bound receipt");
                continue;
            }
            if (has_obs_seq && ((o.has_origin_post_obs_seq && obs_seq <= o.origin_post_obs_seq) ||
                                (o.has_origin_pre_obs_seq && obs_seq < o.origin_pre_obs_seq))) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " ObservedObsSeq does not follow Origin*ObsSeq");
                continue;
            }

            const JsonValue* obs_sha_n = r.find("ObservedSha256");
            const JsonValue* obs_bytes_n = r.find("ObservedBytes");
            const JsonValue* obs_rel_n = r.find("ObservedRelativePath");
            bool has_bound_sha = false;
            std::string bound_sha;
            if (obs_sha_n != nullptr) {
                if (!is_non_empty_ds(obs_sha_n) || !is_hex64_ds(obs_sha_n->str_val)) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid ObservedSha256");
                    continue;
                }
                has_bound_sha = true;
                bound_sha = to_lower_ascii(obs_sha_n->str_val);
            } else if (bound_schema) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " missing ObservedSha256 on bound receipt");
                continue;
            }
            if (has_bound_sha && ((o.has_origin_pre_sha && bound_sha == o.origin_pre_sha) ||
                                  (o.has_origin_post_sha && bound_sha == o.origin_post_sha))) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " ObservedSha256 reuses OriginPre/PostSha256");
                continue;
            }
            bool has_bound_bytes = false;
            if (obs_bytes_n != nullptr) {
                if (!obs_bytes_n->is_int() || obs_bytes_n->int_val <= 0) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid ObservedBytes");
                    continue;
                }
                has_bound_bytes = true;
            } else if (bound_schema) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " missing ObservedBytes on bound receipt");
                continue;
            }
            std::string bound_rel;
            if (obs_rel_n != nullptr && !obs_rel_n->is_null()) {
                if (!obs_rel_n->is_string() || obs_rel_n->str_val.empty()) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " invalid ObservedRelativePath");
                    continue;
                }
                bound_rel = obs_rel_n->str_val;
            }

            if (has_av_index && o.has_origin_pre_sha) {
                std::string berr;
                if (!verify_origin_view_binding_ds(run_dir, av_index, o.game_id, o.load_id, o.seat, o.origin_turn,
                                                   o.has_origin_pre_frame, o.origin_pre_frame, o.has_origin_pre_obs_seq,
                                                   o.origin_pre_obs_seq, o.origin_pre_sha, true, berr)) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " " + berr);
                    continue;
                }
            }
            if (has_av_index && o.has_origin_post_sha) {
                std::string berr;
                if (!verify_origin_view_binding_ds(run_dir, av_index, o.game_id, o.load_id, o.seat, o.origin_turn,
                                                   o.has_origin_post_frame, o.origin_post_frame, o.has_origin_post_obs_seq,
                                                   o.origin_post_obs_seq, o.origin_post_sha, !bound_rel.empty(), berr)) {
                    tainted.insert(hkey);
                    fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " " + berr);
                    continue;
                }
            }

            const ViewKey vk{vds.seat, vds.observed_turn, vds.observed_frame};
            const CachedViewSet& cvs = load_independent_views_ds(run_dir, av_index, has_av_index, vk, view_cache);
            if (cvs.integrity_mismatch) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " candidate view failed Bytes/Sha256 or Meta");
                continue;
            }
            std::vector<const CachedView*> candidates;
            for (const auto& cv : cvs.views) {
                if (cv.game_id != vds.game_id || cv.load_id != vds.load_id) continue;
                if (has_bound_sha && cv.sha256_lower != bound_sha) continue;
                if (has_bound_bytes && cv.bytes != static_cast<std::size_t>(obs_bytes_n->int_val)) continue;
                if (!bound_rel.empty() && cv.rel_path != bound_rel) continue;
                if (has_obs_seq && (!cv.has_obs_seq || cv.obs_seq != obs_seq)) continue;
                candidates.push_back(&cv);
            }
            if (candidates.empty()) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISSING",
                                 loc + " no verified view for seat=" + std::to_string(vds.seat) +
                                     " T" + std::to_string(vds.observed_turn) + " F" + std::to_string(vds.observed_frame));
                continue;
            }
            bool all_ok = true;
            for (const CachedView* cv : candidates) {
                std::uint64_t mg = 0u; std::int64_t mt = 0; bool mht = false; std::string mst;
                if (!match_tile_settlement_ds(*cv, vds.tile_index, mg, mt, mht, mst) ||
                    mg != vds.settlement_guid || !mht || mt != vds.observed_territory_index || mst != vds.settlement_status) {
                    all_ok = false;
                    break;
                }
            }
            if (!all_ok) {
                tainted.insert(hkey);
                fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_VIEW_MISMATCH", loc + " SettledObserved disagrees or ambiguous same-frame views");
                continue;
            }
        } else if (vds.status != "UnsettledAtNextTurn" && vds.status != "Unresolved") {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " unknown Status=" + vds.status);
            continue;
        }

        const auto rit = resolved.find(hkey);
        if (rit == resolved.end()) resolved.emplace(hkey, std::move(vds));
        else if (!same_resolved(rit->second, vds)) {
            tainted.insert(hkey);
            fail_deferred_ds(out_failures, "DEFERRED_SETTLEMENT_CONFLICT", loc + " contradictory duplicate Resolved receipt");
        }
    }

    out_summary.opened_count = static_cast<std::int64_t>(opened.size());
    for (const auto& kv : resolved) {
        if (tainted.count(kv.first) != 0u) ++out_summary.unresolved_count;
        else if (kv.second.status == "SettledObserved") {
            ++out_summary.settled_count;
            out_settled_map.emplace(kv.first, kv.second);
        } else ++out_summary.unresolved_count;
    }
}

bool row_matches_verified_deferred(const JsonValue& row,
                                   const std::map<std::string, VerifiedDeferredSettlement>& settled_map) {
    if (settled_map.empty()) return false;
    const JsonValue* ot = row.find("OrderType");
    const JsonValue* aid = row.find("ActionId");
    const JsonValue* h = row.find("Hash");
    const JsonValue* tn = row.find("Turn");
    const JsonValue* sn = row.find("EmpireIndex");
    if (!is_non_empty_ds(ot) || !is_non_empty_ds(aid) || !is_non_empty_ds(h)) return false;
    if (tn == nullptr || !tn->is_int() || sn == nullptr || !sn->is_int()) return false;
    const auto it = settled_map.find(to_lower_ascii(h->str_val));
    if (it == settled_map.end()) return false;
    const VerifiedDeferredSettlement& e = it->second;
    if (e.order_type != ot->str_val || e.action_id != aid->str_val ||
        e.origin_turn != tn->int_val || e.seat != sn->int_val || e.settlement_guid == 0u) return false;
    const JsonValue* params = row.find("Parameters");
    if (params == nullptr || !params->is_object()) return false;
    const JsonValue* ag_n = params->find("armyGuid");
    const JsonValue* ti_n = params->find("tileIndex");
    std::uint64_t ag = 0u; std::uint64_t ti_u = 0u;
    if (ag_n == nullptr || !ag_n->is_string() || !parse_u64_str_ds(ag_n->str_val, ag) || ag != e.army_guid) return false;
    if (ti_n == nullptr || !ti_n->is_string() || !parse_u64_str_ds(ti_n->str_val, ti_u) ||
        ti_u > static_cast<std::uint64_t>(std::numeric_limits<std::int64_t>::max()) ||
        static_cast<std::int64_t>(ti_u) != e.tile_index) return false;
    return true;
}

}  // namespace native_arena
