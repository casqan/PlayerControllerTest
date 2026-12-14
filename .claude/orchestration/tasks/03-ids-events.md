# M1 / 03 — IDs + events (handoff)

Branch: `m1/03-ids-events` (from `feature/M1`), not merged/pushed.
Commits: a9bc33c (registry, baked tables, content hash, SimEvent pipeline, presenter), 1716d6e (EditMode tests).

## Files
```
Assets/Game/Character/
  Sim/Tables/DefinitionKind.cs     DefinitionKind enum (Action, Moveset, Skill, Item, HitboxSpec, Projectile, Prop, Test=255)
  Sim/Tables/BakedTable.cs         IBakedTable, BakedTable<T : unmanaged> (sorted ids + rows, binary search, raw-byte hash)
  Sim/Tables/SimTables.cs          DefinitionEntry, SimTables (registry id→kind + one table per kind, ContentHash)  [moved out of Interfaces.cs]
  Sim/Events/SimEvents.cs          EmitResult, SimEvents (ComputeEventId, Create, Emit x2, Contains, At, Get, Clear)
  Sim/State/WorldEntities.cs       SimEventType {None, Jumped, Landed} + payload docs; SimEvent.Reserved -> WindowIndex; ParamF0/ParamF1
  Sim/State/WorldState.cs          SimEventBuffer += Duplicates, Reserved; EventAt/ClearEvents delegate to SimEvents (PushEvent removed)
  Sim/Core/WorldSimulation.cs      PhaseEvents comment only (set is final as emitted)
  Data/  (NEW asmdef Game.Character.Data, refs Sim; IVT -> Editor, Tests)
    IdentifiedDefinition.cs        abstract SO base (+ IdentifiedDefinition<TRow>)
    IdRegistryData.cs              RegistryEntry, LiveDefinition, RegistryIssue(Type), IdRegistryData (pure logic)
    DefinitionRegistry.cs          registry SO (wraps IdRegistryData)
    SimTablesBaker.cs              SimTablesBuilder, SimTablesBaker, BakeException
  Editor/IdRegistryTool.cs         menu Tools/Character/ID Registry/{Assign Missing IDs, Validate, Retire Orphaned Entries, Bake Tables + Content Hash, Select Registry Asset}
  Editor/IdRegistryInspectors.cs   DefinitionRegistryEditor (buttons, entry list), IdentifiedDefinitionEditor (read-only id)
  Presentation/Events/SimEventPresenter.cs   ISimEventListener, SimEventPresenter
  Tests/EditMode/TestDefinition.cs, SimEventTests.cs (15), IdRegistryTests.cs (13)
Assets/Game/Content/DefinitionRegistry.asset   the (empty) project registry, created by the tool
```
Editor asmdef now refs Data; Tests asmdef refs Data + Presentation.

## API summary

**Emit an event (sim system/phase):**
`SimEvents.Emit(ref world, SimEventType.Landed, entityId, position, sourceActionId: 0, windowIndex: 0, subKey: 0, param0, param1)`
(tick = `world.Tick`, the tick being simulated). Systems that only get the buffer: build with
`var e = SimEvents.Create(tick, type, entityId, pos, ...); e.ParamF0 = speed; SimEvents.Emit(ref world.Events, in e);`.
Returns `EmitResult.Emitted | Duplicate | Overflow`. EventId = xxHash64(entity, tick, type, sourceAction, window, subKey) folded to
uint, never 0. Use `subKey` when several events share the other five fields: projectile/explosion events pass the projectile
id (per Design/01), per-target events pass the target id. Same id in one tick → dropped + `Events.Duplicates++`; full buffer →
`Events.Overflow++`. Both are deterministic (depend only on emission order). Events are cleared at tick start (Input phase);
the snapshot of tick N+1 holds tick N's set.
Payloads: `Jumped` Position = take-off, Param0 = 0 (ground jump), ParamF1 = initial vertical speed. `Landed` Position = landing
point, ParamF0 = downward impact speed, Param1 = airborne ticks. Neither has a source action. Task 05 emits them.

