# [L1] HUMANKIND Deterministic Mechanics Reference (Option A Commander Mode)

> Use `view_panel(tab="rules")` for this turn’s game speed, thresholds, costs and active settings. Values in manual examples illustrate standard rules. Live game and player panels take precedence. A missing reading is unknown. An estimate based on a current rate may change before completion.
> **Exploratory Bridge Stage — Active Feedback Encouraged**. Our goal is 100% Human-Player UI Parity. Never request hidden information or rule bypasses. Use `send_feedback` to report missing fields, unclear rules, translations or rejected legal actions. Categories are `missing_parameter | tool_schema | order_rejection | map_visibility | workflow_friction | rule_ambiguity | suggestion`. Feedback costs no game resources. Rely only on your own player-visible information.
> If a panel is shortened, keep the same tab and target and request `page=1` followed by the page indicated in the reply. Long `read_manual` chapters can also be continued with `page`. Panel data can change between reads as other players act. If an order is unconfirmed, inspect its actual target before resubmitting it.

## [L1.1] Victory, Elimination & End-Game Triggers
- **Zero-Sum Winner-Take-All Victory**: Only **1st place** wins; all lower ranks are equally defeated. Victory goes to the sole surviving empire or 1st-place **Fame** (`Meta.OwnFame`) leader when an active End-Game trigger fires (Era Stars, Wonders, Deeds, Events, Culture).
- **Elimination**: Check `IsEliminationCountdownActive` (not 0 settlements alone); armies don't pause it; `0` eliminates.
- **End-Game Conditions (Match-Wide — triggered by ANY Major Empire; active ruleset in `[L2.3]`; `EndGameApproaching` is a warning while `GlobalEndGameStatus=NotEnded`)**:
  - Use enabled switches in `[L2.3]` and `view_panel(tab="rules", targetId="speed_endgame")`. Entering the final era does NOT by itself end the match unless configured; check active thresholds and `WorldSizeFactor`-scaled pollution in `view_panel(tab="rules", targetId="pollution")` (disabling the Pollution EndGame trigger still leaves Atmosphere/Territory pollution tiers active when configured). Nature Reserve and reforestation reduce pollution via `PollutionHealingNet`.
  - HUMANKIND has **no per-Era turn deadline** — empires stay in their current Era as long as they choose.

## [L1.2] Eras, Era Stars & Culture Transitions (`advance_era`, `use_affinity`)
- **Era 0 (Neolithic)** starts with nomadic Tribes. The current population, hunting and discovery goals and their progress are in `view_panel(tab="cultures",targetId="stars")`. Check `IsNextEraUnlocked` for actual eligibility.
- **After the Neolithic** the categories below describe the usual score sources. Check each listed category for its own tier limit and active threshold.
  - **Permanent Instant Award (`TryEarnEraStars_All`)**: Crossing any Era Star tier threshold **immediately and permanently awards** that Era Star tier & Fame — earned tiers are **NEVER revoked** even if a live counter (`Agrarian/Farmer` TotalPop) later drops below the threshold (timed City statuses such as `Feast` [`Status_City_RepeatableFood`] contribute normally via City Food/Pop growth).
  - **`Agrarian/Farmer`**: Live `TotalPop = CitiesPop + ArmiesPop` (including idle Pop above workplace caps; training a `PopCost=1` unit transfers 1 City Pop -> 1 Army unit for `0` net change; Militia do not count; unit deaths lower it).
  - **`Builder`**: Match-cumulative completed **Districts/Quarters & Extractors** (and Holy Sites/Wonders; `SimulationEvent_ExtensionDistrictBuilt`) via Industry/Buyout, including different-type `ReplacesBuilt` overbuilds (`+1` per completion event; same-type overbuilds are forbidden by vanilla HUMANKIND [`SameDistrictAlreadyBuilt`]; **Public Ceremonies [`Repeatable_*`], Infrastructures & Units add `+0`**).
  - **`Merchant`**: Match-cumulative strictly positive Net Money income (`MoneyNet`) accrued per turn at turn start (`SimulationEvent_NewTurnBegin` -> `AccumulateIfPositive(MoneyNet)`). Lump-sum Money gains (Power Investor, one-time trade fees, curiosities, ransacks, events) credit `MoneyStock` only and do **not** increment `Merchant`; spending never subtracts.
  - **`Scientist`**: Match-cumulative completed Technologies.
  - **`Aesthete/Cultural`**: Tracks Influence generated at turn start. Exclude one-time rewards and spending.
  - **`Expansionist`**: High-water peak territories belonging to **Cities** (`MainTerritory` + `AttachedTerritories` via `upgrade_outpost`/`attach_outpost`; losing/detaching never lowers peak; standalone unattached Outposts (`BeingSettled` or `Camp`) do **not** count).
  - **`Militarist/Warmonger`**: Match-cumulative enemy units defeated.
