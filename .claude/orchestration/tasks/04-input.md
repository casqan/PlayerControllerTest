# M1 / 04 — Input (handoff)

Branch: `m1/04-input` (from `feature/M1`), not merged/pushed.
Commits: 956ef5c (sim edges + intents + tuning + input layer + actions asset), 50e9c86 (EditMode tests).

## Files
```
Assets/Game/Character/Sim/
  Systems/InputEdgeSystem.cs   InputButtons (AllMask, BitIndex, FromBitIndex), IntentContext (transient), InputEdgeSystem.Tick
  Tables/SimTuning.cs          InputTuning {DefaultHoldThresholdTicks=20}, SimTuning {Input}
  Tables/SimTables.cs          + ctor overload (defs, tables, SimTuning), `ref readonly Tuning`, tuning hashed into ContentHash
  State/CharacterState.cs      InputEdgeState += PressIntents/TapIntents/HoldIntents/ReleaseIntents, PendingHoldThreshold[32], helpers
  Core/Interfaces.cs           IInputSource doc contract, NEW ICameraAngleProvider
  Core/WorldSimulation.cs      PhaseEdges calls InputEdgeSystem with IntentContext.None
Assets/Game/Character/Data/
  SimTuningAsset.cs            SO "Game/Character/Sim Tuning" → ToSimTuning(); SimTablesBaker.Bake(registry|defs, SimTuningAsset tuning = null)
  SimTablesBaker.cs            SimTablesBuilder.Tuning field
Assets/Game/Character/Input/
  ButtonLatch.cs               pure: Observe(held, pressedExtra, releasedExtra) per frame; Consume(out held, out latched, out released) per tick
  SkillPageResolver.cs         pure: physical Skill1..N + page (modifier / cycling) → SkillSlot0..7, slot fixed from press to release
  TargetSwitchDetector.cs      pure: right-stick flick / mouse flick → latched TargetSwitchDirection (serializable thresholds)
  PlayerInputSampler.cs        pure core: FrameInput struct, ObserveFrame(in FrameInput), BuildTick(move, ICameraAngleProvider)
  PlayerInputSource.cs         MonoBehaviour : IInputSource, reads InputActionAsset map "Player"
Assets/InputSystem_Actions.inputactions   Player map extended (see below)
Assets/Game/Character/Tests/EditMode/InputEdgeTests.cs (incl. QuantizationTests), PlayerInputLatchTests.cs; asmdef + Game.Character.Input
```

## API summary
**Runner → input**: `TickInput ti = playerInputSource.Sample(tick)` exactly once per simulated tick, in order, then write it
into `inputs.ForEntity(id)` and `runner.Step(in inputs)`. Never call Sample for replays (use the recorded ring).
`Sample` first polls the current frame (guarded once per `Time.frameCount`) so the runner's Update may run before or after the
source's own Update (`[DefaultExecutionOrder(-100)]`). Several ticks in one frame: first tick gets the latched presses,
the rest only the held mask. Move stick + camera are read at tick time; move clamped to unit circle then quantized.
Inspector: assign `actions` (the InputSystem_Actions asset), `skillButtonsPerPage` (default 4), optional `cameraAngleProvider`
(MonoBehaviour implementing the interface) — or set `PlayerInputSource.CameraAngleProvider` from code.

**ICameraAngleProvider** (in Sim/Core/Interfaces.cs so Presentation can implement it without referencing Input):
`bool TryGetCameraAngles(out float yawDegrees, out float pitchDegrees)` — yaw = Unity `eulerAngles.y` convention
(0 = +Z, clockwise from above), pitch = Unity euler-x convention (positive = looking down), any wrapping is normalized to
[-180,180) and clamped to ±90 by quantization. Return false when no camera → last value is kept. Task 06: the Cinemachine
rig implements this and is assigned to the source. Fallback until then: `Camera.main.transform`.

**Intents in CharacterState.InputEdges** (all bitmasks of `InputButton`, overwritten each tick by Edges phase):
`PreviousHeld` (= held this tick after the phase), `Pressed`, `Released`, `PendingTapHold`, `PressIntents`, `TapIntents`,
`HoldIntents`, `ReleaseIntents`, `HoldTicks[32]` (world ticks, saturating), `PendingHoldThreshold[32]`.
Helpers: `IsPressed/IsReleased/IsHeld(b)`, `GetHoldTicks(b)`, `HasIntent(type, b)`, `IntentMask(type)`, `AnyIntent`.
CharacterState grew 816 → 896 B (stride 1024 unchanged); layout guard passes.

