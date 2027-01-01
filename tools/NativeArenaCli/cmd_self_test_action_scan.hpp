#pragma once

#include "cmd_audit_run.hpp"
#include "gzip_inflate.hpp"
#include "secret_scan.hpp"

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <sstream>
#include <string>
#include <utility>
#include <vector>

namespace native_arena {
namespace action_scan_tests {

namespace fs = std::filesystem;

// Use a single uncompressed DEFLATE block so fixtures require no compressor.
inline std::string member(const std::string& text) {
    if (text.size() > 65535u) return {};
    const unsigned char prefix[] = {31u, 139u, 8u, 0u, 0u, 0u, 0u, 0u, 0u, 255u, 1u};
    std::string result(reinterpret_cast<const char*>(prefix), sizeof(prefix));
    const auto append = [&](std::uint32_t value, unsigned int width) {
        for (unsigned int n = 0; n < width; ++n)
            result.push_back(static_cast<char>((value >> (8u * n)) & 255u));
    };
    const auto size = static_cast<std::uint32_t>(text.size());
    append(size, 2u);
    append(65535u ^ size, 2u);
    result += text;
    append(crc32_ieee(text.data(), text.size()), 4u);
    append(size, 4u);
    return result;
}

struct Result {
    std::size_t scanned = 0;
    std::vector<SecretFinding> findings;
    std::vector<std::string> skipped;
    std::vector<SecretScanIoError> errors;

    explicit Result(const fs::path& root) {
        scan_secrets_recursive(root, root, findings, skipped, scanned, errors);
    }

    bool complete(std::size_t expected) const {
        return scanned == expected && skipped.empty() && errors.empty();
    }

