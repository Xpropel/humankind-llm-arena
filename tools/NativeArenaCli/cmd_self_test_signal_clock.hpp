#pragma once

#include "audit_consistency.hpp"
#include "audit_scoreboard_manifest.hpp"
#include "audit_terminal_crosscheck.hpp"

#include <algorithm>
#include <stdexcept>

namespace native_arena::signal_clock_test {

inline JsonValue parse(const std::string& text) {
    JsonValue result;
    std::string error;
    if (!parse_json_strict(text, result, error)) throw std::runtime_error("Invalid terminal clock fixture");
    return result;
}

struct Sample {
    JsonValue board = parse(R"({
        "Schema":1,"Mode":"NativeScoreboard","RunId":"run","GameId":"game","LoadId":"load","PluginVersion":"v",
        "Turn":76,"SandboxFrame":205,"NumberOfMajorEmpires":2,"NativeTieBreakRuleMatched":true,
        "EndGameStatus":"EndGame","CurrentSandboxState":"SandboxState_GameOver",
        "Modules":{"Bridge":"bridge","Contracts":"contracts","Simulation":"simulation"},
        "InitialEndSignal":{"Turn":76,"SandboxFrame":203,"EndGameStatus":"LastTurn","CurrentSandboxState":"SandboxState_GameOver"},
        "FinalScoreboard":{"EndGameStatus":"EndGame","DefinitionName":"native","TriggeredConditionType":"TurnLimit",
            "RankedEmpireIndexes":[1,0],"FinalFamePerEmpireIndex":[1,2]}})");
    JsonValue result = parse(R"({
        "GameId":"game","LoadId":"load","Turn":76,"SandboxFrame":205,"DefinitionName":"native",
        "TriggeredConditionType":"TurnLimit","FirstPlaceEmpireIndex":1,
        "Standings":[{"Rank":1,"EmpireIndex":1,"FinalFame":2},{"Rank":2,"EmpireIndex":0,"FinalFame":1}]})");
    JsonValue reference = parse(R"({
        "GameId":"game","LoadId":"load","Turn":74,"SandboxFrame":170,"FingerprintVersion":14,"Verified":true,"Players":[0,1],
        "Build":{"Game":{"Bridge":"bridge","Contracts":"contracts","Simulation":"simulation"}}})");
    JsonValue manifest = parse(R"({
        "RunId":"run","GameId":"game","LastLoadId":"load","NumberOfMajorEmpires":2,"PluginVersion":"v",
        "Status":"Completed","ConfirmedGameEnd":true,"FirstRecordedTurn":74,"LastRecordedTurn":75,"TotalTurnsCompleted":2,
        "StandingsObservedTurn":76,"StandingsObservedFrame":205,
        "TotalCommandsExecuted":0,"AppliedOrders":0,"RejectedOrders":0,"TotalCommandsSucceeded":0,
        "TotalCommandsFailed":0,"PendingOrders":0,"TurnControlRows":0,
        "RedactedConfig":{"PlayerSeats":[0,1],"RequireManualBattles":true},
        "LatestStandings":[{"EmpireIndex":0,"FameExact":1,"FameRank":1,"IsAlive":true},
                           {"EmpireIndex":1,"FameExact":2,"FameRank":0,"IsAlive":true}],
        "FinalStandings":[{"EmpireIndex":1,"FameExact":2,"FameRank":1,"IsAlive":true},
                          {"EmpireIndex":0,"FameExact":1,"FameRank":2,"IsAlive":true}]})");
    std::vector<JsonValue> rows = {
        parse(R"({"Turn":74,"Played":true,"OpeningFrame":170,"EndGameStatus":"NotEnded",
            "BeforeRelease":{"Turn":74,"Frame":180,"Status":"NotEnded"},"Following":{"Turn":75,"Frame":195,"Status":"LastTurn"}})"),
        parse(R"({"Turn":75,"Played":true,"OpeningFrame":195,"EndGameStatus":"LastTurn",
            "BeforeRelease":{"Turn":75,"Frame":201,"Status":"LastTurn"},"BeforeReadyWait":{"Turn":75,"BarrierFrame":202},
            "Following":{"Turn":76,"Frame":205,"Status":"EndGame"}})")
    };

    JsonValue& signal() { return board.obj_val.at("InitialEndSignal"); }
    JsonValue& following() { return rows.back().obj_val.at("Following"); }
    Sample() {
        manifest.obj_val["GameResult"] = result;
        manifest.obj_val["Build"] = reference.obj_val.at("Build");
        following().obj_val["Empires"] = manifest.obj_val.at("LatestStandings");
    }
};

