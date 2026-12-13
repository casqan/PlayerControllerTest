# Implementation Order

Guiding rule: **the game must feel good first; gear composition comes after.** Each milestone ends in something playable with explicit done criteria. Design details live in `../Design/`.

Foundations that are expensive to retrofit (world state, hashing, event identity, stable IDs, time-scale accumulation) are built **first**, even where the features using them come later.

"Feel" criteria are signed off by the project owner in a playtest; each also has a measurable proxy.

---

## M1 — Foundation

**Scope**
- Folder + assembly definition structure (see Design/00); remove placeholder stubs `Assets/Scripts/CharcaterController.cs` and `Assets/Scripts/PlayerController.cs`.
- KCC folder **gitignored or in a private submodule** before the first commit that contains it.
- 60 Hz `LocalTickRunner`, `Physics.simulationMode = Script`, render interpolation.
- **`WorldState`** (characters, projectile array + free-list, props, pending queue) and the **world-phase tick** (`SimulateWorld`, phases over all entities in id order).
- `CharacterState` structs, world snapshot + input-history ring buffers, **raw-byte state hashing**.
- **Stable ID registry** tool + baked runtime data tables + content hash.
- **`SimEvent` pipeline** with content-derived `EventId` and presenter per-tick set diffing.
- `TickInput` + `PlayerInputSource` (gamepad + KB/M), edge derivation including intra-tick taps.
- KCC import + `ICharacterMotor` adapter in manual simulation; `MotorState` mirrors KCC's full state; KCC collides with static geometry only.
- Movement modes: Grounded, Airborne. Walk/run, sprint (**no stamina drain yet**), variable jump, fall, landing. Single `VerticalVelocity` + `GravityScale`, `UngroundTicks`.
- Cinemachine 3 free-look camera; camera yaw/pitch in `TickInput`.
- Rollback torture mode (every tick, random depth 1–8, seeded).
- Unit-test + determinism-test scaffolding.

**Done when:** you can run around, sprint and jump smoothly; rollback torture mode reports **zero divergences** over a 10-minute session; the determinism test replays a recorded input log to an identical hash.

Design refs: 00, 01, 02, 03, 09 (camera), 14 (torture mode, tests, ID registry), 15.

---

## M2 — Action System

**Scope**
- `ActionDefinition` timelines with windows; action runner with window-crossing catch-up.
- **Fixed-point `TimeScaleState`** and scaled `ElapsedTicks` (16.16), modifier combination rule. Hit-stop and slow use it later without changing the snapshot layout.
- Cancel allow-lists as the only cancel authority; tier default allow-lists; override flags.
- Single-slot input buffer: tier rule, buffer windows, Evade exception, expiry in scaled action ticks, same-tick priority.
- **Tap / Hold / Release intents**.
- Combo graph + entry table (including **fallback**) + `MovesetDefinition`; requirements as part of matching (stubbed until M3 resources).
- Just-frame inputs via narrow `Timing` windows.
- **Code-curve motion** (primary); baked root motion tool for clips that have root motion.
- `StopAtLedge` / `StopOnTargetContact` motion flags.
- Playables presenter (locomotion blend + action layer + crossfades, misprediction crossfade).
- Ground dodge with i-frames; sprint entered by holding Dodge.
- Action Timeline editor window with scrubbing preview.
- Debug overlay with transition log (reasons).

**Done when:** a 4-hit sword light string, a heavy string, a charge slash and a dash attack chain fluidly (owner sign-off); dodge cancels exactly at the authored windows; input-log replay shows every buffered intent firing on the **first legal tick** with **zero dropped inputs**; the overlay explains every accepted/rejected/skipped transition; torture mode still reports zero divergences.

Design refs: 02, 04, 05, 08 (time scale), 13, 14.

---

## M3 — Combat & Physics

**Scope**
- Swept melee hitboxes, keyframed shapes, weapon-bone path baking.
- Body capsule hurtboxes, per-Hitbox-window hit registry (16 entries).
- **Health** pool, poise + reaction tiers (Stagger → Knockback → Launch → Knockdown → Death, Get-up with dodge-out); Flinch as a cosmetic presenter layer.
- Planar external velocity channel (friction, drag); vertical impulses set `VerticalVelocity`; juggle `GravityScale`.
- **Wall / ground impact** handling per reaction (Stop / Reflect / ForcedAction).
- **Soft separation** between characters (mass classes).
- `HitSource` (melee, radial explosion) through the world queue; `PvPRules` resolved per hit (teams, `AffectsSelf`).
- Explosive barrels as **sim props**; cosmetic props shoved by the presenter proxy.
- Simulated hit-stop (attacker + PvE victim; PvP victim cosmetic path stubbed via `PvPRules`), `PendingImpulse`, overlap rule.
- Resource system (health, stamina, energy, cooldowns) + action costs/requirements; sprint stamina drain.
- Death + cosmetic ragdoll.
- Training dummy.

