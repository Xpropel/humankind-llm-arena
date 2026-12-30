#include "run_utf8_env.hpp"

#include <cctype>
#include <cstddef>
#include <cstdlib>
#include <cstring>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <algorithm>
#include <utility>
#else
#include <cerrno>
#include <unistd.h>
#endif

namespace native_arena {
namespace {

constexpr std::size_t kMaxStdinKeyBytes = 65536;

}  // namespace

void secure_zero_string(std::string& s) {
    if (s.empty()) {
        return;
    }
#ifdef _WIN32
    SecureZeroMemory(&s[0], s.size());
#else
    volatile char* p = &s[0];
    for (std::size_t i = 0; i < s.size(); ++i) {
        p[i] = '\0';
    }
#endif
    s.clear();
}

bool is_valid_env_name(const std::string& name) {
    if (name.empty()) {
        return false;
    }
    const unsigned char first = static_cast<unsigned char>(name[0]);
    if (!(std::isalpha(first) || first == '_')) {
        return false;
    }
    for (std::size_t i = 1; i < name.size(); ++i) {
        const unsigned char c = static_cast<unsigned char>(name[i]);
        if (!(std::isalnum(c) || c == '_')) {
            return false;
        }
    }
    return true;
}

bool trim_and_validate_secret(std::string& raw, std::string& out_error) {
    while (!raw.empty() && (raw.back() == '\n' || raw.back() == '\r' ||
                            raw.back() == ' ' || raw.back() == '\t')) {
        raw.pop_back();
    }
    std::size_t start = 0;
    while (start < raw.size() && (raw[start] == ' ' || raw[start] == '\t')) {
        ++start;
    }
    if (start > 0) {
        raw.erase(0, start);
    }
    for (char c : raw) {
        if (c == '\0' || c == '\r' || c == '\n') {
            out_error = "secret value contains invalid control character (NUL/CR/LF)";
            return false;
        }
    }
    return true;
}

#ifdef _WIN32

void secure_zero_wstring(std::wstring& s) {
    if (!s.empty()) {
        SecureZeroMemory(&s[0], s.size() * sizeof(wchar_t));
        s.clear();
    }
}

bool utf8_to_wide_strict(const std::string& utf8, std::wstring& out) {
    if (utf8.empty()) {
        out.clear();
        return true;
    }
    const int needed = MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
    if (needed <= 0) {
        return false;
    }
    out.resize(static_cast<std::size_t>(needed));
    const int written = MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), &out[0], needed);
    return written == needed;
}

bool wide_to_utf8_strict(const std::wstring& wide, std::string& out) {
    if (wide.empty()) {
        out.clear();
        return true;
    }
    const int needed = WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, wide.data(), static_cast<int>(wide.size()),
        nullptr, 0, nullptr, nullptr);
    if (needed <= 0) {
        return false;
    }
    out.resize(static_cast<std::size_t>(needed));
    const int written = WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, wide.data(), static_cast<int>(wide.size()),
        &out[0], needed, nullptr, nullptr);
    return written == needed;
}

bool read_env_value_utf8(const std::string& env_name, std::string& out_val) {
    std::wstring wname;
    if (!utf8_to_wide_strict(env_name, wname)) {
        return false;
    }
    wchar_t* buf = nullptr;
    std::size_t len = 0;
    const errno_t err = _wdupenv_s(&buf, &len, wname.c_str());
    if (err != 0 || buf == nullptr) {
        return false;
    }
    std::wstring wval(buf);
    SecureZeroMemory(buf, len * sizeof(wchar_t));
    free(buf);
    const bool ok = wide_to_utf8_strict(wval, out_val);
    secure_zero_wstring(wval);
    return ok && !out_val.empty();
}

bool read_stdin_key_if_piped(std::string& out_val, bool& out_was_piped, std::string& out_error) {
    out_val.clear();
    out_was_piped = false;
    HANDLE h_in = GetStdHandle(STD_INPUT_HANDLE);
    if (h_in == nullptr || h_in == INVALID_HANDLE_VALUE) {
        return true;
    }
    const DWORD type = GetFileType(h_in);
    if (type != FILE_TYPE_PIPE && type != FILE_TYPE_DISK) {
        return true;
    }
    out_was_piped = true;
    char buf[4096];
    for (;;) {
        DWORD got = 0;
        const BOOL ok = ReadFile(h_in, buf, static_cast<DWORD>(sizeof(buf)), &got, nullptr);
        if (!ok) {
            const DWORD le = GetLastError();
            if (le == ERROR_BROKEN_PIPE) {
                break;
            }
            SecureZeroMemory(buf, sizeof(buf));
            out_error = "failed reading key from stdin";
            return false;
        }
        if (got == 0) {
            break;
        }
        if (out_val.size() + static_cast<std::size_t>(got) > kMaxStdinKeyBytes) {
            SecureZeroMemory(buf, sizeof(buf));
            secure_zero_string(out_val);
            out_error = "stdin key exceeds 65536 byte safety cap";
            return false;
        }
        out_val.append(buf, static_cast<std::size_t>(got));
        SecureZeroMemory(buf, static_cast<std::size_t>(got));
    }
    return true;
}