// Exercise the real strict reader and the independent standings comparison.
inline void run(const std::filesystem::path& dir,
                void (*write)(const std::filesystem::path&, const std::string&),
                bool (*check)(bool, const std::string&, int&, int&), int& passed, int& failed) {
    const std::string invalid = "SCOREBOARD_INITIAL_END_SIGNAL_INVALID";
    const auto audit = [&](const Sample& s, const char* name, const std::string& code) {
        write(dir / "match_manifest.json", serialize_json_canonical(s.manifest));
        write(dir / "scenario_reference.json", serialize_json_canonical(s.reference));
        write(dir / "native_scoreboard.json", serialize_json_canonical(s.board));
        write(dir / "game_result.json", serialize_json_canonical(s.result));
        ScoreboardSummary b;
        ManifestSummary m;
        std::vector<AuditExtraFailure> errors;
        audit_match_manifest(dir, m, errors);
        audit_native_scoreboard(dir, true, b, errors);
        audit_sr16_consistency(dir, {0, 1}, {74, 75}, {}, true, s.rows, true, b, m, errors);
        audit_terminal_crosscheck(dir, {0, 1}, {74, 75}, s.rows, true, &s.manifest, true, &s.board, true, errors);
        const bool ok = code.empty() ? errors.empty() : std::any_of(errors.begin(), errors.end(),
            [&](const auto& e) { return e.code == code; });
        check(ok, std::string("terminal-clock ") + name, passed, failed);
    };
    const auto expect = [&](const char* name, const std::string& code, auto change) {
        Sample s;
        change(s);
        audit(s, name, code);
    };
    const auto early = [](Sample& s) {
        s.signal().obj_val["EndGameStatus"] = parse(R"("EndGame")");
        s.signal().obj_val["CurrentSandboxState"] = parse(R"("SandboxState_TurnFinish")");
    };
    const auto complete = [](Sample& s) { s.signal().obj_val["EndGameStatus"] = parse(R"("EndGame")"); };
    expect("GameOver before podium", "", [](Sample&) {});
    expect("podium before GameOver", "", early);
    expect("complete flags before scores", "", complete);
    expect("immediate publication", "", [&](Sample& s) { complete(s); s.signal().obj_val["SandboxFrame"] = parse("205"); });
    expect("same played turn", "", [](Sample& s) {
        for (auto* v : {&s.board, &s.signal(), &s.result, &s.manifest.obj_val.at("GameResult"), &s.following()})
            v->obj_val["Turn"] = parse("75");
        s.manifest.obj_val["StandingsObservedTurn"] = parse("75");
    });
    expect("legacy signal after Following", "", [&](Sample& s) {
        complete(s);
        s.following() = parse(R"({"Turn":76,"Frame":202})");
    });
    expect("no wait observation", "", [](Sample& s) { s.rows.back().obj_val.erase("BeforeReadyWait"); });
    expect("first signal at held barrier", "", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("202"); });
    const auto bad = [&](const char* name, auto change) { expect(name, invalid, change); };
    bad("missing signal frame", [](Sample& s) { s.signal().obj_val.erase("SandboxFrame"); });
    bad("mistyped frame", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse(R"("203")"); });
    bad("missing publication frame", [](Sample& s) { s.board.obj_val.erase("SandboxFrame"); });
    bad("reversed frames", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("206"); });
    bad("partial signal at publication", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("205"); });
    bad("before release", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("200"); });
    bad("before barrier", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("201"); });
    bad("before opening", [](Sample& s) { s.signal().obj_val["SandboxFrame"] = parse("194"); });
    bad("wrong signal turn", [](Sample& s) { s.signal().obj_val["Turn"] = parse("75"); });
    bad("no terminal signal", [](Sample& s) { s.signal().obj_val["CurrentSandboxState"] = parse(R"("SandboxState_TurnFinish")"); });
    bad("playing", [&](Sample& s) { early(s); s.signal().obj_val["CurrentSandboxState"] = parse(R"("SandboxState_Playing")"); });
    bad("in progress", [](Sample& s) { s.signal().obj_val["EndGameStatus"] = parse(R"("InProgress")"); });
    bad("missing first state", [](Sample& s) { s.signal().obj_val.erase("CurrentSandboxState"); });
    bad("injected signal load", [](Sample& s) { s.signal().obj_val["LoadId"] = parse(R"("other")"); });
    bad("cross-game", [](Sample& s) { s.board.obj_val["GameId"] = parse(R"("other")"); });
    bad("cross-load", [](Sample& s) { s.board.obj_val["LoadId"] = parse(R"("other")"); });
    bad("cross-run", [](Sample& s) { s.board.obj_val["RunId"] = parse(R"("other")"); });
    bad("reference load", [](Sample& s) { s.reference.obj_val["LoadId"] = parse(R"("other")"); });
    bad("unverified reference", [](Sample& s) { s.reference.obj_val["Verified"] = parse("false"); });
    bad("legacy reference", [](Sample& s) { s.reference.obj_val["FingerprintVersion"] = parse("13"); });
    bad("unplayed", [](Sample& s) { s.rows.back().obj_val["Played"] = parse("false"); });
    bad("missing opening", [](Sample& s) { s.rows.back().obj_val.erase("OpeningFrame"); });
    bad("missing earlier frame", [](Sample& s) { s.rows.front().obj_val.at("Following").obj_val.erase("Frame"); });
    bad("unclocked release", [](Sample& s) {
        s.rows.back().obj_val["BeforeRelease"] = JsonValue{};
        s.rows.back().obj_val.erase("BeforeReadyWait");
    });
    bad("missing release frame", [](Sample& s) { s.rows.back().obj_val.at("BeforeRelease").obj_val.erase("Frame"); });
    bad("missing barrier frame", [](Sample& s) { s.rows.back().obj_val.at("BeforeReadyWait").obj_val.erase("BarrierFrame"); });
    bad("missing final metric", [](Sample& s) { s.following() = JsonValue{}; });
    bad("unbound final metric", [](Sample& s) { s.following().obj_val["Frame"] = parse("204"); });
    bad("wrong final turn", [](Sample& s) { s.following().obj_val["Turn"] = parse("75"); });
    bad("wrong final status", [](Sample& s) { s.following().obj_val["Status"] = parse(R"("LastTurn")"); });
    bad("injected foreign metric", [](Sample& s) { s.following().obj_val["GameId"] = parse(R"("other")"); });
    bad("unconfirmed", [](Sample& s) { s.manifest.obj_val["ConfirmedGameEnd"] = parse("false"); });
    bad("wrong standings clock", [](Sample& s) { s.manifest.obj_val["StandingsObservedFrame"] = parse("203"); });
    bad("missing sandbox", [](Sample& s) { s.board.obj_val.erase("CurrentSandboxState"); });
    bad("no final GameOver", [](Sample& s) { s.board.obj_val["CurrentSandboxState"] = parse(R"("SandboxState_TurnFinish")"); });
    bad("missing scoreboard", [](Sample& s) { s.board.obj_val.erase("FinalScoreboard"); });
    bad("partial scores", [](Sample& s) { s.board.obj_val.at("FinalScoreboard").obj_val["FinalFamePerEmpireIndex"] = parse("[1]"); });
    bad("duplicate ranks", [](Sample& s) { s.board.obj_val.at("FinalScoreboard").obj_val["RankedEmpireIndexes"] = parse("[0,0]"); });
    bad("foreign result", [](Sample& s) { s.result.obj_val["LoadId"] = parse(R"("other")"); });
    bad("wrong reference frame", [](Sample& s) { s.reference.obj_val["SandboxFrame"] = parse("171"); });
    bad("missing final metric frame", [](Sample& s) { s.following().obj_val.erase("Frame"); });
    bad("no played history", [](Sample& s) { s.rows.clear(); });
    bad("repeated last turn", [](Sample& s) { s.rows.push_back(s.rows.back()); });
    bad("earlier end", [](Sample& s) { s.rows.back().obj_val.at("BeforeRelease").obj_val["Status"] = parse(R"("EndGame")"); });
    bad("unpublished status", [](Sample& s) { s.board.obj_val["EndGameStatus"] = parse(R"("LastTurn")"); });
    bad("unpublished ranking", [](Sample& s) { s.board.obj_val.at("FinalScoreboard").obj_val.erase("EndGameStatus"); });
    bad("no result", [](Sample& s) { s.result = JsonValue{}; });
    bad("changed seat count", [](Sample& s) { s.manifest.obj_val["NumberOfMajorEmpires"] = parse("3"); });
    expect("module mismatch", "SCOREBOARD_MODULES_MISMATCH", [](Sample& s) {
        s.board.obj_val.at("Modules").obj_val["Simulation"] = parse(R"("other")");
    });
    expect("early scores rejected", "GAME_RESULT_STANDINGS_MISMATCH", [](Sample& s) {
        s.result.obj_val.at("Standings").arr_val.front().obj_val["FinalFame"] = parse("3");
    });
    expect("Following fame rejected", "TURN_METRICS_FOLLOWING_MISMATCH", [](Sample& s) {
        s.following().obj_val.at("Empires").arr_val.front().obj_val["FameExact"] = parse("3");
    });
}

}  // namespace native_arena::signal_clock_test
