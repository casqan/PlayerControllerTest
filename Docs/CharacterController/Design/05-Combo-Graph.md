# 05 — Combo Graph

The combo graph turns a buffered **intent** ("Light attack, stick forward") into a concrete **action** ("Sword_Light_3", "Dash_Attack", "Air_Light_1", "Counter_Flurry").

## Structure

A **Moveset** consists of:

- **Actions** — the `ActionDefinition`s available.
- **Transitions** — per action, an **ordered list** of outgoing transitions.
- **Entry table** — ordered transitions used when not chaining from an action (from locomotion or specific contexts).

The first transition (in order) whose conditions all match wins.

```
Sword_Light_2 transitions:
  1. Light press, Held(Heavy) == false, fired in cancel ticks 12–20          → Sword_Light_3
  2. Light press, fired in cancel ticks 21–35 (late = pause combo)           → Sword_Pause_Branch_1
  3. Heavy press                                                             → Sword_Heavy_Finisher_A
  4. Heavy hold ≥ 20 ticks                                                   → Sword_Charge_Slash

Entry table:
  1. Light press, Flag JustPerfectDodged                                     → Counter_Flurry
  2. Light press, Flag Sprinting                                             → Dash_Attack
  3. Light press, Airborne                                                   → Air_Light_1
  4. Light press                                                             → Sword_Light_1
  5. Heavy press, Airborne                                                   → Air_Slam
  6. Heavy press                                                             → Sword_Heavy_1
  7. Dodge press, Airborne, AirDodgesLeft > 0                                → Air_Dodge
  8. Dodge press                                                             → Ground_Dodge (direction from intent stick)
```

## Transition conditions

| Condition | Values |
|---|---|
| Input category / button | Light, Heavy, Dodge, Jump, SkillSlot n, Ultimate, Fire, … |
| Edge type | Press, Release, Hold ≥ N ticks |
| Direction | Neutral / Forward / Back / Left / Right — relative to character or current target |
| Grounded state | Grounded, Airborne, Any |
| Timing | Intent fired within ticks X–Y of the current action (early vs late → pause combos) |
| State flags | `JustPerfectDodged`, `Sprinting`, `LockedOn`, `Aiming`, `TargetLaunched`, … |
| Resources | Requirement check happens after matching (see 10) |

## Rules

- The graph is **data**, stored alongside the action assets in a `MovesetDefinition`.
- Evaluation happens **only when a buffered intent fires**, not every tick.
- Evaluation is deterministic (ordered lists, no hashing).
- At runtime the character uses a **composed moveset** built from gear (see 11); composition merges graphs from multiple sources with a deterministic order.
- Validation (editor): transitions referencing actions missing from the moveset, unreachable actions, duplicate identical conditions.

## Future

A node-based graph editor is deferred; the prototype uses inspector-based editing with custom drawers (see 14).
