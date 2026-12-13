# 01 — Simulation & Networking Model

## Authority model

**Server-authoritative with client-side prediction and reconciliation.**

- The owning client simulates **its own character and its own projectiles** immediately from local input (prediction).
- The server runs the same simulation for all entities from the clients' inputs and is the source of truth.
- On mismatch the client restores the server state at the given tick and **replays** its buffered inputs to the present (reconciliation).
- Remote players and NPCs are **not predicted** on clients. They are snapshot-interpolated proxies driven by the presentation subset (see Wire format). Their reactions to the local player's hits arrive through snapshots.
- NPC AI runs **only on the server**, outside the sim (see 12).

### Melee and cross-entity hits: favour the attacker

- The attacking client predicts **its own side** of a hit against targets as it sees them (interpolated): attacker hit-stop, energy gain, hit VFX.
- Each hit claim carries the **view tick** (tick + interpolation alpha) at which the client saw the target.
- The server rewinds targets to that view tick (from its world snapshot ring), capped at **200 ms**, validates the hit, and applies the victim's effects (damage, poise, reaction, impulse) **at the current server tick**. The server never re-simulates the past for a validated claim.
- Perfect-defense checks (08) are rewound the other way: the attacker's hitboxes are rewound to the defender's view tick.
- The same model covers ranged claims (07).

## Netcode-agnostic core

The sim is pure C# operating on structs. It is advanced via one entry point:

```csharp
void SimulateWorld(ref WorldState world, in TickInputs inputs, in SimContext ctx);
// inputs: TickInput + SimCommands per entity for this tick
// ctx:    tick, dt, static-world queries, baked data tables, PvPRules
```

Inside, each step of the per-tick order (00) runs as a **phase over all entities in entity-id order**. Per-entity systems keep the signature `System.Tick(ref CharacterState s, in TickInput i, in SimContext ctx)`. A per-character `Simulate` exists only as a test helper for single-entity unit tests.

No `MonoBehaviour`, no networking calls, no Unity time. A thin adapter connects it to a netcode library.

- **Prototype:** local-only `LocalTickRunner`.
- **Later (M7):** **Fish-Net** adapter (open source). `TickInput` + `SimCommand`s map to Fish-Net replicate data, the **full** own `CharacterState` to reconcile data.

## Tick rate

- **60 Hz** simulation tick (`dt = 1/60 s`).
- Action data is authored in **60 Hz ticks**. If servers ever need to run at 30 Hz, a conversion step maps authored ticks → runtime ticks; the editor flags windows shorter than 2 ticks as lossy.
- Rendering is decoupled: the presenter interpolates visual transforms between the last two simulated ticks.
- Physics: `Physics.simulationMode = Script`. The tick runner drives KCC manually (`KinematicCharacterSystem` manual simulation). PhysX is used by the sim **only as a query engine** against static geometry and sim-owned kinematic props (see Physics world under rollback); `Physics.Simulate` is only called for cosmetic props, outside the sim.

## State representation

All mutable sim state lives in one **blittable `WorldState`** block:

```csharp
struct WorldState {
    int                  Tick;
    CharacterState[MaxCharacters] Characters;   // fixed capacity, slot = entity id order
    ProjectileState[MaxProjectiles] Projectiles; // + free-list head
    PropState[MaxProps]  Props;                 // sim-owned props: barrels, movers (health, pose, flags)
    PendingHitQueue      Pending;               // cross-entity effects queued this tick
    uint                 NextProjectileId;
}

struct CharacterState {
    int             EntityId; byte Team; byte MassClass;
    MotorState      Motor;        // position, rotation, prev pose, planar velocity, VerticalVelocity,
                                  // grounding report, UngroundTicks, attached mover entity id (mirrors KCC state)
    MovementState   Movement;     // active MovementMode id, jump count, air-dodge count, GravityScale
    ActionState     Action;       // current action id, ElapsedTicks (16.16 fixed-point), last fired action tick,
                                  // ComboMemoryActionId + expiry, flags
    BufferState     Buffer;       // buffered intent (type, button, stick, camera yaw), expiry in scaled action ticks
    InputHistory    InputEdges;   // previous bitmask, hold counters, pending tap/hold resolution per button
    ExternalVelocity External;    // planar knockback channel
    ReactionState   Reaction;     // PendingImpulse (applied when hit-stop ends), current reaction tier
    PoiseState      Poise;
    ResourceState   Resources;    // Health, Stamina, Energy pools + cooldown timers
    TargetingState  Targeting;    // soft target id, lock-on id, lastHitTarget id
    TimeScaleState  TimeScale;    // hit-stop ticks + modifiers (slow, haste, action-speed passives) — single source of hit-stop
    StatusEffects   Status;       // fixed buffer of timed effects; each entry declares its clock (see 08):
                                  // slow debuff, self-buff → world ticks; JustPerfectDodged → scaled action ticks
    HitRegistry     Hits;         // per-Hitbox-window registry: 16 × (target id, last hit action tick)
    EquipmentState  Equipment;    // ComposedMovesetId (hash), equipped item ids, last combat tick
    StatusFlags     Flags;        // Sprinting, Airborne, LockedOn, Aiming, ...
}
```

