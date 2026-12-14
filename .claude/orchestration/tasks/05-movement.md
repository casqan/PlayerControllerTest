# M1 / 05 — Movement (handoff)

Branch: `m1/05-movement` (from `feature/M1`), not merged/pushed.
Commits: 8a52585 (modes, jump, composer, tuning data), cb68dce (EditMode + PlayMode tests).

## Files
```
Assets/Game/Character/Sim/
  Systems/MovementModes.cs       IMovementMode (Design/03), MovementModes registry (static readonly, stateless instances),
                                 GroundedMovementMode, SprintMovementMode, AirborneMovementMode, Locomotion (stick, speed curve, Steer)
  Systems/MovementModeSystem.cs  phase 7: grounding/landing, ceiling, jump + variable-jump cut, coyote, Grounded<->Sprint, mode tick,
                                 JumpSpeed(tuning, dt), Jumped/Landed events
  Systems/VelocityComposer.cs    phase 8: planar compose, gravity x GravityScale once, terminal speed, external decay
  Tables/SimTuning.cs            + MovementTuning ([Serializable], padding-free, Validate()), SimTuning.Movement
  Tables/SimTables.cs            ctor validates MovementTuning (throws ArgumentException)
  State/CharacterState.cs        MovementState.Reserved -> JumpFlags (MovementJumpFlags.JumpCutAvailable); size unchanged
  SimConstants.cs                Gravity const removed (now MovementTuning.Gravity)
  Core/WorldSimulation.cs        PhaseMovementMode / PhaseVelocity call the systems
Assets/Game/Character/Data/SimTuningAsset.cs   + embedded `movement` (MovementTuning) field, Movement property, OnValidate warning
Assets/Game/Character/Tests/EditMode/MovementTests.cs (19 tests + StickyGroundTestMotor, LedgeTestMotor)
Assets/Game/Character/Tests/EditMode/SimulateWorldTests.cs (MovesAndLands test now drives the stick)
Assets/Game/Character/Tests/PlayMode/KccMovementTests.cs (4 tests), KccMotorTests.cs (torture: inputs, gravity on both)
```

## Phase wiring (per tick, per character in id order)
7 MovementMode (`MovementModeSystem.Tick(ref c, input, ctx, ref world.Events)`):
1. Grounding from the *previous* motor step: `motorGrounded = IsStableOnGround && UngroundTicks == 0`.
   Airborne + motorGrounded -> Land (VerticalVelocity=0, JumpCount/AirDodgeCount/JumpFlags=0, mode Grounded, emit Landed).
   Ground mode + !motorGrounded -> Airborne (ModeEnteredTick = tick).
2. Airborne + last tick's MotorHits.HitCeiling + rising -> VerticalVelocity = 0.
3. Jump Press intent (not frozen) and (ground mode or coyote) -> VerticalVelocity = JumpSpeed, UngroundTicks = max(cur, JumpUngroundTicks),
   JumpCount++, JumpCutAvailable, mode Airborne, emit Jumped. Otherwise variable-jump cut: rising + JumpCutAvailable + Jump not held
   -> VerticalVelocity *= JumpReleaseVelocityFactor once (flag cleared at apex too).
4. Ground modes: Sprint if `SprintMovementMode.CanEnter` (Dodge held, HoldTicks(Dodge) >= SprintHoldTicks, stick outside dead zone) else Grounded;
   CharacterFlags.Sprinting follows. Airborne keeps the Sprinting flag it took off with (air target speed = SprintSpeed).
5. Active mode Tick -> Movement.LocomotionVelocity, DesiredRotation (turn toward input dir at turn rate), GravityScale
   (ground: GroundedGravityScale and **VerticalVelocity = 0**; air: Rising/FallingGravityScale). CharacterFlags.Airborne follows.
8 Velocity (`VelocityComposer.Tick`): planar = Loco x LocomotionWeight + actionMotion(0, M2) + External.Planar;
   VerticalVelocity += Gravity x GravityScale x dt x timeScale; clamp >= -TerminalFallSpeed; External.Planar decays toward 0
   by ExternalGroundFriction (ground modes) / ExternalAirDrag (airborne) x dt x timeScale (after use, so an impulse applies fully on its first tick).
Accel/turn are scaled by the entity time scale; hit-stop freezes locomotion, gravity, decay, jumps and jump cuts.
Locomotion: dir = Euler(0, cameraYaw, 0) * (stick.x, 0, stick.y) normalized; magnitude rescaled past MoveDeadZone;
speed 0..RunStickThreshold -> 0..WalkSpeed, then linear to RunSpeed at full stick. MoveTowards target with acceleration when
speeding up in a non-opposing direction, else deceleration.

