#include "audit_deferred_views.hpp"

#include "audit_scoreboard_manifest.hpp"
#include "gzip_inflate.hpp"
#include "secret_scan.hpp"
#include "sha256.hpp"

#include <cctype>
#include <limits>

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr std::size_t kMaxViewBytes = 128u * 1024u * 1024u;

bool is_safe_av_rel(const std::string& rel) {
    const std::string prefix = "action_views/";
    if (rel.size() <= prefix.size() || rel.compare(0u, prefix.size(), prefix) != 0) return false;
    if (rel.find('\\') != std::string::npos || rel.find(':') != std::string::npos ||
        rel.find('\0') != std::string::npos) {
        return false;
    }
    std::size_t pos = prefix.size();
    while (pos <= rel.size()) {
        const std::size_t slash = rel.find('/', pos);
        const std::string seg = (slash == std::string::npos) ? rel.substr(pos) : rel.substr(pos, slash - pos);
        if (seg.empty() || seg == "." || seg == "..") return false;
        if (slash == std::string::npos) break;
        pos = slash + 1u;
    }
    return true;
}

std::string pad4(std::int64_t t) {
    std::string s = std::to_string(t);
    while (s.size() < 4u) s.insert(s.begin(), '0');
    return s;
}

void extract_obs_seq(const JsonValue& meta, bool& has_out, std::int64_t& out) {
    has_out = false;
    out = 0;
    const JsonValue* os = meta.find("ObservationSequence");
    if (os != nullptr && os->is_int() && os->int_val > 0) {
        has_out = true;
        out = os->int_val;
        return;
    }
    const JsonValue* sos = meta.find("SeatObservationSequence");
    if (sos != nullptr && sos->is_int() && sos->int_val > 0) {
        has_out = true;
        out = sos->int_val;
    }
}

void parse_view_settlements(const JsonValue& doc,
                            std::int64_t seat,
                            std::int64_t turn,
                            std::int64_t frame,
                            const std::string& sha_lower,
                            const std::string& rel_path,
                            std::size_t raw_bytes,
                            CachedView& out) {
    out.meta_ok = false;
    out.sha256_lower = sha_lower;
    out.rel_path = rel_path;
    out.bytes = raw_bytes;
    out.has_obs_seq = false;
    out.obs_seq = 0;
    out.settlements.clear();
    const JsonValue* meta = doc.find("Meta");
    if (meta == nullptr || !meta->is_object()) return;
    const JsonValue* m_seat = meta->find("EmpireIndex");
    const JsonValue* m_turn = meta->find("Turn");
    const JsonValue* m_frame = meta->find("SandboxFrame");
    const JsonValue* m_gid = meta->find("GameId");
    const JsonValue* m_lid = meta->find("LoadId");
    if (m_seat == nullptr || !m_seat->is_int() || m_seat->int_val != seat) return;
    if (m_turn == nullptr || !m_turn->is_int() || m_turn->int_val != turn) return;
    if (m_frame == nullptr || !m_frame->is_int() || m_frame->int_val != frame) return;
    out.game_id = (m_gid != nullptr && m_gid->is_string()) ? m_gid->str_val : "";
    out.load_id = (m_lid != nullptr && m_lid->is_string()) ? m_lid->str_val : "";
    extract_obs_seq(*meta, out.has_obs_seq, out.obs_seq);
    out.meta_ok = true;
    const JsonValue* s_arr = doc.find("Settlements");
    if (s_arr == nullptr || !s_arr->is_array()) return;
    for (const auto& s : s_arr->arr_val) {
        if (!s.is_object()) continue;
        std::uint64_t sg = 0u;
        if (!get_pos_u64_ds(s.find("SettlementGuid"), sg)) continue;
        const JsonValue* ti = s.find("TileIndex");
        if (ti == nullptr || !ti->is_int() || ti->int_val < 0) continue;
        CachedSettlement cs;
        cs.guid = sg;
        cs.tile_index = ti->int_val;
        const JsonValue* mt = s.find("MainTerritoryIndex");
        if (mt != nullptr && mt->is_int() && mt->int_val >= 0) {
            cs.has_territory = true;
            cs.main_territory = mt->int_val;
        }
        const JsonValue* st = s.find("Status");
        cs.status = (st != nullptr && st->is_string()) ? st->str_val : "";
        out.settlements.push_back(std::move(cs));
    }
}

}  // namespace

bool is_non_empty_ds(const JsonValue* v) {
    if (v == nullptr || !v->is_string()) return false;
    for (char c : v->str_val) {
        if (!std::isspace(static_cast<unsigned char>(c))) return true;
    }
    return false;
}

bool is_hex64_ds(const std::string& s) {
    if (s.size() != 64u) return false;
    for (char c : s) {
        if (!std::isxdigit(static_cast<unsigned char>(c))) return false;
    }
    return true;
}

