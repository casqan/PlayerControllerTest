# 10 — Resources

Resources gate whether an action **may start at all**, before tier and cancel rules apply.

## Resource pools

Generic, data-driven pools stored in fixed-size sim state (`ResourceState`):

| Pool | Purpose | Default behaviour |
|---|---|---|
| `Stamina` | Dodge, sprint | Regenerates after a regen delay; tunable toward NieR (large, fast regen) or WuWa feel |
| `Energy` | Ultimate | Built by landing hits and perfect dodges; ultimate requires full |
| `Cooldown[n]` | Per-skill timers | Ticks down each sim tick (optionally scaled by entity time scale) |

Each pool definition: `max`, `regenPerTick`, `regenDelayTicks`, `startValue`.

## Action costs & requirements

Declared on each `ActionDefinition`:

- **Costs**
  - `OnStart` — paid when the action starts (dodge).
  - `PerTick` — paid while active/held (sprint); action ends when depleted.
- **Requirements** — e.g. `Stamina ≥ 20`, `Cooldown[GroundSlam] ready`, `Energy == max`.

If requirements fail, the action does not start and the **buffered intent stays** until it expires (see 04).

## Defaults

| Action type | Cost |
|---|---|
| Ground/air dodge | Stamina (refunded on **perfect dodge**, see 08) |
| Sprint | Stamina per tick |
| Skills | Cooldown |
| Ultimate | Full Energy |
| Basic attacks | Free |

A dodge-chain limiter (max consecutive dodges) is **not** planned; revisit only if dodge spam proves problematic in testing.
