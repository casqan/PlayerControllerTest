# 04 — Action System

The action system is the heart of the controller: it decides what the character is doing, what may interrupt it, and what the player has already queued.

## Action definition (data-driven timeline)

Each action is a `ScriptableObject` (`ActionDefinition`) with a stable ID (see 01), a length in **ticks (60 Hz)** and a list of **tagged windows**. At load it is baked into an immutable runtime table; the sim never reads the SO.

```
ActionDefinition "Sword_Light_2"
  Tier:            Basic
  Length:          36 ticks
  Clip:            Sword_Slash_02 (cosmetic, see 13)
  Motion:          CodeCurve (distance, easing) | BakedRootMotion (curve asset) | None
  LocomotionWeight: 0
  Turning:         TrackingWindow 0–4, max 12°/tick
  Motion flags:    StopAtLedge (default true when grounded), StopOnTargetContact
  GravityScale:    (optional override, e.g. air attacks)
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
    PerfectDefense     —     (Dodge kind on dodges, Parry kind on parries)
    Tracking           0–4
  Hooks:           optional C# ActionBehaviour (special cases: grabs, teleports, spawning projectiles)
```

### Window types

| Window | Effect |
|---|---|
| `Startup` / `Active` / `Recovery` | Phase labels (readability, UI, AI timing). |
| `Hitbox` | Enables a hitbox spec for the range (see 07). Each Hitbox window has its own hit registry. |
| `Cancel` | **Allow-list** of tiers/categories that may interrupt during the range. The only authority on cancelling (see rules). |
| `InputBuffer` | Range during which non-Evade inputs are accepted into the buffer. |
| `Invulnerable` | Ignores incoming hits (i-frames). |
| `SuperArmor` | Raises poise / scales incoming impulses so the action is not interrupted while poise holds. |
| `PerfectDefense` | Kind `Dodge` or `Parry` (M4). An enemy hitbox overlapping in this range triggers a perfect dodge / parry (see 08). |
| `Tracking` | Rotation toward target allowed, with max turn rate (see 09). |
| `SpawnProjectile` / `Event` | Fires a hook/event at a tick (projectile spawn, VFX cue). |
| `Locomotion` | Overrides LocomotionWeight in a range (e.g. allow walking during recovery tail). |

All window ranges are in the entity's **scaled action ticks** (see 08). A window fires when its action tick is **crossed**; if a tick advance skips action ticks (haste), the skipped one-tick windows still fire once, in order. At 0.5× an action tick spans two sim ticks but its events fire only once.

### Action behaviour hooks

Optional C# class per action for special cases. Hooks are **stateless** and operate on `ref CharacterState` like systems, so they stay rollback-safe. Effects on other entities go through the world queue (see 00). The data-driven model remains the default.

## Execution hierarchy (tiers + cancel windows)

Global tier order:

| # | Tier | Examples | Source |
|---|---|---|---|
| 1 | `Locomotion` | idle, run, sprint, jump | input |
| 2 | `Basic` | light/heavy combo attacks | input |
| 3 | `Skill` | cooldown abilities | input |
| 4 | `Evade` | dodge, dash, air dodge | input |
| 5 | `Ultimate` | ultimate | input |
| 6 | `Forced` | stagger, knockback, launch, knockdown, get-up, death | **sim only, never input** |

Flinch is **not** an action: it is a cosmetic additive layer in the presenter (see 06, 13).

Rules:

1. **The `Cancel` window allow-list is the only authority** on what may interrupt an action. Any tier, including a lower one, can interrupt if an open `Cancel` window lists it (e.g. Evade out of a Forced knockdown's dodge-out window, Basic out of an Evade for counter attacks).
2. **Tiers only provide default allow-lists** (e.g. "Evade allowed from tick X onward", same-tier combo window), so not every action must author every case. Authored `Cancel` windows replace the defaults for their range.
3. **Locomotion** input ends an action only after its recovery or inside a `Cancel` window allowing `Locomotion` ("move to cancel recovery tail"). Jump is an ordinary entry; a jump-cancel is `Jump` in a `Cancel` allow-list.
4. **`Forced` is the one hard rule**: it comes from the sim only and interrupts any action, unless blocked by an active `Invulnerable` window or by `SuperArmor` whose poise has not been broken (see 06). `Uncancellable` does **not** block Forced. `Death` ignores SuperArmor but respects Invulnerable.
5. Per-action override flags: `Uncancellable` (empty allow-list for input tiers), `CanCancelAnything` (e.g. certain ultimates).

## Input buffer (action queue)

**Single slot, highest tier wins, with expiry.**

- One buffered `Intent { Type (Press/Tap/Hold/Release), Button, StickDirection, CameraYaw, TickCreated }`. Tap and hold intents are created as described in 02.
- A new intent **replaces** the buffered intent only if its tier is **equal or higher**. (A buffered dodge is not overwritten by a later light-attack press.) Same-tick conflicts are resolved by tier, then by the fixed priority in 02.
- Inputs are accepted into the buffer only while the current action's **`InputBuffer` window** is open — early mashing is dropped.
- **Exception: `Evade` inputs are always accepted** into the buffer, so a panic dodge comes out at the first legal tick.
- While in **Locomotion** (no action timeline), every intent is accepted and resolved the same tick.
- The intent **expires** after a configurable number of **scaled action ticks** (**default 12**, overridable per action). Hit-stop (scale 0) therefore freezes expiry, and a slow lengthens it.
- The buffer stores **intent + context**, not the resolved action. The combo resolver (05) decides the concrete action at the moment the intent fires.
- An intent that matches nothing (including because requirements fail) stays buffered until it expires.

## Action runner per tick

1. Advance `ElapsedTicks` by the entity's time scale (16.16 fixed-point, see 08). Hit-stop (scale 0) freezes advancement.
2. Fire every window boundary crossed since the last fired action tick, in order (catch-up).
3. If a buffered intent exists and an open `Cancel` window allows its tier (or the action has ended):
   resolve through the combo graph — **requirements are part of matching**, so a transition whose requirements fail is skipped and the next one is tried; if no transition of the current action matches, fall back to the **entry table** (still gated by the cancel window) → start the new action → pay `OnStart` costs → emit event. Costs are **never refunded** on cancel or interrupt.
4. If the action ended without a follow-up: return to locomotion (or to the movement mode's default action, e.g. Fall).
5. Apply action motion / locomotion weight / gravity scale override for velocity composition (03).

The hit registry is reset when a **Hitbox window** opens, not when the action starts (see 07).

## Combo memory (dodge offset, M4)

When an action from a combo string is cancelled by an Evade, `ActionState.ComboMemoryActionId` records the string position with an expiry (scaled action ticks). The combo graph can resume the string from it after the dodge (see 05).

## Transition debugging

Every accepted or rejected transition attempt is recorded (ring buffer) with a reason: `Accepted`, `Rejected: no cancel window for tier Skill at tick 9`, `Skipped: Sword_Ultimate requires Energy 100 (has 40)`, `Fallback: entry table`, `Buffered`, `Expired`, … — surfaced in the debug overlay (14).
