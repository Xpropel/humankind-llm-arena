# NativeArenaCli (ISO C++17 Zero-Dependency Utility)

Zero-dependency ISO C++17 command-line utility replacing legacy Python launch,
parity, and run-audit helpers. Uses only the C++17 standard library plus native
Win32 APIs (`_WIN32`) or POSIX APIs (macOS/Linux). No OpenSSL, no third-party
JSON libraries, and no Python runtime required.

## Build

### macOS (clang++)
```bash
bash tools/NativeArenaCli/build_mac.sh --self-test
```
Compiler flags: `clang++ -std=c++17 -O2 -Wall -Wextra -Werror`.

### Windows (MSVC / VS 2022 BuildTools)
```powershell
pwsh -File tools/NativeArenaCli/build_win.ps1 -RunSelfTest
```
Locates `vcvars64.bat` or `VsDevCmd.bat` via `vswhere.exe` and standard VS 2022
install roots, compiling with `cl.exe /nologo /std:c++17 /O2 /EHsc /W4 /WX /utf-8`.

## Commands

### 1. `run-utf8 [--env-file-or-stdin-key <ENV_NAME>] -- <exe> [args...]`
- When `--env-file-or-stdin-key <ENV_NAME>` is supplied:
  - Reads the secret strictly **in-memory** from piped `stdin` (if non-interactive
    and non-empty) or from the inherited environment variable `<ENV_NAME>`.
  - Never reads a key file from disk, never persists the secret, never echoes it,
    never passes it on the child command line, and scrubs the memory buffer after
    process spawn (`SecureZeroMemory` / volatile wipe).
  - Wires the child `stdin` to `NUL` / `/dev/null` so the child cannot re-read
    the key pipe.
  - Fails closed (exit `2`) if no non-empty secret is available or if it contains
    `NUL`/`CR`/`LF`.
- Forwards child `stdout` and `stderr` as raw binary UTF-8 bytes (avoiding
  Windows CP936/GBK console pipe corruption) and sets `PYTHONUTF8=1` /
  `PYTHONIOENCODING=utf-8` if absent.
- Returns the exact child process exit code.

### 2. `verify-parity <dirA> <dirB> [manifest.json] [--check-manifest <file.json>] [--write-manifest <file.json>]`
- Computes self-contained FIPS 180-4 SHA-256 digests recursively across regular
  files while ignoring directories `bin/`, `obj/`, `runs/`, `.pytest_cache/`,
  `__pycache__/` and files `.DS_Store`, `._*`.
- Never follows symlinks (flags any symlink as a parity failure).
- Emits a structured JSON summary (`NativeArenaCli-Parity-v1`) including
  `manifestMode` (`"check"`/`"write"`/`"none"`) and `manifestFormat`
  (`"wrapped"`/`"flat"`/`"none"`).
