#pragma once

#include <string>
#include <vector>

namespace native_arena {

int cmd_agy_local(const std::vector<std::string>& args);
int cmd_selftest_mock_agy(const std::vector<std::string>& args);
void run_agy_local_self_test(const std::string& self_exe_path, int& passed, int& failed);

}  // namespace native_arena
