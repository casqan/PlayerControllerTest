# M1 / 07 — Rollback torture + determinism (handoff)

Branch: `m1/07-rollback-determinism` (from `feature/M1`). Not merged and not pushed.

Commits:
- ad9a2d4 WIP, built in Rider only (Unity was hung at the time)
- 6ffd1d5 .meta files
- e79d907 Input System hotkeys, overlay added to the scene, review nits 3/4/6/7

## Verification (Unity, final)
- **Compile:** 0 compile errors. The only console entries were the KCC example CS0618 warnings and NoSubscription.
- **EditMode:** 117/117 passed, including the 9 `DebugToolsTests`.
- **PlayMode, unfiltered:** 15/15 passed, plus 1 skipped because it is `[Explicit]`.
  - Determinism test: recorded 1800 ticks with 3 characters and real KCC. Replay 1, replay 2 and a replay under torture all reached final hash `8D0DA1EC5C1225BE` with 30/30 checkpoints. The torture replay did 1796 rollbacks with 0 divergences.
  - CI soak, 6000 ticks: 6.0 s wall (1.00 ms/tick including replays), 5995 rollbacks, 0 divergences.
- **Explicit 10-minute soak** (`Soak_TenMinuteSession_36000Ticks_ZeroDivergences`, run by name):
  - 36,000 ticks (10.0 min of sim) in **34.9 s wall**, 0.968 ms/tick including replays.
  - Rollbacks 35,995, replayed ticks 162,229, skipped 5 (the first ticks after spawn).
  - **Divergences 0.**
- **Play mode, M1_Movement:**
  - Torture was switched on through the inspector field during play, which exercises the nit 3 fix. It ran about 10 s at 59.4 ticks/s and 0.76 ms/tick, with 1003 rollbacks and **0 divergences**. No exceptions; the console showed only the runner and torture-ON logs and NoSubscription.
  - F3/F4 were driven through `SimDebugOverlay.Command`. Recording 183 ticks wrote `Logs/InputLogs/input_*.gcil`, and the replay printed OK with an identical hash and 3/3 checkpoints.
  - **Not verified:** physical F1–F4 key presses, because the MCP tools can't press keys. The keys are polled with `Keyboard.current` in `DebugHotkeys`.
- **Divergences found and fixed during this task:** none were found at run time. One was prevented by design: a rollback across an out-of-tick spawn would have dropped the spawned character. `SimRunner.HistoryFloor` now blocks that rollback.
- **Unity noise reverted:** ProjectSettings.asset and EditorSettings.asset.

## How to use
- **Overlay:** the `Debug Overlay` object in M1_Movement holds `SimDebugOverlay` (with `source` set to Tick Runner) and `DebugHotkeys`.
  - F1 toggles the overlay.
  - F2 toggles torture mode. You can also use the LocalTickRunner `tortureMode` field (also works in play) or the `TortureMode` property.
  - F3 starts or stops recording. The log is saved to `<project>/Logs/InputLogs/`, which is gitignored.
  - F4 replays the last log and verifies it. A corrupt file is reported in the status line.
- **Code:**
  - `runner.StartRecording()` / `StopRecording(path)`
  - `runner.ReplayLog(InputLog.Load(path), torture)`
  - `InputLogReplayer.Replay(log, motor, tables)`

## What was built
- **Sim**
  - `Sim/Core/SimDiagnostics.cs`: SimTransitionRecord, its enums, and `ISimDiagnosticsSink`. The sink is write-only.
  - `SimContext.Diagnostics` is an optional context field.
  - `SimRunner.Diagnostics` passes the sink only to live `Step`s, never to replays.
  - `MovementModeSystem` reports these transitions: lost ground, landed, jump accepted or rejected (with reason), jump cut, Sprint enter/exit, and Sprint rejected (HoldTooShort a<b, NoMoveInput). Records are only built when a sink is set. The sim never reads the sink back.
- **SimRunner**
  - `HistoryFloor`. `SaveSnapshot` raises it, and `RollbackAndReplay(t < floor)` returns false. This is a root-cause fix: a rollback across an out-of-tick spawn would silently delete the spawned character, which torture reported as a divergence.
  - `LoadWorld(in WorldState)` loads a state for replay tools.
