#include "cmd_agy_local.hpp"
#include "cmd_self_test.hpp"

#include "cmd_audit_run.hpp"
#include "cmd_self_test_usage.hpp"
#include "cmd_self_test_action_pages.hpp"
#include "cmd_self_test_action_scan.hpp"
#include "cmd_self_test_crosscheck.hpp"
#include "cmd_self_test_gzip.hpp"
#include "cmd_summarize_run.hpp"
#include "cmd_verify_parity.hpp"
#include "json_mini.hpp"
#include "sha256.hpp"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iostream>
#include <sstream>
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
#include <process.h>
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

namespace fs = std::filesystem;

struct TempDirGuard {
    fs::path path;
    explicit TempDirGuard(const std::string& tag) {
        const auto now = std::chrono::steady_clock::now().time_since_epoch().count();
#ifdef _WIN32
        const unsigned long pid = static_cast<unsigned long>(GetCurrentProcessId());
#else
        const unsigned long pid = static_cast<unsigned long>(getpid());
#endif
        path = fs::temp_directory_path() / ("native_arena_cli_st_" + tag + "_" + std::to_string(pid) + "_" + std::to_string(now));
        std::error_code ec;
        if (!fs::create_directory(path, ec)) {
            throw fs::filesystem_error("Cannot reserve private test directory", path,
                                       ec ? ec : std::make_error_code(std::errc::file_exists));
        }
    }
    TempDirGuard(const TempDirGuard&) = delete;
    TempDirGuard& operator=(const TempDirGuard&) = delete;
    ~TempDirGuard() {
        std::error_code ec;
        fs::remove_all(path, ec);
    }
};

void write_file(const fs::path& p, const std::string& content) {
    std::error_code ec;
    fs::create_directories(p.parent_path(), ec);
    std::ofstream out(p, std::ios::binary | std::ios::trunc);
    out.write(content.data(), static_cast<std::streamsize>(content.size()));
}

bool check(bool cond, const std::string& label, int& passed, int& failed) {
    if (cond) {
        ++passed;
        std::cout << "[PASS] " << label << "\n";
        return true;
    }
    ++failed;
    std::cout << "[FAIL] " << label << "\n";
    return false;
}

std::string make_valid_llm_row(int seat, int turn, const std::string& model,
                               bool wire = true, int status = 200,
                               bool stream = false, const std::string& served = "") {
    const std::string srv = served.empty() ? model : served;
    std::ostringstream os;
    os << "{\"EmpireIndex\":" << seat
       << ",\"Turn\":" << turn
       << ",\"RequestedModel\":" << json_quote(model)
       << ",\"ServedModel\":" << json_quote(srv)
       << ",\"StreamRequested\":" << (stream ? "true" : "false")
       << ",\"SseChunkCount\":0"
       << ",\"HttpStatusCode\":" << status
       << ",\"Succeeded\":true"
       << ",\"WireMatches\":" << (wire ? "true" : "false")
       << ",\"PromptTokens\":100,\"CachedTokens\":20,\"CompletionTokens\":30,\"ReasoningTokens\":10,\"TotalTokens\":140"
       << ",\"TotalElapsedMs\":123.5}";
    return os.str();
}

void write_4seat_2turn_calls(const fs::path& run_dir) {
    std::ostringstream os;
    for (int t = 420; t <= 421; ++t) {
        os << make_valid_llm_row(0, t, "deepseek-v4.1-flash-1214") << "\n";
        os << make_valid_llm_row(1, t, "qwen4-max") << "\n";
        os << make_valid_llm_row(2, t, "deepseek-v4.1-flash-1214") << "\n";
        os << make_valid_llm_row(3, t, "qwen4-max") << "\n";
    }
    write_file(run_dir / "llm_calls.jsonl", os.str());
}

