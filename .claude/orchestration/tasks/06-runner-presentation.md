# M1 / 06 — Runner + presentation (handoff)

Branch: `m1/06-runner-presentation` (from `feature/M1`). Not merged and not pushed.
Commits:
- ecbdaf6: runner, presenter, camera rig, input helpers
- 50437cb: scene, prefab, controller, SimTuning asset, PlayMode test

## Files
```
Assets/Game/Character/Runtime/                 NEW asmdef Game.Character.Runtime (refs Sim, Data, Motor.KCC, Presentation, Input, KinematicCharacterController)
  LocalTickRunner.cs                           composition root + 60 Hz driver
  CameraInputBridge.cs                         CameraLookInput (Input) -> FreeLookCameraRig (Presentation), per frame
Assets/Game/Character/Presentation/Characters/CharacterPresenter.cs   interpolation + cosmetic Animator, ISimEventListener
Assets/Game/Character/Presentation/Camera/FreeLookCameraRig.cs        CM3 orbit rig, ICameraAngleProvider
Assets/Game/Character/Input/CameraLookInput.cs                        Player/Look -> orbit degrees (mouse deg/px, stick deg/s)
Assets/Game/Character/Input/CursorLock.cs                             click = lock cursor, Esc = release
Assets/Game/Character/Tests/PlayMode/M1SceneTests.cs                  (asmdef += Presentation, Runtime)
Assets/Game/Content/SimTuning.asset                                   defaults (MovementTuning.Default, hold 20)
Assets/Game/Content/Characters/Player.prefab                          presenter root + nested KI Human_BasicMotionsDummy_M ("Model") + CameraTarget (y 1.5)
Assets/Game/Content/Characters/PlayerLocomotion.controller
Assets/Game/Content/Scenes/M1_{Ground,Block,Wall}.mat
Assets/Scenes/M1_Movement.unity                                       build index 0 (EditorBuildSettings)
```

## Scene (Assets/Scenes/M1_Movement.unity)
Every piece of level geometry is on the StaticWorld layer (6) and marked static. The level includes:
- a 120×120 ground with boundary walls
- ramps at 15/30/45/55° (55 is steeper than the 50° max slope)
- 10 stairs with a 0.25 m rise
- single steps of 0.15/0.3/0.45/0.6 m (max step height is 0.35)
- platforms of 0.8/1.2/1.6/2.2 m (jump height is 1.5)
- a floating platform chain
- walls, an angled wall, a pillar, and a low tunnel (2.15 m)

Scene objects:
- Directional Light
- Main Camera with a CinemachineBrain
- FreeLook Camera
- Player Input (PlayerInputSource + CameraLookInput + CursorLock)
- Tick Runner (LocalTickRunner + CameraInputBridge)
- PlayerSpawn at (0, 0.05, 0)
- Player prefab instance

**Controls**:

| Device | Move | Look | Jump | Sprint |
|---|---|---|---|---|
| Keyboard and mouse | WASD | mouse | Space | hold LeftShift (Dodge) for 20 ticks while moving |
| Gamepad | left stick | right stick | South | hold East |

Click the game view to lock the cursor and Esc to release it. Mouse orbit only works while the cursor is locked.

## Runner API (LocalTickRunner, `Game.Character.Runtime`)
**Awake**:
1. `SimLayout.AssertValid()`.
2. `SimTablesBaker.Bake(registry, tuning)`.
3. `new KccCharacterMotor(config)`, then `new SimRunner(motor, tables, historyTicks, seed)` and `new SimEventPresenter(historyTicks)`.
4. `SyncPhysics()` (level load).
5. `SpawnCharacter` for the player. It calls AddCharacter, then `EnsureMotor`, then **`SaveSnapshot()`**.
6. Bind the presenter.

**Update**:
- The accumulator adds `Time.deltaTime`. This is the only place frame time is used, and it only decides the tick count.
- `while acc >= dt && ticks < maxTicksPerFrame (6)`: StepOnce.
- Leftover whole ticks beyond the cap are dropped and counted in `DroppedTicks`.
- `Alpha = acc/dt`.
- Then it calls `presenter.Present(world, alpha, frameDt)`.

**StepOnce**:
1. `inputs.Clear()`.
2. `inputs.ForEntity(player) = InputSource.Sample(tick)`. Sampling happens exactly once per live tick and never on replays.
3. `runner.Step(inputs)` records `Inputs[tick]`, simulates, and stores `Snapshots[tick+1]`.
4. `events.Present(world)`.
5. Raises the `TickSimulated(tick)` event.

