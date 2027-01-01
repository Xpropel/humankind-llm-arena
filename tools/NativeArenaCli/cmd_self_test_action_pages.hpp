#pragma once

#include "audit_action_pages.hpp"
#include "audit_deferred_views.hpp"
#include "audit_in_transit.hpp"
#include "cmd_self_test_action_evidence.hpp"
#include "cmd_self_test_action_trees.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace native_arena {
namespace action_page_examples {

// One short, uncompressed DEFLATE block in a single RFC 1952 member. No
// compressor or pre-recorded game data is needed for these fixtures.
inline std::string member(const std::string& raw) {
    if (raw.empty() || raw.size() > 65535u) return {};
    std::string gz("\x1f\x8b\x08\0\0\0\0\0\0\xff\x01", 11u);
    auto append = [&](std::uint32_t n, unsigned int count) {
        for (unsigned int i = 0; i < count; ++i) {
            gz.push_back(static_cast<char>(n & 255u));
            n >>= 8u;
        }
    };
    const auto length = static_cast<std::uint32_t>(raw.size());
    append(length, 2u);
    append(length ^ 65535u, 2u);
    gz += raw;
    append(crc32_ieee(raw.data(), raw.size()), 4u);
    append(length, 4u);
    return gz;
}

inline JsonValue json(const std::string& value) {
    JsonValue doc;
    std::string error;
    if (!parse_json_strict(value, doc, error)) return {};
    return doc;
}

inline std::string view(int turn, int frame, int observation, bool active, bool site = false) {
    std::string value = "{\"Meta\":{\"GameId\":\"trial\",\"LoadId\":\"sample\",\"EmpireIndex\":1,\"Turn\":" +
        std::to_string(turn) + ",\"SandboxFrame\":" + std::to_string(frame) +
        ",\"SeatObservationSequence\":" + std::to_string(observation) + "},";
    value += "\"Military\":{\"OwnArmies\":[{\"ArmyGuid\":7,\"OwnCondition\":{\"HasGoToAction\":";
    value += active ? "true},\"GoToDestinationTileIndex\":6,\"GoToDestinationTurn\":1" : "false}";
    value += "}]},\"Settlements\":[";
    if (site) value += "{\"SettlementGuid\":9,\"TileIndex\":6,\"MainTerritoryIndex\":2,\"Status\":\"Camp\"}";
    return value + "],\"Example\":[1.00,1e-3,\"\\u03a9\"]}\r\n";
}

inline JsonValue row(int seq, int turn, int frame, const std::string& stage, const std::string& raw,
                     const std::string& disk, bool packed = true) {
    std::string path = "action_views/T" + action_pages::padded(turn) + "_E1_seq" +
        action_pages::padded(seq) + "_" + stage + (packed ? ".json.gz" : ".json");
    std::string value = "{\"ActionId\":\"example\",\"Seq\":" + std::to_string(seq) + ",\"Turn\":" +
        std::to_string(turn) + ",\"SandboxFrame\":" + std::to_string(frame) +
        ",\"Seat\":1,\"Deduplicated\":false,\"Stage\":" + json_quote(stage) +
        ",\"RelativePath\":" + json_quote(path) + ",\"Bytes\":" + std::to_string(raw.size()) +
        ",\"Sha256\":" + json_quote(Sha256::hash_string(raw));
    if (packed) {
        value += ",\"StoredBytes\":" + std::to_string(disk.size()) +
            ",\"StoredSha256\":" + json_quote(Sha256::hash_string(disk));
    }
    return json(value + "}");
}

inline JsonValue with(JsonValue value, const std::string& key, const std::string& literal) {
    if (literal.empty()) value.obj_val.erase(key);
    else value.obj_val[key] = json(literal);
    return value;
}

inline std::string lines(const std::vector<JsonValue>& rows) {
    std::string output;
    for (const auto& v : rows) output += serialize_json_canonical(v) + "\n";
    return output;
}

inline std::string name(const JsonValue& v) {
    const auto* path = v.find("RelativePath");
    return path && path->is_string() ? path->str_val : "invalid";
}

}  // namespace action_page_examples

