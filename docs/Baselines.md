# Versions and provenance

This repository started a separate Git history from two archived SR37 source packages. Later revisions kept protocol 0.6.20. The original ZIP files, earlier working directories and live match evidence remain outside Git.

| Tag | Scope of the evidence | Files in original package |
| --- | --- | ---: |
| `sr37-r281` | Live verification on turns 66–67. This revision serves as the comparison baseline. | 3,635 |
| `sr37-r282` | Archived as an offline candidate. A later live check covered two turns, as detailed below. | 3,641 |
| `sr37-r283` | Compilation, offline replay and regression checks passed. No live match on this revision. | 3,660 |
| `sr37-r284` | Corrections to restricted replies, continuation refusals and white peace reminders. Two live turns verified after archival. | 3,663 |
| `sr37-r285` | March feedback, overlapping battles, diplomatic replies and lower memory use during archive checks. Verified offline. | 3,675 |
| `sr37-r286` | Surrender term checks, timing of battle receipts and comparison of decision snapshots. Verified offline. | 3,684 |
| `sr37-r287` | Feedback when switching between automatic exploration and manual movement, missing map markers and delivery checks. Two live turns verified after archival. | 3,691 |
| `sr37-r288` | Rechecks for march dispatch, battle previews and diplomatic replies, plus records of feedback delivery and decision times. Verified offline. | 3,708 |
| `sr37-r289` | Verified army selectors, order intent and wake decisions. Two live turns checked after a protected reload. | 3,716 |
| `sr37-r290` | Updated battle reserve and diplomatic gift checks, lookup feedback and the local spectator. See the verification scope below. | 3,731 |
| `sr37-r291` | Focused tactical reads, catalog paging, controller checks and comparisons between player views and simulation data. | 3,747 |
| `sr37-r292` | Complete player rosters, deployment guidance, observation times and final standings. | 3,756 |
| `sr37-r293` | Opening observations, player readiness, tactical pauses and terrain visibility. | 3,767 |
| `sr37-r294` | Spectator clocks, tactical and diplomatic receipts, settlement feedback and queue diagnostics. | 3,782 |
| `sr37-r295` | Player opening timing, settlement and trade feedback, tactical menus and receipt checks. | 3,798 |
| `sr37-r296` | Settlement progress, deployment guidance, city placement details and research diagnostics. | 3,815 |
| `sr37-r297` | Reserve selection, short military reminders, battle overlap at placement and faith diagnostics. | 3,822 |
| `sr37-r298` | Camp arrivals, reserve eligibility, route previews and verification of trade and turn-end replies. | 3,825 |
| `sr37-r299` | City placement guidance, in-transit reminders, military counteroffers and separate exploration diagnostics. | 3,835 |
| `sr37-r300` | Attached-territory settlement notes, research queue confirmation, ideology limit replies, spectator filters and shared-project diagnostics. | 3,837 |
| `sr37-r301` | City FoodProduced breakdown pointers, CivicsShakedown enacted-vs-incoming comparison, OsmosisEffects rule redirects and civic unlocked city-action links. | 3,842 |
| `sr37-r302` | Battle handover and pair-sight disclosures, GameOption end-game trigger reconciliation, direct buyout map hints, framed catalog buyouts and multi-tool TransferAudit bindings. | 3,848 |
| `sr37-r303` | Compact SessionOverrides prompt surfacing, live SpaceRace presence disclosures, NationalProject active-lock and 0-site separation, found_outpost schema guidance and 5-city/Era6/mixed-settlement TransferAudit bindings. | 3,851 |
| `sr37-r304` | NationalProject ExclusionRadius and LiveVisible full-ring sight diagnostics, unconditional LockOnCompletion and deed feasibility hints, plus Era 6 multi-city/Garrison/battle-alert/unconfirmed-stop TransferAudit bindings. | 3,855 |
| `sr37-r305` | Era 6 nuclear launch-eligibility and Missile Silo queue diagnostics with fog-safe failure echoes, plus zero-conflict squadron roster, besieged extractor, trailing read-only companion panel, and 0-MP saved-route TransferAudit bindings. | 3,857 |
| `sr37-r306` | BeingSettled buyout and broken-road trade diagnostics plus zero-conflict T100-T108 TransferAudit bindings across battle alerts, historical panels, denied moves, recruitment, and stopped movement. | 3,859 |
| `sr37-r307` | Recording space checks, verified resume, clearer movement and diplomacy feedback, sequence-bound replay and smaller retained audit views. | 3,877 |
| `sr37-r308` | Army roster read failures, action page journal checks, tactical feedback and more precise movement and queue diagnostics. | 3,887 |
| `sr37-r309` | Optional action page compression, strict recovery checks and format-aware .NET and C++ readers. | 3,901 |
| `sr37-r310` | Independent map counts, clock-aware overlays, player page processing and purchase evidence. | 3,913 |
| `sr37-r311` | City order checks, deployment choices, attack previews and held turns. | 3,932 |
| `sr37-r312` | Shared visibility, action feedback, diplomatic evidence and optional pauses. | 3,948 |
| `sr37-r313` | Gift openings, tactical transitions, settlement paths and observer consistency. | 3,968 |
| `sr37-r314` | Saved match reentry, map visibility after diplomacy and combat preview feedback. | 3,999 |
| `sr37-r315` | Tile coverage, visibility labels and camp order feedback. | 4,002 |
| `sr37-r316` | Player observations, route history and combat feedback. | 4,005 |
| `sr37-r317` | Combat feedback, strike evidence and observer visibility. | 4,024 |
| `sr37-r318` | Battle refusals, outcome evidence and worker transfers. | 4,036 |

### SHA-256 of the original packages

| Revision | SHA-256 |
| --- | --- |
| R281 | `F8CA0785F0C25F983BD4E723CC4CB839A5B9B68B834597628B002825E3FFFE3F` |
| R282 | `8E833EAE0D31DDB4E469AB624A4AA4E0F3E296039218FAD06289AEEB244D7A05` |
| R283 | `FA466CAC4C2763D992AB2935CB295AC3703DCFBFDC90C07758B1C998089821BA` |
| R284 | `B866BFC592A3958755B392E6B774B35C8811DF9E33D049DAC89B34BEA941F50A` |
| R285 | `5AF970F48E0D5D3B22CC58DB2A63B06DA56E0C3ED278D92C9A17085F71444C4B` |
| R286 | `802E29DFEF0F5287F85D7A77CFEAFCE9E961DAB8B5ACF8D8BDA56B05032AE9B7` |
| R287 | `E3CC105B5805A2B4279B84C01C88785C363BB0B61B674BEAE78A2A534292DCC9` |
| R288 | `9EF32E05148897CA9572A22E4D598620C1DD23B78BD5D6BC2E8FCE73B9C1BAE5` |
| R289 | `BA2FD30ECD5BDE145B8A901770819CB62ACDAF73BE42EAFF310852F39E4D5DB7` |
| R290 | `4A86B7DA4CF09FAD799D8106CFEB1B9EA14E0C290CD5DD88630B57E94E6748CF` |
| R291 | `AE76B23D51976DCA58C411C9EC49FEFFB83D77017C7E53AF26C159C9808A053F` |
| R292 | `285D6F3ED7A26C556F895EB35D501E362CFD3BFB26761DB98EAC52E2FBBDFB08` |
| R293 | `90A1C85B17047E5EFFF8F56497E8F83203612976C8C33F274D7395F69D7DE6DC` |
| R294 | `5D44BCA89AB4D90DF6EA4D18DA7D0051D557FD5F5329C61B3AACF4407C237BB9` |
| R295 | `1222499FF63E7F0BFAF4F27AA0074A6EF1EBFCA2C32339650561211A7F3E5E7C` |
| R296 | `C094F5BBFECD0ADB21339E39467C5AE5E8D77D26FCFAF290A4D28F41A3D8B9EB` |
| R297 | `38205F6BB34DFEF3E03CBAFD808CA15C17C1A0E9A5FFFF62029381631A1CD70A` |
| R298 | `31823D6DE017C1696EB97962C405B8F3279912AA3BB192E4FF9108F3AA6EFA61` |
| R299 | `065EF5F4F4D9B176C035366709BD20F516DC024D2A96AD88252E355C90912B14` |
| R300 | `2F94386B7E97E1C6EB9090DE4F691C9EE604ECE2E4FC6C29DB01A2319A7A9C67` |
| R301 | `1063DCF69260728C67A4BB09EAA23A888CD136FC51BF4CECF75D5A68FEB7A1F5` |
| R302 | `7D953B47A7B76FE6D7F1F4FAF434A799C1E48EB7D96C39E78A7BAE87ABF103B0` |
| R303 | `F32524B3DF7767108308ED589D24517B2CE30A972A9840FF7FD980BDD364B513` |
| R304 | `1F1DAE474329C86556166FE1FF6AFAB91B6C07C03147991DF858429C4A5360A2` |
| R305 | `30D691F8A35096A358F14E26CBC01A3EBBB1F5A746BF2705025AEA964C71CE9E` |
| R306 | `8472F804FA97FE31C0056ADBD706DBAF8D902B85184EE3E8585532CA9454ED66` |
| R307 | `A3DE6F60EE5FF15FC476F58D9A8AEFD64C5C604ED157D7D96CEF8CAEE4FD343C` |
| R308 | `28D017168F5C7A0CFEE4A94966887F5ECC5A1204AB24FC2C1005FB6F8DF10899` |
| R309 | `29B9DF216B253C1518C670B3182475F9B7FD94D7285354C7EEA90ECC56DDC74E` |
| R310 | `AAEFD8ED1886AF9AE1AE0E58F223D3E9DC891F6DD6003C4BFA8242C825807383` |
| R311 | `4ACD52F97EC30CE8C7455E50CA129AA9885CF1CC930A5B29F3DFD52D6ABC8BE8` |
| R312 | `1B843A08B69C9EEE48D2B33C33167D576D9D6D7BC86E9655349E5A2159A64B9B` |
| R313 | `17230995DFBBE46F680A3A6C4600D80AC4E843017E5587EAD91BDA2208AF3D88` |
| R314 | `0A7A891ECF862142ED0271D7193D53D644A9E7E39BB2A4C899E465E3BC561839` |
| R315 | `DAC52775B65B321B87DB6536F45618C430E65E4D325DD53620576FA46A00B2B4` |
| R316 | `C8830B8EEDF68DB428D26541F3CDEB95C92A4B6F16ECFDC546E251098ECB5E24` |
| R317 | `842119C8A298CB2C5B1480F34F388C47887F1C146951F5318962126FEE32091F` |
| R318 | `5BC9806F13CA7E24DC2D95F142A8340AE76FEDA58F3487A3ACD805639B435BF4` |

These digests identify the archived packages before import. Git tags and tree objects identify the filtered, sanitized contents of the repository. Each file in each original package also passed a SHA-256 check against that package's independent manifest.

## R282 changes

R282 updated 14 C# files and two generated field fallback tables.

1. Concurrent battle previews now match the requesting army and visible target even when replies arrive out of order or visibility changes.
2. City purchase receipts distinguish the amount paid, the next quote and visible changes in food or science. When the evidence cannot identify the same target, the original receipt stands.
3. Forestry actions report paired terrain observations for the same tile. A change in terrain alone does not establish its cause.

## R283 changes

R283 updated 83 C# files and two field audit tables relative to R282. The protocol and game plugin interface remained unchanged.

- **Military.** When a normal turn opens with a large context budget, the current player's view can show whether each army may continue its route. Three complete note sections take priority. The host omits the entire set of new flags if any army on an active route is missing, the readings conflict or space runs out. A flag neither moves an army nor proves arrival. Menu and opening checks add no order credit.
- **Combat.** The host distinguishes an approach route, a direct preview from the current tile and a dispatched order. A signed request hint and an independently verified in-place preview establish only that the preview returned information. They cannot confirm engagement or the outcome of a battle. During a wake-up, the covered preview, route, movement range and reinforcement panels omit advice to issue disabled strategic orders. Retreat reports are checked against the body digest, notification identity and delivery sequence for the same seat.
- **Diplomacy.** Reply options depend on the signing party and visible buttons. The host distinguishes the sender of a counteroffer from its signatory. In the observed white peace case, the recipient could only sign or ignore the proposal. The host must still check button costs when the offer omits a price. After a single signing action in a wake-up, that seat's very next request must be the first normal request of the following turn in the same game load. A historical reminder appears only if the peace state, timing and budget checks pass. It cannot carry over to a later request.
- **Cities.** For qualifying consecutive readings, purchase receipts show food production and growth before and after the purchase alongside the original payment and next quote. Unobserved causes remain unknown.

### R282 live verification and R283 offline checks

In the two-turn R282 live test, the audit classified all 30 dispatched orders as applied. Of these, 29 had independent evidence for the target and 28 also had specific feedback. The sample included a proposal to end a war, its signing and a read-only preview that found no confirmed approach route. It contained no new field battle orders. After signing white peace, the seat made no further model request in that phase. One purchase spanning a state change lacked independent evidence of the status identity. Both findings stand.

The protected R283 development copy passed 6,229 unit tests and 20,246 audit controls. Strict checks of 4,444 field locations found no fallback values requiring removal. Replays checked army continuation eligibility, preview refusals, retreat notifications, purchase feedback and the next-turn white peace reminder. The replay preserved historical findings and awarded no credit for delivery that never took place.

If a target left sight during a battle preview, generic failure help could still suggest scouting or moving. Wake-up permissions continued to restrict actual orders. Public tests use synthetic data. Match archives remain outside the repository.

## R284 changes

R284 changed 14 C# files relative to R283, including 3 new files, and updated two static field audit tables. Both the protocol and the live game interface remained at 0.6.20.

- **Military.** When a live 0.6.20 continuation request names the wrong army, the refusal keeps verifiable members of the player's own group, the turn, the seat and the observation number. It no longer suggests an alternative order for another group. Incomplete identity, eligibility or roster data suppress the member list. Older clients retain their original messaging, and valid continuations still dispatch as before. These checks cannot establish that a march finished or that the destination stayed the same afterward.
- **Combat.** If a preview target leaves sight by response time or the preview requires adjacency, a restricted reply still reports the read-only result, error type and visibility limits. It omits advice that could prompt a march. When another friendly army is locked in battle, the military and preview panels distinguish a lock affecting the seat from actual participation by the selected army. They omit unavailable reinforcement orders. Normal turns keep the original guidance.
- **Diplomacy.** The new offline report `peace-openings.json` checks white peace signatures with evidence from both parties. It compares the signatory, pre- and post-action views, calls on both sides, budget mode, game load, timestamps, the next turn's first request and the exact historical reminder. It counts projection conflicts separately and distinguishes missing records, duplicates, seat mismatches and conflicting text. It grants no retroactive credit for delivery or combat outcomes.

