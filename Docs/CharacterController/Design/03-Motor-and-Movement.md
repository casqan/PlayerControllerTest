# 03 — Motor & Movement

## Motor (collision layer)

**Kinematic Character Controller (KCC) by Philippe St-Amand**, used only for collision resolution (sweeps, slopes, steps, ledges, ground snapping, moving platforms, depenetration).

- Licensed under the Unity Asset Store EULA (free, source included, not OSI open source). Acceptable: the project repository is private and source is not redistributed.
- Isolated behind an interface so it can be replaced (e.g. OpenKCC or a custom collide-and-slide) without touching gameplay code:

```csharp
interface ICharacterMotor {
    void Move(ref MotorState state, float3 desiredVelocity, quaternion desiredRotation, float dt, ref MotorHits hits);
}
```

- KCC runs in **manual simulation** mode, stepped by the tick runner, never by its own update loop.
- KCC motor state is copied in/out of `MotorState` around each tick (rollback-safe).
- The **sim decides velocity and rotation**; KCC only resolves where the capsule ends up.

## Velocity composition

Final desired velocity each tick:

```
velocity = locomotionVelocity * action.LocomotionWeight
         + actionMotion           (baked root motion or code curve, see 13/04)
         + externalVelocity       (knockback channel, see 06)
         + gravity (per movement mode)
```

An action declares how much locomotion it allows (e.g. attacks: 0, aiming walk: 0.5) and whether it allows rotation steering.

## Movement modes (pluggable)

Locomotion is a set of pluggable `MovementMode`s. Exactly one is active; the action system can query and request mode changes.

```csharp
interface IMovementMode {
    MovementModeId Id { get; }
    void Tick(ref CharacterState s, in TickInput i, in SimContext ctx, out float3 velocity);
    bool CanEnter(in CharacterState s);
}
```

### Prototype scope

**Core**
- Walk / run (analog speed from stick magnitude), **sprint** (stamina drain, see 10)
- **Jump** with variable height (hold to jump higher, release cuts upward velocity)
- Falling, landing (landing recovery for long falls)
- Slopes / steps (KCC)
- **Ground dodge** (directional, i-frames — implemented as an Evade-tier action, see 04)

**Action+ (NieR-like air game)**
- **Double jump**
- **Air dodge / air dash** (limited count per airtime)
- **Air combo state**: reduced gravity / hover while performing air attacks
- **Launch & juggle** support: being airborne from external velocity, re-launch, air recovery

### Deferred (Traversal)

Glide, free climbing, grapple, wall-run, vault/mantle. These plug in as new `MovementMode`s without changing the action-system architecture.

## Rigidbody prop shoving

Character → props: **kinematic shove** (KCC kinematic rigidbody interaction). The character is not physically blocked by light dynamic props. A small **faked mass penalty** (deterministic, computed by the sim from the prop's mass) slows the character slightly when pushing heavy props. Props never affect the character through contact — only through `HitSource` (see 06).
