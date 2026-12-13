# 03 — Motor & Movement

## Motor (collision layer)

**Kinematic Character Controller (KCC) by Philippe St-Amand**, used only for collision resolution (sweeps, slopes, steps, ledges, ground snapping, moving platforms, depenetration).

- Licensed under the Unity Asset Store EULA (free, source included, not OSI open source). Acceptable: the project repository is private and source is not redistributed. The KCC folder is **gitignored or kept in a private submodule from the first M1 commit** (see 15).
- Isolated behind an interface so it can be replaced (e.g. OpenKCC or a custom collide-and-slide) without touching gameplay code:

```csharp
interface ICharacterMotor {
    void Move(ref MotorState state, float3 desiredVelocity, quaternion desiredRotation, float dt, ref MotorHits hits);
}
```

- KCC runs in **manual simulation** mode, stepped by the tick runner, never by its own update loop.
- `MotorState` mirrors KCC's **full** motor state (`GetState()`): position, rotation, base velocity, grounding report, last-iteration-found-ground, must-unground timer and attached rigidbody. The attached rigidbody is stored as a **mover entity id**; moving platforms are sim-owned kinematic props in `WorldState.Props`. It is copied in/out around each tick (rollback-safe).
- KCC collides only with **static geometry and sim-owned kinematic props** (see 01 — Physics world under rollback). Dynamic rigidbody props and other characters are on layers KCC ignores.
- The **sim decides velocity and rotation**; KCC only resolves where the capsule ends up. `MotorHits` (wall and ground impacts) is stored for the Reactions phase (see 06).

## Velocity composition

Final desired velocity each tick:

```
planar   = locomotionVelocity * LocomotionWeight
         + actionMotion           (code curve or baked root motion, see 13/04)
         + externalVelocity       (planar knockback channel, see 06)

vertical = VerticalVelocity       (MotorState; single owner of vertical motion)
VerticalVelocity += gravity * GravityScale * dt   (applied exactly once, here)

velocity = planar + up * vertical
```

- **`GravityScale`** is resolved each tick: the movement mode supplies the default, the current action may override it (air-combo hover), and the current reaction may override it (juggle reactions use low gravity).
- Impulses never add to gravity: an impulse's vertical component **sets** `VerticalVelocity` (see 06), so juggle heights stay consistent.
- **Jump and launch** set `UngroundTicks` in `MotorState`; while it is non-zero the adapter calls KCC's `ForceUnground`, so ground snapping cannot glue a launch to the floor.
- An action declares how much locomotion it allows (e.g. attacks: 0, aiming walk: 0.5) and whether it allows rotation steering.
- **Ledges and lunges** (per action, enforced by the velocity composer):
  - `StopAtLedge` (default **true** for grounded actions): action motion stops at a ledge instead of carrying the character off.
  - `StopOnTargetContact`: a lunge stops at the target's capsule radius plus a margin.

## Movement modes (pluggable)

Locomotion is a set of pluggable `MovementMode`s. Exactly one is active; the action system can query and request mode changes.

```csharp
interface IMovementMode {
    MovementModeId Id { get; }
    void Tick(ref CharacterState s, in TickInput i, in SimContext ctx, out float3 planarVelocity, out float gravityScale);
    bool CanEnter(in CharacterState s);
}
```

### Prototype scope

**Core**
- Walk / run (analog speed from stick magnitude)
- **Sprint**: entered by **holding `Dodge` after a dodge** (Hold intent, see 02). A movement mode with a per-tick stamina drain (see 10); the drain lands in M3 together with resources, so M1 sprint is free.
- **Jump** with variable height (hold to jump higher, release cuts upward velocity)
- Falling, landing (landing recovery for long falls)
- Slopes / steps (KCC)
- **Ground dodge** (directional, i-frames — implemented as an Evade-tier action, see 04)

**Action+ (NieR-like air game)**
- **Double jump**
- **Air dodge / air dash** (limited count per airtime)
- **Air combo state**: reduced `GravityScale` / hover while performing air attacks
- **Launch & juggle** support: being airborne from impulses, re-launch, air recovery

### Deferred (Traversal)

Glide, free climbing, grapple, wall-run, vault/mantle. These plug in as new `MovementMode`s without changing the action-system architecture.

## Character vs character: soft separation

Characters **do not block each other** in KCC. After the Motor phase, a **soft-separation phase** finds overlapping character capsules and pushes each pair apart:

- Pairs are processed in (lower id, higher id) order; the push is symmetric and split by **mass class** (bosses barely move, light enemies move most).
- Separation is planar and capped per tick, so it never launches anyone.
- The result goes through the same static-world collision clamp, so separation cannot push a character into a wall.

This removes any dependency on the order in which characters moved, and replay never needs to restore other characters' colliders.

## Character → props

Dynamic rigidbody props react to characters **only in presentation**: the presenter moves a kinematic proxy capsule along the rendered character, and that proxy shoves cosmetic rigidbodies. The sim knows nothing about dynamic props, so there is **no sim-side mass penalty**. Props never affect the character through contact — only through `HitSource` (see 06).