bool parse_u64_str_ds(const std::string& s, std::uint64_t& out) {
    if (s.empty() || s.size() > 20u) return false;
    std::uint64_t v = 0u;
    for (char c : s) {
        if (!std::isdigit(static_cast<unsigned char>(c))) return false;
        const std::uint64_t d = static_cast<std::uint64_t>(c - '0');
        if (v > (std::numeric_limits<std::uint64_t>::max() - d) / 10u) return false;
        v = v * 10u + d;
    }
    out = v;
    return true;
}

bool get_pos_u64_ds(const JsonValue* n, std::uint64_t& out) {
    if (n == nullptr || !n->is_int() || n->int_val <= 0) return false;
    out = static_cast<std::uint64_t>(n->int_val);
    return true;
}

void fail_deferred_ds(std::vector<AuditExtraFailure>* out_failures,
                      const std::string& code,
                      const std::string& detail) {
    if (out_failures != nullptr) out_failures->push_back({code, detail});
}

bool parse_opt_nonneg_int_ds(const JsonValue& obj, const char* key, bool& has_out, std::int64_t& out) {
    has_out = false;
    out = 0;
    const JsonValue* n = obj.find(key);
    if (n == nullptr || n->is_null()) return true;
    if (!n->is_int() || n->int_val < 0) return false;
    has_out = true;
    out = n->int_val;
    return true;
}

bool parse_opt_pos_int_ds(const JsonValue& obj, const char* key, bool& has_out, std::int64_t& out) {
    has_out = false;
    out = 0;
    const JsonValue* n = obj.find(key);
    if (n == nullptr || n->is_null()) return true;
    if (!n->is_int() || n->int_val <= 0) return false;
    has_out = true;
    out = n->int_val;
    return true;
}

bool parse_opt_hex64_ds(const JsonValue& obj, const char* key, bool& has_out, std::string& out_lower) {
    has_out = false;
    out_lower.clear();
    const JsonValue* n = obj.find(key);
    if (n == nullptr || n->is_null()) return true;
    if (!n->is_string() || !is_hex64_ds(n->str_val)) return false;
    has_out = true;
    out_lower = to_lower_ascii(n->str_val);
    return true;
}

const CachedViewSet& load_independent_views_ds(const fs::path& run_dir,
                                               const std::vector<JsonValue>& av_index,
                                               bool has_av_index,
                                               const ViewKey& key,
                                               std::map<ViewKey, CachedViewSet>& cache) {
    const auto cit = cache.find(key);
    if (cit != cache.end()) return cit->second;
    CachedViewSet cvs;
    cvs.loaded = true;

    const fs::path hv_path = run_dir / "turns" / ("turn_" + pad4(key.turn)) /
                             ("empire_" + std::to_string(key.seat)) / "human_view.json.gz";
    std::string plain;
    std::string gz_err;
    if (inflate_gzip_file_no_symlink(hv_path, plain, gz_err, kMaxViewBytes)) {
        JsonValue doc;
        std::string jerr;
        if (parse_json_strict(plain, doc, jerr) && doc.is_object()) {
            CachedView cv;
            parse_view_settlements(doc, key.seat, key.turn, key.frame,
                                   to_lower_ascii(Sha256::hash_string(plain)), "", plain.size(), cv);
            if (cv.meta_ok) cvs.views.push_back(std::move(cv));
        }
    }

    // G08/F02: inspect ALL action_view_index.jsonl rows for (Seat, Turn, SandboxFrame);
    // missing or invalid Bytes/Sha256/body on ANY matching row sets integrity_mismatch.
    if (has_av_index) {
        for (const auto& idx : av_index) {
            if (!idx.is_object()) continue;
            const JsonValue* is = idx.find("Seat");
            const JsonValue* it = idx.find("Turn");
            const JsonValue* ifr = idx.find("SandboxFrame");
            const JsonValue* irel = idx.find("RelativePath");
            if (is == nullptr || !is->is_int() || is->int_val != key.seat ||
                it == nullptr || !it->is_int() || it->int_val != key.turn ||
                ifr == nullptr || !ifr->is_int() || ifr->int_val != key.frame) continue;
            const JsonValue* ibytes = idx.find("Bytes");
            const JsonValue* isha = idx.find("Sha256");
            if (irel == nullptr || !irel->is_string() || !is_safe_av_rel(irel->str_val) ||
                ibytes == nullptr || !ibytes->is_int() || ibytes->int_val <= 0 ||
                isha == nullptr || !isha->is_string() || !is_hex64_ds(isha->str_val)) {
                cvs.integrity_mismatch = true;
                continue;
            }
            std::string raw;
            std::vector<AuditExtraFailure> ignored;
            if (!read_utf8_no_bom_file(run_dir / utf8_to_path_portable(irel->str_val), "AV", "AV", raw, ignored)) {
                cvs.integrity_mismatch = true;
                continue;
            }
            const std::string got_sha = to_lower_ascii(Sha256::hash_string(raw));
            if (static_cast<std::size_t>(ibytes->int_val) != raw.size() ||
                to_lower_ascii(isha->str_val) != got_sha) {
                cvs.integrity_mismatch = true;
                continue;
            }
            JsonValue doc;
            std::string jerr;
            if (!parse_json_strict(raw, doc, jerr) || !doc.is_object()) {
                cvs.integrity_mismatch = true;
                continue;
            }
            CachedView cv;
            parse_view_settlements(doc, key.seat, key.turn, key.frame, got_sha, irel->str_val, raw.size(), cv);
            if (!cv.meta_ok) {
                cvs.integrity_mismatch = true;
                continue;
            }
            cvs.views.push_back(std::move(cv));
        }
    }
    return cache.emplace(key, std::move(cvs)).first->second;
}

