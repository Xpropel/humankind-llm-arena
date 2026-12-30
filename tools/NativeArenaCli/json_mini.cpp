#include "json_mini.hpp"

#include <cerrno>
#include <cmath>
#include <cstdlib>

namespace native_arena {
namespace {

constexpr int kMaxJsonDepth = 64;

void append_utf8(std::string& out, std::uint32_t cp) {
    if (cp <= 0x7fu) {
        out.push_back(static_cast<char>(cp));
    } else if (cp <= 0x7ffu) {
        out.push_back(static_cast<char>(0xc0u | (cp >> 6)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3fu)));
    } else if (cp <= 0xffffu) {
        out.push_back(static_cast<char>(0xe0u | (cp >> 12)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3fu)));
    } else {
        out.push_back(static_cast<char>(0xf0u | (cp >> 18)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 12) & 0x3fu)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3fu)));
    }
}

class JsonParser {
public:
    explicit JsonParser(const std::string& input) : s_(input), pos_(0) {}

    bool parse(JsonValue& out, std::string& err) {
        skip_ws();
        if (!parse_value(out, 0, err)) {
            return false;
        }
        skip_ws();
        if (pos_ != s_.size()) {
            err = "unexpected trailing characters after JSON value";
            return false;
        }
        return true;
    }

private:
    void skip_ws() {
        while (pos_ < s_.size()) {
            const char c = s_[pos_];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
                ++pos_;
            } else {
                break;
            }
        }
    }

    bool parse_hex4(std::uint32_t& out) {
        if (pos_ + 4 > s_.size()) {
            return false;
        }
        std::uint32_t val = 0;
        for (int i = 0; i < 4; ++i) {
            const char c = s_[pos_++];
            val <<= 4;
            if (c >= '0' && c <= '9') {
                val |= static_cast<std::uint32_t>(c - '0');
            } else if (c >= 'a' && c <= 'f') {
                val |= static_cast<std::uint32_t>(c - 'a' + 10);
            } else if (c >= 'A' && c <= 'F') {
                val |= static_cast<std::uint32_t>(c - 'A' + 10);
            } else {
                return false;
            }
        }
        out = val;
        return true;
    }

    bool parse_string(std::string& out, std::string& err) {
        if (pos_ >= s_.size() || s_[pos_] != '"') {
            err = "expected '\"'";
            return false;
        }
        ++pos_;
        out.clear();
        while (pos_ < s_.size()) {
            const unsigned char uc = static_cast<unsigned char>(s_[pos_++]);
            if (uc == '"') {
                return true;
            }
            if (uc < 0x20u) {
                err = "unescaped control character in JSON string";
                return false;
            }
            if (uc != '\\') {
                out.push_back(static_cast<char>(uc));
                continue;
            }
            if (pos_ >= s_.size()) {
                err = "unterminated escape sequence in JSON string";
                return false;
            }
            const char esc = s_[pos_++];
            switch (esc) {
                case '"': out.push_back('"'); break;
                case '\\': out.push_back('\\'); break;
                case '/': out.push_back('/'); break;
                case 'b': out.push_back('\b'); break;
                case 'f': out.push_back('\f'); break;
                case 'n': out.push_back('\n'); break;
                case 'r': out.push_back('\r'); break;
                case 't': out.push_back('\t'); break;
                case 'u': {
                    std::uint32_t unit1 = 0;
                    if (!parse_hex4(unit1)) {
                        err = "invalid \\uXXXX escape sequence";
                        return false;
                    }
                    if (unit1 >= 0xd800u && unit1 <= 0xdbffu) {
                        if (pos_ + 2 > s_.size() || s_[pos_] != '\\' || s_[pos_ + 1] != 'u') {
                            err = "missing low surrogate after high surrogate";
                            return false;
                        }
                        pos_ += 2;
                        std::uint32_t unit2 = 0;
                        if (!parse_hex4(unit2) || unit2 < 0xdc00u || unit2 > 0xdfffu) {
                            err = "invalid low surrogate code unit";
                            return false;
                        }
                        const std::uint32_t cp =
                            0x10000u + (((unit1 - 0xd800u) << 10) | (unit2 - 0xdc00u));
                        append_utf8(out, cp);
                    } else if (unit1 >= 0xdc00u && unit1 <= 0xdfffu) {
                        err = "unexpected lone low surrogate code unit";
                        return false;
                    } else {
                        append_utf8(out, unit1);
                    }
                    break;
                }
                default:
                    err = "invalid escape character in JSON string";
                    return false;
            }
        }
        err = "unterminated JSON string";
        return false;
    }

    bool parse_number(JsonValue& out, std::string& err) {
        const std::size_t start = pos_;
        if (pos_ < s_.size() && s_[pos_] == '-') {
            ++pos_;
        }
        if (pos_ >= s_.size()) {
            err = "invalid number";
            return false;
        }
        if (s_[pos_] == '0') {
            ++pos_;
            if (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') {
                err = "leading zero in JSON number";
                return false;
            }
        } else if (s_[pos_] >= '1' && s_[pos_] <= '9') {
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') {
                ++pos_;
            }
        } else {
            err = "invalid number syntax";
            return false;
        }
        bool is_float = false;
        if (pos_ < s_.size() && s_[pos_] == '.') {
            is_float = true;
            ++pos_;
            if (pos_ >= s_.size() || s_[pos_] < '0' || s_[pos_] > '9') {
                err = "missing digits after decimal point";
                return false;
            }
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') {
                ++pos_;
            }
        }
        if (pos_ < s_.size() && (s_[pos_] == 'e' || s_[pos_] == 'E')) {
            is_float = true;
            ++pos_;
            if (pos_ < s_.size() && (s_[pos_] == '+' || s_[pos_] == '-')) {
                ++pos_;
            }
            if (pos_ >= s_.size() || s_[pos_] < '0' || s_[pos_] > '9') {
                err = "missing digits in exponent";
                return false;
            }
            while (pos_ < s_.size() && s_[pos_] >= '0' && s_[pos_] <= '9') {
                ++pos_;
            }
        }
        const std::string token = s_.substr(start, pos_ - start);
        out.raw_num = token;
        if (!is_float) {
            errno = 0;
            char* endptr = nullptr;
            const long long val = std::strtoll(token.c_str(), &endptr, 10);
            if (errno == 0 && endptr == token.c_str() + token.size()) {
                out.type = JsonType::Int;
                out.int_val = static_cast<std::int64_t>(val);
                return true;
            }
        }
        errno = 0;
        char* endptr = nullptr;
        const double dval = std::strtod(token.c_str(), &endptr);
        if (errno == ERANGE || endptr != token.c_str() + token.size() || !std::isfinite(dval)) {
            err = "non-finite or out-of-range JSON number";
            return false;
        }
        out.type = JsonType::Double;
        out.double_val = dval;
        return true;
    }

    bool parse_array(JsonValue& out, int depth, std::string& err) {
        out.type = JsonType::Array;
        ++pos_;  // consume '['
        skip_ws();
        if (pos_ < s_.size() && s_[pos_] == ']') {
            ++pos_;
            return true;
        }
        while (pos_ < s_.size()) {
            JsonValue elem;
            if (!parse_value(elem, depth + 1, err)) {
                return false;
            }
            out.arr_val.push_back(std::move(elem));
            skip_ws();
            if (pos_ >= s_.size()) {
                break;
            }
            if (s_[pos_] == ']') {
                ++pos_;
                return true;
            }
            if (s_[pos_] != ',') {
                err = "expected ',' or ']' in JSON array";
                return false;
            }
            ++pos_;
            skip_ws();
        }
        err = "unterminated JSON array";
        return false;
    }

    bool parse_object(JsonValue& out, int depth, std::string& err) {
        out.type = JsonType::Object;
        ++pos_;  // consume '{'
        skip_ws();
        if (pos_ < s_.size() && s_[pos_] == '}') {
            ++pos_;
            return true;
        }
        while (pos_ < s_.size()) {
            if (s_[pos_] != '"') {
                err = "expected string key in JSON object";
                return false;
            }
            std::string key;
            if (!parse_string(key, err)) {
                return false;
            }
            if (out.obj_val.find(key) != out.obj_val.end()) {
                err = "duplicate JSON object key: " + key;
                return false;
            }
            skip_ws();
            if (pos_ >= s_.size() || s_[pos_] != ':') {
                err = "expected ':' after JSON object key";
                return false;
            }
            ++pos_;
            skip_ws();
            JsonValue val;
            if (!parse_value(val, depth + 1, err)) {
                return false;
            }
            out.obj_val.emplace(std::move(key), std::move(val));
            skip_ws();
            if (pos_ >= s_.size()) {
                break;
            }
            if (s_[pos_] == '}') {
                ++pos_;
                return true;
            }
            if (s_[pos_] != ',') {
                err = "expected ',' or '}' in JSON object";
                return false;
            }
            ++pos_;
            skip_ws();
        }
        err = "unterminated JSON object";
        return false;
    }

    bool parse_value(JsonValue& out, int depth, std::string& err) {
        if (depth > kMaxJsonDepth) {
            err = "JSON nesting depth limit exceeded";
            return false;
        }
        if (pos_ >= s_.size()) {
            err = "unexpected end of JSON input";
            return false;
        }
        const char c = s_[pos_];
        if (c == '{') {
            return parse_object(out, depth, err);
        }
        if (c == '[') {
            return parse_array(out, depth, err);
        }
        if (c == '"') {
            out.type = JsonType::String;
            return parse_string(out.str_val, err);
        }
        if (c == 't' && s_.compare(pos_, 4, "true") == 0) {
            out.type = JsonType::Bool;
            out.bool_val = true;
            pos_ += 4;
            return true;
        }
        if (c == 'f' && s_.compare(pos_, 5, "false") == 0) {
            out.type = JsonType::Bool;
            out.bool_val = false;
            pos_ += 5;
            return true;
        }
        if (c == 'n' && s_.compare(pos_, 4, "null") == 0) {
            out.type = JsonType::Null;
            pos_ += 4;
            return true;
        }
        if (c == '-' || (c >= '0' && c <= '9')) {
            return parse_number(out, err);
        }
        err = "unexpected token in JSON input";
        return false;
    }

    const std::string& s_;
    std::size_t pos_;
};

}  // namespace

