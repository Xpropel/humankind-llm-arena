#include "cmd_agy_local_internal.hpp"

#include "run_utf8_env.hpp"

#include <algorithm>
#include <chrono>
#include <cstddef>
#include <cwchar>
#include <string>
#include <thread>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <cerrno>
#include <csignal>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

namespace native_arena {
namespace {

const char* const kClearedEnv[] = {
    "HUMANKIND_ARENA_API_KEY", "DEEPSEEK_API_KEY", "ARENA_XS_API_KEY",
    "OPENAI_API_KEY", "ANTHROPIC_API_KEY", "GEMINI_API_KEY", "GOOGLE_API_KEY"
};

bool process_line_chunk(const std::string& chunk, std::string& pending, AgyOutcome& out,
                        const std::chrono::steady_clock::time_point& t0, bool& parse_err) {
    pending.append(chunk);
    std::size_t nl = pending.find('\n');
    while (nl != std::string::npos) {
        std::string line = pending.substr(0, nl);
        if (!line.empty() && line.back() == '\r') line.pop_back();
        pending.erase(0, nl + 1);
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
        if (!parse_agy_stream_line(line, out, ms)) {
            parse_err = true;
            return false;
        }
        if (out.forbidden_step) return false;
        nl = pending.find('\n');
    }
    return true;
}

#ifdef _WIN32
bool is_cleared_env_w(const std::wstring& entry) {
    const std::size_t eq = entry.find(L'=');
    if (eq == std::wstring::npos || eq == 0) return false;
    const std::wstring key = entry.substr(0, eq);
    for (const char* name : kClearedEnv) {
        std::wstring wn;
        if (utf8_to_wide_strict(name, wn) && _wcsicmp(key.c_str(), wn.c_str()) == 0) return true;
    }
    return false;
}

std::vector<wchar_t> build_filtered_env_block() {
    std::vector<wchar_t> block;
    LPWCH raw = GetEnvironmentStringsW();
    if (raw == nullptr) return block;
    for (const wchar_t* p = raw; *p != L'\0';) {
        std::wstring entry(p);
        p += entry.size() + 1;
        if (!is_cleared_env_w(entry)) {
            block.insert(block.end(), entry.begin(), entry.end());
            block.push_back(L'\0');
        }
    }
    FreeEnvironmentStringsW(raw);
    block.push_back(L'\0');
    return block;
}
#endif

}  // namespace

#ifdef _WIN32
int spawn_agy_native(const std::vector<std::string>& argv,
                     const std::filesystem::path& jail_dir,
                     const std::string& ndjson_line,
                     AgyOutcome& out) {
    std::wstring cmdline;
    for (std::size_t i = 0; i < argv.size(); ++i) {
        std::wstring warg;
        if (!utf8_to_wide_strict(argv[i], warg)) return 2;
        if (i > 0) cmdline.push_back(L' ');
        cmdline += quote_windows_arg(warg);
    }
    std::wstring wcwd;
    if (!utf8_to_wide_strict(jail_dir.u8string(), wcwd)) return 2;
    SECURITY_ATTRIBUTES sa{};
    sa.nLength = sizeof(sa);
    sa.bInheritHandle = TRUE;
    HANDLE in_r = INVALID_HANDLE_VALUE, in_w = INVALID_HANDLE_VALUE;
    HANDLE out_r = INVALID_HANDLE_VALUE, out_w = INVALID_HANDLE_VALUE;
    HANDLE err_r = INVALID_HANDLE_VALUE, err_w = INVALID_HANDLE_VALUE;
    if (!CreatePipe(&in_r, &in_w, &sa, 0) || !CreatePipe(&out_r, &out_w, &sa, 0) ||
        !CreatePipe(&err_r, &err_w, &sa, 0)) {
        for (HANDLE h : {in_r, in_w, out_r, out_w, err_r, err_w})
            if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
        return 1;
    }
    SetHandleInformation(in_w, HANDLE_FLAG_INHERIT, 0);
    SetHandleInformation(out_r, HANDLE_FLAG_INHERIT, 0);
    SetHandleInformation(err_r, HANDLE_FLAG_INHERIT, 0);
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESTDHANDLES;
    si.hStdInput = in_r;
    si.hStdOutput = out_w;
    si.hStdError = err_w;
    PROCESS_INFORMATION pi{};
    std::vector<wchar_t> env_block = build_filtered_env_block();
    const BOOL ok = CreateProcessW(nullptr, cmdline.data(), nullptr, nullptr, TRUE,
                                   CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT,
                                   env_block.empty() ? nullptr : env_block.data(),
                                   wcwd.c_str(), &si, &pi);
    CloseHandle(in_r);
    CloseHandle(out_w);
    CloseHandle(err_w);
    if (!ok) {
        CloseHandle(in_w);
        CloseHandle(out_r);
        CloseHandle(err_r);
        return 1;
    }
    const auto t0 = std::chrono::steady_clock::now();
    std::thread writer([in_w, &ndjson_line]() {
        std::size_t off = 0;
        while (off < ndjson_line.size()) {
            DWORD wrote = 0;
            const DWORD chunk = static_cast<DWORD>(std::min<std::size_t>(ndjson_line.size() - off, 65536));
            if (!WriteFile(in_w, ndjson_line.data() + off, chunk, &wrote, nullptr) || wrote == 0) break;
            off += wrote;
        }
        CloseHandle(in_w);
    });
    std::thread err_drainer([err_r]() {
        char buf[4096];
        DWORD got = 0;
        while (ReadFile(err_r, buf, sizeof(buf), &got, nullptr) && got > 0) {}
        CloseHandle(err_r);
    });
    std::string pending;
    char buf[8192];
    DWORD got = 0;
    bool parse_err = false;
    while (!out.forbidden_step && !parse_err && ReadFile(out_r, buf, sizeof(buf), &got, nullptr) && got > 0) {
        if (!process_line_chunk(std::string(buf, got), pending, out, t0, parse_err)) break;
    }
    if (!out.forbidden_step && !parse_err && !pending.empty()) {
        if (pending.back() == '\r') pending.pop_back();
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
        if (!parse_agy_stream_line(pending, out, ms)) parse_err = true;
    }
    if (out.forbidden_step || parse_err) TerminateProcess(pi.hProcess, 3);
    WaitForSingleObject(pi.hProcess, 5000);
    DWORD exit_dw = 1;
    GetExitCodeProcess(pi.hProcess, &exit_dw);
    CloseHandle(out_r);
    writer.join();
    err_drainer.join();
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    out.duration_ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
    if (out.forbidden_step) return 3;
    if (parse_err || exit_dw != 0 || !out.saw_result || out.status != "SUCCESS") return 1;
    return 0;
}
#else
int spawn_agy_native(const std::vector<std::string>& argv,
                     const std::filesystem::path& jail_dir,
                     const std::string& ndjson_line,
                     AgyOutcome& out) {
    int in_p[2] = {0, 0};
    int out_p[2] = {0, 0};
    int err_p[2] = {0, 0};
    if (pipe(in_p) != 0 || pipe(out_p) != 0 || pipe(err_p) != 0) return 1;
    const auto t0 = std::chrono::steady_clock::now();
    const pid_t pid = fork();
    if (pid < 0) {
        for (int fd : {in_p[0], in_p[1], out_p[0], out_p[1], err_p[0], err_p[1]}) close(fd);
        return 1;
    }
    if (pid == 0) {
        dup2(in_p[0], STDIN_FILENO);
        dup2(out_p[1], STDOUT_FILENO);
        dup2(err_p[1], STDERR_FILENO);
        for (int fd : {in_p[0], in_p[1], out_p[0], out_p[1], err_p[0], err_p[1]}) close(fd);
        if (chdir(jail_dir.c_str()) != 0) _exit(126);
        for (const char* name : kClearedEnv) unsetenv(name);
        std::vector<char*> cargs;
        cargs.reserve(argv.size() + 1);
        for (const auto& s : argv) cargs.push_back(const_cast<char*>(s.c_str()));
        cargs.push_back(nullptr);
        execvp(cargs[0], cargs.data());
        _exit(127);
    }
    close(in_p[0]);
    close(out_p[1]);
    close(err_p[1]);
    std::thread writer([fd = in_p[1], &ndjson_line]() {
        std::size_t off = 0;
        while (off < ndjson_line.size()) {
            const ssize_t n = write(fd, ndjson_line.data() + off, ndjson_line.size() - off);
            if (n <= 0) break;
            off += static_cast<std::size_t>(n);
        }
        close(fd);
    });
    std::thread err_drainer([fd = err_p[0]]() {
        char buf[4096];
        while (read(fd, buf, sizeof(buf)) > 0) {}
        close(fd);
    });
    std::string pending;
    char buf[8192];
    bool parse_err = false;
    while (!out.forbidden_step && !parse_err) {
        const ssize_t n = read(out_p[0], buf, sizeof(buf));
        if (n <= 0) break;
        if (!process_line_chunk(std::string(buf, static_cast<std::size_t>(n)), pending, out, t0, parse_err)) break;
    }
    if (!out.forbidden_step && !parse_err && !pending.empty()) {
        if (pending.back() == '\r') pending.pop_back();
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
        if (!parse_agy_stream_line(pending, out, ms)) parse_err = true;
    }
    if (out.forbidden_step || parse_err) kill(pid, SIGKILL);
    close(out_p[0]);
    writer.join();
    err_drainer.join();
    int wstatus = 0;
    while (waitpid(pid, &wstatus, 0) < 0 && errno == EINTR) {}
    out.duration_ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
    if (out.forbidden_step) return 3;
    if (!WIFEXITED(wstatus)) return 1;
    const int child_rc = WEXITSTATUS(wstatus);
    if (parse_err || child_rc != 0 || !out.saw_result || out.status != "SUCCESS") return 1;
    return 0;
}
#endif

}  // namespace native_arena
