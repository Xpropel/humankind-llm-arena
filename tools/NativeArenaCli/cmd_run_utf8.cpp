#include "cmd_run_utf8.hpp"

#include "run_utf8_env.hpp"

#include <cstddef>
#include <cstdlib>
#include <iostream>
#include <string>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#include <thread>
#else
#include <cerrno>
#include <fcntl.h>
#include <poll.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

namespace native_arena {
namespace {

#ifdef _WIN32

void forward_win_pipe(HANDLE h_read, HANDLE h_dst) {
    char buf[8192];
    for (;;) {
        DWORD got = 0;
        if (!ReadFile(h_read, buf, static_cast<DWORD>(sizeof(buf)), &got, nullptr) || got == 0) {
            break;
        }
        if (h_dst != nullptr && h_dst != INVALID_HANDLE_VALUE) {
            DWORD offset = 0;
            while (offset < got) {
                DWORD wrote = 0;
                if (!WriteFile(h_dst, buf + offset, got - offset, &wrote, nullptr) || wrote == 0) {
                    break;
                }
                offset += wrote;
            }
        }
    }
}

int spawn_and_forward(const std::vector<std::string>& child_args,
                      const std::string& env_name,
                      std::string& secret_value,
                      bool inject_key) {
    std::wstring cmdline;
    for (std::size_t i = 0; i < child_args.size(); ++i) {
        std::wstring warg;
        if (!utf8_to_wide_strict(child_args[i], warg)) {
            secure_zero_string(secret_value);
            std::cerr << "run-utf8: invalid UTF-8 argument\n";
            return 2;
        }
        if (i > 0) {
            cmdline.push_back(L' ');
        }
        cmdline += quote_windows_arg(warg);
    }

    std::wstring wkey_name;
    std::wstring wkey_val;
    if (inject_key) {
        if (!utf8_to_wide_strict(env_name, wkey_name) ||
            !utf8_to_wide_strict(secret_value, wkey_val)) {
            secure_zero_string(secret_value);
            secure_zero_wstring(wkey_val);
            std::cerr << "run-utf8: invalid UTF-8 env key/value\n";
            return 2;
        }
    }
    secure_zero_string(secret_value);

    SECURITY_ATTRIBUTES sa{};
    sa.nLength = sizeof(sa);
    sa.bInheritHandle = TRUE;

    HANDLE out_read = nullptr, out_write = nullptr;
    HANDLE err_read = nullptr, err_write = nullptr;
    if (!CreatePipe(&out_read, &out_write, &sa, 0) ||
        !CreatePipe(&err_read, &err_write, &sa, 0)) {
        secure_zero_wstring(wkey_val);
        if (out_read) CloseHandle(out_read);
        if (out_write) CloseHandle(out_write);
        if (err_read) CloseHandle(err_read);
        if (err_write) CloseHandle(err_write);
        std::cerr << "run-utf8: CreatePipe failed\n";
        return 1;
    }
    SetHandleInformation(out_read, HANDLE_FLAG_INHERIT, 0);
    SetHandleInformation(err_read, HANDLE_FLAG_INHERIT, 0);

    HANDLE h_in = inject_key
        ? CreateFileW(L"NUL", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                      &sa, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr)
        : GetStdHandle(STD_INPUT_HANDLE);

    std::vector<wchar_t> env_block = build_child_env_block(wkey_name, wkey_val, inject_key);
    secure_zero_wstring(wkey_val);

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESTDHANDLES;
    si.hStdInput = h_in;
    si.hStdOutput = out_write;
    si.hStdError = err_write;

    PROCESS_INFORMATION pi{};
    std::vector<wchar_t> cmd_mut(cmdline.begin(), cmdline.end());
    cmd_mut.push_back(L'\0');

    const BOOL ok = CreateProcessW(
        nullptr, cmd_mut.data(), nullptr, nullptr, TRUE,
        CREATE_UNICODE_ENVIRONMENT, env_block.data(), nullptr, &si, &pi);

    if (!env_block.empty()) {
        SecureZeroMemory(env_block.data(), env_block.size() * sizeof(wchar_t));
    }
    CloseHandle(out_write);
    CloseHandle(err_write);
    if (inject_key && h_in != nullptr && h_in != INVALID_HANDLE_VALUE) {
        CloseHandle(h_in);
    }

    if (!ok) {
        const DWORD le = GetLastError();
        CloseHandle(out_read);
        CloseHandle(err_read);
        std::cerr << "run-utf8: CreateProcessW failed (error " << le << ")\n";
        return 127;
    }

    std::thread t_out(forward_win_pipe, out_read, GetStdHandle(STD_OUTPUT_HANDLE));
    std::thread t_err(forward_win_pipe, err_read, GetStdHandle(STD_ERROR_HANDLE));
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD exit_code = 1;
    GetExitCodeProcess(pi.hProcess, &exit_code);
    t_out.join();
    t_err.join();

    CloseHandle(out_read);
    CloseHandle(err_read);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return static_cast<int>(exit_code);
}

bool write_raw_fd(int fd, const char* data, std::size_t len) {
    _setmode(fd, _O_BINARY);
    std::size_t off = 0;
    while (off < len) {
        const int chunk = _write(fd, data + off, static_cast<unsigned int>(len - off));
        if (chunk <= 0) {
            return false;
        }
        off += static_cast<std::size_t>(chunk);
    }
    return true;
}

#else  // POSIX

bool write_raw_fd(int fd, const char* data, std::size_t len) {
    std::size_t off = 0;
    while (off < len) {
        const ssize_t wrote = write(fd, data + off, len - off);
        if (wrote < 0) {
            if (errno == EINTR) {
                continue;
            }
            return false;
        }
        off += static_cast<std::size_t>(wrote);
    }
    return true;
}

int spawn_and_forward(const std::vector<std::string>& child_args,
                      const std::string& env_name,
                      std::string& secret_value,
                      bool inject_key) {
    int out_pipe[2] = {0, 0};
    int err_pipe[2] = {0, 0};
    if (pipe(out_pipe) != 0) {
        secure_zero_string(secret_value);
        std::cerr << "run-utf8: pipe() failed for stdout\n";
        return 1;
    }
    if (pipe(err_pipe) != 0) {
        close(out_pipe[0]);
        close(out_pipe[1]);
        secure_zero_string(secret_value);
        std::cerr << "run-utf8: pipe() failed for stderr\n";
        return 1;
    }

    const pid_t pid = fork();
    if (pid < 0) {
        close(out_pipe[0]);
        close(out_pipe[1]);
        close(err_pipe[0]);
        close(err_pipe[1]);
        secure_zero_string(secret_value);
        std::cerr << "run-utf8: fork() failed\n";
        return 1;
    }

    if (pid == 0) {
        if (inject_key) {
            const int devnull = open("/dev/null", O_RDONLY);
            if (devnull >= 0) {
                dup2(devnull, STDIN_FILENO);
                close(devnull);
            }
            setenv(env_name.c_str(), secret_value.c_str(), 1);
        }
        setenv("PYTHONUTF8", "1", 0);
        setenv("PYTHONIOENCODING", "utf-8", 0);
        dup2(out_pipe[1], STDOUT_FILENO);
        dup2(err_pipe[1], STDERR_FILENO);
        close(out_pipe[0]);
        close(out_pipe[1]);
        close(err_pipe[0]);
        close(err_pipe[1]);

        std::vector<char*> argv;
        argv.reserve(child_args.size() + 1);
        for (const auto& a : child_args) {
            argv.push_back(const_cast<char*>(a.c_str()));
        }
        argv.push_back(nullptr);
        execvp(argv[0], argv.data());
        _exit(127);
    }

    secure_zero_string(secret_value);
    close(out_pipe[1]);
    close(err_pipe[1]);

    bool out_open = true;
    bool err_open = true;
    char buf[8192];
    while (out_open || err_open) {
        struct pollfd fds[2]{};
        nfds_t count = 0;
        int out_idx = 0;
        int err_idx = 0;
        if (out_open) {
            out_idx = static_cast<int>(count);
            fds[count].fd = out_pipe[0];
            fds[count].events = POLLIN;
            ++count;
        }
        if (err_open) {
            err_idx = static_cast<int>(count);
            fds[count].fd = err_pipe[0];
            fds[count].events = POLLIN;
            ++count;
        }
        const int ready = poll(fds, count, 1000);
        if (ready < 0) {
            if (errno == EINTR) {
                continue;
            }
            break;
        }
        if (ready == 0) {
            continue;
        }
        if (out_open && (fds[out_idx].revents & (POLLIN | POLLHUP | POLLERR))) {
            const ssize_t got = read(out_pipe[0], buf, sizeof(buf));
            if (got > 0) {
                write_raw_fd(STDOUT_FILENO, buf, static_cast<std::size_t>(got));
            } else if (got == 0 || errno != EINTR) {
                out_open = false;
            }
        }
        if (err_open && (fds[err_idx].revents & (POLLIN | POLLHUP | POLLERR))) {
            const ssize_t got = read(err_pipe[0], buf, sizeof(buf));
            if (got > 0) {
                write_raw_fd(STDERR_FILENO, buf, static_cast<std::size_t>(got));
            } else if (got == 0 || errno != EINTR) {
                err_open = false;
            }
        }
    }
    close(out_pipe[0]);
    close(err_pipe[0]);

    int status = 0;
    while (waitpid(pid, &status, 0) < 0) {
        if (errno != EINTR) {
            return 1;
        }
    }
    if (WIFEXITED(status)) {
        return WEXITSTATUS(status);
    }
    if (WIFSIGNALED(status)) {
        return 128 + WTERMSIG(status);
    }
    return 1;
}

#endif  // _WIN32

}  // namespace

int cmd_run_utf8(const std::vector<std::string>& args) {
    bool inject_key = false;
    std::string env_name;
    std::size_t cmd_start = args.size();

    for (std::size_t i = 0; i < args.size(); ++i) {
        if (args[i] == "--") {
            cmd_start = i + 1;
            break;
        }
        if (args[i] == "--env-file-or-stdin-key") {
            if (i + 1 >= args.size()) {
                std::cerr << "run-utf8: missing <ENV_NAME> after --env-file-or-stdin-key\n";
                return 2;
            }
            env_name = args[++i];
            inject_key = true;
        } else {
            std::cerr << "run-utf8: unknown option: " << args[i] << "\n";
            return 2;
        }
    }

    if (cmd_start >= args.size()) {
        std::cerr << "run-utf8: expected '-- <exe> [args...]' command\n";
        return 2;
    }

    std::string secret_value;
    if (inject_key) {
        if (!is_valid_env_name(env_name)) {
            std::cerr << "run-utf8: invalid environment variable name\n";
            return 2;
        }
        bool was_piped = false;
        std::string err;
        if (!read_stdin_key_if_piped(secret_value, was_piped, err)) {
            secure_zero_string(secret_value);
            std::cerr << "run-utf8: " << err << "\n";
            return 2;
        }
        if (!trim_and_validate_secret(secret_value, err)) {
            secure_zero_string(secret_value);
            std::cerr << "run-utf8: " << err << "\n";
            return 2;
        }
        if (secret_value.empty()) {
            if (!read_env_value_utf8(env_name, secret_value) ||
                !trim_and_validate_secret(secret_value, err) ||
                secret_value.empty()) {
                secure_zero_string(secret_value);
                std::cerr << "run-utf8: missing secret for " << env_name
                          << " (provide via piped stdin or inherited environment)\n";
                return 2;
            }
        }
    }

    std::vector<std::string> child_args(args.begin() + static_cast<std::ptrdiff_t>(cmd_start),
                                        args.end());
    return spawn_and_forward(child_args, env_name, secret_value, inject_key);
}

int cmd_selftest_child(const std::vector<std::string>& args) {
    if (args.size() != 3) {
        return 2;
    }
    std::string val;
    const bool present = read_env_value_utf8(args[0], val);
    const std::size_t expected_len = static_cast<std::size_t>(std::strtoull(args[1].c_str(), nullptr, 10));
    const bool ok = present && (val.size() == expected_len);
    secure_zero_string(val);
    if (!ok) {
        return 99;
    }
    static const char kUtf8Out[] =
        "UTF8_OK:\xE4\xB8\xAD\xE6\x96\x87\xE6\xB5\x8B\xE8\xAF\x95:\xF0\x9F\x8E\xAE\n";
    static const char kUtf8Err[] =
        "UTF8_ERR:\xE9\xAA\x8C\xE8\xAF\x81\n";
    write_raw_fd(1, kUtf8Out, sizeof(kUtf8Out) - 1);
    write_raw_fd(2, kUtf8Err, sizeof(kUtf8Err) - 1);
    return static_cast<int>(std::strtol(args[2].c_str(), nullptr, 10));
}

}  // namespace native_arena
