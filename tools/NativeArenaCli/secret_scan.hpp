#pragma once

#include <cstddef>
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

// Recursively scans text files (<= 64 MiB) under root, skipping symlinks.
void scan_secrets_recursive(const std::filesystem::path& root,
                            const std::filesystem::path& current,
                            std::vector<SecretFinding>& findings,
                            std::vector<std::string>& skipped_large,
                            std::size_t& files_scanned,
                            std::vector<SecretScanIoError>& io_errors);

}  // namespace native_arena