bool parse_json_strict(const std::string& input, JsonValue& out_value, std::string& out_error) {
    out_value = JsonValue{};
    JsonParser parser(input);
    return parser.parse(out_value, out_error);
}

std::string json_quote(const std::string& raw) {
    static constexpr char kHex[] = "0123456789abcdef";
    std::string out;
    out.reserve(raw.size() + 2);
    out.push_back('"');
    for (unsigned char c : raw) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20u) {
                    out += "\\u00";
                    out.push_back(kHex[(c >> 4) & 0x0fu]);
                    out.push_back(kHex[c & 0x0fu]);
                } else {
                    out.push_back(static_cast<char>(c));
                }
                break;
        }
    }
    out.push_back('"');
    return out;
}

bool is_valid_utf8(const std::string& text, std::string& out_error) {
    std::size_t i = 0;
    const std::size_t n = text.size();
    while (i < n) {
        const unsigned char b0 = static_cast<unsigned char>(text[i]);
        if (b0 <= 0x7fu) {
            ++i;
        } else if ((b0 & 0xe0u) == 0xc0u) {
            if (i + 1 >= n) {
                out_error = "truncated 2-byte UTF-8 sequence";
                return false;
            }
            const unsigned char b1 = static_cast<unsigned char>(text[i + 1]);
            if ((b1 & 0xc0u) != 0x80u || b0 < 0xc2u) {
                out_error = "invalid 2-byte UTF-8 sequence";
                return false;
            }
            i += 2;
        } else if ((b0 & 0xf0u) == 0xe0u) {
            if (i + 2 >= n) {
                out_error = "truncated 3-byte UTF-8 sequence";
                return false;
            }
            const unsigned char b1 = static_cast<unsigned char>(text[i + 1]);
            const unsigned char b2 = static_cast<unsigned char>(text[i + 2]);
            if ((b1 & 0xc0u) != 0x80u || (b2 & 0xc0u) != 0x80u) {
                out_error = "invalid 3-byte UTF-8 continuation";
                return false;
            }
            if ((b0 == 0xe0u && b1 < 0xa0u) || (b0 == 0xedu && b1 >= 0xa0u)) {
                out_error = "overlong or surrogate 3-byte UTF-8 sequence";
                return false;
            }
            i += 3;
        } else if ((b0 & 0xf8u) == 0xf0u) {
            if (i + 3 >= n) {
                out_error = "truncated 4-byte UTF-8 sequence";
                return false;
            }
            const unsigned char b1 = static_cast<unsigned char>(text[i + 1]);
            const unsigned char b2 = static_cast<unsigned char>(text[i + 2]);
            const unsigned char b3 = static_cast<unsigned char>(text[i + 3]);
            if ((b1 & 0xc0u) != 0x80u || (b2 & 0xc0u) != 0x80u || (b3 & 0xc0u) != 0x80u) {
                out_error = "invalid 4-byte UTF-8 continuation";
                return false;
            }
            if ((b0 == 0xf0u && b1 < 0x90u) || (b0 == 0xf4u && b1 >= 0x90u) || b0 > 0xf4u) {
                out_error = "overlong or out-of-range 4-byte UTF-8 sequence";
                return false;
            }
            i += 4;
        } else {
            out_error = "invalid UTF-8 lead byte";
            return false;
        }
    }
    return true;
}

}  // namespace native_arena
