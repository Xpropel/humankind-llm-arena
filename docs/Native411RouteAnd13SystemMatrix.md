# Native 411-Route × 13-System Matrix (`v0.6.20-MR27`)

Generated deterministically by `Native411MatrixBuilder.cs` (legacy Build-Native411Matrix) from:
- `docs/RouteProofMatrix-411.csv` (SHA-256: `982d74b55e348693c36f6d5517ef04cf24ad8e32ed548ddb85ddeff3bb231bf1`)
- `docs/NativeRoutes-v0.6.17.csv` (SHA-256: `f5998d63436e76271f6072570fcf4695591387c9d3bfe88bd4c6dee755c1080a`)

## 1. Exact Totals

| Metric | Count |
|---|---:|
| Total unique native routes | 411 |
| Orders (`Type == Order`) | 313 |
| Requests (`Type == Request`) | 98 |
| `EditorOrder*` prefix | 67 |
| `HasBridgeConstructor == True` (`BridgeDirect`) | 221 |
| `HasBridgeConstructor == False` | 190 |
| Unclassified routes | 0 |
| Orthogonal `isDlc6 == true` | 15 |
| Orthogonal `runtimeDlc6CodeGated == true` | 13 |
| Bug-tagged routes (`hasEngineBug == true`) | 4 |

## 2. Mutually-Exclusive `statusBucket` Breakdown (Sum = 411)

| Priority | `statusBucket` | Count | Orders | Requests | Key Rule |
|---:|---|---:|---:|---:|---|
| 1 | `engine-bug-blocked` | 1 | 1 | 0 | `OrderClearBoughtResourceAccesses` (Bug **B2** 32-bit shift bug). |
| 2 | `automation-test-only` | 1 | 1 | 0 | `OrderInstantChangeFaction` (automation test only). |
| 3 | `dev-cheat-debug-excluded` | 96 | 95 | 1 | `EditorOnly` (67) + `GodOrDebugCheat` (23) + `ArenaPolicyExcluded` (1) + `SessionOrHostOnly` (2) + `FoWUnsafeUnwired` (1) + debug-overlay `OrderCancelEmpireWideConstruction` & `OrderStartCrisisVote` (2). |
| 4 | `dlc6-gated` | 9 | 5 | 4 | Strict `HasBridgeConstructor == True` on MR27 §1.2 10-route DLC6 list (9 live rows; `StealthDetectionAtRequest` is `NoUiInternalOrAi` with `HasBridgeConstructor == False`). |
| 5 | `player-wired` | 212 | 143 | 69 | Remaining `BridgeDirect` routes (`221 - 9 = 212`, incl. guarded `B1`, `B5`, `B12`). |
| 6 | `system-internal-or-passive` | 92 | 68 | 24 | Remaining `NoUiInternalOrAi`, `PresentationAck` (11), `UnwiredClientUtility` (5), `IndirectOrWrapper` (1, `OrderDeclareAnyWar`), incl. `StealthDetectionAtRequest` (`isDlc6=true`). |
| **Σ** | **Total** | **411** | **313** | **98** | **Zero overlap, zero unclassified** |

## 3. Mutually-Exclusive 13 Game Systems Breakdown (Sum = 411)

