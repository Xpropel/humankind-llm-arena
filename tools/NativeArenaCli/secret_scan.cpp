#include "secret_scan.hpp"
#include "gzip_inflate.hpp"
#include "json_mini.hpp"

#include <cctype>
#include <cstdint>
#include <fstream>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#else
#include <fcntl.h>
#include <unistd.h>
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

namespace {

void scan_line(const std::string& line, const std::string& rel_file,
               std::size_t line_no, std::vector<SecretFinding>& findings) {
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

    // A page can be one long JSON line. Search in place without allocating
    // another full-size lowercase copy of the decoded view.
    const std::string bearer = "bearer";
    pos = 0;
    while ((pos = line.find_first_of("bB", pos)) != std::string::npos) {
        if (line.size() - pos < bearer.size()) break;
        std::size_t match = 1;
        while (match < bearer.size() &&
               std::tolower(static_cast<unsigned char>(line[pos + match])) == bearer[match]) ++match;
        if (match != bearer.size()) {
            ++pos;
            continue;
        }
        const bool left_ok = (pos == 0) ||
                             !(std::isalnum(static_cast<unsigned char>(line[pos - 1])) || line[pos - 1] == '_');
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

bool regular_status(const fs::path& path, fs::file_status& status) {
    std::error_code ec;
    status = fs::symlink_status(path, ec);
    if (ec || fs::is_symlink(status) || !fs::exists(status)) return false;
#ifdef _WIN32
    const DWORD attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0u)
        return false;
#endif
    return true;
}

bool safe_directory(const fs::path& path) {
    fs::file_status status;
    return regular_status(path, status) && fs::is_directory(status);
}

// Read one immutable regular file. Do not follow a replacement link, read
// beyond the measured allocation, or count a partial read as a scanned file.
#ifdef _WIN32
struct InputHandle {
    HANDLE value;
    ~InputHandle() { if (value != INVALID_HANDLE_VALUE) CloseHandle(value); }
};

bool read_page(const fs::path& path, bool gzip, std::string& bytes) {
    InputHandle dir{CreateFileW(path.parent_path().c_str(), FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING,
        FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr)};
    BY_HANDLE_FILE_INFORMATION folder{};
    if (dir.value == INVALID_HANDLE_VALUE || !GetFileInformationByHandle(dir.value, &folder) ||
        (folder.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) != FILE_ATTRIBUTE_DIRECTORY)
        return false;
    InputHandle input{CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_SEQUENTIAL_SCAN, nullptr)};
    BY_HANDLE_FILE_INFORMATION info{};
    if (input.value == INVALID_HANDLE_VALUE || GetFileType(input.value) != FILE_TYPE_DISK ||
        !GetFileInformationByHandle(input.value, &info) ||
        (info.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) != 0u ||
        info.nNumberOfLinks != 1u || info.nFileSizeHigh != 0u ||
        !action_scan_limits::fits(info.nFileSizeLow, gzip)) return false;
    bytes.resize(info.nFileSizeLow);
    DWORD read = 0;
    if (!ReadFile(input.value, bytes.data(), info.nFileSizeLow, &read, nullptr) || read != info.nFileSizeLow)
        return false;
    char extra = 0;
    return ReadFile(input.value, &extra, 1u, &read, nullptr) && read == 0u;
}
#else
struct InputHandle {
    int value;
    ~InputHandle() { if (value >= 0) ::close(value); }
};

bool read_page(const fs::path& path, bool gzip, std::string& bytes) {
    InputHandle dir{::open(path.parent_path().c_str(), O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC)};
    if (dir.value < 0) return false;
    InputHandle input{::openat(dir.value, path.filename().c_str(), O_RDONLY | O_NOFOLLOW | O_CLOEXEC | O_NONBLOCK)};
    std::error_code ec;
    fs::file_status status;
    if (input.value < 0 || !regular_status(path, status) || !fs::is_regular_file(status) ||
        fs::hard_link_count(path, ec) != 1u || ec) return false;
    const auto size = fs::file_size(path, ec);
    if (ec || !action_scan_limits::fits(size, gzip)) return false;
    const auto stamp = fs::last_write_time(path, ec);
    if (ec) return false;
    bytes.resize(static_cast<std::size_t>(size));
    std::size_t pos = 0;
    while (pos < bytes.size()) {
        const auto got = ::read(input.value, bytes.data() + pos, bytes.size() - pos);
        if (got <= 0) return false;
        pos += static_cast<std::size_t>(got);
    }
    char extra = 0;
    return ::read(input.value, &extra, 1u) == 0 && safe_directory(path.parent_path()) &&
        regular_status(path, status) && fs::is_regular_file(status) &&
        fs::hard_link_count(path, ec) == 1u && !ec && fs::file_size(path, ec) == size && !ec &&
        fs::last_write_time(path, ec) == stamp && !ec;
}
#endif

bool scan_page(const fs::path& path, std::vector<SecretFinding>& findings) {
    const std::string name = path_to_utf8_portable(path.filename());
    const auto dot = name.find('.');
    if (dot == std::string::npos || dot == 0 || name.find_first_of("\\/:") != std::string::npos) return false;
    const auto suffix = name.substr(dot);
    const bool gzip = suffix == ".json.gz";
    if (!gzip && suffix != ".json") return false;

    std::string text;
    std::string error;
    if (gzip) {
        std::string compressed;
        if (!read_page(path, true, compressed) ||
            !inflate_single_action_gzip(compressed, text, error, action_scan_limits::plain)) return false;
    } else if (!read_page(path, false, text)) {
        return false;
    }
    if (!action_scan_limits::fits(text.size(), false) || has_utf8_bom(text) ||
        text.find('\0') != std::string::npos || !is_valid_utf8(text, error)) return false;

    // Keep the normal recorder filename for diagnostics. Do not echo custom
    // filenames containing token punctuation or whitespace.
    const auto unsafe = name.find_first_not_of("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ_.");
    const std::string relative = "action_views/" + (unsafe == std::string::npos ? name : "[page]" + suffix);
    std::size_t start = 0;
    std::size_t line = 1;
    while (start < text.size()) {
        const auto end = text.find('\n', start);
        if (start == 0u && end == std::string::npos) scan_line(text, relative, line, findings);
        else scan_line(text.substr(start, end - start), relative, line, findings);
        if (end == std::string::npos) break;
        start = end + 1u;
        ++line;
    }
    return true;
}

struct Scan {
    std::vector<SecretFinding>& findings;
    std::vector<std::string>& skipped;
    std::size_t& count;
    std::vector<SecretScanIoError>& errors;