- Supports **both** wrapped `{"files": {...}}` manifests and flat
  `{relPath: sha256}` manifests (e.g., `source.sha256.json`, case-insensitive
  64-hex comparison, `\` normalized to `/`).
- Positional `[manifest.json]` and `--check-manifest <file.json>` are always
  **check-only** and fail closed (exit `1`, never creating/overwriting a file)
  if the manifest is missing. Use explicit `--write-manifest <file.json>` to
  generate a new manifest.
- Exits `0` only on 100% byte-identical match.

### 3. `audit-run <run_dir> [--require-wire-matches] [--require-scoreboard] [--require-action-audit] [--strict-admission] [--require-hash-chain] [--min-turns N] [--expected-models 0=m0,...] [--min-seats K]`
- Reports `hashChainStatus` (`"absent"` / `"valid"` / `"invalid"`, `R24`) and enforces all 15 `R05` research-admission negative checks under `--strict-admission`.
- Strict zero-Python JSONL scanner for `llm_calls.jsonl`, `turn_metrics.jsonl`,
  `action_audit.jsonl`, `native_scoreboard.json`, `match_manifest.json`, and
  `turns/turn_NNNN/empire_E/session_complete.marker`. Rejects UTF-8 BOM, invalid
  UTF-8, duplicate JSON keys, blank lines, and non-finite constants.
- Verifies per call: `HttpStatusCode == 200`, `Succeeded == true`,
  `StreamRequested == false`, `SseChunkCount == 0` (when present),
  `ServedModel == RequestedModel`, zero `"1017"` model hits (`zeroCallsTo1017`),
  and `WireMatches == true` (mandatory when `--require-wire-matches` is set).
- Verifies `action_audit.jsonl` SHA-256 hash-chain (`prevHash`/`hash` or
  `PrevHash`/`Hash`), seat/turn/phase counts, and B1
  `OrderBuyAllTradeResourceAccesses` warnings (skipping sensitive keys).
- Verifies `native_scoreboard.json` tie-break order (`FameScoreEmpireSorter`:
  truncated integer fame desc, higher seat index wins ties) and
  `NativeTieBreakRuleMatched` witness agreement.
- Verifies `match_manifest.json` metadata and zero `"1017"` model hits in
  `RedactedConfig`, plus `session_complete.marker` coverage per seat.
- Verifies turn progression `>= N` across seats (default `min-seats = 4`, or exact
  seats in `--expected-models`).
- Scans text files (`<= 64 MiB`) recursively for secret-prefix leaks without
  ever printing matched secret values (ignores only explicit regex definition
  lines containing `SECRET_PATTERNS` or `re.compile`).
- Outputs structured JSON (`NativeArenaCli-AuditRun-v1`); exits `0` on `PASS`,
  `1` on `FAIL`, `2` on invalid arguments.

#### Action view storage

A new prepared match can opt in with `CompactActionViews` set to `true`.
The recorder publishes `ActionViewEncoding` as `gzip1` in the manifest
before the first player decision. Ordinary runs keep the plain format.
Resume uses the recorded mode. Keep the original directory intact when
moving a match to a newer recorder. Never convert pages in place.

| Record | What the reader checks |
| --- | --- |
| `scenario_reference.json` | The game and load match the prepared run. |
| `action_view_index.jsonl` | Each committed row binds a seat, turn, frame and page. |
| `Bytes`, `Sha256` | Length and digest of the original UTF-8 bytes, including whitespace. |
| `StoredBytes`, `StoredSha256` | Length and digest of the single gzip member on disk. Only packed rows carry this pair. |

A packed page has a canonical `.json.gz` name and decodes to at most
128 MiB. The limit on stored bytes is the original length plus 1 MiB.
An alias reuses its seat's first verified owner and both digests. A repeated
observation adds no second page. Opening views keep their separate format.
A valid opening digest does not establish that an action page was saved.

Run `audit-run` on a closed copy. A pending publication marker, a torn
index, an unbound page or a conflicting seat fails the integrity check.
If a write was interrupted, retain the evidence and restore a verified
boundary. Do not remove the pending marker to make a check pass.

The secret scan checks action page text after decoding. Other scanned
text files retain the 64 MiB limit. When the scan cannot finish, the
report returns `secretScanComplete=false` and a null `secretLeakCount`.
A successful scan still leaves real player data private. Keep archives,
credentials, configuration, requests and responses out of source releases.

### 4. `summarize-run <run_dir>`
- Reads `tool_calls.jsonl`, `action_audit.jsonl`, and optional `turn_metrics.jsonl`
  strictly (via `parse_jsonl_strict_file`).
- Emits `NativeArenaCli-SummarizeRun-v1` JSON with exact primary-key counts:
  - `toolCalls`: `byToolName`, `errorCodeCounts`, `succeededCount`, `pendingCount`,
    plus separate `catalogChangedTextCount` and `placementUnverifiedTextCount`
    (never conflated with `action_audit.jsonl`).
  - `actionAudit`: `byOutcome`, `byPhaseKind`, `bySeat`, `byActionType`,
    `byOrderType`, `byCurrency`, and exact `byActionOrderCurrency`
    (`ActionType|OrderType|currency` — preserves `evolve_outpost_to_city` vs
    `evolve_culture` and `develop_deposit` distinctly).
  - `turnMetrics`: `turns`, `eraTransitionCount`, `factionTransitionCount`, and
    per-seat `eraDeltasBySeat` (`startTurn`, `endTurn`, `startEra`, `endEra`,
    `eraDelta`, `eraChanged`, `startFaction`, `endFaction`, `factionChanged`,
    `startFame`, `endFame`).
- Exits `0` on `PASS`, `1` on `FAIL`, `2` on invalid arguments.

### 5. `self-test`
Runs built-in verification covering FIPS 180-4 SHA-256 vectors, strict JSON
typing/rejection, `verify-parity` ignore rules and manifest checks, `audit-run`
wire-match/1017/HTTP-200/stream/turn/secret-leak gates, and `run-utf8` piped
secret injection with raw UTF-8 CJK/emoji stdout/stderr forwarding and exit code
preservation.

## Modules
- `native_arena_cli.cpp` — CLI dispatch
- `sha256.{hpp,cpp}` — self-contained FIPS 180-4 SHA-256
- `json_mini.{hpp,cpp}` — strict RFC 8259 JSON parser, UTF-8 validator, JSON quoter
- `cmd_run_utf8.{hpp,cpp}` — Win32/POSIX UTF-8 child runner with raw binary pipe forwarding
- `run_utf8_env.{hpp,cpp}` — in-memory secret reading, memory wiping, Windows env/arg quoting
- `cmd_verify_parity.{hpp,cpp}` — recursive SHA-256 directory parity checker
- `cmd_audit_run.{hpp,cpp}` — JSONL wire-match/1017/turn run auditor
- `cmd_summarize_run.{hpp,cpp}` — R27 exact primary-key run summarizer
- `audit_extras.{hpp,cpp}` — strict JSONL parser, `action_audit.jsonl` hash-chain/B1 scanner, `session_complete.marker` coverage
- `audit_scoreboard_manifest.{hpp,cpp}` — `native_scoreboard.json` tie-break verifier, `match_manifest.json` auditor, JSON summary writer
- `secret_scan.{hpp,cpp}` — portable UTF-8 path helpers and zero-echo secret scanner
- `cmd_self_test.{hpp,cpp}` — standalone self-test suite
