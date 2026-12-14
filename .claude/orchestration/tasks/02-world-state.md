# M1 / 02 — World state (handoff)

Branch: `m1/02-world-state` (from `feature/M1`), not merged/pushed.
Commits: 9ee6df8 (Sim state + core), bef67ef (EditMode tests).

## Files
```
Assets/Game/Character/Sim/
  SimConstants.cs            + capacities (MaxCharacters 128, CharacterStride 1024, MaxProjectiles 256, MaxProps 64,
                               MaxPendingHits 256, MaxEventsPerTick 128, MaxCommandsPerTick 8, DefaultHistoryTicks 64, Gravity)
  State/TickInput.cs         InputButton (17 bits), TargetSwitchDirection, TickInput (20 B), SimCommand(+Type), SimCommandBuffer,
                             TickInputs (per-slot inputs + commands), TickInputsExtensions
  State/MotorState.cs        MotorState (KCC mirror + sim-owned motion), MotorHits
  State/CharacterState.cs    CharacterState + sub-structs (Movement, Action, Buffer, InputEdgeState, External, Reaction,
                             Poise, ResourceState/Pool, Targeting, TimeScaleState, StatusEffect(s), HitRegistry, Equipment), enums
  State/WorldEntities.cs     ProjectileState (44 B), PropState (84 B), PendingHit (56 B), SimEvent (40 B), enums
  State/WorldState.cs        CharacterArray/ProjectileArray/PropArray/PendingHitQueue/SimEventBuffer, WorldState,
                             CharacterSpawn, WorldStateOps (accessors + structural ops)
  Core/FixedPoint.cs         Fixed16 (16.16), TimeScaleMath (EffectiveScaleFx, Step)
  Core/StateHash.cs          xxHash64 over raw bytes
  Core/TickRingBuffer.cs     TickRingBuffer<T> (snapshot ring + input-history ring)
  Core/Interfaces.cs         ICharacterMotor, IInputSource, SimTables (placeholder), SimContext
  Core/WorldSimulation.cs    SimulateWorld + 14 phase methods
  Core/SimRunner.cs          heap-owned world + rings, Step, RollbackAndReplay, Hash
  Core/SimLayout.cs          padding/bool/size guard (Validate / AssertValid)
Assets/Game/Character/Tests/EditMode/
  TestMotors.cs              FlatGroundTestMotor (y=0 plane), RecordingMotor (call order)
  WorldStateTests.cs         layout, hashing, rings, TickInput, world ops, time scale; TestWorlds helpers
  SimulateWorldTests.cs      determinism, rollback torture (depth 1-8), entity order, hit-stop freeze
```

## API summary for later tasks

**Sizes**: TickInput 20 B, TickInputs 2728 B, CharacterState 816 B (stride 1024), WorldState 167,208 B.
WorldState is big: keep it on the heap (class field / `new WorldState[1]`) and pass by `ref`/`in`. Never take it by value.

**Entity ids**: character slot `i` ⇔ EntityId `i + 1` (0 = none). Ascending slot loop = ascending id order, so phases need
no sorting. `WorldStateOps.AddCharacter(ref world, new CharacterSpawn{Position, Rotation, Team, MassClass})` takes the
lowest free slot, MemClears it and writes defaults (identity rotation, GravityScale 1, LocomotionWeight 1, Mode Grounded,
TimeScale.ScaleFx = 1.0, ground normals up); returns id or 0 if full. `RemoveCharacter` zeroes the slot; ids are reused
(no generation counter yet). Access: `world.Character(id)` / `world.CharacterAtSlot(slot)` return `ref CharacterState`;
`world.IsCharacterActive(id)`; readonly copy via `world.GetCharacter(id)` on an `in WorldState`.
Props: same scheme (`AddProp`, `world.Prop(propId)`), `MotorState.AttachedMoverId` holds a prop id.
Projectiles: `SpawnProjectile(ref w, owner, defId, pos, vel, flags)` → slot index or -1; ids from `++NextProjectileId`;
`DespawnProjectile(ref w, index)`; LIFO free-list encoded relative (`next = i + 1 + NextFreeOffset`) so zeroed memory is a
valid all-free list. Pending queue: `PushPending` / `PendingAt` / `ClearPending` (Reactions phase clears it every tick;
`Overflow` counts drops). Events: `PushEvent` / `EventAt` / `ClearEvents` (cleared at start of each tick).
RNG: `WorldStateOps.NextRandom(ref world)` (SplitMix64 on `WorldState.RngState`; seeded by `Reset(ref w, seed)`).

