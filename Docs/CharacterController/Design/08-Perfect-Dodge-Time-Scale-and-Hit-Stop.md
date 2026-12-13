# 08 — Perfect Dodge, Per-Entity Time Scale & Hit-Stop

Global time manipulation (`Time.timeScale`) is impossible in multiplayer. All "time" effects are **per-entity** and simulated deterministically, or **purely cosmetic** on the local client.

## Two clocks

| Clock | Counts | Used for |
|---|---|---|
| **World ticks** | The global sim tick, unaffected by time scale | Status effect durations (slow debuff, self-buff), cooldowns, regen, poise regen delay |
| **Scaled action ticks** | The entity's own action time (`ElapsedTicks`, 16.16 fixed-point) | Action windows, combo `Timing`, buffer expiry, multi-hit re-hit interval, combo memory expiry, `JustPerfectDodged` duration |

Rule: timing that belongs to the entity's **own actions** counts in scaled action ticks, so hit-stop freezes it and a slow stretches it. **Status durations** count in world ticks, so a slow never extends itself.

## Per-entity time scale

Every entity has a `TimeScaleState` (the single source of truth for hit-stop):

- Base scale 1.0. Modifiers: buffs/debuffs (slow, haste), perfect-dodge slow, action-speed passives (see 11).
- **Combination**: modifiers **multiply**, the product is **clamped to [0.25, 2.0]**, and an active **hit-stop overrides the result to 0**.
- The action runner advances action time with **fixed-point fractional tick accumulation (16.16)**, so 0.5× advances one action tick every two sim ticks — deterministic and rollback-safe. Windows fire on **crossing** their action tick, with catch-up for skipped ticks, so one-tick windows are never lost or doubled (see 04).
- Affects: action timeline, action motion, locomotion speed (configurable per modifier). Cooldowns and status durations are on world ticks and not affected.
- Does **not** change the global sim tick rate.

## Perfect defense (perfect dodge, parry)

The `PerfectDefense` window (see 04) has a kind: **`Dodge`** (prototype, M4) or **`Parry`** (M4, enables parry/counter).

Detection: an enemy hitbox overlaps the defender during the defender's `PerfectDefense` window (first N ticks of the dodge / parry). Detected in the Hit detection phase.

Effects (perfect dodge):

| Effect | Type | PvE | PvP |
|---|---|---|---|
| `JustPerfectDodged` flag for X scaled action ticks → enables **counter transitions** in the combo graph | Simulated | ✔ | ✔ |
| **Self-buff** (e.g. action speed ×1.3, damage up) — time-scale modifier, duration in world ticks | Simulated | ✔ | ✔ |
| **Stamina refund** for the dodge (see 10) | Simulated | ✔ | ✔ |
| **Energy gain** toward ultimate | Simulated | ✔ | ✔ |
| **Slow debuff on the dodged attacker** (e.g. ×0.5 for **90 ticks**), pushed via the world queue | Simulated, per-entity time scale | ✔ | ✘ |
| Local slow-mo *look*: desaturation, SFX pitch-down, visually slowed enemy animation, camera effect | Cosmetic, local client only | ✔ | ✔ |

- Networked: the client predicts its own perfect dodge. The server checks it against the **attacker's hitboxes rewound to the defender's view tick** (cap 200 ms, see 01) and applies effects on other entities (attacker slow) at the current tick. A mispredicted cosmetic effect may be cut short after reconciliation.
- PvE vs PvP behaviour is resolved per hit by `PvPRules` (see 01).

## Hit-stop (impact freeze)

Hit-stop = the entity's time scale overridden to **0** for N ticks:

- On hit, hit-stop is set on the **attacker** and (per `PvPRules`) the **victim**, via the world queue.
- While frozen, the entity's **action time, action motion, gravity, external-velocity decay, locomotion and buffer expiry freeze**. **Input buffering continues** (players can queue the next attack during the freeze, and the intent does not expire meanwhile). Status durations and cooldowns keep running on world ticks.
- Knockback that lands during the freeze is stored in `ReactionState.PendingImpulse` and applied on the tick the freeze ends.
- **Overlapping hit-stops**: the longer remaining one wins (no stacking).
- Length per `HitboxSpec` (e.g. light 3, heavy 8 ticks) × global multiplier.

| | PvE | PvP |
|---|---|---|
| Attacker | Simulated hit-stop | Simulated hit-stop, **shortened** by `PvPRules` |
| Victim | Simulated hit-stop (from PvE sources) | **Cosmetic only** (presenter freezes pose **and** interpolated root, plus shake, then catches up) |

Victims are never simulation-frozen by another player's hit, keeping PvP fair under latency.
