# AGENTS.md

Guidance for AI coding agents working in this repository.

## Project

An action-combat **character controller** for a multiplayer game that will eventually be an MMO. Its combat should feel like NieR:Automata and Wuthering Waves. Built in **Unity 6 (6000.0.78f1, URP 17)**.

**Status:** the design is approved and implementation has not started. Code in `Assets/Scripts/` is placeholder (`CharcaterController.cs`, `PlayerController.cs`) and is to be deleted in M1.

The design is the source of truth. Read the docs before writing code:

| Need | Read |
|---|---|
| Orientation, glossary | `Docs/CharacterController/README.md` |
| Architecture, per-tick order, assembly layout | `Design/00-Architecture-Overview.md` |
| State, rollback, determinism, events | `Design/01-Simulation-and-Networking.md` |
| The system you are touching | `Design/02` … `Design/15` |
| What to build next and its done criteria | `Implementation/Implementation-Order.md` |
| Why something was decided, and the rejected options | `Decisions/Decision-Log.md` |

Paths are relative to `Docs/CharacterController/`. Docs live outside `Assets/` on purpose so Unity doesn't import them. Don't move them.

Suggested reading order: 00 → 01 → 04 → 05, then the doc for your system.

## Pillars

1. **Feel first.** Combat is responsive and cancel-rich, with input buffering, hit-stop, perfect dodges and juggles.
2. **Physical.** Explosions and heavy hits throw characters around, and props react to characters.
3. **Gear defines the kit.** Weapons and armor have slots. Transferable skills socketed into those slots build the moveset.
4. **Network-ready from day one.** The controller is server-authoritative with client prediction. All gameplay is deterministic, tick-based and rollback-safe, even while the prototype runs locally.

## Architecture in one paragraph

All gameplay runs in a **pure C# simulation core** on **unmanaged structs**, at a fixed **60 Hz tick** (`dt = 1/60`). All sim state lives in one blittable **`WorldState`** (every `CharacterState`, projectiles, sim props, the pending hit queue). It is advanced only through `SimulateWorld(ref WorldState, in TickInputs, in SimContext)`. Each step below is a **phase** that runs for every entity in entity-id order before the next step starts, and **stateless systems** do the per-entity work:

Input → Edges → Buffer → Targeting → Action/ComboResolver → Resources → MovementMode → VelocityComposer → Motor (KCC) → Soft separation → HitDetection → Projectiles → Reactions (apply world queue) → Events + snapshot

A **presentation layer** of MonoBehaviours only *reads* sim state and `SimEvent`s. It covers the Playables graph, IK, VFX/SFX, Cinemachine and interpolation. Players and NPCs share the same core and differ only by `IInputSource`. AI runs outside the sim on the server, and its output is recorded as input. Networking (Fish-Net, M7) is a thin adapter: `TickInput` + `SimCommand`s map to replicate data, and the full own `CharacterState` to reconcile data. Remote characters are interpolated, never predicted; melee and ranged hits use favour-the-attacker server rewind on our own snapshots (Design/01).

## Hard rules for sim code (non-negotiable)

These rules keep the game rollback-safe. Breaking them causes desyncs that only show up in multiplayer.

