# M1 / 01 — Foundation (handoff)

Branch: `m1/01-foundation` (from `feature/M1`), not merged/pushed.
Commits: 8921d96 (gitignore KCC, remove Assets/Scripts), 1aa818f (asmdef layout + smoke test), c1876f8 (Cinemachine 3.1.4), fc800da (Physics.simulationMode = Script).

## Layout
```
Assets/Game/Character/
  Sim/            Game.Character.Sim.asmdef   (no refs, allowUnsafeCode=true, noEngineReferences=false)
                  AssemblyInfo.cs  -> [InternalsVisibleTo("Game.Character.Tests")]
                  SimConstants.cs  -> TicksPerSecond=60, FixedDt=1/60
  Motor.KCC/      Game.Character.Motor.KCC.asmdef  (refs Sim; KCC ref to be added when KCC is imported) — empty
  Input/          Game.Character.Input.asmdef      (refs Sim, Unity.InputSystem) — empty
  Presentation/   Game.Character.Presentation.asmdef (refs Sim, Unity.Cinemachine; Animation Rigging not yet installed) — empty
  Debug/          Game.Character.Debug.asmdef      (refs Sim) — empty
  Editor/         Game.Character.Editor.asmdef     (refs Sim, includePlatforms Editor) — empty
  Tests/EditMode/ Game.Character.Tests.asmdef      (refs Sim, UnityEngine/UnityEditor.TestRunner, nunit, UNITY_INCLUDE_TESTS, Editor only, allowUnsafeCode=true)
                  SimSmokeTests.cs
```
asmdefs reference by name (not GUID). rootNamespace = assembly name. AI, Gear, Net.FishNet not created (later milestones).
No PlayMode test asmdef (Design/14 doesn't require one); add `Tests/PlayMode` later if KCC/scene tests need it.

## KCC
Import path: `Assets/ThirdParty/KinematicCharacterController/` — gitignored together with its `.meta` (verified with `git status --ignored`).
`Assets/ThirdParty.meta` (parent folder) is NOT ignored and should be committed when the folder is created. Then add KCC's asmdef name to `Game.Character.Motor.KCC.asmdef` references (KCC ships `KinematicCharacterController` asmdef — verify the exact name after import).

## Packages / settings
- `com.unity.cinemachine` 3.1.4 (manifest + lock committed). Assembly name `Unity.Cinemachine`.
- `ProjectSettings/DynamicsManager.asset`: `m_SimulationMode: 2` (Script), set via `Physics.simulationMode` + SaveAssets. File was also reserialized to the current version (serializedVersion 13→23).
- Removed `Assets/Scripts.meta` (the folder was already empty; placeholder .cs stubs were already gone).

## Not committed (incidental, left in working tree)
- `ProjectSettings/ProjectSettings.asset`: Unity added `scriptingDefineSymbols: Standalone: SENTIS_ANALYTICS_ENABLED` (from com.unity.ai.inference) — unrelated.
- `Assets/Settings/DefaultVolumeProfile.asset`: URP reserialize — unrelated.
Decide whether to commit or discard; Unity may rewrite them again.

## Verification
- Compile: zero errors. Only console entry is an unrelated Unity AI "NoSubscription" error from generators.ai.unity.com.
- EditMode (Game.Character.Tests): 1/1 passed (`SimSmokeTests.SimAssembly_IsReferenced_AndTickRateIs60Hz`).

## Notes for later tasks
- `SimConstants` is the single place for tick rate / dt; extend rather than duplicating.
- Sim has allowUnsafeCode for raw-byte hashing.
- Animation Rigging is not installed; add `Unity.Animation.Rigging` ref to Presentation when it is (M2/M5).

## Questions for user
None — no design conflicts found.

## Review

**Verdict: APPROVED + MERGED** into `feature/M1` (merge commit c43fb22, --no-ff, not pushed).

Findings:
- asmdef refs match the AGENTS.md table: Sim has no references (unsafe on); Motor.KCC/Debug -> Sim; Input -> Sim + Unity.InputSystem; Presentation -> Sim + Unity.Cinemachine; Editor is Editor-only. Nothing references Presentation/Input/Net/Editor from Sim.
- The Tests asmdef is correct: overrideReferences + nunit.framework.dll, TestRunner refs, UNITY_INCLUDE_TESTS, Editor-only, autoReferenced=false.
- `git check-ignore -v` confirms that `.gitignore` ignores both `Assets/ThirdParty/KinematicCharacterController/` and `KinematicCharacterController.meta`.
- manifest has `com.unity.cinemachine` 3.1.4 and the lock file is updated.
- DynamicsManager `m_SimulationMode: 2` = SimulationMode.Script. The reserialization (v13->v23) is a harmless Unity upgrade.
- Every tracked file and folder under Assets/Game has a .meta, and there are no stray files. Assets/Scripts was removed.
- Nits (no action needed): AI/Gear/Net asmdefs are deferred to their milestones, which is fine. Debug has no explicit UI Toolkit ref yet; it isn't needed because UIElements is a UnityEngine module.

Tests: refresh + compile clean (console shows only the unrelated Unity AI "NoSubscription" error). EditMode run: 2/2 passed, including `SimSmokeTests.SimAssembly_IsReferenced_AndTickRateIs60Hz`.
