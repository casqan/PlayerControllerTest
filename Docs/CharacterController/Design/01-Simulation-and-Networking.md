# 01 — Simulation & Networking Model

## Authority model

**Server-authoritative with client-side prediction and reconciliation.**

- The owning client simulates its own character immediately from local input (prediction).
- The server runs the same simulation from the client's inputs and is the source of truth.
- On mismatch the client restores the server state at the given tick and **replays** its buffered inputs to the present (reconciliation).
- Impulses from the world (explosions, HitSources) are decided by the server and arrive as tick-stamped events; the client rolls back and applies them.
- Remote characters are displayed interpolated (and optionally extrapolated) on other clients.

## Netcode-agnostic core

The sim is pure C# operating on structs. It is advanced via one entry point:

```csharp
void Simulate(ref CharacterState state, in TickInput input, in SimContext ctx); // ctx: tick, dt, world queries, data tables
```

No `MonoBehaviour`, no networking calls, no Unity time. A thin adapter connects it to a netcode library.

- **Prototype:** local-only `LocalTickRunner`.
- **Later (M7):** **Fish-Net** adapter (open source). `TickInput` maps to Fish-Net replicate data, `CharacterState` (or its network-relevant subset) to reconcile data.

## Tick rate

- **60 Hz** simulation tick (`dt = 1/60 s`).
- Action data is authored in **60 Hz ticks**. If servers ever need to run at 30 Hz, a conversion step maps authored ticks → runtime ticks; the editor flags windows shorter than 2 ticks as lossy.
- Rendering is decoupled: the presenter interpolates visual transforms between the last two simulated ticks.
- Physics: `Physics.simulationMode = Script`. The tick runner drives KCC manually (`KinematicCharacterSystem` manual simulation) and calls physics simulation explicitly where needed, so physics never steps on its own clock.

## State representation

All mutable sim state lives in **unmanaged structs**:

```csharp
struct CharacterState {
    MotorState      Motor;        // position, rotation, velocity, grounding (copied in/out of KCC)
    MovementState   Movement;     // active MovementMode id, jump count, air-dodge count, ...
    ActionState     Action;       // current action id, elapsed ticks (fixed-point for time scale), hit-stop ticks, flags
    BufferState     Buffer;       // buffered intent, expiry tick
    InputHistory    InputEdges;   // previous bitmask, hold counters per button
    ExternalVelocity External;    // knockback channel
    PoiseState      Poise;
    ResourceState   Resources;    // fixed-size pools + cooldown timers
    TargetingState  Targeting;    // soft target id, lock-on id
    TimeScaleState  TimeScale;    // per-entity time scale + modifiers (slow, haste, hit-stop)
    HitRegistry     Hits;         // per-activation already-hit target ids (fixed buffer)
    StatusFlags     Flags;        // JustPerfectDodged, Sprinting, Airborne, ...
}
```

- Fixed-size buffers, no managed collections, no object references. Data assets are referenced by **ID/index**.
- Logic lives in **stateless systems**: `ActionSystem.Tick(ref state, in input, in moveset, in ctx)`.
- Immutable data (action definitions, composed moveset) is never snapshotted.

## Snapshots & rollback

- Every tick the full `CharacterState` is copied into a **ring buffer** (size ≥ max expected rollback, e.g. 64 ticks ≈ 1 s).
- `TickInput` history is kept in a parallel ring buffer.
- Rollback = copy snapshot back + re-run `Simulate` for each recorded input up to the present.
- KCC's internal motor state is copied into/out of `MotorState` around every simulated tick so it is rewindable.

## Determinism expectations

- Plain `float` math. **No bit-exact cross-platform determinism required.**
- Required: same state + same input → same (or near-same) output on the same build. Small drift is corrected by reconciliation.
- Iteration order of anything that affects results must be explicit and stable (sort by entity id, never iterate `Dictionary`/`HashSet` for gameplay results).

## Event pipeline (rollback-safe side effects)

- Systems never spawn VFX/SFX directly. They emit `SimEvent { int Tick; uint EventId; SimEventType Type; payload }`.
- `EventId` is deterministic (derived from entity id + tick + per-tick counter).
- The presenter **deduplicates by (Tick, EventId)**: a replayed tick emitting the same event does nothing; an event that disappears after reconciliation is cancelled if still cancellable (e.g. a looping effect), otherwise ignored.

## Rollback torture mode (debug)

A toggle in the local prototype (off by default):

- Every N ticks: restore snapshot from K ticks ago, replay recorded inputs to present, compare **state hash** against the originally computed state.
- On mismatch: log tick, entity and **which sub-struct/field diverged**.
- Purpose: catch non-rollback-safe code the day it is written, long before Fish-Net integration.

Latency/jitter simulation is **not** built locally; Fish-Net's latency simulator is used once M7 starts.

## PvP rules flag

Some behaviours differ between PvE and PvP for fairness (perfect-dodge slow, victim hit-stop). These read a global `PvPRules` flag/context, never hard-coded checks scattered through systems.