- **Era Unlock & Fame**. Compare `EraStarsEarned` with `EraStarsRequired` and check `IsNextEraUnlocked`. Competitive Spirit catch-up stars can count toward entry. The displayed `NextFame` is already multiplied by `(1 + FameGainBonus)`.
- **Era-Advance Threshold Rule** (Ch.01). Use the observed score, threshold and reward for each current category. A culture reservation or confirmation does not establish any later threshold. Recheck both the cultures and research panels after turn resolution.
- **`advance_era`** requires `defer` and one selection from `view_panel(tab="cultures")`. Supply `culture="<DefinitionName>"` for a new culture or `transcend=true` if offered. Use `defer=false` to confirm now or `defer=true` to reserve. Resolve a reservation using `culture_transition(op, target)` with the exact pending ID. A new culture replaces your active affinity. Of these culture features, only Legacy Traits carry over across Eras. See Ch.01.

## [L1.3] Coordinates, Fog-of-War & 5 Live Map Lenses (`map_*`)
- **Coordinates**: Absolute `(x, y)` (`x: 0..Width-1` with East↔West wrap when `WorldWrap=true`; `y: 0..Height-1` South..North) and 6 neighbors (`E, NE, NW, W, SW, SE`).
- **3 Visibility Tiers**:
  1. **`UNEXPLORED` (White Cloud)** cells are absent from your full map data. An explored border hex can reveal a territory’s color in `map_atlas` (`Unclaimed_Neutral`, `PreClaimed_SettlingOutpost`, `Claimed_Outpost`, `City_Core_Or_Jurisdiction`, `City_Attached_Territory`, `Contested_Occupied_Or_Annexing`, `Independent_People_Territory`). A `[FOG_PIN]` alone cannot prove live sight.
  2. **`ExploredFogged` (Grey Fog)** can retain known terrain, borders and revealed resources. `StealthDetected` counts explored cells with detection coverage, which can overlap live sight. Detection alone cannot confirm sight.
  3. **`LiveVisible`** marks current sight. Check your own visible contacts. A missing army marker does not prove a tile is empty.
- **5 Map Sub-Tools** cover `map_atlas` (territories and ownership), `map_city` (settlement footprints and visible districts), `map_hex` (base yields and neighbors), `map_pins` (markers) and `map_route` (paths in live sight). Sharing maps does not guarantee live sight. No placement totals or yield rankings.
- **Movement, Embarkation & Deep Water** (details in `Ch.03`):
  - Crossing a `River` without roads, embarking/disembarking between Land and Water without a Harbor, crossing Fortifications, or fighting a battle consumes all remaining turn MP.
  - **Collecting a Curiosity**: collecting a Curiosity costs ONLY the normal hex entry movement cost and does not zero remaining MP. `!CLIFF` edges cannot be crossed directly.
  - Standard ruleset: Era 1 `Sailing` unlocks Harbors/warships only; **land-army coastal embarkation (`CanMoveOnWater=True`) unlocks with Era 2 `Trade Expeditions` (`Technology_Era2_03`)** (verify live unlocks in `view_panel(tab="research")`).
  - **Per-Hull DeepWater `LostAtSea` Rule (`CanLostAtSea`)**: Ending a turn on `DeepWater` with `CanLostAtSea=True` inflicts `LostAtSea` attrition until sunk (standard ruleset: Era 4 `Three-Masted Ship` upgrades embarked transports while coastal warships stay `CanLostAtSea=True` until upgraded to ocean hulls such as `Naval Artillery`).

