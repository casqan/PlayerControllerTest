# 00 — Architecture Overview

## Core principle: Simulation vs. Presentation

Everything gameplay-relevant lives in a **deterministic, tick-based simulation core** written in plain C#. Everything the player *sees and hears* lives in a **presentation layer** that only reads simulation state.

```
            ┌──────────────────────── Input Sources ────────────────────────┐
            │  PlayerInputSource (Input System)     AIInputSource (behaviour)│
            └───────────────────────────────┬───────────────────────────────┘
                                            │  TickInput (struct, per tick)
                                            ▼
┌───────────────────────────── Simulation Core (pure C#) ─────────────────────────────┐
│  CharacterState (unmanaged structs)                                                  │
│                                                                                      │
│  Systems (stateless, run in fixed order each tick):                                  │
│   InputSystem → BufferSystem → ActionSystem/ComboResolver → ResourceSystem →         │
│   MovementModeSystem → VelocityComposer → Motor (ICharacterMotor/KCC) →              │
│   HitDetection → ProjectileSystem → ReactionSystem (poise/knockback) → EventEmitter  │
│                                                                                      │
│  Immutable data by ID: ActionDefinitions, Movesets (composed), SkillDefinitions …   │
└───────────────┬─────────────────────────────────────────────┬────────────────────────┘
                │ state (read-only) + interpolation alpha      │ SimEvents (tick, eventId)
                ▼                                              ▼
┌─────────────────────────── Presentation (MonoBehaviours) ───────────────────────────┐
│ CharacterPresenter: Playables graph, Animation Rigging IK, render interpolation,     │
│ VFX/SFX (deduplicated), camera (Cinemachine 3), death ragdoll, debug overlay         │
└──────────────────────────────────────────────────────────────────────────────────────┘
                ▲
                │ (later, M7)
┌───────────────┴──── Network Adapter (Fish-Net) ────┐
│ Replicate(TickInput) / Reconcile(CharacterState)   │
└────────────────────────────────────────────────────┘
```

## Rules every system must follow

1. **No Unity time.** Never read `Time.time`, `Time.deltaTime` or frame counts inside the sim. Use the tick index and the fixed `dt = 1/60`.
2. **No hidden state.** All mutable state lives in `CharacterState` (or world-level sim state). No caching in static fields or MonoBehaviours.
3. **No references in state.** State refers to data assets by integer ID/index, never by object reference.
4. **No Unity callbacks mutate state.** No `OnTriggerEnter`, `OnAnimatorMove`, animation events, or physics callbacks affecting gameplay.
5. **Side effects are events.** VFX, SFX, camera shake etc. are emitted as `SimEvent { tick, eventId, … }` and consumed by the presenter (deduplicated during replay).
6. **The Animator is cosmetic.** Gameplay never depends on bone positions computed by the Animator (exception: client-side ranged hit detection, validated by server — see 07).
7. **Same input → same output.** Bit-exact cross-platform determinism is *not* required; reconciliation corrects small float drift.

## Layer / assembly layout (planned)

| Assembly | Contents | Unity dependencies |
|---|---|---|
| `Game.Character.Sim` | State structs, systems, data definitions (runtime parts), interfaces (`ICharacterMotor`, `IInputSource`) | Minimal (`UnityEngine` math/physics queries only) |
| `Game.Character.Motor.KCC` | `ICharacterMotor` adapter for KCC | KCC |
| `Game.Character.Presentation` | Presenter, Playables graph, IK, VFX dispatch, camera | Animation, Cinemachine, Animation Rigging |
| `Game.Character.Input` | `PlayerInputSource`, rebinding, skill page resolution | Input System |
| `Game.Character.AI` | `AIInputSource`, behaviours | AI Navigation (path queries only) |
| `Game.Character.Gear` | Equipment, slots, skill items, moveset composer | — |
| `Game.Character.Debug` | Rollback torture mode, overlay, socketing panel | UI Toolkit/IMGUI |
| `Game.Character.Editor` | Timeline window, baking tools, drawers, validators | Editor only |
| `Game.Character.Net.FishNet` *(M7)* | Network adapter | Fish-Net |
| `Game.Character.Tests` | Unit + determinism tests | Test Framework |

The sim assembly must not reference Presentation, Input, Net or Editor assemblies.

## Per-tick order (authoritative)

1. Read `TickInput` for this tick (from input source or replay history).
2. Derive button edges (press/release/hold duration) from previous tick's bitmask.
3. **Buffer**: accept/replace/expire intent.
4. **Action**: advance current action by per-entity time scale (respecting hit-stop); evaluate cancel windows; if allowed, resolve buffered intent through combo graph and start new action; pay resource costs.
5. **Resources**: regen, cooldowns, per-tick drains.
6. **Movement mode**: locomotion velocity (if action allows), gravity, mode transitions.
7. **Velocity composition**: locomotion + action root motion + external velocity.
8. **Motor**: KCC collision resolution; prop shoving.
9. **Hit detection**: swept hitboxes → hit registry → queued hits.
10. **Projectiles**: step, sweep, bounce, detonate.
11. **Reactions**: apply queued hits/HitSource impulses → poise → Forced action / external velocity / hit-stop.
12. **Events**: emit SimEvents; snapshot state into ring buffer.

See the individual design docs for each step.
