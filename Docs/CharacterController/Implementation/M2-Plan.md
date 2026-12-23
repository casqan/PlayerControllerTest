# M2 — Action System: task plan and implementation notes

Scope and done criteria: `Implementation-Order.md` § M2. Design: `Design/04`, `05`, `08` (time scale), `13`, `14`, `02` (intents), `03` (velocity composition, ledges).
This file records how the design is mapped onto the M1 code, so every task follows the same reading.

## Branches

All tasks commit to `feature/M2` (from `dev`) in the main checkout, because tasks run in parallel in one working tree. Commit only the files your task owns (`git add <paths>`, never `git add -A`), with the message prefix `M2 task NN:`.

| Task | Name | Depends on | Owns (files) |
|---|---|---|---|
| 01 Action data + baking | `m2/01-action-data` | — | `Sim/Tables/*`, `Data/*` (new action/moveset assets), bake tests |
| 02 Action runner, buffer, combo resolver | `m2/02-action-runner` | 01 | `Sim/Systems/Action*`, `Sim/Systems/Buffer*`, `Sim/Systems/Combo*`, `WorldSimulation.cs` phases 2/3/5, `SimDiagnostics.cs`, tests |
| 03 Motion, dodge, sprint, jump-as-action | `m2/03-motion` | 02 | `VelocityComposer.cs`, `MovementModeSystem.cs`, `MovementModes.cs`, ledge query, tests |
| 04 Playables presenter | `m2/04-presentation` | 01 (state contract) | `Presentation/*` |
| 05 Editor tooling | `m2/05-tooling` | 01 | `Editor/*`, `Data/Validation/*` |
| 06 Content, scene, overlay, replay audit | `m2/06-content` | all | `Content/*`, `Debug/*`, `Runtime/*` |

## Shared contract (already in the code, do not change without the coordinator)

- Rows: `Sim/Tables/ActionRows.cs` — `ActionRow`, `ActionWindowRow`, `ActionMotionSample`, `TransitionRow`, `MovesetRow`, `MovesetActionRow`, enums `ActionTier`, `CancelCategory`, `ActionWindowType`, `ActionFlags`, `ActionMotionKind`, `TransitionDirection`, `GroundCondition`, `ResourceKind`.
- Pools: `Sim/Tables/BakedPool.cs` (`PoolKind`: ActionWindows, ActionMotion, Transitions, MovesetActions). `SimTables.Pool<T>(kind)`.
- Tuning: `ActionTuning` in `SimTuning.cs` (buffer expiry default 12, tier default allow-lists, contact distance, ledge drop).
- State: `ActionState.MotionYaw`, `ActionState.PrevElapsedTicksFx`, `ActionRuntimeFlags` (JumpRequested, SprintArmed). `BufferState.Reserved` may be renamed to `HoldTicks`.
- Events: `SimEventType.ActionStarted / ActionEnded / ActionCue`, `ActionStartKind`, `ActionEndKind` (`WorldEntities.cs`).
- The character's moveset: `EquipmentState.ComposedMovesetId` holds the **moveset's stable id** in M2 (no composition until M6). `CharacterSpawn` gets a `MovesetId`. **Moveset 0 = no moveset**: M1 behaviour (jump on Jump press, sprint after holding Dodge `SprintHoldTicks`) stays as the fallback, so M1 tests keep passing.

## Semantics decided for M2

**Action time.** On start: `ElapsedTicksFx = 0`, `PrevElapsedTicksFx = 0`, `LastFiredActionTick = -1`, then tick-0 windows fire. Each later tick: `TimeScaleMath.Step` → `ElapsedTicksFx += DeltaFx`; current action tick = `ElapsedTicksFx >> 16`. This tick's *crossed range* is `[LastFiredActionTick+1, current]`; if nothing was crossed (0.5×, hit-stop) the range is `[current, current]`. A window is **open this tick** if it overlaps the range, so 1-tick windows skipped by haste still count once. One-shot windows (`Event`, `SpawnProjectile`, `Hitbox` open) fire once for each start tick inside the crossed range, in order. The action ends when the current tick ≥ `LengthTicks`.

**Cancel authority.** Allowed mask at this tick = union of the masks of open authored `Cancel` windows; if none is open, `ActionTuning.TierDefault(tier)`. `Uncancellable` → 0, `CanCancelAnything` → `AllInput`. An ended action allows everything. No intent fires while `DeltaFx == 0` (hit-stop).

**Intent category** (by button): Light/Heavy/Fire → Basic, SkillSlotN → Skill, Dodge → Evade, Ultimate → Ultimate, Jump → Jump. Buffer tier order: Locomotion(Jump) < Basic < Skill < Evade < Ultimate. Same-tick tie: Evade > Ultimate > Skill > Heavy > Light > Fire > Jump. For one button with several intent types in one tick: Hold > Tap > Release > Press.

