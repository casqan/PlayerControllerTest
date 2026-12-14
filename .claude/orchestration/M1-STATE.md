# M1 Orchestration State

Single source of truth for resuming M1 work after an interruption (token limit, crash, new session).
This file is untracked (lives in .claude/) so it survives branch checkouts.

## Goal (from user, 2026-12-14)
Implement M1 (Docs/CharacterController/Implementation/Implementation-Order.md) using Unity MCP.
- Main session = orchestrator only. All implementation by subagents.
- Integration branch: `feature/M1` (created from `dev`). Merge to `dev` ONLY after the user reviews.
- Each task: implementer subagent works on its own branch `m1/NN-name` (from `feature/M1`),
  then a separate reviewer subagent reviews; reviewer merges into `feature/M1` (`--no-ff`) when approved.
- Must be resumable: on resume, read this file, check `git branch`, `git log feature/M1`, and continue.

## Process rules
- ONE Unity editor, ONE working tree => tasks run SERIALLY in D:\Projects\PlayerControllerTest (no worktrees; Unity must see the files).
- Before starting a task: working tree clean, `git checkout feature/M1`, then `git checkout -b m1/NN-name` (or checkout existing branch if resuming).
- Implementer: commits on its branch, verifies compile (read_console) + EditMode tests via Unity MCP run_tests, writes handoff notes to `.claude/orchestration/tasks/NN-name.md`.
- Reviewer: `git diff feature/M1...m1/NN-name`, checks against design docs + AGENTS.md hard rules, runs tests. If changes needed -> writes findings into task file, status `changes-requested`; orchestrator re-dispatches implementer. If approved -> `git checkout feature/M1 && git merge --no-ff m1/NN-name`, status `merged`.
- Never push. Never merge to dev.
- Status values: todo | in-progress | in-review | changes-requested | merged | blocked

## Tasks
| # | Branch | Scope | Status |
|---|---|---|---|
| 01 | m1/01-foundation | Assembly/folder structure (Design/00), delete placeholder stubs, KCC gitignore path, test asmdefs, add Cinemachine 3 package, Physics.simulationMode=Script | merged (c43fb22) |
| 02 | m1/02-world-state | CharacterState/WorldState/MotorState/TickInput structs, SimContext, SimulateWorld phase skeleton, snapshot + input-history rings, raw-byte hashing, unit tests | merged (115be84) |
| 03 | m1/03-ids-events | Stable ID registry tool + baked tables + content hash; SimEvent pipeline, content-derived EventId, presenter per-tick set diffing; tests | merged (23beeb3) |
| 04 | m1/04-input | TickInput packing + PlayerInputSource (gamepad+KB/M, extend InputSystem_Actions), edge derivation incl. intra-tick taps; tests | merged (b061a3a) |
| 05 | m1/05-movement | Movement modes Grounded/Airborne, walk/run/sprint (no stamina), variable jump, fall, landing, VerticalVelocity+GravityScale, UngroundTicks, VelocityComposer (real KCC motor exists now); tests | merged (6889dd3) |
| 06 | m1/06-runner-presentation | LocalTickRunner 60Hz, render interpolation, Cinemachine 3 free-look, yaw/pitch into TickInput, test scene + character prefab (Kevin Iglesias cosmetic locomotion) | merged (a7b1cb5) |
| 07 | m1/07-rollback-determinism | Rollback torture mode (every tick, depth 1-8, seeded), divergence report, input-log record/replay determinism test, debug overlay | merged (813453e) |
| 09 | m1/09-attack-anim-fix | USER REVIEW FINDING: 'can only attack once, then attack animation no longer plays' (M1 has no attacks; scene/prefab have no third-party scripts — likely mis-mapped clip or stuck Jump/Land trigger / event presenter). Investigate + fix + regression test | closed: no bug (landing anim plays every jump; spawn at y=0.05 causes a land at startup). Empty branch deleted. |
| 08 | m1/08-kcc-motor | KCC import (user) + ICharacterMotor KCC adapter, manual simulation, MotorState mirrors full KCC state, static geometry only | merged (1a711c6) (KCC imported 2026-12-14 at Assets/ThirdParty/KinematicCharacterController, gitignored OK; it has NO asmdef — task 08 must add one for Core (inside ignored folder, so document a setup step / editor auto-create), and commit Assets/ThirdParty.meta) |