- **Debug assembly**
  - The namespace is `Game.Character.DebugTools`, and the asmdef rootNamespace was changed with it. A `Game.Character.Debug` namespace would hide `UnityEngine.Debug` inside `Game.Character.*`.
  - The asmdef now has unsafe code enabled.
  - `RollbackTorture`:
    - Uses a seeded SplitMix64, kept outside WorldState, to pick a depth of 1–8.
    - Checks a prefix hash (world header plus active character slots) at every intermediate tick, and the full world hash at the present tick.
    - On a mismatch it builds a `DivergenceReport` with tick, depth, expected vs actual hash, the diverging entities, and a field diff.
  - `StateDiff`: maps byte offsets to field paths by reflecting with UnsafeUtility.GetFieldOffset, e.g. `Motor.Position.x: 1.2 -> 1.3`.
  - `InputLog`: a binary `.gcil` file containing the initial raw WorldState, the SimTables content hash, sparse per-tick TickInputs plus commands, a checkpoint every N ticks, and the final hash.
  - `InputLogRecorder` and `InputLogReplayer`. The replayer can optionally run with torture.
  - `SeededInputScript`: a stateless bot whose output is a pure function of (seed, tick). It covers idle, walk, run, sprint, jump, sprint-jump, turning, and dodge taps, with drifting camera yaw.
  - `TransitionLog`: a 64-entry ring that collapses per-entity repeats.
  - `ISimDebugSource` and the IMGUI `SimDebugOverlay`.
- **LocalTickRunner**
  - Implements `ISimDebugSource`.
  - Torture fields: off by default, seed 0xC0FFEE, depth 1–8, at most 5 detailed error logs. `TortureMode` property, `ConfigureTorture`, and a `DivergenceDetected` event. Torture runs inside `StepOnce` through the runner's `RollbackAndReplay`, so the SimEventPresenter diffs the replays.
  - `SetInputSource(entityId, src)` adds input sources for more characters, sampled in entity-id order.
  - `StartRecording` / `StopRecording(path)` save to `<project>/Logs/InputLogs/` (gitignored). `ReplayLog(log, torture)` replays with a fresh KccCharacterMotor whose hosts sit on the never-queried Character layer.
  - Measures ticks/s and ms/tick. The old OnGUI stats label was removed.
- **CameraInputBridge** has `[DefaultExecutionOrder(-75)]` (reviewer nit from task 06).
- **Tests**
  - EditMode `DebugToolsTests`: torture with zero divergences over 1500 ticks; a hidden-state motor is caught, with the field path shown; same seed gives the same depths; StateDiff; HistoryFloor; record/save/load/replay twice plus a torture replay, and a tampered input is caught at the next checkpoint; a table-hash mismatch is rejected; the sink doesn't change hashes and replays don't log; TransitionLog collapsing.
  - PlayMode `RollbackDeterminismTests` (M1 scene, real KCC, 3 characters):
    - Record 1800 ticks, then replay twice plus once with torture, all to an identical hash.
    - Soak of 6000 ticks with torture on (CI).
    - `[Explicit]` 36,000-tick soak. Run it by name.

## Questions for user
1. The Debug assembly namespace is `Game.Character.DebugTools`, to avoid shadowing UnityEngine.Debug. OK?
2. `SimRunner.HistoryFloor`: out-of-tick spawns block any rollback across them. Later, spawns should become SimCommands. OK?
3. Runtime now references Game.Character.Debug. Is the overlay allowed in shipping builds, or should it get a define constraint later?

## Static pre-review
Reviewer, 2026-12-14. Static only: Unity was hung, so nothing was compiled or run in Unity. Scope: `git diff feature/M1...m1/07-rollback-determinism` (ad9a2d4). Rider reports no errors in RollbackTorture.cs or LocalTickRunner.cs. **No blocking bugs found and no fixes committed.**

### Hard rules: OK
- **Sink is write-only.**
  - `ISimDiagnosticsSink` is reached only via `SimContext.Diagnostics`, and the sim never reads it back.
  - Every `Report*` call is guarded by `ctx.Diagnostics != null` or by `Report`'s own null return, so nothing is built or allocated when the sink is null.
  - `MovementModeSystem`'s jump/jump-cut branch rewrite is logically identical to the old `if/else if (!frozen)`.
  - `ReportSprint` and `ReportJump` take `in` and only read. `Locomotion.ReadStick` is called with discarded `out`s.
- **Replays never get the sink.** `RollbackAndReplay` builds a `SimContext` without diagnostics, and `InputLogReplayer` uses a fresh runner. Covered by `DiagnosticsSink_DoesNotChangeResults_AndReportsReasons`, which also checks that a replay doesn't log.
- **Torture RNG is outside the sim.** The SplitMix64 lives in `RollbackTorture`, outside `WorldState`. A depth is drawn even when the rollback is skipped, so the sequence depends only on the seed.
- **HistoryFloor.** It is raised only by `SaveSnapshot`/`LoadWorld`, which are out-of-tick mutations, and it blocks only rollbacks that cross one. It can't hide a divergence: every tick after the floor is still tortured, and a skipped rollback is counted in `Skipped`, not in `Rollbacks`.
  - Note for M7: reconciliation across a spawn will be refused, not silent. Spawns must become SimCommands before networking (handoff Q2).