### R284 verification

The protected development copy passed 6,234 unit tests, 20,312 audit controls and strict checks of 4,445 field locations. Synthetic cases reproduced the previous behavior for lost visibility, battle locks and continuation refusals. Replaying the previous two-turn sample yielded 87,053 checks consistent with the original target, scoring and feedback findings. The original requests contained no reminder from the new version, so the independent audit recorded it as unreported.

A later R284 run resumed on turn 70 and stopped at the opening of turn 72. Three seats made 52 model decisions. One request recovered on retry. The audit classified all 144 dispatched game orders as applied. All 144 had action-specific feedback. Of those, 143 also had independent evidence for the same target. In one buyout, the native reading came after the player view, leaving the evidence incomplete. Requiring agreement across the entire frame reduced the count to 134. All 29 raw discrepancies remain, including 28 for city versus shared project progress and one for the research count.

The sample showed armies continuing active marches, movement across the map boundary and the proposal and signing of two bilateral agreements. It included no new battle orders. The run did not verify the end of a full match, final scoring or all combat branches. Its proportions describe only these orders.

## R285 changes

R285 changed 55 C# files relative to R284, including 12 new files, and updated two static field audit tables. The protocol stayed at 0.6.20.

- **Military.** The host records acceptance, displacement, the active destination and evidence of arrival separately. Stopping en route, retaining an old target and changing routes require different checks. When continuation results vary across armies, the feedback keeps each army's status. Unconfirmed outcomes warn against resubmission. Short summaries preserve the outcome and essential warnings. The audit checks the full receipt separately.
- **Combat.** Participation and aftermath messages must match the same ticket. If a new battle obscures a finished one, the audit checks the original order and the current battlefield separately. It distinguishes besiegers, defenders and other armies on the same tile. Conflicting identities leave the outcome unconfirmed.
- **Diplomacy.** The host checks replies after white peace for each counterpart. It separates pending agreements, counteroffers, gift conditions and upkeep for new trade connection types. Reminders ask the model to handle a pending proposal while leaving the choice to the model. Duplicate, expired or contradictory offers limit the conclusions the host can draw.
- **Views and feedback.** If the city catalog selector is reversed, the correction uses only options in the same visible view. When the final era qualifies for display, the panel explicitly shows zero required stars. The audit reads the relevant opening section, excluding old headings in notes and duplicate rows.
- **Archives and audit.** The archive verification cache retains only five scalar values. A separate diagnostic covers queue-head buyouts sampled after the player view but before dispatch. Matching balances and complete queue identities leave the original verdict unchanged. A missing army list limits what later evidence can establish.

### R285 verification

The development copy passed 6,334 unit tests, 20,513 audit controls and strict checks of 4,452 field locations. No fallback values required removal. The command-line tools, scenario bank and observer also passed 65, 47 and 46 self-checks respectively.

Both versions replayed 120 queue operations and 24 other game actions against 288 before-and-after views from the R284 live run. All 144 execution verdicts and normalized feedback results agreed. Of six reconstructed openings, one gained an explicit zero for the final era. The number of opening fields verifiable against the original text rose from 252 to 253 out of 254. A threshold missing from the original text remains missing. The audit grants no historical delivery credit for the new hint.

Each version made two read-only passes over the same 617 archive files. Digests agreed and the archive stayed unchanged. Peak process working set fell from about 8.55 GiB to 358 MiB. Elapsed time rose from about 30.7 to 33.0 seconds. These measurements describe this sample only. R285 had no live match. Overlapping battles and actual delivery of the new hints still needed live verification.

## R286 changes

R286 changed 24 C# files relative to R285, including 9 new files, and updated two static field audit tables. Engineering tags are independent of the protocol version. The protocol and game interface stayed at 0.6.20.

### If surrender terms change while the model is deciding

Before requesting a decision, the orchestrator records the wartime relationship, proposal identity, terms, editing permissions and button prices visible to this seat for each counterpart. It checks them again before dispatch. Both diplomatic tool entry points share these checks.

- A different proposal, changed amount, change in visible slots, incomplete reading or different context stops dispatch and prompts a fresh review. Offers with identical prices still require an identity check.
- Within one batch, if an edit for that counterpart fails, remains unresolved or actually dispatches an order, submission must wait for a new decision. A successful read-only inspection preserves the choice. Other counterparts remain independent.
- Reminders retain the last verifiable state for each counterpart. Partial readings cannot establish completion. Closing a voluntary draft leaves active mandatory tasks in place. Slots that cannot currently be edited appear as read-only.

### Marches and battles

- **Approaching a battle.** A selected army may become the main defender in a new battle while its original destination remains visible and both route and battle-lock indicators are missing from the UI. The result stays unconfirmed and warns against resubmission. The same check applies during deployment and later phases. The host may identify the defender only if participation, membership and the ticket agree. Conclusive evidence of an attack takes priority. The existing limit on repeat reads still applies.
- **Retreat.** For a retained battle report from a different turn in the same load to confirm a retreat, its observation frame must fall strictly after the order's input frame and no later than its result frame. Older reports, including those from the input frame, remain available as history. An independent, valid notification for the player can still verify the retreat.

### Observations between decision and execution

Eligible local call records can include `DecisionView`. Its six fields are the schema version, turn, seat, game frame, seat observation sequence and UTC capture time. The record stays with the operator and never enters the model request.

The audit adds `decision-views.json` to compare verified calls against opening or action views for the same game, load and seat. It distinguishes a different reading in the same frame, conflicting identities and unmarked legacy records. A matching timestamp supports identification of the view only. Delivery, execution and a change in game state each require separate evidence.

### R286 verification

- The development copy passed 6,384 unit tests, 20,589 audit controls and strict checks of 4,459 field locations. No fallback values required removal.
- Dispatch tests used an in-memory transport. A price change while waiting, substitution of an equally priced proposal and a submission through another entry point after a failed edit all produced zero game requests. A valid inspection followed by submission produced one serialized request. The test ended when the simulated receiver got the request.
- Replaying 144 archived actions from turns 70–71 yielded the same execution verdicts and normalized feedback as R285. Earlier samples of 6 approaches, 8 retreats and 6 surrender actions also matched across both versions. The original delivery verdicts stand.
- All 179 historical calls across three samples from turns 66–71 remained unmarked. The 8 core audit tables in each sample matched R285. Synthetic timing checks in an isolated recorder matched all 6 opening player views to their readings. A different seat, an observation number of zero or conflicting times failed the checks.
- R286 had no new live match. Live verification still requires a proposal replacement, a switch to defense during an approach and a retreat spanning turns. Offline comparisons awarded no additional credit for historical targets, delivery or battle outcomes.

## R287 changes

R287 updated 18 C# files relative to R286, including 7 new files. The protocol stayed at 0.6.20. This revision adds detail to successful receipts without introducing new game orders.

### Automatic exploration and manual marches

- After a manual order, if automatic exploration switches off, the same army moves and its requested destination remains active en route, the receipt can show both positions and both movement point readings. Each frame uses its own speed limit. When an army crosses between land and sea, the difference in available movement points cannot establish the cost of that step.
- If the military panel reports a position that the map marker cannot confirm, the receipt asks the player to check both readings. It avoids reporting arrival while the route is still active. If the army has received a new route but remains on its original tile, the receipt separates the setting change from the lack of movement.
- When automatic exploration switches on, the receipt can flag an existing destination if both readings show the same army on its original tile with the same active route and permission to continue. Being a reinforcement candidate alone does not count as participation. Conflicting battle identities, an incomplete roster, lost visibility or a changed target suppress this hint.
- Existing economic updates, sea conditions and other notices remain intact. Compound messages that fail the standard movement format checks omit the extra two-frame comparison. The audit checks the added text, order and receipt identities, observation times and subsequent delivery. Older records without the added text keep their original verdict.

### R287 verification

- The development copy passed 6,405 unit tests, 20,812 audit controls and strict checks of 4,462 field locations. No fallback values required removal.
- Replays covered 115 moves and 11 automatic exploration settings across 17 archived samples from turns 36–71. All 126 execution verdicts matched R286. The expected detail appeared in 6 receipts. The other 120 were unchanged. This comparison covered validation and formatting in both versions.
- In isolated memory, the 6 revised receipts were paired with their original observations and orders. All 6 passed. The audit rejected all 24 negative cases with altered timestamps, changed values, duplicate text or altered endings. No live model received these synthetic receipts.
- The audit rechecked 11 tables for each of turns 48–50, 64–65 and 70–71 without changing past results. Across separate game loads, only the recorded observations can be compared. One continuation may cover multiple armies. A later arrival leaves the initial order's in-transit status intact.

### R287 live verification

After archival, R287 resumed an existing save for turns 72 and 73. The three active seats made 37 model calls. All succeeded on the first attempt, and the returned model identity was verified for each call. Of 107 tool calls, 97 had a subsequent request from the same seat in the same phase. All 97 bodies matched exactly. The remaining 10 had no subsequent delivery sample.

- All 22 orders sent to the game had confirmed execution, verifiable targets and specific feedback. Of those, 20 met the observation timing requirements and 10 also met the complete-frame requirement with no exclusions. City contributions and shared project totals describe different levels of progress. The audit retains all 17 raw discrepancies.
- One wonder claim failed before dispatch and the model received the reason. Neither of the two combat approach previews established a route. No attack was issued. The two range panels listed 26 and 92 candidate tiles. The audit checked the coordinate summaries and visibility for the requesting seat. These results describe movement candidates only.
- The window contained no new military, combat or diplomatic orders. It cannot validate combat resolution or treaty execution. Turn 74 served as the next resume point. This engineering check covers neither a complete match nor a formal research sample.

## R288 changes

R288 updated 52 C# files relative to R287, including 17 new files. The protocol stayed at 0.6.20. Order names, parameters and shared data contracts remained unchanged.

### Armies and marches

- Before cancellation or continuation, the host checks army identity, position, membership, destination and which armies can continue. After cancelling one army's route, the host can reuse the original selection only for the explicitly selected remaining armies and only with a verified receipt from the immediately preceding action. It never silently changes the army list.
- The bridge records the selected armies' routes and members when it first reads an order and checks them again just before native dispatch. The dispatch check never blocks on the snapshot lock. If the lock is busy, the bridge rechecks within the original time window and still permits only one dispatch. Changes before the order reaches the bridge and changes reversed between the two readings can escape detection.
- Panels distinguish the turn limits for movement range, pathfinding and combat approach previews. Explicit destination options appear only when the original request matches the objects visible at the time. A successful A* search still leaves player access restrictions in force.

### Combat and diplomacy

- Reports distinguish acceptance of a reinforcement order from actual participation. An unresolved siege does not establish occupation. When previewing two armies, each preview keeps its own requesting army and requested limit, preventing parameters from adjacent calls from leaking into the hint.
- The host rechecks 12 diplomatic replies against the counterpart, terms, price and mandatory response status. After withdrawing a demand, the remaining terms must still match those reviewed. A changed treaty category, an equally priced replacement target or a pending result for the same reply prevents reuse of the earlier authorization.
- The audit compares sender and recipient records for battle reports, diplomatic notices and previews. A later battlefield gains a separate defender comparison only if the main army visible to the seat, the matching battle report and the seat's native record agree. When a separate end-turn request follows a note, the audit may add a decision timestamp only for an immediately adjacent, same-seat echo that is unique across the entire window and matches the body exactly. This timestamp grants no execution authority.

### R288 verification

- The private build passed 6,508 unit tests, 21,192 audit checks and strict checks of 4,475 field locations. All 6 fog-of-war comparisons were byte-identical. The checks rejected every deliberately introduced leak. Verification also covered 36 frames from 8 historical records.
- Both audit versions examined the same 6 archives covering 660 orders. Execution and target verdicts stayed unchanged. The count with both target evidence and specific feedback rose from 593 to 594 after verification of a notice line in an earlier combat receipt. One additional read-only preview with a turn count matched, without confirming engagement.
- Separate follow-up evidence records the first visible main armies after 6 approach attacks, two diplomatic notices and one report for the player's own side. These entries leave historical totals unchanged. Gaps in the original records and unresolved strict checks remain. R288 completed offline acceptance only. No live sample was available for this revision.

## R289 changes

R289 keeps protocol 0.6.20. A military inspection can resolve an unambiguous `army:<id>` selector for a currently owned formation. The receipt binds both the issued selector and the roster entry. A movement rejection distinguishes missing path information from a confirmed failure. The Bridge verifies the selected defender and destination, rejects contradictory aliases and checks that stationary orders carry no movement options.

A mandatory battle decision takes precedence over passive waiting. The runner rechecks each seat after it enters the concurrency window. Expiry before the first request spends no response or wake opportunity. Negotiation choices are reviewed against the current buttons before dispatch. Construction and culture menus distinguish current availability, prices and requirements.

The desktop tools and development guides use English. The public mirror also updates the synthetic checks for the English broadcast and price labels. Those two test-only corrections follow the private package. Stored multilingual inputs remain valid. The local Chinese spectator and its generated maps were kept separate from this release.

### R289 verification

- The private candidate passed 6,547 unit checks, 21,201 transfer controls, 47 scenario checks, 46 observer checks and 65 native checks. The native executable was reused after verifying all 59 source files against the previous release. The managed components were rebuilt.
- Strict fallback review covered 4,482 sites with no unresolved or stale exceptions. Six fog-of-war comparisons covered 24 seat trials and rejected the deliberately altered controls. The historical check passed 36 frames from eight older runs. Historical replay gives no same-version live credit.
- All five release checks passed before installation and again with the installed components. A named checkpoint was loaded into a new process at the same turn. Four empire summaries, 16 territory records, eight armies and seven settlements agreed across the handoff. The new load started with separate model memory.
- The first two complete turns after the upgrade recorded 105 provider responses and 52 applied game actions, with no rejected or pending game actions in that interval. The two opening comparisons covered 144 selected values and 1,332 player-visible or previously explored tile records. These are cross-checks of player views against the observer and overview. No independent native sample was attached to those turns.
- Recovery guidance for display labels, gift drafts and changing reserve permissions still requires separate checks. This sample does not establish end-game coverage or a project-wide completion percentage. The formal research gate remains closed.

The public release checker runs in Node.js and verifies the index and reachable history. The public checkout omits local build inputs, active providers, saved games, telemetry and test records. A new checkout needs its own build and runtime checks.

## R290 changes

A reserve queue can change while a model is choosing a unit. R290 checks the current queue and the player's permission to move or deploy the selected unit. The post-order observation has to refer to the same queue and unit. Changing a proposed diplomatic gift also requires a fresh selection before dispatch. An expired draft cannot authorize a new one.