## Execution order
01, 02, 03, 04, 08 (KCC motor, now unblocked — before movement so 05 uses the real motor), 05, 06, 07.

## Blockers / questions for user
- KCC (Philippe St-Amand, Asset Store) not present in project nor in Asset Store cache. User must download/import it. Agreed path to place it: see task 01 notes (gitignored).

## Log
- 2026-12-14: feature/M1 created from dev; committed Unity MCP packages + ProjectSettings (aeddcf2).
- 2026-12-14: task 01 implemented (8921d96..fc800da); discarded editor-noise changes (DefaultVolumeProfile, SENTIS define). Reviewer dispatched.
- 2026-12-14: task 01 approved + merged (c43fb22). Task 02 implementer dispatched.
- 2026-12-14: user imported KCC. Task 08 unblocked (runs after 07).
- 2026-12-14: task 02 implemented (9ee6df8, bef67ef; 27/27 tests). Reviewer dispatched.
- 2026-12-14: task 02 approved + merged (115be84, 28/28 tests). Task 03 implementer dispatched.

## Pending user decisions (raise at M1 review; Decision-Log rows needed if accepted)
- Vector3/Quaternion instead of float3/quaternion in sim (Design/03, 07 say float3).
- ICharacterMotor.Move gets extra entityId param (Design/03).
- SimEvents stored in WorldState (snapshotted + hashed, ~5 KB/snapshot) (Design/01).
- Entity id reuse without generation counter — must decide before M3/M4 (generation counter vs. no reuse within rollback window).

