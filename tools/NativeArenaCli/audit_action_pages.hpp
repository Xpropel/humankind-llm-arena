#pragma once

#include "audit_action_evidence.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "gzip_inflate.hpp"
#include "json_mini.hpp"
#include "secret_scan.hpp"
#include "sha256.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <initializer_list>
#include <map>
#include <set>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

namespace native_arena {
namespace action_pages {

namespace fs = std::filesystem;
constexpr std::int64_t max_bytes = 128 * 1024 * 1024;
constexpr std::int64_t storage_margin = 1024 * 1024;

inline bool absent(const fs::path& file) {
    std::error_code ec;
    const auto st = fs::symlink_status(file, ec);
    return st.type() == fs::file_type::not_found && (!ec || ec == std::errc::no_such_file_or_directory);
}

inline bool direct_entry(const fs::path& path, bool folder = false) {
    std::error_code ec;
    const auto st = fs::symlink_status(path, ec);
    if (ec || fs::is_symlink(st)) return false;
#ifdef _WIN32
    const auto attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0u) return false;
#endif
    return folder ? fs::is_directory(st) : fs::is_regular_file(st) && fs::hard_link_count(path, ec) == 1u && !ec;
}

inline bool directory(const fs::path& path) { return direct_entry(path, true); }

inline bool journal_clear(const fs::path& root) {
    return directory(root) && absent(root / "action_view_index.pending");
}

// An alias-only append changes the ledger without adding any physical file.
// Reject a moving journal rather than auditing a mixture of two snapshots.
struct Journal {
    // A zero-byte index is a distinct publication but contains no JSONL rows.
    bool physical = false;
    bool present = false;
    std::uintmax_t bytes = 0;
    fs::file_time_type written{};

    bool capture(const fs::path& root) {
        if (!journal_clear(root)) return false;
        const auto file = root / "action_view_index.jsonl";
        physical = !absent(file);
        present = false;
        bytes = 0;
        written = {};
        if (!physical) return true;
        if (!direct_entry(file)) return false;
        std::error_code ec;
        bytes = fs::file_size(file, ec);
        if (ec) return false;
        present = bytes != 0u;
        // A truncated index must not switch a bound settlement to the older
        // no-index fallback. Genuine no-index archives still follow that path.
        const auto receipts = root / "deferred_settlement_receipts.jsonl";
        if (!present && !absent(receipts) &&
            (!direct_entry(receipts) || fs::file_size(receipts, ec) != 0u || ec)) return false;
        written = fs::last_write_time(file, ec);
        return !ec;
    }

