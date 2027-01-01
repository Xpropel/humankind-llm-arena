#pragma once

#include "audit_action_pages.hpp"

#include <filesystem>
#include <string>

namespace native_arena::action_evidence_tests {

template<class Write, class Check>
void run(const std::filesystem::path& root, const std::string& old, const std::string& manifest,
         const std::string& reference, const std::string& page, const std::string& disk,
         const std::string& index_line, Write& write_file, Check& expect) {
    const auto header = root / "match_manifest.json";
    const auto index = root / "action_view_index.jsonl";
    const auto actions = root / "action_audit.jsonl";
    const auto valid = [&] { return action_pages::verify_archive(root); };
    write_file(header, manifest);
    write_file(root / "scenario_reference.json", reference);
    write_file(actions, "");
    expect(valid(), "no orders and no index yet");

    const std::string applied = R"({"Outcome":"Applied","OrderType":"OrderGoTo","PostOrderResponse":"Valid","PostOrderResponseValue":1})" "\n";
    const auto replace = [&](const std::string& from, const std::string& to) {
        std::string row = applied;
        row.replace(row.find(from), from.size(), to);
        return row;
    };
    const auto control = replace("Applied", "TurnControl");
    write_file(actions, applied);
    expect(!valid(), "applied native order with no index");
    write_file(index, "");
    expect(!valid(), "applied native order with an empty index");
    write_file(actions, control + applied + control);
    expect(!valid(), "lost native page between unrelated actions");

    auto allowed = [&](const std::string& ledger, const std::string& label) {
        write_file(actions, ledger);
        expect(valid(), label);
    };
    allowed("", "empty orders and empty index");
    allowed(control, "turn control");
    allowed(replace("OrderGoTo", "PreFlightValidation"), "preflight result");
    allowed(replace("OrderGoTo", "EmpireMemoryScratchpad"), "local tool");
    allowed(replace("Applied", "NotGameOrder"), "non-order outcome");
    allowed(replace("Applied", "PendingOrUnverified"), "pending is not applied");
    allowed(replace("Applied", "Rejected"), "refusal is not applied");
    allowed(replace("Applied", "applied"), "exact outcome spelling");
    allowed(replace("OrderGoTo", "Order"), "missing native order name");
    allowed(replace("OrderGoTo", "OrdergoTo"), "lowercase order name");
    allowed(replace("OrderGoTo", "SomeOrderGoTo"), "order prefix must be anchored");
    allowed(replace("Valid", "Invalid"), "invalid native response");
    allowed(replace("Valid", "valid"), "exact native response spelling");
    allowed(replace(":1}", ":2}"), "different response value");
    allowed(replace(":1}", ":null}"), "unknown response value");
    allowed(replace(":1}", ":\"1\"}"), "text is not a numeric response");
    allowed(replace(",\"PostOrderResponseValue\":1", ""), "absent response value");
    write_file(header, old);
    allowed(applied, "legacy plain archive keeps its original empty-index rules");
    write_file(header, manifest);
    write_file(root / page, disk);
    const auto line = index_line.substr(0, index_line.size() - 1u);
    auto framing = [&](const std::string& bytes, bool good, const std::string& label) {
        write_file(index, bytes);
        expect(valid() == good, label);
    };
    framing(line + "\n", true, "published LF with an applied order");
    framing(line + "\r\n", true, "published CRLF");
    framing("{\r" + line.substr(1u) + "\n", false, "literal CR within a JSON row");
    framing(line + "\r\r\n", false, "extra CR before CRLF");
    framing(line + "\r", false, "CR without a final LF");
    framing("{\"Label\":\"\\r\"," + line.substr(1u) + "\n", true, "escaped CR inside a string");
    const auto padding = 16383u - (line.size() % 16384u);
    const std::string boundary = line + std::string(padding, ' ') + "\r";
    framing(boundary + "\n", true, "CRLF split across blocks");
    framing(boundary + " \n", false, "unpaired CR at a block boundary");
}

}  // namespace native_arena::action_evidence_tests
