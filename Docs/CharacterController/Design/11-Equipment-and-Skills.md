# 11 — Equipment, Skills & Moveset Composition

**Gear defines what a character can do.** Weapons and armor provide moves and **skill slots**; skills are **transferable items** slotted into compatible slots (Borderlands-like build variety, gem-socket style transferability).

All items, skills, actions and movesets are referenced by **stable authored IDs** (see 01 — Data IDs). This matters for persisted MMO items: IDs never change across patches.

## Moveset composition

The runtime moveset is composed from several sources:

1. **Base moveset** — universal moves: locomotion actions, dodge, jump, unarmed, hit reactions.
2. **Main weapon** — light/heavy/air strings, dash attack, counters.
3. **Secondary weapon** — e.g. ranged weapon bound to Aim/Fire.
4. **Armor pieces** — may contribute moves and provide skill slots.
5. **Socketed skills** — contribute actions, modifiers, passives (see below).

### Merge order (deterministic)

`Base → Main weapon → Secondary weapon → Armor slots (fixed slot order) → Skill effects (by slot order) → Passives last`

Later sources are **more specific** and have higher priority.

### Merge semantics

- **Transition collision**: two transitions collide when they have the **same from-action** (or both are entry-table rows), the **same trigger input** (button + intent type) and the **same conditions**. The higher-priority source's transition **replaces** the earlier one **in place**.
- **New transitions** that collide with nothing are **prepended** to the from-action's list (or the entry table), so the more specific source is evaluated first.
- **Replacement** (e.g. "Dodge → Teleport") remaps **every reference** to the replaced action ID: entry-table rows, transitions of all actions, and `Cancel` allow-lists that name actions. The replacement action must provide its own windows (e.g. its own `PerfectDefense` window).

### Caching and identity

- The composed moveset is **built outside the sim**, deterministically, and cached by its **`ComposedMovesetId`** = deterministic hash of the equipped item IDs and socketed skill IDs. It is rebuilt only when equipment or socketing changes — never per tick.
- Client and server compose independently and must arrive at the same ID (verified by the content hash on connect, see 01).
- `CharacterState.Equipment` stores the `ComposedMovesetId` and equipped item IDs; the moveset itself is immutable data and never snapshotted.

### Equipment changes are sim commands

- Equip / unequip / socket / unsocket is a **tick-stamped `SimCommand`** sent next to `TickInput` (see 02), recorded and replayed with input, and validated by the server.
- The sim applies it only when the character is in **Locomotion** and **not in combat** (no hit dealt or taken for N world ticks, tunable). Otherwise it is rejected with a reason in the transition log.
- Composition for the requested loadout is prepared **before** the tick that applies the command, so the sim only swaps `ComposedMovesetId`.
- Consequence: an equip change can never remove the action that is currently running, and a rolled-back equip change restores a consistent moveset ID.

Later: loadout swap mid-combat (2 loadouts, WuWa-style) plugs in as an explicit **Forced "swap" action** with an optional "switch attack" transition.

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
| **Passive** | Stat/rule changes: +poise, +stamina regen, longer perfect-dodge window, more knockback dealt, less taken. **Action-speed passives are runtime time-scale modifiers** (see 08), not baked into the composed moveset. | ✔ |
| **ComboExtension** | Adds transitions into/out of existing moves (e.g. "after Light 3, Heavy → Rising Slash"). | Planned |
| **Trigger** | Event-driven effects ("on perfect dodge: spawn decoy", "on knockback taken: shockwave"). | Planned |

The composition pipeline is designed from day one to accept all five types; only the first three are implemented in the prototype. Weapons and armor may also carry ActionModifiers; they follow the same rules.

## Conflict resolution

- **Replacements**: two replacements of the **same action** cannot be active together. This is checked **both at socket time and at equip time** (equipping an item can bring two already-socketed Replacements together). The change is **refused** with a clear message ("Conflicts with Shadow Step on Boots").
- **Augments**: stack by group. Each augment effect declares:
  - `stackGroup` — identifier of mutually-related effects. Each group declares **exactly one** `stackRule`; mixing rules in one group is a validation error.
  - `stackRule` — `Add` (values in the group **sum**), `Max` (highest only), `Unique` (only one instance applies: the **highest magnitude**, ties broken by merge order).
  - **Different groups multiply** with each other.
- Every stackable stat belongs to exactly one category: a **composition-time constant** (baked into the composed moveset) or a **runtime time-scale modifier** (08).
- Merge order (above) makes the result deterministic.

## Skill bar

- Only **Active** skills go onto the skill bar; all other effect types apply automatically while socketed.
- **Player-assigned**: any socketed active skill can be assigned to any skill-bar slot; extra active skills may remain unassigned.
- Default layout: **4 skill buttons + 1 Ultimate**.
- **Customizable**: number of slots per page configurable, **multiple pages** switched via modifier keys (e.g. `Alt`, gamepad shoulder) or page cycling, full rebinding — within a **hard cap of 8 assignable skill-bar slots in total** (the `SkillSlot0..7` bits, see 02).
- Assignments are stored per loadout. Page/slot → logical `SkillSlotN` resolution happens in the input layer (see 02).

## Prototype content

- Base moveset.
- **Melee main weapon (sword)**: light string, heavy string, air string, dash attack, counter.
- **Ranged secondary (pistol/bow)**: hip-fire, aimed shot.
- **Grenade throw** as an Active skill.
- Example skills: "Dodge → Teleport" (Replacement), "+Knockback on heavy finisher" (Augment), "+Stamina regen" (Passive).
- Armor pieces (boots, chest) with rolled slots to demonstrate transferring skills.

Animations: Kevin Iglesias Human Animations (Melee, Archer, Throwing, Basic Motions sets) already in the project.