## Tuning (MovementTuning.Default, all placeholders; authored on SimTuningAsset, hashed in ContentHash)
Gravity -19.62 m/s², TerminalFallSpeed 40, GroundedGravityScale 0, RisingGravityScale 1 (must be > 0), FallingGravityScale 1,
WalkSpeed 2, RunSpeed 6, SprintSpeed 9, RunStickThreshold 0.6, MoveDeadZone 0.1, GroundAcceleration 40, GroundDeceleration 50,
GroundTurnRate 1080°/s, AirAcceleration 15, AirDeceleration 4, AirTurnRate 360°/s, JumpHeight 1.5 m, JumpReleaseVelocityFactor 0.45,
ExternalGroundFriction 30 m/s², ExternalAirDrag 3 m/s², SprintHoldTicks 20, JumpUngroundTicks 3, CoyoteTicks 0.
JumpSpeed = sqrt(2·a·h) + a·dt/2 (a = -Gravity·RisingGravityScale): the +a·dt/2 compensates semi-implicit integration, apex within ~1 mm of JumpHeight.

## Events
- `Jumped`: tick of the jump, Position = take-off, Param0 = 0, ParamF1 = initial vertical speed.
- `Landed`: tick the movement phase sees ground (one tick after the motor step that landed), Position = current position,
  ParamF0 = downward speed at impact (>= 0), Param1 = airborne ticks (tick - ModeEnteredTick of Airborne).
Both via SimEvents.Create + Emit (content-derived id, no source action). Covered by the rollback torture tests (events are hashed).

## Design ambiguities + resolutions
- **Grounded vertical**: ground modes set VerticalVelocity = 0 every tick and supply GravityScale 0 (data). KCC ground snapping keeps the
  capsule on the ground; any vertical velocity while stable-grounded is re-projected by KCC (`GetDirectionTangentToSurface * magnitude`)
  into planar speed — that was the ~60 m/s sliding bug. Jumps/launches must set UngroundTicks (Design/03 already says so).
- **Landing detection** uses the previous motor step's grounding in phase 7 (not MotorHits.Landed), so Landed fires one tick after
  the motor contact. Impact speed is the unscaled sim VerticalVelocity, not the time-scaled motor value.
- **Sprint**: Design/03 says "hold Dodge after a dodge" (Hold intent). No dodge action in M1, so sprint = Dodge held >= SprintHoldTicks
  (own tuning value, default 20 = input default hold threshold) while the stick is outside the dead zone. Sprint is its own
  MovementModeId (Sprint) + CharacterFlags.Sprinting. M2 should gate entry on "after a dodge" via the action system.
- **IMovementMode signature**: Design/03's `Tick(ref s, in i, in ctx, out planar, out gravityScale)` kept (Vector3 instead of float3);
  `CanEnter` gained `in TickInput, in SimContext` (sprint needs stick + tuning). Transitions are centralized in MovementModeSystem.
- **Coyote time / fall gravity multiplier / terminal speed**: not in the design. Implemented as data with neutral defaults
  (CoyoteTicks 0 = off, FallingGravityScale 1) and TerminalFallSpeed 40 m/s.
- **External decay**: Design/06 says friction grounded / drag airborne; implemented as linear decay (m/s²). Curves later.
- **Jump without buffering**: a Jump press one tick before landing is lost in M1; the M2 input buffer fixes that (Jump in the entry table).
- **Landing recovery for long falls** (Design/03) needs an action (M2); the Landed event carries impact speed + airborne ticks for it.
- **Spawn grounding**: a fresh character has IsStableOnGround = 0, so the first tick goes Airborne and lands one tick later with a tiny
  Landed event. Tests set the grounding bytes at spawn; the runner (task 06) may want to do a settle step or ignore small landings.
- Time scale scales locomotion uniformly (Design/08 "configurable per modifier" left for M2/M4).

## Tests
Compile clean (console: only Unity AI NoSubscription). sim-purity hook: all touched sim files pass (verified it flags a probe file).
EditMode **108/108** passed (19 new MovementTests: spawn-in-air -> Airborne -> single Landed with payload; grounded VerticalVelocity
stays 0 for 600 ticks with zero drift; gravity applied exactly once; terminal speed; full jump apex = JumpHeight ±0.03 + one Jumped;
Jumped payload; variable jump (tap < 0.5×full, tap < mid < full); UngroundTicks vs a sticky-ground motor; coyote on/off with a
ledge motor; camera-relative run speed + facing; analog walk speed; deceleration to zero; sprint only after Dodge held >= threshold,
ends on release, no sprint without stick; hit-stop freezes; external add + friction decay; tuning padding-free/hashed/validated;
two-run determinism 600 ticks (with >5 jumps/landings); rollback torture 600 ticks depth 1–8, zero divergences).
PlayMode **12/12** passed (run unfiltered): new KccMovementTests — standing still 900 ticks on KCC: grounded, VerticalVelocity 0,
drift < 1e-4 m; run/sprint/jump/land (BaseVelocity = run/sprint speed, apex ≈ JumpHeight ±0.08, one Jumped + one Landed);
variable jump with KCC; rollback torture 2 characters under gravity with stick/jump/dodge input, 400 ticks, zero divergences.
Existing `SimRunner_RollbackTorture_WithRealKcc_HasZeroDivergences` now drives both characters by input with gravity on (e1 workaround removed);
still blocked by the wall and zero divergences. Layout guard passes (CharacterState size unchanged).
Unity noise (EditorSettings.asset, ProjectSettings.asset) reverted.

