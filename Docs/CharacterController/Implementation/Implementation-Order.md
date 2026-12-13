# Implementation Order

Guiding rule: **the game must feel good first; gear composition comes after.** Each milestone ends in something playable with explicit done criteria. Design details live in `../Design/`.

---

## M1 — Foundation

**Scope**
- Folder + assembly definition structure (see Design/00); remove placeholder stubs `Assets/Scripts/CharcaterController.cs` and `Assets/Scripts/PlayerController.cs`.
- 60 Hz `LocalTickRunner`, `Physics.simulationMode = Script`, render interpolation.
- `CharacterState` structs, snapshot + input-history ring buffers, state hashing.
- `TickInput` + `PlayerInputSource` (gamepad + KB/M), edge derivation.
- KCC import + `ICharacterMotor` adapter in manual simulation.
- Movement modes: Grounded, Airborne. Walk/run, sprint, variable jump, fall, landing.
- Cinemachine 3 free-look camera; camera yaw/pitch in `TickInput`.
- Rollback torture mode.
- Unit-test + determinism-test scaffolding.

**Done when:** you can run around, sprint and jump smoothly, and the rollback torture mode reports **zero divergences**.

Design refs: 01, 02, 03, 09 (camera), 14 (torture mode, tests), 15.

---

## M2 — Action System

**Scope**
- `ActionDefinition` timelines with windows; action runner.
- Tier hierarchy + cancel windows + override flags.
- Single-slot input buffer (tier rule, buffer windows, Evade exception, 12-tick expiry).
- Combo graph + entry table + `MovesetDefinition`.
- Baked root motion tool + code-curve motion.
- Playables presenter (locomotion blend + action layer + crossfades).
- Ground dodge with i-frames.
- Action Timeline editor window with scrubbing preview.
- Debug overlay with transition log (reasons).
- `SimEvent` pipeline with dedup.

**Done when:** a 4-hit sword light string, a heavy string and a dash attack chain fluidly; dodge cancels exactly at the authored windows; buffered inputs fire at the first legal tick; the overlay explains every accepted/rejected transition.

Design refs: 04, 05, 13, 14.

---

## M3 — Combat & Physics

**Scope**
- Swept melee hitboxes, keyframed shapes, weapon-bone path baking.
- Body capsule hurtboxes, per-activation hit registry.
- Poise + reaction tiers (Flinch → Stagger → Knockback → Launch → Knockdown, Get-up with dodge-out).
- External velocity channel (friction, drag, gravity).
- `HitSource` (melee, radial explosion) + explosive barrels.
- Kinematic prop shoving with faked mass penalty.
- Simulated hit-stop (attacker + PvE victim; PvP victim cosmetic path stubbed via `PvPRules`).
- Resource system (stamina, energy, cooldowns) + action costs/requirements.
- Death + cosmetic ragdoll.
- Training dummy.

**Done when:** you can launch the dummy, juggle it, knock it down and blow it (and yourself) up with a barrel; hits feel heavy thanks to hit-stop; dodges cost stamina.

Design refs: 06, 07 (melee), 08 (hit-stop), 10, 12 (dummy), 13 (ragdoll).

---

## M4 — Action+ & AI

**Scope**
- Double jump, air dodge, air combo hover, launch/juggle air recovery.
- Per-entity time scale (fixed-point accumulation).
- Perfect dodge: window detection, counter flag + transitions, self-buff, stamina refund, energy gain, attacker slow (PvE), local cosmetic slow-mo.
- `AIInputSource` + basic melee enemy (path queries, telegraphed attacks).
- Soft targeting, lunge adaptation, hard lock-on + Cinemachine group framing.

**Done when:** fighting the enemy feels good — air combos work, perfect-dodge → counter is satisfying, soft targeting lands attacks where intended.

Design refs: 03, 05, 08, 09, 12.

---

## M5 — Ranged

**Scope**
- Per-bone colliders on the cosmetic rig + baked coarse hurtbox regions.
- Projectile system: ballistic, sweep, bounce/rest, detonation, hitscan (∞ speed).
- Hip-fire auto-aim; over-the-shoulder aim camera; aim IK (Animation Rigging); foot IK.
- Ranged secondary weapon moveset; grenade throw skill (as a hard-wired action until M6).

**Done when:** you can headshot the enemy in aimed mode, hip-fire auto-aims sensibly, and a grenade bounces, rolls and launches enemies.

Design refs: 07, 09, 13.

---

## M6 — Gear & Skills

**Scope**
- Item templates/instances, rolled slots (type + reserved `maxTier`), equipment tags.
- `SkillDefinition` with effects: Active, ActionModifier (Replacement + Augment), Passive. Pipeline ready for ComboExtension + Trigger.
- Compatibility checks; replacement conflicts blocked; augment stacking (`stackGroup`, `stackRule`).
- Deterministic moveset composer + cache invalidation on equipment change.
- Skill bar: player-assigned slots, configurable count, multiple pages with modifier keys, runtime rebinding.
- Socketing debug panel.
- Convert grenade throw to a socketable Active skill.

**Done when:** moving a "Dodge → Teleport" skill from boots to chest armor changes your dodge; swapping the main weapon changes your moveset; conflicting replacements are refused with a clear message; skill pages work on gamepad and KB/M.

Design refs: 02, 11, 14.

---

## M7 — Networking (Fish-Net) — later

**Scope (outline)**
- Install free Fish-Net (prediction is free); decide whether to buy Pro for Network LOD / code stripping (see Design/15).
- Server-side rewind for hit validation uses our own snapshot ring buffers, not Fish-Net's Pro ColliderRollback.
- Fish-Net adapter: `TickInput` → replicate, `CharacterState` → reconcile.
- Server-authoritative HitSources as tick-stamped events; server-owned props + interpolation.
- Ranged hit claims + server validation with lag compensation (coarse regions).
- Predicted projectile spawning with id matching.
- Remote character interpolation; `PvPRules` enforcement.
- Test with Fish-Net latency simulator.

---

## Later / deferred

- Traversal movement modes: glide, climb, grapple, wall-run, mantle.
- ComboExtension and Trigger skill effects.
- Loadout swap mid-combo + switch attacks.
- Slot tiers (`maxTier`).
- Partial ragdoll on launches.
- Node-based combo-graph editor; in-game inventory UI.
- Lightweight swarm-enemy sim variant.