std::wstring quote_windows_arg(const std::wstring& arg) {
    if (!arg.empty() && arg.find_first_of(L" \t\n\v\"") == std::wstring::npos) {
        return arg;
    }
    std::wstring out;
    out.push_back(L'"');
    for (std::size_t i = 0; i < arg.size(); ++i) {
        std::size_t backslashes = 0;
        while (i < arg.size() && arg[i] == L'\\') {
            ++i;
            ++backslashes;
        }
        if (i == arg.size()) {
            out.append(backslashes * 2, L'\\');
            break;
        }
        if (arg[i] == L'"') {
            out.append(backslashes * 2 + 1, L'\\');
            out.push_back(L'"');
        } else {
            out.append(backslashes, L'\\');
            out.push_back(arg[i]);
        }
    }
    out.push_back(L'"');
    return out;
}

namespace {

bool iequals_w(const std::wstring& a, const std::wstring& b) {
    if (a.size() != b.size()) {
        return false;
    }
    return CompareStringOrdinal(a.data(), static_cast<int>(a.size()),
                                b.data(), static_cast<int>(b.size()), TRUE) == CSTR_EQUAL;
}

}  // namespace

std::vector<wchar_t> build_child_env_block(const std::wstring& key_name,
                                           const std::wstring& key_val,
                                           bool inject_key) {
    std::vector<std::pair<std::wstring, std::wstring>> entries;
    wchar_t* raw_env = GetEnvironmentStringsW();
    if (raw_env != nullptr) {
        const wchar_t* cur = raw_env;
        while (*cur != L'\0') {
            std::wstring item(cur);
            cur += item.size() + 1;
            const std::size_t search_from = (item[0] == L'=') ? 1u : 0u;
            const std::size_t eq = item.find(L'=', search_from);
            if (eq == std::wstring::npos) {
                continue;
            }
            std::wstring name = item.substr(0, eq);
            std::wstring val = item.substr(eq + 1);
            if (inject_key && iequals_w(name, key_name)) {
                secure_zero_wstring(val);
                continue;
            }
            entries.emplace_back(std::move(name), std::move(val));
        }
        FreeEnvironmentStringsW(raw_env);
    }
    if (inject_key) {
        entries.emplace_back(key_name, key_val);
    }
    auto has_key = [&](const wchar_t* k) {
        std::wstring target(k);
        for (const auto& e : entries) {
            if (iequals_w(e.first, target)) {
                return true;
            }
        }
        return false;
    };
    if (!has_key(L"PYTHONUTF8")) {
        entries.emplace_back(L"PYTHONUTF8", L"1");
    }
    if (!has_key(L"PYTHONIOENCODING")) {
        entries.emplace_back(L"PYTHONIOENCODING", L"utf-8");
    }
    std::sort(entries.begin(), entries.end(),
              [](const std::pair<std::wstring, std::wstring>& a,
                 const std::pair<std::wstring, std::wstring>& b) {
                  return CompareStringOrdinal(
                             a.first.data(), static_cast<int>(a.first.size()),
                             b.first.data(), static_cast<int>(b.first.size()), TRUE) == CSTR_LESS_THAN;
              });
    std::vector<wchar_t> block;
    for (auto& e : entries) {
        block.insert(block.end(), e.first.begin(), e.first.end());
        block.push_back(L'=');
        block.insert(block.end(), e.second.begin(), e.second.end());
        block.push_back(L'\0');
        secure_zero_wstring(e.second);
    }
    block.push_back(L'\0');
    return block;
}

#else  // POSIX

bool read_env_value_utf8(const std::string& env_name, std::string& out_val) {
    const char* v = std::getenv(env_name.c_str());
    if (v == nullptr || v[0] == '\0') {
        return false;
    }
    out_val = v;
    return true;
}

bool read_stdin_key_if_piped(std::string& out_val, bool& out_was_piped, std::string& out_error) {
    out_val.clear();
    out_was_piped = (isatty(STDIN_FILENO) == 0);
    if (!out_was_piped) {
        return true;
    }
    char buf[4096];
    for (;;) {
        const ssize_t got = read(STDIN_FILENO, buf, sizeof(buf));
        if (got < 0) {
            if (errno == EINTR) {
                continue;
            }
            std::memset(buf, 0, sizeof(buf));
            out_error = "failed reading key from stdin";
            return false;
        }
        if (got == 0) {
            break;
        }
        if (out_val.size() + static_cast<std::size_t>(got) > kMaxStdinKeyBytes) {
            std::memset(buf, 0, sizeof(buf));
            secure_zero_string(out_val);
            out_error = "stdin key exceeds 65536 byte safety cap";
            return false;
        }
        out_val.append(buf, static_cast<std::size_t>(got));
        std::memset(buf, 0, static_cast<std::size_t>(got));
    }
    return true;
}

#endif  // _WIN32

}  // namespace native_arena
