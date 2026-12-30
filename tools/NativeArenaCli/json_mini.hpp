#pragma once

#include <cstdint>
#include <map>
#include <string>
#include <vector>

namespace native_arena {

enum class JsonType {
    Null,
    Bool,
    Int,
    Double,
    String,
    Array,
    Object
};

struct JsonValue {
    JsonType type = JsonType::Null;
    bool bool_val = false;
    std::int64_t int_val = 0;
    double double_val = 0.0;
    std::string raw_num;
    std::string str_val;
    std::vector<JsonValue> arr_val;
    std::map<std::string, JsonValue> obj_val;

    bool is_null() const { return type == JsonType::Null; }
    bool is_bool() const { return type == JsonType::Bool; }
    bool is_int() const { return type == JsonType::Int; }
    bool is_double() const { return type == JsonType::Double; }
    bool is_number() const { return type == JsonType::Int || type == JsonType::Double; }
    bool is_string() const { return type == JsonType::String; }
    bool is_array() const { return type == JsonType::Array; }
    bool is_object() const { return type == JsonType::Object; }

    double as_double() const {
        return (type == JsonType::Int) ? static_cast<double>(int_val) : double_val;
    }

    const JsonValue* find(const std::string& key) const {
        if (type != JsonType::Object) {
            return nullptr;
        }
        const auto it = obj_val.find(key);
        return (it == obj_val.end()) ? nullptr : &it->second;
    }
};

// Strict RFC 8259 parser: rejects duplicate object keys, non-finite numbers,
// trailing tokens, unescaped control characters, and nesting > 64.
bool parse_json_strict(const std::string& input, JsonValue& out_value, std::string& out_error);

// Escapes a UTF-8 string as a JSON string literal (including surrounding quotes).
std::string json_quote(const std::string& raw);

// Validates that bytes form well-formed UTF-8 (rejects overlongs, surrogates, > U+10FFFF).
bool is_valid_utf8(const std::string& text, std::string& out_error);

}  // namespace native_arena
