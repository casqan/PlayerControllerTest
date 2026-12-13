# 08 — Perfect Dodge, Per-Entity Time Scale & Hit-Stop

Global time manipulation (`Time.timeScale`) is impossible in multiplayer. All "time" effects are **per-entity** and simulated deterministically, or **purely cosmetic** on the local client.

## Per-entity time scale

Every entity has a `TimeScaleState`:

- Base scale 1.0, modified by buffs/debuffs (slow, haste), perfect-dodge slow, and hit-stop (scale 0).
- The action runner advances action time with **fixed-point fractional tick accumulation** (e.g. 16.16), so 0.5× advances one action tick every two sim ticks — deterministic and rollback-safe.
- Affects: action timeline, action motion, cooldown progression (configurable), locomotion speed (configurable per modifier).
- Does **not** change the global sim tick rate.

## Perfect dodge

Detection: an enemy hitbox overlaps the dodger during the dodge action's `PerfectDodge` window (first N ticks of the dodge).

Effects:

| Effect | Type | PvE | PvP |
|---|---|---|---|
| `JustPerfectDodged` flag for X ticks → enables **counter transitions** in the combo graph | Simulated | ✔ | ✔ |
| **Self-buff** (e.g. action speed ×1.3, damage up) | Simulated | ✔ | ✔ |
| **Stamina refund** for the dodge (see 10) | Simulated | ✔ | ✔ |
| **Energy gain** toward ultimate | Simulated | ✔ | ✔ |
| **Slow debuff on the dodged attacker** (e.g. 50% for 1.5 s) | Simulated, per-entity time scale | ✔ | ✘ |
| Local slow-mo *look*: desaturation, SFX pitch-down, visually slowed enemy animation, camera effect | Cosmetic, local client only | ✔ | ✔ |

- Server checks perfect dodges against rewound attacker hitboxes; the client predicts them. A mispredicted cosmetic effect may be cut short after reconciliation.
- PvE vs PvP behaviour is controlled by the `PvPRules` context (see 01).

## Hit-stop (impact freeze)

Simulated per-entity freeze using the time-scale machinery (scale 0 for N ticks):

- On hit, `HitStopTicks` is set on the **attacker** and (conditionally) the **victim**.
- While frozen: action timeline and action motion **do not advance**; **input buffering continues** (players can queue the next attack during the freeze).
- External velocity (knockback) from the hit is applied **after** the freeze ends.
- Length per `HitboxSpec` (e.g. light 3, heavy 8 ticks) × global multiplier.

| | PvE | PvP |
|---|---|---|
| Attacker | Simulated hit-stop | Simulated hit-stop |
| Victim | Simulated hit-stop (from PvE sources) | **Cosmetic only** (presenter freezes pose + shake, then catches up) |

Victims are never simulation-frozen by another player's hit, keeping PvP fair under latency.