**TickInput / TickInputs**: fields exactly per Design/02 + `Reserved` byte. Helpers: `IsHeld/IsLatched/IsReleasedLatched`,
`SetHeld`, `Move` (Vector2 ↔ sbyte), `CameraYawDegrees` (ushort, wraps), `CameraPitchDegrees` (short, ±90°),
`TargetSwitchDir`. `inputs.AtSlot(slot)` / `inputs.ForEntity(id)` (ref), `inputs.Get(slot)` (copy from `in`),
`TryAddCommand` / `GetCommand`, `Clear`. Task 04 (edges): fill `PhaseEdges` in WorldSimulation using
`CharacterState.InputEdges` (PreviousHeld, Pressed, Released, PendingTapHold, HoldTicks[32]).

**SimulateWorld(ref WorldState, in TickInputs, in SimContext)** (`WorldSimulation`): throws if `ctx.Tick != world.Tick` or
motor null; runs phases 1-14 then `world.Tick++`. Convention: `world.Tick` = next tick to simulate; the snapshot keyed N is
the state at the *start* of tick N; inputs keyed N are those applied when simulating N. Each phase is a private static
method with a `for slot … if (c.Active == 0) continue;` loop — fill the stub in place, call a stateless system.
Implemented in M1 skeleton: Input (clears events), Action (only `TimeScaleMath.Step` — consumes hit-stop, sets DeltaFx),
Velocity (planar = Locomotion×Weight + External; `VerticalVelocity += Gravity × GravityScale × dt × scale`), Motor
(stores Previous pose, desired = (Planar + up×Vertical) × scale, `MotorHits` reset, calls motor, decrements
UngroundTicks), Reactions (clears queue). Everything else is a stub.

**SimContext**: `new SimContext(tick, ICharacterMotor, SimTables)`, `Dt` = SimConstants.FixedDt, `WithTick(t)`.
`SimTables` is a placeholder (ContentHash only) for the ID-registry/baking task.

**ICharacterMotor**: `Move(int entityId, ref MotorState state, Vector3 desiredVelocity, Quaternion desiredRotation, float dt, ref MotorHits hits)`.
Contract (doc comment in Interfaces.cs): load the full MotorState (KCC `ApplyState`) before moving and write the full result
back (`GetState`), keep no state that is not overwritten from MotorState, collide only with static geometry + sim props,
force unground while `UngroundTicks > 0`, overwrite `hits`, don't touch sim-owned fields (VerticalVelocity, PlanarVelocity,
UngroundTicks, Previous*). MotorState field map to KCC `KinematicCharacterMotorState`: Position, Rotation, BaseVelocity,
MustUnground(byte), MustUngroundTime, LastMovementIterationFoundAnyGround(byte), GroundingStatus.{FoundAnyGround,
IsStableOnGround, SnappingPrevented}(bytes), .{GroundNormal, InnerGroundNormal, OuterGroundNormal}, AttachedRigidbody →
AttachedMoverId (prop id), AttachedRigidbodyVelocity.

**Hashing**: `StateHash.World(in world)`, `StateHash.Character(in world, id)` (per-entity divergence),
`StateHash.Of<T>(in T)` for any sub-struct, `StateHash.XxHash64(byte*, len, seed)`.

**Rings**: `TickRingBuffer<T>(capacity = 64)` — `Store(tick, in value)` (overwrites slot `tick % cap`), `Contains(tick)`,
`ref readonly T Get(tick)` (throws if evicted), `TryCopyTo(tick, ref target)`, `NewestTick`, `Clear()`.