## [L1.4] Territories, Outposts, Cities & City Cap Mechanics
- **`found_outpost(armyId, x, y, mode, convertIntoCity)`** needs your army. For a camp, use `convertIntoCity=false`. Check the current tile quote in `actions:army:<armyId>` before `mode="direct"`. For the combined order (`mode="move"`), check for `> 0` remaining Movement Points and set a positive `maxTurns`. Confirm the camp in `cities`. An Era 1+ camp has no City Construction Queue. Upgrade or attach it for `Expansionist` credit.
- **`upgrade_outpost(outpostId)`**: Converts a `Camp` into an independent **`City`** (`CityCountingTowardCap +1`) with its own queue, workplaces, and District cost counter.
- **`attach_outpost(cityId, outpostId)`** joins a listed `Camp` to the selected city. Check the current verdict, Money or Influence price and balance for that pair.
- **`detach_territory(cityId, territoryId)`** separates a listed non-main territory into a camp. Refresh the city when the verdict is unknown.
- **`CityCap`**: `CityCountingTowardCap <= CityCap` incurs `0` upkeep; exceeding `CityCap` deducts `CulturalInfluenceCityCapUpkeep` Influence/turn.

## [L1.5] Editable Queues, Districts, Stability & Notebook (`city_queue`, `research_queue`, `save_notes`)
- **`city_queue`** requires an exact `cityId` and `op`. See Ch.02.
  - `add` appends `item` or an ordered `items` array. `top` prepends one item. Use the displayed DefinitionName and include both `x,y` only for a site.
  - `move` changes one row from `from` to `to` via native `OrderMoveConstructionInConstructionQueue`. Use current zero-based indices. `remove` takes `index`. Cancelling work can cost invested Industry.
  - **1 Queued Construction Per Hex**: HUMANKIND strictly allows at most **1 queued construction per hex** at any time; sequential same-hex overbuilds must be queued after the prior build completes (via turns or `city_buyout`).
- **Shared Projects**. Cultural Wonders grant completion Fame while Holy Sites typically grant `0` direct completion Fame. Read each project’s actual Fame, claim quote, and Industry cost in `view_panel(tab="wonders")`.
  - The standard rules allow 1 active (`Claimed` or `InConstruction`) Cultural Wonder at a time. Read the live claim flags, Influence price and current placement sites separately.
  - `city_queue(cityId, op="start_shared", item="<DefinitionName>", x, y)` places one project. Inspect that city's refreshed queue. If the engine adds a participation row at `[0]`, it becomes the active build. Removing a participation row leaves the Wonder site in place.
  - A participation at the head directs that city's production to the project. A queued row behind it waits. Use `move` with fresh indices to change priorities. Check the observed production rate for frozen or blocked work.
  - An eligible city can join a project via `city_queue(cityId, op="shared", item="<ParticipationDefinitionName>")`. Copy the exact participation name from your active project and omit coordinates. Check the current project progress and construction flags in the wonders panel.