Failed definition lookups can now point to the exact ideology key or a natural site already known to that player. The hint does not submit a command. The route audit binds the sender, selected army, membership and map observation to the original decision. Evidence of a refused move gives no credit for travel or arrival.

The [local spectator](../tools/Observer/atlas/Atlas.md) builds a shaded map from a supplied recording. It can follow consecutive reloads, display recorded terrain and compare the current roster with the game. The spectator is omniscient. Keep it separate from every model and player. This release ships the rendering source and synthetic checks. It excludes recordings, generated artwork and local launch settings.

### R290 verification

- The private build passed 6,598 unit checks, including 51 focused cases. The transfer audit passed 21,283 controls. The scenario and observer checks each passed 47 cases. All 65 native checks passed using the prior executable after verifying its 59 source files.
- The strict fallback check covered 4,495 sites. The historical check covered 36 frames from eight prior runs. Six fog-of-war comparisons covered 24 seat trials. The spectator passed six synthetic checks and a two-segment local integration check on a 13,158-tile recording. The integration check included denial of cross-origin reads.
- All five offline release checks passed. The source archive matched all 3,731 file digests. Two English test corrections were already present in the previous public tag. The public source checker admits only the eight listed spectator files.
- One deliberately incomplete replay still fails the closed-run gate. Its missing terminal evidence and missing independent observations cannot be supplied by later runs. These results do not establish complete order coverage or a finished match. The formal research gate remains closed.

## R291 changes

The military panel can narrow a battle read to a unit's moves, attacks or a selected cell. A visible opponent alone cannot authorize an order. Movement feedback distinguishes an incomplete route query from an actual path verdict. A city index request skips the unused full catalog, and explicit catalog pages count repeatable projects individually.

The controller keeps the original roster separate from the current set of living players. The managed and native audit tools check elimination evidence. The transfer audit now compares the displayed production and research rates with the active city mode. It can also show when an AI projection, a settlement roster or a local investment differs from the amount shown to the player. The signed queue notice and the independent project reading remain separate observations.

The [spectator](../tools/Observer/atlas/Atlas.md) distinguishes an outpost under construction from a completed camp, shows zero and unknown battle rounds separately, and keeps the phase and map frame visible on narrow screens.

### R291 verification

- The private build passed 6,641 managed unit tests and 153 native self-tests. The transfer audit passed 21,503 synthetic controls. The observer and scenario tools each passed 47 self-tests.
- The 411-entry matrix matched its reference. All six fog-of-war pairs passed across 24 seat trials. The test rejected every variant with a deliberately introduced leak. Historical checks covered 36 frames from eight earlier runs. The strict fallback check examined 4,496 sites and found no unapproved entries.
- All five offline release checks passed. The installed bridge and contracts also matched the release. The sealed source package matched 3,747 file digests. These counts describe the original build environment. The public tree excludes private dependencies and recordings.
- The public spectator passed 18 synthetic checks. A separate local check used a recording with three segments and a live map feed. Four viewport widths from 360 to 1,440 pixels passed the layout check. These checks cover the observer only.
- The source diagnostics retain raw disagreements and pending receipts. An explanation earns no additional order or delivery credit. Full match completion and every possible tactical or diplomatic order remain outside this verification scope. The formal research gate remains closed.
- Two end-of-game cases still need independent checks. A missing roster row can obscure a surviving seat. The native strict audit can also disagree with a managed result when the first end signal and the published standings arrive on different frames. Check the declared roster and both observations before drawing a conclusion.

## R292 changes

A missing seat can make a match appear to have ended. The runner checks the declared number of major empires, explicit life states and the identities of the selected controllers. A surviving controlled player can keep playing. If every selected controller has been eliminated, the runner can stop without manufacturing a winner or recording an extra turn.

A unit on the player's deployment roster may have no visible marker yet. The battle report identifies the available placement view and keeps deployment requests separate from combat targets. This guidance does not issue an order.

The game may announce its end before publishing the standings. The native and managed audits check the order of these observations and compare the final players, life states, ranks and fame. The transfer audit also checks the opening map in its current section and can explain a historical panel when another seat's observation falls between two records. The original delivery discrepancy remains visible.

### R292 verification

- The private build passed 6,655 managed tests and 212 native self-tests. Of the 14 new roster and deployment cases, eight failed against the preceding behavior. The transfer audit passed 21,616 synthetic controls. The observer and scenario tools each passed 47 self-tests.
- All six fog-of-war pairs passed across 24 seat trials, including detection of the deliberately exposed data. The 411-entry matrix matched and the strict scan found no unapproved fallbacks across 4,496 sites. Historical checks covered 36 frames from eight earlier recordings.
- Five offline release checks and five checks against the installed bridge and contracts passed. The source archive matched 3,756 digests. The spectator passed 18 synthetic checks.
- These results cover the original build and the named offline checks. They do not certify an entire live match, every order in the game or a fresh build of the public checkout. The formal research gate stays closed.

## R293 changes

The runner samples the living roster after automatic movement. It can repeat the opening reads when the engine reports a busy snapshot and the expected control policy still holds. Every decision requires a complete matching observation. The handoff and continuation checks remain in force.

Before each end-turn submission, the host rechecks the relevant seat. The bridge also checks the manual player's life state before native dispatch. If a later seat is eliminated during release, a separate diagnostic can relate its unconsumed decision to the preceding ticket. The diagnostic cannot independently prove the elimination or grant credit for an order.

When a battle has paused until the next world turn, players can check other pending tasks. Terrain descriptions distinguish the world map from combat detection. Action availability still depends on the player's own view and the native cursor.

### R293 verification

- The private build passed 6,686 managed checks, including 31 new checks of player state, dispatch, tactical pauses and sight. All 212 native checks passed using the same 61 native inputs as R292. The transfer audit passed 21,733 synthetic controls.
- The observer and scenario tools each passed 47 self-tests. The spectator passed 18 synthetic checks. The 411-entry matrix matched, the strict scan examined 4,502 sites with no unapproved fallbacks, and all six fog-of-war pairs passed across 24 seat trials. Historical replay checked 36 frames from eight earlier runs.
- Five offline release checks passed. The original archive matched 3,767 file digests. This release record covers offline validation. Live elimination timing, an entire match, every possible order and a fresh build of the public checkout require separate evidence. The formal research gate stays closed.

## R294 changes

The arena records each spectator map at its own frame and UTC timestamp. A later image can explain what changed during a turn. It cannot establish what an earlier player prompt contained. The dashboard checks seat and observation identities before comparing yields and continues to audit fog of war separately.

The spectator preserves the last complete map, checks positions before placing markers and keeps the selected hex in view while zooming or resizing. Separate terrain effects stay stable when the input tile order changes. The viewer labels an ending without a verified scoreboard.

A movement attack can enter acknowledgement before its reply is read. The new check requires the selected unit, approach, action counters, native damage and a consistent visible target. A tactical position alone grants no new map visibility. Gift replies require a live contact. Surrender draft cancellation keeps the remaining draft distinct. Settlement refusals keep the selected site in the short reminder when the original evidence identifies it.

### R294 verification

- The private build passed 6,965 managed checks and 212 native checks. The spectator passed 37 synthetic checks. The observer and scenario tools each passed 47 self-tests.
- All 21,773 transfer controls passed. The strict fallback audit examined 4,503 sites. The 411-entry matrix matched. Six fog-of-war pairs passed across 24 seat trials. Historical tests replayed 36 frames from eight runs.
- Five offline release checks passed. The sealed source archive matched 3,782 file digests. A read-only replay of a prior movement attack retained the pending result with missing or contradictory evidence and confirmed the action with the complete record. This replay did not change its original ledger.
- The queue review reports separate counts for shared investment and technology projections. It leaves raw conflicts, exit status and scoring intact. The formal research gate remains closed. A full live match, complete order coverage and a fresh public build require independent evidence.

## R295 changes

Ordinary turns capture spectator data before the final shared player publication. The recording identifies each sample by time and verifies its bytes before using the map. Player prompts and actions remain limited to the acting seat.

An army may reach a tile before its outpost appears. The receipt keeps the observed position separate from successful settlement. Movement errors preserve the earlier sight, target and search horizon in the next turn's existing reminder. Trade pages identify the partner as the unit for import upkeep. Battle guidance distinguishes tactical decisions, contact pages and report acknowledgements.

The audit records discrepancies between the settlement list and the surveillance list. It also checks a receipt where a population summary precedes several faith measurements. These diagnostics grant no extra score.

### R295 verification

- The private build passed 7,126 managed checks, 212 native checks and 21,917 transfer checks. The public spectator passed 44 tests.
- All 411 matrix entries matched. Strict fallback review covered 4,510 sites. Six fog comparisons and eight archive replays passed.
- Five offline release checks passed. The sealed source archive matched 3,798 file digests.

These counts describe different checks and overlap. The private archive hash identifies the source before public filtering. It does not identify the Git tree. `FormalResearchGate=false`.

## R296 changes

Settlement replies distinguish movement with no active route, a destination that was already set, a changed destination and a battle on arrival. A position change can explain spent movement points. Only a confirmed settlement establishes a new site. A prior fogged goal can appear once in the next ordinary session if a later move went elsewhere and the army identity still matches.

Split orders can report observed terrain at the attempted edge without inferring why the engine refused a split. Deployment guidance explains how to inspect a unit when the tactical cell is unavailable. A final batch can report the observed change in automatic exploration. The city placement list shares a short legend and suppresses displacement estimates when district offers disagree.

The spectator withholds counts for an unavailable diplomacy section or an interrupted battle list. Research diagnostics retain differences across successive observations and identify earlier panels. The original comparisons and scores remain unchanged.

### R296 verification

- The private build passed 7,274 managed checks, 212 native checks and 22,131 transfer checks. The public spectator passed 46 tests.
- All 411 matrix entries matched. Strict fallback review covered 4,520 sites. Six fog comparisons and eight archive replays passed.
- Five offline release checks passed. The sealed archive matched 3,815 file digests.

Offline checks with prior captures confirmed two distinct movement reports, a later independent move and a battle blocking a purchase. The historical audit retained discrepancies in queue, faith and feedback comparisons. These results do not establish a live victory, a reliability percentage or complete coverage of command types.

A short reminder can still show an unrelated alert ahead of the order or truncate the final instruction. Inspect the complete signed reply when reviewing a pending order or a split refusal.

The counts overlap. The archive digest describes the private source before filtering. Git identifies the published files separately. `FormalResearchGate=false`.

## R297 changes

The reserve tool names the battle unit identifier when deployment is offered. A queue position cannot select a unit. The translator keeps the existing ownership and deployment checks. A refusal before dispatch has no engine ticket.

For a single verified split refusal or an outpost order with unconfirmed settlement, the short reminder can preserve the order and the observed movement within the line limit. The full receipt retains its original text and result. A rejected city placement can identify overlap with a visible battle at the selected tile. The reason for the rejection remains unknown.

The player manuals clarify map sharing. The offline faith report groups closely spaced discrepancies and preserves the original observations, comparison results and score.

### R297 verification

- The private build passed 7,303 managed checks, 212 native checks and 22,196 transfer checks. The public spectator passed 46 tests.
- All 411 matrix entries matched. Strict fallback review covered 4,526 sites. Six fog comparisons and eight archive replays passed.
- Five offline release checks passed. The sealed archive matched 3,822 file digests.

A separate replay passed 26 checks including a split refusal, two movement observations and a rejected city placement. Two historical faith differences occurred in one observation window. They remain discrepancies. The historical comparison also retains unresolved queue and feedback differences. Existing final tool replies without a later model request cannot establish delivery.

The counts overlap. The archive digest describes the private source before filtering. Git identifies the published files separately. These checks do not establish a live win or a project completion percentage. `FormalResearchGate=false`.

## R298 changes

An army can reach its destination before a camp appears. The guide distinguishes a route, a direct placement and a later camp observation. The host records an arrival reminder as offered only when that exact menu fits both request budgets. A discarded reminder can be offered again.

The battle panel separates participant eligibility from the state of an individual reserve. The route preview describes a failed adjacent step only when the chosen route options support that conclusion. The bridge keeps its existing order permissions. The offline audit also checks whose side started a retreat.

The transfer audit can follow two agreement signatures through a wake-up, verify an exploration setting carried into the next request, and compare a repeat trade purchase when a camp has an explicitly empty queue. For an eligible mixed tool batch it can check the selected city payment and queue separately from the asset received.

### R298 verification

- The private build passed 7,333 managed checks, 212 native checks and 22,601 transfer checks. A focused subset passed 654 checks. The public spectator passed 46 tests.
- All 411 matrix entries matched. Strict fallback review covered 4,526 sites. Six fog comparisons, eight archive replays and five release checks passed.
- The sealed source archive matched 3,825 file digests. A separate historical replay passed 12 checks without a provider call.

On historical data, an exact exploration reminder following a notebook storage notice and a repeat trade receipt with an empty camp passed their comparisons. The corresponding end-of-turn action still has no immediate tool response. A second exploration reminder lacked the required independent simulation sample and remains unresolved.

The historical audits still report discrepancies. One closed window retains 114 queue comparisons and five city faith comparisons with differences. A later window contains five science queue length differences. In all five cases the internal AI projection was shorter than the science department queue. The player view agreed with the department. Both final enqueue replies in that sample carried the complete department queue to the next model request. These are observations across reads, including repeats. They cannot serve as a count of distinct order failures.

Test sets overlap. The archive digest covers private source before filtering. Git identifies the public files. No check establishes a live victory or a project completion percentage. `FormalResearchGate=false`.

## R299 changes

The city tool describes the difference between a placement preview, a quoted price and permission to construct. A battle restriction adds a warning to the affected preview. Large, verified lists of plain sites can share a value legend. The detailed view and all parameter names remain available.

The next turn can include a short reminder of an army's earlier route, an earlier military counteroffer or two balance readings around a signature. A proposed price and a treasury change are separate observations. Research guidance identifies a prerequisite already queued in the same batch.

## R299 verification

- The primary test suite passed 7,362 checks. The native client passed 212. The unchanged spectator suite passed 46.
- The transfer auditor passed 22,747 in-memory controls. The strict fallback review found no unresolved violations across 4,528 sites.
- All 731 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- Thirteen offline checks used two historical routes to verify signed bodies, pending results, the shorter reminders and refusal to reuse modified replies. No provider request was sent.

The five-turn comparison kept all 108 earlier reports unchanged except the summary timestamp. A new diagnostic confirmed one exploration setting in the next opening. Independent samples were missing, so the original feedback discrepancy remains. Five technology counts also differed between an internal projection and the department. The player queue matched the department.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R300 changes

