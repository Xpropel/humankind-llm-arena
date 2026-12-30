#include "secret_scan.hpp"

#include <cctype>
#include <cstdint>
#include <fstream>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#endif

namespace native_arena {
namespace {

namespace fs = std::filesystem;

constexpr std::uintmax_t kMaxScanFileBytes = 64u * 1024u * 1024u;

bool is_ident_char(unsigned char c) {
    return std::isalnum(c) || c == '_' || c == '-';
}

bool is_bearer_token_char(unsigned char c) {
    return std::isalnum(c) || c == '.' || c == '_' || c == '~' ||
           c == '+' || c == '/' || c == '=' || c == '-';
}

bool is_text_scan_extension(const fs::path& p) {
    const std::string ext = to_lower_ascii(path_to_utf8_portable(p.extension()));
    return ext == ".json" || ext == ".jsonl" || ext == ".txt" || ext == ".md" ||
           ext == ".csv" || ext == ".log" || ext == ".marker" ||
           ext == ".yaml" || ext == ".yml" || ext == ".xml";
}

bool line_is_detector_regex_def(const std::string& line,
                                const std::string& sk_st_prefix,
                                std::size_t pos) {
    const std::string regex_tail = "[A-Za-z0-9_-]*";
    if (line.compare(pos + sk_st_prefix.size(), regex_tail.size(), regex_tail) != 0) {
        return false;
    }
    return line.find("SECRET_PATTERNS") != std::string::npos ||
           line.find("re.compile") != std::string::npos;
}

}  // namespace

std::string to_lower_ascii(const std::string& s) {
    std::string out = s;
    for (char& c : out) {
        c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    }
    return out;
}

bool has_utf8_bom(const std::string& raw) {
    return raw.size() >= 3 &&
           static_cast<unsigned char>(raw[0]) == 0xefu &&
           static_cast<unsigned char>(raw[1]) == 0xbbu &&
           static_cast<unsigned char>(raw[2]) == 0xbfu;
}

fs::path utf8_to_path_portable(const std::string& utf8) {
#ifdef _WIN32
    if (utf8.empty()) {
        return fs::path();
    }
    const int needed = MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
    if (needed <= 0) {
        return fs::path(utf8);
    }
    std::wstring ws(static_cast<std::size_t>(needed), L'\0');
    MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), &ws[0], needed);
    return fs::path(ws);
#else
    return fs::path(utf8);
#endif
}

std::string path_to_utf8_portable(const fs::path& p) {
#ifdef _WIN32
    const std::wstring ws = p.generic_wstring();
    if (ws.empty()) {
        return std::string();
    }
    const int needed = WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, ws.data(), static_cast<int>(ws.size()),
        nullptr, 0, nullptr, nullptr);
    if (needed <= 0) {
        return p.generic_string();
    }
    std::string out(static_cast<std::size_t>(needed), '\0');
    WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, ws.data(), static_cast<int>(ws.size()),
        &out[0], needed, nullptr, nullptr);
    return out;
#else
    return p.generic_string();
#endif
}

void scan_line_for_secrets(const std::string& line,
                           const std::string& rel_file,
                           std::size_t line_no,
                           std::vector<SecretFinding>& findings) {
    const std::string sk_prefix = "sk-";
    const std::string sk_st_prefix = sk_prefix + "st-";

    std::size_t pos = 0;
    while ((pos = line.find(sk_st_prefix, pos)) != std::string::npos) {
        if (!line_is_detector_regex_def(line, sk_st_prefix, pos)) {
            findings.push_back(SecretFinding{"sk_st_prefix", rel_file, line_no});
            break;
        }
        pos += sk_st_prefix.size();
    }

    pos = 0;
    while ((pos = line.find(sk_prefix, pos)) != std::string::npos) {
        const bool left_ok = (pos == 0) || !is_ident_char(static_cast<unsigned char>(line[pos - 1]));
        if (left_ok) {
            std::size_t end = pos + sk_prefix.size();
            while (end < line.size() && is_ident_char(static_cast<unsigned char>(line[end]))) {
                ++end;
            }
            if (end - (pos + sk_prefix.size()) >= 20) {
                findings.push_back(SecretFinding{"sk_long_key", rel_file, line_no});
                break;
            }
        }
        pos += sk_prefix.size();
    }

    const std::string lower = to_lower_ascii(line);
    const std::string bearer = "bearer";
    pos = 0;
    while ((pos = lower.find(bearer, pos)) != std::string::npos) {
        const bool left_ok = (pos == 0) ||
                             !(std::isalnum(static_cast<unsigned char>(lower[pos - 1])) || lower[pos - 1] == '_');
        if (left_ok) {
            std::size_t cur = pos + bearer.size();
            if (cur < line.size() && std::isspace(static_cast<unsigned char>(line[cur]))) {
                while (cur < line.size() && std::isspace(static_cast<unsigned char>(line[cur]))) {
                    ++cur;
                }
                std::size_t end = cur;
                while (end < line.size() && is_bearer_token_char(static_cast<unsigned char>(line[end]))) {
                    ++end;
                }
                if (end - cur >= 12) {
                    findings.push_back(SecretFinding{"bearer_token", rel_file, line_no});
                    break;
                }
            }
        }
        pos += bearer.size();
    }
}

void scan_secrets_recursive(const fs::path& root,
                            const fs::path& current,
                            std::vector<SecretFinding>& findings,
                            std::vector<std::string>& skipped_large,
                            std::size_t& files_scanned,
                            std::vector<SecretScanIoError>& io_errors) {
    std::error_code ec;
    fs::directory_iterator it(current, fs::directory_options::skip_permission_denied, ec);
    if (ec) {
        io_errors.push_back(SecretScanIoError{"SECRET_SCAN_IO", "cannot iterate directory: " + path_to_utf8_portable(current)});
        return;
    }
    fs::directory_iterator end;
    for (; it != end; it.increment(ec)) {
        if (ec) {
            io_errors.push_back(SecretScanIoError{"SECRET_SCAN_IO", "iteration error under: " + path_to_utf8_portable(current)});
            break;
        }
        const fs::path entry = it->path();
        std::error_code st_ec;
        const fs::file_status st = fs::symlink_status(entry, st_ec);
        if (st_ec || fs::is_symlink(st)) {
            continue;
        }
        if (fs::is_directory(st)) {
            scan_secrets_recursive(root, entry, findings, skipped_large, files_scanned, io_errors);
            continue;
        }
        if (!fs::is_regular_file(st) || !is_text_scan_extension(entry)) {
            continue;
        }
        const std::string rel = path_to_utf8_portable(entry.lexically_relative(root));
        const std::uintmax_t sz = fs::file_size(entry, st_ec);
        if (st_ec) {
            io_errors.push_back(SecretScanIoError{"SECRET_SCAN_IO", "cannot stat file: " + rel});
            continue;
        }
        if (sz > kMaxScanFileBytes) {
            skipped_large.push_back(rel);
            continue;
        }
        std::ifstream in(entry, std::ios::binary);
        if (!in.is_open()) {
            io_errors.push_back(SecretScanIoError{"SECRET_SCAN_IO", "cannot open file: " + rel});
            continue;
        }
        ++files_scanned;
        std::string line;
        std::size_t line_no = 0;
        while (std::getline(in, line)) {
            ++line_no;
            scan_line_for_secrets(line, rel, line_no, findings);
        }
    }
}

}  // namespace native_arena