    bool blocked() const {
        return scanned == 0u && skipped.empty() && findings.empty() && errors.size() == 1u &&
            errors[0].code == "SECRET_SCAN_IO" && errors[0].detail.find("fixture309") == std::string::npos &&
            errors[0].detail.find('/') == std::string::npos && errors[0].detail.find('\\') == std::string::npos;
    }
};

}  // namespace action_scan_tests

// Register in the audit-run fixture block with its standard writers and check function.
template<class Write, class Check, class Example>
void run_action_page_scan_selftest(const std::filesystem::path& base, Write write_file, Check check,
                                  Example example_row, int& passed, int& failed) {
    using action_scan_tests::member;
    using action_scan_tests::Result;
    namespace fs = std::filesystem;
    const auto root = base / "fixture309";
    const std::string name = "T0001_E0_seq0001_pre_action.json.gz";
    const std::string clean = "{\"Meta\":{\"Turn\":1}}";
    const std::string gzip = member(clean);
    const std::string sample = std::string("s") + "k-" + std::string(24u, 'x');
    const std::string bearer = std::string("bEaR") + "Er " + std::string(12u, 'q');
    const std::string marked = "{\r\n\"x\":\"" + sample + "\",\n\"y\":\"" + bearer + "\"}";
    const auto page = [&](const std::string& id) { return root / id / "action_views" / name; };
    const auto test = [&](bool ok, const std::string& label) {
        check(ok, "action page scan " + label, passed, failed);
    };

    test(action_scan_limits::fits(128u * 1024u * 1024u, false) &&
         !action_scan_limits::fits(128u * 1024u * 1024u + 1u, false) &&
         action_scan_limits::fits(129u * 1024u * 1024u, true) &&
         !action_scan_limits::fits(129u * 1024u * 1024u + 1u, true) &&
         !action_scan_limits::fits(0u, true), "enforces inclusive caps without allocating huge pages");
    std::string inflated, error;
    test(!inflate_single_action_gzip(gzip, inflated, error, clean.size() - 1u) &&
         inflate_single_action_gzip(gzip, inflated, error, clean.size()) && inflated == clean,
         "uses the bounded single-member decoder");

    write_file(page("clean"), gzip);
    write_file(root / "clean" / "turns" / "turn_0001" / "empire_0" / "human_view.json.gz", member(marked));
    write_file(root / "clean" / "notes.txt", "no findings\n");
    const Result clean_page(root / "clean");
    test(clean_page.complete(2u) && clean_page.findings.empty(), "keeps the separate opening snapshot out of scope");
    write_file(page("packed"), member(marked));
    const Result packed(root / "packed");
    test(packed.complete(1u) && packed.findings.size() == 2u &&
         packed.findings[0].rule == "sk_long_key" && packed.findings[0].line == 2u &&
         packed.findings[0].file == "action_views/" + name &&
         packed.findings[1].rule == "bearer_token" && packed.findings[1].line == 3u,
         "matches compressed rows at original line numbers including the final line");
    write_file(root / "plain" / "action_views" / "page.json", marked);
    const Result plain(root / "plain");
    test(plain.complete(1u) && plain.findings.size() == 2u &&
         plain.findings[0].line == 2u && plain.findings[1].line == 3u, "retains plain page coverage");
    write_file(root / "label" / "action_views" / (sample + ".json.gz"), member(marked));
    const Result label(root / "label");
    test(label.complete(1u) && label.findings.size() == 2u &&
         label.findings[0].file == "action_views/[page].json.gz", "redacts token-like page names");

    std::string crc = gzip;
    crc[crc.size() - 8u] = static_cast<char>(crc[crc.size() - 8u] ^ 1);
    const std::vector<std::pair<std::string, std::string>> broken = {
        {"plain-with-gzip-name", clean}, {"empty", ""}, {"empty-member", member("")},
        {"truncated", gzip.substr(0, gzip.size() - 1u)}, {"bad-crc", crc},
        {"second-member", gzip + member(marked)}, {"trailing-data", gzip + sample},
        {"invalid-utf8", member(std::string(1u, static_cast<char>(255u)))},
        {"embedded-null", member(std::string("a\0b", 3u))}, {"nested-gzip", member(gzip)}
    };
    for (const auto& fault : broken) {
        write_file(page(fault.first), fault.second);
        test(Result(root / fault.first).blocked(), "rejects " + fault.first + " without exposing bytes");
    }
    const std::vector<std::string> aliases = {"page.json", "page.gz", "page.JSON.GZ", "page.json.gz.log",
        "page.json.gz.json", "page.json.br", "page.json.gz.bak", "page"};
    for (std::size_t n = 0; n < aliases.size(); ++n) {
        const auto dir = root / ("suffix-" + std::to_string(n));
        write_file(dir / "action_views" / aliases[n], gzip);
        test(Result(dir).blocked(), "rejects a disguised suffix " + std::to_string(n));
    }
    write_file(page("nested") / "child.json", clean);
    test(Result(root / "nested").blocked(), "rejects a directory occupying a page");
    write_file(root / "occupied" / "action_views", clean);
    test(Result(root / "occupied").blocked(), "rejects a file occupying the page directory");
    test(Result(root / "absent").blocked(), "reports enumeration failure without disclosing the root");

    std::error_code ec;
    fs::create_directories(page("link").parent_path(), ec);
    fs::create_hard_link(page("clean"), page("link"), ec);
    test(!ec && Result(root / "link").blocked(), "refuses a multiply linked page");
#ifndef _WIN32
    // Windows symbolic link creation may require privileges. Hard links above
    // exercise handle identity on both platforms without elevated permissions.
    fs::create_directories(root / "dirlink", ec);
    fs::create_directory_symlink(page("packed").parent_path(), root / "dirlink" / "action_views", ec);
    test(!ec && Result(root / "dirlink").blocked(), "does not descend into a linked page directory");
    fs::create_directories(page("filelink").parent_path(), ec);
    fs::create_symlink(page("packed"), page("filelink"), ec);
    test(!ec && Result(root / "filelink").blocked(), "does not open a linked page");
    write_file(root / "ambiguous" / ("action_views\\" + name), gzip);
    test(Result(root / "ambiguous").blocked(), "rejects a simulated Windows separator in a POSIX filename");
#endif

    for (bool bad : {false, true}) {
        const std::string id = bad ? "audit-broken" : "audit-hit";
        write_file(page(id), bad ? gzip + sample : member(marked));
        write_file(root / id / "llm_calls.jsonl", example_row(1) + "\n");
        AuditRunOptions options;
        options.run_dir = path_to_utf8_portable(root / id);
        options.require_wire_matches = true;
        options.min_turns = options.min_seats = 1;
        std::ostringstream output;
        const int result = run_audit_to_stream(options, output);
        const auto report = output.str();
        test(result == 1 && report.find(bad ? "SECRET_SCAN_IO" : "SECRET_LEAK_sk_long_key") != std::string::npos &&
             (bad ? report.find("SECRET_LEAK_") == std::string::npos &&
                    report.find("\"secretScanComplete\": false") != std::string::npos &&
                    report.find("\"secretLeakCount\": null") != std::string::npos :
                    report.find("\"secretScanComplete\": true") != std::string::npos &&
                    report.find("\"secretLeakCount\": 2") != std::string::npos) &&
             report.find(sample) == std::string::npos && report.find(bearer) == std::string::npos,
             bad ? "blocks an incomplete audit without fabricating a hit" : "blocks a real match without echoing content");
    }
}

}  // namespace native_arena