    void fail(const char* message) {
        errors.push_back({"SECRET_SCAN_IO", message});
    }

    void ordinary(const fs::path& file, const fs::path& root) {
        if (!is_text_scan_extension(file)) return;
        std::error_code ec;
        const auto size = fs::file_size(file, ec);
        if (ec) return fail("Cannot measure a text file.");
        std::string rel = path_to_utf8_portable(file.lexically_relative(root));
        std::vector<SecretFinding> path_hits;
        scan_line(rel, "", 0u, path_hits);
        if (!path_hits.empty()) rel = "[redacted path]";
        if (size > kMaxScanFileBytes) {
            skipped.push_back(rel);
            return;
        }
        std::ifstream in(file, std::ios::binary);
        if (!in.is_open()) return fail("Cannot open a text file.");
        std::uintmax_t total = 0;
        std::size_t line_no = 0;
        std::string line;
        while (std::getline(in, line)) {
            total += line.size() + (in.eof() ? 0u : 1u);
            if (total > size) return fail("A text file changed during the scan.");
            scan_line(line, rel, ++line_no, findings);
        }
        if (in.bad() || !in.eof() || total != size) return fail("Incomplete text file read.");
        ++count;
    }

    void directory(const fs::path& root, const fs::path& current, bool pages) {
        if (!safe_directory(current)) return fail("Unsafe or unreadable scan directory.");
        std::error_code ec;
        fs::directory_iterator it(current, ec);
        const fs::directory_iterator end;
        while (!ec && it != end) {
            const fs::path entry = it->path();
            it.increment(ec);
            fs::file_status status;
            if (!regular_status(entry, status)) {
                fail("Unsafe or unreadable scan entry.");
                continue;
            }
            if (pages) {
                if (fs::is_regular_file(status) && scan_page(entry, findings)) ++count;
                else fail("Action page is invalid, unreadable, linked or outside scan limits.");
                continue;
            }
            const std::string name = to_lower_ascii(path_to_utf8_portable(entry.filename()));
            if (name == "action_views") {
                if (fs::is_directory(status)) directory(root, entry, true);
                else fail("Expected an action page directory.");
            } else if (name.find("action_views\\") != std::string::npos) {
                fail("Ambiguous action page path.");
            } else if (fs::is_directory(status)) {
                directory(root, entry, false);
            } else if (fs::is_regular_file(status)) {
                ordinary(entry, root);
            } else if (is_text_scan_extension(entry)) {
                fail("Expected a regular text file.");
            }
        }
        if (ec) fail("Directory enumeration did not complete.");
    }
};

}  // namespace

void scan_line_for_secrets(const std::string& line, const std::string& rel_file,
                           std::size_t line_no, std::vector<SecretFinding>& findings) {
    scan_line(line, rel_file, line_no, findings);
}

void scan_secrets_recursive(const fs::path& root, const fs::path& current,
                            std::vector<SecretFinding>& findings,
                            std::vector<std::string>& skipped_large,
                            std::size_t& files_scanned,
                            std::vector<SecretScanIoError>& io_errors) {
    Scan scan{findings, skipped_large, files_scanned, io_errors};
    try {
        auto base = fs::absolute(root).lexically_normal();
        if (base != base.root_path() && base.filename().empty()) base = base.parent_path();
        const auto start = fs::absolute(current).lexically_normal();
        const auto relative = start.lexically_relative(base);
        if (relative.empty() || *relative.begin() == ".." || !safe_directory(base))
            return scan.fail("Invalid or linked scan root.");
        auto folder = base;
        for (const auto& component : relative) {
            if (component.empty() || component == ".") continue;
            folder /= component;
            if (!safe_directory(folder)) return scan.fail("Invalid or linked scan directory.");
        }
        scan.directory(base, folder, folder != base && to_lower_ascii(path_to_utf8_portable(folder.filename())) == "action_views");
    } catch (...) {
        scan.fail("The secret scan could not complete.");
    }
}

}  // namespace native_arena
