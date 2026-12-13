# Character Controller — Design Documentation

Action-combat character controller for a multiplayer (ultimately MMO) game, inspired by the combat feel of NieR:Automata and Wuthering Waves, built in **Unity 6 (6000.0.x, URP)**.

> Status: **Design approved and revised after the 2026-12-13 design review (Decision Log #34–63), implementation not started.**
> Docs live outside `Assets/` on purpose so Unity does not import them.

## Pillars

1. **Feel first.** Responsive, cancel-rich action combat with input buffering, hit-stop, perfect dodges and juggles.
2. **Physical.** Characters get thrown around by explosions and heavy hits; props react to the character.
3. **Gear defines the kit.** Weapons and armor carry slots; transferable skills slotted into them compose the character's moveset.
4. **Network-ready from day one.** Server-authoritative with client prediction; every gameplay system is deterministic, tick-based and rollback-safe — even while the prototype runs locally.

## Structure

```
Docs/CharacterController/
├── README.md                         ← you are here
├── Design/                           ← WHAT and WHY (stable architecture)
│   ├── 00-Architecture-Overview.md
│   ├── 01-Simulation-and-Networking.md
│   ├── 02-Input.md
│   ├── 03-Motor-and-Movement.md
│   ├── 04-Action-System.md
│   ├── 05-Combo-Graph.md
│   ├── 06-Physics-Interactions-and-Reactions.md
│   ├── 07-Hit-Detection-and-Projectiles.md
│   ├── 08-Perfect-Dodge-Time-Scale-and-Hit-Stop.md
│   ├── 09-Targeting-and-Camera.md
│   ├── 10-Resources.md
│   ├── 11-Equipment-and-Skills.md
│   ├── 12-AI-and-NPCs.md
│   ├── 13-Animation-and-Presentation.md
│   ├── 14-Tooling-and-Debugging.md
│   └── 15-Dependencies.md
├── Implementation/                   ← HOW and WHEN (build order)
│   └── Implementation-Order.md
└── Decisions/
    └── Decision-Log.md               ← every design question, options and chosen answer
```

## Reading order

New to the project: `00-Architecture-Overview` → `01-Simulation-and-Networking` → `04-Action-System` → `05-Combo-Graph`, then whichever system you are working on. For "why was it done this way?", see the [Decision Log](Decisions/Decision-Log.md).

## Glossary

| Term | Meaning |
|---|---|
| **Tick** | One fixed simulation step, 1/60 s. All gameplay timing is expressed in ticks. |
| **World tick / scaled action tick** | World ticks count the global sim; scaled action ticks count an entity's own action time under its time scale (hit-stop freezes them). See 08. |
| **Sim / Simulation core** | Pure C#, netcode-agnostic gameplay logic operating on struct state. |
| **WorldState** | The single blittable block holding all sim state (characters, projectiles, sim props, pending hits). Snapshotted, hashed and rolled back as one. |
| **Phase** | One step of the per-tick order, run for every entity in entity-id order before the next step starts. |
| **World queue** | Where cross-entity effects (hits, HitSources, debuffs) are pushed; applied by the Reactions phase in deterministic order. |
| **Sim prop / cosmetic prop** | A prop in `WorldState` that can affect gameplay via HitSource (barrel, mover) vs. a Unity rigidbody that is presentation only. |
| **Soft separation** | The phase that pushes overlapping characters apart; characters don't block each other in KCC. |
| **Stable ID** | Authored, never-reused integer ID for a data asset, from the ID registry. |
| **SimCommand** | A tick-stamped, recorded discrete request (e.g. equip change) sent next to `TickInput`. |
| **Presentation subset** | The small per-entity state sent for remote characters (position, yaw, action, tick, reaction, HP fraction, time scale). |
| **Presenter** | The view side (Animator/Playables, VFX, SFX, camera). Reads sim state, never writes it. |
| **Action** | A single executable move (attack, dodge, skill, hit reaction) defined as a tick timeline. |
| **Window** | A tagged tick range on an action timeline (Hitbox, Cancel, Invulnerable, …). |
| **Tier** | The hierarchy level of an action, deciding what may interrupt what. |
| **Intent** | A buffered player request (e.g. "Light attack, stick forward") not yet resolved to an action. Types: Press, Tap, Hold, Release. |
| **Allow-list** | The tiers/categories a `Cancel` window lets interrupt the action; the only authority on cancelling. |
| **Perfect defense** | Perfect dodge or parry, detected through a `PerfectDefense` window. |
| **Moveset** | The composed set of actions + combo graph available to a character, built from gear. |
| **Rollback** | Restoring an earlier state snapshot and replaying inputs to the present. |
| **HitSource** | The only path through which the world applies impulses/damage to a character. |
