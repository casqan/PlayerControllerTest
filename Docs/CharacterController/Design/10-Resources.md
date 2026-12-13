# 10 — Resources

Resources gate whether an action **may start**. Requirement checks are **part of combo-graph matching**: the order is `Cancel` window → match (including requirements) → start (see 04, 05).

## Resource pools

Generic, data-driven pools stored in fixed-size sim state (`ResourceState`):

| Pool | Purpose | Default behaviour |
|---|---|---|
| `Health` | Damage from HitSources | Reaching 0 triggers the `Death` reaction in the Reactions phase (see 06). Optional regen (training dummy) |
| `Stamina` | Dodge, sprint | Regenerates after a regen delay; tunable toward NieR (large, fast regen) or WuWa feel |
| `Energy` | Ultimate | Built by landing hits and perfect dodges; ultimate requires full |
| `Cooldown[n]` | Per-skill timers | Ticks down each **world tick**, unaffected by entity time scale (see 08) |

Each pool definition: `max`, `regenPerTick`, `regenDelayTicks`, `startValue`.

## Action costs & requirements

Declared on each `ActionDefinition`:

- **Costs**
  - `OnStart` — paid when the action starts (dodge). **Never refunded** on cancel or interrupt. The perfect-dodge stamina refund (08) is a separate reward, not a cancel refund.
  - `PerTick` — paid while active/held (sprint); action or mode ends when depleted.
- **Requirements** — e.g. `Stamina ≥ 20`, `Cooldown[GroundSlam] ready`, `Energy == max`.

If a transition's requirements fail, that transition does **not match** and resolution falls through to the next transition, then to the entry table. If nothing matches, the **buffered intent stays** until it expires (see 04). The transition log records the skipped transition and the reason.

## Defaults

| Action type | Cost |
|---|---|
| Ground/air dodge | Stamina (refunded on **perfect dodge**, see 08) |
| Sprint (movement mode, entered by holding Dodge) | Stamina per tick — from M3; free in M1/M2 |
| Skills | Cooldown |
| Ultimate | Full Energy |
| Basic attacks | Free |

A dodge-chain limiter (max consecutive dodges) is **not** planned; revisit only if dodge spam proves problematic in testing.
