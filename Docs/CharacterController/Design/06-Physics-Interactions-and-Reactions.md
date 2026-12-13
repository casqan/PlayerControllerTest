# 06 — Physics Interactions & Hit Reactions

Design goal: characters feel physically affected by explosions and heavy hits, while staying **predictable, rollback-safe and fun**. Player agency wins over realism.

## External velocity channel

Every impulse becomes velocity in a dedicated channel, separate from locomotion and action motion:

```
Δv = impulse / mass * reactionImpulseMultiplier * armorImpulseScale
```

- Direction comes from the source (blast centre → character, attacker forward, projectile velocity, …).
- Decays via **ground friction** when grounded and **air drag** when airborne; gravity applies when airborne (ballistic launches).
- Composed into final velocity by the motor step (see 03).
- Tunables: character `Mass`, per-reaction impulse multipliers, friction/drag curves, max external speed.

## Poise and reaction tiers

Each hit carries **poise damage** in addition to its impulse. Characters have a regenerating **poise** value (with regen delay).

Reaction chosen from poise state + impulse magnitude:

| Reaction | Effect | Interrupts action? |
|---|---|---|
| `None` | Absorbed by armor / poise. Still receives scaled impulse. | No |
| `Flinch` | Upper-body additive/masked reaction only (cosmetic). | No |
| `Stagger` | Short Forced action. | Yes |
| `Knockback` | Forced action + horizontal slide. | Yes |
| `Launch` | Forced action, airborne (juggle-able). | Yes |
| `Knockdown` | Forced action on ground → Get-up action with recovery and a **dodge-out cancel window**. | Yes |
| `Death` | Forced; presenter swaps to cosmetic ragdoll (see 13). | Yes |

- Reactions are **`Forced`-tier actions** with their own timelines (and cancel windows, e.g. air recovery, dodge-out of knockdown).
- `SuperArmor` windows add poise / scale impulses: a heavy swing can still get nudged without interruption.
- `Invulnerable` windows ignore the hit entirely (no impulse, no poise damage).

## HitSource — the only way the world affects a character

Anything that pushes or hurts a character does so through a `HitSource`:

- Melee hitboxes, projectiles, explosions, hazards, rolling boulders, thrown props.
- `HitSource` data: damage, poise damage, impulse (directional or radial with falloff), hit-stop, reaction override, owner/team.
- **Explosions**: radial impulse with distance falloff, line-of-sight optional, affects self and others.
- Dynamic props (barrels, boulders) only produce a `HitSource` when flagged and above a speed threshold. Ordinary contact/slow bumps are pure collision (KCC blocks) — **no momentum transfer**.
- Networked: HitSource impulses are **decided by the server** and delivered as tick-stamped events; the client rolls back and applies them.

## Character → props

Kinematic shove with a faked, deterministic mass penalty (see 03). Props themselves are server-owned and interpolated on clients (M7); in the local prototype they are regular Unity rigidbodies.

## Explosive barrel (prototype content)

Dynamic rigidbody prop with health; when destroyed emits a radial `HitSource` (also pushes other props with Unity `AddExplosionForce`, cosmetic for props).