**Presenter (Presentation):** `var p = new SimEventPresenter(historyTicks = 64); p.AddListener(ISimEventListener)`.
After `runner.Step(..)`: `p.Present(in runner.World)` (presents tick `World.Tick-1`). After `runner.RollbackAndReplay(t)`:
`p.PresentReplay(runner.Snapshots, t, runner.Tick)`. Per tick it diffs by EventId: unchanged ids fire nothing, new ids call
`OnSimEvent(in e)`, vanished ids call `OnSimEventCancelled(in e)` (the listener stops looping effects, otherwise ignores).
Ticks older than the window are ignored. The presenter is plain C# and allocation-free after construction. The LocalTickRunner
(MonoBehaviour) should own one, and VFX/SFX/camera-shake components implement `ISimEventListener`.

**Add an ID-ed definition type (M2+):**
1. In Sim: declare the row struct (unmanaged, padding-free, no bool; `BakedTable` checks this with `SimLayout.CheckType` and throws otherwise).
2. In Data (or Gear for items): `public sealed class ActionDefinition : IdentifiedDefinition<ActionRow> { public override DefinitionKind Kind => DefinitionKind.Action; protected override ActionRow BakeRow() => ...; }`.
   Reference other definitions by asset field and write `other.StableId` into the row. Variable-length data (windows lists)
   will need a richer `Bake(SimTablesBuilder)` override (e.g. a second table / flattened arrays). The single-row base covers the simple case.
3. Create assets, then Tools/Character/ID Registry/Assign Missing IDs (or the "Assign" button in the inspector). Commit the asset and `DefinitionRegistry.asset`.
4. Runtime: `SimTables tables = SimTablesBaker.Bake(registry);` at bootstrap → `new SimRunner(motor, tables)` / `SimContext`.
   Sim reads `ctx.Tables.Table<ActionRow>(DefinitionKind.Action).Get(id)` (ref readonly; throws if missing) or `TryGet`.
   `tables.ContentHash` (hex: `SimTablesBaker.FormatHash`) is the connect-handshake value.

**Registry rules (IdRegistryData):** a single global id space across kinds. `Register(guid, kind, asset, authoredId)` is
idempotent per GUID, adopts an authored id only if it is free and not retired, otherwise `AllocateId()` (a monotonic counter that
skips used and retired ids). `Retire(guid)` removes the entry and retires the id forever. `Validate(live)` reports MissingId,
DuplicateId, RetiredIdInUse, Unregistered, IdMismatch, KindMismatch, OrphanEntry, CorruptRegistry, NextIdNotAhead and
MissingAssetReference. Content hash = xxHash64 over FormatVersion, the sorted (id, kind) registry list, then each table in
ascending kind (header kind/rowSize/count, id bytes, raw row bytes). It does not depend on input order.

## Design ambiguities + resolutions
- **Where authoring SOs live.** Design/00 lists no assembly for ActionDefinition/MovesetDefinition SOs: Sim holds the baked
  tables, Gear holds equipment, and Editor holds the tools. Design/01 bakes "at load", so the baker must be runtime code
  (not Editor), and Sim may not contain SOs (hard rule and hook). **Resolution: a new `Game.Character.Data` assembly** (refs Sim
  only) for `IdentifiedDefinition`, the registry SO and the baker. Gear item definitions can derive from `IdentifiedDefinition`
  (Gear would reference Data). → Question 1.
- **Id source of truth.** The design says "registry asset (GUID → int)". The id is also stored on the definition (`_stableId`,
  read-only in the inspector) so the bake can read it. The registry stays authoritative, the tool writes its id back, and the bake
  from a registry throws on drift.
- **Single global id space** across kinds rather than per-kind ids. This is simpler, an id is unambiguous in logs and events,
  and it fits `int`. Existing `ushort DefinitionId` fields (ProjectileState, PropState) cap ids at 65535 for those kinds, which is fine for now.
