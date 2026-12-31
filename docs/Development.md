# Separate checkouts and protected builds

## Checks without the game

Use Node.js, a Git build that supports `--no-lazy-fetch` and a system PowerShell XML reader from the repository root. These commands require no game installation, model service or .NET SDK.

```powershell
node tools/verify_source.cjs
node tools/verify_source.cjs --history
git diff --name-status sr37-r281 sr37-r282
```

The default check inspects the Git index. With `--history` it checks all revisions reachable from local refs. History checks reject shallow clones. Use a complete independent checkout.

## Windows builds

Work in a separate checkout and read the [project safeguards](../AGENTS.md) first. Run the examples below from the repository root.

- The protected entry point requires PowerShell 7.5 or later.
- The orchestrator and TransferAudit use .NET 8.
- The bridge targets .NET Framework 4.7.2. It requires the managed assemblies from a licensed local game installation, BepInEx and Harmony.
- Dependency restore may contact NuGet.

Start with the guard self-check and the task preflight. Stop if either fails. Do not bypass the guard or edit the user or system `PATH`.

```powershell
$guard = '.\BuildSafety\Invoke-Guarded.ps1'
$task = '.\BuildSafety\Build-Source.ps1'
& $guard -SelfTest
& $guard -ScriptPath $task -CheckOnly
```

Verify that the self-check reports `SdkInvoked` as false, `ParentAndPersistentValuesUnchanged` as true and `ProjectTools` as zero. Review the task script before proceeding. In the same terminal, run only the commands for the components you need.

```powershell
& $guard -ScriptPath $task -ScriptArguments @('Orchestrator')
& $guard -ScriptPath $task -ScriptArguments @('TransferAudit')
```

For the bridge, replace the placeholder with the absolute path to your local game installation. The task stages output under `artifacts/bridge` in the checkout. It neither installs the plugin nor starts the game.

```powershell
& $guard -ScriptPath $task -ScriptArguments @('Bridge', '<absolute-game-installation-directory>')
```

The build task supports only these three targets. The repository also includes source for the other solution components and the C++17 native tools. Historical scripts and live tests require separate verification in their approved workspaces. No step automatically starts a model or deploys the plugin.

## Trace one decision

Bind each read by game, load, seat, turn, frame, observation sequence and capture time. A turn can contain several visibility changes. Check the opening overview against its own seat snapshots and compare the player's decision with the matching opening record. Different capture frames can explain a count change only when the individual tile sets support it.

Compare each value against the source used to display it. The ordered research queue can extend beyond an AI projection. A shared project's total can differ from the amount invested locally. For city production and science, preserve the base and the rate after the active mode has taken effect.

Inspect the native ticket, the before and after views, and the tool response separately. A move to the requested tile proves arrival. A later settlement may belong to a separate order. Require that order's own observation pair and check its receipt against the next eligible model request. Keep missing observations unresolved.

## Resume at a turn boundary

Verify the unused boundary, the original journal digests and the current game, load and seat identities. Same-load continuation also requires matching host, client, contracts, bridge, simulation and player manual versions. Keep the original duration and player settings. A changed build needs a new verified handoff. Save a named checkpoint and verify it before leaving a held game. After loading, compare the map, players, armies, settlements and balances before allowing model calls. Keep records from the old load separate.

The spectator has access to the whole world. Keep spectator captures and operator records outside all player requests. A battle report describes that battle. For the overall winner, require a published game result and check the final roster against the active victory rule.

## Check a reported elimination

Compare the declared player count with the distinct seat indices in the overview and the turn barrier. Require an explicit life state for each relevant seat. Treat a missing row, a duplicate index or an absent boolean as incomplete evidence. A selected controller can lose its last unit while a different player remains alive.

Record the first game-end signal and the later publication of standings separately. Check the order of both observations against the release of the last played turn. Compare seat identities, life states and exact fame before comparing zero-based and one-based ranks. Preserve the original records if any comparison fails.

## Distinguish a busy snapshot from a changed player

An HTTP success can still return an unreadable turn barrier. During an ordinary opening, a matching control policy and the exact empty `AiApiMutexBusy` response permit another sample. Keep the overview, seats and barrier together. After three unsuccessful samples, stop. Never issue an order from a busy response.

When a seat disappears during release, check both life readings, the original decision, the preceding native order and the absence of a new dispatch. The release diagnostic records the correlation separately. Preserve its source journal for independent review. An existing ticket keeps its original outcome.

## Match observations by time

A player opening and a spectator map can describe different moments of the same turn. Check the world, load, turn, seat list, frame, and UTC timestamp before comparing income or visibility. A map marked `LaterSameFrame` or `LaterSameTurn` can be drawn with its own timestamp. Keep the player's opening and its visibility boundaries intact. Only `ExactCapture` establishes a matching observation. Older archives without timestamps retain their `LegacyFrameOnly` diagnostics.

Check `seatsCompared` and each seat's `yieldCompared` alongside the mismatch counts. A seat with no common measurements contributes no comparison. The inspector still checks that seat for information hidden by fog of war.

### Check an earlier map

During a normal turn, inspect `observer_window.json` before interpreting a map with a timestamp earlier than the player opening. A completed window records the collection order and the uncompressed digests of the available spectator samples and the common player overview. Initial setup and handover use their existing capture order.

A `Pending` window is incomplete. If a declared file is missing or its bytes, seat list, world or timestamps disagree, leave that window unverified. A verified earlier map can be displayed with its own time. Compare income only for matching captures. When two reads share a frame, check their observation sequence and UTC time before interpreting any difference.

### Review delayed results

