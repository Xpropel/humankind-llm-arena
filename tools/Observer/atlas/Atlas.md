# Local four-seat spectator

This Node.js viewer draws an omniscient map for a trusted spectator. The controls and status messages are in Chinese. You can inspect a recorded opening without a running game. Optional live mode reads a game that is already running. Keep this page and the generated map away from participating players and models.

## Inputs and startup

The map centre is stored in tile coordinates. Resizing the panel preserves that point within the map bounds. Terrain noise follows the grid dimensions and row offset. Vegetation uses a separate sequence per cell so a local edit leaves distant coastlines and rivers in place.

Check the map's observation time when the overview advances. Repeated copies of an older observation do not renew its freshness. Temporary read failures allow a bounded retry on a later poll. A duplicated army identifier cannot add troops twice. A settlement's capital and population labels require a matching owner, location, status and identity.

Use a current Node.js LTS release. The viewer uses only built-in modules. Keep `observer.cjs`, `survey.cjs`, `observer-window.cjs`, `seat-counts.cjs`, `landscape.cjs`, `arena.html`, `arena.css` and `arena.js` together.

From that directory, pass a local run directory and a **new** cache directory outside the source and run trees. The cache's parent must already exist. The examples use shell variables for paths you supply.

```powershell
node ./observer.cjs --run "$run" --cache "$newCache"
```

For a continuation, list the runs in chronological order. Repeat `--continuation` once per additional run. To opt into live reads, supply the local bridge port. You can also choose a stable, separate web port.

```powershell
node ./observer.cjs --run "$firstRun" --continuation "$nextRun" --cache "$anotherNewCache" --bridge-port "$bridgePort" --port "$webPort"
```

Open the loopback address printed after startup. Without `--port` the OS selects an available port. Explicit ports must be distinct integers from 1024 through 65535. Stop the viewer with Ctrl+C. Restart with a fresh cache path to change runs or source files. A tab on the same web port reloads when the asset revision changes.

## What the viewer checks

Each run must contain the following files in the recorder's original layout.

- `match_manifest.json` identifies the game, load, map, seat count and recorded turn range.
- `turns/turn_NNNN/overview_start.json` identifies the opening of `FirstRecordedTurn`. The numeric folder suffix has at least four digits, padded with leading zeros as needed.
- `turns/turn_NNNN/god_view_full_hexes.json.gz` supplies the full spectator grid and its own overview for that turn.

Every segment must identify the same game, world seed, dimensions and wrap setting, with a distinct load and exactly four major seats, numbered 0 through 3. A continuation must begin exactly one turn after the prior segment's last recorded turn. A confirmed end cannot have a continuation. Overlaps, gaps, duplicate loads and mismatched topology stop startup. The topology check compares tile indices, territory membership and sorted neighbor links. Chopping or planting a forest may change the terrain without changing that topology.

The viewer checks the grid coordinates and reciprocal edges, derives the row offset from the recorded neighbors and renders the **last segment's first recorded turn** as the fixed terrain base. Relief, vegetation and river curves are illustrative. The tile grid and observed ownership determine borders. The opening overview and full snapshot must agree on identity and turn. The base uses the full snapshot's own frame.

### Spectator capture order

Some turns publish an `observer_window.json` beside the opening. The viewer accepts schema 1 in `BeforePlayerOpening` mode. It verifies the exact bytes of `overview_start.json` and the expanded bytes of each declared `god_view_summary.json.gz` and `god_view_full_hexes.json.gz` against their SHA-256 digests. A pending, malformed or inconsistent window cannot authorize a layer. An explicit null omits that sample even if its old file remains on disk. The first turn of a segment still needs a full grid.

The basis supplies the lower time bound only. There is no separate basis roster or hash to verify. From basis through summary, grid and player opening, frames and exact UTC capture times must never regress. Advancing a frame requires a later time. The recorded samples must agree on the game, load, plugin, world and four seats. A seat can be eliminated at a later capture but cannot reappear. A spectator grid captured before the player opening keeps its own frame and is labeled as earlier even if both captures share a frame. Its territory and unit observations do not replace the live map.

Without a window, the legacy rules still apply. A grid cannot precede the player opening by frame or by an available pair of capture times. A grid without a timestamp can supply a fixed base only. These local checks detect mismatched files. They cannot authenticate an entire replaced recording.

### Recorded terrain and construction