    bool stable(const fs::path& root, bool packed) const {
        Journal now;
        if (!now.capture(root) || now.physical != physical || now.present != present ||
            now.bytes != bytes || now.written != written) return false;
        return !packed || !present || packed_index_lines(root / "action_view_index.jsonl", bytes);
    }
};

// Exact duplicates are rejected by the JSON parser. Also refuse a differently
// spelled declaration that another consumer could treat as the same field.
inline bool exact_keys(const JsonValue& obj, std::initializer_list<std::string_view> keys) {
    if (!obj.is_object()) return false;
    const auto fold = [](char c) { return c >= 'A' && c <= 'Z' ? static_cast<char>(c + ('a' - 'A')) : c; };
    for (const auto& field : obj.obj_val) {
        const std::string_view name = field.first;
        const auto begin = name.find_first_not_of(" \t\r\n\f\v");
        if (begin == std::string_view::npos) return false;
        const auto end = name.find_last_not_of(" \t\r\n\f\v");
        const auto trimmed = name.substr(begin, end - begin + 1u);
        for (const auto key : keys) {
            if (name == key || trimmed.size() != key.size()) continue;
            std::size_t i = 0;
            while (i < key.size() && fold(trimmed[i]) == fold(key[i])) ++i;
            if (i == key.size()) return false;
        }
    }
    return true;
}

inline bool number(const JsonValue& obj, const char* key, std::int64_t& out) {
    const auto* v = obj.find(key);
    if (!v || !v->is_int() || v->int_val < 0) return false;
    out = v->int_val;
    return true;
}

inline bool text(const JsonValue& obj, const char* key, std::string& out) {
    const auto* v = obj.find(key);
    if (!v || !v->is_string() || v->str_val.find_first_not_of(" \t\r\n\f\v") == std::string::npos) return false;
    out = v->str_val;
    return true;
}

inline bool digest(const JsonValue& obj, const char* key, std::string& out) {
    if (!text(obj, key, out) || out.size() != 64u ||
        out.find_first_not_of("0123456789abcdefABCDEF") != std::string::npos) return false;
    out = to_lower_ascii(out);
    return true;
}

struct Scope {
    bool packed = false;
    bool legacy = false;
    std::string game;
    std::string load;
};

inline bool read_scope(const fs::path& root, Scope& scope) {
    scope = Scope{};
    const auto file = root / "match_manifest.json";
    const auto ref = root / "scenario_reference.json";
    const bool prepared = !absent(ref);
    if (prepared && !direct_entry(ref)) return false;
    if (absent(file)) return true;  // Legacy runs without action pages.
    JsonValue doc;
    std::string raw, err;
    std::vector<AuditExtraFailure> ignored;
    if (!direct_entry(file) || !read_utf8_no_bom_file(file, "M", "M", raw, ignored) ||
        !parse_json_strict(raw, doc, err) ||
        !exact_keys(doc, {"ActionViewEncoding", "GameId", "LastLoadId", "RedactedConfig"})) return false;
    const auto* config = doc.find("RedactedConfig");
    if (config && !config->is_null() && !exact_keys(*config, {"CompactActionViews"})) return false;
    const auto* request = config ? config->find("CompactActionViews") : nullptr;
    if (request && !request->is_bool()) return false;
    const auto* mode = doc.find("ActionViewEncoding");
    if (mode && !mode->is_null()) {
        if (!mode->is_string() || mode->str_val != "gzip1") return false;
        scope.packed = true;
    }
    if (scope.packed != (prepared && request && request->bool_val)) return false;
    scope.legacy = !request && !mode;
    const bool identified = text(doc, "GameId", scope.game) && text(doc, "LastLoadId", scope.load);
    if (!scope.packed) return true;
    JsonValue reference;
    std::string game, load;
    return identified && read_utf8_no_bom_file(ref, "REF", "REF", raw, ignored) &&
           parse_json_strict(raw, reference, err) && exact_keys(reference, {"GameId", "LoadId"}) &&
           text(reference, "GameId", game) && game == scope.game &&
           text(reference, "LoadId", load) && load == scope.load;
}

inline std::string padded(std::int64_t n) {
    std::string s = std::to_string(n);
    while (s.size() < 4u) s.insert(s.begin(), '0');
    return s;
}

struct Page {
    std::int64_t seq = 0, turn = 0, seat = 0, frame = 0, bytes = 0, stored_bytes = 0;
    std::string stage, relative, sha, stored_sha;
    bool alias = false;