// Called with cmd_self_test.cpp's private TempDirGuard, write_file and check.
template<class Write, class Check>
void run_action_page_selftest(const std::filesystem::path& base, Write write_file, Check check,
                             int& passed, int& failed) {
    namespace ex = action_page_examples;
    namespace ap = action_pages;
    namespace fs = std::filesystem;
    const auto root = base / "action_page_examples";
    auto expect = [&](bool ok, const std::string& label) { check(ok, "action pages: " + label, passed, failed); };
    const std::string old = "{\"GameId\":\"trial\",\"LastLoadId\":\"sample\"}";
    const auto mode = [&](const std::string& extra) { return old.substr(0u, old.size() - 1u) + "," + extra + "}"; };
    const std::string selection = "\"ActionViewEncoding\":\"gzip1\"";
    const std::string request = "\"RedactedConfig\":{\"CompactActionViews\":true}";
    const auto manifest = mode(selection + "," + request);
    const std::string reference = "{\"GameId\":\"trial\",\"LoadId\":\"sample\",\"Verified\":true}";
    const auto pre = ex::view(3, 9, 1, false), post = ex::view(3, 10, 2, true);
    const auto zpre = ex::member(pre), zpost = ex::member(post);
    const auto trees = root / "dynamic_pages";
    write_file(trees / "match_manifest.json", manifest);
    write_file(trees / "scenario_reference.json", reference);
    auto verify_tree = [&](const std::string& raw, const std::string& wire) {
        const auto entry = ex::row(1, 3, 9, "pre_action", raw, wire);
        write_file(trees / ex::name(entry), wire);
        write_file(trees / "action_view_index.jsonl", ex::lines({entry}));
        return ap::verify_archive(trees);
    };
    action_tree_tests::run(pre, ex::member, verify_tree, expect);
    const auto a = ex::row(1, 3, 9, "pre_action", pre, zpre);
    action_evidence_tests::run(root / "packed_evidence", old, manifest, reference, ex::name(a), zpre, ex::lines({a}), write_file, expect);
    const auto b = ex::row(2, 3, 10, "post_verify", post, zpost);
    const auto alias = ex::with(ex::with(ex::with(b, "Seq", "3"), "Stage", "\"post_settle\""),
                                "Deduplicated", "true");
    const auto march = ex::json(
        "{\"OrderType\":\"OrderGoToAndSettle\",\"Outcome\":\"PendingOrUnverified\",\"Succeeded\":true,"
        "\"IsTimeout\":false,\"OrderResponse\":\"Valid\",\"PostOrderResponse\":\"Valid\","
        "\"PathResultStatus\":\"Success\",\"Turn\":3,\"EmpireIndex\":1,\"ActionId\":\"example\","
        "\"Parameters\":{\"armyGuid\":\"7\",\"tileIndex\":\"6\"}}");
    auto result = [](const fs::path& dir, const JsonValue& order) {
        ActionAuditSummary summary;
        summary.pending_order_count = 1u;
        audit_classify_in_transit_pending(dir, {order}, summary);
        return summary;
    };
    auto moving = [&](const fs::path& dir, bool verified) {
        const auto summary = result(dir, march);
        return summary.pending_order_count == 1u && summary.verified_deferred_settled_count == 0u &&
               summary.verified_in_transit_count == (verified ? 1u : 0u) &&
               summary.unresolved_pending_count == (verified ? 0u : 1u);
    };
    const auto dir = root / "packed";
    write_file(dir / "match_manifest.json", manifest);
    expect(!ap::verify_archive(dir), "packed mode requires the prepared reference");
    write_file(dir / "scenario_reference.json", "{\"GameId\":\"trial\",\"LoadId\":\"other\"}");
    expect(!ap::verify_archive(dir), "wrong preparation load");
    write_file(dir / "scenario_reference.json", "{\"GameId\":\"other\",\"LoadId\":\"sample\"}");
    expect(!ap::verify_archive(dir), "wrong preparation game");
    write_file(dir / "scenario_reference.json", reference);
    expect(ap::verify_archive(dir), "no action slots published");
    ap::Journal absent_index;
    const bool absent = absent_index.capture(dir);
    write_file(dir / "action_view_index.jsonl", "");
    expect(absent && !absent_index.stable(dir, true), "absent and empty indexes are distinct");
    expect(ap::verify_archive(dir) && moving(dir, false), "empty index provides no transit evidence");
    for (const auto& invalid : {mode(request), mode(request + ",\"ActionViewEncoding\":null"),
                                mode(selection), mode(selection + ",\"RedactedConfig\":{}"),
                                mode(selection + ",\"RedactedConfig\":{\"CompactActionViews\":false}"),
                                mode(selection + ",\"RedactedConfig\":{\"CompactActionViews\":null}"),
                                mode(selection + ",\"RedactedConfig\":{\"CompactActionViews\":\"true\"}"),
                                mode(selection + ",\"RedactedConfig\":{\"compactActionViews\":true}"),
                                mode(selection + ",\"redactedConfig\":{\"CompactActionViews\":true}"),
                                mode(selection + "," + request + "," + request)}) {
        write_file(dir / "match_manifest.json", invalid);
        expect(!ap::verify_archive(dir) && moving(dir, false), "empty index cannot change the original selection");
    }
    write_file(dir / "match_manifest.json", old);
    expect(ap::verify_archive(dir), "old prepared recording without a request");
    write_file(dir / "match_manifest.json", mode("\"RedactedConfig\":{\"CompactActionViews\":false}"));
    expect(ap::verify_archive(dir), "explicit plain prepared recording");
    write_file(dir / "match_manifest.json", manifest);
    for (const auto* bad : {" \n", "invalid\n", "{", "{}\n"}) {
        write_file(dir / "action_view_index.jsonl", bad);
        expect(!ap::verify_archive(dir) && moving(dir, false), "nonempty journal cannot stand in for an empty index");
    }
    write_file(dir / "action_view_index.jsonl", "");
    write_file(dir / ex::name(a), zpre);
    write_file(dir / ex::name(b), zpost);
    expect(!ap::verify_archive(dir) && moving(dir, false), "unindexed files do not supply an observation");
    write_file(dir / "action_view_index.jsonl", ex::lines({a}) + serialize_json_canonical(b));
    expect(!ap::verify_archive(dir) && moving(dir, false), "incomplete compressed journal");
    write_file(dir / "action_view_index.jsonl", ex::lines({a, b}));
    ap::Journal previous;
    const bool captured = previous.capture(dir);
    write_file(dir / "action_view_index.jsonl", ex::lines({a, b, alias}));
    expect(captured && !previous.stable(dir, true), "alias-only append detected");
    expect(ap::verify_archive(dir) && moving(dir, true), "compressed transit with an earlier physical owner");
    std::string error;
    expect(verify_origin_view_binding_ds(dir, {a, b, alias}, "trial", "sample", 1, 3, true, 10, true, 2,
                                         Sha256::hash_string(post), true, error), "origin and sequence");
    expect(!verify_origin_view_binding_ds(dir, {a, b}, "trial", "sample", 1, 3, true, 10, true, 3,
                                          Sha256::hash_string(post), true, error), "wrong observation");
    expect(!verify_origin_view_binding_ds(dir, {a}, "trial", "sample", 1, 3, true, 10, true, 2,
                                          Sha256::hash_string(post), false, error), "packed origin cannot disappear");
    auto bound = [&](const std::vector<JsonValue>& rows) { ap::Index index; return index.bind(dir, rows); };
    const std::string wrong = json_quote(Sha256::hash_string("incorrect"));
    expect(!bound({a, alias, b}) && !bound({a, b, b}), "packed order and unique sequence");
    expect(!bound({a, b, ex::with(alias, "StoredBytes", "21")}) &&
           !bound({a, b, ex::with(alias, "StoredSha256", wrong)}), "alias storage");
    expect(!bound({a, b, ex::with(alias, "Bytes", "21")}) &&
           !bound({a, b, ex::with(alias, "Sha256", wrong)}), "alias original");
    expect(!bound({a, b, ex::with(alias, "SandboxFrame", "11")}) &&
           !bound({a, b, ex::with(alias, "Seat", "2")}) && !bound({a, b, ex::with(alias, "Turn", "4")}),
           "alias identity");
    expect(!bound({a, b, ex::with(alias, "RelativePath", json_quote(ex::name(a)))}) &&
           !bound({a, ex::with(b, "Deduplicated", "true")}), "owner required before reuse");
    expect(!bound({a, b, ex::row(3, 3, 10, "post_settle", post, zpost)}), "ambiguous physical owner");
    expect(!bound({ex::with(a, "Bytes", "134217729")}) && !bound({ex::with(a, "StoredBytes", "134217729")}) &&
           !bound({ex::with(a, "StoredBytes", std::to_string(pre.size() + 1048577u))}), "size ceilings");
    expect(!bound({ex::with(a, "StoredBytes", "\"44\"")}) && !bound({ex::with(a, "StoredSha256", "")}) &&
           !bound({ex::with(a, "Bytes", "1.0")}) && !bound({ex::with(a, "Sha256", "null")}), "typed seals");
    expect(!bound({ex::with(a, "storedbytes", "44")}) && !bound({ex::with(a, "RelativePath ", "\"alias\"")}),
           "ambiguous key spelling");
    expect(!bound({ex::with(a, "RelativePath", "\"action_views/../x.json.gz\"")}) &&
           !bound({ex::with(a, "RelativePath", "\"action_views/T0003_E1_seq0001_post_verify.json.gz\"")}) &&
           !bound({ex::with(a, "RelativePath", "\"action_views/T0003_E2_seq0001_pre_action.json.gz\"")}),
           "canonical owner path and stage");
    const auto uncompressed = ex::row(2, 3, 10, "post_verify", post, post, false);
    expect(!bound({a, uncompressed}), "no mixed formats");
    for (const auto& invalid : {old, mode("\"ActionViewEncoding\":null"), mode("\"ActionViewEncoding\":\"GZIP1\""),
                                 mode("\"ActionViewEncoding\":true"), mode("\"actionviewencoding\":\"gzip1\""),
                                 mode("\"ActionViewEncoding\":\"gzip1\",\"ActionViewEncoding\":\"gzip1\"")}) {
        write_file(dir / "match_manifest.json", invalid);
        expect(!ap::verify_archive(dir) && moving(dir, false), "missing, ambiguous or unsupported encoding");
    }
    write_file(dir / "match_manifest.json", manifest);
    auto corrupt = [&](const std::string& disk, const JsonValue& item, const std::string& label) {
        write_file(dir / ex::name(b), disk);
        write_file(dir / "action_view_index.jsonl", ex::lines({a, item}));
        expect(!ap::verify_archive(dir) && moving(dir, false), label);
    };
    corrupt(zpost, ex::with(b, "StoredSha256", wrong), "stored SHA");
    corrupt(zpost, ex::with(b, "StoredBytes", std::to_string(zpost.size() + 1u)), "stored length");
    corrupt(zpost, ex::with(b, "Sha256", wrong), "original SHA");
    corrupt(zpost, ex::with(b, "Bytes", std::to_string(post.size() - 1u)), "expansion limit");
    corrupt(zpost, ex::with(b, "Bytes", std::to_string(post.size() + 1u)), "original length");
    corrupt(zpost, ex::with(b, "SandboxFrame", "11"), "index and body frame mismatch");
    auto stream = [&](const std::string& disk, const std::string& label) {
        corrupt(disk, ex::row(2, 3, 10, "post_verify", post, disk), label);
    };
    auto bad_crc = zpost;
    bad_crc[bad_crc.size() - 8u] = static_cast<char>(bad_crc[bad_crc.size() - 8u] ^ 1);
    stream(bad_crc, "bad CRC with a valid stored digest");
    stream(zpost + ex::member("x"), "concatenation");
    stream(zpost + "x", "trailing byte");
    stream(zpost.substr(0u, zpost.size() - 1u), "truncated trailer");
    auto named = zpost;
    named[3] = '\x08';
    named.insert(10u, "x\0", 2u);
    stream(named, "optional header rejected");
    auto bad_body = [&](std::string raw, const std::string& label) {
        const auto disk = ex::member(raw);
        corrupt(disk, ex::row(2, 3, 10, "post_verify", raw, disk), label);
    };
    auto foreign = post;
    foreign.replace(foreign.find("sample"), 6u, "other");
    bad_body(foreign, "other load with fresh seals");
    bad_body("\xef\xbb\xbf" + post, "BOM");
    bad_body(post.substr(0u, 1u) + "\"Meta\":{}," + post.substr(1u), "duplicate key");
    write_file(dir / ex::name(b), zpost);
    write_file(dir / "action_view_index.jsonl", ex::lines({a, b}));
    for (bool stalled : {true, false}) {
        const auto later = ex::view(4, 12, 3, stalled);
        const auto disk = ex::member(later);
        const auto after = ex::row(3, 4, 12, "pre_action", later, disk);
        write_file(dir / ex::name(after), disk);
        write_file(dir / "action_view_index.jsonl", ex::lines({a, b, after}));
        expect(ap::verify_archive(dir) && moving(dir, !stalled), "cross-turn stall check");
        write_file(dir / "action_view_index.jsonl", ex::lines({a, b, ex::with(after, "StoredSha256", wrong)}));
        expect(!ap::verify_archive(dir) && moving(dir, false), "damaged later page");
    }
    write_file(dir / "action_view_index.jsonl", ex::lines({a, b}));
    expect(!ap::verify_archive(dir), "orphan after last referenced turn");
    write_file(dir / ex::name(uncompressed), post);
    write_file(dir / ex::name(b), "broken");
    expect(moving(dir, false), "no substitution by a plain sibling");

    const auto plain = root / "legacy";
    const auto legacy_pre = ex::row(1, 3, 9, "pre_action", pre, pre, false);
    write_file(plain / "match_manifest.json", old);
    write_file(plain / ex::name(legacy_pre), pre);
    write_file(plain / ex::name(uncompressed), post);
    write_file(plain / "action_view_index.jsonl", ex::lines({legacy_pre, uncompressed}));
    expect(ap::verify_archive(plain) && moving(plain, true), "legacy plain");
    write_file(plain / "match_manifest.json", mode(request));
    expect(ap::verify_archive(plain) && moving(plain, true), "ordinary recordings ignore the trial option");
    for (const auto& bad : {manifest, mode("\"ActionViewEncoding\":\"unknown\""), mode("\"actionviewencoding\":null")}) {
        write_file(plain / "match_manifest.json", bad);
        expect(!ap::verify_archive(plain) && moving(plain, false), "invalid mode cannot fall back to plain");
    }
    write_file(plain / "match_manifest.json", mode("\"ActionViewEncoding\":null"));
    expect(ap::verify_archive(plain) && moving(plain, true), "legacy explicit null");
    write_file(plain / "action_view_index.jsonl", ex::lines({legacy_pre, ex::with(uncompressed, "StoredBytes", "null")}));
    expect(!ap::verify_archive(plain) && moving(plain, false), "storage metadata forbidden on plain pages");
    write_file(plain / "action_view_index.jsonl", ex::lines({legacy_pre, uncompressed}));
    write_file(plain / "action_view_index.pending", "busy");
    expect(!ap::verify_archive(plain) && moving(plain, false), "incomplete journal");

    const auto copies = root / "plain_copies";
    const auto duplicate = ex::row(3, 3, 10, "post_settle", post, post, false);
    const auto reuse = ex::with(ex::with(uncompressed, "Seq", "4"), "Deduplicated", "true");
    const auto wrong_owner = ex::with(reuse, "RelativePath", json_quote(ex::name(duplicate)));
    const auto copy_index = copies / "action_view_index.jsonl";
    write_file(copies / "match_manifest.json", old);
    write_file(copies / ex::name(legacy_pre), pre);
    write_file(copies / ex::name(uncompressed), post);
    write_file(copy_index, ex::lines({legacy_pre, uncompressed, duplicate, reuse}));
    expect(!ap::verify_archive(copies) && moving(copies, false), "missing duplicate behind an alias");
    write_file(copies / ex::name(duplicate), post);
    expect(ap::verify_archive(copies) && moving(copies, true), "two plain files, one original owner");
    write_file(copies / "match_manifest.json", mode("\"ActionViewEncoding\":null"));
    write_file(copy_index, ex::lines({legacy_pre, duplicate, uncompressed, reuse}));
    expect(ap::verify_archive(copies) && moving(copies, true), "lowest sequence wins in reversed input");
    write_file(copy_index, ex::lines({legacy_pre, duplicate, uncompressed, wrong_owner}));
    expect(!ap::verify_archive(copies) && moving(copies, false), "an alias cannot use the later copy");
    write_file(copy_index, ex::lines({legacy_pre, uncompressed, ex::with(duplicate, "SandboxFrame", "11")}));
    expect(!ap::verify_archive(copies) && moving(copies, false), "a repeated digest cannot change frames");
    write_file(copy_index, ex::lines({legacy_pre, uncompressed, duplicate, reuse}));
    const auto changed = ex::view(3, 10, 9, true);
    write_file(copies / ex::name(duplicate), changed);
    expect(!ap::verify_archive(copies) && moving(copies, false), "same-size damage behind a valid alias");
    write_file(copies / ex::name(duplicate), post);
    write_file(copies / ex::name(uncompressed), changed);
    write_file(copy_index, ex::lines({legacy_pre, uncompressed, duplicate}));
    expect(!ap::verify_archive(copies) && moving(copies, false), "a good copy cannot replace the owner");
    write_file(copies / ex::name(uncompressed), post);
    expect(ap::verify_archive(copies) && moving(copies, true), "both physical copies verified without alias");
    write_file(copy_index, ex::lines({legacy_pre, ex::with(uncompressed, "SandboxFrame", "11"),
                                     ex::with(duplicate, "SandboxFrame", "11")}));
    expect(!ap::verify_archive(copies) && moving(copies, false), "matching declarations still require body identity");

    const auto disguised = root / "disguised";
    write_file(disguised / "match_manifest.json", old);
    write_file(disguised / ex::name(legacy_pre) / "inner.json", pre);
    write_file(disguised / "action_view_index.jsonl", ex::lines({legacy_pre}));
    expect(!ap::verify_archive(disguised), "directory cannot masquerade as a page");

    // Exercise both origin hashes, the retained site observation and the
    // independent opening fallback through the production pending classifier.
    const auto site = ex::view(3, 11, 3, false, true);
    const auto archive_hash = json_quote(Sha256::hash_string("synthetic order"));
    const auto order = ex::json("{\"OrderType\":\"OrderArmySettle\",\"Outcome\":\"PendingOrUnverified\","
        "\"Turn\":3,\"EmpireIndex\":1,\"ActionId\":\"example\",\"Parameters\":{\"armyGuid\":\"7\","
        "\"tileIndex\":\"6\"},\"Hash\":" + archive_hash + "}");
    for (bool packed : {false, true}) {
        const auto area = root / (packed ? "camp_packed" : "camp_plain");
        const auto first = packed ? a : legacy_pre;
        const auto second = packed ? b : uncompressed;
        const auto disk = packed ? ex::member(site) : site;
        const auto last = ex::row(3, 3, 11, "post_settle", site, disk, packed);
        write_file(area / "match_manifest.json", packed ? manifest : old);
        if (packed) write_file(area / "scenario_reference.json", reference);
        write_file(area / "action_audit.jsonl", ex::lines({order}));
        write_file(area / ex::name(first), packed ? zpre : pre);
        write_file(area / ex::name(second), packed ? zpost : post);
        write_file(area / ex::name(last), disk);
        const auto headers = "{\"Schema\":1,\"ActionId\":\"example\",\"ActionAuditHash\":" + archive_hash +
            ",\"OrderType\":\"OrderArmySettle\",\"GameId\":\"trial\",\"LoadId\":\"sample\",\"Seat\":1,"
            "\"OriginTurn\":3,\"ArmyGuid\":7,\"TileIndex\":6,\"ConvertIntoCity\":false,\"TerritoryIndex\":2,"
            "\"OriginPreFrame\":9,\"OriginPreObsSeq\":1,\"OriginPreSha256\":" + json_quote(Sha256::hash_string(pre)) +
            ",\"OriginPostFrame\":10,\"OriginPostObsSeq\":2,\"OriginPostSha256\":" + json_quote(Sha256::hash_string(post));
        const auto opened = ex::json(headers + ",\"EventKind\":\"Opened\",\"Status\":\"PendingNextTurn\"}");
        auto closed = ex::json(headers + ",\"EventKind\":\"Resolved\",\"Status\":\"SettledObserved\","
            "\"ObservedTurn\":3,\"ObservedFrame\":11,\"ObservedObsSeq\":3,\"ObservedTerritoryIndex\":2,"
            "\"SettlementGuid\":9,\"SettlementStatus\":\"Camp\",\"ObservedSha256\":" + json_quote(Sha256::hash_string(site)) +
            ",\"ObservedBytes\":" + std::to_string(site.size()) + ",\"ObservedRelativePath\":" + json_quote(ex::name(last)) + "}");
        const auto journal = area / "action_view_index.jsonl";
        const auto receipts = area / "deferred_settlement_receipts.jsonl";
        auto settled = [&](bool accepted) {
            const auto summary = result(area, order);
            return summary.pending_order_count == 1u && summary.verified_in_transit_count == 0u &&
                summary.verified_deferred_settled_count == (accepted ? 1u : 0u) &&
                summary.unresolved_pending_count == (accepted ? 0u : 1u) &&
                summary.deferred_settled_count == (accepted ? 1 : 0) && summary.deferred_failures.empty() == accepted;
        };
        write_file(journal, packed ? ex::lines({first, second, last}) : ex::lines({first, last, second}));
        write_file(receipts, ex::lines({opened, closed}));
        expect(ap::verify_archive(area) && settled(true), packed ? "packed settlement" : "legacy reversed enumeration");
        write_file(receipts, ex::lines({opened, ex::with(closed, "ObservedRelativePath", json_quote(ex::name(second)))}));
        expect(settled(false), "settlement cannot borrow the earlier path");
        closed = ex::with(closed, "ObservedRelativePath", "null");
        write_file(receipts, ex::lines({opened, closed}));
        write_file(area / "turns/turn_0003/empire_1/human_view.json.gz", ex::member(site));
        write_file(area / ex::name(last), "broken");
        expect(settled(false), "matching opening cannot hide a damaged indexed sibling");
        write_file(area / ex::name(last), disk);
        write_file(journal, ex::lines({first}));
        expect(settled(!packed) && ap::verify_archive(area) == !packed,
               packed ? "missing packed post origin" : "legacy independent opening");
        if (!packed) {
            write_file(receipts, "");
            expect(!ap::verify_archive(area), "an empty settlement ledger cannot excuse unindexed pages");
            write_file(receipts, ex::lines({opened}));
            expect(!ap::verify_archive(area), "an unclosed settlement cannot excuse unindexed pages");
            write_file(receipts, ex::lines({opened, closed}));
            write_file(area / "action_audit.jsonl", ex::lines({march}));
            expect(!ap::verify_archive(area), "an unrelated order cannot bind a settlement");
            write_file(area / "action_audit.jsonl", ex::lines({order}));
            write_file(area / ex::name(second), pre);
            expect(!ap::verify_archive(area), "unindexed sibling must match the original post digest");
            write_file(area / ex::name(second), post);
            write_file(area / "turns/turn_0003/empire_1/human_view.json.gz", ex::member(post));
            expect(!ap::verify_archive(area) && settled(false), "unindexed files cannot replace the opening");
            write_file(area / "turns/turn_0003/empire_1/human_view.json.gz", ex::member(site));
            expect(ap::verify_archive(area) && settled(true), "opening alone restores the existing settlement proof");
            write_file(area / ex::name(b), zpost);
            expect(!ap::verify_archive(area), "unindexed compressed file in legacy directory");
        }
    }

    // The earlier exporter did not attach action IDs to the index rows. The
    // retained slot can be different from the first physical file in the folder.
    auto legacy_row = [](int seq, int turn, int frame, const std::string& stage, const std::string& raw) {
        return ex::with(ex::row(seq, turn, frame, stage, raw, raw, false), "ActionId", "");
    };
    const auto base_receipt = ex::json("{\"Schema\":1,\"ActionId\":\"example\",\"ActionAuditHash\":" + archive_hash +
        ",\"OrderType\":\"OrderArmySettle\",\"GameId\":\"trial\",\"LoadId\":\"sample\",\"Seat\":1,"
        "\"OriginTurn\":3,\"ArmyGuid\":7,\"TileIndex\":6,\"ConvertIntoCity\":false,\"TerritoryIndex\":2}");
    auto opened = ex::with(ex::with(base_receipt, "EventKind", "\"Opened\""), "Status", "\"PendingNextTurn\"");
    auto closed = ex::with(ex::with(base_receipt, "EventKind", "\"Resolved\""), "Status", "\"SettledObserved\"");
    closed = ex::with(ex::with(closed, "SettlementGuid", "9"), "SettlementStatus", "\"Camp\"");
    closed = ex::with(closed, "ObservedTerritoryIndex", "2");
    auto setup = [&](const fs::path& area, const std::vector<JsonValue>& retained, const JsonValue& end_row) {
        write_file(area / "match_manifest.json", old);
        write_file(area / "scenario_reference.json", reference);
        write_file(area / "action_audit.jsonl", ex::lines({order}));
        write_file(area / "action_view_index.jsonl", ex::lines(retained));
        write_file(area / "deferred_settlement_receipts.jsonl", ex::lines({opened, end_row}));
    };
    auto proof = [&](const fs::path& area) {
        const auto summary = result(area, order);
        return ap::verify_archive(area) && summary.verified_in_transit_count == 0u &&
            summary.verified_deferred_settled_count == 1u && summary.deferred_failures.empty();
    };
    for (bool later : {false, true}) {
        const auto area = root / (later ? "later_page" : "bound_page");
        const auto original = ex::view(4, 12, 1, false);
        const auto accepted = ex::view(4, 12, 2, false, true);
        const auto observed = ex::view(4, 13, 3, false, true);
        const auto first = legacy_row(1, 4, 12, "pre_action", original);
        const auto second = legacy_row(2, 4, 12, "post_accept", accepted);
        const auto third = legacy_row(3, 4, 13, "post_settle", observed);
        write_file(area / ex::name(first), original);
        write_file(area / ex::name(second), accepted);
        write_file(area / ex::name(third), observed);
        auto event = ex::with(ex::with(closed, "ObservedTurn", "4"), "ObservedFrame", later ? "13" : "12");
        if (later) {
            setup(area, {third}, event);
        } else {
            event = ex::with(event, "ObservedBytes", std::to_string(accepted.size()));
            event = ex::with(event, "ObservedSha256", json_quote(Sha256::hash_string(accepted)));
            event = ex::with(event, "ObservedRelativePath", json_quote(ex::name(second)));
            setup(area, {first, second}, event);
        }
        expect(proof(area), later ? "legacy retained later observation" : "legacy exact indexed observation");
        write_file(area / "deferred_settlement_receipts.jsonl",
                   ex::lines({opened, ex::with(event, "ObservedFrame", "14")}));
        expect(!ap::verify_archive(area), "legacy sibling cannot fill a different observation frame");
        write_file(area / "deferred_settlement_receipts.jsonl", ex::lines({opened, event}));
        write_file(area / "action_views/extra.json", original);
        expect(!ap::verify_archive(area), "no additional unindexed file");
    }

    // A complete bound receipt can instead select the opening gzip. Two
    // unindexed historical duplicates must not grant any additional credit.
    const auto historic = root / "opening_only";
    const auto original = legacy_row(1, 3, 9, "pre_action", pre);
    const auto accepted = legacy_row(2, 3, 10, "post_accept", post);
    const auto observed = legacy_row(3, 3, 11, "post_verify", site);
    write_file(historic / ex::name(original), pre);
    write_file(historic / ex::name(accepted), post);
    write_file(historic / ex::name(observed), site);
    for (auto* event : {&opened, &closed}) {
        *event = ex::with(ex::with(*event, "OriginPreFrame", "9"), "OriginPreObsSeq", "1");
        *event = ex::with(*event, "OriginPostObsSeq", "2");
        *event = ex::with(*event, "OriginPreSha256", json_quote(Sha256::hash_string(pre)));
        *event = ex::with(*event, "OriginPostSha256", json_quote(Sha256::hash_string(post)));
    }
    closed = ex::with(ex::with(closed, "ObservedTurn", "3"), "ObservedFrame", "11");
    closed = ex::with(ex::with(closed, "ObservedObsSeq", "3"), "ObservedRelativePath", "null");
    closed = ex::with(closed, "ObservedBytes", std::to_string(site.size()));
    closed = ex::with(closed, "ObservedSha256", json_quote(Sha256::hash_string(site)));
    setup(historic, {original}, closed);
    expect(!ap::verify_archive(historic), "missing independent opening");
    write_file(historic / "turns/turn_0003/empire_1/human_view.json.gz", ex::member(site));
    expect(proof(historic), "independent gzip with a retained origin and no post frame");
    write_file(historic / "action_view_index.jsonl", "");
    expect(!ap::verify_archive(historic) && result(historic, order).verified_deferred_settled_count == 0u,
           "a zero-byte index cannot drop a required origin");
    setup(historic, {original}, closed);
    write_file(historic / "action_audit.jsonl", ex::lines({order, order}));
    expect(!ap::verify_archive(historic), "duplicate order cannot explain unindexed pages");
    setup(historic, {original}, ex::with(closed, "observedRelativePath", json_quote(ex::name(observed))));
    expect(!ap::verify_archive(historic), "ambiguous opening path field");
    setup(historic, {original}, ex::with(closed, "ObservedObsSeq", "7"));
    expect(!ap::verify_archive(historic), "wrong opening observation");
    setup(historic, {original}, ex::with(closed, "ObservedRelativePath", json_quote(ex::name(observed))));
    expect(!ap::verify_archive(historic), "an unindexed path is never a source");
}

}  // namespace native_arena