**Rules implemented** (InputEdgeSystem): Pressed = (latched|held) & ~prevHeld (a non-latching rising edge still counts) plus
re-press (held→released+pressed inside one tick, held now ⇒ Release then Press, HoldTicks restarts at 1).
Released = prevHeld & ~held, or intra-tick tap (latched & releasedLatched & ~held & ~prev).
Intents: press of a button not in `IntentContext.HoldMask` → Press at once. In HoldMask → pending; released before threshold
→ Tap at release tick (intra-tick tap → Tap at once); HoldTicks reaches threshold → Hold at that tick (threshold 1 ⇒ press
tick), later release gives nothing. Threshold = per-button `IntentContext.HoldThresholdTicks` (the transition's "Hold ≥ N"),
0 ⇒ `SimTables.Tuning.Input.DefaultHoldThresholdTicks`; captured at press time. Release intents only for buttons in
`IntentContext.ReleaseMask`. Stale pending thresholds are zeroed so state stays canonical for hashing.

**M2 hook**: in `WorldSimulation.PhaseEdges`, replace `IntentContext.None` with one built from the current action's
transitions / entry table (`ctx.SetHold(button, n)`, `ctx.SetRelease(button)`). Buffer phase then reads the intent masks
and applies tier / same-tick priority (Evade > Ultimate > Skill > Heavy > Light).

**Tuning location**: `SimTuning` baked into `SimTables` (`ctx.Tables.Tuning.Input`), authored on a `SimTuningAsset` and
passed to `SimTablesBaker.Bake(registry, tuningAsset)`. Part of ContentHash. No asset instance created yet — the runner/bootstrap
task should create `Assets/Game/Content/SimTuning.asset` and pass it (null ⇒ defaults). Gravity could move here too.

**Action map "Player"** (KB/M | Gamepad): Move/Look unchanged; Jump Space | South; **Dodge** (was Sprint, same id) LeftShift |
East; LightAttack (was Attack) LMB | West; HeavyAttack RMB | North; Aim LeftCtrl | LT; Fire V | RT; LockOn MMB, Tab | R3;
Interact G | D-pad down (Hold interaction removed: tap/hold is a sim concern); Ultimate R | D-pad up; Skill1..4 E,Q,F,C |
RB, D-pad left, D-pad right, L3; SkillPageModifier LeftAlt | LB; SkillPagePrevious/Next 1 / 2 (KB only). Crouch removed.
UI map untouched. Bindings are placeholders (runtime rebinding is a later task).

## Design ambiguities + resolutions
- **Sprint action**: task asked for a Sprint action, but Design/02 + Decision 56 say no sprint button (sprint = hold Dodge).
  Renamed the asset's Sprint action to Dodge (same binding id/LeftShift). The M1 movement task should enter sprint from
  `InputEdges.GetHoldTicks(InputButton.Dodge)` / Dodge held while no dodge action exists yet (M2 makes it a Hold intent).
- **Hold threshold source**: Design/05 puts "Hold ≥ N ticks" on the transition, so the threshold comes from the context per
  button; the tuning default is only a fallback. Captured at press so a context change mid-hold can't alter it.
- **Hold clock**: HoldTicks counts world ticks (physical holding continues through hit-stop). Design/08 lists "combo Timing"
  as scaled; hold isn't named. Flag if holds should freeze in hit-stop.
- **Release intents** only for buttons with a Release transition in context (otherwise every release would compete in the
  single-slot buffer). M1 context is empty ⇒ only Press intents occur in M1.
- **Re-press inside one tick** (release + press between two ticks) → Released and Pressed both set; a pending tap/hold of the
  old press resolves as Tap and the new press starts fresh.
- **Intents as per-type masks** (not a single intent) because several buttons can fire on one tick; the buffer picks.
- **TargetSwitch** flicks are reported regardless of lock-on; the sim (Targeting, Design/09) ignores them when not locked on.
- **Skill pages**: implemented (trivial): page = (cycled base page + modifier) % pageCount; pageCount = 8 / buttonsPerPage.
- **ICameraAngleProvider** lives in Sim (like IInputSource) because Presentation may not reference Input.
- Input System test fixtures not used; latching is tested through the pure classes (`PlayerInputSampler` drives the same code
  the MonoBehaviour uses). `PlayerInputSource` itself has no automated test (needs devices / InputTestFixture).

## Test results
Zero compile errors (console: only Unity AI "NoSubscription"). EditMode: **90/90 passed**, of which 34 new
(InputEdgeTests 20, QuantizationTests 4, PlayerInputLatchTests 10): press/release/hold counting + saturation, intra-tick tap,
re-press, Tap/Hold/Release intents, threshold default + capture, held-across-rollback replay from every 3rd tick (identical
state hashes), SimRunner rollback torture with random latched input (zero divergences), tuning in ContentHash,
quantization round-trip/wrap/clamp/determinism, latch with many frames/tick and many ticks/frame, skill pages, target switch.

## Questions for user
- Should held-button counting (tap vs hold threshold) pause during hit-stop (scaled action ticks) or keep counting in world
  ticks (current)? Affects how charge attacks feel after a hit.
- Confirm removing the asset's Crouch action and renaming Sprint→Dodge / Attack→LightAttack / Previous,Next→SkillPage*.
- Decision-Log candidates: intents stored as per-type bitmasks; hold threshold captured at press; `SimTuning` in SimTables
  (hashed); ICameraAngleProvider in Sim.

## Review

**Verdict: APPROVED** — merged `m1/04-input` into `feature/M1` (--no-ff). No fix commits needed.

**Verification:** Unity refresh + compile clean (only Unity AI "NoSubscription" in console). EditMode 90/90 passed.

**Findings**
- Hard rules OK: all edge state (`PreviousHeld`, `Pressed/Released`, `HoldTicks`, `PendingTapHold`, `PendingHoldThreshold`, intent masks) lives in `CharacterState.InputEdges` (fixed buffers, blittable); `InputEdgeSystem` is stateless; no Unity time / statics in sim; `IntentContext` is transient per-tick (built from combo graph in M2). Stale thresholds are zeroed so state stays canonical for hashing.
- `SimTuning` is baked into `SimTables` and hashed into `ContentHash` (tested); hold threshold is data (`SimTuningAsset`), validated >= 1.
- Latching: `ButtonLatch` accumulates across frames, cleared only on `Consume` (once per tick); several ticks per frame deliver a press once (`ObserveFrameOnce` frame-guard + latch consume). Tested end-to-end through the sampler into the Edges phase. Rollback re-sim uses recorded `TickInput` (IInputSource contract documented; rollback torture test with zero divergences).
- Intra-tick tap, re-press within a tick, tap/hold with threshold captured at press: correct and tested.
- Skill pages: slot is pinned to the page at press until release; skill bits can't be spoofed by non-skill frame bits. Good.
- Input System: map enabled/disabled in OnEnable/OnDisable, sampler reset on disable, focus loss releases held buttons. Device switching works via action-level `IsPressed`/`WasPressedThisFrame` across bindings; look device type picks stick vs mouse flick.
- Minor (not blocking): release→press→release inside one tick while the button was held last tick (prev=1, held=0, both latches set) drops the middle tap (no Pressed). Practically unreachable at 60 Hz; could be handled later with `pressed |= prev & ~held & latched` + treating it as an intra-tick tap.
- Minor: page cycling (SkillPagePrevious/Next) has keyboard bindings only (1/2); no gamepad binding. Fine for M1.

**Recommendations on implementer questions**
- Renames Sprint→Dodge, Attack→LightAttack, Previous/Next→SkillPagePrevious/Next, Crouch removed: match Design/02's logical button list (sprint = hold Dodge, Decision #56; no crouch). No scene/script references the old names (grep over .cs/.unity/.prefab/.asset). Removing the Hold interaction on Interact is correct — tap/hold is decided in the sim, Input System interactions would hide raw edges. Accept.
- Tap-vs-hold in world ticks: Design/08's clock table doesn't list hold thresholds. World ticks is the right call (it measures a physical button hold; Design/08 says input buffering continues during hit-stop). Recommend the user approve and add "hold threshold / HoldTicks → world ticks" to the Design/08 clock table + a Decision-Log row.
- `ICameraAngleProvider` in Sim: acceptable. It's a dependency-free interface; Presentation may only reference Sim (not Input), so Sim is the only shared home. The sim never calls it.
- `Camera.main` fallback: acceptable as a stopgap until the camera rig (task 06) implements the provider; it's in the Input layer, not the sim. Task 06 should assign the provider explicitly.