- (task 03) New Game.Character.Data assembly for IdentifiedDefinition SOs + registry + baker (Design/00 silent).
- (task 03) EventId key extension: optional 6th field subKey (target/projectile id) to avoid same-tick multi-target collisions (Decision #47).
- (task 03) Stable ids: one global id space across all definition kinds (as built) vs per-kind.

- (task 04) Tap-vs-hold timing counts world ticks (continues during hit-stop) — should it freeze under hit-stop?
- (task 04) InputSystem_Actions renames: Sprint->Dodge (sprint = hold Dodge per Design/02 + Decision 56), Attack->LightAttack, Previous/Next->SkillPagePrevious/Next, removed Crouch and Interact Hold interaction.

- (task 08) Fresh clone needs manual copy of KCC asmdef templates from Assets/ThirdParty/KCC-Setup~/ (README) — OK, or private submodule / define-based?
- (task 08) Physics layers 6 StaticWorld, 7 SimProp, 8 Character, 9 CosmeticProp + collision matrix (Character ignores Character/CosmeticProp) — OK? Decision-Log row?
- (task 08) KCC tuning placeholders: radius 0.4, height 1.8, max slope 50deg, step 0.35m.

- (task 05) Grounded fix: VerticalVelocity=0 each grounded tick + ground GravityScale 0 — OK?
- (task 05) Sprint threshold (20 ticks Dodge hold) separate vs reuse input hold threshold; no 'after dodge' condition yet.
- (task 05) Coyote time + fall gravity multiplier neutral by default; all speeds/accels placeholders (playtest tuning).

- (task 06) New Game.Character.Runtime assembly as composition root (refs KCC+Data+Presentation) — approve?
- (task 06) Camera look bypasses Cinemachine input controller (avoid double-binding Look / TargetSwitch flick) — OK?
- (task 06) Decision: TickInput yaw/pitch come from orbit state, not rendered camera (fixes curved strafing; lock-on/aim must follow) — log?
- (task 06) Animator Controller for M1, Playables graph in M2 — confirm. Placeholders: catch-up cap 6 ticks/frame, mouse 0.12 deg/px, stick 200/120 deg/s, orbit radius 4.5 m.

- (task 07) Debug namespace Game.Character.DebugTools (avoid shadowing UnityEngine.Debug) — OK?
- (task 07) SimRunner.HistoryFloor blocks rollback across out-of-tick spawns; spawns -> SimCommands later — OK?
- (task 07) Runtime references Debug: overlay in shipping builds, or define constraint later?

## Carry-forward notes for later tasks
- 05 movement: reset VerticalVelocity when grounded; gravity + tuning values as data, not constants.
- 08 KCC: verify via torture that no hidden KCC internal state survives across ticks (LastGroundingStatus is rebuilt).
- Spawns/out-of-tick mutations must be followed by SaveSnapshot() or rollback drops them.
- Time scale currently scales locomotion too; Design/08 says per-modifier configurable — revisit M2/M4.
- 2026-12-14: task 03 implemented (a9bc33c, 1716d6e; 56/56). Reviewer dispatched.
- 2026-12-14: task 03 approved + merged (23beeb3; reviewer fix 53051b4). Reviewer recs: keep Data asm, subKey implemented (amend Design/01 + #47), keep global id space. Task 04 dispatched.
- 2026-12-14: task 04 implemented (956ef5c, 50e9c86; 90/90). Reviewer dispatched.
- 2026-12-14: task 04 approved + merged (b061a3a; 90/90). Task 08 (KCC motor) dispatched.
- 2026-12-14: task 08 implemented (0d693dd, a024a56; PlayMode 8/8, EditMode 90/90). Reviewer dispatched.
- 2026-12-14 ~02:50: 5h usage limit interrupted task 08 reviewer mid-review (nothing merged); resumed same reviewer via SendMessage after reset.
- task 08 approved + merged (1a711c6; EditMode 90/90, PlayMode 8/8). Task 05 dispatched.
- task 05 implemented (8a52585, cb68dce; EditMode 108/108, PlayMode 12/12). Reviewer dispatched.
- task 05 approved + merged (6889dd3; EditMode 108/108, PlayMode 12/12). Task 06 dispatched.
- task 06 implemented (ecbdaf6, 50437cb; EditMode 108/108, PlayMode 13/13). Reviewer dispatched.
- task 06 approved + merged (a7b1cb5; EditMode 108/108, PlayMode 13/13, scene plays clean). Task 07 dispatched (incl. CameraInputBridge exec-order nit).
- task 07: Unity Editor froze during first compile (MCP ping not answered). Implementer stopped; waiting for user to restart Unity.
- task 07: Rider compile-check clean; WIP committed ad9a2d4. Remaining (needs Unity): .meta for 3 new files, console check, overlay in scene, EditMode+PlayMode, 36k soak, 10s play w/ torture. Then reviewer.
- task 07: static pre-review done, no blocking bugs; Unity verification + final review/merge pending (Unity hung).
- Unity restarted by user; implementer resumed for Unity verification of task 07.
- task 07 verified in Unity (ad9a2d4, 6ffd1d5, e79d907): EditMode 117/117, PlayMode 15/15, 36k soak 0 divergences (34.9s), play 10s torture 0 div. Final reviewer dispatched.
- task 07 approved + merged (813453e); feature/M1 EditMode 117/117. ALL M1 TASKS MERGED. Waiting for user review of feature/M1 before merge to dev (user does/approves that merge).
- User review of feature/M1: CHANGES NEEDED (attack anim plays once). Task 09 dispatched.
- Task 09: no bug found; user confirmed locomotion good. Awaiting user approval to merge feature/M1 -> dev.
- User approved; feature/M1 merged into dev as 7e57c08 (not pushed). M1 COMPLETE.