Unconfirmed settlement arrivals identify an already attached territory center on the requested tile without granting order credit. Research queue edits fail closed when queue source metadata is incomplete, preventing a missing read from looking like an empty queue. Civic replies separate an enacted choice from an ideology axis that is already at a boundary.

Built district summaries, quotes, event choices and osmosis panels refine localized labels and preserve entity boundary checks. The local spectator updates viewport interaction and window checks. The transfer auditor reports a diagnostic shared-project queue summary while leaving raw conflicts and scoring unchanged.

## R300 verification

- The primary test suite passed 7,405 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22,776 in-memory controls. The strict fallback review found no unresolved violations across 4,530 sites.
- All 806 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,837 file digests. Agreement pairs and closed-window queue diagnostics remained read-only with zero score credit.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R301 changes

City food growth breakdowns clarify that GameEffect_Settlement bundles settlement FoodProduced modifiers and link directly to the native GrowthNet:FoodProduced sub-breakdown when admitted by the player property catalog. Cultural osmosis CivicsShakedown previews display the viewer's currently enacted choice and modifiers alongside the incoming forced choice.

Failed status definition lookups for Cultural Osmosis event rule identifiers redirect to the viewer's osmosis event preview without leaking foreign events. Civic panels and civic definition inspections cross-link timed city admin actions directly from the viewer's own city UnlockSource metadata.

## R301 verification

- The primary test suite passed 7411 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22,776 in-memory controls. The strict fallback review found no unresolved violations across 4530 sites.
- All 812 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,842 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R302 changes

Battle roster panels clarify attacker-first round ordering and automatic ContenderRoundAcknowledge handovers without altering ContenderRound wait phrasing. Tactical targets and single-cell previews explain that pair damage and combat strength breakdowns require live battle sight on all adjacent arena hexes around the attack origin and target.

Rules speed_endgame and the end-game status panel reconcile live GameOption_PollutionEnabled and GameOption_VassalizationEnabled overrides alongside verbatim EndGameDefinition preset switches. Direct buyout ledgers retain per-row placement markers while directing positionable buyouts to compact freeOnly map_city previews. FramedOrder and TransferAudit add bound verification for catalog buyouts with pre-read cash notices, clocked final trade_buy receipts, shared-project skips in luxury trade annexes, multi-tool historical panel chaining and verified multi-order Repeatable_Food buyout batches.

## R302 verification

- The primary test suite passed 7416 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22791 in-memory controls. The strict fallback review found no unresolved violations across 4532 sites.
- All 817 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,848 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R303 changes

Compact End-Game Rules prompt lines surface `SessionOverrides=[Pollution=OFF]` when pollution end-game triggers are disabled while preserving the 320-character budget. Wonders panels and `rules:speed_endgame` report live non-hidden SpaceRace condition presence without leaking hidden rules. NationalProjects and `map_city` surface active own `InConstruction` National Project locks, `LockOnCompletion=True` tags, `unlock_fail` diagnostic pointers and separate `PlacementCount=0` catalog cities from buildable summaries. `found_outpost` schema text clarifies `NoOutpostCenter/NoPOIAllowed` deposits, Settler `army_upkeep(op="move_settler_found")` routing and `RouteCommittedInTransit`.

TransferAudit extends 5+ city `Repeatable_Food` receipts via full `DetailedTradeForecast`, verifies framed `OrderText.Leading` pre-read cash alerts on queued buyouts, supports multi-city/shared-project/Era6/star-earned `attach_outpost` update receipts, enables first-license (`0->1`) strategic `FullStrategicReport` checks and adds disjoint `BeingSettled` luxury and multi-outpost/empty-city strategic batch audit paths without weakening existing negative controls.

## R303 verification

- The primary test suite passed 7420 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22824 in-memory controls. The strict fallback review found no unresolved violations across 4534 sites.
- All 821 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,851 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R304 changes

Added `NationalProjectDiagnostics` to surface `ExclusionRadius` target semantics (placed National Project districts and queued map constructions) and full-ring `LiveVisible` fail-closed sight diagnostics (plus city territory sight counts and family `LastCompletion` coordinates) in `map_city` 0-site project gaps and `city_queue(op="start_shared")` invalid-site errors. `NationalProjects` now always surfaces `LockOnCompletion=True` on eligible project definitions and clarifies 0-site catalog summaries, while `CompetitiveDeedPanel` attaches player-scoped feasibility checks for locked `PerNationalProject` deeds and zero-world-supply resource deeds without leaking unexplored fog.

TransferAudit adds `ClockedBuyoutResult` (handling palette updates, expiry, passive tactical-wait lines, and 70% budget notices), disjoint `LateEmpireForecast` / `LateStrategicReport` (supporting 4-24 cities, empty/shared queues, 8+ estimate truncation, and stable mixed settlements), ScienceStock pre-update leads on `attach_outpost`, NationalProject carry-over `InvestedExact` (keeping strict `0` for Wonders), `DirectFoodMultiOrderBatch` monotonic frame ticks and palette/wait tails, owned Garrison (`Extension_Base_Military`) unit recruitment spawns, authenticated live battle-alert prefixes on extractor receipts, open-border zero-source `DeniedMapReplay` alignment, and disjoint `UnconfirmedSiteStop` conservation proofs for pre-dispatch `InvalidWonderPlacementSite`/`PlacementUnverified` view pairs.

## R304 verification

- The primary test suite passed 7424 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22858 in-memory controls. The strict fallback review found no unresolved violations across 4534 sites.
- All 825 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,855 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R305 changes

Enhanced Era 6 nuclear warfare and Missile Silo player guidance: `LiveStrikePanel` appends a player-scoped nuclear launch-eligibility note on valid `bombard:nuclear_strike` previews disclosing target hex visible district status and pointing to `nuclear:<source>:<x>,<y>` for `CanStrikeTarget` verification; `CityQueueHandler` adds `MissileSiloRecheck` on `NoMissileSpawnPointAvailable` when a silo is queued in the same batch/city or other own cities hold built active `Extension_Base_MissileSilo` districts (leaving single-city baseline outputs byte-identical); and `ActionFailureDiagnostics` surfaces fail-closed `LiveVisible`-only target hex district observations and nuclear readiness guidance on `nuclear_strike` failures without leaking fogged districts.

Extended `TransferAudit` to achieve zero conflicts on closed Era 6 warfare runs: `HistoricalPanel.CompanionPanel` now recognizes trailing read-only panels at the post-mutation frame after an intermediate mutating peer (including single-step post-mutation observation refreshes and concurrent post-`DecisionView` frame advancement by other seats); `EngineReference.CompareEntities` unions disjoint own air squadrons (`Military.OwnSquadrons`) into the owned army roster check; `ExtractorReadback.CompareFacilities` filters `CityBesieged` districts already verified by `SuspendedObservation` while preserving raw `AlignFacility` strictness; and `RouteTiming.CompareRouteClock` aligns 0-MP saved multi-turn routes against matching projected `RouteTurn`.

## R305 verification

- The primary test suite passed 7428 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22879 in-memory controls. The strict fallback review found no unresolved violations across 4534 sites.
- All 829 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,857 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R306 changes

Improved player-facing settlement buyout and broken-road trade diagnostics: `DecisionBuyout` now returns explicit `CannotBuyoutOutpost` for queued buyout attempts on `BeingSettled` settlements (preserving `BuyoutRowChanged` on mid-turn `Camp -> City` status drift), `DevelopDepositTranslator.DirectPurchase` retains `PurchaseSelection` while disclosing `BeingSettled` status, `TradeNetworkPanel` adds a partner `Road caution` line and legend clarification for `Road=Destroyed`/`Suspended` frozen-delivery and `TradeLinkSuspended` cancellation locks while preserving `BuyerPage` layout, and `TradeEvidence` appends a frozen-road notice on broken-road purchases without altering active-road receipts.

Extended `TransferAudit` to achieve zero conflicts across the closed T100-T108 Era 6 warfare run (`136,362+` checks): `PreviewCredibility` and `ArmyAdviceReceipt` authenticate `[Player view ...]` headers, separated `PanelAlert` proofs, and live multi-tool round clocks; `HistoricalPanel` verifies bare non-battle clocks, structured `DiplomaticProposal` decision lists, `WakeUp` concurrent frame advancement, superseded read-only `battle_preview` items, and trailing rejected order peers; `BattleNotice` authenticates 3-line simultaneous-turn `Confirmation` active-battle alerts across `Attachment`, `StationaryRaid`, and `MoveDenials`; `DeniedMapProof` and `DeniedMapReplay` cover mixed-MP/zero-MP actors, reinforcement perimeter edges, `[Actor]`+`[Origin context]` notes, tactical-expiry clocks, and authenticated simultaneous-turn army-lost alerts; `DirectFoodMultiOrderBatch` accepts cleanly rejected 0-row preflight peers; `CashRecruitment` tracks unchanged non-zero `InvestedPopulation` and disjoint `OwnSquadrons`; and `StoppedMovement` reconstructs player-scoped `LiveVisible` destination observations.

## R306 verification

- The primary test suite passed 7432 checks. The native client passed 212. The public spectator suite passed 55.
- The transfer auditor passed 22900 in-memory controls. The strict fallback review found no unresolved violations across 4534 sites.
- All 833 focused checks, six paired fog comparisons, eight archived runs and five release checks passed. Test sets overlap.
- The sealed source archive matched 3,859 file digests with Bridge and Contracts binaries unchanged.

The digest covers the sealed private sources. Git identifies the filtered public tree. These checks do not measure live victory or overall completion. `FormalResearchGate=false`.

## R307 changes

Prepared matches check the recording volume before acquiring a fresh or resumed run and after each completed turn. The reserve is the smaller of 25 GiB and a tenth of the volume. A low reading holds the next turn for the operator. An unreadable volume produces a warning. A manual pause retains its own reason, and a published game result takes precedence. This check cannot guarantee that an unusually large individual turn will fit. The observer shows remaining capacity and identifies a storage pause.

Resume now restores the recorded evidence before claiming a one-use boundary. It checks the original load, controller roster, manual battle controls and live clock again after the indexed pages have been read. A new optional manifest digest covers the sequence, index and auxiliary journals. The final metadata pass detects missing, resized or visibly changed pages without decoding them again. Preserve the original directory and keep it free of concurrent writers. A clean boundary is a local operator record. Cross-version reloads still require a separate save and a new handoff.

Move feedback distinguishes an accepted order with no confirmed movement from an arrival. Recent denied destinations carry forward only when the formation, view and delivery agree. Tactics report two more pre-dispatch cursor blocks. An invalid flight can offer a narrow base recheck without claiming a cause. Diplomacy distinguishes editing a draft from submitting it, and city purchases now mention the shared treasury. Trade reminders keep the observed road status and distinguish a frozen delivery from a new purchase.

TransferAudit binds repeated call filenames to the correct sequence and receipt. The offline reader verifies exact page bytes, including decompressed openings, and retains detached army projections for later movement checks. Duplicate JSON keys remain invalid.

## R307 verification

- The private source package passed 7,550 unit checks, 212 native checks, 1,090 focused checks and 22,998 transfer controls. Focused checks overlap the unit suite. The public and private observers passed 61 and 6 checks respectively. The strict fallback audit examined 4,542 sites with no unapproved findings.
- The historical regression suite covered 36 frames in eight runs. Six counterfactual visibility pairs covered 24 seat trials and rejected the leaky variants. Historical checks are offline evidence.
- A replay of 17 rejected movement orders retained a compact exact goal in 15 eligible cases. The other two retained their original text because visibility or delivery offsets were insufficient. Seven further comparisons covered tactical refusals, flights and unresolved movement followed by a later verified arrival. No earlier pending order gained success credit.
- Six archived segments produced 876,414 checks. Four check ledgers matched earlier runs of the reader byte for byte. The two largest ledgers matched R306 byte for byte. Raw mismatches remain open. The largest ledger retains 68 technology queue differences across seven observations and 16 differences between a city faith field and district sums. The other large ledger has no mismatches.
- The source-only verification uses synthetic controls, a reserved provider hostname, observer tests and a local offline fixture outside Git. Private game and relay data are excluded. These figures describe offline tests. A new game result requires a separately observed match.
- These checks do not measure an overall completion percentage. A verified launch is separate from its eventual result. The formal research gate remains closed.

## R308 changes

A failed roster read can no longer turn an uncertain ownership check into a confirmed loss of control. The bridge rechecks the selected army before dispatch. The battle panel keeps tactical suggestions tied to their own observation. Flight and nuclear order feedback preserve the distinction between an unavailable option and a completed operation.

The recorder checks for incomplete action pages before continuing a match or sealing its archive. Transfer diagnostics now distinguish a busy path query from an issued move. Separate reports compare research queue ordering and city faith observations across revisions. A later observation cannot replace the evidence at dispatch.

## R308 verification

The private build passed 7,659 unit checks, 212 native tests and 1,206 focused checks. The focused checks overlap the full suite. The transfer verifier passed 23,212 controls. The viewer suites passed 61 shared checks and six local checks. The fallback audit found no unapproved sites among 4,542 reviewed sites. Six pairs of fog-of-war fixtures covered 24 seat trials. The historical regression suite checked 36 frames from eight recordings.

Six previous recordings retained byte-identical check, timing and faith-clock reports. Existing conflicts remained in those reports. Two additional recordings produced 19 and 15 conflicting checks. These diagnostics carry no score credit and do not establish live match coverage or a success percentage. The local release manifest verified 3,887 source entries across five gates. Private recordings, executable files, game content and local configuration are excluded.

## R309 changes

New prepared recordings can opt into gzip storage with `CompactActionViews`. The default stays off. Resume uses the existing recording's encoding. Compressed pages retain both the original byte count and SHA-256, plus a separate count and digest for the stored bytes. A repeated observation may reuse a page only when its identity and content agree.

The recorder, transfer verifier, scenario archive and native audit reader check the page format and paths. Recovery refuses an empty compressed index when the order ledger proves a game order was applied. Interrupted or ambiguous page writes remain visible as failures. An incomplete native secret scan cannot report zero leaks.

## R309 verification

The full private suite passed 7,841 checks. Additional runs covered 404 native tests, 1,388 focused checks, 23,335 transfer controls, 47 scenario archive checks and 61 shared viewer checks. The focused suite overlaps the unit suite. Five archived samples retained byte-identical checks, timing and faith-clock reports. Previously recorded conflicts remain in the evidence.

A local round trip checked 288 index rows referencing 190 distinct player pages. The original 8,879,586,500 bytes encoded to 276,178,742 bytes. All decoded pages matched the originals byte for byte. Median encoding time was 134.8 ms per distinct page in this sample. These are file sizes before filesystem compression and timings from one machine. The measurements do not predict total disk savings or live response latency.