    bool parse(const JsonValue& row, bool packed) {
        const auto* dedup = row.find("Deduplicated");
        if (!exact_keys(row, {"Seq", "Turn", "Seat", "SandboxFrame", "Stage", "RelativePath", "Deduplicated",
                              "Bytes", "Sha256", "StoredBytes", "StoredSha256", "ActionId"}) ||
            !dedup || !dedup->is_bool() || !number(row, "Seq", seq) || seq == 0 ||
            !number(row, "Turn", turn) || !number(row, "Seat", seat) || !number(row, "SandboxFrame", frame) ||
            turn > 2147483647 || seat > 2147483647 || frame > 2147483647 ||
            !number(row, "Bytes", bytes) || bytes == 0 || bytes > max_bytes || !digest(row, "Sha256", sha) ||
            !text(row, "RelativePath", relative) || !text(row, "Stage", stage) ||
            stage.find_first_not_of("abcdefghijklmnopqrstuvwxyz0123456789_") != std::string::npos) return false;
        alias = dedup->bool_val;
        if (packed) {
            if (!number(row, "StoredBytes", stored_bytes) || stored_bytes < 18 ||
                stored_bytes > bytes + storage_margin || !digest(row, "StoredSha256", stored_sha)) return false;
        } else {
            if (row.find("StoredBytes") || row.find("StoredSha256")) return false;
            stored_bytes = bytes;
        }
        // Alias paths are matched verbatim to an earlier canonical owner below.
        return alias || relative == "action_views/T" + padded(turn) + "_E" + std::to_string(seat) +
            "_seq" + padded(seq) + "_" + stage + (packed ? ".json.gz" : ".json");
    }

    bool follows(const Page& owner) const {
        return alias && !owner.alias && owner.seq < seq && relative == owner.relative &&
               turn == owner.turn && seat == owner.seat && frame == owner.frame &&
               bytes == owner.bytes && sha == owner.sha &&
               stored_bytes == owner.stored_bytes && stored_sha == owner.stored_sha;
    }

    std::string sibling(const std::string& slot) const {
        return "action_views/T" + padded(turn) + "_E" + std::to_string(seat) + "_seq" + slot + ".json";
    }
};

inline bool identity(const JsonValue& doc, const Scope& scope, const Page& page) {
    const auto* meta = doc.find("Meta");
    std::int64_t turn = 0, seat = 0, frame = 0;
    std::string game, load;
    return meta && exact_keys(doc, {"Meta"}) &&
           exact_keys(*meta, {"GameId", "LoadId", "Turn", "EmpireIndex", "SandboxFrame"}) &&
           number(*meta, "Turn", turn) && turn == page.turn &&
           number(*meta, "EmpireIndex", seat) && seat == page.seat &&
           number(*meta, "SandboxFrame", frame) && frame == page.frame &&
           text(*meta, "GameId", game) && game == scope.game && text(*meta, "LoadId", load) && load == scope.load;
}

// Keep only declarations here. Consumers select a ledger position, never an
// arbitrary path or a previously parsed document from a digest-only cache.
class Index {
    fs::path root_;
    Scope scope_;
    std::vector<Page> rows_;
    std::map<std::string, std::vector<std::size_t>> copies_;
    friend bool verify_archive(const fs::path&);

