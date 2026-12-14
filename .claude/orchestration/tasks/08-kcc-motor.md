# M1 / 08 — KCC motor (handoff)

Branch: `m1/08-kcc-motor` (from `feature/M1`), not merged/pushed.
Commits: 0d693dd (adapter, KCC asmdef setup, layers), a024a56 (PlayMode tests).

## Files
```
Assets/Game/Character/Motor.KCC/
  Game.Character.Motor.KCC.asmdef   refs: Game.Character.Sim, KinematicCharacterController
  KccCharacterMotor.cs              ICharacterMotor + IDisposable adapter (entity -> host table, mover table)
  KccMotorBridge.cs                 MonoBehaviour ICharacterController on each host (velocity/rotation passthrough, filter, hits)
  KccMotorConfig.cs                 ScriptableObject: capsule, layer masks, slope/step/ledge, solver iterations
  SimPhysicsLayers.cs               layer names + default masks (resolved by name)
Assets/Game/Character/Editor/KccAssemblySetup.cs   menu Tools/Character/Setup KCC Assembly + [InitializeOnLoad] auto-create
Assets/Game/Character/Tests/PlayMode/              Game.Character.Tests.PlayMode.asmdef + KccMotorTests.cs (8 tests)
Assets/ThirdParty.meta, Assets/ThirdParty/README.md(.meta), Assets/ThirdParty/KCC-Setup~/*.asmdef (templates)
ProjectSettings/TagManager.asset (layers), DynamicsManager.asset (collision matrix)
```

## KCC asmdef setup
- KCC Core has no asmdef. Created (inside the ignored folder, not committed):
  `KinematicCharacterController/Core/KinematicCharacterController.asmdef` (name `KinematicCharacterController`, auto-referenced)
  and `Core/Editor/KinematicCharacterController.Editor.asmdef` (Editor-only; needed because a folder named Editor inside an
  asmdef folder is not special and would break player builds).
- Tracked templates: `Assets/ThirdParty/KCC-Setup~/` (the `~` hides them from Unity). README gives the 2 `cp` commands.
- `KccAssemblySetup` (Game.Character.Editor) copies/updates them from the templates (menu + InitializeOnLoad when missing).
  Caveat: on a fresh clone the project does not compile until the asmdefs exist (Motor.KCC references the assembly), so
  the editor tool cannot run the very first time — the manual copy in the README is the bootstrap.
- No KCC source edited. Examples/Walkthrough stay in Assembly-CSharp and compile (auto-referenced asmdef). Verified
  with `git check-ignore -v` and by checking the committed file list: nothing under `ThirdParty/KinematicCharacterController` staged.

## Adapter API
- `var motor = new KccCharacterMotor(config /* null = defaults */);` pass it as the `ICharacterMotor` in `SimContext` /
  `new SimRunner(motor, ...)`. Requires **play mode** (throws otherwise: KCC Awake/OnEnable must run).
- Hosts are created lazily on the first `Move(entityId, …)` (`EnsureMotor(id)` to pre-create), at scene root, named
  `KccMotor_{id}`, layer Character, `HideFlags.DontSave`. `DestroyMotor(id)` on despawn, `Dispose()` on shutdown.
  `GetMotor(id)` for debug reads. Table is an array indexed by entity id (no dictionary).
- `RegisterMover(propId, Rigidbody)` / `UnregisterMover` map sim props to KCC AttachedRigidbody ⇄ `MotorState.AttachedMoverId`.
- `KccCharacterMotor.SyncPhysics()` = `Physics.SyncTransforms()`. autoSyncTransforms is off: **the runner must call it after
  loading/moving static or sim-prop colliders** (level load, props phase, restoring prop poses on rollback) before the
  Motor phase. Character capsules don't need syncing (their layer is never queried).
- Per Move: `ApplyState(MotorState→KCC)` → `ForceUnground(0)` if `UngroundTicks > 0` → `UpdatePhase1(dt)` →
  `UpdatePhase2(dt)` → transform = transient pose → `GetState()→MotorState`. Sim-owned fields untouched. Hits:
  HitWall/WallNormal (planar)/WallImpactSpeed (strongest non-stable, non-step hit), HitCeiling (normal·up < −0.5),
  Landed/LandingSpeed (stable now, not before; speed = −desired.y).