| # | System | Total | Orders | Requests | `player-wired` | `dlc6-gated` | `dev-cheat-debug-excluded` | `system-internal-or-passive` | Other |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | Neolithic / Era / Culture | 30 | 22 | 8 | 13 | 0 | 12 | 4 | 1 |
| 2 | Settlements / Districts / Merge / Detach | 51 | 41 | 10 | 30 | 0 | 17 | 4 | 0 |
| 3 | Construction / Wonders / Shared Projects | 33 | 27 | 6 | 19 | 0 | 7 | 7 | 0 |
| 4 | Economy / Trade / B1-B2-B12 | 21 | 14 | 7 | 12 | 0 | 7 | 1 | 1 |
| 5 | Technology / Cultural Osmosis | 16 | 14 | 2 | 9 | 0 | 4 | 3 | 0 |
| 6 | Civics / Religion | 20 | 17 | 3 | 10 | 0 | 3 | 7 | 0 |
| 7 | Diplomacy / Treaties / Grievances / International Crisis | 15 | 12 | 3 | 8 | 0 | 4 | 3 | 0 |
| 8 | Surrender / War Support | 9 | 7 | 2 | 5 | 0 | 3 | 1 | 0 |
| 9 | Minor Empires / Mercenaries | 19 | 15 | 4 | 9 | 0 | 7 | 3 | 0 |
| 10 | DLC6 Congress / Consulate / Espionage | 28 | 20 | 8 | 13 | 9 | 5 | 1 | 0 |
| 11 | Field Military / Air / Missile / Nuclear / Stealth | 80 | 64 | 16 | 48 | 0 | 21 | 11 | 0 |
| 12 | Tactical Manual Battle / Siege / Sortie / ZeroRender Ack | 53 | 39 | 14 | 31 | 0 | 2 | 20 | 0 |
| 13 | EndGame / Pollution / FinalScoreboard | 36 | 21 | 15 | 5 | 0 | 4 | 27 | 0 |
| **Σ** | **Total** | **411** | **313** | **98** | **212** | **9** | **96** | **92** | **2** |

## 4. Bug-Tagged Routes (`B1`, `B2`, `B5`, `B12`)

| `NativeClass` | `bugIds` | `statusBucket` | System | Note |
|---|---|---|---|---|
| `OrderBuyAllTradeResourceAccesses` | `B1` | `player-wired` | 4. Economy / Trade / B1-B2-B12 | Live and guarded; Bug B1 buy-all category quirk tagged. |
| `OrderChangeFaction` | `B5` | `player-wired` | 1. Neolithic / Era / Culture | Live and guarded; Bug B5 era culture reservation/transcend quirk tagged. |
| `OrderClearBoughtResourceAccesses` | `B2` | `engine-bug-blocked` | 4. Economy / Trade / B1-B2-B12 | Blocked by Bug B2 (32-bit shift bug); use explicit reduce via OrderSetTradeResourceAccessCount. |
| `OrderSetTradeResourceAccessCount` | `B12` | `player-wired` | 4. Economy / Trade / B1-B2-B12 | Live and guarded; Bug B12 0% refund on license reduction tagged. |

## 5. DLC6-Tagged Routes (`isDlc6 = 15`, `dlc6-gated = 9`)

`StealthDetectionAtRequest` is flagged `isDlc6 = true` from MR27 §1.2, and sits truthfully in 
`system-internal-or-passive` because `RouteProofMatrix-411.csv` marks `HasBridgeConstructor = False` 
(`NoUiInternalOrAi` / `EffectMapper.TileStealthDetectionAsyncOperation`).