Six ScenarioBank checks use example profiles and case specifications that are excluded from this repository. A plain checkout can run 41 of the 47 checks without these inputs. The public executable passed all 47 in an isolated validation directory with the example files supplied locally. Relay-specific fixtures used the public placeholder endpoint.

Five release checks covered 3,901 source entries. The public tree excludes recorded pages, real game data, local configuration, private endpoints and compiled artifacts.

## R310 changes

The spectator roster reports explored terrain and current sight separately for each seat. Equal counts alone do not establish shared vision. The label requires matching publication times, plugin identity and explicit masks for both channels. An earlier opening sample carries its own turn and frame. A delayed map with a larger frame cannot overwrite newer counts if its capture clock goes backwards. Older boards without version metadata keep their counts.

The full player-page reader accepts validated UTF-8 response bytes directly. Other encodings and legacy text handling retain their original route. City placement checks reuse one index per player page. A duplicate territory disqualifies that territory as terrain evidence. These optimizations do not change who may see a tile or submit an order.

Reinforcement guidance distinguishes a route that was never disclosed from a pathfinding failure. It compares join readings at the same position. Diplomacy feedback distinguishes a missing action from proof that a demand was satisfied. The transfer verifier can bind a completed buyout when an unavailable research adjustment appears before the asset line. Separate diagnostics describe superseded tool replies and formations that include squadrons. Those diagnostics add no score or delivery credit.

## R310 verification

- The private candidate passed 7,872 unit tests and 404 native CLI checks. The focused suite passed 1,423 checks, some overlapping the full suite. Transfer verification passed 23,670 synthetic controls. The spectator suite passed 79 tests.
- Six visibility pairs across 24 seat trials preserved the expected output and rejected the deliberately leaky variants. The separate historical check covered 36 frames across eight recordings. These are offline controls.
- In five archived segments, the main checks, timing report and faith clock matched the previous reader byte for byte. In another segment, 44,463 check rows were unchanged. Four rows for one purchase acquired matching evidence and one additional check recorded the absence of side notices. The raw conflict count there changed from 15 to 13. The other five segments retain 28, 3, 57, 0 and 3 conflicts respectively. A paused recording is incomplete evidence for an entire match.
- In a local paired test, both readers produced identical serialized player data from a 53,253,152-byte response. The new reader allocated about 145 MB on the measured thread compared with 251 MB for the text path. The placement check used about 2.6 MB compared with 3.7 MB on the archived page. These samples do not measure model latency or match speed.
- The six scenario checks described in the R309 verification section still need excluded local fixtures. No live recordings, game files or private profiles are distributed. The research gate stays closed.

## R311 changes

A worker handling one ordinary city queue or direct buyout request can wait again for the ownership check if the first 1.2 seconds expire. This extra wait has a five-second budget measured from entry into the queue. The original initial wait and the later dispatch window retain their own behavior. The main thread never waits for this lock. A request admitted after contention checks the current player again under the final selection lock. Waiting cannot post or repeat an order.

A tactical preview identifies which unit can attack a contact and which can attack a wall. A visible target can be out of sight for a particular shooter. If the selection or the player page changes during the read, the preview is discarded. A new deployment opportunity requires evidence from the same seat, battle and round. A candidate cell still needs a cursor check.

Held turns track scan and call budgets separately. Recovery verifies the journal, request order and receipts before reusing decisions. A recovered strategic interruption followed by a tactical order requires a confirmed round closure with the original selection. Other tactical actions in this mixed case keep recovery blocked. The checkpoint does not restore every tactical retry signature. An independent historical check can reconstruct a replaced movement panel without awarding delivery or execution credit.

## R311 verification

- The private build passed 8,053 unit tests, 404 native CLI checks and 23,757 transfer controls. The focused run passed 1,647 checks that overlap the full suite. The spectator suite passed 79 tests. Ten release checks passed, including 4,557 field checks with no outstanding strict audit violations.
- In an isolated contention test, four readers could finish the ownership check after a 3.5-second hold. Cancellation, replacement and expired budgets refused the extra wait. A separate test ran 30 dispatch cases twice with local snapshots. Only the two valid, reordered rosters passed per run. Neither test sent a game order.
- Six visibility pairs across 24 seat trials retained the expected output and rejected the deliberately leaky variants. The historical regression covered 36 frames in eight recordings.
- The final audit binary produced byte-identical primary reports across six earlier recordings compared with the previous reader. Those recordings retain 28, 3, 57, 0, 13 and 3 conflicts. A seventh paused recording retained 12 discrepancies across tactical role comparisons, formation counts, district faith readings and complete feedback text. These are previous builds. None of the replays establishes live coverage for this release.
- Six scenario checks still depend on excluded local fixtures. No live recordings, game files or private profiles are distributed. The research gate stays closed.

## R312 changes

The observer separates explored tiles from current sight for each seat. Shared-map labels require compatible observations. An expired map loses its sharing label until a fresh reading arrives.

Combat feedback keeps blocked moves, unsubmitted attacks and incomplete artillery reports distinct. A missing damage report cannot establish a hit. Financial warnings use available player readings. The optional `PauseOnSoleSurvivor` flag defaults to off. It can stop a prepared trial at an unused turn boundary when independent roster readings and the turn barrier agree. A pause alone establishes no winner.

The transfer audit checks selected land, explicit zero compensation and the observation clock for surrender decisions. An unselected location can provide context without becoming a selected demand. The side that started a battle can differ from its current role after a sortie. The diagnostic record preserves both observations without awarding credit.

## R312 verification

The private candidate passed 8,120 controller tests, 404 native checks and 24,147 transfer checks. The 1,785 focused checks overlap the controller suite. The public observer passed 87 tests. Fog-of-war controls covered six pairs and 24 seat trials. A separate historical check covered 36 frames from eight runs.

Eight archived segments were compared with prior results. Four order windows across two segments now distinguish changes to a surrender draft from submission. Two windows also had aligned player feedback. The other two lacked a verified receiver clock. Independent target counts and existing conflict counts stayed unchanged.

These are engineering checks. They do not establish a live win, a research result or a global accuracy percentage.

## R313 changes

Player tools keep a blocked settlement move separate from founding a city. A direct buy checks the selected city and the repeatable item again before submission. A wake order can change an army's stance while a battle or a tactical target remains unconfirmed.

Gift feedback distinguishes the immediate game receipt from a later balance reading. The next opening only uses evidence linked to the same game, recipients and turns. A matching balance alone cannot prove the source of a change or what a player decided.

The observer checks tile counts for each seat before presenting a shared view. The trial runner also checks the stored roster when evaluating a pause with a single surviving player. The diagnostic files for gift openings, panel wording and tactical transitions carry no score or delivery credit.

## R313 verification

The private candidate passed 8,198 controller tests, 404 native checks and 24,467 transfer checks. The 1,900 focused checks overlap the controller suite. The public observer passed 91 tests. Visibility checks covered six pairs and 24 seat trials. A separate replay covered 36 frames from eight historical runs.

Eight archived segments produced the same 114 earlier reports per segment after excluding the generation time in each summary. Existing conflicts and unresolved observations remain visible. The three additional diagnostics are outside those counts.

Four offline cases used recorded settler and city observations. A separate gift replay supplied a missing earlier observation for a controlled reconstruction. It cannot establish historical delivery or a later decision. These results do not certify the outcome of a live match or a global accuracy rate.

## R314 changes

The turn controller checks every registered empire against the saved roster and the held game. It requests decisions only from surviving players. If a request may have reached the provider, a separate single-use operator permit can authorize a fresh decision after a new observation. The interrupted request remains in the history with its original status and may still incur charges.

A diplomatic order can change how much of the map an empire can see. The next decision can show the visible tile count at turn start and after the order, with another reading if the view changed again. Equal counts alone do not establish identical tiles or a sharing agreement. The observer distinguishes older map readings from the current overview.

Combat preview feedback identifies targets outside confirmed live sight and states which checks were skipped. Movement guidance separates route previews from the remaining movement points observed after an order. A rejected change to surrender terms can now report which option is still selected and whether submission is separately blocked.

## R314 verification

The private candidate passed 8,664 controller tests, 404 native checks and 24,662 transfer checks. The 2,533 focused checks overlap the controller suite. The observer passed 99 tests. Fog of war checks covered six pairs and 24 seat trials. Historical replay covered 36 frames from eight runs.

Each of eight archived segments reproduced 117 prior reports after normalizing the generation time in the summary. Existing conflicts remain in those reports. The new land publication diagnostic carries no score or delivery credit.

Offline checks replayed two diplomacy batches, three denied combat previews and a rejected edit to a surrender draft. They used recorded inputs and compared the original evidence with the revised feedback. These checks establish what the candidate would show on those inputs. They cannot establish delivery of that feedback during an earlier match, a winner or an overall accuracy rate.

## R315 changes

The bridge checks the dimensions, tile storage and both visibility masks before publishing a capture. If a backing array is replaced during capture, the reader has to try again. This structural check cannot detect every change to values within an array. A valid observation can still report zero visible tiles. The observer shows known tiles separately from current visibility. Identical counts alone do not establish that empires share a map.

The camp menu describes the army's general action. Direct placement checks the army's current tile. Neither check establishes whether the army can settle a different tile. When the game accepts an order at zero movement and the destination already existed, two matching player observations can explain what stayed the same. The player still needs a later observation to confirm a camp.

An audit of an older military panel can identify the exact notice added before the last two responses of an ordinary turn. The original mismatch is retained. The diagnostic contributes no score or delivery credit.

## R315 verification

The private candidate passed 8,675 controller tests, 404 native checks and 24,700 transfer checks. The 2,544 focused checks overlap the controller suite. The observer passed 104 tests. Fog of war checks covered six pairs and 24 seat trials. Historical replay covered 36 frames from eight runs.

Eight archived segments each reproduced 118 reports after normalizing the generation time in the summary. The reports still contain 125 historical conflicts across those segments. Evaluating the same recorded camp order against both versions reproduced the older feedback and the new explanation. Five altered inputs withheld the new explanation. Both versions kept the order pending.

The replay did not issue a live order or request a model response. It verifies the candidate on recorded inputs and does not establish an overall accuracy rate or a match result.

## R316 changes

A player can see both units in battle and still have a shot refused for lack of line of sight. For a verified rejection before an order was created, the player now learns that no order was sent. The message does not identify a hidden blocker or assign blame to the target.

Parallel reads still return in the requested order. A late observation from an earlier frame cannot move the decision view backwards. When observations arrive out of order, the group cannot attribute a new elimination to the latest result. In an ordered stream, a report of elimination requires a matching change in both player rosters and a unique notification. It cannot identify a particular weapon as the cause.

The bridge checks whether the world, map storage and visibility masks still belong to the same capture. Live summaries recheck the invalidation counter before returning a cached result. The guard cannot detect every change made in place. Historical reads retain their original timestamps.

A missing army no longer implies its destruction. Evidence of lock contention is limited to the specific read that failed. A later verified route can remove an earlier failed read from the player's reminder list only for the same choice. Original audit entries remain available.

## R316 verification

The private candidate passed 8,705 controller tests, 404 native checks, 24,700 transfer checks and 104 observer tests. The 2,502 focused tests overlap the controller suite. Fog checks covered six pairs and 24 seat trials. Historical replay covered 36 frames across eight runs.

Replaying one recorded refusal reproduced the old reply and the additional explanation. Six altered inputs withheld that explanation. These checks sent no live order and made no model request. They do not establish that a live model has received this new wording.

The transfer reader and its four companion artifacts matched the verified parent byte for byte. The 944 earlier reports were rechecked by digest. A fresh offline replay of a separate archived segment reproduced 118 reports after excluding the summary timestamp. All nine reported conflicts remain. These are offline checks and do not establish an overall accuracy rate, a game result or a new research baseline.

## R317 changes

The player can now tell which checks ran before a rejected air or battle action. Strike menus explain that a unit and a tile can appear separately. The engine can still reject their pairing. A launch preview with a known squadron lock or a conflicting roster withholds its command template. A route preview leaves the destination choice to the caller.

For a local strike refusal, the recorder can capture the exact player observation used for validation. This optional compressed page belongs to the recorded tool slot and stays outside the posted-order index. The reader checks the original command, response, timing, provider receipt, roster and target tile. It reports incomplete coverage separately and awards no action, delivery or research credit. Recordings with no declarations retain the previous report format.

The observer keeps retired armies off the current map. A retired empire's isolated era-star fallback no longer blocks verified sharing information for living players. Missing sections, mixed diagnostics, clock conflicts and inconsistent seat counts still invalidate the sharing evidence.

## R317 verification

The private build passed 8,975 unit checks, including 270 new checks. The 2,781 focused checks overlap that total. Separate suites covered 404 native checks, 108 observer tests and 24,917 transfer checks. Fog-of-war verification covered six pairs and 24 seat trials. A historical regression set covered 36 frames.

Four archived refusals were replayed through both controller versions with a local transport stub. All commands and rejection fields matched apart from the newly measured round-trip duration. Three cases gained context and the existing same-frame explanation stayed unchanged. No live order or model request was sent by these replays.

The transfer reader regenerated 1,180 reports from ten archived segments. The scoring records matched the prior files byte for byte. The comparison allowed report creation times and separately checked diagnostic annotations. Prior conflicts remain visible. These checks establish neither a match winner nor an overall accuracy percentage. The research gate remains closed.

## R318 changes

A battle order can fail before the engine receives it. When both player observations support the diagnosis, a refusal now tells the player whether to recheck the selected unit's targets or its remaining movement. A missing page or a changed selection leaves the cause open. Strike previews require a currently visible world tile. A sighting in battle or a detection through fog is insufficient. Local preview refusals stay attached to their original tool call, including parallel queries.

Battle reports now keep the resolution separate from the result. A no-contest resolution alone establishes no winner. The controller withholds a result when participant, location or outcome evidence conflicts. A failed approach preview cannot claim a different attacker.

The worker menu uses whole population counts and known job limits. Unknown assignments remain unknown. Reported counts form a lower bound when the roster is incomplete. A partial page can identify a source without promising a destination or an amount. A single, identified worker transfer may wait for a busy city ownership reader. The bridge checks ownership again before posting the order once. The extra wait does not authorize a retry.

## R318 verification

The private build passed 9,312 unit checks, including 337 new checks. The 3,123 focused executions overlap that total and include all 337 new checks. Separate suites passed 404 native checks, 108 observer checks, 47 scenario checks and 24,917 transfer controls. Fog-of-war checks covered six pairs and 24 seat trials. Historical regression covered 36 frames.