- **District Adjacency, Unicity & Live Cost Scaling** (details in `Ch.02`):
  - Map-placed Districts/Extractors/Wonders require `(x, y)`. Infrastructure, Units and Public Ceremonies omit coordinates. `city_buyout` accepts `money`, `pop` or `influence` if the current construction offers it. Check `<cityId>:buyout`.
  - **1/Territory Cap** (check each definition's `Unicity`): in standard rules, `Hamlet` (`Extension_Base_VillageCenter`), `Harbor`, `Airport`, `Train Station`, and Emblematic Quarters are `OnePerTerritory` (`Garrison` is `Unicity=Any`).
  - **Quarter adjacency**. Check `AllowBoroughExtension` on each definition. Emblematic Quarters differ. Districts flagged false do NOT provide Quarter adjacency on their own. In a connected borough one enabling district can support the whole group. Inspect `map_city` before replacing one.
  - **Live Re-Pricing**. Check `<cityId>:placements` for visible replacements and `map_city` for each site. Costs can change after an order. FIMS Quarters can depend on `ExtensionDistrictsCount` and matching `<FIMS>WorkplaceNumberOfSlots`. Recheck the queued price and currency before buying. A calculated price alone does not give permission.
- **`research_queue`** uses `add` with one `tech` or ordered `techs`, `top` with one `tech`, and the same `move` and `remove` operations. Queue prerequisites explicitly.
- A batch sends one order per listed entry and stops on rejection or missing confirmation. Earlier changes can persist. Read back the queue before continuing.
- **Stability (`StabilityCurrent -> StabilityTarget`)**. The city panel reports the current points per turn and applicable limits when observed.
  - Use your empire’s live public order brackets in `view_panel(tab="rules", targetId="stability_revolution")` (standard example: `<= 30%` for Unrest). Check current and target states separately and use the actual construction menu for restrictions.
  - **Modifiers**. `Harbor` [`Extension_Base_Harbour`] carries a district Stability penalty and distinct luxuries grant flat empire-wide Stability (extra copies do NOT stack Stability). Read live modifiers in the city breakdown and `view_panel(tab="rules", targetId="trade_resources")`.
- **`save_notes(strategy?, cityPlan?, techAndSociety?, diplomacy?, pinMilestone?, note?)`**: Updates your 6-part `[L4]` Cross-Turn Notebook (~2,000 chars/section; omitted fields preserved).

## [L1.6] Society, Religion, Diplomacy, Military, Manuals & Turn Gatekeeper
- **Panels & Manuals**: `view_panel(tab)` (`religion|civics|research|cultures|economy|cities|wonders|deeds|diplomacy|minors|messages|trade|military|territories|empire|events|notifications|rules|notes`) for live tables & rules; `read_manual(topic)` (`00`..`06`) for full chapters.
- **Dynamic Tool Palette & Key Lifecycle Rules**:
  - Tools appear according to the current player view. An adjacent attack can remain legal at zero MP. The game checks the unit, target, transition and diplomatic permissions at execution. `move_army` can queue a route for the next turn. A small positive movement balance does not guarantee a legal step.
  - `repeal_civic(civic)` immediately restores any reversible civic to `Available` and re-mounts `enact_civic` next round (check live `IsReversible`/`CancelFailureFlags` in `view_panel(tab="civics")`; standard ruleset: `Civics_Religion06` **`Irreligion`** is **irreversible** — `Ch.05`).
  - **Cultural Conversion (`CultureConversionStarted`)**: Timer expiry flips only Cultural Dominance (`CultureDom`), never Territory ownership, Districts, or Wonders (`Ch.05`).
  - **Independent Peoples (Minor Factions)**: Empire indices above Major Empires (e.g., `E4`, `E5`) are Minor Factions (`minor_action` once their City is discovered; city-less hostile Rebels/Raiders with `PatronizeFlags=NoCity` and `Terrs=[]` have no diplomacy/patronage).
- **Turn Completion and Multi-Tool Batching**. Resolve mandatory choices in [L2.1]. You may leave production and research queues empty. Independent inspections can run together. Orders run in call order. To finish, put `end_turn` once, last, with a non-empty `summary` string. You may send `save_notes` + `end_turn` in one response. Repeated or misplaced `end_turn` calls invalidate the batch.
- If a call fails or is unverified, check current state before deciding what to do next. `ActionErrorInSameRound` defers completion, including on the final round. Earlier orders may have taken effect. A timeout or the round limit leaves unresolved decisions with you.