| `NativeClass` | Type | `HasBridgeConstructor` | `statusBucket` | `runtimeDlc6CodeGated` | Gate Evidence |
|---|---|---|---|---|---|
| `EditorOrderAddOrRemoveLeveragePointStock` | Order | `False` | `dev-cheat-debug-excluded` | `False` | — |
| `EditorOrderSetArmyStealthValue` | Order | `False` | `dev-cheat-debug-excluded` | `False` | — |
| `EditorOrderSetSquadronStealthValue` | Order | `False` | `dev-cheat-debug-excluded` | `False` | — |
| `OrderCreateArmyDecoy` | Order | `True` | `dlc6-gated` | `True` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:491,496` |
| `OrderInternationalAction` | Order | `True` | `dlc6-gated` | `True` | `src/HumankindLLMBridge/Orders/CongressOrders.cs:13,23,38` |
| `OrderMakeConsulatAgreementAction` | Order | `True` | `dlc6-gated` | `True` | `src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,83` |
| `OrderStartCivicVote` | Order | `True` | `dlc6-gated` | `True` | `src/HumankindLLMBridge/Orders/CongressOrders.cs:13,23,33` |
| `OrderStartCrisisVote` | Order | `False` | `dev-cheat-debug-excluded` | `False` | — |
| `OrderUseLeverageAction` | Order | `True` | `dlc6-gated` | `True` | `src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,87` |
| `RequestInfiltrationActionsCandidates` | Request | `True` | `dlc6-gated` | `False` | — |
| `RequestInfiltrationEffects` | Request | `True` | `dlc6-gated` | `False` | — |
| `RequestStealthRegenNet` | Request | `True` | `dlc6-gated` | `False` | — |
| `RequestTerritoryStealthDetection` | Request | `False` | `dev-cheat-debug-excluded` | `False` | — |
| `StealthDetectionAtRequest` | Request | `False` | `system-internal-or-passive` | `False` | — |
| `StealthTerritoryDetectionDetailsRequest` | Request | `True` | `dlc6-gated` | `False` | — |

## 6. Additional Runtime DLC6 Code-Gated `BridgeDirect` Routes (`runtimeDlc6CodeGated = 13` total)

These `BridgeDirect` routes check `ConsulateFacts.Expansion()` or `ExpansionActive` directly in 
`src/HumankindLLMBridge/Orders/*.cs` (5 overlap with `dlc6-gated` above; 8 additional routes live in 
`player-wired` and are cross-tagged with `runtimeDlc6CodeGated = true`):

| `NativeClass` | `statusBucket` | `isDlc6` | Exact Gate Site |
|---|---|---|---|
| `OrderDemilitarizeTerritory` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/ConsulateOrders.cs:14,27,90` |
| `OrderDisorganizeArmy` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:481,486` |
| `OrderDisruptDistrict` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:443,448` |
| `OrderExploitDistrict` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:453,458` |
| `OrderManipulateCity` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:433,438` |
| `OrderTrackArmy` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:471,476` |
| `OrderWatchCity` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs:423,428` |
| `RequestSharedUnitsInfo` | `player-wired` | `False` | `src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs:409,477,494` |

> Indirect DLC6 note: `OrderGoToAndWatchCity`, `OrderGoToAndManipulateCity`, `OrderGoToAndDisruptDistrict`, `OrderGoToAndExploitDistrict`, and `RequestManipulatedStatusEffects` depend on DLC6 infiltration/espionage state without a direct `ConsulateFacts.Expansion()` check at their constructor sites.

## 7. Notable Excluded & Passive Highlights

- **`engine-bug-blocked` (1)**: `OrderClearBoughtResourceAccesses` (Bug **B2**).
- **`automation-test-only` (1)**: `OrderInstantChangeFaction`.
- **Debug-overlay exclusions inside `dev-cheat-debug-excluded` (2)**: `OrderCancelEmpireWideConstruction`, `OrderStartCrisisVote`.
- **`FoWUnsafeUnwired` inside `dev-cheat-debug-excluded` (1)**: `RequestTerritoryStealthDetection`.
- **`ArenaPolicyExcluded` inside `dev-cheat-debug-excluded` (1)**: `OrderEmpireResign`.
- **`SessionOrHostOnly` inside `dev-cheat-debug-excluded` (2)**: `OrderChangeGameOption`, `OrderContinueGameAfterEndGame`.
- **`IndirectOrWrapper` inside `system-internal-or-passive` (1)**: `OrderDeclareAnyWar`.
- **`UnwiredClientUtility` inside `system-internal-or-passive` (5)**: `RequestBattleReload`, `RequestChangeVisibilityStatus`, `RequestLoadGameSaveDescriptor`, `RequestLoadLastAutoSave`, `RequestNewWorld`.
- **`PresentationAck` inside `system-internal-or-passive` (11)**: `OrderAcknowledgeNarratorSentence`, `OrderAcknowledgeTransactions`, `OrderBattleDeploymentAcknowledge`, `OrderBattleEndUnstack`, `OrderBattleRoundAcknowledge`, `OrderBattleUnitActionAcknowledge`, `OrderBattleUnitActionClientAcknowledge`, `OrderBattleUnstackAcknowledge`, `OrderChangeCameraSequenceState`, `OrderChangeNotificationFlags`, `OrderEmpireLockedByMandatories`.