bool spawn_run_utf8_selftest(const std::string& exe_path,
                             std::string& out_stdout,
                             std::string& out_stderr,
                             int& out_exit) {
    const std::string dummy_token = "SYNTHETIC_SELFTEST_ENV_TOKEN_42";
    const std::string env_name = "NATIVE_CLI_SELFTEST_TOKEN";
    const std::string expected_len = std::to_string(dummy_token.size());
    const std::string expected_exit = "42";
    const std::string payload = dummy_token + "\n";

#ifdef _WIN32
    auto utf8_to_wide = [](const std::string& u, std::wstring& w) -> bool {
        const int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, u.data(), static_cast<int>(u.size()), nullptr, 0);
        if (n <= 0) return false;
        w.resize(static_cast<std::size_t>(n));
        return MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, u.data(), static_cast<int>(u.size()), &w[0], n) == n;
    };
    auto quote_w = [](const std::wstring& a) -> std::wstring {
        if (!a.empty() && a.find_first_of(L" \t\"") == std::wstring::npos) return a;
        std::wstring r = L"\"";
        for (std::size_t i = 0; i < a.size(); ++i) {
            std::size_t bs = 0;
            while (i < a.size() && a[i] == L'\\') { ++i; ++bs; }
            if (i == a.size()) { r.append(bs * 2, L'\\'); break; }
            if (a[i] == L'"') { r.append(bs * 2 + 1, L'\\'); r.push_back(L'"'); }
            else { r.append(bs, L'\\'); r.push_back(a[i]); }
        }
        r.push_back(L'"');
        return r;
    };
    std::vector<std::string> argv = {
        exe_path, "run-utf8", "--env-file-or-stdin-key", env_name,
        "--", exe_path, "__selftest-child", env_name, expected_len, expected_exit
    };
    std::wstring cmd;
    for (std::size_t i = 0; i < argv.size(); ++i) {
        std::wstring wa;
        if (!utf8_to_wide(argv[i], wa)) return false;
        if (i > 0) cmd.push_back(L' ');
        cmd += quote_w(wa);
    }
    SECURITY_ATTRIBUTES sa{};
    sa.nLength = sizeof(sa);
    sa.bInheritHandle = TRUE;
    HANDLE in_r = nullptr, in_w = nullptr, out_r = nullptr, out_w = nullptr, err_r = nullptr, err_w = nullptr;
    if (!CreatePipe(&in_r, &in_w, &sa, 0) || !CreatePipe(&out_r, &out_w, &sa, 0) || !CreatePipe(&err_r, &err_w, &sa, 0)) {
        if (in_r) CloseHandle(in_r);
        if (in_w) CloseHandle(in_w);
        if (out_r) CloseHandle(out_r);
        if (out_w) CloseHandle(out_w);
        if (err_r) CloseHandle(err_r);
        if (err_w) CloseHandle(err_w);
        return false;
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
    std::vector<wchar_t> cmd_mut(cmd.begin(), cmd.end());
    cmd_mut.push_back(L'\0');
    const BOOL ok = CreateProcessW(nullptr, cmd_mut.data(), nullptr, nullptr, TRUE, 0, nullptr, nullptr, &si, &pi);
    CloseHandle(in_r);
    CloseHandle(out_w);
    CloseHandle(err_w);
    if (!ok) {
        CloseHandle(in_w);
        CloseHandle(out_r);
        CloseHandle(err_r);
        return false;
    }
    DWORD wrote = 0;
    WriteFile(in_w, payload.data(), static_cast<DWORD>(payload.size()), &wrote, nullptr);
    CloseHandle(in_w);
    auto drain = [](HANDLE h, std::string& dst) {
        char buf[1024];
        for (;;) {
            DWORD got = 0;
            if (!ReadFile(h, buf, static_cast<DWORD>(sizeof(buf)), &got, nullptr) || got == 0) break;
            dst.append(buf, static_cast<std::size_t>(got));
        }
    };
    std::thread t1(drain, out_r, std::ref(out_stdout));
    std::thread t2(drain, err_r, std::ref(out_stderr));
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD code = 1;
    GetExitCodeProcess(pi.hProcess, &code);
    t1.join();
    t2.join();
    CloseHandle(out_r);
    CloseHandle(err_r);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    out_exit = static_cast<int>(code);
    return true;
#else
    int in_p[2] = {0, 0};
    int out_p[2] = {0, 0};
    int err_p[2] = {0, 0};
    if (pipe(in_p) != 0 || pipe(out_p) != 0 || pipe(err_p) != 0) {
        return false;
    }
    const pid_t pid = fork();
    if (pid < 0) {
        return false;
    }
    if (pid == 0) {
        dup2(in_p[0], STDIN_FILENO);
        dup2(out_p[1], STDOUT_FILENO);
        dup2(err_p[1], STDERR_FILENO);
        close(in_p[0]); close(in_p[1]);
        close(out_p[0]); close(out_p[1]);
        close(err_p[0]); close(err_p[1]);
        std::vector<std::string> argv = {
            exe_path, "run-utf8", "--env-file-or-stdin-key", env_name,
            "--", exe_path, "__selftest-child", env_name, expected_len, expected_exit
        };
        std::vector<char*> cargv;
        for (auto& a : argv) cargv.push_back(const_cast<char*>(a.c_str()));
        cargv.push_back(nullptr);
        execvp(exe_path.c_str(), cargv.data());
        _exit(127);
    }
    close(in_p[0]);
    close(out_p[1]);
    close(err_p[1]);
    const ssize_t ignored = write(in_p[1], payload.data(), payload.size());
    (void)ignored;
    close(in_p[1]);

    bool o_open = true, e_open = true;
    char buf[1024];
    while (o_open || e_open) {
        struct pollfd fds[2]{};
        nfds_t cnt = 0;
        int oi = 0, ei = 0;
        if (o_open) { oi = static_cast<int>(cnt); fds[cnt++] = {out_p[0], POLLIN, 0}; }
        if (e_open) { ei = static_cast<int>(cnt); fds[cnt++] = {err_p[0], POLLIN, 0}; }
        const int r = poll(fds, cnt, 2000);
        if (r <= 0) { if (r < 0 && errno == EINTR) continue; break; }
        if (o_open && (fds[oi].revents & (POLLIN | POLLHUP | POLLERR))) {
            const ssize_t g = read(out_p[0], buf, sizeof(buf));
            if (g > 0) out_stdout.append(buf, static_cast<std::size_t>(g));
            else if (g == 0 || errno != EINTR) o_open = false;
        }
        if (e_open && (fds[ei].revents & (POLLIN | POLLHUP | POLLERR))) {
            const ssize_t g = read(err_p[0], buf, sizeof(buf));
            if (g > 0) out_stderr.append(buf, static_cast<std::size_t>(g));
            else if (g == 0 || errno != EINTR) e_open = false;
        }
    }
    close(out_p[0]);
    close(err_p[0]);
    int st = 0;
    waitpid(pid, &st, 0);
    out_exit = WIFEXITED(st) ? WEXITSTATUS(st) : 1;
    return true;
#endif
}

}  // namespace