In recording mode the viewer reuses the last segment's verified opening, including its site markers. It does not scan later turns. Live mode can add an overlay from the same file layout for the current turn of the last segment. The overlay needs a fresh map and overview, a matching world and topology, and a recording no later than either observation by frame and UTC time. Missing, invalid or future recordings leave the overlay pending. The map shows the base turn, map frame and grid snapshot frame separately. Construction may have changed since that snapshot.

- A ring marks a known terrain difference from the base. A star marks a confirmed holy site. Squares appear at higher zoom for other confirmed extensions and wonders. Hover over a tile to inspect its recorded surface. An unknown terrain code never counts as a change.
- Each site needs a district row with a positive identity, matching coordinates and the same definition on the recorded grid. Any positive district marker must agree. A city surface alone or a queued project cannot create a pin. Conflicting observations can hide pins. The construction count excludes administrative districts and cannot establish the length of the district list.
- The spectator overview must include the matching world seed. A window requires redacted player seeds. Legacy or live player views may omit the seed or supply the exact matching value. Game, load, turn, frame, dimensions, wrapping and the four-seat world must match before the viewer uses that player's observations.
- A single background worker validates a changed set of recorded files under a 30-second deadline. It checks the window and player header first when loading a new window. The live viewer checks file metadata before reusing a ready layer and hides it if a file has changed. The background refresh normally runs every 12 seconds and retries missing legacy files after about 3.5 seconds. An unchanged set is not repeatedly decompressed. No extra bridge requests are made.

The viewer supports up to 64 segments, maps up to 512 cells per axis with at most 20,000 tiles and a 20-million-pixel rendering limit. It accepts manifests and opening overviews up to 8 MiB each, window metadata up to 8 KiB and each spectator snapshot up to 96 MiB compressed or 384 MiB expanded. Large maps require time and memory to render.

## What the page reports

- Without a bridge port, the map and roster show the verified recording. The counters come from the listed manifests. They can cover more turns than the map.
- With a bridge port, only two fixed loopback GET paths are used, `/api/v1/game/overview?fresh=false` and `/api/v1/spectator/god-view?includeHexes=false&fresh=false`. Only the last verified load can supply live data. Readiness comes from the overview. Overview and map frames are labeled separately. Older turns, mismatched life readings and stale layers cannot supply current borders. A lost connection is labeled explicitly.
- A missing life flag leaves the survivor count unknown. A single living seat is provisional until the game reports an end. Survivor status alone does not establish a scored winner. A manifest's end flag cannot turn an opening snapshot into a final roster.
- Colors show current holders, including occupiers. Thin optional lines show internal territories. A missing owner differs from an explicitly unclaimed territory. The controls filter observations of armies, settlements and battles. The viewer never infers a command from a change of position.
- A square marks an outpost under construction. Its territory and the current owner's view at the same map frame must agree on the pending status, settlement identity, main territory and exact center tile. A pending site adds no city, capital or population claim. Incomplete or conflicting evidence leaves the affected pin out and marks settlement coverage incomplete.
- The battle strip can center the map on a confirmed battlefield. If the field is unknown, a separately labeled button can locate a main army using its matching roster. This does not place a battlefield marker at that army's location. Conflicting battle flags from a newer overview hide stale battle controls.
- Manifest counters are recorded totals. An absent counter in any segment makes that total unavailable. Cache and reasoning counts are shown separately and never added to input plus output. This viewer does not authenticate the model, verify billing or independently audit outcomes.

## Exploration, current sight and sharing

Each seat shows known tiles and visible tiles from the displayed overview. Known tiles can be under fog of war. An eliminated seat keeps the visibility count reported in that overview. Its observation time can differ from the time of elimination. A missing count hides the bar, while a measured zero remains visible. Equal totals do not establish identical cells, an agreement or the origin of any observation.

Select a seat or hover over its counts to check map and sight sharing. The viewer uses only the compact spectator reply already admitted for that frame or the authenticated summary in the displayed opening publication. It checks all four player maps against their own overview. The selected seat's scope lists the seat numbers explicitly indicated by each channel. A missing or out-of-range channel stays unknown. No sharing is inferred from alliances, detection, the world grid or an earlier turn.

