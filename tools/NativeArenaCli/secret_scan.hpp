#pragma once

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace native_arena {

struct SecretFinding {
    std::string rule;
    std::string file;
    std::size_t line = 0;
};

struct SecretScanIoError {
    std::string code;
    std::string detail;
};

std::string to_lower_ascii(const std::string& s);
bool has_utf8_bom(const std::string& raw);
std::filesystem::path utf8_to_path_portable(const std::string& utf8);
std::string path_to_utf8_portable(const std::filesystem::path& p);

// Scans a single line for secret prefixes without storing or returning matched values.
// Ignores only explicit detector regex definition lines containing SECRET_PATTERNS/re.compile.
void scan_line_for_secrets(const std::string& line,
                           const std::string& rel_file,
                           std::size_t line_no,
                           std::vector<SecretFinding>& findings);

namespace action_scan_limits {
constexpr std::size_t plain = 128u * 1024u * 1024u;
constexpr std::size_t stored = 129u * 1024u * 1024u;
constexpr bool fits(std::uintmax_t size, bool gzip) noexcept {
    return size != 0u && size <= (gzip ? stored : plain);
}
}  // namespace action_scan_limits

// Scan ordinary text up to 64 MiB and plain or single-member gzip action
// pages under their own limits. Links and incomplete reads are scan errors.
// A zero finding count is meaningful only when scan coverage is complete.
void scan_secrets_recursive(const std::filesystem::path& root,
                            const std::filesystem::path& current,
                            std::vector<SecretFinding>& findings,
                            std::vector<std::string>& skipped_large,
                            std::size_t& files_scanned,
                            std::vector<SecretScanIoError>& io_errors);

}  // namespace native_arena