- KCC system: `EnsureCreation()`, `Settings.AutoSimulation = false`, `Settings.Interpolate = false` (re-applied on every
  host creation, since the system singleton can be recreated) and every host is `UnregisterCharacterMotor`ed, so KCC's
  FixedUpdate/LateUpdate never touch our motors. Equivalent of `KinematicCharacterSystem.Simulate` for one motor without
  movers; characters are stepped one by one (safe because they never collide with each other).
- KCC's `MustUngroundTime` timer is only mirrored; the adapter arms ungrounding with time 0 each tick while UngroundTicks>0
  (timing in ticks).

## Layers (TagManager)
6 StaticWorld, 7 SimProp, 8 Character, 9 CosmeticProp. Static geometry = Default + StaticWorld. KCC CollidableLayers =
StableGroundLayers = static | simProp, minus Character. Bridge filter additionally rejects non-kinematic rigidbodies.
Collision matrix: Character ignores Character and CosmeticProp (presentation proxies push cosmetic props, Design/03).
`KccMotorConfig` can override masks (empty = defaults). Design/07's hurtbox layer is left for M3.

## Hidden-state investigation (KinematicCharacterMotor)
Captured by Get/ApplyState: transient pos/rot (+transform), BaseVelocity, AttachedRigidbody(+Velocity), _mustUnground,
_mustUngroundTimeCounter, LastMovementIterationFoundAnyGround, GroundingStatus (6 fields).
Not captured, and why it is safe:
- `LastGroundingStatus`: copied from GroundingStatus at the start of UpdatePhase1 before any use.
- `GroundingStatus.GroundCollider/GroundPoint`: nulled by ApplyState, recomputed by ProbeGround before use.
- `_lastAttachedRigidbody`: set from `_attachedRigidbody` (from state) in UpdatePhase1 before use.
- `_initialSimulationPosition/Rotation`, `_transientPosition/Rotation`: reset from transform (set by ApplyState) in Phase1.
- `_overlapsCount`, `_rigidbodyProjectionHitCount`, `_lastSolvedOverlapNormalDirty`, `_rigidbodiesPushedThisMove`: reset in Phase1.
  `_lastSolvedOverlapNormal` is never read. `_internal*` arrays are scratch.
- `_movePositionDirty/_moveRotationDirty`: only set by MoveCharacter/RotateCharacter, which we never call.
- `_isMovingFromAttachedRigidbody`: set true/false around a single call inside Phase1.
- `InitialTickPosition/Rotation`: interpolation only (disabled). `AttachedRigidbodyOverride`: never set (null).
- `_solveMovementCollisions/_solveGrounding`, CollidableLayers, capsule, tuning: config set once at creation.
- Physics scene: queries only hit static/sim-prop layers, so other characters' collider poses can't affect results.
Proven by tests: replay after restore gives identical bytes; running unrelated ticks on the same host and running on a
fresh host give identical results; SimRunner rollback torture (depth 1–8, 200 ticks, 2 entities) has zero divergences.

## Tests
PlayMode `Game.Character.Tests.PlayMode`: **8/8 passed** — FlatPlane_FallsGrounds_AndStaysGroundedWhileMoving,
LandedHit_IsReportedOnce, MovingIntoWall_IsBlocked_AndReportsWallHit, DynamicCosmeticBody_DoesNotBlock,
TwoCharacters_Overlapping_DoNotBlockEachOther, SaveRestoreReplay_GivesIdenticalMotorStateBytes,
NoStateLeak_UnrelatedTicksBetweenRuns_DoNotChangeResult, SimRunner_RollbackTorture_WithRealKcc_HasZeroDivergences.
EditMode: 90/90 passed. Console: zero compile errors (only the Unity AI NoSubscription error).
Note: running the PlayMode suite with an `assembly_names` filter returned 0 tests via MCP; run without the filter.
The test runner flipped `EditorSettings m_EnterPlayModeOptions` (reverted, not committed).

## Findings for later tasks
- **Task 05**: with the M1 velocity phase, VerticalVelocity grows unbounded while grounded, and KCC's stable-hit velocity
  projection (`GetDirectionTangentToSurface(v, n) * v.magnitude`) turns that downward speed into **planar** speed along the
  ground (observed: a character sliding along a wall at ~60 m/s). The movement mode must zero/clamp VerticalVelocity when
  grounded (and not unground), otherwise movement is wrong.