- **EventId sub-key.** Design/01's key (entity, tick, type, action, window) collides when one window emits several events of
  one type (multi-target hits). I added an optional `subKey` (default 0, so it matches the design for plain events). Design/01
  already says projectile events use the projectile id, which is the same mechanism. Duplicates are dropped and counted, not silently merged.
- **SimEvent struct**: the former `Reserved` ushort is now `WindowIndex` (size still 40). `PushEvent` was removed. All emission
  goes through `SimEvents.Emit` (dedup). `SimEventBuffer` gained `Duplicates` + `Reserved` (padding-free, WorldState +8 B).
- **"Cancellable" events**: the presenter notifies every vanished event. Whether it can still be stopped is the listener's call
  (Design/01: "cancelled if still cancellable, otherwise ignored"). Payload-only changes under the same EventId (e.g. landing
  position drift after reconcile) are treated as "unchanged" and do not re-fire.
- **"Assets deleted while still referenced"** (Design/14) is covered as OrphanEntry (registry entry without an asset). Cross-asset
  reference checks need real content types (M2 validators).
- Only main assets are found (`FindAssets("t:IdentifiedDefinition")`). Sub-asset definitions are not supported (one GUID → one id).

## Test results
Refresh + compile: zero errors (console shows only the Unity AI "NoSubscription" error). EditMode: **56/56 passed**: 55
Game.Character tests (27 existing + 28 new) plus 1 Addressables stub.
New tests cover: EventId determinism, non-zero, dependence on all six key fields, independence from payload/emission order;
Emit dedup/overflow determinism; clear → canonical bytes; SimulateWorld clears stale events; presenter: first presentation
fires all, identical replay fires nothing, changed event → old cancelled + new fired, empty replayed tick cancels, ticks outside
window ignored, SimRunner rollback+PresentReplay fires nothing; registry: sequential/idempotent ids, retired ids never reused
(also when authored/restored), adoption of free authored ids, duplicated-asset reassignment, validation of duplicate id,
retired reuse, missing id, id/kind mismatch, orphan; bake: order-independent hash, value/id/reference/added-definition change →
different hash, revert → same hash, sorted lookup, typed-table cast error, duplicate/missing id rejected, registry bake ==
direct bake and drift detected, padded row type rejected, SimContext exposes tables.
Tool smoke run: Assign / Validate / Bake menu items run cleanly on the empty registry (empty-content hash `FE9FB42D95896CC1`).

## Notes
- `ProjectSettings.asset` (SENTIS define) was dirtied by Unity again and reverted. `.claude/` and `Assets/ThirdParty.meta` are untracked as instructed.
- The Rider post-edit hook reformats whole files on Edit/Write. I rewrote the touched task-02 files via script to keep the diffs minimal.
- No sim code emits events yet. The "no dupes across replay" integration with real emissions should be extended in task 05
  (Jumped/Landed + torture mode + presenter).

## Questions for user
1. **New assembly `Game.Character.Data`** (authoring SO bases, registry asset, runtime baker; refs Sim only) is not in the
   Design/00 table. Approve and add a row to Design/00 + Decision-Log, or say where authoring definitions should live instead.
2. **EventId `subKey`** extends Decision #47's key with an optional 6th field (projectile id / target id). This is consistent with Design/01's
   projectile rule. Log it as an amendment?
3. **Single global stable-id space** across all definition kinds (vs per-kind). It is fine either way for now, but it should be decided before content exists.

## Review

**Verdict: APPROVED, merged into feature/M1 (23beeb3, --no-ff, not pushed).** One reviewer commit: 53051b4. It adds a duplicate-GUID check to `IdRegistryData.Validate` (CorruptRegistry). The Rider formatter also rewrapped some lines in that file.

