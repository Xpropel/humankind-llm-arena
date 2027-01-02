# HUMANKIND LLM Arena

Connect several language models to a single game of HUMANKIND. Each model plays one seat and issues orders using only the information available to that player. The project tracks two questions separately.

- **What did the model see?** The bridge captures the player's view, including unknown values, target identities and observation times. Player tools use that view to build the panels shown to the model.
- **What happened after the order?** The orchestrator translates the model's choice into a native game order. It records the game's response, observations of the same target before and after the order, and the text sent back to the model as separate evidence.

This independently developed project includes a HUMANKIND plugin and tools for running matches between models. The public repository contains sanitized source code. The game, third-party runtimes, user settings, saves and raw match records stay outside the repository. You must supply the game components locally.

## Where to start

| Goal | Resources |
| --- | --- |
| Follow a player observation through a decision and its feedback | [Architecture and verification](docs/Architecture.md) |
| Check source provenance, protocol versions and release scope | [Baselines](docs/Baselines.md) |
| Inspect the four-seat match results and copy the aggregate data tables | [Match audit and CSV tables](docs/Baselines.md#four-seat-match-audit) |
| Review static checks and protected builds | [Development](docs/Development.md) |
| Work on visibility rules or native orders | [Bridge](src/HumankindLLMBridge) · [PlayerScope](src/PlayerScope) · [Contracts](src/HumankindArena.Contracts) |
| Work on model tools, context or combat | [CliHost](src/HumankindArena.CliHost) · [Orchestrator](src/HumankindArena.Orchestrator) · [Player manuals](manuals) |
| Review tests and evidence | [Orchestrator tests](src/HumankindArena.Orchestrator/Tests) · [TransferAudit](tools/TransferAudit) · [PlayerDataAudit](tools/PlayerDataAudit) |
| View a four-seat match locally | [Map, historical snapshots and live mode](tools/Observer/atlas/Atlas.md) |
| Prepare a contribution | [Pre-commit checks](SECURITY.md) |

## First check

From the root of a separate checkout, use Node.js, a Git build that supports `--no-lazy-fetch` and a system PowerShell XML reader to check local Git history. This check reads local Git objects without starting the SDK, game, model or browser.

```powershell
node tools/verify_source.cjs --history
```

The [sample profiles](scripts/profiles) contain no credentials and use a reserved placeholder relay domain. The formal research gate stays closed by default. This repository has no automated workflow for deployment, live matches or model calls.

## Versions

[Directory.Build.props](Directory.Build.props) defines the protocol version. Git tags identify engineering revisions separately. [R294](docs/Baselines.md#r294-changes) separates player and spectator observation times and checks tactical and diplomatic replies against the selected action. The spectator uses Chinese. Player tools and development guides use English.

R307 checks available recording space at turn boundaries and protects the recovery receipt while the saved evidence is checked. The player menus also separate editable surrender drafts from blocked submissions and keep movement outcomes tied to observed effects.

R308 distinguishes an unavailable army roster from a confirmed ownership change. It keeps delayed movement evidence separate from rejected orders, checks combat hints against the observed frame and protects the archive while a page write is pending.

R309 adds optional gzip storage for action pages. A recorder checks both the stored file and the original player view. Existing recordings retain their original encoding.

R310 separates explored terrain from current sight in the observer. It checks when each reading was captured and displays a shared map label only when the game reports matching evidence. It also reduces allocations while reading large player pages.

R311 rechecks city ownership under contention, scopes a battle preview to its selected actor and target, and preserves retry limits when resuming a held turn.

R312 separates battlefield observations from confirmed damage. It clarifies path failures and keeps shared-map indicators tied to fresh readings.

R313 verifies direct city purchases and distinguishes movement, tactical changes and gift receipts from their later effects.

R314 resumes a saved match with eliminated empires still on the roster. It also reports changes in map visibility after diplomacy and explains why a combat preview was refused.

R315 distinguishes a known tile from one a player can see now. It also separates an accepted move-and-found order from evidence that a camp is queued or has appeared.

R316 keeps a newer player observation when parallel reads return out of order. It also makes route failures and battle refusals more precise about what the game actually checked.

R317 clarifies air and battle rejections, checks the player view behind local strike refusals, and keeps eliminated armies off the live map.

R318 clarifies battle refusals, separates combat outcomes from resolution labels, and verifies worker transfers at dispatch.

[R318 verification](docs/Baselines.md#r318-verification) describes the test coverage and its limits. A live winner still requires the game's published result and a final roster that satisfies the victory rule.

```powershell
git diff --stat sr37-r317 sr37-r318
```

Read the [project safeguards](AGENTS.md) before building components that require local runtimes. Keep the checkout outside both the game installation and any active match directory.