1. **No Unity time.** Never use `Time.time`, `Time.deltaTime`, `Time.timeScale` or frame counts in the sim. Use the tick index and the fixed `dt`. All timing is in **ticks**.
2. **No hidden state.** All mutable sim state lives in `WorldState`. Don't keep it in static fields, MonoBehaviour fields or caches.
3. **No references in state.** Refer to data assets (actions, movesets, skills, items) by **stable authored integer ID** from the ID registry, never by build or asset order. The sim reads baked immutable tables, never ScriptableObjects. Use fixed-size buffers only, with no managed collections in state.
4. **No Unity callbacks that mutate gameplay.** No `OnTriggerEnter`, `OnCollisionEnter`, `OnAnimatorMove`, animation events or physics callbacks may affect gameplay.
5. **Side effects are events.** Emit `SimEvent { Tick, EventId, Type, payload }` with a content-derived `EventId` = hash(entity, tick, type, source action, window index), never an ordinal counter. Never spawn VFX/SFX/camera shake from the sim. The presenter keeps per-tick event sets and diffs them after a replay.
6. **The Animator is cosmetic.** Clips play with root motion disabled, and gameplay never reads bone positions. Motion comes from **code curves** (primary) or baked root-motion curves. The one exception is the client-side ranged hit *claim* against bone colliders, which the server validates; inside the sim, projectiles hit baked coarse regions or the capsule.
7. **Stable iteration order.** Anything that affects results is iterated in an explicit order (sort by entity id). Never iterate `Dictionary`/`HashSet` for gameplay results.
8. **Systems and action hooks are stateless.** They operate on `ref CharacterState`. They never write another entity's state; cross-entity effects go through the world queue, applied by the Reactions phase.
9. **Physics doesn't step on its own.** `Physics.simulationMode = Script`, and KCC runs in **manual simulation**, stepped by the tick runner. KCC motor state (its full `GetState()`) is copied into and out of `MotorState` around every tick. KCC collides only with static geometry and sim-owned kinematic props; characters don't block each other (soft separation), and dynamic rigidbody props are cosmetic.
10. **No global time manipulation.** Slow-mo, haste and hit-stop are **per-entity** time scale, using fixed-point (16.16) tick accumulation. A "slow-mo look" is local and cosmetic only.
11. **PvE/PvP differences** go through `PvPRules`, resolved per hit from the attacker/victim pair, and are never scattered as ad-hoc checks.
12. **Same input → same output on the same build.** Plain `float` is fine. Bit-exact cross-platform determinism is *not* required, because reconciliation fixes small drift.
13. **The world affects a character only through `HitSource`.** Props never transfer momentum to characters through contact; props that matter to gameplay are sim props in `WorldState`.

If a feature seems to need breaking one of these rules, stop and raise it with the user rather than working around it.

## Assembly layout (planned, Design/00)

| Assembly | May depend on |
|---|---|
| `Game.Character.Sim` | Minimal `UnityEngine` (math, physics queries) only |
| `Game.Character.Motor.KCC` | Sim, KCC |
| `Game.Character.Input` | Sim, Input System |
| `Game.Character.Presentation` | Sim, Animation, Cinemachine 3, Animation Rigging |
| `Game.Character.AI` | Sim, AI Navigation (path queries only, never `NavMeshAgent`) |
| `Game.Character.Gear` | Sim |
| `Game.Character.Debug` | Sim, UI Toolkit/IMGUI |
| `Game.Character.Editor` | Editor only |
| `Game.Character.Net.FishNet` (M7) | Sim, Fish-Net |
| `Game.Character.Tests` | Test Framework |

**`Game.Character.Sim` must never reference Presentation, Input, Net or Editor.**

## Key concepts (details in the docs)

- **TickInput** (02): a raw per-tick bitmask with held, latched-press and latched-release bits, quantized move stick, camera yaw/pitch and a latched `TargetSwitch` (~16 bytes). The sim derives press, release and hold edges itself and creates Press / Tap / Hold / Release intents. Skill pages are resolved *before* the sim, so the sim sees only `SkillSlot0..7`. Equip changes are tick-stamped `SimCommand`s.
- **ActionDefinition** (04): a `ScriptableObject` timeline in 60 Hz ticks with tagged windows: Startup/Active/Recovery, Hitbox, Cancel, InputBuffer, Invulnerable, SuperArmor, PerfectDefense (Dodge/Parry), Tracking, SpawnProjectile/Event, Locomotion. Optional stateless C# hooks handle special cases.
- **Tiers** (04): Locomotion < Basic < Skill < Evade < Ultimate < Forced. A **Cancel window's allow-list is the only authority** on what may interrupt; tiers only supply default allow-lists. `Forced` comes from the sim only and interrupts anything except Invulnerable or unbroken SuperArmor.
- **Input buffer** (04): a single slot. An equal or higher tier replaces the buffered intent. Inputs are accepted only during the InputBuffer window, except Evade, which is always accepted. The intent expires after 12 **scaled action ticks** by default, so hit-stop freezes expiry. It stores the *intent*, and the combo graph resolves it when it fires. Same-tick conflicts: tier, then Evade > Ultimate > Skill > Heavy > Light.
- **Combo graph** (05): per-moveset ordered transitions plus an entry table, where the first match wins. Requirements are part of matching (a failing transition is skipped). If the current action has no match, the entry table is the fallback. It is evaluated only when an intent fires.
- **Clocks** (08): own-action timing (windows, combo timing, buffer expiry) counts in scaled action ticks; status durations and cooldowns count in world ticks.
- **Velocity** (03) = planar (locomotion × LocomotionWeight + action motion + planar external velocity) + a single `VerticalVelocity` with gravity × `GravityScale` applied once. The sim decides velocity, and KCC only resolves collisions.
- **Reactions** (06): an impulse's planar part goes into the external velocity channel and its vertical part sets `VerticalVelocity`. Health (a resource pool) and poise decide the reaction tier (None, Flinch, Stagger, Knockback, Launch, Knockdown, Death). Flinch is cosmetic; the others are Forced-tier actions with data-driven wall/ground impact handling.
- **Hits** (07): melee uses swept, data-defined shapes against a body capsule, with a per-Hitbox-window hit registry (16 entries). Projectiles are sim-stepped structs in `WorldState`, not rigidbodies, and hit baked coarse regions; hitscan is a projectile with a `Hitscan` flag and max range. Bone colliders are used only for client hit claims, validated by the server.
- **Moveset composition** (11): Base → Main weapon → Secondary → Armor slots → Skill effects → Passives. Colliding transitions are replaced in place and new ones are prepended. The result is identified by a deterministic `ComposedMovesetId`, cached, and rebuilt only on equipment change, never per tick.

