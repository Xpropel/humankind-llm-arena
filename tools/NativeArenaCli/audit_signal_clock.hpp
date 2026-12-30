#pragma once

#include "audit_release.hpp"

namespace native_arena::signal_clock {

// The recorder writes the published frame to Following. Only that final frame
// can be later than the first signal. All preceding observations stay binding.
inline bool played_window(const release_detail::Rows& rows, const std::set<std::int64_t>& turns,
                          const JsonValue& m, std::int64_t turn, int first, int published) {
    using namespace release_detail;
    if (rows.empty() || rows.size() != turns.size() || !number(m, "FirstRecordedTurn", *turns.begin()) ||
        !number(m, "LastRecordedTurn", *turns.rbegin()) ||
        !number(m, "TotalTurnsCompleted", static_cast<Time>(rows.size()))) return false;
    auto expected = turns.begin();
    int previous = 0;
    for (const auto& row : rows) {
        const auto& following = at(row, "Following");
        const Time t = index(row, "Turn");
        const int opening = index(row, "OpeningFrame");
        const int finish = index(following, "Frame");
        if (!flag(row, "Played") || t <= 0 || t != *expected++ || !playable(word(row, "EndGameStatus")) ||
            !same(row, m, false, true) || !same(following, m, false, true) ||
            opening <= 0 || opening < previous || opening > first || finish < opening) return false;
        if (expected != turns.end()) {
            if (*expected != t + 1 || !number(following, "Turn", t + 1) ||
                !playable(word(following, "Status")) || finish > first) return false;
            previous = finish;
        } else if ((turn != t && turn != t + 1) || !number(following, "Turn", turn) ||
                   word(following, "Status") != "EndGame" || finish != published) return false;

        const int limit = expected == turns.end() ? first : finish;
        const auto& before = at(row, "BeforeRelease");
        if (!row.find("BeforeRelease") || (expected == turns.end() && before.is_null())) return false;
        if (!before.is_null() && (!same(before, m, false, true) || !number(before, "Turn", t) ||
            !playable(word(before, "Status")) ||
            index(before, "Frame") < opening || index(before, "Frame") > limit)) return false;
        if (const auto* wait = row.find("BeforeReadyWait")) {
            if (!same(*wait, m, false, true) || before.is_null() || !number(*wait, "Turn", t) ||
                index(*wait, "BarrierFrame") < index(before, "Frame") || index(*wait, "BarrierFrame") > limit)
                return false;
        }
    }
    return true;
}

// Narrow exception to the legacy frame floor, only for a complete played
// publication. Rank, fame, ledger and module checks still run independently.
inline bool separate_publication(const JsonValue& board, const JsonValue& m, const JsonValue& reference,
                                  const JsonValue& result, const release_detail::Rows& rows,
                                  const std::set<std::int64_t>& turns, std::int64_t board_floor) {
    using namespace release_detail;
    const auto& signal = at(board, "InitialEndSignal");
    const auto& final = at(board, "FinalScoreboard");
    const auto& official = at(m, "GameResult");
    const int turn = index(board, "Turn");
    const int published = index(board, "SandboxFrame");
    const int first = index(signal, "SandboxFrame");
    const auto state = word(signal, "CurrentSandboxState");
    const auto status = word(signal, "EndGameStatus");
    if (signal.obj_val.size() != 4u || turn <= 0 || !number(signal, "Turn", turn) ||
        first <= 0 || first >= published || published != board_floor ||
        !((state == "SandboxState_GameOver" && (status == "EndGame" || status == "LastTurn")) ||
          (state == "SandboxState_TurnFinish" && status == "EndGame"))) return false;

    if (!number(reference, "FingerprintVersion", 14) || !flag(reference, "Verified") ||
        !same(reference, m, false) || !flag(m, "ConfirmedGameEnd") ||
        word(m, "Status") != "Completed" || word(m, "RunId").empty() || word(m, "GameId").empty() ||
        word(m, "LastLoadId").empty() || !same(board, m, true) || !same(result, m, false) ||
        !same(official, m, false) || !number(result, "Turn", turn) || !number(result, "SandboxFrame", published) ||
        !number(official, "Turn", turn) || !number(official, "SandboxFrame", published) ||
        !number(m, "StandingsObservedTurn", turn) || !number(m, "StandingsObservedFrame", published) ||
        !number(board, "Schema", 1) || word(board, "Mode") != "NativeScoreboard" ||
        word(board, "PluginVersion").empty() || word(board, "PluginVersion") != word(m, "PluginVersion") ||
        word(board, "EndGameStatus") != "EndGame" || word(board, "CurrentSandboxState") != "SandboxState_GameOver" ||
        word(final, "EndGameStatus") != "EndGame" || !same(final, m, false, true) ||
        !flag(board, "NativeTieBreakRuleMatched") ||
        !played_window(rows, turns, m, turn, first, published) ||
        !number(reference, "SandboxFrame", index(rows.front(), "OpeningFrame"))) return false;

    const auto& modules = at(board, "Modules");
    if (word(modules, "Contracts").empty() || word(modules, "Bridge").empty() ||
        word(modules, "Simulation").empty()) return false;
    const int n = index(board, "NumberOfMajorEmpires");
    if (n < 2 || n > 64 || !number(m, "NumberOfMajorEmpires", n)) return false;
    Seats seats;
    for (int i = 0; i < n; ++i) seats.insert(i);
    const auto& scores = at(final, "FinalFamePerEmpireIndex");
    const auto& players = at(at(rows.back(), "Following"), "Empires");
    if (!members(at(final, "RankedEmpireIndexes"), seats) || scores.arr_val.size() != seats.size() ||
        players.arr_val.size() != seats.size() || at(m, "LatestStandings").arr_val.size() != seats.size()) return false;
    for (const auto& value : scores.arr_val) if (!value.is_number()) return false;
    return true;
}

}  // namespace native_arena::signal_clock