Tests: EditMode 56/56 pass, before and after the fix. No compile errors. The console shows only Unity AI "NoSubscription". The layout guard (`SimLayout` list includes WorldState and SimEvent) still passes. SimEvent stays at 40 bytes. `SimEventBuffer` gained `Duplicates` and `Reserved` and has no padding.

### Findings
- Hard rules OK:
  - No new mutable statics. `SimTables.Empty` is immutable.
  - The sim reads only `SimTables`/`BakedTable<T>`, which are sorted and immutable copies. It reads no ScriptableObjects.
  - Sim does not reference Data, Editor or Presentation.
  - Emit allocates nothing. Dedup is a linear scan, which is fine at this capacity.
- EventId is content-derived: xxHash64 over (entity, tick, type, action, window, subKey), folded to 32 bits, and 0 maps to 1. There is no counter. Duplicate drops and overflow drops depend only on emission order, so they are deterministic. Both are counted in the state and hashed.
  - Note: a true 32-bit collision in the same tick would silently drop a legitimate event. The odds are negligible at this capacity. The `Duplicates` counter makes it visible.
- Registry:
  - Ids come from a monotonic counter or from adopting an authored id that is free. They never depend on asset order.
  - Retired ids are never reallocated. A duplicated asset gets a fresh id.
  - Validate covers missing, duplicate, retired-in-use, unregistered, mismatch, orphan and corrupt cases, plus nextId-not-ahead.
  - Minor:
    - Adopting an authored id below `_nextId` that was never retired is allowed. This only matters after a VCS revert of the registry.
    - `Register` on an existing GUID ignores a kind change. The tool skips it and Validate flags it.
- Content hash:
  - It is order-independent: definitions and rows are sorted by id, and tables are hashed in kind order.
  - It covers the format version, the registry (id, kind), and each table's header, ids and raw rows.
  - Retired ids are not hashed. That is fine because they have no runtime effect.
- Presenter diff is correct:
  - known tick: cancels vanished ids and fires new ones; identical sets do nothing
  - unknown slot: fires everything
  - ticks at or before newest−window: ignored, so nothing re-fires
  - `PresentReplay`: skips snapshots that were evicted
  - ticks beyond the replay horizon: keep their stored set and are diffed when they are next presented
  - empty set: cancels
  - `Clear()` handles a hard snap past the window
  - payload-only changes with the same id do not re-fire, by design
  - Minor: a listener that adds or removes listeners during dispatch would change the list mid-loop. That is acceptable for now.
- Test quality is good. The tests cover each EventId field, independence from payload and order, overflow and dedup, clearing and the hash, all presenter edge cases, the SimRunner rollback integration, registry allocation and retirement, hash order and sensitivity, and rejection of padded rows.

### Open questions — recommendations
1. **Game.Character.Data assembly: keep it.**
   - It references only Sim. Sim does not reference it. Editor and Tests reference it, and `InternalsVisibleTo` is limited to Editor and Tests.
   - It is the right shape: authoring ScriptableObjects and the baker are runtime code that runs at load, so they cannot live in Editor. Gear and the Action System (M2) will derive their definitions from `IdentifiedDefinition<TRow>` here.
   - Action: add it to the Design/00 assembly table ("Game.Character.Data — Sim only"), add a Decision-Log row, and add it to the AGENTS.md table.
2. **subKey: implemented, not just proposed.**
   - It is an optional 6th field, default 0, hashed in the key. It is not stored in SimEvent.
   - It matches Design/01's note that projectile events use the projectile id.
   - Recommend formalizing it: amend Design/01 line 133 and Decision #47 to say `hash(entity, tick, type, sourceAction, windowIndex, subKey)`.
3. **Global id space: keep it.**
   - It is what was implemented. An id names exactly one asset, and the kind only selects the table.
   - That makes ids unambiguous in logs, net messages and the content hash. Cross-kind misuse is caught by checking the kind against the table, at no cost.
   - Per-kind spaces would need (kind, id) pairs everywhere.
   - Document it in Design/01 or 14.
