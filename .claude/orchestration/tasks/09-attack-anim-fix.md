# Task 09: "attack animation plays only once" (attack-anim): investigation, no code change

Branch: `m1/09-attack-anim-fix` (created from feature/M1; **no commits**, because nothing was wrong to fix).

## Summary
There is no attack animation. The user later said the "attack" was the jump **landing** animation. Every jump plays the
landing animation; this was verified. The **one** landing the user sees without jumping is a cosmetic **spawn landing**:
the PlayerSpawn sits 5 cm above the ground, so the character falls for a few ticks, gets a `Landed` event and plays
Land once at the start of Play mode. That probably overlapped the user's first left-click. LMB (LightAttack) has no
animation in M1 by design, because attacks are M2. So "attack once, then never again" was the spawn Land followed by
inert LMB clicks.

## Evidence
- **No stray components.** Player.prefab has only CharacterPresenter. Its nested Model is Kevin Iglesias
  `Human_BasicMotionsDummy_M.prefab`, whose only script is `SpineProxy` (bone rotation copy, no input or animation).
  The M1 scene has only our scripts plus Cinemachine/URP. Nothing else reads the mouse or plays clips.
- **Clips are mapped correctly** (resolved by GUID): Idle01/Walk01/Run01/Sprint01 blend tree, JumpStart = `HumanM@Jump01 - Begin`,
  Fall = `HumanM@Fall01` (loop), Land = `HumanM@Jump01 - Land` (18 frames, no loop).
- **Land clip check.** `HumanM@Jump01 - Land` is the pack's only in-place male landing clip. The only other landing clip,
  `[RM] - Land`, uses root motion and is barred by hard rule 6. No better landing or recover clip exists in the pack, so it was kept.
- **Spawn landing (Play mode trace, frames from play start):** f0 Loco, Grounded=false, vy=-0.65 → f6 Fall →
  f11 Land (`HumanM@Jump01 - Land`) → f45 Locomotion/Idle01. PlayerSpawn is `localPosition.y = 0.05`
  (M1_Movement.unity). `MovementModeSystem` emits `Landed` on the first ground contact.
- **Repeated jumps (temporary PlayMode test, real-time runner, scripted `IInputSource`, 4 jump pulses 120 ticks apart,
  `ISimEventListener` registered on `runner.Events`):** passed with Jumped=4, Landed=4 delivered via SimEventPresenter, and
  the animator trace was `42:JumpStart 70:Land 92:Locomotion 162:JumpStart 189:Land 212:Locomotion 282:JumpStart 310:Land
  332:Locomotion 402:JumpStart 430:Land 452:Locomotion`. JumpStart and Land play every time. The test was deleted
  because the coordinator asked for a regression test only if there was a bug.
- The animator graph is sound. AnyState→JumpStart (Jump trigger, no self-transition); JumpStart→Land (Land trigger) or →Fall (exit 0.85);
  Fall→Land (Grounded); Land→Locomotion (exit 0.6, or immediately when Speed>1.5, so landing while running blends out fast by design).
  A stale `Land` trigger stays set after a Fall→Land landing, but it is harmless, because the presenter resets it on Jumped
  and on leaving the ground.
- I could not inject real keyboard events into the unfocused editor (QueueStateEvent was not processed), so jumps were scripted at the
  `IInputSource` level. The device→Jump bit path is already covered by the PlayerInputLatch/InputEdge tests.

## Fix
None. Runtime settings that I touched temporarily (InputSystem background behaviour in memory, PlayerSettings.runInBackground) were
reverted with `git checkout -- ProjectSettings/*`. The working tree is clean.

## Optional follow-up (not done, needs approval)
To stop the spawn landing from playing at the start: (a) move PlayerSpawn to y=0 (KCC ground-snaps), or (b) in CharacterPresenter, skip the
Land trigger for tiny drops (e.g. `Landed.ParamF0` impact speed < ~1 m/s, or airborne ticks < N, exposed as a tuning field).

## For the user
The real attack (LightAttack/HeavyAttack actions, combo graph, animations) is **M2 (Action System)**. In M1 those inputs are mapped
into `TickInput` but nothing uses them, so clicking does nothing visible.
