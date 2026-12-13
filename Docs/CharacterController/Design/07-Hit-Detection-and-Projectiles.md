# 07 — Hit Detection & Projectiles

Two models: **melee** via deterministic swept shapes, **ranged** via hitscan/projectiles against per-bone colliders.

## Melee hit detection

- `Hitbox` windows (see 04) contain one or more primitive shapes (sphere, capsule, box) defined in **character space** (offset + rotation), optionally **keyframed** across the window (e.g. an arc for a sweeping slash).
- Each tick the shape is **swept from last tick's pose to this tick's pose** (capsule/sphere casts + overlap at the end pose) so fast swings cannot tunnel between ticks.
- Queries hit the **hurtbox layer**: one simple **capsule body hurtbox** per character.
- **Per-activation hit registry**: each target is hit at most once per hitbox window. Multi-hit hitboxes declare a re-hit interval in ticks.
- **Bone-path baking**: an editor tool samples a weapon bone's path from the clip and generates the keyframed shape, so hits match visuals without hand placement.
- Hits are queued and resolved in the Reactions step with a deterministic order (by entity id).

## Ranged hit detection

Per-bone colliders give accurate headshots/limb hits, but bones are only posed by the cosmetic Animator. Therefore:

**Client-side detection, server-side validation ("favour the shooter").**

1. Shooter's client raycasts/sweeps against the **per-bone colliders** it currently sees.
2. Client sends a hit claim `{ tick, target, bone/region, ray origin + direction, projectile id }`.
3. Server **rewinds the target's sim position** to that tick (lag compensation) and validates against a **coarse, deterministic hurtbox set** (head / torso / arms / legs capsules) posed from **baked per-action, per-tick data** + a tolerance margin.
4. Plausible claims are accepted; implausible claims are rejected.

Local prototype: raycast directly against bone colliders. The baked coarse regions are built alongside so the server path exists for M7.

### Hurtbox summary

| Hurtbox | Used by | Source |
|---|---|---|
| Body capsule | Melee | Sim (character capsule) |
| Per-bone colliders | Ranged (client detection) | Cosmetic rig (presenter) |
| Coarse baked regions (3–6 capsules) | Ranged (server validation) | Baked per action/tick |

## Projectile system

Projectiles are **simulated data**, not Unity rigidbodies.

```csharp
struct ProjectileState {
    uint Id; int OwnerId; ushort DefinitionId;
    float3 Position, Velocity;
    ushort TicksAlive; byte Bounces; byte Flags;
}
```

- Stepped in the same 60 Hz loop: gravity scale, drag, lifetime.
- Each tick: **sphere sweep** old → new position (no tunneling). Hits characters (via ranged hit rules) and world geometry.
- **Hitscan** = the same system with `speed = ∞` (zero-time sweep along the ray).
- **Bounce / roll** (grenades, thrown objects): deterministic reflection with restitution + friction, come to rest by rule.
- **Detonation** (timer, impact, rest) → emits an explosion `HitSource` (see 06).
- Storage: pooled struct array (Burst-friendly later). Visuals are pooled objects interpolated by the presenter.
- Networked (M7): owner client **predictively spawns** its projectile; the server spawns the authoritative one; matched by deterministic projectile id to prevent double hits and to correct mispredictions.

Only loose debris/props remain real Unity rigidbodies, and they never deal gameplay hits except via `HitSource`.

## Hit-stop

See 08 — hit-stop length is defined per `HitboxSpec` (e.g. light 3 ticks, heavy 8 ticks) with a global multiplier.
