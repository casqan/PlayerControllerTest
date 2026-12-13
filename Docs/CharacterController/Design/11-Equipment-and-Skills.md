# 11 — Equipment, Skills & Moveset Composition

**Gear defines what a character can do.** Weapons and armor provide moves and **skill slots**; skills are **transferable items** slotted into compatible slots (Borderlands-like build variety, gem-socket style transferability).

## Moveset composition

The runtime moveset is composed from several sources:

1. **Base moveset** — universal moves: locomotion actions, dodge, jump, unarmed, hit reactions.
2. **Main weapon** — light/heavy/air strings, dash attack, counters.
3. **Secondary weapon** — e.g. ranged weapon bound to Aim/Fire.
4. **Armor pieces** — may contribute moves and provide skill slots.
5. **Socketed skills** — contribute actions, modifiers, passives (see below).

### Merge order (deterministic)

`Base → Main weapon → Secondary weapon → Armor slots (fixed slot order) → Skill effects (by slot order) → Passives last`

More specific sources override less specific ones on transition collisions.

### Caching

The composed moveset is **cached** and rebuilt **only when equipment or socketing changes** — never per tick. In multiplayer, clients receive equipment state and compose locally (composition is deterministic); the composed moveset is immutable data referenced by ID from sim state.

Later: loadout swap mid-combo (2 loadouts, swap as an action with an optional "switch attack" transition) plugs in as an additional action type.

## Equipment & slots

- Each **item template** defines slot count range and allowed slot types.
- Each **item instance** **rolls** its slot count and types within that range (loot variance).
- Slot data:

```
Slot { SlotType type; int? maxTier /* reserved, unused in prototype */; SkillItemId socketed; }
```

### Compatibility rules

A skill fits a slot if:

1. **Slot type matches** — visible to the player (colour/shape), e.g. `Offensive`, `Defensive`, `Mobility`, `Utility`.
2. **Equipment tag requirements** (optional per skill) are satisfied by the item the slot is on — e.g. "Explosive Arrows" requires `Weapon.Ranged.Bow`; "Ground Slam" requires `Weapon.Melee.TwoHanded`.
3. *(Reserved)* skill tier ≤ slot `maxTier`.

UI shows both checks: "fits slot ✓ / needs Bow ✗".

## Skill definitions

A skill is a `SkillDefinition` asset containing a list of typed **effects**. One skill may combine effect types.

| Effect type | Description | Prototype |
|---|---|---|
| **Active** | Adds new actions to the moveset, bound to a skill-bar slot. Brings its own timelines and transitions. | ✔ |
| **ActionModifier** | Changes existing actions. Two sub-kinds: **Replacement** (swap an action, e.g. "Dodge → Teleport") and **Augment** (add a window, on-hit effect, +range, +poise damage, …). | ✔ |
| **Passive** | Stat/rule changes: +poise, +stamina regen, longer perfect-dodge window, more knockback dealt, less taken, action speed. | ✔ |
| **ComboExtension** | Adds transitions into/out of existing moves (e.g. "after Light 3, Heavy → Rising Slash"). | Planned |
| **Trigger** | Event-driven effects ("on perfect dodge: spawn decoy", "on knockback taken: shockwave"). | Planned |

The composition pipeline is designed from day one to accept all five types; only the first three are implemented in the prototype.

## Conflict resolution

- **Replacements**: two replacements of the **same action** **cannot be socketed together** — blocked at socket time with a clear message ("Conflicts with Shadow Step on Boots").
- **Augments**: stack freely by default. Each augment effect may declare:
  - `stackGroup` — identifier of mutually-related effects.
  - `stackRule` — `Add` (sum), `Max` (highest only), `Unique` (only one instance applies).
- Merge order (above) makes the result deterministic.

## Skill bar

- Only **Active** skills go onto the skill bar; all other effect types apply automatically while socketed.
- **Player-assigned**: any socketed active skill can be assigned to any skill-bar slot; extra active skills may remain unassigned.
- Default layout: **4 skill buttons + 1 Ultimate**.
- **Highly customizable**: number of slots per page configurable, **multiple pages** switched via modifier keys (e.g. `Alt`, gamepad shoulder) or page cycling, full rebinding.
- Assignments are stored per loadout. Page/slot → logical `SkillSlotN` resolution happens in the input layer (see 02).

## Prototype content

- Base moveset.
- **Melee main weapon (sword)**: light string, heavy string, air string, dash attack, counter.
- **Ranged secondary (pistol/bow)**: hip-fire, aimed shot.
- **Grenade throw** as an Active skill.
- Example skills: "Dodge → Teleport" (Replacement), "+Knockback on heavy finisher" (Augment), "+Stamina regen" (Passive).
- Armor pieces (boots, chest) with rolled slots to demonstrate transferring skills.

Animations: Kevin Iglesias Human Animations (Melee, Archer, Throwing, Basic Motions sets) already in the project.