- **Debug asmdef.** It references only Sim, plus UnityEngine/IMGUI, which matches the AGENTS.md table. Runtime → Debug is composition-only (handoff Q3, still open).

### Torture correctness: OK
- **Expected values are taken before the rollback.** These are the intermediate prefix hashes and the full `Hash()` and world copy at the present tick. They are compared with the re-stored snapshots and the world after the replay.
  - Every tick is checked live against replay at least once: its full hash is checked when it is the present tick.
  - Later rollbacks then compare replay against previous replay, which is fine for a deterministic replay.
  - It is not comparing state with itself. `Torture_HiddenStateMotor_IsDetectedWithFieldDiff` is a negative test that proves the harness can fail.
- **Replay uses the recorded input ring.** It goes through `LocalTickRunner.RollbackAndReplay`, so `SimEventPresenter.PresentReplay` diffs every torture replay. Presenters read `World` after the replay, so interpolation sees the same state as long as the replay is deterministic.
- **Input log.**
  - It stores the initial raw WorldState, the SimTables `ContentHash`, sparse inputs and commands, checkpoints and the final hash.
  - On load it checks the magic, the version and `sizeof(WorldState)`. `Replay` rejects a tables-hash mismatch (tested).
  - `TickInput.Equals` compares integers only, so "empty" frames compact losslessly.
  - The tamper test proves replay can fail, and the PlayMode test compares the live hash with the replay hash using real KCC.

### Findings (non-blocking nits; 3, 4, 5, 6, 7 fixed in 6ffd1d5 / e79d907, 1 and 2 still open)
1. `InputLogRecorder.Capture` checks `HistoryFloor > StartTick`. It misses a `SaveSnapshot` (spawn) at the *same* tick as `StartTick` after the recorder was built, because the floor stays equal.
   - `LocalTickRunner.SpawnCharacter` discards the recorder, so this only affects direct `SimRunner` users. It is not silent either: replay fails at the first checkpoint.
   - Possible hardening: on the first Capture, compare `StateHash.World(Snapshots.Get(StartTick))` with the hash of `InitialWorld`.
2. `RollbackTorture.Step`: if an intermediate prefix hash differs but the present full hash matches (a divergence that heals itself), the report has `ExpectedHash == ActualHash` and an empty `Diff`, because only hashes of the intermediate ticks are kept. It is still counted. Consider saying "transient divergence at tick X" in `ToString`.
3. The inspector `tortureMode` bool is read only in `Initialize`. Toggling it in the Inspector during play does nothing; use F2 or the `TortureMode` property.
4. `ReplayLastLog` lets `InputLog.Load` exceptions (corrupt or old-layout file) escape into `OnGUI`. Consider a try/catch that sets `RecorderStatus`.
5. The 3 missing .meta files (SeededInputScript.cs, DebugToolsTests.cs, RollbackDeterminismTests.cs) are known (TODO 0). Nothing references their GUIDs.
6. Soak timeouts: 600 s for 6,000 ticks and 1 h for the `[Explicit]` 36k soak are generous. The record/replay UnityTest has no `[Timeout]`, so it uses the default of 180 s. That should be ample for 1,800 ticks × 4 runs, but confirm the timing.
7. Key bindings: `InputSystem_Actions.inputactions` has no F-key bindings, so F1–F4 don't conflict. However, `activeInputHandler: 1` (Input System only) means the overlay relies on IMGUI `Event.current` KeyDown. That should still be delivered, but verify it in Play mode. If it isn't delivered, switch to `Keyboard.current` in a Debug→InputSystem-free way, e.g. polling from Runtime.

### Unity-dependent verification: done (see Verification above), except physical F-key presses
- [ ] Editor responsive. Run `refresh_unity`, the console shows 0 compile errors, and the 3 generated .meta files are committed.
- [ ] EditMode: all of `DebugToolsTests` plus the existing suites pass.
- [ ] PlayMode: `InputLog_RecordedInScene_ReplaysToIdenticalHash_TwiceAndUnderTorture` passes with 30 checkpoints, and torture shows 0 divergences. This is the first real-KCC proof that a lazily created replay motor host gives the same results as the live host. Watch first-tick divergence.
- [ ] PlayMode: `Soak_TortureEveryTick_ZeroDivergences` (6,000 ticks) passes. Record the ms/tick from the log.
- [ ] Run the `[Explicit]` `Soak_TenMinuteSession_36000Ticks_ZeroDivergences` by name. Record the timing and 0 divergences (M1 Done-when).
- [ ] `SimDebugOverlay` is added to M1_Movement with `source` = Tick Runner and the scene is saved. In Play mode, F1–F4 work with Input-System-only handling, and ~10 s with torture ON shows 0 divergences.
- [ ] F3 record, then F4 replay in the scene logs "OK" with the same final hash. A file is written to `<project>/Logs/InputLogs/`, which is gitignored.
- [ ] The existing M1 PlayMode scene test is still green (CameraInputBridge now runs at -75).
- [ ] Unity noise is reverted, then commit. The user answers handoff Q1–Q3 before merging into feature/M1.