Public members:
- State and services: `Runner` (SimRunner: `ref World`, `Snapshots`, `Inputs`, `Hash()`), `Motor`, `Events`, `Tables`, `PlayerEntityId`, `Tick`.
- Frame stats: `Alpha`, `TicksLastFrame`, `DroppedTicks`.
- Control:
  - `Paused`
  - `StepOnce()`
  - `StepTicks(n)` (works while paused, for tests and frame stepping)
  - `InputSource` (settable, used for scripted or replay input)
  - `SpawnCharacter(...)`
  - `AddPresenter(p, id)`
  - `SyncPhysics()`
- **Rollback**: `RollbackAndReplay(tick)` = `SimRunner.RollbackAndReplay`, then `SimEventPresenter.PresentReplay(snapshots, tick, present)`, then the `Replayed(from, present)` event. It returns false outside the history window.

**Torture mode (task 07)**: subscribe to `TickSimulated`. In the handler:
1. Hash: `runner.Runner.Hash()`, and per entity `StateHash.Character`.
2. Call `runner.RollbackAndReplay(tick + 1 - rand(1..8))`.
3. Compare the hashes.

The input history and snapshots live in `runner.Runner.Inputs` and `runner.Runner.Snapshots` (64 ticks by default; change it with the `historyTicks` field). Notes:
- Calling RollbackAndReplay from inside the handler is safe: Step has already stored the snapshot.
- Replays don't call `Sample`.
- KCC host transforms are overwritten by the next Move, so the replay needs no extra sync.
- If props ever move outside a tick, call `SyncPhysics()`.

## Interpolation
`CharacterPresenter.Present` sets the transform to `Lerp(Motor.PreviousPosition, Motor.Position, alpha)` and `Slerp(PreviousRotation, Rotation, alpha)`. Previous* is the pose at the start of the last simulated tick (the sim already stores it in the Motor phase), so no extra presenter history is needed, and a rollback is picked up automatically.
- KCC interpolation stays off, and the KCC host objects (`KccMotor_N`, DontSave) are never rendered.
- When paused, alpha is 1.

## Camera
**FreeLook Camera**:
- CinemachineCamera, FOV 55, Follow/LookAt = `Player/CameraTarget`. That transform is a child of the interpolated presenter, so the camera follows the smooth pose.
- CinemachineOrbitalFollow:
  - Sphere, radius 4.5
  - **WorldSpace binding**, so the camera doesn't turn with the character
  - position damping 0.1
  - vertical axis −30..70, starting at 15
- CinemachineRotationComposer.
- **FreeLookCameraRig**, which implements ICameraAngleProvider. It is assigned explicitly to `PlayerInputSource.cameraAngleProvider` in the scene, so the Camera.main fallback is not used.
  - It reports **orbit axis values**: yaw = HorizontalAxis, pitch = VerticalAxis (positive looks down).
  - It does not use the rendered camera transform. With the transform, damping and composer lag made sideways running curve: the camera yaw drifted as it lagged. I saw this in play mode and fixed it. I also verified that the axis values match the camera's eulerAngles once settled.

**Look input**:
- No `CinemachineInputAxisController` is used. CM's controller needs per-device processors (DeltaTimeScale/Scale), which would change the raw `Player/Look` values that `TargetSwitchDetector` relies on. The alternative was a second bound action, which means double-binding.
- Instead, `CameraLookInput` (Input) reads the same raw action:
  - mouse: 0.12 °/px, and only while the cursor is locked
  - stick: 200/120 °/s
- `CameraInputBridge` (Runtime) passes the result to `FreeLookCameraRig.AddOrbitInput`.

## Animation (M1 choice)
Design/13 makes the Playables presenter an M2 deliverable (Implementation-Order, M2). M1 therefore uses a simple **Animator Controller** (`PlayerLocomotion.controller`):
- **Locomotion**: a 1D blend on `Speed` (m/s): Idle01 at 0, Walk01 at 2, Run01 at 6, Sprint01 at 9. The thresholds match the tuning speeds.
- **JumpStart**: Jump01-Begin, entered from Any State on the `Jump` trigger. It moves to Fall at exit time 0.85, or to Land on the `Land` trigger.
- **Fall**: Fall01. Locomotion moves to Fall when `!Grounded`.
- **Land**: Jump01-Land, entered from Fall when `Grounded`. It returns to Locomotion when Speed > 1.5, or at exit time 0.6.

