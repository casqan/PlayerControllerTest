# 04 — Action System

The action system is the heart of the controller: it decides what the character is doing, what may interrupt it, and what the player has already queued.

## Action definition (data-driven timeline)

Each action is a `ScriptableObject` (`ActionDefinition`) with a length in **ticks (60 Hz)** and a list of **tagged windows**.

```
ActionDefinition "Sword_Light_2"
  Tier:            Basic
  Length:          36 ticks
  Clip:            Sword_Slash_02 (cosmetic, see 13)
  Motion:          BakedRootMotion (curve asset) | CodeCurve (distance, easing) | None
  LocomotionWeight: 0
  Turning:         TrackingWindow 0–4, max 720°/s
  Costs:           (see 10)
  Flags:           Uncancellable? CanCancelAnything? ...
  Windows:
    Startup            0–5
    Active             6–9
    Recovery          10–35
    Hitbox             6–9   → HitboxSpec (shapes, damage, poise dmg, impulse, hit-stop, multi-hit)
    Cancel            12–35  → allows [Basic, Skill]
    Cancel             3–35  → allows [Evade]
    InputBuffer        8–35
    SuperArmor         4–10  → poise bonus / impulse scale
    Invulnerable       —
    PerfectDodge       —     (dodge actions only)
    Tracking           0–4
  Hooks:           optional C# ActionBehaviour (special cases: grabs, teleports, spawning projectiles)
```

### Window types

| Window | Effect |
|---|---|
| `Startup` / `Active` / `Recovery` | Phase labels (readability, UI, AI timing). |
| `Hitbox` | Enables a hitbox spec for the range (see 07). |
| `Cancel` | Lists which tiers/categories may interrupt during the range. |
| `InputBuffer` | Range during which non-Evade inputs are accepted into the buffer. |
| `Invulnerable` | Ignores incoming hits (i-frames). |
| `SuperArmor` | Raises poise / scales incoming impulses so the action is not interrupted. |
| `PerfectDodge` | Overlap with an enemy hitbox in this range triggers a perfect dodge (see 08). |
| `Tracking` | Rotation toward target allowed, with max turn rate (see 09). |
| `SpawnProjectile` / `Event` | Fires a hook/event at a tick (projectile spawn, VFX cue). |
| `Locomotion` | Overrides LocomotionWeight in a range (e.g. allow walking during recovery tail). |

### Action behaviour hooks

Optional C# class per action for special cases. Hooks are **stateless** and operate on `ref CharacterState` like systems, so they stay rollback-safe. The data-driven model remains the default.

## Execution hierarchy (tiers + cancel windows)

Global tier order:

| # | Tier | Examples | Source |
|---|---|---|---|
| 1 | `Locomotion` | idle, run, sprint, jump | input |
| 2 | `Basic` | light/heavy combo attacks | input |
| 3 | `Skill` | cooldown abilities | input |
| 4 | `Evade` | dodge, dash, air dodge | input |
| 5 | `Ultimate` | ultimate | input |
| 6 | `Forced` | flinch, stagger, knockback, launch, knockdown, get-up, death | **sim only, never input** |

Rules:

1. A **higher input tier** may interrupt a lower one **only inside a `Cancel` window that allows it**. Tiers provide per-tier default cancel windows (e.g. "Evade allowed from tick X onward") so not every action must author every case.
2. **Same tier** (combo chaining) also requires a `Cancel` window (the combo window).
3. **Lower tiers never interrupt higher ones** — they get buffered.
4. **Locomotion** input ends an action only after its recovery (or inside a cancel window allowing `Locomotion`, e.g. "move to cancel recovery tail").
5. **`Forced` overrides everything**, unless an active `SuperArmor` / `Invulnerable` window absorbs it (see 06).
6. Per-action override flags: `Uncancellable`, `CanCancelAnything` (e.g. certain ultimates).

## Input buffer (action queue)

**Single slot, highest tier wins, with expiry.**

- One buffered `Intent { Category, Button, EdgeType (press/hold/release), StickDirection, CameraYaw, TickPressed }`.
- A new input **replaces** the buffered intent only if its tier is **equal or higher**. (A buffered dodge is not overwritten by a later light-attack press.)
- Inputs are accepted into the buffer only while the current action's **`InputBuffer` window** is open — early mashing is dropped.
- **Exception: `Evade` inputs are always accepted** into the buffer, so a panic dodge comes out at the first legal tick.
- The intent **expires** after a configurable number of ticks (**default 12 ticks = 200 ms**, overridable per action).
- The buffer stores **intent + context**, not the resolved action. The combo resolver (05) decides the concrete action at the moment the intent fires.
- Failing resource requirements (10) does not consume the intent; it remains until expiry.

## Action runner per tick

1. Advance `ElapsedTicks` by the entity's time scale (fixed-point accumulation, see 08). Hit-stop freezes advancement.
2. Update windows (open/close) for the current elapsed tick.
3. If a buffered intent exists and a cancel window allows its tier (or the action has ended): resolve through combo graph → check requirements/costs → start new action (reset hit registry, emit event).
4. If the action ended without a follow-up: return to locomotion (or to the movement mode's default action, e.g. Fall).
5. Apply action motion / locomotion weight for velocity composition (03).

## Transition debugging

Every accepted or rejected transition attempt is recorded (ring buffer) with a reason: `Accepted`, `Rejected: no cancel window for tier Skill at tick 9`, `Rejected: stamina 12 < 20`, `Buffered`, `Expired`, … — surfaced in the debug overlay (14).
