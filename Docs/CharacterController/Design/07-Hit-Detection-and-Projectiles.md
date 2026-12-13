# 07 — Hit Detection & Projectiles

Two models: **melee** via deterministic swept shapes, **ranged** via sim-stepped projectiles against baked coarse regions, with client hit claims against per-bone colliders for precision.

## Melee hit detection

- `Hitbox` windows (see 04) contain one or more primitive shapes (sphere, capsule, box) defined in **character space** (offset + rotation), optionally **keyframed** across the window (e.g. an arc for a sweeping slash).
- Each tick the shape is **swept from last tick's pose to this tick's pose** (capsule/sphere casts + overlap at the end pose) so fast swings cannot tunnel between ticks. The previous pose comes from `MotorState`'s previous position/rotation and the last fired action tick.
- Queries hit the **hurtbox layer**: one simple **capsule body hurtbox** per character.
- **Per-window hit registry**: each target is hit at most once per **Hitbox window**; the registry is reset when a Hitbox window opens. Multi-hit hitboxes declare a re-hit interval in the attacker's **scaled action ticks**. Capacity: **16 entries** of (target id, last hit action tick). On overflow, the extra target is **not hit**.
- **Bone-path baking**: an editor tool samples a weapon bone's path from the clip and generates the keyframed shape, so hits match visuals without hand placement.
- Hits are pushed to the world queue and resolved in the Reactions phase in deterministic order (see 00).

### Networked melee

Favour the attacker (see 01): the client predicts its own side of the hit (hit-stop, energy, VFX) against interpolated targets and sends a claim with its **view tick**. The server rewinds targets (cap 200 ms), validates, and applies victim effects at the current tick.

## Ranged hit detection

Per-bone colliders give accurate headshots/limb hits, but bones are only posed by the cosmetic Animator. Therefore **two paths** exist, and the sim only ever uses the first:

1. **In the sim** (server, prediction, replay): projectiles and hitscan sweep against the **coarse baked regions** (head / torso / arms / legs capsules, posed from baked per-action, per-tick data) or the body capsule. This is deterministic and replayable.
2. **Client claim** ("favour the shooter"): the shooter's client raycasts/sweeps against the **per-bone colliders** it currently sees and sends a claim `{ viewTick (tick + alpha), target, bone/region, ray origin + direction, projectile id }`. The server rewinds the target to the view tick (cap 200 ms), validates against the coarse regions + a tolerance margin, and applies accepted effects at the current tick.

Local prototype: the claim path runs locally against bone colliders; the coarse regions are built alongside so the server path exists for M7.

### Hurtbox summary

| Hurtbox | Used by | Source |
|---|---|---|
| Body capsule | Melee; projectile fallback | Sim (character capsule) |
| Coarse baked regions (3–6 capsules) | Projectiles/hitscan in the sim; claim validation | Baked per action/tick |
| Per-bone colliders | Client hit claims only | Cosmetic rig (presenter) |

## Projectile system

Projectiles are **simulated data in `WorldState`**, not Unity rigidbodies.

```csharp
struct ProjectileState {
    uint Id; int OwnerId; ushort DefinitionId;
    float3 Position, Velocity;
    ushort TicksAlive; byte Bounces; byte Flags;   // Flags: Hitscan, ...
}
```

- Stepped in the same 60 Hz loop: gravity scale, drag, lifetime.
- Each tick: **sphere sweep** old → new position (no tunneling) against static geometry, sim props and character coarse regions / capsules.
- **Hitscan** is a projectile with the **`Hitscan` flag and a max range**: one zero-time sweep along the ray on its spawn tick. It never uses an infinite velocity, so no Inf/NaN can enter state or hashes.
- **Bounce / roll** (grenades, thrown objects): deterministic reflection with restitution + friction, come to rest by rule.
- **Detonation** (timer, impact, rest) → pushes an explosion `HitSource` to the world queue (see 06).
- Storage: fixed-capacity struct array + free-list in `WorldState` (snapshotted and hashed; Burst-friendly later). Visuals are pooled objects interpolated by the presenter.
- Networked (M7): owner client **predictively spawns** its projectile; the server spawns the authoritative one; matched by deterministic projectile id to prevent double hits and to correct mispredictions.

## Hit-stop

See 08 — hit-stop length is defined per `HitboxSpec` (e.g. light 3 ticks, heavy 8 ticks) with a global multiplier.