Check the army, target and visibility in the issuing player's view. A cleared destination is not proof of arrival. A new entry in the surveillance list alone has no location or construction status. Keep the original result when a later observation confirms a foundation, and verify any subsequent direct order separately.

For imports, count link upkeep once per partner. Keep the purchase price, the change in link upkeep and the empire total separate. For a city upgrade compare the district field, the sum of the district rows and the independent city total. Preserve the values when they disagree.

### Review an outpost order

Match the seat, turn, action identifier and receipt. Compare the same army and members before and after the order. Record their coordinates, movement points, visible destination and the target territory. Keep the result pending if the army moved without a confirmed foundation. A separate move or a later site must keep its own observation time.

For a split, retain the selected members and the exact edge. Use the tactical deployment view to check a unit and its available destinations. A cell on the strategic map can be unavailable to the battle interface.

### Interpret partial data

Verify each declared sample in an observer window. A null summary indicates an omitted observation. A declared file that cannot be verified invalidates the window. A sector of unexplored or fogged terrain cannot supply current tactical facts.

Compare research by technology identity before comparing the amounts in two queue slots. Record the observation sequence alongside the frame. Review `science-order-windows.json` and `retired-research-panels.json` separately from the original checks. Both reports are diagnostic only.

### Verify a reserve choice

Use the battle and participant in the current player view. Select a listed `battleUnitId` and retain the deployment permissions and order of the offered reserves. A missing identifier, an out-of-scope unit and a rejected engine order have different evidence. Verify the same unit in the later deployment view before reporting placement. Preserve a stricter independent audit as a separate result.

### Check a city placement near a battle

Compare the exact selected tile and city in the player's observation at submission. Require a single rejected placement, a matching ticket and an unambiguous visible overlap. A neighboring tile, the city center alone or tactical visibility alone cannot establish overlap at the requested location. Keep the engine's rejection reason unknown unless it is independently available.

### Interpret faith observation windows

Read `faith-observation-windows.json` alongside the original comparisons. Check the city identity, observation order, district totals and city totals at each sample. A later agreement can help localize a difference in time. Keep each original mismatch and assign no score credit to the window.

### Trace a camp arrival

Follow the army, its members and the exact destination across observations. A cleared route and a matching position establish arrival. Look for the camp centre and its owner in a later player view. A camp elsewhere in the same territory cannot satisfy that check. Record the cause only if an independent action link exists. Before issuing another order, check the current outposts.

### Check a receipt across a turn boundary

Compare the original order and the verified player snapshots with the next request for that seat and load. The final batch can follow a single system-generated notebook storage notice. Validate its exact turn, sections and delimiters. Check the full tool reply separately when one exists. An exploration toggle establishes a historical setting change. It supplies no later position or movement.

### Reconcile a purchase

Check the quoted unit price, requested total, quantity already owned, change in access and treasury. Verify each listed city against its queue head. The repeat purchase check can omit one unchanged camp only if both snapshots report an explicit empty queue and an observed length of zero. Missing data must stay unresolved. For a city buyout, keep payment, queue and asset evidence separate.

### Interpret a placement preview

Use `map_city` with `previewItem` and `compact=true` to compare sites. Omit `compact` for the full footprint. A listed tile and an affordable quote can coexist with a construction restriction. Check the item in the current city catalog. A rejected order does not establish which rule caused the rejection.

### Audit the last decision of a turn

Match the signed reply to the next request from the same seat and session. When the action closes the turn, check the next opening for a historical reminder. Keep receipt delivery, the player's observations and independent native samples separate. A missing source or an ambiguous recipient leaves that comparison open.

For a paused segment, verify the saved boundary and its ledger digests before using `closing-explore-history.json`. This diagnostic can establish a previous setting. It does not establish later movement or grant receipt credit.

## Verify a reply

A native acceptance starts a pending receipt. Bind the subsequent observation to its actor, selection, and outcome before assigning credit.

- For a movement attack at the end of a battle round, match the selected approach, the native hit, the unit's action count, and the change in the visible target's health. The unit's earlier tactical sight can establish its own position. It grants no new permission to inspect terrain or issue orders.
- A gift can disappear when contact with the sender is lost. Modern replies require the same living contact in both observations. An unrelated increase in treasury cannot establish the sender's identity.
- On a remembered settlement site, a combined movement and settlement request can submit a real order. If the game cannot confirm the selection, keep the target and turn limit in the short refusal. Recheck the army before another decision.

## Inspect queue differences

The transfer report keeps each original mismatch and the original exit status. `QueueConflictReview` counts observations by category and also shows repeated rows, distinct views, and distinct seat revisions. A verified shared project can expose local and total investment at different levels. A shorter technology projection requires a checked prefix, complete catalog, and matching department and player queues. Leave insufficient evidence unresolved. These diagnostics grant no execution credit.

## Model configuration and test coverage

The [sample profiles](../scripts/profiles) document the parameter structure, including a [four-seat example](../scripts/profiles/xs-deepseek-1214.example.json). They contain no user credentials. The reserved host `relay.example.invalid` cannot serve live requests. A separate runtime environment manages real endpoints, model permissions and credentials.

The sanitized source uses a placeholder for the trusted relay host in both the orchestrator and the audit tools. To restore this channel, use an isolated private build copy, restore the exact approved host in both components and the runtime settings, and revalidate transport and auditing. Changing the configuration URL alone will fail the host checks. Never relax host matching or send relay credentials to a custom endpoint.

The static audit tables come from archived packages. Some historical tests also require game DLLs, external scenarios, the original launcher or local services. Record the scope of each run. Report missing prerequisites as skipped tests and keep static checks separate from live results.
