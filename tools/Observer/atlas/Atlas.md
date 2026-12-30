# Local four-seat spectator

This Node.js viewer draws an omniscient map for a trusted spectator. The controls and status messages are in Chinese. You can inspect a recorded opening without a running game. Optional live mode reads a game that is already running. Keep this page and the generated map away from participating players and models.

## Inputs and startup

Use a current Node.js LTS release. The viewer uses only built-in modules. Keep `observer.cjs`, `survey.cjs`, `landscape.cjs`, `arena.html`, `arena.css` and `arena.js` together.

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

The viewer checks the grid coordinates and reciprocal edges, derives the row offset from the recorded neighbors and renders the **last segment's first recorded turn** as the fixed terrain base. Relief, vegetation and river curves are illustrative. The tile grid and observed ownership determine borders. The map does not reconstruct later terrain changes. The opening overview and full snapshot need to agree on identity and turn. The map uses the full snapshot's own frame.

The viewer supports up to 64 segments, maps up to 512 cells per axis with at most 20,000 tiles and a 20-million-pixel rendering limit. It accepts manifests and opening overviews up to 8 MiB each and full snapshots up to 96 MiB compressed or 384 MiB expanded. Large maps require time and memory to render.

## What the page reports

- Without a bridge port, the map and roster show the verified recording. The counters come from the listed manifests. They can cover more turns than the map.
- With a bridge port, only two fixed loopback GET paths are used, `/api/v1/game/overview?fresh=false` and `/api/v1/spectator/god-view?includeHexes=false&fresh=false`. Only the last verified load can supply live data. Readiness comes from the overview. Overview and map frames are labeled separately. Older turns, mismatched life readings and stale layers cannot supply current borders. A lost connection is labeled explicitly.
- A missing life flag leaves the survivor count unknown. A single living seat is provisional until the game reports an end. Survivor status alone does not establish a scored winner. A manifest's end flag cannot turn an opening snapshot into a final roster.
- Colors show current holders, including occupiers. Thin optional lines show internal territories. A missing owner differs from an explicitly unclaimed territory. The controls filter observations of armies, settlements and battles. The viewer never infers a command from a change of position.
- Manifest counters are recorded totals. An absent counter in any segment makes that total unavailable. Cache and reasoning counts are shown separately and never added to input plus output. This viewer does not authenticate the model, verify billing or independently audit outcomes.

## Local data boundary

Startup writes only `atlas-map.json`, `relief.png` and `preview.png` to the new cache. These files reveal the recorded map. Keep them private and outside source control. A failed startup may leave a partial cache. The viewer never overwrites or deletes one.

The HTTP server binds to IPv4 loopback. It serves a fixed set of in-memory assets, projected map data and status. It accepts GET only, checks the Host and browser origin, and has no file browser, control endpoint, proxy or upload. Do not expose it through a reverse proxy or tunnel. Other local users and processes may be able to access a loopback service.

The viewer reads no model request, response or event journals. It projects only selected fields from the required records. It omits display names, free text, game and load identifiers, seeds and any embedded settings from the page and cache. Its consistency checks assume trusted local recordings and a trusted local bridge. They do not authenticate the archive or prove that it was never altered.

## In-memory checks

From this directory, use `node --test atlas-check.cjs` to register six synthetic test groups against the viewer modules. They cover record parsing, opening identity and clocks, both PNG resolutions, map topology, observation freshness and ordered continuation checks. They use no run directories, bridge traffic, browser or cache files.

These checks exercise the data and rendering functions. Separate integration checks are still needed for file and HTTP boundaries, real recordings and browser behavior.

## Suggested checks before use

1. Compare a four-seat recording with a consecutive reload. A changed forest should render from the second snapshot. A changed territory assignment for a tile, repeated load or missing turn must fail.
2. Try duplicate tile indices, a broken neighbor link, an existing cache and a cache inside a run. Confirm that none overwrites existing files.
3. With a controlled bridge fixture, change turns before the next map arrives. The previous borders should disappear until a matching map arrives. Check the left and right seams on a wrapped map and the absence of a seam on a non-wrapped map.
4. Compare an unknown life flag, one surviving empire before settlement and the same roster after a confirmed end. Check that a recorded opening stays historical when the bridge is unavailable.
5. Use synthetic names containing markup and private-looking text. Verify that no names or markup reach the projected responses. Check rejection of unsupported paths, non-GET methods and foreign origins.