Both controller versions replayed nine archived refusals through an isolated transport. Four cases gained a more specific explanation and five retained the previous feedback. Requests, engine fields and rejections matched apart from measured round-trip time. These replays sent no live order or model request.

The audit reader and its dependencies were unchanged. The release rechecked the hashes of 1,180 reports across ten earlier segments. A separate comparison processed one more sealed segment with each reader. Both produced the same 118 reports apart from report timestamps. Existing conflicts remain open, including an unconfirmed end-turn response. These offline checks give no additional gameplay credit. Live validation of this version remains separate. The research gate stays closed.

## Import policy

- Both initial versions received the same treatment. The import kept all C# and C++ source and project files, web sources, player manuals, native tools, necessary static audit tables and credential-free examples. A few generated tables had irregular line endings normalized.
- Placeholders or relative paths replaced the relay domain and machine-specific directories. The import removed a CLI lookup branch tied to a particular drive. Redaction tests use synthetic values to check credential masking. File types, simulated paths and historical assertions in tests contain no save data.
- The import excludes live settings, scenario plans, live streams, original handoff material, automatic deployment scripts and process control scripts. Some historical integration tests still reference external inputs. Mark them as unrun if the prerequisites are missing.
- The repository also includes the project guard, an independent build task, release scope checks and maintenance documentation. Tags support source comparisons. Original archive verification still requires checking the package bytes, and a fresh checkout still needs its own full build verification.

`FormalResearchGate=false`. This document covers imported sources and their provenance. Separate live records determine the state of an ongoing match.

## Four-seat match audit

Four seats used the same DeepSeek model on a Huge map. The run stopped during turn 145 with two seats still active. Turns 1 through 144 are complete. The game recorded no winner. The match crossed several controller revisions and the formal research gate remained closed.

| Scope | Model calls | Successful | Tool calls | Game orders | Applied | Rejected | Pending or unverified |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Completed turns | 10,373 | 10,372 | 30,792 | 9,804 | 9,296 | 407 | 101 |
| Partial turn 145 | 81 | 81 | 185 | 50 | 46 | 4 | 0 |
| **Retained total** | **10,454** | **10,453** | **30,977** | **9,854** | **9,342** | **411** | **101** |
| Excluded restart branches | 377 | 372 | 1,062 | 365 | 357 | 7 | 1 |

### What the results show

- **Order outcomes.** The recorder verified 9,342 of 9,854 game orders as applied (94.80%). The 411 rejections include 229 cases with an unavailable player path. The 101 unresolved orders include 79 attempts to move and settle. A legal refusal can be correct behavior. The applied share alone cannot measure bridge accuracy.
- **Military and diplomacy.** Of 853 tactical orders, 812 were applied, 36 were rejected and five remained unverified. Of 230 diplomatic actions, 224 were applied and six were rejected. Configuring surrender terms is a separate action family.
- **Model accounting.** Every successful retained call matched the requested and served model, maximum reasoning effort, configured output ceiling and transport checks. Input and output usage totaled 1,589,137,792 reported tokens. Cached input and reasoning are subsets. The failed retained call had no reported usage pair. These counts cannot establish a bill.
- **Map knowledge.** All four seats first reported knowing all 13,158 cells at the turn 86 opening. Across 130 openings with all four seats active, 63 had equal totals for both known and visible cells. Equal counts alone cannot establish equal sets. At the turn 145 opening, the two active seats saw 3,466 and 2,628 cells respectively.

### Scope and checks

The audit reconciled 29 recording segments. At each restart, the superseded part of the turn went into the excluded group. The audit kept the later attempt in the retained timeline. Two requests on excluded branches lack complete call records and have no assigned token counts or outcomes. No end-of-game result is inferred from the interruption.

All 11,384 action records passed the digest and chain checks across the retained and excluded groups. All 32,039 tool records linked to a model call in the same segment, seat and turn. Per-segment totals matched the manifests. Each completed turn matched its separate call and reported token totals. This checks the saved records for internal consistency. It cannot prove that every action changed the game as intended.

The tables contain aggregate counts only. They omit messages, reasoning, player names, game identifiers, coordinates, saves and configuration. Expand a table and copy its CSV block. The first row contains field names. Blank sight fields represent an inactive seat. All game and order tables refer to the retained timeline unless the table identifies other groups.

### Data tables

<details>
<summary>Recording scope (5 rows)</summary>

Completed plus partial equals retained. Retained plus excluded equals recorded. Extra attempts count retries within calls. Control and non-game records are outside the order denominator. View references can reuse the same stored file.

```csv
scope,calls,successful_calls,failed_calls,model_checks_passed,usage_pairs,input_tokens,output_tokens,tool_calls,successful_tools,orders,applied,rejected,pending,attempts,extra_attempts,control_rows,non_game_rows,feedback_items,view_references
completed,10373,10372,1,10372,10372,1527169308,46507978,30792,29623,9804,9296,407,101,10420,47,550,600,105,19586
partial,81,81,0,81,81,15346598,113908,185,170,50,46,4,0,81,0,0,0,0,98
retained,10454,10453,1,10453,10453,1542515906,46621886,30977,29793,9854,9342,411,101,10501,47,550,600,105,19684
excluded,377,372,5,372,372,55827278,1401967,1062,1016,365,357,7,1,378,1,0,15,3,734
recorded,10831,10825,6,10825,10825,1598343184,48023853,32039,30809,10219,9699,418,102,10879,48,550,615,108,20418
```

</details>

<details>
<summary>Turn totals (145 rows)</summary>

A complete value of 1 marks a completed turn. Turn 145 includes only the work recorded before interruption. The model checks count successful calls that met the configured model and transport conditions.

```csv
turn,complete,calls,successful_calls,failed_calls,model_checks_passed,usage_pairs,input_tokens,output_tokens,tool_calls,successful_tools,orders,applied,rejected,pending
1,1,42,42,0,42,42,1599750,68898,102,101,9,9,0,0
2,1,82,82,0,82,82,4542832,117369,154,149,29,26,3,0
3,1,53,53,0,53,53,3690042,180838,160,157,44,43,1,0
4,1,68,68,0,68,68,3929762,93846,132,129,30,28,2,0
5,1,39,39,0,39,39,1563297,52543,84,81,23,21,2,0
6,1,65,65,0,65,65,3660122,111252,124,122,37,35,2,0
7,1,44,44,0,44,44,4210868,341187,183,182,38,38,0,0
8,1,71,71,0,71,71,7596880,319560,173,171,29,29,0,0
9,1,38,38,0,38,38,4075687,355432,149,148,27,27,0,0
10,1,50,50,0,50,50,6724952,411605,220,217,34,34,0,0
11,1,55,55,0,55,55,6379413,397552,185,185,18,18,0,0
12,1,44,44,0,44,44,5198458,360875,181,180,35,35,0,0
13,1,53,53,0,53,53,7002970,461515,230,229,32,31,1,0
14,1,52,52,0,52,52,7040518,449317,210,209,32,31,0,1
15,1,53,53,0,53,53,6748638,432668,177,174,37,36,1,0
16,1,97,97,0,97,97,16292958,454060,263,251,44,41,3,0
17,1,82,82,0,82,82,11512970,418536,204,204,57,57,0,0
18,1,51,51,0,51,51,6673466,443099,227,224,59,58,0,1
19,1,55,55,0,55,55,6897577,331479,181,179,39,38,1,0
20,1,61,61,0,61,61,7807703,332630,185,182,34,33,1,0
21,1,60,60,0,60,60,8102686,373452,217,217,54,54,0,0
22,1,51,51,0,51,51,6308890,318007,182,178,45,45,0,0
23,1,70,70,0,70,70,8791928,382065,195,192,46,45,1,0
24,1,64,64,0,64,64,8244670,411992,181,176,46,44,2,0
25,1,83,83,0,83,83,12630066,501772,246,244,47,47,0,0
26,1,78,78,0,78,78,12461905,399421,267,256,44,42,2,0
27,1,108,108,0,108,108,20117083,482449,305,296,57,51,6,0
28,1,48,48,0,48,48,7728976,411470,183,178,67,65,2,0
29,1,58,58,0,58,58,10080568,544116,279,277,63,63,0,0
30,1,47,47,0,47,47,6298926,377443,195,193,33,32,1,0
31,1,101,101,0,101,101,15143485,397101,251,243,52,49,2,1
32,1,77,77,0,77,77,9667295,386694,210,208,36,35,1,0
33,1,54,54,0,54,54,7584587,386346,185,182,42,41,1,0
34,1,85,85,0,85,85,14548929,458963,250,240,62,59,2,1
35,1,99,99,0,99,99,18137863,525290,282,275,63,62,1,0
36,1,76,76,0,76,76,14462010,481527,288,284,64,62,0,2
37,1,52,52,0,52,52,9560091,502034,226,221,76,73,3,0
38,1,86,86,0,86,86,14364894,477148,268,257,43,37,5,1
39,1,94,94,0,94,94,18453417,520154,262,256,69,67,1,1
40,1,62,62,0,62,62,8729326,420988,212,211,35,34,1,0
41,1,67,67,0,67,67,10441295,406154,310,303,71,65,4,2
42,1,83,83,0,83,83,14098332,421514,273,266,53,51,2,0
43,1,96,96,0,96,96,14460528,359890,227,216,46,38,3,5
44,1,56,56,0,56,56,8483787,352339,223,220,74,72,1,1
45,1,98,98,0,98,98,18079414,510769,281,275,62,59,2,1
46,1,96,96,0,96,96,13899977,404012,261,255,68,66,1,1
47,1,74,74,0,74,74,12442786,405374,255,252,92,91,1,0
48,1,48,48,0,48,48,6652073,307214,212,207,113,110,2,1
49,1,57,57,0,57,57,10164552,465071,250,248,66,65,1,0
50,1,43,43,0,43,43,6320522,398997,201,198,46,45,0,1
51,1,50,50,0,50,50,7183685,399357,181,180,53,52,1,0
52,1,56,56,0,56,56,9444686,370862,204,200,46,46,0,0
53,1,57,57,0,57,57,10250153,380975,231,227,96,96,0,0
54,1,55,55,0,55,55,7773768,315807,171,167,46,45,0,1
55,1,89,89,0,89,89,17633123,469284,274,269,111,107,1,3
56,1,64,64,0,64,64,10547582,434021,200,199,84,83,0,1
57,1,52,52,0,52,52,7466288,374311,204,204,53,53,0,0
58,1,53,53,0,53,53,9602295,429726,195,193,39,39,0,0
59,1,40,40,0,40,40,5801227,335673,149,149,26,26,0,0
60,1,54,54,0,54,54,10289527,305857,191,189,108,107,1,0
61,1,39,39,0,39,39,7093482,459376,191,188,61,61,0,0
62,1,49,49,0,49,49,8589382,440339,206,204,38,38,0,0
63,1,94,94,0,94,94,17999180,474766,293,292,137,137,0,0
64,1,56,56,0,56,56,10888985,462850,222,218,63,61,1,1
65,1,47,47,0,47,47,7840566,402633,158,156,32,31,0,1
66,1,56,56,0,56,56,10385104,424823,243,236,136,129,4,3
67,1,47,47,0,47,47,5037170,242713,138,135,42,40,0,2
68,1,55,55,0,55,55,7323299,288060,160,156,43,39,3,1
69,1,53,53,0,53,53,9336165,404677,247,246,103,103,0,0
70,1,68,68,0,68,68,10064308,450143,236,235,72,72,0,0
71,1,59,59,0,59,59,9448981,418704,252,247,101,100,0,1
72,1,66,66,0,66,66,13697722,455035,315,294,139,132,4,3
73,1,71,71,0,71,71,12470843,435387,283,278,64,63,0,1
74,1,51,51,0,51,51,8309748,361816,215,212,39,39,0,0
75,1,62,62,0,62,62,12996342,479866,310,307,107,106,0,1
76,1,64,64,0,64,64,10701810,385605,256,245,80,76,2,2
77,1,41,41,0,41,41,6863812,338758,254,251,77,75,0,2
78,1,51,51,0,51,51,8821349,424141,270,266,73,72,0,1
79,1,76,76,0,76,76,13106929,404843,239,233,76,76,0,0
80,1,38,38,0,38,38,4458578,233205,160,157,51,50,0,1
81,1,28,28,0,28,28,2230066,93847,88,87,60,59,0,1
82,1,35,35,0,35,35,3261817,113713,104,102,53,52,1,0
83,1,30,30,0,30,30,2537146,92759,85,84,38,37,1,0
84,1,35,35,0,35,35,2999810,106467,97,95,43,42,1,0
85,1,41,41,0,41,41,3735613,110835,103,102,64,63,1,0
86,1,64,64,0,64,64,6180196,148626,136,128,70,65,1,4
87,1,52,52,0,52,52,5408955,111514,144,142,82,80,0,2
88,1,53,53,0,53,53,5754612,123871,112,108,56,53,1,2
89,1,53,53,0,53,53,5678808,120434,121,109,66,56,7,3
90,1,46,46,0,46,46,4745925,130536,105,98,50,44,2,4
91,1,33,33,0,33,33,3033055,80810,71,71,32,32,0,0
92,1,28,28,0,28,28,2480709,93344,75,71,39,36,1,2
93,1,43,43,0,43,43,4348812,100940,98,88,54,46,6,2
94,1,44,44,0,44,44,4832270,137476,118,105,59,46,5,8
95,1,54,54,0,54,54,5711589,116299,129,117,69,64,1,4
96,1,41,41,0,41,41,4222118,104968,106,102,56,52,2,2
97,1,40,40,0,40,40,3817818,92639,85,76,39,32,0,7
98,1,41,41,0,41,41,3930909,84560,100,86,55,46,9,0
99,1,44,44,0,44,44,4563224,85067,90,85,31,29,2,0
100,1,116,116,0,116,116,16952314,255963,219,207,81,78,3,0
101,1,70,70,0,70,70,10009090,233797,252,244,83,82,1,0
102,1,142,142,0,142,142,22871214,514128,370,361,117,114,3,0
103,1,111,111,0,111,111,15996335,220928,216,203,117,114,3,0
104,1,61,61,0,61,61,9070693,281316,188,181,97,95,2,0
105,1,50,50,0,50,50,7611435,266664,184,170,109,98,10,1
106,1,122,122,0,122,122,17895521,395029,315,297,143,136,7,0
107,1,56,56,0,56,56,8085903,191841,183,168,90,81,7,2
108,1,83,83,0,83,83,11819371,358103,234,213,115,104,10,1
109,1,64,64,0,64,64,13131536,445202,280,267,133,128,5,0
110,1,41,41,0,41,41,6904749,315682,193,183,90,88,2,0
111,1,52,52,0,52,52,7729773,293174,177,163,100,87,13,0
112,1,68,68,0,68,68,10751869,328591,187,176,66,63,3,0
113,1,139,139,0,139,139,18937240,474898,363,355,117,115,2,0
114,1,109,109,0,109,109,12603163,260396,227,222,97,95,2,0
115,1,69,69,0,69,69,9539257,266090,169,162,67,61,5,1
116,1,135,135,0,135,135,12767293,346218,346,313,131,111,20,0
117,1,70,70,0,70,70,10715079,236700,177,164,58,51,5,2
118,1,81,81,0,81,81,13740460,280123,246,236,110,105,5,0
119,1,141,141,0,141,141,26421806,341023,367,340,189,176,13,0
120,1,143,143,0,143,143,25797956,250370,287,272,93,91,2,0
121,1,172,172,0,172,172,21133574,429924,373,345,131,113,18,0
122,1,48,48,0,48,48,7406855,292798,184,178,49,47,1,1
123,1,52,52,0,52,52,8815599,342917,233,208,96,86,10,0
124,1,112,112,0,112,112,13953205,443473,332,323,48,44,4,0
125,1,171,171,0,171,171,25500642,380998,358,335,119,113,5,1
126,1,142,142,0,142,142,13833741,336759,300,287,88,83,4,1
127,1,62,62,0,62,62,10754927,283593,179,163,85,79,6,0
128,1,107,107,0,107,107,20758732,483552,300,283,128,125,3,0
129,1,52,52,0,52,52,6543573,203050,149,137,78,73,5,0
130,1,95,95,0,95,95,18751171,561157,327,274,135,117,18,0
131,1,160,159,1,159,159,20847704,388087,408,366,72,58,14,0
132,1,131,131,0,131,131,23949529,333763,291,275,58,53,5,0
133,1,176,176,0,176,176,28222867,319476,364,335,84,68,14,2
134,1,111,111,0,111,111,16802251,158338,207,190,91,85,6,0
135,1,59,59,0,59,59,9870541,176601,161,139,39,34,5,0
136,1,103,103,0,103,103,18973290,138577,199,175,73,61,12,0
137,1,111,111,0,111,111,20297301,223461,221,212,73,73,0,0
138,1,64,64,0,64,64,12983229,252526,255,236,103,97,6,0
139,1,158,158,0,158,158,25308794,264205,287,273,75,69,6,0
140,1,127,127,0,127,127,17056867,235484,299,286,90,86,4,0
141,1,145,145,0,145,145,15464029,162168,243,221,72,64,5,3
142,1,53,53,0,53,53,10942226,351376,186,180,31,31,0,0
143,1,65,65,0,65,65,12502096,208196,164,161,32,31,1,0
144,1,130,130,0,130,130,16635243,204918,276,257,117,108,9,0
145,0,81,81,0,81,81,15346598,113908,185,170,50,46,4,0
```