bool verify_origin_view_binding_ds(const fs::path& run_dir,
                                   const std::vector<JsonValue>& av_index,
                                   const std::string& game_id,
                                   const std::string& load_id,
                                   std::int64_t seat,
                                   std::int64_t origin_turn,
                                   bool has_frame,
                                   std::int64_t frame,
                                   bool has_obs_seq,
                                   std::int64_t obs_seq,
                                   const std::string& sha_lower,
                                   bool require_indexed,
                                   std::string& out_err) {
    bool found = false;
    for (const auto& idx : av_index) {
        if (!idx.is_object()) continue;
        const JsonValue* isha = idx.find("Sha256");
        const JsonValue* is = idx.find("Seat");
        const JsonValue* it = idx.find("Turn");
        if (isha == nullptr || !isha->is_string() || !is_hex64_ds(isha->str_val)) continue;
        if (to_lower_ascii(isha->str_val) != sha_lower) continue;
        if (is == nullptr || !is->is_int() || is->int_val != seat ||
            it == nullptr || !it->is_int() || it->int_val != origin_turn) continue;
        found = true;
        const JsonValue* irel = idx.find("RelativePath");
        const JsonValue* ibytes = idx.find("Bytes");
        if (irel == nullptr || !irel->is_string() || !is_safe_av_rel(irel->str_val) ||
            ibytes == nullptr || !ibytes->is_int() || ibytes->int_val <= 0) {
            out_err = "origin index row missing valid RelativePath/Bytes";
            return false;
        }
        std::string raw;
        std::vector<AuditExtraFailure> ignored;
        if (!read_utf8_no_bom_file(run_dir / utf8_to_path_portable(irel->str_val), "AV", "AV", raw, ignored) ||
            static_cast<std::size_t>(ibytes->int_val) != raw.size() ||
            to_lower_ascii(Sha256::hash_string(raw)) != sha_lower) {
            out_err = "origin action view failed disk Bytes/Sha256";
            return false;
        }
        JsonValue doc;
        std::string jerr;
        if (!parse_json_strict(raw, doc, jerr) || !doc.is_object()) {
            out_err = "origin action view JSON invalid";
            return false;
        }
        const JsonValue* meta = doc.find("Meta");
        if (meta == nullptr || !meta->is_object()) {
            out_err = "origin action view Meta missing";
            return false;
        }
        const JsonValue* ms = meta->find("EmpireIndex");
        const JsonValue* mt = meta->find("Turn");
        const JsonValue* mf = meta->find("SandboxFrame");
        const JsonValue* mg = meta->find("GameId");
        const JsonValue* ml = meta->find("LoadId");
        if (ms == nullptr || !ms->is_int() || ms->int_val != seat ||
            mt == nullptr || !mt->is_int() || mt->int_val != origin_turn ||
            mg == nullptr || !mg->is_string() || mg->str_val != game_id ||
            ml == nullptr || !ml->is_string() || ml->str_val != load_id) {
            out_err = "origin action view Meta identity mismatch";
            return false;
        }
        if (has_frame && (mf == nullptr || !mf->is_int() || mf->int_val != frame)) {
            out_err = "origin action view SandboxFrame mismatch";
            return false;
        }
        if (has_obs_seq) {
            bool m_has_os = false;
            std::int64_t m_os = 0;
            extract_obs_seq(*meta, m_has_os, m_os);
            if (!m_has_os || m_os != obs_seq) {
                out_err = "origin action view ObservationSequence mismatch";
                return false;
            }
        }
    }
    if (!found && require_indexed) {
        out_err = "origin Sha256 not found in action_view_index.jsonl";
        return false;
    }
    return true;
}

bool match_tile_settlement_ds(const CachedView& cv,
                              std::int64_t tile_index,
                              std::uint64_t& out_guid,
                              std::int64_t& out_terr,
                              bool& out_has_terr,
                              std::string& out_status) {
    std::size_t hits = 0u;
    const CachedSettlement* matched = nullptr;
    for (const auto& s : cv.settlements) {
        if (s.tile_index == tile_index) {
            ++hits;
            matched = &s;
        }
    }
    if (hits != 1u || matched == nullptr) {
        out_guid = 0u;
        out_terr = 0;
        out_has_terr = false;
        out_status.clear();
        return hits == 0u;
    }
    out_guid = matched->guid;
    out_terr = matched->main_territory;
    out_has_terr = matched->has_territory;
    out_status = matched->status;
    return true;
}

}  // namespace native_arena
