#pragma once

#include <string>
#include <vector>

namespace native_arena {

void secure_zero_string(std::string& s);
bool is_valid_env_name(const std::string& name);
bool trim_and_validate_secret(std::string& raw, std::string& out_error);
bool read_env_value_utf8(const std::string& env_name, std::string& out_val);
bool read_stdin_key_if_piped(std::string& out_val, bool& out_was_piped, std::string& out_error);

#ifdef _WIN32
void secure_zero_wstring(std::wstring& s);
bool utf8_to_wide_strict(const std::string& utf8, std::wstring& out);
bool wide_to_utf8_strict(const std::wstring& wide, std::string& out);
std::wstring quote_windows_arg(const std::wstring& arg);
std::vector<wchar_t> build_child_env_block(const std::wstring& key_name,
                                           const std::wstring& key_val,
                                           bool inject_key);
#endif

}  // namespace native_arena