**Done when:** you can launch the dummy, juggle it, wall-bounce it, knock it down and blow it (and yourself) up with a barrel; hits feel heavy thanks to hit-stop (owner sign-off); dodges and sprint cost stamina; torture mode reports zero divergences with barrels, projectiles-in-flight and juggles active.

Design refs: 03, 06, 07 (melee), 08 (hit-stop), 10, 12 (dummy), 13 (ragdoll, cosmetic props).

---

## M4 — Action+ & AI

**Scope**
- Double jump, air dodge, air combo hover, launch/juggle air recovery.
- Per-entity time-scale **modifiers** (slow, haste, action-speed) on the M2 machinery.
- **Perfect defense**: `PerfectDefense` window (Dodge and Parry kinds), counter flag + transitions, self-buff, stamina refund, energy gain, attacker slow (PvE), local cosmetic slow-mo.
- **Dodge offset** (combo memory).
- `AIInputSource` (server-only, recorded output) + basic melee enemy (path queries, telegraphed attacks).
- Soft targeting, lunge adaptation, hard lock-on with `TargetSwitch` + Cinemachine group framing.
- **Stress scene** with 100 AI combatants.

**Done when:** fighting the enemy feels good (owner sign-off) — air combos work, perfect-dodge → counter and parry → counter are satisfying, dodge offset resumes the string, soft targeting lands attacks where intended; the stress scene holds **≤ 5 ms of sim per tick** with 100 combatants.

Design refs: 03, 05, 08, 09, 12, 14 (stress scene).

---

## M5 — Ranged

**Scope**
- Per-bone colliders on the cosmetic rig (claim path) + baked coarse hurtbox regions (sim path).
- Projectile system in `WorldState`: ballistic, sweep, bounce/rest, detonation, hitscan (flag + max range).
- Hip-fire auto-aim; over-the-shoulder aim camera; aim IK (Animation Rigging injected into the graph); foot IK.
- Ranged secondary weapon moveset; grenade throw skill (as a hard-wired action until M6).

**Done when:** you can headshot the enemy in aimed mode, hip-fire auto-aims sensibly, a grenade bounces, rolls and launches enemies, and torture mode reports zero divergences with projectiles in flight.

Design refs: 07, 09, 13.

---

## M6 — Gear & Skills

**Scope**
- Item templates/instances, rolled slots (type + reserved `maxTier`), equipment tags.
- `SkillDefinition` with effects: Active, ActionModifier (Replacement + Augment), Passive. Pipeline ready for ComboExtension + Trigger.
- Compatibility checks; Replacement conflicts refused at **socket and equip time**; augment stacking (`stackGroup`, `stackRule`, groups multiply).
- Deterministic moveset composer with the merge semantics of Design/11; `ComposedMovesetId` hash; cache keyed by it.
- Equip / socket changes as tick-stamped **`SimCommand`s**, applied only out of combat in Locomotion.
- Skill bar: player-assigned slots (cap 8), configurable count, multiple pages with modifier keys, runtime rebinding.
- Socketing debug panel.
- Convert grenade throw to a socketable Active skill.

**Done when:** moving a "Dodge → Teleport" skill from boots to chest armor changes your dodge; swapping the main weapon changes your moveset; conflicting replacements are refused with a clear message at socket and equip time; skill pages work on gamepad and KB/M; a rolled-back equip command restores a consistent moveset (torture mode zero divergences).

Design refs: 02, 11, 14.

---

## M7 — Networking (Fish-Net)

**Scope**
- Install free Fish-Net (prediction is free); decide whether to buy Pro for Network LOD / code stripping (see Design/15).
- Fish-Net adapter: `TickInput` + `SimCommand`s → replicate, **full own `CharacterState`** → reconcile (delta-compressed); reconcile tolerance (1 cm, discrete fields exact).
- Remote entities: presentation subset + snapshot interpolation.
- Server-side rewind on our own world snapshot ring: favour-the-attacker melee, ranged claims, perfect-defense checks (cap 200 ms); effects applied at the current tick.
- Server-only AI with recorded inputs.
- Predicted projectile spawning with id matching.
- Interest management with Fish-Net observers; `PvPRules` enforcement.
- Client re-sim budget (own character + own projectiles, ≤ 16 ticks per frame, hard snap beyond).
- Test with Fish-Net latency simulator.

**Done when:** with two clients and a server at a simulated **150 ms RTT and 2% loss**:
- no visible correction on your own character in normal play;
- melee and ranged hits on remote targets register under the favour-the-attacker rules;
- perfect dodge works;
- replaying the server's input log gives **zero hash mismatches**;
- bandwidth stays **≤ 64 kbps per client** with 20 visible combatants.

---

## Later / deferred

- Traversal movement modes: glide, climb, grapple, wall-run, mantle.
- ComboExtension and Trigger skill effects.
- Loadout swap mid-combat (Forced swap action) + switch attacks.
- Party character swap with intro/outro.
- Enemy-step.
- Slot tiers (`maxTier`).
- Partial ragdoll on launches.
- Node-based combo-graph editor; in-game inventory UI.
- Lightweight swarm-enemy sim variant (only if the M4 stress scene misses budget).
