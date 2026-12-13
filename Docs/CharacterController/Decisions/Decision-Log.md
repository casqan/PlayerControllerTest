# Decision Log

Record of the design interview (2026-12-13). Each entry: question → chosen option → short rationale. Rejected alternatives are listed for future reference.

Rows 34–63 come from the design review of 2026-12-13 (five parallel reviews, then a decision interview). Earlier rows they change are marked *superseded* or *amended*, so the history stays readable.

| # | Topic | Decision | Rejected alternatives | Doc |
|---|---|---|---|---|
| 1 | Authority model | Server-authoritative + client prediction/reconciliation; kinematic, tick-driven controller | Client-auth movement; server-only with interpolation | 01 |
| 2 | Netcode | Netcode-agnostic sim core; **Fish-Net** adapter later; local-only prototype first; open source preferred | NGO, Netcode for Entities, Photon Fusion, custom | 01, 15 |
| 3 | Collision layer | **KCC** (St-Amand) as collision/motor; sim decides velocity | Unity `CharacterController`; custom collide-and-slide | 03 |
| 4 | Motion source | **Baked root motion** read by sim; code curves fallback; Animator purely cosmetic — *amended by #46* | Live Animator root motion; code-only | 13 |
| 5 | Action representation | Data-driven `ScriptableObject` timelines with tagged windows in ticks + optional C# hooks | Animator states + events; code state classes | 04 |
| 6 | Tick rate | **60 Hz**, actions authored in 60 Hz ticks | 30 Hz, 50 Hz | 01 |
| 7 | Execution hierarchy | Global tiers + per-action cancel windows; `Forced` overrides unless armor/invuln — *amended by #39* | Cancel windows only; priorities only | 04 |
| 8 | Input buffer | Single slot, equal/higher tier replaces, buffer windows (Evade always), 12-tick default expiry — *amended by #38, #40* | FIFO queue; last-input-wins without tier rule | 04 |
| 9 | Combo structure | Per-moveset combo graph: ordered conditional transitions + entry table — *amended by #42* | Linear chains; tag/query system | 05 |
| 10 | Impulse response | External velocity channel + poise-gated reaction tiers — *amended by #51* | Pure physics; pure canned reactions | 06 |
| 11 | Rigidbody interactions | Kinematic shove with faked mass penalty; props affect character only via `HitSource` — *superseded by #36* | Mass-aware push; full contact momentum | 03, 06 |
| 12 | Hit detection | Melee: swept data-defined shapes (bone-path baked) vs body capsule. Ranged: per-bone colliders — *amended by #48* | Bone colliders for melee; non-swept overlaps | 07 |
| 13 | Ranged hit authority | Client detects vs bone colliders; server validates vs lag-compensated baked coarse regions | Server-run Animators; coarse regions only | 07 |
| 14 | Projectiles | Sim-stepped ballistic projectiles, sweep collision, scripted bounces; hitscan = ∞ speed — *amended by #48* | Unity rigidbody projectiles | 07 |
| 15 | Movement scope | Core + Action+ in prototype; Traversal deferred; pluggable `MovementMode`s | Full WuWa traversal now | 03 |
| 16 | Perfect dodge | Counter flags + self-buff + local cosmetic slow-mo; real per-entity slow on PvE targets; per-entity deterministic time scale | No reward; global slow-mo | 08 |
| 17 | Targeting | Soft targeting default, optional hard lock-on, hip-fire auto-aim + OTS free aim; camera yaw/pitch in input; Cinemachine 3 | Lock-on only; soft only | 09 |
| 18 | NPCs | Same sim core, swappable input sources; dummy + basic melee enemy | Separate enemy controller | 12 |
| 19 | Resources | Generic data-driven pools (stamina, energy, cooldowns); per-action costs/requirements; perfect dodge refunds stamina | No resources; dodge-chain limiter | 10 |
| 20 | Moveset sources | Composed from base + main weapon + secondary + armor + socketed skills; **gear determines the kit** (Borderlands-like) | One weapon = one moveset | 11 |
| 21 | Skill types | Typed effects: Active, ActionModifier, Passive (prototype); ComboExtension, Trigger (planned) | Active + passive only | 11 |
| 22 | Slot compatibility | Visible slot types + optional equipment-tag requirements; slots rolled per item instance; reserved `maxTier` | Types only; tags only | 11 |
| 23 | Skill bar | Player-assigned; default 4 + Ultimate; configurable count; multiple pages via modifier keys; full rebinding — *amended by #56* | Fixed mapping per equipment slot | 02, 11 |
| 24 | Skill conflicts | Replacement conflicts blocked at socket time; augments stack via `stackGroup`/`stackRule`; fixed merge order; cached composition — *amended by #55* | Priority resolution for everything | 11 |
| 25 | Animation playback | Custom Playables graph; Animation Rigging for IK | Animator Controller + overrides; Animancer (paid) | 13 |
| 26 | State representation | Unmanaged structs, stateless systems, data by ID, ring-buffer snapshots; no bit-exact determinism — *amended by #35* | C# object graphs with Clone; Unity ECS | 01 |
| 27 | Rollback testing | Local loop + rollback torture mode with state hashing; tick-stamped deduplicated event pipeline — *amended by #47, #63* | Pure local loop; custom latency harness | 01, 14 |
| 28 | Hit-stop | Simulated per-entity; timeline frozen, buffering continues; attacker always; victim simulated in PvE, cosmetic in PvP — *amended by #53* | Cosmetic only; global time scale | 08 |
| 29 | Input format | Raw per-tick bitmask + latch bits + quantized axes/camera; sim derives edges; gamepad + KB/M; runtime rebinding; pages resolved before sim | High-level intent events | 02 |
| 30 | Tooling | Timeline editor with scrubbing, baking tools, debug overlay w/ transition reasons, inspector-based graphs, socketing debug panel | Inspector only; node editor now | 14 |
| 31 | Build order | M1 Foundation → M2 Actions → M3 Combat/Physics → M4 Action+/AI → M5 Ranged → M6 Gear → M7 Fish-Net; **feel first** — *amended by #50* | Gear earlier | Implementation |
| 32 | KCC licensing | KCC under Asset Store EULA accepted (private repo, no redistribution), isolated behind `ICharacterMotor` — *amended by #49(i)* | OpenKCC (MIT); custom motor | 03, 15 |
| 33 | Ragdolls | Cosmetic ragdoll on death only; launches stay animation-driven | No ragdolls; partial ragdoll blend | 13 |
| 34 | World tick | `SimulateWorld`: each step of the per-tick order is a phase over all entities in entity-id order; cross-entity effects go through a world queue applied by the Reactions phase | Per-character `Simulate` with direct cross-entity writes; apply effects at start of next tick | 00, 01 |
| 35 | World snapshot | One blittable `WorldState` (characters, projectiles + free-list, sim props, pending queue, counters), rolled back per world tick, hashed over raw bytes; built in M1 | Per-character snapshots only; field-by-field hashing; add world state in M3 | 01 |
| 36 | Physics under rollback | KCC collides only with static geometry + sim-owned kinematic props (restored on rollback). Dynamic rigidbody props are cosmetic, on a layer the sim never queries, shoved by a presenter proxy; the sim-side mass penalty is dropped | Restore every collider + `SyncTransforms` per replayed tick; rollback-capable PhysX props | 01, 03, 06, 13 |
| 37 | Melee netcode | Favour the attacker: client predicts its own side of a hit; claim carries view tick; server rewinds targets (cap 200 ms), validates, applies victim effects at the current tick; remote victims never predicted | Predict and roll back remote victims; round-trip delay on every hit | 01, 07 |
| 38 | Clocks | Own-action timing (windows, combo timing, buffer expiry, `JustPerfectDodged`, re-hit interval) in scaled action ticks; status durations and cooldowns in world ticks; windows fire on crossing with catch-up | Everything in world ticks; everything in scaled ticks | 04, 08 |
| 39 | Cancel authority | `Cancel` allow-lists are the only authority; tiers only provide default allow-lists; `Forced` is the one hard rule (blocked only by Invulnerable or unbroken SuperArmor) | "Lower tiers never interrupt higher ones" as a veto | 04 |
| 40 | Tap vs hold | If a hold transition exists in context, a press waits to become a Tap (released before threshold) or Hold (threshold reached) intent; expiry starts at intent creation; Release intents; intra-tick taps produce a Released edge | Press fires immediately and hold is a separate later intent | 02, 04, 05 |
| 41 | Resource gating | Requirements are part of matching; a failing transition is skipped and the next tried; costs paid at OnStart, never refunded on cancel | Check after matching and drop; refund on cancel | 04, 05, 10 |
| 42 | Entry-table fallback | If no transition of the current action matches, resolution falls back to the entry table (still gated by the cancel window) | Every action repeats dodge/jump transitions | 04, 05 |
| 43 | Health | Health is a `ResourceState` pool; 0 → `Death` in Reactions; Death ignores SuperArmor, respects Invulnerable | Separate health struct; health outside the sim | 06, 10 |
| 44 | AI location | AI runs outside the sim, server-only, as an `IInputSource`; its `TickInput` is recorded and replayed on rollback; AI state never rolled back | AI inside the sim with snapshotted `AIState` | 12 |
| 45 | Stable IDs | Authored stable integer IDs from a registry (GUID → int, never reused); content hash compared on connect; composed moveset id = hash of item + skill ids | Build-order / asset-order indices | 01, 11, 14 |
| 46 | Motion source (revised) | Code curves are the primary motion source from M2 (Kevin Iglesias combat clips are in-place); baked root motion optional for clips that have it | Source root-motion clips before M2 | 13 |
| 47 | Event identity | `EventId` = hash(entity, tick, type, source action, window index); presenter keeps per-tick event sets and diffs them after replay | Ordinal per-tick counter + dedup only | 01, 13 |
| 48 | Smaller rules | (a) Flinch is cosmetic only, removed from Forced; (b) hit-stop lives only in `TimeScaleState`; (c) seconds → ticks (12°/tick, 90 ticks); (d) hitscan = flag + max range; (e) sim projectiles hit coarse regions / capsule, bone colliders only for client claims; (f) hit registry per Hitbox window, 16 entries, overflow = not hit; (g) `PvPRules` resolved per hit, self-damage only with `AffectsSelf`; (h) SOs baked to immutable tables at load; (j) Gear depends on Sim; (k) combo directions classified at fire time; (l) same-tick conflicts: tier, then Evade > Ultimate > Skill > Heavy > Light | — | 01–11 |
| 49 | KCC repository hygiene | (i) KCC gitignored or in a private submodule from the first M1 commit | Rely on discipline | 03, 15 |
| 50 | Foundations first | M1: `WorldState`, world-phase tick, raw-byte hashing, event identity + diffing, ID registry. M2: fixed-point `TimeScaleState`. Sprint drain moves to M3 | Retrofit in M3/M4 | Implementation |
| 51 | Character collision | Characters don't block each other in KCC; a soft-separation phase pushes overlapping pairs apart symmetrically in id order, weighted by mass class | KCC blocking between characters; pass-through | 03 |
| 52 | Vertical velocity | Single `VerticalVelocity` in `MotorState` with per-tick `GravityScale` (mode → action → reaction); external channel planar only; impulses set vertical velocity; `UngroundTicks` drives KCC ForceUnground | Gravity in both mode and external channel; additive vertical impulses | 03, 06 |
| 53 | Hit-stop semantics | Hit-stop = scale 0: action time, gravity, external decay, locomotion and buffer expiry freeze; status durations continue; `PendingImpulse`; overlaps take the longer; modifiers multiply, clamp [0.25, 2.0]; PvE victims freeze in sim, PvP victims cosmetic, PvP attacker freeze shortened | Partial freeze; stacking hit-stops | 08 |
| 54 | Equipment changes | Tick-stamped `SimCommand`, applied only in Locomotion and out of combat; writes `ComposedMovesetId`; composition prepared before the tick; combat weapon swap later as a Forced swap action | Equip as out-of-sim state; allow mid-action equip | 02, 11 |
| 55 | Merge semantics | Collision = same from-action + trigger + conditions → replaced in place; new transitions prepended; Replacement remaps every reference; Replacement conflicts checked at socket and equip time; one `stackRule` per group, `Unique` = highest magnitude, `Add` sums, groups multiply; action-speed passives are runtime time-scale modifiers | Append; conflicts at socket time only | 11 |
| 56 | Input gaps | Sprint = hold Dodge after a dodge; Jump in entry table, jump-cancel via allow-lists; latched `TargetSwitch` in `TickInput`; hard cap 8 skill slots; `AimMode` flag dropped | Dedicated sprint button; per-page unlimited slots | 02, 03, 09, 11 |
| 57 | Combat feature scope | Just-frame inputs M2; `PerfectDefense` window (Dodge/Parry) and dodge-offset combo memory M4; party swap and enemy-step deferred | Everything in M2; no parry | 04, 05, 08 |
| 58 | Wall / ground impacts | Per-reaction `OnWallImpact` / `OnGroundImpact`: Stop, Reflect(coef), ForcedAction(id); consumed in Reactions from `MotorHits`; M3 | Keep pushing into walls; hard-coded bounce | 06 |
| 59 | Ledges and lunges | Per-action `StopAtLedge` (default true grounded) and `StopOnTargetContact`, enforced by the velocity composer; M2 | Always let motion carry off ledges | 03, 04 |
| 60 | Scale budget | Server: 100 combatants per zone, ≤ 5 ms sim per tick; client re-sims own character + projectiles only, ≤ 16 ticks/frame, hard snap beyond; M4 stress-scene criterion; Fish-Net observers in M7 | No budget until M7 | 01, 12, 14 |
| 61 | Wire format | Owner gets full `CharacterState` (delta-compressed); reconcile on mismatch only (1 cm, discrete exact); remotes get ~24-byte presentation subset; ≤ 64 kbps per client with 20 visible | Partial-state reconcile; full state for everyone | 01 |
| 62 | Presentation rules | Animation Rigging injected into our graph and evaluated manually; mispredicted action → 4-frame crossfade at the corrected tick; cosmetic freezes hold pose and root together | RigBuilder's own graph; snap on misprediction | 13 |
| 63 | Testability | Torture mode every tick, random depth 1–8, seeded; "feel" criteria signed off by owner plus measurable proxies (first-legal-tick firing, zero dropped inputs); M7 gets measurable done criteria; open items get owner + milestone | Unparameterised torture mode; feel-only criteria | 01, 14, Implementation |

## Open items

Owner: project owner, unless noted.

| Item | Target |
|---|---|
| ~~Fish-Net: verify whether client-side prediction requires Pro~~ — resolved 2026-12-13: prediction is free (Apache 2.0); see Design/15. Remaining: decide on Pro purchase (Network LOD, code stripping); confirm Pro seat terms | Before M7 |
| Exact tuning values (poise thresholds, impulse multipliers, perfect-defense window length, buffer expiry per action, mass classes, out-of-combat delay for equipping) | M2–M4 playtests |
| Swept melee on fast rotating arcs: sub-step sweeps by angular delta? | M3 |
| Moving platforms (sim-owned kinematic movers): confirm in scope for the prototype or defer with traversal | M3 |
| `MaxCharacters` / `MaxProjectiles` / `MaxProps` capacities per zone | M4 (stress scene) |