- **Task 06 (runner)**: create one `KccCharacterMotor` per session, call `SyncPhysics()` after level load, call
  `DestroyMotor` on despawn. Render interpolation reads MotorState Previous*/current, not the host transforms (hosts sit
  at the latest simulated pose; after a rollback they're overwritten on the next Move anyway).
- Capsule size is global config for now (no per-character capsule in state/data yet).
- Moving platforms (PhysicsMover + props phase) are not wired: `RegisterMover` exists, but the prop phase must move the
  kinematic bodies and provide their velocity; KCC's PhysicsMover velocity logic was not exercised.

## Questions for user
1. KCC bootstrap on a fresh clone needs a manual 2-file copy (README) because the project can't compile before the KCC
   asmdef exists. Acceptable, or prefer a private submodule / define-constraint approach?
2. Layer indices 6–9 (StaticWorld, SimProp, Character, CosmeticProp) and the matrix change (Character ignores Character
   and CosmeticProp) — OK? Worth a Decision-Log row?
3. KCC tuning defaults chosen (radius 0.4, height 1.8, max slope 50°, step 0.35 m) — placeholders, confirm or provide.

## Review
**Verdict: APPROVED.** Merged into feature/M1 with `--no-ff` (1a711c6). Not pushed.

EULA: `git ls-tree` shows no file from `Assets/ThirdParty/KinematicCharacterController/` or its `.meta` on the branch or on feature/M1. `.gitignore` lines 139-141 cover the folder and its `.meta` (checked with `git check-ignore`). The tracked `KCC-Setup~/` templates are plain asmdef JSON and contain no KCC source.

Findings:
- MotorState round-trip: I read KinematicCharacterMotor.cs myself (GetState/ApplyState, UpdatePhase1 lines 768-1018, UpdatePhase2). Every "safe to drop" claim holds. LastGroundingStatus is copied before use and GroundingStatus is reset and re-probed. `_lastAttachedRigidbody` is assigned before it is read. The transient and initial poses come from the transform that ApplyState sets. The dirty flags are only set by MoveCharacter/RotateCharacter, which are never called.
- Auto-simulation and interpolation are off, and hosts are unregistered from KinematicCharacterSystem. Collision filtering uses a layer mask (StaticWorld, Default, SimProp, never Character) plus a check that rejects non-kinematic rigidbodies. The KCC ICharacterController callbacks only run synchronously inside Move, and no Unity physics callbacks are used. The SyncTransforms contract is documented: call SyncPhysics after moving static or sim-prop colliders. The entity-to-host table is plumbing only.
- dt: the Motor phase passes world dt and scales the desired velocity by the per-entity TimeScale. That gives the correct displacement under Design/08. KCC's MustUngroundTime counts in world dt, but the sim drives ungrounding through UngroundTicks, so this does not matter. One nit: LandingSpeed is taken from the time-scaled velocity.
- Edge case for the props task: a kinematic rigidbody that is not registered through RegisterMover maps to AttachedMoverId 0. Replays then lose the attachment and diverge. The props phase must register every kinematic body KCC can stand on, or the collidable mask must exclude unregistered ones.
- Tests: the rollback tests compare StateHash (raw bytes) after restore and replay, and the torture test runs SimRunner with depth 1-8 over 200 ticks. e1 running without gravity does not hide a determinism problem, because e2 still runs with gravity. It does hide the task-05 movement bug (VerticalVelocity is not reset while grounded). That bug is documented here and must be fixed in task 05, and e1 should get gravity back after the fix.
- Collision matrix: Character ignores Character and CosmeticProp, and the matrix is symmetric. Scene queries do not use the matrix, so this only affects cosmetic rigidbodies.

Recommendations on the questions for the user:
1. Fresh-clone copy step: accept the README's manual 2-file copy plus the InitializeOnLoad tool for now. A private submodule can be revisited at M7 or when CI exists. A define-constraint approach would hide missing-KCC errors instead of reporting them.
2. Layers 6-9 and the matrix: accept, and add a Decision-Log row (physics layer convention), because Design/01/03 depend on it.
3. KCC tuning values (radius 0.4, height 1.8, slope 50°, step 0.35): placeholders exposed in KccMotorConfig, which is fine. Values are still open per AGENTS.md. Per-character capsule data is a later item.

Tests (reviewer run): no compile errors (console shows only the Unity AI NoSubscription error). EditMode 90/90 passed. PlayMode 8/8 passed (run unfiltered). Unity noise in ProjectSettings.asset and EditorSettings.asset was reverted.