Parameters come from sim state:
- `Speed` = planar `Motor.BaseVelocity` magnitude (the post-collision speed, so it is 0 against a wall), damped 0.08 s
- `Grounded` = `ModeId != Airborne`
- `VerticalSpeed`

The `Jump` and `Land` triggers come from the **Jumped/Landed SimEvents** (the presenter is an ISimEventListener registered on the runner's SimEventPresenter). Each trigger resets the other one. A cancelled event resets its trigger. Leaving the ground also resets `Land`.

Root motion is off (`applyRootMotion = false`, also forced in Awake), and culling is AlwaysAnimate. The model is the nested KI `Human_BasicMotionsDummy_M` prefab; its `SpineProxy` script is cosmetic. Gameplay never reads the Animator.

## Verification
- `refresh_unity`: zero compile errors. The console showed only the Unity AI NoSubscription message plus the pre-existing CS0162 warning in SimLayout.
- **EditMode 108/108 passed.** The count is unchanged because no EditMode tests were added.
- **PlayMode 13/13 passed** (unfiltered), including the new `M1SceneTests.M1Scene_ScriptedRunSprintJump_MovesJumpsAndStaysAboveGround`. The test:
  - loads the scene and checks the runner, presenter binding and camera rig
  - injects a scripted IInputSource with camera yaw 180° and stick forward: run, then hold Dodge to sprint, then jump, then stop
  - lets the real-time accumulator run 30 ticks
  - pauses and calls StepTicks(4) per rendered frame
  - asserts:
    - run speed is reached and movement is camera-relative toward −Z with no drift in x
    - Sprint mode is entered
    - there is exactly one Jumped and one Landed after it
    - the apex is above 0.8 × JumpHeight
    - y never goes below −0.05 and there are no NaNs
    - the presenter is at the sim position
    - the Animator saw `!Grounded`
    - the character is grounded and stopped at the end
    - RollbackAndReplay(tick − 8) gives the same hash
  - Teardown switches to an empty scene and unloads M1 so nothing leaks into other tests.
- **Play mode runs**: the scene runs with no runtime errors or warnings. Tick count matches 60 Hz: 296 ticks at 5.15 s, with 14 ticks dropped by the catch-up cap during the first-frame load hitch.
  - Injected keyboard state (W+Shift, then Space+S, then D) moved, sprinted and jumped the character. D now runs in a straight line along +X (z stays at 0.000) after the axis-based angle fix.
  - Screenshot: the character runs with the camera orbiting behind it.
  - An earlier run fell off the open edge of the ground, so I added the boundary walls.
- Unity noise reverted: EditorSettings.asset (enter-play-mode option) and ProjectSettings.asset. Nothing from `Assets/ThirdParty/KinematicCharacterController` was staged (it is ignored).

## Notes / limitations
- The first tick after spawn goes Airborne and lands one tick later (spawn y 0.05). This sends a tiny Landed event and a short Land blend at startup. It is cosmetic.
- There is no kill plane or respawn. A respawn would be an out-of-tick teleport and would need `SaveSnapshot`, or later a SimCommand. The boundary walls keep the player in.
- `Physics.Simulate` is not called, because M1 has no cosmetic rigidbodies. When cosmetic props arrive, the runner should call it once per frame after the ticks (Design/01).
- KCC rests the capsule about 0.01 m above the ground (presenter y = 0.010).
- The tick/FPS readout is an IMGUI label in LocalTickRunner (`showStats`). Task 07 can replace it.
- The KI clips' playback speeds are not matched to the movement speeds, so some foot sliding at blend boundaries is cosmetic and can be tuned later.

## Questions for user
1. **New assembly `Game.Character.Runtime`** (composition root: LocalTickRunner, CameraInputBridge). It references Sim, Data, Motor.KCC, Presentation, Input and KCC. The runner needs KCC, Data (baking) and Presentation at once, and Design/00's table has no assembly allowed to reference all of them. Approve it and add it to the Design/00 and AGENTS.md tables plus a Decision-Log row, or name another home.
2. **Camera look not via CinemachineInputAxisController**: our own device-aware `CameraLookInput` feeds the orbit axes, so the raw `Player/Look` stays processor-free for target-switch flicks. OK?
3. **Camera yaw/pitch for TickInput comes from the orbit axes, not the rendered camera transform.** This avoids the camera lag bending camera-relative movement. Lock-on and aim cameras (M4/M5) will need the same rule, because the provider must report the *active* rig's intent. Should this be logged?
4. **The M1 animation is an Animator Controller, not Playables.** The Playables presenter is scheduled for M2 per Implementation-Order. Confirm.
5. Starting values: catch-up cap 6 ticks/frame (100 ms), mouse 0.12 °/px, stick 200/120 °/s, orbit radius 4.5 m. These are placeholders for feel tuning.

## Review

**Verdict: APPROVED**, merged `--no-ff` into `feature/M1` (not pushed). I made no fixes on the branch.

**Checks**
- Diff scope is 37 files, all within the task.
- Nothing under `Assets/ThirdParty/KinematicCharacterController` is committed.
- Sim and its asmdef are untouched. Runtime references Sim, Data, Motor.KCC, Presentation, Input and KCC. Presentation and Input do not reference each other, and the bridge sits in Runtime.
- Unity time is used only in `LocalTickRunner.Update`, for the accumulator and the frame dt (Animator damping), and in `CameraInputBridge` for the camera stick rate. Neither is sim.
- Input is sampled exactly once per live tick in `StepOnce`. `SimRunner.Step` records it, and the replay uses the recorded `Inputs` without re-sampling. Camera yaw/pitch is quantized into TickInput at sample time, so it is deterministic per tick.
- Presenter and camera only read `WorldState`. There are no Unity callbacks that mutate gameplay.
- `applyRootMotion=false` is set on the prefab and forced in Awake. Nothing reads the Animator.
- Interpolation lerps `Motor.PreviousPosition → Position` by `alpha = acc/dt`. `PreviousPosition` is set at spawn (WorldState.AddCharacter) and at the start of each Motor phase, so spawn, rollback and replay all render correctly without presenter history. A rollback correction snaps within one tick, as intended for the owner.
- Events: live `Present` runs per tick. Replay goes through `SimEventPresenter.PresentReplay`, and the presenter resets triggers for cancelled events.
- Catch-up cap: dropping time, which shows up as local slow-mo under a hitch, is acceptable for the local prototype. In M7 the tick rate must follow the server and clock sync instead, so revisit it there.
- Scene and prefab:
  - All 39 geometry objects are on StaticWorld (6). The only objects on Default are the 7 root/logic objects (camera, light, runner, input, spawn, Level parent).
  - Every m_Script GUID and asset reference resolves, so nothing is missing.
  - The runner wires the registry, SimTuning, input, presenter and spawn. The camera angle provider is assigned explicitly.
- SimTuning.asset matches `MovementTuning.Default`, with gravity −19.62, walk/run/sprint 2/6/9, jump 1.5 m and hold 20. Sensible.

**Nits (not blocking)**
- `CameraInputBridge` runs at the default order (0), after the runner (−50). Ticks therefore use the previous frame's orbit yaw, one frame of look→move latency. Optionally give it `[DefaultExecutionOrder(-75)]` so it runs after PlayerInputSource and before the runner.
- The runner allocates no memory per frame. The IMGUI stats label allocates a string every frame, which is fine for debugging.

**Recommendations on the questions for the user**
1. Runtime assembly: approve. A composition root has to see everything, and keeping it separate stops Presentation and Input from growing cross references. Add it to the Design/00 and AGENTS.md tables (allowed references: Sim, Data, Motor.KCC, Presentation, Input, KCC; later Net/AI/Debug) and add a Decision-Log row.
2. Look bypasses CinemachineInputAxisController: approve. It keeps a single raw `Player/Look` with no processors for target-switch flicks. Note it in Design/09.
3. Angles from the orbit axes, not the rendered transform: approve and log it. The rule is that ICameraAngleProvider reports the active rig's intended angles, not the damped output. Lock-on and aim rigs in M4/M5 must follow it.
4. Animator Controller in M1: consistent with Implementation-Order, because Playables arrives in M2. Confirm, and delete the controller when the M2 presenter lands.
5. Placeholder tuning (cap 6, mouse 0.12°/px, stick 200/120°/s, radius 4.5): fine as placeholders. They are already serialized data, not hard-coded.

**Tests (reviewer run)**
- refresh_unity compiled with 0 errors. The only warnings were the expected SimLayout CS0162, KCC example CS0618 and NoSubscription.
- EditMode 108/108 passed. PlayMode 13/13 passed (unfiltered).
- M1_Movement Play mode ran for about 5 s with no errors or exceptions; only the runner init log appeared.
- Unity noise reverted: EditorSettings.asset and ProjectSettings.asset.