## Questions for user
1. Grounded GravityScale 0 + VerticalVelocity reset (vs. gravity with a small ground-stick velocity): OK? Decision-Log candidate.
2. Sprint in M1 = hold Dodge >= 20 ticks while moving (no "after a dodge" yet). Confirm, and should the threshold reuse the input
   DefaultHoldThresholdTicks instead of its own SprintHoldTicks?
3. Coyote time (default off), fall gravity multiplier (default 1), terminal fall speed 40 m/s — want non-neutral defaults for feel?
4. All speeds/accels/jump values are placeholders (see Tuning) — provide targets when tuning starts.

## Review

**Verdict: APPROVED, merged `--no-ff` into feature/M1. No fix commits were needed.**

Verified: compile clean (console shows only Unity AI NoSubscription). EditMode 108/108 and PlayMode 12/12 pass (unfiltered). Unity noise (ProjectSettings.asset, EditorSettings.asset) reverted.

Findings
- Hard rules: MovementModeSystem, the modes and VelocityComposer are stateless and act on `ref CharacterState`. The mode singletons are immutable `static readonly`. There is no Unity time; all tuning lives in `MovementTuning`, which is baked into SimTables, validated and hashed raw; Gravity was moved out of SimConstants. The phases loop over slots in order. Jumped/Landed go through `SimEvents.Create` with content-derived ids and are emitted only from sim phases, so a replay reproduces them and does not emit them twice (the torture tests hash events).
- Design/03: the composition formula matches exactly (action motion is 0 until M2). Gravity × GravityScale × dt is applied once, in VelocityComposer, then clamped to terminal speed. External decay is applied after use. Jumps set UngroundTicks, as Design/03 requires.
- Jump math: v0 = sqrt(2ah) + a·dt/2 leaves an apex error of about h - a·dt²/8 (≈0.7 mm). That is correct for semi-implicit integration. The early-release cut is applied once while rising and expires at the apex.
- Landing: grounding is read from the previous motor step, so Landed fires one tick late. That is acceptable, because the Landed event and landing recovery are cosmetic or M2 work. One residual: on the motor step that touches down, KCC still receives that tick's downward velocity, which can re-project into a 1-tick slide on slopes. Low priority; watch for it on slopes in task 06/07.
- Time scale (Design/08): gravity, decay, accel/turn and motion are scaled, and v0 is not (it is an instantaneous set), so arcs under slow-mo match the normal arcs, only slower. Jumps and cuts are suppressed while frozen. Coyote and Landed airborne ticks count world ticks; under slow-mo, coyote should arguably count scaled ticks (nit, revisit when coyote is enabled).
- Sprint: a documented M1 stand-in. M2 MUST change it so a Dodge press triggers the dodge action and sprint is only the Hold continuation after a dodge (Decision #56). Today, holding Dodge from a run sprints without a dodge.
- Tests are meaningful: exact per-tick gravity delta, apex vs tuned height, tap < mid < full, sticky-ground motor vs UngroundTicks, ledge motor for coyote, hit-stop freeze, determinism and rollback torture. The task-08 torture test no longer overrides GravityScale, and both entities are input-driven under the real modes, so gravity is truly on for both.

Recommendations on the questions
1. Ground GravityScale 0 + VerticalVelocity reset: accept. It is the standard KCC pattern (snapping owns vertical motion while stable). Add a Decision-Log row and a line in Design/03 under "Velocity composition", because Design/03 implies that gravity always integrates.
2. Sprint threshold: in M1, keep SprintHoldTicks separate. In M2, drive sprint from the Hold intent after a dodge, either through a Design/05-style "Hold ≥ N" transition or the input DefaultHoldThresholdTicks, then delete SprintHoldTicks so there is one source of truth.
3. Coyote/fall gravity: keep the neutral defaults until feel tuning. Suggested starting points for action-game feel: CoyoteTicks 5–6, FallingGravityScale ~1.6–2.0 (faster fall, NieR/WuWa style), terminal speed 40 is fine. Settle the coyote clock (scaled vs world) before enabling it.