    bool bytes_of(const Page& page, std::string& raw) const {
        const auto dir = root_ / "action_views";
        const auto file = root_ / fs::path(page.relative);
        if (!journal_clear(root_) || !directory(dir) || !direct_entry(file)) return false;
        std::error_code ec;
        const auto root = fs::canonical(root_, ec);
        if (ec) return false;
        const auto real = fs::canonical(file, ec);
        if (ec || real != root / fs::path(page.relative)) return false;
        const auto size = fs::file_size(file, ec);
        if (ec || size != static_cast<std::uintmax_t>(page.stored_bytes)) return false;
        std::ifstream stream(file, std::ios::binary);
        if (!stream) return false;
        std::string stored(static_cast<std::size_t>(size), '\0');
        if (!stream.read(stored.data(), static_cast<std::streamsize>(size)) ||
            stream.peek() != std::char_traits<char>::eof() || stream.bad()) return false;
        std::string err;
        if (scope_.packed) {
            if (Sha256::hash_string(stored) != page.stored_sha ||
                stored.compare(0u, 4u, "\x1f\x8b\x08\x00", 4u) != 0 ||
                !inflate_single_action_gzip(stored, raw, err, static_cast<std::size_t>(page.bytes))) return false;
        } else {
            raw = std::move(stored);
        }
        return raw.size() == static_cast<std::size_t>(page.bytes) && Sha256::hash_string(raw) == page.sha &&
               !has_utf8_bom(raw) && is_valid_utf8(raw, err) && journal_clear(root_);
    }

public:
    bool bind(const fs::path& root, const std::vector<JsonValue>& rows) {
        rows_.clear();
        copies_.clear();
        if (!journal_clear(root) || !read_scope(root, scope_) ||
            (!rows.empty() && (scope_.game.empty() || scope_.load.empty()))) return false;
        std::vector<Page> pages(rows.size());
        std::vector<bool> seen(rows.size(), false);
        std::map<std::string, std::size_t> owners;
        std::set<std::string> paths;
        for (std::size_t i = 0; i < rows.size(); ++i) {
            auto& p = pages[i];
            if (!p.parse(rows[i], scope_.packed)) return false;
            if (static_cast<std::uint64_t>(p.seq) > rows.size()) {
                // A historical selection kept only the later settlement page.
                // It has no action binding and can never identify a transit order.
                if (!scope_.legacy || rows.size() != 1u || p.seq != 3 || p.alias || p.stage != "post_settle" ||
                    rows[i].find("ActionId") || !direct_entry(root / "deferred_settlement_receipts.jsonl") ||
                    !directory(root / "action_views") || !direct_entry(root / p.sibling("0001_pre_action")) ||
                    !direct_entry(root / p.sibling("0002_post_accept"))) return false;
            } else {
                const auto seq = static_cast<std::size_t>(p.seq - 1);
                if (seen[seq] || (scope_.packed && seq != i)) return false;
                seen[seq] = true;
            }
            if (p.alias) continue;
            if (!paths.insert(p.relative).second) return false;
            const auto entry = owners.emplace(p.sha, i);
            if (entry.second) continue;
            // Older plain archives may store duplicate physical observations.
            // Only the lowest sequence can supply a path to an alias.
            const auto first = entry.first->second;
            const auto& prior = pages[first];
            if (scope_.packed || prior.turn != p.turn || prior.seat != p.seat ||
                prior.frame != p.frame || prior.bytes != p.bytes) return false;
            auto& group = copies_[p.sha];
            if (group.empty()) group.push_back(first);
            group.push_back(i);
            if (p.seq < prior.seq) entry.first->second = i;
        }
        // Legacy deferred receipts can enumerate same-frame siblings in reverse.
        // Their unique sequence numbers still identify the earlier owner.
        for (const auto& p : pages) {
            if (!p.alias) continue;
            const auto it = owners.find(p.sha);
            if (it == owners.end() || !p.follows(pages[it->second])) return false;
        }
        rows_ = std::move(pages);
        root_ = root;
        return true;
    }

    bool packed() const { return scope_.packed; }
    const Page& at(std::size_t i) const { return rows_.at(i); }

