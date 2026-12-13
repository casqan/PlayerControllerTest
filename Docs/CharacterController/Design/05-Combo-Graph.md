# 05 — Combo Graph

The combo graph turns a buffered **intent** ("Light attack, stick forward") into a concrete **action** ("Sword_Light_3", "Dash_Attack", "Air_Light_1", "Counter_Flurry").

## Structure

A **Moveset** consists of:

- **Actions** — the `ActionDefinition`s available (by stable ID).
- **Transitions** — per action, an **ordered list** of outgoing transitions.
- **Entry table** — ordered transitions used from locomotion, and as the **fallback** when none of the current action's transitions match.

The first transition (in order) whose conditions **and requirements** all match wins.

```
Sword_Light_2 transitions:
  1. Heavy hold ≥ 20 ticks                                                   → Sword_Charge_Slash
  2. Heavy tap                                                               → Sword_Heavy_Finisher_A
  3. Light press, Held(Heavy) == false, fired in cancel ticks 12–20          → Sword_Light_3
  4. Light press, fired in cancel ticks 21–35 (late = pause combo)           → Sword_Pause_Branch_1
  (no match → entry table, e.g. Dodge press → Ground_Dodge)

Entry table:
  1. Light press, Flag JustPerfectDodged                                     → Counter_Flurry
  2. Light press, ComboMemory == Sword_Light_2                               → Sword_Light_3   (dodge offset, M4)
  3. Light press, Flag Sprinting                                             → Dash_Attack
  4. Light press, Airborne                                                   → Air_Light_1
  5. Light press                                                             → Sword_Light_1
  6. Heavy press, Airborne                                                   → Air_Slam
  7. Heavy press                                                             → Sword_Heavy_1
  8. Dodge press, Airborne, AirDodgesLeft > 0                                → Air_Dodge
  9. Dodge press                                                             → Ground_Dodge (direction from intent stick)
 10. Jump press                                                              → Jump / Double_Jump
```

Because `Sword_Light_2` has a Heavy **hold** transition, a Heavy press there resolves into either a Tap intent (released before 20 ticks) or a Hold intent (see 02). The charge slash is reachable regardless of list order.

## Transition conditions

| Condition | Values |
|---|---|
| Input category / button | Light, Heavy, Dodge, Jump, SkillSlot n, Ultimate, Fire, … |
| Intent type | Press, Tap, Hold ≥ N ticks, Release |
| Direction | Neutral / Forward / Back / Left / Right — classified **at fire time** against the facing and target at that tick |
| Grounded state | Grounded, Airborne, Any |
| Timing | Intent fired within **scaled action ticks** X–Y of the current action (early vs late → pause combos; 1–3-tick windows → just-frame inputs) |
| State flags | `JustPerfectDodged`, `Sprinting`, `LockedOn`, `Aiming`, `TargetLaunched`, … |
| Combo memory | `ComboMemoryActionId` equals a given action (dodge offset, M4) |
| Requirements | Resource / cooldown requirements (see 10). Part of matching: if they fail, the transition does not match and the next one is tried |

## Rules

- The graph is **data**, stored alongside the action assets in a `MovesetDefinition`.
- Evaluation happens **only when a buffered intent fires**, not every tick.
- Evaluation is deterministic (ordered lists, no hashing).
- Resolution order: current action's transitions → entry table fallback → no match (intent stays buffered until expiry).
- At runtime the character uses a **composed moveset** built from gear (see 11); composition merges graphs from multiple sources with the deterministic merge rules defined there.
- Validation (editor): transitions referencing actions missing from the moveset, unreachable actions, **shadowed transitions** (an earlier transition with a superset condition makes a later one unreachable), duplicate identical conditions.

## Future

A node-based graph editor is deferred; the prototype uses inspector-based editing with custom drawers (see 14).
