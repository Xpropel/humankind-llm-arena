#pragma once

#include "audit_extras.hpp"
#include "json_mini.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <map>
#include <string>
#include <vector>

namespace native_arena {

struct CachedSettlement {
    std::uint64_t guid = 0u;
    std::int64_t tile_index = 0;
    std::int64_t main_territory = 0;
    bool has_territory = false;
    std::string status;
};

struct CachedView {
    bool meta_ok = false;
    std::string game_id;
    std::string load_id;
    std::string sha256_lower;
    std::string rel_path;
    std::size_t bytes = 0u;
    bool has_obs_seq = false;
    std::int64_t obs_seq = 0;
    std::vector<CachedSettlement> settlements;
};

struct CachedViewSet {
    bool loaded = false;
    bool integrity_mismatch = false;
    std::vector<CachedView> views;
};

struct ViewKey {
    std::int64_t seat = 0;
    std::int64_t turn = 0;
    std::int64_t frame = 0;
    bool operator<(const ViewKey& o) const {
        if (seat != o.seat) return seat < o.seat;
        if (turn != o.turn) return turn < o.turn;
        return frame < o.frame;
    }
};

bool is_non_empty_ds(const JsonValue* v);
bool is_hex64_ds(const std::string& s);
bool parse_u64_str_ds(const std::string& s, std::uint64_t& out);
bool get_pos_u64_ds(const JsonValue* n, std::uint64_t& out);
void fail_deferred_ds(std::vector<AuditExtraFailure>* out_failures,
                      const std::string& code,
                      const std::string& detail);

// Optional field parsers: return false ONLY when key exists with invalid non-null value.
bool parse_opt_nonneg_int_ds(const JsonValue& obj, const char* key, bool& has_out, std::int64_t& out);
bool parse_opt_pos_int_ds(const JsonValue& obj, const char* key, bool& has_out, std::int64_t& out);
bool parse_opt_hex64_ds(const JsonValue& obj, const char* key, bool& has_out, std::string& out_lower);

const CachedViewSet& load_independent_views_ds(const std::filesystem::path& run_dir,
                                               const std::vector<JsonValue>& av_index,
                                               bool has_av_index,
                                               const ViewKey& key,
                                               std::map<ViewKey, CachedViewSet>& cache);

// Checks an OriginPre/OriginPost binding against action_view_index.jsonl and disk.
// When require_indexed is false (gzip-only observation source), skips missing row only.
bool verify_origin_view_binding_ds(const std::filesystem::path& run_dir,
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
                                   std::string& out_err);

bool match_tile_settlement_ds(const CachedView& cv,
                              std::int64_t tile_index,
                              std::uint64_t& out_guid,
                              std::int64_t& out_terr,
                              bool& out_has_terr,
                              std::string& out_status);

}  // namespace native_arena