    bool read(std::size_t i, JsonValue& doc) const {
        doc = JsonValue{};
        if (i >= rows_.size()) return false;
        // A selective receipt read cannot substitute a good copy for a damaged one.
        const auto copies = copies_.find(rows_[i].sha);
        if (copies != copies_.end()) {
            for (const auto j : copies->second) {
                if (rows_[j].relative == rows_[i].relative) continue;
                JsonValue sibling;
                if (!read_one(j, sibling)) return false;
            }
        }
        return read_one(i, doc);
    }

private:
    bool read_one(std::size_t i, JsonValue& doc) const {
        const auto& page = rows_[i];
        std::string raw, err;
        JsonValue parsed;
        if (!bytes_of(page, raw) || !parse_json_strict(raw, parsed, err) || !identity(parsed, scope_, page)) return false;
        doc = std::move(parsed);
        return true;
    }

public:
    // Two legacy settlement exports retained files outside the selected index.
    // Verify the original order and its independent evidence first. Never add
    // these siblings to the index, the observation cache or an action count.
    bool legacy_selection(const std::vector<JsonValue>& rows, const std::set<std::string>& extra) const {
        if (extra.empty()) return rows_.size() != 1u || rows_[0].seq == 1;
        if (!scope_.legacy || rows_.empty() || rows_.size() > 2u || rows.size() != rows_.size()) return false;
        const auto& p = rows_.front();
        if (p.alias || p.turn < 1) return false;
        const auto ledger = root_ / "deferred_settlement_receipts.jsonl";
        const auto audit = root_ / "action_audit.jsonl";
        std::vector<JsonValue> receipts, orders;
        std::vector<AuditExtraFailure> errors;
        if (!direct_entry(ledger) || !direct_entry(audit) ||
            !parse_jsonl_strict_file(ledger, "DS", receipts, errors) || receipts.size() != 2u ||
            !parse_jsonl_strict_file(audit, "AA", orders, errors)) return false;
        const auto& opened = receipts.front();
        const auto& closed = receipts.back();
        for (const auto& entry : receipts) {
            if (!exact_keys(entry, {"EventKind", "ActionId", "ActionAuditHash", "GameId", "LoadId", "Seat",
                                    "OriginTurn", "OriginPreSha256", "OriginPostSha256", "ObservedTurn",
                                    "ObservedFrame", "ObservedObsSeq", "ObservedBytes", "ObservedSha256",
                                    "ObservedRelativePath"})) return false;
        }
        const auto* relative = closed.find("ObservedRelativePath");
        const bool opening = rows.size() == 1u && p.seq == 1 && p.stage == "pre_action";
        if (opening) {
            // The only indexed page precedes the observation. The opening
            // below is the sole possible independent source for this frame.
            const auto turns = root_ / "turns";
            const auto turn = turns / ("turn_" + padded(p.turn));
            const auto seat = turn / ("empire_" + std::to_string(p.seat));
            std::string pre, post, observed;
            std::int64_t a = 0, b = 0, c = 0, frame = 0, bytes = 0;
            if (!directory(turns) || !directory(turn) || !directory(seat) ||
                !direct_entry(seat / "human_view.json.gz") || (relative && !relative->is_null()) ||
                !number(closed, "ObservedFrame", frame) || frame <= p.frame ||
                !number(opened, "OriginPreObsSeq", a) || a == 0 || !number(opened, "OriginPostObsSeq", b) ||
                !number(closed, "ObservedObsSeq", c) || b <= a || c <= b ||
                !number(closed, "ObservedBytes", bytes) || bytes == 0 || bytes > max_bytes ||
                !digest(opened, "OriginPreSha256", pre) || pre != p.sha ||
                !digest(opened, "OriginPostSha256", post) || post == pre ||
                !digest(closed, "ObservedSha256", observed)) return false;
            const auto matches = [&](const std::string& name, const std::string& hash) {
                std::uintmax_t count = 0;
                std::string actual, error;
                std::error_code ec;
                const auto file = root_ / name;
                const auto size = fs::file_size(file, ec);
                return !ec && size > 0u && size <= static_cast<std::uintmax_t>(max_bytes) &&
                       Sha256::hash_file(file, actual, count, error) && count == size && actual == hash;
            };
            const bool accept = extra.count(p.sibling("0002_post_accept")) == 1u;
            const auto second = p.sibling(accept ? "0002_post_accept" : "0002_post_verify");
            const auto third = p.sibling(accept ? "0003_post_verify" : "0003_post_settle");
            if (extra != std::set<std::string>{second, third} ||
                !matches(second, post) || !matches(third, observed)) return false;
        } else {
            // Older next-turn selections have no origin digests. The entity
            // must be in a retained page, never inferred from the missing slots.
            if (opened.find("OriginPreSha256") || opened.find("OriginPostSha256") || rows.front().find("ActionId"))
                return false;
            if (rows.size() == 1u) {
                if (p.seq != 3 || p.stage != "post_settle" || relative ||
                    extra != std::set<std::string>{p.sibling("0001_pre_action"), p.sibling("0002_post_accept")})
                    return false;
            } else {
                const auto& q = rows_.back();
                std::string observed;
                if (p.seq != 1 || p.stage != "pre_action" || q.seq != 2 || q.stage != "post_accept" || q.alias ||
                    q.turn != p.turn || q.seat != p.seat || q.frame != p.frame || rows.back().find("ActionId") ||
                    !relative || !relative->is_string() || relative->str_val != q.relative ||
                    !digest(closed, "ObservedSha256", observed) || observed != q.sha ||
                    extra != std::set<std::string>{p.sibling("0003_post_settle")}) return false;
            }
        }
        std::map<std::string, VerifiedDeferredSettlement> verified;
        DeferredSettlementSummary summary;
        load_and_verify_deferred_settlements(root_, scope_.game, scope_.load, rows, true, true, p.turn,
                                             verified, summary, &errors);
        if (!errors.empty() || verified.size() != 1u || summary.opened_count != 1 || summary.settled_count != 1)
            return false;
        const auto& site = verified.begin()->second;
        if (site.seat != p.seat || site.observed_turn != p.turn || site.order_type != "OrderArmySettle" ||
            site.origin_turn != (opening ? p.turn : p.turn - 1) || (!opening && site.observed_frame != p.frame))
            return false;
        unsigned int matching = 0;
        for (const auto& order : orders) {
            std::string hash, status;
            if (!digest(order, "Hash", hash) || hash != verified.begin()->first) continue;
            if (!row_matches_verified_deferred(order, verified) || !text(order, "Outcome", status) ||
                status != "PendingOrUnverified" || ++matching != 1u) return false;
        }
        return matching == 1u;
    }
};

// Full offline audit, independent of whether any action requires a pending
// classification. No unindexed file is ever used to establish a receipt.
inline bool verify_archive(const fs::path& root) {
    Journal journal;
    if (!journal.capture(root)) return false;
    const auto ledger = root / "action_view_index.jsonl";
    std::vector<JsonValue> rows;
    std::vector<AuditExtraFailure> ignored;
    if (journal.present && !parse_jsonl_strict_file(ledger, "AV_INDEX", rows, ignored)) return false;
    Index index;
    if (!index.bind(root, rows)) return false;
    const auto orders = root / "action_audit.jsonl";
    if (index.packed() && rows.empty() && !absent(orders) &&
        (!direct_entry(orders) || !permits_empty_action_index(orders))) return false;
    const auto dir = root / "action_views";
    if (absent(dir)) return rows.empty() && journal.stable(root, index.packed());
    if (!directory(dir)) return false;
    std::error_code ec;
    const auto canonical = fs::canonical(root, ec);
    if (ec) return false;
    const auto resolved_dir = fs::canonical(dir, ec);
    if (ec || resolved_dir != canonical / "action_views") return false;
    std::set<std::string> files, extra;
    for (std::size_t i = 0; i < rows.size(); ++i) {
        const auto& page = index.at(i);
        if (page.alias) continue;
        JsonValue doc;
        if (!index.read_one(i, doc)) return false;  // Each physical file is visited once here.
        files.insert(page.relative);
    }
    fs::directory_iterator it(dir, ec), end;
    for (; !ec && it != end; it.increment(ec)) {
        if (!direct_entry(it->path())) return false;
        const auto name = it->path().filename();
        const auto rel = "action_views/" + path_to_utf8_portable(name);
        if (files.erase(rel) != 0u) continue;
        if (index.packed() || rows.empty() || name.extension() != ".json" ||
            !extra.insert(rel).second || extra.size() > 2u) return false;
    }
    return !ec && files.empty() && index.legacy_selection(rows, extra) && journal.stable(root, index.packed());
}
}  // namespace action_pages
}  // namespace native_arena