</details>

<details>
<summary>Seat totals (4 rows)</summary>

The seat numbers are anonymous. Each row covers the time that seat was active, including the partial turn where applicable.

```csv
seat,calls,successful_calls,failed_calls,model_checks_passed,usage_pairs,input_tokens,output_tokens,tool_calls,successful_tools,orders,applied,rejected,pending
0,3607,3606,1,3606,3606,545858233,12578184,9951,9388,3244,2990,221,33
1,2015,2015,0,2015,2015,279849653,11078211,6314,6185,1907,1839,48,20
2,2260,2260,0,2260,2260,320380712,10929265,6729,6540,2259,2182,61,16
3,2572,2572,0,2572,2572,396427308,12036226,7983,7680,2444,2331,81,32
```

</details>

<details>
<summary>Map knowledge at turn openings (145 rows)</summary>

Each seat has an active flag, a cumulative known-cell count and a currently visible cell count. The opening of turn 145 was checked independently after loading. That row describes the opening and cannot establish the state when play stopped.

```csv
turn,alive_0,known_0,visible_0,alive_1,known_1,visible_1,alive_2,known_2,visible_2,alive_3,known_3,visible_3
1,1,20,18,1,27,21,1,30,24,1,28,21
2,1,46,38,1,52,28,1,40,21,1,56,21
3,1,73,52,1,60,32,1,51,27,1,65,21
4,1,92,47,1,76,38,1,54,26,1,113,65
5,1,92,49,1,95,45,1,61,32,1,166,98
6,1,98,72,1,95,46,1,65,42,1,198,96
7,1,107,60,1,113,59,1,73,50,1,243,127
8,1,127,70,1,117,65,1,95,44,1,268,151
9,1,147,75,1,117,66,1,95,68,1,272,146
10,1,155,81,1,117,68,1,96,71,1,272,154
11,1,169,78,1,122,68,1,129,93,1,272,152
12,1,177,98,1,129,83,1,138,102,1,272,158
13,1,196,126,1,134,84,1,138,102,1,278,155
14,1,210,132,1,158,99,1,140,99,1,313,190
15,1,215,128,1,182,114,1,141,102,1,364,217
16,1,223,136,1,184,122,1,143,104,1,372,219
17,1,231,138,1,197,127,1,153,117,1,374,219
18,1,237,155,1,197,127,1,166,131,1,374,232
19,1,268,196,1,197,129,1,214,177,1,385,236
20,1,274,192,1,214,136,1,260,194,1,417,269
21,1,282,209,1,239,167,1,302,189,1,419,276
22,1,358,250,1,239,162,1,308,197,1,469,305
23,1,376,244,1,239,159,1,308,199,1,469,323
24,1,383,238,1,259,173,1,316,222,1,469,327
25,1,391,246,1,286,195,1,810,247,1,810,333
26,1,398,251,1,290,193,1,839,295,1,839,353
27,1,398,252,1,324,218,1,848,295,1,848,361
28,1,433,303,1,325,200,1,913,316,1,913,373
29,1,437,312,1,331,208,1,987,321,1,987,402
30,1,453,316,1,333,214,1,1009,327,1,1009,405
31,1,502,341,1,335,222,1,1021,327,1,1021,392
32,1,530,364,1,378,239,1,1038,338,1,1038,406
33,1,534,364,1,383,245,1,1047,342,1,1047,427
34,1,538,393,1,390,263,1,1102,370,1,1102,473
35,1,564,424,1,395,260,1,1118,392,1,1118,482
36,1,567,417,1,415,281,1,1148,414,1,1148,485
37,1,577,432,1,439,299,1,1224,476,1,1224,493
38,1,609,460,1,447,298,1,1242,466,1,1242,512
39,1,641,497,1,447,298,1,1282,478,1,1282,549
40,1,676,524,1,447,308,1,1402,497,1,1402,631
41,1,711,555,1,447,308,1,1473,499,1,1473,682
42,1,721,570,1,455,311,1,1545,490,1,1545,712
43,1,779,619,1,469,324,1,1558,506,1,1558,720
44,1,785,626,1,516,367,1,1607,507,1,1607,750
45,1,2409,642,1,532,381,1,2409,534,1,2409,737
46,1,2447,648,1,542,391,1,2447,546,1,2447,767
47,1,2508,651,1,562,417,1,2508,542,1,2508,814
48,1,2531,669,1,587,440,1,2531,601,1,2531,836
49,1,2654,735,1,680,520,1,2654,1461,1,2654,1461
50,1,3206,753,1,3206,582,1,3206,1564,1,3206,1564
51,1,3255,761,1,3255,629,1,3255,1571,1,3255,1571
52,1,3273,766,1,3273,641,1,3273,1586,1,3273,1586
53,1,3286,795,1,3286,654,1,3286,1584,1,3286,1584
54,1,3287,762,1,3287,662,1,3287,1589,1,3287,1589
55,1,3334,777,1,3334,623,1,3334,1589,1,3334,1589
56,1,3376,800,1,3376,628,1,3376,1620,1,3376,1620
57,1,3446,813,1,3446,649,1,3446,1671,1,3446,1671
58,1,3529,829,1,3529,666,1,3529,1710,1,3529,1710
59,1,3580,833,1,3580,669,1,3580,1753,1,3580,1753
60,1,3603,797,1,3603,674,1,3603,1759,1,3603,1759
61,1,3640,802,1,3640,645,1,3640,1744,1,3640,1744
62,1,3671,809,1,3671,658,1,3671,1775,1,3671,1775
63,1,3691,809,1,3691,658,1,3691,1772,1,3691,1772
64,1,3715,818,1,3715,662,1,3715,1798,1,3715,1798
65,1,3764,855,1,3764,664,1,3764,1821,1,3764,1821
66,1,3797,883,1,3797,2490,1,3797,2490,1,3797,2490
67,1,3836,888,1,3836,2514,1,3836,2514,1,3836,2514
68,1,3918,3321,1,3918,3321,1,3918,3321,1,3918,3321
69,1,3995,3371,1,3995,3371,1,3995,3371,1,3995,3371
70,1,4048,3419,1,4048,3419,1,4048,3419,1,4048,3419
71,1,4143,3499,1,4143,3499,1,4143,3499,1,4143,3499
72,1,4239,3602,1,4239,3602,1,4239,3602,1,4239,3602
73,1,4315,3681,1,4315,3681,1,4315,3681,1,4315,3681
74,1,4376,3731,1,4376,3731,1,4376,3731,1,4376,3731
75,1,4416,3754,1,4416,3754,1,4416,3754,1,4416,3754
76,1,4491,3850,1,4491,3850,1,4491,3850,1,4491,3850
77,1,4547,3899,1,4547,3899,1,4547,3899,1,4547,3899
78,1,4638,3989,1,4638,3989,1,4638,3989,1,4638,3989
79,1,4701,4040,1,4701,4040,1,4701,4040,1,4701,4040
80,1,4886,4231,1,4886,4231,1,4886,4231,1,4886,4231
81,1,4918,4271,1,4918,4271,1,4918,4271,1,4918,4271
82,1,8032,4333,1,8032,4333,1,8032,4333,1,8032,4333
83,1,8088,4485,1,8088,4485,1,8088,4485,1,8088,4485
84,1,10406,4547,1,10406,4547,1,10406,4547,1,10406,4547
85,1,12399,4608,1,12399,4608,1,12399,4608,1,12399,4608
86,1,13158,4609,1,13158,4609,1,13158,4609,1,13158,4609
87,1,13158,4682,1,13158,4682,1,13158,4682,1,13158,4682
88,1,13158,4922,1,13158,4922,1,13158,4922,1,13158,4922
89,1,13158,5017,1,13158,5017,1,13158,5017,1,13158,5017
90,1,13158,5277,1,13158,5277,1,13158,5277,1,13158,5277
91,1,13158,5525,1,13158,5525,1,13158,5525,1,13158,5525
92,1,13158,5592,1,13158,5592,1,13158,5592,1,13158,5592
93,1,13158,5649,1,13158,5649,1,13158,5649,1,13158,5649
94,1,13158,5778,1,13158,5778,1,13158,5778,1,13158,5778
95,1,13158,5897,1,13158,5897,1,13158,5897,1,13158,5897
96,1,13158,6074,1,13158,6074,1,13158,6074,1,13158,6074
97,1,13158,6279,1,13158,6279,1,13158,6279,1,13158,6279
98,1,13158,6375,1,13158,6375,1,13158,6375,1,13158,6375
99,1,13158,6480,1,13158,6480,1,13158,6480,1,13158,6480
100,1,13158,7069,1,13158,7069,1,13158,7069,1,13158,7069
101,1,13158,7299,1,13158,7299,1,13158,7299,1,13158,7299
102,1,13158,7123,1,13158,7123,1,13158,7123,1,13158,7123
103,1,13158,7603,1,13158,7603,1,13158,7603,1,13158,7603
104,1,13158,7725,1,13158,7725,1,13158,7725,1,13158,7725
105,1,13158,7694,1,13158,7694,1,13158,7694,1,13158,7694
106,1,13158,7629,1,13158,7629,1,13158,7629,1,13158,7629
107,1,13158,7758,1,13158,7758,1,13158,7758,1,13158,7758
108,1,13158,7221,1,13158,7221,1,13158,7221,1,13158,7221
109,1,13158,7076,1,13158,7076,1,13158,7076,1,13158,7076
110,1,13158,7031,1,13158,7031,1,13158,7031,1,13158,7031
111,1,13158,7075,1,13158,7075,1,13158,7075,1,13158,7075
112,1,13158,7009,1,13158,7009,1,13158,7009,1,13158,7009
113,1,13158,7086,1,13158,7086,1,13158,7086,1,13158,7086
114,1,13158,6865,1,13158,6865,1,13158,6865,1,13158,6865
115,1,13158,6854,1,13158,6854,1,13158,6854,1,13158,6854
116,1,13158,6807,1,13158,6807,1,13158,6807,1,13158,6807
117,1,13158,7032,1,13158,7032,1,13158,7032,1,13158,7032
118,1,13158,6979,1,13158,6979,1,13158,6979,1,13158,6979
119,1,13158,7157,1,13158,7157,1,13158,7157,1,13158,7157
120,1,13158,7352,1,13158,7352,1,13158,7352,1,13158,7352
121,1,13158,6969,1,13158,6969,1,13158,6969,1,13158,6969
122,1,13158,6941,1,13158,6941,1,13158,6941,1,13158,6941
123,1,13158,6910,1,13158,6910,1,13158,6910,1,13158,6910
124,1,13158,6923,1,13158,6923,1,13158,6923,1,13158,6923
125,1,13158,6754,1,13158,6754,1,13158,6754,1,13158,6754
126,1,13158,6740,1,13158,6740,1,13158,6740,1,13158,6740
127,1,13158,6804,1,13158,6804,1,13158,6804,1,13158,6804
128,1,13158,6797,1,13158,6797,1,13158,6797,1,13158,6797
129,1,13158,6466,1,13158,6466,1,13158,6466,1,13158,6466
130,1,13158,6349,1,13158,6349,1,13158,6349,1,13158,6349
131,1,13158,3474,1,13158,3158,0,,,1,13158,3158
132,1,13158,3462,1,13158,3063,0,,,1,13158,3063
133,1,13158,3438,1,13158,2842,0,,,1,13158,2842
134,1,13158,3432,0,,,0,,,1,13158,2782
135,1,13158,3527,0,,,0,,,1,13158,2716
136,1,13158,3554,0,,,0,,,1,13158,2757
137,1,13158,3353,0,,,0,,,1,13158,2771
138,1,13158,3323,0,,,0,,,1,13158,2780
139,1,13158,3428,0,,,0,,,1,13158,2781
140,1,13158,3402,0,,,0,,,1,13158,2778
141,1,13158,3402,0,,,0,,,1,13158,2775
142,1,13158,3520,0,,,0,,,1,13158,2731
143,1,13158,3523,0,,,0,,,1,13158,2729
144,1,13158,3447,0,,,0,,,1,13158,2629
145,1,13158,3466,0,,,0,,,1,13158,2628
```