- Fixed-size buffers, no managed collections, no object references. Data assets are referenced by **stable ID** (below).
- Logic lives in **stateless systems**: `ActionSystem.Tick(ref state, in input, in moveset, in ctx)`.
- Immutable data (baked action tables, composed movesets) is never snapshotted.
- **AI state is not sim state** (see 12); its outputs are recorded as `TickInput`.

## Data IDs and baked data

- Every data asset (`ActionDefinition`, `MovesetDefinition`, `SkillDefinition`, item templates, `HitboxSpec`, projectile definitions) gets an **authored, stable integer ID** from a registry asset (asset GUID → int). IDs are assigned by an editor tool, **never reused**, and never derived from build or asset order.
- The registry plus baked tables produce a **content hash**. Client and server compare it on connect and refuse mismatches.
- **Composed moveset IDs** are a deterministic hash of the equipped item and socketed skill IDs (see 11).
- At load, ScriptableObjects are **baked into immutable blittable tables**. The sim reads only these tables, never the SOs, so runtime or play-mode edits to an SO cannot act as hidden state on one peer.

## Physics world under rollback

- KCC collides only with **static level geometry** and **sim-owned kinematic props** (barrels, movers) whose poses live in `WorldState.Props` and are restored before replay.
- **Characters do not block each other in KCC**; the soft-separation phase resolves overlaps (see 03).
- **Dynamic rigidbody props** sit on a layer the sim never queries. They react to characters only in presentation, driven by rendered character proxies and `SimEvent`s (see 06). They are never rolled back and can never affect gameplay.
- Consequence: replaying a tick never needs `SyncTransforms` for dynamic bodies, and nothing is pushed twice.

## Snapshots & rollback

- Rollback is per **world tick**. Every tick the whole `WorldState` is copied into a **ring buffer**. Its size is derived from the maximum supported RTT + interpolation delay + rewind cap; **64 ticks (~1 s)** covers it.
- `TickInputs` history is kept in a parallel ring buffer.
- Rollback = copy snapshot back + re-run `SimulateWorld` for each recorded tick up to the present.
- KCC's internal motor state is copied into/out of `MotorState` around every simulated tick. `MotorState` mirrors KCC's full `GetState()`; the attached rigidbody is mapped to a mover **entity id**.
- **State hashing runs over raw struct bytes** (padding zeroed), so a new field cannot be left out of the hash.

### Rollback budget

- On reconcile, a client re-simulates only **its own character and its own projectiles**, at most **16 ticks per frame**. Beyond that it hard-snaps to the server state.
- Server budget: **100 active combatants per zone** at 60 Hz within **5 ms of sim per tick** (~50 µs per character including KCC). Measured by the M4 stress scene.

## Determinism expectations

- Plain `float` math. **No bit-exact cross-platform determinism required.**
- Required: same state + same input → same (or near-same) output on the same build. Small drift is corrected by reconciliation.
- **Reconcile tolerance**: reconcile only on mismatch: position epsilon **1 cm**; discrete fields (action id, ticks, flags, resources, intents) must match exactly.
- Iteration order of anything that affects results must be explicit and stable (sort by entity id, never iterate `Dictionary`/`HashSet` for gameplay results).

## Wire format

| Recipient | Data |
|---|---|
| Owner | **Full own `CharacterState`**, delta-compressed. Reconciling a partial state would break replay, so no subset reconcile. |
| Others | **Presentation subset** per remote entity: position, yaw, action id, action tick, reaction tier, HP fraction, time scale (~24 bytes). |

Target: **≤ 64 kbps per client** with 20 visible combatants. Interest management uses Fish-Net observers (free) in M7.

## Event pipeline (rollback-safe side effects)

- Systems never spawn VFX/SFX directly. They emit `SimEvent { int Tick; uint EventId; SimEventType Type; payload }`.
- `EventId` is **content-derived**: `hash(entityId, tick, eventType, sourceActionId, windowIndex)`. Projectile and explosion events use the projectile's owner entity and projectile id. No ordinal counter, so a different event after a replay can never reuse a stale event's id.
- The presenter keeps the **event set per tick** for the whole rollback window. After a replay it **diffs** the old set against the new one: events still present do nothing, new events play, and vanished events are cancelled if still cancellable (looping effects), otherwise ignored.

## Rollback torture mode (debug)

A toggle in the local prototype (off by default):

- **Every tick**: restore the world snapshot from K ticks ago, with K random in **1–8** (seeded, reproducible), replay recorded inputs to the present, and compare the **state hash** against the originally computed state.
- On mismatch: log tick, entity and **which sub-struct/field diverged**.
- Purpose: catch non-rollback-safe code the day it is written, long before Fish-Net integration.

Latency/jitter simulation is **not** built locally; Fish-Net's latency simulator is used once M7 starts.

## PvP rules

Some behaviours differ between PvE and PvP for fairness (perfect-dodge slow, victim hit-stop, friendly fire). They are resolved **per hit** by `PvPRules.Resolve(attacker, victim)` from the pair's teams and zone rules, never from one global flag and never as scattered ad-hoc checks.