The four-seat sharing label requires a matching plugin version, turn, frame and exact capture time, four living seats with equal counts, and both channels explicitly including all four seats in every reading. An earlier opening summary keeps its own turn and frame. An opening and live reading for the same instant must agree. A later frame needs a later capture time. Unversioned legacy boards can retain their counts without a sharing label. The viewer cannot identify which seat supplied a particular tile. These checks add no bridge calls or file reads.

A newly visible tab can check the viewer cache once for a missing live map or an overview older than 25 seconds. Time spent in a hidden tab counts toward that age. The check starts no bridge request. A repeated overview can supply a missing map while still fresh. An expired overview needs a newer reading before it can be shown as live again.

## Recording space and prepared matches

The viewer samples the volume containing the last bound recording directory. It displays available capacity in GiB, rounded down to one decimal place. All open tabs share the same sample. A sample more than 60 seconds old is treated as unavailable. The viewer warns below 25 GiB and discloses no directory names. A warning alone does not indicate a pause.

During prepared play, the host checks available bytes before consuming a handoff or resuming a session. It reserves the smaller of 25 GiB and ten percent of the volume. On Windows it queries the recording path to account for mount points and user quotas. If the reading is unavailable, the host logs a warning and preserves the normal launch and turn rules.

The host checks again after a complete turn, once the next game state and turn metrics have been recorded. A confirmed game ending takes priority. At low space, the host can write the existing boundary checkpoint and set the status to `Paused` with `CompletionReason` equal to `RecordingSpaceLow`. A manual pause retains its own reason. The last turn of a prepared trial keeps its normal completion rules.

The viewer shows the storage pause reason only when the last segment, boundary digest format and current overview agree on the transition. It does not validate the checkpoint file or control the game. A boundary checkpoint records operator state and creates no game save. Recovery requires the original load, intact history, a compatible controller policy and an unused checkpoint. Freeing space alone never restarts the session.

## Local data boundary

Startup writes only `atlas-map.json`, `relief.png` and `preview.png` to the new cache. These files reveal the recorded map. Keep them private and outside source control. A failed startup may leave a partial cache. The viewer never overwrites or deletes one.

The HTTP server binds to IPv4 loopback. It serves a fixed set of in-memory assets, projected map data and status. It accepts GET only, checks the Host and browser origin, and has no file browser, control endpoint, proxy or upload. Do not expose it through a reverse proxy or tunnel. Other local users and processes may be able to access a loopback service.

The viewer reads no model request, response or event journals. It projects only selected fields from the required records. It omits display names, free text, game and load identifiers, seeds and any embedded settings from the page and cache. Its consistency checks assume trusted local recordings and a trusted local bridge. They do not authenticate the archive or prove that it was never altered.

## In-memory checks

From this directory, use `node --test atlas-check.cjs` to run the in-memory checks. They cover record parsing, opening identity, both PNG resolutions, topology, ordered continuations, clock precision, redacted player metadata, district conflicts, terrain changes, pending outposts and battle locations. They use no run directories, bridge traffic, browser or cache files.

The same entry point loads `atlas-state-check.cjs` and `atlas-window-check.cjs`. The latter includes `atlas-pause-check.cjs` and covers capture order, digest mismatches, missing or stale files, seat changes, sharing labels, same-frame precision and changes during validation. Separate integration checks are still needed for file and HTTP boundaries, real recordings and browser behavior.

## Suggested checks before use

1. Compare a four-seat recording with a consecutive reload. A changed forest should render from the second snapshot. A changed territory assignment for a tile, repeated load or missing turn must fail.
2. Try duplicate tile indices, a broken neighbor link, an existing cache and a cache inside a run. Confirm that none overwrites existing files.
3. With a controlled bridge fixture, change turns before the next map arrives. The previous borders should disappear until a matching map arrives. Check the left and right seams on a wrapped map and the absence of a seam on a non-wrapped map.
4. Compare an unknown life flag, one surviving empire before settlement and the same roster after a confirmed end. Check that a recorded opening stays historical when the bridge is unavailable.
5. Use synthetic names containing markup and private-looking text. Verify that no names or markup reach the projected responses. Check rejection of unsupported paths, non-GET methods and foreign origins.
6. Replace a partial turn grid with a complete one. Verify that only the matching turn reappears, even if a worker finishes late. Confirm that reverting to recording mode shows only the verified opening.
7. Check the battle strip at narrow widths and in full screen. With no battlefield tile, a main army can be located without showing a battle icon at its position.