## Build order

M1 Foundation → M2 Action System → M3 Combat & Physics → M4 Action+ & AI → M5 Ranged → M6 Gear & Skills → M7 Fish-Net.

Work on the current milestone. Don't pull later-milestone features forward, such as gear or networking, unless asked. Each milestone has explicit **"Done when"** criteria in `Implementation-Order.md`. Use them as acceptance tests. Deferred items (traversal, ComboExtension/Trigger skills, node graph editor, inventory UI, etc.) are out of scope.

## Dependencies

- Present: Input System 1.19, AI Navigation 2.0, Test Framework 1.6, URP, Kevin Iglesias Human Animations (`Assets/Kevin Iglesias/Human Animations`). Timeline is installed but not used by the controller.
- To add: **KCC** by Philippe St-Amand (M1), **Cinemachine 3** (M1), **Animation Rigging** (M2/M5), **Fish-Net** (M7, free Apache-2.0 version, which includes prediction).
- **KCC is under the Asset Store EULA.** Never push the KCC folder to a public repository; it is gitignored or kept in a private submodule from the first M1 commit. Keep it behind `ICharacterMotor`.
- Prefer open source. Don't add paid or closed packages (e.g. Animancer) or other netcode stacks (NGO, Netcode for Entities, Photon) without asking.
- Extend the existing `Assets/InputSystem_Actions.inputactions` rather than creating a parallel actions asset.

## Testing & verification

- **Unit tests** (Unity Test Framework) follow the form "given state + inputs → expected state". They cover the buffer, cancel rules, combo resolution, resources, poise and composition/conflicts. Sim code should be testable without a scene.
- **Determinism tests** run the same input log twice, and with rollback/replay, then compare state hashes.
- **Rollback torture mode** must report **zero divergences**. It runs every tick with a random rollback depth of 1–8 ticks. Every new state field must live in `WorldState`; hashing runs over raw struct bytes.
- Log every accepted or rejected transition with a reason for the debug overlay, e.g. `Rejected: stamina 12 < 20`.

## Conventions

- Express gameplay timing in **ticks at 60 Hz**, never seconds. Convert only at the edges (UI, tooling).
- Use data-driven `ScriptableObject` definitions for actions, movesets, skills and equipment. Use code hooks only for special cases.
- Editor tooling should be inspector-based with custom drawers and validators. The node-based graph editor is deferred.
- Tuning values (poise thresholds, impulse multipliers, perfect-dodge window, buffer expiry) are still open. Expose them as data, don't hard-code them.

## Changing the design

The docs are approved. If implementation shows a design problem, **don't silently diverge**. Raise it with the user. If a change is agreed, update the relevant `Design/` doc and add a row to `Decisions/Decision-Log.md` with the topic, decision, rejected alternatives and doc reference.
