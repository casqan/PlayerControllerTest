# 14 — Tooling & Debugging

Prototype tooling focuses on the **core loop of tuning combat feel**.

## Editor tools

### Action Timeline window

- Horizontal **tick ruler** (60 Hz) for the selected `ActionDefinition`.
- Windows displayed as **coloured bars** per type; drag to move/resize, add/remove via context menu.
- **Scrubbing**: previews the clip pose at the scrubbed tick in the Scene view, plus **hitbox shapes**, baked root-motion path and coarse hurtbox regions.
- Validation warnings (overlapping conflicting windows, windows beyond length, < 2-tick windows when converting tick rates).

### Baking tools

- **Bake root motion** → per-tick motion curve asset (see 13).
- **Bake weapon-bone hit path** → keyframed hitbox shapes (see 07).
- **Bake coarse hurtbox regions** per action/tick (see 07).
- One-click per action, batch bake per moveset.

### Inspectors & validation

- Combo graphs, movesets, skills and equipment use **inspector-based editing** with custom property drawers.
- Validators: transitions referencing missing actions, unreachable actions, skill effect targets that don't exist, slot/skill incompatibilities.

## Runtime tools

### Debug overlay (in-game)

- Current action + elapsed tick, open windows.
- Buffered intent + remaining ticks.
- Poise, resources, time scale, hit-stop ticks, external velocity.
- Hitbox / hurtbox / projectile gizmos.
- **Transition log**: last N transition attempts with **reasons** (accepted / rejected / buffered / expired — see 04).

### Rollback torture mode

Toggleable restore-and-replay with state-hash verification (see 01). Reports the diverging tick, entity and sub-struct.

### Socketing debug panel

Simple UI (IMGUI or UI Toolkit) listing equipment, rolled slots and skill items; click to socket/unsocket and assign to skill-bar slots. Replaces a real inventory UI for the prototype.

## Tests (Unity Test Framework)

- **Unit tests**: "given state + inputs → expected state" for buffer, cancel rules, combo resolution, resources, poise, composition/conflicts.
- **Determinism tests**: run the same input log twice (and with rollback/replay) and compare state hashes.

## Deferred

- Node-based combo-graph editor (GraphView/Graph Toolkit).
- In-game inventory/equipment UI.