int cmd_self_test(const std::string& self_exe_path) {
    int passed = 0;
    int failed = 0;

    // 1. FIPS 180-4 SHA-256 vectors.
    check(Sha256::hash_string("") ==
              "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
          "sha256 empty string FIPS vector", passed, failed);
    check(Sha256::hash_string("abc") ==
              "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
          "sha256 'abc' FIPS vector", passed, failed);
    check(Sha256::hash_string("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq") ==
              "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1",
          "sha256 448-bit FIPS vector", passed, failed);
    {
        Sha256 ctx;
        const std::string block(1000, 'a');
        for (int i = 0; i < 1000; ++i) ctx.update(block);
        check(Sha256::to_hex_lower(ctx.finalize()) ==
                  "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0",
              "sha256 1M 'a' FIPS vector", passed, failed);
    }

    // 2. Strict JSON parser checks.
    {
        JsonValue v;
        std::string err;
        check(parse_json_strict("{\"s\":\"\\u4e2d\\uD83C\\uDFAE\",\"n\":42,\"b\":true}", v, err) &&
                  v.find("s")->str_val == "\xE4\xB8\xAD\xF0\x9F\x8E\xAE" &&
                  v.find("n")->is_int() && v.find("n")->int_val == 42 &&
                  v.find("b")->is_bool() && v.find("b")->bool_val,
              "json surrogate pair + int/bool typing", passed, failed);
        check(!parse_json_strict("{\"a\":1,\"a\":2}", v, err),
              "json duplicate key rejected", passed, failed);
        check(!parse_json_strict("{\"a\":NaN}", v, err),
              "json NaN rejected", passed, failed);
    }

    // 3. verify-parity checks (ignored dirs/files, manifest write + check, diff detection).
    {
        TempDirGuard tmp("parity");
        const fs::path da = tmp.path / "a";
        const fs::path db = tmp.path / "b";
        const fs::path manifest = tmp.path / "manifest.json";
        write_file(da / "sub" / "hello.txt", "world-utf8-\xE4\xB8\xAD");
        write_file(db / "sub" / "hello.txt", "world-utf8-\xE4\xB8\xAD");
        write_file(da / "bin" / "junk.dll", "A");
        write_file(db / "obj" / "junk.obj", "B");
        write_file(da / "runs" / "r1.log", "C");
        write_file(da / ".pytest_cache" / "x", "D");
        write_file(db / "__pycache__" / "y.pyc", "E");
        write_file(da / ".DS_Store", "F");
        write_file(db / "._appledouble", "G");

        const fs::path flat_manifest = tmp.path / "source.sha256.json";
        const fs::path bad_manifest = tmp.path / "bad_manifest.json";
        std::string hello_sha = Sha256::hash_string("world-utf8-\xE4\xB8\xAD");
        for (char& ch : hello_sha) {
            if (ch >= 'a' && ch <= 'f') ch = static_cast<char>(ch - ('a' - 'A'));
        }
        const std::string flat_content = "{\"sub/hello.txt\": \"" + hello_sha + "\"}\n";
        write_file(flat_manifest, flat_content);
        write_file(bad_manifest, "{\"schema\":\"bogus\",\"fileCount\":1}\n");

        const fs::path missing_manifest = tmp.path / "missing.sha256.json";
        const fs::path bad_hash_manifest = tmp.path / "corrupt.sha256.json";
        const fs::path dup_manifest = tmp.path / "dup.sha256.json";
        write_file(bad_hash_manifest, "{\"sub/hello.txt\": \"" + std::string(64, '0') + "\"}\n");
        write_file(dup_manifest, "{\"sub/hello.txt\": \"" + hello_sha + "\", \"sub\\\\hello.txt\": \"" + hello_sha + "\"}\n");

        std::ostringstream null_out;
        std::ostringstream flat_out;
        std::ostringstream miss_out;
        std::streambuf* old_buf = std::cout.rdbuf(null_out.rdbuf());
        const int rc_eq = cmd_verify_parity({da.string(), db.string(), "--write-manifest", manifest.string()});
        const int rc_man = cmd_verify_parity({da.string(), db.string(), "--check-manifest", manifest.string()});
        std::cout.rdbuf(flat_out.rdbuf());
        const int rc_flat_pos = cmd_verify_parity({da.string(), db.string(), flat_manifest.string()});
        std::cout.rdbuf(null_out.rdbuf());
        const int rc_flat_flag = cmd_verify_parity({da.string(), db.string(), "--check-manifest", flat_manifest.string()});
        std::cout.rdbuf(miss_out.rdbuf());
        const int rc_miss_pos = cmd_verify_parity({da.string(), db.string(), missing_manifest.string()});
        const int rc_miss_flag = cmd_verify_parity({da.string(), db.string(), "--check-manifest", missing_manifest.string()});
        std::cout.rdbuf(null_out.rdbuf());
        const int rc_bad_man = cmd_verify_parity({da.string(), db.string(), "--check-manifest", bad_manifest.string()});
        const int rc_bad_hash = cmd_verify_parity({da.string(), db.string(), "--check-manifest", bad_hash_manifest.string()});
        const int rc_dup_man = cmd_verify_parity({da.string(), db.string(), "--check-manifest", dup_manifest.string()});
        write_file(db / "sub" / "hello.txt", "DIFF");
        const int rc_diff = cmd_verify_parity({da.string(), db.string()});
        std::cout.rdbuf(old_buf);

        std::string flat_after;
        {
            std::ifstream f_in(flat_manifest, std::ios::binary);
            std::ostringstream f_ss;
            f_ss << f_in.rdbuf();
            flat_after = f_ss.str();
        }
        std::error_code miss_ec;
        const bool miss_created = fs::exists(missing_manifest, miss_ec);

        check(rc_eq == 0, "verify-parity --write-manifest ignoring build/cache/mac junk", passed, failed);
        check(rc_man == 0, "verify-parity --check-manifest wrapped matches", passed, failed);
        check(rc_flat_pos == 0 && rc_flat_flag == 0 && flat_after == flat_content &&
                  flat_out.str().find("\"manifestFormat\": \"flat\"") != std::string::npos &&
                  flat_out.str().find("\"manifestMode\": \"check\"") != std::string::npos,
              "verify-parity validates flat source.sha256.json without overwriting", passed, failed);
        check(rc_miss_pos == 1 && rc_miss_flag == 1 && !miss_created &&
                  miss_out.str().find("\"manifestMode\": \"check\"") != std::string::npos,
              "verify-parity fails closed on missing manifest (never writes)", passed, failed);
        check(rc_bad_man == 1 && rc_bad_hash == 1 && rc_dup_man == 1,
              "verify-parity rejects invalid, corrupted-hash, and duplicate-path manifests", passed, failed);
        check(rc_diff == 1, "verify-parity detects byte mismatch", passed, failed);
    }

    // 4. audit-run checks.
    {
        TempDirGuard tmp("audit");
        const fs::path r_ok = tmp.path / "ok";
        write_4seat_2turn_calls(r_ok);
        write_file(r_ok / "notes.txt", "clean run log\n");
        std::ostringstream out;
        AuditRunOptions opts;
        opts.run_dir = r_ok.string();
        opts.require_wire_matches = true;
        opts.min_turns = 2;
        const int rc_ok = run_audit_to_stream(opts, out);
        check(rc_ok == 0 && out.str().find("\"zeroCallsTo1017\": true") != std::string::npos &&
                  out.str().find("\"wireMatchesAllTrue\": true") != std::string::npos,
              "audit-run passes valid 4-seat 2-turn wire-matched run", passed, failed);

        run_usage_selftest(tmp.path, write_file, check,
                           [](int turn) { return make_valid_llm_row(0, turn, "m"); }, passed, failed);
        run_action_page_selftest(tmp.path, write_file, check, passed, failed);
        run_action_page_scan_selftest(tmp.path, write_file, check,
            [](int turn) { return make_valid_llm_row(0, turn, "m"); }, passed, failed);

        const fs::path r_wire = tmp.path / "bad_wire";
        write_file(r_wire / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m", false) + "\n");
        out.str("");
        opts.run_dir = r_wire.string();
        opts.min_turns = 1;
        opts.min_seats = 1;
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("LLM_WIRE_MATCH_FAILED") != std::string::npos,
              "audit-run fails WireMatches=false", passed, failed);

        const fs::path r_1017 = tmp.path / "bad_1017";
        write_file(r_1017 / "llm_calls.jsonl", make_valid_llm_row(0, 1, "deepseek-1017") + "\n");
        out.str("");
        opts.run_dir = r_1017.string();
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("CALL_TO_1017") != std::string::npos &&
                  out.str().find("\"zeroCallsTo1017\": false") != std::string::npos,
              "audit-run fails 1017 model hit", passed, failed);

        const fs::path r_srv = tmp.path / "bad_srv";
        write_file(r_srv / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a", true, 200, false, "m-b") + "\n");
        out.str("");
        opts.run_dir = r_srv.string();
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("LLM_SERVED_NE_REQUESTED") != std::string::npos,
              "audit-run fails ServedModel != RequestedModel", passed, failed);

        const fs::path r_http = tmp.path / "bad_http";
        write_file(r_http / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a", true, 500) + "\n");
        out.str("");
        opts.run_dir = r_http.string();
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("LLM_HTTP_STATUS_NOT_200") != std::string::npos,
              "audit-run fails HttpStatusCode != 200", passed, failed);

        const fs::path r_stream = tmp.path / "bad_stream";
        write_file(r_stream / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a", true, 200, true) + "\n");
        out.str("");
        opts.run_dir = r_stream.string();
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("LLM_STREAM_REQUESTED_TRUE_OR_MISSING") != std::string::npos,
              "audit-run fails StreamRequested=true", passed, failed);

        const fs::path r_turns = tmp.path / "bad_turns";
        write_4seat_2turn_calls(r_turns);
        out.str("");
        opts.run_dir = r_turns.string();
        opts.min_turns = 3;
        opts.min_seats = 4;
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("MISSING_SEAT_TURNS") != std::string::npos,
              "audit-run fails insufficient turn progression", passed, failed);

        const fs::path r_sec = tmp.path / "bad_secret";
        write_file(r_sec / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a") + "\n");
        const std::string fake_secret = std::string("sk-") + "st-" + "FAKE_SELFTEST_TOKEN_0000";
        write_file(r_sec / "leak.log", "oops " + fake_secret + "\n");
        out.str("");
        opts.run_dir = r_sec.string();
        opts.min_turns = 1;
        opts.min_seats = 1;
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("\"secretLeakCount\": 2") != std::string::npos &&
                  out.str().find("sk_st_prefix") != std::string::npos &&
                  out.str().find("sk_long_key") != std::string::npos &&
                  out.str().find(fake_secret) == std::string::npos,
              "audit-run detects sk_st_prefix + sk_long_key without echoing secret value", passed, failed);

        const fs::path r_short_sec = tmp.path / "bad_secret_short";
        write_file(r_short_sec / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a") + "\n");
        const std::string short_secret = std::string("sk-") + "st-" + "TEST01";
        write_file(r_short_sec / "leak.log", "short " + short_secret + "\n");
        out.str("");
        opts.run_dir = r_short_sec.string();
        check(run_audit_to_stream(opts, out) == 1 &&
                  out.str().find("\"secretLeakCount\": 1") != std::string::npos &&
                  out.str().find(short_secret) == std::string::npos,
              "audit-run detects short sk_st_prefix leak without echoing value", passed, failed);

        const fs::path r_det = tmp.path / "detector_line_ok";
        write_file(r_det / "llm_calls.jsonl", make_valid_llm_row(0, 1, "m-a") + "\n");
        write_file(r_det / "audit.txt",
                   std::string("SECRET_PATTERNS re.compile(r\"") + "sk-" + "st-[A-Za-z0-9_-]*\")\n");
        out.str("");
        opts.run_dir = r_det.string();
        check(run_audit_to_stream(opts, out) == 0 &&
                  out.str().find("\"secretLeakCount\": 0") != std::string::npos,
              "audit-run ignores explicit detector regex definition line", passed, failed);

        const fs::path r_ext = tmp.path / "extras_ok";
        write_4seat_2turn_calls(r_ext);
        for (int t = 420; t <= 421; ++t) {
            for (int s = 0; s < 4; ++s) {
                const std::string tp = "turn_0" + std::to_string(t);
                write_file(r_ext / "turns" / tp / ("empire_" + std::to_string(s)) / "session_complete.marker", "ok\n");
            }
        }
        const std::string row1_base = "{\"EmpireIndex\":0,\"OrderType\":\"OrderBuyAllTradeResourceAccesses\",\"PhaseKind\":\"Interactive\",\"Turn\":420,\"prevHash\":\"\"}";
        const std::string row1_hash = Sha256::hash_string(row1_base);
        const std::string row1 = row1_base.substr(0, row1_base.size() - 1) + ",\"hash\":\"" + row1_hash + "\"}";
        const std::string row2_base = "{\"EmpireIndex\":1,\"Note\":\"\xE4\xB8\xAD\",\"PhaseKind\":\"BarrierRelease\",\"Turn\":420,\"prevHash\":\"" + row1_hash + "\"}";
        const std::string row2_hash = Sha256::hash_string(row2_base);
        const std::string row2 = row2_base.substr(0, row2_base.size() - 1) + ",\"hash\":\"" + row2_hash + "\"}";
        write_file(r_ext / "action_audit.jsonl", row1 + "\n" + row2 + "\n");
        write_file(r_ext / "native_scoreboard.json",
                   "{\"NumberOfMajorEmpires\":4,\"NativeTieBreakRuleMatched\":true,"
                   "\"FinalScoreboard\":{\"RankedEmpireIndexes\":[3,1,2,0],\"FinalFamePerEmpireIndex\":[50,100.1,80.9,100.9]}}\n");
        write_file(r_ext / "match_manifest.json",
                   "{\"Status\":\"Completed\",\"TotalTurnsCompleted\":2,\"ConfirmedGameEnd\":false,"
                   "\"RedactedConfig\":{\"DefaultModelProfile\":{\"Model\":\"qwen4-max\"}}}\n");
        out.str("");
        AuditRunOptions ext_opts;
        ext_opts.run_dir = r_ext.string();
        ext_opts.require_wire_matches = true;
        ext_opts.require_scoreboard = true;
        ext_opts.require_action_audit = true;
        ext_opts.min_turns = 2;
        check(run_audit_to_stream(ext_opts, out) == 0 &&
                  out.str().find("\"hashChainValid\":true") != std::string::npos &&
                  out.str().find("\"b1BuyAllTradeCount\":1") != std::string::npos &&
                  out.str().find("\"scoreboardRuleMatched\":true") != std::string::npos &&
                  out.str().find("\"markersFound\":8") != std::string::npos,
              "audit-run extras pass hash-chain, B1, scoreboard tie-break, manifest, markers", passed, failed);

        write_file(r_ext / "action_audit.jsonl", row1 + "\n" + row2_base.substr(0, row2_base.size() - 1) + ",\"hash\":\"" + std::string(64, 'a') + "\"}\n");
        write_file(r_ext / "native_scoreboard.json",
                   "{\"NumberOfMajorEmpires\":4,\"FinalScoreboard\":{\"RankedEmpireIndexes\":[1,3,2,0],\"FinalFamePerEmpireIndex\":[50,100.1,80.9,100.9]}}\n");
        write_file(r_ext / "match_manifest.json",
                   "{\"RedactedConfig\":{\"EmpireModelOverrides\":{\"2\":{\"Model\":\"deepseek-1017\"}}}}\n");
        std::error_code rm_ec;
        fs::remove(r_ext / "turns" / "turn_0421" / "empire_3" / "session_complete.marker", rm_ec);
        out.str("");
        check(run_audit_to_stream(ext_opts, out) == 1 &&
                  out.str().find("ACTION_AUDIT_HASH_MISMATCH") != std::string::npos &&
                  out.str().find("SCOREBOARD_TIE_BREAK_MISMATCH") != std::string::npos &&
                  out.str().find("MANIFEST_MODEL_1017") != std::string::npos &&
                  out.str().find("MISSING_SESSION_COMPLETE_MARKERS") != std::string::npos,
              "audit-run extras detect tamper, tie-break, manifest 1017, missing marker", passed, failed);
    }

    // 5. run-utf8 child spawning + piped secret + raw UTF-8 forwarding + exit code preservation.
    {
        std::string child_out;
        std::string child_err;
        int child_exit = 0;
        const bool spawned = spawn_run_utf8_selftest(self_exe_path, child_out, child_err, child_exit);
        const std::string expected_out =
            "UTF8_OK:\xE4\xB8\xAD\xE6\x96\x87\xE6\xB5\x8B\xE8\xAF\x95:\xF0\x9F\x8E\xAE\n";
        const std::string expected_err =
            "UTF8_ERR:\xE9\xAA\x8C\xE8\xAF\x81\n";
        check(spawned && child_exit == 42 && child_out == expected_out && child_err == expected_err,
              "run-utf8 piped secret + raw UTF-8 stdout/stderr + exact exit code 42", passed, failed);
    }

    // 6. summarize-run R27 exact primary-key checks.
    run_summarize_selftest(passed, failed);

    // 7. RFC 1951/1952 pure ISO C++17 gzip_inflate self-tests.
    run_gzip_selftest(passed, failed);

    // 8. SR-31 F01 terminal/reference/operator_control crosscheck (18 gaps).
    run_terminal_crosscheck_selftest(passed, failed);

    // 9. SR-35 native C++17 agy-local driver (nested v1.6.4 stream-json + kill on tool/subagent).
    run_agy_local_self_test(self_exe_path, passed, failed);

    std::cout << "SELF-TEST SUMMARY: " << passed << " passed, " << failed << " failed\n";
    return failed == 0 ? 0 : 1;
}

}  // namespace native_arena