**SimRunner** (pure C#, for LocalTickRunner / torture mode / tests): `new SimRunner(motor, tables, historyTicks, seed)`;
`ref World`; after spawning call `SaveSnapshot()`; `Step(in TickInputs)` records inputs[tick], simulates, stores snapshot
of the new tick; `RollbackAndReplay(tick)` restores snapshot and re-simulates recorded inputs to the present (false if
outside history); `Hash()`. Torture mode = Step, then RollbackAndReplay(Tick - rand(1..8)) and compare hash with the
pre-rollback hash (per-entity `StateHash.Character` for the report; sub-struct via `StateHash.Of(c.Motor)` etc.).

**Layout guard**: `SimLayout.Validate()` / `AssertValid()` — call at runner startup. When adding a field: keep each struct
padding-free (group bytes in 4s, add `ReservedN` bytes), no `bool`/`char`, update the `Size` const for byte-buffer
element types, bump `CharacterStride` if CharacterState > 1024. Add any new state root type to `SimLayout.StateRoots`.

## Padding / raw-byte hashing approach
1. All state structs are padding-free by construction (fields ordered, explicit `Reserved` bytes); `SimLayout` verifies
   recursively that the sum of field sizes == sizeof, and rejects bool/char/pointer fields. A negative test proves the
   check catches padding and bools.
2. World creation = `WorldStateOps.Reset` (MemClear of the whole block); character slots are MemCleared (full stride) on
   add/remove, pending/event entries are zeroed on clear. So the unused slack in each 1024-byte character slot is always 0.
3. Tests: `GarbageMemory_DoesNotLeakIntoHash` (0xAB-filled memory then Reset) and `ReusedSlot_HashesLikeFreshSlot`.

## Design ambiguities + resolutions
- **Math types**: Design/03 writes `float3`/`quaternion` (Unity.Mathematics). I used `UnityEngine.Vector3/Quaternion`:
  Mathematics is only a transitive package here (not in manifest), KCC uses Vector3/Quaternion (zero-cost mirror), and
  AGENTS.md allows "minimal UnityEngine (math)". Switching later is mechanical.
- **ICharacterMotor** gained an `int entityId` first parameter (the KCC adapter needs to know which motor instance to drive).
  Otherwise Design/03's signature.
- **Entity id = slot + 1** (Design/01 "slot = entity id order"). No generation counter, so ids are reused after removal;
  flag for M3/M4 if stale target ids become a problem.
- **SimContext.Tick** exists (per-entity systems need it) but must equal `world.Tick`; SimulateWorld throws otherwise.
- **Snapshot/hash** ("Events + snapshot" phase) happen in SimRunner after SimulateWorld, since the rings live outside
  WorldState (Design/01). The tick's SimEvent set lives in `WorldState.Events` (cleared at tick start), so the snapshot of
  tick N carries its events — the presenter can diff per-tick sets straight from the snapshot ring. Event pipeline task:
  define `SimEventType`s, the content-derived EventId hash, and the presenter diff.
- **Desired rotation / locomotion velocity** between phases are stored in `MovementState` (phases are separate loops; no
  hidden state). `MotorState` holds PlanarVelocity, VerticalVelocity, UngroundTicks, Previous pose per Design/01.
- **Velocity phase** implements the Design/03 formula now (gravity applied always). The movement task must reset
  `VerticalVelocity` when grounded (in the MovementMode phase) — currently it keeps accumulating while grounded.
- **Time scale**: `TimeScaleState` = HitStopTicks, ScaleFx (modifier product), AccumulatorFx (16.16 fractional remainder),
  DeltaFx (effective scale this tick). Stepped once per tick in the Action phase; velocity and motor are scaled by DeltaFx
  (hit-stop freezes motion and gravity). Action elapsed time is `ActionState.ElapsedTicksFx` (16.16) for M2.
- **Gravity** is a `SimConstants.Gravity` const (−19.62 m/s²) for now; AGENTS.md wants tuning in data — movement task may
  move it into SimTables / movement data.
- `TickInput` is 20 bytes (Design/02 fields = 19 + 1 explicit reserved byte), not 16.
- Capacities: 128 characters, 256 projectiles, 64 props, 256 pending hits, 128 events/tick, 8 commands/tick, ring 64.

## Test results
EditMode `Game.Character.Tests`: **27/27 passed** (incl. smoke test). Zero compile errors (only the unrelated Unity AI
"NoSubscription" console error; KCC example scripts emit CS0618 obsolete warnings).
Notable: 300-tick two-run determinism (hash equal every tick), 200-tick rollback torture with random depth 1–8 (zero
divergences), xxHash64 reference vectors, padding/garbage-memory tests.

## Notes
- `Assets/ThirdParty.meta` is untracked (KCC now under Assets/ThirdParty, gitignored). Per task 01 it should be committed
  with the KCC task; I left it alone.
- The Sim assembly does not reference Unity.Collections; `UnsafeUtility` comes from UnityEngine.CoreModule.
- The ring returns refs into managed arrays; Unity's GC is non-moving, and `fixed` is used wherever raw pointers are taken.

## Questions for user
None blocking. FYI decisions that could be logged in Decisions/Decision-Log.md if accepted: Vector3/Quaternion instead
of float3/quaternion, `entityId` parameter on `ICharacterMotor.Move`, entity id = slot + 1 with id reuse, SimEvents
stored in WorldState (snapshotted/hashed).

## Review
**Verdict: APPROVED**, merged into `feature/M1` as 115be84 (`--no-ff`). No reviewer fix commits were needed. Nothing was pushed.

### Deviations
- (a) Vector3/Quaternion instead of float3/quaternion: **acceptable**. AGENTS.md allows minimal UnityEngine math, the types are blittable and padding-free, and they mirror KCC directly. Design/03 and 07 still say float3, so the user should approve a Decision-Log row and a doc note.
- (b) `ICharacterMotor.Move(int entityId, ...)`: **acceptable**. The adapter needs it to select the KCC motor instance. Design/03's signature should be updated through a Decision-Log row.
- (c) Entity ids reused, no generation counter: **acceptable for M1, needs a user decision before M3/M4**. Stale ids in Targeting, the HitRegistry, PendingHit, the content-derived EventId and later network ids could alias a newly spawned entity in a reused slot. Options: a generation counter (in WorldState), or delaying slot reuse beyond the rollback window.
- (d) SimEvents stored in WorldState (snapshotted and hashed): **acceptable**. The snapshot ring gives the presenter the per-tick event sets Design/01 asks for, and hashing catches event divergence. It costs about 5 KB per snapshot. It would be good to log this decision.
- (e) Gravity is a constant: **acceptable for now**. The M1 movement task should move it into movement data or SimTables, because AGENTS.md says tuning values belong in data.

### Findings (none blocking)
- Hard rules hold. There is no Unity time; the only statics are immutable (`SimTables.Empty`, `SimLayout.StateRoots`); state has no references; all buffers are fixed and padding-free with a recursive guard and tests; slots and queues are MemCleared before reuse, so raw-byte hashing is sound. Iteration is slot = id order. Phases are static and stateless. The Sim asmdef has no references. There are no per-tick allocations: SimContext is a struct and the rings are preallocated.
- MotorState mirrors every KCC `KinematicCharacterMotorState` field, including the GroundingStatus sub-fields. `GroundCollider` is not part of the transient report. KCC's `LastGroundingStatus` is re-derived from GroundingStatus at the start of UpdatePhase1, and `_lastAttachedRigidbody` from `_attachedRigidbody`. The KCC adapter task should still confirm with the torture test that no other internal field (for example `_isMovingFromAttachedRigidbody`) leaks across ticks.
- Rollback: restore + replay reproduces state exactly in the torture test. One caveat: any out-of-tick world mutation (spawning) must be followed by `SaveSnapshot()`, otherwise a later rollback silently drops it. Later, runtime spawns/despawns should become SimCommands or sim-internal events.
- `VerticalVelocity` keeps accumulating while grounded (already noted). The movement task must reset it.
- Time scale currently scales gravity, external velocity and locomotion uniformly. Design/08 says locomotion scaling is "configurable per modifier", so this needs revisiting in M2/M4.
- Test gaps (fine for this task): input values don't affect the sim yet, so determinism tests mostly exercise motion and time scale; there's no test that a stateful motor is caught by the torture test.

### Tests
Refreshed and recompiled: no compile errors; the console showed only the Unity AI NoSubscription error and an MCP websocket notice. EditMode: 28/28 passed (27 Game.Character tests plus 1 Addressables stub).
