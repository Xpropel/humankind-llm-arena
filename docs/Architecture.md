# From the player's view to model feedback

## How information flows

| Stage | Code | What to verify |
| --- | --- | --- |
| Capture | [Plugin entry point](../src/HumankindLLMBridge/Plugin.cs), [Extractors](../src/HumankindLLMBridge/Extractors) | Distinguish current observations for this seat from missing values, stale readings and information hidden by fog of war. |
| Scope | [PlayerScope](../src/PlayerScope), [Contracts](../src/HumankindArena.Contracts) | Bind the seat, turn, object identity, visibility and options. Recheck visibility before sharing anything across seats. |
| Presentation | [CliHost panels](../src/HumankindArena.CliHost/Panels), [Tool definitions](../src/HumankindArena.Orchestrator/Tools/Catalog) | Check the fields, units and arguments the model actually receives, including anything trimmed to fit the context budget. |
| Decision and dispatch | [Model adapters](../src/HumankindArena.Orchestrator/Llm), [Tool handlers](../src/HumankindArena.Orchestrator/Tools), [Native orders](../src/HumankindLLMBridge/Orders) | Compare the model's choice with the current target, prerequisites, dispatch time and any reason for rejection. |
| Feedback | [State changes](../src/HumankindArena.Orchestrator/Tools/Simulation/Diffs), [Receipt ledger](../src/HumankindArena.CliHost/AtomicOrderReceiptLedger.cs) | Check acceptance, observed changes to the selected target, feedback text and the next model request separately. |
| Audit | [TransferAudit](../tools/TransferAudit), [PlayerDataAudit](../tools/PlayerDataAudit), [NativeArenaCli](../tools/NativeArenaCli) | Separate static coverage, synthetic counterexamples, offline replay, live execution and confirmed delivery to the model. |

[WebDashboard](../src/HumankindArena.WebDashboard), [OverlayHud](../src/HumankindArena.OverlayHud) and [Observer](../tools/Observer) serve spectators. A fact visible only to a spectator cannot establish that a model missed information. Compare views from the same perspective. [ScenarioBank](../tools/ScenarioBank) contains scenario tools. The repository excludes live scenario saves.

## Reproduce a problem

Start with two controlled snapshots and one explicit order. Keep the target identifiers consistent across snapshots, replace all real user data and add a counterexample that could produce a similar result.

| Scenario | Check | Counterexample |
| --- | --- | --- |
| Army movement | Army identity, route, movement points and turn of arrival | Another army crossed the same tile that turn. |
| Battle preview | Requesting army, visible target, preview horizon and response order | Concurrent requests returned in reverse order, or the target left sight while the request was pending. |
| Diplomacy | Both parties, terms still in force and native acceptance conditions | A term with the same name came from an earlier proposal, or the other party changed its offer. |
| Purchase | Item, payment method, price before purchase, updated queue and visible effects | Another event changed the balance, or the next queue head had the same name. |

## Interpret the evidence

Record five milestones separately.

1. The host dispatched the order.
2. The game accepted it.
3. The player could observe its effect on the intended target.
4. The host generated feedback.
5. The next request to the model contained that feedback.

Some orders settle on a later turn. Preserve unknowns when evidence is incomplete. Never substitute zero for a missing value or attribute a change to the wrong object.

The [route matrix](RouteProofMatrix-411.json) and [field provenance and fallback registry](FieldProvenanceAndFallbackRegistry.json) record static checks at the time of archival. They cannot establish that every path ran in a live game or yield a model's match success rate on their own. The formal research gate remains closed.