## Final review
Reviewer, 2026-12-14. **Verdict: APPROVED.** Merged into feature/M1 as `813453e` (--no-ff, not pushed). The merged tree is identical to the branch tip `e79d907`.

### Scope checked
- `git diff feature/M1...m1/07-rollback-determinism` (3 commits), concentrating on 6ffd1d5 and e79d907. The static pre-review conclusions still hold: hard rules are intact, the torture harness compares live state against replay (not state against itself), and the diagnostics sink is write-only and never handed to replays.
- No KCC source is committed. Only the pre-existing `Assets/ThirdParty/KCC-Setup~` asmdefs are tracked; nothing in this diff touches ThirdParty. Every new .cs has a .meta.
- Asmdefs: `Game.Character.Sim` has `references: []`. Debug → Sim only. Runtime (the composition root) gained `Unity.InputSystem`. That is fine, since Runtime already composes Input. The Debug assembly stays free of input dependencies.
- DebugHotkeys polls `Keyboard.current` F1–F4, which are serialized as Key values 94–97. `InputSystem_Actions.inputactions` has no F-key bindings, so there is no conflict. It is debug-only and never feeds the sim.
- Scene diff: the new `Debug Overlay` GameObject (SimDebugOverlay with source = Tick Runner, plus DebugHotkeys, GUIDs match the .metas) and the LocalTickRunner serialized fields (torture fields added, `showStats` removed along with the old OnGUI label). No other churn.
- e79d907 fixes: the inspector `tortureMode` sync in Update is correct, because the property writes the field back, so it is a no-op otherwise. On corrupt logs, a truncated file throws EndOfStreamException, which is an IOException and is caught. Bad magic, version or size throws InvalidDataException, which is also caught. Negative counts just give empty loops. The `[Timeout(600000)]` on the record/replay test is fine.

### Findings
- No blocking issues and no reviewer commits.
- Pre-review nits 1 and 2 are still open and non-blocking:
  - Nit 1: the recorder misses a same-tick spawn. It is not silent, because replay fails at the first checkpoint.
  - Nit 2: a divergence that heals itself is reported with equal hashes and an empty diff. Track both for the M7 hardening pass.

### Tests (Unity 6000.0.78f1)
- Branch: no compile errors (only Unity AI "NoSubscription").
  - EditMode: 117/117 passed.
  - PlayMode: 15 passed, 0 failed, 1 skipped. The skipped test is the `[Explicit]` 36k soak; the implementer's run reported 0 divergences in 34.9 s and was not rerun. The 6000-tick CI torture soak and the record/replay test passed.
- feature/M1 after the merge: EditMode 117/117 passed.
- Unity noise in ProjectSettings.asset and EditorSettings.asset was reverted.

### M1 Done-when coverage
- Rollback torture reports zero divergences: the 6000-tick CI soak, plus the explicit 36k (10-minute) soak run by the implementer.
- A recorded input log replays to an identical hash: both PlayMode and EditMode tests, including a tampered-input negative test.
- "Run, sprint, jump smoothly" is covered by task 06 and its scene test.
- Still manual: a hands-on F1–F4 / F3→F4 check in Play mode.

### Recommendations on Q1–Q3
- **Q1.** Keep `Game.Character.DebugTools`. Shadowing `UnityEngine.Debug` across `Game.Character.*` would be a constant annoyance. The difference from the AGENTS.md assembly name (`Game.Character.Debug`) is acceptable because the assembly name is unchanged. Worth a one-line Decision-Log note.
- **Q2.** Agree. HistoryFloor is the right stopgap: it refuses loudly rather than silently deleting. Converting spawns and despawns to tick-stamped SimCommands should be an explicit M7 prerequisite, or M4 when AI/NPC spawning arrives. Add it to the Implementation-Order M7 notes.
- **Q3.** Allow it in development builds for now. Before any public or shipping build, gate `SimDebugOverlay`/`DebugHotkeys` (and Runtime's Debug reference) behind `DEVELOPMENT_BUILD || UNITY_EDITOR`, or a `GAME_DEBUG_TOOLS` define constraint on the Debug asmdef with a Runtime-side `#if`. Torture and input-log replay are valuable in dev builds for multiplayer repro, so don't strip them from development builds.
