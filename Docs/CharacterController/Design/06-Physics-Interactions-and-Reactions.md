# 06 — Physics Interactions & Hit Reactions

Design goal: characters feel physically affected by explosions and heavy hits, while staying **predictable, rollback-safe and fun**. Player agency wins over realism.

## Impulses: planar channel + vertical velocity

Every impulse is split:

```
Δv = impulse / mass * reactionImpulseMultiplier * armorImpulseScale

externalVelocity  += planar(Δv)          // dedicated planar knockback channel
VerticalVelocity   = vertical(Δv)        // SETS the motor's vertical velocity (if non-zero)
```

- Direction comes from the source (blast centre → character, attacker forward, projectile velocity, …).
- The planar channel decays via **ground friction** when grounded and **air drag** when airborne. It never contains gravity.
- The vertical component **sets** `MotorState.VerticalVelocity` instead of adding to it, so juggle heights are consistent regardless of current fall speed. Gravity is applied once, by velocity composition (see 03), scaled by the reaction's `GravityScale` (juggle reactions use low gravity).
- A launch also sets `UngroundTicks` so ground snapping cannot cancel it.
- If the victim is in hit-stop, the impulse is stored in `ReactionState.PendingImpulse` and applied on the tick the freeze ends (see 08).
- Tunables: character `Mass`, per-reaction impulse multipliers, friction/drag curves, max external speed.

## Health, poise and reaction tiers

Each hit carries **damage** and **poise damage** in addition to its impulse. Characters have **Health** (a `ResourceState` pool, see 10) and a regenerating **poise** value (with regen delay).

Reaction chosen from poise state + impulse magnitude:

| Reaction | Effect | Interrupts action? |
|---|---|---|
| `None` | Absorbed by armor / poise. Still receives scaled impulse. | No |
| `Flinch` | Upper-body additive/masked reaction only — **cosmetic presenter layer, not a sim action**. | No |
| `Stagger` | Short Forced action. | Yes |
| `Knockback` | Forced action + horizontal slide. | Yes |
| `Launch` | Forced action, airborne (juggle-able). | Yes |
| `Knockdown` | Forced action on ground → Get-up action with recovery and a **dodge-out cancel window**. | Yes |
| `Death` | Health reaches 0. Forced; presenter swaps to cosmetic ragdoll (see 13). | Yes |

- Reactions other than Flinch are **`Forced`-tier actions** with their own timelines. Their `Cancel` allow-lists (e.g. air recovery, dodge-out of knockdown) are authoritative (see 04).
- `SuperArmor` windows add poise / scale impulses: a heavy swing can still get nudged without interruption. If poise **breaks**, the Forced reaction goes through.
- `Invulnerable` windows ignore the hit entirely: no damage, no impulse, no poise damage.
- `Death` ignores SuperArmor but respects Invulnerable.

## Wall and ground impacts

Each reaction declares what happens when the Motor reports an impact (`MotorHits`) while it is active. The Reactions phase consumes the impacts:

| Field | Options |
|---|---|
| `OnWallImpact` | `Stop` (zero the planar channel) · `Reflect(coefficient)` (wall bounce) · `ForcedAction(id)` (e.g. wall splat) |
| `OnGroundImpact` | `Stop` · `Reflect(coefficient)` (ground bounce) · `ForcedAction(id)` (e.g. Launch → Knockdown on landing) |

This gives wall bounce, ground bounce and launch-to-knockdown as data.

## HitSource — the only way the world affects a character

Anything that pushes or hurts a character does so through a `HitSource`:

- Melee hitboxes, projectiles, explosions, hazards, rolling boulders, thrown props.
- `HitSource` data: damage, poise damage, impulse (directional or radial with falloff), hit-stop, reaction override, owner entity id/team, flags (`AffectsSelf`, …).
- **Who can be hit** is decided per hit by `PvPRules.Resolve(attacker, victim)` (team / friendly-fire matrix, zone rules; see 01). Self-damage applies only to HitSources flagged **`AffectsSelf`** (e.g. explosions).
- **Explosions**: radial impulse with distance falloff, optional line of sight (queried against static geometry only), `AffectsSelf`.
- HitSources are pushed to the **world queue** and applied by the Reactions phase in deterministic order (see 00).
- Networked: HitSources are produced by the server sim; clients see their effects on remote entities through snapshots, and on their own character through reconciliation (see 01).

## Props

There are two kinds of props:

| Kind | Examples | Lives in | Affects gameplay |
|---|---|---|---|
| **Sim props** | Explosive barrels, moving platforms, hazards | `WorldState.Props` (health, pose, flags); kinematic/static collider restored on rollback | Yes — only via `HitSource` |
| **Cosmetic props** | Crates, debris, loose objects | Unity rigidbodies on a layer the sim never queries | Never |

- Characters shove cosmetic props through a presenter-side kinematic proxy (see 03). Cosmetic props are never rolled back.
- A rolling boulder or thrown object that should hurt is a **sim prop or a projectile**, never a cosmetic rigidbody.

## Explosive barrel (prototype content)

A **sim prop** with health. When destroyed it emits a radial `HitSource` and a `SimEvent`; the presenter also applies `AddExplosionForce` to nearby cosmetic props.
