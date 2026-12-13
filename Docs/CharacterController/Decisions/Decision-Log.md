# Decision Log

Record of the design interview (2026-12-13). Each entry: question → chosen option → short rationale. Rejected alternatives are listed for future reference.

| # | Topic | Decision | Rejected alternatives | Doc |
|---|---|---|---|---|
| 1 | Authority model | Server-authoritative + client prediction/reconciliation; kinematic, tick-driven controller | Client-auth movement; server-only with interpolation | 01 |
| 2 | Netcode | Netcode-agnostic sim core; **Fish-Net** adapter later; local-only prototype first; open source preferred | NGO, Netcode for Entities, Photon Fusion, custom | 01, 15 |
| 3 | Collision layer | **KCC** (St-Amand) as collision/motor; sim decides velocity | Unity `CharacterController`; custom collide-and-slide | 03 |
| 4 | Motion source | **Baked root motion** read by sim; code curves fallback; Animator purely cosmetic | Live Animator root motion; code-only | 13 |
| 5 | Action representation | Data-driven `ScriptableObject` timelines with tagged windows in ticks + optional C# hooks | Animator states + events; code state classes | 04 |
| 6 | Tick rate | **60 Hz**, actions authored in 60 Hz ticks | 30 Hz, 50 Hz | 01 |
| 7 | Execution hierarchy | Global tiers + per-action cancel windows; `Forced` overrides unless armor/invuln | Cancel windows only; priorities only | 04 |
| 8 | Input buffer | Single slot, equal/higher tier replaces, buffer windows (Evade always), 12-tick default expiry | FIFO queue; last-input-wins without tier rule | 04 |
| 9 | Combo structure | Per-moveset combo graph: ordered conditional transitions + entry table | Linear chains; tag/query system | 05 |
| 10 | Impulse response | External velocity channel + poise-gated reaction tiers | Pure physics; pure canned reactions | 06 |
| 11 | Rigidbody interactions | Kinematic shove with faked mass penalty; props affect character only via `HitSource` — fun over realism | Mass-aware push; full contact momentum | 03, 06 |
| 12 | Hit detection | Melee: swept data-defined shapes (bone-path baked) vs body capsule. Ranged: per-bone colliders | Bone colliders for melee; non-swept overlaps | 07 |
| 13 | Ranged hit authority | Client detects vs bone colliders; server validates vs lag-compensated baked coarse regions | Server-run Animators; coarse regions only | 07 |
| 14 | Projectiles | Sim-stepped ballistic projectiles, sweep collision, scripted bounces; hitscan = ∞ speed | Unity rigidbody projectiles | 07 |
| 15 | Movement scope | Core + Action+ in prototype; Traversal deferred; pluggable `MovementMode`s | Full WuWa traversal now | 03 |
| 16 | Perfect dodge | Counter flags + self-buff + local cosmetic slow-mo; real per-entity slow on PvE targets; per-entity deterministic time scale | No reward; global slow-mo | 08 |
| 17 | Targeting | Soft targeting default, optional hard lock-on, hip-fire auto-aim + OTS free aim; camera yaw/pitch in input; Cinemachine 3 | Lock-on only; soft only | 09 |
| 18 | NPCs | Same sim core, swappable input sources; dummy + basic melee enemy | Separate enemy controller | 12 |
| 19 | Resources | Generic data-driven pools (stamina, energy, cooldowns); per-action costs/requirements; perfect dodge refunds stamina | No resources; dodge-chain limiter | 10 |
| 20 | Moveset sources | Composed from base + main weapon + secondary + armor + socketed skills; **gear determines the kit** (Borderlands-like) | One weapon = one moveset | 11 |
| 21 | Skill types | Typed effects: Active, ActionModifier, Passive (prototype); ComboExtension, Trigger (planned) | Active + passive only | 11 |
| 22 | Slot compatibility | Visible slot types + optional equipment-tag requirements; slots rolled per item instance; reserved `maxTier` | Types only; tags only | 11 |
| 23 | Skill bar | Player-assigned; default 4 + Ultimate; configurable count; multiple pages via modifier keys; full rebinding | Fixed mapping per equipment slot | 02, 11 |
| 24 | Skill conflicts | Replacement conflicts blocked at socket time; augments stack via `stackGroup`/`stackRule`; fixed merge order; cached composition | Priority resolution for everything | 11 |
| 25 | Animation playback | Custom Playables graph; Animation Rigging for IK | Animator Controller + overrides; Animancer (paid) | 13 |
| 26 | State representation | Unmanaged structs, stateless systems, data by ID, ring-buffer snapshots; no bit-exact determinism | C# object graphs with Clone; Unity ECS | 01 |
| 27 | Rollback testing | Local loop + rollback torture mode with state hashing; tick-stamped deduplicated event pipeline | Pure local loop; custom latency harness | 01, 14 |
| 28 | Hit-stop | Simulated per-entity; timeline frozen, buffering continues; attacker always; victim simulated in PvE, cosmetic in PvP | Cosmetic only; global time scale | 08 |
| 29 | Input format | Raw per-tick bitmask + latch bits + quantized axes/camera; sim derives edges; gamepad + KB/M; runtime rebinding; pages resolved before sim | High-level intent events | 02 |
| 30 | Tooling | Timeline editor with scrubbing, baking tools, debug overlay w/ transition reasons, inspector-based graphs, socketing debug panel | Inspector only; node editor now | 14 |
| 31 | Build order | M1 Foundation → M2 Actions → M3 Combat/Physics → M4 Action+/AI → M5 Ranged → M6 Gear → M7 Fish-Net; **feel first** | Gear earlier | Implementation |
| 32 | KCC licensing | KCC under Asset Store EULA accepted (private repo, no redistribution), isolated behind `ICharacterMotor` | OpenKCC (MIT); custom motor | 03, 15 |
| 33 | Ragdolls | Cosmetic ragdoll on death only; launches stay animation-driven | No ragdolls; partial ragdoll blend | 13 |

## Open items

- ~~Fish-Net: verify whether client-side prediction requires Pro~~ — resolved 2026-12-13: prediction is free (Apache 2.0); see Design/15 for the Pro feature list. Remaining: decide on Pro purchase (Network LOD, code stripping) before MMO-scale tests; confirm Pro seat terms.
- Exact tuning values (poise thresholds, impulse multipliers, perfect-dodge window length, buffer expiry per action) — to be established during M2–M4 playtesting.