</details>

<details>
<summary>Order outcomes by action (66 rows)</summary>

Each label refers to one public order category. Pending combines pending and unverified results. One battle or unit can account for multiple orders.

```csv
action,orders,applied,rejected,pending
enqueue_construction,3139,3131,8,0
move_army,1014,808,204,2
battle_tactical,853,812,36,5
buyout_construction,476,470,6,0
enqueue_technology,377,377,0,0
buyout_available_construction,362,346,16,0
reorder_construction,349,349,0,0
attach_territory_to_city,254,254,0,0
diplomatic_action,230,224,6,0
remove_construction,224,224,0,0
adjust_workplace_population,204,194,10,0
further_actions,177,172,1,4
goto_and_settle,172,55,38,79
trade_resource,165,162,3,0
move_technology,134,134,0,0
participate_shared_project,127,127,0,0
found_outpost,111,107,4,0
activate_civic,109,109,0,0
configure_surrender_terms,108,98,9,1
nuclear_strike,96,87,9,0
toggle_auto_explore,94,94,0,0
choose_narrative_event,84,84,0,0
evolve_outpost_to_city,82,81,1,0
ack_battle_aftermath,79,79,0,0
confirm_battle,70,70,0,0
disband_units,65,63,2,0
start_empire_wide_construction,61,61,0,0
use_affinity_ability,61,60,1,0
resolve_osmosis_event,49,49,0,0
upgrade_units,46,46,0,0
goto_and_create_battle,44,21,23,0
set_assignment_policy,33,33,0,0
retreat_battle,30,30,0,0
create_battle,29,27,2,0
claim_wonder,27,26,1,0
ransack_tile,27,24,3,0
fly_squadron,24,14,10,0
missile_strike,21,17,4,0
evolve_culture,20,18,2,0
choose_religious_tenet,19,19,0,0
disband_air_units,17,17,0,0
heal_units,17,17,0,0
configure_gift,15,15,0,0
manage_siege,14,14,0,0
cancel_army_movement,13,13,0,0
cancel_civic,13,13,0,0
merge_city,12,12,0,0
ack_bombardment,11,11,0,0
split_army,11,9,2,0
artillery_strike,10,9,0,1
goto_and_use_settler_ability,10,1,1,8
change_unit_spawn_position,9,9,0,0
adopt_culture,7,7,0,0
goto_and_join_battle,7,0,7,0
grievance_action_batch,7,6,1,0
remove_technology_at,7,7,0,0
grievance_action,5,4,0,1
cancel_culture_change,4,4,0,0
army_cursor_order,3,3,0,0
confirm_culture_change,3,3,0,0
settlement_procession,3,3,0,0
transcend_culture,3,3,0,0
change_capital,2,2,0,0
detach_territory_from_city,2,2,0,0
transfer_units,2,1,1,0
use_settler_ability,1,1,0,0
```

</details>

<details>
<summary>Tool use (48 rows)</summary>

One model call can request several tools. Tools can read state without issuing an order. The other column counts tool records without a successful result.

```csv
tool,calls,successful,other
view_panel,12102,11866,236
inspect_definition,3329,3267,62
city_queue,2435,2370,65
map_hex,2043,2041,2
map_city,1437,1402,35
move_army,1014,808,206
battle_command,959,911,48
map_atlas,807,807,0
city_buyout,710,681,29
map_route,691,691,0
save_notes,583,583,0
end_turn,572,562,10
read_manual,430,430,0
army_upkeep,395,346,49
map_pins,333,332,1
battle_preview,324,138,186
found_outpost,283,162,121
attach_outpost,257,254,3
research_queue,256,240,16
diplomacy,247,241,6
city_workers,204,194,10
trade_buy,165,162,3
air_command,158,135,23
develop_deposit,135,135,0
resolve_event,133,133,0
surrender_terms,117,96,21
enact_civic,109,109,0
send_feedback,105,105,0
auto_explore,94,94,0
acknowledge_report,90,90,0
upgrade_outpost,82,81,1
attack,73,48,25
use_affinity,61,60,1
city_admin,50,50,0
advance_era,30,28,2
claim_wonder,27,26,1
army_cursor_preview,25,11,14
pick_tenet,19,19,0
send_message,17,17,0
siege_command,16,14,2
army_transfer,13,10,3
repeal_civic,13,13,0
grievance,12,10,2
change_unit_spawn_position,9,9,0
culture_transition,7,7,0
army_cursor_order,3,3,0
detach_territory,2,2,0
open_map_hex,1,0,1
```

</details>

<details>
<summary>Responses on rejected orders (25 rows)</summary>

These are response categories recorded for rejected orders. Several validation steps can precede dispatch.

```csv
response,rejected_orders
PlayerPathUnavailable,229
Invalid,45
BattleCursorUnavailable,32
SettlementCursorUnconfirmed,27
RosterUnavailable,15
NotOwned,12
DiplomacyUnavailable,6
DuplicateQueuedHex,6
OperationUnavailable,6
BridgeRejected,5
DestinationWorkplaceFull,4
DestinationWorkplaceShort,3
InvalidTerms,3
RansackSelection,3
BuyoutBlockedByActiveBattle,2
CultureUnavailable,2
MoneyBuyoutUnavailable,2
TradeOfferBlocked,2
ArmyLocked,1
EndpointNotVisible,1
SelectionUnconfirmed,1
SettlementSiteUnavailable,1
SnapshotBusy,1
TradeCountExceedsAvailable,1
WonderLocked,1
```

</details>

<details>
<summary>Tool response categories (89 rows)</summary>

This table covers unsuccessful tools. A tool can fail before dispatch. Do not add its count to the order rejection count.

```csv
category,unsuccessful_tools
PlayerPathUnavailable,229
BattlePreviewUnavailable,177
PendingOrUnverified,101
BattleCellUnavailable,85
CombatPreviewOutOfScope,76
DefinitionNotFound,52
Invalid,45
PlacementUnverified,34
BattleCursorUnavailable,32
SettlementCursorUnconfirmed,27
ConstructibleLocked,24
RosterUnavailable,15
EmpirePreviewOutOfScope,13
NotOwned,12
QueueChanged,12
RouteSelection,12
SurrenderReviewChanged,11
DuplicateQueuedProject,9
InvalidCityOrTerritory,9
CursorSelection,8
InvalidWonderPlacementSite,8
MandatoryDecisionsPending,8
DuplicateQueuedHex,7
PreviewPositionUnavailable,7
PreviewTargetUnconfirmed,7
BattleSelectionUnavailable,6
CursorUnavailable,6
DiplomacyUnavailable,6
InvalidCatalogSelection,6
InvalidPage,6
OperationUnavailable,6
BattlePreviewNotVisible,5
BridgeRejected,5
EffectTargetUnavailable,5
BattlePreviewDispatchUnavailable,4
BuyoutRowChanged,4
DefinitionTypeMismatch,4
DestinationWorkplaceFull,4
MissingCoordinates,4
PreviewUnavailable,4
SelectUnit,4
UnknownMilitarySelector,4
CannotAttachOutpost,3
CombatPreviewUnavailable,3
DefinitionInspectTimedOut,3
DestinationWorkplaceShort,3
InvalidArguments,3
InvalidBombardSelector,3
InvalidCitySelection,3
InvalidTerms,3
InvalidToolBatch,3
PurchaseSelection,3
RansackSelection,3
UpgradeUnavailable,3
ActionErrorInSameRound,2
BuyoutBlockedByActiveBattle,2
CultureUnavailable,2
InvalidHexQuery,2
InvalidUnitIds,2
MoneyBuyoutUnavailable,2
MovementRangeUnavailable,2
TradeOfferBlocked,2
UnexpectedMilitaryArgument,2
UnknownConstructible,2
AlreadyQueued,1
ArmyLocked,1
ContextType,1
EmpirePreviewUnavailable,1
EndpointNotVisible,1
FoggedTileRequiresLiveVision,1
InsufficientPopulation,1
InvalidBattleSelector,1
InvalidDefinitionType,1
InvalidEmpirePreviewSelector,1
InvalidPinsQuery,1
ManualBattles,1
MissingBattleUnitId,1
OutpostCannotRunCityQueue,1
ResourceUnavailable,1
RouteReviewRequired,1
SelectionUnconfirmed,1
SettlementSiteUnavailable,1
SnapshotBusy,1
TradeCountExceedsAvailable,1
UnknownDiplomacySelector,1
UnknownPropertyName,1
UnknownRulesSection,1
UnverifiedState,1
WonderLocked,1
```

</details>

<details>
<summary>Reported token coverage (5 rows)</summary>

Input and output require both values on one usage report. Cache and reasoning totals include only available values within the corresponding total. Missing values receive no estimate.

```csv
scope,usage_pairs,input_tokens,output_tokens,cache_rows,cached_input,reasoning_rows,reasoning_output
completed,10372,1527169308,46507978,10128,250102812,10228,43281429
partial,81,15346598,113908,80,3210752,74,92261
retained,10453,1542515906,46621886,10208,253313564,10302,43373690
excluded,372,55827278,1401967,369,10772213,370,1310229
recorded,10825,1598343184,48023853,10577,264085777,10672,44683919
```

</details>

<details>
<summary>Twelve-turn intervals (12 rows)</summary>

The twelve intervals cover completed turns only.

```csv
from_turn,through_turn,calls,successful_calls,failed_calls,model_checks_passed,usage_pairs,input_tokens,output_tokens,tool_calls,successful_tools,orders,applied,rejected,pending
1,12,651,651,0,651,651,53172063,2810957,1847,1822,353,343,10,0
13,24,749,749,0,749,749,101424974,4808820,2452,2415,525,513,10,2
25,36,914,914,0,914,914,148861693,5352592,2941,2876,630,608,18,4
37,48,912,912,0,912,912,149665920,5087590,3010,2939,802,763,26,13
49,60,670,670,0,670,670,112477408,4679941,2451,2423,774,764,4,6
61,72,689,689,0,689,689,117704344,4924119,2661,2607,967,943,12,12
73,84,582,582,0,582,582,88758250,3470407,2361,2317,761,747,5,9
85,96,552,552,0,552,552,56132662,1379653,1318,1241,697,637,27,33
97,108,936,936,0,936,936,132623827,2980035,2436,2291,1077,1009,57,11
109,120,1112,1112,0,1112,1112,169040181,3838467,3019,2853,1251,1171,77,3
121,132,1304,1303,1,1303,1303,192249252,4480071,3434,3174,1087,991,93,3
133,144,1302,1302,0,1302,1302,205058734,2695326,2862,2665,880,807,68,5
```

</details>

<details>
<summary>Retained observations by revision (27 rows)</summary>

Some revisions handled only part of a match. Game conditions and the number of active seats changed over time, so these figures do not establish a performance ranking.

```csv
revision,completed_turns,calls,successful_calls,failed_calls,model_checks_passed,usage_pairs,input_tokens,output_tokens,tool_calls,successful_tools,orders,applied,rejected,pending
287,9,502,502,0,502,502,34869240,1640925,1261,1240,266,256,10,0
289,8,486,486,0,486,486,66900877,3386128,1670,1649,289,283,5,1
290,8,495,495,0,495,495,65456986,3094496,1614,1592,370,364,5,1
292,3,234,234,0,234,234,40307964,1293340,755,730,168,158,10,0
293,7,521,521,0,521,521,81461653,3075953,1652,1618,351,341,8,2
294,5,370,370,0,370,370,65569738,2401851,1256,1229,287,273,10,4
295,6,496,496,0,496,496,79463333,2454678,1575,1535,374,351,13,10
296,2,122,122,0,122,122,19094859,712588,467,459,205,201,3,1
297,5,263,263,0,263,263,43363598,2015262,1067,1053,307,304,2,1
298,5,313,313,0,313,313,53023056,2023149,1044,1032,333,327,1,5
299,3,133,133,0,133,133,23184236,1100906,531,526,195,194,1,0
300,5,302,302,0,302,302,55703217,2205411,1122,1106,406,396,5,5
301,10,596,596,0,596,596,99386388,3922006,2412,2355,790,770,9,11
302,23,1011,1011,0,1011,1011,112724120,3449652,2890,2763,1293,1207,41,45
304,9,811,811,0,811,811,120311876,2717769,2161,2044,952,902,46,4
305,6,473,473,0,473,473,70058330,2117943,1427,1366,603,576,27,0
306,7,811,811,0,811,811,120115425,2150448,1965,1832,779,708,68,3
307,2,100,100,0,100,100,16222454,635715,417,386,145,133,11,1
308,1,112,112,0,112,112,13953205,443473,332,323,48,44,4,0
309,1,171,171,0,171,171,25500642,380998,358,335,119,113,5,1
310,1,142,142,0,142,142,13833741,336759,300,287,88,83,4,1
311,6,607,606,1,606,606,101605636,2253202,1654,1498,556,505,51,0
314,2,287,287,0,287,287,45025118,477814,571,525,175,153,20,2
315,2,162,162,0,162,162,28843831,315178,360,314,112,95,17,0
316,5,605,605,0,605,605,91110220,1137844,1305,1228,413,389,21,3
317,3,248,248,0,248,248,40079565,764490,626,598,180,170,10,0
318,0,81,81,0,81,81,15346598,113908,185,170,50,46,4,0
```

</details>

### Earlier trial inventory

The following two collections are separate from the four-seat match. They include development trials and interrupted runs with different settings. Each run identity combines the original run, game and load identifiers, which remain private. Among 180 manifests, 130 identities remained after merging duplicate copies and retaining the longest matching journal prefix. Three identities had no call records. The 127 nonempty call journals contained 19,982 rows. Their call counts matched their selected manifests. This inventory describes the available records only.

<details>
<summary>Earlier collections (2 rows)</summary>

The earlier group covers historical studies. The sr37 group covers earlier trials within that series. Each action row count includes control and non-game entries when present. A turn row may describe a partial or failed attempt. Only explicitly reported input and output pairs contribute tokens.

```csv
cohort,run_identities,manifests,extra_copies,with_call_rows,without_call_rows,call_rows,successful_calls,failed_calls,usage_pairs,input_tokens,output_tokens,tool_rows,action_rows,turn_rows
earlier,80,80,0,79,1,13849,13801,48,13801,1632544963,42155948,35549,11082,136
sr37,50,100,50,48,2,6133,6120,13,6120,823113010,28877957,28048,5929,90
```

</details>
