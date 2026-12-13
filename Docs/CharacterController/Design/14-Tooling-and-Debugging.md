# 14 — Tooling & Debugging

Prototype tooling focuses on the **core loop of tuning combat feel**.

## Editor tools

### Action Timeline window

- Horizontal **tick ruler** (60 Hz) for the selected `ActionDefinition`.
- Windows displayed as **coloured bars** per type; drag to move/resize, add/remove via context menu.
- **Scrubbing**: previews the clip pose at the scrubbed tick in the Scene view, plus **hitbox shapes**, motion path (code curve or baked) and coarse hurtbox regions.
- Validation warnings (overlapping conflicting windows, windows beyond length, < 2-tick windows when converting tick rates, values authored in seconds instead of ticks).

### Baking tools

- **Bake root motion** → per-tick motion curve asset, for clips that have root motion (see 13).
- **Bake weapon-bone hit path** → keyframed hitbox shapes (see 07).
- **Bake coarse hurtbox regions** per action/tick (see 07).
- **Bake runtime data tables** from ScriptableObjects (see 01).
- One-click per action, batch bake per moveset.

### ID registry tool

- Assigns **stable integer IDs** to data assets (asset GUID → int), never reusing a retired ID.
- Validates: missing IDs, duplicate IDs, assets deleted while still referenced.
- Produces the **content hash** compared by client and server on connect (see 01).

### Inspectors & validation

- Combo graphs, movesets, skills and equipment use **inspector-based editing** with custom property drawers.
- Validators: transitions referencing missing actions, unreachable actions, **shadowed transitions**, skill effect targets that don't exist, slot/skill incompatibilities, Replacement conflicts reachable through equipment, `stackGroup`s with mixed `stackRule`s.

## Runtime tools

### Debug overlay (in-game)

- Current action + elapsed (scaled) tick, open windows.
- Buffered intent (type) + remaining ticks.
- Health, poise, resources, time scale and its modifiers, hit-stop ticks, external and vertical velocity, pending impulse.
- Hitbox / hurtbox / projectile gizmos.
- **Transition log**: last N transition attempts with **reasons** (accepted / rejected / skipped / fallback / buffered / expired — see 04).

### Rollback torture mode

Restore-and-replay **every tick** with a random rollback depth of **1–8 ticks** (seeded, reproducible), with state-hash verification over raw `WorldState` bytes (see 01). Reports the diverging tick, entity and sub-struct.

### Socketing debug panel

Simple UI (IMGUI or UI Toolkit) listing equipment, rolled slots and skill items; click to socket/unsocket and assign to skill-bar slots (sent as `SimCommand`s). Replaces a real inventory UI for the prototype.

### Stress scene

A scene with 100 AI combatants that reports sim ms per tick against the 5 ms server budget (see 01). Used for the M4 done criteria.

## Tests (Unity Test Framework)

- **Unit tests**: "given state + inputs → expected state" for buffer, tap/hold intents, cancel rules, combo resolution (including fallback and requirement skipping), resources, poise, composition/conflicts/merge semantics.
- **Determinism tests**: run the same input log twice (and with rollback/replay) and compare state hashes.
- **Input-log replay**: verifies that no recorded input is dropped and that a buffered intent fires on the **first legal tick** — the measurable proxy for "chains fluidly".

## Deferred

- Node-based combo-graph editor (GraphView/Graph Toolkit).
- In-game inventory/equipment UI.
