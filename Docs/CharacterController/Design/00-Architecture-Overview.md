# 00 — Architecture Overview

## Core principle: Simulation vs. Presentation

Everything gameplay-relevant lives in a **deterministic, tick-based simulation core** written in plain C#. Everything the player *sees and hears* lives in a **presentation layer** that only reads simulation state.

```
            ┌──────────────────────── Input Sources ────────────────────────┐
            │  PlayerInputSource (Input System)   AIInputSource (server-only)│
            └───────────────────────────────┬───────────────────────────────┘
                                            │  TickInput (+ SimCommands) per entity, per tick
                                            ▼
┌───────────────────────────── Simulation Core (pure C#) ─────────────────────────────┐
│  WorldState (one blittable block): CharacterState[], ProjectileState[], PropState[], │
│  pending HitSource queue, world counters                                             │
│                                                                                      │
│  SimulateWorld: each phase runs over ALL entities (sorted by entity id)              │
│  before the next phase starts:                                                       │
│   Input → Buffer → Targeting → Action/ComboResolver → Resources → MovementMode →     │
│   VelocityComposer → Motor (ICharacterMotor/KCC) → Soft separation → HitDetection →  │
│   Projectiles → Reactions (apply world queue) → Events + snapshot                    │
│                                                                                      │
│  Immutable baked data by stable ID: Actions, Movesets (composed), Skills, Items …   │
└───────────────┬─────────────────────────────────────────────┬────────────────────────┘
                │ state (read-only) + interpolation alpha      │ SimEvents (per-tick sets)
                ▼                                              ▼
┌─────────────────────────── Presentation (MonoBehaviours) ───────────────────────────┐
│ CharacterPresenter: Playables graph, Animation Rigging IK, render interpolation,     │
│ VFX/SFX (event-set diffing), camera (Cinemachine 3), cosmetic props, death ragdoll,  │
│ debug overlay                                                                        │
└──────────────────────────────────────────────────────────────────────────────────────┘
                ▲
                │ (later, M7)
┌───────────────┴──── Network Adapter (Fish-Net) ──────────────────────────┐
│ Replicate(TickInput + SimCommands) / Reconcile(full own CharacterState)  │
│ Remote entities: presentation subset, snapshot-interpolated              │
└──────────────────────────────────────────────────────────────────────────┘
```

## Rules every system must follow

1. **No Unity time.** Never read `Time.time`, `Time.deltaTime` or frame counts inside the sim. Use the tick index and the fixed `dt = 1/60`.
2. **No hidden state.** All mutable state lives in `WorldState` (which contains every `CharacterState`). No caching in static fields or MonoBehaviours. Data that is not in `WorldState` is either immutable baked data or outside the sim (AI, presentation, cosmetic props).
3. **No references in state.** State refers to data assets by **stable integer ID** (see 01 — Data IDs), never by object reference.
4. **No Unity callbacks mutate state.** No `OnTriggerEnter`, `OnAnimatorMove`, animation events, or physics callbacks affecting gameplay.
5. **Side effects are events.** VFX, SFX, camera shake etc. are emitted as `SimEvent`s with a content-derived `EventId` and consumed by the presenter, which diffs per-tick event sets after replays (see 01).
6. **The Animator is cosmetic.** Gameplay never depends on bone positions computed by the Animator. The only exception is the client-side ranged hit *claim* (see 07), which the server validates against baked coarse regions. Inside the sim, projectiles hit baked regions or the body capsule.
7. **Same input → same output.** Bit-exact cross-platform determinism is *not* required; reconciliation corrects small float drift (see 01 — reconcile tolerance).
8. **Cross-entity effects go through the world queue.** A system never writes another entity's state directly. Hits, HitSources, debuffs on attackers and victim hit-stop are pushed to the world queue and applied by the Reactions phase in entity-id order.

## Layer / assembly layout (planned)

| Assembly | Contents | Unity dependencies |
|---|---|---|
| `Game.Character.Sim` | State structs, systems, baked runtime data tables, interfaces (`ICharacterMotor`, `IInputSource`) | Minimal (`UnityEngine` math/physics queries only) |
| `Game.Character.Motor.KCC` | `ICharacterMotor` adapter for KCC | Sim, KCC |
| `Game.Character.Presentation` | Presenter, Playables graph, IK, VFX dispatch, camera, cosmetic props | Sim, Animation, Cinemachine, Animation Rigging |
| `Game.Character.Input` | `PlayerInputSource`, rebinding, skill page resolution | Sim, Input System |
| `Game.Character.AI` | `AIInputSource`, behaviours (outside the sim, server-only) | Sim, AI Navigation (path queries only) |
| `Game.Character.Gear` | Equipment, slots, skill items, moveset composer | Sim |
| `Game.Character.Debug` | Rollback torture mode, overlay, socketing panel | Sim, UI Toolkit/IMGUI |
| `Game.Character.Editor` | Timeline window, baking tools, ID registry tool, drawers, validators | Editor only |
| `Game.Character.Net.FishNet` *(M7)* | Network adapter | Sim, Fish-Net |
| `Game.Character.Tests` | Unit + determinism tests | Test Framework |

The sim assembly must not reference Presentation, Input, Net or Editor assemblies.

## Per-tick order (authoritative)

The entry point is `SimulateWorld(ref WorldState world, in TickInputs inputs, in SimContext ctx)`. Each step below is a **phase**: it runs for **every entity in ascending entity-id order** before the next phase starts. Per-entity systems inside a phase are stateless and operate on `ref CharacterState`.

1. **Input**: read `TickInput` and `SimCommand`s for this tick (from input source or replay history); apply accepted commands (e.g. equip change, see 11).
2. **Edges**: derive button edges (press / release / hold duration, intra-tick taps) from the previous tick's bitmask; create tap/hold intents (see 02, 04).
3. **Buffer**: accept / replace / expire the intent.
4. **Targeting**: refresh soft target, lock-on validity and target switching (see 09).
5. **Action**: advance the current action by the entity's time scale; fire windows crossed this tick (catch-up for skipped action ticks); if a cancel window allows it, resolve the buffered intent through the combo graph (requirements are part of matching) and start the new action; pay `OnStart` costs.
6. **Resources**: regen, cooldowns, per-tick drains.
7. **Movement mode**: locomotion velocity (if the action allows), mode transitions, gravity scale for this tick.
8. **Velocity composition**: locomotion × weight + action motion + planar external velocity + vertical velocity (gravity applied exactly once here, see 03).
9. **Motor**: KCC collision resolution against **static geometry and sim-owned kinematic props only**.
10. **Soft separation**: overlapping character capsules are pushed apart symmetrically, weighted by mass class (see 03).
11. **Hit detection**: swept hitboxes → hit registry → hits pushed to the world queue; perfect-defense overlaps detected.
12. **Projectiles**: step, sweep, bounce, detonate; hits and explosion HitSources pushed to the world queue.
13. **Reactions**: apply the world queue in (target entity id, source entity id, source sequence) order → health / poise → Forced action, external / vertical velocity, pending impulse, hit-stop, status effects; consume motor wall/ground impacts (see 06).
14. **Events + snapshot**: finalise this tick's `SimEvent` set; copy `WorldState` into the ring buffer; hash.

See the individual design docs for each step.
