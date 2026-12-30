#include "cmd_agy_local.hpp"
#include "cmd_audit_run.hpp"
#include "cmd_run_utf8.hpp"
#include "cmd_self_test.hpp"
#include "cmd_summarize_run.hpp"
#include "cmd_verify_parity.hpp"

#include <iostream>
#include <string>
#include <vector>

namespace {

void print_usage() {
    std::cerr
        << "native_arena_cli (ISO C++17 zero-dependency arena utility)\n"
        << "Usage:\n"
        << "  native_arena_cli run-utf8 [--env-file-or-stdin-key <ENV_NAME>] -- <exe> [args...]\n"
        << "  native_arena_cli verify-parity <dirA> <dirB> [manifest.json] [--check-manifest <file.json>]\n"
        << "  native_arena_cli audit-run <run_dir> [--require-wire-matches] [--strict-admission] [--require-hash-chain]\n"
        << "                             [--min-turns N] [--expected-models 0=m0,1=m1,...] [--min-seats K]\n"
        << "  native_arena_cli summarize-run <run_dir>\n"
        << "  native_arena_cli agy-local [--model <slug>] (--prompt <text> | --prompt-file <utf8.txt>) [--schema-file <schema.json>] [--agy-bin <path>] [--out <result.json>]\n"
        << "  native_arena_cli self-test\n";
}

}  // namespace

int main(int argc, char* argv[]) {
    if (argc < 2) {
        print_usage();
        return 2;
    }

    const std::string self_exe = argv[0];
    const std::string command = argv[1];
    std::vector<std::string> rest;
    rest.reserve(static_cast<std::size_t>(argc - 2));
    for (int i = 2; i < argc; ++i) {
        rest.emplace_back(argv[i]);
    }

    if (command == "--help" || command == "-h" || command == "help") {
        print_usage();
        return 0;
    }
    if (command == "run-utf8") {
        return native_arena::cmd_run_utf8(rest);
    }
    if (command == "verify-parity") {
        return native_arena::cmd_verify_parity(rest);
    }
    if (command == "audit-run") {
        return native_arena::cmd_audit_run(rest);
    }
    if (command == "summarize-run") {
        return native_arena::cmd_summarize_run(rest);
    }
    if (command == "agy-local") {
        return native_arena::cmd_agy_local(rest);
    }
    if (command == "__selftest-mock-agy") {
        return native_arena::cmd_selftest_mock_agy(rest);
    }
    if (command == "self-test") {
        return native_arena::cmd_self_test(self_exe);
    }
    if (command == "__selftest-child") {
        return native_arena::cmd_selftest_child(rest);
    }

    std::cerr << "native_arena_cli: unknown command: " << command << "\n";
    print_usage();
    return 2;
}