**Buffer (phase 3).** Accept if in locomotion (no action), or the intent is Evade, or an `InputBuffer` window is open; otherwise drop with a reason. Replace the buffered intent only if the new tier ≥ the buffered tier. Expiry = the action's `BufferExpiryTicks` or the tuning default, stored as 16.16 and decremented by `DeltaFx` in phase 5 after the fire attempt (hit-stop freezes it). Store stick, camera yaw, created tick and hold ticks with the intent.

**Tap/Hold context (phase 2).** `IntentContext` comes from the current action's transitions in the character's moveset, or from the entry table when there is no action. Hold transitions → `SetHold(button, HoldTicks)`, Release transitions → `SetRelease`.

**Resolution (phase 5).** Only when a buffered intent exists, `DeltaFx > 0`, and its category is allowed (or the action ended / no action). Try the current action's transitions in order, then the entry table (fallback), first match wins. Match = button + intent type (Press matches Press or Tap) + Hold threshold (intent hold ticks ≥ `HoldTicks`) + direction + ground + timing (current action tick inside [TimingStart, TimingEnd]; a timed transition never matches without a current action) + required/forbidden `CharacterFlags` + held/not-held buttons + combo memory + requirement (`ResourceState` pool `Current ≥ RequirementAmount`; costs are not paid until M3). No match → the intent stays buffered (log it). Direction is classified from the intent stick (camera-relative world direction) against the facing: dead zone → Neutral, |angle| ≤ 45° Forward, ≥ 135° Back, else Left/Right.

**Start action.** Set `ActionId`, `PreviousActionId`, `StartWorldTick`, reset time fields (above), `MotionYaw` = current facing yaw, or the intent stick direction with `FaceIntentDirection`. `StartsJump` → set `JumpRequested`. `ArmsSprint` → set `SprintArmed`. Clear the buffer, emit `ActionStarted`, fire tick-0 windows. Log the accepted transition with its kind (transition index / fallback / entry).

**End.** Completed, or move-cancel (stick outside dead zone while `Locomotion` is allowed) → `ActionId = 0`, emit `ActionEnded`.

**Movement during actions (task 03).** Movement modes still run. Then the action overrides: `LocomotionWeight` (row value, or an open `Locomotion` window's Value), `GravityScale` (with `OverrideGravityScale`), facing (`DesiredRotation = yaw MotionYaw`; an open `Tracking` window turns `MotionYaw` toward the stick by at most Value × crossed ticks). Action motion = cumulative sample at `ElapsedTicksFx` minus the sample at `PrevElapsedTicksFx` (linear interpolation between integer samples), rotated by `MotionYaw`, divided by (`dt` × scale) so that the motor's scale multiply gives exactly that displacement (0 when scale is 0). `StopAtLedge` (grounded only) zeroes action motion if `ISimWorldQuery.HasGround(nextPos, LedgeMaxDrop)` is false; the query comes from `ctx.Motor as ISimWorldQuery` (KCC adapter: raycast on static layers; test motor: flat plane). `StopOnTargetContact` clamps forward motion at `TargetContactDistance` from `Targeting.LockOnTargetId`/`SoftTargetId` (read-only position read is fine, nobody has moved yet in phase 8). **Jump**: `JumpRequested` replaces the Jump press check when a moveset is assigned. **Sprint**: with a moveset, Sprint may be entered only when there is no action, `SprintArmed` is set, Dodge is held and the stick is outside the dead zone; `SprintArmed` clears when Dodge is released.

## Rules for every task

- Read `AGENTS.md` hard rules. The sim must stay deterministic and rollback-safe: no Unity time, no statics with state, no managed collections in state, fixed iteration order.
- Every new state field goes into existing structs in `WorldState`; keep structs padding-free (`SimLayout.Validate`, run by tests).
- Log every accepted/rejected/skipped/fallback/buffered/expired/dropped decision through `ISimDiagnosticsSink` (extend `SimTransitionSubject/Reason`; keep records plain values; formatting in `Debug/Overlay/TransitionLog.cs`).
- Tests: EditMode, "given state + inputs → expected state", scene-less with `FlatGroundTestMotor`.
- Compile and test with the running Editor:
  `unity recompile --project-path /Users/casqan/Projects/PlayerControllerTest` and
  `unity command test run --mode editor --project-path /Users/casqan/Projects/PlayerControllerTest --format json` (prints one JSON line per test; count `status`). Only one test run at a time; if the Editor is busy compiling or another run is going, wait and retry. If compile errors come from files your task does not own, another agent is mid-edit: wait a minute and retry, don't edit their files.
- Commit on `feature/M2` only, your own files only (never push, never switch branches, never commit `Packages/manifest.json`, `Packages/packages-lock.json`, `SimEventPresenter.cs` user edits, `.mcp.json`, `.claude/`, `.agents/`, `.DS_Store`). New Unity files need their `.meta` (the Editor creates them on refresh; commit them). End commit messages with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
