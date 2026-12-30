#include "cmd_verify_parity.hpp"

#include "json_mini.hpp"
#include "sha256.hpp"

#include <algorithm>
#include <cctype>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <map>
#include <set>
#include <sstream>
#include <string>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#endif

namespace native_arena {
namespace {

namespace fs = std::filesystem;

struct FileEntry {
    std::uintmax_t size = 0;
    std::string sha256;
};

struct DirScan {
    std::map<std::string, FileEntry> files;
    std::vector<std::string> symlinks;
    std::vector<std::string> errors;
};

std::string to_lower_ascii(const std::string& s) {
    std::string out = s;
    for (char& c : out) {
        c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    }
    return out;
}

fs::path utf8_to_path(const std::string& utf8) {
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

std::string path_to_utf8(const fs::path& p) {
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

bool is_ignored_dir_name(const std::string& name) {
    const std::string lower = to_lower_ascii(name);
    return lower == "bin" || lower == "obj" || lower == "runs" ||
           lower == ".pytest_cache" || lower == "__pycache__";
}

bool is_ignored_file_name(const std::string& name) {
    const std::string lower = to_lower_ascii(name);
    if (lower == ".ds_store") {
        return true;
    }
    return name.size() >= 2 && name[0] == '.' && name[1] == '_';
}

void scan_dir_recursive(const fs::path& root, const fs::path& current, DirScan& out) {
    std::error_code ec;
    fs::directory_iterator it(current, fs::directory_options::skip_permission_denied, ec);
    if (ec) {
        out.errors.push_back("cannot iterate directory: " + path_to_utf8(current));
        return;
    }
    fs::directory_iterator end;
    for (; it != end; it.increment(ec)) {
        if (ec) {
            out.errors.push_back("directory iteration error under: " + path_to_utf8(current));
            break;
        }
        const fs::path entry_path = it->path();
        const std::string base = path_to_utf8(entry_path.filename());
        std::error_code st_ec;
        const fs::file_status st = fs::symlink_status(entry_path, st_ec);
        if (st_ec) {
            out.errors.push_back("symlink_status failed: " + path_to_utf8(entry_path));
            continue;
        }
        const fs::path rel = entry_path.lexically_relative(root);
        const std::string rel_utf8 = path_to_utf8(rel);
        if (fs::is_symlink(st)) {
            out.symlinks.push_back(rel_utf8);
            continue;
        }
        if (fs::is_directory(st)) {
            if (is_ignored_dir_name(base)) {
                continue;
            }
            scan_dir_recursive(root, entry_path, out);
            continue;
        }
        if (fs::is_regular_file(st)) {
            if (is_ignored_file_name(base)) {
                continue;
            }
            std::string hex;
            std::uintmax_t sz = 0;
            std::string hash_err;
            if (!Sha256::hash_file(entry_path, hex, sz, hash_err)) {
                out.errors.push_back(rel_utf8 + ": " + hash_err);
                continue;
            }
            out.files.emplace(rel_utf8, FileEntry{sz, std::move(hex)});
        }
    }
}

void write_string_array(std::ostream& os, const std::vector<std::string>& items) {
    os << "[";
    for (std::size_t i = 0; i < items.size(); ++i) {
        if (i > 0) {
            os << ",";
        }
        os << json_quote(items[i]);
    }
    os << "]";
}

bool is_hex64(const std::string& s) {
    if (s.size() != 64) {
        return false;
    }
    for (unsigned char c : s) {
        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) {
            return false;
        }
    }
    return true;
}

std::string normalize_manifest_key(const std::string& raw) {
    std::string out = raw;
    for (char& c : out) {
        if (c == '\\') {
            c = '/';
        }
    }
    return out;
}

void verify_against_manifest(const fs::path& manifest_path,
                             const std::map<std::string, FileEntry>& files_a,
                             std::vector<std::string>& out_mismatches,
                             std::string& out_format,
                             std::string& out_error) {
    out_format = "none";
    std::ifstream in(manifest_path, std::ios::binary);
    if (!in.is_open()) {
        out_error = "cannot open manifest file for checking";
        return;
    }
    std::ostringstream ss;
    ss << in.rdbuf();
    std::string text = ss.str();
    if (text.size() >= 3 && static_cast<unsigned char>(text[0]) == 0xefu &&
        static_cast<unsigned char>(text[1]) == 0xbbu &&
        static_cast<unsigned char>(text[2]) == 0xbfu) {
        out_error = "manifest starts with UTF-8 BOM";
        return;
    }
    JsonValue doc;
    if (!parse_json_strict(text, doc, out_error) || !doc.is_object()) {
        if (out_error.empty()) {
            out_error = "manifest root must be a JSON object";
        }
        return;
    }
    const JsonValue* files_node = doc.find("files");
    const bool is_wrapped = (files_node != nullptr && files_node->is_object());
    const JsonValue* entries_node = is_wrapped ? files_node : &doc;
    if (!is_wrapped) {
        if (entries_node->obj_val.empty()) {
            out_error = "manifest missing 'files' object and flat map is empty";
            return;
        }
        for (const auto& kv : entries_node->obj_val) {
            const bool valid_str = kv.second.is_string() && is_hex64(kv.second.str_val);
            const bool valid_obj = kv.second.is_object() &&
                                   kv.second.find("sha256") != nullptr &&
                                   kv.second.find("sha256")->is_string() &&
                                   is_hex64(kv.second.find("sha256")->str_val);
            if (!valid_str && !valid_obj) {
                out_error = "manifest missing 'files' object and is not a valid flat {path: sha256} map";
                return;
            }
        }
    }
    out_format = is_wrapped ? "wrapped" : "flat";
    std::set<std::string> seen;
    for (const auto& kv : entries_node->obj_val) {
        const std::string key = normalize_manifest_key(kv.first);
        if (!seen.insert(key).second) {
            out_mismatches.push_back(key + ": duplicate normalized manifest path");
            continue;
        }
        std::string expected_sha;
        const JsonValue* size_node = nullptr;
        if (kv.second.is_string()) {
            expected_sha = to_lower_ascii(kv.second.str_val);
        } else if (kv.second.is_object()) {
            const JsonValue* sha_node = kv.second.find("sha256");
            if (sha_node == nullptr || !sha_node->is_string()) {
                out_mismatches.push_back(key + ": invalid manifest entry");
                continue;
            }
            expected_sha = to_lower_ascii(sha_node->str_val);
            size_node = kv.second.find("size");
        } else {
            out_mismatches.push_back(key + ": unsupported manifest entry type");
            continue;
        }
        if (!is_hex64(expected_sha)) {
            out_mismatches.push_back(key + ": invalid sha256 hex digest in manifest");
            continue;
        }
        const auto it = files_a.find(key);
        if (it == files_a.end()) {
            out_mismatches.push_back(key + ": missing in dirA");
        } else {
            if (size_node != nullptr && size_node->is_int() &&
                (size_node->int_val < 0 || static_cast<std::uintmax_t>(size_node->int_val) != it->second.size)) {
                out_mismatches.push_back(key + ": size mismatch vs manifest");
            }
            if (it->second.sha256 != expected_sha) {
                out_mismatches.push_back(key + ": sha256 mismatch vs manifest");
            }
        }
    }
    for (const auto& kv : files_a) {
        if (seen.find(kv.first) == seen.end()) {
            out_mismatches.push_back(kv.first + ": extra file not in manifest");
        }
    }
}

}  // namespace

int cmd_verify_parity(const std::vector<std::string>& args) {
    std::vector<std::string> positional;
    std::string check_manifest_path;
    std::string write_manifest_path;

    for (std::size_t i = 0; i < args.size(); ++i) {
        if (args[i] == "--check-manifest") {
            if (i + 1 >= args.size()) {
                std::cerr << "verify-parity: missing path after --check-manifest\n";
                return 2;
            }
            check_manifest_path = args[++i];
        } else if (args[i] == "--write-manifest") {
            if (i + 1 >= args.size()) {
                std::cerr << "verify-parity: missing path after --write-manifest\n";
                return 2;
            }
            write_manifest_path = args[++i];
        } else if (!args[i].empty() && args[i][0] == '-') {
            std::cerr << "verify-parity: unknown option: " << args[i] << "\n";
            return 2;
        } else {
            positional.push_back(args[i]);
        }
    }

    if (positional.size() < 2 || positional.size() > 3) {
        std::cerr << "verify-parity: usage: verify-parity <dirA> <dirB> [manifest.json] [--check-manifest <file>] [--write-manifest <file>]\n";
        return 2;
    }
    if (!check_manifest_path.empty() && !write_manifest_path.empty()) {
        std::cerr << "verify-parity: cannot combine --check-manifest and --write-manifest\n";
        return 2;
    }
    if (positional.size() == 3 && (!check_manifest_path.empty() || !write_manifest_path.empty())) {
        std::cerr << "verify-parity: do not combine positional [manifest.json] with --check-manifest/--write-manifest\n";
        return 2;
    }

    const fs::path dir_a = utf8_to_path(positional[0]);
    const fs::path dir_b = utf8_to_path(positional[1]);
    std::error_code ec;
    if (positional.size() == 3) {
        const fs::path pos_manifest = utf8_to_path(positional[2]);
        // R16: positional [manifest.json] is always check-only (never falls into write mode).
        // Pass explicit --write-manifest <file> to generate a new manifest.
        check_manifest_path = positional[2];
        if (!fs::exists(pos_manifest, ec)) {
            std::cerr << "verify-parity: manifest file not found (use --write-manifest to create): "
                      << positional[2] << "\n";
        }
    }
    const bool write_manifest = !write_manifest_path.empty();
    const fs::path out_manifest_path = write_manifest ? utf8_to_path(write_manifest_path) : fs::path();

    if (!fs::is_directory(dir_a, ec) || !fs::is_directory(dir_b, ec)) {
        std::cerr << "verify-parity: both dirA and dirB must be existing directories\n";
        return 2;
    }

    DirScan scan_a;
    DirScan scan_b;
    scan_dir_recursive(dir_a, dir_a, scan_a);
    scan_dir_recursive(dir_b, dir_b, scan_b);
    std::sort(scan_a.symlinks.begin(), scan_a.symlinks.end());
    std::sort(scan_b.symlinks.begin(), scan_b.symlinks.end());

    std::vector<std::string> only_a;
    std::vector<std::string> only_b;
    std::vector<std::string> mismatched;
    std::size_t matched = 0;

    for (const auto& kv : scan_a.files) {
        const auto it = scan_b.files.find(kv.first);
        if (it == scan_b.files.end()) {
            only_a.push_back(kv.first);
        } else if (it->second.size != kv.second.size || it->second.sha256 != kv.second.sha256) {
            mismatched.push_back(kv.first);
        } else {
            ++matched;
        }
    }
    for (const auto& kv : scan_b.files) {
        if (scan_a.files.find(kv.first) == scan_a.files.end()) {
            only_b.push_back(kv.first);
        }
    }

    std::vector<std::string> manifest_mismatches;
    std::string manifest_format = "none";
    std::string manifest_error;
    bool manifest_checked = false;
    if (!check_manifest_path.empty()) {
        manifest_checked = true;
        verify_against_manifest(utf8_to_path(check_manifest_path), scan_a.files, manifest_mismatches, manifest_format, manifest_error);
    }
    const std::string manifest_mode = manifest_checked ? "check" : (write_manifest ? "write" : "none");

    const bool identical =
        only_a.empty() && only_b.empty() && mismatched.empty() &&
        scan_a.errors.empty() && scan_b.errors.empty() &&
        scan_a.symlinks.empty() && scan_b.symlinks.empty() &&
        manifest_mismatches.empty() && manifest_error.empty();

    std::ostringstream json;
    json << "{\n";
    json << "  \"schema\": \"NativeArenaCli-Parity-v1\",\n";
    json << "  \"status\": " << json_quote(identical ? "PASS" : "FAIL") << ",\n";
    json << "  \"identical\": " << (identical ? "true" : "false") << ",\n";
    json << "  \"dirA\": " << json_quote(path_to_utf8(dir_a)) << ",\n";
    json << "  \"dirB\": " << json_quote(path_to_utf8(dir_b)) << ",\n";
    json << "  \"fileCountA\": " << scan_a.files.size() << ",\n";
    json << "  \"fileCountB\": " << scan_b.files.size() << ",\n";
    json << "  \"matchedCount\": " << matched << ",\n";
    json << "  \"onlyInA\": ";
    write_string_array(json, only_a);
    json << ",\n";
    json << "  \"onlyInB\": ";
    write_string_array(json, only_b);
    json << ",\n";
    json << "  \"mismatched\": ";
    write_string_array(json, mismatched);
    json << ",\n";
    json << "  \"symlinksInA\": ";
    write_string_array(json, scan_a.symlinks);
    json << ",\n";
    json << "  \"symlinksInB\": ";
    write_string_array(json, scan_b.symlinks);
    json << ",\n";
    json << "  \"errorsA\": ";
    write_string_array(json, scan_a.errors);
    json << ",\n";
    json << "  \"errorsB\": ";
    write_string_array(json, scan_b.errors);
    json << ",\n";
    json << "  \"manifestChecked\": " << (manifest_checked ? "true" : "false") << ",\n";
    json << "  \"manifestMode\": " << json_quote(manifest_mode) << ",\n";
    json << "  \"manifestFormat\": " << json_quote(manifest_format) << ",\n";
    json << "  \"manifestError\": " << json_quote(manifest_error) << ",\n";
    json << "  \"manifestMismatches\": ";
    write_string_array(json, manifest_mismatches);
    json << "\n}\n";

    std::cout << json.str();

    if (write_manifest) {
        std::ostringstream man;
        man << "{\n";
        man << "  \"schema\": \"NativeArenaCli-ParityManifest-v1\",\n";
        man << "  \"identical\": " << (identical ? "true" : "false") << ",\n";
        man << "  \"fileCount\": " << scan_a.files.size() << ",\n";
        man << "  \"files\": {\n";
        std::size_t idx = 0;
        for (const auto& kv : scan_a.files) {
            if (idx++ > 0) {
                man << ",\n";
            }
            man << "    " << json_quote(kv.first) << ": {\"size\": " << kv.second.size
                << ", \"sha256\": " << json_quote(kv.second.sha256) << "}";
        }
        man << "\n  }\n}\n";
        std::ofstream mf(out_manifest_path, std::ios::binary | std::ios::trunc);
        if (!mf.is_open()) {
            std::cerr << "verify-parity: failed writing manifest output\n";
            return 1;
        }
        const std::string ms = man.str();
        mf.write(ms.data(), static_cast<std::streamsize>(ms.size()));
    }

    return identical ? 0 : 1;
}

}  // namespace native_arena
